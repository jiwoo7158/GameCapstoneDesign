using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class SkinnedMeshFragmenterTests
{
    [TestCase(0)] // Valid and committed.
    [TestCase(1)] // One region is invalid.
    [TestCase(2)] // The slice has not been committed.
    public void DisconnectedFragments_PreserveMeshOrderAndCutRegionState(int state)
    {
        Mesh source = CreateTwoIslandSkinnedCubeMesh();
        Mesh input = null;
        Mesh[] legacy = null;
        try
        {
            var data = new FragmentData(source) { BoundaryFeatures = CutBoundaryFeatures.None };
            MeshSlicer.SliceWithResult(data, Vector3.up, Vector3.zero, Vector2.one, Vector2.zero,
                -1, -1, 9100, out var top, out _, false, 0);
            if (state == 1)
                top.TriangleProvenances[top.CutFaceSubMeshIndex][0] =
                    top.TriangleProvenances[top.CutFaceSubMeshIndex][0].InvalidateCutRegion();
            if (state == 2) top.CutRegionCommit.IsCommitted = false;
            input = top.ToMesh();
            legacy = MeshUtils.FindDisconnectedMeshes(input);
            FragmentData[] components = MeshUtils.FindDisconnectedFragments(top);
            Assert.That(components.Length, Is.EqualTo(legacy.Length).And.EqualTo(2));
            var originalCaps = new Dictionary<(int loop, int face), int>();
            for (int t = 0; t < top.TriangleProvenances[top.CutFaceSubMeshIndex].Count; t++)
            {
                var p = top.GetTriangleProvenance(top.CutFaceSubMeshIndex, t);
                originalCaps.Add((p.boundaryLoopId, p.boundaryFaceId), t);
            }
            int capCount = 0;
            for (int i = 0; i < components.Length; i++)
            {
                FragmentData component = components[i];
                Mesh actual = component.ToMesh();
                try
                {
                    Assert.That(actual.vertices, Is.EqualTo(legacy[i].vertices));
                    Assert.That(actual.normals, Is.EqualTo(legacy[i].normals));
                    Assert.That(actual.uv, Is.EqualTo(legacy[i].uv));
                    Assert.That(actual.tangents, Is.EqualTo(legacy[i].tangents));
                    Assert.That(actual.boneWeights, Is.EqualTo(legacy[i].boneWeights));
                    Assert.That(actual.bindposes, Is.EqualTo(legacy[i].bindposes));
                    for (int sm = 0; sm < actual.subMeshCount; sm++)
                    {
                        Assert.That(actual.GetTriangles(sm), Is.EqualTo(legacy[i].GetTriangles(sm)));
                        Assert.That(component.TriangleProvenances[sm].Count * 3, Is.EqualTo(component.Triangles[sm].Count));
                    }
                }
                finally { Object.DestroyImmediate(actual); }
                for (int t = 0; t < component.TriangleProvenances[component.CutFaceSubMeshIndex].Count; t++)
                {
                    var p = component.GetTriangleProvenance(component.CutFaceSubMeshIndex, t);
                    int originalTriangle = originalCaps[(p.boundaryLoopId, p.boundaryFaceId)];
                    var original = top.GetTriangleProvenance(top.CutFaceSubMeshIndex, originalTriangle);
                    Assert.That(p, Is.EqualTo(original));
                    Assert.That(p.HasCutRegion, Is.EqualTo(original.HasCutRegion));
                    Assert.That(p.HasCommittedCutRegion, Is.EqualTo(original.HasCommittedCutRegion));
                    for (int corner = 0; corner < 3; corner++)
                        Assert.That(component.Vertices[component.Triangles[component.CutFaceSubMeshIndex][t * 3 + corner]],
                            Is.EqualTo(top.CutVertices[top.Triangles[top.CutFaceSubMeshIndex][originalTriangle * 3 + corner] - top.Vertices.Count]));
                    capCount++;
                }
            }
            Assert.That(capCount, Is.EqualTo(originalCaps.Count));
            Assert.That(MeshUtils.FindDisconnectedFragments(top, false), Is.EqualTo(new[] { top }));
        }
        finally
        {
            if (legacy != null) foreach (Mesh mesh in legacy) Object.DestroyImmediate(mesh);
            if (input != null) Object.DestroyImmediate(input);
            Object.DestroyImmediate(source);
        }
    }

    [Test]
    public void LocalCage_ComponentBudgetOverflowReturnsToBodyBeforeInterfaceRemoval()
    {
        Mesh source = CreateTwoIslandSkinnedCubeMesh();
        var root = new GameObject("ComponentBudgetTest");
        LocalFractureResult result = null;
        try
        {
            var bone = new GameObject("RootBone").transform; bone.SetParent(root.transform, false);
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = source; renderer.bones = new[] { bone }; renderer.rootBone = bone;
            var planes = new[] { new Plane(Vector3.down, Vector3.zero),
                new Plane(Vector3.up, Vector3.up * 2), new Plane(Vector3.right, Vector3.right * 5),
                new Plane(Vector3.left, Vector3.left * 5), new Plane(Vector3.forward, Vector3.forward * 2),
                new Plane(Vector3.back, Vector3.back * 2) };
            result = Fragmenter.FractureSkinnedMeshLocalCage(renderer, planes,
                new SliceOptions { detectFloatingFragments = true,
                    cutBoundaryCorrectionMode = CutBoundaryCorrectionMode.Basic, textureScale = Vector2.one },
                new InteriorFractureOptions { enabled = false },
                new FragmentSeparationOptions { minimumImpactStrength = 1, fullSeparationImpactStrength = 2 },
                new Vector3(-3, .5f, 0), Vector3.up, 3,
                new FractureComplexityOptions { lowMaximumPhysicsDebris = 1 }, null, true);
            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.DebrisRenderers.Count, Is.EqualTo(1));
            Mesh body = renderer.sharedMesh;
            Mesh debris = result.DebrisRenderers[0].GetComponent<MeshFilter>().sharedMesh;
            Assert.That(BodySurfaceArea(body), Is.EqualTo(40).Within(1e-5f),
                "The returned component's paired internal caps must be removed; its external surface remains.");
            Assert.That(CountBodyOpenEdges(body), Is.Zero);
            Assert.That(BodySurfaceArea(debris), Is.EqualTo(16).Within(1e-5f));
            Assert.That(CountBodyOpenEdges(debris), Is.Zero);
            Assert.That(result.DebrisRenderers[0].transform.TransformPoint(debris.bounds.center).x,
                Is.EqualTo(-3).Within(1e-5f), "The first BFS component remains the selected debris.");
            Assert.That(renderer.bones[0], Is.SameAs(bone));
            Assert.That(body.bindposes, Is.EqualTo(source.bindposes));
        }
        finally
        {
            if (result != null) foreach (MeshRenderer renderer in result.DebrisRenderers)
                if (renderer != null) Object.DestroyImmediate(renderer.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(source);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisconnectedMeshes_PreserveRenderSeamsAttributesAndSubMeshes(bool withSkinning)
    {
        var source = new Mesh { name = "ManagedIslandVertexTest" };
        Mesh[] islands = null;
        try
        {
            Vector3[] positions = { Vector3.zero, Vector3.right, Vector3.up, Vector3.zero, Vector3.up, Vector3.left,
                Vector3.right * 3, Vector3.right * 4, Vector3.right * 3 + Vector3.up };
            var normals = new Vector3[positions.Length]; var uv = new Vector2[positions.Length];
            var tangents = new Vector4[positions.Length]; var weights = new BoneWeight[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                normals[i] = i < 3 ? Vector3.forward : Vector3.back;
                uv[i] = new Vector2(i * .1f, i * .2f);
                tangents[i] = new Vector4(1, 0, 0, i < 3 ? 1 : -1);
                weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = i < 3 ? .75f : .25f,
                    boneIndex1 = 1, weight1 = i < 3 ? .25f : .75f };
            }
            source.vertices = positions;
            if (withSkinning)
            {
                source.normals = normals; source.uv = uv; source.tangents = tangents;
                source.boneWeights = weights;
                source.bindposes = new[] { Matrix4x4.identity, Matrix4x4.Translate(Vector3.up) };
            }
            source.subMeshCount = 3;
            source.SetTriangles(new[] { 0, 1, 2 }, 0);
            source.SetTriangles(System.Array.Empty<int>(), 1);
            source.SetTriangles(new[] { 3, 4, 5, 6, 7, 8 }, 2);
            islands = MeshUtils.FindDisconnectedMeshes(source);
            Assert.That(islands.Length, Is.EqualTo(2), "Coincident render-seam vertices must remain in one geometric island.");
            var expected = new HashSet<(int, Vector3, Vector3, Vector3)> {
                (0, positions[0], positions[1], positions[2]), (2, positions[3], positions[4], positions[5]),
                (2, positions[6], positions[7], positions[8]) };
            int totalVertices = 0;
            foreach (Mesh island in islands)
            {
                totalVertices += island.vertexCount;
                Assert.That(island.subMeshCount, Is.EqualTo(3));
                Assert.That(island.GetTriangles(1), Is.Empty);
                Assert.That(island.bindposes, Is.EqualTo(source.bindposes));
                Assert.That(island.tangents.Length, Is.EqualTo(withSkinning ? island.vertexCount : 0));
                Assert.That(island.boneWeights.Length, Is.EqualTo(withSkinning ? island.vertexCount : 0));
                var points = island.vertices; var outputNormals = island.normals; var outputUv = island.uv;
                var outputTangents = island.tangents; var outputWeights = island.boneWeights;
                for (int i = 0; i < points.Length; i++)
                {
                    if (!withSkinning)
                    {
                        Assert.That(outputNormals[i], Is.EqualTo(Vector3.up));
                        Assert.That(outputUv[i], Is.EqualTo(Vector2.zero));
                        continue;
                    }
                    int original = System.Array.IndexOf(uv, outputUv[i]);
                    Assert.That(original, Is.GreaterThanOrEqualTo(0));
                    Assert.That(points[i], Is.EqualTo(positions[original]));
                    Assert.That(outputNormals[i], Is.EqualTo(normals[original]));
                    Assert.That(outputTangents[i], Is.EqualTo(tangents[original]));
                    Assert.That(outputWeights[i], Is.EqualTo(weights[original]));
                }
                for (int sm = 0; sm < island.subMeshCount; sm++)
                {
                    int[] indices = island.GetTriangles(sm);
                    for (int i = 0; i < indices.Length; i += 3)
                        Assert.That(expected.Remove((sm, points[indices[i]], points[indices[i + 1]], points[indices[i + 2]])), Is.True);
                }
            }
            Assert.That(totalVertices, Is.EqualTo(positions.Length));
            Assert.That(expected, Is.Empty, "Every source triangle must retain its area, winding and material slot.");
            Assert.That(source.vertices, Is.EqualTo(positions));
        }
        finally
        {
            if (islands != null) foreach (Mesh island in islands) Object.DestroyImmediate(island);
            Object.DestroyImmediate(source);
        }
    }

    [Test]
    public void SliceSkinnedMesh_DetectFloatingFragmentsCreatesUsableBodyAndDebris()
    {
        var existing = new HashSet<Mesh>(Resources.FindObjectsOfTypeAll<Mesh>());
        Mesh source = CreateSkinnedCubeMesh();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var root = new GameObject("FloatingSliceTest") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
        var debris = new List<Renderer>();
        try
        {
            var bone = new GameObject("Bone"); bone.transform.SetParent(root.transform, false);
            var body = new GameObject("Body"); body.transform.SetParent(root.transform, false);
            var renderer = body.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = source; renderer.bones = new[] { bone.transform }; renderer.rootBone = bone.transform;
            var result = Fragmenter.SliceSkinnedMesh(renderer, Vector3.right, Vector3.zero,
                new SliceOptions { detectFloatingFragments = true, textureScale = Vector2.one, textureOffset = Vector2.zero });
            for (int i = 1; i < result.Count; i++) debris.Add(result[i]);
            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result[0], Is.SameAs(renderer));
            Assert.That(renderer.sharedMesh != null, Is.True);
            Assert.That(renderer.sharedMesh.GetTriangles(1).Length, Is.GreaterThan(0));
            Assert.That(renderer.sharedMesh.bindposes, Is.EqualTo(source.bindposes));
            Assert.That(renderer.bones[0], Is.SameAs(bone.transform));
            var baked = result[1].GetComponent<MeshFilter>().sharedMesh;
            Assert.That(baked != null && baked.vertexCount > 0, Is.True);
            Assert.That(baked.GetTriangles(1).Length, Is.GreaterThan(0));
            Assert.That(result[1].GetComponent<MeshCollider>().sharedMesh, Is.SameAs(baked));
            Assert.That(source != null, Is.True);
        }
        finally
        {
            foreach (Renderer item in debris) if (item != null) Object.DestroyImmediate(item.gameObject);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                if (!existing.Contains(mesh)) Object.DestroyImmediate(mesh);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BodyCombine_DirectFragmentsMatchMaterializedMeshes(bool includeTangents)
    {
        var bindPoses = new[] { Matrix4x4.identity, Matrix4x4.Translate(Vector3.up) };
        var fragment = new FragmentData(5, 6, bindPoses, includeTangents, 2);
        var weights = new BoneWeight { boneIndex0 = 0, weight0 = .75f, boneIndex1 = 1, weight1 = .25f };
        foreach (var p in new[] { Vector3.one * 99, Vector3.zero, Vector3.right, Vector3.up })
            fragment.Vertices.Add(new MeshVertex(p, Vector3.forward, new Vector2(p.x, p.y), new Vector4(0, 1, 0, -1), weights));
        fragment.CutVertices.Add(new MeshVertex(Vector3.forward, Vector3.right, Vector2.one, new Vector4(0, 0, 1, 1), weights));
        fragment.AddTriangle(1, 2, 3, 1, TriangleProvenance.Original(0));
        fragment.AddTriangle(1, 3, 4, fragment.CutFaceSubMeshIndex, TriangleProvenance.UnknownCut());
        var unskinned = new FragmentData(3, 3, hasTangents: !includeTangents);
        unskinned.Vertices.AddRange(new[] { new MeshVertex(Vector3.up * 2), new MeshVertex(Vector3.right * 2), new MeshVertex(Vector3.forward * 2) });
        unskinned.AddTriangle(0, 1, 2, 0);
        var empty = new FragmentData(1, 0);
        Mesh materialized = null, unskinnedMesh = null, emptyMesh = null, raw = null, expected = null, actual = null;
        try
        {
            materialized = fragment.ToMesh(); unskinnedMesh = unskinned.ToMesh(); emptyMesh = empty.ToMesh();
            raw = new Mesh { vertices = new[] { Vector3.left, Vector3.down, Vector3.back }, triangles = new[] { 0, 1, 2 } };
            expected = SkinnedMeshBodyCombiner.Combine(new[] { raw, materialized, emptyMesh, unskinnedMesh, raw }, 1, "expected");
            actual = SkinnedMeshBodyCombiner.Combine(new[] {
                new SkinnedMeshBodyCombiner.BodyPart(raw), new SkinnedMeshBodyCombiner.BodyPart(fragment),
                new SkinnedMeshBodyCombiner.BodyPart(empty), new SkinnedMeshBodyCombiner.BodyPart(unskinned),
                new SkinnedMeshBodyCombiner.BodyPart(raw) }, 1, "actual");
            Assert.That(actual.vertices, Is.EqualTo(expected.vertices));
            Assert.That(actual.normals, Is.EqualTo(expected.normals));
            Assert.That(actual.uv, Is.EqualTo(expected.uv));
            Assert.That(actual.tangents, Is.EqualTo(expected.tangents));
            Assert.That(actual.boneWeights, Is.EqualTo(expected.boneWeights));
            Assert.That(actual.bindposes, Is.EqualTo(expected.bindposes));
            Assert.That(actual.bounds, Is.EqualTo(expected.bounds));
            Assert.That(actual.indexFormat, Is.EqualTo(expected.indexFormat));
            Assert.That(actual.subMeshCount, Is.EqualTo(expected.subMeshCount));
            for (int sm = 0; sm < actual.subMeshCount; sm++) Assert.That(actual.GetTriangles(sm), Is.EqualTo(expected.GetTriangles(sm)));
            Assert.That(fragment.Vertices.Count, Is.EqualTo(4));
            Assert.That(fragment.Vertices[0].position, Is.EqualTo(Vector3.one * 99));
            Assert.That(raw != null && materialized != null, Is.True, "Combining must not take ownership of input meshes.");
        }
        finally
        {
            foreach (Mesh mesh in new[] { materialized, unskinnedMesh, emptyMesh, raw, expected, actual })
                if (mesh != null) Object.DestroyImmediate(mesh);
        }
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(false, false, true)]
    [TestCase(true, true, true)]
    public void PhysicsDebris_ReleasesBakeInputsAndPreservesOutputs(bool useCage, bool captureDiagnostics, bool detectFloatingFragments)
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous ownership check requires EditMode; runtime Destroy completes at frame end.");
        Mesh source = CreateSkinnedCubeMesh();
        var sourceVertices = source.vertices;
        var sourceTriangles = source.triangles;
        var sourceWeights = source.boneWeights;
        var existingMeshes = new HashSet<Mesh>(Resources.FindObjectsOfTypeAll<Mesh>());
        var character = new GameObject("DebrisLifetimeTest");
        var debris = new List<Renderer>();
        try
        {
            var bone = new GameObject("Bone"); bone.transform.SetParent(character.transform, false);
            var body = new GameObject("Body"); body.transform.SetParent(character.transform, false);
            var renderer = body.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = source; renderer.bones = new[] { bone.transform }; renderer.rootBone = bone.transform;
            var options = new SliceOptions { textureScale = Vector2.one, textureOffset = Vector2.zero, detectFloatingFragments = detectFloatingFragments };
            string report = null;
            if (useCage)
            {
                var center = new Vector3(.85f, .07f, .03f);
                var planes = new List<Plane>();
                for (int i = 0; i < 10; i++)
                {
                    float angle = i * Mathf.PI * 2 / 10;
                    var normal = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    planes.Add(new Plane(normal, center + normal * .65f));
                }
                planes.Add(new Plane(Vector3.up, center + Vector3.up * .45f));
                planes.Add(new Plane(Vector3.down, center + Vector3.down * .45f));
                var result = Fragmenter.FractureSkinnedMeshLocalCage(renderer, planes, options,
                    new InteriorFractureOptions { enabled = true, targetFragmentWorldSize = .4f, maximumGeneratedFragments = 8, jitterSeed = 123 },
                    new FragmentSeparationOptions { enabled = true, minimumImpactStrength = 1, fullSeparationImpactStrength = 5 },
                    new Vector3(.95f, .07f, .03f), Vector3.left, 2,
                    new FractureComplexityOptions { enabled = false }, null, captureDiagnostics);
                foreach (var item in result.DebrisRenderers) debris.Add(item);
                Assert.That(result.Succeeded, Is.True);
                report = result.CutBoundaryDiagnosticReport;
            }
            else
            {
                var result = Fragmenter.SliceSkinnedMesh(renderer, Vector3.right, Vector3.zero, options);
                for (int i = 1; i < result.Count; i++) debris.Add(result[i]);
                Assert.That(result.Count, Is.GreaterThan(1));
            }
            var liveOutputs = new HashSet<Mesh> { renderer.sharedMesh };
            Assert.That(renderer.sharedMesh != null, Is.True);
            Assert.That(renderer.sharedMesh, Is.Not.SameAs(source));
            Assert.That(renderer.bones[0], Is.SameAs(bone.transform));
            for (int i = 0; i < debris.Count; i++)
            {
                var mesh = debris[i].GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh != null, Is.True);
                Assert.That(mesh.vertexCount, Is.GreaterThan(0));
                Assert.That(debris[i].GetComponent<MeshCollider>().sharedMesh, Is.SameAs(mesh));
                Assert.That(mesh.bounds.center.magnitude, Is.LessThan(1e-6f), "Final baked debris should use its own bounds center as pivot.");
                Assert.That(debris[i].GetComponent<Rigidbody>(), Is.Not.Null);
                liveOutputs.Add(mesh);
                if (captureDiagnostics)
                    StringAssert.Contains($"final debris[{i}]: V={mesh.vertexCount}, T={mesh.triangles.Length / 3}, capT={mesh.GetIndexCount(1) / 3}", report);
            }
            if (captureDiagnostics)
                StringAssert.Contains($"final body: V={renderer.sharedMesh.vertexCount}, T={renderer.sharedMesh.triangles.Length / 3}, capT={renderer.sharedMesh.GetIndexCount(1) / 3}", report);
            Assert.That(source != null, Is.True, "The borrowed source mesh must remain alive.");
            Assert.That(source.vertices, Is.EqualTo(sourceVertices));
            Assert.That(source.triangles, Is.EqualTo(sourceTriangles));
            Assert.That(source.boneWeights, Is.EqualTo(sourceWeights));
            var orphaned = new List<string>();
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                if (!existingMeshes.Contains(mesh) && !liveOutputs.Contains(mesh)) orphaned.Add(mesh.name);
            Assert.That(orphaned, Is.Empty, "Generated split and bake inputs must not outlive their last use.");
        }
        finally
        {
            foreach (Renderer item in debris) if (item != null) Object.DestroyImmediate(item.gameObject);
            Object.DestroyImmediate(character);
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                if (!existingMeshes.Contains(mesh)) Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(source);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SliceMesh_ReleasesIslandInputsAndPreservesOutputs(bool detectFloatingFragments)
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous ownership check requires EditMode; runtime Destroy completes at frame end.");
        Mesh source = CreateSkinnedCubeMesh();
        var sourceVertices = source.vertices;
        var sourceTriangles = source.triangles;
        var existingMeshes = new HashSet<Mesh>(Resources.FindObjectsOfTypeAll<Mesh>());
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var root = new GameObject("IslandInputLifetimeTest");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
        try
        {
            var sourceObject = new GameObject("Source");
            sourceObject.transform.SetParent(root.transform, false);
            sourceObject.AddComponent<MeshFilter>().sharedMesh = source;
            sourceObject.AddComponent<Rigidbody>().mass = 2;
            var template = new GameObject("Template", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider), typeof(Rigidbody));
            template.transform.SetParent(root.transform, false);
            var output = new GameObject("Output");
            output.transform.SetParent(root.transform, false);
            Fragmenter.Slice(sourceObject, Vector3.right, Vector3.zero,
                new SliceOptions { detectFloatingFragments = detectFloatingFragments }, template, output.transform);

            Assert.That(output.transform.childCount, Is.EqualTo(2));
            var liveOutputs = new HashSet<Mesh>();
            foreach (Transform child in output.transform)
            {
                Mesh mesh = child.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh != null, Is.True);
                Assert.That(mesh.vertexCount, Is.GreaterThan(0));
                Assert.That(mesh.GetIndexCount(1), Is.GreaterThan(0));
                Assert.That(mesh.bounds.center.magnitude, Is.LessThan(1e-6f), "Final static fragments should use their own bounds center as pivot.");
                Assert.That(child.GetComponent<MeshCollider>().sharedMesh, Is.SameAs(mesh));
                Assert.That(child.GetComponent<Rigidbody>().mass, Is.EqualTo(1).Within(1e-6));
                liveOutputs.Add(mesh);
            }
            Assert.That(source != null, Is.True);
            Assert.That(source.vertices, Is.EqualTo(sourceVertices));
            Assert.That(source.triangles, Is.EqualTo(sourceTriangles));
            var orphaned = new List<string>();
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                if (!existingMeshes.Contains(mesh) && !liveOutputs.Contains(mesh)) orphaned.Add(mesh.name);
            Assert.That(orphaned, Is.Empty, "Only MeshFilter/Collider outputs should remain after splitting.");
            Object.DestroyImmediate(output);
            foreach (Mesh mesh in liveOutputs)
                Assert.That(mesh == null, Is.True, "Deleting static fragments must release their owned output meshes.");
            Assert.That(source != null, Is.True);
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
                if (!existingMeshes.Contains(mesh)) Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(source);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OutputMeshOwnership_RepeatedSkinnedSlicesReleaseReplacedAndDeletedOutputs(bool detectFloatingFragments)
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous lifetime check requires EditMode.");
        Mesh source = CreateSkinnedCubeMesh();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var character = new GameObject("OutputMeshLifetimeTest");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(character, scene);
        var debris = new List<Renderer>();
        try
        {
            var bone = new GameObject("Bone"); bone.transform.SetParent(character.transform, false);
            var renderer = character.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = source; renderer.bones = new[] { bone.transform }; renderer.rootBone = bone.transform;
            var options = new SliceOptions { detectFloatingFragments = detectFloatingFragments };
            Mesh firstBody = null;
            for (int pass = 0; pass < 2; pass++)
            {
                var result = Fragmenter.SliceSkinnedMesh(renderer, pass == 0 ? Vector3.right : Vector3.up, Vector3.zero, options);
                Assert.That(result.Count, Is.GreaterThan(1));
                for (int i = 1; i < result.Count; i++) debris.Add(result[i]);
                if (pass == 0) firstBody = renderer.sharedMesh;
                else Assert.That(firstBody == null, Is.True, "The replaced generated body must be released.");
            }
            foreach (Renderer item in debris)
            {
                Mesh mesh = item.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh != null, Is.True);
                Object.DestroyImmediate(item.gameObject);
                Assert.That(mesh == null, Is.True);
            }
            Mesh finalBody = renderer.sharedMesh;
            Object.DestroyImmediate(character);
            Assert.That(finalBody == null, Is.True);
            Assert.That(source != null, Is.True, "The borrowed source mesh must not be claimed or destroyed.");
        }
        finally
        {
            foreach (Renderer item in debris) if (item != null) Object.DestroyImmediate(item.gameObject);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(source);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void OutputMeshOwnership_SharedInactiveUsersRetainMeshUntilLastObjectIsDeleted(int referenceKind)
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous lifetime check requires EditMode.");
        Mesh mesh = CreateSkinnedCubeMesh();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var owner = new GameObject("MeshOwner", typeof(MeshFilter));
        var peer = new GameObject("SharedMeshUser");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(owner, scene);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(peer, scene);
        try
        {
            owner.GetComponent<MeshFilter>().sharedMesh = mesh;
            GeneratedMeshOwner.Adopt(owner, mesh);
            if (referenceKind == 0) peer.AddComponent<MeshFilter>().sharedMesh = mesh;
            else if (referenceKind == 1) peer.AddComponent<SkinnedMeshRenderer>().sharedMesh = mesh;
            else if (referenceKind == 2) peer.AddComponent<MeshCollider>().sharedMesh = mesh;
            else
            {
                peer.AddComponent<ParticleSystem>();
                var renderer = peer.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode = ParticleSystemRenderMode.Mesh;
                renderer.mesh = mesh;
            }
            peer.SetActive(false);
            Object.DestroyImmediate(owner);
            Assert.That(mesh != null, Is.True, "A surviving user must protect the shared mesh.");
            Object.DestroyImmediate(peer);
            Assert.That(mesh == null, Is.True, "The last user must release the transferred mesh ownership.");
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            if (mesh != null) Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void OutputMeshOwnership_PreservesBuiltInAssetsAndClonedBorrowers()
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous lifetime check requires EditMode.");
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(primitive, scene);
        Mesh generated = CreateSkinnedCubeMesh();
        try
        {
            Mesh asset = primitive.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(GeneratedMeshOwner.Adopt(primitive, asset), Is.Null);
            Object.DestroyImmediate(primitive);
            Assert.That(asset != null, Is.True);

            var owner = new GameObject("GeneratedOwner", typeof(MeshFilter));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(owner, scene);
            owner.GetComponent<MeshFilter>().sharedMesh = generated;
            GeneratedMeshOwner.Adopt(owner, generated);
            var borrower = Object.Instantiate(owner);
            borrower.GetComponent<MeshFilter>().sharedMesh = null;
            Object.DestroyImmediate(borrower);
            Assert.That(generated != null, Is.True, "Cloning an owner must not clone ownership.");
            Object.DestroyImmediate(owner);
            Assert.That(generated == null, Is.True);
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            if (generated != null) Object.DestroyImmediate(generated);
        }
    }

    [Test]
    public void PhysicsFragmentPivot_PreservesCustomMassPropertiesAndWorldGeometry()
    {
        Mesh mesh = CreateSkinnedCubeMesh();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var fragment = new GameObject("CustomPivotPhysicsTest");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(fragment, scene);
        try
        {
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] += new Vector3(2, .5f, -.7f);
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            var transform = fragment.transform;
            transform.position = new Vector3(4, 5, 6);
            transform.rotation = Quaternion.Euler(17, -21, 33);
            transform.localScale = new Vector3(1.2f, .7f, 1.6f);
            var expectedPivot = transform.TransformPoint(mesh.bounds.center);
            var worldVertices = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++) worldVertices[i] = transform.TransformPoint(vertices[i]);
            var triangles = mesh.triangles;
            var normals = mesh.normals;
            var uvs = mesh.uv;
            var tangents = mesh.tangents;
            var weights = mesh.boneWeights;
            var poses = mesh.bindposes;

            var rb = fragment.AddComponent<Rigidbody>();
            rb.mass = 5;
            rb.centerOfMass = new Vector3(.3f, -.2f, .15f);
            rb.inertiaTensor = new Vector3(2, 3, 4);
            rb.inertiaTensorRotation = Quaternion.Euler(11, 9, 17);
            rb.linearVelocity = new Vector3(1, 2, 3);
            rb.angularVelocity = new Vector3(.2f, .3f, .4f);
            var worldCenter = rb.worldCenterOfMass;
            var inertia = rb.inertiaTensor;
            var inertiaRotation = rb.inertiaTensorRotation;
            var velocity = rb.linearVelocity;
            var angularVelocity = rb.angularVelocity;
            var rotation = transform.rotation;
            var scale = transform.localScale;

            typeof(Fragmenter).GetMethod("RecenterPhysicsFragmentPivot",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, new object[] { mesh, transform });
            var collider = fragment.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.convex = true;
            Physics.SyncTransforms();

            Assert.That(mesh.bounds.center.magnitude, Is.LessThan(1e-6f));
            Assert.That(Vector3.Distance(transform.position, expectedPivot), Is.LessThan(1e-6f));
            var rebased = mesh.vertices;
            for (int i = 0; i < rebased.Length; i++)
                Assert.That(Vector3.Distance(transform.TransformPoint(rebased[i]), worldVertices[i]), Is.LessThan(2e-5f));
            Assert.That(Vector3.Distance(rb.worldCenterOfMass, worldCenter), Is.LessThan(2e-5f));
            Assert.That(rb.automaticCenterOfMass, Is.False);
            Assert.That(rb.automaticInertiaTensor, Is.False);
            Assert.That(rb.mass, Is.EqualTo(5));
            Assert.That(rb.inertiaTensor, Is.EqualTo(inertia));
            Assert.That(rb.inertiaTensorRotation, Is.EqualTo(inertiaRotation));
            Assert.That(rb.linearVelocity, Is.EqualTo(velocity));
            Assert.That(rb.angularVelocity, Is.EqualTo(angularVelocity));
            Assert.That(transform.rotation, Is.EqualTo(rotation));
            Assert.That(transform.localScale, Is.EqualTo(scale));
            Assert.That(mesh.triangles, Is.EqualTo(triangles));
            Assert.That(mesh.normals, Is.EqualTo(normals));
            Assert.That(mesh.uv, Is.EqualTo(uvs));
            Assert.That(mesh.tangents, Is.EqualTo(tangents));
            Assert.That(mesh.boneWeights, Is.EqualTo(weights));
            Assert.That(mesh.bindposes, Is.EqualTo(poses));
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void SplitGeneratedMesh_ReleasesInputWhenSplittingThrows()
    {
        if (Application.isPlaying)
            Assert.Ignore("This synchronous ownership check requires EditMode; runtime Destroy completes at frame end.");
        Mesh input = new Mesh();
        Mesh borrowed = CreateSkinnedCubeMesh();
        try
        {
            // No renderer uses this mesh. Bypass index validation to exercise an
            // actual failure inside island extraction, before any islands exist.
            input.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            input.SetIndexBufferParams(3, UnityEngine.Rendering.IndexFormat.UInt32);
            input.SetIndexBufferData(new[] { 0, 1, 99 }, 0, 0, 3,
                UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices);
            input.SetSubMesh(0, new UnityEngine.Rendering.SubMeshDescriptor(0, 3),
                UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices |
                UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds);
            var split = typeof(Fragmenter).GetMethod("SplitGeneratedMeshIntoIslands",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(split, Is.Not.Null);
            var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => split.Invoke(null, new object[] { input }));
            Assert.That(error.InnerException, Is.TypeOf<System.IndexOutOfRangeException>());
            Assert.That(input == null, Is.True, "The owned input must be released even when island extraction throws.");
            Assert.That(borrowed != null, Is.True, "Unrelated source meshes must remain alive.");
            Assert.That(borrowed.vertexCount, Is.GreaterThan(0));
        }
        finally
        {
            if (input != null) Object.DestroyImmediate(input);
            Object.DestroyImmediate(borrowed);
        }
    }

    [TestCase(0)] // Exact paired cut triangles.
    [TestCase(1)] // Different skin weights.
    [TestCase(2)] // Different bind poses.
    [TestCase(3)] // Different cut identity at coincident positions.
    [TestCase(4)] // Only a partial geometric overlap.
    [TestCase(5)] // Same winding/side, not a join.
    [TestCase(6)] // Ambiguous multiplicity.
    [TestCase(7)] // The other half becomes debris.
    [TestCase(8)] // Imported caps have no reliable lineage.
    [TestCase(9)] // Temporary pose coordinates differ; rendered skinning still matches.
    public void ReattachedCutFaces_RequireExactRegionAndSkinning(int difference)
    {
        Mesh source = CreateSkinnedCubeMesh();
        try
        {
            MeshSlicer.SliceWithResult(new FragmentData(source), Vector3.right, Vector3.zero,
                Vector2.one, Vector2.zero, -1, -1, 1001, out var top, out var bottom, false, 0);
            int sm = top.CutFaceSubMeshIndex;
            int capIndices = top.Triangles[sm].Count;
            Assert.That(capIndices, Is.GreaterThan(0));
            if (difference == 1)
                for (int i = 0; i < bottom.CutVertices.Count; i++)
                {
                    var vertex = bottom.CutVertices[i];
                    vertex.boneWeight = new BoneWeight { boneIndex0 = 1, weight0 = 1 };
                    bottom.CutVertices[i] = vertex;
                }
            if (difference == 2) bottom.BindPoses[0] = Matrix4x4.Translate(Vector3.up);
            if (difference == 4)
                for (int i = 0; i < bottom.CutVertices.Count; i++)
                {
                    var vertex = bottom.CutVertices[i];
                    vertex.position *= .5f;
                    vertex.slicePosition *= .5f;
                    bottom.CutVertices[i] = vertex;
                }
            if (difference == 9)
                for (int i = 0; i < bottom.CutVertices.Count; i++)
                {
                    var vertex = bottom.CutVertices[i];
                    vertex.slicePosition += Vector3.up;
                    bottom.CutVertices[i] = vertex;
                }
            for (int i = 0; i < bottom.TriangleProvenances[sm].Count; i++)
            {
                var p = bottom.TriangleProvenances[sm][i];
                if (difference == 3) p.boundaryPairId++;
                if (difference == 5) p.sliceSide = FragmentSliceSide.Top;
                if (difference == 8) p = TriangleProvenance.UnknownCut();
                bottom.TriangleProvenances[sm][i] = p;
            }
            if (difference == 6)
                for (int i = 0, count = bottom.Triangles[sm].Count; i < count; i += 3)
                    bottom.AddTriangle(bottom.Triangles[sm][i], bottom.Triangles[sm][i + 1],
                        bottom.Triangles[sm][i + 2], sm, bottom.GetTriangleProvenance(sm, i / 3));

            var topSurface = top.Triangles[0].ToArray();
            var bottomSurface = bottom.Triangles[0].ToArray();
            var topVertices = top.Vertices.ToArray();
            var bottomVertices = bottom.Vertices.ToArray();
            var topCapVertices = top.CutVertices.ToArray();
            var bottomCapVertices = bottom.CutVertices.ToArray();
            int beforeTriangles = (top.triangleCount + bottom.triangleCount) / 3;
            int beforeVertices = CommittedVertexCount(top) + CommittedVertexCount(bottom);
            int removed = GeometryReconciler.RemoveSharedBodyCutFaces(difference == 7 ?
                new[] { top } : new[] { top, bottom });
            Assert.That(removed, Is.EqualTo(difference == 0 || difference == 9 ? capIndices * 2 / 3 : 0));
            Assert.That(top.Triangles[0], Is.EqualTo(topSurface));
            Assert.That(bottom.Triangles[0], Is.EqualTo(bottomSurface));
            Assert.That(top.Vertices, Is.EqualTo(topVertices));
            Assert.That(bottom.Vertices, Is.EqualTo(bottomVertices));
            Assert.That(top.CutVertices, Is.EqualTo(topCapVertices));
            Assert.That(bottom.CutVertices, Is.EqualTo(bottomCapVertices));
            Assert.That((top.triangleCount + bottom.triangleCount) / 3, Is.EqualTo(beforeTriangles - removed));
            if (difference == 0 || difference == 9)
            {
                Assert.That(top.Triangles[sm], Is.Empty);
                Assert.That(bottom.Triangles[sm], Is.Empty);
                Assert.That(CommittedVertexCount(top) + CommittedVertexCount(bottom), Is.LessThan(beforeVertices));
                using (var combined = new BodyInterfaceMeshes(top, bottom))
                {
                    Assert.That(CountBodyOpenEdges(combined.Combined), Is.Zero);
                    Assert.That(BodySurfaceArea(combined.Combined), Is.EqualTo(24).Within(1e-5f));
                }
                TestContext.WriteLine($"vertices {beforeVertices}->{CommittedVertexCount(top) + CommittedVertexCount(bottom)}; " +
                    $"triangles {beforeTriangles}->{(top.triangleCount + bottom.triangleCount) / 3}; removed caps={removed}");
            }
            else Assert.That(CommittedVertexCount(top) + CommittedVertexCount(bottom), Is.EqualTo(beforeVertices));
        }
        finally { Object.DestroyImmediate(source); }
    }

    [Test]
    public void ReattachedCutFaces_KeepExposedCapsAndPartialMatchesOnRepeatedSlice()
    {
        Mesh source = CreateSkinnedCubeMesh();
        try
        {
            MeshSlicer.SliceWithResult(new FragmentData(source), Vector3.right, Vector3.zero,
                Vector2.one, Vector2.zero, -1, -1, 2001, out var right, out var left, false, 0);
            MeshSlicer.SliceWithResult(right, Vector3.up, Vector3.zero,
                Vector2.one, Vector2.zero, -1, -1, 2002, out var attached, out var debris, false, 0);
            int debrisTriangles = debris.triangleCount;
            var debrisCaps = debris.Triangles[debris.CutFaceSubMeshIndex].ToArray();
            var exposed = new List<int>();
            for (int i = 0; i < attached.TriangleProvenances[attached.CutFaceSubMeshIndex].Count; i++)
                if (attached.GetTriangleProvenance(attached.CutFaceSubMeshIndex, i).boundaryPairId == 2002)
                    exposed.Add(i);
            Assert.That(exposed.Count, Is.GreaterThan(0));
            GeometryReconciler.RemoveSharedBodyCutFaces(new[] { left, attached });
            Assert.That(debris.triangleCount, Is.EqualTo(debrisTriangles));
            Assert.That(debris.Triangles[debris.CutFaceSubMeshIndex], Is.EqualTo(debrisCaps));
            int exposedAfter = attached.TriangleProvenances[attached.CutFaceSubMeshIndex].FindAll(p => p.boundaryPairId == 2002).Count;
            Assert.That(exposedAfter, Is.EqualTo(exposed.Count));
            using (var combined = new BodyInterfaceMeshes(left, attached))
            {
                MeshSlicer.SliceWithResult(new FragmentData(combined.Combined), Vector3.forward,
                    Vector3.zero, Vector2.one, Vector2.zero, out var top, out var bottom, false, 0);
                Assert.That(top.Triangles[top.CutFaceSubMeshIndex].Count, Is.GreaterThan(0));
                Assert.That(bottom.Triangles[bottom.CutFaceSubMeshIndex].Count, Is.GreaterThan(0));
            }
        }
        finally { Object.DestroyImmediate(source); }
    }

    [Test]
    public void ReattachedCutFaces_CompleteJoinPreservesAttributesAndRepeatedCut()
    {
        Mesh source = CreateSkinnedCubeMesh();
        try
        {
            MeshSlicer.SliceWithResult(new FragmentData(source), Vector3.right, Vector3.zero,
                Vector2.one, Vector2.zero, 91, 0, 0, out var top, out var bottom, false, 0);
            Assert.That(GeometryReconciler.RemoveSharedBodyCutFaces(new[] { top, bottom }), Is.GreaterThan(0));
            using (var joined = new BodyInterfaceMeshes(top, bottom))
            {
                Assert.That(joined.Combined.bindposes, Is.EqualTo(source.bindposes));
                foreach (var weight in joined.Combined.boneWeights) Assert.That(weight, Is.EqualTo(source.boneWeights[0]));
                Assert.That(joined.Combined.normals.Length, Is.EqualTo(joined.Combined.vertexCount));
                Assert.That(joined.Combined.uv.Length, Is.EqualTo(joined.Combined.vertexCount));
                Assert.That(joined.Combined.tangents.Length, Is.EqualTo(joined.Combined.vertexCount));
                MeshSlicer.SliceWithResult(new FragmentData(joined.Combined), Vector3.up, Vector3.zero,
                    Vector2.one, Vector2.zero, out var nextTop, out var nextBottom, false, 0);
                Mesh topMesh = nextTop.ToMesh(), bottomMesh = nextBottom.ToMesh();
                try
                {
                    Assert.That(CountBodyOpenEdges(topMesh), Is.Zero);
                    Assert.That(CountBodyOpenEdges(bottomMesh), Is.Zero);
                    Assert.That(BodySurfaceArea(topMesh), Is.EqualTo(16).Within(1e-5f));
                    Assert.That(BodySurfaceArea(bottomMesh), Is.EqualTo(16).Within(1e-5f));
                }
                finally { Object.DestroyImmediate(topMesh); Object.DestroyImmediate(bottomMesh); }
            }
        }
        finally { Object.DestroyImmediate(source); }
    }

    [Test]
    public void ReattachedCutFaces_GridLineageDoesNotChangeBodyBoundaryClassification()
    {
        Mesh source = CreateSkinnedCubeMesh();
        try
        {
            var options = new InteriorFractureOptions
            {
                enabled = true, targetFragmentWorldSize = .5f, maximumGeneratedFragments = 2,
                angleJitterDegrees = 0, positionJitterRatio = 0
            };
            var previousPairs = new HashSet<int>();
            for (int run = 0; run < 2; run++)
            {
                List<FragmentData> pieces = JitteredGridFragmenter.Fragment(new FragmentData(source),
                    Vector3.zero, Vector3.forward, options, Vector2.one, Vector2.zero,
                    null, "retained interface test", 1, 8, 0, out _);
                Assert.That(pieces.Count, Is.EqualTo(2));
                var pairs = new HashSet<int>();
                foreach (FragmentData piece in pieces)
                    foreach (var p in piece.TriangleProvenances[piece.CutFaceSubMeshIndex])
                    {
                        Assert.That(p.IsTrackedCutSurface, Is.False, "Grid faces must not become cage/body connections in selection.");
                        Assert.That(p.boundaryPairId, Is.GreaterThan(0));
                        Assert.That(previousPairs.Contains(p.boundaryPairId), Is.False, "Separate cuts must have distinct lineage.");
                        pairs.Add(p.boundaryPairId);
                    }
                Assert.That(pairs.Count, Is.EqualTo(1));
                var separation = SelectiveFragmentSeparator.Select(pieces, Vector3.zero, 0,
                    new FragmentSeparationOptions { enabled = true, minimumImpactStrength = 1 });
                Assert.That(separation.AttachedFragments.Count, Is.EqualTo(2));
                Assert.That(separation.DetachedFragments, Is.Empty);
                Assert.That(GeometryReconciler.RemoveSharedBodyCutFaces(separation.AttachedFragments), Is.GreaterThan(0));
                using (var joined = new BodyInterfaceMeshes(pieces[0], pieces[1]))
                {
                    Assert.That(CountBodyOpenEdges(joined.Combined), Is.Zero);
                    Assert.That(BodySurfaceArea(joined.Combined), Is.EqualTo(24).Within(1e-5f));
                }
                previousPairs.UnionWith(pairs);
            }
        }
        finally { Object.DestroyImmediate(source); }
    }

    [Test]
    public void ReattachedCutFaces_MirroredCageBoundaryMatchesAfterPoseReset()
    {
        Mesh source = CreateSkinnedCubeMesh();
        try
        {
            var input = new FragmentData(source);
            for (int i = 0; i < input.Vertices.Count; i++)
            {
                var vertex = input.Vertices[i]; vertex.slicePosition += Vector3.up * .25f;
                input.Vertices[i] = vertex;
            }
            MeshSlicer.SliceCageWithResult(input, Vector3.right, Vector3.zero,
                Vector2.one, Vector2.zero, 92, 0, out var outside, out var interior, false, 0);
            MeshSlicer.TriangulateDeferredCutFaces(interior, Vector2.one, Vector2.zero);
            FragmentData body = GeometryReconciler.ReconcileBody(new[] { outside }, interior);
            interior.ResetSlicePositionsToSource();
            Assert.That(GeometryReconciler.RemoveSharedBodyCutFaces(new[] { body, interior }), Is.GreaterThan(0));
            Assert.That(body.Triangles[body.CutFaceSubMeshIndex], Is.Empty);
            Assert.That(interior.Triangles[interior.CutFaceSubMeshIndex], Is.Empty);
            using (var joined = new BodyInterfaceMeshes(body, interior))
            {
                Assert.That(CountBodyOpenEdges(joined.Combined), Is.Zero);
                Assert.That(BodySurfaceArea(joined.Combined), Is.EqualTo(24).Within(1e-5f));
            }
        }
        finally { Object.DestroyImmediate(source); }
    }

    private static int CommittedVertexCount(FragmentData data)
    {
        Mesh mesh = data.ToMesh();
        try { return mesh.vertexCount; }
        finally { Object.DestroyImmediate(mesh); }
    }

    private sealed class BodyInterfaceMeshes : System.IDisposable
    {
        private readonly Mesh first, second;
        internal readonly Mesh Combined;
        internal BodyInterfaceMeshes(FragmentData a, FragmentData b)
        {
            first = a.ToMesh(); second = b.ToMesh();
            Combined = SkinnedMeshBodyCombiner.Combine(new[] { first, second }, a.OriginalSubMeshCount, "RetainedJoinTest");
        }
        public void Dispose()
        { Object.DestroyImmediate(Combined); Object.DestroyImmediate(first); Object.DestroyImmediate(second); }
    }

    private static int CountBodyOpenEdges(Mesh mesh)
    {
        var edges = new Dictionary<(Vector3, Vector3), int>();
        Vector3[] positions = mesh.vertices;
        int[] triangles = mesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
            for (int j = 0; j < 3; j++)
            {
                Vector3 a = positions[triangles[i + j]], b = positions[triangles[i + (j + 1) % 3]];
                var edge = (a, b);
                var reverse = (b, a);
                if (edges.ContainsKey(reverse)) edge = reverse;
                edges.TryGetValue(edge, out int count); edges[edge] = count + 1;
            }
        int open = 0;
        foreach (int count in edges.Values) if (count == 1) open++;
        return open;
    }

    private static float BodySurfaceArea(Mesh mesh)
    {
        Vector3[] points = mesh.vertices;
        int[] triangles = mesh.triangles;
        float area = 0;
        for (int i = 0; i < triangles.Length; i += 3)
            area += Vector3.Cross(points[triangles[i + 1]] - points[triangles[i]],
                points[triangles[i + 2]] - points[triangles[i]]).magnitude * .5f;
        return area;
    }

    [Test]
    public void ReconcileBody_PreservesDistinctTriangulatedCapVertices()
    {
        var bindPoses = new[] { Matrix4x4.identity, Matrix4x4.identity };
        var weights = new BoneWeight { boneIndex0 = 0, weight0 = .75f, boneIndex1 = 1, weight1 = .25f };
        var interior = new FragmentData(4, 6, bindPoses, true, 2);
        var points = new List<MeshVertex>();
        foreach (Vector3 position in new[] { Vector3.zero, new Vector3(4e-6f, 0, 0),
                     new Vector3(4e-6f, 1, 0), Vector3.up })
            points.Add(new MeshVertex(position, Vector3.forward, Vector2.zero,
                new Vector4(1, 0, 0, 1), weights));
        interior.DeferredCutFaces.Add(new DeferredCutFace(points, Vector3.forward,
            TriangleProvenance.Cut(1, 0, 0, 0, 0, FragmentSliceSide.Bottom), false));
        var diagnostics = MeshSlicer.TriangulateDeferredCutFaces(interior, Vector2.one, Vector2.zero);
        Assert.That(diagnostics.GeneratedCapTriangleCount, Is.EqualTo(2));

        var preserved = new FragmentData(3, 3, bindPoses, true, 2);
        foreach (Vector3 position in new[] { new Vector3(2, 0, 0), new Vector3(3, 0, 0), new Vector3(2, 1, 0) })
            preserved.Vertices.Add(new MeshVertex(position, Vector3.forward, Vector2.zero,
                new Vector4(1, 0, 0, 1), weights));
        preserved.AddTriangle(0, 1, 2, 1, TriangleProvenance.Original(0));
        FragmentData body = GeometryReconciler.ReconcileBody(new[] { preserved }, interior);
        var capIndices = new HashSet<int>(body.Triangles[body.CutFaceSubMeshIndex]);
        Assert.That(capIndices.Count, Is.EqualTo(4), "Reconciliation must not collapse distinct cap positions.");

        Mesh bodyMesh = null, combined = null;
        try
        {
            bodyMesh = body.ToMesh();
            combined = SkinnedMeshBodyCombiner.Combine(new[] { bodyMesh }, 2, "CapTransferTest");
            Assert.That(combined.GetTriangles(1).Length, Is.EqualTo(3));
            int[] triangles = combined.GetTriangles(2);
            Assert.That(triangles.Length, Is.EqualTo(6));
            Vector3[] positions = combined.vertices;
            float area = 0;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 cross = Vector3.Cross(positions[triangles[i + 1]] - positions[triangles[i]],
                    positions[triangles[i + 2]] - positions[triangles[i]]);
                Assert.That(cross.z, Is.LessThan(0), "The body cap must have the mirrored winding.");
                area += cross.magnitude * .5f;
            }
            Assert.That(area, Is.EqualTo(4e-6f).Within(1e-10f));
            Assert.That(combined.bindposes, Is.EqualTo(bindPoses));
            foreach (int index in combined.GetTriangles(2))
            {
                Assert.That(combined.normals[index], Is.EqualTo(Vector3.back));
                Assert.That(combined.tangents[index].w, Is.EqualTo(-1));
                Assert.That(combined.boneWeights[index], Is.EqualTo(weights));
                Assert.That(combined.uv[index], Is.EqualTo(new Vector2(positions[index].x, positions[index].y)));
            }
        }
        finally
        {
            if (combined != null) Object.DestroyImmediate(combined);
            if (bodyMesh != null) Object.DestroyImmediate(bodyMesh);
        }
    }

    [Test]
    public void SliceSkinnedMesh_KeepsFirstFragmentSkinnedAndDetachesRemainingFragment()
    {
        GameObject character = new GameObject("Character");
        GameObject boneObject = new GameObject("Bone");
        GameObject meshObject = new GameObject("Body");
        boneObject.transform.SetParent(character.transform);
        meshObject.transform.SetParent(character.transform);

        var sourceRenderer = meshObject.AddComponent<SkinnedMeshRenderer>();
        Mesh sourceMesh = CreateCrossingMesh();
        sourceRenderer.sharedMesh = sourceMesh;
        sourceRenderer.bones = new[] { boneObject.transform };
        sourceRenderer.rootBone = boneObject.transform;

        List<Renderer> fragments = null;
        Mesh firstFragmentMesh = null;
        Mesh bakedFragmentMesh = null;

        try
        {
            var options = new SliceOptions
            {
                textureScale = Vector2.one,
                textureOffset = Vector2.zero,
                detectFloatingFragments = false
            };

            fragments = Fragmenter.SliceSkinnedMesh(
                sourceRenderer,
                Vector3.right,
                Vector3.zero,
                options);

            Assert.That(fragments.Count, Is.EqualTo(2));
            Assert.That(fragments[0], Is.SameAs(sourceRenderer));
            Assert.That(character.activeSelf, Is.True);
            Assert.That(meshObject.activeSelf, Is.True);
            Assert.That(sourceRenderer.sharedMesh, Is.Not.SameAs(sourceMesh));
            //GameCapstoneDesign
            Assert.That(sourceRenderer.sharedMesh.tangents.Length, Is.EqualTo(sourceRenderer.sharedMesh.vertexCount));
            Assert.That(sourceRenderer.sharedMesh.GetVertexBufferStride(0), Is.EqualTo(sourceMesh.GetVertexBufferStride(0)));

            firstFragmentMesh = sourceRenderer.sharedMesh;
            var detachedRenderer = fragments[1] as MeshRenderer;
            Assert.That(detachedRenderer, Is.Not.Null);
            Assert.That(detachedRenderer.GetComponent<SkinnedMeshRenderer>(), Is.Null);
            Assert.That(detachedRenderer.transform.parent, Is.Null);

            var meshFilter = detachedRenderer.GetComponent<MeshFilter>();
            var rigidBody = detachedRenderer.GetComponent<Rigidbody>();
            var boxCollider = detachedRenderer.GetComponent<BoxCollider>();
            Assert.That(meshFilter, Is.Not.Null);
            Assert.That(meshFilter.sharedMesh, Is.Not.Null);
            Assert.That(rigidBody, Is.Not.Null);
            Assert.That(rigidBody.useGravity, Is.True);
            Assert.That(rigidBody.isKinematic, Is.False);
            Assert.That(rigidBody.collisionDetectionMode, Is.EqualTo(CollisionDetectionMode.ContinuousSpeculative));
            Assert.That(boxCollider, Is.Not.Null);
            bakedFragmentMesh = meshFilter.sharedMesh;
        }
        finally
        {
            if (fragments != null && fragments.Count > 1 && fragments[1] != null)
            {
                Object.DestroyImmediate(fragments[1].gameObject);
            }

            Object.DestroyImmediate(character);
            if (firstFragmentMesh != null)
            {
                Object.DestroyImmediate(firstFragmentMesh);
            }
            if (bakedFragmentMesh != null)
            {
                Object.DestroyImmediate(bakedFragmentMesh);
            }
            Object.DestroyImmediate(sourceMesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void LocalCage_ReconcilesOutsidePiecesAndBakesInteriorAsDebris()
    {
        GameObject character = new GameObject("LocalFractureCharacter");
        GameObject boneObject = new GameObject("Bone");
        GameObject meshObject = new GameObject("Body");
        boneObject.transform.SetParent(character.transform);
        meshObject.transform.SetParent(character.transform);

        var sourceRenderer = meshObject.AddComponent<SkinnedMeshRenderer>();
        Mesh sourceMesh = CreateSkinnedCubeMesh();
        sourceRenderer.sharedMesh = sourceMesh;
        sourceRenderer.bones = new[] { boneObject.transform };
        sourceRenderer.rootBone = boneObject.transform;

        LocalFractureResult result = null;
        var generatedMeshes = new HashSet<Mesh>();

        try
        {
            var options = new SliceOptions
            {
                textureScale = Vector2.one,
                textureOffset = Vector2.zero,
                detectFloatingFragments = false
            };

            Vector3 center = new Vector3(0.75f, 0f, 0f);
            Vector3 halfSize = new Vector3(0.5f, 0.5f, 0.5f);
            Plane[] cagePlanes =
            {
                new Plane(Vector3.right, center + Vector3.right * halfSize.x),
                new Plane(Vector3.left, center + Vector3.left * halfSize.x),
                new Plane(Vector3.up, center + Vector3.up * halfSize.y),
                new Plane(Vector3.down, center + Vector3.down * halfSize.y),
                new Plane(Vector3.forward, center + Vector3.forward * halfSize.z),
                new Plane(Vector3.back, center + Vector3.back * halfSize.z)
            };

            //GameCapstoneDesign
            var interiorOptions = new InteriorFractureOptions
            {
                enabled = true,
                targetFragmentWorldSize = 0.5f,
                maximumGeneratedFragments = 8,
                centerBias = 0.65f
            };
            var separationOptions = new FragmentSeparationOptions
            {
                enabled = true,
                minimumImpactStrength = 1f,
                fullSeparationImpactStrength = 5f,
                externalSurfaceWeight = 0.75f,
                bodyConnectionPenalty = 0.5f
            };

            result = Fragmenter.FractureSkinnedMeshLocalCage(
                sourceRenderer,
                cagePlanes,
                options,
                interiorOptions,
                separationOptions,
                new Vector3(1f, 0f, 0f),
                Vector3.left,
                2f);

            Assert.That(result.Succeeded, Is.True);
            //GameCapstoneDesign
            Assert.That(result.BodyRenderers.Count, Is.EqualTo(1));
            //GameCapstoneDesign: adaptive interior subdivision intentionally
            // does not promise a fixed debris count. This test verifies that the
            // extracted interior becomes physical debris, not an exact count.
            Assert.That(result.DebrisRenderers.Count, Is.GreaterThan(0));
            Assert.That(result.BodyRenderers[0], Is.SameAs(sourceRenderer));
            Assert.That(character.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, Is.EqualTo(1));

            foreach (SkinnedMeshRenderer bodyRenderer in result.BodyRenderers)
            {
                Assert.That(bodyRenderer.sharedMesh, Is.Not.Null);
                //GameCapstoneDesign
                Assert.That(bodyRenderer.sharedMesh.tangents.Length, Is.EqualTo(bodyRenderer.sharedMesh.vertexCount));
                Assert.That(bodyRenderer.sharedMesh.GetVertexBufferStride(0), Is.EqualTo(sourceMesh.GetVertexBufferStride(0)));
                Assert.That(bodyRenderer.bones, Is.EqualTo(sourceRenderer.bones));
                Assert.That(bodyRenderer.rootBone, Is.SameAs(sourceRenderer.rootBone));
                Assert.That(bodyRenderer.transform.parent, Is.SameAs(character.transform));
                generatedMeshes.Add(bodyRenderer.sharedMesh);
            }

            MeshRenderer debrisRenderer = result.DebrisRenderers[0];
            Assert.That(debrisRenderer.GetComponent<SkinnedMeshRenderer>(), Is.Null);
            Assert.That(debrisRenderer.transform.parent, Is.Null);
            Assert.That(debrisRenderer.GetComponent<Rigidbody>(), Is.Not.Null);
            Assert.That(debrisRenderer.GetComponent<BoxCollider>(), Is.Not.Null);
            generatedMeshes.Add(debrisRenderer.GetComponent<MeshFilter>().sharedMesh);
        }
        finally
        {
            if (result != null)
            {
                for (int i = 1; i < result.BodyRenderers.Count; i++)
                {
                    if (result.BodyRenderers[i] != null)
                    {
                        Object.DestroyImmediate(result.BodyRenderers[i].gameObject);
                    }
                }

                foreach (MeshRenderer debrisRenderer in result.DebrisRenderers)
                {
                    if (debrisRenderer != null)
                    {
                        Object.DestroyImmediate(debrisRenderer.gameObject);
                    }
                }
            }

            Object.DestroyImmediate(character);
            foreach (Mesh generatedMesh in generatedMeshes)
            {
                if (generatedMesh != null && generatedMesh != sourceMesh)
                {
                    Object.DestroyImmediate(generatedMesh);
                }
            }
            Object.DestroyImmediate(sourceMesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void LocalCage_PreservesDisconnectedSourceIslandOutsideImpactCage()
    {
        GameObject character = new GameObject("IslandAwareCharacter");
        GameObject boneObject = new GameObject("Hips");
        GameObject meshObject = new GameObject("Body");
        boneObject.transform.SetParent(character.transform);
        meshObject.transform.SetParent(character.transform);

        var sourceRenderer = meshObject.AddComponent<SkinnedMeshRenderer>();
        Mesh sourceMesh = CreateTwoIslandSkinnedCubeMesh();
        sourceRenderer.sharedMesh = sourceMesh;
        sourceRenderer.bones = new[] { boneObject.transform };
        sourceRenderer.rootBone = boneObject.transform;

        LocalFractureResult result = null;
        var generatedMeshes = new HashSet<Mesh>();

        try
        {
            var options = new SliceOptions
            {
                textureScale = Vector2.one,
                textureOffset = Vector2.zero,
                detectFloatingFragments = false
            };
            var interiorOptions = new InteriorFractureOptions
            {
                enabled = false,
                targetFragmentWorldSize = 0.5f,
                maximumGeneratedFragments = 8,
                centerBias = 0.65f
            };
            var separationOptions = new FragmentSeparationOptions
            {
                enabled = false
            };

            Vector3 center = new Vector3(3.75f, 0f, 0f);
            Vector3 halfSize = new Vector3(0.5f, 0.5f, 0.5f);
            Plane[] cagePlanes =
            {
                new Plane(Vector3.right, center + Vector3.right * halfSize.x),
                new Plane(Vector3.left, center + Vector3.left * halfSize.x),
                new Plane(Vector3.up, center + Vector3.up * halfSize.y),
                new Plane(Vector3.down, center + Vector3.down * halfSize.y),
                new Plane(Vector3.forward, center + Vector3.forward * halfSize.z),
                new Plane(Vector3.back, center + Vector3.back * halfSize.z)
            };

            result = Fragmenter.FractureSkinnedMeshLocalCage(
                sourceRenderer,
                cagePlanes,
                options,
                interiorOptions,
                separationOptions,
                new Vector3(4f, 0f, 0f),
                Vector3.left,
                10f);

            Assert.That(result.Succeeded, Is.True);
            //GameCapstoneDesign
            Assert.That(result.BodyRenderers.Count, Is.EqualTo(1));
            Assert.That(result.DebrisRenderers.Count, Is.EqualTo(1));
            Assert.That(result.BodyRenderers[0], Is.SameAs(sourceRenderer));
            Assert.That(character.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, Is.EqualTo(1));

            Mesh remainingMesh = sourceRenderer.sharedMesh;
            generatedMeshes.Add(remainingMesh);
            Assert.That(remainingMesh.bounds.min.x, Is.LessThan(-2f));
            Assert.That(remainingMesh.bounds.max.x, Is.GreaterThan(2f));
            Assert.That(remainingMesh.vertexCount, Is.GreaterThan(8));
            Assert.That(remainingMesh.subMeshCount, Is.EqualTo(sourceMesh.subMeshCount + 1));
            foreach (MeshRenderer debrisRenderer in result.DebrisRenderers)
            {
                Mesh debrisMesh = debrisRenderer.GetComponent<MeshFilter>().sharedMesh;
                generatedMeshes.Add(debrisMesh);
                Assert.That(debrisMesh.bounds.center.x, Is.GreaterThan(2f));
            }
        }
        finally
        {
            if (result != null)
            {
                for (int i = 1; i < result.BodyRenderers.Count; i++)
                {
                    if (result.BodyRenderers[i] != null)
                    {
                        Object.DestroyImmediate(result.BodyRenderers[i].gameObject);
                    }
                }

                foreach (MeshRenderer debrisRenderer in result.DebrisRenderers)
                {
                    if (debrisRenderer != null)
                    {
                        Object.DestroyImmediate(debrisRenderer.gameObject);
                    }
                }
            }

            Object.DestroyImmediate(character);
            foreach (Mesh generatedMesh in generatedMeshes)
            {
                if (generatedMesh != null && generatedMesh != sourceMesh)
                {
                    Object.DestroyImmediate(generatedMesh);
                }
            }
            Object.DestroyImmediate(sourceMesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void LocalCageGeometry_IsCollectedAndBoundariesAreClassifiedBeforeRendering()
    {
        Mesh sourceMesh = CreateSkinnedCubeMesh();

        try
        {
            var options = new SliceOptions
            {
                textureScale = Vector2.one,
                textureOffset = Vector2.zero,
                detectFloatingFragments = false
            };

            Vector3 center = new Vector3(0.75f, 0f, 0f);
            Vector3 halfSize = new Vector3(0.5f, 0.5f, 0.5f);
            Plane[] cagePlanes =
            {
                new Plane(Vector3.right, center + Vector3.right * halfSize.x),
                new Plane(Vector3.left, center + Vector3.left * halfSize.x),
                new Plane(Vector3.up, center + Vector3.up * halfSize.y),
                new Plane(Vector3.down, center + Vector3.down * halfSize.y),
                new Plane(Vector3.forward, center + Vector3.forward * halfSize.z),
                new Plane(Vector3.back, center + Vector3.back * halfSize.z)
            };

            LocalFractureGeometry geometry = Fragmenter.ExtractSkinnedMeshLocalCageGeometry(
                sourceMesh,
                cagePlanes,
                options);

            Assert.That(geometry.Succeeded, Is.True, geometry.FailureReason);
            Assert.That(geometry.PreservedBodyParts.Count, Is.GreaterThan(0));
            Assert.That(geometry.InteriorCandidate, Is.Not.Null);
            Assert.That(geometry.ReconciledBody, Is.Not.Null);
            Assert.That(geometry.Boundaries.Count, Is.GreaterThan(0));

            bool foundTemporaryBodyBoundary = false;
            bool foundBodyToInteriorBoundary = false;
            foreach (LocalFractureBoundaryInfo boundary in geometry.Boundaries)
            {
                foundTemporaryBodyBoundary |= boundary.HasTemporaryBodyBoundary;
                foundBodyToInteriorBoundary |= boundary.HasBodyToInteriorBoundary;
            }

            Assert.That(foundTemporaryBodyBoundary, Is.True);
            Assert.That(foundBodyToInteriorBoundary, Is.True);

            //GameCapstoneDesign
            int expectedOriginalTriangleCount = 0;
            foreach (FragmentData bodyPart in geometry.PreservedBodyParts)
            {
                foreach (TriangleProvenance provenance in bodyPart.TriangleProvenances[(int)SlicedMeshSubmesh.Default])
                {
                    if (provenance.surfaceType == FragmentSurfaceType.OriginalSurface)
                    {
                        expectedOriginalTriangleCount++;
                    }
                }
            }

            int expectedExposedCapCount = 0;
            foreach (TriangleProvenance provenance in geometry.InteriorCandidate.TriangleProvenances[(int)SlicedMeshSubmesh.CutFace])
            {
                if (provenance.IsTrackedCutSurface)
                {
                    expectedExposedCapCount++;
                }
            }

            Assert.That(
                geometry.ReconciledBody.TriangleProvenances[(int)SlicedMeshSubmesh.Default].Count,
                Is.EqualTo(expectedOriginalTriangleCount));
            Assert.That(
                geometry.ReconciledBody.TriangleProvenances[(int)SlicedMeshSubmesh.CutFace].Count,
                Is.EqualTo(expectedExposedCapCount));

            var reconciledBoundarySides = new Dictionary<(int operation, int plane, int pair), FragmentSliceSide>();
            foreach (TriangleProvenance provenance in geometry.ReconciledBody.TriangleProvenances[(int)SlicedMeshSubmesh.CutFace])
            {
                Assert.That(provenance.IsTrackedCutSurface, Is.True);
                var key = (provenance.cutOperationId, provenance.cagePlaneId, provenance.boundaryPairId);
                if (reconciledBoundarySides.TryGetValue(key, out FragmentSliceSide existingSide))
                {
                    Assert.That(provenance.sliceSide, Is.EqualTo(existingSide));
                }
                else
                {
                    reconciledBoundarySides.Add(key, provenance.sliceSide);
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(sourceMesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void ConnectivityResolver_KeepsRootWeightedIslandAndDetachesDisconnectedIsland()
    {
        GameObject character = new GameObject("ConnectivityCharacter");
        GameObject hipsObject = new GameObject("mixamorig:Hips");
        GameObject armObject = new GameObject("mixamorig:RightArm");
        GameObject meshObject = new GameObject("Body");
        hipsObject.transform.SetParent(character.transform);
        armObject.transform.SetParent(hipsObject.transform);
        meshObject.transform.SetParent(character.transform);

        var renderer = meshObject.AddComponent<SkinnedMeshRenderer>();
        Mesh sourceMesh = CreateDisconnectedSkinnedMesh();
        renderer.sharedMesh = sourceMesh;
        renderer.bones = new[] { hipsObject.transform, armObject.transform };
        renderer.rootBone = hipsObject.transform;

        SkinnedMeshConnectivityResult result = null;
        try
        {
            result = SkinnedMeshConnectivityResolver.Resolve(renderer, sourceMesh);

            Assert.That(result.WasSplit, Is.True);
            Assert.That(result.AnimatedBodyMesh, Is.Not.SameAs(sourceMesh));
            Assert.That(result.DetachedMeshes.Count, Is.EqualTo(1));
            Assert.That(result.AnimatedBodyMesh.bounds.center.x, Is.LessThan(0f));
            Assert.That(result.DetachedMeshes[0].bounds.center.x, Is.GreaterThan(0f));
            Assert.That(result.AnimatedBodyMesh.subMeshCount, Is.EqualTo(2));
            Assert.That(result.DetachedMeshes[0].subMeshCount, Is.EqualTo(2));
            Assert.That(result.AnimatedBodyMesh.bindposes.Length, Is.EqualTo(2));
            Assert.That(
                result.AnimatedBodyMesh.boneWeights.Length,
                Is.EqualTo(result.AnimatedBodyMesh.vertexCount));
        }
        finally
        {
            if (result != null)
            {
                if (result.AnimatedBodyMesh != null && result.AnimatedBodyMesh != sourceMesh)
                {
                    Object.DestroyImmediate(result.AnimatedBodyMesh);
                }

                foreach (Mesh detachedMesh in result.DetachedMeshes)
                {
                    Object.DestroyImmediate(detachedMesh);
                }
            }

            Object.DestroyImmediate(character);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void ConnectivityResolver_LeavesConnectedBodyMeshUnchanged()
    {
        GameObject character = new GameObject("ConnectedCharacter");
        GameObject hipsObject = new GameObject("Hips");
        GameObject meshObject = new GameObject("Body");
        hipsObject.transform.SetParent(character.transform);
        meshObject.transform.SetParent(character.transform);

        var renderer = meshObject.AddComponent<SkinnedMeshRenderer>();
        Mesh sourceMesh = CreateSkinnedCubeMesh();
        renderer.sharedMesh = sourceMesh;
        renderer.bones = new[] { hipsObject.transform };
        renderer.rootBone = hipsObject.transform;

        try
        {
            SkinnedMeshConnectivityResult result =
                SkinnedMeshConnectivityResolver.Resolve(renderer, sourceMesh);

            Assert.That(result.WasSplit, Is.False);
            Assert.That(result.AnimatedBodyMesh, Is.SameAs(sourceMesh));
            Assert.That(result.DetachedMeshes, Is.Empty);
        }
        finally
        {
            Object.DestroyImmediate(character);
            Object.DestroyImmediate(sourceMesh);
        }
    }

    private static Mesh CreateCrossingMesh()
    {
        var mesh = new Mesh { name = "SkinnedSliceTestMesh" };
        mesh.vertices = new[]
        {
            new Vector3(-1f, -1f, 0f),
            new Vector3(1f, -1f, 0f),
            new Vector3(1f, 1f, 0f),
            new Vector3(-1f, 1f, 0f)
        };
        mesh.normals = new[]
        {
            Vector3.forward,
            Vector3.forward,
            Vector3.forward,
            Vector3.forward
        };
        mesh.uv = new[]
        {
            Vector2.zero,
            Vector2.right,
            Vector2.one,
            Vector2.up
        };
        //GameCapstoneDesign
        mesh.tangents = new[]
        {
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f)
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.bindposes = new[] { Matrix4x4.identity };

        var boneWeight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        mesh.boneWeights = new[] { boneWeight, boneWeight, boneWeight, boneWeight };
        mesh.RecalculateBounds();
        return mesh;
    }

    //GameCapstoneDesign
    private static Mesh CreateDisconnectedSkinnedMesh()
    {
        var mesh = new Mesh { name = "DisconnectedSkinnedMesh" };
        mesh.vertices = new[]
        {
            new Vector3(-2f, -1f, 0f),
            new Vector3(-1f, -1f, 0f),
            new Vector3(-1.5f, 1f, 0f),
            new Vector3(1f, -1f, 0f),
            new Vector3(3f, -1f, 0f),
            new Vector3(3f, 1f, 0f),
            new Vector3(1f, 1f, 0f)
        };

        var normals = new Vector3[mesh.vertexCount];
        var uvs = new Vector2[mesh.vertexCount];
        var tangents = new Vector4[mesh.vertexCount];
        var weights = new BoneWeight[mesh.vertexCount];
        for (int i = 0; i < mesh.vertexCount; i++)
        {
            normals[i] = Vector3.forward;
            tangents[i] = new Vector4(1f, 0f, 0f, 1f);
            weights[i] = i < 3
                ? new BoneWeight { boneIndex0 = 0, weight0 = 1f }
                : new BoneWeight { boneIndex0 = 1, weight0 = 1f };
        }

        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.tangents = tangents;
        mesh.subMeshCount = 2;
        mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
        mesh.SetTriangles(new[] { 3, 4, 5, 3, 5, 6 }, 1);
        mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
        mesh.boneWeights = weights;
        mesh.RecalculateBounds();
        return mesh;
    }

    //GameCapstoneDesign
    private static Mesh CreateTwoIslandSkinnedCubeMesh()
    {
        Mesh cube = CreateSkinnedCubeMesh();
        Vector3[] cubeVertices = cube.vertices;
        Vector3[] cubeNormals = cube.normals;
        Vector2[] cubeUvs = cube.uv;
        Vector4[] cubeTangents = cube.tangents;
        int[] cubeTriangles = cube.triangles;

        var vertices = new Vector3[cubeVertices.Length * 2];
        var normals = new Vector3[cubeNormals.Length * 2];
        var uvs = new Vector2[cubeUvs.Length * 2];
        var tangents = new Vector4[cubeTangents.Length * 2];
        var boneWeights = new BoneWeight[vertices.Length];
        var triangles = new int[cubeTriangles.Length * 2];
        var rootWeight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };

        for (int island = 0; island < 2; island++)
        {
            int vertexOffset = island * cubeVertices.Length;
            int triangleOffset = island * cubeTriangles.Length;
            float xOffset = island == 0 ? -3f : 3f;

            for (int i = 0; i < cubeVertices.Length; i++)
            {
                vertices[vertexOffset + i] = cubeVertices[i] + Vector3.right * xOffset;
                normals[vertexOffset + i] = cubeNormals[i];
                uvs[vertexOffset + i] = cubeUvs[i];
                tangents[vertexOffset + i] = cubeTangents[i];
                boneWeights[vertexOffset + i] = rootWeight;
            }

            for (int i = 0; i < cubeTriangles.Length; i++)
            {
                triangles[triangleOffset + i] = cubeTriangles[i] + vertexOffset;
            }
        }

        var mesh = new Mesh { name = "TwoIslandSkinnedCubes" };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.tangents = tangents;
        mesh.triangles = triangles;
        mesh.bindposes = new[] { Matrix4x4.identity };
        mesh.boneWeights = boneWeights;
        mesh.RecalculateBounds();

        Object.DestroyImmediate(cube);
        return mesh;
    }

    //GameCapstoneDesign
    private static Mesh CreateSkinnedCubeMesh()
    {
        var mesh = new Mesh { name = "LocalFractureCube" };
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
            new Vector3(-1f, -1f, -1f).normalized,
            new Vector3(1f, -1f, -1f).normalized,
            new Vector3(1f, 1f, -1f).normalized,
            new Vector3(-1f, 1f, -1f).normalized,
            new Vector3(-1f, -1f, 1f).normalized,
            new Vector3(1f, -1f, 1f).normalized,
            new Vector3(1f, 1f, 1f).normalized,
            new Vector3(-1f, 1f, 1f).normalized
        };
        mesh.uv = new[]
        {
            Vector2.zero,
            Vector2.right,
            Vector2.one,
            Vector2.up,
            Vector2.zero,
            Vector2.right,
            Vector2.one,
            Vector2.up
        };
        //GameCapstoneDesign
        mesh.tangents = new[]
        {
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(1f, 0f, 0f, 1f)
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
        mesh.bindposes = new[] { Matrix4x4.identity };

        var boneWeight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        mesh.boneWeights = new[]
        {
            boneWeight,
            boneWeight,
            boneWeight,
            boneWeight,
            boneWeight,
            boneWeight,
            boneWeight,
            boneWeight
        };
        mesh.RecalculateBounds();
        return mesh;
    }
}
