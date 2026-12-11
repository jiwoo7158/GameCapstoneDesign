using System.Collections.Generic;
using System.Text;
using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Detailed validation state for one mesh slice. Corrected edges are recorded
/// separately from failures so harmless cleanup does not reject a valid cap.
/// </summary>
public sealed class CutBoundaryDiagnostics
{
    private const int MaximumDetails = 4;
    private readonly List<string> details = new List<string>();

    internal CutBoundaryDiagnostics(bool captureExtendedMetrics = false)
    {
        CaptureExtendedMetrics = captureExtendedMetrics;
    }

    internal bool CaptureExtendedMetrics { get; }

    public int InputSegmentCount { get; internal set; }
    public int InputCutVertexCount { get; internal set; }
    public int WeldedCutVertexCount { get; internal set; }
    public int WeldedSegmentCount { get; internal set; }
    public int DegreeOneVertexCount { get; internal set; }
    public int DegreeTwoVertexCount { get; internal set; }
    public int DegreeThreeOrMoreVertexCount { get; internal set; }
    public int GeneratedCapTriangleCount { get; internal set; }
    public int RemovedDegenerateEdgeCount { get; internal set; }
    public int RemovedDuplicateEdgeCount { get; internal set; }
    public int RemovedOpenEdgeCount { get; internal set; }
    public int RecoveredLoopCount { get; internal set; }
    public int InvalidIndexCount { get; internal set; }
    public int OpenComponentCount { get; internal set; }
    public int BranchedComponentCount { get; internal set; }
    public int InvalidTopologyCount { get; internal set; }
    public int TriangulationFailureCount { get; internal set; }
    public int ValidLoopCount { get; internal set; }
    //GameCapstoneDesign: read-only counters for locating the first missing-cap stage.
    public int ProcessedTriangleCount { get; internal set; }
    public int IntersectedTriangleCount { get; internal set; }
    public int IntersectionCalculationFailureCount { get; internal set; }
    public int ConnectedComponentCount { get; internal set; }
    public int DegreeTwoComponentCount { get; internal set; }
    public int DirectedLoopFailureCount { get; internal set; }
    public int DirectionMismatchCandidateCount { get; internal set; }
    public int OpenChainRecoveryAttemptCount { get; internal set; }
    public int TriangulationInputLoopCount { get; internal set; }
    public int TriangulationInputVertexCount { get; internal set; }
    public int EarClippingSuccessCount { get; internal set; }
    public int EarClippingFailureCount { get; internal set; }
    public int ConstrainedTriangulatorCallCount { get; internal set; }
    public int ConstrainedTriangulatorSuccessCount { get; internal set; }
    public int ConstrainedTriangulatorFailureCount { get; internal set; }
    public int TriangulationExceptionCount { get; internal set; }

    public int FailureCount =>
        InvalidIndexCount +
        OpenComponentCount +
        BranchedComponentCount +
        InvalidTopologyCount +
        TriangulationFailureCount;

    public bool HasFailure => FailureCount > 0;
    //GameCapstoneDesign
    // Open, branched or otherwise incomplete boundary components are local cap
    // diagnostics. They must not reject the valid triangle split produced by the
    // same plane. Only an invalid vertex index can make the output arrays unsafe
    // to commit; topology and triangulation issues remain visible in diagnostics.
    public bool HasBlockingFailure => InvalidIndexCount > 0;
    public bool HasCorrections =>
        RemovedDegenerateEdgeCount > 0 ||
        RemovedDuplicateEdgeCount > 0 ||
        RemovedOpenEdgeCount > 0;
    public IReadOnlyList<string> Details => details;
    internal void AddDetail(string detail)
    {
        if (!string.IsNullOrWhiteSpace(detail) && details.Count < MaximumDetails)
        {
            details.Add(detail);
        }
    }

    internal void Add(CutBoundaryDiagnostics other)
    {
        if (other == null)
        {
            return;
        }

        InputSegmentCount += other.InputSegmentCount;
        InputCutVertexCount += other.InputCutVertexCount;
        WeldedCutVertexCount += other.WeldedCutVertexCount;
        WeldedSegmentCount += other.WeldedSegmentCount;
        DegreeOneVertexCount += other.DegreeOneVertexCount;
        DegreeTwoVertexCount += other.DegreeTwoVertexCount;
        DegreeThreeOrMoreVertexCount += other.DegreeThreeOrMoreVertexCount;
        GeneratedCapTriangleCount += other.GeneratedCapTriangleCount;
        RemovedDegenerateEdgeCount += other.RemovedDegenerateEdgeCount;
        RemovedDuplicateEdgeCount += other.RemovedDuplicateEdgeCount;
        RemovedOpenEdgeCount += other.RemovedOpenEdgeCount;
        RecoveredLoopCount += other.RecoveredLoopCount;
        InvalidIndexCount += other.InvalidIndexCount;
        OpenComponentCount += other.OpenComponentCount;
        BranchedComponentCount += other.BranchedComponentCount;
        InvalidTopologyCount += other.InvalidTopologyCount;
        TriangulationFailureCount += other.TriangulationFailureCount;
        ValidLoopCount += other.ValidLoopCount;
        ProcessedTriangleCount += other.ProcessedTriangleCount;
        IntersectedTriangleCount += other.IntersectedTriangleCount;
        IntersectionCalculationFailureCount += other.IntersectionCalculationFailureCount;
        ConnectedComponentCount += other.ConnectedComponentCount;
        DegreeTwoComponentCount += other.DegreeTwoComponentCount;
        DirectedLoopFailureCount += other.DirectedLoopFailureCount;
        DirectionMismatchCandidateCount += other.DirectionMismatchCandidateCount;
        OpenChainRecoveryAttemptCount += other.OpenChainRecoveryAttemptCount;
        TriangulationInputLoopCount += other.TriangulationInputLoopCount;
        TriangulationInputVertexCount += other.TriangulationInputVertexCount;
        EarClippingSuccessCount += other.EarClippingSuccessCount;
        EarClippingFailureCount += other.EarClippingFailureCount;
        ConstrainedTriangulatorCallCount += other.ConstrainedTriangulatorCallCount;
        ConstrainedTriangulatorSuccessCount += other.ConstrainedTriangulatorSuccessCount;
        ConstrainedTriangulatorFailureCount += other.ConstrainedTriangulatorFailureCount;
        TriangulationExceptionCount += other.TriangulationExceptionCount;
        for (int i = 0; i < other.details.Count && details.Count < MaximumDetails; i++)
        {
            details.Add(other.details[i]);
        }
    }

    internal string FormatCounts()
    {
        return
            $"open={OpenComponentCount}, branched={BranchedComponentCount}, " +
            $"invalidTopology={InvalidTopologyCount}, invalidIndex={InvalidIndexCount}, " +
            $"triangulationFailed={TriangulationFailureCount}, " +
            $"removedDegenerate={RemovedDegenerateEdgeCount}, " +
            $"removedDuplicate={RemovedDuplicateEdgeCount}, " +
            $"removedOpenEdges={RemovedOpenEdgeCount}, recoveredLoops={RecoveredLoopCount}, " +
            $"validLoops={ValidLoopCount}, capTriangles={GeneratedCapTriangleCount}";
    }
}

//GameCapstoneDesign
/// <summary>
/// Result returned by the slicing path. IsSafe only protects against invalid
/// indices that could corrupt the generated mesh arrays. It is not a volume or
/// cap-completeness approval stage; all boundary topology issues are diagnostics.
/// </summary>
public sealed class MeshSliceResult
{
    public FragmentData TopSlice { get; internal set; }
    public FragmentData BottomSlice { get; internal set; }
    public CutBoundaryDiagnostics Diagnostics { get; internal set; }
    public int CutOperationId { get; internal set; }
    public int CagePlaneId { get; internal set; }

    public bool HadCutSegments =>
        Diagnostics != null && Diagnostics.InputSegmentCount > 0;

    public bool IsSafe =>
        !HadCutSegments ||
        !Diagnostics.HasBlockingFailure;

}

//GameCapstoneDesign
/// <summary>
/// Aggregates all slice failures produced by one local-fracture request so the
/// Console receives one actionable warning instead of one line per slice retry.
/// </summary>
public sealed class CutBoundaryDiagnosticSummary
{
    private static int nextRequestId;
    private const int MaximumEntries = 96;
    private const int MaximumContexts = 6;
    private readonly CutBoundaryDiagnostics totals = new CutBoundaryDiagnostics();
    private readonly List<string> failureContexts = new List<string>();
    private readonly List<SliceEntry> entries = new List<SliceEntry>();
    private readonly List<string> surfaceSnapshots = new List<string>();
    private readonly bool captureDetails;
    private readonly int requestId;
    private int failedSliceCount;

    private readonly struct SliceEntry
    {
        public readonly string Stage;
        public readonly int OperationId;
        public readonly int PlaneId;
        public readonly CutBoundaryDiagnostics Diagnostics;

        public SliceEntry(string stage, MeshSliceResult result)
        {
            Stage = stage;
            OperationId = result.CutOperationId;
            PlaneId = result.CagePlaneId;
            Diagnostics = result.Diagnostics;
        }
    }

    public CutBoundaryDiagnosticSummary(bool captureDetails = false)
    {
        this.captureDetails = captureDetails;
        requestId = ++nextRequestId;
    }

    public bool HasFailure => failedSliceCount > 0;
    public int FailedSliceCount => failedSliceCount;
    internal bool CaptureDetails => captureDetails;

    public void Record(MeshSliceResult result, string stage)
    {
        if (result?.Diagnostics == null)
        {
            return;
        }

        totals.Add(result.Diagnostics);
        if (captureDetails && entries.Count < MaximumEntries)
        {
            entries.Add(new SliceEntry(stage, result));
        }
        if (result.IsSafe)
        {
            return;
        }

        failedSliceCount++;
        if (failureContexts.Count >= MaximumContexts)
        {
            return;
        }

        string operation = result.CutOperationId >= 0
            ? $"operation {result.CutOperationId}"
            : "untracked operation";
        string plane = result.CagePlaneId >= 0
            ? $", plane {result.CagePlaneId}"
            : string.Empty;
        failureContexts.Add($"{stage} ({operation}{plane})");
        if (result.Diagnostics.Details.Count > 0)
        {
            int lastIndex = failureContexts.Count - 1;
            failureContexts[lastIndex] += $": {result.Diagnostics.Details[0]}";
        }
    }

    //GameCapstoneDesign: quantity-only checkpoints; they do not approve or reject geometry.
    public void RecordSurfaceSnapshot(string stage, int bodyCapTriangles, int interiorCapTriangles)
    {
        if (!captureDetails || surfaceSnapshots.Count >= 12)
        {
            return;
        }

        surfaceSnapshots.Add(
            $"{stage}: 본체 단면={bodyCapTriangles}, 내부/파편 단면={interiorCapTriangles}");
    }

    public void RecordProcessingOptions(SliceOptions options)
    {
        if (!captureDetails) return;
        surfaceSnapshots.Add($"mode={options.cutBoundaryCorrectionMode}, " +
            $"corrections={options.ResolvedCutBoundaryFeatures}, " +
            $"simplificationRatio={options.ResolvedCutBoundarySimplificationRatio:R}");
    }

    // Extend the existing request report using committed Mesh metadata only.
    // No edge scans, geometry validation or persistent comparison state.
    public void RecordFinalMeshes(Mesh body, IReadOnlyList<Mesh> debris,
        int originalSubMeshCount)
    {
        if (!captureDetails) return;
        RecordMesh("final body", body);
        for (int i = 0; i < debris.Count; i++)
            RecordMesh($"final debris[{i}]", debris[i]);

        void RecordMesh(string label, Mesh mesh)
        {
            if (mesh == null) return;
            ulong indices = 0, capIndices = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                ulong count = mesh.GetIndexCount(sm);
                indices += count;
                if (sm >= originalSubMeshCount) capIndices += count;
            }
            surfaceSnapshots.Add($"{label}: V={mesh.vertexCount}, T={indices / 3}, " +
                $"capT={capIndices / 3}");
        }
    }

    public string BuildReport(string meshName)
    {
        if (!captureDetails)
        {
            return null;
        }

        var builder = new StringBuilder(2048);
        builder.Append("[단면 진단] 요청=").Append(requestId)
            .Append(", 대상=").Append(meshName ?? "알 수 없음")
            .Append(", 절단=").Append(entries.Count)
            .Append(", 안전하지 않은 절단=").Append(failedSliceCount).AppendLine();

        for (int i = 0; i < entries.Count; i++)
        {
            SliceEntry entry = entries[i];
            CutBoundaryDiagnostics d = entry.Diagnostics;
            builder.Append('#').Append(i + 1).Append(' ')
                .Append(entry.Stage)
                .Append(" (작업=").Append(entry.OperationId)
                .Append(", 평면=").Append(entry.PlaneId).AppendLine(")")
                .Append("  삼각형 처리/교차/교차실패: ")
                .Append(d.ProcessedTriangleCount).Append('/')
                .Append(d.IntersectedTriangleCount).Append('/')
                .Append(d.IntersectionCalculationFailureCount).AppendLine()
                .Append("  정점 원시/용접후, 선분 원시/용접후: ")
                .Append(d.InputCutVertexCount).Append('/')
                .Append(d.WeldedCutVertexCount).Append(", ")
                .Append(d.InputSegmentCount).Append('/')
                .Append(d.WeldedSegmentCount).AppendLine()
                .Append("  연결성분/차수2성분/폐곡선/열린/분기: ")
                .Append(d.ConnectedComponentCount).Append('/')
                .Append(d.DegreeTwoComponentCount).Append('/')
                .Append(d.ValidLoopCount).Append('/')
                .Append(d.OpenComponentCount).Append('/')
                .Append(d.BranchedComponentCount).AppendLine()
                .Append("  방향순회실패/방향불일치후보/열린복구 시도-성공: ")
                .Append(d.DirectedLoopFailureCount).Append('/')
                .Append(d.DirectionMismatchCandidateCount).Append('/')
                .Append(d.OpenChainRecoveryAttemptCount).Append('-')
                .Append(d.RecoveredLoopCount).AppendLine()
                .Append("  삼각분할 입력루프-정점/Ear 성공-실패/CDT 성공-실패/예외/단면: ")
                .Append(d.TriangulationInputLoopCount).Append('-')
                .Append(d.TriangulationInputVertexCount).Append('/')
                .Append(d.EarClippingSuccessCount).Append('-')
                .Append(d.EarClippingFailureCount).Append('/')
                .Append(d.ConstrainedTriangulatorSuccessCount).Append('-')
                .Append(d.ConstrainedTriangulatorFailureCount).Append('/')
                .Append(d.TriangulationExceptionCount).Append('/')
                .Append(d.GeneratedCapTriangleCount).AppendLine();
            for (int detailIndex = 0; detailIndex < d.Details.Count; detailIndex++)
            {
                builder.Append("  detail: ").AppendLine(d.Details[detailIndex]);
            }
        }

        if (entries.Count >= MaximumEntries)
        {
            builder.AppendLine("  (세부 절단 기록은 96개에서 생략됨)");
        }

        for (int i = 0; i < surfaceSnapshots.Count; i++)
        {
            builder.Append("  표면 전달: ").AppendLine(surfaceSnapshots[i]);
        }

        builder.Append("  합계: ").Append(totals.FormatCounts());
        return builder.ToString();
    }

}
