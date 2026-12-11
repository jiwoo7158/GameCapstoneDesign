using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

//GameCapstoneDesign
public sealed class CutBoundaryLoopTests
{
    [TestCase(1f, 0f, false)]
    [TestCase(.0001f, 0f, false)]
    [TestCase(.0001f, 1f, true)]
    [TestCase(.125f, 10000f, true)]
    public void EarNumerics_ConcaveBoundaryPreservesAreaAndEveryRimEdge(float scale, float offset, bool reverse)
    {
        var vertices = new List<MeshVertex>();
        var order = new List<int>();
        foreach (Vector2 point in new[] { Vector2.zero, new Vector2(.5f,0), new Vector2(2,0),
                     new Vector2(2,1), new Vector2(1,1), new Vector2(1,2), new Vector2(0,2) })
        {
            vertices.Add(new MeshVertex(new Vector3(offset + point.x * scale, offset + point.y * scale, 0)));
            order.Add(order.Count);
        }
        if (reverse) order.Reverse();
        var loop = new CutBoundaryLoop(new List<int> { 0, 1, 2, 3, 4, 5, 6 }, vertices,
            new List<EdgeConstraint>(), false, order);
        var triangles = new List<int>();
        MeshSlicer.TriangulateOrderedBoundary(order, loop, vertices, Vector3.forward, triangles);
        Assert.That(triangles.Count, Is.EqualTo(15));
        var edges = new Dictionary<(int, int), int>();
        double area = 0, expectedArea = 0;
        Vector3 origin = vertices[0].position;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            Vector3 a = vertices[triangles[i]].position, b = vertices[triangles[i + 1]].position,
                c = vertices[triangles[i + 2]].position;
            double cross = ((double)b.x - a.x) * ((double)c.y - a.y) -
                ((double)b.y - a.y) * ((double)c.x - a.x);
            Assert.That(cross, Is.GreaterThan(0d));
            area += cross * .5d;
            for (int j = 0; j < 3; j++)
            {
                int first = triangles[i + j], second = triangles[i + (j + 1) % 3];
                var edge = first < second ? (first, second) : (second, first);
                edges.TryGetValue(edge, out int count); edges[edge] = count + 1;
            }
        }
        for (int i = 0; i < vertices.Count; i++)
        {
            int next = (i + 1) % vertices.Count;
            Assert.That(edges.TryGetValue(i < next ? (i, next) : (next, i), out int count), Is.True);
            Assert.That(count, Is.EqualTo(1), "Every rim segment, including collinear vertices, must survive.");
            Vector3 a = vertices[i].position, b = vertices[next].position;
            expectedArea += (((double)a.x - origin.x) * ((double)b.y - origin.y) -
                ((double)a.y - origin.y) * ((double)b.x - origin.x)) * .5d;
        }
        Assert.That(area, Is.EqualTo(expectedArea).Within(expectedArea * 1e-10d));
        foreach (int count in edges.Values) Assert.That(count, Is.InRange(1, 2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DirectedFallback_RevisitedBranchDoesNotJoinSeparateCycles(bool innerCycleFirst)
    {
        var vertices = new List<MeshVertex> { new MeshVertex(Vector3.left), new MeshVertex(Vector3.zero),
            new MeshVertex(Vector3.one - Vector3.forward), new MeshVertex(Vector3.up), new MeshVertex(Vector3.down) };
        var edges = new List<EdgeConstraint> { new EdgeConstraint(0, 1), new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 3), new EdgeConstraint(3, 1), new EdgeConstraint(1, 4), new EdgeConstraint(4, 0) };
        if (innerCycleFirst) { EdgeConstraint first = edges[0]; edges.RemoveAt(0); edges.Add(first); }
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, false);
        Assert.That(loops.Count, Is.EqualTo(2));
        Assert.That(diagnostics.ValidLoopCount, Is.EqualTo(2));
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
        foreach (CutBoundaryLoop loop in loops)
        {
            Assert.That(loop.Constraints.Count, Is.EqualTo(3));
            Assert.That(CutBoundaryLoopExtractor.TryOrderClosedLoop(loop, out var order), Is.True);
            Assert.That(order.Count, Is.EqualTo(3));
        }
        Assert.That(loops.Exists(loop => new HashSet<int>(loop.GlobalVertexIndices).SetEquals(new[] { 0, 1, 4 })), Is.True);
        Assert.That(loops.Exists(loop => new HashSet<int>(loop.GlobalVertexIndices).SetEquals(new[] { 1, 2, 3 })), Is.True);
    }

    [Test]
    public void DirectedFallback_SeparateCyclesReachDeferredStorageAndTriangulation()
    {
        var source = new FragmentData(11, 18) { BoundaryFeatures = CutBoundaryFeatures.None };
        foreach (Vector3 point in new[] { Vector3.left, Vector3.zero, new Vector3(1, 1, 0), Vector3.up, Vector3.down })
            source.Vertices.Add(new MeshVertex(point));
        var edges = new[] { (0, 1), (1, 2), (2, 3), (3, 1), (1, 4), (4, 0) };
        foreach (var edge in edges)
        {
            int third = source.Vertices.Count;
            Vector3 midpoint = (source.Vertices[edge.Item1].position + source.Vertices[edge.Item2].position) * .5f;
            source.Vertices.Add(new MeshVertex(midpoint + Vector3.forward));
            source.AddTriangle(edge.Item1, edge.Item2, third, 0, TriangleProvenance.Original(third));
        }
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.forward, Vector3.zero,
            Vector2.one, Vector2.zero, 1, 0, out var top, out var bottom, true, 0);
        Assert.That(result.Diagnostics.ValidLoopCount, Is.EqualTo(2));
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(2));
        Assert.That(bottom.DeferredCutFaces.Count, Is.EqualTo(2));
        var caps = MeshSlicer.TriangulateDeferredCutFaces(top, Vector2.one, Vector2.zero);
        Assert.That(caps.GeneratedCapTriangleCount, Is.EqualTo(2));
        Assert.That(caps.TriangulationFailureCount, Is.Zero);
    }

    [TestCase(0.0001f, 0f, 0)]
    [TestCase(0.0001f, 0f, 1)]
    [TestCase(0.0001f, 0f, 2)]
    [TestCase(0.0001f, 1f, 2)]
    [TestCase(1f, 0f, 2)]
    public void SmallLoop_ResolvedSquareIsNotRejectedByAbsoluteArea(float size, float offset, int axis)
    {
        var vertices = new List<MeshVertex>();
        foreach (Vector2 point in new[] { Vector2.zero, Vector2.right * size,
                     Vector2.one * size, Vector2.up * size })
        {
            Vector3 position = axis == 0 ? new Vector3(0, point.x, point.y) :
                axis == 1 ? new Vector3(point.x, 0, point.y) : new Vector3(point.x, point.y, 0);
            vertices.Add(new MeshVertex(position + Vector3.one * offset));
        }
        var edges = new List<EdgeConstraint> { new EdgeConstraint(0, 1), new EdgeConstraint(2, 1),
            new EdgeConstraint(2, 3), new EdgeConstraint(3, 0) };
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, false);
        Assert.That(loops.Count, Is.EqualTo(1), string.Join("; ", diagnostics.Details));
        Assert.That(diagnostics.InvalidTopologyCount, Is.Zero);
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);

        var mesh = new FragmentData(0, 0);
        Vector3 normal = axis == 0 ? Vector3.right : axis == 1 ? Vector3.down : Vector3.forward;
        Assert.That(CutBoundaryLoopExtractor.TryOrderClosedLoop(loops[0], out var order), Is.True);
        var polygon = new List<MeshVertex>();
        foreach (int index in order) polygon.Add(loops[0].Vertices[index]);
        mesh.DeferredCutFaces.Add(new DeferredCutFace(polygon, normal,
            TriangleProvenance.Cut(1, 0, 0, 0, FragmentSliceSide.Bottom), false));
        var caps = MeshSlicer.TriangulateDeferredCutFaces(mesh, Vector2.one, Vector2.zero);
        Assert.That(caps.GeneratedCapTriangleCount, Is.EqualTo(2));
        Assert.That(caps.TriangulationFailureCount, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SmallLoop_CollinearAndCrossingBoundariesRemainRejected(bool crossing)
    {
        const float size = 0.0001f;
        var vertices = new List<MeshVertex>();
        var points = crossing
            ? new[] { Vector2.zero, new Vector2(3, 2), new Vector2(0, 2), new Vector2(2, 0) }
            : new[] { Vector2.zero, Vector2.one, Vector2.one * 2, Vector2.one * 3 };
        foreach (Vector2 point in points) vertices.Add(new MeshVertex(new Vector3(point.x * size, point.y * size, 0)));
        var edges = new List<EdgeConstraint> { new EdgeConstraint(0, 1), new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 3), new EdgeConstraint(3, 0) };
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, true);
        Assert.That(loops, Is.Empty);
        Assert.That(diagnostics.InvalidTopologyCount, Is.EqualTo(1));
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
        if (crossing) StringAssert.Contains("non-adjacent projected edges", string.Join("; ", diagnostics.Details));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void FailedTraversal_DanglingSeedDoesNotConsumeAttachedCycle(bool cycleFirst, bool recover)
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.up), new MeshVertex(Vector3.left)
        };
        var edges = new List<EdgeConstraint>
        {
            new EdgeConstraint(3, 0), new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2), new EdgeConstraint(2, 0)
        };
        if (cycleFirst) { EdgeConstraint tail = edges[0]; edges.RemoveAt(0); edges.Add(tail); }
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, recover);
        Assert.That(loops.Count, Is.EqualTo(1));
        Assert.That(loops[0].GlobalVertexIndices, Is.EquivalentTo(new[] { 0, 1, 2 }));
        Assert.That(loops[0].Constraints.Count, Is.EqualTo(3));
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
        Assert.That(diagnostics.OpenComponentCount, Is.EqualTo(1));
    }

    [Test]
    public void FailedTraversal_PreservesBothCyclesAtSharedBranch()
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.right + Vector3.up), new MeshVertex(Vector3.left),
            new MeshVertex(Vector3.left + Vector3.down), new MeshVertex(Vector3.up * 2)
        };
        var edges = new List<EdgeConstraint>
        {
            new EdgeConstraint(5, 0), new EdgeConstraint(0, 1), new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 0), new EdgeConstraint(0, 3), new EdgeConstraint(3, 4), new EdgeConstraint(4, 0)
        };
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, false);
        Assert.That(loops.Count, Is.EqualTo(2));
        Assert.That(loops[0].Constraints.Count, Is.EqualTo(3));
        Assert.That(loops[1].Constraints.Count, Is.EqualTo(3));
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
        Assert.That(diagnostics.OpenComponentCount, Is.EqualTo(1));
    }

    [Test]
    public void FailedTraversal_ShortDirectedClosureDoesNotPolluteNextCandidate()
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right), new MeshVertex(Vector3.up)
        };
        var edges = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1), new EdgeConstraint(1, 0),
            new EdgeConstraint(1, 2), new EdgeConstraint(2, 0)
        };
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices, edges, new CutBoundaryDiagnostics(true), false);
        Assert.That(loops.Count, Is.EqualTo(1));
        Assert.That(loops[0].Constraints.Count, Is.EqualTo(3));
        Assert.That(CutBoundaryLoopExtractor.TryOrderClosedLoop(loops[0], out var ordered), Is.True);
        Assert.That(ordered.Count, Is.EqualTo(3));
    }

    [TestCase(false, 0)]
    [TestCase(true, 1)]
    public void ExtractClosedLoops_OpenRecoverySwitchPreservesNaturalLoops(bool recover, int recoveredCount)
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(0, 0, 0)), new MeshVertex(new Vector3(1, 0, 0)),
            new MeshVertex(new Vector3(1, 1, 0)), new MeshVertex(new Vector3(0, 1, 0)),
            new MeshVertex(new Vector3(3, 0, 0)), new MeshVertex(new Vector3(4, 0, 0)),
            new MeshVertex(new Vector3(4, 1, 0)), new MeshVertex(new Vector3(3, 1, 0))
        };
        var edges = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1), new EdgeConstraint(1, 2), new EdgeConstraint(2, 3),
            new EdgeConstraint(4, 5), new EdgeConstraint(5, 6),
            new EdgeConstraint(6, 7), new EdgeConstraint(7, 4)
        };
        var diagnostics = new CutBoundaryDiagnostics(true);
        var loops = CutBoundaryLoopExtractor.ExtractClosedLoops(vertices, edges, diagnostics, recover);
        Assert.That(loops.Count, Is.EqualTo(1 + recoveredCount));
        Assert.That(diagnostics.RecoveredLoopCount, Is.EqualTo(recoveredCount));
        Assert.That(diagnostics.OpenChainRecoveryAttemptCount, recover ? Is.GreaterThan(0) : Is.Zero);
    }

    [Test]
    public void TriangulateOrderedBoundary_DoesNotBuildSingleCornerFan()
    {
        const int vertexCount = 12;
        var vertices = new List<MeshVertex>(vertexCount);
        var globalIndices = new List<int>(vertexCount);
        var constraints = new List<EdgeConstraint>(vertexCount);
        var ordered = new List<int>(vertexCount);
        for (int i = 0; i < vertexCount; i++)
        {
            float angle = i * Mathf.PI * 2f / vertexCount;
            vertices.Add(new MeshVertex(
                new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f),
                Vector3.forward,
                Vector2.zero));
            globalIndices.Add(i);
            constraints.Add(new EdgeConstraint(i, (i + 1) % vertexCount));
            ordered.Add(i);
        }

        var loop = new CutBoundaryLoop(
            globalIndices,
            vertices,
            constraints,
            false);
        var triangles = new List<int>();

        MeshSlicer.TriangulateOrderedBoundary(
            ordered,
            loop,
            vertices,
            Vector3.forward,
            triangles);

        Assert.That(triangles.Count / 3, Is.EqualTo(vertexCount - 2));
        int[] triangleIncidence = new int[vertexCount];
        for (int i = 0; i < triangles.Count; i++)
        {
            triangleIncidence[triangles[i]]++;
        }
        Assert.That(Mathf.Max(triangleIncidence), Is.LessThanOrEqualTo(6),
            "A convex cap should not concentrate almost every diagonal at one boundary vertex.");
    }

    [Test]
    public void ExtractClosedLoops_MixedConstraintDirectionsFormSameClosedLoop()
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(0f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 1f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(0f, 1f, 0f), Vector3.forward, Vector2.zero)
        };
        var constraints = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(2, 1),
            new EdgeConstraint(2, 3),
            new EdgeConstraint(3, 0)
        };
        var diagnostics = new CutBoundaryDiagnostics(true);

        List<CutBoundaryLoop> loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);

        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(
            new HashSet<int>(loops[0].GlobalVertexIndices),
            Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
        Assert.That(CutBoundaryLoopExtractor.TryOrderClosedLoop(
            loops[0],
            out List<int> ordered), Is.True);
        Assert.That(ordered, Has.Count.EqualTo(4));
        Assert.That(diagnostics.ValidLoopCount, Is.EqualTo(1));
        Assert.That(diagnostics.OpenComponentCount, Is.Zero);
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
    }

    [Test]
    public void ExtractClosedLoops_SelfIntersectingDegreeTwoComponentIsRejected()
    {
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(0f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 1f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(0f, 1f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 0f, 0f), Vector3.forward, Vector2.zero)
        };
        var constraints = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 3),
            new EdgeConstraint(3, 0)
        };
        var diagnostics = new CutBoundaryDiagnostics(true);

        List<CutBoundaryLoop> loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);

        Assert.That(loops, Is.Empty);
        Assert.That(diagnostics.ValidLoopCount, Is.Zero);
        Assert.That(diagnostics.InvalidTopologyCount, Is.EqualTo(1));
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
    }

    [Test]
    public void SegmentsIntersect_NearDiagonalOutsideToleranceIsNotTouching()
    {
        bool intersects = InvokeSegmentsIntersect(
            new Vector2(0f, 0f),
            new Vector2(0.001f, 0.001f),
            new Vector2(0.000455f, 0.000545f),
            new Vector2(0.000355f, 0.000645f),
            0.0000001f,
            out string kind);

        Assert.That(intersects, Is.False, kind);
    }

    [Test]
    public void SegmentsIntersect_GuardProperCrossingRemainsDetected()
    {
        bool intersects = InvokeSegmentsIntersect(
            new Vector2(-0.7383734f, 0.682874143f),
            new Vector2(-0.7401814f, 0.687042236f),
            new Vector2(-0.7393805f, 0.6840267f),
            new Vector2(-0.7379367f, 0.686148643f),
            0.000000742896532f,
            out string kind);

        Assert.That(intersects, Is.True);
        StringAssert.StartsWith("proper crossing", kind);
    }

    [Test]
    public void SegmentsIntersect_EndpointTouchAndCollinearOverlapRemainDetected()
    {
        Assert.That(InvokeSegmentsIntersect(
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            0.000001f,
            out _), Is.True);
        Assert.That(InvokeSegmentsIntersect(
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(0.5f, 0f),
            new Vector2(1.5f, 0f),
            0.000001f,
            out _), Is.True);
    }

    [Test]
    public void SegmentsIntersect_SeparatedParallelSegmentsDoNotIntersect()
    {
        Assert.That(InvokeSegmentsIntersect(
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(0f, 0.0001f),
            new Vector2(1f, 0.0001f),
            0.000001f,
            out _), Is.False);
    }

    [TestCase(1f, 0.00000141421356f)]
    [TestCase(0.001f, 0.0000001f)]
    [TestCase(0.0001f, 0.0000001f)]
    public void SegmentsIntersect_ProperCrossingIsStableAcrossScale(
        float scale,
        float tolerance)
    {
        bool intersects = InvokeSegmentsIntersect(
            new Vector2(0f, 0f),
            new Vector2(scale, scale),
            new Vector2(0f, scale),
            new Vector2(scale, 0f),
            tolerance,
            out string kind);

        Assert.That(intersects, Is.True);
        StringAssert.StartsWith("proper crossing", kind);
    }

    [Test]
    public void SegmentsIntersect_DegenerateSegmentIsHandledAsPoint()
    {
        Assert.That(InvokeSegmentsIntersect(
            Vector2.zero,
            new Vector2(0.000000001f, 0f),
            new Vector2(-1f, 0f),
            new Vector2(1f, 0f),
            0.0000001f,
            out _), Is.True);
        Assert.That(InvokeSegmentsIntersect(
            Vector2.zero,
            new Vector2(0.000000001f, 0f),
            new Vector2(-1f, 0.001f),
            new Vector2(1f, 0.001f),
            0.0000001f,
            out _), Is.False);
    }

    [Test]
    public void ExtractClosedLoops_SimpleOpenChainDoesNotInventClosingEdge()
    {
        //GameCapstoneDesign
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero, Vector3.up, Vector2.zero),
            new MeshVertex(Vector3.right, Vector3.up, Vector2.zero),
            new MeshVertex(Vector3.right + Vector3.forward, Vector3.up, Vector2.zero)
        };
        var constraints = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2)
        };
        var diagnostics = new CutBoundaryDiagnostics();

        List<CutBoundaryLoop> loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);

        Assert.That(loops, Is.Empty);
        Assert.That(diagnostics.ValidLoopCount, Is.Zero);
        Assert.That(diagnostics.OpenComponentCount, Is.EqualTo(1));
        Assert.That(diagnostics.BranchedComponentCount, Is.Zero);
        Assert.That(diagnostics.HasFailure, Is.True);
    }

    [Test]
    public void ExtractClosedLoops_IndependentClosedLoopSurvivesOpenComponent()
    {
        //GameCapstoneDesign
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(0f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(1f, 1f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(0f, 1f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(-1f, 0f, 0f), Vector3.forward, Vector2.zero),
            new MeshVertex(new Vector3(-1f, -1f, 0f), Vector3.forward, Vector2.zero)
        };
        var constraints = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 3),
            new EdgeConstraint(3, 0),
            new EdgeConstraint(4, 5)
        };
        var diagnostics = new CutBoundaryDiagnostics();

        List<CutBoundaryLoop> loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);

        Assert.That(loops.Count, Is.EqualTo(1));
        Assert.That(loops.Exists(loop =>
            new HashSet<int>(loop.GlobalVertexIndices).SetEquals(new[] { 0, 1, 2, 3 })),
            Is.True);
        Assert.That(diagnostics.RecoveredLoopCount, Is.Zero);
        Assert.That(diagnostics.OpenComponentCount, Is.EqualTo(1));
        Assert.That(diagnostics.HasFailure, Is.True);
    }

    [Test]
    public void ExtractClosedLoops_BranchedComponentKeepsExistingDirectedLoops()
    {
        //GameCapstoneDesign: both cycles already exist in the cut constraints.
        // They are separated at the shared branch without creating vertices.
        var vertices = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero, Vector3.forward, Vector2.zero),
            new MeshVertex(Vector3.left, Vector3.forward, Vector2.zero),
            new MeshVertex(Vector3.up, Vector3.forward, Vector2.zero),
            new MeshVertex(Vector3.right, Vector3.forward, Vector2.zero),
            new MeshVertex(Vector3.down, Vector3.forward, Vector2.zero)
        };
        var constraints = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 0),
            new EdgeConstraint(0, 3),
            new EdgeConstraint(3, 4),
            new EdgeConstraint(4, 0)
        };
        var diagnostics = new CutBoundaryDiagnostics();

        List<CutBoundaryLoop> loops = CutBoundaryLoopExtractor.ExtractClosedLoops(
            vertices,
            constraints,
            diagnostics);

        Assert.That(loops, Has.Count.EqualTo(2));
        Assert.That(loops.Exists(loop =>
            new HashSet<int>(loop.GlobalVertexIndices).SetEquals(new[] { 0, 1, 2 })),
            Is.True);
        Assert.That(loops.Exists(loop =>
            new HashSet<int>(loop.GlobalVertexIndices).SetEquals(new[] { 0, 3, 4 })),
            Is.True);
        Assert.That(diagnostics.BranchedComponentCount, Is.EqualTo(1));
        Assert.That(diagnostics.ValidLoopCount, Is.EqualTo(2));
        Assert.That(diagnostics.HasFailure, Is.True);
    }

    [Test]
    public void Slice_DisconnectedCutLoopsAreTriangulatedIndependently()
    {
        Mesh mesh = CreateTwoSeparatedCubes();

        try
        {
            var source = new FragmentData(mesh);
            MeshSlicer.Slice(
                source,
                Vector3.right,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                4,
                2,
                7,
                out FragmentData top,
                out FragmentData bottom);

            List<TriangleProvenance> topProvenance =
                top.TriangleProvenances[top.CutFaceSubMeshIndex];
            List<TriangleProvenance> bottomProvenance =
                bottom.TriangleProvenances[bottom.CutFaceSubMeshIndex];
            Assert.That(topProvenance.Count, Is.GreaterThan(0));
            Assert.That(bottomProvenance.Count, Is.EqualTo(topProvenance.Count));

            var loopIds = new HashSet<int>();
            for (int i = 0; i < topProvenance.Count; i++)
            {
                Assert.That(topProvenance[i].cutOperationId, Is.EqualTo(4));
                Assert.That(topProvenance[i].cagePlaneId, Is.EqualTo(2));
                Assert.That(topProvenance[i].boundaryPairId, Is.EqualTo(7));
                Assert.That(topProvenance[i].boundaryLoopId, Is.GreaterThanOrEqualTo(0));
                Assert.That(topProvenance[i].sliceSide, Is.EqualTo(FragmentSliceSide.Top));
                Assert.That(bottomProvenance[i].boundaryLoopId,
                    Is.EqualTo(topProvenance[i].boundaryLoopId));
                Assert.That(bottomProvenance[i].sliceSide,
                    Is.EqualTo(FragmentSliceSide.Bottom));
                loopIds.Add(topProvenance[i].boundaryLoopId);
            }

            Assert.That(loopIds.Count, Is.EqualTo(2));

            int[] topTriangles = top.GetTriangles(top.CutFaceSubMeshIndex);
            int[] bottomTriangles = bottom.GetTriangles(bottom.CutFaceSubMeshIndex);
            Assert.That(bottomTriangles.Length, Is.EqualTo(topTriangles.Length));
            for (int i = 0; i < topTriangles.Length; i += 3)
            {
                Vector3 top0 = GetPosition(top, topTriangles[i]);
                Vector3 top1 = GetPosition(top, topTriangles[i + 1]);
                Vector3 top2 = GetPosition(top, topTriangles[i + 2]);
                float minimumZ = Mathf.Min(top0.z, Mathf.Min(top1.z, top2.z));
                float maximumZ = Mathf.Max(top0.z, Mathf.Max(top1.z, top2.z));
                Assert.That(maximumZ - minimumZ, Is.LessThan(2.1f),
                    "A cap triangle connected the two separated cube boundaries.");

                Vector3 bottom0 = GetPosition(bottom, bottomTriangles[i]);
                Vector3 bottom1 = GetPosition(bottom, bottomTriangles[i + 1]);
                Vector3 bottom2 = GetPosition(bottom, bottomTriangles[i + 2]);
                Vector3 topNormal = Vector3.Cross(top1 - top0, top2 - top0).normalized;
                Vector3 bottomNormal = Vector3.Cross(
                    bottom1 - bottom0,
                    bottom2 - bottom0).normalized;
                //GameCapstoneDesign: the top half is x > 0, so its exposed cap
                // must face outward toward -X; the bottom half faces +X.
                Assert.That(Vector3.Dot(topNormal, Vector3.left), Is.GreaterThan(0.999f));
                Assert.That(Vector3.Dot(bottomNormal, Vector3.right), Is.GreaterThan(0.999f));
                Assert.That(Vector3.Dot(topNormal, bottomNormal), Is.LessThan(-0.999f));
            }
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static Vector3 GetPosition(FragmentData data, int index)
    {
        return index < data.Vertices.Count
            ? data.Vertices[index].position
            : data.CutVertices[index - data.Vertices.Count].position;
    }

    private static bool InvokeSegmentsIntersect(
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        float tolerance,
        out string kind)
    {
        System.Reflection.MethodInfo method = typeof(CutBoundaryLoopExtractor).GetMethod(
            "SegmentsIntersect",
            System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null);
        object[] arguments = { a, b, c, d, tolerance, null };
        bool result = (bool)method.Invoke(null, arguments);
        kind = arguments[5] as string;
        return result;
    }

    private static Mesh CreateTwoSeparatedCubes()
    {
        Vector3[] cubeVertices =
        {
            new Vector3(-1f, -1f, -1f),
            new Vector3(1f, -1f, -1f),
            new Vector3(1f, 1f, -1f),
            new Vector3(-1f, 1f, -1f),
            new Vector3(-1f, -1f, 1f),
            new Vector3(1f, -1f, 1f),
            new Vector3(1f, 1f, 1f),
            new Vector3(-1f, 1f, 1f)
        };
        int[] cubeTriangles =
        {
            0, 2, 1, 0, 3, 2,
            4, 5, 6, 4, 6, 7,
            0, 4, 7, 0, 7, 3,
            1, 2, 6, 1, 6, 5,
            0, 1, 5, 0, 5, 4,
            3, 7, 6, 3, 6, 2
        };

        var vertices = new Vector3[cubeVertices.Length * 2];
        var triangles = new int[cubeTriangles.Length * 2];
        for (int cubeIndex = 0; cubeIndex < 2; cubeIndex++)
        {
            int vertexOffset = cubeIndex * cubeVertices.Length;
            int triangleOffset = cubeIndex * cubeTriangles.Length;
            float zOffset = cubeIndex == 0 ? -3f : 3f;
            for (int i = 0; i < cubeVertices.Length; i++)
            {
                vertices[vertexOffset + i] =
                    cubeVertices[i] + Vector3.forward * zOffset;
            }

            for (int i = 0; i < cubeTriangles.Length; i++)
            {
                triangles[triangleOffset + i] = cubeTriangles[i] + vertexOffset;
            }
        }

        var mesh = new Mesh
        {
            name = "TwoSeparatedCutLoops",
            vertices = vertices,
            triangles = triangles
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
