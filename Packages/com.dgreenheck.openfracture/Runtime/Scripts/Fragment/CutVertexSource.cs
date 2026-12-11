using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Identifies the source mesh edge that produced an intersection vertex. This is
/// provenance used with source-space and posed-space intersection coincidence
/// to identify one shared boundary point inside a slicing-plane operation.
/// </summary>
internal readonly struct CutVertexSource
{
    internal const float PositionEpsilon = 0.00001f;
    private readonly Vector3 first;
    private readonly Vector3 second;
    private readonly CutBoundaryPoint firstIdentity;
    private readonly CutBoundaryPoint secondIdentity;
    public bool IsValid { get; }
    private bool HasTopology => firstIdentity != null && secondIdentity != null;
    private bool IsPoint => first.Equals(second);

    // Exact query representation for reuse of an already resolved lookup.
    // This does not replace Matches/SameIntersection's geometric identity test.
    internal bool HasSameRepresentation(CutVertexSource other) =>
        IsValid == other.IsValid && first.Equals(other.first) && second.Equals(other.second) &&
        firstIdentity == other.firstIdentity && secondIdentity == other.secondIdentity;

    // An uncommitted grid attempt owns its identity aliases, not the saved body.
    internal CutVertexSource RemapBoundaryPoints(System.Func<CutBoundaryPoint, CutBoundaryPoint> map) =>
        IsValid ? new CutVertexSource(first, second, map(firstIdentity), map(secondIdentity)) : default;

    private CutVertexSource(Vector3 first, Vector3 second,
        CutBoundaryPoint firstIdentity = null, CutBoundaryPoint secondIdentity = null)
    {
        this.first = first;
        this.second = second;
        this.firstIdentity = firstIdentity;
        this.secondIdentity = secondIdentity;
        IsValid = true;
    }

    public static CutVertexSource FromEdge(Vector3 first, Vector3 second)
    {
        return Compare(first, second) <= 0
            ? new CutVertexSource(first, second)
            : new CutVertexSource(second, first);
    }

    public static CutVertexSource FromEdge(MeshVertex first, MeshVertex second)
    {
        // A later slice may subdivide an already known source edge. Retain its
        // identity rather than replacing it with a new coordinate pair.
        if (first.boundarySource.ContainsEndpoint(first) && first.boundarySource.ContainsEndpoint(second))
            return first.boundarySource;
        if (second.boundarySource.ContainsEndpoint(first) && second.boundarySource.ContainsEndpoint(second))
            return second.boundarySource;
        return Compare(first.position, second.position) <= 0
            ? new CutVertexSource(first.position, second.position, first.boundaryPoint, second.boundaryPoint)
            : new CutVertexSource(second.position, first.position, second.boundaryPoint, first.boundaryPoint);
    }

    public static CutVertexSource FromVertex(MeshVertex vertex)
    {
        // Existing cut endpoints keep their edge lineage when encountered on
        // another plane or copied from the surface into a deferred polygon.
        if (vertex.boundarySource.IsValid &&
            (vertex.boundarySource.HasTopology || !vertex.boundarySource.IsPoint))
            return vertex.boundarySource;
        return new CutVertexSource(vertex.position, vertex.position,
            vertex.boundaryPoint, vertex.boundaryPoint);
    }

    private bool ContainsEndpoint(MeshVertex vertex)
    {
        if (!HasTopology || IsPoint) return false;
        bool related = SameIdentity(firstIdentity, vertex.boundaryPoint) ||
            SameIdentity(secondIdentity, vertex.boundaryPoint) || Matches(vertex.boundarySource);
        return related && DistanceToSegmentSquared(vertex.position, first, second) <=
            PositionEpsilon * PositionEpsilon;
    }

    private static bool SameIdentity(CutBoundaryPoint a, CutBoundaryPoint b) =>
        a != null && b != null && a.Root == b.Root;

    //GameCapstoneDesign
    /// <summary>
    /// Identifies an existing source vertex used directly as a cut endpoint.
    /// The repeated endpoint lets every adjacent source triangle weld to that
    /// one vertex without proximity-welding unrelated surfaces.
    /// </summary>
    public static CutVertexSource FromVertex(Vector3 position)
    {
        return new CutVertexSource(position, position);
    }

    public bool Matches(CutVertexSource other)
    {
        if (!IsValid || !other.IsValid) return false;
        if (HasTopology || other.HasTopology)
            return HasTopology && other.HasTopology &&
                ((SameIdentity(firstIdentity, other.firstIdentity) && SameIdentity(secondIdentity, other.secondIdentity)) ||
                 (SameIdentity(firstIdentity, other.secondIdentity) && SameIdentity(secondIdentity, other.firstIdentity)));
        return IsValid && other.IsValid &&
               Approximately(first, other.first) &&
               Approximately(second, other.second);
    }

    // One contract for generation, reuse and welding. Similar source endpoints
    // alone do not imply the same plane/edge intersection.
    internal static bool SameIntersection(MeshVertex a, CutVertexSource aSource,
        MeshVertex b, CutVertexSource bSource)
    {
        float epsilonSquared = PositionEpsilon * PositionEpsilon;
        if ((a.position - b.position).sqrMagnitude > epsilonSquared ||
            (a.slicePosition - b.slicePosition).sqrMagnitude > epsilonSquared) return false;
        if (CutBoundaryPoint.Same(a, b)) return true;
        // Missing provenance cannot override an available topological identity.
        // Keep the legacy coordinate-only contract for callers without identities.
        if (!aSource.HasTopology && !bSource.HasTopology &&
            (!aSource.IsValid || !bSource.IsValid)) return true;
        return aSource.Matches(bSource) ||
            aSource.SharesGeometricEdgeAt(bSource, a.position, b.position);
    }

    //GameCapstoneDesign
    /// <summary>
    /// Returns true when two differently tessellated source edges describe the
    /// same geometric edge at one cut point. A generated cap and the original
    /// surface commonly use different endpoint pairs for their shared boundary;
    /// requiring exact source-pair identity would split that boundary during a
    /// later slice. Parallel but spatially separate edges remain distinct.
    /// </summary>
    public bool SharesGeometricEdgeAt(
        CutVertexSource other,
        Vector3 point,
        Vector3 otherPoint)
    {
        if (!IsValid || !other.IsValid || !Approximately(point, otherPoint))
        {
            return false;
        }

        if (HasTopology || other.HasTopology)
        {
            if (!HasTopology || !other.HasTopology) return false;
            bool sharesEndpoint = SameIdentity(firstIdentity, other.firstIdentity) ||
                SameIdentity(firstIdentity, other.secondIdentity) ||
                SameIdentity(secondIdentity, other.firstIdentity) ||
                SameIdentity(secondIdentity, other.secondIdentity);
            if (!sharesEndpoint) return false;
            if (IsPoint || other.IsPoint)
                return DistanceToSegmentSquared(point, first, second) <= PositionEpsilon * PositionEpsilon &&
                    DistanceToSegmentSquared(otherPoint, other.first, other.second) <= PositionEpsilon * PositionEpsilon;
        }

        Vector3 direction = second - first;
        Vector3 otherDirection = other.second - other.first;
        float directionSqr = direction.sqrMagnitude;
        float otherDirectionSqr = otherDirection.sqrMagnitude;
        float epsilonSqr = PositionEpsilon * PositionEpsilon;
        if (directionSqr <= epsilonSqr || otherDirectionSqr <= epsilonSqr)
        {
            return false;
        }

        if (Vector3.Cross(direction, otherDirection).sqrMagnitude >
            epsilonSqr * directionSqr * otherDirectionSqr)
        {
            return false;
        }

        if (Vector3.Cross(direction, other.first - first).sqrMagnitude >
            epsilonSqr * directionSqr)
        {
            return false;
        }

        return DistanceToSegmentSquared(point, first, second) <= epsilonSqr &&
               DistanceToSegmentSquared(otherPoint, other.first, other.second) <= epsilonSqr;
    }

    private static float DistanceToSegmentSquared(
        Vector3 point,
        Vector3 start,
        Vector3 end)
    {
        Vector3 segment = end - start;
        float lengthSqr = segment.sqrMagnitude;
        if (lengthSqr <= PositionEpsilon * PositionEpsilon)
        {
            return (point - start).sqrMagnitude;
        }

        float t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / lengthSqr);
        return (point - (start + segment * t)).sqrMagnitude;
    }

    internal static int Compare(Vector3 left, Vector3 right)
    {
        int x = left.x.CompareTo(right.x);
        if (x != 0) return x;
        int y = left.y.CompareTo(right.y);
        return y != 0 ? y : left.z.CompareTo(right.z);
    }

    private static bool Approximately(Vector3 left, Vector3 right)
    {
        return (left - right).sqrMagnitude <= PositionEpsilon * PositionEpsilon;
    }
}

// Transient geometry identity; copied render attributes stay independent.
// It is not serialized into Unity Mesh assets.
internal sealed class CutBoundaryPoint
{
    private CutBoundaryPoint parent;
    // Lookup caches must refresh when existing endpoint identities are united.
    internal static int Revision { get; private set; }
    internal CutBoundaryPoint Root => parent == null ? this : parent = parent.Root;
    internal void MergeInto(CutBoundaryPoint retained)
    {
        if (retained != null && Root != retained.Root)
        {
            Root.parent = retained.Root;
            unchecked { Revision++; }
        }
    }
    internal static bool Same(MeshVertex a, MeshVertex b) =>
        a.boundaryPoint != null && b.boundaryPoint != null &&
        a.boundaryPoint.Root == b.boundaryPoint.Root;
}

//GameCapstoneDesign
internal readonly struct CutFaceWeldResult
{
    public int RemovedDegenerateEdges { get; }
    public int RemovedDuplicateEdges { get; }
    public int InvalidIndices { get; }

    public CutFaceWeldResult(
        int removedDegenerateEdges,
        int removedDuplicateEdges,
        int invalidIndices)
    {
        RemovedDegenerateEdges = removedDegenerateEdges;
        RemovedDuplicateEdges = removedDuplicateEdges;
        InvalidIndices = invalidIndices;
    }
}
