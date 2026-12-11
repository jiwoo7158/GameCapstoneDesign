using NUnit.Framework;
using UnityEngine;

//GameCapstoneDesign
public sealed class SkinnedMeshPoseMapperTests
{
    [Test]
    public void ImpactMapping_MapsAnimatedTriangleBackToSourceMesh()
    {
        GameObject rendererObject = new GameObject("PoseMapperRenderer");
        GameObject boneObject = new GameObject("PoseMapperBone");
        Mesh mesh = null;

        try
        {
            boneObject.transform.SetParent(rendererObject.transform, false);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
            mesh = new Mesh
            {
                name = "PoseMapperTriangle",
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up
                },
                normals = new[]
                {
                    Vector3.forward,
                    Vector3.forward,
                    Vector3.forward
                },
                triangles = new[] { 0, 1, 2 },
                boneWeights = new[]
                {
                    FullWeight(0),
                    FullWeight(0),
                    FullWeight(0)
                },
                bindposes = new[]
                {
                    boneObject.transform.worldToLocalMatrix *
                    rendererObject.transform.localToWorldMatrix
                }
            };
            mesh.RecalculateBounds();

            renderer.sharedMesh = mesh;
            renderer.bones = new[] { boneObject.transform };
            renderer.rootBone = boneObject.transform;
            renderer.updateWhenOffscreen = true;

            boneObject.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            Vector3 sourcePoint = new Vector3(0.25f, 0.25f, 0f);
            Vector3 posedWorldPoint = boneObject.transform.TransformPoint(sourcePoint);
            Vector3 posedWorldNormal = boneObject.transform.TransformDirection(Vector3.forward);
            Vector3 posedTravelDirection = -posedWorldNormal;

            bool mapped = SkinnedMeshPoseMapper.TryMapImpact(
                renderer,
                posedWorldPoint,
                posedWorldNormal,
                posedTravelDirection,
                out SkinnedMeshPoseMapper.ImpactMapping mapping);

            Assert.That(mapped, Is.True);
            Assert.That(mapping.SourceLocalPoint.x, Is.EqualTo(sourcePoint.x).Within(0.0001f));
            Assert.That(mapping.SourceLocalPoint.y, Is.EqualTo(sourcePoint.y).Within(0.0001f));
            Assert.That(mapping.SourceLocalPoint.z, Is.EqualTo(sourcePoint.z).Within(0.0001f));
            Assert.That(
                Vector3.Dot(mapping.SourceLocalSurfaceNormal, Vector3.forward),
                Is.GreaterThan(0.999f));
            Assert.That(
                Vector3.Dot(mapping.SourceLocalTravelDirection, Vector3.back),
                Is.GreaterThan(0.999f));
            Assert.That(mapping.SurfaceDistance, Is.LessThan(0.0001f));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(boneObject);
            Object.DestroyImmediate(rendererObject);
        }
    }

    //GameCapstoneDesign
    [Test]
    public void ImpactMapping_SelectsFirstSurfaceAlongProjectilePath()
    {
        GameObject rendererObject = new GameObject("PoseMapperLayeredRenderer");
        GameObject boneObject = new GameObject("PoseMapperLayeredBone");
        Mesh mesh = null;

        try
        {
            boneObject.transform.SetParent(rendererObject.transform, false);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();
            mesh = new Mesh
            {
                name = "PoseMapperLayeredTriangles",
                vertices = new[]
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(1f, 0f, 0f),
                    new Vector3(0f, 1f, 0f),
                    new Vector3(0f, 0f, 1f),
                    new Vector3(1f, 0f, 1f),
                    new Vector3(0f, 1f, 1f)
                },
                triangles = new[] { 0, 1, 2, 3, 4, 5 },
                boneWeights = new[]
                {
                    FullWeight(0), FullWeight(0), FullWeight(0),
                    FullWeight(0), FullWeight(0), FullWeight(0)
                },
                bindposes = new[]
                {
                    boneObject.transform.worldToLocalMatrix *
                    rendererObject.transform.localToWorldMatrix
                }
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            renderer.sharedMesh = mesh;
            renderer.bones = new[] { boneObject.transform };
            renderer.rootBone = boneObject.transform;
            renderer.updateWhenOffscreen = true;

            bool mapped = SkinnedMeshPoseMapper.TryMapImpact(
                renderer,
                new Vector3(0.2f, 0.2f, 0.5f),
                Vector3.back,
                Vector3.forward,
                1f,
                out SkinnedMeshPoseMapper.ImpactMapping mapping);

            Assert.That(mapped, Is.True);
            Assert.That(mapping.TriangleIndex, Is.EqualTo(0));
            Assert.That(mapping.SourceLocalPoint.z, Is.EqualTo(0f).Within(0.0001f));
        }
        finally
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(boneObject);
            Object.DestroyImmediate(rendererObject);
        }
    }

    private static BoneWeight FullWeight(int boneIndex)
    {
        return new BoneWeight
        {
            boneIndex0 = boneIndex,
            weight0 = 1f
        };
    }
}
