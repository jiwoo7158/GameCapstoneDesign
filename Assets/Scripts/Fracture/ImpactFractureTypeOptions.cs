using System;
using UnityEngine;

//GameCapstoneDesign
public enum ImpactFractureType
{
    Default,
    Penetrating,
    Blunt,
    Blade
}

//GameCapstoneDesign
[Serializable]
public sealed class ImpactFractureProfile
{
    [Min(0.1f)] public float propagationRadiusScale = 1f;
    [Range(0f, 0.9f)] public float directionBias = 0.35f;
    public bool bidirectionalDirectionBias;
    [Min(0f)] public float normalPenaltyScale = 1f;
    [Min(0.1f)] public float distanceFalloffScale = 1f;

    [Min(0.1f)] public float cageTangentScale = 1f;
    [Min(0.1f)] public float cageBitangentScale = 1f;
    [Min(0.1f)] public float penetrationDepthScale = 1f;

    [Min(0.1f)] public float targetFragmentSizeScale = 1f;
    [Tooltip("Retained for serialized compatibility. The current Jittered Grid fragmentation does not use this value.")]
    [Range(0.1f, 0.9f)] public float centerBias = 0.65f;
    [Min(0.1f)] public float separationStrengthScale = 1f;
    [Min(0f)] public float debrisVelocityScale = 0.2f;

    public static ImpactFractureProfile CreateDefault()
    {
        return new ImpactFractureProfile();
    }

    public static ImpactFractureProfile CreatePenetrating()
    {
        return new ImpactFractureProfile
        {
            propagationRadiusScale = 0.75f,
            directionBias = 0.55f,
            normalPenaltyScale = 1.15f,
            distanceFalloffScale = 1.15f,
            cageTangentScale = 0.8f,
            cageBitangentScale = 0.8f,
            penetrationDepthScale = 1.65f,
            targetFragmentSizeScale = 0.8f,
            centerBias = 0.72f,
            separationStrengthScale = 1.15f,
            debrisVelocityScale = 0.35f
        };
    }

    public static ImpactFractureProfile CreateBlunt()
    {
        return new ImpactFractureProfile
        {
            propagationRadiusScale = 1.35f,
            directionBias = 0.1f,
            normalPenaltyScale = 0.75f,
            distanceFalloffScale = 0.8f,
            cageTangentScale = 1.2f,
            cageBitangentScale = 1.2f,
            penetrationDepthScale = 0.75f,
            targetFragmentSizeScale = 1.35f,
            centerBias = 0.5f,
            separationStrengthScale = 0.9f,
            debrisVelocityScale = 0.18f
        };
    }

    public static ImpactFractureProfile CreateBlade()
    {
        return new ImpactFractureProfile
        {
            propagationRadiusScale = 1.15f,
            directionBias = 0.75f,
            bidirectionalDirectionBias = true,
            normalPenaltyScale = 1.25f,
            distanceFalloffScale = 1f,
            cageTangentScale = 1.25f,
            cageBitangentScale = 0.45f,
            penetrationDepthScale = 0.6f,
            targetFragmentSizeScale = 1.1f,
            centerBias = 0.55f,
            separationStrengthScale = 1f,
            debrisVelocityScale = 0.12f
        };
    }
}

//GameCapstoneDesign
[Serializable]
public sealed class ImpactFractureTypeOptions
{
    public ImpactFractureProfile defaultProfile = ImpactFractureProfile.CreateDefault();
    public ImpactFractureProfile penetratingProfile = ImpactFractureProfile.CreatePenetrating();
    public ImpactFractureProfile bluntProfile = ImpactFractureProfile.CreateBlunt();
    public ImpactFractureProfile bladeProfile = ImpactFractureProfile.CreateBlade();

    public ImpactFractureProfile Resolve(ImpactFractureType type)
    {
        ImpactFractureProfile profile = type switch
        {
            ImpactFractureType.Penetrating => penetratingProfile,
            ImpactFractureType.Blunt => bluntProfile,
            ImpactFractureType.Blade => bladeProfile,
            _ => defaultProfile
        };

        return profile ?? ImpactFractureProfile.CreateDefault();
    }
}
