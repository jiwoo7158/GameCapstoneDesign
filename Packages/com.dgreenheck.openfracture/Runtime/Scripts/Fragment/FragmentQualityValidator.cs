using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
internal readonly struct FragmentQualityBasis
{
    public Vector3 Primary { get; }
    public Vector3 Tangent { get; }
    public Vector3 Bitangent { get; }

    public FragmentQualityBasis(Vector3 primary)
    {
        Primary = primary.sqrMagnitude > Mathf.Epsilon
            ? primary.normalized
            : Vector3.forward;
        Vector3 reference = Mathf.Abs(Vector3.Dot(Primary, Vector3.up)) < 0.95f
            ? Vector3.up
            : Vector3.right;
        Tangent = Vector3.Cross(reference, Primary).normalized;
        Bitangent = Vector3.Cross(Primary, Tangent).normalized;
    }
}

//GameCapstoneDesign
internal readonly struct FragmentQualityMetrics
{
    public Vector3 ProjectedSize { get; }
    public float MinimumThickness { get; }
    public float MaximumExtent { get; }
    public float AspectRatio { get; }

    public FragmentQualityMetrics(Vector3 projectedSize)
    {
        ProjectedSize = projectedSize;
        MinimumThickness = Mathf.Min(projectedSize.x, Mathf.Min(projectedSize.y, projectedSize.z));
        MaximumExtent = Mathf.Max(projectedSize.x, Mathf.Max(projectedSize.y, projectedSize.z));
        AspectRatio = MinimumThickness > Mathf.Epsilon
            ? MaximumExtent / MinimumThickness
            : float.PositiveInfinity;
    }
}

//GameCapstoneDesign
/// <summary>
/// Measures Jittered Grid pieces in an impact-aligned basis and rejects slivers before
/// they enter the retained body or physical debris lists.
/// </summary>
internal static class FragmentQualityValidator
{
    public static bool TryMeasure(
        FragmentData fragment,
        FragmentQualityBasis basis,
        out FragmentQualityMetrics metrics)
    {
        metrics = default;
        if (fragment == null || fragment.vertexCount < 3 || fragment.triangleCount < 3)
        {
            return false;
        }

        return TryMeasure(CaptureReferencedPositions(fragment), basis, out metrics);
    }

    internal static bool TryMeasure(
        IReadOnlyList<Vector3> positions,
        FragmentQualityBasis basis,
        out FragmentQualityMetrics metrics)
    {
        metrics = default;
        if (positions.Count < 3) return false;

        Vector3 minimum = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 maximum = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (int i = 0; i < positions.Count; i++)
        {
            Vector3 projected = new Vector3(
                Vector3.Dot(positions[i], basis.Primary),
                Vector3.Dot(positions[i], basis.Tangent),
                Vector3.Dot(positions[i], basis.Bitangent));
            minimum = Vector3.Min(minimum, projected);
            maximum = Vector3.Max(maximum, projected);
        }

        metrics = new FragmentQualityMetrics(maximum - minimum);
        return metrics.MinimumThickness > Mathf.Epsilon &&
               !float.IsNaN(metrics.AspectRatio) &&
               !float.IsInfinity(metrics.AspectRatio);
    }

    public static bool IsAcceptable(
        FragmentQualityMetrics metrics,
        FragmentQualityMetrics reference,
        InteriorFractureOptions options)
    {
        float minimumThickness =
            reference.MinimumThickness * options.ResolvedMinimumThicknessRatio;
        // An imported skinned shell can already be thinner than the configured
        // absolute aspect ratio. Do not make that baseline worse, but do not
        // reject every valid child solely because of the source asset.
        float maximumAspect = Mathf.Max(
            options.ResolvedMaximumAspectRatio,
            reference.AspectRatio * 1.05f);

        return metrics.MinimumThickness + Mathf.Epsilon >= minimumThickness &&
               metrics.AspectRatio <= maximumAspect + Mathf.Epsilon;
    }

    public static bool TryGetProjectionRange(
        FragmentData fragment,
        Vector3 axis,
        out float minimum,
        out float maximum)
    {
        minimum = float.PositiveInfinity;
        maximum = float.NegativeInfinity;
        if (fragment == null || axis.sqrMagnitude <= Mathf.Epsilon)
        {
            return false;
        }

        return TryGetProjectionRange(CaptureReferencedPositions(fragment), axis, out minimum, out maximum);
    }

    internal static bool TryGetProjectionRange(
        IReadOnlyList<Vector3> positions,
        Vector3 axis,
        out float minimum,
        out float maximum)
    {
        minimum = float.PositiveInfinity;
        maximum = float.NegativeInfinity;
        if (axis.sqrMagnitude <= Mathf.Epsilon) return false;

        Vector3 normalizedAxis = axis.normalized;
        float localMinimum = float.PositiveInfinity;
        float localMaximum = float.NegativeInfinity;
        for (int i = 0; i < positions.Count; i++)
        {
            float projection = Vector3.Dot(positions[i], normalizedAxis);
            localMinimum = Mathf.Min(localMinimum, projection);
            localMaximum = Mathf.Max(localMaximum, projection);
        }

        minimum = localMinimum;
        maximum = localMaximum;
        return positions.Count >= 3 && maximum - minimum > Mathf.Epsilon;
    }

    //GameCapstoneDesign
    internal static List<Vector3> CaptureReferencedPositions(FragmentData fragment)
    {
        if (fragment?.Triangles == null) return new List<Vector3>();

        var referenced = new HashSet<int>();
        foreach (List<int> subMeshTriangles in fragment.Triangles)
        {
            foreach (int vertexIndex in subMeshTriangles)
            {
                referenced.Add(vertexIndex);
            }
        }

        var positions = new List<Vector3>(referenced.Count);
        int regularVertexCount = fragment.Vertices.Count;
        int vertexCount = fragment.vertexCount;
        foreach (int vertexIndex in referenced)
        {
            if (vertexIndex < 0 || vertexIndex >= vertexCount)
            {
                continue;
            }

            MeshVertex vertex = vertexIndex < regularVertexCount
                ? fragment.Vertices[vertexIndex]
                : fragment.CutVertices[vertexIndex - regularVertexCount];
            positions.Add(vertex.position);
        }

        return positions;
    }

}
