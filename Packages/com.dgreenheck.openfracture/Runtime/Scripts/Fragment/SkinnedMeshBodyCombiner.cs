using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

//GameCapstoneDesign
/// <summary>
/// Combines every retained local-fracture mesh into one skinned mesh while
/// preserving the fixed source-material submeshes and one cut-face submesh.
/// Meshes are already expressed in the source renderer's local space.
/// </summary>
public static class SkinnedMeshBodyCombiner
{
    // Ordered inputs may be either already-materialized meshes (e.g. floating
    // component overflow) or fragments that can be copied directly once.
    internal readonly struct BodyPart
    {
        internal readonly Mesh Mesh;
        internal readonly FragmentData Fragment;
        internal BodyPart(Mesh mesh) { Mesh = mesh; Fragment = null; }
        internal BodyPart(FragmentData fragment) { Mesh = null; Fragment = fragment; }
    }

    public static Mesh Combine(
        IReadOnlyList<Mesh> retainedMeshes,
        int originalSubMeshCount,
        string meshName)
    {
        if (retainedMeshes == null || retainedMeshes.Count == 0)
        {
            return null;
        }
        var parts = new BodyPart[retainedMeshes.Count];
        for (int i = 0; i < parts.Length; i++) parts[i] = new BodyPart(retainedMeshes[i]);
        return Combine(parts, originalSubMeshCount, meshName);
    }

    internal static Mesh Combine(IReadOnlyList<BodyPart> retainedParts, int originalSubMeshCount, string meshName)
    {
        if (retainedParts == null || retainedParts.Count == 0) return null;

        int sourceSubMeshCount = Mathf.Max(1, originalSubMeshCount);
        int cutFaceSubMeshIndex = sourceSubMeshCount;
        int outputSubMeshCount = sourceSubMeshCount + 1;

        int vertexCapacity = 0;
        bool hasTangents = false;
        Matrix4x4[] bindPoses = Array.Empty<Matrix4x4>();
        var vertexMaps = new int[retainedParts.Count][];
        for (int i = 0; i < retainedParts.Count; i++)
        {
            FragmentData fragment = retainedParts[i].Fragment;
            if (fragment != null)
            {
                vertexMaps[i] = fragment.BuildReferencedVertexMap(out int count);
                vertexCapacity += count;
                hasTangents |= fragment.HasTangents || count == 0;
                if (bindPoses.Length == 0) bindPoses = fragment.BindPoses;
                continue;
            }
            Mesh mesh = retainedParts[i].Mesh;
            if (mesh == null)
            {
                continue;
            }

            vertexCapacity += mesh.vertexCount;
            hasTangents |= mesh.vertexCount == 0 || mesh.HasVertexAttribute(VertexAttribute.Tangent);
            if (bindPoses.Length == 0) bindPoses = mesh.bindposes;
        }

        if (vertexCapacity == 0)
        {
            return null;
        }

        var positions = new List<Vector3>(vertexCapacity);
        var normals = new List<Vector3>(vertexCapacity);
        var uv0 = new List<Vector2>(vertexCapacity);
        var tangents = hasTangents ? new List<Vector4>(vertexCapacity) : null;
        var boneWeights = bindPoses.Length > 0
            ? new List<BoneWeight>(vertexCapacity)
            : null;
        var subMeshTriangles = new List<int>[outputSubMeshCount];
        for (int i = 0; i < outputSubMeshCount; i++)
        {
            subMeshTriangles[i] = new List<int>();
        }

        for (int meshIndex = 0; meshIndex < retainedParts.Count; meshIndex++)
        {
            FragmentData fragment = retainedParts[meshIndex].Fragment;
            if (fragment != null)
            {
                fragment.AppendMeshData(vertexMaps[meshIndex], positions, normals, uv0, tangents, boneWeights, subMeshTriangles);
                continue;
            }
            Mesh mesh = retainedParts[meshIndex].Mesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                continue;
            }

            int vertexOffset = positions.Count;
            Vector3[] meshPositions = mesh.vertices;
            Vector3[] meshNormals = mesh.normals;
            Vector2[] meshUv = mesh.uv;
            Vector4[] meshTangents = mesh.tangents;
            BoneWeight[] meshBoneWeights = mesh.boneWeights;

            for (int vertexIndex = 0; vertexIndex < meshPositions.Length; vertexIndex++)
            {
                positions.Add(meshPositions[vertexIndex]);
                normals.Add(vertexIndex < meshNormals.Length ? meshNormals[vertexIndex] : Vector3.up);
                uv0.Add(vertexIndex < meshUv.Length ? meshUv[vertexIndex] : Vector2.zero);

                if (hasTangents)
                {
                    tangents.Add(vertexIndex < meshTangents.Length
                        ? meshTangents[vertexIndex]
                        : new Vector4(1f, 0f, 0f, 1f));
                }

                if (boneWeights != null)
                {
                    boneWeights.Add(vertexIndex < meshBoneWeights.Length
                        ? meshBoneWeights[vertexIndex]
                        : default);
                }
            }

            for (int sourceSubMesh = 0; sourceSubMesh < mesh.subMeshCount; sourceSubMesh++)
            {
                int targetSubMesh = sourceSubMesh < sourceSubMeshCount
                    ? sourceSubMesh
                    : cutFaceSubMeshIndex;
                int[] triangles = mesh.GetTriangles(sourceSubMesh);
                List<int> targetTriangles = subMeshTriangles[targetSubMesh];
                for (int triangleIndex = 0; triangleIndex < triangles.Length; triangleIndex++)
                {
                    targetTriangles.Add(vertexOffset + triangles[triangleIndex]);
                }
            }
        }

        var combinedMesh = new Mesh
        {
            name = string.IsNullOrEmpty(meshName) ? "CombinedRemainingMesh" : meshName,
            indexFormat = IndexFormat.UInt32
        };
        combinedMesh.SetVertices(positions);
        combinedMesh.SetNormals(normals);
        combinedMesh.SetUVs(0, uv0);
        if (hasTangents)
        {
            combinedMesh.SetTangents(tangents);
        }

        if (bindPoses.Length > 0)
        {
            combinedMesh.bindposes = bindPoses;
            combinedMesh.boneWeights = boneWeights.ToArray();
        }

        combinedMesh.subMeshCount = outputSubMeshCount;
        for (int subMeshIndex = 0; subMeshIndex < outputSubMeshCount; subMeshIndex++)
        {
            combinedMesh.SetTriangles(subMeshTriangles[subMeshIndex], subMeshIndex, false);
        }

        combinedMesh.RecalculateBounds();
        return combinedMesh;
    }
}
