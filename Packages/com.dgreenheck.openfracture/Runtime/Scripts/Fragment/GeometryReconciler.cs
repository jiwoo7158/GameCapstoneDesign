using System;
using System.Collections.Generic;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Rebuilds the preserved side of a local cage fracture as one mesh. Temporary
/// caps made while clipping the cage are discarded. Only the final detached
/// cage regions are mirrored to create the exposed body surface.
/// </summary>
public static class GeometryReconciler
{
    private const float AttributePrecision = 100000f;

    // Grid interfaces only: cage faces are emitted directly from final ownership.
    // Detached faces supply subdivision points, but are never removal targets.
    internal static int RemoveSharedBodyCutFaces(IReadOnlyList<FragmentData> retained,
        IReadOnlyList<FragmentData> detached = null)
    {
        var groups = new Dictionary<(int pair, int loop, int face), BodyJoinRegion>();
        var owners = new Dictionary<FragmentData, bool>();
        Collect(retained, true);
        Collect(detached, false);
        var plans = new List<BodyJoinRegion>();
        foreach (BodyJoinRegion group in groups.Values)
            if (group.Valid && PlanBodyJoin(group)) plans.Add(group);

        // Only inspect identity edges changed by these joins. Reject a join if
        // it would leave a new unmatched edge against an unchanged surface.
        PreserveBodyJoinBoundaries(plans, owners);
        var replacements = new Dictionary<FragmentData, Dictionary<int, List<List<JoinVertex>>>>();
        foreach (BodyJoinRegion plan in plans)
        {
            if (!plan.Valid) continue;
            foreach (var change in plan.Changes)
            {
                if (!replacements.TryGetValue(change.Key.Mesh, out var triangles))
                    replacements.Add(change.Key.Mesh, triangles = new Dictionary<int, List<List<JoinVertex>>>());
                triangles.Add(change.Key.Triangle, change.Value);
            }
        }
        int removed = 0;
        foreach (var entry in replacements)
        {
            FragmentData mesh = entry.Key;
            int sm = mesh.CutFaceSubMeshIndex;
            var indices = new List<int>(mesh.Triangles[sm].Count);
            var provenance = new List<TriangleProvenance>(mesh.TriangleProvenances[sm].Count);
            for (int triangle = 0; triangle < mesh.Triangles[sm].Count / 3; triangle++)
            {
                TriangleProvenance p = mesh.GetTriangleProvenance(sm, triangle);
                if (!entry.Value.TryGetValue(triangle, out var pieces))
                {
                    for (int corner = 0; corner < 3; corner++)
                        indices.Add(mesh.Triangles[sm][triangle * 3 + corner]);
                    provenance.Add(p);
                    continue;
                }
                if (pieces.Count == 0) removed++;
                foreach (var piece in pieces)
                {
                    for (int corner = 0; corner < 3; corner++) indices.Add(Index(piece[corner]));
                    provenance.Add(p.RestrictCutRegion(piece[0].Point, piece[1].Point, piece[2].Point));
                }
            }
            mesh.Triangles[sm] = indices;
            mesh.TriangleProvenances[sm] = provenance;

            int Index(JoinVertex vertex)
            {
                if (vertex.Index >= 0) return vertex.Index;
                // Append to CutVertices: appending to Vertices would shift all
                // existing combined cut indices. Render attributes remain local.
                vertex.Index = mesh.Vertices.Count + mesh.CutVertices.Count;
                mesh.CutVertices.Add(vertex.Vertex);
                mesh.CutVertexSources.Add(vertex.Vertex.boundarySource);
                return vertex.Index;
            }
        }
        return removed;

        void Collect(IReadOnlyList<FragmentData> meshes, bool body)
        {
            if (meshes == null) return;
            foreach (FragmentData mesh in meshes)
            {
                if (mesh == null) continue;
                if (owners.TryGetValue(mesh, out bool previous))
                {
                    if (previous != body)
                        foreach (BodyJoinRegion group in groups.Values)
                            foreach (JoinFace face in group.Faces)
                                if (face.Mesh == mesh) group.Valid = false;
                    continue;
                }
                owners.Add(mesh, body);
                int sm = mesh.CutFaceSubMeshIndex;
                for (int triangle = 0; triangle < mesh.Triangles[sm].Count / 3; triangle++)
                {
                    TriangleProvenance p = mesh.GetTriangleProvenance(sm, triangle);
                    if (p.surfaceType != FragmentSurfaceType.CutSurface || p.boundaryPairId < 0 ||
                        p.boundaryLoopId < 0 || p.boundaryFaceId < 0 ||
                        p.cutOperationId != -1 || p.cagePlaneId != -1) continue;
                    var key = (p.boundaryPairId, p.boundaryLoopId, p.boundaryFaceId);
                    if (!groups.TryGetValue(key, out BodyJoinRegion group))
                        groups.Add(key, group = new BodyJoinRegion());
                    var face = new JoinFace(mesh, triangle, p, body);
                    group.Faces.Add(face);
                    double area = RegionCross(p.Region0, p.Region1, p.Region2);
                    group.Valid &= p.HasCommittedCutRegion &&
                        (p.sliceSide == FragmentSliceSide.Top ? area > 0 :
                         p.sliceSide == FragmentSliceSide.Bottom && area < 0) &&
                        ValidRegionPoint(p.Region0) && ValidRegionPoint(p.Region1) && ValidRegionPoint(p.Region2) &&
                        !MathUtils.TriangleNormal(face.Vertices[0].Vertex.position,
                            face.Vertices[1].Vertex.position, face.Vertices[2].Vertex.position).Equals(Vector3.zero);
                }
            }
        }
    }

    private sealed class BodyJoinRegion
    {
        internal bool Valid = true;
        internal readonly List<JoinFace> Faces = new List<JoinFace>();
        internal readonly Dictionary<JoinFace, List<List<JoinVertex>>> Changes =
            new Dictionary<JoinFace, List<List<JoinVertex>>>();
        internal readonly Dictionary<JoinEdge, int> EdgeChanges = new Dictionary<JoinEdge, int>();
    }

    private sealed class JoinFace
    {
        internal readonly FragmentData Mesh;
        internal readonly int Triangle;
        internal readonly TriangleProvenance Provenance;
        internal readonly bool Body;
        internal readonly JoinVertex[] Vertices = new JoinVertex[3];
        internal JoinFace(FragmentData mesh, int triangle, TriangleProvenance p, bool body)
        {
            Mesh = mesh; Triangle = triangle; Provenance = p; Body = body;
            for (int i = 0; i < 3; i++)
            {
                int index = mesh.Triangles[mesh.CutFaceSubMeshIndex][triangle * 3 + i];
                Vertices[i] = new JoinVertex(p.RegionCorner(i), ReadVertex(mesh, index), index);
            }
        }
        internal List<CutRegionPoint> Polygon() =>
            new List<CutRegionPoint> { Provenance.Region0, Provenance.Region1, Provenance.Region2 };
    }

    private sealed class JoinVertex
    {
        internal readonly CutRegionPoint Point;
        internal readonly MeshVertex Vertex;
        internal int Index;
        internal JoinVertex(CutRegionPoint point, MeshVertex vertex, int index)
        { Point = point; Vertex = vertex; Index = index; }
    }

    private readonly struct JoinEdge : IEquatable<JoinEdge>
    {
        private readonly CutBoundaryPoint a, b;
        internal JoinEdge(CutBoundaryPoint first, CutBoundaryPoint second)
        { a = first; b = second; }
        public bool Equals(JoinEdge other) =>
            (a == other.a && b == other.b) || (a == other.b && b == other.a);
        public override bool Equals(object obj) => obj is JoinEdge other && Equals(other);
        public override int GetHashCode() => a.GetHashCode() ^ b.GetHashCode();
    }

    private static bool PlanBodyJoin(BodyJoinRegion group)
    {
        // More than one owner on the same side of the same domain is ambiguous.
        // Include final detached owners so exposed portions cannot be consumed.
        for (int i = 0; i < group.Faces.Count; i++)
            for (int j = i + 1; j < group.Faces.Count; j++)
            {
                JoinFace a = group.Faces[i], b = group.Faces[j];
                if (a.Provenance.sliceSide == b.Provenance.sliceSide &&
                    HasRegionArea(IntersectRegion(a.Polygon(), b.Polygon()))) return false;
            }
        foreach (JoinFace face in group.Faces)
        {
            if (!face.Body) continue;
            var pieces = new List<List<CutRegionPoint>> { face.Polygon() };
            bool changed = false;
            foreach (JoinFace other in group.Faces)
            {
                if (!other.Body ||
                    Opposite(face.Provenance.sliceSide) != other.Provenance.sliceSide ||
                    !MatchingSkinning(face.Mesh, other.Mesh)) continue;
                List<CutRegionPoint> overlap = IntersectRegion(face.Polygon(), other.Polygon());
                if (!HasRegionArea(overlap)) continue;
                foreach (CutRegionPoint p in overlap)
                    if (!MatchingRegionGeometry(face, other, p)) return false;
                changed = true;
                var remaining = new List<List<CutRegionPoint>>();
                foreach (var piece in pieces) SubtractRegion(piece, other.Polygon(), remaining);
                pieces = remaining;
            }
            if (!changed) continue;
            var replacement = new List<List<JoinVertex>>();
            var resolved = new List<JoinVertex>(face.Vertices);
            foreach (var piece in pieces)
            {
                var polygon = new List<JoinVertex>(piece.Count);
                foreach (CutRegionPoint p in piece)
                {
                    JoinVertex vertex = ResolveJoinVertex(face, p, group.Faces, resolved);
                    // Do not invent crossings or move surrounding surfaces.
                    if (vertex == null) return false;
                    polygon.Add(vertex);
                }
                if (!TriangulateJoinPolygon(face, polygon, replacement)) return false;
            }
            group.Changes.Add(face, replacement);
            if (!ChangeJoinEdges(group.EdgeChanges, face.Vertices, -1)) return false;
            foreach (var triangle in replacement)
                if (!ChangeJoinEdges(group.EdgeChanges, triangle, 1)) return false;
        }
        return group.Changes.Count > 0;
    }

    private static JoinVertex ResolveJoinVertex(JoinFace face, CutRegionPoint point,
        List<JoinFace> family, List<JoinVertex> resolved)
    {
        foreach (JoinVertex vertex in resolved)
            if (SameRegionPoint(vertex.Point, point) && MatchingRegionPoint(face, point, vertex.Vertex)) return vertex;
        foreach (JoinFace source in family)
            foreach (JoinVertex candidate in source.Vertices)
            {
                if (!SameRegionPoint(candidate.Point, point) || candidate.Vertex.boundaryPoint == null ||
                    !MatchingSkinning(face.Mesh, source.Mesh) ||
                    !MatchingRegionPoint(face, point, candidate.Vertex) ||
                    !MatchingRegionPoint(face, candidate.Point, candidate.Vertex)) continue;
                RegionWeights(face, candidate.Point, out double a, out double b, out double c);
                MeshVertex x = face.Vertices[0].Vertex, y = face.Vertices[1].Vertex, z = face.Vertices[2].Vertex;
                MeshVertex vertex = candidate.Vertex;
                vertex.slicePosition = Weighted(x.slicePosition, y.slicePosition, z.slicePosition, a, b, c);
                vertex.normal = Weighted(x.normal, y.normal, z.normal, a, b, c);
                vertex.uv = x.uv * (float)a + y.uv * (float)b + z.uv * (float)c;
                vertex.tangent = x.tangent * (float)a + y.tangent * (float)b + z.tangent * (float)c;
                int index = source.Mesh == face.Mesh &&
                    vertex.slicePosition.Equals(candidate.Vertex.slicePosition) &&
                    vertex.normal.Equals(candidate.Vertex.normal) && vertex.uv.Equals(candidate.Vertex.uv) &&
                    vertex.tangent.Equals(candidate.Vertex.tangent) ? candidate.Index : -1;
                var result = new JoinVertex(candidate.Point, vertex, index);
                resolved.Add(result);
                return result;
            }
        return null;
    }

    private static bool TriangulateJoinPolygon(JoinFace face, List<JoinVertex> polygon,
        List<List<JoinVertex>> output)
    {
        if (!HasRegionArea(Points(polygon))) return false;
        var vertices = new List<MeshVertex>(polygon.Count);
        var order = new List<int>(polygon.Count);
        for (int i = 0; i < polygon.Count; i++)
        { vertices.Add(polygon[i].Vertex); order.Add(i); }
        Vector3 normal = MathUtils.TriangleNormal(face.Vertices[0].Vertex.slicePosition,
            face.Vertices[1].Vertex.slicePosition, face.Vertices[2].Vertex.slicePosition);
        if (normal.Equals(Vector3.zero)) return false;
        var loop = new CutBoundaryLoop(order, vertices, new List<EdgeConstraint>(), false, order);
        var triangles = new List<int>();
        // Reuse the existing boundary-preserving ear clipper. An incomplete
        // partition leaves the original interface intact rather than losing area.
        MeshSlicer.TriangulateOrderedBoundary(order, loop, vertices, normal, triangles);
        if (triangles.Count != (polygon.Count - 2) * 3) return false;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            var triangle = new List<JoinVertex> { polygon[triangles[i]],
                polygon[triangles[i + 1]], polygon[triangles[i + 2]] };
            double area = RegionCross(triangle[0].Point, triangle[1].Point, triangle[2].Point);
            if (area == 0 || Math.Sign(area) != Math.Sign(RegionCross(
                face.Provenance.Region0, face.Provenance.Region1, face.Provenance.Region2))) return false;
            output.Add(triangle);
        }
        return true;
    }

    private static bool MatchingRegionPoint(JoinFace face, CutRegionPoint point, MeshVertex vertex)
    {
        RegionWeights(face, point, out double a, out double b, out double c);
        if (!Weighted(face.Vertices[0].Vertex.position, face.Vertices[1].Vertex.position,
            face.Vertices[2].Vertex.position, a, b, c).Equals(vertex.position)) return false;
        for (int corner = 0; corner < 4; corner++)
        {
            int bone = BoneIndex(vertex.boneWeight, corner);
            if (RegionBoneWeight(face, bone, a, b, c) != (float)BoneInfluence(vertex.boneWeight, bone)) return false;
        }
        for (int i = 0; i < 3; i++)
            for (int slot = 0; slot < 4; slot++)
            {
                int bone = BoneIndex(face.Vertices[i].Vertex.boneWeight, slot);
                if (RegionBoneWeight(face, bone, a, b, c) != (float)BoneInfluence(vertex.boneWeight, bone)) return false;
            }
        return true;
    }

    private static bool MatchingRegionGeometry(JoinFace a, JoinFace b, CutRegionPoint point)
    {
        RegionWeights(a, point, out double a0, out double a1, out double a2);
        RegionWeights(b, point, out double b0, out double b1, out double b2);
        if (!Weighted(a.Vertices[0].Vertex.position, a.Vertices[1].Vertex.position,
                a.Vertices[2].Vertex.position, a0, a1, a2).Equals(
            Weighted(b.Vertices[0].Vertex.position, b.Vertices[1].Vertex.position,
                b.Vertices[2].Vertex.position, b0, b1, b2))) return false;
        // Compare bone influences, not the incidental ordering of four slots.
        for (int corner = 0; corner < 3; corner++)
            for (int slot = 0; slot < 4; slot++)
            {
                int bone = BoneIndex(a.Vertices[corner].Vertex.boneWeight, slot);
                if (RegionBoneWeight(a, bone, a0, a1, a2) != RegionBoneWeight(b, bone, b0, b1, b2)) return false;
                bone = BoneIndex(b.Vertices[corner].Vertex.boneWeight, slot);
                if (RegionBoneWeight(a, bone, a0, a1, a2) != RegionBoneWeight(b, bone, b0, b1, b2)) return false;
            }
        return true;
    }

    private static int BoneIndex(BoneWeight w, int slot) => slot == 0 ? w.boneIndex0 :
        slot == 1 ? w.boneIndex1 : slot == 2 ? w.boneIndex2 : w.boneIndex3;
    private static double BoneInfluence(BoneWeight w, int bone) =>
        (w.boneIndex0 == bone ? (double)w.weight0 : 0) + (w.boneIndex1 == bone ? (double)w.weight1 : 0) +
        (w.boneIndex2 == bone ? (double)w.weight2 : 0) + (w.boneIndex3 == bone ? (double)w.weight3 : 0);
    private static float RegionBoneWeight(JoinFace face, int bone, double a, double b, double c) =>
        (float)(BoneInfluence(face.Vertices[0].Vertex.boneWeight, bone) * a +
            BoneInfluence(face.Vertices[1].Vertex.boneWeight, bone) * b +
            BoneInfluence(face.Vertices[2].Vertex.boneWeight, bone) * c);

    private static void RegionWeights(JoinFace face, CutRegionPoint p, out double a, out double b, out double c)
    {
        TriangleProvenance f = face.Provenance;
        if (ExactRegionPoint(p, f.Region0)) { a = 1; b = c = 0; return; }
        if (ExactRegionPoint(p, f.Region1)) { b = 1; a = c = 0; return; }
        if (ExactRegionPoint(p, f.Region2)) { c = 1; a = b = 0; return; }
        double area = RegionCross(f.Region0, f.Region1, f.Region2);
        b = RegionCross(f.Region0, p, f.Region2) / area;
        c = RegionCross(f.Region0, f.Region1, p) / area;
        a = 1 - b - c;
    }

    private static Vector3 Weighted(Vector3 x, Vector3 y, Vector3 z, double a, double b, double c) =>
        new Vector3((float)(x.x * a + y.x * b + z.x * c),
            (float)(x.y * a + y.y * b + z.y * c), (float)(x.z * a + y.z * b + z.z * c));

    private static bool MatchingSkinning(FragmentData a, FragmentData b)
    {
        if (a.BindPoses.Length != b.BindPoses.Length) return false;
        for (int i = 0; i < a.BindPoses.Length; i++)
            if (!a.BindPoses[i].Equals(b.BindPoses[i])) return false;
        return true;
    }

    private static List<CutRegionPoint> Points(IReadOnlyList<JoinVertex> vertices)
    {
        var result = new List<CutRegionPoint>(vertices.Count);
        foreach (JoinVertex vertex in vertices) result.Add(vertex.Point);
        return result;
    }

    private static double RegionCross(CutRegionPoint a, CutRegionPoint b, CutRegionPoint c) =>
        (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);
    private static double RegionArea(List<CutRegionPoint> polygon)
    {
        double area = 0;
        for (int i = 1; i + 1 < polygon.Count; i++)
            area += RegionCross(polygon[0], polygon[i], polygon[i + 1]);
        return area;
    }
    private static bool HasRegionArea(List<CutRegionPoint> polygon) => polygon.Count >= 3 && RegionArea(polygon) != 0;
    private static bool ValidRegionPoint(CutRegionPoint p) =>
        !double.IsNaN(p.U) && !double.IsInfinity(p.U) && !double.IsNaN(p.V) && !double.IsInfinity(p.V) &&
        p.U >= 0 && p.V >= 0 && p.U + p.V <= 1;
    private static bool SameRegionPoint(CutRegionPoint a, CutRegionPoint b)
    {
        // Roundoff in the original triangle's dimensionless coordinates only;
        // this neither identifies nor welds points by their world-space distance.
        const double roundoff = 32 * 2.2204460492503131e-16;
        return Math.Abs(a.U - b.U) <= roundoff * (1 + Math.Abs(a.U) + Math.Abs(b.U)) &&
            Math.Abs(a.V - b.V) <= roundoff * (1 + Math.Abs(a.V) + Math.Abs(b.V));
    }

    private static bool ExactRegionPoint(CutRegionPoint a, CutRegionPoint b) => a.U == b.U && a.V == b.V;

    private static List<CutRegionPoint> IntersectRegion(List<CutRegionPoint> polygon, List<CutRegionPoint> mask)
    {
        double sign = RegionArea(mask) > 0 ? 1 : -1;
        for (int i = 0; i < mask.Count && polygon.Count > 0; i++)
            polygon = ClipRegion(polygon, mask[i], mask[(i + 1) % mask.Count], sign, true);
        return polygon;
    }

    private static void SubtractRegion(List<CutRegionPoint> polygon, List<CutRegionPoint> mask,
        List<List<CutRegionPoint>> output)
    {
        if (!HasRegionArea(IntersectRegion(polygon, mask))) { output.Add(polygon); return; }
        double sign = RegionArea(mask) > 0 ? 1 : -1;
        for (int i = 0; i < mask.Count && HasRegionArea(polygon); i++)
        {
            var outside = ClipRegion(polygon, mask[i], mask[(i + 1) % mask.Count], sign, false);
            if (HasRegionArea(outside)) output.Add(outside);
            polygon = ClipRegion(polygon, mask[i], mask[(i + 1) % mask.Count], sign, true);
        }
    }

    private static List<CutRegionPoint> ClipRegion(List<CutRegionPoint> polygon,
        CutRegionPoint a, CutRegionPoint b, double sign, bool inside)
    {
        var result = new List<CutRegionPoint>();
        if (polygon.Count == 0) return result;
        CutRegionPoint previous = polygon[polygon.Count - 1];
        double previousDistance = RegionCross(a, b, previous) * sign;
        bool previousInside = inside ? previousDistance >= 0 : previousDistance <= 0;
        foreach (CutRegionPoint current in polygon)
        {
            double distance = RegionCross(a, b, current) * sign;
            bool currentInside = inside ? distance >= 0 : distance <= 0;
            if (currentInside != previousInside)
                Add(CutRegionPoint.Lerp(previous, current, previousDistance / (previousDistance - distance)));
            if (currentInside) Add(current);
            previous = current; previousDistance = distance; previousInside = currentInside;
        }
        if (result.Count > 1 && ExactRegionPoint(result[0], result[result.Count - 1])) result.RemoveAt(result.Count - 1);
        return result;

        void Add(CutRegionPoint p)
        {
            if (result.Count == 0 || !ExactRegionPoint(result[result.Count - 1], p)) result.Add(p);
        }
    }

    private static bool ChangeJoinEdges(Dictionary<JoinEdge, int> changes, IReadOnlyList<JoinVertex> polygon, int delta)
    {
        for (int i = 0; i < polygon.Count; i++)
        {
            CutBoundaryPoint a = polygon[i].Vertex.boundaryPoint?.Root;
            CutBoundaryPoint b = polygon[(i + 1) % polygon.Count].Vertex.boundaryPoint?.Root;
            if (a == null || b == null || a == b) return false;
            var edge = new JoinEdge(a, b);
            changes.TryGetValue(edge, out int count);
            changes[edge] = count + delta;
        }
        return true;
    }

    private static void PreserveBodyJoinBoundaries(List<BodyJoinRegion> plans, Dictionary<FragmentData, bool> owners)
    {
        var original = new Dictionary<JoinEdge, int>();
        foreach (BodyJoinRegion plan in plans)
            foreach (var entry in plan.EdgeChanges)
                if (entry.Value != 0) original[entry.Key] = 0;
        if (original.Count == 0) return;
        foreach (var owner in owners)
        {
            if (!owner.Value) continue;
            foreach (List<int> triangles in owner.Key.Triangles)
                for (int i = 0; i < triangles.Count; i += 3)
                    for (int j = 0; j < 3; j++)
                    {
                        CutBoundaryPoint a = ReadVertex(owner.Key, triangles[i + j]).boundaryPoint?.Root;
                        CutBoundaryPoint b = ReadVertex(owner.Key, triangles[i + (j + 1) % 3]).boundaryPoint?.Root;
                        if (a == null || b == null || a == b) continue;
                        var edge = new JoinEdge(a, b);
                        if (original.TryGetValue(edge, out int count)) original[edge] = count + 1;
                    }
        }
        // Cancelling one region can expose a dependency of another. Reuse the
        // original identity counts; no geometry is changed during planning.
        bool cancelled;
        do
        {
            cancelled = false;
            var totals = new Dictionary<JoinEdge, int>(original);
            foreach (BodyJoinRegion plan in plans)
                if (plan.Valid)
                    foreach (var change in plan.EdgeChanges)
                        if (change.Value != 0) totals[change.Key] += change.Value;
            foreach (var edge in totals)
            {
                if (edge.Value != 1 || original[edge.Key] == 1) continue;
                foreach (BodyJoinRegion plan in plans)
                    if (plan.Valid && plan.EdgeChanges.TryGetValue(edge.Key, out int delta) && delta != 0)
                    { plan.Valid = false; cancelled = true; }
            }
        } while (cancelled);
    }

    //GameCapstoneDesign
    public static FragmentData ReconcileBody(
        IReadOnlyList<FragmentData> preservedBodyParts,
        FragmentData interiorCandidate)
    {
        if (preservedBodyParts == null || preservedBodyParts.Count == 0 || interiorCandidate == null)
            return null;
        int operation = -1;
        if (interiorCandidate != null)
            foreach (TriangleProvenance p in interiorCandidate.TriangleProvenances[interiorCandidate.CutFaceSubMeshIndex])
                if (p.IsTrackedCutSurface) { operation = p.cutOperationId; break; }
        // The standalone extraction API treats its entire interior as detached.
        return ReconcileBody(preservedBodyParts, interiorCandidate, null, null, operation,
            System.Array.Empty<FragmentData>(), new[] { interiorCandidate });
    }

    internal static FragmentData ReconcileBody(
        IReadOnlyList<FragmentData> preservedBodyParts, FragmentData interiorCandidate,
        FragmentData originalSource, IReadOnlyList<Plane> cagePlanes, int cutOperationId,
        IReadOnlyList<FragmentData> retained, IReadOnlyList<FragmentData> detached)
    {
        if (interiorCandidate == null) return null;
        preservedBodyParts = preservedBodyParts ?? System.Array.Empty<FragmentData>();
        retained = retained ?? System.Array.Empty<FragmentData>();
        detached = detached ?? System.Array.Empty<FragmentData>();

        int vertexCapacity = interiorCandidate.vertexCount;
        FragmentData template = interiorCandidate;
        foreach (FragmentData bodyPart in preservedBodyParts)
        {
            if (bodyPart == null) continue;
            template = bodyPart;
            vertexCapacity += bodyPart.vertexCount;
        }

        var result = new FragmentData(vertexCapacity, 0, template.BindPoses,
            template.HasTangents, template.OriginalSubMeshCount);
        for (int sm = 0; sm < result.Triangles.Length; sm++)
        {
            int count = sm == result.CutFaceSubMeshIndex
                ? interiorCandidate.Triangles[interiorCandidate.CutFaceSubMeshIndex].Count : 0;
            foreach (FragmentData part in preservedBodyParts)
                if (part != null && sm < part.Triangles.Length) count += part.Triangles[sm].Count;
            result.ReserveTriangleIndices(sm, count);
        }
        var vertexMap = new Dictionary<VertexKey, int>(vertexCapacity);
        var reusable = FindReusableInputTriangles(preservedBodyParts, retained, detached, originalSource, cagePlanes);
        if (reusable != null)
            foreach (var key in reusable)
            {
                List<int> indices = originalSource.Triangles[key.subMesh];
                int offset = key.triangle * 3;
                result.AddTriangle(
                    GetOrAddVertex(originalSource, indices[offset], result, vertexMap, false),
                    GetOrAddVertex(originalSource, indices[offset + 1], result, vertexMap, false),
                    GetOrAddVertex(originalSource, indices[offset + 2], result, vertexMap, false),
                    key.subMesh, originalSource.GetTriangleProvenance(key.subMesh, key.triangle));
            }

        //GameCapstoneDesign
        // Sequential outside parts can contain overlapping temporary caps and
        // descendants that share provenance after later planes split them. Copying
        // those caps caused stacked and protruding red faces. Keep only original
        // and previously committed surfaces from outside parts.
        foreach (FragmentData bodyPart in preservedBodyParts)
        {
            CopyOriginalSurface(bodyPart, result, vertexMap, reusable);
            CopyPersistentGeneratedSurface(bodyPart, result, vertexMap, cutOperationId, reusable);
        }

        foreach (FragmentData fragment in retained)
        {
            CopyOriginalSurface(fragment, result, vertexMap, null);
            CopyPersistentGeneratedSurface(fragment, result, vertexMap, cutOperationId, null);
        }
        // Emit only the exposed cage regions after final ownership is known.
        foreach (FragmentData fragment in detached)
            CopyMirroredInteriorBoundary(fragment, result, vertexMap, cutOperationId);

        if (result.triangleCount == 0)
        {
            return null;
        }

        result.CalculateBounds();
        return result;
    }

    //GameCapstoneDesign
    /// <summary>
    /// Copies inherited caps and grid interfaces, omitting the current cage's
    /// contact faces. Only detached contact regions are mirrored separately.
    /// </summary>
    private static void CopyPersistentGeneratedSurface(
        FragmentData source, FragmentData target, Dictionary<VertexKey, int> vertexMap,
        int cutOperationId, HashSet<(int subMesh, int triangle)> reused)
    {
        if (source == null)
        {
            return;
        }

        int subMesh = source.CutFaceSubMeshIndex;
        List<int> triangles = source.Triangles[subMesh];
        List<TriangleProvenance> provenances = source.TriangleProvenances[subMesh];
        for (int triangleIndex = 0; triangleIndex < triangles.Count / 3; triangleIndex++)
        {
            TriangleProvenance provenance = provenances[triangleIndex];
            if (provenance.surfaceType != FragmentSurfaceType.CutSurface ||
                (provenance.IsTrackedCutSurface && provenance.cutOperationId == cutOperationId) ||
                (reused != null && reused.Contains((subMesh, provenance.originTriangle))))
            {
                continue;
            }

            int offset = triangleIndex * 3;
            bool preserveCutRegion = provenance.cutOperationId == -1 && provenance.cagePlaneId == -1 &&
                provenance.boundaryPairId >= 0 && provenance.boundaryLoopId >= 0 && provenance.boundaryFaceId >= 0;
            int v0 = GetOrAddVertex(source, triangles[offset], target, vertexMap, false, preserveCutRegion);
            int v1 = GetOrAddVertex(source, triangles[offset + 1], target, vertexMap, false, preserveCutRegion);
            int v2 = GetOrAddVertex(source, triangles[offset + 2], target, vertexMap, false, preserveCutRegion);
            target.AddTriangle(
                v0,
                v1,
                v2,
                target.CutFaceSubMeshIndex,
                provenance);
        }
    }

    //GameCapstoneDesign
    private static void CopyOriginalSurface(
        FragmentData source,
        FragmentData target,
        Dictionary<VertexKey, int> vertexMap,
        HashSet<(int subMesh, int triangle)> reused)
    {
        if (source == null)
        {
            return;
        }

        //GameCapstoneDesign
        // Preserve each source material slot instead of collapsing the entire
        // imported surface into submesh zero.
        for (int subMeshIndex = 0;
             subMeshIndex < source.OriginalSubMeshCount;
             subMeshIndex++)
        {
            List<int> triangles = source.Triangles[subMeshIndex];
            List<TriangleProvenance> provenances = source.TriangleProvenances[subMeshIndex];

            for (int triangleIndex = 0; triangleIndex < triangles.Count / 3; triangleIndex++)
            {
                TriangleProvenance provenance = provenances[triangleIndex];
                if (provenance.surfaceType != FragmentSurfaceType.OriginalSurface)
                {
                    continue;
                }
                if (reused != null && reused.Contains((subMeshIndex, provenance.originTriangle))) continue;

                int offset = triangleIndex * 3;
                int v0 = GetOrAddVertex(source, triangles[offset], target, vertexMap, false);
                int v1 = GetOrAddVertex(source, triangles[offset + 1], target, vertexMap, false);
                int v2 = GetOrAddVertex(source, triangles[offset + 2], target, vertexMap, false);
                target.AddTriangle(v0, v1, v2, subMeshIndex, provenance);
            }
        }
    }

    //GameCapstoneDesign
    private static void CopyMirroredInteriorBoundary(
        FragmentData source,
        FragmentData target,
        Dictionary<VertexKey, int> vertexMap, int cutOperationId)
    {
        if (source == null) return;
        int subMesh = source.CutFaceSubMeshIndex;
        List<int> triangles = source.Triangles[subMesh];
        List<TriangleProvenance> provenances = source.TriangleProvenances[subMesh];

        for (int triangleIndex = 0; triangleIndex < triangles.Count / 3; triangleIndex++)
        {
            TriangleProvenance provenance = provenances[triangleIndex];
            if (!provenance.IsTrackedCutSurface || provenance.cutOperationId != cutOperationId)
            {
                continue;
            }

            int offset = triangleIndex * 3;
            int v0 = GetOrAddVertex(source, triangles[offset], target, vertexMap, true);
            int v1 = GetOrAddVertex(source, triangles[offset + 1], target, vertexMap, true);
            int v2 = GetOrAddVertex(source, triangles[offset + 2], target, vertexMap, true);

            provenance.sliceSide = Opposite(provenance.sliceSide);
            provenance = provenance.ReorderCutRegion(0, 2, 1);
            target.AddTriangle(v0, v2, v1, target.CutFaceSubMeshIndex, provenance);
        }
    }

    //GameCapstoneDesign
    private static int GetOrAddVertex(
        FragmentData source,
        int sourceIndex,
        FragmentData target,
        Dictionary<VertexKey, int> vertexMap,
        bool mirrorSurface, bool preserveCutRegion = false)
    {
        MeshVertex vertex = ReadVertex(source, sourceIndex);

        if (mirrorSurface)
        {
            vertex.normal = -vertex.normal;
            vertex.tangent.w = -vertex.tangent.w;
        }

        // Region boundary checks require an identity; vertex reuse must not invent one.
        bool canMerge = !preserveCutRegion || vertex.boundaryPoint != null;
        var key = new VertexKey(vertex, preserveCutRegion);
        if (canMerge && vertexMap.TryGetValue(key, out int existingIndex))
        {
            return existingIndex;
        }

        int newIndex = target.Vertices.Count;
        target.Vertices.Add(vertex);
        if (canMerge) vertexMap.Add(key, newIndex);
        return newIndex;
    }

    private sealed class InputTriangleGroup
    {
        internal int TriangleCount, CornerMask;
        internal bool CanReuse;
        internal HashSet<CutBoundaryPoint> ExtraPoints;
    }

    // Select source triangles during body construction, never simplify a completed
    // mesh. Temporary clipping and its boundary graph remain unchanged.
    private static HashSet<(int subMesh, int triangle)> FindReusableInputTriangles(
        IReadOnlyList<FragmentData> bodyParts, IReadOnlyList<FragmentData> retained,
        IReadOnlyList<FragmentData> detached,
        FragmentData source, IReadOnlyList<Plane> cagePlanes)
    {
        if (source == null || cagePlanes == null) return null;
        var planes = new List<MathUtils.PlaneEquation>(cagePlanes.Count);
        foreach (Plane plane in cagePlanes)
            planes.Add(new MathUtils.PlaneEquation(plane.normal.normalized, plane.ClosestPointOnPlane(Vector3.zero)));
        var groups = new Dictionary<(int subMesh, int triangle), InputTriangleGroup>();

        foreach (FragmentData part in bodyParts)
        {
            if (part == null) continue;
            for (int sm = 0; sm < part.Triangles.Length; sm++)
                for (int t = 0; t < part.TriangleProvenances[sm].Count; t++)
                {
                    TriangleProvenance p = part.TriangleProvenances[sm][t];
                    if (!p.InputWasSplit || p.originTriangle < 0 ||
                        p.originTriangle >= source.Triangles[sm].Count / 3) continue;
                    var key = (subMesh: sm, triangle: p.originTriangle);
                    if (!groups.TryGetValue(key, out InputTriangleGroup group))
                    {
                        group = new InputTriangleGroup();
                        groups.Add(key, group);
                        MeshVertex a = Corner(key, 0), b = Corner(key, 1), c = Corner(key, 2);
                        // Differently weighted corners may need the interpolated
                        // tessellation to retain their current skinned surface.
                        group.CanReuse = a.boneWeight.Equals(b.boneWeight) && a.boneWeight.Equals(c.boneWeight) &&
                            a.boundaryPoint != null && b.boundaryPoint != null && c.boundaryPoint != null &&
                            !CutBoundaryPoint.Same(a, b) && !CutBoundaryPoint.Same(a, c) && !CutBoundaryPoint.Same(b, c);
                        bool outside = false;
                        foreach (var plane in planes)
                            if (plane.SignedDistance(a.slicePosition) > MeshSlicer.PlaneDistanceEpsilon &&
                                plane.SignedDistance(b.slicePosition) > MeshSlicer.PlaneDistanceEpsilon &&
                                plane.SignedDistance(c.slicePosition) > MeshSlicer.PlaneDistanceEpsilon)
                            { outside = true; break; }
                        group.CanReuse &= outside;
                    }
                    group.CanReuse &= !p.InputGeometryChanged;
                    group.TriangleCount++;
                    for (int corner = 0; group.CanReuse && corner < 3; corner++)
                    {
                        MeshVertex vertex = ReadVertex(part, part.Triangles[sm][t * 3 + corner]);
                        if (vertex.boundaryPoint == null || !vertex.boneWeight.Equals(Corner(key, 0).boneWeight))
                        { group.CanReuse = false; break; }
                        bool originalCorner = false;
                        for (int i = 0; i < 3; i++)
                        {
                            MeshVertex original = Corner(key, i);
                            if (!CutBoundaryPoint.Same(vertex, original)) continue;
                            originalCorner = true;
                            // Grid events now use source coordinates, while the
                            // original pose is retained only for cage classification.
                            group.CanReuse &= vertex.position.Equals(original.position) && vertex.normal.Equals(original.normal) &&
                                vertex.uv.Equals(original.uv) && vertex.tangent.Equals(original.tangent);
                            group.CornerMask |= 1 << i;
                        }
                        if (!originalCorner)
                            (group.ExtraPoints ??= new HashSet<CutBoundaryPoint>()).Add(vertex.boundaryPoint.Root);
                    }
                }
        }
        var reusable = new HashSet<(int subMesh, int triangle)>();
        foreach (var entry in groups)
            if (entry.Value.CanReuse && entry.Value.CornerMask == 7 &&
                entry.Value.TriangleCount > 1 && entry.Value.ExtraPoints != null)
                reusable.Add(entry.Key);
        if (reusable.Count == 0) return reusable;

        // A split point can disappear only when every surface that still needs
        // it is also replaced. Propagate dependencies, including render seams.
        var removers = new Dictionary<CutBoundaryPoint, HashSet<(int subMesh, int triangle)>>();
        var dependents = new Dictionary<(int subMesh, int triangle), HashSet<(int subMesh, int triangle)>>();
        var blocked = new HashSet<(int subMesh, int triangle)>();
        var pending = new Queue<(int subMesh, int triangle)>();
        foreach (var key in reusable)
            foreach (CutBoundaryPoint point in groups[key].ExtraPoints)
            {
                if (!removers.TryGetValue(point, out var owners))
                    removers.Add(point, owners = new HashSet<(int subMesh, int triangle)>());
                owners.Add(key);
            }
        foreach (MeshVertex vertex in source.Vertices)
            if (vertex.boundaryPoint != null && removers.TryGetValue(vertex.boundaryPoint.Root, out var owners))
                foreach (var owner in owners) Block(owner);
        foreach (FragmentData part in bodyParts) CheckReferences(part, false);
        foreach (FragmentData part in retained) CheckReferences(part, true);
        foreach (FragmentData part in detached) CheckReferences(part, true);
        while (pending.Count > 0)
        {
            var key = pending.Dequeue();
            reusable.Remove(key);
            if (dependents.TryGetValue(key, out var affected))
                foreach (var other in affected) Block(other);
        }
        return reusable;

        MeshVertex Corner((int subMesh, int triangle) key, int corner) =>
            source.Vertices[source.Triangles[key.subMesh][key.triangle * 3 + corner]];

        void Block((int subMesh, int triangle) key)
        {
            if (blocked.Add(key)) pending.Enqueue(key);
        }

        void CheckReferences(FragmentData part, bool interiorSide)
        {
            if (part == null) return;
            for (int sm = 0; sm < part.Triangles.Length; sm++)
                for (int t = 0; t < part.TriangleProvenances[sm].Count; t++)
                {
                    TriangleProvenance p = part.TriangleProvenances[sm][t];
                    var owner = (subMesh: sm, triangle: p.originTriangle);
                    bool candidate = p.originTriangle >= 0 && reusable.Contains(owner);
                    bool replaceOwner = candidate && !interiorSide && p.InputWasSplit;
                    if (candidate && !replaceOwner) Block(owner);
                    for (int i = 0; i < 3; i++)
                    {
                        MeshVertex vertex = ReadVertex(part, part.Triangles[sm][t * 3 + i]);
                        if (vertex.boundaryPoint == null || !removers.TryGetValue(vertex.boundaryPoint.Root, out var users)) continue;
                        foreach (var user in users)
                        {
                            if (!replaceOwner) { Block(user); continue; }
                            if (user == owner) continue;
                            if (!dependents.TryGetValue(owner, out var affected))
                                dependents.Add(owner, affected = new HashSet<(int subMesh, int triangle)>());
                            affected.Add(user);
                        }
                    }
                }
        }
    }

    private static MeshVertex ReadVertex(FragmentData source, int index) =>
        index < source.Vertices.Count ? source.Vertices[index] : source.CutVertices[index - source.Vertices.Count];

    //GameCapstoneDesign
    private static FragmentSliceSide Opposite(FragmentSliceSide side)
    {
        if (side == FragmentSliceSide.Top)
        {
            return FragmentSliceSide.Bottom;
        }

        if (side == FragmentSliceSide.Bottom)
        {
            return FragmentSliceSide.Top;
        }

        return FragmentSliceSide.Unspecified;
    }

    //GameCapstoneDesign
    private readonly struct VertexKey : IEquatable<VertexKey>
    {
        private readonly bool preserveCutRegion;
        private readonly CutBoundaryPoint boundaryRoot;
        private readonly Vector3 slicePosition;
        private readonly Vector3 position;
        private readonly int nx;
        private readonly int ny;
        private readonly int nz;
        private readonly int ux;
        private readonly int uy;
        private readonly int tx;
        private readonly int ty;
        private readonly int tz;
        private readonly int tw;
        private readonly int bi0;
        private readonly int bi1;
        private readonly int bi2;
        private readonly int bi3;
        private readonly int bw0;
        private readonly int bw1;
        private readonly int bw2;
        private readonly int bw3;

        public VertexKey(MeshVertex vertex, bool preserveCutRegion)
        {
            this.preserveCutRegion = preserveCutRegion;
            // Snapshot the root, never follow a mutable parent chain in Equals/hash.
            boundaryRoot = preserveCutRegion ? vertex.boundaryPoint?.Root : null;
            slicePosition = preserveCutRegion ? vertex.slicePosition : default;
            // Reconciliation copies completed geometry; it must not move a cap
            // vertex onto a nearby vertex by treating a quantization cell as a point.
            position = vertex.position;
            nx = AttributeKey(vertex.normal.x, preserveCutRegion);
            ny = AttributeKey(vertex.normal.y, preserveCutRegion);
            nz = AttributeKey(vertex.normal.z, preserveCutRegion);
            ux = AttributeKey(vertex.uv.x, preserveCutRegion);
            uy = AttributeKey(vertex.uv.y, preserveCutRegion);
            tx = AttributeKey(vertex.tangent.x, preserveCutRegion);
            ty = AttributeKey(vertex.tangent.y, preserveCutRegion);
            tz = AttributeKey(vertex.tangent.z, preserveCutRegion);
            tw = AttributeKey(vertex.tangent.w, preserveCutRegion);
            bi0 = vertex.boneWeight.boneIndex0;
            bi1 = vertex.boneWeight.boneIndex1;
            bi2 = vertex.boneWeight.boneIndex2;
            bi3 = vertex.boneWeight.boneIndex3;
            bw0 = AttributeKey(vertex.boneWeight.weight0, preserveCutRegion);
            bw1 = AttributeKey(vertex.boneWeight.weight1, preserveCutRegion);
            bw2 = AttributeKey(vertex.boneWeight.weight2, preserveCutRegion);
            bw3 = AttributeKey(vertex.boneWeight.weight3, preserveCutRegion);
        }

        public bool Equals(VertexKey other)
        {
            return preserveCutRegion == other.preserveCutRegion &&
                   (!preserveCutRegion || boundaryRoot == other.boundaryRoot &&
                    slicePosition.Equals(other.slicePosition)) &&
                   position.Equals(other.position) &&
                   nx == other.nx && ny == other.ny && nz == other.nz &&
                   ux == other.ux && uy == other.uy &&
                   tx == other.tx && ty == other.ty && tz == other.tz && tw == other.tw &&
                   bi0 == other.bi0 && bi1 == other.bi1 && bi2 == other.bi2 && bi3 == other.bi3 &&
                   bw0 == other.bw0 && bw1 == other.bw1 && bw2 == other.bw2 && bw3 == other.bw3;
        }

        public override bool Equals(object obj)
        {
            return obj is VertexKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                if (preserveCutRegion)
                {
                    hash = hash * 31 + 1;
                    hash = hash * 31 + (boundaryRoot?.GetHashCode() ?? 0);
                    hash = hash * 31 + slicePosition.GetHashCode();
                }
                hash = hash * 31 + position.GetHashCode();
                hash = hash * 31 + nx;
                hash = hash * 31 + ny;
                hash = hash * 31 + nz;
                hash = hash * 31 + ux;
                hash = hash * 31 + uy;
                hash = hash * 31 + tx;
                hash = hash * 31 + ty;
                hash = hash * 31 + tz;
                hash = hash * 31 + tw;
                hash = hash * 31 + bi0;
                hash = hash * 31 + bi1;
                hash = hash * 31 + bi2;
                hash = hash * 31 + bi3;
                hash = hash * 31 + bw0;
                hash = hash * 31 + bw1;
                hash = hash * 31 + bw2;
                hash = hash * 31 + bw3;
                return hash;
            }
        }

        private static int AttributeKey(float value, bool preserveCutRegion)
        {
            if (!preserveCutRegion) return Mathf.RoundToInt(value * AttributePrecision);
            // Exact float identity, with float.Equals' signed-zero/NaN semantics.
            return BitConverter.SingleToInt32Bits(value == 0f ? 0f : float.IsNaN(value) ? float.NaN : value);
        }
    }
}
