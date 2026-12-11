using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Class which handles slicing a mesh into two pieces given the origin and normal of the slice plane.
/// </summary>
public static partial class MeshSlicer
{
    //GameCapstoneDesign
    // A cage plane can pass through an existing mesh vertex. Treating that
    // vertex as merely "above" loses the matching endpoint on the other slice
    // and leaves the cut boundary open.
    internal enum PlaneSide
    {
        Below,
        OnPlane,
        Above
    }

    internal const float PlaneDistanceEpsilon = 0.00001f;
    private const float DefaultBoundarySimplificationRatio =
        SliceOptions.DefaultCutBoundarySimplificationRatio;

    //GameCapstoneDesign
    private struct BoneInfluence
    {
        public int BoneIndex;
        public float Weight;

        public BoneInfluence(int boneIndex, float weight)
        {
            BoneIndex = boneIndex;
            Weight = weight;
        }
    }

    /// <summary>
    /// Slices the mesh by the plane specified by `sliceNormal` and `sliceOrigin`
    /// The sliced mesh data is return via out parameters.
    /// </summary>
    /// <param name="meshData"></param>
    /// <param name="sliceNormal">The normal of the slice plane (points towards the top slice)</param>
    /// <param name="sliceOrigin">The origin of the slice plane</param>
    /// <param name="textureScale">Scale factor to apply to UV coordinates</param>
    /// <param name="textureOffset">Offset to apply to UV coordinates</param>
    /// <param name="topSlice">Out parameter returning fragment mesh data for slice above the plane</param>
    /// <param name="bottomSlice">Out parameter returning fragment mesh data for slice below the plane</param>
    public static void Slice(FragmentData meshData,
                             Vector3 sliceNormal,
                             Vector3 sliceOrigin,
                             Vector2 textureScale,
                             Vector2 textureOffset,
                             out FragmentData topSlice,
                             out FragmentData bottomSlice,
                             float boundarySimplificationRatio = DefaultBoundarySimplificationRatio)
    {
        //GameCapstoneDesign
        SliceWithResult(
            meshData,
            sliceNormal,
            sliceOrigin,
            textureScale,
            textureOffset,
            -1,
            -1,
            -1,
            out topSlice,
            out bottomSlice,
            false,
            boundarySimplificationRatio);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Slicing entry point that returns local diagnostics with both mesh halves.
    /// Diagnostics do not perform volume validation and do not reject otherwise
    /// valid geometry merely because another independent boundary is incomplete.
    /// </summary>
    public static MeshSliceResult SliceWithResult(
        FragmentData meshData,
        Vector3 sliceNormal,
        Vector3 sliceOrigin,
        Vector2 textureScale,
        Vector2 textureOffset,
        out FragmentData topSlice,
        out FragmentData bottomSlice,
        bool captureExtendedDiagnostics = false,
        float boundarySimplificationRatio = DefaultBoundarySimplificationRatio)
    {
        return SliceWithResult(
            meshData,
            sliceNormal,
            sliceOrigin,
            textureScale,
            textureOffset,
            -1,
            -1,
            -1,
            out topSlice,
            out bottomSlice,
            captureExtendedDiagnostics,
            boundarySimplificationRatio);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Slices mesh data while tagging every generated cap with operation, cage-plane,
    /// and paired-boundary identifiers for later geometry reconciliation.
    /// </summary>
    public static void Slice(FragmentData meshData,
                             Vector3 sliceNormal,
                             Vector3 sliceOrigin,
                             Vector2 textureScale,
                             Vector2 textureOffset,
                             int cutOperationId,
                             int cagePlaneId,
                             int boundaryPairId,
                             out FragmentData topSlice,
                             out FragmentData bottomSlice,
                             float boundarySimplificationRatio = DefaultBoundarySimplificationRatio)
    {
        //GameCapstoneDesign
        SliceWithResult(
            meshData,
            sliceNormal,
            sliceOrigin,
            textureScale,
            textureOffset,
            cutOperationId,
            cagePlaneId,
            boundaryPairId,
            out topSlice,
            out bottomSlice,
            false,
            boundarySimplificationRatio);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Tagged safe slicing path. The returned status describes whether every
    /// required cut boundary was capped successfully.
    /// </summary>
    public static MeshSliceResult SliceWithResult(
                             FragmentData meshData,
                             Vector3 sliceNormal,
                             Vector3 sliceOrigin,
                             Vector2 textureScale,
                             Vector2 textureOffset,
                             int cutOperationId,
                             int cagePlaneId,
                             int boundaryPairId,
                             out FragmentData topSlice,
                             out FragmentData bottomSlice,
                             bool captureExtendedDiagnostics = false,
                             float boundarySimplificationRatio = DefaultBoundarySimplificationRatio,
                             bool deferCutRegionCommit = false)
    {
        return SliceInternal(meshData, sliceNormal, sliceOrigin, textureScale, textureOffset,
            cutOperationId, cagePlaneId, boundaryPairId, out topSlice, out bottomSlice,
            captureExtendedDiagnostics, boundarySimplificationRatio, false, deferCutRegionCommit);
    }

    // The cage keeps newly created caps as polygons until all its planes are applied.
    internal static MeshSliceResult SliceCageWithResult(
        FragmentData meshData, Vector3 sliceNormal, Vector3 sliceOrigin,
        Vector2 textureScale, Vector2 textureOffset, int cutOperationId, int cagePlaneId,
        out FragmentData topSlice, out FragmentData bottomSlice,
        bool captureExtendedDiagnostics, float boundarySimplificationRatio, bool consumeIntermediate = false)
    {
        if (meshData.CageBoundary == null)
            meshData.CageBoundary = new CageBoundaryContext();
        return SliceInternal(meshData, sliceNormal, sliceOrigin, textureScale, textureOffset,
            cutOperationId, cagePlaneId, cagePlaneId, out topSlice, out bottomSlice,
            captureExtendedDiagnostics, boundarySimplificationRatio, true, consumeIntermediate: consumeIntermediate);
    }

    private static MeshSliceResult SliceInternal(
        FragmentData meshData, Vector3 sliceNormal, Vector3 sliceOrigin,
        Vector2 textureScale, Vector2 textureOffset, int cutOperationId, int cagePlaneId,
        int boundaryPairId, out FragmentData topSlice, out FragmentData bottomSlice,
        bool captureExtendedDiagnostics, float boundarySimplificationRatio, bool deferCaps,
        bool deferCutRegionCommit = false, bool consumeIntermediate = false)
    {
        var plane = new MathUtils.PlaneEquation(sliceNormal, sliceOrigin);
        if (!plane.IsValid)
            throw new ArgumentException("The slice requires a finite origin and a finite, nonzero normal.");
        sliceNormal = plane.Normal;
        // On-plane vertices can be referenced by either output.
        var side = new PlaneSide[meshData.vertexCount];
        var distances = deferCaps ? new double[side.Length] : null;
        void ClassifyVertex(int i)
        {
            double distance = plane.SignedDistance(GetVertex(meshData, i).slicePosition);
            if (distances != null) distances[i] = distance;
            side[i] = ClassifyPoint(distance);
        }
        int topCount = 0, bottomCount = 0;
        for (int i = 0; i < side.Length; i++)
        {
            ClassifyVertex(i);
            if (side[i] != PlaneSide.Below) topCount++;
            if (side[i] != PlaneSide.Above) bottomCount++;
        }

        var diagnostics = new CutBoundaryDiagnostics(captureExtendedDiagnostics);
        // Only the private intermediate interior can be transferred. Pending caps
        // have their own vertices and can cross even when every surface vertex is below.
        if (consumeIntermediate && topCount == 0 && AllCapsBelow())
        {
            topSlice = null;
            bottomSlice = meshData;
            diagnostics.ProcessedTriangleCount = meshData.triangleCount / 3;
            return new MeshSliceResult { BottomSlice = bottomSlice, Diagnostics = diagnostics,
                CutOperationId = cutOperationId, CagePlaneId = cagePlaneId };
        }

        bool AllCapsBelow()
        {
            foreach (DeferredCutFace face in meshData.DeferredCutFaces)
            {
                if (face.Vertices.Count < 3) return false;
                foreach (MeshVertex vertex in face.Vertices)
                    if (ClassifyPoint(plane.SignedDistance(vertex.slicePosition)) != PlaneSide.Below)
                        return false;
            }
            return true;
        }

        topSlice = new FragmentData(meshData, topCount);
        bottomSlice = new FragmentData(meshData, bottomCount);
        topSlice.CutRegionCommit = bottomSlice.CutRegionCommit = new CutRegionCommit();

        //GameCapstoneDesign
        // Aggregate on-plane adjacency across material seams and deferred caps
        // before deciding which edges actually separate the two outputs.
        var onPlaneEdges = new OnPlaneEdgeIncidences(topSlice, cagePlaneId);
        var intersections = new SurfaceIntersectionCache(meshData, topSlice, bottomSlice, plane, distances);
        // Material slots and the inherited cut slot are processed in input order.
        for (int sm = 0; sm < meshData.Triangles.Length; sm++)
            SplitTriangles(meshData, topSlice, bottomSlice, side, sm, cagePlaneId,
                diagnostics, onPlaneEdges, intersections);

        ClipDeferredCutFaces(meshData, topSlice, bottomSlice,
            plane, cagePlaneId, diagnostics, onPlaneEdges, consumeIntermediate);
        onPlaneEdges.RegisterBoundaries();

        // Fill in the cut plane for each mesh.
        // The slice normal points to the "above" mesh, so the face normal for the cut face
        // on the above mesh is opposite of the slice normal. Conversely, normal for the
        // cut face on the "below" mesh is in the direction of the slice normal
        FillCutFaces(
            topSlice,
            bottomSlice,
            -sliceNormal,
            textureScale,
            textureOffset,
            cutOperationId,
            cagePlaneId,
            boundaryPairId,
            boundarySimplificationRatio,
            diagnostics,
            deferCaps);

        if (deferCaps)
        {
            topSlice.CageBoundary?.PreserveOutside(topSlice);
            // Surface triangles use Vertices; pending faces own their polygon
            // vertices. Per-plane boundary buffers have no remaining consumers.
            topSlice.CutVertices.Clear();
            topSlice.CutVertexSources.Clear();
            topSlice.Constraints.Clear();
            bottomSlice.CutVertices.Clear();
            bottomSlice.CutVertexSources.Clear();
            bottomSlice.Constraints.Clear();
        }

        //GameCapstoneDesign
        var result = new MeshSliceResult
        {
            TopSlice = topSlice,
            BottomSlice = bottomSlice,
            Diagnostics = diagnostics,
            CutOperationId = cutOperationId,
            CagePlaneId = cagePlaneId
        };
        if (!deferCutRegionCommit && result.IsSafe) topSlice.CommitCutRegions();
        return result;
    }

    /// <summary>
    /// Fills or defers the paired cut faces. topCapNormal is the outward normal
    /// of the top slice's cap, opposite to the plane normal used for classification.
    /// The bottom cap uses the opposite normal.
    /// </summary>
    /// <param name="topSlice">Fragment mesh data for slice above the slice plane</param>
    /// <param name="bottomSlice">Fragment mesh data for slice below the slice plane</param>
    /// <param name="topCapNormal">Outward normal of the top cap, pointing towards the bottom slice</param>
    /// <param name="textureScale">Scale factor to apply to UV coordinates</param>
    /// <param name="textureOffset">Offset to apply to UV coordinates</param>
    private static void FillCutFaces(FragmentData topSlice,
                                     FragmentData bottomSlice,
                                     Vector3 topCapNormal,
                                     Vector2 textureScale,
                                     Vector2 textureOffset,
                                     int cutOperationId,
                                     int cagePlaneId,
                                     int boundaryPairId,
                                     float boundarySimplificationRatio,
                                     CutBoundaryDiagnostics diagnostics,
                                     bool deferCaps = false,
                                     List<CutBoundaryLoop> preparedLoops = null,
                                     CutBoundaryDiagnostics preparedDiagnostics = null,
                                     bool boundaryReferencesBound = false)
    {
        //GameCapstoneDesign
        diagnostics.InputSegmentCount = topSlice.Constraints.Count;
        diagnostics.InputCutVertexCount = topSlice.CutVertices.Count;
        // Since the topSlice and bottomSlice both share the same cut face, we only need to calculate it
        // once. Then the same vertex/triangle data for the face will be used for both slices, except
        // with the normals reversed.

        // First need to weld the coincident vertices for the triangulation to work properly
        CutBoundaryFeatures features = topSlice.BoundaryFeatures;
        CutFaceWeldResult weldResult = topSlice.WeldCutFaceVertices(bottomSlice,
            (features & CutBoundaryFeatures.AdditionalWelding) != 0,
            (features & CutBoundaryFeatures.ShortEdgeMerging) != 0, boundaryReferencesBound);
        diagnostics.RemovedDegenerateEdgeCount += weldResult.RemovedDegenerateEdges;
        diagnostics.RemovedDuplicateEdgeCount += weldResult.RemovedDuplicateEdges;
        diagnostics.InvalidIndexCount += weldResult.InvalidIndices;

        // Both slice paths share the simplified rim with their surface geometry.
        CutFaceWeldResult simplificationResult =
            (features & CutBoundaryFeatures.BoundarySimplification) != 0
            ? topSlice.SimplifyConnectedCutBoundary(
                bottomSlice,
                boundarySimplificationRatio, true)
            : default;
        diagnostics.RemovedDegenerateEdgeCount +=
            simplificationResult.RemovedDegenerateEdges;
        diagnostics.RemovedDuplicateEdgeCount +=
            simplificationResult.RemovedDuplicateEdges;
        diagnostics.InvalidIndexCount += simplificationResult.InvalidIndices;

        diagnostics.WeldedCutVertexCount = topSlice.CutVertices.Count;
        diagnostics.WeldedSegmentCount = topSlice.Constraints.Count;
        if (weldResult.InvalidIndices > 0)
        {
            diagnostics.AddDetail($"weld rejected {weldResult.InvalidIndices} invalid constraint index(es)");
        }

        // Immediate results expose the shared boundary even when it cannot
        // form a cap. Deferred results keep only surface/polygon references.
        if (!deferCaps)
        {
            bottomSlice.CutVertices = new List<MeshVertex>(topSlice.CutVertices);
            bottomSlice.CutVertexSources = new List<CutVertexSource>(topSlice.CutVertexSources);
            bottomSlice.Constraints = new List<EdgeConstraint>(topSlice.Constraints.Count);
            foreach (EdgeConstraint constraint in topSlice.Constraints)
                bottomSlice.Constraints.Add(constraint.ReversedWithSource());
        }

        // Need at least 3 vertices to triangulate
        if (topSlice.CutVertices.Count < 3 || topSlice.Constraints.Count < 3)
        {
            if (diagnostics.InputSegmentCount > 0)
            {
                diagnostics.OpenComponentCount++;
                diagnostics.AddDetail(
                    $"insufficient boundary after cleanup: vertices={topSlice.CutVertices.Count}, " +
                    $"edges={topSlice.Constraints.Count}");
            }
            return;
        }

        //GameCapstoneDesign
        // A single plane can intersect several disconnected body regions. Split
        // the constraint graph first so Delaunay triangulation cannot bridge one
        // closed boundary to another.
        List<CutBoundaryLoop> loops;
        if (preparedLoops != null && diagnostics.InputCutVertexCount == topSlice.CutVertices.Count &&
            diagnostics.InputSegmentCount == topSlice.Constraints.Count)
        {
            loops = preparedLoops;
            diagnostics.Add(preparedDiagnostics);
        }
        else
            loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
                topSlice.CutVertices, topSlice.Constraints, diagnostics,
                (features & CutBoundaryFeatures.OpenChainRecovery) != 0);

        if (deferCaps)
        {
            for (int loopId = 0; loopId < loops.Count; loopId++)
                StoreDeferredCutFace(topSlice, bottomSlice, loops[loopId], topCapNormal,
                    cutOperationId, cagePlaneId, boundaryPairId, loopId);
            return;
        }

        int offsetTop = topSlice.Vertices.Count;
        int offsetBottom = bottomSlice.Vertices.Count;
        int boundaryFaceId = 0;
        GetCapBasis(topCapNormal, out Vector3 tangentDirection, out Vector3 bitangentDirection);

        for (int loopId = 0; loopId < loops.Count; loopId++)
        {
            CutBoundaryLoop loop = loops[loopId];
            diagnostics.TriangulationInputLoopCount++;
            diagnostics.TriangulationInputVertexCount += loop.Vertices.Count;
            // Ear clipping first; CDT receives the full boundary on failure.
            List<int> preparedTriangles = BuildCapTriangles(
                loop,
                topSlice.CutVertices,
                topCapNormal,
                diagnostics);
            if (preparedTriangles.Count < 3)
            {
                RecordCutLoopFailure(diagnostics, loop);
                diagnostics.AddDetail(
                    $"cap triangulation failed for loop {loopId}: " +
                    $"vertices={loop.Vertices.Count}, edges={loop.Constraints.Count}");
                continue;
            }

            // Update only the vertices owned by this loop. Each loop receives an
            // independent planar UV projection while retaining interpolated bone data.
            for (int localIndex = 0; localIndex < loop.GlobalVertexIndices.Count; localIndex++)
            {
                int globalIndex = loop.GlobalVertexIndices[localIndex];
                topSlice.CutVertices[globalIndex] = PrepareCapVertex(
                    topSlice.CutVertices[globalIndex], loop.Vertices[0].slicePosition,
                    topCapNormal, tangentDirection, bitangentDirection,
                    textureScale, textureOffset, topSlice.HasTangents, 1f);
                bottomSlice.CutVertices[globalIndex] = PrepareCapVertex(
                    bottomSlice.CutVertices[globalIndex], loop.Vertices[0].slicePosition,
                    -topCapNormal, tangentDirection, bitangentDirection,
                    textureScale, textureOffset, topSlice.HasTangents, -1f);
            }

            for (int triangleIndex = 0;
                 triangleIndex + 2 < preparedTriangles.Count;
                 triangleIndex += 3)
            {
                int global0 = preparedTriangles[triangleIndex];
                int global1 = preparedTriangles[triangleIndex + 1];
                int global2 = preparedTriangles[triangleIndex + 2];

                TriangleProvenance topProvenance = TriangleProvenance.Cut(
                    cutOperationId,
                    cagePlaneId,
                    boundaryPairId,
                    loopId,
                    boundaryFaceId,
                    FragmentSliceSide.Top);
                TriangleProvenance bottomProvenance = TriangleProvenance.Cut(
                    cutOperationId,
                    cagePlaneId,
                    boundaryPairId,
                    loopId,
                    boundaryFaceId,
                    FragmentSliceSide.Bottom);
                topProvenance = topProvenance.BeginCutRegion(topSlice.CutRegionCommit);
                bottomProvenance = bottomProvenance.BeginCutRegion(bottomSlice.CutRegionCommit);

                topSlice.AddTriangle(
                    offsetTop + global0,
                    offsetTop + global1,
                    offsetTop + global2,
                    topSlice.CutFaceSubMeshIndex,
                    topProvenance);

                bottomSlice.AddTriangle(
                    offsetBottom + global0,
                    offsetBottom + global2,
                    offsetBottom + global1,
                    bottomSlice.CutFaceSubMeshIndex,
                    bottomProvenance);
                diagnostics.GeneratedCapTriangleCount++;
                boundaryFaceId++;
            }
        }

    }

    private static void GetCapBasis(Vector3 normal, out Vector3 tangent, out Vector3 bitangent)
    {
        Vector3 referenceAxis = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) > 0.99f
            ? Vector3.right : Vector3.up;
        tangent = Vector3.Cross(referenceAxis, normal).normalized;
        bitangent = Vector3.Cross(normal, tangent).normalized;
    }

    private static MeshVertex PrepareCapVertex(MeshVertex vertex, Vector3 origin,
        Vector3 normal, Vector3 tangent, Vector3 bitangent,
        Vector2 textureScale, Vector2 textureOffset, bool hasTangents, float handedness)
    {
        Vector3 delta = vertex.slicePosition - origin;
        vertex.normal = normal;
        vertex.uv = new Vector2(Vector3.Dot(delta, tangent) * textureScale.x + textureOffset.x,
            Vector3.Dot(delta, bitangent) * textureScale.y + textureOffset.y);
        if (hasTangents)
            vertex.tangent = new Vector4(tangent.x, tangent.y, tangent.z, handedness);
        return vertex;
    }

    //GameCapstoneDesign
    // Uses real boundary vertices: ear clipping first, full-constraint CDT on failure.
    private static List<int> BuildCapTriangles(
        CutBoundaryLoop loop,
        IReadOnlyList<MeshVertex> cutVertices,
        Vector3 sliceNormal,
        CutBoundaryDiagnostics diagnostics, bool convexFastPath = false)
    {
        var prepared = new List<int>();
        if (CutBoundaryLoopExtractor.TryOrderClosedLoop(
                loop,
                out List<int> orderedLocalIndices) &&
            TriangulateOrderedBoundary(orderedLocalIndices, loop, cutVertices, sliceNormal, prepared, convexFastPath))
        {
            diagnostics.EarClippingSuccessCount++;
            return prepared;
        }
        diagnostics.EarClippingFailureCount++;

        // Deferred faces already have an ordered rim. Build a graph only when
        // the constrained fallback actually needs one.
        if (loop.Constraints.Count == 0 && loop.OrderedLocalIndices != null)
        {
            List<int> order = loop.OrderedLocalIndices;
            for (int i = 0; i < order.Count; i++)
                loop.Constraints.Add(new EdgeConstraint(order[i], order[(i + 1) % order.Count]));
        }

        var posedLoopVertices = new List<MeshVertex>(loop.Vertices.Count);
        for (int i = 0; i < loop.Vertices.Count; i++)
        {
            MeshVertex vertex = loop.Vertices[i];
            vertex.position = vertex.slicePosition;
            posedLoopVertices.Add(vertex);
        }

        try
        {
            diagnostics.ConstrainedTriangulatorCallCount++;
            var triangulator = new ConstrainedTriangulator(
                posedLoopVertices,
                loop.Constraints,
                sliceNormal);
            int[] triangles = triangulator.Triangulate();
            if (triangulator.HasValidInput && triangulator.ConstraintsSatisfied &&
                triangles != null && triangles.Length >= 3 && triangles.Length % 3 == 0)
            {
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int local0 = triangles[i];
                    int local1 = triangles[i + 1];
                    int local2 = triangles[i + 2];
                    if (!IsLocalTriangleIndexValid(loop, local0) ||
                        !IsLocalTriangleIndexValid(loop, local1) ||
                        !IsLocalTriangleIndexValid(loop, local2) ||
                        !AddOrientedCapTriangle(prepared,
                            loop.GlobalVertexIndices[local0],
                            loop.GlobalVertexIndices[local1],
                            loop.GlobalVertexIndices[local2], cutVertices, sliceNormal))
                    {
                        break;
                    }
                }

                // Constraint insertion succeeded; preserve its entire output,
                // rather than accepting a subset after conversion rejects a face.
                if (prepared.Count == triangles.Length)
                {
                    diagnostics.ConstrainedTriangulatorSuccessCount++;
                    return prepared;
                }
            }
            if (!triangulator.ConstraintsSatisfied)
                diagnostics.AddDetail($"CDT constraint insertion failed: {triangulator.ConstraintFailureReason}");
            diagnostics.ConstrainedTriangulatorFailureCount++;
        }
        catch (Exception exception)
        {
            diagnostics.TriangulationExceptionCount++;
            diagnostics.ConstrainedTriangulatorFailureCount++;
            diagnostics.AddDetail($"triangulation exception: {exception.GetType().Name}");
        }

        prepared.Clear();
        return prepared;
    }

    //GameCapstoneDesign
    // Ear clipping supports both convex and concave simple boundaries without a
    // synthetic centre point and without connecting independent body regions.
    internal static bool TriangulateOrderedBoundary(
        IReadOnlyList<int> orderedLocalIndices,
        CutBoundaryLoop loop,
        IReadOnlyList<MeshVertex> cutVertices,
        Vector3 sliceNormal,
        List<int> output, bool convexFastPath = false)
    {
        if (orderedLocalIndices.Count < 3)
        {
            return false;
        }

        if (orderedLocalIndices.Count == 3)
            return AddOrientedCapTriangle(output, loop.GlobalVertexIndices[orderedLocalIndices[0]],
                loop.GlobalVertexIndices[orderedLocalIndices[1]], loop.GlobalVertexIndices[orderedLocalIndices[2]],
                cutVertices, sliceNormal);
        GetCapBasis(sliceNormal, out Vector3 tangent, out Vector3 bitangent);
        var polygon = new List<int>(orderedLocalIndices.Count);
        var points = new List<(double x, double y)>(orderedLocalIndices.Count);
        Vector3 origin = cutVertices[loop.GlobalVertexIndices[orderedLocalIndices[0]]].slicePosition;
        for (int i = 0; i < orderedLocalIndices.Count; i++)
        {
            int localIndex = orderedLocalIndices[i];
            int globalIndex = loop.GlobalVertexIndices[localIndex];
            Vector3 point = cutVertices[globalIndex].slicePosition;
            polygon.Add(globalIndex);
            points.Add((MathUtils.ProjectRelative(point, origin, tangent),
                MathUtils.ProjectRelative(point, origin, bitangent)));
        }

        double signedArea = 0d;
        for (int i = 0; i < points.Count; i++)
        {
            var current = points[i];
            var next = points[(i + 1) % points.Count];
            signedArea += current.x * next.y - next.x * current.y;
        }
        bool counterClockwise = signedArea >= 0f;
        bool strictlyConvex = convexFastPath && loop.IsSimpleBoundary;
        for (int i = 0; strictlyConvex && i < points.Count; i++)
        {
            int turn = CapOrientation(points[i], points[(i + 1) % points.Count], points[(i + 2) % points.Count]);
            strictlyConvex &= counterClockwise ? turn > 0 : turn < 0;
        }

        var remaining = new List<int>(polygon.Count);
        for (int i = 0; i < polygon.Count; i++)
        {
            remaining.Add(i);
        }

        int earSearchOffset = 0;
        int guard = remaining.Count * remaining.Count;
        while (remaining.Count > 3 && guard-- > 0)
        {
            int bestEarPosition = -1;
            for (int step = 0; step < remaining.Count; step++)
            {
                int i = (earSearchOffset + step) % remaining.Count;
                int previous = remaining[(i + remaining.Count - 1) % remaining.Count];
                int current = remaining[i];
                int next = remaining[(i + 1) % remaining.Count];
                if ((!strictlyConvex && !IsEar(previous, current, next, remaining, points, counterClockwise)) ||
                    !AddOrientedCapTriangle(output, polygon[previous], polygon[current], polygon[next],
                        cutVertices, sliceNormal))
                {
                    continue;
                }

                bestEarPosition = i;
                break;
            }

            if (bestEarPosition < 0)
            {
                break;
            }

            // The selected ear has already emitted a valid triangle.
            remaining.RemoveAt(bestEarPosition);
            if (remaining.Count > 0)
            {
                // Start the next search on the opposite side of the remaining
                // polygon. This avoids repeatedly peeling from one fixed corner
                // (the long fan pattern) without evaluating extra ears or adding
                // any geometry.
                earSearchOffset =
                    (bestEarPosition + remaining.Count / 2) % remaining.Count;
            }
        }

        if (remaining.Count == 3 &&
            AddOrientedCapTriangle(output, polygon[remaining[0]], polygon[remaining[1]],
                polygon[remaining[2]], cutVertices, sliceNormal))
        {
            return true;
        }

        //GameCapstoneDesign
        // A partial ear-clipping result is not a valid cap. In particular,
        // collinear boundary points can stall clipping; replacing that boundary
        // with a fan may skip those shared points and create T-junctions against
        // the surface triangles. Clear the partial result so BuildCapTriangles
        // uses the existing constrained-triangulation fallback with the complete
        // boundary constraints instead.
        output.Clear();
        return false;
    }

    //GameCapstoneDesign
    private static bool IsEar(
        int previous,
        int current,
        int next,
        IReadOnlyList<int> remaining,
        IReadOnlyList<(double x, double y)> points,
        bool counterClockwise)
    {
        int turn = CapOrientation(points[previous], points[current], points[next]);
        if ((counterClockwise && turn <= 0) || (!counterClockwise && turn >= 0))
        {
            return false;
        }

        for (int i = 0; i < remaining.Count; i++)
        {
            int candidate = remaining[i];
            if (candidate == previous || candidate == current || candidate == next)
            {
                continue;
            }
            if (PointInsideTriangle(
                    points[candidate],
                    points[previous],
                    points[current],
                    points[next]))
            {
                return false;
            }
        }
        return true;
    }

    //GameCapstoneDesign
    private static bool PointInsideTriangle(
        (double x, double y) point,
        (double x, double y) a,
        (double x, double y) b,
        (double x, double y) c)
    {
        int ab = CapOrientation(a, b, point);
        int bc = CapOrientation(b, c, point);
        int ca = CapOrientation(c, a, point);
        bool hasNegative = ab < 0 || bc < 0 || ca < 0;
        bool hasPositive = ab > 0 || bc > 0 || ca > 0;
        return !(hasNegative && hasPositive);
    }

    // Use the same local determinant and relative float-input precision for
    // convexity and containment; a fixed area cutoff rejects small valid ears.
    private static int CapOrientation(
        (double x, double y) a, (double x, double y) b, (double x, double y) c)
    {
        double first = (b.x - a.x) * (c.y - a.y);
        double second = (b.y - a.y) * (c.x - a.x);
        double cross = first - second;
        const double floatRelativePrecision = 1.1920928955078125e-7d;
        double tolerance = (Math.Abs(first) + Math.Abs(second)) * floatRelativePrecision;
        return cross > tolerance ? 1 : cross < -tolerance ? -1 : 0;
    }

    //GameCapstoneDesign
    private static bool IsLocalTriangleIndexValid(CutBoundaryLoop loop, int index)
    {
        return index >= 0 && index < loop.GlobalVertexIndices.Count;
    }

    //GameCapstoneDesign
    private static bool AddOrientedCapTriangle(
        List<int> output,
        int index0,
        int index1,
        int index2,
        IReadOnlyList<MeshVertex> cutVertices,
        Vector3 sliceNormal)
    {
        Vector3 position0 = cutVertices[index0].slicePosition;
        Vector3 position1 = cutVertices[index1].slicePosition;
        Vector3 position2 = cutVertices[index2].slicePosition;
        Vector3 geometricNormal = MathUtils.TriangleNormal(position0, position1, position2);
        if (geometricNormal.Equals(Vector3.zero))
        {
            return false;
        }

        if (Vector3.Dot(geometricNormal, sliceNormal) < 0f)
        {
            int swap = index1;
            index1 = index2;
            index2 = swap;
        }
        output.Add(index0);
        output.Add(index1);
        output.Add(index2);
        return true;
    }

    //GameCapstoneDesign
    // Failure to close one best-effort recovered open path must not invalidate
    // independent caps from the same slice. Original closed-loop failures keep
    // the existing blocking diagnostic because those inputs should have been
    // directly triangulatable.
    private static void RecordCutLoopFailure(
        CutBoundaryDiagnostics diagnostics,
        CutBoundaryLoop loop)
    {
        if (loop.IsRecoveredOpenPath)
        {
            diagnostics.OpenComponentCount++;
        }
        else
        {
            diagnostics.TriangulationFailureCount++;
        }
    }

    //GameCapstoneDesign
    internal static PlaneSide ClassifyPoint(double distance)
    {
        if (distance > PlaneDistanceEpsilon)
        {
            return PlaneSide.Above;
        }

        if (distance < -PlaneDistanceEpsilon)
        {
            return PlaneSide.Below;
        }

        return PlaneSide.OnPlane;
    }

    //GameCapstoneDesign
    private static int GetOrAddMappedVertex(
        FragmentData source,
        FragmentData target,
        int sourceIndex)
    {
        if ((uint)sourceIndex < (uint)target.IndexMap.Length && target.IndexMap[sourceIndex] >= 0)
            return target.IndexMap[sourceIndex];
        return target.GetOrAddMappedVertex(GetVertex(source, sourceIndex), sourceIndex);
    }

    //GameCapstoneDesign
    private static void AddMappedTriangle(
        FragmentData source,
        FragmentData target,
        int first,
        int second,
        int third,
        int subMeshIndex,
        TriangleProvenance provenance)
    {
        target.AddTriangle(
            GetOrAddMappedVertex(source, target, first),
            GetOrAddMappedVertex(source, target, second),
            GetOrAddMappedVertex(source, target, third),
            subMeshIndex,
            provenance);
    }

    //GameCapstoneDesign
    private static int CountSide(PlaneSide a, PlaneSide b, PlaneSide c, PlaneSide target)
    {
        int count = 0;
        if (a == target) count++;
        if (b == target) count++;
        if (c == target) count++;
        return count;
    }

    /// <summary>
    /// Identifies triangles that are intersected by the slice plane and splits them in two
    /// </summary>
    /// <param name="meshData"></param>
    /// <param name="topSlice">Fragment mesh data for slice above the slice plane</param>
    /// <param name="bottomSlice">Fragment mesh data for slice above the slice plane</param>
    /// <param name="sliceNormal">The normal of the slice plane (points towards the top slice)</param>
    /// <param name="sliceOrigin">The origin of the slice plane</param>
    /// <param name="side">Array mapping each vertex to either the top/bottom slice</param>
    /// <param name="subMesh">Index of the sub mesh</param>
    private static void SplitTriangles(FragmentData meshData,
                                       FragmentData topSlice,
                                       FragmentData bottomSlice,
                                       PlaneSide[] side,
                                       int subMeshIndex,
                                       int cagePlaneId,
                                       CutBoundaryDiagnostics diagnostics,
                                       OnPlaneEdgeIncidences onPlaneEdges,
                                       SurfaceIntersectionCache intersections)
    {
        // The source triangle lists are read-only during this slice. Avoid
        // copying every material slot, including previously committed caps.
        List<int> triangles = meshData.Triangles[subMeshIndex];
        // Keep track of vertices that lie on the intersection plane
        int a, b, c;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            diagnostics.ProcessedTriangleCount++;
            //GameCapstoneDesign
            TriangleProvenance provenance = meshData.GetTriangleProvenance(subMeshIndex, i / 3);

            // Get vertex indexes for this triangle
            a = triangles[i];
            b = triangles[i + 1];
            c = triangles[i + 2];

            if (side[a] != PlaneSide.OnPlane && side[a] == side[b] && side[b] == side[c])
            {
                AddMappedTriangle(meshData, side[a] == PlaneSide.Above ? topSlice : bottomSlice,
                    a, b, c, subMeshIndex, provenance);
                continue;
            }
            int aboveCount = CountSide(side[a], side[b], side[c], PlaneSide.Above);
            int belowCount = CountSide(side[a], side[b], side[c], PlaneSide.Below);
            int onPlaneCount = 3 - aboveCount - belowCount;

            if (aboveCount == 0 || belowCount == 0)
            {
                FragmentData target = belowCount == 0 ? topSlice : bottomSlice;
                AddMappedTriangle(meshData, target, a, b, c, subMeshIndex, provenance);
                if (onPlaneCount == 3)
                {
                    onPlaneEdges.Add(GetVertex(meshData, a), GetVertex(meshData, b), PlaneSide.OnPlane, subMeshIndex, i / 3);
                    onPlaneEdges.Add(GetVertex(meshData, b), GetVertex(meshData, c), PlaneSide.OnPlane, subMeshIndex, i / 3);
                    onPlaneEdges.Add(GetVertex(meshData, c), GetVertex(meshData, a), PlaneSide.OnPlane, subMeshIndex, i / 3);
                }
                else if (onPlaneCount == 2)
                {
                    diagnostics.IntersectedTriangleCount++;
                    int off = side[a] != PlaneSide.OnPlane ? a : side[b] != PlaneSide.OnPlane ? b : c;
                    int first = off == a ? b : off == b ? c : a;
                    int second = off == a ? c : off == b ? a : b;
                    onPlaneEdges.Add(GetVertex(meshData, first), GetVertex(meshData, second),
                        side[off], subMeshIndex, i / 3);
                }
                continue;
            }
            diagnostics.IntersectedTriangleCount++;
            if (onPlaneCount == 1)
            {
                int onIndex = side[a] == PlaneSide.OnPlane ? a :
                              side[b] == PlaneSide.OnPlane ? b : c;
                int nextIndex = onIndex == a ? b : onIndex == b ? c : a;
                int previousIndex = onIndex == a ? c : onIndex == b ? a : b;

                SplitTriangleThroughVertex(
                    onIndex,
                    nextIndex,
                    previousIndex,
                    side[nextIndex],
                    meshData,
                    topSlice,
                    bottomSlice,
                    subMeshIndex,
                    i / 3,
                    cagePlaneId,
                    intersections,
                    provenance,
                    diagnostics);
            }
            // Triangle is intersected by the slicing plane. Need to subdivide it
            else
            {
                PlaneSide loneSide = aboveCount == 1 ? PlaneSide.Above : PlaneSide.Below;
                int lone = side[a] == loneSide ? a : side[b] == loneSide ? b : c;
                int first = lone == a ? b : lone == b ? c : a;
                int second = lone == a ? c : lone == b ? a : b;
                SplitTriangle(first, second, lone, meshData, topSlice, bottomSlice,
                    subMeshIndex, i / 3, cagePlaneId, belowCount == 1, intersections, provenance, diagnostics);
            }
        }

    }

    private readonly struct SurfaceIntersection
    {
        internal readonly int Boundary, Top, Bottom;
        private readonly int firstIndex;
        private readonly double parameter;
        internal readonly bool PreservesCutRegion;
        internal SurfaceIntersection(int boundary, int top, int bottom, int first, double t, bool preservesRegion)
        { Boundary = boundary; Top = top; Bottom = bottom; firstIndex = first; parameter = t; PreservesCutRegion = preservesRegion; }
        internal double ParameterFrom(int first) => first == firstIndex ? parameter : 1d - parameter;
    }

    // Scoped to one input mesh and plane. Input render indices preserve attribute
    // seams and independent surfaces even when their geometric boundary is shared.
    private sealed class SurfaceIntersectionCache
    {
        private readonly FragmentData source, top, bottom;
        private readonly MathUtils.PlaneEquation plane;
        private readonly double[] distances;
        private readonly Dictionary<(int, int), SurfaceIntersection> intersections =
            new Dictionary<(int, int), SurfaceIntersection>();
        private readonly List<BoneInfluence> influences = new List<BoneInfluence>(8);

        internal SurfaceIntersectionCache(FragmentData source, FragmentData top,
            FragmentData bottom, MathUtils.PlaneEquation plane, double[] distances)
        { this.source = source; this.top = top; this.bottom = bottom; this.plane = plane; this.distances = distances; }

        internal bool TryGet(int firstIndex, int secondIndex, out SurfaceIntersection result)
        {
            var key = firstIndex < secondIndex ? (firstIndex, secondIndex) : (secondIndex, firstIndex);
            if (intersections.TryGetValue(key, out result)) return true;
            MeshVertex first = GetVertex(source, firstIndex), second = GetVertex(source, secondIndex);
            double parameter;
            Vector3 point;
            if (distances == null)
            {
                if (!plane.TryIntersect(first.slicePosition, second.slicePosition, out point, out parameter)) return false;
            }
            else
            {
                double denominator = distances[firstIndex] - distances[secondIndex];
                parameter = denominator == 0d ? double.NaN : distances[firstIndex] / denominator;
                if (!(parameter >= 0d && parameter <= 1d) || first.slicePosition.Equals(second.slicePosition)) return false;
                point = MathUtils.InterpolatePoint(first.slicePosition, second.slicePosition, parameter);
            }
            float t = (float)parameter;
            Vector3 sourcePosition = MathUtils.InterpolatePoint(first.position, second.position, parameter);
            int boundary = top.AddCutFaceVertexReusingBoundary(
                sourcePosition, point,
                (first.normal + t * (second.normal - first.normal)).normalized,
                first.uv + t * (second.uv - first.uv),
                InterpolateTangent(first.tangent, second.tangent, t),
                InterpolateBoneWeight(first.boneWeight, second.boneWeight, t, influences),
                CutVertexSource.FromEdge(first, second), out int topIndex);
            int bottomIndex = bottom.Vertices.Count;
            bottom.Vertices.Add(top.Vertices[topIndex]);
            top.CageBoundary?.SplitEdge(first, second, top.Vertices[topIndex], parameter);
            MeshVertex actual = top.Vertices[topIndex];
            bool preservesRegion = actual.position.Equals(sourcePosition) &&
                actual.slicePosition.Equals(point);
            result = new SurfaceIntersection(boundary, topIndex, bottomIndex, firstIndex, parameter, preservesRegion);
            intersections.Add(key, result);
            return true;
        }
    }

    // Uses the existing source-aware boundary identity, never a position-only
    // weld. Render duplicates across submeshes participate in one incidence set.
    private sealed class OnPlaneEdgeIncidences
    {
        private sealed class IncidentEdge
        {
            internal int First, Second, SubMesh, Triangle, Count;
            internal bool Above, Below, Coplanar, TouchesCutFace;
        }
        private readonly FragmentData top;
        private readonly int planeId;
        private readonly Dictionary<(int, int), IncidentEdge> edges =
            new Dictionary<(int, int), IncidentEdge>();

        internal OnPlaneEdgeIncidences(FragmentData top, int planeId)
        {
            this.top = top;
            this.planeId = planeId;
        }

        internal void Add(MeshVertex first, MeshVertex second, PlaneSide owner,
            int subMesh, int triangle)
        {
            int a = top.GetOrAddCutBoundaryVertex(first, CutVertexSource.FromVertex(first));
            int b = top.GetOrAddCutBoundaryVertex(second, CutVertexSource.FromVertex(second));
            if (a == b) return;
            var key = a < b ? (a, b) : (b, a);
            if (!edges.TryGetValue(key, out IncidentEdge edge))
            {
                edge = new IncidentEdge { First = a, Second = b, SubMesh = subMesh, Triangle = triangle };
                edges.Add(key, edge);
            }
            edge.Count++;
            edge.TouchesCutFace |= subMesh == top.CutFaceSubMeshIndex;
            edge.Above |= owner == PlaneSide.Above;
            edge.Below |= owner == PlaneSide.Below;
            edge.Coplanar |= owner == PlaneSide.OnPlane;
        }

        internal void RegisterBoundaries()
        {
            foreach (IncidentEdge edge in edges.Values)
            {
                // Coplanar surfaces retain the triangle slicer's above-side
                // ownership. They form a separating rim only against below
                // faces, or an actual open rim when no second face exists.
                bool separates = edge.Below && (edge.Above || edge.Coplanar);
                bool openRim = edge.Count == 1;
                if (!separates && !openRim) continue;
                var constraint = EdgeConstraint.FromSource(edge.First, edge.Second,
                    edge.SubMesh, edge.Triangle, planeId);
                constraint.TouchesCutFace = edge.TouchesCutFace;
                top.Constraints.Add(constraint);
            }
        }
    }

    //GameCapstoneDesign
    /// <summary>
    /// Splits a triangle when one of its original vertices lies on the cage
    /// plane and the other two vertices lie on opposite sides. The on-plane
    /// vertex and the interpolated opposite-edge point are the two real cut
    /// endpoints; no synthetic closing point is introduced.
    /// </summary>
    private static void SplitTriangleThroughVertex(
        int onIndex,
        int nextIndex,
        int previousIndex,
        PlaneSide nextSide,
        FragmentData meshData,
        FragmentData topSlice,
        FragmentData bottomSlice,
        int subMeshIndex,
        int sourceTriangle,
        int cagePlaneId,
        SurfaceIntersectionCache intersections,
        TriangleProvenance provenance,
        CutBoundaryDiagnostics diagnostics)
    {
        MeshVertex onVertex = GetVertex(meshData, onIndex);
        CutVertexSource onSource = CutVertexSource.FromVertex(onVertex);
        int topCutOn = topSlice.GetOrAddCutBoundaryVertex(onVertex, onSource);
        if (!intersections.TryGet(nextIndex, previousIndex, out SurfaceIntersection intersection))
        {
            diagnostics.IntersectionCalculationFailureCount++;
            return;
        }

        int topCutIntersection = intersection.Boundary;
        int intersectionTop = intersection.Top;
        int intersectionBottom = intersection.Bottom;
        int onTop = GetOrAddMappedVertex(meshData, topSlice, onIndex);
        int onBottom = GetOrAddMappedVertex(meshData, bottomSlice, onIndex);
        provenance = OrderTriangleRegion(meshData, subMeshIndex, sourceTriangle,
            onIndex, nextIndex, previousIndex, provenance);
        CutRegionPoint cutRegion = CutRegionPoint.Lerp(provenance.Region1, provenance.Region2,
            intersection.ParameterFrom(nextIndex));

        // Preserve the source triangle winding after rotating its order to
        // (on-plane, next, previous).
        bool nextAbove = nextSide == PlaneSide.Above;
        FragmentData nextTarget = nextAbove ? topSlice : bottomSlice;
        FragmentData previousTarget = nextAbove ? bottomSlice : topSlice;
        nextTarget.AddTriangle(nextAbove ? onTop : onBottom,
            GetOrAddMappedVertex(meshData, nextTarget, nextIndex),
            nextAbove ? intersectionTop : intersectionBottom, subMeshIndex,
            provenance.SubdivideCutRegion(provenance.Region0, provenance.Region1, cutRegion,
                nextTarget.CutRegionCommit, intersection.PreservesCutRegion));
        previousTarget.AddTriangle(nextAbove ? onBottom : onTop,
            nextAbove ? intersectionBottom : intersectionTop,
            GetOrAddMappedVertex(meshData, previousTarget, previousIndex), subMeshIndex,
            provenance.SubdivideCutRegion(provenance.Region0, cutRegion, provenance.Region2,
                previousTarget.CutRegionCommit, intersection.PreservesCutRegion));

        topSlice.Constraints.Add(EdgeConstraint.FromSource(
            topCutOn,
            topCutIntersection,
            subMeshIndex,
            sourceTriangle,
            cagePlaneId));
    }

    //GameCapstoneDesign
    private static MeshVertex GetVertex(FragmentData meshData, int index)
    {
        return index < meshData.Vertices.Count
            ? meshData.Vertices[index]
            : meshData.CutVertices[index - meshData.Vertices.Count];
    }

    // Split helpers rotate source indices for their existing geometry branches.
    // Apply that same permutation to the triangle's relative region corners.
    private static TriangleProvenance OrderTriangleRegion(FragmentData source, int subMesh, int triangle,
        int first, int second, int third, TriangleProvenance provenance)
    {
        if (!provenance.HasCutRegion) return provenance;
        List<int> indices = source.Triangles[subMesh];
        int offset = triangle * 3;
        int Corner(int index) => indices[offset] == index ? 0 : indices[offset + 1] == index ? 1 : 2;
        return provenance.ReorderCutRegion(Corner(first), Corner(second), Corner(third));
    }

    /// <summary>
    /// Splits triangle defined by the points (v1,v2,v3)
    /// </summary>
    /// <param name="v1_idx">Index of first vertex in triangle</param>
    /// <param name="v2_idx">Index of second vertex in triangle<</param>
    /// <param name="v3_idx">Index of third vertex in triangle<</param>
    /// <param name="sliceNormal">The normal of the slice plane (points towards the top slice)</param>
    /// <param name="sliceOrigin">The origin of the slice plane</param>
    /// <param name="meshData">Original mesh data</param>
    /// <param name="topSlice">Mesh data for top slice</param>
    /// <param name="bottomSlice">Mesh data for bottom slice</param>
    /// <param name="subMesh">Index of the submesh that the triangle belongs to</param>
    /// <param name="v3BelowCutPlane">Boolean indicating whether v3 is above or below the slice plane.</param>                                             
    private static void SplitTriangle(int v1_idx,
                                      int v2_idx,
                                      int v3_idx,
                                      FragmentData meshData,
                                      FragmentData topSlice,
                                      FragmentData bottomSlice,
                                      int subMeshIndex,
                                      int sourceTriangle,
                                      int cagePlaneId,
                                      bool v3BelowCutPlane,
                                      SurfaceIntersectionCache intersections,
                                      TriangleProvenance provenance,
                                      CutBoundaryDiagnostics diagnostics)
    {
        // - `v1`, `v2`, `v3` are the indexes of the triangle relative to the original mesh data
        // - `v1` and `v2` are on the the side of split plane that belongs to meshA
        // - `v3` is on the side of the split plane that belongs to meshB
        // - `vertices`, `normals`, `uv` are the original mesh data used for interpolation  
        //      
        // v3BelowCutPlane = true
        // ======================
        //                                
        //     v1 *_____________* v2   .
        //         \           /      /|\  cutNormal
        //          \         /        |
        //       ----*-------*---------*--
        //        v13 \     /  v23       cutOrigin
        //             \   /
        //              \ /
        //               *  v3         triangle normal out of screen                                                                                  
        //    
        // v3BelowCutPlane = false
        // =======================
        //
        //               *  v3         .                                             
        //              / \           /|\  cutNormal  
        //         v23 /   \ v13       |                    
        //       -----*-----*----------*--
        //           /       \         cut origin                                
        //          /         \                                                                  
        //      v2 *___________* v1    triangle normal out of screen
        //                 
        
        if (intersections.TryGet(v1_idx, v3_idx, out SurfaceIntersection first) &&
            intersections.TryGet(v2_idx, v3_idx, out SurfaceIntersection second))
        {
            int topCut13 = first.Boundary, topCut23 = second.Boundary;
            int index13_A = first.Top, index23_A = second.Top;
            int index13_B = first.Bottom, index23_B = second.Bottom;
            provenance = OrderTriangleRegion(meshData, subMeshIndex, sourceTriangle,
                v1_idx, v2_idx, v3_idx, provenance);
            CutRegionPoint region13 = CutRegionPoint.Lerp(provenance.Region0, provenance.Region2, first.ParameterFrom(v1_idx));
            CutRegionPoint region23 = CutRegionPoint.Lerp(provenance.Region1, provenance.Region2, second.ParameterFrom(v2_idx));
            bool bothPreserved = first.PreservesCutRegion && second.PreservesCutRegion;

            if (v3BelowCutPlane)
            {
                int mappedTopV1 = GetOrAddMappedVertex(meshData, topSlice, v1_idx);
                int mappedTopV2 = GetOrAddMappedVertex(meshData, topSlice, v2_idx);
                int mappedBottomV3 = GetOrAddMappedVertex(meshData, bottomSlice, v3_idx);

                // Triangle slice above the cutting plane is a quad, so divide into two triangles
                topSlice.AddTriangle(index23_A, index13_A, mappedTopV2, subMeshIndex,
                    provenance.SubdivideCutRegion(region23, region13, provenance.Region1, topSlice.CutRegionCommit, bothPreserved));
                topSlice.AddTriangle(index13_A, mappedTopV1, mappedTopV2, subMeshIndex,
                    provenance.SubdivideCutRegion(region13, provenance.Region0, provenance.Region1, topSlice.CutRegionCommit, first.PreservesCutRegion));

                // One triangle must be added to mesh 2
                bottomSlice.AddTriangle(mappedBottomV3, index13_B, index23_B, subMeshIndex,
                    provenance.SubdivideCutRegion(provenance.Region2, region13, region23, bottomSlice.CutRegionCommit, bothPreserved));

                // When looking at the cut-face, the edges should wind counter-clockwise
                topSlice.Constraints.Add(EdgeConstraint.FromSource(
                    topCut13,
                    topCut23,
                    subMeshIndex,
                    sourceTriangle,
                    cagePlaneId));
            }
            else
            {
                int mappedTopV3 = GetOrAddMappedVertex(meshData, topSlice, v3_idx);
                int mappedBottomV1 = GetOrAddMappedVertex(meshData, bottomSlice, v1_idx);
                int mappedBottomV2 = GetOrAddMappedVertex(meshData, bottomSlice, v2_idx);

                // Triangle slice above the cutting plane is a simple triangle
                topSlice.AddTriangle(index13_A, index23_A, mappedTopV3, subMeshIndex,
                    provenance.SubdivideCutRegion(region13, region23, provenance.Region2, topSlice.CutRegionCommit, bothPreserved));

                // Triangle slice below the cutting plane is a quad, so divide into two triangles
                bottomSlice.AddTriangle(mappedBottomV1, mappedBottomV2, index13_B, subMeshIndex,
                    provenance.SubdivideCutRegion(provenance.Region0, provenance.Region1, region13, bottomSlice.CutRegionCommit, first.PreservesCutRegion));
                bottomSlice.AddTriangle(mappedBottomV2, index23_B, index13_B, subMeshIndex,
                    provenance.SubdivideCutRegion(provenance.Region1, region23, region13, bottomSlice.CutRegionCommit, bothPreserved));

                // When looking at the cut-face, the edges should wind counter-clockwise
                topSlice.Constraints.Add(EdgeConstraint.FromSource(
                    topCut23,
                    topCut13,
                    subMeshIndex,
                    sourceTriangle,
                    cagePlaneId));
            }
        }
        else
        {
            diagnostics.IntersectionCalculationFailureCount++;
        }
    }

    //GameCapstoneDesign
    private static Vector4 InterpolateTangent(Vector4 from, Vector4 to, float t)
    {
        Vector3 direction = Vector3.Lerp(
            new Vector3(from.x, from.y, from.z),
            new Vector3(to.x, to.y, to.z),
            Mathf.Clamp01(t)).normalized;
        float handedness = Mathf.Lerp(from.w, to.w, Mathf.Clamp01(t)) < 0f ? -1f : 1f;
        return new Vector4(direction.x, direction.y, direction.z, handedness);
    }

    //GameCapstoneDesign
    private static BoneWeight InterpolateBoneWeight(BoneWeight from,
                                                     BoneWeight to,
                                                     float t,
                                                     List<BoneInfluence> influences)
    {
        influences.Clear();

        t = Mathf.Clamp01(t);
        // A one-bone unit weight is exactly invariant under the existing
        // combine/sort/normalize path, including unused slot representation.
        if (t >= 0f && t <= 1f &&
            from.weight0 == 1f && to.weight0 == 1f && from.boneIndex0 == to.boneIndex0 &&
            from.weight1 == 0f && from.weight2 == 0f && from.weight3 == 0f &&
            to.weight1 == 0f && to.weight2 == 0f && to.weight3 == 0f)
            return new BoneWeight { boneIndex0 = from.boneIndex0, weight0 = 1f };
        float fromScale = 1f - t;

        AddBoneWeight(influences, from, fromScale);
        AddBoneWeight(influences, to, t);
        influences.Sort(CompareBoneInfluences);

        int influenceCount = Mathf.Min(4, influences.Count);
        float totalWeight = 0f;
        for (int i = 0; i < influenceCount; i++)
        {
            totalWeight += influences[i].Weight;
        }

        if (totalWeight <= Mathf.Epsilon)
        {
            return default;
        }

        BoneWeight result = default;
        for (int i = 0; i < influenceCount; i++)
        {
            SetBoneInfluence(ref result, i, influences[i].BoneIndex, influences[i].Weight / totalWeight);
        }

        return result;
    }

    //GameCapstoneDesign
    private static void AddBoneWeight(List<BoneInfluence> influences, BoneWeight boneWeight, float scale)
    {
        AddBoneInfluence(influences, boneWeight.boneIndex0, boneWeight.weight0 * scale);
        AddBoneInfluence(influences, boneWeight.boneIndex1, boneWeight.weight1 * scale);
        AddBoneInfluence(influences, boneWeight.boneIndex2, boneWeight.weight2 * scale);
        AddBoneInfluence(influences, boneWeight.boneIndex3, boneWeight.weight3 * scale);
    }

    //GameCapstoneDesign
    private static void AddBoneInfluence(List<BoneInfluence> influences, int boneIndex, float weight)
    {
        if (weight <= Mathf.Epsilon)
        {
            return;
        }

        for (int i = 0; i < influences.Count; i++)
        {
            if (influences[i].BoneIndex != boneIndex)
            {
                continue;
            }

            BoneInfluence influence = influences[i];
            influence.Weight += weight;
            influences[i] = influence;
            return;
        }

        influences.Add(new BoneInfluence(boneIndex, weight));
    }

    //GameCapstoneDesign
    private static int CompareBoneInfluences(BoneInfluence left, BoneInfluence right)
    {
        int weightComparison = right.Weight.CompareTo(left.Weight);
        return weightComparison != 0 ? weightComparison : left.BoneIndex.CompareTo(right.BoneIndex);
    }

    //GameCapstoneDesign
    private static void SetBoneInfluence(ref BoneWeight boneWeight, int slot, int boneIndex, float weight)
    {
        switch (slot)
        {
            case 0:
                boneWeight.boneIndex0 = boneIndex;
                boneWeight.weight0 = weight;
                break;
            case 1:
                boneWeight.boneIndex1 = boneIndex;
                boneWeight.weight1 = weight;
                break;
            case 2:
                boneWeight.boneIndex2 = boneIndex;
                boneWeight.weight2 = weight;
                break;
            case 3:
                boneWeight.boneIndex3 = boneIndex;
                boneWeight.weight3 = weight;
                break;
        }
    }
}
