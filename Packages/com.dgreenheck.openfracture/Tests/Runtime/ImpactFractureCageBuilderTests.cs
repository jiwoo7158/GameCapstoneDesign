using NUnit.Framework;
using UnityEngine;

//GameCapstoneDesign
public sealed class ImpactFractureCageBuilderTests
{
    [TestCase(3, false)]
    [TestCase(4, false)]
    [TestCase(6, false)]
    [TestCase(10, false)]
    [TestCase(16, false)]
    [TestCase(4, true)]
    [TestCase(10, true)]
    public void SurfaceCage_HasTenDistinctSidesAndIndexedClosedRings(int corners, bool transformed)
    {
        VerifySurfaceCage(corners, transformed, 0);
    }

    [TestCase(1, false)] // Former fallback has a component along depth.
    [TestCase(1, true)]
    [TestCase(2, false)] // Former fallback projects to zero; use depth directly.
    [TestCase(2, true)]
    [TestCase(3, false)] // Already perpendicular fallback retains its direction.
    public void SurfaceCage_FallbackAxesPreserveIndexedGeometry(int frameCase, bool transformed)
    {
        VerifySurfaceCage(10, transformed, frameCase);
    }

    private static void VerifySurfaceCage(int corners, bool transformed, int frameCase)
    {
        var meshObject = new GameObject("SurfaceCageMesh");
        var mesh = new Mesh();
        try
        {
            if (transformed)
            {
                meshObject.transform.SetPositionAndRotation(new Vector3(3, -2, 4), Quaternion.Euler(12, 31, 9));
                meshObject.transform.localScale = new Vector3(2, 1.5f, .75f);
            }
            var propagation = new ImpactSurfacePropagationResult();
            var outline = new Vector3[corners];
            float frameSign = frameCase == 1 || frameCase == 3 ? -1 : 1;
            for (int i = 0; i < corners; i++)
            {
                float angle = i * Mathf.PI * 2 / corners;
                outline[i] = new Vector3(.8f * Mathf.Cos(angle), .5f * Mathf.Sin(angle), 0) * frameSign;
            }
            mesh.vertices = outline;
            for (int i = 0; i < corners; i++)
                propagation.Add(new ImpactSurfaceTriangle(new TriangleRecord
                {
                    World0 = meshObject.transform.TransformPoint(Vector3.zero),
                    World1 = meshObject.transform.TransformPoint(outline[i]),
                    World2 = meshObject.transform.TransformPoint(outline[(i + 1) % corners])
                }, 0, 1));
            Vector3 direction = meshObject.transform.forward;
            Vector3 localNormal = frameCase == 1 ? new Vector3(.3f, .4f, -1).normalized :
                frameCase == 2 ? Vector3.left : Vector3.back;
            Vector3 surfaceNormal = meshObject.transform.worldToLocalMatrix.transpose.MultiplyVector(localNormal).normalized;
            Vector3 shapeAxis = frameCase == 0 ? meshObject.transform.right :
                frameCase == 3 ? Vector3.zero : direction;
            float tangentScale = transformed ? 1.7f : 1;
            float bitangentScale = transformed ? .6f : 1;
            Assert.That(ImpactFractureCageBuilder.TryCreateSurfaceRegionPlanes(
                meshObject.transform, mesh, propagation, meshObject.transform.position,
                surfaceNormal, direction, 1, 1, shapeAxis,
                tangentScale, bitangentScale, out Plane[] planes), Is.True);
            Assert.That(planes.Length, Is.EqualTo(12));

            // Fixed incidence: A[i] = side[i-1] / side[i] / entry,
            // B[i] = side[i-1] / side[i] / exit. No plane-combination search.
            var vertices = new Vector3[20];
            for (int i = 0; i < 10; i++)
                for (int end = 0; end < 2; end++)
                {
                    Plane a = planes[(i + 9) % 10], b = planes[i], c = planes[10 + end];
                    Vector3 bc = Vector3.Cross(b.normal, c.normal);
                    float denominator = Vector3.Dot(a.normal, bc);
                    Assert.That(Mathf.Abs(denominator), Is.GreaterThan(1e-7f));
                    Vector3 vertex = (-a.distance * bc - b.distance * Vector3.Cross(c.normal, a.normal) -
                        c.distance * Vector3.Cross(a.normal, b.normal)) / denominator;
                    vertices[i + end * 10] = vertex;
                    for (int face = 0; face < 12; face++)
                    {
                        float distance = planes[face].GetDistanceToPoint(vertex);
                        Assert.That(distance, Is.LessThanOrEqualTo(1e-5f));
                        if (face != (i + 9) % 10 && face != i && face != 10 + end)
                            Assert.That(distance, Is.LessThan(-1e-6f), "Every ring vertex has exactly three incident faces.");
                    }
                }
            var edges = new System.Collections.Generic.HashSet<(int, int)>();
            for (int i = 0; i < 10; i++)
            {
                int next = (i + 1) % 10;
                AddEdge(i, next); AddEdge(i + 10, next + 10); AddEdge(i, i + 10);
                Assert.That(Vector3.Cross(vertices[next] - vertices[i], vertices[i + 10] - vertices[i]).magnitude,
                    Is.GreaterThan(1e-6f), "Each side has nonzero area.");
                for (int j = i + 1; j < 20; j++)
                    Assert.That((vertices[i] - vertices[j]).sqrMagnitude, Is.GreaterThan(1e-12f));
            }
            Assert.That(edges.Count, Is.EqualTo(30));
            float depth = meshObject.transform.InverseTransformVector(direction).magnitude;
            float radius = meshObject.transform.InverseTransformVector(meshObject.transform.right *
                Mathf.Max(tangentScale, bitangentScale)).magnitude;
            float captureMargin = Mathf.Min(radius * .2f, depth * .125f);
            Assert.That(planes[10].GetDistanceToPoint(Vector3.back * captureMargin), Is.EqualTo(0).Within(1e-5f));
            Assert.That(planes[11].GetDistanceToPoint(Vector3.forward * (depth * .9f)), Is.EqualTo(0).Within(1e-5f));
            Vector3 apex = Vector3.forward * (depth * 1.15f);
            for (int i = 0; i < 10; i++)
                Assert.That(planes[i].GetDistanceToPoint(apex), Is.EqualTo(0).Within(1e-5f));
            // Keep every propagated corner after directional scale, even when
            // extra supporting directions trim the padded exterior corners.
            if (corners <= 10)
            {
                foreach (Vector3 point in outline)
                    for (int i = 0; i < 10; i++)
                        Assert.That(planes[i].GetDistanceToPoint(new Vector3(point.x * tangentScale,
                            point.y * bitangentScale, 0)), Is.LessThanOrEqualTo(1e-5f));
                // Every former side plane remains. Extra directions can only
                // trim its padded corners; ten-sided input keeps its geometry.
                float maximumRadius = 0;
                foreach (Vector3 point in outline)
                    maximumRadius = Mathf.Max(maximumRadius,
                        new Vector2(point.x * tangentScale, point.y * bitangentScale).magnitude);
                float padding = Mathf.Max(maximumRadius * .04f, .00001f);
                for (int i = 0; i < corners; i++)
                {
                    Vector3 first = new Vector3(outline[i].x * tangentScale, outline[i].y * bitangentScale, 0);
                    Vector3 next = outline[(i + 1) % corners];
                    Vector3 edge = new Vector3(next.x * tangentScale, next.y * bitangentScale, 0) - first;
                    first += new Vector3(edge.y, -edge.x, 0).normalized * padding;
                    Vector3 normal = Vector3.Cross(edge, apex - first).normalized;
                    var oldPlane = new Plane(normal, first);
                    bool matched = false;
                    for (int face = 0; face < 10; face++)
                        matched |= Vector3.Dot(planes[face].normal, oldPlane.normal) > 1 - 1e-6f &&
                            Mathf.Abs(planes[face].distance - oldPlane.distance) < 1e-5f;
                    Assert.That(matched, Is.True, "Every existing padded support plane is preserved.");
                }
            }

            void AddEdge(int a, int b)
            {
                Assert.That((vertices[a] - vertices[b]).sqrMagnitude, Is.GreaterThan(1e-12f));
                edges.Add(a < b ? (a, b) : (b, a));
            }
        }
        finally
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(meshObject);
        }
    }

    [Test]
    public void ImpactCage_UsesCollisionPointDirectionAndRange()
    {
        GameObject meshObject = new GameObject("ImpactCageMesh");

        try
        {
            bool created = ImpactFractureCageBuilder.TryCreateBoxCagePlanes(
                meshObject.transform,
                Vector3.zero,
                Vector3.back,
                Vector3.forward,
                0.5f,
                2f,
                out Plane[] planes);

            Assert.That(created, Is.True);
            Assert.That(planes, Has.Length.EqualTo(6));

            //GameCapstoneDesign: radius 0.5 produces a 0.1 surface capture margin.
            Vector3 expectedCenter = Vector3.forward * 0.95f;
            foreach (Plane plane in planes)
            {
                Assert.That(plane.GetDistanceToPoint(expectedCenter), Is.LessThanOrEqualTo(0.0001f));
            }

            Assert.That(planes[0].GetDistanceToPoint(Vector3.right), Is.GreaterThan(0f));
            Assert.That(planes[4].GetDistanceToPoint(Vector3.forward * 2.1f), Is.GreaterThan(0f));
            Assert.That(planes[5].GetDistanceToPoint(Vector3.back * 0.05f), Is.LessThanOrEqualTo(0f));
            Assert.That(planes[5].GetDistanceToPoint(Vector3.back * 0.11f), Is.GreaterThan(0f));
        }
        finally
        {
            Object.DestroyImmediate(meshObject);
        }
    }

    [Test]
    public void ImpactCage_ConvertsWorldPlanesToMeshLocalSpace()
    {
        GameObject meshObject = new GameObject("TransformedImpactCageMesh");

        try
        {
            meshObject.transform.SetPositionAndRotation(
                new Vector3(3f, 2f, -4f),
                Quaternion.Euler(10f, 35f, 5f));
            meshObject.transform.localScale = new Vector3(2f, 1.5f, 0.75f);

            Vector3 impactPoint = meshObject.transform.TransformPoint(new Vector3(0.2f, 0.1f, -0.3f));
            Vector3 direction = meshObject.transform.forward;

            bool created = ImpactFractureCageBuilder.TryCreateBoxCagePlanes(
                meshObject.transform,
                impactPoint,
                -direction,
                direction,
                0.4f,
                0.8f,
                out Plane[] planes);

            Assert.That(created, Is.True);

            //GameCapstoneDesign: radius 0.4 produces a 0.08 surface capture margin.
            Vector3 worldCenter = impactPoint + direction * 0.36f;
            Vector3 localCenter = meshObject.transform.InverseTransformPoint(worldCenter);
            foreach (Plane plane in planes)
            {
                Assert.That(plane.GetDistanceToPoint(localCenter), Is.LessThanOrEqualTo(0.0001f));
            }
        }
        finally
        {
            Object.DestroyImmediate(meshObject);
        }
    }

    [Test]
    public void ImpactCage_RejectsInvalidInput()
    {
        GameObject meshObject = new GameObject("InvalidImpactCageMesh");

        try
        {
            bool created = ImpactFractureCageBuilder.TryCreateBoxCagePlanes(
                meshObject.transform,
                Vector3.zero,
                Vector3.up,
                Vector3.zero,
                0.5f,
                1f,
                out Plane[] planes);

            Assert.That(created, Is.False);
            Assert.That(planes, Is.Null);
        }
        finally
        {
            Object.DestroyImmediate(meshObject);
        }
    }
}
