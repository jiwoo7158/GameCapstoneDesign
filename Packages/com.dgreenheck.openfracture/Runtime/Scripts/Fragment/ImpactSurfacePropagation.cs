using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

//GameCapstoneDesign
public readonly struct ImpactSurfaceTriangle
{
    public int SubMeshIndex { get; }
    public int TriangleIndex { get; }
    public int Vertex0 { get; }
    public int Vertex1 { get; }
    public int Vertex2 { get; }
    public Vector3 World0 { get; }
    public Vector3 World1 { get; }
    public Vector3 World2 { get; }
    public Vector3 WorldCenter { get; }
    public Vector3 WorldNormal { get; }
    public float SurfaceDistance { get; }
    public float Influence { get; }

    internal ImpactSurfaceTriangle(
        TriangleRecord triangle,
        float surfaceDistance,
        float influence)
    {
        SubMeshIndex = triangle.SubMeshIndex;
        TriangleIndex = triangle.TriangleIndex;
        Vertex0 = triangle.Vertex0;
        Vertex1 = triangle.Vertex1;
        Vertex2 = triangle.Vertex2;
        World0 = triangle.World0;
        World1 = triangle.World1;
        World2 = triangle.World2;
        WorldCenter = triangle.WorldCenter;
        WorldNormal = triangle.WorldNormal;
        SurfaceDistance = surfaceDistance;
        Influence = influence;
    }
}

//GameCapstoneDesign
public sealed class ImpactSurfacePropagationResult
{
    private readonly List<ImpactSurfaceTriangle> triangles = new List<ImpactSurfaceTriangle>();

    public IReadOnlyList<ImpactSurfaceTriangle> Triangles => triangles;
    public bool Succeeded => triangles.Count > 0;
    internal Mesh SourceMesh;
    internal Vector3[] SourceVertices, PoseVertices;
    internal int[][] SourceTriangles;
    // Borrowed only within this impact; closed-edge validation reuses propagation's edge owners.
    internal int[] WeldIds;
    internal bool IsClosedOriented;

    internal void ReleaseSourceGeometry()
    {
        SourceMesh = null;
        SourceVertices = PoseVertices = null;
        SourceTriangles = null;
        WeldIds = null;
        IsClosedOriented = false;
    }
    public float BaseSurfaceRadius { get; internal set; }
    public float MaximumSurfaceDistance { get; internal set; }
    public float ImpactStrength { get; internal set; }
    public float KineticEnergy { get; internal set; }
    public int StartSubMeshIndex { get; internal set; }
    public int StartTriangleIndex { get; internal set; }

    internal void Add(ImpactSurfaceTriangle triangle)
    {
        triangles.Add(triangle);
        MaximumSurfaceDistance = Mathf.Max(MaximumSurfaceDistance, triangle.SurfaceDistance);
    }

    public string ToSummary(string rendererName)
    {
        return new StringBuilder(180)
            .Append(rendererName)
            .Append(": impact surface propagation | triangles=")
            .Append(triangles.Count)
            .Append(", radius=").Append(BaseSurfaceRadius.ToString("F3"))
            .Append(", max surface distance=").Append(MaximumSurfaceDistance.ToString("F3"))
            .Append(", strength=").Append(ImpactStrength.ToString("F2"))
            .Append(", kinetic energy=").Append(KineticEnergy.ToString("F2"))
            .ToString();
    }
}

//GameCapstoneDesign
internal sealed class TriangleRecord
{
    public int SubMeshIndex;
    public int TriangleIndex;
    public int Vertex0;
    public int Vertex1;
    public int Vertex2;
    public int Weld0;
    public int Weld1;
    public int Weld2;
    public Vector3 World0;
    public Vector3 World1;
    public Vector3 World2;
    public Vector3 WorldCenter;
    public Vector3 WorldNormal;
    public readonly List<int> Neighbours = new List<int>();
}

//GameCapstoneDesign
/// <summary>
/// Propagates impact influence across edge-connected triangles of the currently
/// posed surface. It prepares input for the later dynamic fracture-region step;
/// it does not alter the current cage or fracture output.
/// </summary>
public static class ImpactSurfacePropagation
{
    private readonly struct EdgeKey : IEquatable<EdgeKey>
    {
        private readonly int first;
        private readonly int second;

        public EdgeKey(int a, int b)
        {
            first = Mathf.Min(a, b);
            second = Mathf.Max(a, b);
        }

        public bool Equals(EdgeKey other) => first == other.first && second == other.second;
        public override bool Equals(object obj) => obj is EdgeKey other && Equals(other);
        public override int GetHashCode() => unchecked((first * 397) ^ second);
    }

    private readonly struct QueueNode
    {
        public readonly int TriangleIndex;
        public readonly float Cost;

        public QueueNode(int triangleIndex, float cost)
        {
            TriangleIndex = triangleIndex;
            Cost = cost;
        }
    }

    private sealed class MinHeap
    {
        private readonly List<QueueNode> nodes = new List<QueueNode>();
        public int Count => nodes.Count;

        public void Push(QueueNode node)
        {
            nodes.Add(node);
            int index = nodes.Count - 1;
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (nodes[parent].Cost <= node.Cost)
                {
                    break;
                }

                nodes[index] = nodes[parent];
                index = parent;
            }

            nodes[index] = node;
        }

        public QueueNode Pop()
        {
            QueueNode root = nodes[0];
            int lastIndex = nodes.Count - 1;
            QueueNode last = nodes[lastIndex];
            nodes.RemoveAt(lastIndex);
            if (nodes.Count == 0)
            {
                return root;
            }

            int index = 0;
            while (true)
            {
                int left = index * 2 + 1;
                if (left >= nodes.Count)
                {
                    break;
                }

                int right = left + 1;
                int child = right < nodes.Count && nodes[right].Cost < nodes[left].Cost
                    ? right
                    : left;
                if (nodes[child].Cost >= last.Cost)
                {
                    break;
                }

                nodes[index] = nodes[child];
                index = child;
            }

            nodes[index] = last;
            return root;
        }
    }

    public static ImpactSurfacePropagationResult Calculate(
        SkinnedMeshRenderer renderer,
        SkinnedMeshPoseMapper.ImpactMapping impact,
        Vector3 worldTravelDirection,
        float impactRadius,
        float impactStrength,
        float impactSpeed,
        float projectileMass,
        ImpactSurfacePropagationOptions options) =>
        Calculate(renderer, impact, worldTravelDirection, impactRadius, impactStrength,
            impactSpeed, projectileMass, options, null);

    public static ImpactSurfacePropagationResult Calculate(
        SkinnedMeshRenderer renderer,
        SkinnedMeshPoseMapper.ImpactMapping impact,
        Vector3 worldTravelDirection,
        float impactRadius,
        float impactStrength,
        float impactSpeed,
        float projectileMass,
        ImpactSurfacePropagationOptions options,
        Vector3[] posedVertices)
    {
        var result = new ImpactSurfacePropagationResult
        {
            ImpactStrength = Mathf.Max(0f, impactStrength),
            KineticEnergy = 0.5f * Mathf.Max(0f, projectileMass) *
                            Mathf.Max(0f, impactSpeed) * Mathf.Max(0f, impactSpeed),
            StartSubMeshIndex = impact.SubMeshIndex,
            StartTriangleIndex = impact.TriangleIndex
        };

        if (renderer == null || renderer.sharedMesh == null ||
            !renderer.sharedMesh.isReadable || options == null || !options.enabled ||
            impactRadius <= Mathf.Epsilon)
        {
            return result;
        }

        Mesh sourceMesh = renderer.sharedMesh;
        posedVertices ??= SkinnedMeshPoseMapper.BakePoseVertices(renderer, $"{sourceMesh.name}_PropagationPose");
        bool reuseMapping = impact.SourceMesh == sourceMesh &&
            ReferenceEquals(impact.PoseVertices, posedVertices) &&
            impact.SourceVertices?.Length == posedVertices.Length &&
            impact.SourceTriangles?.Length == sourceMesh.subMeshCount;
        Vector3[] sourceVertices = reuseMapping ? impact.SourceVertices : sourceMesh.vertices;
        int[][] sourceTriangles = reuseMapping ? impact.SourceTriangles : new int[sourceMesh.subMeshCount][];
        if (posedVertices.Length == 0 || posedVertices.Length != sourceVertices.Length)
        {
            return result;
        }

        int[] weldIds = BuildWeldIds(sourceVertices);
        List<TriangleRecord> records = BuildTriangleRecords(
            renderer,
            sourceMesh,
            posedVertices,
            weldIds,
            impact.SubMeshIndex, impact.TriangleIndex, out int startIndex, sourceTriangles);
        if (startIndex < 0)
        {
            return result;
        }

        result.SourceMesh = sourceMesh;
        result.SourceVertices = sourceVertices;
        result.PoseVertices = posedVertices;
        result.SourceTriangles = sourceTriangles;
        result.WeldIds = weldIds;
        result.IsClosedOriented = BuildAdjacency(records);
        int triangleCount = 0;
        foreach (int[] indices in sourceTriangles) triangleCount += indices.Length / 3;
        result.IsClosedOriented &= records.Count == triangleCount;
        float energyScale = CalculateEnergyScale(
            impactStrength,
            result.KineticEnergy,
            options);
        float baseRadius = impactRadius * options.ResolvedRadiusMultiplier * energyScale;
        result.BaseSurfaceRadius = baseRadius;

        Propagate(
            records,
            startIndex,
            impact.CurrentPoseWorldPoint,
            worldTravelDirection,
            baseRadius,
            options,
            result);
        return result;
    }

    private static int[] BuildWeldIds(Vector3[] sourceVertices)
    {
        var positions = new Dictionary<Vector3, int>();
        var weldIds = new int[sourceVertices.Length];
        for (int i = 0; i < sourceVertices.Length; i++)
        {
            if (!positions.TryGetValue(sourceVertices[i], out int weldId))
            {
                weldId = positions.Count;
                positions.Add(sourceVertices[i], weldId);
            }

            weldIds[i] = weldId;
        }

        return weldIds;
    }

    private static List<TriangleRecord> BuildTriangleRecords(
        SkinnedMeshRenderer renderer,
        Mesh sourceMesh,
        Vector3[] posedVertices,
        int[] weldIds,
        int startSubMesh, int startTriangle, out int startIndex, int[][] sourceTriangles)
    {
        var records = new List<TriangleRecord>();
        startIndex = -1;
        var world = new Vector3[posedVertices.Length];
        Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
        void TransformVertex(int i) => world[i] = localToWorld.MultiplyPoint3x4(posedVertices[i]);
#if !UNITY_WEBGL
        if (world.Length >= 4096 && Environment.ProcessorCount > 1)
            System.Threading.Tasks.Parallel.For(0, world.Length,
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) },
                TransformVertex);
        else
#endif
            for (int i = 0; i < world.Length; i++) TransformVertex(i);
        for (int subMeshIndex = 0; subMeshIndex < sourceMesh.subMeshCount; subMeshIndex++)
        {
            int[] triangles = sourceTriangles[subMeshIndex] ?? (sourceTriangles[subMeshIndex] = sourceMesh.GetTriangles(subMeshIndex));
            for (int offset = 0; offset + 2 < triangles.Length; offset += 3)
            {
                int v0 = triangles[offset];
                int v1 = triangles[offset + 1];
                int v2 = triangles[offset + 2];
                if (!IsValidIndex(v0, posedVertices.Length) ||
                    !IsValidIndex(v1, posedVertices.Length) ||
                    !IsValidIndex(v2, posedVertices.Length))
                {
                    continue;
                }

                Vector3 world0 = world[v0];
                Vector3 world1 = world[v1];
                Vector3 world2 = world[v2];
                Vector3 normal = Vector3.Cross(world1 - world0, world2 - world0);
                if (normal.sqrMagnitude <= Mathf.Epsilon)
                {
                    continue;
                }

                int triangleIndex = offset / 3;
                var record = new TriangleRecord
                {
                    SubMeshIndex = subMeshIndex,
                    TriangleIndex = triangleIndex,
                    Vertex0 = v0,
                    Vertex1 = v1,
                    Vertex2 = v2,
                    Weld0 = weldIds[v0],
                    Weld1 = weldIds[v1],
                    Weld2 = weldIds[v2],
                    World0 = world0,
                    World1 = world1,
                    World2 = world2,
                    WorldCenter = (world0 + world1 + world2) / 3f,
                    WorldNormal = normal.normalized
                };
                if (subMeshIndex == startSubMesh && triangleIndex == startTriangle)
                    startIndex = records.Count;
                records.Add(record);
            }
        }

        return records;
    }

    private static bool BuildAdjacency(List<TriangleRecord> records)
    {
        var edgeOwners = new Dictionary<EdgeKey, List<int>>();
        for (int index = 0; index < records.Count; index++)
        {
            TriangleRecord triangle = records[index];
            AddEdgeOwner(edgeOwners, new EdgeKey(triangle.Weld0, triangle.Weld1), index);
            AddEdgeOwner(edgeOwners, new EdgeKey(triangle.Weld1, triangle.Weld2), index);
            AddEdgeOwner(edgeOwners, new EdgeKey(triangle.Weld2, triangle.Weld0), index);
        }

        bool closed = records.Count > 0;
        foreach (var pair in edgeOwners)
        {
            List<int> owners = pair.Value;
            if (owners.Count != 2) closed = false;
            else
            {
                int Direction(TriangleRecord r) =>
                    new EdgeKey(r.Weld0, r.Weld1).Equals(pair.Key) ? r.Weld0.CompareTo(r.Weld1) :
                    new EdgeKey(r.Weld1, r.Weld2).Equals(pair.Key) ? r.Weld1.CompareTo(r.Weld2) :
                    r.Weld2.CompareTo(r.Weld0);
                closed &= Direction(records[owners[0]]) == -Direction(records[owners[1]]);
            }
            for (int i = 0; i < owners.Count; i++)
            {
                for (int j = i + 1; j < owners.Count; j++)
                {
                    int left = owners[i];
                    int right = owners[j];
                    if (!records[left].Neighbours.Contains(right))
                    {
                        records[left].Neighbours.Add(right);
                    }
                    if (!records[right].Neighbours.Contains(left))
                    {
                        records[right].Neighbours.Add(left);
                    }
                }
            }
        }
        return closed;
    }

    private static void Propagate(
        IReadOnlyList<TriangleRecord> records,
        int startIndex,
        Vector3 impactPoint,
        Vector3 worldTravelDirection,
        float baseRadius,
        ImpactSurfacePropagationOptions options,
        ImpactSurfacePropagationResult result)
    {
        float[] costs = new float[records.Count];
        bool[] visited = new bool[records.Count];
        for (int i = 0; i < costs.Length; i++)
        {
            costs[i] = float.PositiveInfinity;
        }

        TriangleRecord start = records[startIndex];
        Vector3 travelDirection = worldTravelDirection.sqrMagnitude > Mathf.Epsilon
            ? worldTravelDirection.normalized
            : -start.WorldNormal;
        Vector3 surfaceDirection = Vector3.ProjectOnPlane(travelDirection, start.WorldNormal);
        if (surfaceDirection.sqrMagnitude > Mathf.Epsilon)
        {
            surfaceDirection.Normalize();
        }

        float directionBias = options.ResolvedDirectionBias;
        float globalMaximumRadius = baseRadius * (1f + directionBias);
        int maximumTriangles = options.ResolvedMaximumTriangleCount;
        var queue = new MinHeap();
        costs[startIndex] = 0f;
        queue.Push(new QueueNode(startIndex, 0f));

        while (queue.Count > 0 && result.Triangles.Count < maximumTriangles)
        {
            QueueNode node = queue.Pop();
            if (visited[node.TriangleIndex] || node.Cost > costs[node.TriangleIndex] + 0.000001f)
            {
                continue;
            }

            visited[node.TriangleIndex] = true;
            TriangleRecord current = records[node.TriangleIndex];
            Vector3 displacement = current.WorldCenter - impactPoint;
            Vector3 surfaceDisplacement = Vector3.ProjectOnPlane(displacement, start.WorldNormal);
            float directionalDot = surfaceDirection.sqrMagnitude > Mathf.Epsilon &&
                                   surfaceDisplacement.sqrMagnitude > Mathf.Epsilon
                ? Vector3.Dot(surfaceDirection, surfaceDisplacement.normalized)
                : 0f;
            //GameCapstoneDesign: Blade impacts spread along both directions of
            // the blade axis instead of preferring only its positive direction.
            if (options.bidirectionalDirectionBias)
            {
                directionalDot = Mathf.Abs(directionalDot);
            }
            float allowedRadius = baseRadius * Mathf.Clamp(
                1f + directionBias * directionalDot,
                1f - directionBias,
                1f + directionBias);

            float distanceRatio = allowedRadius > Mathf.Epsilon
                ? node.Cost / allowedRadius
                : float.PositiveInfinity;
            float seedNormalDot = Mathf.Clamp01(Vector3.Dot(start.WorldNormal, current.WorldNormal));
            float influence = Mathf.Pow(
                                  Mathf.Clamp01(1f - distanceRatio),
                                  options.ResolvedDistanceFalloffExponent) *
                              Mathf.Lerp(0.5f, 1f, seedNormalDot);

            if (node.TriangleIndex == startIndex)
            {
                influence = 1f;
            }

            if (node.Cost <= allowedRadius + Mathf.Epsilon &&
                influence + Mathf.Epsilon >= options.ResolvedMinimumInfluence)
            {
                result.Add(new ImpactSurfaceTriangle(current, node.Cost, influence));
            }

            if (node.Cost > globalMaximumRadius)
            {
                continue;
            }

            foreach (int neighbourIndex in current.Neighbours)
            {
                if (visited[neighbourIndex])
                {
                    continue;
                }

                TriangleRecord neighbour = records[neighbourIndex];
                float normalDot = Vector3.Dot(current.WorldNormal, neighbour.WorldNormal);
                if (normalDot < options.ResolvedMinimumAdjacentNormalDot)
                {
                    continue;
                }

                float centerDistance = Vector3.Distance(current.WorldCenter, neighbour.WorldCenter);
                float normalPenalty = 1f +
                    (1f - Mathf.Clamp01(normalDot)) * options.ResolvedNormalDiscontinuityPenalty;
                float nextCost = node.Cost + centerDistance * normalPenalty;
                if (nextCost >= costs[neighbourIndex] ||
                    nextCost > globalMaximumRadius + Mathf.Epsilon)
                {
                    continue;
                }

                costs[neighbourIndex] = nextCost;
                queue.Push(new QueueNode(neighbourIndex, nextCost));
            }
        }
    }

    private static float CalculateEnergyScale(
        float impactStrength,
        float kineticEnergy,
        ImpactSurfacePropagationOptions options)
    {
        float strengthRatio = Mathf.Max(0f, impactStrength) /
                              options.ResolvedReferenceImpactStrength;
        float energyRatio = kineticEnergy / options.ResolvedReferenceKineticEnergy;
        float combinedRatio = Mathf.Max(strengthRatio, energyRatio);
        float scale = Mathf.Pow(Mathf.Max(0.0001f, combinedRatio), 0.25f);
        return Mathf.Clamp(
            scale,
            options.ResolvedMinimumEnergyScale,
            options.ResolvedMaximumEnergyScale);
    }

    private static void AddEdgeOwner(
        Dictionary<EdgeKey, List<int>> edgeOwners,
        EdgeKey edge,
        int triangleIndex)
    {
        if (!edgeOwners.TryGetValue(edge, out List<int> owners))
        {
            owners = new List<int>(2);
            edgeOwners.Add(edge, owners);
        }

        owners.Add(triangleIndex);
    }

    private static bool IsValidIndex(int index, int count)
    {
        return index >= 0 && index < count;
    }
}
