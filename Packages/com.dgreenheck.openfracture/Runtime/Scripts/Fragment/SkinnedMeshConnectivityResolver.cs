using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Separates disconnected topology islands in the reconciled character body and
/// identifies the one that should remain attached to the source skeleton.
/// </summary>
public sealed class SkinnedMeshConnectivityResult
{
    private readonly List<Mesh> detachedMeshes = new List<Mesh>();

    public Mesh AnimatedBodyMesh { get; internal set; }
    public IReadOnlyList<Mesh> DetachedMeshes => detachedMeshes;
    public bool WasSplit => detachedMeshes.Count > 0;

    internal void AddDetachedMesh(Mesh mesh)
    {
        if (mesh != null)
        {
            detachedMeshes.Add(mesh);
        }
    }
}

//GameCapstoneDesign
/// <summary>
/// Resolves which connected island is anchored to the character. Root, hips, and
/// pelvis bone influence is preferred; triangle count is the safe fallback.
/// </summary>
public static class SkinnedMeshConnectivityResolver
{
    private const float WeightEpsilon = 0.0001f;

    //GameCapstoneDesign
    public static SkinnedMeshConnectivityResult Resolve(
        SkinnedMeshRenderer sourceRenderer,
        Mesh reconciledBodyMesh)
    {
        var result = new SkinnedMeshConnectivityResult
        {
            AnimatedBodyMesh = reconciledBodyMesh
        };

        if (reconciledBodyMesh == null || reconciledBodyMesh.vertexCount == 0)
        {
            return result;
        }

        Mesh[] islands = MeshUtils.FindDisconnectedMeshes(reconciledBodyMesh);
        var validIslands = new List<Mesh>(islands.Length);
        foreach (Mesh island in islands)
        {
            if (island != null && island.vertexCount > 0 && island.triangles.Length >= 3)
            {
                validIslands.Add(island);
            }
            else
            {
                DestroyUnusedMesh(island);
            }
        }

        // MeshUtils creates a copy even when the source contains only one island.
        // Keep the original mesh in that case so connectivity analysis is a no-op.
        if (validIslands.Count <= 1)
        {
            foreach (Mesh island in validIslands)
            {
                DestroyUnusedMesh(island);
            }

            return result;
        }

        int anchorIslandIndex = FindBestAnchorMeshIndex(sourceRenderer, validIslands);
        result.AnimatedBodyMesh = validIslands[anchorIslandIndex];

        for (int i = 0; i < validIslands.Count; i++)
        {
            if (i != anchorIslandIndex)
            {
                result.AddDetachedMesh(validIslands[i]);
            }
        }

        return result;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Selects which retained mesh should occupy the original renderer. This does
    /// not detach any mesh; it only keeps the skeleton-rooted body as index zero.
    /// </summary>
    public static int FindBestAnchorMeshIndex(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Mesh> meshes)
    {
        if (meshes == null || meshes.Count == 0)
        {
            return -1;
        }

        List<int> anchorBoneIndices = FindAnchorBoneIndices(sourceRenderer);
        return FindAnchorIsland(meshes, anchorBoneIndices);
    }

    //GameCapstoneDesign
    private static List<int> FindAnchorBoneIndices(SkinnedMeshRenderer renderer)
    {
        var indices = new List<int>();
        if (renderer == null || renderer.bones == null)
        {
            return indices;
        }

        Transform rootBone = renderer.rootBone;
        for (int i = 0; i < renderer.bones.Length; i++)
        {
            Transform bone = renderer.bones[i];
            if (bone == null)
            {
                continue;
            }

            string lowerName = bone.name.ToLowerInvariant();
            bool isRootBone = bone == rootBone;
            bool isPelvisBone = lowerName.Contains("hips") || lowerName.Contains("pelvis");
            if (isRootBone || isPelvisBone)
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    //GameCapstoneDesign
    private static int FindAnchorIsland(IReadOnlyList<Mesh> islands, IReadOnlyList<int> anchorBoneIndices)
    {
        int bestIndex = 0;
        float bestMaximumWeight = -1f;
        float bestTotalWeight = -1f;
        int bestTriangleCount = -1;
        bool foundAnchorWeight = false;

        for (int i = 0; i < islands.Count; i++)
        {
            Mesh island = islands[i];
            BoneWeight[] weights = island.boneWeights;
            float maximumWeight = 0f;
            float totalWeight = 0f;

            foreach (BoneWeight weight in weights)
            {
                float anchorWeight = GetAnchorWeight(weight, anchorBoneIndices);
                maximumWeight = Mathf.Max(maximumWeight, anchorWeight);
                totalWeight += anchorWeight;
            }

            int triangleCount = island.triangles.Length / 3;
            bool hasAnchorWeight = maximumWeight > WeightEpsilon;
            bool isBetter = hasAnchorWeight && !foundAnchorWeight;

            if (hasAnchorWeight == foundAnchorWeight)
            {
                isBetter = maximumWeight > bestMaximumWeight + WeightEpsilon ||
                           (Mathf.Abs(maximumWeight - bestMaximumWeight) <= WeightEpsilon &&
                            (totalWeight > bestTotalWeight + WeightEpsilon ||
                             (Mathf.Abs(totalWeight - bestTotalWeight) <= WeightEpsilon &&
                              triangleCount > bestTriangleCount)));
            }

            if (isBetter || i == 0)
            {
                bestIndex = i;
                bestMaximumWeight = maximumWeight;
                bestTotalWeight = totalWeight;
                bestTriangleCount = triangleCount;
                foundAnchorWeight = hasAnchorWeight;
            }
        }

        return bestIndex;
    }

    //GameCapstoneDesign
    private static float GetAnchorWeight(BoneWeight weight, IReadOnlyList<int> anchorBoneIndices)
    {
        float total = 0f;
        for (int i = 0; i < anchorBoneIndices.Count; i++)
        {
            int boneIndex = anchorBoneIndices[i];
            if (weight.boneIndex0 == boneIndex) total += weight.weight0;
            if (weight.boneIndex1 == boneIndex) total += weight.weight1;
            if (weight.boneIndex2 == boneIndex) total += weight.weight2;
            if (weight.boneIndex3 == boneIndex) total += weight.weight3;
        }

        return total;
    }

    //GameCapstoneDesign
    private static void DestroyUnusedMesh(Mesh mesh)
    {
        if (mesh == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Object.Destroy(mesh);
        }
        else
        {
            Object.DestroyImmediate(mesh);
        }
    }
}
