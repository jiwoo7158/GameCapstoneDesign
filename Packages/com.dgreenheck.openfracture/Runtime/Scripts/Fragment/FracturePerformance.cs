using System.Text;
using Unity.Profiling;
using UnityEngine;

//GameCapstoneDesign
public static class FractureProfilerMarkers
{
    public static readonly ProfilerMarker TotalImpact = new ProfilerMarker("Fracture.TotalImpact");
    public static readonly ProfilerMarker PoseMapping = new ProfilerMarker("Fracture.PoseMapping");
    public static readonly ProfilerMarker ImpactPropagation = new ProfilerMarker("Fracture.ImpactPropagation");
    // Legacy marker name retained for compatibility with existing profiler tooling.
    public static readonly ProfilerMarker IslandDetection = new ProfilerMarker("Fracture.IslandDetection");
    public static readonly ProfilerMarker CageExtraction = new ProfilerMarker("Fracture.CageExtraction");
    // Measures the current Jittered Grid subdivision.
    public static readonly ProfilerMarker JitteredGrid = new ProfilerMarker("Fracture.JitteredGrid");
    public static readonly ProfilerMarker FragmentSelection = new ProfilerMarker("Fracture.FragmentSelection");
    public static readonly ProfilerMarker BodyCombine = new ProfilerMarker("Fracture.BodyCombine");
    public static readonly ProfilerMarker DebrisCreation = new ProfilerMarker("Fracture.DebrisCreation");
    public static readonly ProfilerMarker DamageNotification = new ProfilerMarker("Fracture.DamageNotification");
}

//GameCapstoneDesign
public sealed class LocalFracturePerformance
{
    public FractureComplexityBudget Budget { get; internal set; }
    public double PoseMappingMilliseconds { get; private set; }
    public double ImpactPropagationMilliseconds { get; private set; }
    public int InfluencedTriangleCount { get; private set; }
    /// <summary>
    /// Source working-mesh preparation and current-pose Bake time. The legacy
    /// property name is retained for API compatibility; this is not island detection.
    /// </summary>
    public double IslandDetectionMilliseconds { get; internal set; }
    public double CageExtractionMilliseconds { get; internal set; }
    /// <summary>Jittered Grid subdivision time.</summary>
    public double JitteredGridMilliseconds { get; internal set; }
    public double FragmentSelectionMilliseconds { get; internal set; }
    public double BodyCombineMilliseconds { get; internal set; }
    public double DebrisCreationMilliseconds { get; internal set; }
    public double TotalFractureMilliseconds { get; internal set; }
    public int AdaptiveSliceAttempts { get; internal set; }
    public int PhysicsDebrisCount { get; internal set; }

    public void SetPoseMappingMilliseconds(double milliseconds)
    {
        PoseMappingMilliseconds = milliseconds;
    }

    public void SetImpactPropagation(double milliseconds, int triangleCount)
    {
        ImpactPropagationMilliseconds = milliseconds;
        InfluencedTriangleCount = Mathf.Max(0, triangleCount);
    }

    public string ToSummary(string rendererName)
    {
        // Keep the unrelated legacy "islands" key; name internal subdivision Jittered Grid.
        var text = new StringBuilder(320);
        text.Append(rendererName).Append(": fracture performance | ")
            .Append(Budget.Tier).Append(" | mesh V=").Append(Budget.SourceVertexCount)
            .Append(", T=").Append(Budget.SourceTriangleCount)
            .Append(" | budget adaptive attempts=").Append(Budget.MaximumAdaptiveSliceAttempts)
            .Append(", debris=").Append(Budget.MaximumPhysicsDebris)
            .Append(" | used adaptive attempts=").Append(AdaptiveSliceAttempts)
            .Append(", debris=").Append(PhysicsDebrisCount)
            .Append(" | ms pose=").Append(PoseMappingMilliseconds.ToString("F2"))
            .Append(", propagation=").Append(ImpactPropagationMilliseconds.ToString("F2"))
            .Append(" (").Append(InfluencedTriangleCount).Append(" triangles)")
            .Append(", islands=").Append(IslandDetectionMilliseconds.ToString("F2"))
            .Append(", cage=").Append(CageExtractionMilliseconds.ToString("F2"))
            .Append(", jitteredGrid=").Append(JitteredGridMilliseconds.ToString("F2"))
            .Append(", select=").Append(FragmentSelectionMilliseconds.ToString("F2"))
            .Append(", combine=").Append(BodyCombineMilliseconds.ToString("F2"))
            .Append(", debrisCreate=").Append(DebrisCreationMilliseconds.ToString("F2"))
            .Append(", fractureTotal=").Append(TotalFractureMilliseconds.ToString("F2"));
        return text.ToString();
    }
}
