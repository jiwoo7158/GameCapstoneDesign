using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// One closed connected component of a sliced face. Vertex indices refer to the
/// welded CutVertices list owned by the FragmentData being capped.
/// </summary>
internal sealed class CutBoundaryLoop
{
    public List<int> GlobalVertexIndices { get; }
    public List<MeshVertex> Vertices { get; }
    public List<EdgeConstraint> Constraints { get; }
    public int MinimumVertexIndex { get; }
    public bool IsRecoveredOpenPath { get; }
    // These loops are snapshots: preserve a validated traversal for cap consumers.
    internal List<int> OrderedLocalIndices { get; set; }
    internal bool IsSimpleBoundary { get; }

    public CutBoundaryLoop(
        List<int> globalVertexIndices,
        List<MeshVertex> vertices,
        List<EdgeConstraint> constraints,
        bool isRecoveredOpenPath = false,
        List<int> orderedLocalIndices = null, bool isSimpleBoundary = false)
    {
        GlobalVertexIndices = globalVertexIndices;
        Vertices = vertices;
        Constraints = constraints;
        MinimumVertexIndex = int.MaxValue;
        for (int i = 0; i < globalVertexIndices.Count; i++)
        {
            MinimumVertexIndex = System.Math.Min(
                MinimumVertexIndex,
                globalVertexIndices[i]);
        }
        IsRecoveredOpenPath = isRecoveredOpenPath;
        OrderedLocalIndices = orderedLocalIndices;
        IsSimpleBoundary = isSimpleBoundary;
    }
}

//GameCapstoneDesign
/// <summary>
/// Separates the real intersection segments produced by MeshSlicer into closed
/// components. A single unbranched open chain may be closed between its two real
/// endpoints for a finite non-through cage face; no corrective vertex is added.
/// </summary>
internal static class CutBoundaryLoopExtractor
{
    public static List<CutBoundaryLoop> ExtractClosedLoops(
        IReadOnlyList<MeshVertex> vertices,
        IReadOnlyList<EdgeConstraint> constraints,
        out int invalidComponentCount)
    {
        var diagnostics = new CutBoundaryDiagnostics();
        List<CutBoundaryLoop> loops = ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);
        invalidComponentCount = diagnostics.FailureCount;
        return loops;
    }

    public static List<CutBoundaryLoop> ExtractClosedLoops(
        IReadOnlyList<MeshVertex> vertices,
        IReadOnlyList<EdgeConstraint> constraints,
        CutBoundaryDiagnostics diagnostics,
        bool allowOpenChainRecovery = true)
    {
        var loops = new List<CutBoundaryLoop>();
        diagnostics ??= new CutBoundaryDiagnostics();
        if (vertices == null || constraints == null || vertices.Count < 3)
        {
            if (constraints != null && constraints.Count > 0)
            {
                diagnostics.InvalidTopologyCount++;
            }
            return loops;
        }

        //GameCapstoneDesign
        // FillCutFaces normally receives one plane at a time. Keeping the plane
        // grouping explicit prevents inherited data from ever becoming one graph.
        var edgesByPlane = new Dictionary<int, List<EdgeConstraint>>();
        for (int i = 0; i < constraints.Count; i++)
        {
            EdgeConstraint edge = constraints[i];
            if (object.ReferenceEquals(edge, null) ||
                !IsValidVertex(edge.v1, vertices.Count) ||
                !IsValidVertex(edge.v2, vertices.Count))
            {
                diagnostics.InvalidIndexCount++;
                diagnostics.AddDetail($"invalid edge index at constraint {i}");
                continue;
            }

            if (edge.v1 == edge.v2)
            {
                diagnostics.RemovedDegenerateEdgeCount++;
                continue;
            }

            if (!edgesByPlane.TryGetValue(edge.cagePlaneId, out List<EdgeConstraint> planeEdges))
            {
                planeEdges = new List<EdgeConstraint>();
                edgesByPlane.Add(edge.cagePlaneId, planeEdges);
            }
            planeEdges.Add(edge);
        }

        foreach (KeyValuePair<int, List<EdgeConstraint>> plane in edgesByPlane)
        {
            ExtractPlaneLoops(vertices, plane.Value, diagnostics, loops, allowOpenChainRecovery);
        }

        loops.Sort((left, right) =>
            left.MinimumVertexIndex.CompareTo(right.MinimumVertexIndex));
        return loops;
    }

    private static void ExtractPlaneLoops(
        IReadOnlyList<MeshVertex> vertices,
        List<EdgeConstraint> planeEdges,
        CutBoundaryDiagnostics diagnostics,
        List<CutBoundaryLoop> loops,
        bool allowOpenChainRecovery)
    {
        var incident = new Dictionary<int, List<int>>();
        var degree = new Dictionary<int, int>();
        for (int edgeIndex = 0; edgeIndex < planeEdges.Count; edgeIndex++)
        {
            EdgeConstraint edge = planeEdges[edgeIndex];
            AddAdjacentEdge(incident, edge.v1, edgeIndex);
            AddAdjacentEdge(incident, edge.v2, edgeIndex);
            IncrementDegree(degree, edge.v1);
            IncrementDegree(degree, edge.v2);
        }

        bool hasBranchVertex = false;
        foreach (KeyValuePair<int, int> entry in degree)
        {
            if (entry.Value == 1)
            {
                diagnostics.DegreeOneVertexCount++;
            }
            else if (entry.Value == 2)
            {
                diagnostics.DegreeTwoVertexCount++;
            }
            else
            {
                diagnostics.DegreeThreeOrMoreVertexCount++;
                hasBranchVertex = true;
            }

            if (diagnostics.CaptureExtendedMetrics && entry.Value != 2 &&
                incident.TryGetValue(entry.Key, out List<int> incidentEdges))
            {
                diagnostics.AddDetail(DescribeAnomalousVertex(
                    vertices,
                    planeEdges,
                    entry.Key,
                    entry.Value,
                    incidentEdges));
            }
        }

        // Extended graph statistics supplement the normal loop extraction.
        Dictionary<int, bool> allDegreeTwoByEdge = null;
        if (diagnostics.CaptureExtendedMetrics)
        {
            CountUndirectedComponents(
                planeEdges,
                incident,
                degree,
                diagnostics,
                out allDegreeTwoByEdge);
        }

        int originalEdgeCount = planeEdges.Count;
        var consumed = new bool[originalEdgeCount];
        for (int seedEdgeIndex = 0; seedEdgeIndex < originalEdgeCount; seedEdgeIndex++)
        {
            if (consumed[seedEdgeIndex])
            {
                continue;
            }

            //GameCapstoneDesign
            // A cut boundary is geometric, not directed. Accept a connected
            // component only when its existing constraints form one simple
            // undirected cycle. This repairs mixed v1/v2 orientations without
            // inventing an edge for a genuinely open or branched component.
            if (TryExtractUndirectedSimpleLoop(
                    vertices,
                    planeEdges,
                    incident,
                    consumed,
                    seedEdgeIndex,
                    out List<int> undirectedLoopEdges,
                    out HashSet<int> undirectedLoopVertices,
                    out List<int> orderedLoopVertices,
                    out bool isClosedDegreeTwoComponent,
                    out string projectedLoopFailure))
            {
                AddLoop(
                    vertices,
                    planeEdges,
                    undirectedLoopEdges,
                    undirectedLoopVertices,
                    loops,
                    orderedGlobalIndices: orderedLoopVertices);
                diagnostics.ValidLoopCount++;
                continue;
            }

            // A degree-two component is topologically closed. If it could not
            // pass the simple projected-boundary check, do not let the older
            // directed traversal accept the same self-intersecting or
            // degenerate component as a cap boundary.
            if (isClosedDegreeTwoComponent)
            {
                diagnostics.InvalidTopologyCount++;
                diagnostics.AddDetail(
                    $"closed degree-two cut component at edge {seedEdgeIndex} " +
                    $"was rejected: {projectedLoopFailure ?? "unknown projected-loop failure"}");
                continue;
            }

            if (TryExtractDirectedLoop(
                    planeEdges,
                    incident,
                    consumed,
                    seedEdgeIndex,
                    out List<int> loopEdges,
                    out HashSet<int> loopVertices))
            {
                AddLoop(vertices, planeEdges, loopEdges, loopVertices, loops);
                diagnostics.ValidLoopCount++;
                continue;
            }

            diagnostics.DirectedLoopFailureCount++;
            if (allDegreeTwoByEdge != null &&
                allDegreeTwoByEdge.TryGetValue(seedEdgeIndex, out bool allDegreeTwo) &&
                allDegreeTwo)
            {
                diagnostics.DirectionMismatchCandidateCount++;
            }
            // A failed seed says nothing about cycles reached from another
            // edge of a branched component. Leave its edges available until
            // every original seed has had the existing loop-extraction attempts.
        }

        // Recover/report only the remainder after natural and directed loops
        // have been committed. The existing open-chain eligibility is unchanged.
        for (int seedEdgeIndex = 0; seedEdgeIndex < originalEdgeCount; seedEdgeIndex++)
        {
            if (consumed[seedEdgeIndex]) continue;

            if (allowOpenChainRecovery)
                diagnostics.OpenChainRecoveryAttemptCount++;
            List<int> remainingComponent = null;
            if (allowOpenChainRecovery && TryRecoverSingleOpenChain(
                    vertices,
                    planeEdges,
                    incident,
                    consumed,
                    seedEdgeIndex,
                    loops,
                    out remainingComponent))
            {
                diagnostics.RecoveredLoopCount++;
                diagnostics.ValidLoopCount++;
                continue;
            }

            ConsumeConnectedOpenComponent(
                planeEdges,
                incident,
                consumed,
                seedEdgeIndex,
                remainingComponent);
            diagnostics.OpenComponentCount++;
            diagnostics.AddDetail(
                $"incomplete directed cut path at edge {seedEdgeIndex}: " +
                $"{planeEdges[seedEdgeIndex].v1}->{planeEdges[seedEdgeIndex].v2}");
        }

        if (hasBranchVertex)
        {
            diagnostics.BranchedComponentCount++;
        }
    }

    //GameCapstoneDesign
    // Extended diagnostics only: retain the triangle/submesh provenance already
    // carried by EdgeConstraint so an open or branched endpoint can be traced
    // back to the exact surface that created it. This does not alter traversal.
    private static string DescribeAnomalousVertex(
        IReadOnlyList<MeshVertex> vertices,
        IReadOnlyList<EdgeConstraint> edges,
        int vertexIndex,
        int vertexDegree,
        IReadOnlyList<int> incidentEdges)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append("cut vertex ").Append(vertexIndex)
            .Append(" degree=").Append(vertexDegree);
        if (IsValidVertex(vertexIndex, vertices.Count))
        {
            builder.Append(" slicePosition=")
                .Append(vertices[vertexIndex].slicePosition.ToString("G9"));
        }

        builder.Append(" incident=[");
        for (int i = 0; i < incidentEdges.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            int edgeIndex = incidentEdges[i];
            if (edgeIndex < 0 || edgeIndex >= edges.Count)
            {
                builder.Append("invalid#").Append(edgeIndex);
                continue;
            }

            EdgeConstraint edge = edges[edgeIndex];
            int otherVertex = edge.v1 == vertexIndex ? edge.v2 : edge.v1;
            builder.Append('#').Append(edgeIndex)
                .Append(' ').Append(edge.v1).Append("->").Append(edge.v2)
                .Append(" sm=").Append(edge.sourceSubMesh)
                .Append(" tri=").Append(edge.sourceTriangle);
            if (IsValidVertex(otherVertex, vertices.Count))
            {
                builder.Append(" other=")
                    .Append(vertices[otherVertex].slicePosition.ToString("G9"));
            }
        }
        builder.Append(']');
        return builder.ToString();
    }

    //GameCapstoneDesign
    // Extracts only the unambiguous case covered by stage 2: one connected,
    // non-branched component in which every vertex has undirected degree two.
    // The source constraints and their provenance remain unchanged; only the
    // traversal ignores their stored direction.
    private static bool TryExtractUndirectedSimpleLoop(
        IReadOnlyList<MeshVertex> vertices, IReadOnlyList<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> incident, bool[] globallyConsumed, int seedEdgeIndex,
        out List<int> loopEdges, out HashSet<int> loopVertices, out List<int> orderedLoopVertices,
        out bool isClosedDegreeTwoComponent, out string projectedLoopFailure)
    {
        loopEdges = new List<int>();
        loopVertices = new HashSet<int>();
        orderedLoopVertices = null;
        isClosedDegreeTwoComponent = false;
        projectedLoopFailure = null;
        if (seedEdgeIndex < 0 || seedEdgeIndex >= edges.Count || globallyConsumed[seedEdgeIndex]) return false;
        int start = edges[seedEdgeIndex].v1, current = start, previous = -1;
        int minimum = start;
        do
        {
            if (!loopVertices.Add(current)) return false;
            minimum = System.Math.Min(minimum, current);
            int next = Next(current, previous, out int degree);
            if (degree != 2 || next < 0) return false;
            loopEdges.Add(next);
            EdgeConstraint edge = edges[next];
            current = edge.v1 == current ? edge.v2 : edge.v1;
            previous = next;
        } while (current != start);
        if (loopEdges.Count < 3) return false;
        isClosedDegreeTwoComponent = true;

        // Retain the original minimum-vertex / first-incident-edge traversal order.
        int count = loopEdges.Count;
        loopEdges.Clear();
        orderedLoopVertices = new List<int>(count);
        current = minimum; previous = -1;
        for (int i = 0; i < count; i++)
        {
            orderedLoopVertices.Add(current);
            int next = Next(current, previous, out _);
            loopEdges.Add(next);
            EdgeConstraint edge = edges[next];
            current = edge.v1 == current ? edge.v2 : edge.v1;
            previous = next;
        }
        bool valid = IsSimpleProjectedLoop(vertices, orderedLoopVertices, out projectedLoopFailure);
        // A closed invalid component is consumed here too. It cannot enter fallback.
        foreach (int edge in loopEdges) globallyConsumed[edge] = true;
        if (!valid) loopEdges.Clear();
        return valid;

        int Next(int vertex, int preceding, out int degree)
        {
            degree = 0;
            int next = -1;
            if (!incident.TryGetValue(vertex, out var adjacent)) return next;
            foreach (int edge in adjacent)
            {
                if (globallyConsumed[edge]) continue;
                degree++;
                if (edge != preceding && next < 0) next = edge;
            }
            return next;
        }
    }

    // Rejects a degree-two component that folds across itself in the cut plane.
    // This is a local validity check for the recovered boundary, not a new
    // triangulation or a geometry repair step.
    private static bool IsSimpleProjectedLoop(
        IReadOnlyList<MeshVertex> vertices,
        IReadOnlyList<int> orderedVertices,
        out string failureReason)
    {
        failureReason = null;
        Vector3 origin = vertices[orderedVertices[0]].slicePosition;
        double normalX = 0d, normalY = 0d, normalZ = 0d;
        for (int i = 0; i < orderedVertices.Count; i++)
        {
            Vector3 current = vertices[orderedVertices[i]].slicePosition;
            Vector3 next = vertices[orderedVertices[(i + 1) % orderedVertices.Count]].slicePosition;
            double ax = (double)current.x - origin.x, ay = (double)current.y - origin.y,
                az = (double)current.z - origin.z;
            double bx = (double)next.x - origin.x, by = (double)next.y - origin.y,
                bz = (double)next.z - origin.z;
            normalX += ay * bz - az * by;
            normalY += az * bx - ax * bz;
            normalZ += ax * by - ay * bx;
        }
        // Validate the represented geometry, not its minimum feature size.
        // Translate float inputs in double before products and accumulation.
        double normalSquared = normalX * normalX + normalY * normalY + normalZ * normalZ;
        if (!(normalSquared > 0d) || double.IsInfinity(normalSquared))
        {
            failureReason = $"projected area is degenerate or nonfinite (normalSq={normalSquared:R})";
            return false;
        }

        int droppedAxis = 0;
        double absoluteNormalX = System.Math.Abs(normalX);
        double absoluteNormalY = System.Math.Abs(normalY);
        double absoluteNormalZ = System.Math.Abs(normalZ);
        if (absoluteNormalY > absoluteNormalX && absoluteNormalY >= absoluteNormalZ)
        {
            droppedAxis = 1;
        }
        else if (absoluteNormalZ > absoluteNormalX && absoluteNormalZ > absoluteNormalY)
        {
            droppedAxis = 2;
        }

        var points = new List<(double x, double y)>(orderedVertices.Count);
        for (int i = 0; i < orderedVertices.Count; i++)
        {
            Vector3 point = vertices[orderedVertices[i]].slicePosition;
            var projected = droppedAxis == 0
                ? ((double)point.y - origin.y, (double)point.z - origin.z)
                : droppedAxis == 1
                    ? ((double)point.x - origin.x, (double)point.z - origin.z)
                    : ((double)point.x - origin.x, (double)point.y - origin.y);
            points.Add(projected);
        }

        for (int i = 0; i < points.Count; i++)
        {
            int iNext = (i + 1) % points.Count;
            var current = points[i];
            var next = points[iNext];
            if (current.x == next.x && current.y == next.y)
            {
                failureReason = $"consecutive projected vertices {i} and {iNext} coincide";
                return false;
            }
            var previous = points[(i + points.Count - 1) % points.Count];
            var incoming = (x: previous.x - current.x, y: previous.y - current.y);
            var outgoing = (x: next.x - current.x, y: next.y - current.y);
            // Adjacent edges may share their endpoint or continue collinearly,
            // but cannot retrace a positive-length part of one another.
            if (Cross2D(incoming, outgoing) == 0d &&
                incoming.x * outgoing.x + incoming.y * outgoing.y > 0d)
            {
                failureReason = $"adjacent projected edges overlap at vertex {i}";
                return false;
            }
            for (int j = i + 1; j < points.Count; j++)
            {
                int jNext = (j + 1) % points.Count;
                if (i == j || iNext == j || jNext == i)
                {
                    continue;
                }
                if (ProjectedSegmentsIntersect(
                        points[i],
                        points[iNext],
                        points[j],
                        points[jNext],
                        0f,
                        out string intersectionKind))
                {
                    failureReason =
                        $"projected loop vertices={points.Count}, droppedAxis={droppedAxis}; " +
                        $"non-adjacent projected edges {i}-{iNext} and {j}-{jNext} " +
                        $"intersect ({intersectionKind}); " +
                        $"relative a={FormatPoint(points[i])}, b={FormatPoint(points[iNext])}, " +
                        $"c={FormatPoint(points[j])}, d={FormatPoint(points[jNext])}";
                    return false;
                }
            }
        }
        return true;
    }

    private static bool SegmentsIntersect(
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        float tolerance,
        out string intersectionKind) =>
        ProjectedSegmentsIntersect((a.x, a.y), (b.x, b.y), (c.x, c.y), (d.x, d.y),
            tolerance, out intersectionKind);

    private static bool ProjectedSegmentsIntersect(
        (double x, double y) a, (double x, double y) b,
        (double x, double y) c, (double x, double y) d,
        float tolerance, out string intersectionKind)
    {
        intersectionKind = null;
        var ab = (x: b.x - a.x, y: b.y - a.y);
        var cd = (x: d.x - c.x, y: d.y - c.y);
        double abLength = System.Math.Sqrt(ab.x * ab.x + ab.y * ab.y);
        double cdLength = System.Math.Sqrt(cd.x * cd.x + cd.y * cd.y);
        double distanceTolerance = System.Math.Max(0.0, tolerance);

        // Loop validity uses zero distance tolerance. The existing Vector2
        // entry point retains distance-based contact for callers requesting it.
        if (abLength <= distanceTolerance)
        {
            bool intersects = PointOnSegment(c, d, a, tolerance);
            if (intersects)
            {
                intersectionKind = "degenerate ab touches cd";
            }
            return intersects;
        }
        if (cdLength <= distanceTolerance)
        {
            bool intersects = PointOnSegment(a, b, c, tolerance);
            if (intersects)
            {
                intersectionKind = "degenerate cd touches ab";
            }
            return intersects;
        }

        double abC = Cross2D(ab, (c.x - a.x, c.y - a.y));
        double abD = Cross2D(ab, (d.x - a.x, d.y - a.y));
        double cdA = Cross2D(cd, (a.x - c.x, a.y - c.y));
        double cdB = Cross2D(cd, (b.x - c.x, b.y - c.y));
        double abDistanceC = abC / abLength;
        double abDistanceD = abD / abLength;
        double cdDistanceA = cdA / cdLength;
        double cdDistanceB = cdB / cdLength;
        if (((abDistanceC > distanceTolerance && abDistanceD < -distanceTolerance) ||
             (abDistanceC < -distanceTolerance && abDistanceD > distanceTolerance)) &&
            ((cdDistanceA > distanceTolerance && cdDistanceB < -distanceTolerance) ||
             (cdDistanceA < -distanceTolerance && cdDistanceB > distanceTolerance)))
        {
            intersectionKind = DescribeIntersection(
                "proper crossing", abC, abD, cdA, cdB,
                abDistanceC, abDistanceD, cdDistanceA, cdDistanceB,
                abLength, cdLength, tolerance);
            return true;
        }

        if (System.Math.Abs(abDistanceC) <= distanceTolerance &&
            PointOnSegment(a, b, c, tolerance))
        {
            intersectionKind = DescribeIntersection(
                "c touches ab", abC, abD, cdA, cdB,
                abDistanceC, abDistanceD, cdDistanceA, cdDistanceB,
                abLength, cdLength, tolerance);
            return true;
        }
        if (System.Math.Abs(abDistanceD) <= distanceTolerance &&
            PointOnSegment(a, b, d, tolerance))
        {
            intersectionKind = DescribeIntersection(
                "d touches ab", abC, abD, cdA, cdB,
                abDistanceC, abDistanceD, cdDistanceA, cdDistanceB,
                abLength, cdLength, tolerance);
            return true;
        }
        if (System.Math.Abs(cdDistanceA) <= distanceTolerance &&
            PointOnSegment(c, d, a, tolerance))
        {
            intersectionKind = DescribeIntersection(
                "a touches cd", abC, abD, cdA, cdB,
                abDistanceC, abDistanceD, cdDistanceA, cdDistanceB,
                abLength, cdLength, tolerance);
            return true;
        }
        if (System.Math.Abs(cdDistanceB) <= distanceTolerance &&
            PointOnSegment(c, d, b, tolerance))
        {
            intersectionKind = DescribeIntersection(
                "b touches cd", abC, abD, cdA, cdB,
                abDistanceC, abDistanceD, cdDistanceA, cdDistanceB,
                abLength, cdLength, tolerance);
            return true;
        }
        return false;
    }

    private static string DescribeIntersection(
        string kind,
        double abC,
        double abD,
        double cdA,
        double cdB,
        double abDistanceC,
        double abDistanceD,
        double cdDistanceA,
        double cdDistanceB,
        double abLength,
        double cdLength,
        float tolerance)
    {
        return
            $"{kind}; cross=[{abC:R},{abD:R},{cdA:R},{cdB:R}], " +
            $"signedDistance=[{abDistanceC:R},{abDistanceD:R}," +
            $"{cdDistanceA:R},{cdDistanceB:R}], " +
            $"length=[{abLength:R},{cdLength:R}], tolerance={tolerance:R}";
    }

    private static string FormatPoint((double x, double y) point)
    {
        return $"({point.x:R},{point.y:R})";
    }

    private static bool PointOnSegment(
        (double x, double y) a,
        (double x, double y) b,
        (double x, double y) point,
        float tolerance)
    {
        double abX = b.x - a.x;
        double abY = b.y - a.y;
        if (tolerance <= 0f)
            return Cross2D((abX, abY), (point.x - a.x, point.y - a.y)) == 0d &&
                point.x >= System.Math.Min(a.x, b.x) && point.x <= System.Math.Max(a.x, b.x) &&
                point.y >= System.Math.Min(a.y, b.y) && point.y <= System.Math.Max(a.y, b.y);
        double lengthSquared = abX * abX + abY * abY;
        double distanceTolerance = System.Math.Max(0.0, tolerance);
        double toleranceSquared = distanceTolerance * distanceTolerance;
        if (lengthSquared <= toleranceSquared)
        {
            double pointX = (double)point.x - a.x;
            double pointY = (double)point.y - a.y;
            return pointX * pointX + pointY * pointY <= toleranceSquared;
        }

        double apX = (double)point.x - a.x;
        double apY = (double)point.y - a.y;
        double parameter = (apX * abX + apY * abY) / lengthSquared;
        double length = System.Math.Sqrt(lengthSquared);
        double parameterTolerance = distanceTolerance / length;
        if (parameter < -parameterTolerance || parameter > 1.0 + parameterTolerance)
        {
            return false;
        }

        double clampedParameter = System.Math.Max(0.0, System.Math.Min(1.0, parameter));
        double closestX = (double)a.x + abX * clampedParameter;
        double closestY = (double)a.y + abY * clampedParameter;
        double deltaX = (double)point.x - closestX;
        double deltaY = (double)point.y - closestY;
        return deltaX * deltaX + deltaY * deltaY <= toleranceSquared;
    }

    private static double Cross2D((double x, double y) first, (double x, double y) second)
    {
        return first.x * second.y - first.y * second.x;
    }

    //GameCapstoneDesign
    private static void CountUndirectedComponents(
        IReadOnlyList<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> incident,
        IReadOnlyDictionary<int, int> degree,
        CutBoundaryDiagnostics diagnostics,
        out Dictionary<int, bool> allDegreeTwoByEdge)
    {
        allDegreeTwoByEdge = new Dictionary<int, bool>();
        var visited = new bool[edges.Count];
        for (int seed = 0; seed < edges.Count; seed++)
        {
            if (visited[seed])
            {
                continue;
            }

            diagnostics.ConnectedComponentCount++;
            var componentEdges = new List<int>();
            var componentVertices = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(seed);
            visited[seed] = true;
            while (queue.Count > 0)
            {
                int edgeIndex = queue.Dequeue();
                componentEdges.Add(edgeIndex);
                EdgeConstraint edge = edges[edgeIndex];
                EnqueueVertex(edge.v1);
                EnqueueVertex(edge.v2);
            }

            bool allDegreeTwo = componentVertices.Count >= 3;
            foreach (int vertex in componentVertices)
            {
                if (degree[vertex] != 2)
                {
                    allDegreeTwo = false;
                    break;
                }
            }

            if (allDegreeTwo)
            {
                diagnostics.DegreeTwoComponentCount++;
            }
            for (int i = 0; i < componentEdges.Count; i++)
            {
                allDegreeTwoByEdge[componentEdges[i]] = allDegreeTwo;
            }

            void EnqueueVertex(int vertex)
            {
                if (!componentVertices.Add(vertex)) return;
                foreach (int candidate in incident[vertex])
                    if (!visited[candidate])
                    { visited[candidate] = true; queue.Enqueue(candidate); }
            }
        }
    }

    internal static bool TryExtractDirectedLoop(
        IReadOnlyList<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> outgoing,
        bool[] globallyConsumed,
        int seedEdgeIndex,
        out List<int> loopEdges,
        out HashSet<int> loopVertices)
    {
        loopEdges = new List<int>();
        loopVertices = new HashSet<int>();
        var pathEdges = new HashSet<int>();
        int startVertex = edges[seedEdgeIndex].v1;
        loopVertices.Add(startVertex);
        if (!TryBuildDirectedLoop(
                edges,
                outgoing,
                globallyConsumed,
                seedEdgeIndex,
                startVertex,
                pathEdges,
                loopVertices,
                loopEdges))
        {
            loopVertices.Clear();
            return false;
        }

        if (loopVertices.Count < 3)
        {
            return false;
        }

        for (int i = 0; i < loopEdges.Count; i++)
        {
            globallyConsumed[loopEdges[i]] = true;
        }
        return true;
    }

    private static bool TryBuildDirectedLoop(
        IReadOnlyList<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> outgoing,
        bool[] globallyConsumed,
        int edgeIndex,
        int startVertex,
        HashSet<int> pathEdges,
        HashSet<int> pathVertices,
        List<int> loopEdges)
    {
        if (globallyConsumed[edgeIndex] || !pathEdges.Add(edgeIndex))
        {
            return false;
        }

        EdgeConstraint edge = edges[edgeIndex];
        // Returning to an intermediate vertex splices a second cycle into the
        // path. Backtrack here so its edges remain available as a separate loop.
        if (edge.v2 != startVertex && !pathVertices.Add(edge.v2))
        {
            pathEdges.Remove(edgeIndex);
            return false;
        }
        loopEdges.Add(edgeIndex);
        if (edge.v2 == startVertex)
        {
            if (loopEdges.Count >= 3) return true;
            // A two-edge return is a failed candidate. Unwind it through the
            // same cleanup below instead of leaking it into the next branch.
        }

        else if (outgoing.TryGetValue(edge.v2, out List<int> candidates))
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                int candidate = candidates[i];
                if (edges[candidate].v1 != edge.v2) continue;
                if (TryBuildDirectedLoop(
                        edges,
                        outgoing,
                        globallyConsumed,
                        candidate,
                        startVertex,
                        pathEdges,
                        pathVertices,
                        loopEdges))
                {
                    return true;
                }
            }
        }

        loopEdges.RemoveAt(loopEdges.Count - 1);
        pathEdges.Remove(edgeIndex);
        if (edge.v2 != startVertex) pathVertices.Remove(edge.v2);
        return false;
    }

    //GameCapstoneDesign
    // A non-through convex cage face can intersect the closed source mesh as one
    // open directed chain whose two endpoints lie on the finite cage outline.
    // Close only that unambiguous case; branched or multi-ended data remains a
    // diagnostic so unrelated surfaces are never bridged.
    private static bool TryRecoverSingleOpenChain(
        IReadOnlyList<MeshVertex> vertices,
        List<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> incident,
        bool[] consumed,
        int seedEdgeIndex,
        List<CutBoundaryLoop> loops,
        out List<int> componentEdges)
    {
        componentEdges = new List<int>();
        var componentVertices = new HashSet<int>();
        var degree = new Dictionary<int, int>();
        var frontier = new Queue<int>();
        frontier.Enqueue(seedEdgeIndex);
        var visitedEdges = new HashSet<int> { seedEdgeIndex };
        while (frontier.Count > 0)
        {
            int edgeIndex = frontier.Dequeue();
            if (consumed[edgeIndex]) continue;
            componentEdges.Add(edgeIndex);
            EdgeConstraint edge = edges[edgeIndex];
            IncrementDegree(degree, edge.v1);
            IncrementDegree(degree, edge.v2);
            // Older vertices already queued all their incident edges. Merge
            // only newly reached lists in original index order, preserving the
            // former full-scan BFS order without duplicate queue entries.
            List<int> first = componentVertices.Add(edge.v1) ? incident[edge.v1] : null;
            List<int> second = componentVertices.Add(edge.v2) ? incident[edge.v2] : null;
            int a = 0, b = 0;
            while (a < (first?.Count ?? 0) || b < (second?.Count ?? 0))
            {
                int candidate = b >= (second?.Count ?? 0) ||
                    a < (first?.Count ?? 0) && first[a] < second[b] ? first[a++] : second[b++];
                if (!consumed[candidate] && visitedEdges.Add(candidate)) frontier.Enqueue(candidate);
            }
        }

        var endpoints = new List<int>(2);
        foreach (KeyValuePair<int, int> entry in degree)
        {
            if (entry.Value == 1)
            {
                endpoints.Add(entry.Key);
            }
            else if (entry.Value != 2)
            {
                return false;
            }
        }
        if (endpoints.Count != 2 || componentEdges.Count < 2)
        {
            return false;
        }

        for (int i = 0; i < componentEdges.Count; i++)
        {
            consumed[componentEdges[i]] = true;
        }

        var globalIndices = new List<int>(componentVertices);
        globalIndices.Sort();
        var globalToLocal = new Dictionary<int, int>(globalIndices.Count);
        var localVertices = new List<MeshVertex>(globalIndices.Count);
        for (int i = 0; i < globalIndices.Count; i++)
        {
            globalToLocal.Add(globalIndices[i], i);
            localVertices.Add(vertices[globalIndices[i]]);
        }

        EdgeConstraint seed = edges[componentEdges[0]];
        var localConstraints = new List<EdgeConstraint>(componentEdges.Count + 1);
        for (int i = 0; i < componentEdges.Count; i++)
        {
            EdgeConstraint edge = edges[componentEdges[i]];
            localConstraints.Add(EdgeConstraint.FromSource(
                globalToLocal[edge.v1],
                globalToLocal[edge.v2],
                edge.sourceSubMesh,
                edge.sourceTriangle,
                edge.cagePlaneId));
        }
        localConstraints.Add(EdgeConstraint.FromSource(
            globalToLocal[endpoints[1]],
            globalToLocal[endpoints[0]],
            seed.sourceSubMesh,
            seed.sourceTriangle,
            seed.cagePlaneId));
        loops.Add(new CutBoundaryLoop(
            globalIndices,
            localVertices,
            localConstraints,
            true));
        return true;
    }

    private static void ConsumeConnectedOpenComponent(
        IReadOnlyList<EdgeConstraint> edges,
        IReadOnlyDictionary<int, List<int>> incident,
        bool[] consumed,
        int seedEdgeIndex,
        IReadOnlyList<int> componentEdges = null)
    {
        if (componentEdges != null)
        {
            foreach (int edgeIndex in componentEdges) consumed[edgeIndex] = true;
            return;
        }
        var frontier = new Queue<int>();
        var visitedVertices = new HashSet<int>();
        EdgeConstraint seed = edges[seedEdgeIndex];
        frontier.Enqueue(seed.v1);
        frontier.Enqueue(seed.v2);

        while (frontier.Count > 0)
        {
            int vertexIndex = frontier.Dequeue();
            if (!visitedVertices.Add(vertexIndex))
            {
                continue;
            }

            foreach (int edgeIndex in incident[vertexIndex])
            {
                if (consumed[edgeIndex])
                {
                    continue;
                }

                EdgeConstraint edge = edges[edgeIndex];
                consumed[edgeIndex] = true;
                frontier.Enqueue(edge.v1);
                frontier.Enqueue(edge.v2);
            }
        }
    }

    private static void IncrementDegree(Dictionary<int, int> degree, int vertexIndex)
    {
        degree.TryGetValue(vertexIndex, out int count);
        degree[vertexIndex] = count + 1;
    }

    private static void AddLoop(
        IReadOnlyList<MeshVertex> vertices,
        IReadOnlyList<EdgeConstraint> planeEdges,
        IReadOnlyList<int> componentEdges,
        HashSet<int> componentVertices,
        List<CutBoundaryLoop> loops,
        bool isRecoveredOpenPath = false,
        IReadOnlyList<int> orderedGlobalIndices = null)
    {
        var globalIndices = new List<int>(componentVertices);
        globalIndices.Sort();
        var globalToLocal = new Dictionary<int, int>(globalIndices.Count);
        var localVertices = new List<MeshVertex>(globalIndices.Count);
        for (int i = 0; i < globalIndices.Count; i++)
        {
            globalToLocal.Add(globalIndices[i], i);
            localVertices.Add(vertices[globalIndices[i]]);
        }

        var localConstraints = new List<EdgeConstraint>(componentEdges.Count);
        for (int i = 0; i < componentEdges.Count; i++)
        {
            EdgeConstraint edge = planeEdges[componentEdges[i]];
            localConstraints.Add(EdgeConstraint.FromSource(
                globalToLocal[edge.v1],
                globalToLocal[edge.v2],
                edge.sourceSubMesh,
                edge.sourceTriangle,
                edge.cagePlaneId));
        }

        List<int> orderedLocalIndices = null;
        if (orderedGlobalIndices != null)
        {
            orderedLocalIndices = new List<int>(orderedGlobalIndices.Count);
            foreach (int globalIndex in orderedGlobalIndices)
                orderedLocalIndices.Add(globalToLocal[globalIndex]);
        }
        loops.Add(new CutBoundaryLoop(
            globalIndices,
            localVertices,
            localConstraints,
            isRecoveredOpenPath,
            orderedLocalIndices, orderedGlobalIndices != null));
    }

    //GameCapstoneDesign
    internal static bool TryOrderClosedLoop(
        CutBoundaryLoop loop,
        out List<int> orderedLocalIndices)
    {
        if (loop.OrderedLocalIndices != null)
        {
            orderedLocalIndices = loop.OrderedLocalIndices;
            return true;
        }
        orderedLocalIndices = new List<int>(loop.Vertices.Count);
        var adjacency = new Dictionary<int, List<int>>(loop.Vertices.Count);
        for (int i = 0; i < loop.Constraints.Count; i++)
        {
            EdgeConstraint edge = loop.Constraints[i];
            if (!IsValidVertex(edge.v1, loop.Vertices.Count) ||
                !IsValidVertex(edge.v2, loop.Vertices.Count) ||
                edge.v1 == edge.v2)
            {
                return false;
            }
            AddNeighbour(adjacency, edge.v1, edge.v2);
            AddNeighbour(adjacency, edge.v2, edge.v1);
        }

        int start = -1;
        int minimumGlobalIndex = int.MaxValue;
        for (int i = 0; i < loop.Vertices.Count; i++)
        {
            if (!adjacency.TryGetValue(i, out List<int> neighbours) ||
                neighbours.Count != 2)
            {
                return false;
            }
            if (loop.GlobalVertexIndices[i] < minimumGlobalIndex)
            {
                minimumGlobalIndex = loop.GlobalVertexIndices[i];
                start = i;
            }
        }

        int previous = -1;
        int current = start;
        var visited = new HashSet<int>();
        while (current >= 0 && visited.Add(current))
        {
            orderedLocalIndices.Add(current);
            List<int> neighbours = adjacency[current];
            int next = neighbours[0] == previous ? neighbours[1] : neighbours[0];
            previous = current;
            current = next;
        }

        bool closed = current == start && orderedLocalIndices.Count == loop.Vertices.Count;
        if (closed) loop.OrderedLocalIndices = orderedLocalIndices;
        return closed;
    }

    //GameCapstoneDesign
    private static void AddNeighbour(
        Dictionary<int, List<int>> adjacency,
        int vertex,
        int neighbour)
    {
        if (!adjacency.TryGetValue(vertex, out List<int> neighbours))
        {
            neighbours = new List<int>(2);
            adjacency.Add(vertex, neighbours);
        }
        if (!neighbours.Contains(neighbour))
        {
            neighbours.Add(neighbour);
        }
    }

    private static void AddAdjacentEdge(
        Dictionary<int, List<int>> adjacency,
        int vertexIndex,
        int edgeIndex)
    {
        if (!adjacency.TryGetValue(vertexIndex, out List<int> edges))
        {
            edges = new List<int>(2);
            adjacency.Add(vertexIndex, edges);
        }
        edges.Add(edgeIndex);
    }

    private static bool IsValidVertex(int index, int vertexCount)
    {
        return index >= 0 && index < vertexCount;
    }
}
