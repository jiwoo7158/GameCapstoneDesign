using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class MeshUtils
{
    /// <summary>Splits geometry using the existing coincident-position BFS order.</summary>
    public static Mesh[] FindDisconnectedMeshes(Mesh mesh)
    {
        var islands = new List<Mesh>();
        if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0) return islands.ToArray();
        Vector3[] positions = mesh.vertices;
        int[] triangles = mesh.triangles;
        Vector3[] normals = mesh.normals;
        Vector2[] uvs = mesh.uv;
        Vector4[] tangents = mesh.tangents;
        BoneWeight[] boneWeights = mesh.boneWeights;
        Matrix4x4[] bindPoses = mesh.bindposes;
        bool hasTangents = tangents.Length == positions.Length;
        var triangleSubMesh = new int[triangles.Length / 3];
        int mapped = 0;
        for (int sm = 0; sm < mesh.subMeshCount; sm++)
            for (int t = 0, count = mesh.GetTriangles(sm).Length / 3; t < count; t++) triangleSubMesh[mapped++] = sm;

        VisitDisconnectedGeometry(positions, triangles, triangleSubMesh, mesh.subMeshCount,
            (vertices, componentTriangles, vertexMap) =>
            {
                var islandPositions = new Vector3[vertices.Count];
                var islandNormals = new Vector3[vertices.Count];
                var islandUvs = new Vector2[vertices.Count];
                var islandTangents = hasTangents ? new Vector4[vertices.Count] : null;
                var islandBoneWeights = bindPoses.Length > 0 ? new BoneWeight[vertices.Count] : null;
                for (int i = 0; i < vertices.Count; i++)
                {
                    int source = vertices[i];
                    islandPositions[i] = positions[source];
                    islandNormals[i] = source < normals.Length ? normals[source] : Vector3.up;
                    islandUvs[i] = source < uvs.Length ? uvs[source] : Vector2.zero;
                    if (hasTangents) islandTangents[i] = tangents[source];
                    if (islandBoneWeights != null)
                        islandBoneWeights[i] = source < boneWeights.Length ? boneWeights[source] : default;
                }
                var island = new Mesh { indexFormat = IndexFormat.UInt32 };
                island.vertices = islandPositions;
                island.normals = islandNormals;
                island.uv = islandUvs;
                if (hasTangents) island.tangents = islandTangents;
                if (islandBoneWeights != null)
                {
                    island.bindposes = (Matrix4x4[])bindPoses.Clone();
                    island.boneWeights = islandBoneWeights;
                }
                int indexCount = 0;
                foreach (List<int> component in componentTriangles) indexCount += component.Count * 3;
                island.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
                island.subMeshCount = mesh.subMeshCount;
                int indexStart = 0;
                for (int sm = 0; sm < componentTriangles.Length; sm++)
                {
                    var indices = new int[componentTriangles[sm].Count * 3];
                    int write = 0;
                    foreach (int triangle in componentTriangles[sm])
                        for (int corner = 0; corner < 3; corner++) indices[write++] = vertexMap[triangles[triangle * 3 + corner]];
                    if (indices.Length > 0) island.SetIndexBufferData(indices, 0, indexStart, indices.Length);
                    island.SetSubMesh(sm, new SubMeshDescriptor(indexStart, indices.Length));
                    indexStart += indices.Length;
                }
                island.RecalculateBounds();
                islands.Add(island);
            });
        return islands.ToArray();
    }

    // Final, triangulated fragments only. Compact input indices exactly as ToMesh
    // would before the former Mesh-based island pass, retaining the original data.
    internal static FragmentData[] FindDisconnectedFragments(FragmentData source, bool detectFloatingFragments = true)
    {
        if (source == null || source.Triangles == null || source.triangleCount == 0)
            return Array.Empty<FragmentData>();
        if (!detectFloatingFragments) return new[] { source };
        int[] compactMap = source.BuildReferencedVertexMap(out int vertexCount);
        var sourceIndices = new int[vertexCount];
        var positions = new Vector3[vertexCount];
        for (int i = 0; i < compactMap.Length; i++)
            if (compactMap[i] >= 0)
            {
                sourceIndices[compactMap[i]] = i;
                positions[compactMap[i]] = ReadVertex(i).position;
            }
        var triangles = new int[source.triangleCount];
        var triangleSubMesh = new int[triangles.Length / 3];
        var sourceTriangles = new int[triangleSubMesh.Length];
        int writeIndex = 0, writeTriangle = 0;
        for (int sm = 0; sm < source.Triangles.Length; sm++)
            for (int t = 0; t < source.Triangles[sm].Count / 3; t++)
            {
                triangleSubMesh[writeTriangle] = sm;
                sourceTriangles[writeTriangle++] = t;
                for (int corner = 0; corner < 3; corner++)
                {
                    int index = source.Triangles[sm][t * 3 + corner];
                    triangles[writeIndex++] = index >= 0 && index < compactMap.Length ? compactMap[index] : -1;
                }
            }
        var islands = new List<FragmentData>();
        VisitDisconnectedGeometry(positions, triangles, triangleSubMesh, source.Triangles.Length,
            (vertices, componentTriangles, vertexMap) =>
            {
                var island = new FragmentData(vertices.Count, 0, source.BindPoses,
                    source.HasTangents, source.OriginalSubMeshCount)
                { BoundaryFeatures = source.BoundaryFeatures, CutRegionCommit = source.CutRegionCommit };
                foreach (int vertex in vertices) island.Vertices.Add(ReadVertex(sourceIndices[vertex]));
                for (int sm = 0; sm < componentTriangles.Length; sm++)
                {
                    island.ReserveTriangleIndices(sm, componentTriangles[sm].Count * 3);
                    foreach (int triangle in componentTriangles[sm])
                        island.AddTriangle(vertexMap[triangles[triangle * 3]], vertexMap[triangles[triangle * 3 + 1]],
                            vertexMap[triangles[triangle * 3 + 2]], sm,
                            source.GetTriangleProvenance(sm, sourceTriangles[triangle]));
                }
                island.CalculateBounds();
                islands.Add(island);
            });
        return islands.ToArray();

        MeshVertex ReadVertex(int index) => index < source.Vertices.Count ? source.Vertices[index] :
            source.CutVertices[index - source.Vertices.Count];
    }

    // Shared traversal for both storage formats. Position comparison, seed order,
    // triangle discovery order and queue insertion order match the Mesh API.
    // The callback consumes reused buffers immediately; they are not retained.
    private static void VisitDisconnectedGeometry(IReadOnlyList<Vector3> positions, int[] triangles,
        int[] triangleSubMesh, int subMeshCount, Action<List<int>, List<int>[], int[]> emit)
    {
        var coincidentVertices = new List<int>[positions.Count];
        var vertexTriangles = new List<int>[positions.Count];
        for (int i = 0; i < positions.Count; i++)
        { coincidentVertices[i] = new List<int>(); vertexTriangles[i] = new List<int>(); }
        // Round the existing Vector3 == radius up to a binary cell width.
        // Scaling float coordinates by this power of two is exact in double.
        double cellSize = 1d;
        while (cellSize * 0.5d >= Vector3.kEpsilon) cellSize *= 0.5d;
        var cells = new Dictionary<(double x, double y, double z), List<int>>();
        var candidates = new List<(List<int> indices, int cursor)>(27);
        for (int i = 0; i < positions.Count; i++)
        {
            Vector3 point = positions[i];
            // Nonfinite operands never pass Vector3 ==, even with themselves.
            if (float.IsNaN(point.x) || float.IsNaN(point.y) || float.IsNaN(point.z) ||
                float.IsInfinity(point.x) || float.IsInfinity(point.y) || float.IsInfinity(point.z)) continue;
            // Double keys cover every finite float without a long conversion.
            double cellX = Math.Floor(point.x / cellSize);
            double cellY = Math.Floor(point.y / cellSize);
            double cellZ = Math.Floor(point.z / cellSize);
            candidates.Clear();
            for (int dx = -1; dx <= 1; dx++)
            {
                double x = cellX + dx;
                if (dx != 0 && x == cellX) continue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    double y = cellY + dy;
                    if (dy != 0 && y == cellY) continue;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        double z = cellZ + dz;
                        // At large magnitudes +/-1 may round to the same key.
                        if (dz != 0 && z == cellZ) continue;
                        if (cells.TryGetValue((x, y, z), out List<int> bucket))
                            candidates.Add((bucket, 0));
                    }
                }
            }
            // Each bucket is already in index order. Merge at most 27 streams
            // so lower neighbours, then later higher neighbours, stay ordered.
            while (candidates.Count > 0)
            {
                int selected = 0;
                int previous = candidates[0].indices[candidates[0].cursor];
                for (int b = 1; b < candidates.Count; b++)
                {
                    int index = candidates[b].indices[candidates[b].cursor];
                    if (index < previous) { previous = index; selected = b; }
                }
                if (positions[previous] == point)
                { coincidentVertices[i].Add(previous); coincidentVertices[previous].Add(i); }
                var candidate = candidates[selected];
                if (++candidate.cursor == candidate.indices.Count) candidates.RemoveAt(selected);
                else candidates[selected] = candidate;
            }
            var key = (cellX, cellY, cellZ);
            if (!cells.TryGetValue(key, out List<int> current)) cells.Add(key, current = new List<int>());
            current.Add(i);
        }
        for (int i = 0; i < triangles.Length; i++) vertexTriangles[triangles[i]].Add(i / 3);
        var visitedVertices = new bool[positions.Count];
        var visitedTriangles = new bool[triangles.Length / 3];
        var frontier = new Queue<int>();
        var vertices = new List<int>(positions.Count);
        var componentTriangles = new List<int>[subMeshCount];
        for (int sm = 0; sm < subMeshCount; sm++) componentTriangles[sm] = new List<int>();
        var vertexMap = new int[positions.Count];
        for (int seed = 0; seed < positions.Count; seed++)
        {
            if (visitedVertices[seed]) continue;
            vertices.Clear();
            foreach (List<int> component in componentTriangles) component.Clear();
            Array.Fill(vertexMap, -1);
            frontier.Enqueue(seed);
            while (frontier.Count > 0)
            {
                int vertex = frontier.Dequeue();
                if (visitedVertices[vertex]) continue;
                visitedVertices[vertex] = true;
                vertexMap[vertex] = vertices.Count;
                vertices.Add(vertex);
                foreach (int triangle in vertexTriangles[vertex])
                {
                    if (visitedTriangles[triangle]) continue;
                    visitedTriangles[triangle] = true;
                    componentTriangles[triangleSubMesh[triangle]].Add(triangle);
                    for (int corner = 0; corner < 3; corner++)
                    {
                        int next = triangles[triangle * 3 + corner];
                        frontier.Enqueue(next);
                        foreach (int coincident in coincidentVertices[next]) frontier.Enqueue(coincident);
                    }
                }
            }
            if (vertices.Count > 0) emit(vertices, componentTriangles, vertexMap);
        }
    }
}
