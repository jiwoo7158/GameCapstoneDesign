using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static class MathUtils
{
    /// <summary>
    /// Returns true if the quad specified by the two diagonals a1->a2 and b1->b2 is convex
    /// Quad is convex if a1->a2 and b1->b2 intersect each other
    /// </summary>
    /// <param name="a1">Start point of diagonal A</param>
    /// <param name="a2">End point of diagonal A</param>
    /// <param name="b1">Start point of diagonal B</param>
    /// <param name="b2">End point of diagonal B</param>
    /// <returns></returns>
    public static bool IsQuadConvex(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
    {
        return LinesIntersectInternal(a1, a2, b1, b2, true);
    }

    /// <summary>
    /// Returns true lines a1->a2 and b1->b2 is intersect
    /// </summary>
    /// <param name="a1">Start point of line A</param>
    /// <param name="a2">End point of line A</param>
    /// <param name="b1">Start point of line B</param>
    /// <param name="b2">End point of line B</param>
    /// <returns></returns>
    public static bool LinesIntersect(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
    {
        return LinesIntersectInternal(a1, a2, b1, b2, false);
    }

    // CDT splits constraints at intervening vertices before walking or flipping edges.
    internal static bool CrossesInterior(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2) =>
        LinesIntersectInternal(a1, a2, b1, b2, false, true);

    private static bool LinesIntersectInternal(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2,
        bool includeSharedEndpoints, bool strict = false)
    {
        if (a1.Equals(b1) || a1.Equals(b2) || a2.Equals(b1) || a2.Equals(b2))
            return includeSharedEndpoints;

        if (Mathf.Max(a1.x, a2.x) < Mathf.Min(b1.x, b2.x) || Mathf.Max(b1.x, b2.x) < Mathf.Min(a1.x, a2.x) ||
            Mathf.Max(a1.y, a2.y) < Mathf.Min(b1.y, b2.y) || Mathf.Max(b1.y, b2.y) < Mathf.Min(a1.y, a2.y))
            return false;

        return Straddles(a1, a2, b1, b2, strict) && Straddles(b1, b2, a1, a2, strict);
    }

    private static bool Straddles(Vector2 a, Vector2 b, Vector2 p, Vector2 q, bool strict)
    {
        double dx = (double)b.x - a.x, dy = (double)b.y - a.y;
        double first = dx * ((double)p.y - a.y) - dy * ((double)p.x - a.x);
        double second = dx * ((double)q.y - a.y) - dy * ((double)q.x - a.x);
        if (first == 0d || second == 0d) return !strict;
        return (first > 0d) != (second > 0d);
    }

    /// <summary>
    /// Determines the intersection between the line segment a->b and the plane defined by the specified normal and origin point. If an intersection point exists, it is returned via the out parameter `intersection`. The parameter `s` is defined below and is used to properly interpolate normals/uvs for intersection vertices.
    /// </summary>
    /// <param name="a">Start point of line</param>
    /// <param name="b">End point of line</param>
    /// <param name="n">Plane normal</param>
    /// <param name="p0">Plane origin</param>
    /// <param name="x">If intersection exists, intersection point return as out parameter.</param>
    /// <param name="s">Returns the parameterization of the intersection where x = a + (b - a) * s</param>
    /// <returns></returns>
    public static bool LinePlaneIntersection(Vector3 a,
                                             Vector3 b,
                                             Vector3 n,
                                             Vector3 p0,
                                             out Vector3 x,
                                             out float s)
    {
        var plane = new PlaneEquation(n, p0);
        bool intersects = plane.TryIntersect(a, b, out x, out double parameter);
        s = (float)parameter;
        return intersects;
    }

    // One normalized, double-precision equation per slice. Its signed distances
    // are in mesh-length units regardless of the caller's normal magnitude.
    internal readonly struct PlaneEquation
    {
        private readonly double nx, ny, nz;
        private readonly Vector3 origin;
        internal readonly Vector3 Normal;
        internal readonly bool IsValid;

        internal PlaneEquation(Vector3 normal, Vector3 origin)
        {
            double length = System.Math.Sqrt((double)normal.x * normal.x +
                (double)normal.y * normal.y + (double)normal.z * normal.z);
            IsValid = length > 0d && !double.IsNaN(length) && !double.IsInfinity(length) &&
                !float.IsNaN(origin.x) && !float.IsNaN(origin.y) && !float.IsNaN(origin.z) &&
                !float.IsInfinity(origin.x) && !float.IsInfinity(origin.y) && !float.IsInfinity(origin.z);
            nx = IsValid ? normal.x / length : 0d;
            ny = IsValid ? normal.y / length : 0d;
            nz = IsValid ? normal.z / length : 0d;
            this.origin = origin;
            Normal = new Vector3((float)nx, (float)ny, (float)nz);
        }

        internal double SignedDistance(Vector3 point) =>
            ((double)point.x - origin.x) * nx +
            ((double)point.y - origin.y) * ny +
            ((double)point.z - origin.z) * nz;

        internal bool TryIntersect(Vector3 a, Vector3 b, out Vector3 point, out double parameter)
        {
            point = Vector3.zero;
            parameter = 0d;
            // An approximate vector equality must not discard a short, nonzero
            // segment or normal. Classification tolerance is applied separately.
            if (!IsValid || a.Equals(b)) return false;
            double da = SignedDistance(a), db = SignedDistance(b);
            double denominator = da - db;
            if (denominator == 0d) return false;
            double t = da / denominator;
            if (!(t >= 0d && t <= 1d)) return false;
            parameter = t;
            point = InterpolatePoint(a, b, t);
            return true;
        }

        // Fixed cage incidence supplies the three planes; no plane-combination search.
        internal static bool TryIntersectPlanes(PlaneEquation a, PlaneEquation b, PlaneEquation c,
            out Vector3 point, out Vector3 margin)
        {
            double x1 = b.ny * c.nz - b.nz * c.ny, y1 = b.nz * c.nx - b.nx * c.nz,
                z1 = b.nx * c.ny - b.ny * c.nx;
            double x2 = c.ny * a.nz - c.nz * a.ny, y2 = c.nz * a.nx - c.nx * a.nz,
                z2 = c.nx * a.ny - c.ny * a.nx;
            double x3 = a.ny * b.nz - a.nz * b.ny, y3 = a.nz * b.nx - a.nx * b.nz,
                z3 = a.nx * b.ny - a.ny * b.nx;
            double det = a.nx * x1 + a.ny * y1 + a.nz * z1;
            point = margin = default;
            if (!a.IsValid || !b.IsValid || !c.IsValid || det == 0d) return false;
            double da = a.origin.x * a.nx + a.origin.y * a.ny + a.origin.z * a.nz,
                db = b.origin.x * b.nx + b.origin.y * b.ny + b.origin.z * b.nz,
                dc = c.origin.x * c.nx + c.origin.y * c.ny + c.origin.z * c.nz;
            double x = (da * x1 + db * x2 + dc * x3) / det,
                y = (da * y1 + db * y2 + dc * y3) / det,
                z = (da * z1 + db * z2 + dc * z3) / det;
            if (double.IsNaN(x + y + z) || double.IsInfinity(x + y + z) ||
                System.Math.Max(System.Math.Abs(x), System.Math.Max(System.Math.Abs(y), System.Math.Abs(z))) > float.MaxValue)
                return false;
            point = new Vector3((float)x, (float)y, (float)z);
            // Bound the displacement caused by this slice's existing distance tolerance.
            double scale = MeshSlicer.PlaneDistanceEpsilon / System.Math.Abs(det);
            margin = new Vector3((float)(scale * (System.Math.Abs(x1) + System.Math.Abs(x2) + System.Math.Abs(x3))),
                (float)(scale * (System.Math.Abs(y1) + System.Math.Abs(y2) + System.Math.Abs(y3))),
                (float)(scale * (System.Math.Abs(z1) + System.Math.Abs(z2) + System.Math.Abs(z3))));
            return true;
        }

        internal Vector3 InPlaneDirection(Vector3 faceNormal)
        {
            double x = faceNormal.y * nz - faceNormal.z * ny;
            double y = faceNormal.z * nx - faceNormal.x * nz;
            double z = faceNormal.x * ny - faceNormal.y * nx;
            double length = System.Math.Sqrt(x * x + y * y + z * z);
            return length > 0d ? new Vector3((float)(x / length), (float)(y / length),
                (float)(z / length)) : Vector3.zero;
        }

        internal double InwardSide(Vector3 faceNormal, Vector3 a, Vector3 b)
        {
            double dx = (double)b.x - a.x, dy = (double)b.y - a.y, dz = (double)b.z - a.z;
            return nx * (faceNormal.y * dz - faceNormal.z * dy) +
                ny * (faceNormal.z * dx - faceNormal.x * dz) +
                nz * (faceNormal.x * dy - faceNormal.y * dx);
        }
    }

    // Normalize the actual cross product, without Vector3.normalized's minimum
    // magnitude cutoff. Double differences/products retain small valid faces.
    internal static Vector3 TriangleNormal(Vector3 a, Vector3 b, Vector3 c)
    {
        double abX = (double)b.x - a.x, abY = (double)b.y - a.y, abZ = (double)b.z - a.z;
        double acX = (double)c.x - a.x, acY = (double)c.y - a.y, acZ = (double)c.z - a.z;
        double x = abY * acZ - abZ * acY;
        double y = abZ * acX - abX * acZ;
        double z = abX * acY - abY * acX;
        double length = System.Math.Sqrt(x * x + y * y + z * z);
        return length > 0d ? new Vector3((float)(x / length), (float)(y / length),
            (float)(z / length)) : Vector3.zero;
    }

    internal static Vector3 InterpolatePoint(Vector3 a, Vector3 b, double t) => new Vector3(
        (float)(a.x + ((double)b.x - a.x) * t),
        (float)(a.y + ((double)b.y - a.y) * t),
        (float)(a.z + ((double)b.z - a.z) * t));

    internal static double ProjectRelative(Vector3 point, Vector3 origin, Vector3 axis) =>
        ((double)point.x - origin.x) * axis.x +
        ((double)point.y - origin.y) * axis.y +
        ((double)point.z - origin.z) * axis.z;

    /// <summary>
    /// Returns true of the point `p` is on the left side of the directed line segment `i` -> `j`
    /// Use for checking if a point is inside of a triangle. Since triangle vertices oriented
    /// CCW, a point on the left side of a triangle edge is "inside" that edge of the triangle.
    /// </summary>
    /// <param name="p">Index of test point in `points` array</param>
    /// <param name="i">Index of first vertex of the edge in the `points` array</param>
    /// /// <param name="j">Index of second vertex of the edge in the `points` array</param>
    /// <returns>True if the point `p` is on the left side of the line `i`->`j`</returns>
    public static bool IsPointOnRightSideOfLine(Vector2 a, Vector2 b, Vector2 c)
    {
        // The <= is essential; if it is <, the whole thing falls apart
        return ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) <= 0;
    }

}
