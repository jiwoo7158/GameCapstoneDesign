using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public enum SlicedMeshSubmesh
{
    Default = 0,
    CutFace = 1
}

/// <summary>
/// Data structure used for storing mesh data during the fragmenting process
/// </summary>
public class FragmentData
{
    //GameCapstoneDesign
    // Cut endpoints are produced independently by adjacent triangles. Their
    // current-pose coordinates can differ by a very small floating-point error.
    private const float CutVertexWeldEpsilon = 0.00001f;

    //GameCapstoneDesign
    /// <summary>
    /// Number of material submeshes copied from the imported/source mesh.
    /// The generated cut surface always uses the single slot immediately after them.
    /// </summary>
    public int OriginalSubMeshCount { get; private set; }

    //GameCapstoneDesign
    public int CutFaceSubMeshIndex => OriginalSubMeshCount;

    /// <summary>
    /// Vertex buffer for the non-cut mesh faces
    /// </summary>
    public List<MeshVertex> Vertices;

    // Surface indices touched by the current weld/collapse batch. Triangle
    // cleanup must not reinterpret unrelated geometry as a collapsed surface.
    private HashSet<int> movedSurfaceVertices;
    private HashSet<int> movedCutRegionVertices;

    // Only the finite cage's final pair uses this bounded, short-lived index.
    // Triangle slots stay stable until the whole boundary-edit batch is finished.
    private LocalBoundaryEdits localBoundaryEdits;
    private HashSet<CutBoundaryPoint> localBoundaryRoots;
    internal void BeginLocalBoundaryEdits(HashSet<CutBoundaryPoint> boundary) =>
        localBoundaryRoots = boundary;
    private LocalBoundaryEdits BoundaryEdits =>
        localBoundaryEdits ??= new LocalBoundaryEdits(this, localBoundaryRoots);
    internal void FinishLocalBoundaryEdits()
    {
        localBoundaryEdits?.Finish();
        localBoundaryEdits = null;
        localBoundaryRoots = null;
    }

    private sealed class LocalBoundaryEdits
    {
        private readonly FragmentData owner;
        private readonly Dictionary<CutBoundaryPoint, (List<int> vertices, HashSet<(int sm, int triangle)> triangles)> references =
            new Dictionary<CutBoundaryPoint, (List<int>, HashSet<(int, int)>)>();
        private readonly HashSet<(int sm, int triangle)> dirty = new HashSet<(int, int)>();
        private readonly HashSet<(int sm, int triangle)> removed = new HashSet<(int, int)>();

        internal LocalBoundaryEdits(FragmentData owner, HashSet<CutBoundaryPoint> boundary)
        {
            this.owner = owner;
            for (int i = 0; i < owner.Vertices.Count; i++)
            {
                var root = owner.Vertices[i].boundaryPoint?.Root;
                if (root == null || !boundary.Contains(root)) continue;
                if (!references.TryGetValue(root, out var users))
                    references.Add(root, users = (new List<int>(), new HashSet<(int, int)>()));
                users.vertices.Add(i);
            }
            for (int sm = 0; sm < owner.Triangles.Length; sm++)
                for (int i = 0; i < owner.Triangles[sm].Count; i++)
                {
                    var root = owner.Vertices[owner.Triangles[sm][i]].boundaryPoint?.Root;
                    if (root != null && references.TryGetValue(root, out var users)) users.triangles.Add((sm, i / 3));
                }
        }

        internal bool CanMove(MeshVertex from, MeshVertex to)
        {
            if (from.boundaryPoint == null || !references.TryGetValue(from.boundaryPoint.Root, out var users)) return true;
            Vector3 movement = to.slicePosition - from.slicePosition;
            foreach (var triangle in users.triangles)
                {
                    if (triangle.sm != owner.CutFaceSubMeshIndex || removed.Contains(triangle)) continue;
                    List<int> indices = owner.Triangles[triangle.sm]; int start = triangle.triangle * 3;
                    Vector3 normal = MathUtils.TriangleNormal(owner.Vertices[indices[start]].slicePosition,
                        owner.Vertices[indices[start + 1]].slicePosition, owner.Vertices[indices[start + 2]].slicePosition);
                    if (Mathf.Abs(Vector3.Dot(normal, movement)) > CutVertexWeldEpsilon) return false;
                }
            return true;
        }

        internal void Move(MeshVertex from, MeshVertex to)
        {
            var root = from.boundaryPoint?.Root; var target = to.boundaryPoint?.Root;
            if (root == null || target == null || !references.TryGetValue(root, out var users)) return;
            foreach (int index in users.vertices)
            {
                MeshVertex vertex = owner.Vertices[index];
                bool moved = !vertex.position.Equals(to.position) || !vertex.slicePosition.Equals(to.slicePosition);
                if (moved && vertex.boneWeight.Equals(from.boneWeight)) vertex.boneWeight = to.boneWeight;
                if (moved) (owner.movedCutRegionVertices ??= new HashSet<int>()).Add(index);
                vertex.position = to.position; vertex.slicePosition = to.slicePosition; vertex.boundaryPoint = to.boundaryPoint;
                owner.Vertices[index] = vertex;
            }
            dirty.UnionWith(users.triangles);
            if (root == target) return;
            if (references.TryGetValue(target, out var retained))
            { retained.vertices.AddRange(users.vertices); retained.triangles.UnionWith(users.triangles); }
            else references.Add(target, users);
            references.Remove(root);
        }

        internal void Flush()
        {
            foreach (var triangle in dirty)
            {
                if (removed.Contains(triangle)) continue;
                List<int> indices = owner.Triangles[triangle.sm]; int start = triangle.triangle * 3;
                int a = indices[start], b = indices[start + 1], c = indices[start + 2];
                if (triangle.sm == owner.CutFaceSubMeshIndex && owner.movedCutRegionVertices != null &&
                    (owner.movedCutRegionVertices.Contains(a) || owner.movedCutRegionVertices.Contains(b) ||
                     owner.movedCutRegionVertices.Contains(c)))
                    owner.TriangleProvenances[triangle.sm][triangle.triangle] =
                        owner.TriangleProvenances[triangle.sm][triangle.triangle].InvalidateCutRegion();
                if (MathUtils.TriangleNormal(owner.Vertices[a].slicePosition,
                    owner.Vertices[b].slicePosition, owner.Vertices[c].slicePosition).Equals(Vector3.zero)) removed.Add(triangle);
            }
            dirty.Clear(); owner.movedCutRegionVertices?.Clear();
        }

        internal void Finish()
        {
            Flush();
            if (removed.Count == 0) return;
            // One stable compaction after every local edit; indices and provenance move together.
            for (int sm = 0; sm < owner.Triangles.Length; sm++)
            {
                List<int> indices = owner.Triangles[sm]; var provenance = owner.TriangleProvenances[sm]; int write = 0;
                for (int t = 0; t < provenance.Count; t++)
                {
                    if (removed.Contains((sm, t))) continue;
                    for (int k = 0; k < 3; k++) indices[write * 3 + k] = indices[t * 3 + k];
                    provenance[write++] = provenance[t];
                }
                indices.RemoveRange(write * 3, indices.Count - write * 3);
                provenance.RemoveRange(write, provenance.Count - write);
            }
        }
    }

    internal CutRegionCommit CutRegionCommit;
    internal void CommitCutRegions()
    {
        if (CutRegionCommit != null) CutRegionCommit.IsCommitted = true;
    }

    // SameIntersection remains the identity contract. The same lookup also
    // reuses resolved boundary references during append-only slice generation.
    private CutVertexLookup cutVertexLookup;

    /// <summary>
    /// Vertex buffer for the cut mesh faces
    /// </summary>
    public List<MeshVertex> CutVertices;

    // Only cage clipping uses polygon caps; committed meshes remain triangle based.
    internal readonly List<DeferredCutFace> DeferredCutFaces = new List<DeferredCutFace>();

    // Shared only while one cage is being clipped, including its saved outside pieces.
    internal MeshSlicer.CageBoundaryContext CageBoundary;

    // Request-local switches follow both halves into subsequent cage/grid cuts.
    // Unity Mesh assets do not store these settings.
    internal CutBoundaryFeatures BoundaryFeatures = CutBoundaryFeatures.All;

    //GameCapstoneDesign
    /// <summary>
    /// Source edge identity stored in parallel with CutVertices while a single
    /// slice is being built. It prevents position tolerance from welding nearby,
    /// unrelated surfaces such as armour and the body.
    /// </summary>
    internal List<CutVertexSource> CutVertexSources;

    /// <summary>
    /// Index buffer for each submesh
    /// </summary>
    public List<int>[] Triangles;

    /// <summary>
    /// Triangle lineage stored in parallel with each submesh triangle list.
    /// One entry corresponds to three indices in Triangles.
    /// </summary>
    //GameCapstoneDesign
    public List<TriangleProvenance>[] TriangleProvenances;

    /// <summary>
    /// List of edges constraints for the cut-face triangulation
    /// </summary>
    public List<EdgeConstraint> Constraints;

    /// <summary>
    /// Map between vertex indices in the source mesh and new indices for the sliced mesh
    /// </summary>
    public int[] IndexMap;

    /// <summary>
    /// The bounds of the vertex data (must manually call UpdateBounds() to update)
    /// </summary>
    public Bounds Bounds;

    /// <summary>
    /// Bind poses used by the source skinned mesh.
    /// </summary>
    //GameCapstoneDesign
    public Matrix4x4[] BindPoses;

    /// <summary>
    /// Whether the source mesh supplied a complete tangent channel.
    /// </summary>
    //GameCapstoneDesign
    public bool HasTangents;

    /// <summary>
    /// Gets the total number of triangles across all sub meshes
    /// </summary>
    /// <value></value>
    public int triangleCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < this.Triangles.Length; i++)
            {
                count += this.Triangles[i].Count;
            }
            return count;
        }
    }

    /// <summary>
    /// Gets the total number of vertices in the mesh
    /// </summary>
    /// <value></value>
    public int vertexCount
    {
        get
        {
            return this.Vertices.Count + this.CutVertices.Count;
        }
    }

    /// <summary>
    /// Initializes a new sliced mesh
    /// </summary>
    /// <param name="name">The name of the mesh</param>
    /// <param name="vertexCount">Vertex count used to initialize lists. Initializing lists to approximate size reduces resizes and GC.</param>
    /// <param name="triangleCount">Triangle count used to initialize lists. Initializing lists to approximate size reduces resizes and GC.</param>
    //GameCapstoneDesign
    public FragmentData(
        int vertexCount,
        int triangleCount,
        Matrix4x4[] bindPoses = null,
        bool hasTangents = false,
        int originalSubMeshCount = 1)
        : this(vertexCount, triangleCount, bindPoses, hasTangents, originalSubMeshCount, vertexCount) { }

    internal FragmentData(FragmentData input, int sideCount)
        : this(input.vertexCount, 0, input.BindPoses, input.HasTangents, input.OriginalSubMeshCount,
            (int)System.Math.Min(input.vertexCount, 2L * sideCount))
    {
        BoundaryFeatures = input.BoundaryFeatures;
        CageBoundary = input.CageBoundary;
        // Allow one List growth step for intersections, capped at the input size.
        // Only the index map must address every input vertex on both sides.
        for (int sm = 0; sm < Triangles.Length; sm++)
        {
            int faces = input.Triangles[sm].Count / 3;
            int estimate = (int)((long)faces * Vertices.Capacity / Mathf.Max(1, input.vertexCount));
            ReserveTriangleIndices(sm, estimate * 3);
        }
    }

    private FragmentData(int vertexCount, int triangleCount, Matrix4x4[] bindPoses,
        bool hasTangents, int originalSubMeshCount, int vertexCapacity)
    {
        this.OriginalSubMeshCount = Mathf.Max(1, originalSubMeshCount);
        this.Vertices = new List<MeshVertex>(vertexCapacity);
        this.CutVertices = new List<MeshVertex>();
        //GameCapstoneDesign
        this.CutVertexSources = new List<CutVertexSource>();
        //GameCapstoneDesign
        this.BindPoses = bindPoses != null
            ? (Matrix4x4[])bindPoses.Clone()
            : System.Array.Empty<Matrix4x4>();
        //GameCapstoneDesign
        this.HasTangents = hasTangents;

        //GameCapstoneDesign
        // Keep every imported material submesh and reserve exactly one final slot
        // for all generated cut surfaces.
        int subMeshCount = this.OriginalSubMeshCount + 1;
        this.Triangles = new List<int>[subMeshCount];
        this.TriangleProvenances = new List<TriangleProvenance>[subMeshCount];
        for (int i = 0; i < subMeshCount; i++)
        {
            bool isCutFace = i == CutFaceSubMeshIndex;
            int indexCapacity = isCutFace
                ? Mathf.Max(0, triangleCount / 10)
                : Mathf.Max(0, triangleCount / OriginalSubMeshCount);
            this.Triangles[i] = new List<int>(indexCapacity);
            this.TriangleProvenances[i] = new List<TriangleProvenance>(indexCapacity / 3);
        }

        this.Constraints = new List<EdgeConstraint>();
        this.IndexMap = new int[vertexCount];
        System.Array.Fill(this.IndexMap, -1);
    }

    internal void ReserveTriangleIndices(int subMesh, int count)
    {
        Triangles[subMesh].Capacity = count;
        TriangleProvenances[subMesh].Capacity = count / 3;
    }

    /// <summary>
    /// Creates a new sliced mesh dataset from source mesh data
    /// </summary>
    /// <param name="mesh">The source mesh data.</param>
    public FragmentData(Mesh mesh)
        : this(mesh, mesh != null ? Mathf.Max(1, mesh.subMeshCount) : 1)
    {
    }

    //GameCapstoneDesign
    /// <summary>
    /// Creates fracture data while retaining a stable source-material layout.
    /// Submeshes after <paramref name="originalSubMeshCount"/> are normalized into
    /// the one dedicated cut-face slot, preventing a new material slot per impact.
    /// </summary>
    public FragmentData(Mesh mesh, int originalSubMeshCount)
        : this(mesh, originalSubMeshCount, null)
    {
    }

    //GameCapstoneDesign
    /// <summary>
    /// Creates source-space output data paired with optional current-pose
    /// positions used by the existing plane slicer.
    /// </summary>
    public FragmentData(
        Mesh mesh,
        int originalSubMeshCount,
        IReadOnlyList<Vector3> slicePositions)
        : this(mesh, originalSubMeshCount, slicePositions, null) { }

    internal FragmentData(Mesh mesh, int originalSubMeshCount,
        IReadOnlyList<Vector3> slicePositions, int[][] classifiedTriangles, Vector3[] sourcePositions = null)
    {
        if (mesh == null)
        {
            throw new System.ArgumentNullException(nameof(mesh));
        }

        var positions = sourcePositions ?? mesh.vertices;
        var normals = mesh.normals;
        var uv = mesh.uv;
        //GameCapstoneDesign
        var tangents = mesh.tangents;
        //GameCapstoneDesign
        var boneWeights = mesh.boneWeights;

        this.Vertices = new List<MeshVertex>(mesh.vertexCount);
        this.CutVertices = new List<MeshVertex>();
        //GameCapstoneDesign
        this.CutVertexSources = new List<CutVertexSource>();
        this.Constraints = new List<EdgeConstraint>();
        this.IndexMap = new int[positions.Length];
        System.Array.Fill(this.IndexMap, -1);
        //GameCapstoneDesign
        this.BindPoses = (Matrix4x4[])mesh.bindposes.Clone();
        //GameCapstoneDesign
        this.HasTangents = tangents.Length == positions.Length;
        //GameCapstoneDesign
        this.OriginalSubMeshCount = Mathf.Clamp(
            originalSubMeshCount,
            1,
            Mathf.Max(1, mesh.subMeshCount));

        // Add mesh vertices
        for (int i = 0; i < positions.Length; i++)
        {
            //GameCapstoneDesign
            BoneWeight boneWeight = i < boneWeights.Length
                ? boneWeights[i]
                : default;

            Vector4 tangent = HasTangents
                ? tangents[i]
                : default;

            //GameCapstoneDesign
            Vector3 normal = i < normals.Length ? normals[i] : Vector3.up;
            Vector2 uv0 = i < uv.Length ? uv[i] : Vector2.zero;
            Vector3 slicePosition = slicePositions != null && i < slicePositions.Count
                ? slicePositions[i]
                : positions[i];
            this.Vertices.Add(new MeshVertex(
                positions[i],
                slicePosition,
                normal,
                uv0,
                tangent,
                boneWeight));
        }

        //GameCapstoneDesign
        int fractureSubMeshCount = this.OriginalSubMeshCount + 1;
        this.Triangles = new List<int>[fractureSubMeshCount];
        this.TriangleProvenances = new List<TriangleProvenance>[fractureSubMeshCount];
        for (int i = 0; i < fractureSubMeshCount; i++)
        {
            this.Triangles[i] = new List<int>();
            this.TriangleProvenances[i] = new List<TriangleProvenance>();
        }

        //GameCapstoneDesign
        for (int sourceSubMesh = 0; sourceSubMesh < mesh.subMeshCount; sourceSubMesh++)
        {
            int targetSubMesh = sourceSubMesh < this.OriginalSubMeshCount
                ? sourceSubMesh
                : CutFaceSubMeshIndex;
            int[] sourceTriangles = classifiedTriangles?[sourceSubMesh] ?? mesh.GetTriangles(sourceSubMesh);
            int firstTargetTriangle = this.Triangles[targetSubMesh].Count / 3;
            this.Triangles[targetSubMesh].AddRange(sourceTriangles);

            for (int triangleIndex = 0; triangleIndex < sourceTriangles.Length / 3; triangleIndex++)
            {
                // Inherited caps have a source triangle, but no current cage/grid interface.
                var provenance = TriangleProvenance.Original(firstTargetTriangle + triangleIndex);
                if (targetSubMesh == CutFaceSubMeshIndex)
                    provenance.surfaceType = FragmentSurfaceType.CutSurface;
                this.TriangleProvenances[targetSubMesh].Add(provenance);
            }
        }

        InitializeSourceBoundaryIdentities();
        this.CalculateBounds();
    }

    // Input indices establish distinct points. Only an unambiguous pair of
    // oppositely directed geometric boundary edges can bridge render seams.
    // No positions or rendering/skinning attributes are changed.
    private void InitializeSourceBoundaryIdentities()
    {
        for (int i = 0; i < Vertices.Count; i++)
        {
            MeshVertex vertex = Vertices[i];
            vertex.boundaryPoint = new CutBoundaryPoint();
            Vertices[i] = vertex;
        }
        var edges = new Dictionary<(Vector3, Vector3), List<(int first, int second, int opposite)>>();
        foreach (List<int> triangles in Triangles)
            for (int i = 0; i + 2 < triangles.Count; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = triangles[i + e], b = triangles[i + (e + 1) % 3];
                    Vector3 pa = Vertices[a].position, pb = Vertices[b].position;
                    if (pa.Equals(pb)) continue;
                    var key = CutVertexSource.Compare(pa, pb) <= 0 ? (pa, pb) : (pb, pa);
                    if (!edges.TryGetValue(key, out var adjacent))
                        edges.Add(key, adjacent = new List<(int, int, int)>(2));
                    adjacent.Add((a, b, triangles[i + (e + 2) % 3]));
                }
        float epsilonSquared = CutVertexSource.PositionEpsilon * CutVertexSource.PositionEpsilon;
        foreach (var adjacent in edges.Values)
        {
            if (adjacent.Count != 2) continue;
            var a = adjacent[0]; var b = adjacent[1];
            MeshVertex a0 = Vertices[a.first], a1 = Vertices[a.second];
            MeshVertex b0 = Vertices[b.first], b1 = Vertices[b.second];
            if (!a0.position.Equals(b1.position) || !a1.position.Equals(b0.position) ||
                (a0.slicePosition - b1.slicePosition).sqrMagnitude > epsilonSquared ||
                (a1.slicePosition - b0.slicePosition).sqrMagnitude > epsilonSquared) continue;
            Vector3 sideA = MathUtils.TriangleNormal(a0.position, a1.position, Vertices[a.opposite].position);
            Vector3 sideB = MathUtils.TriangleNormal(a0.position, a1.position, Vertices[b.opposite].position);
            if (sideA == Vector3.zero || sideB == Vector3.zero) continue;
            // Overlapping coplanar faces are independent layers, not a seam.
            if (Vector3.Dot(sideA, sideB) > 0f &&
                Mathf.Abs(Vector3.Dot(sideA, Vertices[b.opposite].position - a0.position)) <=
                    CutVertexSource.PositionEpsilon) continue;
            a0.boundaryPoint.MergeInto(b1.boundaryPoint);
            a1.boundaryPoint.MergeInto(b0.boundaryPoint);
        }
        for (int i = 0; i < Vertices.Count; i++)
        {
            MeshVertex vertex = Vertices[i];
            vertex.boundarySource = CutVertexSource.FromVertex(vertex);
            Vertices[i] = vertex;
        }
    }

    /// <summary>
    /// Adds a new cut face vertex
    /// </summary>
    /// <param name="position">The vertex position</param>
    /// <param name="normal">The vertex normal</param>
    /// <param name="uv">The vertex UV coordinates</param>
    /// <returns>Returns the index of the vertex in the cutVertices array</returns>
    public void AddCutFaceVertex(Vector3 position, Vector3 normal, Vector2 uv)
    {
        //GameCapstoneDesign
        AddCutFaceVertex(position, normal, uv, default);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Adds a new cut face vertex while preserving its interpolated skinning data.
    /// </summary>
    public void AddCutFaceVertex(Vector3 position, Vector3 normal, Vector2 uv, BoneWeight boneWeight)
    {
        AddCutFaceVertex(position, normal, uv, default, boneWeight);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Adds a new cut face vertex while preserving tangent and skinning data.
    /// </summary>
    public void AddCutFaceVertex(Vector3 position, Vector3 normal, Vector2 uv, Vector4 tangent, BoneWeight boneWeight)
    {
        AddCutFaceVertex(position, normal, uv, tangent, boneWeight, default);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Adds a generated cut vertex together with the source edge that produced it.
    /// </summary>
    internal void AddCutFaceVertex(
        Vector3 position,
        Vector3 normal,
        Vector2 uv,
        Vector4 tangent,
        BoneWeight boneWeight,
        CutVertexSource source)
    {
        AddCutFaceVertex(
            position,
            position,
            normal,
            uv,
            tangent,
            boneWeight,
            source);
    }

    //GameCapstoneDesign
    internal void AddCutFaceVertex(
        Vector3 position,
        Vector3 slicePosition,
        Vector3 normal,
        Vector2 uv,
        Vector4 tangent,
        BoneWeight boneWeight,
        CutVertexSource source)
    {
        AddInterpolatedSurfaceVertex(new MeshVertex(position, slicePosition,
            normal, uv, tangent, boneWeight), source, false, out _);
    }

    //GameCapstoneDesign
    // Adds the render-surface vertex for this triangle, but reuses an existing
    // cut-boundary vertex when the topology-aware coincidence test already says
    // both intersections are the same. Surface attributes remain independently
    // interpolated while constraints can reference the shared boundary index
    // immediately instead of creating duplicates for the later weld pass.
    internal int AddCutFaceVertexReusingBoundary(
        Vector3 position,
        Vector3 slicePosition,
        Vector3 normal,
        Vector2 uv,
        Vector4 tangent,
        BoneWeight boneWeight,
        CutVertexSource source,
        out int surfaceIndex)
    {
        return AddInterpolatedSurfaceVertex(new MeshVertex(position, slicePosition,
            normal, uv, tangent, boneWeight), source, true, out surfaceIndex);
    }

    private int AddInterpolatedSurfaceVertex(
        MeshVertex vertex, CutVertexSource source, bool reuseBoundary, out int surfaceIndex)
    {
        vertex.boundarySource = source;
        int coincidentIndex = FindCoincidentCutVertex(vertex, source);
        if (coincidentIndex >= 0)
        {
            MeshVertex coincident = CutVertices[coincidentIndex];
            vertex.position = coincident.position;
            vertex.slicePosition = coincident.slicePosition;
            vertex.boundaryPoint = coincident.boundaryPoint;
        }
        if (vertex.boundaryPoint == null) vertex.boundaryPoint = new CutBoundaryPoint();

        surfaceIndex = Vertices.Count;
        Vertices.Add(vertex);
        // The legacy AddCutFaceVertex API deliberately appends a boundary entry;
        // the slicer requests reuse. Both retain independent render attributes.
        if (reuseBoundary && coincidentIndex >= 0) return coincidentIndex;
        CutVertices.Add(vertex);
        CutVertexSources.Add(source);
        int added = CutVertices.Count - 1;
        // A fresh identity cannot introduce an earlier match after the failed
        // lookup. Reused identities must be checked with their actual query.
        if (coincidentIndex < 0) cutVertexLookup.Remember(vertex, source, added);
        return added;
    }

    //GameCapstoneDesign
    // Records an already-existing on-plane mesh vertex only in the cut-boundary
    // graph. The source triangle continues to reference its mapped surface
    // vertex, so adding another render vertex here would leave it unreferenced
    // and carry dead geometry into every subsequent fracture request.
    internal int GetOrAddCutBoundaryVertex(MeshVertex vertex, CutVertexSource source)
    {
        vertex.boundarySource = source;
        int coincidentIndex = FindCoincidentCutVertex(vertex, source);
        if (coincidentIndex >= 0)
        {
            return coincidentIndex;
        }

        if (vertex.boundaryPoint == null) vertex.boundaryPoint = new CutBoundaryPoint();
        CutVertices.Add(vertex);
        CutVertexSources.Add(source);
        return cutVertexLookup.Remember(vertex, source, CutVertices.Count - 1);
    }

    //GameCapstoneDesign
    private int FindCoincidentCutVertex(MeshVertex vertex, CutVertexSource source)
    {
        if (cutVertexLookup == null) cutVertexLookup = new CutVertexLookup();
        return cutVertexLookup.Find(CutVertices, CutVertexSources, vertex, source);
    }

    private sealed class CutVertexLookup
    {
        private readonly Dictionary<(long, long, long), List<int>> cells =
            new Dictionary<(long, long, long), List<int>>();
        private readonly List<int> unbucketed = new List<int>();
        private List<MeshVertex> vertices;
        private int indexedCount;
        private readonly List<(Vector3 position, Vector3 slicePosition, CutBoundaryPoint identity, CutVertexSource source)>
            indexedPoints = new List<(Vector3, Vector3, CutBoundaryPoint, CutVertexSource)>();
        private readonly Dictionary<CutBoundaryPoint, (Vector3 position, Vector3 slicePosition, CutVertexSource source, int index)>
            resolved = new Dictionary<CutBoundaryPoint, (Vector3, Vector3, CutVertexSource, int)>();
        private int resolvedRevision = -1;
        private const double CellSize = 2d * CutVertexSource.PositionEpsilon;
        // Broad-phase padding covers float subtraction/squared-distance rounding;
        // the existing predicate below still uses the unchanged exact tolerance.
        private const double SearchRadius = CutVertexSource.PositionEpsilon * 1.000001d;

        internal void Invalidate()
        {
            vertices = null;
            indexedCount = 0;
            cells.Clear(); unbucketed.Clear();
            indexedPoints.Clear(); resolved.Clear();
        }

        // Public buffers can be edited directly between operations. Check them
        // once at the existing bind boundary instead of discarding valid results
        // produced by the intersection cache on every bind.
        internal void RefreshForBinding(FragmentData mesh)
        {
            if (vertices != mesh.CutVertices || indexedCount > mesh.CutVertices.Count)
            { Invalidate(); return; }
            for (int i = 0; i < indexedCount; i++)
            {
                MeshVertex vertex = vertices[i];
                var saved = indexedPoints[i];
                CutVertexSource source = i < mesh.CutVertexSources.Count ? mesh.CutVertexSources[i] : default;
                if (!saved.position.Equals(vertex.position) || !saved.slicePosition.Equals(vertex.slicePosition) ||
                    saved.identity != vertex.boundaryPoint || !saved.source.HasSameRepresentation(source))
                { Invalidate(); return; }
            }
        }

        internal int Remember(MeshVertex vertex, CutVertexSource source, int index)
        {
            if (vertices != null && index == indexedCount && vertices.Count == index + 1)
            {
                IndexVertex(vertex, source, index);
                indexedCount++;
            }
            if (resolvedRevision != CutBoundaryPoint.Revision)
            { resolved.Clear(); resolvedRevision = CutBoundaryPoint.Revision; }
            if (index >= 0 && vertex.boundaryPoint != null)
                resolved[vertex.boundaryPoint.Root] = (vertex.position, vertex.slicePosition, source, index);
            return index;
        }

        private void IndexVertex(MeshVertex vertex, CutVertexSource source, int index)
        {
            Vector3 p = vertex.position;
            indexedPoints.Add((p, vertex.slicePosition, vertex.boundaryPoint, source));
            if (!TryCell(p.x, out long x) || !TryCell(p.y, out long y) || !TryCell(p.z, out long z))
            { unbucketed.Add(index); return; }
            var key = (x, y, z);
            if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<int>(1));
            bucket.Add(index);
        }

        internal int Find(List<MeshVertex> candidates, List<CutVertexSource> sources,
            MeshVertex vertex, CutVertexSource source)
        {
            if (vertices != candidates || indexedCount > candidates.Count)
            {
                Invalidate();
                vertices = candidates;
            }
            // Append-only generation adds each cut vertex to the index once.
            while (indexedCount < vertices.Count)
            {
                int index = indexedCount++;
                IndexVertex(vertices[index],
                    index < sources.Count ? sources[index] : default, index);
            }
            if (resolvedRevision != CutBoundaryPoint.Revision)
            { resolved.Clear(); resolvedRevision = CutBoundaryPoint.Revision; }
            if (vertex.boundaryPoint != null && resolved.TryGetValue(vertex.boundaryPoint.Root, out var binding) &&
                binding.position.Equals(vertex.position) && binding.slicePosition.Equals(vertex.slicePosition) &&
                binding.source.HasSameRepresentation(source))
                return binding.index;
            Vector3 position = vertex.position;
            int best = -1;
            if (!TryCell((double)position.x - SearchRadius, out long minX) ||
                !TryCell((double)position.y - SearchRadius, out long minY) ||
                !TryCell((double)position.z - SearchRadius, out long minZ) ||
                !TryCell((double)position.x + SearchRadius, out long maxX) ||
                !TryCell((double)position.y + SearchRadius, out long maxY) ||
                !TryCell((double)position.z + SearchRadius, out long maxZ))
            {
                for (int i = 0; i < vertices.Count; i++) Consider(i);
                return Remember(vertex, source, best);
            }
            for (long x = minX; x <= maxX; x++)
                for (long y = minY; y <= maxY; y++)
                    for (long z = minZ; z <= maxZ; z++)
                        if (cells.TryGetValue((x, y, z), out var bucket))
                            foreach (int index in bucket) Consider(index);
            foreach (int index in unbucketed) Consider(index);
            return Remember(vertex, source, best);

            void Consider(int index)
            {
                if (best >= 0 && index >= best) return;
                CutVertexSource existingSource = index < sources.Count ? sources[index] : default;
                if (CutVertexSource.SameIntersection(vertex, source, vertices[index], existingSource)) best = index;
            }
        }

        private static bool TryCell(double coordinate, out long cell)
        {
            double scaled = System.Math.Floor(coordinate / CellSize);
            // Extreme/nonfinite coordinates use the original linear policy.
            if (double.IsNaN(scaled) || double.IsInfinity(scaled) || System.Math.Abs(scaled) > 1125899906842624d)
            { cell = 0; return false; }
            cell = (long)scaled;
            return true;
        }
    }

    // Bind once while the cut graph still exists. Later movement uses these
    // references, never a position-only search across unrelated surfaces.
    private void BindBoundaryReferences(FragmentData canonical)
    {
        if (canonical == this)
        {
            cutVertexLookup?.RefreshForBinding(this);
            for (int i = 0; i < CutVertices.Count; i++)
            {
                MeshVertex v = CutVertices[i];
                if (v.boundaryPoint == null) v.boundaryPoint = new CutBoundaryPoint();
                v.boundarySource = i < CutVertexSources.Count ? CutVertexSources[i] : default;
                CutVertices[i] = v;
            }
        }
        else Bind(CutVertices);
        Bind(Vertices);
        foreach (DeferredCutFace face in DeferredCutFaces) Bind(face.Vertices);

        void Bind(List<MeshVertex> vertices)
        {
            for (int i = 0; i < vertices.Count; i++)
            {
                MeshVertex v = vertices[i];
                int index = canonical.FindCoincidentCutVertex(v, v.boundarySource);
                if (index < 0) continue;
                CutBoundaryPoint point = canonical.CutVertices[index].boundaryPoint;
                if (v.boundaryPoint == point) continue;
                v.boundaryPoint?.MergeInto(point);
                v.boundaryPoint = point;
                vertices[i] = v;
            }
        }
    }

    private void MoveBoundaryPoint(MeshVertex removed, MeshVertex retained, FragmentData pairedSlice)
    {
        if (removed.boundaryPoint == null || retained.boundaryPoint == null) return;
        // Keep the removed identity distinct until every move has selected its users.
        SnapSurfaceVertex(removed, retained);
        pairedSlice?.SnapSurfaceVertex(removed, retained);
        CageBoundary?.CollapseVertex(removed, retained);
        removed.boundaryPoint.MergeInto(retained.boundaryPoint);
    }

    private bool CanMergeGroups(int[] parents, int removed, int retained,
        IReadOnlyList<MeshVertex> vertices, FragmentData pairedSlice)
    {
        for (int i = 0; i < vertices.Count; i++)
            if (FindGroupRoot(parents, i) == removed &&
                (!CanMoveBoundaryPoint(vertices[i], vertices[retained]) ||
                 (pairedSlice != null && !pairedSlice.CanMoveBoundaryPoint(vertices[i], vertices[retained])) ||
                 (CageBoundary != null && !CageBoundary.CanMoveVertex(vertices[i], vertices[retained]))))
                return false;
        return true;
    }

    internal bool CanMoveBoundaryPoint(MeshVertex removed, MeshVertex retained)
    {
        if (localBoundaryRoots != null)
            return removed.slicePosition.Equals(retained.slicePosition) || BoundaryEdits.CanMove(removed, retained);
        Vector3 movement = retained.slicePosition - removed.slicePosition;
        foreach (DeferredCutFace face in DeferredCutFaces)
            foreach (MeshVertex v in face.Vertices)
                if (CutBoundaryPoint.Same(v, removed) &&
                    Mathf.Abs(face.Plane.GetDistanceToPoint(retained.slicePosition)) > CutVertexWeldEpsilon)
                    return false;
        List<int> triangles = Triangles[CutFaceSubMeshIndex];
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            MeshVertex a = GetCombinedVertex(triangles[i]);
            MeshVertex b = GetCombinedVertex(triangles[i + 1]);
            MeshVertex c = GetCombinedVertex(triangles[i + 2]);
            if (!CutBoundaryPoint.Same(a, removed) && !CutBoundaryPoint.Same(b, removed) &&
                !CutBoundaryPoint.Same(c, removed)) continue;
            Vector3 normal = MathUtils.TriangleNormal(a.slicePosition, b.slicePosition, c.slicePosition);
            if (Mathf.Abs(Vector3.Dot(normal, movement)) > CutVertexWeldEpsilon) return false;
        }
        return true;
    }

    /// <summary>
    /// Adds a new vertex to this mesh that is mapped to the source mesh
    /// </summary>
    /// <param name="vertex">Vertex data</param>
    /// <param name="sourceIndex">Index of the vertex in the source mesh</param>
    public void AddMappedVertex(MeshVertex vertex, int sourceIndex)
    {
        if (sourceIndex < 0 || sourceIndex >= this.IndexMap.Length)
        {
            throw new System.ArgumentOutOfRangeException(nameof(sourceIndex));
        }

        this.Vertices.Add(vertex);
        this.IndexMap[sourceIndex] = this.Vertices.Count - 1;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Maps a source vertex only when a retained triangle actually references it.
    /// This prevents unused source and failed-boundary vertices from being copied
    /// into every sequential slice while preserving one stable render index per
    /// source vertex in each output half.
    /// </summary>
    internal int GetOrAddMappedVertex(MeshVertex vertex, int sourceIndex)
    {
        if (sourceIndex < 0 || sourceIndex >= this.IndexMap.Length)
        {
            throw new System.ArgumentOutOfRangeException(nameof(sourceIndex));
        }

        int mappedIndex = this.IndexMap[sourceIndex];
        if (mappedIndex >= 0)
        {
            return mappedIndex;
        }

        this.Vertices.Add(vertex);
        mappedIndex = this.Vertices.Count - 1;
        this.IndexMap[sourceIndex] = mappedIndex;
        return mappedIndex;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Ends current-pose cage clipping. Later fragment subdivision continues in
    /// the original skinned-mesh coordinate system used by its cutting planes.
    /// </summary>
    public void ResetSlicePositionsToSource()
    {
        for (int i = 0; i < Vertices.Count; i++)
        {
            MeshVertex vertex = Vertices[i];
            vertex.slicePosition = vertex.position;
            Vertices[i] = vertex;
        }

        for (int i = 0; i < CutVertices.Count; i++)
        {
            MeshVertex vertex = CutVertices[i];
            vertex.slicePosition = vertex.position;
            CutVertices[i] = vertex;
        }
    }

    /// <summary>
    /// Adds a new triangle to this mesh. The arguments v1, v2, v3 are the indexes of the
    /// vertices relative to this mesh's list of vertices; no mapping is performed.
    /// </summary>
    /// <param name="v1">Index of the first vertex</param>
    /// <param name="v2">Index of the second vertex</param>
    /// <param name="v3">Index of the third vertex</param>
    /// <param name="subMesh">The sub-mesh to add the triangle to</param>
    public void AddTriangle(int v1, int v2, int v3, SlicedMeshSubmesh subMesh)
    {
        AddTriangle(v1, v2, v3, ResolveSubMeshIndex(subMesh), default);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Adds a triangle together with its surface lineage.
    /// </summary>
    public void AddTriangle(
        int v1,
        int v2,
        int v3,
        SlicedMeshSubmesh subMesh,
        TriangleProvenance provenance)
    {
        AddTriangle(v1, v2, v3, ResolveSubMeshIndex(subMesh), provenance);
    }

    //GameCapstoneDesign
    public void AddTriangle(
        int v1,
        int v2,
        int v3,
        int subMeshIndex,
        TriangleProvenance provenance)
    {
        ValidateSubMeshIndex(subMeshIndex);
        this.Triangles[subMeshIndex].Add(v1);
        this.Triangles[subMeshIndex].Add(v2);
        this.Triangles[subMeshIndex].Add(v3);
        this.TriangleProvenances[subMeshIndex].Add(provenance);
    }

    /// <summary>
    /// Adds a new triangle to this mesh. The arguments v1, v2, v3 are the indices of the
    /// vertices in the original mesh. These vertices are mapped to the indices in the sliced mesh.
    /// </summary>
    /// <param name="v1">Index of the first vertex</param>
    /// <param name="v2">Index of the second vertex</param>
    /// <param name="v3">Index of the third vertex</param>
    /// <param name="subMesh">The sub-mesh to add the triangle to</param>
    public void AddMappedTriangle(int v1, int v2, int v3, SlicedMeshSubmesh subMesh)
    {
        AddMappedTriangle(v1, v2, v3, ResolveSubMeshIndex(subMesh), default);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Adds a mapped triangle together with its surface lineage.
    /// </summary>
    public void AddMappedTriangle(
        int v1,
        int v2,
        int v3,
        SlicedMeshSubmesh subMesh,
        TriangleProvenance provenance)
    {
        AddMappedTriangle(v1, v2, v3, ResolveSubMeshIndex(subMesh), provenance);
    }

    //GameCapstoneDesign
    public void AddMappedTriangle(
        int v1,
        int v2,
        int v3,
        int subMeshIndex,
        TriangleProvenance provenance)
    {
        AddTriangle(IndexMap[v1], IndexMap[v2], IndexMap[v3], subMeshIndex, provenance);
    }

    //GameCapstoneDesign
    public TriangleProvenance GetTriangleProvenance(SlicedMeshSubmesh subMesh, int triangleIndex)
    {
        return GetTriangleProvenance(ResolveSubMeshIndex(subMesh), triangleIndex);
    }

    //GameCapstoneDesign
    public TriangleProvenance GetTriangleProvenance(int subMeshIndex, int triangleIndex)
    {
        ValidateSubMeshIndex(subMeshIndex);
        List<TriangleProvenance> provenance = this.TriangleProvenances[subMeshIndex];
        return triangleIndex >= 0 && triangleIndex < provenance.Count
            ? provenance[triangleIndex]
            : default;
    }

    /// <summary>
    /// Finds coincident vertices on the cut face and welds them together.
    /// </summary>
    internal CutFaceWeldResult WeldCutFaceVertices(FragmentData pairedSlice = null,
        bool additionalWelding = true, bool mergeShortEdges = true, bool boundaryReferencesBound = false)
    {
        if (CutVertices.Count == 0 && Constraints.Count == 0) return default;
        if (!boundaryReferencesBound)
        {
            BindBoundaryReferences(this);
            pairedSlice?.BindBoundaryReferences(this);
        }
        // Temporary array containing the unique (welded) vertices
        // Initialize capacity to current number of cut vertices to prevent
        // unnecessary reallocations
        List<MeshVertex> weldedVerts = new List<MeshVertex>(CutVertices.Count);
        //GameCapstoneDesign
        var weldedSources = new List<CutVertexSource>(CutVertices.Count);

        // We also keep track of the index mapping between the skipped vertices
        // and the index of the welded vertex so we can update the edges
        int[] indexMap = new int[CutVertices.Count];

        // Reuse the same lookup over accepted representatives only. Its buckets
        // narrow candidates; SameIntersection and the lowest matching index win.
        if (additionalWelding) (cutVertexLookup ??= new CutVertexLookup()).Invalidate();
        for (int i = 0; i < CutVertices.Count; i++)
        {
            MeshVertex vertex = CutVertices[i];
            CutVertexSource source = i < CutVertexSources.Count ? CutVertexSources[i] : default;
            int representative = additionalWelding
                ? cutVertexLookup.Find(weldedVerts, weldedSources, vertex, source) : -1;
            if (representative < 0)
            {
                representative = weldedVerts.Count;
                weldedVerts.Add(vertex);
                weldedSources.Add(source);
                if (additionalWelding) cutVertexLookup.Remember(vertex, source, representative);
            }
            indexMap[i] = representative;
        }

        //GameCapstoneDesign
        // Source-aware welding above can map the two endpoints of one tiny
        // constraint to different representatives. Resolve that relation after
        // the first mapping exists, then compact only representatives connected
        // by an explicit near-zero edge. Unconnected nearby surfaces stay split.
        if (mergeShortEdges)
            CollapseDegenerateConstraintRepresentatives(
                weldedVerts,
                weldedSources,
                indexMap,
                Constraints, pairedSlice);

        bool changedBoundary = false;
        for (int i = 0; i < CutVertices.Count; i++)
        {
            MeshVertex retained = weldedVerts[indexMap[i]];
            if (CutBoundaryPoint.Same(CutVertices[i], retained) &&
                CutVertices[i].position.Equals(retained.position) &&
                CutVertices[i].slicePosition.Equals(retained.slicePosition)) continue;
            MoveBoundaryPoint(CutVertices[i], retained, pairedSlice);
            changedBoundary = true;
        }
        if (changedBoundary)
        {
            RemoveCollapsedSurfaceTriangles();
            pairedSlice?.RemoveCollapsedSurfaceTriangles();
            CageBoundary?.FinishCollapses();
        }

        CutFaceWeldResult result = RemapCutConstraints(indexMap, out var weldedConstraints);

        // Transfer the completed buffers without copying them again.
        CutVertices = weldedVerts;
        CutVertexSources = weldedSources;
        cutVertexLookup?.Invalidate();
        Constraints = weldedConstraints;
        return result;
    }

    // Welding and simplification share the same ordered constraint cleanup.
    // Keep the first undirected edge on each plane and preserve its provenance.
    private CutFaceWeldResult RemapCutConstraints(int[] indexMap, out List<EdgeConstraint> remapped)
    {
        var uniqueConstraints = new Dictionary<(int first, int second, int plane), EdgeConstraint>();
        remapped = new List<EdgeConstraint>(Constraints.Count);
        int removedDegenerateEdges = 0;
        int removedDuplicateEdges = 0;
        int invalidIndices = 0;
        for (int i = 0; i < Constraints.Count; i++)
        {
            var edge = Constraints[i];
            if (object.ReferenceEquals(edge, null) ||
                edge.v1 < 0 || edge.v1 >= indexMap.Length ||
                edge.v2 < 0 || edge.v2 >= indexMap.Length)
            {
                invalidIndices++;
                continue;
            }

            int weldedV1 = indexMap[edge.v1];
            int weldedV2 = indexMap[edge.v2];
            if (weldedV1 == weldedV2)
            {
                removedDegenerateEdges++;
                continue;
            }

            int first = Mathf.Min(weldedV1, weldedV2);
            int second = Mathf.Max(weldedV1, weldedV2);
            var key = (first, second, edge.cagePlaneId);
            if (!uniqueConstraints.TryGetValue(key, out EdgeConstraint representative))
            {
                representative = EdgeConstraint.FromSource(weldedV1, weldedV2,
                    edge.sourceSubMesh, edge.sourceTriangle, edge.cagePlaneId);
                uniqueConstraints.Add(key, representative);
                remapped.Add(representative);
            }
            else removedDuplicateEdges++;
            representative.TouchesCutFace |= edge.TouchesCutFace || edge.sourceSubMesh == CutFaceSubMeshIndex;
        }
        return new CutFaceWeldResult(
            removedDegenerateEdges,
            removedDuplicateEdges,
            invalidIndices);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Collapses only short edges belonging to a closed degree-two cut boundary.
    /// The paired slice surface is moved to the same retained endpoint so the
    /// surface and its cap continue to share one geometric boundary.
    /// </summary>
    internal CutFaceWeldResult SimplifyConnectedCutBoundary(
        FragmentData pairedSlice,
        float spanRatio, bool boundaryReferencesBound = false)
    {
        spanRatio = Mathf.Clamp(spanRatio, 0f, 0.05f);
        if (spanRatio <= 0f || CutVertices.Count < 4 || Constraints.Count < 4)
        {
            return new CutFaceWeldResult(0, 0, 0);
        }

        if (!boundaryReferencesBound)
        {
            BindBoundaryReferences(this);
            pairedSlice?.BindBoundaryReferences(this);
        }

        int vertexCount = CutVertices.Count;
        var capEndpoint = new bool[vertexCount];
        var adjacency = new List<int>[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            adjacency[i] = new List<int>(2);
        }

        for (int i = 0; i < Constraints.Count; i++)
        {
            EdgeConstraint edge = Constraints[i];
            if (object.ReferenceEquals(edge, null) ||
                edge.v1 < 0 || edge.v1 >= vertexCount ||
                edge.v2 < 0 || edge.v2 >= vertexCount ||
                edge.v1 == edge.v2)
            {
                continue;
            }
            if (edge.TouchesCutFace || edge.sourceSubMesh == CutFaceSubMeshIndex)
                capEndpoint[edge.v1] = capEndpoint[edge.v2] = true;
            if (!adjacency[edge.v1].Contains(edge.v2)) adjacency[edge.v1].Add(edge.v2);
            if (!adjacency[edge.v2].Contains(edge.v1)) adjacency[edge.v2].Add(edge.v1);
        }

        int[] parents = new int[vertexCount];
        Vector3[] groupMinimum = new Vector3[vertexCount];
        Vector3[] groupMaximum = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            parents[i] = i;
            groupMinimum[i] = CutVertices[i].slicePosition;
            groupMaximum[i] = CutVertices[i].slicePosition;
        }

        var visited = new bool[vertexCount];
        bool collapsedAny = false;
        for (int start = 0; start < vertexCount; start++)
        {
            if (visited[start] || adjacency[start].Count == 0)
            {
                continue;
            }

            var component = new List<int>();
            var queue = new Queue<int>();
            queue.Enqueue(start);
            visited[start] = true;
            bool isClosedDegreeTwo = true;
            Vector3 minimum = CutVertices[start].slicePosition;
            Vector3 maximum = minimum;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                component.Add(current);
                isClosedDegreeTwo &= adjacency[current].Count == 2;
                Vector3 position = CutVertices[current].slicePosition;
                minimum = Vector3.Min(minimum, position);
                maximum = Vector3.Max(maximum, position);
                for (int neighbourIndex = 0;
                     neighbourIndex < adjacency[current].Count;
                     neighbourIndex++)
                {
                    int neighbour = adjacency[current][neighbourIndex];
                    if (!visited[neighbour])
                    {
                        visited[neighbour] = true;
                        queue.Enqueue(neighbour);
                    }
                }
            }

            if (!isClosedDegreeTwo || component.Count <= 3)
            {
                continue;
            }

            float maximumClusterSpan = (maximum - minimum).magnitude * spanRatio;
            if (maximumClusterSpan <= CutVertexWeldEpsilon)
            {
                continue;
            }

            var componentSet = new HashSet<int>(component);
            var candidateEdges = new List<EdgeConstraint>();
            for (int i = 0; i < Constraints.Count; i++)
            {
                EdgeConstraint edge = Constraints[i];
                // A segment cut through an older cap lies inside that cap's
                // existing triangulation. Collapsing it would require
                // retriangulating the old cap, not merely moving its rim.
                // Limit this local edge collapse to source-surface segments;
                // the newly generated cap will share their simplified rim.
                if (!object.ReferenceEquals(edge, null) &&
                    componentSet.Contains(edge.v1) &&
                    componentSet.Contains(edge.v2) &&
                    !(capEndpoint[edge.v1] && capEndpoint[edge.v2]))
                {
                    candidateEdges.Add(edge);
                }
            }
            candidateEdges.Sort((left, right) =>
            {
                float leftLength =
                    (CutVertices[left.v1].slicePosition -
                     CutVertices[left.v2].slicePosition).sqrMagnitude;
                float rightLength =
                    (CutVertices[right.v1].slicePosition -
                     CutVertices[right.v2].slicePosition).sqrMagnitude;
                return leftLength.CompareTo(rightLength);
            });

            int remainingVertices = component.Count;
            for (int i = 0; i < candidateEdges.Count && remainingVertices > 3; i++)
            {
                EdgeConstraint edge = candidateEdges[i];
                int firstRoot = FindGroupRoot(parents, edge.v1);
                int secondRoot = FindGroupRoot(parents, edge.v2);
                if (firstRoot == secondRoot)
                {
                    continue;
                }

                Vector3 mergedMinimum = Vector3.Min(
                    groupMinimum[firstRoot], groupMinimum[secondRoot]);
                Vector3 mergedMaximum = Vector3.Max(
                    groupMaximum[firstRoot], groupMaximum[secondRoot]);
                if ((mergedMaximum - mergedMinimum).magnitude > maximumClusterSpan)
                {
                    continue;
                }

                int retainedRoot = Mathf.Min(firstRoot, secondRoot);
                int removedRoot = Mathf.Max(firstRoot, secondRoot);
                if (capEndpoint[removedRoot] || !CanMergeGroups(parents, removedRoot, retainedRoot, CutVertices, pairedSlice))
                {
                    int swap = retainedRoot; retainedRoot = removedRoot; removedRoot = swap;
                    if (capEndpoint[removedRoot] || !CanMergeGroups(parents, removedRoot, retainedRoot, CutVertices, pairedSlice))
                        continue;
                }
                parents[removedRoot] = retainedRoot;
                groupMinimum[retainedRoot] = mergedMinimum;
                groupMaximum[retainedRoot] = mergedMaximum;
                remainingVertices--;
                collapsedAny = true;
            }
        }

        if (!collapsedAny)
        {
            return new CutFaceWeldResult(0, 0, 0);
        }

        for (int i = 0; i < vertexCount; i++)
        {
            int root = FindGroupRoot(parents, i);
            if (root == i)
            {
                continue;
            }
            MoveBoundaryPoint(CutVertices[i], CutVertices[root], pairedSlice);
        }

        RemoveCollapsedSurfaceTriangles();
        pairedSlice?.RemoveCollapsedSurfaceTriangles();
        CageBoundary?.FinishCollapses();

        var compactVertices = new List<MeshVertex>(vertexCount);
        var compactSources = new List<CutVertexSource>(vertexCount);
        var rootToCompact = new Dictionary<int, int>();
        int[] oldToCompact = new int[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            int root = FindGroupRoot(parents, i);
            if (!rootToCompact.TryGetValue(root, out int compactIndex))
            {
                compactIndex = compactVertices.Count;
                rootToCompact.Add(root, compactIndex);
                compactVertices.Add(CutVertices[root]);
                compactSources.Add(root < CutVertexSources.Count
                    ? CutVertexSources[root]
                    : default);
            }
            oldToCompact[i] = compactIndex;
        }

        CutFaceWeldResult result = RemapCutConstraints(oldToCompact, out var simplifiedConstraints);

        CutVertices = compactVertices;
        CutVertexSources = compactSources;
        cutVertexLookup?.Invalidate();
        Constraints = simplifiedConstraints;
        return new CutFaceWeldResult(
            result.RemovedDegenerateEdges,
            result.RemovedDuplicateEdges,
            0);
    }

    //GameCapstoneDesign
    internal void SnapSurfaceVertex(MeshVertex removed, MeshVertex retained)
    {
        if (localBoundaryRoots != null) { BoundaryEdits.Move(removed, retained); return; }
        for (int i = 0; i < Vertices.Count; i++)
        {
            MeshVertex vertex = Vertices[i];
            // UV/normal copies share identity; coincident independent surfaces do not.
            if (!CutBoundaryPoint.Same(vertex, removed))
            {
                continue;
            }

            bool moved = !vertex.position.Equals(retained.position) || !vertex.slicePosition.Equals(retained.slicePosition);
            // Identity-only bindings and intentional skinning seams retain their weights.
            if (moved && vertex.boneWeight.Equals(removed.boneWeight))
                vertex.boneWeight = retained.boneWeight;
            if (moved)
                (movedCutRegionVertices ??= new HashSet<int>()).Add(i);
            vertex.position = retained.position;
            vertex.slicePosition = retained.slicePosition;
            vertex.boundaryPoint = retained.boundaryPoint;
            Vertices[i] = vertex;
            if (movedSurfaceVertices == null) movedSurfaceVertices = new HashSet<int>();
            movedSurfaceVertices.Add(i);
        }

        // Committed cap triangles can still reference the cut-vertex buffer.
        // Their remapped positions are affected by the same weld/collapse batch.
        for (int i = 0; i < CutVertices.Count; i++)
        {
            MeshVertex vertex = CutVertices[i];
            if (CutBoundaryPoint.Same(vertex, removed) &&
                (!vertex.position.Equals(retained.position) || !vertex.slicePosition.Equals(retained.slicePosition) ||
                 !vertex.boneWeight.Equals(retained.boneWeight)))
                (movedCutRegionVertices ??= new HashSet<int>()).Add(Vertices.Count + i);
        }

        for (int faceIndex = DeferredCutFaces.Count - 1; faceIndex >= 0; faceIndex--)
        {
            DeferredCutFace face = DeferredCutFaces[faceIndex];
            bool affected = false;
            for (int i = 0; i < face.Vertices.Count; i++)
            {
                MeshVertex vertex = face.Vertices[i];
                if (!CutBoundaryPoint.Same(vertex, removed))
                    continue;
                if ((!vertex.position.Equals(retained.position) || !vertex.slicePosition.Equals(retained.slicePosition)) &&
                    vertex.boneWeight.Equals(removed.boneWeight))
                    vertex.boneWeight = retained.boneWeight;
                vertex.position = retained.position;
                vertex.slicePosition = retained.slicePosition;
                vertex.boundaryPoint = retained.boundaryPoint;
                face.Vertices[i] = vertex;
                affected = true;
            }
            if (!affected) continue;
            face.IsConvex = false;
            for (int i = face.Vertices.Count - 1; i >= 0 && face.Vertices.Count > 1; i--)
                if (CutBoundaryPoint.Same(face.Vertices[i], retained) &&
                    CutBoundaryPoint.Same(face.Vertices[(i + 1) % face.Vertices.Count], retained))
                    face.Vertices.RemoveAt(i);
            if (face.Vertices.Count < 3) DeferredCutFaces.RemoveAt(faceIndex);
        }
    }

    //GameCapstoneDesign
    internal void RemoveCollapsedSurfaceTriangles()
    {
        if (localBoundaryRoots != null) { localBoundaryEdits?.Flush(); return; }
        if (movedCutRegionVertices != null && movedCutRegionVertices.Count > 0)
        {
            List<int> caps = Triangles[CutFaceSubMeshIndex];
            List<TriangleProvenance> regions = TriangleProvenances[CutFaceSubMeshIndex];
            for (int triangle = 0; triangle < regions.Count; triangle++)
                if (movedCutRegionVertices.Contains(caps[triangle * 3]) ||
                    movedCutRegionVertices.Contains(caps[triangle * 3 + 1]) ||
                    movedCutRegionVertices.Contains(caps[triangle * 3 + 2]))
                    regions[triangle] = regions[triangle].InvalidateCutRegion();
            movedCutRegionVertices.Clear();
        }
        if (movedSurfaceVertices == null || movedSurfaceVertices.Count == 0) return;
        for (int subMeshIndex = 0; subMeshIndex < Triangles.Length; subMeshIndex++)
        {
            List<int> triangles = Triangles[subMeshIndex];
            List<TriangleProvenance> provenances = TriangleProvenances[subMeshIndex];
            int writeIndex = 0;
            int writeTriangle = 0;
            for (int readIndex = 0, triangleIndex = 0;
                 readIndex + 2 < triangles.Count;
                 readIndex += 3, triangleIndex++)
            {
                int first = triangles[readIndex];
                int second = triangles[readIndex + 1];
                int third = triangles[readIndex + 2];
                if ((movedSurfaceVertices.Contains(first) || movedSurfaceVertices.Contains(second) ||
                     movedSurfaceVertices.Contains(third)) &&
                    MathUtils.TriangleNormal(GetCombinedVertex(first).slicePosition,
                        GetCombinedVertex(second).slicePosition,
                        GetCombinedVertex(third).slicePosition).Equals(Vector3.zero))
                {
                    continue;
                }

                triangles[writeIndex++] = first;
                triangles[writeIndex++] = second;
                triangles[writeIndex++] = third;
                provenances[writeTriangle++] = provenances[triangleIndex];
            }
            if (writeIndex < triangles.Count)
            {
                triangles.RemoveRange(writeIndex, triangles.Count - writeIndex);
                provenances.RemoveRange(writeTriangle, provenances.Count - writeTriangle);
            }
        }
        movedSurfaceVertices.Clear();
    }

    //GameCapstoneDesign
    private MeshVertex GetCombinedVertex(int index)
    {
        return index < Vertices.Count
            ? Vertices[index]
            : CutVertices[index - Vertices.Count];
    }

    //GameCapstoneDesign
    private void CollapseDegenerateConstraintRepresentatives(
        List<MeshVertex> weldedVertices,
        List<CutVertexSource> weldedSources,
        int[] sourceToWelded,
        IReadOnlyList<EdgeConstraint> constraints, FragmentData pairedSlice)
    {
        int[] parents = new int[weldedVertices.Count];
        var minimum = new Vector3[parents.Length];
        var maximum = new Vector3[parents.Length];
        var sourceMinimum = new Vector3[parents.Length];
        var sourceMaximum = new Vector3[parents.Length];
        var neighbours = new List<int>[parents.Length];
        for (int i = 0; i < parents.Length; i++)
        {
            parents[i] = i;
            minimum[i] = maximum[i] = weldedVertices[i].slicePosition;
            sourceMinimum[i] = sourceMaximum[i] = weldedVertices[i].position;
            neighbours[i] = new List<int>();
        }

        foreach (EdgeConstraint edge in constraints)
        {
            if (edge == null || edge.v1 < 0 || edge.v2 < 0 ||
                edge.v1 >= sourceToWelded.Length || edge.v2 >= sourceToWelded.Length) continue;
            int a = sourceToWelded[edge.v1], b = sourceToWelded[edge.v2];
            if (a == b) continue;
            if (!neighbours[a].Contains(b)) neighbours[a].Add(b);
            if (!neighbours[b].Contains(a)) neighbours[b].Add(a);
        }
        int[] component = new int[parents.Length];
        System.Array.Fill(component, -1);
        var remaining = new List<int>();
        var closed = new List<bool>();
        for (int i = 0; i < parents.Length; i++)
        {
            if (component[i] >= 0) continue;
            int id = remaining.Count, count = 0;
            bool degreeTwo = true;
            var queue = new Queue<int>(); queue.Enqueue(i); component[i] = id;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue(); count++;
                degreeTwo &= neighbours[current].Count == 2;
                foreach (int next in neighbours[current])
                    if (component[next] < 0) { component[next] = id; queue.Enqueue(next); }
            }
            remaining.Add(count); closed.Add(degreeTwo);
        }

        float epsilonSqr = CutVertexWeldEpsilon * CutVertexWeldEpsilon;
        bool mergedAny = false;
        for (int i = 0; i < constraints.Count; i++)
        {
            EdgeConstraint edge = constraints[i];
            if (object.ReferenceEquals(edge, null) ||
                edge.v1 < 0 || edge.v1 >= sourceToWelded.Length ||
                edge.v2 < 0 || edge.v2 >= sourceToWelded.Length)
            {
                continue;
            }

            int first = FindGroupRoot(parents, sourceToWelded[edge.v1]);
            int second = FindGroupRoot(parents, sourceToWelded[edge.v2]);
            int id = component[first];
            if (first == second || (closed[id] && remaining[id] <= 3)) continue;
            Vector3 mergedMinimum = Vector3.Min(minimum[first], minimum[second]);
            Vector3 mergedMaximum = Vector3.Max(maximum[first], maximum[second]);
            Vector3 mergedSourceMinimum = Vector3.Min(sourceMinimum[first], sourceMinimum[second]);
            Vector3 mergedSourceMaximum = Vector3.Max(sourceMaximum[first], sourceMaximum[second]);
            if (first != second &&
                (mergedMaximum - mergedMinimum).sqrMagnitude <= epsilonSqr &&
                (mergedSourceMaximum - mergedSourceMinimum).sqrMagnitude <= epsilonSqr)
            {
                if (!CanMergeGroups(parents, second, first, weldedVertices, pairedSlice))
                {
                    int swap = first; first = second; second = swap;
                    if (!CanMergeGroups(parents, second, first, weldedVertices, pairedSlice)) continue;
                }
                parents[second] = first;
                minimum[first] = mergedMinimum; maximum[first] = mergedMaximum;
                sourceMinimum[first] = mergedSourceMinimum; sourceMaximum[first] = mergedSourceMaximum;
                remaining[id]--; mergedAny = true;
            }
        }

        if (!mergedAny)
        {
            return;
        }

        var compactVertices = new List<MeshVertex>(weldedVertices.Count);
        var compactSources = new List<CutVertexSource>(weldedSources.Count);
        var rootToCompact = new Dictionary<int, int>();
        int[] weldedToCompact = new int[weldedVertices.Count];
        for (int i = 0; i < weldedVertices.Count; i++)
        {
            int root = FindGroupRoot(parents, i);
            if (!rootToCompact.TryGetValue(root, out int compactIndex))
            {
                compactIndex = compactVertices.Count;
                rootToCompact.Add(root, compactIndex);
                compactVertices.Add(weldedVertices[root]);
                compactSources.Add(weldedSources[root]);
            }
            weldedToCompact[i] = compactIndex;
        }

        for (int i = 0; i < sourceToWelded.Length; i++)
        {
            sourceToWelded[i] = weldedToCompact[sourceToWelded[i]];
        }

        weldedVertices.Clear();
        weldedVertices.AddRange(compactVertices);
        weldedSources.Clear();
        weldedSources.AddRange(compactSources);
    }

    //GameCapstoneDesign
    private static int FindGroupRoot(int[] parents, int index)
    {
        int root = index;
        while (parents[root] != root)
        {
            root = parents[root];
        }

        while (parents[index] != index)
        {
            int next = parents[index];
            parents[index] = root;
            index = next;
        }
        return root;
    }

    /// <summary>
    /// Gets the triangles for the specified sub mesh
    /// </summary>
    /// <param name="subMeshIndex">The index of the submesh</param>
    /// <returns></returns>
    public int[] GetTriangles(int subMeshIndex)
    {
        ValidateSubMeshIndex(subMeshIndex);
        return this.Triangles[subMeshIndex].ToArray();
    }

    //GameCapstoneDesign
    public int[] GetTriangles(SlicedMeshSubmesh subMesh)
    {
        return GetTriangles(ResolveSubMeshIndex(subMesh));
    }

    //GameCapstoneDesign
    private int ResolveSubMeshIndex(SlicedMeshSubmesh subMesh)
    {
        return subMesh == SlicedMeshSubmesh.CutFace
            ? CutFaceSubMeshIndex
            : 0;
    }

    //GameCapstoneDesign
    private void ValidateSubMeshIndex(int subMeshIndex)
    {
        if (subMeshIndex < 0 || subMeshIndex >= Triangles.Length)
        {
            throw new System.ArgumentOutOfRangeException(nameof(subMeshIndex));
        }
    }

    /// <summary>
    /// Calculates the bounds of the mesh data
    /// </summary>
    public void CalculateBounds()
    {
        float vertexCount = (float)Vertices.Count;
        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        // The cut face does not modify the extents of the object, so we only need to
        // loop through the original vertices to determine the bounds
        foreach(MeshVertex vertex in Vertices)
        {
            if (vertex.position.x < min.x) min.x = vertex.position.x;
            if (vertex.position.y < min.y) min.y = vertex.position.y;
            if (vertex.position.z < min.z) min.z = vertex.position.z;
            if (vertex.position.x > max.x) max.x = vertex.position.x;
            if (vertex.position.y > max.y) max.y = vertex.position.y;
            if (vertex.position.z > max.z) max.z = vertex.position.z;
        }

        this.Bounds = new Bounds((max + min) / 2f, max - min);
    }

    /// <summary>
    /// Maps referenced vertices in their existing source order.
    /// </summary>
    /// <returns>Compact vertex indices; unreferenced entries remain -1.</returns>
    internal int[] BuildReferencedVertexMap(out int referencedCount)
    {
        int sourceVertexCount = vertexCount;
        var vertexMap = new int[sourceVertexCount];
        System.Array.Fill(vertexMap, -1);
        for (int subMeshIndex = 0; subMeshIndex < Triangles.Length; subMeshIndex++)
        {
            List<int> triangles = Triangles[subMeshIndex];
            for (int index = 0; index < triangles.Count; index++)
            {
                int vertexIndex = triangles[index];
                if (vertexIndex >= 0 && vertexIndex < sourceVertexCount)
                {
                    vertexMap[vertexIndex] = 0;
                }
            }
        }

        referencedCount = 0;
        for (int i = 0; i < vertexMap.Length; i++)
        {
            if (vertexMap[i] >= 0) vertexMap[i] = referencedCount++;
        }
        return vertexMap;
    }

    // Shared by ToMesh and direct body assembly. Preserve ascending source
    // index order, render seams, and every material slot without an interim Mesh.
    internal void AppendMeshData(int[] vertexMap, List<Vector3> positions,
        List<Vector3> normals, List<Vector2> uv, List<Vector4> tangents,
        List<BoneWeight> boneWeights, List<int>[] outputTriangles)
    {
        int vertexOffset = positions.Count;
        for (int i = 0; i < vertexMap.Length; i++)
        {
            if (vertexMap[i] < 0) continue;
            MeshVertex vertex = GetCombinedVertex(i);
            positions.Add(vertex.position);
            normals.Add(vertex.normal);
            uv.Add(vertex.uv);
            tangents?.Add(HasTangents ? vertex.tangent : new Vector4(1, 0, 0, 1));
            boneWeights?.Add(BindPoses.Length > 0 ? vertex.boneWeight : default);
        }
        for (int sm = 0; sm < Triangles.Length; sm++)
        {
            List<int> target = outputTriangles[Mathf.Min(sm, outputTriangles.Length - 1)];
            foreach (int index in Triangles[sm])
                target.Add(index >= 0 && index < vertexMap.Length && vertexMap[index] >= 0
                    ? vertexOffset + vertexMap[index] : -1);
        }
    }

    /// <summary>Converts referenced geometry and its attributes into a mesh.</summary>
    public Mesh ToMesh()
    {
        int[] vertexMap = BuildReferencedVertexMap(out int referencedCount);
        var positions = new List<Vector3>(referencedCount);
        var normals = new List<Vector3>(referencedCount);
        var uv = new List<Vector2>(referencedCount);
        var tangents = HasTangents ? new List<Vector4>(referencedCount) : null;
        var boneWeights = BindPoses.Length > 0 ? new List<BoneWeight>(referencedCount) : null;
        var triangles = new List<int>[Triangles.Length];
        for (int i = 0; i < triangles.Length; i++) triangles[i] = new List<int>(Triangles[i].Count);
        AppendMeshData(vertexMap, positions, normals, uv, tangents, boneWeights, triangles);
        var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(positions);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        //GameCapstoneDesign
        if (HasTangents)
        {
            mesh.SetTangents(tangents);
        }

        if (BindPoses.Length > 0)
        {
            mesh.bindposes = BindPoses;
            mesh.boneWeights = boneWeights.ToArray();
        }

        mesh.subMeshCount = Triangles.Length;
        for(int i = 0; i < Triangles.Length; i++)
        {
            mesh.SetTriangles(triangles[i], i, false);
        }
        
        mesh.RecalculateBounds();
        
        return mesh;
    }
}
