using System;
using UnityEngine;

//GameCapstoneDesign
[Serializable]
public sealed class ImpactSurfacePropagationOptions
{
    [Tooltip("Calculate connected surface influence around the mapped impact triangle.")]
    public bool enabled = true;

    [Tooltip("Draw the most recent influenced triangles when the controller is selected.")]
    public bool drawGizmos = true;

    [Tooltip("Write one influence summary for each mapped renderer.")]
    public bool logSummary;

    [Min(0.1f)] public float radiusMultiplier = 1.5f;
    [Min(0.001f)] public float referenceImpactStrength = 4f;
    [Min(0.001f)] public float referenceKineticEnergy = 8f;
    [Range(0.1f, 1f)] public float minimumEnergyScale = 0.65f;
    [Range(1f, 4f)] public float maximumEnergyScale = 2f;
    [Range(0f, 0.9f)] public float directionBias = 0.35f;
    //GameCapstoneDesign
    [Tooltip("Apply direction bias along both signs of the selected surface axis. Used by blade impacts.")]
    public bool bidirectionalDirectionBias;
    [Range(-1f, 1f)] public float minimumAdjacentNormalDot = 0.1f;
    [Min(0f)] public float normalDiscontinuityPenalty = 2f;
    [Min(0.1f)] public float distanceFalloffExponent = 1.5f;
    [Range(0.001f, 1f)] public float minimumInfluence = 0.08f;
    [Min(1)] public int maximumTriangleCount = 2048;

    //GameCapstoneDesign: Resolve zero values from older serialized scenes.
    public float ResolvedRadiusMultiplier => radiusMultiplier > 0f ? radiusMultiplier : 1.5f;
    public float ResolvedReferenceImpactStrength =>
        referenceImpactStrength > 0f ? referenceImpactStrength : 4f;
    public float ResolvedReferenceKineticEnergy =>
        referenceKineticEnergy > 0f ? referenceKineticEnergy : 8f;
    public float ResolvedMinimumEnergyScale =>
        minimumEnergyScale > 0f ? Mathf.Clamp(minimumEnergyScale, 0.1f, 1f) : 0.65f;
    public float ResolvedMaximumEnergyScale =>
        maximumEnergyScale >= 1f ? Mathf.Clamp(maximumEnergyScale, 1f, 4f) : 2f;
    public float ResolvedDirectionBias => Mathf.Clamp(directionBias, 0f, 0.9f);
    public float ResolvedMinimumAdjacentNormalDot =>
        minimumAdjacentNormalDot == 0f ? 0.1f : Mathf.Clamp(minimumAdjacentNormalDot, -1f, 1f);
    public float ResolvedNormalDiscontinuityPenalty => Mathf.Max(0f, normalDiscontinuityPenalty);
    public float ResolvedDistanceFalloffExponent =>
        distanceFalloffExponent > 0f ? distanceFalloffExponent : 1.5f;
    public float ResolvedMinimumInfluence =>
        minimumInfluence > 0f ? Mathf.Clamp01(minimumInfluence) : 0.08f;
    public int ResolvedMaximumTriangleCount =>
        maximumTriangleCount > 0 ? maximumTriangleCount : 2048;
}
