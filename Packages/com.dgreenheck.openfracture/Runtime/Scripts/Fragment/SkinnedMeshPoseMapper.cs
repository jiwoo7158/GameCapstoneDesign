using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Maps an impact on the currently deformed SkinnedMesh surface back to the
/// corresponding triangle of the source mesh used by the fracture pipeline.
/// </summary>
public static class SkinnedMeshPoseMapper
{
    //GameCapstoneDesign
    public readonly struct ImpactMapping
    {
        public readonly Vector3 SourceLocalPoint;
        public readonly Vector3 SourceLocalSurfaceNormal;
        public readonly Vector3 SourceLocalTravelDirection;
        public readonly Vector3 CurrentPoseWorldPoint;
        public readonly float SurfaceDistance;
        public readonly int SubMeshIndex;
        public readonly int TriangleIndex;
        internal readonly Mesh SourceMesh;
        internal readonly Vector3[] SourceVertices, PoseVertices;
        internal readonly int[][] SourceTriangles;

        public ImpactMapping(
            Vector3 sourceLocalPoint,
            Vector3 sourceLocalSurfaceNormal,
            Vector3 sourceLocalTravelDirection,
            Vector3 currentPoseWorldPoint,
            float surfaceDistance,
            int subMeshIndex,
            int triangleIndex)
        {
            SourceLocalPoint = sourceLocalPoint;
            SourceLocalSurfaceNormal = sourceLocalSurfaceNormal;
            SourceLocalTravelDirection = sourceLocalTravelDirection;
            CurrentPoseWorldPoint = currentPoseWorldPoint;
            SurfaceDistance = surfaceDistance;
            SubMeshIndex = subMeshIndex;
            TriangleIndex = triangleIndex;
            SourceMesh = null;
            SourceVertices = PoseVertices = null;
            SourceTriangles = null;
        }

        internal ImpactMapping(ImpactMapping mapping, Mesh mesh, Vector3[] source,
            Vector3[] pose, int[][] triangles)
        {
            this = mapping;
            SourceMesh = mesh;
            SourceVertices = source;
            PoseVertices = pose;
            SourceTriangles = triangles;
        }
    }

    //GameCapstoneDesign
    public static bool TryMapImpact(
        SkinnedMeshRenderer renderer,
        Vector3 worldImpactPoint,
        Vector3 worldSurfaceNormal,
        Vector3 worldTravelDirection,
        out ImpactMapping mapping) =>
        TryMapImpact(renderer, worldImpactPoint, worldSurfaceNormal, worldTravelDirection,
            float.PositiveInfinity, out mapping, out _);

    //GameCapstoneDesign
    /// <summary>
    /// Maps an impact while limiting nearest-surface fallback distance. When a
    /// finite distance is supplied, the first current-pose triangle intersected
    /// along the projectile path takes priority over a globally nearest surface.
    /// </summary>
    public static bool TryMapImpact(
        SkinnedMeshRenderer renderer,
        Vector3 worldImpactPoint,
        Vector3 worldSurfaceNormal,
        Vector3 worldTravelDirection,
        float maximumSurfaceDistance,
        out ImpactMapping mapping) =>
        TryMapImpact(renderer, worldImpactPoint, worldSurfaceNormal, worldTravelDirection,
            maximumSurfaceDistance, out mapping, out _);

    public static bool TryMapImpact(
        SkinnedMeshRenderer renderer,
        Vector3 worldImpactPoint,
        Vector3 worldSurfaceNormal,
        Vector3 worldTravelDirection,
        float maximumSurfaceDistance,
        out ImpactMapping mapping,
        out Vector3[] posedVertices)
    {
        mapping = default;
        posedVertices = null;
        if (renderer == null ||
            renderer.sharedMesh == null ||
            !renderer.sharedMesh.isReadable ||
            worldSurfaceNormal.sqrMagnitude <= Mathf.Epsilon ||
            worldTravelDirection.sqrMagnitude <= Mathf.Epsilon)
        {
            return false;
        }

        Mesh sourceMesh = renderer.sharedMesh;
        posedVertices = BakePoseVertices(renderer, $"{sourceMesh.name}_PoseSample");
        Vector3[] sourceVertices = sourceMesh.vertices;
        if (posedVertices.Length == 0 || posedVertices.Length != sourceVertices.Length)
        {
            return false;
        }

        Vector3 travelDirection = worldTravelDirection.normalized;
        Vector3 expectedSurfaceNormal = worldSurfaceNormal.normalized;
        if (Vector3.Dot(expectedSurfaceNormal, travelDirection) > 0f)
        {
            expectedSurfaceNormal = -expectedSurfaceNormal;
        }

        bool found = false;
        bool foundPathIntersection = false;
        float bestPathDistance = float.PositiveInfinity;
        float bestDistanceSqr = float.PositiveInfinity;
        float bestFacing = float.NegativeInfinity;
        int bestSubMesh = -1;
        int bestTriangle = -1;
        Vector3 bestBarycentric = default;
        Vector3 bestPosePoint = default;
        Vector3 bestSourceNormal = default;
        Vector3 bestSourceDirection = default;

        bool usePathIntersection =
            !float.IsNaN(maximumSurfaceDistance) &&
            !float.IsInfinity(maximumSurfaceDistance) &&
            maximumSurfaceDistance > Mathf.Epsilon;
        float pathHalfLength = usePathIntersection
            ? maximumSurfaceDistance
            : 0f;
        Vector3 pathStart = worldImpactPoint - travelDirection * pathHalfLength;
        float pathLength = pathHalfLength * 2f;

        var sourceTriangles = new int[sourceMesh.subMeshCount][];
        for (int subMeshIndex = 0; subMeshIndex < sourceMesh.subMeshCount; subMeshIndex++)
        {
            int[] triangles = sourceTriangles[subMeshIndex] = sourceMesh.GetTriangles(subMeshIndex);
            for (int index = 0; index + 2 < triangles.Length; index += 3)
            {
                int i0 = triangles[index];
                int i1 = triangles[index + 1];
                int i2 = triangles[index + 2];
                if (!IsValidIndex(i0, posedVertices.Length) ||
                    !IsValidIndex(i1, posedVertices.Length) ||
                    !IsValidIndex(i2, posedVertices.Length))
                {
                    continue;
                }

                Vector3 posed0 = renderer.transform.TransformPoint(posedVertices[i0]);
                Vector3 posed1 = renderer.transform.TransformPoint(posedVertices[i1]);
                Vector3 posed2 = renderer.transform.TransformPoint(posedVertices[i2]);
                if (!TryBuildFrame(
                        posed0,
                        posed1,
                        posed2,
                        out Vector3 posedTangent,
                        out Vector3 posedBitangent,
                        out Vector3 posedNormal) ||
                    !TryBuildFrame(
                        sourceVertices[i0],
                        sourceVertices[i1],
                        sourceVertices[i2],
                        out Vector3 sourceTangent,
                        out Vector3 sourceBitangent,
                        out Vector3 sourceNormal))
                {
                    continue;
                }

                Vector3 nearestPosePoint = ClosestPointOnTriangle(
                    worldImpactPoint,
                    posed0,
                    posed1,
                    posed2,
                    out Vector3 nearestBarycentric);
                float distanceSqr = (nearestPosePoint - worldImpactPoint).sqrMagnitude;
                float facing = Vector3.Dot(posedNormal, expectedSurfaceNormal) +
                               Vector3.Dot(posedNormal, -travelDirection);

                float pathDistance = 0f;
                Vector3 pathBarycentric = default;
                bool intersectsPath = false;
                if (usePathIntersection)
                {
                    intersectsPath = TryIntersectTriangle(
                        pathStart,
                        travelDirection,
                        pathLength,
                        posed0,
                        posed1,
                        posed2,
                        out pathDistance,
                        out pathBarycentric);
                }

                bool selectCandidate;
                Vector3 barycentric;
                Vector3 posePoint;
                if (intersectsPath)
                {
                    selectCandidate =
                        !foundPathIntersection ||
                        pathDistance < bestPathDistance - 0.000001f ||
                        (Mathf.Abs(pathDistance - bestPathDistance) <= 0.000001f &&
                         facing > bestFacing);
                    barycentric = pathBarycentric;
                    posePoint = pathStart + travelDirection * pathDistance;
                }
                else
                {
                    bool isCloser = distanceSqr < bestDistanceSqr - 0.0000001f;
                    bool isBetterTie =
                        Mathf.Abs(distanceSqr - bestDistanceSqr) <= 0.0000001f &&
                        facing > bestFacing;
                    selectCandidate = !foundPathIntersection && (isCloser || isBetterTie);
                    barycentric = nearestBarycentric;
                    posePoint = nearestPosePoint;
                }

                if (!selectCandidate)
                {
                    continue;
                }

                Vector3 sourceDirection =
                    sourceTangent * Vector3.Dot(travelDirection, posedTangent) +
                    sourceBitangent * Vector3.Dot(travelDirection, posedBitangent) +
                    sourceNormal * Vector3.Dot(travelDirection, posedNormal);
                if (sourceDirection.sqrMagnitude <= Mathf.Epsilon)
                {
                    continue;
                }

                if (Vector3.Dot(posedNormal, expectedSurfaceNormal) < 0f)
                {
                    posedNormal = -posedNormal;
                    sourceNormal = -sourceNormal;
                }

                found = true;
                if (intersectsPath)
                {
                    foundPathIntersection = true;
                    bestPathDistance = pathDistance;
                    bestDistanceSqr = (posePoint - worldImpactPoint).sqrMagnitude;
                }
                else
                {
                    bestDistanceSqr = distanceSqr;
                }
                bestFacing = facing;
                bestSubMesh = subMeshIndex;
                bestTriangle = index / 3;
                bestBarycentric = barycentric;
                bestPosePoint = posePoint;
                bestSourceNormal = sourceNormal;
                bestSourceDirection = sourceDirection.normalized;
            }
        }

        if (!found)
        {
            return false;
        }

        //GameCapstoneDesign
        // Capsule contacts are broad-phase inputs. Do not project them onto
        // a distant back or internal surface when the projectile path did
        // not intersect the posed mesh near the contact.
        if (!foundPathIntersection &&
            usePathIntersection &&
            bestDistanceSqr > maximumSurfaceDistance * maximumSurfaceDistance)
        {
            return false;
        }

        int[] bestTriangles = sourceTriangles[bestSubMesh];
        int bestOffset = bestTriangle * 3;
        Vector3 sourcePoint =
            sourceVertices[bestTriangles[bestOffset]] * bestBarycentric.x +
            sourceVertices[bestTriangles[bestOffset + 1]] * bestBarycentric.y +
            sourceVertices[bestTriangles[bestOffset + 2]] * bestBarycentric.z;

        mapping = new ImpactMapping(
            sourcePoint,
            bestSourceNormal,
            bestSourceDirection,
            bestPosePoint,
            Mathf.Sqrt(bestDistanceSqr),
            bestSubMesh,
            bestTriangle);
        mapping = new ImpactMapping(mapping, sourceMesh, sourceVertices, posedVertices, sourceTriangles);
        return true;
    }

    internal static Vector3[] BakePoseVertices(SkinnedMeshRenderer renderer, string meshName)
    {
        var bakedMesh = new Mesh { name = meshName };
        try
        {
            renderer.BakeMesh(bakedMesh);
            return bakedMesh.vertices;
        }
        finally { Fragmenter.DestroyGeneratedMesh(bakedMesh); }
    }

    //GameCapstoneDesign
    private static bool TryIntersectTriangle(
        Vector3 rayOrigin,
        Vector3 rayDirection,
        float maximumDistance,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        out float distance,
        out Vector3 barycentric)
    {
        distance = 0f;
        barycentric = default;

        Vector3 edge1 = b - a;
        Vector3 edge2 = c - a;
        Vector3 p = Vector3.Cross(rayDirection, edge2);
        float determinant = Vector3.Dot(edge1, p);
        if (Mathf.Abs(determinant) <= 0.0000001f)
        {
            return false;
        }

        float inverseDeterminant = 1f / determinant;
        Vector3 t = rayOrigin - a;
        float u = Vector3.Dot(t, p) * inverseDeterminant;
        if (u < -0.000001f || u > 1.000001f)
        {
            return false;
        }

        Vector3 q = Vector3.Cross(t, edge1);
        float v = Vector3.Dot(rayDirection, q) * inverseDeterminant;
        if (v < -0.000001f || u + v > 1.000001f)
        {
            return false;
        }

        float hitDistance = Vector3.Dot(edge2, q) * inverseDeterminant;
        if (hitDistance < 0f || hitDistance > maximumDistance)
        {
            return false;
        }

        distance = hitDistance;
        barycentric = new Vector3(1f - u - v, u, v);
        return true;
    }

    //GameCapstoneDesign
    private static bool TryBuildFrame(
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        out Vector3 tangent,
        out Vector3 bitangent,
        out Vector3 normal)
    {
        tangent = p1 - p0;
        normal = Vector3.Cross(tangent, p2 - p0);
        if (tangent.sqrMagnitude <= Mathf.Epsilon || normal.sqrMagnitude <= Mathf.Epsilon)
        {
            bitangent = Vector3.zero;
            return false;
        }

        tangent.Normalize();
        normal.Normalize();
        bitangent = Vector3.Cross(normal, tangent).normalized;
        return true;
    }

    //GameCapstoneDesign
    private static Vector3 ClosestPointOnTriangle(
        Vector3 point,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        out Vector3 barycentric)
    {
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 ap = point - a;
        float d1 = Vector3.Dot(ab, ap);
        float d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
        {
            barycentric = new Vector3(1f, 0f, 0f);
            return a;
        }

        Vector3 bp = point - b;
        float d3 = Vector3.Dot(ab, bp);
        float d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
        {
            barycentric = new Vector3(0f, 1f, 0f);
            return b;
        }

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            barycentric = new Vector3(1f - v, v, 0f);
            return a + v * ab;
        }

        Vector3 cp = point - c;
        float d5 = Vector3.Dot(ab, cp);
        float d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
        {
            barycentric = new Vector3(0f, 0f, 1f);
            return c;
        }

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            barycentric = new Vector3(1f - w, 0f, w);
            return a + w * ac;
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            barycentric = new Vector3(0f, 1f - w, w);
            return b + w * (c - b);
        }

        float denominator = 1f / (va + vb + vc);
        float insideV = vb * denominator;
        float insideW = vc * denominator;
        barycentric = new Vector3(1f - insideV - insideW, insideV, insideW);
        return a + ab * insideV + ac * insideW;
    }

    private static bool IsValidIndex(int index, int vertexCount)
    {
        return index >= 0 && index < vertexCount;
    }
}
