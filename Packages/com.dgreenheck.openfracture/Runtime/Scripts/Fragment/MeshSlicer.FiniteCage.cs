using System;
using System.Collections.Generic;
using UnityEngine;

public static partial class MeshSlicer
{
    private const int CageSides = ImpactFractureCageBuilder.SideFaceCount;
    private const int CageFaces = ImpactFractureCageBuilder.FaceCount;

    // Fixed incidence comes from the cage builder, never from a plane-pair search.
    private sealed class FiniteCage
    {
        internal readonly MathUtils.PlaneEquation[] Planes = new MathUtils.PlaneEquation[CageFaces];
        internal readonly Vector3[] Corners = new Vector3[2 * CageSides];
        internal readonly int[,] EdgeCorners = new int[3 * CageSides, 2];
        internal readonly int[,] EdgeFaces = new int[3 * CageSides, 2];
        internal readonly int[][] Rings = new int[CageFaces][];
        internal Vector3 Minimum, Maximum;

        internal static FiniteCage Create(IReadOnlyList<Plane> input)
        {
            if (input.Count != CageFaces) return null;
            var cage = new FiniteCage();
            Vector3 margin = Vector3.zero;
            var expanded = new MathUtils.PlaneEquation[CageFaces];
            for (int p = 0; p < CageFaces; p++)
            {
                cage.Planes[p] = new MathUtils.PlaneEquation(input[p].normal, input[p].ClosestPointOnPlane(Vector3.zero));
                expanded[p] = new MathUtils.PlaneEquation(cage.Planes[p].Normal,
                    input[p].ClosestPointOnPlane(Vector3.zero) + cage.Planes[p].Normal * PlaneDistanceEpsilon);
            }
            for (int i = 0; i < cage.Corners.Length; i++)
            {
                int side = i % CageSides, previous = (side + CageSides - 1) % CageSides;
                int end = i < CageSides ? CageSides : CageSides + 1;
                if (!MathUtils.PlaneEquation.TryIntersectPlanes(cage.Planes[previous],
                    cage.Planes[side], cage.Planes[end], out Vector3 point, out Vector3 error)) return null;
                error += Abs(point) * (4f * 1.1920929e-7f);
                if (float.IsInfinity(error.x + error.y + error.z)) return null;
                for (int p = 0; p < CageFaces; p++)
                {
                    double d = cage.Planes[p].SignedDistance(point);
                    if (ClassifyPoint(d) == PlaneSide.Above) return null;
                    if (p != side && p != previous && p != end)
                    {
                        Vector3 n = Abs(cage.Planes[p].Normal);
                        if (d + n.x * (double)error.x + n.y * (double)error.y +
                            n.z * (double)error.z > PlaneDistanceEpsilon) return null;
                    }
                }
                cage.Corners[i] = point;
                // AABB rejection includes the existing OnPlane band. This is
                // only a broad-phase expansion; the actual cut planes stay fixed.
                if (!MathUtils.PlaneEquation.TryIntersectPlanes(expanded[previous], expanded[side],
                    expanded[end], out Vector3 padded, out Vector3 paddedError)) return null;
                error = Vector3.Max(error, Abs(padded - point) + paddedError);
                margin = Vector3.Max(margin, error);
                cage.Minimum = i == 0 ? point : Vector3.Min(cage.Minimum, point);
                cage.Maximum = i == 0 ? point : Vector3.Max(cage.Maximum, point);
            }
            Vector3 center = Vector3.zero;
            foreach (Vector3 corner in cage.Corners) center += corner / cage.Corners.Length;
            foreach (var plane in cage.Planes)
                if (ClassifyPoint(plane.SignedDistance(center)) != PlaneSide.Below) return null;
            cage.Minimum -= margin; cage.Maximum += margin;
            for (int i = 0; i < CageSides; i++)
            {
                int next = (i + 1) % CageSides, previous = (i + CageSides - 1) % CageSides;
                cage.SetEdge(i, i, next, i, CageSides);
                cage.SetEdge(CageSides + i, CageSides + i, CageSides + next, i, CageSides + 1);
                cage.SetEdge(2 * CageSides + i, i, CageSides + i, previous, i);
                cage.Rings[i] = new[] { i, next, CageSides + next, CageSides + i };
            }
            for (int e = 0; e < 3 * CageSides; e++)
                if (cage.Corners[cage.EdgeCorners[e, 0]].Equals(cage.Corners[cage.EdgeCorners[e, 1]])) return null;
            for (int p = CageSides; p < CageFaces; p++)
            {
                var ring = new int[CageSides];
                for (int i = 0; i < CageSides; i++) ring[i] = (p == CageSides ? 0 : CageSides) + i;
                cage.Rings[p] = ring;
            }
            for (int p = 0; p < CageFaces; p++)
            {
                int[] ring = cage.Rings[p];
                if (Vector3.Dot(MathUtils.TriangleNormal(cage.Corners[ring[0]],
                    cage.Corners[ring[1]], cage.Corners[ring[2]]), cage.Planes[p].Normal) < 0)
                    Array.Reverse(ring);
            }
            return cage;
        }
        private void SetEdge(int e, int a, int b, int p, int q)
        { EdgeCorners[e, 0] = a; EdgeCorners[e, 1] = b; EdgeFaces[e, 0] = p; EdgeFaces[e, 1] = q; }
        internal int Edge(int planes)
        {
            for (int e = 0; e < 3 * CageSides; e++)
                if ((planes & (1 << EdgeFaces[e, 0])) != 0 && (planes & (1 << EdgeFaces[e, 1])) != 0) return e;
            return -1;
        }
        internal int Corner(int planes)
        {
            for (int i = 0; i < Corners.Length; i++)
            {
                int s = i % CageSides, p = (s + CageSides - 1) % CageSides;
                int mask = (1 << s) | (1 << p) | (1 << (i < CageSides ? CageSides : CageSides + 1));
                if ((planes & mask) == mask) return i;
            }
            return -1;
        }
        internal bool Overlaps(Vector3 a, Vector3 b, Vector3 c) =>
            Vector3.Min(a, Vector3.Min(b, c)).x <= Maximum.x &&
            Vector3.Min(a, Vector3.Min(b, c)).y <= Maximum.y &&
            Vector3.Min(a, Vector3.Min(b, c)).z <= Maximum.z &&
            Vector3.Max(a, Vector3.Max(b, c)).x >= Minimum.x &&
            Vector3.Max(a, Vector3.Max(b, c)).y >= Minimum.y &&
            Vector3.Max(a, Vector3.Max(b, c)).z >= Minimum.z;
        private static Vector3 Abs(Vector3 p) => new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z));
    }

    // Request-local views of existing arrays; no input FragmentData/Root graph.
    private sealed class CageInput
    {
        internal Vector3[] Positions, Posed, Normals;
        internal Vector2[] UV;
        internal Vector4[] Tangents;
        internal BoneWeight[] Weights;
        internal Matrix4x4[] BindPoses, Skin;
        internal int[] Weld;
        internal int[][] Indices;
        internal bool BlendShapes;
        internal MeshVertex Vertex(int index) => new MeshVertex(Positions[index], Posed[index],
            index < Normals.Length ? Normals[index] : Vector3.up,
            index < UV.Length ? UV[index] : Vector2.zero,
            index < Tangents.Length ? Tangents[index] : default,
            index < Weights.Length ? Weights[index] : default);
    }
    private struct CagePoint
    {
        internal double U, V;
        internal int SourceEdges, Planes;
        internal CagePoint(double u, double v, int edges, int planes = 0)
        { U = u; V = v; SourceEdges = edges; Planes = planes; }
        internal double Parameter(int edge) => edge == 0 ? U : edge == 1 ? V : 1d - U - V;
    }
    private struct CageTriangle
    {
        internal int A, B, C, SubMesh, Origin;
        // null = outside, empty = unchanged inside; only clipped candidates allocate a polygon.
        internal CagePoint[] Polygon;
        // Retained only for actual clipped candidates; attribute replay consumes
        // these local coefficients rather than testing the edge against all planes again.
        internal double[] Distances;
        internal bool Unsupported;
        internal int Index(int i) => i == 0 ? A : i == 1 ? B : C;
    }
    private sealed class CageClipWorkspace
    {
        internal CagePoint[] Input = new CagePoint[CageFaces + 3], Output = new CagePoint[CageFaces + 3];
        internal readonly double[] Distances = new double[3 * CageFaces];
        internal readonly List<BoneInfluence> Influences = new List<BoneInfluence>(12);
        internal List<MeshVertex> SurfaceVertices;
        internal List<int> SurfaceIdentity, SurfaceTriangles;
        internal List<(double t, int index)> SurfaceOrder;
        internal List<EdgeConstraint> SurfaceConstraints;
        internal Dictionary<(int a, int b), EdgeConstraint> SurfaceBoundary;
    }
    private sealed class CageEvent
    {
        internal MeshVertex Vertex;
        internal int AnchorRecipe = -1;
        internal double[] CornerAngles;
        internal CageEdgeBlend EdgeBlend;
        internal double Parameter;
    }
    private sealed class CageEdgeBlend
    {
        internal int FirstWeld;
        internal double Enter, Exit = 1d;
        internal readonly List<(float fraction, bool enter)> Steps = new List<(float, bool)>(CageFaces);
    }
    private struct CageRecipe
    {
        internal int Triangle, Event;
        internal CagePoint Point;
    }
    private sealed class CagePatch
    {
        internal CagePoint[] Points;
        internal int[] Recipes, InnerOrder, Inner, Outer;
        internal bool Valid;
    }
    private sealed class CageFace
    {
        internal readonly List<int> Events = new List<int>();
        internal readonly List<EdgeConstraint> Constraints = new List<EdgeConstraint>();
        internal readonly Dictionary<int, int> Local = new Dictionary<int, int>();
        internal readonly List<MeshVertex> Vertices = new List<MeshVertex>();
        internal int[] Triangles = Array.Empty<int>();
        internal CutBoundaryDiagnostics Counts;
        internal bool Valid;
        internal int Add(int id)
        {
            if (Local.TryGetValue(id, out int index)) return index;
            index = Events.Count; Events.Add(id); Local.Add(id, index); return index;
        }
    }
    private readonly struct CageCrossing
    {
        internal readonly double T;
        internal readonly int Event;
        internal readonly double Jump;
        internal int Sign => (int)Math.Round(Jump);
        internal CageCrossing(double t, int id, double jump) { T = t; Event = id; Jump = jump; }
    }

    // Bounded parallelism, worker-local scratch, stable index-addressed results.
    // Thresholds are dispatch policies, not measured performance claims.
    private static void CageWork(int count, int threshold, Action<int, CageClipWorkspace> action, bool needsScratch = true)
    {
        if (count == 0) return;
#if !UNITY_WEBGL
        if (count >= threshold && Environment.ProcessorCount > 1)
        {
            System.Threading.Tasks.Parallel.For(0, count,
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) },
                () => needsScratch ? new CageClipWorkspace() : null,
                (i, state, scratch) => { action(i, scratch); return scratch; }, scratch => { });
            return;
        }
#endif
        var workspace = needsScratch ? new CageClipWorkspace() : null;
        for (int i = 0; i < count; i++) action(i, workspace);
    }

    internal static bool TrySliceFiniteCage(Mesh mesh, IReadOnlyList<Vector3> posed,
        Vector3[] sourcePositions, int[][] sourceTriangles, int originalMaterials,
        SkinnedMeshRenderer renderer, IReadOnlyList<Plane> planes, ImpactSurfacePropagationResult propagation,
        SliceOptions options, int operation, LocalFractureGeometry geometry,
        CutBoundaryDiagnosticSummary summary, string stage)
    {
        if (propagation == null || propagation.SourceMesh != mesh || !propagation.IsClosedOriented ||
            propagation.WeldIds?.Length != mesh.vertexCount || !ReferenceEquals(posed, propagation.PoseVertices))
            return false; // Open/nonmanifold input retains the existing plane slicer.
        FiniteCage cage = FiniteCage.Create(planes);
        if (cage == null || posed == null || posed.Count != mesh.vertexCount) return false;
        var input = new CageInput
        {
            Positions = sourcePositions ?? mesh.vertices, Posed = propagation.PoseVertices,
            Normals = mesh.normals, UV = mesh.uv, Tangents = mesh.tangents, Weights = mesh.boneWeights,
            BindPoses = mesh.bindposes, Weld = propagation.WeldIds, Indices = sourceTriangles
        };
        if (input.Posed == null || input.Indices == null) return false;
        if (renderer != null)
        {
            Transform[] bones = renderer.bones;
            input.Skin = new Matrix4x4[input.BindPoses.Length];
            Matrix4x4 toLocal = renderer.transform.worldToLocalMatrix;
            for (int i = 0; i < input.Skin.Length; i++)
            {
                if (i >= bones.Length || bones[i] == null) return false;
                input.Skin[i] = toLocal * bones[i].localToWorldMatrix * input.BindPoses[i];
            }
            for (int i = 0; i < mesh.blendShapeCount; i++)
                input.BlendShapes |= renderer.GetBlendShapeWeight(i) != 0f;
        }
        // Source welds validate posed closure; weights are checked only at actual shared cut events.
        var representatives = new int[input.Weld.Length];
        Array.Fill(representatives, -1);
        for (int i = 0; i < input.Weld.Length; i++)
        {
            int r = representatives[input.Weld[i]];
            if (r < 0) representatives[input.Weld[i]] = i;
            else if (!input.Posed[r].Equals(input.Posed[i])) return false;
        }
        int count = 0;
        foreach (int[] indices in input.Indices) count += indices.Length / 3;
        var work = new CageTriangle[count];
        int cursor = 0, inheritedOrigin = 0;
        for (int sm = 0; sm < input.Indices.Length; sm++)
        {
            int[] indices = input.Indices[sm];
            for (int i = 0; i < indices.Length; i += 3)
                work[cursor++] = new CageTriangle { A = indices[i], B = indices[i + 1], C = indices[i + 2],
                    SubMesh = sm, Origin = sm < originalMaterials ? i / 3 : inheritedOrigin++ };
        }
        CageWork(count, 1024, (index, scratch) =>
        {
            CageTriangle t = work[index];
            Vector3 a = input.Posed[t.A], b = input.Posed[t.B], c = input.Posed[t.C];
            if (!cage.Overlaps(a, b, c)) return;
            int ma = 0, mb = 0, mc = 0, oa = 0, ob = 0, oc = 0;
            for (int p = 0; p < CageFaces; p++)
            {
                double da = scratch.Distances[p * 3] = cage.Planes[p].SignedDistance(a);
                double db = scratch.Distances[p * 3 + 1] = cage.Planes[p].SignedDistance(b);
                double dc = scratch.Distances[p * 3 + 2] = cage.Planes[p].SignedDistance(c);
                PlaneSide sa = ClassifyPoint(da), sb = ClassifyPoint(db), sc = ClassifyPoint(dc);
                if (sa == PlaneSide.Above) ma |= 1 << p;
                if (sb == PlaneSide.Above) mb |= 1 << p;
                if (sc == PlaneSide.Above) mc |= 1 << p;
                if (sa == PlaneSide.OnPlane) oa |= 1 << p;
                if (sb == PlaneSide.OnPlane) ob |= 1 << p;
                if (sc == PlaneSide.OnPlane) oc |= 1 << p;
                if ((ma & mb & mc) != 0) return;
            }
            // A coincident source face is owned by its original surface, not by
            // a second generated cap. Opposite-facing contact has no volume in K.
            int coplanar = oa & ob & oc;
            if (coplanar != 0)
            {
                Vector3 normal = MathUtils.TriangleNormal(a, b, c);
                for (int p = 0; p < CageFaces; p++)
                    if ((coplanar & (1 << p)) != 0 && Dot(normal, cage.Planes[p].Normal) <= 0d) return;
            }
            if ((ma | mb | mc | oa | ob | oc) == 0)
            { t.Polygon = Array.Empty<CagePoint>(); work[index] = t; return; }
            scratch.Input[0] = new CagePoint(0, 0, 5, oa);
            scratch.Input[1] = new CagePoint(1, 0, 3, ob);
            scratch.Input[2] = new CagePoint(0, 1, 6, oc);
            int n = 3;
            for (int p = 0; p < CageFaces && n != 0; p++)
            {
                if (((ma | mb | mc | oa | ob | oc) & (1 << p)) == 0) continue;
                double da = scratch.Distances[p * 3], du = scratch.Distances[p * 3 + 1] - da,
                    dv = scratch.Distances[p * 3 + 2] - da;
                int m = 0;
                CagePoint previous = scratch.Input[n - 1];
                double dp = (previous.Planes & (1 << p)) != 0 ? 0d : da + previous.U * du + previous.V * dv;
                for (int i = 0; i < n; i++)
                {
                    CagePoint current = scratch.Input[i];
                    double d = (current.Planes & (1 << p)) != 0 ? 0d : da + current.U * du + current.V * dv;
                    if ((dp > 0d && d < 0d) || (dp < 0d && d > 0d))
                    {
                        double f = dp / (dp - d);
                        if (m == scratch.Output.Length) { t.Unsupported = true; work[index] = t; return; }
                        scratch.Output[m++] = new CagePoint(previous.U + (current.U - previous.U) * f,
                            previous.V + (current.V - previous.V) * f,
                            previous.SourceEdges & current.SourceEdges, (previous.Planes & current.Planes) | (1 << p));
                    }
                    if (d <= 0d)
                    {
                        if (m == scratch.Output.Length) { t.Unsupported = true; work[index] = t; return; }
                        scratch.Output[m++] = current;
                    }
                    previous = current; dp = d;
                }
                (scratch.Input, scratch.Output) = (scratch.Output, scratch.Input); n = m;
            }
            if (n == 0) return;
            var polygon = new CagePoint[n];
            for (int i = 0; i < n; i++)
            {
                CagePoint q = scratch.Input[i];
                for (int p = 0; p < CageFaces; p++)
                    if (ClassifyPoint(scratch.Distances[p * 3] +
                        q.U * (scratch.Distances[p * 3 + 1] - scratch.Distances[p * 3]) +
                        q.V * (scratch.Distances[p * 3 + 2] - scratch.Distances[p * 3])) == PlaneSide.OnPlane)
                        q.Planes |= 1 << p;
                polygon[i] = q;
            }
            t.Polygon = polygon;
            t.Distances = (double[])scratch.Distances.Clone(); work[index] = t;
        });
        foreach (var triangle in work) if (triangle.Unsupported) return false;

        var recipes = new List<CageRecipe>();
        var recipeMap = new Dictionary<(int kind, int a, int b, int mask), int>();
        int sourceCount = input.Positions.Length;
        var originalEvents = new int[sourceCount]; Array.Fill(originalEvents, -1);
        var sourceRoots = new CutBoundaryPoint[input.Positions.Length];
        var events = new List<CageEvent>();
        var eventMap = new Dictionary<(int kind, int a, int b, int mask), int>();
        var edgeBlends = new Dictionary<(int a, int b), CageEdgeBlend>();
        var patches = new CagePatch[count];
        int patchCount = 0;
        var faces = new CageFace[CageFaces];
        for (int p = 0; p < CageFaces; p++) faces[p] = new CageFace();
        var crossings = new List<CageCrossing>[3 * CageSides];
        for (int e = 0; e < crossings.Length; e++) crossings[e] = new List<CageCrossing>();
        var faceSegments = new Dictionary<(int face, int a, int b), (int count, int subMesh, int triangle, bool cut)>();
        bool supported = true;
        int Event((int kind, int a, int b, int mask) key)
        {
            if (eventMap.TryGetValue(key, out int id)) return id;
            id = events.Count;
            var v = new MeshVertex(default(Vector3)); v.boundaryPoint = new CutBoundaryPoint();
            events.Add(new CageEvent { Vertex = v });
            eventMap.Add(key, id); return id;
        }
        int Recipe(int ti, CagePoint q)
        {
            CageTriangle t = work[ti];
            int original = q.U == 0d && q.V == 0d ? t.A : q.U == 1d && q.V == 0d ? t.B :
                q.U == 0d && q.V == 1d ? t.C : -1;
            if (original >= 0 && q.Planes == 0) return original;
            int corner = q.Planes != 0 ? cage.Corner(q.Planes) : -1;
            if (original >= 0)
            {
                int pointId = originalEvents[original] = Event(corner >= 0 ? (3, corner, 0, 0) : (0, input.Weld[original], 0, 0));
                CageEvent point = events[pointId]; MeshVertex value = point.Vertex;
                value.boundaryPoint = sourceRoots[input.Weld[original]] ??= new CutBoundaryPoint(); point.Vertex = value;
                if (point.AnchorRecipe < 0) point.AnchorRecipe = original;
                return original;
            }
            int edge;
            (int kind, int a, int b, int mask) render, geometric;
            if (q.SourceEdges != 0)
            {
                int e = (q.SourceEdges & 1) != 0 ? 0 : (q.SourceEdges & 2) != 0 ? 1 : 2;
                int a = t.Index(e), b = t.Index((e + 1) % 3);
                render = (1, Math.Min(a, b), Math.Max(a, b), q.Planes);
                geometric = (1, Math.Min(input.Weld[a], input.Weld[b]), Math.Max(input.Weld[a], input.Weld[b]), q.Planes);
            }
            else if (corner >= 0) { render = (2, ti, corner, 0); geometric = (3, corner, 0, 0); }
            else if ((edge = cage.Edge(q.Planes)) >= 0)
            { render = (2, ti, edge, 1); geometric = (2, ti, edge, 0); }
            else { supported = false; return -1; }
            if (corner >= 0) geometric = (3, corner, 0, 0);
            if (recipeMap.TryGetValue(render, out int found)) return found;
            int id = sourceCount + recipes.Count;
            int ge = Event(geometric);
            if (q.SourceEdges != 0)
            {
                int e = (q.SourceEdges & 1) != 0 ? 0 : (q.SourceEdges & 2) != 0 ? 1 : 2;
                int a = e, b = (e + 1) % 3;
                if (input.Weld[t.Index(a)] > input.Weld[t.Index(b)]) (a, b) = (b, a);
                var key = (input.Weld[t.Index(a)], input.Weld[t.Index(b)]);
                if (!edgeBlends.TryGetValue(key, out var blend))
                {
                    blend = new CageEdgeBlend { FirstWeld = key.Item1 };
                    for (int p = 0; p < CageFaces; p++)
                    {
                        double da = t.Distances[p * 3 + a], db = t.Distances[p * 3 + b];
                        if ((da > 0d) == (db > 0d)) continue;
                        double parameter = da / (da - db);
                        bool enter = da > 0d;
                        if ((enter && parameter > blend.Enter) || (!enter && parameter < blend.Exit))
                        {
                            if (!(blend.Exit > blend.Enter)) { supported = false; break; }
                            blend.Steps.Add(((float)((parameter - blend.Enter) / (blend.Exit - blend.Enter)), enter));
                            if (enter) blend.Enter = parameter; else blend.Exit = parameter;
                        }
                    }
                    edgeBlends.Add(key, blend);
                }
                events[ge].EdgeBlend = blend;
                if (events[ge].AnchorRecipe < 0)
                {
                    int p = -1; double greatestChange = 0d;
                    for (int candidate = 0; candidate < CageFaces; candidate++)
                    {
                        if ((q.Planes & (1 << candidate)) == 0) continue;
                        double change = Math.Abs(t.Distances[candidate * 3 + a] - t.Distances[candidate * 3 + b]);
                        if (change > greatestChange) { greatestChange = change; p = candidate; }
                    }
                    if (p < 0) { supported = false; return -1; }
                    double da = t.Distances[p * 3 + a], db = t.Distances[p * 3 + b];
                    events[ge].Parameter = da / (da - db);
                }
            }
            recipes.Add(new CageRecipe { Triangle = ti, Point = q, Event = ge });
            recipeMap.Add(render, id);
            if (events[ge].AnchorRecipe < 0) events[ge].AnchorRecipe = id;
            return id;
        }
        int VertexEvent(int id) => id < sourceCount ? originalEvents[id] : recipes[id - sourceCount].Event;
        void Segment(int face, int a, int b, int subMesh, int triangle)
        {
            if (a == b) return;
            var key = (face, Math.Min(a, b), Math.Max(a, b));
            if (!faceSegments.TryGetValue(key, out var value)) value = (0, subMesh, triangle, false);
            value.count += a < b ? 1 : -1;
            value.cut |= subMesh >= originalMaterials;
            faceSegments[key] = value;
        }
        for (int ti = 0; ti < count; ti++)
        {
            CageTriangle t = work[ti];
            if (t.Polygon == null || t.Polygon.Length == 0) continue;
            var local = new CagePoint[t.Polygon.Length + 3]; int localCount = 3;
            local[0] = new CagePoint(0, 0, 5); local[1] = new CagePoint(1, 0, 3); local[2] = new CagePoint(0, 1, 6);
            var inner = new int[t.Polygon.Length];
            for (int i = 0; i < t.Polygon.Length; i++)
            {
                CagePoint q = t.Polygon[i];
                int n = q.U == 0d && q.V == 0d ? 0 : q.U == 1d && q.V == 0d ? 1 : q.U == 0d && q.V == 1d ? 2 : -1;
                if (n < 0) n = localCount++;
                local[n] = q;
                inner[i] = n;
            }
            var patch = new CagePatch { Points = local, InnerOrder = inner, Recipes = new int[localCount] };
            for (int i = 0; i < localCount; i++) patch.Recipes[i] = Recipe(ti, local[i]);
            if (!supported) return false;
            patches[ti] = patch;
            patchCount++;
            for (int i = 0; i < inner.Length; i++)
            {
                int j = (i + 1) % inner.Length;
                CagePoint a = local[inner[i]], b = local[inner[j]];
                int common = a.Planes & b.Planes;
                int ea = VertexEvent(patch.Recipes[inner[i]]), eb = VertexEvent(patch.Recipes[inner[j]]);
                for (int p = 0; p < CageFaces; p++)
                    if ((common & (1 << p)) != 0) Segment(p, eb, ea, t.SubMesh, t.Origin); // reverse source rim.
                int corner = cage.Corner(a.Planes);
                if (corner >= 0)
                {
                    CageEvent contact = events[ea]; contact.CornerAngles ??= new double[3];
                    int side = corner % CageSides, offset = corner < CageSides ? 0 : CageSides;
                    for (int k = 0; k < 3; k++)
                    {
                        int edge = k == 0 ? offset + side : k == 1 ? offset + (side + CageSides - 1) % CageSides : 2 * CageSides + side;
                        int other = cage.EdgeCorners[edge, 0] == corner ? cage.EdgeCorners[edge, 1] : cage.EdgeCorners[edge, 0];
                        if (!CageLocalAngles(input, t, a, cage.Corners[other] - cage.Corners[corner],
                            out double angle, out _, needBackward: false))
                        { supported = false; break; }
                        contact.CornerAngles[k] += angle / (4d * Math.PI);
                    }
                    if (!supported) break;
                    continue;
                }
                int e = cage.Edge(a.Planes);
                if (e < 0) continue;
                Vector3 x = cage.Corners[cage.EdgeCorners[e, 0]], y = cage.Corners[cage.EdgeCorners[e, 1]];
                if (!CageLocalAngles(input, t, a, y - x, out double forward, out double backward))
                { supported = false; break; }
                crossings[e].Add(new CageCrossing(0d, ea, (forward - backward) / (4d * Math.PI)));
            }
            if (!supported) return false;
            // Recipes now own the interpolation history; the clipped polygon
            // and distance coefficients must not outlive their sole consumer.
            t.Polygon = null; t.Distances = null; work[ti] = t;
        }
        var recipeVertices = new MeshVertex[sourceCount + recipes.Count];
        for (int i = 0; i < sourceCount; i++)
        {
            MeshVertex vertex = input.Vertex(i);
            vertex.boundaryPoint = sourceRoots[input.Weld[i]] ??= new CutBoundaryPoint();
            vertex.boundarySource = CutVertexSource.FromVertex(vertex); recipeVertices[i] = vertex;
        }
        CageWork(recipes.Count, 256, (i, scratch) =>
        {
            CageRecipe r = recipes[i];
            CageTriangle t = work[r.Triangle];
            MeshVertex v = InterpolateCageVertex(input, t, r.Point, events[r.Event], scratch.Influences);
            v.boundaryPoint = events[r.Event].Vertex.boundaryPoint;
            recipeVertices[sourceCount + i] = v;
        });
        // Only actual shared boundary events need skinning compatibility. UV/normals stay per recipe.
        foreach (CageEvent e in events)
        {
            if (e.AnchorRecipe < 0) continue;
            MeshVertex canonical = recipeVertices[e.AnchorRecipe];
            e.Vertex = canonical;
        }
        for (int i = 0; i < recipeVertices.Length; i++)
        {
            int pointId = VertexEvent(i);
            if (pointId < 0) continue;
            CageEvent e = events[pointId];
            MeshVertex v = recipeVertices[i];
            if (!v.boneWeight.Equals(e.Vertex.boneWeight) ||
                (v.slicePosition - e.Vertex.slicePosition).sqrMagnitude > PlaneDistanceEpsilon * PlaneDistanceEpsilon) return false;
            v.position = e.Vertex.position; v.slicePosition = e.Vertex.slicePosition;
            recipeVertices[i] = v;
        }
        int[] corners = new int[cage.Corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            corners[i] = Event((3, i, 0, 0));
            CageEvent e = events[corners[i]];
            if (e.AnchorRecipe < 0)
            { MeshVertex v = e.Vertex; v.slicePosition = cage.Corners[i]; e.Vertex = v; }
        }
        int seedCorner = Array.FindIndex(corners, id => events[id].AnchorRecipe < 0);
        if (seedCorner < 0 || !CageWinding(input, work, cage.Corners[seedCorner], out int winding)) return false;
        // At a contact vertex store the regular (non-incident) solid-angle part.
        // The incident star contributes a different exact one-sided limit on each edge.
        var cornerWinding = new double[corners.Length]; Array.Fill(cornerWinding, double.NaN);
        cornerWinding[seedCorner] = winding;
        double angularError = (count + 1d) * 128d * 2.2204460492503131e-16d;
        double CornerAngle(int corner, int edge)
        {
            var angles = events[corners[corner]].CornerAngles; if (angles == null) return 0d;
            int side = corner % CageSides, offset = corner < CageSides ? 0 : CageSides;
            return angles[edge == offset + side ? 0 : edge == offset + (side + CageSides - 1) % CageSides ? 1 : 2];
        }
        var intervals = new List<(int a, int b)>[crossings.Length];
        var edgeDelta = new int[crossings.Length];
        for (int e = 0; e < crossings.Length; e++)
        {
            Vector3 edgeA = cage.Corners[cage.EdgeCorners[e, 0]], edgeB = cage.Corners[cage.EdgeCorners[e, 1]];
            for (int k = 0; k < crossings[e].Count; k++)
            {
                var hit = crossings[e][k];
                crossings[e][k] = new CageCrossing(EdgeParameter(events[hit.Event].Vertex.slicePosition,
                    edgeA, edgeB), hit.Event, hit.Jump);
            }
            crossings[e].Sort((a, b) => { int c = a.T.CompareTo(b.T); return c != 0 ? c : a.Event.CompareTo(b.Event); });
            // Reduce the incident oriented star to one integer winding change.
            // A valid tangent has zero change; opposing normals alone do not decide it.
            int write = 0;
            for (int i = 0; i < crossings[e].Count;)
            {
                CageCrossing first = crossings[e][i]; int j = i + 1; double jump = first.Jump;
                while (j < crossings[e].Count && crossings[e][j].Event == first.Event)
                { jump += crossings[e][j].Jump; j++; }
                if (first.T <= 0d || first.T >= 1d) return false;
                int change = (int)Math.Round(jump);
                if (Math.Abs(jump - change) > angularError) return false;
                crossings[e][write++] = new CageCrossing(first.T, first.Event, change); edgeDelta[e] += change; i = j;
            }
            crossings[e].RemoveRange(write, crossings[e].Count - write); intervals[e] = new List<(int, int)>();
        }
        bool advanced = true;
        while (advanced)
        {
            advanced = false;
            for (int e = 0; e < crossings.Length; e++)
            {
                int a = cage.EdgeCorners[e, 0], b = cage.EdgeCorners[e, 1];
                double delta = CornerAngle(a, e) + edgeDelta[e] - CornerAngle(b, e);
                if (!double.IsNaN(cornerWinding[a]) && double.IsNaN(cornerWinding[b]))
                { cornerWinding[b] = cornerWinding[a] + delta; advanced = true; }
                else if (!double.IsNaN(cornerWinding[b]) && double.IsNaN(cornerWinding[a]))
                { cornerWinding[a] = cornerWinding[b] - delta; advanced = true; }
                else if (!double.IsNaN(cornerWinding[a]) && Math.Abs(cornerWinding[b] - cornerWinding[a] - delta) > angularError) return false;
            }
        }
        for (int e = 0; e < crossings.Length; e++)
        {
            int a = cage.EdgeCorners[e, 0], b = cage.EdgeCorners[e, 1];
            double oneSided = cornerWinding[a] + CornerAngle(a, e);
            int state = (int)Math.Round(oneSided), previous = corners[a];
            if (double.IsNaN(oneSided) || Math.Abs(oneSided - state) > angularError) return false;
            foreach (var hit in crossings[e])
            {
                if (state != 0) intervals[e].Add((previous, hit.Event));
                state += hit.Sign; previous = hit.Event;
            }
            if (state != 0) intervals[e].Add((previous, corners[b]));
            for (int f = 0; f < 2; f++)
            {
                int p = cage.EdgeFaces[e, f]; int[] ring = cage.Rings[p];
                bool forward = false;
                for (int i = 0; i < ring.Length; i++)
                    forward |= ring[i] == a && ring[(i + 1) % ring.Length] == b;
                foreach (var segment in intervals[e])
                    Segment(p, forward ? segment.a : segment.b, forward ? segment.b : segment.a,
                        originalMaterials, -1);
            }
        }
        foreach (var pair in faceSegments)
        {
            if (pair.Value.count == 0) continue;
            if (Math.Abs(pair.Value.count) != 1) return false; // overlapping/nonmanifold constraints.
            int a = pair.Value.count > 0 ? pair.Key.a : pair.Key.b, b = pair.Value.count > 0 ? pair.Key.b : pair.Key.a;
            CageFace face = faces[pair.Key.face];
            var constraint = EdgeConstraint.FromSource(face.Add(a), face.Add(b),
                pair.Value.subMesh, pair.Value.triangle, pair.Key.face);
            constraint.TouchesCutFace = pair.Value.cut;
            face.Constraints.Add(constraint);
        }
        if (input.BlendShapes || input.Skin == null)
            for (int i = 0; i < corners.Length; i++)
                if (events[corners[i]].AnchorRecipe < 0 && Math.Round(cornerWinding[i]) != 0d) return false;
        // Real face geometry, including holes, is independent after the edge intervals are committed.
        CageWork(CageFaces, 2, (p, scratch) =>
        {
            CageFace face = faces[p];
            foreach (int id in face.Events) face.Vertices.Add(new MeshVertex(events[id].Vertex.slicePosition));
            face.Counts = new CutBoundaryDiagnostics(summary?.CaptureDetails == true);
            face.Triangles = TriangulateCageRegion(face.Vertices, face.Constraints, cage.Planes[p].Normal, face.Counts);
            face.Valid = face.Constraints.Count == 0 || face.Triangles.Length >= 3;
            if (!face.Valid)
            {
                // Exact point/line contact has no cap area. Never use a signed
                // area sum here: distinct nonempty regions could cancel it.
                Vector3 origin = face.Vertices[0].slicePosition; int second = 1;
                while (second < face.Vertices.Count && origin.Equals(face.Vertices[second].slicePosition)) second++;
                face.Valid = true;
                for (int i = second + 1; face.Valid && i < face.Vertices.Count; i++)
                    face.Valid = MathUtils.TriangleNormal(origin, face.Vertices[second].slicePosition,
                        face.Vertices[i].slicePosition).Equals(Vector3.zero);
            }
        }, needsScratch: false);
        foreach (var face in faces) if (!face.Valid) return false;
        if (!SkinCageCorners(input, faces, events)) return false;
        // Surface triangulation consumes only final rims. No extension of a clipping
        // line adds a split to an unrelated original edge.
        CageWork(count, patchCount >= 256 ? 256 : count + 1, (i, scratch) =>
        {
            CagePatch patch = patches[i];
            if (patch == null) return;
            var vertices = scratch.SurfaceVertices ??= new List<MeshVertex>(CageFaces + 6); vertices.Clear();
            foreach (int r in patch.Recipes) vertices.Add(new MeshVertex(recipeVertices[r].slicePosition));
            Vector3 normal = MathUtils.TriangleNormal(vertices[0].position, vertices[1].position, vertices[2].position);
            var identity = scratch.SurfaceIdentity ??= new List<int>(CageFaces + 6); identity.Clear();
            for (int k = 0; k < vertices.Count; k++) identity.Add(k);
            var loop = new CutBoundaryLoop(identity, vertices, null, false, null, true);
            var triangles = scratch.SurfaceTriangles ??= new List<int>(); triangles.Clear();
            patch.Valid = patch.InnerOrder.Length < 3 ||
                TriangulateOrderedBoundary(patch.InnerOrder, loop, vertices, normal, triangles, true);
            patch.Inner = triangles.ToArray();
            if (!patch.Valid)
            {
                var rim = scratch.SurfaceConstraints ??= new List<EdgeConstraint>(); rim.Clear();
                for (int k = 0; k < patch.InnerOrder.Length; k++)
                    rim.Add(new EdgeConstraint(patch.InnerOrder[k], patch.InnerOrder[(k + 1) % patch.InnerOrder.Length]));
                patch.Inner = TriangulateCageRegion(vertices, rim, normal, new CutBoundaryDiagnostics(), tryEar: false);
                patch.Valid = patch.Inner.Length >= 3;
            }
            var boundary = scratch.SurfaceBoundary ??= new Dictionary<(int, int), EdgeConstraint>(); boundary.Clear();
            var order = scratch.SurfaceOrder ??= new List<(double, int)>();
            void Toggle(int a, int b)
            {
                if (a == b) return;
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (!boundary.Remove(key)) boundary.Add(key, new EdgeConstraint(a, b));
            }
            for (int e = 0; e < 3; e++)
            {
                order.Clear();
                for (int k = 0; k < patch.Recipes.Length; k++)
                    if ((patch.Points[k].SourceEdges & (1 << e)) != 0)
                        order.Add((patch.Points[k].Parameter(e), k));
                order.Sort((a, b) => a.t.CompareTo(b.t));
                for (int k = 1; k < order.Count; k++) Toggle(order[k - 1].index, order[k].index);
            }
            for (int k = 0; k < patch.InnerOrder.Length; k++)
                Toggle(patch.InnerOrder[(k + 1) % patch.InnerOrder.Length], patch.InnerOrder[k]);
            var outerConstraints = scratch.SurfaceConstraints ??= new List<EdgeConstraint>(); outerConstraints.Clear();
            outerConstraints.AddRange(boundary.Values);
            patch.Outer = TriangulateCageRegion(vertices, outerConstraints, normal, new CutBoundaryDiagnostics());
            double area = 0d;
            void Area(int[] indices)
            {
                for (int k = 0; k < indices.Length; k += 3)
                {
                    CagePoint a = patch.Points[indices[k]], b = patch.Points[indices[k + 1]], c = patch.Points[indices[k + 2]];
                    area += Math.Abs((b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U));
                }
            }
            Area(patch.Inner); Area(patch.Outer);
            patch.Valid &= Math.Abs(area - 1d) <=
                (patch.Inner.Length + patch.Outer.Length + 3) * 64d * 2.2204460492503131e-16d;
            patch.Points = null; patch.InnerOrder = null;
        });
        foreach (var patch in patches) if (patch != null && !patch.Valid) return false;
        // Deterministic ID allocation precedes parallel, disjoint array writes.
        var inside = new FragmentData(0, 0, input.BindPoses, input.Tangents.Length == input.Positions.Length, originalMaterials);
        var outside = new FragmentData(0, 0, input.BindPoses, inside.HasTangents, originalMaterials);
        inside.BoundaryFeatures = outside.BoundaryFeatures = options.ResolvedCutBoundaryFeatures;
        inside.CutRegionCommit = outside.CutRegionCommit = new CutRegionCommit();
        var innerMap = new int[recipeVertices.Length]; var outerMap = new int[recipeVertices.Length];
        Array.Fill(innerMap, -1); Array.Fill(outerMap, -1);
        var innerCounts = new int[inside.Triangles.Length]; var outerCounts = new int[innerCounts.Length];
        var innerOffset = new int[count]; var outerOffset = new int[count];
        int nvIn = 0, nvOut = 0;
        for (int i = 0; i < count; i++)
        {
            var t = work[i]; var patch = patches[i]; int sm = Math.Min(t.SubMesh, originalMaterials);
            innerOffset[i] = innerCounts[sm]; outerOffset[i] = outerCounts[sm];
            if (patch == null)
            {
                bool inner = t.Polygon != null;
                int[] map = inner ? innerMap : outerMap;
                for (int k = 0; k < 3; k++)
                {
                    int r = t.Index(k);
                    if (map[r] < 0) map[r] = inner ? nvIn++ : nvOut++;
                }
                if (inner) innerCounts[sm] += 3; else outerCounts[sm] += 3;
            }
            else
            {
                foreach (int k in patch.Inner) if (innerMap[patch.Recipes[k]] < 0) innerMap[patch.Recipes[k]] = nvIn++;
                foreach (int k in patch.Outer) if (outerMap[patch.Recipes[k]] < 0) outerMap[patch.Recipes[k]] = nvOut++;
                innerCounts[sm] += patch.Inner.Length; outerCounts[sm] += patch.Outer.Length;
            }
        }
        if (nvIn == 0 || nvOut == 0) return false;
        var iv = new MeshVertex[nvIn]; var ov = new MeshVertex[nvOut];
        int capVertexCount = 0, capIndexCount = 0;
        foreach (var face in faces) { capVertexCount += face.Events.Count; capIndexCount += face.Triangles.Length; }
        inside.Vertices.Capacity = nvIn + capVertexCount; outside.Vertices.Capacity = nvOut;
        for (int sm = 0; sm < innerCounts.Length; sm++)
        {
            inside.ReserveTriangleIndices(sm, innerCounts[sm] + (sm == inside.CutFaceSubMeshIndex ? capIndexCount : 0));
            outside.ReserveTriangleIndices(sm, outerCounts[sm]);
        }
        var itri = new int[innerCounts.Length][]; var otri = new int[innerCounts.Length][];
        var ip = new TriangleProvenance[innerCounts.Length][]; var op = new TriangleProvenance[innerCounts.Length][];
        for (int sm = 0; sm < innerCounts.Length; sm++)
        { itri[sm] = new int[innerCounts[sm]]; otri[sm] = new int[outerCounts[sm]];
          ip[sm] = new TriangleProvenance[innerCounts[sm] / 3]; op[sm] = new TriangleProvenance[outerCounts[sm] / 3]; }
        CageWork(Math.Max(count, recipeVertices.Length), 512, (i, scratch) =>
        {
            if (i < recipeVertices.Length)
            {
                if (innerMap[i] >= 0) iv[innerMap[i]] = recipeVertices[i];
                if (outerMap[i] >= 0) ov[outerMap[i]] = recipeVertices[i];
            }
            if (i >= count) return;
            var t = work[i]; var patch = patches[i]; int sm = Math.Min(t.SubMesh, originalMaterials);
            var provenance = TriangleProvenance.Original(t.Origin);
            if (sm == originalMaterials) provenance.surfaceType = FragmentSurfaceType.CutSurface;
            if (patch == null)
            {
                bool inner = t.Polygon != null; int offset = inner ? innerOffset[i] : outerOffset[i];
                var dst = inner ? itri[sm] : otri[sm]; var map = inner ? innerMap : outerMap;
                for (int k = 0; k < 3; k++) dst[offset + k] = map[t.Index(k)];
                (inner ? ip[sm] : op[sm])[offset / 3] = provenance;
            }
            else
            {
                Emit(patch.Inner, itri[sm], ip[sm], innerMap, innerOffset[i]);
                Emit(patch.Outer, otri[sm], op[sm], outerMap, outerOffset[i]);
            }
            void Emit(int[] indices, int[] dst, TriangleProvenance[] ps, int[] map, int offset)
            {
                for (int k = 0; k < indices.Length; k += 3)
                {
                    for (int j = 0; j < 3; j++) dst[offset + k + j] = map[patch.Recipes[indices[k + j]]];
                    ps[(offset + k) / 3] = provenance.SubdivideCutRegion(default, default, default, inside.CutRegionCommit);
                }
            }
        }, needsScratch: false);
        inside.Vertices.AddRange(iv); outside.Vertices.AddRange(ov);
        for (int sm = 0; sm < innerCounts.Length; sm++)
        { inside.Triangles[sm].AddRange(itri[sm]); outside.Triangles[sm].AddRange(otri[sm]);
          inside.TriangleProvenances[sm].AddRange(ip[sm]); outside.TriangleProvenances[sm].AddRange(op[sm]); }
        var capVertices = new MeshVertex[CageFaces][];
        var capIndices = new int[CageFaces][];
        var capProvenances = new TriangleProvenance[CageFaces][];
        var capStarts = new int[CageFaces]; var capFaceStarts = new int[CageFaces];
        int vertexStart = inside.Vertices.Count, faceStart = 0;
        for (int p = 0; p < CageFaces; p++)
        {
            capStarts[p] = vertexStart; capFaceStarts[p] = faceStart;
            vertexStart += faces[p].Events.Count; faceStart += faces[p].Triangles.Length / 3;
        }
        CageWork(CageFaces, capVertexCount >= 256 ? 2 : CageFaces + 1, (p, scratch) =>
        {
            var face = faces[p]; capVertices[p] = new MeshVertex[face.Events.Count];
            GetCapBasis(cage.Planes[p].Normal, out Vector3 u, out Vector3 v);
            for (int k = 0; k < face.Events.Count; k++)
                capVertices[p][k] = PrepareCapVertex(events[face.Events[k]].Vertex, cage.Corners[cage.Rings[p][0]],
                    cage.Planes[p].Normal, u, v, options.textureScale, options.textureOffset, inside.HasTangents, 1f);
            capIndices[p] = new int[face.Triangles.Length];
            capProvenances[p] = new TriangleProvenance[face.Triangles.Length / 3];
            for (int i = 0; i < face.Triangles.Length; i += 3)
            {
                int a = face.Triangles[i], b = face.Triangles[i + 1], c = face.Triangles[i + 2];
                if (Vector3.Dot(MathUtils.TriangleNormal(capVertices[p][a].slicePosition,
                    capVertices[p][b].slicePosition, capVertices[p][c].slicePosition), cage.Planes[p].Normal) < 0f) (b, c) = (c, b);
                var provenance = TriangleProvenance.Cut(operation, p, p, 0, capFaceStarts[p] + i / 3, FragmentSliceSide.Bottom)
                    .BeginCutRegion(inside.CutRegionCommit);
                capIndices[p][i] = capStarts[p] + a; capIndices[p][i + 1] = capStarts[p] + b;
                capIndices[p][i + 2] = capStarts[p] + c; capProvenances[p][i / 3] = provenance;
            }
        }, needsScratch: false);
        for (int p = 0; p < CageFaces; p++)
        {
            inside.Vertices.AddRange(capVertices[p]);
            inside.Triangles[inside.CutFaceSubMeshIndex].AddRange(capIndices[p]);
            inside.TriangleProvenances[inside.CutFaceSubMeshIndex].AddRange(capProvenances[p]);
        }
        // Existing geometric cleanup is retained on the final pair, after all
        // incident faces exist (so multi-plane and inherited caps protect moves).
        var savedEdges = new List<(MeshVertex a, MeshVertex b, int plane)>();
        var finalBoundary = new Dictionary<CutBoundaryPoint, MeshVertex>();
        var boundaryRoots = new HashSet<CutBoundaryPoint>();
        foreach (CageEvent point in events) boundaryRoots.Add(point.Vertex.boundaryPoint.Root);
        inside.BeginLocalBoundaryEdits(boundaryRoots); outside.BeginLocalBoundaryEdits(boundaryRoots);
        MeshVertex CurrentBoundary(MeshVertex vertex)
        {
            if (vertex.boundaryPoint != null && finalBoundary.TryGetValue(vertex.boundaryPoint.Root, out var value))
            {
                // The geometric representative is shared; render attributes are not.
                bool moved = !vertex.position.Equals(value.position) || !vertex.slicePosition.Equals(value.slicePosition);
                if (moved) vertex.boneWeight = value.boneWeight;
                vertex.position = value.position; vertex.slicePosition = value.slicePosition;
                vertex.boundaryPoint = value.boundaryPoint;
            }
            return vertex;
        }
        for (int p = 0; p < CageFaces; p++)
        {
            CageFace face = faces[p]; if (face.Constraints.Count == 0) continue;
            outside.CutVertices.Clear(); outside.CutVertexSources.Clear(); outside.Constraints.Clear();
            foreach (int e in face.Events)
            {
                MeshVertex vertex = CurrentBoundary(events[e].Vertex);
                outside.CutVertices.Add(vertex); outside.CutVertexSources.Add(vertex.boundarySource);
            }
            outside.Constraints.AddRange(face.Constraints);
            var counts = face.Counts;
            CutBoundaryFeatures features = outside.BoundaryFeatures;
            var welded = outside.WeldCutFaceVertices(inside,
                (features & CutBoundaryFeatures.AdditionalWelding) != 0,
                (features & CutBoundaryFeatures.ShortEdgeMerging) != 0, true);
            var simplified = (features & CutBoundaryFeatures.BoundarySimplification) != 0 ?
                outside.SimplifyConnectedCutBoundary(inside, options.ResolvedCutBoundarySimplificationRatio, true) : default;
            counts.InputSegmentCount = face.Constraints.Count; counts.InputCutVertexCount = face.Events.Count;
            counts.WeldedCutVertexCount = outside.CutVertices.Count;
            counts.WeldedSegmentCount = outside.Constraints.Count;
            counts.RemovedDegenerateEdgeCount += welded.RemovedDegenerateEdges + simplified.RemovedDegenerateEdges;
            counts.RemovedDuplicateEdgeCount += welded.RemovedDuplicateEdges + simplified.RemovedDuplicateEdges;
            counts.InvalidIndexCount += welded.InvalidIndices + simplified.InvalidIndices;
            counts.GeneratedCapTriangleCount += face.Triangles.Length / 3;
            foreach (MeshVertex vertex in outside.CutVertices)
                finalBoundary[vertex.boundaryPoint.Root] = vertex;
            foreach (EdgeConstraint edge in outside.Constraints)
                savedEdges.Add((outside.CutVertices[edge.v1], outside.CutVertices[edge.v2], p));
            summary?.Record(new MeshSliceResult { TopSlice = outside, BottomSlice = inside, Diagnostics = counts,
                CutOperationId = operation, CagePlaneId = p }, $"{stage}, cage plane {p}");
        }
        inside.FinishLocalBoundaryEdits(); outside.FinishLocalBoundaryEdits();
        outside.CutVertices.Clear(); outside.CutVertexSources.Clear(); outside.Constraints.Clear();
        foreach (var edge in savedEdges)
        {
            MeshVertex a = CurrentBoundary(edge.a), b = CurrentBoundary(edge.b);
            int first = outside.GetOrAddCutBoundaryVertex(a, a.boundarySource);
            int second = outside.GetOrAddCutBoundaryVertex(b, b.boundarySource);
            if (first != second) outside.Constraints.Add(EdgeConstraint.FromSource(first, second,
                outside.CutFaceSubMeshIndex, -1, edge.plane));
        }
        var context = new CageBoundaryContext(); inside.CageBoundary = outside.CageBoundary = context;
        context.PreserveOutside(outside); // One outside surface/reference scan, not one per face.
        outside.CutVertices.Clear(); outside.CutVertexSources.Clear(); outside.Constraints.Clear();
        var finalCounts = new CutBoundaryDiagnostics(summary?.CaptureDetails == true) { ProcessedTriangleCount = count };
        foreach (var patch in patches) if (patch != null) finalCounts.IntersectedTriangleCount++;
        summary?.Record(new MeshSliceResult { TopSlice = inside, Diagnostics = finalCounts,
            CutOperationId = operation, CagePlaneId = -1 }, $"{stage}, final cage caps");
        inside.CommitCutRegions(); inside.CalculateBounds(); outside.CalculateBounds();
        // ReconcileBody reads current-impact source triangles, attributes and identities.
        // Construct this once after success; do not rebuild the source edge graph.
        var original = new FragmentData(0, 0, input.BindPoses, inside.HasTangents, originalMaterials);
        original.Vertices.Capacity = input.Positions.Length;
        var originalCounts = new int[original.Triangles.Length];
        for (int sm = 0; sm < input.Indices.Length; sm++)
            originalCounts[Math.Min(sm, originalMaterials)] += input.Indices[sm].Length;
        for (int sm = 0; sm < originalCounts.Length; sm++) original.ReserveTriangleIndices(sm, originalCounts[sm]);
        original.Vertices.AddRange(new ArraySegment<MeshVertex>(recipeVertices, 0, sourceCount));
        foreach (var triangle in work)
        {
            int sm = Math.Min(triangle.SubMesh, originalMaterials);
            var provenance = TriangleProvenance.Original(triangle.Origin);
            if (sm == originalMaterials) provenance.surfaceType = FragmentSurfaceType.CutSurface;
            original.AddTriangle(triangle.A, triangle.B, triangle.C, sm, provenance);
        }
        geometry.OriginalSource = original;
        geometry.InteriorCandidate = inside; geometry.AddPreservedBodyPart(outside);
        return true;
    }

    private static double Dot(Vector3 a, Vector3 b) => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;
    private static double EdgeParameter(Vector3 p, Vector3 a, Vector3 b)
    { Vector3 d = b - a; return Dot(p - a, d) / Dot(d, d); }

    private static MeshVertex InterpolateCageVertex(CageInput input, CageTriangle triangle, CagePoint q,
        CageEvent cut, List<BoneInfluence> influences)
    {
        if (cut.EdgeBlend != null)
        {
            int edge = (q.SourceEdges & 1) != 0 ? 0 : (q.SourceEdges & 2) != 0 ? 1 : 2;
            int ia = triangle.Index(edge), ib = triangle.Index((edge + 1) % 3);
            if (input.Weld[ia] != cut.EdgeBlend.FirstWeld) (ia, ib) = (ib, ia);
            MeshVertex originalA = input.Vertex(ia), originalB = input.Vertex(ib), first = originalA, second = originalB;
            foreach (var step in cut.EdgeBlend.Steps)
            {
                float f = step.fraction;
                var value = new MeshVertex(default, default,
                    (first.normal + f * (second.normal - first.normal)).normalized, default,
                    InterpolateTangent(first.tangent, second.tangent, f),
                    InterpolateBoneWeight(first.boneWeight, second.boneWeight, f, influences));
                if (step.enter) first = value; else second = value;
            }
            double t = cut.Parameter;
            bool enter = Math.Abs(t - cut.EdgeBlend.Enter) <= Math.Abs(t - cut.EdgeBlend.Exit);
            MeshVertex edgeResult = enter ? first : second;
            edgeResult.position = MathUtils.InterpolatePoint(originalA.position, originalB.position, t);
            edgeResult.slicePosition = MathUtils.InterpolatePoint(originalA.slicePosition, originalB.slicePosition, t);
            edgeResult.uv = originalA.uv + (float)t * (originalB.uv - originalA.uv);
            edgeResult.boundarySource = CutVertexSource.FromEdge(originalA, originalB);
            return edgeResult;
        }
        MeshVertex a = input.Vertex(triangle.A), b = input.Vertex(triangle.B), c = input.Vertex(triangle.C);
        float u = (float)q.U, v = (float)q.V, w = 1f - u - v;
        influences.Clear();
        AddBoneWeight(influences, a.boneWeight, w); AddBoneWeight(influences, b.boneWeight, u);
        AddBoneWeight(influences, c.boneWeight, v); influences.Sort(CompareBoneInfluences);
        BoneWeight weight = default; float total = 0;
        for (int i = 0; i < Math.Min(4, influences.Count); i++) total += influences[i].Weight;
        if (total > Mathf.Epsilon)
            for (int i = 0; i < Math.Min(4, influences.Count); i++)
                SetBoneInfluence(ref weight, i, influences[i].BoneIndex, influences[i].Weight / total);
        Vector3 normal = (a.normal * w + b.normal * u + c.normal * v).normalized;
        Vector3 tangent = (new Vector3(a.tangent.x, a.tangent.y, a.tangent.z) * w +
            new Vector3(b.tangent.x, b.tangent.y, b.tangent.z) * u + new Vector3(c.tangent.x, c.tangent.y, c.tangent.z) * v).normalized;
        var result = new MeshVertex(a.position * w + b.position * u + c.position * v,
            a.slicePosition * w + b.slicePosition * u + c.slicePosition * v, normal,
            a.uv * w + b.uv * u + c.uv * v, new Vector4(tangent.x, tangent.y, tangent.z,
                a.tangent.w * w + b.tangent.w * u + c.tangent.w * v < 0 ? -1 : 1), weight);
        if (q.SourceEdges != 0)
        {
            int e = (q.SourceEdges & 1) != 0 ? 0 : (q.SourceEdges & 2) != 0 ? 1 : 2;
            MeshVertex first = input.Vertex(triangle.Index(e)), second = input.Vertex(triangle.Index((e + 1) % 3));
            result.boundarySource = CutVertexSource.FromEdge(first, second);
        }
        return result;
    }

    // One-sided solid-angle limits of the incident source triangle. Summing the
    // actual oriented star distinguishes a crossing from a tangent, even when
    // neighboring normals have opposite signs. No epsilon displacement is used.
    private static bool CageLocalAngles(CageInput input, CageTriangle triangle, CagePoint point,
        Vector3 direction, out double forward, out double backward, bool needBackward = true)
    {
        Vector3 a = input.Posed[triangle.A], b = input.Posed[triangle.B], c = input.Posed[triangle.C];
        forward = backward = 0d;
        if (point.SourceEdges == 0)
        {
            double facing = Dot(MathUtils.TriangleNormal(a, b, c), direction);
            if (facing == 0d) return false; // a finite coplanar interval needs ownership, not a crossing guess.
            forward = facing > 0 ? -2d * Math.PI : 2d * Math.PI; backward = -forward; return true;
        }
        double length = Math.Sqrt(Dot(direction, direction));
        if (!(length > 0d)) return false;
        double dx = direction.x / length, dy = direction.y / length, dz = direction.z / length;
        double px = a.x + point.U * ((double)b.x - a.x) + point.V * ((double)c.x - a.x),
            py = a.y + point.U * ((double)b.y - a.y) + point.V * ((double)c.y - a.y),
            pz = a.z + point.U * ((double)b.z - a.z) + point.V * ((double)c.z - a.z);
        int vertex = point.SourceEdges == 5 ? 0 : point.SourceEdges == 3 ? 1 : point.SourceEdges == 6 ? 2 : -1;
        if (vertex >= 0) { Vector3 source = input.Posed[triangle.Index(vertex)]; px = source.x; py = source.y; pz = source.z; }
        double front = 0d, back = 0d;
        bool Wedge(int first, int second)
        {
            Vector3 u = input.Posed[triangle.Index(first)], v = input.Posed[triangle.Index(second)];
            double ux = u.x - px, uy = u.y - py, uz = u.z - pz, vx = v.x - px, vy = v.y - py, vz = v.z - pz;
            double ul = Math.Sqrt(ux * ux + uy * uy + uz * uz), vl = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (!(ul > 0d && vl > 0d)) return false;
            ux /= ul; uy /= ul; uz /= ul; vx /= vl; vy /= vl; vz /= vl;
            double t0 = dx * (uy * vz - uz * vy), t1 = dy * (uz * vx - ux * vz), t2 = dz * (ux * vy - uy * vx);
            double determinant = t0 + t1 + t2, dot = 1d + ux * vx + uy * vy + uz * vz;
            double projection = dx * (ux + vx) + dy * (uy + vy) + dz * (uz + vz);
            double error = (Math.Abs(t0) + Math.Abs(t1) + Math.Abs(t2) + 1d) * 64d * 2.2204460492503131e-16d;
            if (Math.Abs(determinant) <= error)
            {
                if (dot - projection <= error || (needBackward && dot + projection <= error)) return false;
                return true;
            }
            front += 2d * Math.Atan2(-determinant, dot - projection);
            if (needBackward) back += 2d * Math.Atan2(determinant, dot + projection);
            return true;
        }
        bool valid;
        if (vertex >= 0) valid = Wedge((vertex + 1) % 3, (vertex + 2) % 3);
        else
        {
            int edge = (point.SourceEdges & 1) != 0 ? 0 : (point.SourceEdges & 2) != 0 ? 1 : 2;
            valid = Wedge((edge + 1) % 3, (edge + 2) % 3) && Wedge((edge + 2) % 3, edge);
        }
        forward = front; backward = back; return valid;
    }

    private static bool CageWinding(CageInput input, CageTriangle[] triangles, Vector3 query, out int winding)
    {
        double sum = 0d, correction = 0d;
        foreach (var t in triangles)
        {
                Vector3 a = input.Posed[t.A], b = input.Posed[t.B], c = input.Posed[t.C];
                double ax = (double)a.x - query.x, ay = (double)a.y - query.y, az = (double)a.z - query.z,
                    bx = (double)b.x - query.x, by = (double)b.y - query.y, bz = (double)b.z - query.z,
                    cx = (double)c.x - query.x, cy = (double)c.y - query.y, cz = (double)c.z - query.z;
                double la = Math.Sqrt(ax * ax + ay * ay + az * az), lb = Math.Sqrt(bx * bx + by * by + bz * bz),
                    lc = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                if (!(la > 0d && lb > 0d && lc > 0d)) { winding = 0; return false; }
                double numerator = ax * (by * cz - bz * cy) + ay * (bz * cx - bx * cz) + az * (bx * cy - by * cx);
                double denominator = la * lb * lc + (ax * bx + ay * by + az * bz) * lc +
                    (bx * cx + by * cy + bz * cz) * la + (cx * ax + cy * ay + cz * az) * lb;
                if (numerator == 0d && denominator <= 0d) { winding = 0; return false; }
                double value = 2d * Math.Atan2(numerator, denominator) - correction, next = sum + value;
                correction = (next - sum) - value; sum = next;
        }
        winding = (int)Math.Round(sum / (4d * Math.PI));
        return Math.Abs(sum - winding * (4d * Math.PI)) <= triangles.Length * 128d * 2.2204460492503131e-16d;
    }

    private static int[] TriangulateCageRegion(List<MeshVertex> vertices, List<EdgeConstraint> constraints,
        Vector3 normal, CutBoundaryDiagnostics counts, bool tryEar = true)
    {
        if (constraints.Count == 0) return Array.Empty<int>();
        if (constraints.Count == 3)
        {
            int a = constraints[0].v1, b = constraints[0].v2, c = -1;
            foreach (var edge in constraints) if (edge.v1 == b) c = edge.v2;
            bool closed = false;
            foreach (var edge in constraints) closed |= edge.v1 == c && edge.v2 == a;
            if (closed && a != b && b != c && c != a && a >= 0 && b >= 0 && c >= 0 &&
                a < vertices.Count && b < vertices.Count && c < vertices.Count)
            {
                Vector3 direction = MathUtils.TriangleNormal(vertices[a].slicePosition,
                    vertices[b].slicePosition, vertices[c].slicePosition);
                if (!direction.Equals(Vector3.zero))
                {
                    if (Vector3.Dot(direction, normal) < 0f) (b, c) = (c, b);
                    counts.ValidLoopCount++; counts.ConnectedComponentCount++; counts.DegreeTwoComponentCount++;
                    counts.DegreeTwoVertexCount += 3; counts.TriangulationInputLoopCount++;
                    counts.TriangulationInputVertexCount += 3; counts.EarClippingSuccessCount++;
                    return new[] { a, b, c };
                }
            }
        }
        GetCapBasis(normal, out Vector3 axisU, out Vector3 axisV);
        var projected = new (double x, double y)[vertices.Count];
        Vector3 origin = vertices[constraints[0].v1].slicePosition;
        for (int i = 0; i < vertices.Count; i++)
            projected[i] = (MathUtils.ProjectRelative(vertices[i].slicePosition, origin, axisU),
                MathUtils.ProjectRelative(vertices[i].slicePosition, origin, axisV));
        bool CoversRegion(IReadOnlyList<int> indices)
        {
            double expected = 0d, actual = 0d, scale = 0d;
            foreach (var edge in constraints)
            {
                var a = projected[edge.v1]; var b = projected[edge.v2];
                expected += a.x * b.y - a.y * b.x;
                scale += Math.Abs(a.x * b.y) + Math.Abs(a.y * b.x);
            }
            for (int i = 0; i < indices.Count; i += 3)
            {
                var a = projected[indices[i]]; var b = projected[indices[i + 1]]; var c = projected[indices[i + 2]];
                double x = (b.x - a.x) * (c.y - a.y), y = (b.y - a.y) * (c.x - a.x);
                actual += Math.Abs(x - y); scale += Math.Abs(x) + Math.Abs(y);
            }
            return Math.Abs(actual - Math.Abs(expected)) <= scale *
                (constraints.Count + indices.Count + 1) * 64d * 2.2204460492503131e-16d;
        }
        // Directed degree-two traversal reuses known IDs. Do not fill nested loops independently.
        var outgoing = new int[vertices.Count]; var incoming = new int[vertices.Count];
        var balance = new int[vertices.Count]; Array.Fill(outgoing, -1);
        bool simple = true;
        foreach (var e in constraints)
        {
            if (e.v1 < 0 || e.v2 < 0 || e.v1 >= vertices.Count || e.v2 >= vertices.Count) return Array.Empty<int>();
            if (e.v1 == e.v2) continue;
            balance[e.v1]++; balance[e.v2]--;
            if (outgoing[e.v1] >= 0) simple = false;
            outgoing[e.v1] = e.v2; incoming[e.v2]++;
        }
        foreach (int value in balance) if (value != 0) return Array.Empty<int>();
        for (int i = 0; i < incoming.Length; i++)
            if (incoming[i] == 1) counts.DegreeTwoVertexCount++;
            else if (incoming[i] > 1) counts.DegreeThreeOrMoreVertexCount++;
        if (simple)
        {
            // The same successor table counts independent rims once. Nested
            // rims stay together for directed CDT; they are not filled separately.
            int rims = 0;
            for (int i = 0; i < outgoing.Length; i++)
            {
                if (outgoing[i] < 0 || balance[i] != 0) continue;
                int current = i;
                do
                {
                    if (current < 0 || incoming[current] != 1 || balance[current] != 0) return Array.Empty<int>();
                    balance[current] = 1; current = outgoing[current];
                } while (current != i);
                rims++;
            }
            counts.ValidLoopCount += rims; counts.ConnectedComponentCount += rims;
            counts.DegreeTwoComponentCount += rims; counts.TriangulationInputLoopCount += rims;
            counts.TriangulationInputVertexCount += constraints.Count;
            simple = rims == 1;
        }
        var order = simple && tryEar ? new List<int>(vertices.Count) : null;
        if (simple && tryEar)
        {
            int start = constraints[0].v1, current = start;
            do
            {
                if (current < 0 || incoming[current] != 1 || order.Count >= vertices.Count) { simple = false; break; }
                order.Add(current); current = outgoing[current];
            } while (current != start);
            simple &= order.Count == constraints.Count;
        }
        if (simple && tryEar)
        {
            var identity = new List<int>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++) identity.Add(i);
            var loop = new CutBoundaryLoop(identity, vertices, constraints, false, order, false);
            var result = new List<int>();
            if (TriangulateOrderedBoundary(order, loop, vertices, normal, result) && CoversRegion(result))
            { counts.EarClippingSuccessCount++; return result.ToArray(); }
            counts.EarClippingFailureCount++;
        }
        // A directed winding region keeps opposite-oriented holes and multiple shells.
        counts.ConstrainedTriangulatorCallCount++;
        var cdt = new ConstrainedTriangulator(vertices, constraints, normal, true);
        int[] triangles = cdt.Triangulate();
        bool valid = cdt.HasValidInput && cdt.ConstraintsSatisfied && triangles.Length >= 3;
        for (int i = 0; valid && i < triangles.Length; i += 3)
        {
            Vector3 direction = MathUtils.TriangleNormal(vertices[triangles[i]].slicePosition,
                vertices[triangles[i + 1]].slicePosition, vertices[triangles[i + 2]].slicePosition);
            valid = !direction.Equals(Vector3.zero);
            if (Vector3.Dot(direction, normal) < 0f)
                (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        }
        if (valid && CoversRegion(triangles))
        { counts.ConstrainedTriangulatorSuccessCount++; return triangles; }
        counts.ConstrainedTriangulatorFailureCount++;
        return Array.Empty<int>();
    }

    private static bool SkinCageCorners(CageInput input, CageFace[] faces, List<CageEvent> events)
    {
        var unknown = new Dictionary<int, int>();
        var adjacency = new Dictionary<int, HashSet<int>>();
        void Join(int a, int b)
        {
            if (a == b) return;
            if (!adjacency.TryGetValue(a, out var list)) adjacency.Add(a, list = new HashSet<int>());
            list.Add(b);
        }
        foreach (var face in faces)
            for (int i = 0; i < face.Triangles.Length; i += 3)
                for (int j = 0; j < 3; j++)
                {
                    int a = face.Events[face.Triangles[i + j]], b = face.Events[face.Triangles[i + (j + 1) % 3]];
                    Join(a, b); Join(b, a);
                    if (events[a].AnchorRecipe < 0 && !unknown.ContainsKey(a)) unknown.Add(a, unknown.Count);
                }
        int n = unknown.Count;
        if (n == 0) return true;
        if (input.BlendShapes || input.Skin == null) return false;
        // Positive uniform graph Laplacian; factor once, reuse for every boundary Bone.
        var matrix = new double[n, n];
        var boneIds = new SortedSet<int>();
        foreach (var pair in unknown)
        {
            int i = pair.Value;
            foreach (int neighbor in adjacency[pair.Key])
            {
                matrix[i, i]++;
                if (unknown.TryGetValue(neighbor, out int j)) matrix[i, j]--;
                else
                {
                    BoneWeight w = events[neighbor].Vertex.boneWeight;
                    if (w.weight0 > 0) boneIds.Add(w.boneIndex0); if (w.weight1 > 0) boneIds.Add(w.boneIndex1);
                    if (w.weight2 > 0) boneIds.Add(w.boneIndex2); if (w.weight3 > 0) boneIds.Add(w.boneIndex3);
                }
            }
        }
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double value = matrix[i, j];
                for (int k = 0; k < j; k++) value -= matrix[i, k] * matrix[j, k];
                if (i == j) { if (!(value > n * 64d * 2.2204460492503131e-16d)) return false; matrix[i, j] = Math.Sqrt(value); }
                else matrix[i, j] = value / matrix[j, j];
            }
        var influences = new List<BoneInfluence>[n];
        for (int i = 0; i < n; i++) influences[i] = new List<BoneInfluence>();
        foreach (int bone in boneIds)
        {
            var values = new double[n];
            foreach (var pair in unknown)
                foreach (int neighbor in adjacency[pair.Key])
                    if (!unknown.ContainsKey(neighbor))
                    {
                        BoneWeight w = events[neighbor].Vertex.boneWeight;
                        values[pair.Value] += (w.boneIndex0 == bone ? w.weight0 : 0) + (w.boneIndex1 == bone ? w.weight1 : 0) +
                            (w.boneIndex2 == bone ? w.weight2 : 0) + (w.boneIndex3 == bone ? w.weight3 : 0);
                    }
            for (int i = 0; i < n; i++)
            { for (int j = 0; j < i; j++) values[i] -= matrix[i, j] * values[j]; values[i] /= matrix[i, i]; }
            for (int i = n - 1; i >= 0; i--)
            { for (int j = i + 1; j < n; j++) values[i] -= matrix[j, i] * values[j]; values[i] /= matrix[i, i]; }
            for (int i = 0; i < n; i++) AddBoneInfluence(influences[i], bone, (float)values[i]);
        }
        var ids = new int[n]; foreach (var pair in unknown) ids[pair.Value] = pair.Key;
        var valid = new bool[n];
        for (int i = 0; i < n; i++) SkinCorner(i);
        void SkinCorner(int i)
        {
            var list = influences[i]; list.Sort(CompareBoneInfluences);
            float total = 0; for (int j = 0; j < Math.Min(4, list.Count); j++) total += list[j].Weight;
            if (total <= Mathf.Epsilon) return;
            BoneWeight weight = default; Matrix4x4 skin = new Matrix4x4();
            for (int j = 0; j < Math.Min(4, list.Count); j++)
            {
                int bone = list[j].BoneIndex; float w = list[j].Weight / total;
                if (bone < 0 || bone >= input.Skin.Length) return;
                SetBoneInfluence(ref weight, j, bone, w);
                for (int k = 0; k < 16; k++) skin[k] += w * input.Skin[bone][k];
            }
            // Invert only a well-conditioned affine transform. No guessed rest position.
            Matrix4x4 inverse = skin.inverse;
            double norm = 0, invNorm = 0;
            for (int row = 0; row < 3; row++)
            {
                double a = 0, b = 0;
                for (int col = 0; col < 3; col++) { a += Math.Abs(skin[row, col]); b += Math.Abs(inverse[row, col]); }
                norm = Math.Max(norm, a); invNorm = Math.Max(invNorm, b);
            }
            if (!(norm * invNorm * 1.1920929e-7d < 0.001d) || skin.determinant == 0f) return;
            CageEvent e = events[ids[i]]; MeshVertex v = e.Vertex;
            v.position = inverse.MultiplyPoint3x4(v.slicePosition); v.boneWeight = weight;
            Vector3 reproduced = skin.MultiplyPoint3x4(v.position);
            float size = Math.Max(1f, v.slicePosition.magnitude);
            if (float.IsNaN(v.position.x + v.position.y + v.position.z) ||
                (reproduced - v.slicePosition).magnitude > size * 32f * 1.1920929e-7f) return;
            v.boundarySource = CutVertexSource.FromVertex(v); e.Vertex = v; valid[i] = true;
        }
        foreach (bool ok in valid) if (!ok) return false;
        return true;
    }
}

