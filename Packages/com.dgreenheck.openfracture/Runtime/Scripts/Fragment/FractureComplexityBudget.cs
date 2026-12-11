using UnityEngine;

//GameCapstoneDesign
public enum FractureComplexityTier
{
    Low,
    Medium,
    High
}

//GameCapstoneDesign
/// <summary>
/// Immutable limits for one synchronous local-fracture request. The limits
/// reduce detail only; they never change the impact cage or discard geometry.
/// </summary>
public readonly struct FractureComplexityBudget
{
    public FractureComplexityTier Tier { get; }
    public int SourceVertexCount { get; }
    public int SourceTriangleCount { get; }
    public int MaximumAdaptiveSliceAttempts { get; }
    public int MaximumPhysicsDebris { get; }

    private FractureComplexityBudget(
        FractureComplexityTier tier,
        int sourceVertexCount,
        int sourceTriangleCount,
        int maximumAdaptiveSliceAttempts,
        int maximumPhysicsDebris)
    {
        Tier = tier;
        SourceVertexCount = sourceVertexCount;
        SourceTriangleCount = sourceTriangleCount;
        MaximumAdaptiveSliceAttempts = Mathf.Max(1, maximumAdaptiveSliceAttempts);
        MaximumPhysicsDebris = Mathf.Max(1, maximumPhysicsDebris);
    }

    public static FractureComplexityBudget Create(
        Mesh mesh,
        FractureComplexityOptions options)
    {
        int vertexCount = mesh != null ? mesh.vertexCount : 0;
        int triangleCount = 0;
        if (mesh != null)
        {
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                triangleCount += (int)(mesh.GetIndexCount(i) / 3);
            }
        }

        if (options == null || !options.enabled)
        {
            return new FractureComplexityBudget(
                FractureComplexityTier.Low,
                vertexCount,
                triangleCount,
                int.MaxValue,
                int.MaxValue);
        }

        int mediumVertices = Mathf.Max(1, options.ResolvedMediumVertexThreshold);
        int highVertices = Mathf.Max(mediumVertices + 1, options.ResolvedHighVertexThreshold);
        int mediumTriangles = Mathf.Max(1, options.ResolvedMediumTriangleThreshold);
        int highTriangles = Mathf.Max(mediumTriangles + 1, options.ResolvedHighTriangleThreshold);

        if (vertexCount >= highVertices || triangleCount >= highTriangles)
        {
            return new FractureComplexityBudget(
                FractureComplexityTier.High,
                vertexCount,
                triangleCount,
                options.ResolvedHighMaximumAdaptiveSliceAttempts,
                options.ResolvedHighMaximumPhysicsDebris);
        }

        if (vertexCount >= mediumVertices || triangleCount >= mediumTriangles)
        {
            return new FractureComplexityBudget(
                FractureComplexityTier.Medium,
                vertexCount,
                triangleCount,
                options.ResolvedMediumMaximumAdaptiveSliceAttempts,
                options.ResolvedMediumMaximumPhysicsDebris);
        }

        return new FractureComplexityBudget(
            FractureComplexityTier.Low,
            vertexCount,
            triangleCount,
            options.ResolvedLowMaximumAdaptiveSliceAttempts,
            options.ResolvedLowMaximumPhysicsDebris);
    }

}
