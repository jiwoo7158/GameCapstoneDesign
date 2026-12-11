using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
public sealed class FragmentSeparationResult
{
    private readonly List<FragmentData> attachedFragments = new List<FragmentData>();
    private readonly List<FragmentData> detachedFragments = new List<FragmentData>();

    public IReadOnlyList<FragmentData> AttachedFragments => attachedFragments;
    public IReadOnlyList<FragmentData> DetachedFragments => detachedFragments;

    internal void AddAttached(FragmentData fragment) => attachedFragments.Add(fragment);
    internal void AddDetached(FragmentData fragment) => detachedFragments.Add(fragment);
}

//GameCapstoneDesign
/// <summary>
/// Chooses which interior pieces become physics debris. Impact strength controls
/// the amount, while exterior exposure and contact with the retained body rank
/// each piece's separation priority.
/// </summary>
public static class SelectiveFragmentSeparator
{
    private sealed class Candidate
    {
        public FragmentData Fragment;
        public float Score;
    }

    //GameCapstoneDesign
    public static FragmentSeparationResult Select(
        IReadOnlyList<FragmentData> fragments,
        Vector3 impactPoint,
        float impactStrength,
        FragmentSeparationOptions options)
    {
        return Select(
            fragments,
            impactPoint,
            impactStrength,
            options,
            int.MaxValue);
    }

    //GameCapstoneDesign
    public static FragmentSeparationResult Select(
        IReadOnlyList<FragmentData> fragments,
        Vector3 impactPoint,
        float impactStrength,
        FragmentSeparationOptions options,
        int maximumDetachedFragments,
        int minimumAttachedFragments = 0)
    {
        var result = new FragmentSeparationResult();
        if (fragments == null || fragments.Count == 0)
        {
            return result;
        }

        if (options == null || !options.enabled)
        {
            int validFragmentCount = 0;
            foreach (FragmentData fragment in fragments)
            {
                if (fragment != null)
                {
                    validFragmentCount++;
                }
            }

            int disabledSelectionRequiredAttachedCount = Mathf.Clamp(
                minimumAttachedFragments,
                0,
                validFragmentCount);
            int allowedDetachedCount = Mathf.Min(
                Mathf.Max(0, maximumDetachedFragments),
                validFragmentCount - disabledSelectionRequiredAttachedCount);
            int detachedCount = 0;
            foreach (FragmentData fragment in fragments)
            {
                if (fragment != null)
                {
                    if (detachedCount < allowedDetachedCount)
                    {
                        result.AddDetached(fragment);
                        detachedCount++;
                    }
                    else
                    {
                        result.AddAttached(fragment);
                    }
                }
            }

            return result;
        }

        float minimumStrength = Mathf.Max(0f, options.minimumImpactStrength);
        float fullStrength = Mathf.Max(minimumStrength + Mathf.Epsilon, options.fullSeparationImpactStrength);
        if (impactStrength < minimumStrength)
        {
            foreach (FragmentData fragment in fragments)
            {
                if (fragment != null)
                {
                    result.AddAttached(fragment);
                }
            }

            return result;
        }

        float strengthRatio = Mathf.InverseLerp(minimumStrength, fullStrength, impactStrength);
        int detachCount = impactStrength >= fullStrength
            ? fragments.Count
            : Mathf.Clamp(Mathf.CeilToInt(Mathf.Lerp(1f, fragments.Count, strengthRatio)), 1, fragments.Count);

        var candidates = new List<Candidate>(fragments.Count);
        float maximumDistance = 0f;
        foreach (FragmentData fragment in fragments)
        {
            if (fragment == null)
            {
                continue;
            }

            fragment.CalculateBounds();
            maximumDistance = Mathf.Max(
                maximumDistance,
                Vector3.Distance(fragment.Bounds.center, impactPoint));
        }

        foreach (FragmentData fragment in fragments)
        {
            if (fragment == null)
            {
                continue;
            }

            bool hasExternalSurface = HasExternalSurface(fragment);
            bool touchesBodyBoundary = TouchesBodyBoundary(fragment);
            float distance = Vector3.Distance(fragment.Bounds.center, impactPoint);
            float proximity = maximumDistance > Mathf.Epsilon
                ? 1f - Mathf.Clamp01(distance / maximumDistance)
                : 1f;

            candidates.Add(new Candidate
            {
                Fragment = fragment,
                Score = proximity +
                        (hasExternalSurface ? options.externalSurfaceWeight : 0f) -
                        (touchesBodyBoundary ? options.bodyConnectionPenalty : 0f)
            });
        }

        candidates.Sort((left, right) => right.Score.CompareTo(left.Score));
        //GameCapstoneDesign
        // A topology island that is completely enclosed by the fracture cage has
        // no separately reconstructed outside body. Keep at least the requested
        // number of its lowest-priority pieces attached so island classification
        // cannot promote the whole island to debris in a single impact.
        int requiredAttachedCount = Mathf.Clamp(
            minimumAttachedFragments,
            0,
            candidates.Count);
        int maximumDetachCount = Mathf.Max(
            0,
            candidates.Count - requiredAttachedCount);
        detachCount = Mathf.Min(
            detachCount,
            candidates.Count,
            Mathf.Max(0, maximumDetachedFragments),
            maximumDetachCount);

        int selectedDetachedCount = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (selectedDetachedCount < detachCount)
            {
                result.AddDetached(candidates[i].Fragment);
                selectedDetachedCount++;
            }
            else
            {
                result.AddAttached(candidates[i].Fragment);
            }
        }

        return result;
    }

    //GameCapstoneDesign
    private static bool HasExternalSurface(FragmentData fragment)
    {
        //GameCapstoneDesign
        for (int subMeshIndex = 0;
             subMeshIndex < fragment.OriginalSubMeshCount;
             subMeshIndex++)
        {
            foreach (TriangleProvenance provenance in
                     fragment.TriangleProvenances[subMeshIndex])
            {
                if (provenance.surfaceType == FragmentSurfaceType.OriginalSurface)
                {
                    return true;
                }
            }
        }

        return false;
    }

    //GameCapstoneDesign
    private static bool TouchesBodyBoundary(FragmentData fragment)
    {
        foreach (TriangleProvenance provenance in
                 fragment.TriangleProvenances[fragment.CutFaceSubMeshIndex])
        {
            if (provenance.IsTrackedCutSurface)
            {
                return true;
            }
        }

        return false;
    }
}
