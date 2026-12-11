using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor;
#endif

//GameCapstoneDesign
/// <summary>
/// Result of extracting a local convex region from a skinned mesh.
/// Body renderers remain connected to the source skeleton, while debris renderers
/// are baked in the current pose and converted to static physics objects.
/// </summary>
public sealed class LocalFractureResult
{
    private readonly List<SkinnedMeshRenderer> bodyRenderers = new List<SkinnedMeshRenderer>();
    private readonly List<MeshRenderer> debrisRenderers = new List<MeshRenderer>();

    public IReadOnlyList<SkinnedMeshRenderer> BodyRenderers => bodyRenderers;
    public IReadOnlyList<MeshRenderer> DebrisRenderers => debrisRenderers;
    public bool Succeeded => bodyRenderers.Count > 0 && debrisRenderers.Count > 0;
    public LocalFracturePerformance Performance { get; internal set; }
    //GameCapstoneDesign: editor-requested, read-only report for one impact.
    public string CutBoundaryDiagnosticReport { get; internal set; }

    internal void AddBodyRenderer(SkinnedMeshRenderer renderer)
    {
        if (renderer != null)
        {
            bodyRenderers.Add(renderer);
        }
    }

    internal void AddDebrisRenderer(MeshRenderer renderer)
    {
        if (renderer != null)
        {
            debrisRenderers.Add(renderer);
        }
    }
}

public static class Fragmenter
{
    //GameCapstoneDesign
    private static int nextCutOperationId;

    //GameCapstoneDesign
    private static float ResolveMaximumWorldScale(Vector3 lossyScale)
    {
        return Mathf.Max(
            0.0001f,
            Mathf.Abs(lossyScale.x),
            Mathf.Abs(lossyScale.y),
            Mathf.Abs(lossyScale.z));
    }

    /// <summary>
    /// Generates the mesh fragments based on the provided options. The generated fragment objects are
    /// stored as children of `fragmentParent`
    /// </summary>
    /// <param name="sourceObject">The source object to fragment. This object must have a MeshFilter, a RigidBody and a Collider.</param>
    /// <param name="options">Options for the fragmenter</param>
    /// <param name="fragmentTemplate">The template GameObject that each fragment will clone</param>
    /// <param name="parent">The parent transform for the fragment objects</param>
    /// <param name="saveToDisk">If true, the generated fragment meshes will be saved to disk so they can be re-used in prefabs.</param>
    /// <param name="saveFolderPath">The save location for the fragments.</param>
    /// <returns></returns>
    public static void Fracture(GameObject sourceObject,
                                FractureOptions options,
                                GameObject fragmentTemplate,
                                Transform parent,
                                bool saveToDisk = false,
                                string saveFolderPath = "")
    {
        // Define our source mesh data for the fracturing
        FragmentData sourceMesh = new FragmentData(sourceObject.GetComponent<MeshFilter>().sharedMesh);
 
        // We begin by fragmenting the source mesh, then process each fragment in a FIFO queue
        // until we achieve the target fragment count.
        var fragments = new Queue<FragmentData>();
        fragments.Enqueue(sourceMesh);

        // Subdivide the mesh into multiple fragments until we reach the fragment limit
        FragmentData topSlice, bottomSlice;
        while (fragments.Count < options.fragmentCount)
        {
            FragmentData meshData = fragments.Dequeue();
            meshData.CalculateBounds();

            // Select an arbitrary fracture plane normal
            Vector3 normal = new Vector3(
                options.xAxis ? Random.Range(-1f, 1f) : 0f,
                options.yAxis ? Random.Range(-1f, 1f) : 0f,
                options.zAxis ? Random.Range(-1f, 1f) : 0f);

            // Slice and dice!
            MeshSlicer.Slice(meshData,
                             normal,
                             meshData.Bounds.center,
                             options.textureScale,
                             options.textureOffset,
                             out topSlice,
                             out bottomSlice);

            fragments.Enqueue(topSlice);
            fragments.Enqueue(bottomSlice);
        }

        int i = 0;
        foreach(FragmentData meshData in fragments)
        {
            CreateFragment(meshData, 
                           sourceObject,
                           fragmentTemplate, 
                           parent,
                           saveToDisk,
                           saveFolderPath,
                           options.detectFloatingFragments,
                           ref i);
        }
    }

    /// <summary>
    /// Asynchronously generates the mesh fragments based on the provided options. The generated fragment objects are
    /// stored as children of `fragmentParent`
    /// </summary>
    /// <param name="sourceObject">The source object to fragment. This object must have a MeshFilter, a RigidBody and a Collider.</param>
    /// <param name="options">Options for the fragmenter</param>
    /// <param name="fragmentTemplate">The template GameObject that each fragment will clone</param>
    /// <param name="parent">The parent transform for the fragment objects</param>
    /// <returns></returns>
    public static IEnumerator FractureAsync(GameObject sourceObject,
                                            FractureOptions options,
                                            GameObject fragmentTemplate,
                                            Transform parent,
                                            Action onCompletion)
    {
        // Define our source mesh data for the fracturing
        FragmentData sourceMesh = new FragmentData(sourceObject.GetComponent<MeshFilter>().sharedMesh);
 
        // We begin by fragmenting the source mesh, then process each fragment in a FIFO queue
        // until we achieve the target fragment count.
        var fragments = new Queue<FragmentData>();
        fragments.Enqueue(sourceMesh);

        // Subdivide the mesh into multiple fragments until we reach the fragment limit
        FragmentData topSlice, bottomSlice;
        while (fragments.Count < options.fragmentCount)
        {
            FragmentData meshData = fragments.Dequeue();
            meshData.CalculateBounds();

            // Select an arbitrary fracture plane normal
            Vector3 normal = new Vector3(
                options.xAxis ? Random.Range(-1f, 1f) : 0f,
                options.yAxis ? Random.Range(-1f, 1f) : 0f,
                options.zAxis ? Random.Range(-1f, 1f) : 0f);

            // Slice and dice!
            MeshSlicer.Slice(meshData,
                             normal,
                             meshData.Bounds.center,
                             options.textureScale,
                             options.textureOffset,
                             out topSlice,
                             out bottomSlice);

            // Perform next slice on the next frame
            yield return null;

            fragments.Enqueue(topSlice);
            fragments.Enqueue(bottomSlice);
        }

        int i = 0;
        foreach(FragmentData meshData in fragments)
        {
            CreateFragment(meshData, 
                           sourceObject,
                           fragmentTemplate, 
                           parent,
                           false,
                           "",
                           options.detectFloatingFragments,
                           ref i);
        }

        onCompletion?.Invoke();
    }

    /// <summary>
    /// Generates the mesh fragments based on the provided options. The generated fragment objects are
    /// stored as children of `fragmentParent`
    /// </summary>
    /// <param name="sourceObject">The source object to slice. This object must have a MeshFilter, a RigidBody and a Collider.</param>
    /// <param name="sliceNormal">The normal of the cut plane in the local frame of sourceObject.</param>
    /// <param name="sliceOrigin">The origin of the cut plane in the local frame of sourceObject.</param>
    /// <param name="options">Options for the slicer</param>
    /// <param name="fragmentTemplate">The template GameObject that each slice will clone</param>
    /// <param name="parent">The parent transform for the fragment objects</param>
    /// <returns></returns>
    public static void Slice(GameObject sourceObject,
                             Vector3 sliceNormal,
                             Vector3 sliceOrigin,
                             SliceOptions options,
                             GameObject fragmentTemplate,
                             Transform parent)
    {
        // Define our source mesh data for the fracturing
        FragmentData sourceMesh = new FragmentData(sourceObject.GetComponent<MeshFilter>().sharedMesh);
        sourceMesh.BoundaryFeatures = options.ResolvedCutBoundaryFeatures;
        // Subdivide the mesh into multiple fragments until we reach the fragment limit
        FragmentData topSlice, bottomSlice;

        // Slice and dice!
        MeshSlicer.Slice(sourceMesh,
                         sliceNormal,
                         sliceOrigin,
                         options.textureScale,
                         options.textureOffset,
                         out topSlice,
                         out bottomSlice,
                         options.ResolvedCutBoundarySimplificationRatio);

        int i = 0;
        CreateFragment(topSlice,
                       sourceObject,
                       fragmentTemplate,
                       parent,
                       false,
                       "",
                       options.detectFloatingFragments,
                       ref i);

        CreateFragment(bottomSlice,
                       sourceObject,
                       fragmentTemplate,
                       parent,
                       false,
                       "",
                       options.detectFloatingFragments,
                       ref i);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Slices a skinned mesh without disabling its source GameObject. The first
    /// resulting mesh replaces the source renderer mesh, while additional meshes
    /// are baked in their current animated pose and converted into independent
    /// physics fragments.
    /// </summary>
    public static List<Renderer> SliceSkinnedMesh(
        SkinnedMeshRenderer sourceRenderer,
        Vector3 sliceNormal,
        Vector3 sliceOrigin,
        SliceOptions options)
    {
        var resultRenderers = new List<Renderer>();

        if (sourceRenderer == null || options == null)
        {
            return resultRenderers;
        }

        Mesh sourceMesh = sourceRenderer.sharedMesh;
        if (sourceMesh == null || !sourceMesh.isReadable)
        {
            return resultRenderers;
        }
        string sourceMeshName = sourceMesh.name;

        if (sliceNormal.sqrMagnitude <= Mathf.Epsilon)
        {
            return resultRenderers;
        }

        //GameCapstoneDesign
        int originalSubMeshCount = GetOriginalSubMeshCount(sourceRenderer, sourceMesh);
        var sourceData = new FragmentData(sourceMesh, originalSubMeshCount);
        sourceData.BoundaryFeatures = options.ResolvedCutBoundaryFeatures;
        MeshSlicer.Slice(
            sourceData,
            sliceNormal.normalized,
            sliceOrigin,
            options.textureScale,
            options.textureOffset,
            out FragmentData topSlice,
            out FragmentData bottomSlice,
            options.ResolvedCutBoundarySimplificationRatio);

        var fragmentMeshes = new List<Mesh>();
        AddSkinnedFragmentMeshes(topSlice, options.detectFloatingFragments, fragmentMeshes);
        AddSkinnedFragmentMeshes(bottomSlice, options.detectFloatingFragments, fragmentMeshes);

        if (fragmentMeshes.Count == 0)
        {
            return resultRenderers;
        }

        Material[] fragmentMaterials = CreateSkinnedFragmentMaterials(
            sourceRenderer,
            options.insideMaterial,
            originalSubMeshCount);

        // Keep the character, Animator, and gameplay scripts alive by replacing
        // only the original renderer's mesh with the first fragment.
        fragmentMeshes[0].name = $"{sourceMesh.name}_Slice0";
        //GameCapstoneDesign
        ReplaceSkinnedMesh(
            sourceRenderer,
            fragmentMeshes[0],
            fragmentMaterials,
            originalSubMeshCount);
        resultRenderers.Add(sourceRenderer);

        //GameCapstoneDesign
        // Additional fragments use the source skeleton only long enough to bake
        // their current pose, then become independent non-animated physics objects.
        try
        {
            for (int i = 1; i < fragmentMeshes.Count; i++)
            {
                fragmentMeshes[i].name = $"{sourceMeshName}_Slice{i}";
                resultRenderers.Add(CreateStaticPhysicsFragment(
                    sourceRenderer,
                    fragmentMeshes[i],
                    fragmentMaterials,
                    i));
            }
        }
        finally
        {
            // Only the first generated mesh remains skinned. The remaining
            // generated inputs are no longer used after baking (or a failure).
            for (int i = 1; i < fragmentMeshes.Count; i++)
                DestroyGeneratedMesh(fragmentMeshes[i]);
        }

        return resultRenderers;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Extracts the inside of a convex local cage from a skinned mesh. Cage plane
    /// normals must point outwards: the positive half-space is preserved as body,
    /// and the negative half-space continues to the next cage plane.
    /// </summary>
    public static LocalFractureResult FractureSkinnedMeshLocalCage(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options) =>
        FractureSkinnedMeshLocalCage(sourceRenderer, cagePlanes, options, null, null,
            Vector3.zero, Vector3.forward, float.PositiveInfinity, null, null, false, null);

    //GameCapstoneDesign
    /// <summary>
    /// Extracts a local cage and adaptively subdivides only its interior candidate.
    /// </summary>
    public static LocalFractureResult FractureSkinnedMeshLocalCage(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options,
        InteriorFractureOptions interiorOptions,
        Vector3 impactPoint,
        Vector3 impactDirection)
    {
        return FractureSkinnedMeshLocalCage(
            sourceRenderer,
            cagePlanes,
            options,
            interiorOptions,
            null,
            impactPoint,
            impactDirection,
            float.PositiveInfinity);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Extracts and subdivides a local cage, then selectively converts interior
    /// pieces to physical debris according to impact and connectivity data.
    /// </summary>
    public static LocalFractureResult FractureSkinnedMeshLocalCage(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options,
        InteriorFractureOptions interiorOptions,
        FragmentSeparationOptions separationOptions,
        Vector3 impactPoint,
        Vector3 impactDirection,
        float impactStrength)
    {
        return FractureSkinnedMeshLocalCage(
            sourceRenderer,
            cagePlanes,
            options,
            interiorOptions,
            separationOptions,
            impactPoint,
            impactDirection,
            impactStrength,
            null);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Budgeted local fracture used by runtime impacts. Existing overloads keep
    /// their unbounded behavior for compatibility with editor tests.
    /// </summary>
    /// <param name="influencedSurface">
    /// The impact triangle seeds classification. All submeshes remain eligible.
    /// </param>
    public static LocalFractureResult FractureSkinnedMeshLocalCage(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options,
        InteriorFractureOptions interiorOptions,
        FragmentSeparationOptions separationOptions,
        Vector3 impactPoint,
        Vector3 impactDirection,
        float impactStrength,
        FractureComplexityOptions complexityOptions,
        ImpactSurfacePropagationResult influencedSurface = null,
        bool captureCutBoundaryDiagnostics = false) =>
        FractureSkinnedMeshLocalCage(sourceRenderer, cagePlanes, options, interiorOptions,
            separationOptions, impactPoint, impactDirection, impactStrength, complexityOptions,
            influencedSurface, captureCutBoundaryDiagnostics, null);

    public static LocalFractureResult FractureSkinnedMeshLocalCage(
        SkinnedMeshRenderer sourceRenderer,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options,
        InteriorFractureOptions interiorOptions,
        FragmentSeparationOptions separationOptions,
        Vector3 impactPoint,
        Vector3 impactDirection,
        float impactStrength,
        FractureComplexityOptions complexityOptions,
        ImpactSurfacePropagationResult influencedSurface,
        bool captureCutBoundaryDiagnostics,
        Vector3[] posedPositions)
    {
        var result = new LocalFractureResult();
        var totalWatch = System.Diagnostics.Stopwatch.StartNew();
        CutBoundaryDiagnosticSummary boundaryDiagnostics = null;

        LocalFractureResult Finish()
        {
            influencedSurface?.ReleaseSourceGeometry();
            if (boundaryDiagnostics != null)
            {
                result.CutBoundaryDiagnosticReport =
                    boundaryDiagnostics.BuildReport(sourceRenderer != null
                        ? sourceRenderer.name
                        : "알 수 없음");
            }
            return result;
        }

        if (sourceRenderer == null || cagePlanes == null || options == null)
        {
            return Finish();
        }

        Mesh sourceMesh = sourceRenderer.sharedMesh;
        if (sourceMesh == null || !sourceMesh.isReadable)
        {
            return Finish();
        }
        string sourceMeshName = sourceMesh.name;

        FractureComplexityBudget complexityBudget =
            FractureComplexityBudget.Create(sourceMesh, complexityOptions);
        var performance = new LocalFracturePerformance
        {
            Budget = complexityBudget
        };
        result.Performance = performance;
        InteriorFractureOptions budgetedInteriorOptions =
            interiorOptions ?? new InteriorFractureOptions();
        int remainingAdaptiveSliceAttempts =
            complexityBudget.MaximumAdaptiveSliceAttempts;
        int remainingPhysicsDebris = complexityBudget.MaximumPhysicsDebris;
        //GameCapstoneDesign
        float rendererWorldScale = ResolveMaximumWorldScale(
            sourceRenderer.transform.lossyScale);

        //GameCapstoneDesign
        int originalSubMeshCount = GetOriginalSubMeshCount(sourceRenderer, sourceMesh);
        //GameCapstoneDesign
        boundaryDiagnostics = new CutBoundaryDiagnosticSummary(captureCutBoundaryDiagnostics);
        boundaryDiagnostics.RecordProcessingOptions(options);

        var bodyParts = new List<SkinnedMeshBodyCombiner.BodyPart>();
        var debrisMeshes = new List<Mesh>();
        var sourcePreparationWatch = System.Diagnostics.Stopwatch.StartNew();
        //GameCapstoneDesign
        // The cage extraction must see every source triangle inside the cage.
        // Splitting the character into disconnected render islands before the
        // cut discarded mesh vertices that are required to complete the shared
        // cage boundary. Read the borrowed source directly; FragmentData and the
        // combiner copy its data without changing or taking ownership of it.

        //GameCapstoneDesign: Bake the current animation pose once. These
        // positions drive cage containment and edge intersection, while the
        // original source positions and bone weights remain the output data.
        posedPositions ??= SkinnedMeshPoseMapper.BakePoseVertices(sourceRenderer, $"{sourceMesh.name}_LocalFracturePose");
        if (posedPositions.Length != sourceMesh.vertexCount) posedPositions = null;
        sourcePreparationWatch.Stop();
        // The public timing property keeps its legacy name for API/log compatibility.
        performance.IslandDetectionMilliseconds = sourcePreparationWatch.Elapsed.TotalMilliseconds;
        double cageExtractionMilliseconds = 0d;
        double interiorFragmentationMilliseconds = 0d;
        double fragmentSelectionMilliseconds = 0d;
        //GameCapstoneDesign
        // Impact propagation determines the cage outline, not which source
        // triangles are allowed to participate in the cage/mesh intersection.
        // All source geometry is therefore classified against the same cage.
        bool reuseSurface = influencedSurface?.SourceMesh == sourceMesh &&
            ReferenceEquals(influencedSurface.PoseVertices, posedPositions) &&
            influencedSurface.SourceVertices?.Length == sourceMesh.vertexCount &&
            influencedSurface.SourceTriangles?.Length == sourceMesh.subMeshCount;
        Vector3[] sourcePositions = reuseSurface ? influencedSurface.SourceVertices : null;
        int[][] inputTriangles = reuseSurface ? influencedSurface.SourceTriangles : null;
        int[][] sourceTriangles;
        LocalFractureIslandRelation relation;
        var cageWatch = System.Diagnostics.Stopwatch.StartNew();
        using (FractureProfilerMarkers.CageExtraction.Auto())
        {
            relation = LocalFractureIslandClassifier.Classify(
                sourceMesh,
                cagePlanes,
                posedPositions, influencedSurface, out sourceTriangles, inputTriangles, sourcePositions);
        }
        cageWatch.Stop();
        cageExtractionMilliseconds += cageWatch.Elapsed.TotalMilliseconds;

        FragmentData interiorCandidate = null;
        LocalFractureGeometry cageGeometry = null;

        if (relation == LocalFractureIslandRelation.Outside)
        {
            bodyParts.Add(new SkinnedMeshBodyCombiner.BodyPart(sourceMesh));
        }
        else if (relation == LocalFractureIslandRelation.FullyInside)
        {
            // The whole input fits inside the cage and has no preserved outside surface.
            interiorCandidate = new FragmentData(
                sourceMesh,
                originalSubMeshCount,
                posedPositions, sourceTriangles, sourcePositions);
        }
        else
        {
            LocalFractureGeometry geometry;
            cageWatch.Restart();
            using (FractureProfilerMarkers.CageExtraction.Auto())
            {
                geometry = ExtractSkinnedMeshLocalCageGeometryCore(
                    sourceMesh,
                    cagePlanes,
                    options,
                    originalSubMeshCount,
                    boundaryDiagnostics,
                    $"cage source geometry '{sourceMeshName}_LocalFractureInput'",
                    posedPositions, sourceTriangles, sourcePositions, reuseSurface ? influencedSurface : null, sourceRenderer);
            }
            cageWatch.Stop();
            cageExtractionMilliseconds += cageWatch.Elapsed.TotalMilliseconds;

            if (geometry.InteriorCandidate == null || geometry.InteriorCandidate.triangleCount == 0 ||
                !string.IsNullOrEmpty(geometry.FailureReason))
            {
                bodyParts.Add(new SkinnedMeshBodyCombiner.BodyPart(sourceMesh));
            }
            else
            {
                interiorCandidate = geometry.InteriorCandidate;
                cageGeometry = geometry;
                boundaryDiagnostics.RecordSurfaceSnapshot(
                    "케이지 추출 직후",
                    CountCutFaceTriangles(geometry.PreservedBodyParts),
                    CountCutFaceTriangles(interiorCandidate));
            }
        }

        if (interiorCandidate != null)
        {
            MeshSlicer.CageBoundaryContext cageBoundary = interiorCandidate.CageBoundary;
            cageBoundary?.PrepareForGrid();
            //GameCapstoneDesign: Current-pose coordinates are only for the
            // cage/original-mesh intersection. Jittered Grid planes below
            // are generated in source space and must not reuse pose coordinates.
            interiorCandidate.ResetSlicePositionsToSource();

            //GameCapstoneDesign
            List<FragmentData> interiorFragments;
            int interiorSliceAttempts;
            var interiorFragmentationWatch = System.Diagnostics.Stopwatch.StartNew();
            using (FractureProfilerMarkers.JitteredGrid.Auto())
            {
                interiorFragments = JitteredGridFragmenter.Fragment(
                    interiorCandidate,
                    impactPoint,
                    impactDirection,
                    budgetedInteriorOptions,
                    options.textureScale,
                    options.textureOffset,
                    boundaryDiagnostics,
                    // Identify the internal Jittered Grid subdivision in boundary diagnostics.
                    $"Jittered Grid source geometry '{sourceMeshName}_LocalFractureInput'",
                    rendererWorldScale,
                    remainingAdaptiveSliceAttempts,
                    options.ResolvedCutBoundarySimplificationRatio,
                    out interiorSliceAttempts);
            }
            interiorFragmentationWatch.Stop();
            interiorFragmentationMilliseconds += interiorFragmentationWatch.Elapsed.TotalMilliseconds;
            remainingAdaptiveSliceAttempts = Mathf.Max(
                0,
                remainingAdaptiveSliceAttempts - interiorSliceAttempts);
            performance.AdaptiveSliceAttempts += interiorSliceAttempts;
            boundaryDiagnostics.RecordSurfaceSnapshot(
                "내부 재분할 직후",
                cageGeometry == null ? 0 : CountCutFaceTriangles(cageGeometry.PreservedBodyParts),
                CountCutFaceTriangles(interiorFragments));

            FragmentSeparationResult separation;
            var selectionWatch = System.Diagnostics.Stopwatch.StartNew();
            using (FractureProfilerMarkers.FragmentSelection.Auto())
            {
                separation = SelectiveFragmentSeparator.Select(
                    interiorFragments,
                    impactPoint,
                    impactStrength,
                    separationOptions,
                    remainingPhysicsDebris,
                    relation == LocalFractureIslandRelation.FullyInside ? 1 : 0);
            }
            selectionWatch.Stop();
            fragmentSelectionMilliseconds += selectionWatch.Elapsed.TotalMilliseconds;

            // A valid cage extraction must remain visible even when the optional
            // strength-based selector would attach every candidate. Keep the
            // selector's normal ranking, but fall back to the closest usable
            // interior piece in this runtime cage path only.
            if (separation.DetachedFragments.Count == 0)
            {
                separation = SelectNearestInteriorFragment(
                    interiorFragments,
                    impactPoint,
                    remainingPhysicsDebris,
                    relation == LocalFractureIslandRelation.FullyInside);
            }

            if (separation.DetachedFragments.Count == 0)
            {
                bodyParts.Add(new SkinnedMeshBodyCombiner.BodyPart(sourceMesh));
            }
            else
            {
                // Resolve connected components and the final GameObject budget
                // before materializing Meshes or removing any retained interfaces.
                var retainedBodyFragments = new List<FragmentData>();
                foreach (FragmentData attachedFragment in separation.AttachedFragments)
                {
                    retainedBodyFragments.Add(attachedFragment);
                }
                var finalDetachedFragments = new List<FragmentData>();
                foreach (FragmentData detachedFragment in separation.DetachedFragments)
                {
                    foreach (FragmentData component in MeshUtils.FindDisconnectedFragments(
                        detachedFragment, options.detectFloatingFragments))
                    {
                        if (remainingPhysicsDebris > 0)
                        {
                            finalDetachedFragments.Add(component);
                            remainingPhysicsDebris--;
                        }
                        else
                        {
                            retainedBodyFragments.Add(component);
                        }
                    }
                }
                FragmentData reconciledBody = GeometryReconciler.ReconcileBody(
                    cageGeometry?.PreservedBodyParts, interiorCandidate, cageGeometry?.OriginalSource,
                    cagePlanes, cageGeometry?.CutOperationId ?? -1, retainedBodyFragments, finalDetachedFragments);
                if (reconciledBody != null && reconciledBody.triangleCount > 0)
                {
                    GeometryReconciler.RemoveSharedBodyCutFaces(new[] { reconciledBody }, finalDetachedFragments);
                    bodyParts.Add(new SkinnedMeshBodyCombiner.BodyPart(reconciledBody));
                }
                foreach (FragmentData detachedFragment in finalDetachedFragments)
                    debrisMeshes.Add(detachedFragment.ToMesh());
            }
            cageBoundary?.Complete();
            interiorCandidate.CageBoundary = null;
            foreach (FragmentData fragment in interiorFragments) fragment.CageBoundary = null;
        }

        performance.CageExtractionMilliseconds = cageExtractionMilliseconds;
        performance.JitteredGridMilliseconds = interiorFragmentationMilliseconds;
        performance.FragmentSelectionMilliseconds = fragmentSelectionMilliseconds;

        if (bodyParts.Count == 0 || debrisMeshes.Count == 0)
        {
            foreach (Mesh mesh in debrisMeshes) DestroyGeneratedMesh(mesh);
            totalWatch.Stop();
            performance.TotalFractureMilliseconds = totalWatch.Elapsed.TotalMilliseconds;
            return Finish();
        }

        //GameCapstoneDesign
        // Every retained source island and attached interior fragment is already
        // expressed in the source renderer's local space. Reassemble them into one
        // Remaining Mesh instead of creating one LocalBody renderer per island.
        Mesh remainingMesh;
        var combineWatch = System.Diagnostics.Stopwatch.StartNew();
        using (FractureProfilerMarkers.BodyCombine.Auto())
        {
            remainingMesh = SkinnedMeshBodyCombiner.Combine(
                bodyParts,
                originalSubMeshCount,
                $"{sourceMesh.name}_RemainingBody");
        }
        combineWatch.Stop();
        performance.BodyCombineMilliseconds = combineWatch.Elapsed.TotalMilliseconds;
        if (remainingMesh == null)
        {
            foreach (Mesh mesh in debrisMeshes) DestroyGeneratedMesh(mesh);
            totalWatch.Stop();
            performance.TotalFractureMilliseconds = totalWatch.Elapsed.TotalMilliseconds;
            return Finish();
        }

        Material[] fragmentMaterials = CreateSkinnedFragmentMaterials(
            sourceRenderer,
            options.insideMaterial,
            originalSubMeshCount);

        //GameCapstoneDesign
        ReplaceSkinnedMesh(
            sourceRenderer,
            remainingMesh,
            fragmentMaterials,
            originalSubMeshCount);
        result.AddBodyRenderer(sourceRenderer);

        var debrisWatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using (FractureProfilerMarkers.DebrisCreation.Auto())
            {
                for (int i = 0; i < debrisMeshes.Count; i++)
                {
                    debrisMeshes[i].name = $"{sourceMeshName}_LocalDebris{i}";
                    result.AddDebrisRenderer(CreateStaticPhysicsFragment(
                        sourceRenderer,
                        debrisMeshes[i],
                        fragmentMaterials,
                        i));
                }
            }
            debrisWatch.Stop();
            performance.DebrisCreationMilliseconds = debrisWatch.Elapsed.TotalMilliseconds;
            performance.PhysicsDebrisCount = result.DebrisRenderers.Count;
            boundaryDiagnostics.RecordSurfaceSnapshot(
                "최종 Mesh 출력",
                CountCutFaceTriangles(remainingMesh, originalSubMeshCount),
                CountCutFaceTriangles(debrisMeshes, originalSubMeshCount));
            totalWatch.Stop();
            performance.TotalFractureMilliseconds = totalWatch.Elapsed.TotalMilliseconds;

            boundaryDiagnostics.RecordFinalMeshes(remainingMesh, debrisMeshes,
                originalSubMeshCount);
            return Finish();
        }
        finally
        {
            // Keep the generated inputs through the final diagnostic snapshot.
            // Renderers/colliders own separate baked meshes; body/asset meshes
            // are not members of this list.
            foreach (Mesh mesh in debrisMeshes) DestroyGeneratedMesh(mesh);
        }
    }

    //GameCapstoneDesign
    private static int CountCutFaceTriangles(FragmentData fragment)
    {
        if (fragment?.Triangles == null ||
            fragment.CutFaceSubMeshIndex < 0 ||
            fragment.CutFaceSubMeshIndex >= fragment.Triangles.Length)
        {
            return 0;
        }
        return fragment.Triangles[fragment.CutFaceSubMeshIndex].Count / 3;
    }

    //GameCapstoneDesign
    private static int CountCutFaceTriangles(IReadOnlyList<FragmentData> fragments)
    {
        int count = 0;
        if (fragments == null)
        {
            return count;
        }
        for (int i = 0; i < fragments.Count; i++)
        {
            count += CountCutFaceTriangles(fragments[i]);
        }
        return count;
    }

    //GameCapstoneDesign
    private static int CountCutFaceTriangles(Mesh mesh, int originalSubMeshCount)
    {
        if (mesh == null || originalSubMeshCount < 0 || mesh.subMeshCount <= originalSubMeshCount)
        {
            return 0;
        }
        return (int)mesh.GetIndexCount(originalSubMeshCount) / 3;
    }

    //GameCapstoneDesign
    private static int CountCutFaceTriangles(IReadOnlyList<Mesh> meshes, int originalSubMeshCount)
    {
        int count = 0;
        if (meshes == null)
        {
            return count;
        }
        for (int i = 0; i < meshes.Count; i++)
        {
            count += CountCutFaceTriangles(meshes[i], originalSubMeshCount);
        }
        return count;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Extracts a convex local region without creating scene objects and reconciles
    /// its preserved body with the extracted interior treated as detached.
    /// </summary>
    public static LocalFractureGeometry ExtractSkinnedMeshLocalCageGeometry(
        Mesh sourceMesh,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options)
    {
        return ExtractSkinnedMeshLocalCageGeometry(
            sourceMesh,
            cagePlanes,
            options,
            sourceMesh != null ? Mathf.Max(1, sourceMesh.subMeshCount) : 1);
    }

    //GameCapstoneDesign
    public static LocalFractureGeometry ExtractSkinnedMeshLocalCageGeometry(
        Mesh sourceMesh,
        IReadOnlyList<Plane> cagePlanes,
        SliceOptions options,
        int originalSubMeshCount,
        CutBoundaryDiagnosticSummary diagnosticSummary = null,
        string diagnosticStage = null,
        IReadOnlyList<Vector3> slicePositions = null)
    {
        LocalFractureGeometry geometry = ExtractSkinnedMeshLocalCageGeometryCore(sourceMesh, cagePlanes,
            options, originalSubMeshCount, diagnosticSummary, diagnosticStage, slicePositions);
        if (geometry.InteriorCandidate != null && string.IsNullOrEmpty(geometry.FailureReason))
        {
            AnalyzeLocalFractureBoundaries(geometry);
            // Standalone extraction requests the whole interior as detached.
            // Runtime fracture calls the core and composes only after selection.
            geometry.ReconciledBody = GeometryReconciler.ReconcileBody(geometry.PreservedBodyParts,
                geometry.InteriorCandidate, geometry.OriginalSource, cagePlanes, geometry.CutOperationId,
                null, new[] { geometry.InteriorCandidate });
            geometry.InteriorCandidate.CageBoundary?.Complete();
            geometry.InteriorCandidate.CageBoundary = null;
            if (geometry.ReconciledBody == null || geometry.ReconciledBody.triangleCount == 0)
                geometry.FailureReason = $"Local fracture body reconciliation failed for mesh '{sourceMesh.name}'. No mesh was changed.";
        }
        return geometry;
    }

    private static LocalFractureGeometry ExtractSkinnedMeshLocalCageGeometryCore(
        Mesh sourceMesh, IReadOnlyList<Plane> cagePlanes, SliceOptions options, int originalSubMeshCount,
        CutBoundaryDiagnosticSummary diagnosticSummary, string diagnosticStage, IReadOnlyList<Vector3> slicePositions,
        int[][] sourceTriangles = null, Vector3[] sourcePositions = null,
        ImpactSurfacePropagationResult influencedSurface = null, SkinnedMeshRenderer sourceRenderer = null)
    {
        var geometry = new LocalFractureGeometry();

        if (sourceMesh == null || cagePlanes == null || options == null)
        {
            geometry.FailureReason = "Cannot extract local fracture geometry because an input is missing.";
            return geometry;
        }

        if (!sourceMesh.isReadable)
        {
            geometry.FailureReason = $"Cannot locally fracture mesh '{sourceMesh.name}' because it is not readable.";
            return geometry;
        }

        //GameCapstoneDesign: A previous fracture adds cut-surface submeshes, so local
        // fracture must accept them for repeated impacts and multi-material characters.

        if (cagePlanes.Count < 4)
        {
            geometry.FailureReason = "A closed convex fracture cage requires at least four planes.";
            return geometry;
        }

        int cutOperationId = ++nextCutOperationId;
        geometry.CutOperationId = cutOperationId;
        if (MeshSlicer.TrySliceFiniteCage(sourceMesh, slicePositions, sourcePositions, sourceTriangles,
            originalSubMeshCount, sourceRenderer, cagePlanes, influencedSurface, options,
            cutOperationId, geometry, diagnosticSummary, diagnosticStage))
            return geometry;

        // Only unsupported input needs the legacy source boundary graph and
        // whole-mesh intermediate slices. Direct clipping reads the borrowed arrays.
        FragmentData cageInterior = new FragmentData(
            sourceMesh,
            originalSubMeshCount,
            slicePositions, sourceTriangles, sourcePositions);
        cageInterior.BoundaryFeatures = options.ResolvedCutBoundaryFeatures;
        FragmentData originalCageSource = cageInterior;
        geometry.OriginalSource = originalCageSource;
        geometry.CutOperationId = cutOperationId;

        for (int i = 0; i < cagePlanes.Count; i++)
        {
            Plane cagePlane = cagePlanes[i];
            if (cagePlane.normal.sqrMagnitude <= Mathf.Epsilon)
            {
                geometry.FailureReason = $"Local fracture cage plane {i} has a zero-length normal.";
                return geometry;
            }

            Vector3 planeNormal = cagePlane.normal.normalized;
            Vector3 planeOrigin = cagePlane.ClosestPointOnPlane(Vector3.zero);

            MeshSliceResult sliceResult = MeshSlicer.SliceCageWithResult(
                cageInterior,
                planeNormal,
                planeOrigin,
                options.textureScale,
                options.textureOffset,
                cutOperationId,
                i,
                out FragmentData outside,
                out FragmentData inside,
                diagnosticSummary?.CaptureDetails == true,
                options.ResolvedCutBoundarySimplificationRatio,
                consumeIntermediate: i > 0 && i + 1 < cagePlanes.Count);

            //GameCapstoneDesign
            diagnosticSummary?.Record(
                sliceResult,
                $"{diagnosticStage ?? sourceMesh.name}, cage plane {i}");

            //GameCapstoneDesign
                        // Only reject data that cannot be committed safely, such as invalid
            // indices. Open, branched, incomplete or untriangulated boundary
            // components remain diagnostics and do not cancel valid split geometry.
            if (!sliceResult.IsSafe)
            {
                geometry.FailureReason =
                    $"Local fracture cage plane {i} produced unsafe mesh data " +
                    $"in mesh '{sourceMesh.name}' ({sliceResult.Diagnostics.FormatCounts()}). " +
                    "The source geometry was preserved.";
                return geometry;
            }

            geometry.AddPreservedBodyPart(outside);

            if (!HasTriangles(inside) && inside.DeferredCutFaces.Count == 0)
            {
                geometry.FailureReason =
                    $"Local fracture cage does not leave a closed interior in mesh '{sourceMesh.name}'. No mesh was changed.";
                return geometry;
            }

            cageInterior = inside;
        }

        if (geometry.PreservedBodyParts.Count == 0)
        {
            geometry.FailureReason =
                $"Local fracture cage contains the whole mesh '{sourceMesh.name}'. No mesh was changed.";
            return geometry;
        }

        geometry.InteriorCandidate = cageInterior;
        CutBoundaryDiagnostics finalCaps = MeshSlicer.TriangulateDeferredCutFaces(
            cageInterior, options.textureScale, options.textureOffset, keepBoundary: true);
        diagnosticSummary?.Record(new MeshSliceResult
        {
            TopSlice = cageInterior,
            Diagnostics = finalCaps,
            CutOperationId = cutOperationId,
            CagePlaneId = -1
        }, $"{diagnosticStage ?? sourceMesh.name}, final cage caps");

        return geometry;
    }

    //GameCapstoneDesign
    private static void AnalyzeLocalFractureBoundaries(LocalFractureGeometry geometry)
    {
        //GameCapstoneDesign
        var boundaries = new Dictionary<
            (int operationId, int planeId, int pairId, int loopId),
            LocalFractureBoundaryInfo>();

        void Accumulate(FragmentData fragment, bool isBody)
        {
            if (fragment?.TriangleProvenances == null)
            {
                return;
            }

            foreach (List<TriangleProvenance> subMeshProvenance in fragment.TriangleProvenances)
            {
                foreach (TriangleProvenance provenance in subMeshProvenance)
                {
                    if (!provenance.IsTrackedCutSurface)
                    {
                        continue;
                    }

                    var key = (
                        provenance.cutOperationId,
                        provenance.cagePlaneId,
                        provenance.boundaryPairId,
                        provenance.boundaryLoopId);

                    if (!boundaries.TryGetValue(key, out LocalFractureBoundaryInfo boundary))
                    {
                        boundary = new LocalFractureBoundaryInfo(
                            key.Item1,
                            key.Item2,
                            key.Item3,
                            key.Item4);
                        boundaries.Add(key, boundary);
                    }

                    if (isBody)
                    {
                        if (provenance.sliceSide == FragmentSliceSide.Top)
                        {
                            boundary.BodyTopTriangleCount++;
                        }
                        else if (provenance.sliceSide == FragmentSliceSide.Bottom)
                        {
                            boundary.BodyBottomTriangleCount++;
                        }
                    }
                    else
                    {
                        if (provenance.sliceSide == FragmentSliceSide.Top)
                        {
                            boundary.InteriorTopTriangleCount++;
                        }
                        else if (provenance.sliceSide == FragmentSliceSide.Bottom)
                        {
                            boundary.InteriorBottomTriangleCount++;
                        }
                    }
                }
            }
        }

        foreach (FragmentData bodyPart in geometry.PreservedBodyParts)
        {
            Accumulate(bodyPart, true);
        }

        // Temporary outside faces are deliberately never triangulated. Preserve
        // their boundary classification without inventing triangle counts.
        foreach (FragmentData part in geometry.PreservedBodyParts)
        {
            foreach (DeferredCutFace face in part.DeferredCutFaces)
            {
                TriangleProvenance p = face.Provenance;
                var key = (p.cutOperationId, p.cagePlaneId, p.boundaryPairId, p.boundaryLoopId);
                if (!boundaries.TryGetValue(key, out LocalFractureBoundaryInfo boundary))
                {
                    boundary = new LocalFractureBoundaryInfo(key.Item1, key.Item2, key.Item3, key.Item4);
                    boundaries.Add(key, boundary);
                }
                if (p.sliceSide == FragmentSliceSide.Top) boundary.BodyTopPolygonCount++;
                else if (p.sliceSide == FragmentSliceSide.Bottom) boundary.BodyBottomPolygonCount++;
            }
        }
        Accumulate(geometry.InteriorCandidate, false);

        var orderedBoundaries = new List<LocalFractureBoundaryInfo>(boundaries.Values);
        orderedBoundaries.Sort((left, right) =>
        {
            int planeComparison = left.CagePlaneId.CompareTo(right.CagePlaneId);
            return planeComparison != 0
                ? planeComparison
                : left.BoundaryLoopId.CompareTo(right.BoundaryLoopId);
        });
        foreach (LocalFractureBoundaryInfo boundary in orderedBoundaries)
        {
            geometry.AddBoundary(boundary);
        }
    }

        //GameCapstoneDesign
    private static bool HasTriangles(FragmentData fragmentData)
    {
        return fragmentData != null &&
               fragmentData.Triangles != null &&
               fragmentData.triangleCount > 0;
    }

    //GameCapstoneDesign
    private static FragmentSeparationResult SelectNearestInteriorFragment(
        IReadOnlyList<FragmentData> fragments,
        Vector3 impactPoint,
        int remainingPhysicsDebris,
        bool keepOneAttached)
    {
        var result = new FragmentSeparationResult();
        if (fragments == null || remainingPhysicsDebris <= 0)
        {
            return result;
        }

        FragmentData nearest = null;
        float nearestDistance = float.PositiveInfinity;
        int validCount = 0;
        for (int i = 0; i < fragments.Count; i++)
        {
            FragmentData fragment = fragments[i];
            if (!HasTriangles(fragment))
            {
                continue;
            }

            validCount++;
            fragment.CalculateBounds();
            float distance = (fragment.Bounds.center - impactPoint).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearest = fragment;
                nearestDistance = distance;
            }
        }

        if (nearest == null || (keepOneAttached && validCount < 2))
        {
            return result;
        }

        for (int i = 0; i < fragments.Count; i++)
        {
            FragmentData fragment = fragments[i];
            if (!HasTriangles(fragment))
            {
                continue;
            }

            if (ReferenceEquals(fragment, nearest))
            {
                result.AddDetached(fragment);
            }
            else
            {
                result.AddAttached(fragment);
            }
        }

        return result;
    }

    //GameCapstoneDesign
    private static void AddSkinnedFragmentMeshes(
        FragmentData fragmentData,
        bool detectFloatingFragments,
        List<Mesh> output)
    {
        foreach (FragmentData component in MeshUtils.FindDisconnectedFragments(fragmentData, detectFloatingFragments))
            output.Add(component.ToMesh());
    }

    //GameCapstoneDesign
    private static Material[] CreateSkinnedFragmentMaterials(
        SkinnedMeshRenderer sourceRenderer,
        Material insideMaterial,
        int originalSubMeshCount)
    {
        Material[] sourceMaterials = sourceRenderer.sharedMaterials;
        Material outsideMaterial = sourceMaterials.Length > 0 ? sourceMaterials[0] : null;

        //GameCapstoneDesign: Preserve every existing submesh material and append one
        // material slot for the newly generated cut surface.
        int sourceSubMeshCount = Mathf.Max(1, originalSubMeshCount);
        var materials = new Material[sourceSubMeshCount + 1];
        for (int i = 0; i < sourceSubMeshCount; i++)
        {
            materials[i] = i < sourceMaterials.Length
                ? sourceMaterials[i]
                : outsideMaterial;
        }

        materials[sourceSubMeshCount] = insideMaterial != null
            ? insideMaterial
            : outsideMaterial;
        return materials;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Resets the renderer's cached skinning buffers before assigning a runtime mesh
    /// whose vertex count or vertex layout differs from the imported source mesh.
    /// </summary>
    private static void ReplaceSkinnedMesh(
        SkinnedMeshRenderer renderer,
        Mesh mesh,
        Material[] materials,
        int originalSubMeshCount)
    {
        Mesh previousMesh = renderer.sharedMesh;
        bool wasEnabled = renderer.enabled;
        renderer.enabled = false;
        renderer.sharedMesh = null;
        renderer.sharedMesh = mesh;
        renderer.sharedMaterials = materials;
        renderer.enabled = wasEnabled;
        //GameCapstoneDesign
        GetOrCreateMeshState(renderer).Initialize(originalSubMeshCount);
        GeneratedMeshOwner owner = GeneratedMeshOwner.Adopt(renderer.gameObject, mesh);
        if (owner != null && previousMesh != mesh) owner.Release(previousMesh);
    }

    //GameCapstoneDesign
    private static int GetOriginalSubMeshCount(
        SkinnedMeshRenderer renderer,
        Mesh mesh)
    {
        SkinnedFractureMeshState state =
            renderer != null ? renderer.GetComponent<SkinnedFractureMeshState>() : null;
        return state != null
            ? Mathf.Clamp(state.OriginalSubMeshCount, 1, Mathf.Max(1, mesh.subMeshCount))
            : Mathf.Max(1, mesh.subMeshCount);
    }

    //GameCapstoneDesign
    private static SkinnedFractureMeshState GetOrCreateMeshState(
        SkinnedMeshRenderer renderer)
    {
        SkinnedFractureMeshState state = renderer.GetComponent<SkinnedFractureMeshState>();
        return state != null
            ? state
            : renderer.gameObject.AddComponent<SkinnedFractureMeshState>();
    }

    //GameCapstoneDesign
    private static MeshRenderer CreateStaticPhysicsFragment(
        SkinnedMeshRenderer sourceRenderer,
        Mesh fragmentMesh,
        Material[] materials,
        int fragmentIndex)
    {
        GameObject fragmentObject = new GameObject($"{sourceRenderer.gameObject.name}_Slice{fragmentIndex}");
        fragmentObject.layer = sourceRenderer.gameObject.layer;
        fragmentObject.tag = sourceRenderer.gameObject.tag;

        Transform fragmentTransform = fragmentObject.transform;
        fragmentTransform.SetParent(sourceRenderer.transform.parent, false);
        fragmentTransform.localPosition = sourceRenderer.transform.localPosition;
        fragmentTransform.localRotation = sourceRenderer.transform.localRotation;
        fragmentTransform.localScale = sourceRenderer.transform.localScale;

        // Temporarily reconnect the fragment to the source skeleton so BakeMesh
        // captures the pose currently produced by the Animator.
        var temporaryRenderer = fragmentObject.AddComponent<SkinnedMeshRenderer>();
        temporaryRenderer.sharedMesh = fragmentMesh;
        temporaryRenderer.sharedMaterials = materials;
        temporaryRenderer.bones = sourceRenderer.bones;
        temporaryRenderer.rootBone = sourceRenderer.rootBone;
        temporaryRenderer.localBounds = sourceRenderer.localBounds;
        temporaryRenderer.quality = sourceRenderer.quality;
        temporaryRenderer.updateWhenOffscreen = true;

        var bakedMesh = new Mesh
        {
            name = $"{fragmentMesh.name}_Baked"
        };
        // Both meshes are newly generated exclusively for this detached fragment.
        // Record ownership before later component setup can fail; never claim sourceRenderer.sharedMesh.
        fragmentObject.AddComponent<GeneratedFragmentMeshOwner>().Initialize(fragmentMesh, bakedMesh);
        temporaryRenderer.BakeMesh(bakedMesh);

        var meshFilter = fragmentObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = bakedMesh;

        var meshRenderer = fragmentObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterials = materials;
        meshRenderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
        meshRenderer.receiveShadows = sourceRenderer.receiveShadows;
        meshRenderer.lightProbeUsage = sourceRenderer.lightProbeUsage;
        meshRenderer.reflectionProbeUsage = sourceRenderer.reflectionProbeUsage;
        meshRenderer.probeAnchor = sourceRenderer.probeAnchor;
        meshRenderer.motionVectorGenerationMode = sourceRenderer.motionVectorGenerationMode;
        meshRenderer.allowOcclusionWhenDynamic = sourceRenderer.allowOcclusionWhenDynamic;
        meshRenderer.renderingLayerMask = sourceRenderer.renderingLayerMask;
        meshRenderer.enabled = sourceRenderer.enabled;

        temporaryRenderer.enabled = false;
        // Destroy is deferred in Play Mode; release the input reference now.
        temporaryRenderer.sharedMesh = null;
        if (Application.isPlaying)
        {
            UnityEngine.Object.Destroy(temporaryRenderer);
        }
        else
        {
            UnityEngine.Object.DestroyImmediate(temporaryRenderer);
        }

        // Detach the fragment from the character hierarchy while preserving the
        // world pose captured above. It can now move independently of the enemy.
        fragmentTransform.SetParent(null, true);

        RecenterPhysicsFragmentPivot(bakedMesh, fragmentTransform);

        //GameCapstoneDesign - 기존 박스 콜라이더 설정은 비교를 위해 주석으로 보존한다.
        // var boxCollider = fragmentObject.AddComponent<BoxCollider>();
        // boxCollider.center = bakedMesh.bounds.center;
        // boxCollider.size = bakedMesh.bounds.size;

        //GameCapstoneDesign - 파편의 실제 형상을 사용하는 동적 Convex MeshCollider.
        var meshCollider = fragmentObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = bakedMesh;
        meshCollider.convex = true;

        var rigidBody = fragmentObject.AddComponent<Rigidbody>();
        rigidBody.useGravity = true;
        rigidBody.isKinematic = false;
        rigidBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        GeneratedMeshOwner.Adopt(fragmentObject, bakedMesh);

        return meshRenderer;
    }

    // Only final physics meshes are recentered. Skinned/body inputs keep the
    // original coordinate system required by their skeleton and reconciliation.
    private static void RecenterPhysicsFragmentPivot(Mesh mesh, Transform fragmentTransform)
    {
        if (mesh.vertexCount == 0)
        {
            return;
        }

        mesh.RecalculateBounds();
        Vector3 center = mesh.bounds.center;
        Vector3 worldOffset = fragmentTransform.TransformVector(center);
        Vector3 worldPivot = fragmentTransform.TransformPoint(center);
        var rigidBody = fragmentTransform.GetComponent<Rigidbody>();
        bool customCenterOfMass = rigidBody != null && !rigidBody.automaticCenterOfMass;
        Vector3 centerOfMass = customCenterOfMass ? rigidBody.centerOfMass : default;

        Vector3[] vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] -= center;
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
        fragmentTransform.position = worldPivot;

        if (customCenterOfMass)
        {
            // Rigidbody COM coordinates include rotation but not Transform scale.
            // Keep the custom world COM while leaving automatic mass properties alone.
            rigidBody.centerOfMass = centerOfMass -
                Quaternion.Inverse(fragmentTransform.rotation) * worldOffset;
        }
    }

    // Takes ownership of the generated input. FindDisconnectedMeshes returns new meshes;
    // only those returned islands are transferred to the caller.
    private static Mesh[] SplitGeneratedMeshIntoIslands(Mesh mesh)
    {
        try
        {
            return MeshUtils.FindDisconnectedMeshes(mesh);
        }
        finally
        {
            DestroyGeneratedMesh(mesh);
        }
    }

    //GameCapstoneDesign
    internal static void DestroyGeneratedMesh(Mesh mesh)
    {
        if (mesh == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            UnityEngine.Object.Destroy(mesh);
        }
        else
        {
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    /// <summary>
    /// Creates a new GameObject from the fragment data
    /// </summary>
    /// <param name="fragmentMeshData">Geometry of the fragment produced by the slicer</param>
    /// <param name="sourceObject">The source object to fragment. This object must have a MeshFilter, a RigidBody and a Collider.</param>
    /// <param name="fragmentTemplate">The template GameObject that each fragment will clone</param>
    /// <param name="parent">The parent transform for the fragment objects</param>
    /// <param name="i">Fragment counter</param>
    private static void CreateFragment(FragmentData fragmentMeshData,
                                       GameObject sourceObject,
                                       GameObject fragmentTemplate,
                                       Transform parent,
                                       bool saveToDisk,
                                       string saveFolderPath,
                                       bool detectFloatingFragments,
                                       ref int i)
    {
        // If there is no mesh data, don't create an object
        if (fragmentMeshData.Triangles.Length == 0)
        {
            return;
        }

        Mesh[] meshes;
        Mesh fragmentMesh = fragmentMeshData.ToMesh();
        var fragmentSize = fragmentMesh.bounds.size;

        // If the "Detect Floating Fragments" option is enabled, take the fragment mesh and
        // identify disconnected sets of geometry within it, treating each of these as a
        // separate physical object
        if (detectFloatingFragments)
        {
            meshes = SplitGeneratedMeshIntoIslands(fragmentMesh);
        }
        else
        {
            meshes = new Mesh[] { fragmentMesh };
        }

        var parentSize = sourceObject.GetComponent<MeshFilter>().sharedMesh.bounds.size;
        var parentMass = sourceObject.GetComponent<Rigidbody>().mass;

        for(int k = 0; k < meshes.Length; k++)
        {
            GameObject fragment = GameObject.Instantiate(fragmentTemplate, parent);
            fragment.name = $"Fragment{i}";
            fragment.transform.localPosition = Vector3.zero;
            fragment.transform.localRotation = Quaternion.identity;
            fragment.transform.localScale = sourceObject.transform.localScale;

            meshes[k].name = System.Guid.NewGuid().ToString();

            RecenterPhysicsFragmentPivot(meshes[k], fragment.transform);

            // Update mesh to the new sliced mesh
            var meshFilter = fragment.GetComponent<MeshFilter>();
            meshFilter.sharedMesh = meshes[k];

            var collider = fragment.GetComponent<MeshCollider>();

            // If fragment collisions are disabled, collider will be null
            collider.sharedMesh = meshes[k];
            collider.convex = true;
            collider.sharedMaterial = fragment.GetComponent<Collider>().sharedMaterial;

            // Compute mass of the sliced object by dividing mesh bounds by density
            var rigidBody = fragment.GetComponent<Rigidbody>();

            var size = fragmentSize;
            float density = (parentSize.x * parentSize.y * parentSize.z) / parentMass;
            rigidBody.mass = (size.x * size.y * size.z) / density;
            
            // This code only compiles for the editor
            #if UNITY_EDITOR
            if (saveToDisk)
            {
                string path = $"{saveFolderPath}/{meshes[k].name}.asset";
                AssetDatabase.CreateAsset(meshes[k], path);
            }
            #endif

            GeneratedMeshOwner.Adopt(fragment, meshes[k]);
            i++;
        }
    }
}
