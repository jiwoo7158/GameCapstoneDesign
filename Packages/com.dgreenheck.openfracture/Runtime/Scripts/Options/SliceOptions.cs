using System;
using System.Collections.Generic;
using UnityEngine;

public enum CutBoundaryCorrectionMode
{
    Current = 0,
    Basic = 1,
    Custom = 2
}

[Flags]
public enum CutBoundaryFeatures
{
    None = 0,
    AdditionalWelding = 1,
    ShortEdgeMerging = 2,
    BoundarySimplification = 4,
    OpenChainRecovery = 8,
    All = AdditionalWelding | ShortEdgeMerging | BoundarySimplification | OpenChainRecovery
}

[Serializable]
public class SliceOptions
{
    public const float DefaultCutBoundarySimplificationRatio = 0.0025f;

    [Tooltip("Enables reslicing of fragments.")]
    public bool enableReslicing;

    [Tooltip("Maximum number of times a fragment can be re-sliced.")]
    [Range(1, 100)]
    public int maxResliceCount;

    [Tooltip("Enables detection of \"floating\" fragments when slicing non-convex meshes. This setting has no effect for convex meshes and should be disabled.")]
    public bool detectFloatingFragments;

    [Tooltip("The material to use for the inside faces")]
    public Material insideMaterial;
    
    [Tooltip("Scale factor to apply to texture coordinates")]
    public Vector2 textureScale;

    [Tooltip("Offset to apply to texture coordinates")]
    public Vector2 textureOffset;

    [Tooltip("Maximum directly-connected cut-boundary edge length to collapse, expressed as a ratio of that boundary's local span.")]
    [Range(0f, 0.05f)]
    public float cutBoundarySimplificationRatio = DefaultCutBoundarySimplificationRatio;

    public float ResolvedCutBoundarySimplificationRatio =>
        Mathf.Clamp(cutBoundarySimplificationRatio, 0f, 0.05f);

    [Header("Cut Boundary Comparison")]
    [Tooltip("Current: all existing corrections. Basic: essential cutting only. Custom: use the individual switches below. Does not change cage generation or fragmentation rules.")]
    public CutBoundaryCorrectionMode cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Current;

    [Header("Optional Corrections (Custom mode only)")]
    [Tooltip("Additional source-aware welding after intersection generation. Intersection reuse and boundary reference binding always remain enabled.")]
    public bool enableAdditionalCutVertexWelding = true;

    [Tooltip("Merge directly connected near-zero constraints. Required updates to both surfaces and deferred polygons run together with the merge.")]
    public bool enableShortCutEdgeMerging = true;

    [Tooltip("Collapse directly connected short boundary edges using Cut Boundary Simplification Ratio (default 0.25%). Shared surface/polygon updates run together with the collapse.")]
    public bool enableCutBoundarySimplification = true;

    [Tooltip("Allow the existing recovery of a single open chain by connecting its two endpoints. Natural closed-loop extraction always remains enabled.")]
    public bool enableOpenCutBoundaryRecovery = true;

    public CutBoundaryFeatures ResolvedCutBoundaryFeatures
    {
        get
        {
            if (cutBoundaryCorrectionMode == CutBoundaryCorrectionMode.Basic)
                return CutBoundaryFeatures.None;
            // Zero is the existing behavior, including older serialized scenes.
            if (cutBoundaryCorrectionMode != CutBoundaryCorrectionMode.Custom)
                return CutBoundaryFeatures.All;
            return (enableAdditionalCutVertexWelding ? CutBoundaryFeatures.AdditionalWelding : CutBoundaryFeatures.None)
                | (enableShortCutEdgeMerging ? CutBoundaryFeatures.ShortEdgeMerging : CutBoundaryFeatures.None)
                | (enableCutBoundarySimplification ? CutBoundaryFeatures.BoundarySimplification : CutBoundaryFeatures.None)
                | (enableOpenCutBoundaryRecovery ? CutBoundaryFeatures.OpenChainRecovery : CutBoundaryFeatures.None);
        }
    }

    [Tooltip("Enable if re-slicing should also invoke the callback functions.")]
    public bool invokeCallbacks;

    public SliceOptions()
    {
        this.enableReslicing = false;
        this.maxResliceCount = 1;
        this.insideMaterial = null;
        this.textureScale = Vector2.one;
        this.textureOffset = Vector2.zero;
        this.cutBoundarySimplificationRatio = DefaultCutBoundarySimplificationRatio;
        this.invokeCallbacks = false;
    }
}
