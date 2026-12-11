using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

//GameCapstoneDesign
public sealed class JitteredGridFragmenterTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void CutRegions_DifferentCutsOfPairedSidesPreserveOriginalTriangleDomain(bool oblique)
    {
        Mesh mesh = CreateCubeMesh();
        try
        {
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSlicer.SliceWithResult(source, Vector3.right, Vector3.zero, Vector2.one, Vector2.zero,
                -1, -1, 8100, out var top, out var bottom, false, 0);
            var roots = new Dictionary<int, Vector3[]>();
            for (int t = 0; t < top.TriangleProvenances[top.CutFaceSubMeshIndex].Count; t++)
            {
                TriangleProvenance p = top.GetTriangleProvenance(top.CutFaceSubMeshIndex, t);
                Assert.That(p.HasCommittedCutRegion, Is.True);
                roots.Add(p.boundaryFaceId, new[] { RegionVertex(top, t, 0).position,
                    RegionVertex(top, t, 1).position, RegionVertex(top, t, 2).position });
            }
            MeshSlicer.SliceWithResult(top, Vector3.up, Vector3.up * .25f, Vector2.one, Vector2.zero,
                -1, -1, 8101, out var topA, out var topB, false, 0);
            MeshSlicer.SliceWithResult(bottom, oblique ? new Vector3(0, 1, 1) : Vector3.forward,
                oblique ? Vector3.up * .25f : Vector3.forward * .25f, Vector2.one, Vector2.zero,
                -1, -1, 8102, out var bottomA, out var bottomB, false, 0);
            AssertRegionCoverage(new[] { topA, topB }, 8100, roots);
            AssertRegionCoverage(new[] { bottomA, bottomB }, 8100, roots);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void CutRegions_OnlyAcceptedAttemptCommitsItsNewSubdivisions()
    {
        Mesh mesh = CreateCubeMesh();
        try
        {
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSlicer.SliceWithResult(source, Vector3.right, Vector3.zero, Vector2.one, Vector2.zero,
                -1, -1, 8200, out var parent, out _, false, 0);
            MeshSlicer.SliceWithResult(parent, Vector3.up, Vector3.up * .25f, Vector2.one, Vector2.zero,
                -1, -1, 8201, out var rejected, out var rejectedOther, false, 0, true);
            MeshSlicer.SliceWithResult(parent, Vector3.forward, Vector3.forward * .25f, Vector2.one, Vector2.zero,
                -1, -1, 8202, out var accepted, out var acceptedOther, false, 0, true);
            AssertRegionCommit(rejected, 8201, false); AssertRegionCommit(rejectedOther, 8201, false);
            AssertRegionCommit(accepted, 8202, false);
            accepted.CommitCutRegions();
            AssertRegionCommit(accepted, 8202, true); AssertRegionCommit(acceptedOther, 8202, true);
            AssertRegionCommit(rejected, 8201, false); AssertRegionCommit(parent, 8200, true);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CutRegions_MovedOrReweightedCornersInvalidateOnlyAffectedRegions(bool reweight)
    {
        Mesh mesh = CreateCubeMesh();
        try
        {
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSlicer.SliceWithResult(source, Vector3.right, Vector3.zero, Vector2.one, Vector2.zero,
                -1, -1, 8300, out var top, out _, false, 0);
            MeshVertex moved = top.CutVertices[0], retained = moved;
            var affected = new HashSet<int>();
            int count = top.TriangleProvenances[top.CutFaceSubMeshIndex].Count;
            for (int t = 0; t < count; t++)
                for (int corner = 0; corner < 3; corner++)
                    if (CutBoundaryPoint.Same(RegionVertex(top, t, corner), moved)) affected.Add(t);
            if (reweight) retained.boneWeight = new BoneWeight { boneIndex0 = 0, weight0 = .5f };
            else { retained.position += Vector3.up * .01f; retained.slicePosition = retained.position; }
            top.SnapSurfaceVertex(moved, retained);
            top.RemoveCollapsedSurfaceTriangles();
            Assert.That(affected.Count, Is.GreaterThan(0).And.LessThan(count));
            Assert.That(top.TriangleProvenances[top.CutFaceSubMeshIndex].Count, Is.EqualTo(count));
            for (int t = 0; t < count; t++)
                Assert.That(top.GetTriangleProvenance(top.CutFaceSubMeshIndex, t).HasCommittedCutRegion,
                    Is.EqualTo(!affected.Contains(t)));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void CutRegions_SharedRimSplitPermutesRelativeCornersWithTriangleIndices(int edge)
    {
        var mesh = new FragmentData(3, 3) { BoundaryFeatures = CutBoundaryFeatures.None,
            CutRegionCommit = new CutRegionCommit { IsCommitted = true } };
        foreach (Vector3 point in new[] { Vector3.left, Vector3.right, Vector3.up })
            mesh.Vertices.Add(new MeshVertex(point) { boundaryPoint = new CutBoundaryPoint() });
        int next = (edge + 1) % 3;
        mesh.CutVertices.Add(mesh.Vertices[edge]); mesh.CutVertices.Add(mesh.Vertices[next]);
        mesh.Constraints.Add(new EdgeConstraint(0, 1));
        mesh.AddTriangle(0, 1, 2, mesh.CutFaceSubMeshIndex,
            TriangleProvenance.Cut(-1, -1, 8400, 0, 0, FragmentSliceSide.Top).BeginCutRegion(mesh.CutRegionCommit));
        var roots = new Dictionary<int, Vector3[]> { { 0, new[] { Vector3.left, Vector3.right, Vector3.up } } };
        var context = new MeshSlicer.CageBoundaryContext(); context.PreserveOutside(mesh);
        context.SplitEdge(mesh.Vertices[edge], mesh.Vertices[next],
            new MeshVertex((mesh.Vertices[edge].position + mesh.Vertices[next].position) * .5f)
                { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(mesh.TriangleProvenances[mesh.CutFaceSubMeshIndex].Count, Is.EqualTo(2));
        AssertRegionCoverage(new[] { mesh }, 8400, roots);
    }

    private static MeshVertex RegionVertex(FragmentData mesh, int triangle, int corner)
    {
        int index = mesh.Triangles[mesh.CutFaceSubMeshIndex][triangle * 3 + corner];
        return index < mesh.Vertices.Count ? mesh.Vertices[index] : mesh.CutVertices[index - mesh.Vertices.Count];
    }

    private static void AssertRegionCommit(FragmentData mesh, int pair, bool committed)
    {
        int count = 0;
        foreach (TriangleProvenance p in mesh.TriangleProvenances[mesh.CutFaceSubMeshIndex])
            if (p.boundaryPairId == pair)
            { Assert.That(p.HasCutRegion, Is.True); Assert.That(p.HasCommittedCutRegion, Is.EqualTo(committed)); count++; }
        Assert.That(count, Is.GreaterThan(0));
    }

    private static void AssertRegionCoverage(FragmentData[] pieces, int pair, Dictionary<int, Vector3[]> roots)
    {
        var area = new Dictionary<int, double>();
        foreach (var entry in roots) area.Add(entry.Key, 0);
        foreach (FragmentData mesh in pieces)
            for (int t = 0; t < mesh.TriangleProvenances[mesh.CutFaceSubMeshIndex].Count; t++)
            {
                TriangleProvenance p = mesh.GetTriangleProvenance(mesh.CutFaceSubMeshIndex, t);
                if (p.boundaryPairId != pair) continue;
                Assert.That(p.HasCommittedCutRegion, Is.True);
                Vector3[] root = roots[p.boundaryFaceId];
                for (int corner = 0; corner < 3; corner++)
                {
                    CutRegionPoint point = p.RegionCorner(corner);
                    Assert.That(point.U, Is.GreaterThanOrEqualTo(-1e-12));
                    Assert.That(point.V, Is.GreaterThanOrEqualTo(-1e-12));
                    Assert.That(point.U + point.V, Is.LessThanOrEqualTo(1 + 1e-12));
                    Vector3 expected = root[0] * (float)(1 - point.U - point.V) +
                        root[1] * (float)point.U + root[2] * (float)point.V;
                    Assert.That((RegionVertex(mesh, t, corner).position - expected).magnitude, Is.LessThan(1e-6f));
                }
                area[p.boundaryFaceId] += System.Math.Abs((p.Region1.U - p.Region0.U) * (p.Region2.V - p.Region0.V) -
                    (p.Region1.V - p.Region0.V) * (p.Region2.U - p.Region0.U)) * .5;
            }
        foreach (double value in area.Values) Assert.That(value, Is.EqualTo(.5).Within(1e-12));
    }

    [TestCase(0)]
    [TestCase(123)]
    public void Fragment_RefreshesMeasurementsForChildrenAndChangedInput(int seed)
    {
        Mesh mesh = CreateCubeMesh();
        try
        {
            var source = new FragmentData(mesh);
            var options = new InteriorFractureOptions
            {
                enabled = true, targetFragmentWorldSize = .35f, maximumGeneratedFragments = 16, jitterSeed = seed
            };
            Vector3 direction = new Vector3(.3f, .2f, 1).normalized;
            for (int run = 0; run < 2; run++)
            {
                var before = source.Vertices.ToArray();
                List<FragmentData> fragments = JitteredGridFragmenter.Fragment(source, Vector3.zero,
                    direction, options, Vector2.one, Vector2.zero, null, "measurement reuse", 1, 30, 0, out int attempts);
                Assert.That(fragments.Count, Is.GreaterThan(2));
                Assert.That(attempts, Is.GreaterThanOrEqualTo(fragments.Count - 1));
                Assert.That(source.Vertices, Is.EqualTo(before), "Failed/successful slicing must not change cached source coordinates.");
                var basis = new FragmentQualityBasis(direction);
                foreach (FragmentData piece in fragments)
                {
                    Bounds cachedBounds = piece.Bounds;
                    piece.CalculateBounds();
                    Assert.That(piece.Bounds, Is.EqualTo(cachedBounds));
                    Assert.That(FragmentQualityValidator.TryMeasure(piece, basis, out var fresh), Is.True);
                    var points = FragmentQualityValidator.CaptureReferencedPositions(piece);
                    Assert.That(FragmentQualityValidator.TryMeasure(points, basis, out var snapshot), Is.True);
                    Assert.That(snapshot.ProjectedSize, Is.EqualTo(fresh.ProjectedSize));
                    foreach (Vector3 axis in new[] { basis.Primary, basis.Tangent, new Vector3(.2f, 1, .4f) })
                    {
                        bool a = FragmentQualityValidator.TryGetProjectionRange(piece, axis, out float low, out float high);
                        bool b = FragmentQualityValidator.TryGetProjectionRange(points, axis, out float snapshotLow, out float snapshotHigh);
                        Assert.That(b, Is.EqualTo(a));
                        Assert.That(snapshotLow, Is.EqualTo(low)); Assert.That(snapshotHigh, Is.EqualTo(high));
                    }
                    if (run == 1) Assert.That(piece.Bounds.min.x, Is.GreaterThanOrEqualTo(4f - 1e-5f));
                }
                if (run == 0)
                    for (int i = 0; i < source.Vertices.Count; i++)
                    {
                        var vertex = source.Vertices[i];
                        vertex.position = new Vector3(vertex.position.x * 2 + 5, vertex.position.y, vertex.position.z);
                        vertex.slicePosition = vertex.position; source.Vertices[i] = vertex;
                    }
            }
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void QualityMeasurements_IgnoreUnreferencedAndInvalidVertexIndices()
    {
        var source = new FragmentData(6, 9);
        source.Vertices.AddRange(new[] { new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.up), new MeshVertex(Vector3.forward), new MeshVertex(Vector3.one * 100) });
        source.CutVertices.Add(new MeshVertex(Vector3.one * -100));
        source.AddTriangle(0, 1, 2, 0);
        source.AddTriangle(0, 2, 3, 0);
        source.AddTriangle(-1, 99, 3, 0);
        var positions = FragmentQualityValidator.CaptureReferencedPositions(source);
        Assert.That(positions, Is.EqualTo(new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward }));
        Assert.That(FragmentQualityValidator.TryMeasure(positions, new FragmentQualityBasis(Vector3.forward), out var quality), Is.True);
        Assert.That(quality.ProjectedSize, Is.EqualTo(Vector3.one));
        Assert.That(FragmentQualityValidator.TryGetProjectionRange(positions, Vector3.right, out float min, out float max), Is.True);
        Assert.That(min, Is.Zero); Assert.That(max, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Fragment_UsesGeneratedCapsRatherThanExtractedLoopCount(bool includeUsableLoop)
    {
        var source = CreateUntriangulatableBoundarySource(includeUsableLoop);
        MeshSliceResult slice = MeshSlicer.SliceWithResult(source, Vector3.forward,
            Vector3.zero, Vector2.one, Vector2.zero, out _, out _, true);
        Assert.That(slice.IsSafe, Is.True);
        Assert.That(slice.Diagnostics.ValidLoopCount, Is.GreaterThan(0));
        Assert.That(slice.Diagnostics.TriangulationFailureCount, Is.GreaterThan(0));
        Assert.That(slice.Diagnostics.GeneratedCapTriangleCount, includeUsableLoop ? Is.GreaterThan(0) : Is.Zero);
        Assert.That(source.Triangles[source.CutFaceSubMeshIndex].Count, Is.EqualTo(6),
            "Inherited caps must not be mistaken for caps generated by this attempt.");

        var options = new InteriorFractureOptions
        {
            targetFragmentWorldSize = .5f, maximumGeneratedFragments = 2, maximumPlaneAttempts = 1,
            nearFragmentSizeScale = 1, farFragmentSizeScale = 1,
            widthSizeMultiplier = 4, heightSizeMultiplier = 4,
            positionJitterRatio = 0, angleJitterDegrees = 0
        };
        List<FragmentData> fragments = JitteredGridFragmenter.Fragment(source, Vector3.zero,
            Vector3.forward, options, Vector2.one, Vector2.zero, null, "cap result test",
            1, 1, 0, out int attempts);
        Assert.That(attempts, Is.EqualTo(1));
        Assert.That(fragments.Count, Is.EqualTo(includeUsableLoop ? 2 : 1));
        if (!includeUsableLoop)
            Assert.That(fragments[0], Is.SameAs(source), "A failed attempt must retain the original candidate.");
    }

    private static FragmentData CreateUntriangulatableBoundarySource(bool includeUsableLoop)
    {
        var source = new FragmentData(18, 30) { BoundaryFeatures = CutBoundaryFeatures.None };
        foreach (Vector3 point in new[]
        {
            new Vector3(0,0,0), new Vector3(1,0,0), new Vector3(2,0,0), new Vector3(-1,0,0),
            new Vector3(0,1,2), new Vector3(1,1,2), new Vector3(2,1,2), new Vector3(0,1,-2),
            new Vector3(-1,0,-1), new Vector3(.5f,0,-1), new Vector3(-1,1,-2),
            new Vector3(1,0,-1), new Vector3(2,0,-2), new Vector3(1,1,-2)
        }) source.Vertices.Add(new MeshVertex(point));
        // A directed cycle with a branch can be extracted, but its collinear
        // rim has no area to triangulate. All source triangles have nonzero area.
        source.AddTriangle(0, 1, 4, 0, TriangleProvenance.Original(0));
        source.AddTriangle(1, 2, 5, 0, TriangleProvenance.Original(1));
        source.AddTriangle(2, 0, 6, 0, TriangleProvenance.Original(2));
        source.AddTriangle(3, 0, 7, 0, TriangleProvenance.Original(3));
        source.AddTriangle(8, 9, 10, source.CutFaceSubMeshIndex, TriangleProvenance.UnknownCut());
        source.AddTriangle(11, 12, 13, source.CutFaceSubMeshIndex, TriangleProvenance.UnknownCut());
        if (includeUsableLoop)
        {
            foreach (Vector3 point in new[] { new Vector3(4,0,-1), new Vector3(5,0,-1),
                         new Vector3(4,1,-1), new Vector3(4,0,1) })
                source.Vertices.Add(new MeshVertex(point));
            source.AddTriangle(14, 16, 15, 0, TriangleProvenance.Original(4));
            source.AddTriangle(14, 15, 17, 0, TriangleProvenance.Original(5));
            source.AddTriangle(15, 16, 17, 0, TriangleProvenance.Original(6));
            source.AddTriangle(16, 14, 17, 0, TriangleProvenance.Original(7));
        }
        return source;
    }

    [Test]
    public void Fragment_SplitsOversizedCandidatesWithoutFixedRequestedCount()
    {
        Mesh mesh = CreateCubeMesh();

        try
        {
            var options = new InteriorFractureOptions
            {
                enabled = true,
                targetFragmentWorldSize = 0.75f,
                maximumGeneratedFragments = 16,
                centerBias = 0.65f
            };

            List<FragmentData> fragments = JitteredGridFragmenter.Fragment(
                new FragmentData(mesh),
                new Vector3(0f, 0f, -1f),
                Vector3.forward,
                options,
                Vector2.one,
                Vector2.zero);

            Assert.That(fragments.Count, Is.GreaterThan(1));
            Assert.That(fragments.Count, Is.LessThanOrEqualTo(16));
            foreach (FragmentData fragment in fragments)
            {
                Assert.That(fragment.triangleCount, Is.GreaterThan(0));
                Assert.That(fragment.BindPoses, Has.Length.EqualTo(1));
            }
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void Fragment_LeavesLargerPiecesAwayFromImpact()
    {
        Mesh mesh = CreateCubeMesh();

        try
        {
            var options = new InteriorFractureOptions
            {
                enabled = true,
                targetFragmentWorldSize = 0.75f,
                maximumGeneratedFragments = 16,
                centerBias = 0.7f
            };
            Vector3 impactPoint = new Vector3(0f, 0f, -1f);

            List<FragmentData> fragments = JitteredGridFragmenter.Fragment(
                new FragmentData(mesh),
                impactPoint,
                Vector3.forward,
                options,
                Vector2.one,
                Vector2.zero);

            fragments.Sort((left, right) =>
            {
                float leftDistance = (left.Bounds.center - impactPoint).sqrMagnitude;
                float rightDistance = (right.Bounds.center - impactPoint).sqrMagnitude;
                return leftDistance.CompareTo(rightDistance);
            });

            float nearVolume = BoundsVolume(fragments[0].Bounds);
            float farVolume = BoundsVolume(fragments[fragments.Count - 1].Bounds);
            Assert.That(nearVolume, Is.LessThan(farVolume));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static float BoundsVolume(Bounds bounds)
    {
        Vector3 size = bounds.size;
        return Mathf.Abs(size.x * size.y * size.z);
    }

    private static Mesh CreateCubeMesh()
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh source = cube.GetComponent<MeshFilter>().sharedMesh;
        Mesh mesh = Object.Instantiate(source);
        mesh.name = "JitteredGridCube";
        mesh.bindposes = new[] { Matrix4x4.identity };

        var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        var weights = new BoneWeight[mesh.vertexCount];
        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] = weight;
        }

        mesh.boneWeights = weights;
        Object.DestroyImmediate(cube);
        return mesh;
    }
}
