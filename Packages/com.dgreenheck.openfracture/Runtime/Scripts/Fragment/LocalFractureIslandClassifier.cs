using System.Collections.Generic;
using UnityEngine;
using PlaneSide = MeshSlicer.PlaneSide;

//GameCapstoneDesign
public enum LocalFractureIslandRelation
{
    Outside,
    Intersecting,
    FullyInside
}

//GameCapstoneDesign
/// <summary>
/// Classifies one connected mesh island against a convex fracture cage. Triangle
/// clipping is used so a large triangle crossing the cage is not missed merely
/// because none of its original vertices lie inside the cage.
/// </summary>
public static class LocalFractureIslandClassifier
{
    //GameCapstoneDesign
    public static LocalFractureIslandRelation Classify(
        Mesh island,
        IReadOnlyList<Plane> cagePlanes)
    {
        return Classify(island, cagePlanes, null);
    }

    //GameCapstoneDesign
    public static LocalFractureIslandRelation Classify(
        Mesh island,
        IReadOnlyList<Plane> cagePlanes,
        IReadOnlyList<Vector3> classificationPositions) =>
        Classify(island, cagePlanes, classificationPositions, null, out _);

    internal static LocalFractureIslandRelation Classify(
        Mesh island, IReadOnlyList<Plane> cagePlanes, IReadOnlyList<Vector3> classificationPositions,
        ImpactSurfacePropagationResult surface, out int[][] sourceTriangles,
        int[][] inputTriangles = null, Vector3[] sourcePositions = null)
    {
        sourceTriangles = inputTriangles;
        if (island == null || cagePlanes == null || cagePlanes.Count < 4)
        {
            return LocalFractureIslandRelation.Outside;
        }

        IReadOnlyList<Vector3> vertices =
            classificationPositions != null &&
            classificationPositions.Count == island.vertexCount
                ? classificationPositions
                : sourcePositions ?? island.vertices;
        if (vertices.Count == 0)
        {
            return LocalFractureIslandRelation.Outside;
        }

        var planes = new MathUtils.PlaneEquation[cagePlanes.Count];
        for (int i = 0; i < planes.Length; i++)
        {
            Plane plane = cagePlanes[i];
            planes[i] = new MathUtils.PlaneEquation(plane.normal.normalized, plane.ClosestPointOnPlane(Vector3.zero));
            if (!planes[i].IsValid) return LocalFractureIslandRelation.Intersecting;
        }

        bool fullyInside = true;
        for (int vertexIndex = 0; vertexIndex < vertices.Count && fullyInside; vertexIndex++)
        {
            for (int planeIndex = 0; planeIndex < cagePlanes.Count; planeIndex++)
            {
                if (MeshSlicer.ClassifyPoint(planes[planeIndex].SignedDistance(vertices[vertexIndex])) == PlaneSide.Above)
                {
                    fullyInside = false;
                    break;
                }
            }
        }

        if (fullyInside)
        {
            return LocalFractureIslandRelation.FullyInside;
        }

        sourceTriangles ??= new int[island.subMeshCount][];
        var input = new List<Vector3>(12);
        var output = new List<Vector3>(12);
        int[] firstOutside = null;
        int seedMesh = surface?.StartSubMeshIndex ?? -1;
        int seed = surface?.StartTriangleIndex ?? -1;
        if (seedMesh >= 0 && seedMesh < sourceTriangles.Length && seed >= 0)
        {
            int[] indices = sourceTriangles[seedMesh] ?? (sourceTriangles[seedMesh] = island.GetTriangles(seedMesh));
            if (seed < indices.Length / 3 && Intersects(indices, seed * 3))
                return LocalFractureIslandRelation.Intersecting;
        }

        firstOutside = new int[vertices.Count];
        for (int sm = 0; sm < sourceTriangles.Length; sm++)
        {
            int[] indices = sourceTriangles[sm] ?? (sourceTriangles[sm] = island.GetTriangles(sm));
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                if (sm == seedMesh && i / 3 == seed) continue;
                if (Intersects(indices, i)) return LocalFractureIslandRelation.Intersecting;
            }
        }
        return LocalFractureIslandRelation.Outside;

        // Before the first Above, clipping copies this vertex unchanged, including OnPlane.
        int FirstOutside(int index)
        {
            if (firstOutside != null && firstOutside[index] != 0) return firstOutside[index] - 1;
            Vector3 point = vertices[index];
            int p = 0;
            while (p < planes.Length &&
                MeshSlicer.ClassifyPoint(planes[p].SignedDistance(point)) != PlaneSide.Above) p++;
            if (firstOutside != null) firstOutside[index] = p + 1;
            return p;
        }

        bool Intersects(int[] indices, int i)
        {
            int a = FirstOutside(indices[i]);
            int b = FirstOutside(indices[i + 1]);
            int c = FirstOutside(indices[i + 2]);
            if (a == planes.Length || b == planes.Length || c == planes.Length) return true;
            if (a == b && b == c) return false;

            input.Clear();
            input.Add(vertices[indices[i]]);
            input.Add(vertices[indices[i + 1]]);
            input.Add(vertices[indices[i + 2]]);
            for (int p = Mathf.Min(a, Mathf.Min(b, c)); p < planes.Length; p++)
            {
                ClipAgainstPlane(input, output, planes[p]);
                if (output.Count == 0) return false;
                (input, output) = (output, input);
            }
            return true;
        }
    }

    //GameCapstoneDesign
    private static void ClipAgainstPlane(
        List<Vector3> input,
        List<Vector3> output,
        MathUtils.PlaneEquation plane)
    {
        output.Clear();
        Vector3 previous = input[input.Count - 1];
        PlaneSide previousSide = MeshSlicer.ClassifyPoint(plane.SignedDistance(previous));
        foreach (Vector3 current in input)
        {
            PlaneSide side = MeshSlicer.ClassifyPoint(plane.SignedDistance(current));
            if (side != previousSide && side != PlaneSide.OnPlane && previousSide != PlaneSide.OnPlane &&
                plane.TryIntersect(previous, current, out Vector3 intersection, out _))
                output.Add(intersection);
            if (side != PlaneSide.Above)
                output.Add(current);
            previous = current;
            previousSide = side;
        }
    }
}
