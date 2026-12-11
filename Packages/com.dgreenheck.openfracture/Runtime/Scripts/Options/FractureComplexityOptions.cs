using System;
using UnityEngine;

//GameCapstoneDesign
[Serializable]
public sealed class FractureComplexityOptions
{
    [Tooltip("Apply a deterministic per-request work budget derived from source mesh complexity.")]
    public bool enabled = true;

    [Tooltip("Write one timing and budget summary after each local fracture request.")]
    public bool logPerformanceSummary;

    [Min(1)] public int mediumVertexThreshold = 5000;
    [Min(1)] public int highVertexThreshold = 15000;
    [Min(1)] public int mediumTriangleThreshold = 10000;
    [Min(1)] public int highTriangleThreshold = 30000;

    [Header("Low Complexity Budget")]
    [Min(1)] public int lowMaximumAdaptiveSliceAttempts = 30;
    [Min(1)] public int lowMaximumPhysicsDebris = 6;

    [Header("Medium Complexity Budget")]
    [Min(1)] public int mediumMaximumAdaptiveSliceAttempts = 12;
    [Min(1)] public int mediumMaximumPhysicsDebris = 4;

    [Header("High Complexity Budget")]
    [Min(1)] public int highMaximumAdaptiveSliceAttempts = 4;
    [Min(1)] public int highMaximumPhysicsDebris = 3;

    //GameCapstoneDesign: Existing scenes can deserialize newly-added nested
    // fields as zero. Keep the runtime budget conservative but usable.
    public int ResolvedMediumVertexThreshold =>
        mediumVertexThreshold > 0 ? mediumVertexThreshold : 5000;
    public int ResolvedHighVertexThreshold =>
        highVertexThreshold > 0 ? highVertexThreshold : 15000;
    public int ResolvedMediumTriangleThreshold =>
        mediumTriangleThreshold > 0 ? mediumTriangleThreshold : 10000;
    public int ResolvedHighTriangleThreshold =>
        highTriangleThreshold > 0 ? highTriangleThreshold : 30000;

    public int ResolvedLowMaximumAdaptiveSliceAttempts =>
        lowMaximumAdaptiveSliceAttempts > 0 ? lowMaximumAdaptiveSliceAttempts : 30;
    public int ResolvedLowMaximumPhysicsDebris =>
        lowMaximumPhysicsDebris > 0 ? lowMaximumPhysicsDebris : 6;

    public int ResolvedMediumMaximumAdaptiveSliceAttempts =>
        mediumMaximumAdaptiveSliceAttempts > 0 ? mediumMaximumAdaptiveSliceAttempts : 12;
    public int ResolvedMediumMaximumPhysicsDebris =>
        mediumMaximumPhysicsDebris > 0 ? mediumMaximumPhysicsDebris : 4;

    public int ResolvedHighMaximumAdaptiveSliceAttempts =>
        highMaximumAdaptiveSliceAttempts > 0 ? highMaximumAdaptiveSliceAttempts : 4;
    public int ResolvedHighMaximumPhysicsDebris =>
        highMaximumPhysicsDebris > 0 ? highMaximumPhysicsDebris : 3;
}
