using System.Collections.Generic;
using UnityEngine;

// A cage-local planar face. It has no internal diagonals until the cage is complete.
internal sealed class DeferredCutFace
{
    internal readonly List<MeshVertex> Vertices;
    internal readonly Vector3 Normal;
    internal readonly Plane Plane;
    internal readonly TriangleProvenance Provenance;
    internal readonly bool IsRecoveredOpenPath;
    internal bool IsConvex;

    internal DeferredCutFace(List<MeshVertex> vertices, Vector3 normal,
        TriangleProvenance provenance, bool recovered, Plane? plane = null, bool convex = false)
    {
        Vertices = vertices;
        Normal = normal;
        Plane = plane ?? new Plane(normal, vertices[0].slicePosition);
        Provenance = provenance;
        IsRecoveredOpenPath = recovered;
        IsConvex = convex;
    }
}

public static partial class MeshSlicer
{
    // A cage shares only its actual cut rims with previously separated outside
    // pieces. Publish cage events immediately and grid events only on acceptance;
    // the reconciler can then copy conforming surfaces and final detached caps.
    internal sealed class CageBoundaryContext
    {
        private sealed class SavedRim
        {
            internal FragmentData Mesh;
            internal readonly Dictionary<(int first, int second), BoundaryEdge> Edges =
                new Dictionary<(int, int), BoundaryEdge>();
            internal readonly Dictionary<(int first, int second), List<(int subMesh, int offset)>> Triangles =
                new Dictionary<(int, int), List<(int, int)>>();
        }

        private sealed class BoundaryEdge
        {
            internal SavedRim Rim;
            internal int First, Second;
        }

        private readonly struct BoundaryEdgeKey : System.IEquatable<BoundaryEdgeKey>
        {
            private readonly CutBoundaryPoint first, second;
            internal BoundaryEdgeKey(MeshVertex a, MeshVertex b)
            { first = a.boundaryPoint.Root; second = b.boundaryPoint.Root; }
            public bool Equals(BoundaryEdgeKey other) =>
                (first == other.first && second == other.second) || (first == other.second && second == other.first);
            public override bool Equals(object value) => value is BoundaryEdgeKey key && Equals(key);
            public override int GetHashCode() => first.GetHashCode() ^ second.GetHashCode();
        }
        private readonly List<SavedRim> rims = new List<SavedRim>();
        private readonly HashSet<FragmentData> moved = new HashSet<FragmentData>();
        private readonly List<BoneInfluence> influences = new List<BoneInfluence>(8);
        private readonly Dictionary<CutBoundaryPoint, List<BoundaryEdge>> boundaryEdges =
            new Dictionary<CutBoundaryPoint, List<BoundaryEdge>>();
        private readonly List<BoundaryEdge> legacyEdges = new List<BoundaryEdge>();
        private int indexedRevision = -1;
        private int attemptRevision;
        private bool boundaryIndexDirty;
        private Dictionary<CutBoundaryPoint, CutBoundaryPoint> attemptPoints;
        private List<(MeshVertex first, MeshVertex second, MeshVertex point, double parameter, bool split)> pendingChanges;

        internal void PrepareForGrid()
        {
            foreach (SavedRim rim in rims)
            {
                // Pose clipping is complete. All subsequent grid events use
                // source coordinates; the saved render attributes stay intact.
                rim.Mesh.ResetSlicePositionsToSource();
                rim.Mesh.DeferredCutFaces.Clear();
            }
        }

        internal FragmentData BeginGridSlice(FragmentData source)
        {
            attemptRevision = CutBoundaryPoint.Revision;
            pendingChanges = new List<(MeshVertex, MeshVertex, MeshVertex, double, bool)>();
            attemptPoints = new Dictionary<CutBoundaryPoint, CutBoundaryPoint>();
            var copies = new Dictionary<CutBoundaryPoint, CutBoundaryPoint>();
            var input = new FragmentData(0, 0, source.BindPoses, source.HasTangents, source.OriginalSubMeshCount)
            {
                Triangles = source.Triangles, TriangleProvenances = source.TriangleProvenances,
                CutRegionCommit = source.CutRegionCommit, BoundaryFeatures = source.BoundaryFeatures,
                CageBoundary = this
            };
            // SliceInternal only reads the input triangle buffers. Copy the
            // vertex identities so a rejected weld cannot merge saved body roots.
            foreach (MeshVertex vertex in source.Vertices) input.Vertices.Add(Copy(vertex));
            foreach (MeshVertex vertex in source.CutVertices) input.CutVertices.Add(Copy(vertex));
            foreach (CutVertexSource origin in source.CutVertexSources)
                input.CutVertexSources.Add(origin.RemapBoundaryPoints(Fork));
            foreach (DeferredCutFace face in source.DeferredCutFaces)
                input.DeferredCutFaces.Add(new DeferredCutFace(face.Vertices.ConvertAll(Copy), face.Normal,
                    face.Provenance, face.IsRecoveredOpenPath, face.Plane, face.IsConvex));
            return input;

            CutBoundaryPoint Fork(CutBoundaryPoint point)
            {
                if (point == null) return null;
                point = point.Root;
                if (!copies.TryGetValue(point, out var copy))
                { copies.Add(point, copy = new CutBoundaryPoint()); attemptPoints.Add(copy, point); }
                return copy;
            }
            MeshVertex Copy(MeshVertex vertex)
            {
                vertex.boundaryPoint = Fork(vertex.boundaryPoint);
                vertex.boundarySource = vertex.boundarySource.RemapBoundaryPoints(Fork);
                return vertex;
            }
        }

        internal void EndGridSlice(FragmentData top, FragmentData bottom, bool accepted)
        {
            var changes = pendingChanges;
            // Until replay, all attempt merges affect forked identities only.
            // A previously current, clean rim index is still current. Do not
            // acknowledge older changes or any committed merge replayed below.
            if (changes != null && !boundaryIndexDirty && moved.Count == 0 && indexedRevision == attemptRevision)
                indexedRevision = CutBoundaryPoint.Revision;
            pendingChanges = null;
            if (accepted)
            {
                Restore(top); Restore(bottom);
                foreach (var change in changes)
                {
                    MeshVertex first = RestoreVertex(change.first), second = RestoreVertex(change.second);
                    if (change.split) SplitEdge(first, second, RestoreVertex(change.point), change.parameter);
                    else
                    {
                        // Select moved rim users before their identities become aliases.
                        // Coincident identity-only bindings must not overwrite skinning seams.
                        if (!first.position.Equals(second.position) || !first.slicePosition.Equals(second.slicePosition))
                            CollapseVertex(first, second);
                        first.boundaryPoint?.MergeInto(second.boundaryPoint);
                    }
                }
                // Publish identity-only bindings too, after replaying the
                // generated splits/moves in their original order.
                var identities = new List<CutBoundaryPoint>(attemptPoints.Keys);
                for (int i = 0; i < identities.Count; i++)
                {
                    CutBoundaryPoint root = identities[i].Root;
                    if (!attemptPoints.ContainsKey(root))
                    { RestorePoint(root); identities.Add(root); }
                    attemptPoints[identities[i]].MergeInto(attemptPoints[root]);
                }
                FinishCollapses();
            }
            attemptPoints = null;

            void Restore(FragmentData mesh)
            {
                for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] = RestoreVertex(mesh.Vertices[i]);
                for (int i = 0; i < mesh.CutVertices.Count; i++) mesh.CutVertices[i] = RestoreVertex(mesh.CutVertices[i]);
                for (int i = 0; i < mesh.CutVertexSources.Count; i++)
                    mesh.CutVertexSources[i] = mesh.CutVertexSources[i].RemapBoundaryPoints(RestorePoint);
                foreach (DeferredCutFace face in mesh.DeferredCutFaces)
                    for (int i = 0; i < face.Vertices.Count; i++) face.Vertices[i] = RestoreVertex(face.Vertices[i]);
            }
        }

        private CutBoundaryPoint RestorePoint(CutBoundaryPoint point)
        {
            if (point == null) return null;
            if (!attemptPoints.TryGetValue(point, out var original))
                attemptPoints.Add(point, original = new CutBoundaryPoint());
            return original;
        }

        private MeshVertex RestoreVertex(MeshVertex vertex)
        {
            vertex.boundaryPoint = RestorePoint(vertex.boundaryPoint);
            vertex.boundarySource = vertex.boundarySource.RemapBoundaryPoints(RestorePoint);
            return vertex;
        }

        internal void PreserveOutside(FragmentData mesh)
        {
            if (mesh.Constraints.Count == 0) return;
            EnsureBoundaryIndex();
            var rim = new SavedRim { Mesh = mesh };
            // Use the current cut graph, rather than searching arbitrary nearby
            // surfaces. Render copies retain their separate normals and UVs.
            var firstByRoot = new Dictionary<CutBoundaryPoint, int>();
            var unidentified = new List<int>();
            for (int i = 0; i < mesh.CutVertices.Count; i++)
            {
                CutBoundaryPoint point = mesh.CutVertices[i].boundaryPoint;
                if (point == null) unidentified.Add(i);
                else if (!firstByRoot.ContainsKey(point.Root)) firstByRoot.Add(point.Root, i);
            }
            var cutMap = new int[mesh.Vertices.Count];
            for (int i = 0; i < cutMap.Length; i++)
            {
                MeshVertex vertex = mesh.Vertices[i];
                int first = -1;
                if (vertex.boundaryPoint != null)
                {
                    if (firstByRoot.TryGetValue(vertex.boundaryPoint.Root, out int identified)) first = identified;
                    // SamePoint uses its original geometric predicate when either
                    // endpoint has no identity. An earlier legacy match still wins.
                    foreach (int j in unidentified)
                    {
                        if (first >= 0 && j >= first) break;
                        if (SamePoint(vertex, mesh.CutVertices[j])) { first = j; break; }
                    }
                }
                else
                    for (int j = 0; j < mesh.CutVertices.Count; j++)
                        if (SamePoint(vertex, mesh.CutVertices[j])) { first = j; break; }
                cutMap[i] = first;
            }
            var cutEdges = new HashSet<(int, int)>();
            foreach (EdgeConstraint e in mesh.Constraints)
                cutEdges.Add(e.v1 < e.v2 ? (e.v1, e.v2) : (e.v2, e.v1));
            for (int sm = 0; sm < mesh.Triangles.Length; sm++)
            {
                List<int> triangles = mesh.Triangles[sm];
                for (int i = 0; i + 2 < triangles.Count; i += 3)
                {
                    UpdateTriangleReferences(rim, sm, i, true);
                    for (int j = 0; j < 3; j++)
                    {
                        int a = triangles[i + j], b = triangles[i + (j + 1) % 3];
                        int ca = cutMap[a], cb = cutMap[b];
                        if (ca < 0 || cb < 0 || ca == cb ||
                            !cutEdges.Contains(ca < cb ? (ca, cb) : (cb, ca))) continue;
                        AddBoundaryEdge(rim, a, b);
                    }
                }
            }
            if (rim.Edges.Count > 0) rims.Add(rim);
        }

        internal void SplitEdge(MeshVertex first, MeshVertex second, MeshVertex point, double parameter = double.NaN)
        {
            if (pendingChanges != null)
            { pendingChanges.Add((first, second, point, parameter, true)); return; }
            if (SamePoint(first, point) || SamePoint(second, point)) return;
            EnsureBoundaryIndex();
            var matches = new List<BoundaryEdge>();
            bool identified = first.boundaryPoint != null && second.boundaryPoint != null;
            if (identified)
            {
                if (boundaryEdges.TryGetValue(first.boundaryPoint.Root, out var edges))
                    foreach (BoundaryEdge edge in edges)
                        if (Matches(edge, first, second)) matches.Add(edge);
                foreach (BoundaryEdge edge in legacyEdges)
                    if (Matches(edge, first, second)) matches.Add(edge);
            }
            else
                foreach (SavedRim rim in rims)
                    foreach (BoundaryEdge edge in rim.Edges.Values)
                        if (Matches(edge, first, second)) matches.Add(edge);
            if (matches.Count == 0) return;
            var byRim = new Dictionary<SavedRim, List<BoundaryEdge>>();
            foreach (BoundaryEdge edge in matches)
            {
                if (!byRim.TryGetValue(edge.Rim, out var edges)) byRim.Add(edge.Rim, edges = new List<BoundaryEdge>());
                edges.Add(edge);
            }
            foreach (var group in byRim)
            {
                SavedRim rim = group.Key;
                FragmentData mesh = rim.Mesh;
                var affected = new HashSet<(int subMesh, int offset)>();
                bool legacy = !identified;
                foreach (BoundaryEdge edge in group.Value)
                {
                    legacy |= mesh.Vertices[edge.First].boundaryPoint == null || mesh.Vertices[edge.Second].boundaryPoint == null;
                    if (rim.Triangles.TryGetValue(RenderEdge(edge.First, edge.Second), out var references))
                        foreach (var reference in references) affected.Add(reference);
                }
                // Legacy callers without boundary identities retain their original
                // matching policy, but can still reuse the triangle adjacency.
                if (legacy)
                    foreach (var edge in rim.Triangles)
                        if (SameEdge(mesh.Vertices[edge.Key.first], mesh.Vertices[edge.Key.second], first, second))
                            foreach (var reference in edge.Value) affected.Add(reference);
                var ordered = new List<(int subMesh, int offset)>(affected);
                ordered.Sort((a, b) => a.subMesh != b.subMesh ? a.subMesh.CompareTo(b.subMesh) : a.offset.CompareTo(b.offset));
                var children = new List<(int, int)>();
                // One split event and one saved mesh: reuse by render indices,
                // not boundary identity, so UV/normal/skinning seams stay separate.
                var splitVertices = new Dictionary<(int, int), (int index, double parameter, bool preservesRegion)>();
                foreach (var reference in ordered)
                {
                    int sm = reference.subMesh, offset = reference.offset;
                    List<int> triangles = mesh.Triangles[sm];
                    for (int edge = 0; edge < 3; edge++)
                    {
                        int a = triangles[offset + edge], b = triangles[offset + (edge + 1) % 3];
                        int c = triangles[offset + (edge + 2) % 3];
                        MeshVertex va = mesh.Vertices[a], vb = mesh.Vertices[b];
                        if (!SameEdge(va, vb, first, second)) continue;
                        var key = a < b ? (a, b) : (b, a);
                        if (!splitVertices.TryGetValue(key, out var split))
                        {
                            double fraction = parameter;
                            if (double.IsNaN(fraction))
                            {
                                Vector3 direction = vb.slicePosition - va.slicePosition;
                                fraction = Mathf.Clamp01(Vector3.Dot(point.slicePosition - va.slicePosition, direction) /
                                    direction.sqrMagnitude);
                            }
                            else if (!SamePoint(va, first)) fraction = 1d - fraction;
                            float t = (float)fraction;
                            var vertex = new MeshVertex(point.position, point.slicePosition,
                                Vector3.LerpUnclamped(va.normal, vb.normal, t).normalized,
                                Vector2.LerpUnclamped(va.uv, vb.uv, t),
                                InterpolateTangent(va.tangent, vb.tangent, t),
                                InterpolateBoneWeight(va.boneWeight, vb.boneWeight, t, influences));
                            vertex.boundaryPoint = point.boundaryPoint;
                            vertex.boundarySource = point.boundarySource;
                            int inserted = mesh.Vertices.Count;
                            mesh.Vertices.Add(vertex);
                            split = (inserted, a == key.Item1 ? fraction : 1d - fraction,
                                point.position.Equals(MathUtils.InterpolatePoint(va.position, vb.position, fraction)));
                            splitVertices.Add(key, split);
                            children.Add((a, inserted)); children.Add((inserted, b));
                        }
                        TriangleProvenance provenance = mesh.GetTriangleProvenance(sm, offset / 3);
                        provenance = provenance.ReorderCutRegion(edge, (edge + 1) % 3, (edge + 2) % 3);
                        CutRegionPoint region = CutRegionPoint.Lerp(provenance.Region0, provenance.Region1,
                            a == key.Item1 ? split.parameter : 1d - split.parameter);
                        UpdateTriangleReferences(rim, sm, offset, false);
                        triangles[offset] = a;
                        triangles[offset + 1] = split.index;
                        triangles[offset + 2] = c;
                        mesh.TriangleProvenances[sm][offset / 3] = provenance.SubdivideCutRegion(
                            provenance.Region0, region, provenance.Region2, mesh.CutRegionCommit, split.preservesRegion);
                        int appended = triangles.Count;
                        mesh.AddTriangle(split.index, b, c, sm, provenance.SubdivideCutRegion(
                            region, provenance.Region1, provenance.Region2, mesh.CutRegionCommit, split.preservesRegion));
                        UpdateTriangleReferences(rim, sm, offset, true);
                        UpdateTriangleReferences(rim, sm, appended, true);
                        break;
                    }
                }
                foreach (BoundaryEdge edge in group.Value) RemoveBoundaryEdge(edge);
                foreach (var edge in children) AddBoundaryEdge(rim, edge.Item1, edge.Item2);
            }
        }

        private static (int first, int second) RenderEdge(int a, int b) => a < b ? (a, b) : (b, a);

        private static void UpdateTriangleReferences(SavedRim rim, int sm, int offset, bool add)
        {
            List<int> triangles = rim.Mesh.Triangles[sm];
            for (int i = 0; i < 3; i++)
            {
                var key = RenderEdge(triangles[offset + i], triangles[offset + (i + 1) % 3]);
                if (!rim.Triangles.TryGetValue(key, out var references))
                {
                    if (!add) continue;
                    rim.Triangles.Add(key, references = new List<(int, int)>(2));
                }
                var reference = (sm, offset);
                if (add) { if (!references.Contains(reference)) references.Add(reference); }
                else
                {
                    references.Remove(reference);
                    if (references.Count == 0) rim.Triangles.Remove(key);
                }
            }
        }

        private static bool Matches(BoundaryEdge edge, MeshVertex first, MeshVertex second) =>
            SameEdge(edge.Rim.Mesh.Vertices[edge.First], edge.Rim.Mesh.Vertices[edge.Second], first, second);

        private void AddBoundaryEdge(SavedRim rim, int a, int b)
        {
            var key = RenderEdge(a, b);
            if (rim.Edges.ContainsKey(key)) return;
            var edge = new BoundaryEdge { Rim = rim, First = key.first, Second = key.second };
            rim.Edges.Add(key, edge);
            MeshVertex first = rim.Mesh.Vertices[edge.First], second = rim.Mesh.Vertices[edge.Second];
            if (first.boundaryPoint == null || second.boundaryPoint == null) legacyEdges.Add(edge);
            else
            {
                IndexBoundaryPoint(first.boundaryPoint.Root, edge, true);
                if (first.boundaryPoint.Root != second.boundaryPoint.Root)
                    IndexBoundaryPoint(second.boundaryPoint.Root, edge, true);
            }
        }

        private void RemoveBoundaryEdge(BoundaryEdge edge)
        {
            edge.Rim.Edges.Remove(RenderEdge(edge.First, edge.Second));
            MeshVertex first = edge.Rim.Mesh.Vertices[edge.First], second = edge.Rim.Mesh.Vertices[edge.Second];
            if (first.boundaryPoint == null || second.boundaryPoint == null) legacyEdges.Remove(edge);
            else
            {
                IndexBoundaryPoint(first.boundaryPoint.Root, edge, false);
                if (first.boundaryPoint.Root != second.boundaryPoint.Root)
                    IndexBoundaryPoint(second.boundaryPoint.Root, edge, false);
            }
        }

        private void IndexBoundaryPoint(CutBoundaryPoint point, BoundaryEdge edge, bool add)
        {
            if (!boundaryEdges.TryGetValue(point, out var edges))
            {
                if (!add) return;
                boundaryEdges.Add(point, edges = new List<BoundaryEdge>());
            }
            if (add) edges.Add(edge);
            else
            {
                edges.Remove(edge);
                if (edges.Count == 0) boundaryEdges.Remove(point);
            }
        }

        private void EnsureBoundaryIndex()
        {
            if (!boundaryIndexDirty && indexedRevision == CutBoundaryPoint.Revision) return;
            boundaryEdges.Clear(); legacyEdges.Clear();
            foreach (SavedRim rim in rims)
            {
                var identities = new HashSet<BoundaryEdgeKey>();
                var previous = new List<BoundaryEdge>(rim.Edges.Values);
                var legacy = new List<BoundaryEdge>();
                foreach (BoundaryEdge edge in previous)
                {
                    MeshVertex a = rim.Mesh.Vertices[edge.First], b = rim.Mesh.Vertices[edge.Second];
                    if (a.boundaryPoint != null && b.boundaryPoint != null) identities.Add(new BoundaryEdgeKey(a, b));
                    else legacy.Add(edge);
                }
                rim.Edges.Clear();
                // A collapse may delete the triangle carrying a rim render edge.
                // Its geometric alias in a surviving triangle must inherit that rim.
                foreach (var key in rim.Triangles.Keys)
                {
                    MeshVertex a = rim.Mesh.Vertices[key.first], b = rim.Mesh.Vertices[key.second];
                    bool match = a.boundaryPoint != null && b.boundaryPoint != null && identities.Contains(new BoundaryEdgeKey(a, b));
                    if (!match)
                        foreach (BoundaryEdge edge in a.boundaryPoint == null || b.boundaryPoint == null ? previous : legacy)
                            if (Matches(edge, a, b)) { match = true; break; }
                    if (match) AddBoundaryEdge(rim, key.first, key.second);
                }
            }
            indexedRevision = CutBoundaryPoint.Revision;
            boundaryIndexDirty = false;
        }

        internal void CollapseVertex(MeshVertex removed, MeshVertex retained)
        {
            if (pendingChanges != null)
            { pendingChanges.Add((removed, retained, default, 0d, false)); return; }
            EnsureBoundaryIndex();
            var affected = new HashSet<FragmentData>();
            if (removed.boundaryPoint != null)
            {
                if (boundaryEdges.TryGetValue(removed.boundaryPoint.Root, out var edges))
                    foreach (BoundaryEdge edge in edges) affected.Add(edge.Rim.Mesh);
                foreach (BoundaryEdge edge in legacyEdges)
                    if (SamePoint(edge.Rim.Mesh.Vertices[edge.First], removed) ||
                        SamePoint(edge.Rim.Mesh.Vertices[edge.Second], removed)) affected.Add(edge.Rim.Mesh);
            }
            else
                foreach (SavedRim rim in rims)
                    foreach (BoundaryEdge edge in rim.Edges.Values)
                        if (SamePoint(rim.Mesh.Vertices[edge.First], removed) ||
                            SamePoint(rim.Mesh.Vertices[edge.Second], removed)) { affected.Add(rim.Mesh); break; }
            foreach (FragmentData mesh in affected)
            {
                mesh.SnapSurfaceVertex(removed, retained);
                moved.Add(mesh);
            }
        }

        internal bool CanMoveVertex(MeshVertex removed, MeshVertex retained)
        {
            if (pendingChanges != null)
            {
                // A read-only query must not publish aliases from this attempt.
                if (removed.boundaryPoint != null && attemptPoints.TryGetValue(removed.boundaryPoint, out var original))
                    removed.boundaryPoint = original;
                if (retained.boundaryPoint != null && attemptPoints.TryGetValue(retained.boundaryPoint, out original))
                    retained.boundaryPoint = original;
            }
            foreach (SavedRim rim in rims)
                if (!rim.Mesh.CanMoveBoundaryPoint(removed, retained)) return false;
            return true;
        }

        internal void FinishCollapses()
        {
            if (pendingChanges != null) return;
            foreach (FragmentData mesh in moved) mesh.RemoveCollapsedSurfaceTriangles();
            foreach (SavedRim rim in rims)
                if (moved.Contains(rim.Mesh))
                {
                    rim.Triangles.Clear();
                    for (int sm = 0; sm < rim.Mesh.Triangles.Length; sm++)
                        for (int offset = 0; offset + 2 < rim.Mesh.Triangles[sm].Count; offset += 3)
                            UpdateTriangleReferences(rim, sm, offset, true);
                    boundaryIndexDirty = true;
                }
            moved.Clear();
            EnsureBoundaryIndex();
        }

        internal void Complete()
        {
            foreach (SavedRim rim in rims) rim.Mesh.CageBoundary = null;
            rims.Clear();
            boundaryEdges.Clear(); legacyEdges.Clear(); moved.Clear();
        }

        private static bool SamePoint(MeshVertex a, MeshVertex b)
        {
            if (a.boundaryPoint != null && b.boundaryPoint != null)
                return CutBoundaryPoint.Same(a, b);
            return CutVertexSource.SameIntersection(a, a.boundarySource, b, b.boundarySource);
        }

        private static bool SameEdge(MeshVertex a, MeshVertex b, MeshVertex first, MeshVertex second)
        {
            return (SamePoint(a, first) && SamePoint(b, second)) ||
                (SamePoint(a, second) && SamePoint(b, first));
        }
    }

    private static void StoreDeferredCutFace(FragmentData top, FragmentData bottom,
        CutBoundaryLoop loop, Vector3 normal, int operation, int plane, int pair, int loopId)
    {
        if (!CutBoundaryLoopExtractor.TryOrderClosedLoop(loop, out List<int> ordered))
            return;

        var vertices = new List<MeshVertex>(ordered.Count);
        foreach (int local in ordered)
            vertices.Add(top.CutVertices[loop.GlobalVertexIndices[local]]);
        bool convex = OrientPolygon(vertices, normal, loop.IsSimpleBoundary);
        top.DeferredCutFaces.Add(new DeferredCutFace(vertices, normal,
            TriangleProvenance.Cut(operation, plane, pair, loopId, -1, FragmentSliceSide.Top),
            loop.IsRecoveredOpenPath, convex: convex));

        var opposite = new List<MeshVertex>(vertices);
        opposite.Reverse();
        bottom.DeferredCutFaces.Add(new DeferredCutFace(opposite, -normal,
            TriangleProvenance.Cut(operation, plane, pair, loopId, -1, FragmentSliceSide.Bottom),
            loop.IsRecoveredOpenPath, convex: convex));
    }

    private static bool OrientPolygon(List<MeshVertex> vertices, Vector3 normal, bool checkConvex = false)
    {
        Vector3 area = Vector3.zero;
        Vector3 origin = vertices[0].slicePosition;
        for (int i = 0; i < vertices.Count; i++)
            area += Vector3.Cross(vertices[i].slicePosition - origin,
                vertices[(i + 1) % vertices.Count].slicePosition - origin);
        if (Vector3.Dot(area, normal) < 0f) vertices.Reverse();
        if (!checkConvex) return false;
        GetCapBasis(normal, out Vector3 tangent, out Vector3 bitangent);
        (double x, double y) Project(int index) =>
            (MathUtils.ProjectRelative(vertices[index].slicePosition, origin, tangent),
             MathUtils.ProjectRelative(vertices[index].slicePosition, origin, bitangent));
        int sign = 0;
        var first = Project(0); var second = Project(1);
        var a = first; var b = second;
        for (int i = 0; i < vertices.Count; i++)
        {
            int next = (i + 2) % vertices.Count;
            var c = next == 0 ? first : next == 1 ? second : Project(next);
            int turn = CapOrientation(a, b, c);
            a = b; b = c;
            if (turn == 0) continue;
            if (sign != 0 && sign != turn) return false;
            sign = turn;
        }
        return sign != 0;
    }

    private static void ClipDeferredCutFaces(FragmentData source, FragmentData top,
        FragmentData bottom, MathUtils.PlaneEquation plane, int planeId,
        CutBoundaryDiagnostics diagnostics, OnPlaneEdgeIncidences onPlaneEdges, bool consumeIntermediate)
    {
        foreach (DeferredCutFace face in source.DeferredCutFaces)
            ClipDeferredCutFace(face, top, bottom, plane, planeId, diagnostics, onPlaneEdges, consumeIntermediate);
        if (consumeIntermediate) source.DeferredCutFaces.Clear();
    }

    private static void ClipDeferredCutFace(DeferredCutFace face, FragmentData top,
        FragmentData bottom, MathUtils.PlaneEquation plane, int planeId,
        CutBoundaryDiagnostics diagnostics, OnPlaneEdgeIncidences onPlaneEdges, bool consumeIntermediate)
    {
        var nodes = face.Vertices;
        var distances = new double[nodes.Count];
        bool above = false, below = false, onPlane = false;
        int crossings = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            distances[i] = plane.SignedDistance(nodes[i].slicePosition);
            PlaneSide side = ClassifyPoint(distances[i]);
            if (i > 0 && side != ClassifyPoint(distances[i - 1])) crossings++;
            above |= side == PlaneSide.Above;
            below |= side == PlaneSide.Below;
            onPlane |= side == PlaneSide.OnPlane;
        }
        if (nodes.Count > 1 && ClassifyPoint(distances[0]) != ClassifyPoint(distances[nodes.Count - 1])) crossings++;
        if (nodes.Count >= 3 && !onPlane && (above != below))
        {
            (above ? top : bottom).DeferredCutFaces.Add(consumeIntermediate ? face :
                new DeferredCutFace(new List<MeshVertex>(nodes), face.Normal, face.Provenance,
                    face.IsRecoveredOpenPath, face.Plane, face.IsConvex));
            return;
        }

        nodes = new List<MeshVertex>(nodes);
        var sources = new List<CutVertexSource>(nodes.Count);
        var representatives = new List<int>(nodes.Count);
        var boundaryIndices = new List<int>(nodes.Count);
        var localByBoundary = new Dictionary<int, int>();
        HashSet<int> aliasedOriginals = null;
        var lineNodeSet = new HashSet<int>();
        var lineNodes = new List<(int index, double projection)>();
        // Resolve existing on-plane aliases before constructing either half.
        // A shared cut index must correspond to one local polygon node as well.
        for (int i = 0; i < nodes.Count; i++)
        {
            sources.Add(CutVertexSource.FromVertex(nodes[i]));
            representatives.Add(i);
            boundaryIndices.Add(-1);
            if (ClassifyPoint(distances[i]) == PlaneSide.OnPlane)
            {
                int local = Register(i);
                if (lineNodeSet.Add(local)) lineNodes.Add((local, 0d));
            }
        }

        var topEdges = new List<EdgeConstraint>();
        var bottomEdges = new List<EdgeConstraint>();
        var cutEdges = new HashSet<(int, int)>();
        var influences = new List<BoneInfluence>(8);
        int count = face.Vertices.Count;
        for (int i = 0; i < count; i++)
        {
            int next = (i + 1) % count;
            PlaneSide a = ClassifyPoint(distances[i]), b = ClassifyPoint(distances[next]);
            if (a == PlaneSide.OnPlane && b == PlaneSide.OnPlane)
            {
                // Preserve the existing rim when constructing this polygon;
                // new cut constraints are decided with adjacent triangle faces.
                int first = representatives[i], second = representatives[next];
                if (first == second) continue;
                cutEdges.Add(first < second ? (first, second) : (second, first));
                // Vertices follow face.Normal, so N x edge points locally inward.
                // An on-plane rim belongs only to the side containing that
                // interior, even when a concave face extends to both sides.
                if (!above && !below)
                {
                    // Match the triangle slicer's ownership of a coplanar face.
                    AddEdge(topEdges, i, next);
                    onPlaneEdges.Add(nodes[i], nodes[next], PlaneSide.OnPlane,
                        top.CutFaceSubMeshIndex, -1);
                }
                else
                {
                    double interiorSide = plane.InwardSide(face.Normal,
                        nodes[i].slicePosition, nodes[next].slicePosition);
                    if (interiorSide > 0f || (interiorSide == 0f && above && !below))
                    {
                        AddEdge(topEdges, i, next);
                        onPlaneEdges.Add(nodes[i], nodes[next], PlaneSide.Above,
                            top.CutFaceSubMeshIndex, -1);
                    }
                    else if (interiorSide < 0f || (interiorSide == 0f && below && !above))
                    {
                        AddEdge(bottomEdges, i, next);
                        onPlaneEdges.Add(nodes[i], nodes[next], PlaneSide.Below,
                            top.CutFaceSubMeshIndex, -1);
                    }
                }
            }
            else if ((a == PlaneSide.Above && b == PlaneSide.Below) ||
                     (a == PlaneSide.Below && b == PlaneSide.Above))
            {
                MeshVertex first = nodes[i], second = nodes[next];
                double denominator = distances[i] - distances[next];
                double parameter = denominator == 0d ? double.NaN : distances[i] / denominator;
                if (!(parameter >= 0d && parameter <= 1d) || first.slicePosition.Equals(second.slicePosition))
                {
                    diagnostics.IntersectionCalculationFailureCount++;
                    continue;
                }
                Vector3 point = MathUtils.InterpolatePoint(first.slicePosition, second.slicePosition, parameter);
                float t = (float)parameter;
                int intersection = nodes.Count;
                nodes.Add(new MeshVertex(
                    MathUtils.InterpolatePoint(first.position, second.position, parameter), point,
                    Vector3.LerpUnclamped(first.normal, second.normal, t).normalized,
                    Vector2.LerpUnclamped(first.uv, second.uv, t),
                    InterpolateTangent(first.tangent, second.tangent, t),
                    InterpolateBoneWeight(first.boneWeight, second.boneWeight, t, influences)));
                sources.Add(CutVertexSource.FromEdge(first, second));
                representatives.Add(intersection);
                boundaryIndices.Add(-1);
                intersection = Register(intersection);
                top.CageBoundary?.SplitEdge(first, second, nodes[intersection], parameter);
                if (lineNodeSet.Add(intersection)) lineNodes.Add((intersection, 0d));
                AddEdge(a == PlaneSide.Above ? topEdges : bottomEdges, i, intersection);
                AddEdge(b == PlaneSide.Above ? topEdges : bottomEdges, intersection, next);
            }
            else
            {
                AddEdge(a == PlaneSide.Above || b == PlaneSide.Above ? topEdges : bottomEdges,
                    i, next);
            }
        }

        // An oblique line may cross a concave polygon more than twice. Connect
        // only intervals inside this face, yielding separate closed components.
        if (above && below && lineNodes.Count > 1)
        {
            Vector3 direction = plane.InPlaneDirection(face.Normal);
            Vector3 anchor = face.Vertices[0].slicePosition;
            // All registrations have resolved node representatives and positions.
            // Store sort keys in the existing list; equal keys still compare equal.
            for (int i = 0; i < lineNodes.Count; i++)
            {
                int index = lineNodes[i].index;
                lineNodes[i] = (index, MathUtils.ProjectRelative(nodes[index].slicePosition, anchor, direction));
            }
            lineNodes.Sort((a, b) => a.projection.CompareTo(b.projection));
            List<(double x, double y)> projectedFace = null;
            Vector3 tangent = default, bitangent = default;
            for (int i = 0; i + 1 < lineNodes.Count; i++)
            {
                int first = lineNodes[i].index, second = lineNodes[i + 1].index;
                if ((nodes[first].slicePosition - nodes[second].slicePosition).sqrMagnitude == 0f)
                    continue;
                // Existing on-plane rim segments already have single ownership;
                // do not reinsert them as two-sided interior cut intervals.
                var key = first < second ? (first, second) : (second, first);
                if (cutEdges.Contains(key)) continue;
                if (projectedFace == null)
                {
                    Vector3 axis = Mathf.Abs(face.Normal.y) < 0.99f ? Vector3.up : Vector3.right;
                    tangent = Vector3.Cross(axis, face.Normal).normalized;
                    bitangent = Vector3.Cross(face.Normal, tangent);
                    projectedFace = new List<(double x, double y)>(face.Vertices.Count);
                    foreach (MeshVertex vertex in face.Vertices)
                        projectedFace.Add((MathUtils.ProjectRelative(vertex.slicePosition, anchor, tangent),
                            MathUtils.ProjectRelative(vertex.slicePosition, anchor, bitangent)));
                }
                if (!InsideDeferredFace(projectedFace,
                    (MathUtils.ProjectRelative(nodes[first].slicePosition, anchor, tangent),
                     MathUtils.ProjectRelative(nodes[first].slicePosition, anchor, bitangent)),
                    (MathUtils.ProjectRelative(nodes[second].slicePosition, anchor, tangent),
                     MathUtils.ProjectRelative(nodes[second].slicePosition, anchor, bitangent)))) continue;
                // Sorted intervals follow face.Normal x plane.Normal. Their
                // inward side is below, so the two polygon rims need opposite directions.
                AddEdge(topEdges, second, first);
                AddEdge(bottomEdges, first, second);
                RecordSegment(first, second);
            }
        }

        // A reflex vertex on the cut can belong to two retained regions touching
        // only at that vertex. Distinguish this clipping event from source aliases.
        HashSet<int> topJunctions = null, bottomJunctions = null;
        if (above && below)
            for (int i = 0; i < count; i++)
            {
                if (ClassifyPoint(distances[i]) != PlaneSide.OnPlane || representatives[i] != i ||
                    (aliasedOriginals != null && aliasedOriginals.Contains(i))) continue;
                PlaneSide previous = ClassifyPoint(distances[(i + count - 1) % count]);
                PlaneSide next = ClassifyPoint(distances[(i + 1) % count]);
                if (previous != next) continue;
                if (previous == PlaneSide.Above) (topJunctions ??= new HashSet<int>()).Add(i);
                else if (previous == PlaneSide.Below) (bottomJunctions ??= new HashSet<int>()).Add(i);
            }
        CollectDeferredComponents(nodes, topEdges, face, top.DeferredCutFaces, diagnostics, topJunctions);
        CollectDeferredComponents(nodes, bottomEdges, face, bottom.DeferredCutFaces, diagnostics, bottomJunctions);

        void RecordSegment(int first, int second)
        {
            first = Register(first);
            second = Register(second);
            if (first == second) return;
            var key = first < second ? (first, second) : (second, first);
            if (!cutEdges.Add(key)) return;
            top.Constraints.Add(EdgeConstraint.FromSource(boundaryIndices[first], boundaryIndices[second],
                top.CutFaceSubMeshIndex, -1, planeId));
        }

        int Register(int index)
        {
            if (boundaryIndices[index] >= 0) return representatives[index];
            MeshVertex vertex = nodes[index];
            // The existing cut lookup reuses the resolved boundary reference;
            // only this face's local index and node alias need registration here.
            int result;
            // Use the same canonical intersection as the adjacent surface.
            result = top.GetOrAddCutBoundaryVertex(vertex, sources[index]);
            MeshVertex canonical = top.CutVertices[result];
            vertex.position = canonical.position;
            vertex.slicePosition = canonical.slicePosition;
            vertex.boundaryPoint = canonical.boundaryPoint;
            vertex.boundarySource = sources[index];
            nodes[index] = vertex;
            boundaryIndices[index] = result;
            if (!localByBoundary.TryGetValue(result, out int local))
            {
                local = index;
                localByBoundary.Add(result, local);
            }
            else if (index < face.Vertices.Count && local != index)
                (aliasedOriginals ??= new HashSet<int>()).Add(local);
            representatives[index] = local;
            return local;
        }

        void AddEdge(List<EdgeConstraint> edges, int first, int second)
        {
            first = representatives[first];
            second = representatives[second];
            if (first == second) return;
            foreach (EdgeConstraint edge in edges)
                if ((edge.v1 == first && edge.v2 == second) ||
                    (edge.v1 == second && edge.v2 == first)) return;
            edges.Add(new EdgeConstraint(first, second));
        }
    }

    private static bool InsideDeferredFace(IReadOnlyList<(double x, double y)> polygon,
        (double x, double y) first, (double x, double y) second)
    {
        // Keep the sample midpoint in local double coordinates; converting it
        // to a world-space float can round it onto a boundary endpoint.
        double px = (first.x + second.x) * 0.5d;
        double py = (first.y + second.y) * 0.5d;
        bool inside = false;
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            double ax = a.x - px, ay = a.y - py;
            double bx = b.x - px, by = b.y - py;
            if ((ay > 0d) != (by > 0d) && ax + (-ay) * (bx - ax) / (by - ay) > 0d)
                inside = !inside;
        }
        return inside;
    }

    private static void CollectDeferredComponents(List<MeshVertex> nodes,
        List<EdgeConstraint> edges, DeferredCutFace source, List<DeferredCutFace> output,
        CutBoundaryDiagnostics diagnostics, HashSet<int> splitJunctions)
    {
        var adjacency = new Dictionary<int, List<int>>();
        foreach (EdgeConstraint edge in edges)
        {
            if (!adjacency.TryGetValue(edge.v1, out List<int> first))
                adjacency.Add(edge.v1, first = new List<int>(2));
            if (!adjacency.TryGetValue(edge.v2, out List<int> second))
                adjacency.Add(edge.v2, second = new List<int>(2));
            first.Add(edge.v2);
            second.Add(edge.v1);
        }
        // Choose the existing separation path independently for each connected
        // component. A malformed branch cannot veto another component's cut junction.
        var componentIds = new Dictionary<int, int>();
        var components = new List<List<int>>();
        foreach (int seed in adjacency.Keys)
        {
            if (componentIds.ContainsKey(seed)) continue;
            int id = components.Count;
            var component = new List<int>();
            components.Add(component);
            var frontier = new Queue<int>();
            frontier.Enqueue(seed);
            componentIds.Add(seed, id);
            while (frontier.Count > 0)
            {
                int current = frontier.Dequeue();
                component.Add(current);
                foreach (int next in adjacency[current])
                    if (!componentIds.ContainsKey(next))
                    {
                        componentIds.Add(next, id);
                        frontier.Enqueue(next);
                    }
            }
        }
        var componentEdges = new List<EdgeConstraint>[components.Count];
        for (int i = 0; i < componentEdges.Length; i++) componentEdges[i] = new List<EdgeConstraint>();
        foreach (EdgeConstraint edge in edges) componentEdges[componentIds[edge.v1]].Add(edge);
        for (int i = 0; i < components.Count; i++) CollectComponent(components[i], componentEdges[i]);

        void CollectComponent(List<int> component, List<EdgeConstraint> localEdges)
        {
            bool hasSplitJunction = false, canSeparateAtCut = true;
            foreach (int vertex in component)
            {
                if (adjacency[vertex].Count == 2) continue;
                if (adjacency[vertex].Count == 4 && splitJunctions != null && splitJunctions.Contains(vertex))
                    hasSplitJunction = true;
                else canSeparateAtCut = false;
            }
            if (hasSplitJunction && canSeparateAtCut)
            {
                var outgoing = new Dictionary<int, List<int>>();
                for (int i = 0; i < localEdges.Count; i++)
                {
                    if (!outgoing.TryGetValue(localEdges[i].v1, out List<int> incident))
                        outgoing.Add(localEdges[i].v1, incident = new List<int>(2));
                    incident.Add(i);
                }
                var consumed = new bool[localEdges.Count];
                for (int seed = 0; seed < localEdges.Count; seed++)
                {
                    if (consumed[seed] || !CutBoundaryLoopExtractor.TryExtractDirectedLoop(
                            localEdges, outgoing, consumed, seed, out var loopEdges, out _)) continue;
                    var vertices = new List<MeshVertex>(loopEdges.Count);
                    foreach (int edge in loopEdges) vertices.Add(nodes[localEdges[edge].v1]);
                    StoreComponent(vertices);
                }
                for (int i = 0; i < consumed.Length; i++)
                    if (!consumed[i]) { RecordFailure(); break; }
                return;
            }
            var visited = new HashSet<int>();
            foreach (int seed in component)
            {
                if (visited.Contains(seed)) continue;
                var vertices = new List<MeshVertex>();
                int previous = -1, current = seed;
                do
                {
                    if (!visited.Add(current) || adjacency[current].Count != 2) break;
                    vertices.Add(nodes[current]);
                    List<int> neighbours = adjacency[current];
                    int next = neighbours[0] == previous ? neighbours[1] : neighbours[0];
                    previous = current;
                    current = next;
                } while (current != seed);
                if (current != seed || vertices.Count < 3)
                {
                    RecordFailure();
                    continue;
                }
                StoreComponent(vertices);
            }
        }

        void StoreComponent(List<MeshVertex> vertices)
        {
            OrientPolygon(vertices, source.Normal);
            output.Add(new DeferredCutFace(vertices, source.Normal,
                source.Provenance, source.IsRecoveredOpenPath, source.Plane));
        }

        void RecordFailure()
        {
            diagnostics.InvalidTopologyCount++;
            diagnostics.AddDetail($"deferred face from plane {source.Provenance.cagePlaneId} " +
                "did not form a closed clipped component");
        }
    }

    internal static CutBoundaryDiagnostics TriangulateDeferredCutFaces(
        FragmentData mesh, Vector2 textureScale, Vector2 textureOffset, bool keepBoundary = false)
    {
        var diagnostics = new CutBoundaryDiagnostics();
        List<int> Prepare(DeferredCutFace face, CutBoundaryDiagnostics counts)
        {
            var indices = new List<int>(face.Vertices.Count);
            for (int i = 0; i < face.Vertices.Count; i++)
                indices.Add(i);
            var loop = new CutBoundaryLoop(indices, face.Vertices, new List<EdgeConstraint>(),
                face.IsRecoveredOpenPath, indices, face.IsConvex);
            counts.TriangulationInputLoopCount++;
            counts.TriangulationInputVertexCount += face.Vertices.Count;
            List<int> result = BuildCapTriangles(loop, face.Vertices, face.Normal, counts, true);
            if (result.Count < 3) RecordCutLoopFailure(counts, loop);
            return result;
        }

        // Only the index calculation is independent. Commit geometry and IDs in input order.
        var faces = mesh.DeferredCutFaces;
        (List<int> indices, CutBoundaryDiagnostics counts)[] prepared = null;
#if !UNITY_WEBGL
        // Avoid dispatch for small rims or a single expensive loop.
        const int parallelRimSize = 64;
        int largeRims = 0;
        foreach (DeferredCutFace face in faces)
            if (face.Vertices.Count >= parallelRimSize && ++largeRims == 2) break;
        if (keepBoundary && largeRims >= 2 && System.Environment.ProcessorCount > 1)
        {
            prepared = new (List<int>, CutBoundaryDiagnostics)[faces.Count];
            System.Threading.Tasks.Parallel.For(0, faces.Count,
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = System.Math.Min(System.Environment.ProcessorCount, 8) }, i =>
            {
                var counts = new CutBoundaryDiagnostics();
                prepared[i] = (Prepare(faces[i], counts), counts);
            });
        }
#endif
        int faceId = 0;
        for (int f = 0; f < faces.Count; f++)
        {
            DeferredCutFace face = faces[f];
            List<int> triangles = prepared == null ? Prepare(face, diagnostics) : prepared[f].indices;
            if (prepared != null) diagnostics.Add(prepared[f].counts);
            if (triangles.Count < 3) continue;
            GetCapBasis(face.Normal, out Vector3 tangent, out Vector3 bitangent);
            int offset = mesh.Vertices.Count + mesh.CutVertices.Count;
            foreach (MeshVertex source in face.Vertices)
            {
                mesh.CutVertices.Add(PrepareCapVertex(source, face.Vertices[0].slicePosition,
                    face.Normal, tangent, bitangent, textureScale, textureOffset,
                    mesh.HasTangents, 1f));
                mesh.CutVertexSources.Add(default);
            }
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                TriangleProvenance provenance = face.Provenance;
                provenance.boundaryFaceId = faceId++;
                provenance = provenance.BeginCutRegion(mesh.CutRegionCommit);
                mesh.AddTriangle(offset + triangles[i], offset + triangles[i + 1],
                    offset + triangles[i + 2], mesh.CutFaceSubMeshIndex, provenance);
                diagnostics.GeneratedCapTriangleCount++;
            }
        }
        mesh.DeferredCutFaces.Clear();
        if (!keepBoundary)
        {
            mesh.CageBoundary?.Complete();
            mesh.CageBoundary = null;
        }
        return diagnostics;
    }
}
