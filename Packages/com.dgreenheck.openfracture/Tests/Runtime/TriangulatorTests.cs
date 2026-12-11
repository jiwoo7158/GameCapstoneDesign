using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class TriangulatorTests
{
    private sealed class PointInsertionProbe : Triangulator
    {
        public PointInsertionProbe() : base(new List<MeshVertex> {
            new MeshVertex(Vector3.zero), new MeshVertex(Vector3.right),
            new MeshVertex(Vector3.up) }, Vector3.forward) { }

        public bool ComputeWithSearchFailure(bool stopAfterFirstPoint, out int insertedPoints)
        {
            AddSuperTriangle();
            NormalizeCoordinates();
            // Deliberately bound the existing walk to a triangle that cannot
            // contain every point. Exercise immediate and partial-insertion failure.
            Vector2 center = stopAfterFirstPoint ? SortPointsIntoBins()[0].coords : new Vector2(-10, -10);
            points[N].coords = center + new Vector2(-.1f, -.1f);
            points[N + 1].coords = center + new Vector2(0, .1f);
            points[N + 2].coords = center + new Vector2(.1f, -.1f);
            bool complete = ComputeTriangulation();
            var used = new HashSet<int>();
            for (int triangle = 0; triangle < triangleCount; triangle++)
            {
                if (triangulation[triangle, 0] == 0 && triangulation[triangle, 1] == 0 &&
                    triangulation[triangle, 2] == 0) continue;
                for (int corner = 0; corner < 3; corner++)
                    if (triangulation[triangle, corner] < N)
                        used.Add(triangulation[triangle, corner]);
            }
            insertedPoints = used.Count;
            return complete;
        }
    }

    [TestCase(false, 0)]
    [TestCase(true, 1)]
    public void ComputeTriangulation_UninsertedPointDoesNotReturnSuccess(bool afterFirstPoint, int expectedInserted)
    {
        var triangulator = new PointInsertionProbe();
        bool complete = triangulator.ComputeWithSearchFailure(afterFirstPoint, out int inserted);
        Assert.That(inserted, Is.EqualTo(expectedInserted));
        Assert.That(complete, Is.False, "An incomplete insertion pass must not be returned as a complete triangulation.");
    }

    [Test]
    public void TestNullInputPoints()
    {
        Triangulator triangulator = new Triangulator(null, Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestEmptyInputPoints()
    {
        Triangulator triangulator = new Triangulator(new List<MeshVertex>(), Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    [Test]
    public void TestLessThanThreeInputPoints()
    {
        List<MeshVertex> points = new List<MeshVertex>();
        points.Add(new MeshVertex(Vector3.zero));
        points.Add(new MeshVertex(Vector3.one));

        Triangulator triangulator = new Triangulator(points, Vector3.forward);
        int[] triangles = triangulator.Triangulate();
        Assert.Zero(triangles.Length);
    }

    //GameCapstoneDesign
    [Test]
    public void DegenerateProjectedPoints_ReturnEmptyWithoutException()
    {
        var points = new List<MeshVertex>
        {
            new MeshVertex(Vector3.zero),
            new MeshVertex(Vector3.zero),
            new MeshVertex(Vector3.zero)
        };

        var triangulator = new ConstrainedTriangulator(
            points,
            new List<EdgeConstraint>
            {
                new EdgeConstraint(0, 1),
                new EdgeConstraint(1, 2),
                new EdgeConstraint(2, 0)
            },
            Vector3.forward);

        int[] triangles = null;
        Assert.DoesNotThrow(() => triangles = triangulator.Triangulate());
        Assert.That(triangles, Is.Empty);
        Assert.That(triangulator.HasValidInput, Is.False);
    }

    [Test]
    public void TestConvexPolygons()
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

            Triangulator triangulator = new Triangulator(points, Vector3.forward);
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
}
