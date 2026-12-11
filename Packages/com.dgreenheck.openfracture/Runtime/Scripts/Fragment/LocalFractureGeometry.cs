using System.Collections.Generic;

//GameCapstoneDesign
/// <summary>
/// Summary of one tracked slice boundary before any renderer or physics object is created.
/// A single boundary can contain both temporary body-to-body portions and exposed
/// body-to-interior portions after later cage planes split its triangles.
/// </summary>
public sealed class LocalFractureBoundaryInfo
{
    public int CutOperationId { get; }
    public int CagePlaneId { get; }
    public int BoundaryPairId { get; }
    //GameCapstoneDesign
    public int BoundaryLoopId { get; }

    public int BodyTopTriangleCount { get; internal set; }
    public int BodyBottomTriangleCount { get; internal set; }
    public int InteriorTopTriangleCount { get; internal set; }
    public int InteriorBottomTriangleCount { get; internal set; }

    // Outside cage pieces keep temporary faces as polygons, never as triangles.
    public int BodyTopPolygonCount { get; internal set; }
    public int BodyBottomPolygonCount { get; internal set; }

    public bool HasTemporaryBodyBoundary =>
        (BodyTopTriangleCount > 0 || BodyTopPolygonCount > 0) &&
        (BodyBottomTriangleCount > 0 || BodyBottomPolygonCount > 0);

    public bool HasBodyToInteriorBoundary =>
        ((BodyTopTriangleCount > 0 || BodyTopPolygonCount > 0) && InteriorBottomTriangleCount > 0) ||
        ((BodyBottomTriangleCount > 0 || BodyBottomPolygonCount > 0) && InteriorTopTriangleCount > 0);

    internal LocalFractureBoundaryInfo(
        int cutOperationId,
        int cagePlaneId,
        int boundaryPairId,
        int boundaryLoopId)
    {
        CutOperationId = cutOperationId;
        CagePlaneId = cagePlaneId;
        BoundaryPairId = boundaryPairId;
        BoundaryLoopId = boundaryLoopId;
    }
}

//GameCapstoneDesign
/// <summary>
/// Geometry-only result of clipping a mesh to a convex local cage. This result is
/// completed before Fragmenter creates GameObjects, renderers, or rigid bodies.
/// </summary>
public sealed class LocalFractureGeometry
{
    private readonly List<FragmentData> preservedBodyParts = new List<FragmentData>();
    private readonly List<LocalFractureBoundaryInfo> boundaries = new List<LocalFractureBoundaryInfo>();

    public IReadOnlyList<FragmentData> PreservedBodyParts => preservedBodyParts;
    public FragmentData InteriorCandidate { get; internal set; }
    internal FragmentData OriginalSource;
    internal int CutOperationId;
    //GameCapstoneDesign
    public FragmentData ReconciledBody { get; internal set; }
    public IReadOnlyList<LocalFractureBoundaryInfo> Boundaries => boundaries;
    public string FailureReason { get; internal set; }
    public bool Succeeded =>
        preservedBodyParts.Count > 0 &&
        InteriorCandidate != null &&
        InteriorCandidate.triangleCount > 0 &&
        ReconciledBody != null &&
        ReconciledBody.triangleCount > 0;

    internal void AddPreservedBodyPart(FragmentData part)
    {
        if (part != null && (part.triangleCount > 0 || part.DeferredCutFaces.Count > 0))
        {
            preservedBodyParts.Add(part);
        }
    }

    internal void AddBoundary(LocalFractureBoundaryInfo boundary)
    {
        if (boundary != null)
        {
            boundaries.Add(boundary);
        }
    }
}
