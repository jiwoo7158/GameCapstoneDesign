using System;
using UnityEngine;

//GameCapstoneDesign
[Serializable]
public sealed class FragmentSeparationOptions
{
    [Tooltip("Select only some interior pieces as physical debris.")]
    public bool enabled;

    [Min(0f)]
    [Tooltip("Impacts below this strength do not change the character mesh.")]
    public float minimumImpactStrength;

    [Min(0.001f)]
    [Tooltip("Impacts at or above this strength detach every interior piece.")]
    public float fullSeparationImpactStrength;

    [Range(0f, 2f)]
    [Tooltip("Raises the priority of pieces containing imported exterior surface triangles.")]
    public float externalSurfaceWeight;

    [Range(0f, 2f)]
    [Tooltip("Lowers the priority of pieces that still touch the retained body boundary.")]
    public float bodyConnectionPenalty;

    public FragmentSeparationOptions()
    {
        enabled = true;
        minimumImpactStrength = 0.5f;
        fullSeparationImpactStrength = 4f;
        externalSurfaceWeight = 0.75f;
        bodyConnectionPenalty = 0.5f;
    }
}
