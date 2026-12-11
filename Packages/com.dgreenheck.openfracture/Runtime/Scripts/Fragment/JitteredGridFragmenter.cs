using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Subdivides an already-extracted local fracture interior with impact-aligned
/// Jittered Grid planes until candidates meet a world-space size target or a
/// quality/work safety limit. Candidate count follows the affected geometry
/// rather than a fixed request.
/// </summary>
public static class JitteredGridFragmenter
{
    // Internal grid cuts need paired-face lineage too. A negative operation ID
    // keeps these caps distinct from cage/body boundaries used by selection.
    private static int nextInternalBoundaryPairId;

    // Local to one Fragment invocation. SliceWithResult builds new children;
    // it does not change the candidate's positions/triangle buffers. Accepted
    // children receive new snapshots; failed attempts retain the original one.
    private sealed class CandidateGeometry
    {
        internal readonly FragmentData Fragment;
        internal readonly List<Vector3> Positions;
        internal readonly FragmentQualityMetrics Quality;
        private bool boundsCalculated;

        private CandidateGeometry(FragmentData fragment, List<Vector3> positions, FragmentQualityMetrics quality)
        { Fragment = fragment; Positions = positions; Quality = quality; }

        internal static bool TryCreate(FragmentData fragment, FragmentQualityBasis basis, out CandidateGeometry geometry)
        {
            geometry = null;
            if (!HasUsableGeometry(fragment)) return false;
            List<Vector3> positions = FragmentQualityValidator.CaptureReferencedPositions(fragment);
            if (!FragmentQualityValidator.TryMeasure(positions, basis, out var quality)) return false;
            geometry = new CandidateGeometry(fragment, positions, quality);
            return true;
        }

        internal Bounds GetBounds()
        {
            if (!boundsCalculated) { Fragment.CalculateBounds(); boundsCalculated = true; }
            return Fragment.Bounds;
        }
    }

    //GameCapstoneDesign
    private readonly struct SplitSelection
    {
        public int FragmentIndex { get; }
        public int AxisIndex { get; }
        public float TargetWorldLength { get; }

        public SplitSelection(int fragmentIndex, int axisIndex, float targetWorldLength)
        {
            FragmentIndex = fragmentIndex;
            AxisIndex = axisIndex;
            TargetWorldLength = targetWorldLength;
        }
    }

    //GameCapstoneDesign
    public static List<FragmentData> Fragment(
        FragmentData source,
        Vector3 impactPoint,
        Vector3 impactDirection,
        InteriorFractureOptions options,
        Vector2 textureScale,
        Vector2 textureOffset)
    {
        return Fragment(
            source,
            impactPoint,
            impactDirection,
            options,
            textureScale,
            textureOffset,
            null,
            // Identify the internal Jittered Grid subdivision in boundary diagnostics.
            "Jittered Grid");
    }

    //GameCapstoneDesign
    /// <summary>
    /// Subdivides the interior with boundary diagnostics and the configured
    /// geometry quality checks. Cuts require emitted caps and complete triangulation
    /// of extracted natural loops; failed recovered paths remain local diagnostics.
    /// </summary>
    public static List<FragmentData> Fragment(
        FragmentData source,
        Vector3 impactPoint,
        Vector3 impactDirection,
        InteriorFractureOptions options,
        Vector2 textureScale,
        Vector2 textureOffset,
        CutBoundaryDiagnosticSummary diagnosticSummary,
        string diagnosticStage)
    {
        return Fragment(
            source,
            impactPoint,
            impactDirection,
            options,
            textureScale,
            textureOffset,
            diagnosticSummary,
            diagnosticStage,
            1f,
            int.MaxValue,
            SliceOptions.DefaultCutBoundarySimplificationRatio,
            out _);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Budgeted adaptive subdivision. Slice attempts are counted only when the
    /// mesh slicer is actually invoked, and the current valid fragments are
    /// returned when the shared request budget is exhausted.
    /// </summary>
    public static List<FragmentData> Fragment(
        FragmentData source,
        Vector3 impactPoint,
        Vector3 impactDirection,
        InteriorFractureOptions options,
        Vector2 textureScale,
        Vector2 textureOffset,
        CutBoundaryDiagnosticSummary diagnosticSummary,
        string diagnosticStage,
        float localToWorldScale,
        int maximumSliceAttempts,
        float boundarySimplificationRatio,
        out int sliceAttempts)
    {
        sliceAttempts = 0;
        var fragments = new List<FragmentData>();
        if (!HasUsableGeometry(source))
        {
            return fragments;
        }

        fragments.Add(source);
        if (options == null || !options.enabled)
        {
            return fragments;
        }

        Vector3 primaryAxis = impactDirection.sqrMagnitude > Mathf.Epsilon
            ? impactDirection.normalized
            : Vector3.forward;
        var qualityBasis = new FragmentQualityBasis(primaryAxis);
        if (!CandidateGeometry.TryCreate(source, qualityBasis, out CandidateGeometry sourceGeometry))
        {
            return fragments;
        }
        FragmentQualityMetrics referenceQuality = sourceGeometry.Quality;
        if (source.CageBoundary == null) source.CageBoundary = new MeshSlicer.CageBoundaryContext();
        var candidateGeometry = new List<CandidateGeometry> { sourceGeometry };

        int maximumCandidateCount = options.ResolvedMaximumGeneratedFragments;
        float targetWorldSize = options.ResolvedTargetFragmentWorldSize;
        float resolvedWorldScale = Mathf.Max(Mathf.Abs(localToWorldScale), 0.0001f);
        var unsplittable = new HashSet<FragmentData>();

        //GameCapstoneDesign: The impact-aligned grid uses directional lengths
        // only. It intentionally performs no geometric or projected-volume
        // measurement and does not attempt to preserve an exact volume ratio.
        float impactDepthProjection = Vector3.Dot(impactPoint, qualityBasis.Primary);
        if (!FragmentQualityValidator.TryGetProjectionRange(
                sourceGeometry.Positions,
                qualityBasis.Primary,
                out float sourceDepthMinimum,
                out float sourceDepthMaximum))
        {
            return fragments;
        }

        float maximumDepthDistance = Mathf.Max(
            Mathf.Abs(sourceDepthMinimum - impactDepthProjection),
            Mathf.Abs(sourceDepthMaximum - impactDepthProjection),
            Mathf.Epsilon);

        int resolvedSliceAttemptLimit = Mathf.Max(0, maximumSliceAttempts);
        while (fragments.Count < maximumCandidateCount &&
               sliceAttempts < resolvedSliceAttemptLimit)
        {
            if (!TryFindSplitCandidate(
                    candidateGeometry,
                    unsplittable,
                    impactPoint,
                    qualityBasis,
                    targetWorldSize,
                    resolvedWorldScale,
                    impactDepthProjection,
                    maximumDepthDistance,
                    options,
                    out SplitSelection selection))
            {
                break;
            }

            FragmentData candidate = fragments[selection.FragmentIndex];
            CandidateGeometry geometry = candidateGeometry[selection.FragmentIndex];

            bool splitSucceeded = false;
            for (int attempt = 0;
                 attempt < options.ResolvedMaximumPlaneAttempts &&
                 sliceAttempts < resolvedSliceAttemptLimit;
                 attempt++)
            {
                uint jitterState = CreateJitterState(
                    options.jitterSeed,
                    impactPoint,
                    geometry.GetBounds(),
                    fragments.Count - 1,
                    attempt);
                Vector3 normal = CreateJitteredNormal(
                    qualityBasis,
                    selection.AxisIndex,
                    options.ResolvedAngleJitterDegrees,
                    ref jitterState);

                if (!TryCreateJitteredPlaneOrigin(
                        geometry,
                        normal,
                        selection.TargetWorldLength / resolvedWorldScale,
                        options.ResolvedPositionJitterRatio,
                        options.ResolvedMinimumSplitBalance,
                        ref jitterState,
                        out Vector3 planeOrigin))
                {
                    continue;
                }

                MeshSlicer.CageBoundaryContext boundary = candidate.CageBoundary;
                FragmentData input = boundary?.BeginGridSlice(candidate) ?? candidate;
                bool accepted = false;
                try
                {
                    sliceAttempts++;
                    MeshSliceResult sliceResult = MeshSlicer.SliceWithResult(
                        input,
                        normal,
                        planeOrigin,
                        textureScale,
                        textureOffset,
                        -1,
                        -1,
                        System.Threading.Interlocked.Increment(ref nextInternalBoundaryPairId),
                        out FragmentData top,
                        out FragmentData bottom,
                        diagnosticSummary?.CaptureDetails == true,
                        boundarySimplificationRatio,
                        deferCutRegionCommit: true);

                    diagnosticSummary?.Record(
                        sliceResult,
                        $"{diagnosticStage}, split {fragments.Count}, attempt {attempt + 1}");

                    //GameCapstoneDesign
                    // The existing slicer remains the only cutting implementation.
                    // Require emitted caps and complete triangulation of natural
                    // closed loops. A failed best-effort recovered chain remains a
                    // local diagnostic and does not discard independent valid caps.
                    if (!HasUsableCutFaces(sliceResult) ||
                        !CandidateGeometry.TryCreate(top, qualityBasis, out CandidateGeometry topGeometry) ||
                        !CandidateGeometry.TryCreate(bottom, qualityBasis, out CandidateGeometry bottomGeometry) ||
                        !FragmentQualityValidator.IsAcceptable(
                            topGeometry.Quality,
                            referenceQuality,
                            options) ||
                        !FragmentQualityValidator.IsAcceptable(
                            bottomGeometry.Quality,
                            referenceQuality,
                            options))
                    {
                        continue;
                    }

                    topGeometry.GetBounds();
                    bottomGeometry.GetBounds();
                    // Only the accepted attempt publishes its new region subdivisions.
                    // Both outputs share this attempt-local commit flag.
                    boundary?.EndGridSlice(top, bottom, true);
                    accepted = true;
                    top.CommitCutRegions();
                    fragments[selection.FragmentIndex] = top;
                    fragments.Add(bottom);
                    candidateGeometry[selection.FragmentIndex] = topGeometry;
                    candidateGeometry.Add(bottomGeometry);
                    splitSucceeded = true;
                    break;
                }
                finally
                {
                    if (!accepted) boundary?.EndGridSlice(null, null, false);
                }
            }

            if (!splitSucceeded)
            {
                unsplittable.Add(candidate);
            }
        }

        return fragments;
    }

    //GameCapstoneDesign
    private static bool HasUsableCutFaces(MeshSliceResult result)
    {
        CutBoundaryDiagnostics diagnostics = result?.Diagnostics;
        return result != null &&
               result.HadCutSegments &&
               diagnostics != null &&
               result.IsSafe &&
               diagnostics.TriangulationFailureCount == 0 &&
               diagnostics.GeneratedCapTriangleCount > 0;
    }

    //GameCapstoneDesign
    private static bool TryFindSplitCandidate(
        IReadOnlyList<CandidateGeometry> fragments,
        HashSet<FragmentData> unsplittable,
        Vector3 impactPoint,
        FragmentQualityBasis qualityBasis,
        float targetWorldSize,
        float localToWorldScale,
        float impactDepthProjection,
        float maximumDepthDistance,
        InteriorFractureOptions options,
        out SplitSelection selection)
    {
        selection = default;
        int bestIndex = -1;
        int bestAxis = -1;
        float bestTargetWorldLength = targetWorldSize;
        float bestExcessRatio = 1f;
        float bestDistance = float.PositiveInfinity;

        for (int i = 0; i < fragments.Count; i++)
        {
            CandidateGeometry geometry = fragments[i];
            FragmentData fragment = geometry.Fragment;
            if (fragment == null || unsplittable.Contains(fragment))
            {
                continue;
            }

            FragmentQualityMetrics quality = geometry.Quality;
            Bounds bounds = geometry.GetBounds();
            float distance = Vector3.Distance(bounds.center, impactPoint);
            float candidateDepthProjection = Vector3.Dot(
                bounds.center,
                qualityBasis.Primary);
            float normalizedDepth = Mathf.Clamp01(
                Mathf.Abs(candidateDepthProjection - impactDepthProjection) /
                maximumDepthDistance);
            float locationScale = Mathf.Lerp(
                options.ResolvedNearFragmentSizeScale,
                options.ResolvedFarFragmentSizeScale,
                normalizedDepth);

            Vector3 targetWorldLengths = new Vector3(
                targetWorldSize * locationScale * options.ResolvedDepthSizeMultiplier,
                targetWorldSize * locationScale * options.ResolvedWidthSizeMultiplier,
                targetWorldSize * locationScale * options.ResolvedHeightSizeMultiplier);
            Vector3 worldLengths = quality.ProjectedSize * localToWorldScale;

            int axisIndex = 0;
            float excessRatio = worldLengths.x /
                                Mathf.Max(targetWorldLengths.x, Mathf.Epsilon);
            float widthExcess = worldLengths.y /
                                Mathf.Max(targetWorldLengths.y, Mathf.Epsilon);
            if (widthExcess > excessRatio)
            {
                axisIndex = 1;
                excessRatio = widthExcess;
            }

            float heightExcess = worldLengths.z /
                                 Mathf.Max(targetWorldLengths.z, Mathf.Epsilon);
            if (heightExcess > excessRatio)
            {
                axisIndex = 2;
                excessRatio = heightExcess;
            }

            if (excessRatio <= 1f + Mathf.Epsilon)
            {
                continue;
            }

            // Size excess is the primary criterion. Impact proximity is used
            // only as a deterministic tie breaker between equally oversized
            // candidates; it never forces repeated central subdivision.
            bool isBetter = excessRatio > bestExcessRatio + Mathf.Epsilon;
            bool isEqualButCloser = Mathf.Abs(excessRatio - bestExcessRatio) <=
                                    Mathf.Epsilon &&
                                    distance < bestDistance - Mathf.Epsilon;
            if (isBetter || isEqualButCloser)
            {
                bestIndex = i;
                bestAxis = axisIndex;
                bestExcessRatio = excessRatio;
                bestDistance = distance;
                bestTargetWorldLength = axisIndex == 0
                    ? targetWorldLengths.x
                    : axisIndex == 1
                        ? targetWorldLengths.y
                        : targetWorldLengths.z;
            }
        }

        if (bestIndex < 0 || bestAxis < 0)
        {
            return false;
        }

        selection = new SplitSelection(
            bestIndex,
            bestAxis,
            bestTargetWorldLength);
        return true;
    }

    //GameCapstoneDesign
    private static bool TryCreateJitteredPlaneOrigin(
        CandidateGeometry candidate,
        Vector3 normal,
        float targetLocalLength,
        float positionJitterRatio,
        float minimumSplitBalance,
        ref uint jitterState,
        out Vector3 planeOrigin)
    {
        planeOrigin = default;
        if (!FragmentQualityValidator.TryGetProjectionRange(
                candidate.Positions,
                normal,
                out float minimum,
                out float maximum))
        {
            return false;
        }

        float span = maximum - minimum;
        float margin = span * Mathf.Clamp(minimumSplitBalance, 0.05f, 0.45f);
        float allowedMinimum = minimum + margin;
        float allowedMaximum = maximum - margin;
        if (allowedMaximum - allowedMinimum <= Mathf.Epsilon)
        {
            return false;
        }

        Vector3 normalizedNormal = normal.normalized;
        float centerProjection = (minimum + maximum) * 0.5f;
        float maximumOffset = Mathf.Max(0f, targetLocalLength) *
                              Mathf.Clamp(positionJitterRatio, 0f, 0.25f);
        float jitterOffset = NextSignedValue(ref jitterState) * maximumOffset;
        float targetProjection = Mathf.Clamp(
            centerProjection + jitterOffset,
            allowedMinimum,
            allowedMaximum);

        Vector3 center = candidate.GetBounds().center;
        planeOrigin = center + normalizedNormal *
            (targetProjection - Vector3.Dot(center, normalizedNormal));
        return true;
    }

    //GameCapstoneDesign
    private static Vector3 CreateJitteredNormal(
        FragmentQualityBasis basis,
        int axisIndex,
        float maximumAngleDegrees,
        ref uint jitterState)
    {
        Vector3 baseAxis;
        Vector3 firstPerpendicular;
        Vector3 secondPerpendicular;
        switch (axisIndex)
        {
            case 1:
                baseAxis = basis.Tangent;
                firstPerpendicular = basis.Primary;
                secondPerpendicular = basis.Bitangent;
                break;
            case 2:
                baseAxis = basis.Bitangent;
                firstPerpendicular = basis.Primary;
                secondPerpendicular = basis.Tangent;
                break;
            default:
                baseAxis = basis.Primary;
                firstPerpendicular = basis.Tangent;
                secondPerpendicular = basis.Bitangent;
                break;
        }

        float maximumRadians = Mathf.Deg2Rad *
                               Mathf.Clamp(maximumAngleDegrees, 0f, 20f);
        if (maximumRadians <= Mathf.Epsilon)
        {
            return baseAxis;
        }

        float angle = NextUnitValue(ref jitterState) * maximumRadians;
        float azimuth = NextUnitValue(ref jitterState) * Mathf.PI * 2f;
        Vector3 tiltDirection =
            firstPerpendicular * Mathf.Cos(azimuth) +
            secondPerpendicular * Mathf.Sin(azimuth);
        return (baseAxis * Mathf.Cos(angle) +
                tiltDirection * Mathf.Sin(angle)).normalized;
    }

    //GameCapstoneDesign
    private static uint CreateJitterState(
        int configuredSeed,
        Vector3 impactPoint,
        Bounds candidateBounds,
        int splitIndex,
        int attempt)
    {
        uint state = unchecked((uint)configuredSeed) ^ 2166136261u;
        state = MixHash(state, Quantize(impactPoint.x));
        state = MixHash(state, Quantize(impactPoint.y));
        state = MixHash(state, Quantize(impactPoint.z));
        state = MixHash(state, Quantize(candidateBounds.center.x));
        state = MixHash(state, Quantize(candidateBounds.center.y));
        state = MixHash(state, Quantize(candidateBounds.center.z));
        state = MixHash(state, Quantize(candidateBounds.size.x));
        state = MixHash(state, Quantize(candidateBounds.size.y));
        state = MixHash(state, Quantize(candidateBounds.size.z));
        state = MixHash(state, unchecked((uint)splitIndex));
        state = MixHash(state, unchecked((uint)attempt));
        return state != 0u ? state : 0x9E3779B9u;
    }

    private static uint Quantize(float value)
    {
        return unchecked((uint)Mathf.RoundToInt(value * 10000f));
    }

    private static uint MixHash(uint state, uint value)
    {
        state ^= value + 0x9E3779B9u + (state << 6) + (state >> 2);
        state ^= state >> 16;
        state *= 0x7FEB352Du;
        state ^= state >> 15;
        return state;
    }

    private static float NextUnitValue(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    private static float NextSignedValue(ref uint state)
    {
        return NextUnitValue(ref state) * 2f - 1f;
    }

    //GameCapstoneDesign
    private static bool HasUsableGeometry(FragmentData fragment)
    {
        return fragment != null &&
               fragment.Triangles != null &&
               fragment.vertexCount >= 3 &&
               fragment.triangleCount >= 3;
    }
}
