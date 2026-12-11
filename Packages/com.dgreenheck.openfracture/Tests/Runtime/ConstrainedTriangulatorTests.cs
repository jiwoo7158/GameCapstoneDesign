using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class ConstrainedTriangulatorTests
{
    [TestCase(0f)]
    [TestCase(1000000f)]
    public void Projection_PreservesTranslatedConcaveBoundary(float offset)
    {
        var shape = new[] { new Vector2(0, 0), new Vector2(3, 3), new Vector2(0, 6),
            new Vector2(-1, 5), new Vector2(1, 3), new Vector2(0, 2),
            new Vector2(-2, 4), new Vector2(-3, 3) };
        var points = new List<MeshVertex>();
        var edges = new List<EdgeConstraint>();
        for (int i = 0; i < shape.Length; i++)
        {
            points.Add(new MeshVertex(new Vector3(offset + shape[i].x / 16f,
                offset + shape[i].y / 16f, 0)));
            edges.Add(new EdgeConstraint(i, (i + 1) % shape.Length));
        }
        var triangulator = new ConstrainedTriangulator(points, edges, Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.That(triangulator.ConstraintsSatisfied, Is.True, triangulator.ConstraintFailureReason);
        Assert.That(triangles.Length, Is.EqualTo(18));
        float area = 0;
        for (int i = 0; i < triangles.Length; i += 3)
            area += Vector3.Cross(points[triangles[i + 1]].position - points[triangles[i]].position,
                points[triangles[i + 2]].position - points[triangles[i]].position).magnitude * .5f;
        Assert.That(area, Is.EqualTo(0.0546875f).Within(1e-7f));
    }

    [Test]
    public void TestNullInputPoints()
    {
        var triangulator = new ConstrainedTriangulator(null, new List<EdgeConstraint>(), Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestNullConstraints()
    {
        var triangulator = new ConstrainedTriangulator(new List<MeshVertex>(), null, Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestEmptyInputPoints()
    {
        var triangulator = new ConstrainedTriangulator(new List<MeshVertex>(), new List<EdgeConstraint>(), Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestLessThanThreeInputPoints()
    {
        List<MeshVertex> points = new List<MeshVertex>();
        points.Add(new MeshVertex(Vector3.zero));
        points.Add(new MeshVertex(Vector3.one));

        var triangulator = new ConstrainedTriangulator(points, new List<EdgeConstraint>(), Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestUnconstrainedConvexPolygons()
    {
        // This test generates points for regular convex polygons of n = 3 to n = 20
        // and verifies the triangulation is correct. Each polygon has a vertex in its
        // center as well to ensure the triangulation is identical between runs.
        for (int n = 3; n <= 20; n++)
        {
            // Create the points of the polygon
            List<MeshVertex> points = new List<MeshVertex>();
            
            // Add an additional center point
            points.Add(new MeshVertex(Vector3.zero));

            for (int i = 0; i < n; i++)
            {   
                float angle = ((float)i / (float)n) * 2f * Mathf.PI;
                points.Add(new MeshVertex(new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f)));
            }

            var triangulator = new ConstrainedTriangulator(points, new List<EdgeConstraint>(), Vector3.forward);
            int[] triangles = triangulator.Triangulate();

            // Verify the triangulation has the correct number of triangles
            Assert.AreEqual(3 * n, triangles.Length);

            for (int i = 0; i < triangles.Length; i += 3)
            {
                // Verify each contains the origin point
                Assert.True(triangles[i] == 0 || triangles[i + 1] == 0 || triangles[i + 2] == 0);

                // Verify the other two vertices are adjacent and wound clockwise
                if (triangles[i] == 0)
                {
                    Assert.AreEqual(triangles[i + 2], GetAdjacentVertex(triangles[i + 1], points.Count));
                }
                else if (triangles[i + 1] == 0)
                {
                    Assert.AreEqual(triangles[i], GetAdjacentVertex(triangles[i + 2], points.Count));
                }
                else if (triangles[i + 2] == 0)
                {
                    Assert.AreEqual(triangles[i + 1], GetAdjacentVertex(triangles[i], points.Count));
                }
            }
        }
    }

    //GameCapstoneDesign
    [Test]
    public void ConstraintDirection_DoesNotChangeFilledRegion()
    {
        var points = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(-1f, -1f, 0f)),
            new MeshVertex(new Vector3(1f, -1f, 0f)),
            new MeshVertex(new Vector3(1f, 1f, 0f)),
            new MeshVertex(new Vector3(-1f, 1f, 0f))
        };
        var forward = new List<EdgeConstraint>
        {
            new EdgeConstraint(0, 1),
            new EdgeConstraint(1, 2),
            new EdgeConstraint(2, 3),
            new EdgeConstraint(3, 0)
        };
        var reversed = new List<EdgeConstraint>
        {
            new EdgeConstraint(1, 0),
            new EdgeConstraint(2, 1),
            new EdgeConstraint(3, 2),
            new EdgeConstraint(0, 3)
        };

        int[] forwardTriangles = new ConstrainedTriangulator(
            points,
            forward,
            Vector3.forward).Triangulate();
        int[] reversedTriangles = new ConstrainedTriangulator(
            points,
            reversed,
            Vector3.forward).Triangulate();

        Assert.That(forwardTriangles.Length, Is.EqualTo(6));
        Assert.That(reversedTriangles.Length, Is.EqualTo(forwardTriangles.Length));
    }

    //GameCapstoneDesign
    [Test]
    public void ConcaveBoundary_DiscardsTrianglesOutsideCutRegion()
    {
        var points = new List<MeshVertex>
        {
            new MeshVertex(new Vector3(0f, 0f, 0f)),
            new MeshVertex(new Vector3(2f, 0f, 0f)),
            new MeshVertex(new Vector3(2f, 1f, 0f)),
            new MeshVertex(new Vector3(1f, 1f, 0f)),
            new MeshVertex(new Vector3(1f, 2f, 0f)),
            new MeshVertex(new Vector3(0f, 2f, 0f))
        };
        var constraints = new List<EdgeConstraint>();
        for (int i = 0; i < points.Count; i++)
        {
            constraints.Add(new EdgeConstraint(i, (i + 1) % points.Count));
        }

        int[] triangles = new ConstrainedTriangulator(
            points,
            constraints,
            Vector3.forward).Triangulate();

        Assert.That(triangles.Length, Is.EqualTo((points.Count - 2) * 3));
        float area = 0f;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = points[triangles[i]].position;
            Vector3 b = points[triangles[i + 1]].position;
            Vector3 c = points[triangles[i + 2]].position;
            area += Mathf.Abs(Vector3.Cross(b - a, c - a).z) * 0.5f;
        }
        Assert.That(area, Is.EqualTo(3f).Within(0.00001f));
    }

    private int GetAdjacentVertex(int i, int n)
    {
        if ((i + 1) < n)
        {
            return i + 1;
        }
        else
        {
            // If i == n, adjacent vertex is i == 1
            return ((i + 1) % n) + 1;
        }
    }

    [Test]
    public void ConstraintThroughExistingVertex_UsesConformingSubsegments()
    {
        var points = new List<MeshVertex> { new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(new Vector3(1,1,0)), new MeshVertex(Vector3.up),
            new MeshVertex(new Vector3(.5f,0,0)) };
        var edges = new List<EdgeConstraint> { new EdgeConstraint(0,1), new EdgeConstraint(1,2),
            new EdgeConstraint(2,3), new EdgeConstraint(3,0) };
        var triangulator = new ConstrainedTriangulator(points, edges, Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.That(triangulator.ConstraintsSatisfied, Is.True, triangulator.ConstraintFailureReason);
        Assert.That(triangles.Length, Is.EqualTo(9));
        Assert.That(System.Array.IndexOf(triangles, 4), Is.GreaterThanOrEqualTo(0));
        Assert.That(edges.Count, Is.EqualTo(4), "Caller-owned constraints must not be rewritten.");
    }

    [Test]
    public void CrossingConstraintsWithoutIntersectionVertex_ReturnFailure()
    {
        var points = new List<MeshVertex> { new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(new Vector3(1,1,0)), new MeshVertex(Vector3.up) };
        var triangulator = new ConstrainedTriangulator(points, new List<EdgeConstraint> {
            new EdgeConstraint(0,2), new EdgeConstraint(1,3) }, Vector3.forward);
        Assert.That(triangulator.Triangulate(), Is.Empty);
        Assert.That(triangulator.ConstraintsSatisfied, Is.False);
        Assert.That(triangulator.ConstraintFailureReason, Is.Not.Null.And.Not.Empty);
    }
}
