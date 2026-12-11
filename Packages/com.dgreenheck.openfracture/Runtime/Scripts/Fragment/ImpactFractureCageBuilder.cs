using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Builds a finite convex cage from world-space projectile impact data and
/// converts its planes into the local space used by a source mesh.
/// </summary>
public static class ImpactFractureCageBuilder
{
    internal const int SideFaceCount = 6;
    private const int EntryFaceIndex = SideFaceCount;
    private const int ExitFaceIndex = SideFaceCount + 1;
    internal const int FaceCount = SideFaceCount + 2;
    private const float PointEpsilon = 0.000001f;

    //GameCapstoneDesign
    /// <summary>
    /// Builds a convex local fracture region from the connected surface triangles
    /// reached by impact propagation. The region follows the propagated surface
    /// outline instead of substituting a fixed four-sided box.
    /// </summary>
    public static bool TryCreateSurfaceRegionPlanes(
        Transform meshTransform,
        Mesh sourceMesh,
        ImpactSurfacePropagationResult propagation,
        Vector3 worldImpactPoint,
        Vector3 worldSurfaceNormal,
        Vector3 worldTravelDirection,
        float impactRadius,
        float penetrationDepth,
        out Plane[] regionPlanes)
    {
        return TryCreateSurfaceRegionPlanes(
            meshTransform,
            sourceMesh,
            propagation,
            worldImpactPoint,
            worldSurfaceNormal,
            worldTravelDirection,
            impactRadius,
            penetrationDepth,
            Vector3.zero,
            1f,
            1f,
            out regionPlanes);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Applies an optional procedural shape axis and two cross-section scales
    /// to the propagated surface hull. The hull still comes from the impacted
    /// triangles; these values do not substitute a fixed primitive.
    /// </summary>
    public static bool TryCreateSurfaceRegionPlanes(
        Transform meshTransform,
        Mesh sourceMesh,
        ImpactSurfacePropagationResult propagation,
        Vector3 worldImpactPoint,
        Vector3 worldSurfaceNormal,
        Vector3 worldTravelDirection,
        float impactRadius,
        float penetrationDepth,
        Vector3 worldShapeAxis,
        float tangentScale,
        float bitangentScale,
        out Plane[] regionPlanes)
    {
        regionPlanes = null;
        bool Fail()
        {
            propagation?.ReleaseSourceGeometry();
            return false;
        }
        if (meshTransform == null || sourceMesh == null || !sourceMesh.isReadable ||
            propagation == null || !propagation.Succeeded ||
            worldSurfaceNormal.sqrMagnitude <= Mathf.Epsilon ||
            worldTravelDirection.sqrMagnitude <= Mathf.Epsilon ||
            impactRadius <= Mathf.Epsilon || penetrationDepth <= Mathf.Epsilon)
        {
            return Fail();
        }

        //GameCapstoneDesign: Build the cage in the same renderer-local current
        // pose used by BakeMesh. Previously these values were source/bind-pose
        // coordinates, which selected unrelated triangles after animation.
        Vector3 sourceLocalImpactPoint = meshTransform.InverseTransformPoint(worldImpactPoint);
        Vector3 depthAxis = meshTransform.InverseTransformDirection(worldTravelDirection).normalized;
        Vector3 outwardNormal = meshTransform.localToWorldMatrix.transpose
            .MultiplyVector(worldSurfaceNormal)
            .normalized;
        if (Vector3.Dot(outwardNormal, depthAxis) > 0f)
        {
            outwardNormal = -outwardNormal;
        }

        Vector3 sourceLocalShapeAxis = worldShapeAxis.sqrMagnitude > Mathf.Epsilon
            ? meshTransform.InverseTransformDirection(worldShapeAxis).normalized
            : Vector3.zero;
        Vector3 tangentAxis = sourceLocalShapeAxis.sqrMagnitude > Mathf.Epsilon
            ? Vector3.ProjectOnPlane(sourceLocalShapeAxis, depthAxis).normalized
            : Vector3.Cross(outwardNormal, depthAxis).normalized;
        if (tangentAxis.sqrMagnitude <= Mathf.Epsilon)
        {
            Vector3 fallback = Mathf.Abs(Vector3.Dot(outwardNormal, Vector3.up)) < 0.95f
                ? Vector3.up
                : Vector3.right;
            // Keep the former fallback direction where possible, but remove
            // its depth component before constructing the cage frame.
            tangentAxis = Vector3.ProjectOnPlane(Vector3.Cross(fallback, outwardNormal), depthAxis).normalized;
            if (tangentAxis.sqrMagnitude <= Mathf.Epsilon)
            {
                fallback = Mathf.Abs(Vector3.Dot(depthAxis, Vector3.up)) < 0.95f
                    ? Vector3.up
                    : Vector3.right;
                tangentAxis = Vector3.Cross(fallback, depthAxis).normalized;
            }
        }

        Vector3 bitangentAxis = Vector3.Cross(depthAxis, tangentAxis).normalized;
        if (bitangentAxis.sqrMagnitude <= Mathf.Epsilon)
        {
            return Fail();
        }
        // Remove projection roundoff while preserving the selected orientation.
        tangentAxis = Vector3.Cross(bitangentAxis, depthAxis).normalized;

        var projectedPoints = new List<Vector2>(propagation.Triangles.Count * 3 + 1)
        {
            Vector2.zero
        };

        bool reusePose = propagation.SourceMesh == sourceMesh &&
            propagation.PoseVertices?.Length == sourceMesh.vertexCount;
        var projectedWorldPoints = new HashSet<Vector3>();
        foreach (ImpactSurfaceTriangle triangle in propagation.Triangles)
        {
            Project(triangle.Vertex0, triangle.World0);
            Project(triangle.Vertex1, triangle.World1);
            Project(triangle.Vertex2, triangle.World2);
        }

        void Project(int index, Vector3 world)
        {
            if (projectedWorldPoints.Add(world))
                AddProjectedPoint(reusePose ? propagation.PoseVertices[index] : meshTransform.InverseTransformPoint(world), sourceLocalImpactPoint,
                    tangentAxis, bitangentAxis, projectedPoints);
        }

        List<Vector2> boundary = BuildConvexHull(projectedPoints);
        if (boundary.Count < 3)
        {
            return Fail();
        }

        //GameCapstoneDesign: Scale the actual propagated outline around the
        // impact point. This preserves its procedural boundary while allowing
        // narrow penetration, broad blunt, or elongated blade profiles.
        float resolvedTangentScale = Mathf.Max(0.1f, tangentScale);
        float resolvedBitangentScale = Mathf.Max(0.1f, bitangentScale);
        for (int i = 0; i < boundary.Count; i++)
        {
            boundary[i] = new Vector2(
                boundary[i].x * resolvedTangentScale,
                boundary[i].y * resolvedBitangentScale);
        }

        SimplifyConvexBoundary(boundary, SideFaceCount);
        if (boundary.Count < 3)
        {
            return Fail();
        }

        float maximumRadius = 0f;
        foreach (Vector2 point in boundary)
        {
            maximumRadius = Mathf.Max(maximumRadius, point.magnitude);
        }

        float boundaryPadding = Mathf.Max(maximumRadius * 0.04f, PointEpsilon * 10f);
        float localDepth = WorldDistanceToLocalAlongAxis(
            meshTransform,
            depthAxis,
            penetrationDepth);
        float localRadius = WorldDistanceToLocalAlongAxis(
            meshTransform,
            tangentAxis,
            impactRadius * Mathf.Max(resolvedTangentScale, resolvedBitangentScale));
        if (localDepth <= Mathf.Epsilon || localRadius <= Mathf.Epsilon)
        {
            return Fail();
        }

        // Preserve every existing hull support. For a small hull, insert distinct
        // support directions between adjacent sides, not collinear ring vertices.
        // Their support points lie on the propagated hull. The existing padding
        // gives the new planes real faces by trimming only padded corner regions.
        var sideNormals = new List<Vector2>(SideFaceCount);
        for (int i = 0; i < boundary.Count; i++)
        {
            Vector2 edge = boundary[(i + 1) % boundary.Count] - boundary[i];
            if (edge.sqrMagnitude <= PointEpsilon * PointEpsilon) return Fail();
            sideNormals.Add(new Vector2(edge.y, -edge.x).normalized);
        }
        while (sideNormals.Count < SideFaceCount)
        {
            int insertAfter = -1;
            float smallestDot = 1f;
            for (int i = 0; i < sideNormals.Count; i++)
            {
                float dot = Vector2.Dot(sideNormals[i], sideNormals[(i + 1) % sideNormals.Count]);
                if (dot < smallestDot) { smallestDot = dot; insertAfter = i; }
            }
            if (insertAfter < 0) return Fail();
            Vector2 normal = (sideNormals[insertAfter] +
                sideNormals[(insertAfter + 1) % sideNormals.Count]).normalized;
            if (normal.sqrMagnitude <= Mathf.Epsilon) return Fail();
            sideNormals.Insert(insertAfter + 1, normal);
        }

        // Side i joins ring vertices i and (i+1)%SideFaceCount.
        // Entry/exit follow the sides; each ring vertex joins its previous and current side.
        var planes = new Plane[FaceCount];
        Vector3 virtualApex = sourceLocalImpactPoint + depthAxis * (localDepth * 1.15f);
        Vector3 interiorSample = sourceLocalImpactPoint + depthAxis * (localDepth * 0.35f);
        for (int i = 0; i < SideFaceCount; i++)
        {
            Vector2 outward2D = sideNormals[i];
            Vector2 support = boundary[0];
            float supportDistance = Vector2.Dot(outward2D, support);
            for (int j = 1; j < boundary.Count; j++)
            {
                float distance = Vector2.Dot(outward2D, boundary[j]);
                if (distance > supportDistance) { supportDistance = distance; support = boundary[j]; }
            }
            Vector2 paddedPoint = support + outward2D * boundaryPadding;
            Vector3 firstPoint = sourceLocalImpactPoint +
                                 tangentAxis * paddedPoint.x +
                                 bitangentAxis * paddedPoint.y;
            Vector3 secondPoint = firstPoint - tangentAxis * outward2D.y + bitangentAxis * outward2D.x;
            Vector3 localNormal = MathUtils.TriangleNormal(firstPoint, secondPoint, virtualApex);
            if (localNormal.Equals(Vector3.zero)) return Fail();

            var plane = new Plane(localNormal, firstPoint);
            if (plane.GetDistanceToPoint(interiorSample) > 0f)
            {
                plane = new Plane(-localNormal, firstPoint);
            }
            planes[i] = plane;
        }

        float surfaceCaptureMargin = Mathf.Min(
            localRadius * 0.2f,
            localDepth * 0.125f);
        planes[EntryFaceIndex] = new Plane(
            -depthAxis,
            sourceLocalImpactPoint - depthAxis * surfaceCaptureMargin);
        planes[ExitFaceIndex] = new Plane(
            depthAxis,
            sourceLocalImpactPoint + depthAxis * (localDepth * 0.9f));

        regionPlanes = planes;
        return true;
    }

    //GameCapstoneDesign
    public static bool TryCreateBoxCagePlanes(
        Transform meshTransform,
        Vector3 impactPoint,
        Vector3 surfaceNormal,
        Vector3 travelDirection,
        float impactRadius,
        float penetrationDepth,
        out Plane[] cagePlanes)
    {
        cagePlanes = null;

        if (meshTransform == null ||
            surfaceNormal.sqrMagnitude <= Mathf.Epsilon ||
            travelDirection.sqrMagnitude <= Mathf.Epsilon ||
            impactRadius <= Mathf.Epsilon ||
            penetrationDepth <= Mathf.Epsilon)
        {
            return false;
        }

        Vector3 depthAxis = travelDirection.normalized;
        Vector3 outwardNormal = surfaceNormal.normalized;

        // Collision normals can be reported with either participant's facing.
        // Keep the surface normal opposite the projectile's inward direction.
        if (Vector3.Dot(outwardNormal, depthAxis) > 0f)
        {
            outwardNormal = -outwardNormal;
        }

        Vector3 tangentAxis = Vector3.Cross(outwardNormal, depthAxis);
        if (tangentAxis.sqrMagnitude <= Mathf.Epsilon)
        {
            Vector3 fallback = Mathf.Abs(depthAxis.y) < 0.99f
                ? Vector3.up
                : Vector3.right;
            tangentAxis = Vector3.Cross(fallback, depthAxis);
        }

        tangentAxis.Normalize();
        Vector3 bitangentAxis = Vector3.Cross(depthAxis, tangentAxis).normalized;

        //GameCapstoneDesign
        // Start the cage slightly in front of the mapped surface. Placing the
        // entry plane exactly on the source triangles allowed a thin exterior
        // shell to be classified outside while geometry behind it fractured.
        // Keep the requested penetration depth unchanged and only add a small,
        // scale-relative surface capture margin toward the projectile.
        float surfaceCaptureMargin = Mathf.Min(
            impactRadius * 0.2f,
            penetrationDepth * 0.125f);
        float totalDepth = penetrationDepth + surfaceCaptureMargin;
        Vector3 center = impactPoint +
                         depthAxis * ((penetrationDepth - surfaceCaptureMargin) * 0.5f);

        cagePlanes = new[]
        {
            ToMeshLocalPlane(meshTransform, tangentAxis, center + tangentAxis * impactRadius),
            ToMeshLocalPlane(meshTransform, -tangentAxis, center - tangentAxis * impactRadius),
            ToMeshLocalPlane(meshTransform, bitangentAxis, center + bitangentAxis * impactRadius),
            ToMeshLocalPlane(meshTransform, -bitangentAxis, center - bitangentAxis * impactRadius),
            ToMeshLocalPlane(meshTransform, depthAxis, center + depthAxis * (totalDepth * 0.5f)),
            ToMeshLocalPlane(meshTransform, -depthAxis, center - depthAxis * (totalDepth * 0.5f))
        };

        return true;
    }

    //GameCapstoneDesign
    private static Plane ToMeshLocalPlane(
        Transform meshTransform,
        Vector3 worldNormal,
        Vector3 worldPoint)
    {
        Vector3 localPoint = meshTransform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = meshTransform.localToWorldMatrix.transpose
            .MultiplyVector(worldNormal)
            .normalized;
        return new Plane(localNormal, localPoint);
    }

    //GameCapstoneDesign
    private static void AddProjectedPoint(
        Vector3 sourcePoint,
        Vector3 impactPoint,
        Vector3 tangentAxis,
        Vector3 bitangentAxis,
        List<Vector2> points)
    {
        Vector3 offset = sourcePoint - impactPoint;
        Vector2 projected = new Vector2(
            Vector3.Dot(offset, tangentAxis),
            Vector3.Dot(offset, bitangentAxis));
        for (int i = 0; i < points.Count; i++)
        {
            if ((points[i] - projected).sqrMagnitude <= PointEpsilon * PointEpsilon)
            {
                return;
            }
        }
        points.Add(projected);
    }

    //GameCapstoneDesign
    private static List<Vector2> BuildConvexHull(List<Vector2> input)
    {
        var points = new List<Vector2>(input);
        points.Sort((left, right) =>
        {
            int xComparison = left.x.CompareTo(right.x);
            return xComparison != 0 ? xComparison : left.y.CompareTo(right.y);
        });

        if (points.Count < 3)
        {
            return points;
        }

        var hull = new List<Vector2>(points.Count * 2);
        foreach (Vector2 point in points)
        {
            while (hull.Count >= 2 &&
                   Cross(hull[hull.Count - 1] - hull[hull.Count - 2],
                         point - hull[hull.Count - 1]) <= PointEpsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(point);
        }

        int lowerCount = hull.Count;
        for (int i = points.Count - 2; i >= 0; i--)
        {
            Vector2 point = points[i];
            while (hull.Count > lowerCount &&
                   Cross(hull[hull.Count - 1] - hull[hull.Count - 2],
                         point - hull[hull.Count - 1]) <= PointEpsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(point);
        }

        if (hull.Count > 1)
        {
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    //GameCapstoneDesign
    private static void SimplifyConvexBoundary(List<Vector2> boundary, int maximumVertices)
    {
        while (boundary.Count > Mathf.Max(3, maximumVertices))
        {
            int removeIndex = -1;
            float smallestCornerArea = float.PositiveInfinity;
            for (int i = 0; i < boundary.Count; i++)
            {
                Vector2 previous = boundary[(i - 1 + boundary.Count) % boundary.Count];
                Vector2 current = boundary[i];
                Vector2 next = boundary[(i + 1) % boundary.Count];
                float cornerArea = Mathf.Abs(Cross(current - previous, next - current));
                if (cornerArea < smallestCornerArea)
                {
                    smallestCornerArea = cornerArea;
                    removeIndex = i;
                }
            }

            if (removeIndex < 0)
            {
                break;
            }
            boundary.RemoveAt(removeIndex);
        }
    }

    //GameCapstoneDesign
    private static float WorldDistanceToLocalAlongAxis(
        Transform meshTransform,
        Vector3 localAxis,
        float worldDistance)
    {
        Vector3 worldAxis = meshTransform.TransformVector(localAxis).normalized;
        return meshTransform.InverseTransformVector(worldAxis * worldDistance).magnitude;
    }

    private static float Cross(Vector2 left, Vector2 right)
    {
        return left.x * right.y - left.y * right.x;
    }
}
