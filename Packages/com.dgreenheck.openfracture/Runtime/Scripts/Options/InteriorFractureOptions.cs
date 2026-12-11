using System;
using UnityEngine;

//GameCapstoneDesign
[Serializable]
public sealed class InteriorFractureOptions
{
    private const float DefaultTargetFragmentWorldSize = 0.22f;
    private const int MinimumGeneratedFragments = 2;
    private const int MaximumGeneratedFragments = 32;
    private const int DefaultMaximumGeneratedFragments = 16;
    private const float MinimumThicknessRatio = 0.01f;
    private const float MaximumThicknessRatio = 1f;
    private const float DefaultMinimumThicknessRatio = 0.15f;
    private const float MinimumAspectRatio = 1f;
    private const float DefaultMaximumAspectRatio = 12f;
    private const float MinimumSplitBalance = 0.05f;
    private const float MaximumSplitBalance = 0.45f;
    private const float DefaultMinimumSplitBalance = 0.15f;
    private const int MinimumPlaneAttempts = 1;
    private const int MaximumPlaneAttempts = 6;
    private const int DefaultMaximumPlaneAttempts = 6;
    private const float MinimumFragmentSizeScale = 0.75f;
    private const float MaximumFragmentSizeScale = 1.25f;
    private const float DefaultNearFragmentSizeScale = 0.95f;
    private const float DefaultFarFragmentSizeScale = 1.05f;
    private const float MinimumSizeMultiplier = 0.25f;
    private const float MaximumSizeMultiplier = 4f;
    private const float DefaultSizeMultiplier = 1f;
    private const float MinimumPositionJitterRatio = 0f;
    private const float MaximumPositionJitterRatio = 0.25f;
    private const float DefaultPositionJitterRatio = 0.1f;
    private const float MinimumAngleJitterDegrees = 0f;
    private const float MaximumAngleJitterDegrees = 20f;
    private const float DefaultAngleJitterDegrees = 8f;

    [Tooltip("Split the extracted cage interior into multiple debris pieces.")]
    public bool enabled;

    //GameCapstoneDesign
    [Min(0.01f)]
    [Tooltip("Approximate maximum world-space length of a fragment candidate before it is considered for another split.")]
    public float targetFragmentWorldSize;

    //GameCapstoneDesign
    [Range(MinimumGeneratedFragments, MaximumGeneratedFragments)]
    [Tooltip("Safety ceiling for generated candidates. This is not a requested fragment count.")]
    public int maximumGeneratedFragments;

    [Range(0.1f, 0.9f)]
    [Tooltip("Retained for serialized compatibility. The current Jittered Grid fragmentation does not use this value.")]
    public float centerBias;

    //GameCapstoneDesign
    [Range(MinimumThicknessRatio, MaximumThicknessRatio)]
    [Tooltip("Minimum fragment thickness relative to the thinnest source dimension.")]
    public float minimumFragmentThicknessRatio;

    //GameCapstoneDesign
    [Min(MinimumAspectRatio)]
    [Tooltip("Maximum longest-to-shortest projected dimension ratio.")]
    public float maximumAspectRatio;

    //GameCapstoneDesign
    [Range(MinimumSplitBalance, MaximumSplitBalance)]
    [Tooltip("Keeps Jittered Grid split planes away from a candidate's projected edges.")]
    public float minimumSplitBalance;

    //GameCapstoneDesign
    [Range(MinimumPlaneAttempts, MaximumPlaneAttempts)]
    [Tooltip("Number of deterministic plane orientations attempted per candidate.")]
    public int maximumPlaneAttempts;

    //GameCapstoneDesign
    [Range(MinimumFragmentSizeScale, MaximumFragmentSizeScale)]
    [Tooltip("Target length scale near the impact point. This does not measure or enforce fragment volume.")]
    public float nearFragmentSizeScale = DefaultNearFragmentSizeScale;

    //GameCapstoneDesign
    [Range(MinimumFragmentSizeScale, MaximumFragmentSizeScale)]
    [Tooltip("Target length scale toward the rear of the fracture region. This does not measure or enforce fragment volume.")]
    public float farFragmentSizeScale = DefaultFarFragmentSizeScale;

    //GameCapstoneDesign
    [Range(MinimumSizeMultiplier, MaximumSizeMultiplier)]
    [Tooltip("Target length multiplier along the impact direction.")]
    public float depthSizeMultiplier = DefaultSizeMultiplier;

    //GameCapstoneDesign
    [Range(MinimumSizeMultiplier, MaximumSizeMultiplier)]
    [Tooltip("Target length multiplier along the first transverse grid axis.")]
    public float widthSizeMultiplier = DefaultSizeMultiplier;

    //GameCapstoneDesign
    [Range(MinimumSizeMultiplier, MaximumSizeMultiplier)]
    [Tooltip("Target length multiplier along the second transverse grid axis.")]
    public float heightSizeMultiplier = DefaultSizeMultiplier;

    //GameCapstoneDesign
    [Range(MinimumPositionJitterRatio, MaximumPositionJitterRatio)]
    [Tooltip("Maximum split-position offset relative to the local target length.")]
    public float positionJitterRatio = DefaultPositionJitterRatio;

    //GameCapstoneDesign
    [Range(MinimumAngleJitterDegrees, MaximumAngleJitterDegrees)]
    [Tooltip("Maximum angular deviation from the selected directional grid axis.")]
    public float angleJitterDegrees = DefaultAngleJitterDegrees;

    //GameCapstoneDesign
    [Tooltip("Additional deterministic seed used for directional grid jitter.")]
    public int jitterSeed;

    //GameCapstoneDesign
    // Older serialized scenes contain zero for newly-added fields. Resolve those
    // values here instead of requiring every existing prefab to be re-authored.
    public float ResolvedMinimumThicknessRatio =>
        minimumFragmentThicknessRatio > 0f
            ? Mathf.Clamp(minimumFragmentThicknessRatio, MinimumThicknessRatio, MaximumThicknessRatio)
            : DefaultMinimumThicknessRatio;

    public float ResolvedMaximumAspectRatio =>
        maximumAspectRatio > MinimumAspectRatio ? maximumAspectRatio : DefaultMaximumAspectRatio;

    public float ResolvedMinimumSplitBalance =>
        minimumSplitBalance > 0f
            ? Mathf.Clamp(minimumSplitBalance, MinimumSplitBalance, MaximumSplitBalance)
            : DefaultMinimumSplitBalance;

    public int ResolvedMaximumPlaneAttempts =>
        maximumPlaneAttempts > 0
            ? Mathf.Clamp(maximumPlaneAttempts, MinimumPlaneAttempts, MaximumPlaneAttempts)
            : DefaultMaximumPlaneAttempts;

    //GameCapstoneDesign
    public float ResolvedTargetFragmentWorldSize =>
        targetFragmentWorldSize > 0f ? targetFragmentWorldSize : DefaultTargetFragmentWorldSize;

    public int ResolvedMaximumGeneratedFragments =>
        maximumGeneratedFragments > 1
            ? Mathf.Clamp(maximumGeneratedFragments, MinimumGeneratedFragments, MaximumGeneratedFragments)
            : DefaultMaximumGeneratedFragments;

    public float ResolvedNearFragmentSizeScale =>
        nearFragmentSizeScale > 0f
            ? Mathf.Clamp(nearFragmentSizeScale, MinimumFragmentSizeScale, MaximumFragmentSizeScale)
            : DefaultNearFragmentSizeScale;

    public float ResolvedFarFragmentSizeScale =>
        farFragmentSizeScale > 0f
            ? Mathf.Clamp(farFragmentSizeScale, MinimumFragmentSizeScale, MaximumFragmentSizeScale)
            : DefaultFarFragmentSizeScale;

    public float ResolvedDepthSizeMultiplier =>
        depthSizeMultiplier > 0f ? Mathf.Clamp(depthSizeMultiplier, MinimumSizeMultiplier, MaximumSizeMultiplier) : DefaultSizeMultiplier;

    public float ResolvedWidthSizeMultiplier =>
        widthSizeMultiplier > 0f ? Mathf.Clamp(widthSizeMultiplier, MinimumSizeMultiplier, MaximumSizeMultiplier) : DefaultSizeMultiplier;

    public float ResolvedHeightSizeMultiplier =>
        heightSizeMultiplier > 0f ? Mathf.Clamp(heightSizeMultiplier, MinimumSizeMultiplier, MaximumSizeMultiplier) : DefaultSizeMultiplier;

    public float ResolvedPositionJitterRatio =>
        Mathf.Clamp(positionJitterRatio, MinimumPositionJitterRatio, MaximumPositionJitterRatio);

    public float ResolvedAngleJitterDegrees =>
        Mathf.Clamp(angleJitterDegrees, MinimumAngleJitterDegrees, MaximumAngleJitterDegrees);

    public InteriorFractureOptions()
    {
        enabled = true;
        targetFragmentWorldSize = DefaultTargetFragmentWorldSize;
        maximumGeneratedFragments = DefaultMaximumGeneratedFragments;
        centerBias = 0.65f;
        minimumFragmentThicknessRatio = DefaultMinimumThicknessRatio;
        maximumAspectRatio = DefaultMaximumAspectRatio;
        minimumSplitBalance = DefaultMinimumSplitBalance;
        maximumPlaneAttempts = DefaultMaximumPlaneAttempts;
        nearFragmentSizeScale = DefaultNearFragmentSizeScale;
        farFragmentSizeScale = DefaultFarFragmentSizeScale;
        depthSizeMultiplier = DefaultSizeMultiplier;
        widthSizeMultiplier = DefaultSizeMultiplier;
        heightSizeMultiplier = DefaultSizeMultiplier;
        positionJitterRatio = DefaultPositionJitterRatio;
        angleJitterDegrees = DefaultAngleJitterDegrees;
        jitterSeed = 0;
    }
}
