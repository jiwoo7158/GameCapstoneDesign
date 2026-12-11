using System.Collections.Generic;
using Capstone.CharacterDamage;
using UnityEngine;
using Capstone.Fragments;

public sealed class CharacterDestructionController : MonoBehaviour
{
    [SerializeField]
    private List<SkinnedMeshRenderer> skinnedMeshRenderers = new();

    [Header("Character Damage Integration")]
    [SerializeField]
    private BodyDamageModel damageModel;

    [Header("Skinned Mesh Slice Test")]
    [SerializeField]
    private SliceOptions testSliceOptions = new();

    [SerializeField]
    private Vector3 testSliceNormal = Vector3.right;

    [SerializeField]
    private Vector3 testSliceOriginOffset;

    [Header("Local Fracture Cage Test")]
    [SerializeField]
    private int testLocalCageRendererIndex;

    [SerializeField]
    private Vector3 testLocalCageCenterOffset;

    [SerializeField]
    private Vector3 testLocalCageSize = Vector3.one;

    [Header("Fragment Management")]
    [SerializeField] private FragmentRegistrationBridge fragmentRegistration;

    [Header("Impact Interior Fragmentation")]
    [SerializeField]
    private InteriorFractureOptions impactInteriorFractureOptions = new();

    [Header("Selective Fragment Separation")]
    [SerializeField]
    private FragmentSeparationOptions fragmentSeparationOptions = new();

    [Header("Synchronous Fracture Budget")]
    [SerializeField]
    private FractureComplexityOptions fractureComplexityOptions = new();

    [Header("Impact Surface Propagation")]
    [SerializeField]
    private ImpactSurfacePropagationOptions impactSurfacePropagationOptions = new();

    //GameCapstoneDesign
    [Header("Impact Fracture Types")]
    [SerializeField]
    private ImpactFractureTypeOptions impactFractureTypeOptions = new();

    //GameCapstoneDesign
    [Header("Impact Fracture Visualization")]
    [SerializeField]
    private ImpactFractureVisualizationOptions impactFractureVisualizationOptions = new();

    //GameCapstoneDesign
    [Header("Cut Boundary Diagnostics")]
    [SerializeField]
    private bool logCutBoundaryDiagnostics;

    private bool testSliceCompleted;
    private bool testLocalCageCompleted;
    private readonly List<ImpactSurfacePropagationResult> lastImpactPropagations = new();
    //GameCapstoneDesign
    private readonly List<ImpactFractureVisualizationSnapshot> lastFractureVisualizations = new();

    public IReadOnlyList<SkinnedMeshRenderer> SkinnedMeshRenderers => skinnedMeshRenderers;
    public IReadOnlyList<ImpactSurfacePropagationResult> LastImpactPropagations =>
        lastImpactPropagations;

    private void Awake()
    {
        if (damageModel == null)
        {
            damageModel = GetComponent<BodyDamageModel>();
        }

        RefreshSkinnedMeshRenderers();
    }

    [ContextMenu("Refresh Skinned Mesh Renderers")]
    public void RefreshSkinnedMeshRenderers()
    {
        skinnedMeshRenderers ??= new List<SkinnedMeshRenderer>();
        skinnedMeshRenderers.Clear();

        SkinnedMeshRenderer[] foundRenderers =
            GetComponentsInChildren<SkinnedMeshRenderer>(true);

        foreach (SkinnedMeshRenderer renderer in foundRenderers)
        {
            if (renderer != null && !skinnedMeshRenderers.Contains(renderer))
            {
                skinnedMeshRenderers.Add(renderer);
            }
        }
    }

    [ContextMenu("Validate Mesh And Skinning Data")]
    public void ValidateMeshAndSkinningData()
    {
        RefreshSkinnedMeshRenderers();

        if (skinnedMeshRenderers.Count == 0)
        {
            return;
        }

        foreach (SkinnedMeshRenderer renderer in skinnedMeshRenderers)
        {
            if (renderer == null)
            {
                continue;
            }

            Mesh mesh = renderer.sharedMesh;
            if (mesh == null)
            {
                continue;
            }

            if (!mesh.isReadable)
            {
                continue;
            }

            Vector3[] vertices = mesh.vertices;
            BoneWeight[] boneWeights = mesh.boneWeights;
            Matrix4x4[] bindPoses = mesh.bindposes;
            Transform[] bones = renderer.bones;

            bool vertexWeightsMatch = boneWeights.Length == vertices.Length;
            bool bonesMatchBindPoses = bones.Length == bindPoses.Length;

            _ = vertexWeightsMatch && bonesMatchBindPoses;
        }
    }

    [ContextMenu("Test Slice Skinned Mesh Renderers")]
    public void TestSliceSkinnedMeshRenderers()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (testSliceCompleted)
        {
            return;
        }

        if (skinnedMeshRenderers == null || skinnedMeshRenderers.Count == 0)
        {
            RefreshSkinnedMeshRenderers();
        }

        if (testSliceNormal.sqrMagnitude <= Mathf.Epsilon)
        {
            return;
        }

        if (!PrepareFragmentRegistration()) return;

        testSliceOptions ??= new SliceOptions();
        bool slicedAnyRenderer = false;

        // Use a snapshot so newly-created fragment renderers are not sliced again
        // during this test pass.
        var renderersToSlice = new List<SkinnedMeshRenderer>(skinnedMeshRenderers);
        foreach (SkinnedMeshRenderer renderer in renderersToSlice)
        {
            if (renderer == null || renderer.sharedMesh == null)
            {
                continue;
            }

            Mesh mesh = renderer.sharedMesh;
            Vector3 sliceOrigin = mesh.bounds.center + testSliceOriginOffset;

            IReadOnlyList<Renderer> fragments = Fragmenter.SliceSkinnedMesh(
                renderer,
                testSliceNormal,
                sliceOrigin,
                testSliceOptions);

            if (fragments.Count > 0)
            {
                fragmentRegistration?.RegisterGenerated(fragments);
                slicedAnyRenderer = true;
            }
        }

        testSliceCompleted = slicedAnyRenderer;
    }

    //GameCapstoneDesign
    [ContextMenu("Test Local Fracture Cage")]
    public void TestLocalFractureCage()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (testLocalCageCompleted)
        {
            return;
        }

        if (skinnedMeshRenderers == null || skinnedMeshRenderers.Count == 0)
        {
            RefreshSkinnedMeshRenderers();
        }

        if (skinnedMeshRenderers.Count == 0)
        {
            return;
        }

        int rendererIndex = Mathf.Clamp(testLocalCageRendererIndex, 0, skinnedMeshRenderers.Count - 1);
        SkinnedMeshRenderer renderer = skinnedMeshRenderers[rendererIndex];
        if (renderer == null || renderer.sharedMesh == null)
        {
            return;
        }

        Vector3 cageSize = new Vector3(
            Mathf.Abs(testLocalCageSize.x),
            Mathf.Abs(testLocalCageSize.y),
            Mathf.Abs(testLocalCageSize.z));

        if (cageSize.x <= Mathf.Epsilon ||
            cageSize.y <= Mathf.Epsilon ||
            cageSize.z <= Mathf.Epsilon)
        {
            return;
        }

        if (!PrepareFragmentRegistration()) return;

        testSliceOptions ??= new SliceOptions();
        Vector3 cageCenter = renderer.sharedMesh.bounds.center + testLocalCageCenterOffset;
        Plane[] cagePlanes = CreateBoxCagePlanes(cageCenter, cageSize);

        LocalFractureResult result = Fragmenter.FractureSkinnedMeshLocalCage(
            renderer,
            cagePlanes,
            testSliceOptions);

        if (!result.Succeeded)
        {
            return;
        }

        fragmentRegistration?.RegisterGenerated(result.DebrisRenderers);
        testLocalCageCompleted = true;
        RefreshSkinnedMeshRenderers();
    }

    private bool PrepareFragmentRegistration()
    {
        if (fragmentRegistration == null)
            TryGetComponent(out fragmentRegistration);
        // Existing fracture-only scenes remain usable without a registration bridge.
        if (fragmentRegistration == null) return true;
        if (fragmentRegistration.CanRegister(out string error)) return true;
        Debug.LogError($"[CharacterDestructionController] {error} Fracture cancelled before mesh changes.", this);
        return false;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Creates a local fracture cage from a projectile's world-space collision
    /// information and applies it to every renderer touched by the impact range.
    /// </summary>
    public bool TryApplyLocalFractureImpact(
        Vector3 impactPoint,
        Vector3 surfaceNormal,
        Vector3 travelDirection,
        float impactRadius,
        float penetrationDepth,
        float impactStrength,
        float impactSpeed = 0f,
        float projectileMass = 1f)
    {
        return TryApplyLocalFractureImpact(
            impactPoint,
            surfaceNormal,
            travelDirection,
            impactRadius,
            penetrationDepth,
            impactStrength,
            impactSpeed,
            projectileMass,
            ImpactFractureType.Default,
            Vector3.zero);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Applies one procedural impact profile without replacing the existing
    /// surface mapping, cage extraction, slicer, or fragment selection stages.
    /// </summary>
    public bool TryApplyLocalFractureImpact(
        Vector3 impactPoint,
        Vector3 surfaceNormal,
        Vector3 travelDirection,
        float impactRadius,
        float penetrationDepth,
        float impactStrength,
        float impactSpeed,
        float projectileMass,
        ImpactFractureType fractureType,
        Vector3 fractureAxis)
    {
        using var totalImpactMarker = FractureProfilerMarkers.TotalImpact.Auto();

        //GameCapstoneDesign: Projectile impacts are allowed to fracture the remaining mesh repeatedly.
        if (!Application.isPlaying)
        {
            return false;
        }

        if (impactRadius <= Mathf.Epsilon ||
            penetrationDepth <= Mathf.Epsilon ||
            surfaceNormal.sqrMagnitude <= Mathf.Epsilon ||
            travelDirection.sqrMagnitude <= Mathf.Epsilon)
        {
            Debug.LogWarning("파괴 실패: 충돌 정보가 올바르지 않습니다.", this);
            return false;
        }

        if (!PrepareFragmentRegistration()) return false;

        //GameCapstoneDesign: Capture the intact character before the first mesh
        // replacement so the merged damage system never records a fractured mesh
        // as its baseline when a projectile arrives during the first frame.
        if (damageModel == null)
        {
            damageModel = GetComponent<BodyDamageModel>();
        }

        if (damageModel != null && !damageModel.HasBaseline)
        {
            damageModel.CaptureBaseline();
        }

        RefreshSkinnedMeshRenderers();
        testSliceOptions ??= new SliceOptions();
        impactInteriorFractureOptions ??= new InteriorFractureOptions();
        fragmentSeparationOptions ??= new FragmentSeparationOptions();
        fractureComplexityOptions ??= new FractureComplexityOptions();
        impactSurfacePropagationOptions ??= new ImpactSurfacePropagationOptions();
        impactFractureTypeOptions ??= new ImpactFractureTypeOptions();
        impactFractureVisualizationOptions ??= new ImpactFractureVisualizationOptions();
        lastImpactPropagations.Clear();
        lastFractureVisualizations.Clear();

        ImpactFractureProfile fractureProfile =
            impactFractureTypeOptions.Resolve(fractureType);
        ImpactSurfacePropagationOptions runtimePropagationOptions =
            CreateRuntimePropagationOptions(
                impactSurfacePropagationOptions,
                fractureProfile,
                fractureType);
        InteriorFractureOptions runtimeInteriorOptions =
            CreateRuntimeInteriorOptions(
                impactInteriorFractureOptions,
                fractureProfile,
                fractureType);
        FragmentSeparationOptions runtimeSeparationOptions =
            CreateRuntimeSeparationOptions(fragmentSeparationOptions);
        Vector3 resolvedWorldFractureAxis = ResolveWorldFractureAxis(
            fractureType,
            fractureAxis,
            surfaceNormal,
            travelDirection);
        Vector3 propagationDirection = fractureType == ImpactFractureType.Blade
            ? resolvedWorldFractureAxis
            : travelDirection.normalized;
        float runtimePenetrationDepth = penetrationDepth *
            Mathf.Max(0.1f, fractureProfile.penetrationDepthScale);
        float runtimeSeparationStrength = impactStrength *
            Mathf.Max(0.1f, fractureProfile.separationStrengthScale);

        bool fracturedAnyRenderer = false;
        var generatedDebris = fragmentRegistration != null ? new List<Renderer>() : null;
        int createdDebrisCount = 0;
        int attemptedRendererCount = 0;
        float rangeSqr = impactRadius * impactRadius;
        var renderersToFracture = new List<SkinnedMeshRenderer>(skinnedMeshRenderers);

        foreach (SkinnedMeshRenderer renderer in renderersToFracture)
        {
            if (renderer == null || renderer.sharedMesh == null ||
                renderer.bounds.SqrDistance(impactPoint) > rangeSqr)
            {
                continue;
            }

            //GameCapstoneDesign
            // Locate the impact on the currently animated surface, then map the
            // same triangle back to the source mesh coordinates used for slicing.
            SkinnedMeshPoseMapper.ImpactMapping mappedImpact;
            Vector3[] posedPositions;
            var poseWatch = System.Diagnostics.Stopwatch.StartNew();
            bool mapped;
            using (FractureProfilerMarkers.PoseMapping.Auto())
            {
                mapped = SkinnedMeshPoseMapper.TryMapImpact(
                    renderer,
                    impactPoint,
                    surfaceNormal,
                    travelDirection,
                    Mathf.Max(0.05f, Mathf.Max(impactRadius, penetrationDepth)),
                    out mappedImpact, out posedPositions);
            }
            poseWatch.Stop();

            if (!mapped)
            {
                continue;
            }

            attemptedRendererCount++;

            ImpactSurfacePropagationResult propagation = null;
            var propagationWatch = System.Diagnostics.Stopwatch.StartNew();
            using (FractureProfilerMarkers.ImpactPropagation.Auto())
            {
                propagation = ImpactSurfacePropagation.Calculate(
                    renderer,
                    mappedImpact,
                    propagationDirection,
                    impactRadius,
                    impactStrength,
                    impactSpeed,
                    projectileMass,
                    runtimePropagationOptions, posedPositions);
            }
            propagationWatch.Stop();
            if (propagation == null || !propagation.Succeeded || propagation.Triangles.Count == 0)
            {
                continue;
            }
            lastImpactPropagations.Add(propagation);

            //GameCapstoneDesign
            // Build the actual fracture boundary from the connected triangles
            // reached by surface propagation. Do not silently fall back to the
            // old rectangular cage when the dynamic region cannot be formed.
            Vector3 sourceLocalShapeAxis = fractureType == ImpactFractureType.Blade
                ? renderer.transform.InverseTransformDirection(resolvedWorldFractureAxis).normalized
                : Vector3.zero;
            Vector3 worldShapeAxis = fractureType == ImpactFractureType.Blade
                ? resolvedWorldFractureAxis
                : Vector3.zero;
            if (!ImpactFractureCageBuilder.TryCreateSurfaceRegionPlanes(
                    renderer.transform,
                    renderer.sharedMesh,
                    propagation,
                    mappedImpact.CurrentPoseWorldPoint,
                    propagation.Triangles[0].WorldNormal,
                    travelDirection,
                    impactRadius,
                    runtimePenetrationDepth,
                    worldShapeAxis,
                    fractureProfile.cageTangentScale,
                    fractureProfile.cageBitangentScale,
                    out Plane[] cagePlanes))
            {
                continue;
            }

            //GameCapstoneDesign
            // Preserve the exact local planes passed to the slicer. This is a
            // diagnostic snapshot only and does not alter cage extraction.
            ImpactFractureVisualizationSnapshot visualization = null;
            int originalSubMeshCount = ResolveOriginalSubMeshCount(renderer);
            if (impactFractureVisualizationOptions.enabled)
            {
                visualization = ImpactFractureVisualizationSnapshot.CreateCurrentPose(
                    cagePlanes,
                    renderer.localToWorldMatrix,
                    mappedImpact.CurrentPoseWorldPoint,
                    travelDirection);
                lastFractureVisualizations.Add(visualization);
            }

            LocalFractureResult result = Fragmenter.FractureSkinnedMeshLocalCage(
                renderer,
                cagePlanes,
                testSliceOptions,
                runtimeInteriorOptions,
                runtimeSeparationOptions,
                mappedImpact.SourceLocalPoint,
                fractureType == ImpactFractureType.Blade &&
                sourceLocalShapeAxis.sqrMagnitude > Mathf.Epsilon
                    ? sourceLocalShapeAxis
                    : mappedImpact.SourceLocalTravelDirection,
                runtimeSeparationStrength,
                fractureComplexityOptions,
                propagation,
                logCutBoundaryDiagnostics, posedPositions);

            if (result.Performance != null)
            {
                result.Performance.SetPoseMappingMilliseconds(
                    poseWatch.Elapsed.TotalMilliseconds);
                result.Performance.SetImpactPropagation(
                    propagationWatch.Elapsed.TotalMilliseconds,
                    propagation?.Triangles.Count ?? 0);

            }

            // Keep one diagnostic entry per renderer request. Reuse the timings
            // already collected by the fracture pipeline for mode comparisons.
            if (!string.IsNullOrEmpty(result.CutBoundaryDiagnosticReport))
            {
                string timing = result.Performance?.ToSummary(renderer.name);
                Debug.Log(result.CutBoundaryDiagnosticReport +
                    (timing == null ? string.Empty : "\n" + timing), this);
            }

            if (result.Succeeded)
            {
                //GameCapstoneDesign
                // Capture only the already-generated cut-face submesh from the
                // resulting body/debris. No additional slicing is performed.
                visualization?.CaptureCutSurfaces(result, originalSubMeshCount);
                ApplyDebrisMotion(
                    result.DebrisRenderers,
                    impactPoint,
                    surfaceNormal,
                    travelDirection,
                    resolvedWorldFractureAxis,
                    fractureType,
                    impactSpeed,
                    fractureProfile.debrisVelocityScale);
                fracturedAnyRenderer = true;
                createdDebrisCount += result.DebrisRenderers.Count;
                if (generatedDebris != null) generatedDebris.AddRange(result.DebrisRenderers);
            }
        }

        if (fracturedAnyRenderer)
        {
            // Register detached debris once after all impact motion has been applied.
            if (generatedDebris != null) fragmentRegistration.RegisterGenerated(generatedDebris);
            RefreshSkinnedMeshRenderers();

            //GameCapstoneDesign: One projectile can fracture multiple skinned
            // renderers. Notify once after every renderer has adopted its final
            // remaining mesh so damage state changes are evaluated atomically.
            if (damageModel != null)
            {
                using (FractureProfilerMarkers.DamageNotification.Auto())
                {
                    damageModel.NotifyFracture(new BodyFractureInfo(
                        impactPoint,
                        travelDirection.normalized,
                        impactStrength));
                }
            }
        }


        Debug.Log(
            fracturedAnyRenderer
                ? $"파괴 완료: 파편 {createdDebrisCount}개가 생성되었습니다."
                : $"파괴 실패: 유효한 절단 결과가 없습니다. (대상 {attemptedRendererCount}개)",
            this);

        return fracturedAnyRenderer;
    }

    //GameCapstoneDesign
    private static ImpactSurfacePropagationOptions CreateRuntimePropagationOptions(
        ImpactSurfacePropagationOptions source,
        ImpactFractureProfile profile,
        ImpactFractureType fractureType)
    {
        source ??= new ImpactSurfacePropagationOptions();
        profile ??= ImpactFractureProfile.CreateDefault();
        bool useProfileDirection = fractureType != ImpactFractureType.Default;

        return new ImpactSurfacePropagationOptions
        {
            enabled = source.enabled,
            drawGizmos = source.drawGizmos,
            logSummary = source.logSummary,
            radiusMultiplier = source.ResolvedRadiusMultiplier *
                               Mathf.Max(0.1f, profile.propagationRadiusScale),
            referenceImpactStrength = source.ResolvedReferenceImpactStrength,
            referenceKineticEnergy = source.ResolvedReferenceKineticEnergy,
            minimumEnergyScale = source.ResolvedMinimumEnergyScale,
            maximumEnergyScale = source.ResolvedMaximumEnergyScale,
            directionBias = useProfileDirection
                ? Mathf.Clamp(profile.directionBias, 0f, 0.9f)
                : source.ResolvedDirectionBias,
            bidirectionalDirectionBias = useProfileDirection
                ? profile.bidirectionalDirectionBias
                : source.bidirectionalDirectionBias,
            minimumAdjacentNormalDot = source.ResolvedMinimumAdjacentNormalDot,
            normalDiscontinuityPenalty = source.ResolvedNormalDiscontinuityPenalty *
                                         Mathf.Max(0f, profile.normalPenaltyScale),
            distanceFalloffExponent = source.ResolvedDistanceFalloffExponent *
                                      Mathf.Max(0.1f, profile.distanceFalloffScale),
            minimumInfluence = source.ResolvedMinimumInfluence,
            maximumTriangleCount = source.ResolvedMaximumTriangleCount
        };
    }

    //GameCapstoneDesign
    private static InteriorFractureOptions CreateRuntimeInteriorOptions(
        InteriorFractureOptions source,
        ImpactFractureProfile profile,
        ImpactFractureType fractureType)
    {
        source ??= new InteriorFractureOptions();
        profile ??= ImpactFractureProfile.CreateDefault();

        return new InteriorFractureOptions
        {
            enabled = source.enabled,
            targetFragmentWorldSize = source.ResolvedTargetFragmentWorldSize *
                                      Mathf.Max(0.1f, profile.targetFragmentSizeScale),
            maximumGeneratedFragments = source.ResolvedMaximumGeneratedFragments,
            centerBias = fractureType == ImpactFractureType.Default
                ? Mathf.Clamp(source.centerBias, 0.1f, 0.9f)
                : Mathf.Clamp(profile.centerBias, 0.1f, 0.9f),
            minimumFragmentThicknessRatio = source.ResolvedMinimumThicknessRatio,
            maximumAspectRatio = source.ResolvedMaximumAspectRatio,
            minimumSplitBalance = source.ResolvedMinimumSplitBalance,
            maximumPlaneAttempts = source.ResolvedMaximumPlaneAttempts,
            nearFragmentSizeScale = source.ResolvedNearFragmentSizeScale,
            farFragmentSizeScale = source.ResolvedFarFragmentSizeScale,
            depthSizeMultiplier = source.ResolvedDepthSizeMultiplier,
            widthSizeMultiplier = source.ResolvedWidthSizeMultiplier,
            heightSizeMultiplier = source.ResolvedHeightSizeMultiplier,
            positionJitterRatio = source.ResolvedPositionJitterRatio,
            angleJitterDegrees = source.ResolvedAngleJitterDegrees,
            jitterSeed = source.jitterSeed
        };
    }

    //GameCapstoneDesign
    private static FragmentSeparationOptions CreateRuntimeSeparationOptions(
        FragmentSeparationOptions source)
    {
        source ??= new FragmentSeparationOptions();
        return new FragmentSeparationOptions
        {
            enabled = source.enabled,
            minimumImpactStrength = Mathf.Max(0f, source.minimumImpactStrength),
            fullSeparationImpactStrength = Mathf.Max(
                0.001f,
                source.fullSeparationImpactStrength),
            externalSurfaceWeight = Mathf.Clamp(source.externalSurfaceWeight, 0f, 2f),
            bodyConnectionPenalty = Mathf.Clamp(source.bodyConnectionPenalty, 0f, 2f)
        };
    }

    //GameCapstoneDesign
    private static Vector3 ResolveWorldFractureAxis(
        ImpactFractureType fractureType,
        Vector3 requestedAxis,
        Vector3 surfaceNormal,
        Vector3 travelDirection)
    {
        if (fractureType != ImpactFractureType.Blade)
        {
            return travelDirection.normalized;
        }

        Vector3 axis = Vector3.ProjectOnPlane(requestedAxis, travelDirection);
        if (axis.sqrMagnitude <= Mathf.Epsilon)
        {
            axis = Vector3.Cross(surfaceNormal, travelDirection);
        }
        if (axis.sqrMagnitude <= Mathf.Epsilon)
        {
            Vector3 fallback = Mathf.Abs(Vector3.Dot(travelDirection.normalized, Vector3.up)) < 0.95f
                ? Vector3.up
                : Vector3.right;
            axis = Vector3.Cross(fallback, travelDirection);
        }

        return axis.normalized;
    }

    //GameCapstoneDesign
    private static void ApplyDebrisMotion(
        IReadOnlyList<Renderer> debrisRenderers,
        Vector3 impactPoint,
        Vector3 surfaceNormal,
        Vector3 travelDirection,
        Vector3 fractureAxis,
        ImpactFractureType fractureType,
        float impactSpeed,
        float velocityScale)
    {
        if (debrisRenderers == null || velocityScale <= 0f || impactSpeed <= 0f)
        {
            return;
        }

        float velocity = Mathf.Clamp(impactSpeed * velocityScale, 0f, 12f);
        foreach (Renderer debrisRenderer in debrisRenderers)
        {
            if (debrisRenderer == null ||
                !debrisRenderer.TryGetComponent(out Rigidbody rigidbody))
            {
                continue;
            }

            Vector3 radial = debrisRenderer.bounds.center - impactPoint;
            Vector3 direction = fractureType switch
            {
                ImpactFractureType.Blunt => surfaceNormal.normalized +
                                            radial.normalized * 0.5f,
                ImpactFractureType.Blade => surfaceNormal.normalized +
                                            fractureAxis.normalized * 0.2f,
                _ => travelDirection.normalized
            };
            if (direction.sqrMagnitude > Mathf.Epsilon)
            {
                rigidbody.AddForce(direction.normalized * velocity, ForceMode.VelocityChange);
            }
        }
    }

    //GameCapstoneDesign
    private void OnDrawGizmosSelected()
    {
        if (impactSurfacePropagationOptions != null &&
            impactSurfacePropagationOptions.drawGizmos &&
            lastImpactPropagations != null)
        {
            foreach (ImpactSurfacePropagationResult propagation in lastImpactPropagations)
            {
                if (propagation == null)
                {
                    continue;
                }

                foreach (ImpactSurfaceTriangle triangle in propagation.Triangles)
                {
                    Gizmos.color = Color.Lerp(
                        new Color(0.1f, 0.35f, 1f, 0.8f),
                        new Color(1f, 0.15f, 0.05f, 1f),
                        triangle.Influence);
                    Gizmos.DrawLine(triangle.World0, triangle.World1);
                    Gizmos.DrawLine(triangle.World1, triangle.World2);
                    Gizmos.DrawLine(triangle.World2, triangle.World0);
                }
            }
        }

        //GameCapstoneDesign
        if (impactFractureVisualizationOptions != null &&
            impactFractureVisualizationOptions.enabled)
        {
            foreach (ImpactFractureVisualizationSnapshot visualization in
                     lastFractureVisualizations)
            {
                visualization?.Draw(impactFractureVisualizationOptions);
            }
        }
    }

    //GameCapstoneDesign
    private static int ResolveOriginalSubMeshCount(SkinnedMeshRenderer renderer)
    {
        if (renderer == null || renderer.sharedMesh == null)
        {
            return 0;
        }

        SkinnedFractureMeshState state = renderer.GetComponent<SkinnedFractureMeshState>();
        return state != null
            ? Mathf.Clamp(
                state.OriginalSubMeshCount,
                1,
                Mathf.Max(1, renderer.sharedMesh.subMeshCount))
            : Mathf.Max(1, renderer.sharedMesh.subMeshCount);
    }

    //GameCapstoneDesign
    private static Plane[] CreateBoxCagePlanes(Vector3 center, Vector3 size)
    {
        Vector3 halfSize = size * 0.5f;

        return new[]
        {
            new Plane(Vector3.right, center + Vector3.right * halfSize.x),
            new Plane(Vector3.left, center + Vector3.left * halfSize.x),
            new Plane(Vector3.up, center + Vector3.up * halfSize.y),
            new Plane(Vector3.down, center + Vector3.down * halfSize.y),
            new Plane(Vector3.forward, center + Vector3.forward * halfSize.z),
            new Plane(Vector3.back, center + Vector3.back * halfSize.z)
        };
    }
}
