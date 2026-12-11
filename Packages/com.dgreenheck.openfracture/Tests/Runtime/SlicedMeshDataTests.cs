using NUnit.Framework;
using UnityEngine;

public class FragmentDataTests
{
    [TestCase(3)]
    [TestCase(5)]
    public void BodyRim_NonManifoldEdgeKeepsAllOwnersAcrossRepeatedSplits(int owners)
    {
        var data = new FragmentData(owners + 2, owners * 3, originalSubMeshCount: 2);
        data.Vertices.Add(new MeshVertex(Vector3.left) { boundaryPoint = new CutBoundaryPoint() });
        data.Vertices.Add(new MeshVertex(Vector3.right) { boundaryPoint = new CutBoundaryPoint() });
        for (int i = 0; i < owners; i++)
        {
            data.Vertices.Add(new MeshVertex(new Vector3(0, i + 1, 1)) { boundaryPoint = new CutBoundaryPoint() });
            data.AddTriangle(0, 1, i + 2, i % 2, TriangleProvenance.Original(i));
        }
        data.CutVertices.Add(data.Vertices[0]); data.CutVertices.Add(data.Vertices[1]);
        data.Constraints.Add(new EdgeConstraint(0, 1));
        var context = new MeshSlicer.CageBoundaryContext();
        context.PreserveOutside(data);
        MeshVertex a = data.Vertices[0], b = data.Vertices[1];
        var middle = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        context.SplitEdge(a, b, middle);
        context.SplitEdge(a, middle, new MeshVertex(Vector3.left * .5f) { boundaryPoint = new CutBoundaryPoint() });
        context.SplitEdge(a, b, middle); // Replaced edges cannot create extra vertices.
        Assert.That(data.Vertices.Count, Is.EqualTo(owners + 4));
        Assert.That(data.triangleCount / 3, Is.EqualTo(owners * 3));
        for (int owner = 0; owner < owners; owner++)
        {
            float area = 0;
            int count = 0, sm = owner % 2;
            for (int t = 0; t < data.TriangleProvenances[sm].Count; t++)
            {
                if (data.GetTriangleProvenance(sm, t).originTriangle != owner) continue;
                count++;
                var indices = data.Triangles[sm];
                Vector3 x = data.Vertices[indices[t * 3]].position;
                Vector3 y = data.Vertices[indices[t * 3 + 1]].position;
                Vector3 z = data.Vertices[indices[t * 3 + 2]].position;
                Vector3 cross = Vector3.Cross(y - x, z - x);
                Assert.That(cross.z, Is.GreaterThan(0));
                area += cross.magnitude * .5f;
            }
            Assert.That(count, Is.EqualTo(3));
            Assert.That(area, Is.EqualTo(new Vector3(0, owner + 1, 1).magnitude).Within(1e-5f));
        }
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public void BodyRim_PreserveOutsideKeepsFirstMatchAcrossIdentifiedAndLegacyPoints(bool legacyFirst, bool identifiedSurface)
    {
        var data = new FragmentData(3, 3);
        foreach (Vector3 p in new[] { Vector3.left, Vector3.right, Vector3.up })
            data.Vertices.Add(new MeshVertex(p, Vector3.forward, new Vector2(p.x, p.y))
                { boundaryPoint = identifiedSurface ? new CutBoundaryPoint() : null });
        MeshVertex identified = data.Vertices[0];
        identified.boundaryPoint ??= new CutBoundaryPoint();
        var legacy = identified; legacy.boundaryPoint = null;
        data.CutVertices.Add(legacyFirst ? legacy : identified);
        data.CutVertices.Add(legacyFirst ? identified : legacy);
        data.CutVertices.Add(data.Vertices[1]); data.CutVertices.Add(data.Vertices[2]);
        data.Constraints.Add(new EdgeConstraint(0, 2));
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(0));
        var original = data.Vertices.ToArray();
        var context = new MeshSlicer.CageBoundaryContext();
        context.PreserveOutside(data);
        context.SplitEdge(data.Vertices[0], data.Vertices[1],
            new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(data.Vertices.Count, Is.EqualTo(4), "Constraint index zero is the first SamePoint match.");
        Assert.That(data.Triangles[0].Count, Is.EqualTo(6));
        Assert.That(data.Vertices.GetRange(0, 3), Is.EqualTo(original));
    }

    [Test]
    public void BoundaryBinding_KnownIdentityDoesNotHideEarlierSourceMatch()
    {
        var data = new FragmentData(0, 0);
        var first = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        var second = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        var a = new MeshVertex(Vector3.back) { boundaryPoint = new CutBoundaryPoint() };
        var b = new MeshVertex(Vector3.forward) { boundaryPoint = new CutBoundaryPoint() };
        CutVertexSource firstSource = CutVertexSource.FromEdge(a, b);
        a.boundaryPoint = new CutBoundaryPoint(); b.boundaryPoint = new CutBoundaryPoint();
        CutVertexSource secondSource = CutVertexSource.FromEdge(a, b);
        Assert.That(data.GetOrAddCutBoundaryVertex(first, firstSource), Is.Zero);
        Assert.That(data.GetOrAddCutBoundaryVertex(second, secondSource), Is.EqualTo(1));
        second.boundarySource = firstSource;
        data.Vertices.Add(second);
        data.WeldCutFaceVertices(null, false, false);
        Assert.That(CutBoundaryPoint.Same(data.Vertices[0], data.CutVertices[0]), Is.True);
        Assert.That(data.CutVertices.Count, Is.EqualTo(2), "Binding must not enable optional welding.");
    }

    [TestCase(0f)]
    [TestCase(-.000021f)]
    [TestCase(100f)]
    [TestCase(1e20f)]
    public void CutVertexLookup_PreservesLinearIdentityAndFirstMatch(float offset)
    {
        var data = new FragmentData(0, 0);
        var random = new System.Random(317);
        var sources = new CutVertexSource[4];
        for (int i = 0; i < sources.Length; i++)
        {
            var first = new MeshVertex(new Vector3(offset, 0, -1)) { boundaryPoint = new CutBoundaryPoint() };
            var second = new MeshVertex(new Vector3(offset, 0, 1)) { boundaryPoint = new CutBoundaryPoint() };
            sources[i] = CutVertexSource.FromEdge(first, second);
        }
        // Interleaved nearby/overlapping surfaces cross positive and negative
        // bucket boundaries. Distinct render attributes must stay untouched.
        for (int i = 0; i < 128; i++)
        {
            var point = new Vector3(offset + (i % 8 - 4) * .00002f,
                (i / 8 % 4 - 2) * .00002f, (i / 32 - 2) * .00002f);
            var vertex = new MeshVertex(point, point + Vector3.forward * (i % 3) * .00002f,
                i % 2 == 0 ? Vector3.up : Vector3.right, new Vector2(i, 1), new Vector4(1, 0, 0, 1),
                new BoneWeight { boneIndex0 = i % 3, weight0 = 1 }) { boundaryPoint = new CutBoundaryPoint() };
            data.CutVertices.Add(vertex); data.CutVertexSources.Add(sources[i % sources.Length]);
        }
        var before = data.CutVertices.ToArray();
        var find = typeof(FragmentData).GetMethod("FindCoincidentCutVertex",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        for (int attempt = 0; attempt < 384; attempt++)
        {
            int index = random.Next(data.CutVertices.Count);
            MeshVertex query = data.CutVertices[index];
            query.position += new Vector3((attempt % 5 - 2) * CutVertexSource.PositionEpsilon * .50000006f, 0, 0);
            if (attempt % 3 == 0) query.boundaryPoint = new CutBoundaryPoint();
            if (attempt % 7 == 0) query.slicePosition += Vector3.up * .00002f;
            CutVertexSource source = attempt % 11 == 0 ? default : data.CutVertexSources[index];
            int expected = -1;
            for (int i = 0; i < data.CutVertices.Count; i++)
                if (CutVertexSource.SameIntersection(query, source, data.CutVertices[i], data.CutVertexSources[i]))
                { expected = i; break; }
            int actual = (int)find.Invoke(data, new object[] { query, source });
            Assert.That(actual, Is.EqualTo(expected), $"Query {attempt}, offset {offset:R}");
        }
        Assert.That(data.CutVertices, Is.EqualTo(before));
    }

    [Test]
    public void CutVertexLookup_TracksGenerationUnionAndWeldReplacement()
    {
        var data = new FragmentData(0, 0);
        var sources = new CutVertexSource[2];
        for (int i = 0; i < 2; i++)
        {
            var a = new MeshVertex(Vector3.back) { boundaryPoint = new CutBoundaryPoint() };
            var b = new MeshVertex(Vector3.forward) { boundaryPoint = new CutBoundaryPoint() };
            sources[i] = CutVertexSource.FromEdge(a, b);
        }
        var first = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        var second = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        Assert.That(data.GetOrAddCutBoundaryVertex(first, sources[0]), Is.EqualTo(0));
        Assert.That(data.GetOrAddCutBoundaryVertex(second, sources[1]), Is.EqualTo(1));
        Assert.That(data.GetOrAddCutBoundaryVertex(second, sources[1]), Is.EqualTo(1));
        first.boundaryPoint.MergeInto(second.boundaryPoint);
        Assert.That(data.GetOrAddCutBoundaryVertex(second, sources[1]), Is.EqualTo(0), "Union must be visible without stale identity results.");

        var third = new MeshVertex(Vector3.right) { boundaryPoint = new CutBoundaryPoint() };
        Assert.That(data.GetOrAddCutBoundaryVertex(third, default), Is.EqualTo(2));
        Assert.That(data.GetOrAddCutBoundaryVertex(third, default), Is.EqualTo(2));
        data.WeldCutFaceVertices(null, true, false);
        Assert.That(data.GetOrAddCutBoundaryVertex(third, default), Is.EqualTo(1), "Compaction must update stored indices.");
        data.CutVertices = new System.Collections.Generic.List<MeshVertex> { third };
        data.CutVertexSources = new System.Collections.Generic.List<CutVertexSource> { default };
        Assert.That(data.GetOrAddCutBoundaryVertex(third, default), Is.Zero);

        // Direct caller edits are incorporated at the existing bind/weld phase.
        var moved = third; moved.position = Vector3.up; moved.slicePosition = Vector3.up;
        data.CutVertices[0] = moved;
        data.WeldCutFaceVertices(null, false, false);
        Assert.That(data.GetOrAddCutBoundaryVertex(moved, default), Is.Zero);
        var independent = new MeshVertex(Vector3.right) { boundaryPoint = new CutBoundaryPoint() };
        Assert.That(data.GetOrAddCutBoundaryVertex(independent, default), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BodyRim_IndexTracksAdjacentTriangleRewrites(bool identities)
    {
        var data = new FragmentData(3, 3);
        foreach (Vector3 p in new[] { Vector3.left, Vector3.right, Vector3.up })
            data.Vertices.Add(new MeshVertex(p) { boundaryPoint = identities ? new CutBoundaryPoint() : null });
        data.CutVertices.AddRange(data.Vertices);
        data.Constraints.AddRange(new[] { new EdgeConstraint(0, 1), new EdgeConstraint(1, 2), new EdgeConstraint(2, 0) });
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(7));
        var context = new MeshSlicer.CageBoundaryContext();
        context.PreserveOutside(data);
        MeshVertex a = data.Vertices[0], b = data.Vertices[1], c = data.Vertices[2];
        var middle = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        context.SplitEdge(a, b, middle);
        context.SplitEdge(b, c, new MeshVertex((b.position + c.position) * .5f) { boundaryPoint = new CutBoundaryPoint() });
        context.SplitEdge(c, a, new MeshVertex((c.position + a.position) * .5f) { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(data.Triangles[0].Count, Is.EqualTo(12));
        Assert.That(data.Vertices.Count, Is.EqualTo(6));
        foreach (var provenance in data.TriangleProvenances[0]) Assert.That(provenance.originTriangle, Is.EqualTo(7));
        // A new internal diagonal is not promoted to a cut rim.
        context.SplitEdge(middle, c, new MeshVertex((middle.position + c.position) * .5f) { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(data.Triangles[0].Count, Is.EqualTo(12));
        float area = 0;
        for (int i = 0; i < data.Triangles[0].Count; i += 3)
        {
            Vector3 x = data.Vertices[data.Triangles[0][i]].position,
                y = data.Vertices[data.Triangles[0][i + 1]].position, z = data.Vertices[data.Triangles[0][i + 2]].position;
            Vector3 normal = Vector3.Cross(y - x, z - x);
            Assert.That(normal.z, Is.GreaterThan(0)); area += normal.magnitude * .5f;
        }
        Assert.That(area, Is.EqualTo(1).Within(1e-6f));
    }

    [Test]
    public void BodyRim_IndexRefreshesAfterIdentityUnion()
    {
        var data = new FragmentData(3, 3);
        foreach (Vector3 p in new[] { Vector3.left, Vector3.right, Vector3.up })
            data.Vertices.Add(new MeshVertex(p) { boundaryPoint = new CutBoundaryPoint() });
        data.CutVertices.AddRange(data.Vertices);
        data.Constraints.Add(new EdgeConstraint(0, 1));
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(0));
        var context = new MeshSlicer.CageBoundaryContext(); context.PreserveOutside(data);
        var alias = new MeshVertex(Vector3.left) { boundaryPoint = new CutBoundaryPoint() };
        data.Vertices[0].boundaryPoint.MergeInto(alias.boundaryPoint);
        context.SplitEdge(alias, data.Vertices[1], new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(data.Vertices.Count, Is.EqualTo(4));
        Assert.That(data.Triangles[0].Count, Is.EqualTo(6));
    }

    [Test]
    public void BodyRim_IndexRefreshesAfterCollapseAndTriangleCompaction()
    {
        var data = new FragmentData(4, 6);
        foreach (Vector3 p in new[] { Vector3.zero, new Vector3(.001f, .001f, 0), Vector3.right, Vector3.up })
            data.Vertices.Add(new MeshVertex(p) { boundaryPoint = new CutBoundaryPoint() });
        data.CutVertices.AddRange(data.Vertices);
        for (int i = 0; i < 4; i++) data.Constraints.Add(new EdgeConstraint(i, (i + 1) % 4));
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(10));
        data.AddTriangle(0, 2, 3, 0, TriangleProvenance.Original(11));
        var context = new MeshSlicer.CageBoundaryContext(); context.PreserveOutside(data);
        MeshVertex removed = data.Vertices[1], retained = data.Vertices[0];
        removed.boundaryPoint.MergeInto(retained.boundaryPoint);
        context.CollapseVertex(removed, retained); context.FinishCollapses();
        Assert.That(data.Triangles[0].Count, Is.EqualTo(3));
        context.SplitEdge(retained, data.Vertices[2], new MeshVertex(Vector3.right * .5f) { boundaryPoint = new CutBoundaryPoint() });
        context.SplitEdge(data.Vertices[2], data.Vertices[3], new MeshVertex((Vector3.right + Vector3.up) * .5f) { boundaryPoint = new CutBoundaryPoint() });
        Assert.That(data.Triangles[0].Count, Is.EqualTo(9));
        foreach (var provenance in data.TriangleProvenances[0]) Assert.That(provenance.originTriangle, Is.EqualTo(11));
        Assert.That(CountGeometricOpenEdges(data), Is.EqualTo(5));
    }

    [Test]
    public void RemoveCollapsedSurfaceTriangles_PreservesSmallValidAndUntouchedTriangles()
    {
        var data = new FragmentData(10, 12, originalSubMeshCount: 2);
        var moved = new MeshVertex(new Vector3(0, 0, 1e-12f)) { boundaryPoint = new CutBoundaryPoint() };
        var retained = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        data.Vertices.AddRange(new[] { moved, new MeshVertex(new Vector3(1e-12f, 0, 0)),
            new MeshVertex(new Vector3(0, 1e-12f, 0)), retained,
            new MeshVertex(new Vector3(2, 0, 0)), new MeshVertex(new Vector3(3, 0, 0)),
            new MeshVertex(new Vector3(4, 0, 0)), new MeshVertex(new Vector3(0, 0, .001f)),
            new MeshVertex(new Vector3(1e-12f, 0, .001f)), new MeshVertex(new Vector3(0, 1e-12f, .001f)) });
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(10)); // Tiny but valid after movement.
        data.AddTriangle(0, 3, 1, 1, TriangleProvenance.Original(11)); // Collapses to a line.
        data.AddTriangle(4, 5, 6, 1, TriangleProvenance.Original(12)); // Unrelated existing degeneracy.
        var cap = TriangleProvenance.Cut(1, 0, 0, 0, 0, FragmentSliceSide.Top);
        data.AddTriangle(0, 3, 1, data.CutFaceSubMeshIndex, cap); // Affected cap also collapses.
        data.AddTriangle(7, 8, 9, data.CutFaceSubMeshIndex, cap); // Unrelated tiny valid cap.
        data.SnapSurfaceVertex(moved, retained);
        data.RemoveCollapsedSurfaceTriangles();
        Assert.That(data.Triangles[0], Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(data.Triangles[1], Is.EqualTo(new[] { 4, 5, 6 }));
        Assert.That(data.Triangles[data.CutFaceSubMeshIndex], Is.EqualTo(new[] { 7, 8, 9 }));
        Assert.That(data.GetTriangleProvenance(0, 0).originTriangle, Is.EqualTo(10));
        Assert.That(data.GetTriangleProvenance(1, 0).originTriangle, Is.EqualTo(12));
        Assert.That(data.GetTriangleProvenance(data.CutFaceSubMeshIndex, 0), Is.EqualTo(cap));

        // A completed cleanup must not affect triangles subsequently appended
        // without another boundary movement, even if they reuse an old index.
        data.AddTriangle(0, 3, 1, 0, TriangleProvenance.Original(13));
        data.RemoveCollapsedSurfaceTriangles();
        Assert.That(data.Triangles[0].Count, Is.EqualTo(6));
    }

    [Test]
    public void RemoveCollapsedSurfaceTriangles_CleansMovedSavedBodyRim()
    {
        var data = new FragmentData(7, 9);
        var retained = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        var moved = new MeshVertex(new Vector3(.001f, .001f, 0)) { boundaryPoint = new CutBoundaryPoint() };
        data.Vertices.AddRange(new[] { retained, moved, new MeshVertex(Vector3.right), new MeshVertex(Vector3.up),
            new MeshVertex(new Vector3(0, 0, .001f)), new MeshVertex(new Vector3(1e-12f, 0, .001f)),
            new MeshVertex(new Vector3(0, 1e-12f, .001f)) });
        data.CutVertices.AddRange(new[] { retained, moved });
        data.Constraints.Add(new EdgeConstraint(0, 1));
        data.AddTriangle(0, 1, 2, 0, TriangleProvenance.Original(0));
        data.AddTriangle(0, 2, 3, 0, TriangleProvenance.Original(1));
        data.AddTriangle(4, 5, 6, 0, TriangleProvenance.Original(2));
        var context = new MeshSlicer.CageBoundaryContext();
        context.PreserveOutside(data);
        context.CollapseVertex(moved, retained);
        context.FinishCollapses();
        Assert.That(data.Triangles[0], Is.EqualTo(new[] { 0, 2, 3, 4, 5, 6 }));
        Assert.That(data.TriangleProvenances[0].Count, Is.EqualTo(2));
        Assert.That(data.GetTriangleProvenance(0, 0).originTriangle, Is.EqualTo(1));
        Assert.That(data.GetTriangleProvenance(0, 1).originTriangle, Is.EqualTo(2));
        Assert.That(data.Vertices[1].position, Is.EqualTo(Vector3.zero));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OriginalSurface_OutsidePatchReusesSourceOnlyWhenSkinningAndBoundaryPermit(bool uniformSkinning)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var mesh = new Mesh();
        try
        {
            Mesh cubeMesh = cube.GetComponent<MeshFilter>().sharedMesh;
            var positions = new System.Collections.Generic.List<Vector3>(cubeMesh.vertices);
            var normals = new System.Collections.Generic.List<Vector3>(cubeMesh.normals);
            var uv = new System.Collections.Generic.List<Vector2>(cubeMesh.uv);
            int patchStart = positions.Count;
            foreach (var point in new[] { new Vector3(-1,-1,2), new Vector3(1,-1,2),
                         new Vector3(1,1,2), new Vector3(-1,1,2) })
            { positions.Add(point); normals.Add(Vector3.forward); uv.Add(new Vector2(point.x, point.y)); }
            mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(cubeMesh.triangles, 0);
            mesh.SetTriangles(new[] { patchStart, patchStart+1, patchStart+2,
                patchStart, patchStart+2, patchStart+3 }, 1);
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var weights = new BoneWeight[positions.Count];
            for (int i = 0; i < weights.Length; i++)
                weights[i] = new BoneWeight { boneIndex0 = !uniformSkinning && i == patchStart + 3 ? 1 : 0, weight0 = 1 };
            mesh.boneWeights = weights;
            var posed = positions.ConvertAll(p => p + Vector3.up * .1f);
            Vector3 center = new Vector3(.45f,.1f,0);
            var planes = new System.Collections.Generic.List<Plane>();
            for (int i = 0; i < 10; i++)
            {
                float angle = i * Mathf.PI * 2 / 10;
                Vector3 normal = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                planes.Add(new Plane(normal, center + normal * .35f));
            }
            planes.Add(new Plane(Vector3.up, center + Vector3.up * .35f));
            planes.Add(new Plane(Vector3.down, center + Vector3.down * .35f));
            var geometry = Fragmenter.ExtractSkinnedMeshLocalCageGeometry(mesh, planes,
                new SliceOptions { cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Basic },
                2, null, null, posed);
            Assert.That(geometry.Succeeded, Is.True, geometry.FailureReason);
            var previousBody = GeometryReconciler.ReconcileBody(geometry.PreservedBodyParts, geometry.InteriorCandidate);
            var body = geometry.ReconciledBody;
            int before = previousBody.Triangles[1].Count / 3, after = body.Triangles[1].Count / 3;
            Assert.That(before, Is.GreaterThan(2));
            Assert.That(after, uniformSkinning ? Is.EqualTo(2) : Is.EqualTo(before),
                "A uniformly weighted triangle must also keep shared split points required by its differently weighted neighbour.");
            if (uniformSkinning)
            {
                Assert.That(body.vertexCount, Is.LessThan(previousBody.vertexCount));
                foreach (int index in body.Triangles[1])
                {
                    MeshVertex vertex = body.Vertices[index];
                    int sourceIndex = positions.IndexOf(vertex.position);
                    Assert.That(sourceIndex, Is.GreaterThanOrEqualTo(patchStart));
                    Assert.That(vertex.slicePosition, Is.EqualTo(posed[sourceIndex]));
                    Assert.That(vertex.normal, Is.EqualTo(normals[sourceIndex]));
                    Assert.That(vertex.uv, Is.EqualTo(uv[sourceIndex]));
                    Assert.That(vertex.boneWeight, Is.EqualTo(weights[sourceIndex]));
                }
            }
            foreach (var data in new[] { previousBody, body })
            {
                float area = 0;
                for (int i = 0; i < data.Triangles[1].Count; i += 3)
                {
                    var indices = data.Triangles[1];
                    Vector3 a = data.Vertices[indices[i]].position, b = data.Vertices[indices[i+1]].position,
                        c = data.Vertices[indices[i+2]].position;
                    area += Vector3.Cross(b-a,c-a).magnitude * .5f;
                }
                Assert.That(area, Is.EqualTo(4f).Within(1e-5f));
            }
            var oldCaps = previousBody.Triangles[previousBody.CutFaceSubMeshIndex];
            var newCaps = body.Triangles[body.CutFaceSubMeshIndex];
            Assert.That(newCaps.Count, Is.EqualTo(oldCaps.Count));
            for (int i = 0; i < oldCaps.Count; i++)
            {
                MeshVertex a = previousBody.Vertices[oldCaps[i]], b = body.Vertices[newCaps[i]];
                Assert.That(b.position, Is.EqualTo(a.position));
                Assert.That(b.normal, Is.EqualTo(a.normal));
                Assert.That(b.uv, Is.EqualTo(a.uv));
                Assert.That(b.boneWeight, Is.EqualTo(a.boneWeight));
            }
            foreach (var data in new[] { previousBody, body })
            {
                Mesh output = data.ToMesh();
                try
                {
                    var edgeCounts = BuildGeometricEdgeCounts(output, 1e-5f, out var edgePositions, out _);
                    float perimeter = 0;
                    foreach (var edge in edgeCounts)
                    {
                        if (edge.Value != 1) continue;
                        Vector3 a = edgePositions[edge.Key.first], b = edgePositions[edge.Key.second];
                        Assert.That(a.z, Is.EqualTo(2f).Within(1e-5f));
                        Assert.That(b.z, Is.EqualTo(2f).Within(1e-5f));
                        Assert.That((Mathf.Abs(a.x - b.x) < 1e-5f && Mathf.Abs(Mathf.Abs(a.x)-1) < 1e-5f) ||
                            (Mathf.Abs(a.y-b.y) < 1e-5f && Mathf.Abs(Mathf.Abs(a.y)-1) < 1e-5f), Is.True);
                        perimeter += (b-a).magnitude;
                    }
                    Assert.That(perimeter, Is.EqualTo(8f).Within(1e-5f));
                }
                finally { Object.DestroyImmediate(output); }
            }
            Assert.That(CountGeometricNonManifoldEdges(body), Is.EqualTo(CountGeometricNonManifoldEdges(previousBody)));
            TestContext.WriteLine($"outside patch triangles={before}->{after}, body vertices={previousBody.vertexCount}->{body.vertexCount}, total triangles={previousBody.triangleCount/3}->{body.triangleCount/3}");
        }
        finally { Object.DestroyImmediate(mesh); Object.DestroyImmediate(cube); }
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void BodyRim_SharedRenderEdgeReusesSplitVertexAndPreservesChildren(bool shared, bool separateSubMeshes)
    {
        var data = new FragmentData(6, 6, new[] { Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity }, true, 2);
        foreach (Vector3 position in new[] { Vector3.left, Vector3.right, Vector3.up, Vector3.down })
            data.Vertices.Add(new MeshVertex(position, position + Vector3.forward * 2, Vector3.forward,
                new Vector2((position.x + 1) * .5f, (position.y + 1) * .5f), new Vector4(1,0,0,1),
                new BoneWeight { boneIndex0 = position.x > 0 ? 1 : 0, weight0 = 1 })
                { boundaryPoint = new CutBoundaryPoint() });
        int secondA = 0, secondB = 1;
        if (!shared)
        {
            secondA = 4; secondB = 5;
            for (int i = 0; i < 2; i++)
            {
                MeshVertex copy = data.Vertices[i];
                copy.normal = Vector3.right; copy.uv += Vector2.right * .25f;
                copy.tangent = new Vector4(0,1,0,-1);
                copy.boneWeight = new BoneWeight { boneIndex0 = 2, weight0 = 1 };
                data.Vertices.Add(copy);
            }
        }
        var firstProvenance = TriangleProvenance.Original(10);
        var secondProvenance = TriangleProvenance.Original(11);
        data.AddTriangle(0, 1, 2, 0, firstProvenance);
        data.AddTriangle(secondB, secondA, 3, separateSubMeshes ? 1 : 0, secondProvenance);
        data.CutVertices.Add(data.Vertices[0]); data.CutVertices.Add(data.Vertices[1]);
        data.Constraints.Add(new EdgeConstraint(0,1));
        int beforeVertices = data.Vertices.Count;
        int beforeOpen = CountGeometricOpenEdges(data);
        var context = new MeshSlicer.CageBoundaryContext();
        context.PreserveOutside(data);
        MeshVertex a = data.Vertices[0], b = data.Vertices[1];
        var point = new MeshVertex(Vector3.zero, Vector3.forward * 2, Vector3.back,
            Vector2.one * 99, default, default) { boundaryPoint = new CutBoundaryPoint(),
                boundarySource = CutVertexSource.FromEdge(a,b) };
        context.SplitEdge(a, b, point);
        Assert.That(data.Vertices.Count - beforeVertices, Is.EqualTo(shared ? 1 : 2));
        var centers = data.Vertices.FindAll(v => v.position.Equals(Vector3.zero));
        foreach (MeshVertex center in centers)
        {
            bool seam = center.normal.Equals(Vector3.right);
            Assert.That(center.slicePosition, Is.EqualTo(point.slicePosition));
            Assert.That(CutBoundaryPoint.Same(center, point), Is.True);
            Assert.That(center.uv, Is.EqualTo(new Vector2(seam ? .75f : .5f, .5f)));
            Assert.That(center.tangent, Is.EqualTo(seam ? new Vector4(0,1,0,-1) : new Vector4(1,0,0,1)));
            Assert.That(center.boneWeight.weight0, Is.EqualTo(seam ? 1 : .5f));
            if (seam) Assert.That(center.boneWeight.boneIndex0, Is.EqualTo(2));
            else Assert.That(center.boneWeight.weight1, Is.EqualTo(.5f));
        }
        // Repeated publication must not split the already replaced parent edge.
        context.SplitEdge(a, b, point);
        Assert.That(data.Vertices.Count - beforeVertices, Is.EqualTo(shared ? 1 : 2));
        var child = new MeshVertex(Vector3.left * .5f, new Vector3(-.5f,0,2), Vector3.zero,
            Vector2.zero, default, default) { boundaryPoint = new CutBoundaryPoint(),
                boundarySource = CutVertexSource.FromEdge(a, point) };
        context.SplitEdge(a, point, child);
        Assert.That(data.Vertices.Count - beforeVertices, Is.EqualTo(shared ? 2 : 4));
        Assert.That(data.triangleCount / 3, Is.EqualTo(6));
        Assert.That(CountGeometricOpenEdges(data), Is.EqualTo(beforeOpen));
        float area = 0;
        int firstCount = 0, secondCount = 0;
        for (int sm = 0; sm < data.Triangles.Length; sm++)
            for (int i = 0; i < data.Triangles[sm].Count; i += 3)
            {
                var indices = data.Triangles[sm];
                Vector3 cross = Vector3.Cross(data.Vertices[indices[i+1]].position - data.Vertices[indices[i]].position,
                    data.Vertices[indices[i+2]].position - data.Vertices[indices[i]].position);
                Assert.That(cross.z, Is.GreaterThan(0));
                area += cross.magnitude * .5f;
                int origin = data.TriangleProvenances[sm][i/3].originTriangle;
                if (origin == 10) { firstCount++; Assert.That(sm, Is.Zero); }
                else { secondCount++; Assert.That(origin, Is.EqualTo(11)); Assert.That(sm, Is.EqualTo(separateSubMeshes ? 1 : 0)); }
            }
        Assert.That(area, Is.EqualTo(2f));
        Assert.That(firstCount, Is.EqualTo(3)); Assert.That(secondCount, Is.EqualTo(3));
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void RenderEdge_SharedIntersectionReusesIndicesWithoutMergingRenderSeams(bool shared, bool throughVertex)
    {
        var mesh = new Mesh();
        try
        {
            Vector3[] points = throughVertex
                ? new[] { Vector3.left, Vector3.down, Vector3.up, Vector3.right }
                : new[] { new Vector3(-1,-1,0), new Vector3(1,-1,0), new Vector3(1,1,0), new Vector3(-1,1,0) };
            int[] sourceTriangles = throughVertex ? new[] { 0,1,2, 3,2,1 } : new[] { 0,1,2, 0,2,3 };
            var positions = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var uv = new System.Collections.Generic.List<Vector2>();
            var tangents = new System.Collections.Generic.List<Vector4>();
            var weights = new System.Collections.Generic.List<BoneWeight>();
            int count = shared ? 4 : 6;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = points[shared ? i : sourceTriangles[i]];
                bool seam = !shared && i >= 3;
                positions.Add(p);
                normals.Add(seam ? Vector3.right : Vector3.forward);
                uv.Add(new Vector2((p.x + 1) * .5f + (seam ? .25f : 0), (p.y + 1) * .5f));
                tangents.Add(seam ? new Vector4(0,1,0,-1) : new Vector4(1,0,0,1));
                weights.Add(new BoneWeight { boneIndex0 = seam ? 2 : p.y > 0 ? 1 : 0, weight0 = 1 });
            }
            mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uv); mesh.SetTangents(tangents);
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = weights.ToArray();
            mesh.triangles = shared ? sourceTriangles : new[] { 0,1,2,3,4,5 };
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            var result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.zero, Vector2.one, Vector2.zero,
                out var top, out var bottom, true);
            float totalArea = 0;
            foreach (FragmentData half in new[] { top, bottom })
            {
                var centers = half.Vertices.FindAll(v => v.position.Equals(Vector3.zero));
                Assert.That(centers.Count, Is.EqualTo(shared ? 1 : 2));
                foreach (MeshVertex center in centers)
                {
                    bool seam = center.normal.Equals(Vector3.right);
                    Assert.That(center.uv, Is.EqualTo(new Vector2(seam ? .75f : .5f, .5f)));
                    Assert.That(center.tangent, Is.EqualTo(seam ? new Vector4(0,1,0,-1) : new Vector4(1,0,0,1)));
                    if (seam) Assert.That(center.boneWeight.boneIndex0, Is.EqualTo(2));
                    else
                    {
                        Assert.That(center.boneWeight.weight0, Is.EqualTo(.5f));
                        Assert.That(center.boneWeight.weight1, Is.EqualTo(.5f));
                    }
                }
                var indices = half.Triangles[0];
                Assert.That(indices.Count / 3, Is.EqualTo(throughVertex ? 2 : 3));
                foreach (var center in centers)
                {
                    int index = half.Vertices.FindIndex(v => v.position.Equals(center.position) && v.normal.Equals(center.normal));
                    Assert.That(indices.FindAll(i => i == index).Count, shared ? Is.GreaterThanOrEqualTo(2) : Is.GreaterThan(0));
                }
                for (int i = 0; i < indices.Count; i += 3)
                {
                    Vector3 a = half.Vertices[indices[i]].position, b = half.Vertices[indices[i + 1]].position,
                        c = half.Vertices[indices[i + 2]].position;
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    Assert.That(cross.z, Is.GreaterThan(0));
                    totalArea += cross.magnitude * .5f;
                }
            }
            Assert.That(totalArea, Is.EqualTo(throughVertex ? 2f : 4f));
            Assert.That(result.Diagnostics.IntersectionCalculationFailureCount, Is.Zero);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void DeferredComponents_InvalidBranchDoesNotSuppressIndependentRegions(bool invalidFirst, bool unmarkedJunction)
    {
        var nodes = new System.Collections.Generic.List<MeshVertex>();
        foreach (Vector3 point in new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.left, Vector3.down,
                     new Vector3(3,0,0), new Vector3(4,0,0), new Vector3(3,1,0), new Vector3(2,0,0), new Vector3(3,-1,0),
                     new Vector3(6,0,0), new Vector3(7,0,0), new Vector3(6,1,0) })
            nodes.Add(new MeshVertex(point));
        var good = new System.Collections.Generic.List<EdgeConstraint> { new EdgeConstraint(0,1),
            new EdgeConstraint(1,2), new EdgeConstraint(2,0), new EdgeConstraint(0,3),
            new EdgeConstraint(3,4), new EdgeConstraint(4,0), new EdgeConstraint(10,11),
            new EdgeConstraint(11,12), new EdgeConstraint(12,10) };
        var bad = new System.Collections.Generic.List<EdgeConstraint> { new EdgeConstraint(5,6),
            new EdgeConstraint(6,7), new EdgeConstraint(7,5), new EdgeConstraint(5,8) };
        if (unmarkedJunction) { bad.Add(new EdgeConstraint(8,9)); bad.Add(new EdgeConstraint(9,5)); }
        var edges = new System.Collections.Generic.List<EdgeConstraint>();
        edges.AddRange(invalidFirst ? bad : good);
        edges.AddRange(invalidFirst ? good : bad);
        var source = new DeferredCutFace(nodes, Vector3.forward,
            TriangleProvenance.Cut(900, 0, 0, 0, FragmentSliceSide.Bottom), false);
        var output = new System.Collections.Generic.List<DeferredCutFace>();
        var diagnostics = new CutBoundaryDiagnostics(true);
        typeof(MeshSlicer).GetMethod("CollectDeferredComponents",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null,
                new object[] { nodes, edges, source, output, diagnostics, new System.Collections.Generic.HashSet<int> { 0 } });
        Assert.That(output.Count, Is.EqualTo(3));
        Assert.That(diagnostics.InvalidTopologyCount, Is.GreaterThan(0));
        foreach (var face in output)
        {
            Assert.That(face.Vertices.Count, Is.EqualTo(3));
            Assert.That(face.Vertices.Exists(v => v.position.x >= 2 && v.position.x <= 4), Is.False,
                "The invalid component must remain excluded.");
        }
        var mesh = new FragmentData(0, 0);
        mesh.DeferredCutFaces.AddRange(output);
        var caps = MeshSlicer.TriangulateDeferredCutFaces(mesh, Vector2.one, Vector2.zero);
        Assert.That(caps.GeneratedCapTriangleCount, Is.EqualTo(3));
        Assert.That(caps.TriangulationFailureCount, Is.Zero);
    }

    [TestCase(1f, false, false)]
    [TestCase(.001f, false, false)]
    [TestCase(.001f, true, false)]
    [TestCase(.001f, false, true)]
    public void SmallNormal_SourceSeamsDistinguishValidOverlappingAndDegenerateFaces(
        float size, bool overlap, bool degenerate)
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right * size, Vector3.up * size,
                Vector3.right * size, Vector3.zero,
                degenerate ? Vector3.right * size * .5f :
                    new Vector3(size, overlap ? size : -size, 0) };
            mesh.triangles = new[] { 0, 1, 2, 3, 4, 5 };
            var data = new FragmentData(mesh);
            bool expectShared = !overlap && !degenerate;
            Assert.That(CutBoundaryPoint.Same(data.Vertices[0], data.Vertices[4]), Is.EqualTo(expectShared));
            Assert.That(CutBoundaryPoint.Same(data.Vertices[1], data.Vertices[3]), Is.EqualTo(expectShared));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(1f, false)]
    [TestCase(.001f, false)]
    [TestCase(.001f, true)]
    public void SmallNormal_CapPlaneRestrictionDoesNotDisappearForSmallTriangles(float size, bool degenerate)
    {
        var data = new FragmentData(3, 3);
        var a = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint() };
        data.Vertices.Add(a);
        data.Vertices.Add(new MeshVertex(Vector3.right * size));
        data.Vertices.Add(new MeshVertex((degenerate ? Vector3.right * 2 : Vector3.up) * size));
        data.AddTriangle(0, 1, 2, data.CutFaceSubMeshIndex, TriangleProvenance.UnknownCut());
        var retained = new MeshVertex(new Vector3(0, 0, .0001f));
        Assert.That(data.CanMoveBoundaryPoint(a, retained), Is.EqualTo(degenerate));
        retained = new MeshVertex(Vector3.right * size * .25f);
        Assert.That(data.CanMoveBoundaryPoint(a, retained), Is.True);
        Assert.That(data.Vertices[0].position, Is.EqualTo(Vector3.zero), "Classification must not move geometry.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeferredCage_ClipThroughReflexVertexPreservesTouchingRegions(bool reversePlane)
    {
        var source = new FragmentData(0, 0) { BoundaryFeatures = CutBoundaryFeatures.None };
        var polygon = new System.Collections.Generic.List<MeshVertex>();
        foreach (Vector3 position in new[] { new Vector3(-2,-1,0), new Vector3(2,-1,0),
                     new Vector3(2,1,0), new Vector3(1,1,0), Vector3.zero,
                     new Vector3(-1,1,0), new Vector3(-2,1,0) })
            polygon.Add(new MeshVertex(position, Vector3.forward, Vector2.zero));
        source.DeferredCutFaces.Add(new DeferredCutFace(polygon, Vector3.forward,
            TriangleProvenance.Cut(800, 0, 0, 0, FragmentSliceSide.Bottom), false));
        var result = MeshSlicer.SliceCageWithResult(source, reversePlane ? Vector3.down : Vector3.up,
            Vector3.zero, Vector2.one, Vector2.zero, 801, 1, out var top, out var bottom, true, 0);
        FragmentData upper = reversePlane ? bottom : top, lower = reversePlane ? top : bottom;
        var upperFaces = upper.DeferredCutFaces.FindAll(f => f.Provenance.cutOperationId == 800);
        var lowerFaces = lower.DeferredCutFaces.FindAll(f => f.Provenance.cutOperationId == 800);
        Assert.That(upperFaces.Count, Is.EqualTo(2), string.Join("; ", result.Diagnostics.Details));
        Assert.That(lowerFaces.Count, Is.EqualTo(1));
        Assert.That(result.Diagnostics.InvalidTopologyCount, Is.Zero);
        float totalArea = 0;
        foreach (var faces in new[] { upperFaces, lowerFaces })
        {
            var caps = new FragmentData(0, 0);
            caps.DeferredCutFaces.AddRange(faces);
            var triangulation = MeshSlicer.TriangulateDeferredCutFaces(caps, Vector2.one, Vector2.zero);
            Assert.That(triangulation.TriangulationFailureCount, Is.Zero);
            Assert.That(triangulation.GeneratedCapTriangleCount, Is.GreaterThan(0));
            var indices = caps.Triangles[caps.CutFaceSubMeshIndex];
            float area = 0;
            for (int i = 0; i < indices.Count; i += 3)
            {
                Vector3 a = caps.CutVertices[indices[i]].slicePosition;
                Vector3 b = caps.CutVertices[indices[i + 1]].slicePosition;
                Vector3 c = caps.CutVertices[indices[i + 2]].slicePosition;
                area += Vector3.Cross(b - a, c - a).magnitude * .5f;
            }
            Assert.That(area, Is.EqualTo(faces == upperFaces ? 3f : 4f).Within(1e-6f));
            totalArea += area;
        }
        Assert.That(totalArea, Is.EqualTo(7f).Within(1e-6f));
    }

    [Test]
    public void DeferredCage_FinalTriangulationPreservesShortFirstBoundaryEdge()
    {
        var source = new FragmentData(0, 0);
        var points = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(new Vector3(1e-6f, 0, 0)),
            new MeshVertex(Vector3.right), new MeshVertex(new Vector3(1, .01f, 0)),
            new MeshVertex(new Vector3(0, .01f, 0))
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(0, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        var diagnostics = MeshSlicer.TriangulateDeferredCutFaces(source, Vector2.one, Vector2.zero);
        Assert.That(diagnostics.EarClippingSuccessCount + diagnostics.ConstrainedTriangulatorSuccessCount,
            Is.EqualTo(1));
        Assert.That(diagnostics.GeneratedCapTriangleCount, Is.EqualTo(3));
        var triangles = source.Triangles[source.CutFaceSubMeshIndex];
        float area = 0;
        var used = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < triangles.Count; i += 3)
        {
            Vector3 a = source.CutVertices[triangles[i]].slicePosition;
            Vector3 b = source.CutVertices[triangles[i + 1]].slicePosition;
            Vector3 c = source.CutVertices[triangles[i + 2]].slicePosition;
            area += Vector3.Cross(b - a, c - a).magnitude * .5f;
            used.Add(triangles[i]); used.Add(triangles[i + 1]); used.Add(triangles[i + 2]);
        }
        Assert.That(area, Is.EqualTo(.01f).Within(1e-8f));
        Assert.That(used.Count, Is.EqualTo(points.Count), "Every shared boundary vertex must remain referenced.");
    }

    [TestCase(0.00000001f)]
    [TestCase(1f)]
    [TestCase(100000000f)]
    public void PlaneNumerics_NormalScaleDoesNotChangeSideClassification(float normalScale)
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { new Vector3(-1, -0.25f, 0), new Vector3(1, -0.25f, 0), new Vector3(0, 0.25f, 0) };
            mesh.triangles = new[] { 0, 1, 2 };
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up * normalScale,
                Vector3.zero, Vector2.one, Vector2.zero, out _, out _, true);
            Assert.That(result.Diagnostics.IntersectedTriangleCount, Is.EqualTo(1));
            Assert.That(result.Diagnostics.InputCutVertexCount, Is.EqualTo(2));
            Assert.That(result.Diagnostics.InputSegmentCount, Is.EqualTo(1));
            Assert.That(result.Diagnostics.IntersectionCalculationFailureCount, Is.Zero);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void PlaneNumerics_DeferredIntervalMidpointDoesNotRoundOntoBoundary()
    {
        var source = new FragmentData(0, 0) { BoundaryFeatures = CutBoundaryFeatures.None };
        float left = 1000000.0625f, right = 1000000.125f;
        var points = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(new Vector3(left, -1, 0)), new MeshVertex(new Vector3(right, -1, 0)),
            new MeshVertex(new Vector3(right, 1, 0)), new MeshVertex(new Vector3(left, 1, 0))
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(720, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.up, Vector3.zero,
            Vector2.one, Vector2.zero, 721, 1, out FragmentData top, out FragmentData bottom, true, 0.0025f);
        Assert.That(result.Diagnostics.InvalidTopologyCount, Is.Zero);
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(bottom.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(top.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(4));
        Assert.That(bottom.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(4));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IntersectionSource_CoincidentIndependentTrianglesKeepSeparateCutPoints(bool reversed)
    {
        var mesh = new Mesh();
        try
        {
            var a = new Vector3(-1, -1, 0); var b = new Vector3(1, -1, 0); var c = Vector3.up;
            mesh.vertices = new[] { a, b, c, a, b, c };
            mesh.triangles = reversed ? new[] { 0, 1, 2, 3, 5, 4 } : new[] { 0, 1, 2, 3, 4, 5 };
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.zero,
                Vector2.one, Vector2.zero, out _, out _, true);
            Assert.That(result.Diagnostics.WeldedCutVertexCount, Is.EqualTo(4));
            Assert.That(result.Diagnostics.WeldedSegmentCount, Is.EqualTo(2));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void IntersectionSource_SubdividedEdgesKeepParentAndMissingSourcesDoNotOverrideIdentity()
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.left, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            var imported = new FragmentData(mesh);
            CutVertexSource parent = CutVertexSource.FromEdge(imported.Vertices[0], imported.Vertices[1]);
            var a = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint(), boundarySource = parent };
            var b = new MeshVertex(Vector3.right * 0.5f) { boundaryPoint = new CutBoundaryPoint(), boundarySource = parent };
            CutVertexSource child = CutVertexSource.FromEdge(a, b);
            Assert.That(child.Matches(parent), Is.True);
            Assert.That(CutVertexSource.FromVertex(a).Matches(parent), Is.True);
            var boundary = new FragmentData(0, 0);
            int original = boundary.GetOrAddCutBoundaryVertex(a, parent);
            Assert.That(boundary.GetOrAddCutBoundaryVertex(a, child), Is.EqualTo(original));
            var unknown = new MeshVertex(Vector3.zero);
            Assert.That(boundary.GetOrAddCutBoundaryVertex(unknown, default), Is.Not.EqualTo(original));
            Assert.That(CutVertexSource.SameIntersection(a, parent, b, child), Is.False,
                "A common source never overrides different actual intersection positions.");
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void IntersectionSource_RenderSeamSharesOnlyUnambiguousBoundaryEndpoints()
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, new Vector3(1, 1, 0),
                Vector3.zero, new Vector3(1, 1, 0), Vector3.up };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one,
                Vector2.one * 3, Vector2.one * 4, Vector2.up * 5 };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            Assert.That(CutBoundaryPoint.Same(source.Vertices[0], source.Vertices[3]), Is.True);
            Assert.That(CutBoundaryPoint.Same(source.Vertices[2], source.Vertices[4]), Is.True);
            Assert.That(source.Vertices[0].uv, Is.Not.EqualTo(source.Vertices[3].uv));
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.up * 0.5f,
                Vector2.one, Vector2.zero, out _, out _, true);
            Assert.That(result.Diagnostics.WeldedCutVertexCount, Is.EqualTo(3));
            Assert.That(result.Diagnostics.WeldedSegmentCount, Is.EqualTo(2));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void IntersectionSource_OnPlaneVertexPreservesItsExistingEdgeSource()
    {
        var source = new FragmentData(3, 3) { BoundaryFeatures = CutBoundaryFeatures.None };
        CutVertexSource origin = CutVertexSource.FromEdge(Vector3.left, Vector3.right);
        var endpoint = new MeshVertex(Vector3.zero) { boundaryPoint = new CutBoundaryPoint(), boundarySource = origin };
        source.Vertices.Add(endpoint);
        source.Vertices.Add(new MeshVertex(new Vector3(1, 1, 0)));
        source.Vertices.Add(new MeshVertex(new Vector3(1, -1, 0)));
        source.AddTriangle(0, 1, 2, SlicedMeshSubmesh.Default);
        MeshSlicer.Slice(source, Vector3.up, Vector3.zero, Vector2.one, Vector2.zero,
            out FragmentData top, out _);
        int index = top.CutVertices.FindIndex(v => v.position.Equals(Vector3.zero));
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        Assert.That(top.CutVertexSources[index].Matches(origin), Is.True);
    }

    [Test]
    public void DeferredBoundaryIdentity_OnPlaneAliasesUseOnePolygonVertex()
    {
        var source = new FragmentData(0, 0) { BoundaryFeatures = CutBoundaryFeatures.None };
        var points = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(new Vector3(0.000004f, 0, 0)),
            new MeshVertex(Vector3.right), new MeshVertex(Vector3.right + Vector3.up),
            new MeshVertex(Vector3.up)
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(710, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.up, Vector3.zero,
            Vector2.one, Vector2.zero, 711, 1, out FragmentData top, out FragmentData bottom, true, 0.0025f);
        Assert.That(result.Diagnostics.InvalidTopologyCount, Is.Zero);
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(top.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(4));
        Assert.That(bottom.DeferredCutFaces, Is.Empty);
        MeshSlicer.TriangulateDeferredCutFaces(top, Vector2.one, Vector2.zero);
        Assert.That(top.Triangles[top.CutFaceSubMeshIndex].Count / 3, Is.EqualTo(2));
    }

    [Test]
    public void DeferredBoundaryIdentity_InterpolatedAliasesDoNotCreateZeroLengthIntervals()
    {
        var source = new FragmentData(0, 0) { BoundaryFeatures = CutBoundaryFeatures.None };
        var points = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(new Vector3(0, -1, 0)), new MeshVertex(new Vector3(0.000004f, -1, 0)),
            new MeshVertex(new Vector3(0.000004f, 1, 0)), new MeshVertex(new Vector3(0, 1, 0))
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(712, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.up, Vector3.zero,
            Vector2.one, Vector2.zero, 713, 1, out FragmentData top, out FragmentData bottom, true, 0.0025f);
        Assert.That(result.Diagnostics.InvalidTopologyCount, Is.Zero);
        Assert.That(result.Diagnostics.InputSegmentCount, Is.Zero);
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(bottom.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(top.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(3));
        Assert.That(bottom.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(3));
    }

    [Test]
    public void DeferredBoundaryIdentity_NonAdjacentAliasesExposeBranchInSourcePolygon()
    {
        var source = new FragmentData(0, 0) { BoundaryFeatures = CutBoundaryFeatures.None };
        var points = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.one - Vector3.forward), new MeshVertex(Vector3.up),
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.left),
            new MeshVertex(Vector3.left + Vector3.down), new MeshVertex(Vector3.down)
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(714, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.forward, Vector3.zero,
            Vector2.one, Vector2.zero, 715, 1, out FragmentData top, out _, true, 0.0025f);
        Assert.That(result.Diagnostics.InvalidTopologyCount, Is.GreaterThan(0));
        Assert.That(top.DeferredCutFaces.Exists(f => f.Provenance.cutOperationId == 714), Is.False,
            "The branched source polygon must not be stored as a degree-two cycle. New caps retain their existing extraction policy.");
    }

    [Test]
    public void OnPlaneEdges_ClosedCubeEdgeTangencyDoesNotCreateCutBoundary()
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            var source = new FragmentData(cube.GetComponent<MeshFilter>().sharedMesh)
                { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source,
                new Vector3(1, 1, 0).normalized, new Vector3(0.5f, 0.5f, 0),
                Vector2.one, Vector2.zero, out FragmentData top, out FragmentData bottom, true);
            Assert.That(result.Diagnostics.InputSegmentCount, Is.Zero);
            Assert.That(result.Diagnostics.GeneratedCapTriangleCount, Is.Zero);
            Assert.That(top.triangleCount, Is.Zero);
            Assert.That(bottom.triangleCount, Is.EqualTo(source.triangleCount));
        }
        finally { Object.DestroyImmediate(cube); }
    }

    [TestCase(1, 1, false, 0)]
    [TestCase(-1, -1, false, 0)]
    [TestCase(1, -1, false, 1)]
    [TestCase(1, 1, true, 0)]
    [TestCase(-1, -1, true, 0)]
    [TestCase(1, -1, true, 1)]
    [TestCase(1, 0, false, 1)]
    [TestCase(-1, 0, false, 1)]
    public void OnPlaneEdges_DistinguishTangencyCrossingAndOpenRims(
        int firstSide, int secondSide, bool renderSeam, int expectedSegments)
    {
        var mesh = new Mesh();
        try
        {
            Vector3 a = Vector3.left, b = Vector3.right;
            Vector3 c = new Vector3(0, firstSide, 1), d = new Vector3(0, secondSide, -1);
            mesh.vertices = renderSeam ? new[] { a, b, c, b, a, d } : new[] { a, b, c, d };
            mesh.subMeshCount = renderSeam ? 2 : 1;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            if (secondSide != 0)
            {
                if (renderSeam) mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                else mesh.SetTriangles(new[] { 0, 1, 2, 1, 0, 3 }, 0);
            }
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.zero,
                Vector2.one, Vector2.zero, out FragmentData top, out FragmentData bottom, true);
            Assert.That(result.Diagnostics.InputSegmentCount, Is.EqualTo(expectedSegments));
            Assert.That(top.triangleCount + bottom.triangleCount, Is.EqualTo(secondSide == 0 ? 3 : 6),
                "Contact classification must not remove or split the source triangles.");
            Assert.That(result.Diagnostics.InvalidIndexCount, Is.Zero);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(false, 4)]
    [TestCase(true, 3)]
    public void OnPlaneEdges_KeepCoplanarOutlineAndRespectIncidentSide(bool aboveNeighbour, int expectedSegments)
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward,
                new Vector3(1, 0, 1), new Vector3(0.5f, aboveNeighbour ? 1f : -1f, 0) };
            mesh.triangles = new[] { 0, 1, 2, 1, 3, 2, 1, 0, 4 };
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.zero,
                Vector2.one, Vector2.zero, out _, out _, true);
            Assert.That(result.Diagnostics.InputSegmentCount, Is.EqualTo(expectedSegments));
            // Two coplanar triangles share the diagonal; that diagonal is never a cut edge.
            Assert.That(result.Diagnostics.WeldedSegmentCount, Is.EqualTo(expectedSegments));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void OnPlaneEdges_CoplanarPatchAcrossRenderSeamsHasOnlyItsOutline()
    {
        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward,
                Vector3.right, new Vector3(1, 0, 1), Vector3.forward };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            var source = new FragmentData(mesh) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSliceResult result = MeshSlicer.SliceWithResult(source, Vector3.up, Vector3.zero,
                Vector2.one, Vector2.zero, out _, out _, true);
            Assert.That(result.Diagnostics.InputSegmentCount, Is.EqualTo(4));
            Assert.That(result.Diagnostics.WeldedSegmentCount, Is.EqualTo(4));
            Assert.That(result.Diagnostics.BranchedComponentCount, Is.Zero);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [TestCase(1, 0)]
    [TestCase(-1, 1)]
    public void OnPlaneEdges_UseDeferredPolygonAndTriangleAdjacencyTogether(int side, int expectedSegments)
    {
        var source = new FragmentData(3, 3) { BoundaryFeatures = CutBoundaryFeatures.None };
        source.Vertices.Add(new MeshVertex(Vector3.right));
        source.Vertices.Add(new MeshVertex(Vector3.zero));
        source.Vertices.Add(new MeshVertex(new Vector3(0.5f, side, 0)));
        source.AddTriangle(0, 1, 2, SlicedMeshSubmesh.Default);
        var polygon = new System.Collections.Generic.List<MeshVertex>
        {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.right + Vector3.up), new MeshVertex(Vector3.up)
        };
        source.DeferredCutFaces.Add(new DeferredCutFace(polygon, Vector3.forward,
            TriangleProvenance.Cut(700, 0, 0, 0, -1, FragmentSliceSide.Bottom), false));
        MeshSliceResult result = MeshSlicer.SliceCageWithResult(source, Vector3.up, Vector3.zero,
            Vector2.one, Vector2.zero, 701, 1, out FragmentData top, out _, true, 0.0025f);
        Assert.That(result.Diagnostics.InputSegmentCount, Is.EqualTo(expectedSegments));
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(1));
        Assert.That(top.DeferredCutFaces[0].Vertices.Count, Is.EqualTo(4));
    }

    [Test]
    public void CutBoundaryDiagnostics_ComparisonUsesFinalMeshMetadataAndRespectsCaptureSwitch()
    {
        var disabled = new CutBoundaryDiagnosticSummary(false);
        disabled.RecordProcessingOptions(null);
        disabled.RecordFinalMeshes(null, null, 1);
        Assert.That(disabled.BuildReport("test"), Is.Null);

        var mesh = new Mesh();
        try
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 0, 2, 1 }, 1);
            var diagnostics = new CutBoundaryDiagnosticSummary(true);
            diagnostics.RecordProcessingOptions(new SliceOptions
                { cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Basic });
            diagnostics.RecordFinalMeshes(mesh, new[] { mesh }, 1);
            string report = diagnostics.BuildReport("test");
            StringAssert.Contains("mode=Basic, corrections=None", report);
            StringAssert.Contains("final body: V=3, T=2, capT=1", report);
            StringAssert.Contains("final debris[0]: V=3, T=2, capT=1", report);
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void SliceOptions_CorrectionModesAndIndividualSwitchesResolveIndependently()
    {
        var options = new SliceOptions();
        Assert.That(options.ResolvedCutBoundaryFeatures, Is.EqualTo(CutBoundaryFeatures.All));
        Assert.That(options.ResolvedCutBoundarySimplificationRatio, Is.EqualTo(0.0025f));
        options.cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Basic;
        Assert.That(options.ResolvedCutBoundaryFeatures, Is.EqualTo(CutBoundaryFeatures.None));
        options.cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Custom;
        options.enableAdditionalCutVertexWelding = false;
        Assert.That(options.ResolvedCutBoundaryFeatures,
            Is.EqualTo(CutBoundaryFeatures.All & ~CutBoundaryFeatures.AdditionalWelding));
        options.enableAdditionalCutVertexWelding = true;
        options.enableShortCutEdgeMerging = false;
        Assert.That(options.ResolvedCutBoundaryFeatures,
            Is.EqualTo(CutBoundaryFeatures.All & ~CutBoundaryFeatures.ShortEdgeMerging));
        options.enableShortCutEdgeMerging = true;
        options.enableCutBoundarySimplification = false;
        Assert.That(options.ResolvedCutBoundaryFeatures,
            Is.EqualTo(CutBoundaryFeatures.All & ~CutBoundaryFeatures.BoundarySimplification));
        options.enableCutBoundarySimplification = true;
        options.enableOpenCutBoundaryRecovery = false;
        Assert.That(options.ResolvedCutBoundaryFeatures,
            Is.EqualTo(CutBoundaryFeatures.All & ~CutBoundaryFeatures.OpenChainRecovery));
        options.cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Current;
        Assert.That(options.ResolvedCutBoundaryFeatures, Is.EqualTo(CutBoundaryFeatures.All));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WeldCutFaceVertices_AdditionalWeldingCanBeDisabled(bool enabled)
    {
        var fragment = new FragmentData(3, 0);
        fragment.AddCutFaceVertex(Vector3.zero, Vector3.forward, Vector2.zero);
        fragment.AddCutFaceVertex(Vector3.zero, Vector3.forward, Vector2.zero);
        fragment.AddCutFaceVertex(Vector3.right, Vector3.forward, Vector2.right);
        fragment.WeldCutFaceVertices(null, enabled, false);
        Assert.That(fragment.CutVertices.Count, Is.EqualTo(enabled ? 2 : 3));
        Assert.That(CutBoundaryPoint.Same(fragment.Vertices[0], fragment.Vertices[1]), Is.True,
            "Reference binding remains essential even when the additional weld pass is disabled.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WeldCutFaceVertices_ShortEdgeMergingCanBeDisabled(bool enabled)
    {
        var fragment = new FragmentData(4, 0);
        Vector3[] points = { Vector3.zero, Vector3.right * 0.000005f, Vector3.right, Vector3.up };
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 direction = i == 0 ? Vector3.forward : Vector3.up;
            fragment.AddCutFaceVertex(points[i], Vector3.forward, Vector2.zero, default,
                default, CutVertexSource.FromEdge(points[i] - direction, points[i] + direction));
            fragment.Constraints.Add(new EdgeConstraint(i, (i + 1) % points.Length));
        }
        fragment.WeldCutFaceVertices(null, false, enabled);
        Assert.That(fragment.CutVertices.Count, Is.EqualTo(enabled ? 3 : 4));
        Assert.That(fragment.Vertices[1].position,
            Is.EqualTo(enabled ? points[0] : points[1]));
    }

    [Test]
    public void DeferredCage_BasicModeKeepsSharedBoundariesAndDeferredTriangulation()
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            var planes = new System.Collections.Generic.List<Plane>();
            for (int i = 0; i < 10; i++)
            {
                float angle = i * Mathf.PI * 2f / 10f;
                var normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                planes.Add(new Plane(normal, normal * 0.35f));
            }
            planes.Add(new Plane(Vector3.up, Vector3.up * 0.35f));
            planes.Add(new Plane(Vector3.down, Vector3.down * 0.35f));
            var options = new SliceOptions { cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Basic };
            LocalFractureGeometry geometry = Fragmenter.ExtractSkinnedMeshLocalCageGeometry(
                cube.GetComponent<MeshFilter>().sharedMesh, planes, options);
            Assert.That(geometry.Succeeded, Is.True, geometry.FailureReason);
            Assert.That(geometry.InteriorCandidate.BoundaryFeatures, Is.EqualTo(CutBoundaryFeatures.None));
            Assert.That(geometry.InteriorCandidate.Triangles[geometry.InteriorCandidate.CutFaceSubMeshIndex], Is.Not.Empty);
            Assert.That(CountGeometricOpenEdges(geometry.InteriorCandidate), Is.Zero);
            Assert.That(CountGeometricOpenEdges(geometry.ReconciledBody), Is.Zero);
            foreach (FragmentData outside in geometry.PreservedBodyParts)
            {
                Assert.That(outside.BoundaryFeatures, Is.EqualTo(CutBoundaryFeatures.None));
                Assert.That(outside.Triangles[outside.CutFaceSubMeshIndex], Is.Empty);
            }
        }
        finally { Object.DestroyImmediate(cube); }
    }

    [Test]
    public void EmptyInit()
    {
        int vertexCount = 101;
        FragmentData data = new FragmentData(vertexCount, 0);

        // Verify initialization
        Assert.AreEqual(vertexCount, data.Vertices.Capacity);
        Assert.AreEqual(vertexCount, data.IndexMap.Length);
        Assert.Zero(data.Vertices.Count);
        Assert.Zero(data.CutVertices.Count);
        Assert.Zero(data.Constraints.Count);
        Assert.Zero(data.triangleCount);
        Assert.Zero(data.vertexCount);

        // Assume two submeshes for now
        Assert.AreEqual(data.Triangles.Length, 2);
    }
    
    [Test]
    public void MeshInit()
    {
        // Test mesh data
        var vertices = new Vector3[] {
            new Vector3(0, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(0, 1, 0),
            new Vector3(1, 1, 0)
        };
        var normals = new Vector3[] {
            new Vector3(-0.1f, -0.1f, 1).normalized,
            new Vector3(0.1f, -0.1f, 1).normalized,
            new Vector3(-0.1f, 0.1f, 1).normalized,
            new Vector3(0.1f, 0.1f, 1).normalized
        };
        var uv = new Vector2[] {
            new Vector3(0, 0),
            new Vector3(1, 0),
            new Vector3(0, 1),
            new Vector3(1, 1)
        };
        var triangles = new int[] { 0, 2, 1, 1, 2, 3 };
        
        // Setup the test mesh
        Mesh mesh = new Mesh();
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.normals = normals;
        mesh.uv = uv;
        
        // Generate the sliced mesh data from the mesh
        FragmentData meshData = new FragmentData(mesh);

        // Verify sliced mesh data was initialized properly

        // Check vertex data
        Assert.AreEqual(mesh.vertexCount, meshData.Vertices.Count);
        for(int i = 0; i < meshData.Vertices.Count; i++)
        {
            var vertex = meshData.Vertices[i];
            Assert.AreEqual(vertices[i], vertex.position);
            Assert.AreEqual(normals[i], vertex.normal);
            Assert.AreEqual(uv[i], vertex.uv);
        }

        // Check triangle data
        Assert.AreEqual(mesh.triangles.Length, meshData.Triangles[0].Count);
        // Assume two submeshes for now
        Assert.AreEqual(2, meshData.Triangles.Length);

        //GameCapstoneDesign
        Assert.AreEqual(mesh.triangles.Length / 3, meshData.TriangleProvenances[0].Count);
        for (int triangleIndex = 0; triangleIndex < meshData.TriangleProvenances[0].Count; triangleIndex++)
        {
            TriangleProvenance provenance = meshData.TriangleProvenances[0][triangleIndex];
            Assert.AreEqual(FragmentSurfaceType.OriginalSurface, provenance.surfaceType);
            Assert.AreEqual(triangleIndex, provenance.originTriangle);
        }

        Assert.Zero(meshData.CutVertices.Count);
        Assert.Zero(meshData.Constraints.Count);
        Assert.AreEqual(mesh.vertexCount, meshData.IndexMap.Length);
    }

    //GameCapstoneDesign
    [Test]
    public void MeshInitPreservesEveryOriginalSubMeshAndAppendsOneCutSlot()
    {
        Mesh mesh = CreateThreeSubMeshTriangleMesh();

        try
        {
            FragmentData data = new FragmentData(mesh);
            Mesh rebuilt = data.ToMesh();

            try
            {
                Assert.That(data.OriginalSubMeshCount, Is.EqualTo(3));
                Assert.That(data.CutFaceSubMeshIndex, Is.EqualTo(3));
                Assert.That(data.Triangles.Length, Is.EqualTo(4));
                Assert.That(data.Triangles[0], Is.EqualTo(mesh.GetTriangles(0)));
                Assert.That(data.Triangles[1], Is.EqualTo(mesh.GetTriangles(1)));
                Assert.That(data.Triangles[2], Is.EqualTo(mesh.GetTriangles(2)));
                Assert.That(data.Triangles[3], Is.Empty);

                Assert.That(rebuilt.subMeshCount, Is.EqualTo(4));
                Assert.That(rebuilt.GetTriangles(0), Is.EqualTo(mesh.GetTriangles(0)));
                Assert.That(rebuilt.GetTriangles(1), Is.EqualTo(mesh.GetTriangles(1)));
                Assert.That(rebuilt.GetTriangles(2), Is.EqualTo(mesh.GetTriangles(2)));
                Assert.That(rebuilt.GetTriangles(3), Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(rebuilt);
            }
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void MeshInitNormalizesPreviousCutSlotsIntoOneDedicatedSlot()
    {
        Mesh mesh = CreateThreeSubMeshTriangleMesh();
        mesh.subMeshCount = 5;
        mesh.SetTriangles(new[] { 0, 1, 2 }, 3);
        mesh.SetTriangles(new[] { 3, 4, 5 }, 4);

        try
        {
            FragmentData data = new FragmentData(mesh, 3);

            Assert.That(data.OriginalSubMeshCount, Is.EqualTo(3));
            Assert.That(data.Triangles.Length, Is.EqualTo(4));
            Assert.That(data.Triangles[data.CutFaceSubMeshIndex],
                Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5 }));
            Assert.That(data.TriangleProvenances[data.CutFaceSubMeshIndex],
                Has.All.Matches<TriangleProvenance>(provenance =>
                    provenance.surfaceType == FragmentSurfaceType.CutSurface));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void SliceProcessesAllOriginalSubMeshesWithoutChangingTheirSlots()
    {
        var mesh = new Mesh();
        mesh.vertices = new[]
        {
            new Vector3(1f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, 0f, 1f),
            new Vector3(-1f, 0f, 0f), new Vector3(-1f, 0f, 1f), new Vector3(-1f, 1f, 0f)
        };
        mesh.normals = new[]
        {
            Vector3.right, Vector3.right, Vector3.right,
            Vector3.left, Vector3.left, Vector3.left
        };
        mesh.uv = new[]
        {
            Vector2.zero, Vector2.up, Vector2.right,
            Vector2.zero, Vector2.right, Vector2.up
        };
        mesh.subMeshCount = 2;
        mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
        mesh.SetTriangles(new[] { 3, 4, 5 }, 1);

        try
        {
            MeshSlicer.Slice(
                new FragmentData(mesh),
                Vector3.right,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                out FragmentData top,
                out FragmentData bottom);

            Assert.That(top.OriginalSubMeshCount, Is.EqualTo(2));
            Assert.That(top.Triangles.Length, Is.EqualTo(3));
            Assert.That(top.Triangles[0].Count, Is.EqualTo(3));
            Assert.That(top.Triangles[1], Is.Empty);
            Assert.That(bottom.Triangles[0], Is.Empty);
            Assert.That(bottom.Triangles[1].Count, Is.EqualTo(3));
            Assert.That(top.Triangles[top.CutFaceSubMeshIndex], Is.Empty);
            Assert.That(bottom.Triangles[bottom.CutFaceSubMeshIndex], Is.Empty);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void MeshInitStoresSkinningData()
    {
        Mesh mesh = new Mesh();
        mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
        mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };

        BoneWeight[] boneWeights =
        {
            new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            new BoneWeight { boneIndex0 = 1, weight0 = 1f },
            new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f }
        };
        Matrix4x4[] bindPoses = { Matrix4x4.identity, Matrix4x4.Translate(Vector3.left) };
        mesh.boneWeights = boneWeights;
        mesh.bindposes = bindPoses;

        FragmentData meshData = new FragmentData(mesh);

        Assert.AreEqual(bindPoses, meshData.BindPoses);
        for (int i = 0; i < boneWeights.Length; i++)
        {
            Assert.AreEqual(boneWeights[i], meshData.Vertices[i].boneWeight);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void ToMeshPreservesSkinningData()
    {
        Matrix4x4[] bindPoses = { Matrix4x4.identity };
        FragmentData meshData = new FragmentData(3, 3, bindPoses);
        BoneWeight boneWeight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };

        meshData.AddMappedVertex(new MeshVertex(Vector3.zero, Vector3.forward, Vector2.zero, boneWeight), 0);
        meshData.AddMappedVertex(new MeshVertex(Vector3.right, Vector3.forward, Vector2.right, boneWeight), 1);
        meshData.AddMappedVertex(new MeshVertex(Vector3.up, Vector3.forward, Vector2.up, boneWeight), 2);
        meshData.AddTriangle(0, 1, 2, SlicedMeshSubmesh.Default);

        Mesh mesh = meshData.ToMesh();

        Assert.AreEqual(bindPoses, mesh.bindposes);
        Assert.AreEqual(3, mesh.boneWeights.Length);
        Assert.AreEqual(boneWeight, mesh.boneWeights[0]);
        Assert.AreEqual(boneWeight, mesh.boneWeights[1]);
        Assert.AreEqual(boneWeight, mesh.boneWeights[2]);
    }

    //GameCapstoneDesign
    [Test]
    public void SliceInterpolatesBoneWeightsForCutVertices()
    {
        Mesh mesh = new Mesh();
        mesh.vertices = new[]
        {
            new Vector3(-1f, -1f, 0f),
            new Vector3(1f, -1f, 0f),
            new Vector3(1f, 1f, 0f),
            new Vector3(-1f, 1f, 0f)
        };
        mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
        mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.boneWeights = new[]
        {
            new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            new BoneWeight { boneIndex0 = 1, weight0 = 1f },
            new BoneWeight { boneIndex0 = 2, weight0 = 1f },
            new BoneWeight { boneIndex0 = 3, weight0 = 1f }
        };
        mesh.bindposes = new[]
        {
            Matrix4x4.identity,
            Matrix4x4.identity,
            Matrix4x4.identity,
            Matrix4x4.identity
        };

        try
        {
            FragmentData source = new FragmentData(mesh);
            MeshSlicer.Slice(
                source,
                Vector3.right,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                out FragmentData topSlice,
                out FragmentData bottomSlice);

            Assert.That(topSlice.CutVertices.Count, Is.EqualTo(3));
            Assert.That(bottomSlice.CutVertices.Count, Is.GreaterThanOrEqualTo(3));

            MeshVertex lowerCutVertex = topSlice.CutVertices.Find(vertex =>
                Vector3.Distance(vertex.position, new Vector3(0f, -1f, 0f)) < 0.0001f);
            MeshVertex middleCutVertex = topSlice.CutVertices.Find(vertex =>
                Vector3.Distance(vertex.position, Vector3.zero) < 0.0001f);
            MeshVertex upperCutVertex = topSlice.CutVertices.Find(vertex =>
                Vector3.Distance(vertex.position, new Vector3(0f, 1f, 0f)) < 0.0001f);

            AssertBoneWeights(lowerCutVertex.boneWeight, 0, 1);
            AssertBoneWeights(middleCutVertex.boneWeight, 0, 2);
            AssertBoneWeights(upperCutVertex.boneWeight, 2, 3);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void SliceTracksOriginalAndPairedCutSurfaceProvenance()
    {
        Mesh mesh = new Mesh();
        mesh.vertices = new[]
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
        mesh.normals = new[]
        {
            Vector3.back, Vector3.back, Vector3.back, Vector3.back,
            Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward
        };
        mesh.uv = new[]
        {
            Vector2.zero, Vector2.right, Vector2.one, Vector2.up,
            Vector2.zero, Vector2.right, Vector2.one, Vector2.up
        };
        mesh.triangles = new[]
        {
            0, 2, 1, 0, 3, 2,
            4, 5, 6, 4, 6, 7,
            0, 4, 7, 0, 7, 3,
            1, 2, 6, 1, 6, 5,
            0, 1, 5, 0, 5, 4,
            3, 7, 6, 3, 6, 2
        };

        try
        {
            FragmentData source = new FragmentData(mesh);
            MeshSlicer.Slice(
                source,
                Vector3.right,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                7,
                3,
                11,
                out FragmentData topSlice,
                out FragmentData bottomSlice);

            Assert.That(topSlice.TriangleProvenances[0], Has.All.Matches<TriangleProvenance>(
                provenance => provenance.surfaceType == FragmentSurfaceType.OriginalSurface));
            Assert.That(bottomSlice.TriangleProvenances[0], Has.All.Matches<TriangleProvenance>(
                provenance => provenance.surfaceType == FragmentSurfaceType.OriginalSurface));

            AssertTrackedCutFaces(topSlice, FragmentSliceSide.Top);
            AssertTrackedCutFaces(bottomSlice, FragmentSliceSide.Bottom);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }

        void AssertTrackedCutFaces(FragmentData data, FragmentSliceSide expectedSide)
        {
            Assert.That(data.TriangleProvenances[1].Count, Is.GreaterThan(0));
            foreach (TriangleProvenance provenance in data.TriangleProvenances[1])
            {
                Assert.That(provenance.surfaceType, Is.EqualTo(FragmentSurfaceType.CutSurface));
                Assert.That(provenance.cutOperationId, Is.EqualTo(7));
                Assert.That(provenance.cagePlaneId, Is.EqualTo(3));
                Assert.That(provenance.boundaryPairId, Is.EqualTo(11));
                Assert.That(provenance.boundaryLoopId, Is.GreaterThanOrEqualTo(0));
                Assert.That(provenance.boundaryFaceId, Is.GreaterThanOrEqualTo(0));
                Assert.That(provenance.sliceSide, Is.EqualTo(expectedSide));
            }
        }
    }

    //GameCapstoneDesign
    private static void AssertBoneWeights(BoneWeight boneWeight, int firstBoneIndex, int secondBoneIndex)
    {
        Assert.That(boneWeight.boneIndex0, Is.EqualTo(firstBoneIndex));
        Assert.That(boneWeight.weight0, Is.EqualTo(0.5f).Within(0.0001f));
        Assert.That(boneWeight.boneIndex1, Is.EqualTo(secondBoneIndex));
        Assert.That(boneWeight.weight1, Is.EqualTo(0.5f).Within(0.0001f));
        Assert.That(boneWeight.weight0 + boneWeight.weight1 + boneWeight.weight2 + boneWeight.weight3,
            Is.EqualTo(1f).Within(0.0001f));
    }

    //GameCapstoneDesign
    private static Mesh CreateThreeSubMeshTriangleMesh()
    {
        var mesh = new Mesh();
        mesh.vertices = new[]
        {
            new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
            new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 1f), new Vector3(0f, 1f, 1f),
            new Vector3(0f, 0f, 2f), new Vector3(1f, 0f, 2f), new Vector3(0f, 1f, 2f)
        };
        mesh.normals = new[]
        {
            Vector3.forward, Vector3.forward, Vector3.forward,
            Vector3.forward, Vector3.forward, Vector3.forward,
            Vector3.forward, Vector3.forward, Vector3.forward
        };
        mesh.uv = new[]
        {
            Vector2.zero, Vector2.right, Vector2.up,
            Vector2.zero, Vector2.right, Vector2.up,
            Vector2.zero, Vector2.right, Vector2.up
        };
        mesh.subMeshCount = 3;
        mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
        mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
        mesh.SetTriangles(new[] { 6, 7, 8 }, 2);
        return mesh;
    }

    [Test]
    public void AddCutFaceVertex()
    {
        int vertexCount = 10;
        var meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                new Vector3(i + 4, i + 5, i + 6),
                new Vector2(i + 7, i + 8)
            );
        }

        // Vertex add to both main vertex data and cut-face vertex data
        Assert.AreEqual(vertexCount, meshData.Vertices.Count);
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);

                // Index map should be updated as well
        for (int i = 0; i < vertexCount; i++)
        {
            Assert.AreEqual(new Vector3(i + 1, i + 2, i + 3), meshData.Vertices[i].position);
            Assert.AreEqual(new Vector3(i + 4, i + 5, i + 6), meshData.Vertices[i].normal);
            Assert.AreEqual(new Vector2(i + 7, i + 8), meshData.Vertices[i].uv); 
            Assert.AreEqual(new Vector3(i + 1, i + 2, i + 3), meshData.CutVertices[i].position);
            Assert.AreEqual(new Vector3(i + 4, i + 5, i + 6), meshData.CutVertices[i].normal);
            Assert.AreEqual(new Vector2(i + 7, i + 8), meshData.CutVertices[i].uv); 
        }
    }

    [Test]
    public void AddMappedVertex()
    {
        int vertexCount = 10;
        var meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            MeshVertex vertex = new MeshVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                new Vector3(i + 4, i + 5, i + 6),
                new Vector2(i + 7, i + 8));

            meshData.AddMappedVertex(vertex, i);
        }
            
        // Vertex added only to main vertex data
        Assert.AreEqual(vertexCount, meshData.Vertices.Count);
        Assert.AreEqual(0, meshData.CutVertices.Count);

        // Index map should be updated as well
        for (int i = 0; i < vertexCount; i++)
        {
            Assert.AreEqual(new Vector3(i + 1, i + 2, i + 3), meshData.Vertices[i].position);
            Assert.AreEqual(new Vector3(i + 4, i + 5, i + 6), meshData.Vertices[i].normal);
            Assert.AreEqual(new Vector2(i + 7, i + 8), meshData.Vertices[i].uv); 
            Assert.AreEqual(i, meshData.IndexMap[i]);
        }
    }

    [Test]
    public void AddTriangle()
    {
        FragmentData meshData = new FragmentData(0, 0);

        int v1 = 1;
        int v2 = 2;
        int v3 = 3;

        meshData.AddTriangle(v1, v2, v3, SlicedMeshSubmesh.Default);

        Assert.AreEqual(3, meshData.Triangles[(int)SlicedMeshSubmesh.Default].Count);
        Assert.AreEqual(v1, meshData.Triangles[(int)SlicedMeshSubmesh.Default][0]);
        Assert.AreEqual(v2, meshData.Triangles[(int)SlicedMeshSubmesh.Default][1]);
        Assert.AreEqual(v3, meshData.Triangles[(int)SlicedMeshSubmesh.Default][2]);
    }

    [Test]
    public void AddMappedTriangle()
    {
        int vertexCount = 46;
        FragmentData meshData = new FragmentData(vertexCount, 0);
     
        // Indices of the vertices in the original mesh (arbitary indices)
        int v1 = 11;
        int v2 = 23;
        int v3 = 45;

        // First, add the vertx data. v1, v2, v3 will be mapped to the indices
        // 0, 1, 2 (respectively) since that is the order they are added
        meshData.AddMappedVertex(new MeshVertex(Vector3.zero), v1);
        int v1Mapped = meshData.vertexCount - 1;
        meshData.AddMappedVertex(new MeshVertex(Vector3.zero), v2);
        int v2Mapped = meshData.vertexCount - 1;
        meshData.AddMappedVertex(new MeshVertex(Vector3.zero), v3);
        int v3Mapped = meshData.vertexCount - 1;

        // Add the triangle, but map v1, v2, v3 to the indices for the sliced mesh
        meshData.AddMappedTriangle(v1, v2, v3, SlicedMeshSubmesh.Default);

        Assert.AreEqual(3, meshData.Triangles[(int)SlicedMeshSubmesh.Default].Count);
        Assert.AreEqual(v1Mapped, meshData.Triangles[(int)SlicedMeshSubmesh.Default][0]);
        Assert.AreEqual(v2Mapped, meshData.Triangles[(int)SlicedMeshSubmesh.Default][1]);
        Assert.AreEqual(v3Mapped, meshData.Triangles[(int)SlicedMeshSubmesh.Default][2]);
    }

    [Test]
    public void WeldCutFaceVertices_AllVerticesUnique()
    {
        int vertexCount = 10;
        FragmentData meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                Vector3.zero,
                Vector2.zero
            );
        }

        // Verify vertex count prior to weld
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);

        meshData.WeldCutFaceVertices();

        // # of cut vertices should remain unchanged after weld
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);
    }

    [Test]
    public void WeldCutFaceVertices_OneDuplicateVertex()
    {
        int vertexCount = 10;
        FragmentData meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                Vector3.zero,
                Vector2.zero
            );
        }

        // Duplicate one of the vertices
        meshData.CutVertices[vertexCount - 1] = meshData.CutVertices[0];

        // Verify vertex count prior to weld
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);

        meshData.WeldCutFaceVertices();

        // Expect two vertices welded, so final count is one less vertex
        Assert.AreEqual(vertexCount - 1, meshData.CutVertices.Count);
    }

    [Test]
    public void WeldCutFaceVertices_GreaterThanEpsilon()
    {
        int vertexCount = 10;
        FragmentData meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                Vector3.zero,
                Vector2.zero
            );
        }

        var magnitude = meshData.CutVertices[0].position.magnitude;

        // According to Unity documentation, == comparison between two vectors
        // returns true if their magnitude is less than 1E-5. We make two vertices 
        // differ by slightly larger than this amount so that they are not welded together.
        meshData.CutVertices[vertexCount - 1] = new MeshVertex(
            (magnitude + 1.1E-5f) * meshData.CutVertices[0].position.normalized,
            Vector3.zero,
            Vector2.zero
        );

        // Verify vertex count prior to weld
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);

        meshData.WeldCutFaceVertices();

        // Expect same vertex count since no vertices welded
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);
    }
    
    [Test]
    public void WeldCutFaceVertices_LessThanEpsilon()
    {
        int vertexCount = 10;
        FragmentData meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                Vector3.zero,
                Vector2.zero
            );
        }

        var magnitude = meshData.CutVertices[0].position.magnitude;

        // According to Unity documentation, == comparison between two vectors
        // returns true if their magnitude is less than 1E-5. We make two vertices 
        // differ by slightly less than this amount so that they are welded together.
        meshData.CutVertices[vertexCount - 1] = new MeshVertex(
            (magnitude + 0.9E-5f) * meshData.CutVertices[0].position.normalized,
            Vector3.zero,
            Vector2.zero
        );

        // Verify vertex count prior to weld
        Assert.AreEqual(vertexCount, meshData.CutVertices.Count);

        meshData.WeldCutFaceVertices();

        // Expect two vertices welded, so final count is one less vertex
        Assert.AreEqual(vertexCount - 1, meshData.CutVertices.Count);
    }

    [Test]
    public void WeldCutFaceVertices_DoesNotJoinDifferentSourcePositionsInTheSamePose()
    {
        // Pose coincidence alone cannot establish shared geometry when source
        // positions differ and neither intersection has usable provenance.
        FragmentData meshData = new FragmentData(2, 0);
        Vector3 sharedSlicePosition = new Vector3(0.25f, 0.5f, -0.75f);
        meshData.AddCutFaceVertex(
            Vector3.zero,
            sharedSlicePosition,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            default);
        meshData.AddCutFaceVertex(
            Vector3.one * 10f,
            sharedSlicePosition,
            Vector3.down,
            Vector2.one,
            default,
            default,
            default);

        meshData.WeldCutFaceVertices();

        Assert.AreEqual(2, meshData.CutVertices.Count);
        Assert.AreEqual(sharedSlicePosition, meshData.CutVertices[0].slicePosition);
    }
        
    [Test]
    public void WeldCutFaceVertices_SameSourceDoesNotOverrideDistinctIntersectionPositions()
    {
        FragmentData meshData = new FragmentData(2, 0);
        CutVertexSource source = CutVertexSource.FromEdge(Vector3.zero, Vector3.right);
        meshData.AddCutFaceVertex(
            Vector3.zero,
            Vector3.zero,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            source);
        meshData.AddCutFaceVertex(
            Vector3.right * 0.001f,
            Vector3.right * 0.001f,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            source);

        meshData.WeldCutFaceVertices();

        Assert.AreEqual(2, meshData.CutVertices.Count);
    }

    [Test]
    public void WeldCutFaceVertices_DifferentValidSourcesDoNotMergeByPositionAlone()
    {
        FragmentData meshData = new FragmentData(2, 0);
        Vector3 sharedSlicePosition = new Vector3(0.25f, 0.5f, -0.75f);
        meshData.AddCutFaceVertex(
            Vector3.zero,
            sharedSlicePosition,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.zero, Vector3.right));
        meshData.AddCutFaceVertex(
            Vector3.one,
            sharedSlicePosition,
            Vector3.down,
            Vector2.one,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.up, Vector3.forward));

        meshData.WeldCutFaceVertices();

        Assert.AreEqual(2, meshData.CutVertices.Count);
    }

    [Test]
    public void WeldCutFaceVertices_NearParallelSourcesKeepDistinctIntersections()
    {
        var data = new FragmentData(2, 0);
        var a = new Vector3(0, -0.00002f, 0);
        var b = new Vector3(1, 0.00002f, 0);
        var c = a + Vector3.down * 0.000009f;
        var d = b + Vector3.down * 0.000009f;
        Assert.That(CutVertexSource.FromEdge(a, b).Matches(CutVertexSource.FromEdge(c, d)), Is.True);
        data.AddCutFaceVertex(new Vector3(.5f, 0, 0), new Vector3(.5f, 0, 0),
            Vector3.forward, Vector2.zero, default, default, CutVertexSource.FromEdge(a, b));
        data.AddCutFaceVertex(new Vector3(.725f, 0, 0), new Vector3(.725f, 0, 0),
            Vector3.forward, Vector2.zero, default, default, CutVertexSource.FromEdge(c, d));
        data.WeldCutFaceVertices();
        Assert.That(data.CutVertices.Count, Is.EqualTo(2));
        Assert.That(data.Vertices[1].position.x, Is.EqualTo(.725f));
    }

    [Test]
    public void WeldCutFaceVertices_BoundsShortChainAndUpdatesItsRepresentations()
    {
        var data = new FragmentData(7, 3);
        var points = new[] { Vector3.zero, new Vector3(.000006f,0,0), new Vector3(.000012f,0,0),
            new Vector3(.000018f,0,0), Vector3.right, Vector3.one, Vector3.up };
        points[5] = new Vector3(1,1,0);
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 axis = new Vector3(Mathf.Cos(i), Mathf.Sin(i), 1).normalized;
            data.AddCutFaceVertex(points[i], points[i], Vector3.forward, Vector2.zero,
                default, default, CutVertexSource.FromEdge(points[i] - axis, points[i] + axis));
            data.Constraints.Add(new EdgeConstraint(i, (i + 1) % points.Length));
        }
        var face = new DeferredCutFace(new System.Collections.Generic.List<MeshVertex>(data.CutVertices),
            Vector3.forward, TriangleProvenance.UnknownCut(), false);
        data.DeferredCutFaces.Add(face);
        data.AddTriangle(0, 1, 6, SlicedMeshSubmesh.Default);
        data.WeldCutFaceVertices();
        Assert.That(data.CutVertices.Count, Is.GreaterThanOrEqualTo(5));
        Assert.That(data.Constraints.Count, Is.EqualTo(data.CutVertices.Count));
        Assert.That(data.DeferredCutFaces.Count, Is.EqualTo(1));
        foreach (MeshVertex vertex in face.Vertices)
            Assert.That(data.CutVertices.Exists(v => v.slicePosition.Equals(vertex.slicePosition)), Is.True);
        Assert.That(data.Vertices[0].position, Is.EqualTo(data.Vertices[1].position));
        Assert.That(data.Triangles[0], Is.Empty);

        var triangle = new FragmentData(3, 0);
        var corners = new[] { Vector3.zero, Vector3.right * .000006f, Vector3.up * .000006f };
        var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
        for (int i = 0; i < 3; i++)
        {
            triangle.AddCutFaceVertex(corners[i], corners[i], Vector3.forward, Vector2.zero,
                default, default, CutVertexSource.FromEdge(corners[i]-axes[i], corners[i]+axes[i]));
            triangle.Constraints.Add(new EdgeConstraint(i,(i+1)%3));
        }
        triangle.WeldCutFaceVertices();
        Assert.That(triangle.CutVertices.Count, Is.EqualTo(3));
        Assert.That(triangle.Constraints.Count, Is.EqualTo(3));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SimplifyConnectedCutBoundary_PreservesIncidentPlanesAndIndependentFaces(bool protectBothEnds)
    {
        var data = new FragmentData(5, 0);
        var points = new[] { Vector3.zero, new Vector3(.001f,0,0), Vector3.right,
            new Vector3(1,1,0), Vector3.up };
        for (int i = 0; i < points.Length; i++)
        {
            data.AddCutFaceVertex(points[i], points[i], Vector3.forward, Vector2.zero, default, default,
                CutVertexSource.FromEdge(points[i] - Vector3.forward, points[i] + Vector3.forward));
            data.Constraints.Add(new EdgeConstraint(i, (i+1)%points.Length));
        }
        var prior = new DeferredCutFace(new System.Collections.Generic.List<MeshVertex> {
            data.CutVertices[1], new MeshVertex(new Vector3(.001f,0,1)),
            new MeshVertex(new Vector3(.001f,1,0)) }, Vector3.right, TriangleProvenance.UnknownCut(), false);
        data.DeferredCutFaces.Add(prior);
        if (protectBothEnds)
            data.DeferredCutFaces.Add(new DeferredCutFace(new System.Collections.Generic.List<MeshVertex> {
                data.CutVertices[0], new MeshVertex(Vector3.forward), new MeshVertex(Vector3.up) },
                Vector3.right, TriangleProvenance.UnknownCut(), false));
        // Same position, but no shared edge source or identity with the cut point.
        var independent = new DeferredCutFace(new System.Collections.Generic.List<MeshVertex> {
            new MeshVertex(points[1]), new MeshVertex(new Vector3(2,0,0)), new MeshVertex(new Vector3(2,1,0)) },
            Vector3.forward, TriangleProvenance.UnknownCut(), false);
        data.DeferredCutFaces.Add(independent);
        data.SimplifyConnectedCutBoundary(null, .0025f);
        Assert.That(data.CutVertices.Count, Is.EqualTo(protectBothEnds ? 5 : 4));
        foreach (MeshVertex vertex in prior.Vertices)
            Assert.That(vertex.slicePosition.x, Is.EqualTo(.001f).Within(1e-7f));
        Assert.That(independent.Vertices[0].slicePosition, Is.EqualTo(points[1]));
    }

    //GameCapstoneDesign
    [Test]
    public void WeldCutFaceVertices_MergesSharedOriginalSurfaceAndPriorCapEndpoint()
    {
        FragmentData meshData = new FragmentData(4, 0);
        Vector3 sharedSlicePosition = new Vector3(0.5f, -0.08f, -0.18f);
        meshData.AddCutFaceVertex(
            Vector3.zero,
            sharedSlicePosition,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.zero, Vector3.right));
        meshData.AddCutFaceVertex(
            Vector3.left,
            Vector3.left,
            Vector3.up,
            Vector2.zero,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.left, Vector3.up));
        meshData.AddCutFaceVertex(
            Vector3.zero,
            sharedSlicePosition,
            Vector3.down,
            Vector2.one,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.left, Vector3.right * 2f));
        meshData.AddCutFaceVertex(
            Vector3.right,
            Vector3.right,
            Vector3.down,
            Vector2.one,
            default,
            default,
            CutVertexSource.FromEdge(Vector3.right, Vector3.back));
        meshData.Constraints.Add(EdgeConstraint.FromSource(0, 1, 0, 0, 1));
        meshData.Constraints.Add(EdgeConstraint.FromSource(
            2, 3, meshData.CutFaceSubMeshIndex, 0, 1));

        meshData.WeldCutFaceVertices();

        Assert.AreEqual(3, meshData.CutVertices.Count);
        Assert.That(meshData.Constraints[0].v1,
            Is.EqualTo(meshData.Constraints[1].v1));
    }

    //GameCapstoneDesign
    [Test]
    public void WeldCutFaceVertices_CollapsesNearZeroConstraintAfterSourceRepresentativesAreChosen()
    {
        FragmentData meshData = new FragmentData(6, 0);
        Vector3 first = Vector3.zero;
        Vector3 second = new Vector3(0.000004f, 0f, 0f);
        CutVertexSource firstSource =
            CutVertexSource.FromEdge(Vector3.left, Vector3.right);
        CutVertexSource secondSource =
            CutVertexSource.FromEdge(Vector3.down, Vector3.up);
        meshData.AddCutFaceVertex(
            first, first, Vector3.up, Vector2.zero, default, default,
            firstSource);
        meshData.AddCutFaceVertex(
            second, second, Vector3.up, Vector2.zero, default, default,
            secondSource);
        // These are the actual edge endpoints. They first map to the two source
        // representatives above, so the near-zero relation must be applied to
        // the representatives after the ordinary source-aware pass.
        meshData.AddCutFaceVertex(
            first, first, Vector3.down, Vector2.one, default, default,
            firstSource);
        meshData.AddCutFaceVertex(
            second, second, Vector3.down, Vector2.one, default, default,
            secondSource);
        meshData.AddCutFaceVertex(
            new Vector3(0.000004f, 0.000004f, 0f),
            new Vector3(0.000004f, 0.000004f, 0f),
            Vector3.up, Vector2.zero, default, default,
            CutVertexSource.FromEdge(Vector3.forward, Vector3.back));

        meshData.Constraints.Add(EdgeConstraint.FromSource(2, 3, 0, 0, 3));

        CutFaceWeldResult result = meshData.WeldCutFaceVertices();

        Assert.That(meshData.CutVertices.Count, Is.EqualTo(2),
            "Only the endpoints explicitly connected by the near-zero constraint should merge.");
        Assert.That(meshData.Constraints, Is.Empty);
        Assert.That(result.RemovedDegenerateEdges, Is.EqualTo(1));
    }

    //GameCapstoneDesign
    [Test]
    public void SimplifyConnectedCutBoundary_CollapsesShortEdgeOnBothSurfaceHalves()
    {
        var top = new FragmentData(5, 3);
        var bottom = new FragmentData(5, 3);
        Vector3[] points =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0.001f, 0f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(1f, 1f, 0f),
            new Vector3(0f, 1f, 0f)
        };

        for (int i = 0; i < points.Length; i++)
        {
            CutVertexSource source = CutVertexSource.FromEdge(
                points[i] + Vector3.back,
                points[i] + Vector3.forward);
            top.AddCutFaceVertex(
                points[i], points[i], Vector3.forward, Vector2.zero,
                default, default, source);
            bottom.AddCutFaceVertex(
                points[i], points[i], Vector3.back, Vector2.zero,
                default, default, source);
            top.Constraints.Add(new EdgeConstraint(i, (i + 1) % points.Length));
        }

        top.AddTriangle(0, 1, 2, SlicedMeshSubmesh.Default);
        bottom.AddTriangle(0, 2, 1, SlicedMeshSubmesh.Default);

        CutFaceWeldResult result = top.SimplifyConnectedCutBoundary(bottom, 0.0025f);

        Assert.That(top.CutVertices.Count, Is.EqualTo(4));
        Assert.That(top.Constraints.Count, Is.EqualTo(4));
        Assert.That(result.RemovedDegenerateEdges, Is.EqualTo(1));
        Assert.That(top.Vertices[1].slicePosition, Is.EqualTo(top.Vertices[0].slicePosition));
        Assert.That(bottom.Vertices[1].slicePosition, Is.EqualTo(bottom.Vertices[0].slicePosition));
        Assert.That(top.Triangles[0], Is.Empty);
        Assert.That(bottom.Triangles[0], Is.Empty);
        Assert.That(top.TriangleProvenances[0], Is.Empty);
        Assert.That(bottom.TriangleProvenances[0], Is.Empty);
    }

    //GameCapstoneDesign
    [Test]
    public void SequentialSlice_ClosedCubeDoesNotRecoverSurfaceCapJunctions()
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh mesh = cube.GetComponent<MeshFilter>().sharedMesh;

        try
        {
            var input = new FragmentData(mesh);
            Vector3 firstNormal = new Vector3(0.37f, 0.21f, 0.905f).normalized;
            MeshSliceResult first = MeshSlicer.SliceWithResult(
                input,
                firstNormal,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                100,
                0,
                0,
                out _,
                out FragmentData retained,
                true);

            Vector3 secondNormal = new Vector3(
                -0.4226442f,
                -0.6542734f,
                -0.62713486f).normalized;
            Vector3 secondOrigin = new Vector3(
                0.0173578225f,
                0.0268707369f,
                0.02575617f);
            MeshSliceResult second = MeshSlicer.SliceWithResult(
                retained,
                secondNormal,
                secondOrigin,
                Vector2.one,
                Vector2.zero,
                100,
                1,
                1,
                out _,
                out _,
                true);

            Assert.That(first.Diagnostics.RecoveredLoopCount, Is.Zero);
            Assert.That(
                first.Diagnostics.InputCutVertexCount,
                Is.EqualTo(first.Diagnostics.WeldedCutVertexCount),
                "Shared cut endpoints should be reused when they are first created, not duplicated for the weld pass.");
            Assert.That(CountGeometricOpenEdges(first.TopSlice), Is.Zero);
            Assert.That(CountGeometricOpenEdges(first.BottomSlice), Is.Zero);
            Assert.That(second.Diagnostics.ConnectedComponentCount, Is.EqualTo(1));
            Assert.That(second.Diagnostics.DegreeTwoComponentCount, Is.EqualTo(1));
            Assert.That(second.Diagnostics.ValidLoopCount, Is.EqualTo(1));
            Assert.That(second.Diagnostics.RecoveredLoopCount, Is.Zero);
            Assert.That(CountGeometricOpenEdges(second.TopSlice), Is.Zero);
            Assert.That(CountGeometricOpenEdges(second.BottomSlice), Is.Zero);
        }
        finally
        {
            Object.DestroyImmediate(cube);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void Slice_DoesNotCarryUnreferencedSourceVerticesIntoEitherResult()
    {
        var mesh = new Mesh
        {
            vertices = new[]
            {
                new Vector3(-1f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(99f, 99f, 99f)
            },
            normals = new[]
            {
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
                Vector3.forward
            },
            uv = new[]
            {
                Vector2.zero,
                Vector2.right,
                Vector2.up,
                Vector2.one
            },
            triangles = new[] { 0, 1, 2 }
        };

        try
        {
            var input = new FragmentData(mesh);
            MeshSlicer.SliceWithResult(
                input,
                Vector3.right,
                Vector3.zero,
                Vector2.one,
                Vector2.zero,
                out FragmentData top,
                out FragmentData bottom);

            Vector3 unused = mesh.vertices[3];
            Assert.That(top.Vertices.Exists(vertex => vertex.position == unused), Is.False);
            Assert.That(bottom.Vertices.Exists(vertex => vertex.position == unused), Is.False);
            Assert.That(top.triangleCount, Is.GreaterThan(0));
            Assert.That(bottom.triangleCount, Is.GreaterThan(0));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void SequentialSlice_ClosedCubeThroughTwelvePlaneCageRemainsClosed()
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh mesh = cube.GetComponent<MeshFilter>().sharedMesh;

        try
        {
            FragmentData current = new FragmentData(mesh);
            var planes = new System.Collections.Generic.List<Plane>(12);
            const float radialDistance = 0.35f;
            for (int side = 0; side < 10; side++)
            {
                float angle = side * Mathf.PI * 2f / 10f;
                Vector3 normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                planes.Add(new Plane(normal, normal * radialDistance));
            }
            planes.Add(new Plane(Vector3.up, Vector3.up * 0.35f));
            planes.Add(new Plane(Vector3.down, Vector3.down * 0.35f));

            int recoveredLoops = 0;
            for (int planeIndex = 0; planeIndex < planes.Count; planeIndex++)
            {
                Plane plane = planes[planeIndex];
                MeshSliceResult result = MeshSlicer.SliceWithResult(
                    current,
                    plane.normal,
                    plane.ClosestPointOnPlane(Vector3.zero),
                    Vector2.one,
                    Vector2.zero,
                    101,
                    planeIndex,
                    planeIndex,
                    out _,
                    out FragmentData inside,
                    true);

                Assert.That(result.Diagnostics.IntersectedTriangleCount, Is.GreaterThan(0),
                    $"Cage plane {planeIndex} did not produce a valid cut.");
                recoveredLoops += result.Diagnostics.RecoveredLoopCount;
                current = inside;
                Assert.That(CountGeometricOpenEdges(current), Is.Zero,
                    $"Cage plane {planeIndex} left a geometric boundary. " +
                    $"loops={result.Diagnostics.ValidLoopCount}, " +
                    $"ear={result.Diagnostics.EarClippingSuccessCount}/" +
                    $"{result.Diagnostics.EarClippingFailureCount}, " +
                    $"cdt={result.Diagnostics.ConstrainedTriangulatorSuccessCount}/" +
                    $"{result.Diagnostics.ConstrainedTriangulatorFailureCount}, " +
                    $"caps={result.Diagnostics.GeneratedCapTriangleCount}. " +
                    DescribeGeometricOpenEdges(current));
                Assert.That(CountGeometricNonManifoldEdges(current), Is.Zero,
                    $"Cage plane {planeIndex} produced a non-manifold edge. " +
                    $"loops={result.Diagnostics.ValidLoopCount}, " +
                    $"ear={result.Diagnostics.EarClippingSuccessCount}/" +
                    $"{result.Diagnostics.EarClippingFailureCount}, " +
                    $"cdt={result.Diagnostics.ConstrainedTriangulatorSuccessCount}/" +
                    $"{result.Diagnostics.ConstrainedTriangulatorFailureCount}, " +
                    $"caps={result.Diagnostics.GeneratedCapTriangleCount}. " +
                    DescribeGeometricNonManifoldEdges(current));
            }

            Assert.That(recoveredLoops, Is.Zero);
            Assert.That(CountGeometricOpenEdges(current), Is.Zero);
            Assert.That(CountGeometricNonManifoldEdges(current), Is.Zero);
        }
        finally
        {
            Object.DestroyImmediate(cube);
        }
    }

    [TestCase(2)]
    [TestCase(12)]
    public void DeferredCage_ClipsPolygonsWithoutIntermediateCapTriangles(int planeCount)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            Mesh mesh = cube.GetComponent<MeshFilter>().sharedMesh;
            var planes = new System.Collections.Generic.List<Plane>();
            if (planeCount == 2)
            {
                planes.Add(new Plane(new Vector3(0.37f, 0.21f, 0.905f).normalized, Vector3.zero));
                planes.Add(new Plane(new Vector3(-0.4226442f, -0.6542734f, -0.62713486f).normalized,
                    new Vector3(0.0173578225f, 0.0268707369f, 0.02575617f)));
            }
            else
            {
                for (int i = 0; i < 10; i++)
                {
                    float angle = i * Mathf.PI * 2f / 10f;
                    Vector3 normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    planes.Add(new Plane(normal, normal * 0.35f));
                }
                planes.Add(new Plane(Vector3.up, Vector3.up * 0.35f));
                planes.Add(new Plane(Vector3.down, Vector3.down * 0.35f));
            }

            FragmentData deferred = new FragmentData(mesh);
            FragmentData immediate = new FragmentData(mesh);
            var deferredPreserved = new System.Collections.Generic.List<FragmentData>();
            int planeIndex = 0;
            foreach (Plane plane in planes)
            {
                MeshSliceResult result = MeshSlicer.SliceCageWithResult(deferred, plane.normal,
                    plane.ClosestPointOnPlane(Vector3.zero), Vector2.one, Vector2.zero,
                    300, planeIndex++, out FragmentData deferredOutside, out FragmentData inside,
                    true, 0.0025f);
                Assert.That(result.Diagnostics.GeneratedCapTriangleCount, Is.Zero);
                Assert.That(result.Diagnostics.RecoveredLoopCount, Is.Zero);
                Assert.That(inside.Triangles[inside.CutFaceSubMeshIndex], Is.Empty);
                Assert.That(inside.CutVertices, Is.Empty,
                    "Per-plane cut vertices must not be classified again after polygon storage.");
                Assert.That(inside.Constraints, Is.Empty);
                Assert.That(inside.CutVertexSources, Is.Empty);
                Assert.That(deferredOutside.CutVertices, Is.Empty);
                Assert.That(deferredOutside.Constraints, Is.Empty);
                deferredPreserved.Add(deferredOutside);
                deferred = inside;
                MeshSlicer.Slice(immediate, plane.normal, plane.ClosestPointOnPlane(Vector3.zero),
                    Vector2.one, Vector2.zero, out _, out immediate);
            }
            Assert.That(deferred.DeferredCutFaces.Count, Is.GreaterThan(0));
            CutBoundaryDiagnostics caps = MeshSlicer.TriangulateDeferredCutFaces(
                deferred, Vector2.one, Vector2.zero);
            Assert.That(caps.TriangulationFailureCount, Is.Zero);
            Assert.That(CountGeometricOpenEdges(deferred), Is.Zero, DescribeGeometricOpenEdges(deferred));
            Assert.That(CountGeometricNonManifoldEdges(deferred), Is.Zero);
            FragmentData deferredBody = GeometryReconciler.ReconcileBody(deferredPreserved, deferred);
            Assert.That(CountGeometricOpenEdges(deferredBody), Is.Zero,
                DescribeGeometricOpenEdges(deferredBody));
            Assert.That(CountGeometricNonManifoldEdges(deferredBody), Is.Zero);
            Assert.That(deferred.Triangles[deferred.CutFaceSubMeshIndex].Count,
                Is.LessThan(immediate.Triangles[immediate.CutFaceSubMeshIndex].Count));
            TestContext.WriteLine($"planes={planeCount}, cap triangles " +
                $"{immediate.Triangles[immediate.CutFaceSubMeshIndex].Count / 3}->" +
                $"{deferred.Triangles[deferred.CutFaceSubMeshIndex].Count / 3}");
            if (planeCount == 12)
            {
                LocalFractureGeometry geometry = Fragmenter.ExtractSkinnedMeshLocalCageGeometry(
                    mesh, planes, new SliceOptions());
                Assert.That(geometry.Succeeded, Is.True, geometry.FailureReason);
                // Outside surface pieces can already have subdivided shared edges
                // in the immediate path. Compare the same reconciled body input,
                // rather than treating those pre-existing T-junctions as new caps.
                var preserved = new System.Collections.Generic.List<FragmentData>();
                FragmentData eagerInterior = new FragmentData(mesh);
                int eagerPlane = 0;
                foreach (Plane plane in planes)
                {
                    MeshSlicer.Slice(eagerInterior, plane.normal,
                        plane.ClosestPointOnPlane(Vector3.zero), Vector2.one, Vector2.zero,
                        303, eagerPlane, eagerPlane, out FragmentData outside, out eagerInterior);
                    preserved.Add(outside);
                    eagerPlane++;
                }
                FragmentData eagerBody = GeometryReconciler.ReconcileBody(preserved, eagerInterior);
                int oldOpen = CountGeometricOpenEdges(eagerBody);
                int newOpen = CountGeometricOpenEdges(geometry.ReconciledBody);
                TestContext.WriteLine($"reconciled body open edges {oldOpen}->{newOpen}");
                Assert.That(newOpen, Is.LessThanOrEqualTo(oldOpen));
                Assert.That(CountGeometricNonManifoldEdges(geometry.ReconciledBody),
                    Is.LessThanOrEqualTo(CountGeometricNonManifoldEdges(eagerBody)));
                foreach (FragmentData part in geometry.PreservedBodyParts)
                    Assert.That(part.Triangles[part.CutFaceSubMeshIndex], Is.Empty,
                        "Temporary outside caps should never be triangulated merely to discard them.");
            }
        }
        finally { Object.DestroyImmediate(cube); }
    }

    [Test]
    public void DeferredCage_ConcaveFaceCanSplitIntoSeparatePolygons()
    {
        // A U-shaped face: clipping above y=1 must leave two disconnected arms.
        var points = new[] { new Vector3(0, 0, 0), new Vector3(3, 0, 0), new Vector3(3, 3, 0),
            new Vector3(2, 3, 0), new Vector3(2, 1, 0), new Vector3(1, 1, 0),
            new Vector3(1, 3, 0), new Vector3(0, 3, 0) };
        var vertices = new System.Collections.Generic.List<MeshVertex>();
        foreach (Vector3 point in points)
            vertices.Add(new MeshVertex(point, Vector3.forward, Vector2.zero));
        var input = new FragmentData(0, 0);
        input.DeferredCutFaces.Add(new DeferredCutFace(vertices, Vector3.forward,
            TriangleProvenance.Cut(301, 0, 0, 0, FragmentSliceSide.Bottom), false));
        MeshSlicer.SliceCageWithResult(input, Vector3.up, Vector3.up * 2f,
            Vector2.one, Vector2.zero, 301, 1, out FragmentData top, out _, true, 0f);
        Assert.That(top.DeferredCutFaces.Count, Is.EqualTo(2));
        foreach (DeferredCutFace face in top.DeferredCutFaces)
            Assert.That(face.Vertices.Count, Is.EqualTo(4));
        CutBoundaryDiagnostics caps = MeshSlicer.TriangulateDeferredCutFaces(top,
            Vector2.one, Vector2.zero);
        Assert.That(caps.GeneratedCapTriangleCount, Is.EqualTo(4));
    }

    [Test]
    public void DeferredCage_PreservesSkinningAndPreviouslyCommittedCutSurface()
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh source = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
        Mesh committed = null, output = null;
        try
        {
            source.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            var weights = new BoneWeight[source.vertexCount];
            Vector3[] positions = source.vertices;
            for (int i = 0; i < weights.Length; i++)
            {
                float weight = positions[i].x + 0.5f;
                weights[i] = new BoneWeight { boneIndex0 = 0, boneIndex1 = 1,
                    weight0 = weight, weight1 = 1f - weight };
            }
            source.boneWeights = weights;
            MeshSlicer.Slice(new FragmentData(source), Vector3.up, Vector3.up * 0.2f,
                Vector2.one, Vector2.zero, out _, out FragmentData previous);
            committed = previous.ToMesh();
            MeshSlicer.SliceCageWithResult(new FragmentData(committed, 1),
                new Vector3(1, 0, 1).normalized, Vector3.zero, Vector2.one, Vector2.zero,
                302, 0, out _, out FragmentData current, true, 0.0025f);
            Assert.That(current.Triangles[current.CutFaceSubMeshIndex].Count, Is.GreaterThan(0),
                "Cuts already committed by a prior impact must remain available to the cage.");
            MeshSlicer.TriangulateDeferredCutFaces(current, Vector2.one, Vector2.zero);
            Assert.That(CountGeometricOpenEdges(current), Is.Zero, DescribeGeometricOpenEdges(current));
            output = current.ToMesh();
            Assert.That(output.bindposes.Length, Is.EqualTo(2));
            Assert.That(output.boneWeights.Length, Is.EqualTo(output.vertexCount));
            Assert.That(output.uv.Length, Is.EqualTo(output.vertexCount));
            foreach (BoneWeight weight in output.boneWeights)
            {
                Assert.That(weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3,
                    Is.EqualTo(1f).Within(0.00001f));
            }
        }
        finally
        {
            if (output != null) Object.DestroyImmediate(output);
            if (committed != null) Object.DestroyImmediate(committed);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(cube);
        }
    }

    [Test]
    public void WeldCutFaceVertices_KeepsSameEdgeOnDifferentCagePlanes()
    {
        FragmentData meshData = new FragmentData(2, 0);
        meshData.AddCutFaceVertex(Vector3.zero, Vector3.up, Vector2.zero);
        meshData.AddCutFaceVertex(Vector3.right, Vector3.up, Vector2.zero);
        meshData.Constraints.Add(EdgeConstraint.FromSource(0, 1, 0, 0, 1));
        meshData.Constraints.Add(EdgeConstraint.FromSource(1, 0, 0, 0, 2));

        CutFaceWeldResult result = meshData.WeldCutFaceVertices();

        Assert.AreEqual(2, meshData.Constraints.Count);
        Assert.AreEqual(0, result.RemovedDuplicateEdges);
    }

    [Test]
    public void WeldCutFaceVertices_DegenerateCutEdgeIsRemoved()
    {
        int vertexCount = 10;
        FragmentData meshData = new FragmentData(vertexCount, 0);

        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddCutFaceVertex(
                new Vector3(i + 1, i + 2, i + 3), 
                Vector3.zero,
                Vector2.zero
            );
        }

        // Last vertex is equal to the first vertex
        meshData.CutVertices[vertexCount - 1] = meshData.CutVertices[0];

        // Add cut edges that map to the duplicate vertex
        meshData.Constraints.Add(new EdgeConstraint(0, vertexCount - 1));

        // Assert expected edge state prior to weld
        Assert.AreEqual(0, meshData.Constraints[0].v1);
        Assert.AreEqual(vertexCount - 1, meshData.Constraints[0].v2);

        CutFaceWeldResult result = meshData.WeldCutFaceVertices();

        //GameCapstoneDesign
        // A zero-length boundary edge cannot participate in a closed loop and is
        // now removed before triangulation instead of being retained as (0, 0).
        Assert.AreEqual(0, meshData.Constraints.Count);
        Assert.AreEqual(1, result.RemovedDegenerateEdges);
    }

    [Test]
    public void ToMesh()
    {
        int vertexCount = 100;
        int cutVertexCount = 50;
        int triangleCount1 = 10;
        int triangleCount2 = 15;

        FragmentData meshData = new FragmentData(vertexCount, 0);

        // Add some fake data
        for (int i = 0; i < vertexCount; i++)
        {
            meshData.AddMappedVertex(new MeshVertex(), 0);
        }
        
        for (int i = 0; i < cutVertexCount; i++)
        {
            meshData.AddCutFaceVertex(Vector3.zero, Vector3.zero, Vector2.zero);
        }

        for (int i = 0; i < triangleCount1; i++)
        {
            meshData.AddTriangle(0, 0, 0, SlicedMeshSubmesh.Default);
        }

        for (int i = 0; i < triangleCount2; i++)
        {
            meshData.AddTriangle(0, 0, 0, SlicedMeshSubmesh.CutFace);
        }

        Mesh mesh = meshData.ToMesh();

        // Only vertex zero is referenced by either submesh. Temporary source and
        // cut-boundary vertices must not be serialized into the runtime mesh.
        Assert.AreEqual(1, mesh.vertexCount);
        Assert.AreEqual(2, mesh.subMeshCount);

        // Three indices for each triangle
        Assert.AreEqual(3 * triangleCount1, mesh.GetTriangles(0).Length);
        Assert.AreEqual(3 * triangleCount2, mesh.GetTriangles(1).Length);
    }

    //GameCapstoneDesign
    private static int CountGeometricOpenEdges(FragmentData data)
    {
        return CountGeometricEdges(data, 0.00001f, count => count == 1);
    }

    private static int CountGeometricNonManifoldEdges(FragmentData data)
    {
        return CountGeometricEdges(data, 0.0000001f, count => count > 2);
    }

    private static int CountGeometricEdges(
        FragmentData data,
        float epsilon,
        System.Func<int, bool> predicate)
    {
        Mesh mesh = data.ToMesh();
        try
        {
            var edgeCounts = BuildGeometricEdgeCounts(mesh, epsilon, out _, out _);

            int matchingEdges = 0;
            foreach (int count in edgeCounts.Values)
            {
                if (predicate(count))
                {
                    matchingEdges++;
                }
            }
            return matchingEdges;
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static string DescribeGeometricOpenEdges(FragmentData data)
    {
        return DescribeGeometricEdges(
            data, 0.00001f, count => count == 1, "Open edges: ");
    }

    private static string DescribeGeometricNonManifoldEdges(FragmentData data)
    {
        return DescribeGeometricEdges(
            data, 0.0000001f, count => count > 2, "Non-manifold edges: ");
    }

    private static string DescribeGeometricEdges(
        FragmentData data,
        float epsilon,
        System.Func<int, bool> predicate,
        string label)
    {
        Mesh mesh = data.ToMesh();
        try
        {
            var edgeCounts = BuildGeometricEdgeCounts(
                mesh,
                epsilon,
                out System.Collections.Generic.List<Vector3> canonicalPositions,
                out int[] canonicalIndices);

            var description = new System.Text.StringBuilder(label);
            foreach (var entry in edgeCounts)
            {
                if (predicate(entry.Value))
                {
                    description.Append(canonicalPositions[entry.Key.first]).Append("->")
                        .Append(canonicalPositions[entry.Key.second]).Append('(')
                        .Append(entry.Value).Append(") [");
                    for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                    {
                        int[] triangles = mesh.GetTriangles(subMesh);
                        for (int triangle = 0; triangle < triangles.Length; triangle += 3)
                        {
                            AppendIfMatches(triangles[triangle], triangles[triangle + 1], subMesh, triangle / 3);
                            AppendIfMatches(triangles[triangle + 1], triangles[triangle + 2], subMesh, triangle / 3);
                            AppendIfMatches(triangles[triangle + 2], triangles[triangle], subMesh, triangle / 3);
                        }
                    }
                    description.Append("] ");

                    void AppendIfMatches(int firstVertex, int secondVertex, int subMesh, int triangle)
                    {
                        int first = canonicalIndices[firstVertex];
                        int second = canonicalIndices[secondVertex];
                        if (first > second)
                        {
                            (first, second) = (second, first);
                        }
                        if (first == entry.Key.first && second == entry.Key.second)
                        {
                            description.Append("sm").Append(subMesh).Append("t")
                                .Append(triangle);
                            int[] triangleIndices = mesh.GetTriangles(subMesh);
                            int triangleOffset = triangle * 3;
                            Vector3 p0 = mesh.vertices[triangleIndices[triangleOffset]];
                            Vector3 p1 = mesh.vertices[triangleIndices[triangleOffset + 1]];
                            Vector3 p2 = mesh.vertices[triangleIndices[triangleOffset + 2]];
                            float doubledArea = Vector3.Cross(p1 - p0, p2 - p0).magnitude;
                            description.Append(" area2=").Append(doubledArea.ToString("R"))
                                .Append(" p0=(").Append(p0.x.ToString("R")).Append(',')
                                .Append(p0.y.ToString("R")).Append(',').Append(p0.z.ToString("R"))
                                .Append(") p1=(").Append(p1.x.ToString("R")).Append(',')
                                .Append(p1.y.ToString("R")).Append(',').Append(p1.z.ToString("R"))
                                .Append(") p2=(").Append(p2.x.ToString("R")).Append(',')
                                .Append(p2.y.ToString("R")).Append(',').Append(p2.z.ToString("R")).Append(')')
                                .Append(' ');
                        }
                    }
                }
            }
            return description.ToString();
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static System.Collections.Generic.Dictionary<(int first, int second), int>
        BuildGeometricEdgeCounts(
            Mesh mesh,
            float epsilon,
            out System.Collections.Generic.List<Vector3> canonicalPositions,
            out int[] canonicalIndices)
    {
        float epsilonSqr = epsilon * epsilon;
        Vector3[] positions = mesh.vertices;
        canonicalPositions = new System.Collections.Generic.List<Vector3>();
        int[] canonicalMap = new int[positions.Length];
        for (int vertexIndex = 0; vertexIndex < positions.Length; vertexIndex++)
        {
            int canonicalIndex = -1;
            for (int candidate = 0; candidate < canonicalPositions.Count; candidate++)
            {
                if ((positions[vertexIndex] - canonicalPositions[candidate]).sqrMagnitude <=
                    epsilonSqr)
                {
                    canonicalIndex = candidate;
                    break;
                }
            }
            if (canonicalIndex < 0)
            {
                canonicalIndex = canonicalPositions.Count;
                canonicalPositions.Add(positions[vertexIndex]);
            }
            canonicalMap[vertexIndex] = canonicalIndex;
        }
        canonicalIndices = canonicalMap;

        var edgeCounts = new System.Collections.Generic.Dictionary<(int, int), int>();
        for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
        {
            int[] triangles = mesh.GetTriangles(subMesh);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int canonical0 = canonicalMap[triangles[i]];
                int canonical1 = canonicalMap[triangles[i + 1]];
                int canonical2 = canonicalMap[triangles[i + 2]];
                if (canonical0 == canonical1 ||
                    canonical1 == canonical2 ||
                    canonical2 == canonical0)
                {
                    continue;
                }
                CountEdge(triangles[i], triangles[i + 1]);
                CountEdge(triangles[i + 1], triangles[i + 2]);
                CountEdge(triangles[i + 2], triangles[i]);
            }
        }
        return edgeCounts;

        void CountEdge(int firstVertex, int secondVertex)
        {
            int first = canonicalMap[firstVertex];
            int second = canonicalMap[secondVertex];
            if (first > second)
            {
                (first, second) = (second, first);
            }
            // A collapsed triangle contributes no geometric boundary segment.
            // Do not classify its zero-length edge as an open mesh boundary.
            if (first == second)
            {
                return;
            }
            var key = (first, second);
            edgeCounts.TryGetValue(key, out int count);
            edgeCounts[key] = count + 1;
        }
    }
}
