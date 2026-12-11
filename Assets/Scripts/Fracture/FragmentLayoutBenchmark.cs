using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Capstone.Fragments;
using Unity.Profiling;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class FragmentLayoutBenchmark : MonoBehaviour
{
    [SerializeField] private FragmentTestLayout layout;
    [SerializeField] private FragmentManager manager;
    [SerializeField] private FragmentVisibilityPolicy policy;
    [SerializeField] private Camera viewCamera;
    [SerializeField] private bool runOnStart;
    [SerializeField, Range(1, 10)] private int pairs = 3;
    [SerializeField, Range(1f, 120f)] private float warmupSeconds = 10f;
    [SerializeField, Range(5f, 120f)] private float measureSeconds = 15f;
    public bool IsRunning { get; private set; }
    public string Status { get; private set; } = "Ready";
    public string OutputDirectory { get; private set; } = "";
    private FragmentOutOfBoundsCleanup cleanup;
    private long phaseRetiredBaseline;
    private float cleanupBoundary;
    private Coroutine routine;
    private string hudText = "Benchmark ready. Automatic run starts when configured.";
    private GUIStyle hudStyle;
    private readonly GUIContent hudContent = new GUIContent();
    private double nextHudRefresh;
    private bool hasLostFocus;
    private static readonly ProfilerMarker HudMarker = new ProfilerMarker("Fragments.Benchmark.StatusHUD");
    private bool ownsState, previousPolicyEnabled, previousDormancyEnabled, previousBackground;
    private Condition currentCondition;
    private float previousRetry, fixedStep;
    private Vector3 originalCameraPosition, originalTargetPosition, fixedCameraPosition, originalGravity;
    private Quaternion originalCameraRotation;
    private Transform target;
    private readonly List<Behaviour> suspended = new List<Behaviour>();
    private readonly List<Metric> metrics = new List<Metric>();
    private readonly List<RunResult> results = new List<RunResult>();
    private readonly List<double> frameTimes = new List<double>(131072);
    private readonly StringBuilder states = new StringBuilder();
    private const int Capacity = 131072;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed class Metric : IDisposable
    {
        public string Name;
        public ProfilerRecorder Recorder;
        public long Calls;
        public double TotalMs;
        public bool Valid, Full;
        public Metric(string name, ProfilerCategory category)
        {
            Name = name;
            Recorder = ProfilerRecorder.StartNew(category, name, Capacity,
                ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.SumAllSamplesInFrame);
        }
        public void Complete()
        {
            Valid = Recorder.Valid;
            if (!Valid) return;
            Recorder.Stop(); Full = Recorder.Count >= Recorder.Capacity;
            for (int i = 0; i < Recorder.Count; i++) { var s = Recorder.GetSample(i); Calls += s.Count; TotalMs += s.Value / 1000000d; }
            Valid = !Full && Calls > 0;
        }
        public void Dispose() { Recorder.Dispose(); }
    }
    private sealed class RunResult
    {
        public int Pair, Order, Frames, StartFrame, EndFrame, LostFocus;
        public float Retry;
        public Condition Mode;
        public double Seconds, FrameMean, FrameP95, PhysicsPerCall = double.NaN, TickPerFrame = double.NaN, PhysicsPerSecond = double.NaN, TickPerSecond = double.NaN;
        public FragmentSnapshot Start, End;
        public int StartInactive, EndInactive;
        public long Queries, Blocked, BufferFull, Skipped, Retired;
    }

    private void Start()
    {
        if (IsRunning) return;
        if (runOnStart && !Application.isEditor) StartBenchmark();
        else hudText = Application.isEditor
            ? "Editor | READY\nStart the automatic comparison from Fragment Layout Test."
            : "NOT STARTED\nEnable build automatic comparison in Fragment Layout Test, save the scene, and rebuild.";
    }
    public void Configure(FragmentTestLayout data, FragmentManager owner, FragmentVisibilityPolicy visibility, Camera camera, int repeatPairs, float warmup, float measurement)
    {
        if (IsRunning) throw new InvalidOperationException("비교 실행 중에는 설정을 바꿀 수 없습니다.");
        layout = data; manager = owner; policy = visibility; viewCamera = camera;
        manualPolicyOff = false;
        pairs = repeatPairs; warmupSeconds = warmup; measureSeconds = measurement;
    }
    public void StartBenchmark()
    {
        if (IsRunning) return;
        if (manualPolicyOff) { StartManualProfiling(); return; }
        OutputDirectory = ""; states.Clear(); hasLostFocus = false; nextHudRefresh = 0;
        hudText = "Starting benchmark...";
        try
        {
            if (!Application.isPlaying || !isActiveAndEnabled || manager == null || policy == null || layout == null || viewCamera == null ||
                manager.gameObject != gameObject || policy.gameObject != gameObject || !manager.isActiveAndEnabled ||
                gameObject.scene.path != FragmentTestLayoutLoader.TestScene || layout.sourceScene != FragmentTestLayoutLoader.TestScene ||
                layout.items == null || layout.items.Length == 0) throw new InvalidOperationException("테스트 씬의 배치, Manager, Policy, View Camera 연결을 확인하세요.");
            if (!Application.isEditor && !Debug.isDebugBuild) throw new InvalidOperationException("시간 측정은 Development Build에서 실행하세요.");
            if (pairs < 1 || pairs > 10 || !Finite(warmupSeconds) || warmupSeconds < 1 || warmupSeconds > 120 ||
                !Finite(measureSeconds) || measureSeconds < 5 || measureSeconds > 120 || Time.timeScale != 1f)
                throw new InvalidOperationException("Pairs 1~10, 준비 1~120초, 측정 5~120초, Time Scale 1이 필요합니다.");
            if (policy.BenchmarkCamera != viewCamera || policy.BenchmarkTarget == null)
                throw new InvalidOperationException("정책의 View Camera, Distance Target을 확인하세요.");
            if (viewCamera.gameObject.scene != gameObject.scene || !viewCamera.isActiveAndEnabled)
                throw new InvalidOperationException("이 씬에서 활성화된 View Camera가 필요합니다.");
            foreach (var replay in FindObjectsByType<FragmentProjectileReplay>(FindObjectsSortMode.None))
                if (replay.gameObject.scene == gameObject.scene && replay.IsRunning) throw new InvalidOperationException("자동 발사 Replay부터 중지하세요.");
            if (policy.BenchmarkFullConfigurationProblem != null) throw new InvalidOperationException(policy.BenchmarkFullConfigurationProblem);
            cleanup = GetComponent<FragmentOutOfBoundsCleanup>();
            if (cleanup == null || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured) throw new InvalidOperationException("활성 FragmentOutOfBoundsCleanup 설정이 필요합니다.");
            cleanupBoundary = cleanup.MinimumWorldY;
            target = policy.BenchmarkTarget;
            previousRetry = policy.BlockedDormancyRetryInterval; previousPolicyEnabled = policy.enabled; previousDormancyEnabled = policy.BenchmarkDormancyEnabled;
            previousBackground = Application.runInBackground;
            originalCameraPosition = viewCamera.transform.position; originalCameraRotation = viewCamera.transform.rotation;
            originalTargetPosition = target.position; fixedStep = Time.fixedDeltaTime; originalGravity = Physics.gravity;
            fixedCameraPosition = MeasurementPosition(layout, policy.BenchmarkDeactivateDistance, cleanup);
            OutputDirectory = Path.Combine(Application.persistentDataPath, "FragmentBenchmarks", DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory, "README.txt"),
                "SchemaVersion=2. Four conditions: PolicyOff, VisibilityOnly, DormancyRetry0, DormancyRetry1.\n" +
                "Map-exit cleanup runs in ALL conditions; retired counts are separate from Dormancy inactive counts.\n" +
                "Order rotates each repeat; 4 repeats balance all order positions, 3 repeats are only partially balanced.\n" +
                "Each condition reloads fragment layout; character/projectile/contact-cache state is NOT reset.\n" +
                "ProfilerRecorder main-thread marker durations are inclusive and may overlap. Do not add parent and child markers.\n" +
                "Missing/unobserved enabled markers are NA. DISABLED_BY_CONDITION means zero total cost by design; per-call time is NA. Physics ms/call uses accumulated marker call counts.\n" +
                "Recorded interval uses coroutine frame boundaries; one boundary frame can differ between markers.\n" +
                "Frame intervals include Editor/vsync/waiting overhead. Editor and DevelopmentBuild results must not be pooled.\n" +
                "Status HUD is visible in all conditions, with cached text refreshed once per second. HUD overhead is included in frame intervals.\n" +
                "Preparation and restoration excluded. Counts sampled at start/end and approximately once per second.\n" +
                "status.txt must say COMPLETE; otherwise results are partial. No guaranteed deterministic physics replay.\n");
            File.WriteAllText(Path.Combine(OutputDirectory, "settings.json"), JsonUtility.ToJson(this, true));
            File.WriteAllText(Path.Combine(OutputDirectory, "policy.json"), JsonUtility.ToJson(policy, true));
            File.WriteAllText(Path.Combine(OutputDirectory, "environment.txt"),
                $"SchemaVersion=2\nConditions=PolicyOff,VisibilityOnly,DormancyRetry0,DormancyRetry1\nEnvironment={EnvironmentName}\nUnity={Application.unityVersion}\nLayout={layout.name}\nCapturedUtc={layout.capturedUtc}\nFragments={layout.items.Length}\n" +
                $"FixedDeltaTime={fixedStep.ToString(Inv)}\nGravity={originalGravity}\nVSync={QualitySettings.vSyncCount}\nTargetFPS={Application.targetFrameRate}\n" +
                $"CleanupMinimumWorldY={cleanupBoundary.ToString(Inv)}\nMeasurementCamera={fixedCameraPosition}\nRotation=(0,180,0)\nCPU={SystemInfo.processorType}\nGPU={SystemInfo.graphicsDeviceName}\n");
            File.WriteAllText(Path.Combine(OutputDirectory, "summary.csv"), "environment,repeat,order,condition,policy_enabled,dormancy_enabled,retry_seconds,seconds,frames,start_frame,end_frame,frame_mean_ms,frame_p95_ms,lost_focus_frames,start_registered,start_awake,start_sleeping,start_inactive,end_registered,end_awake,end_sleeping,end_inactive,neighbour_queries,neighbour_blocked,buffer_full,retry_skipped,out_of_bounds_retired\n");
            File.WriteAllText(Path.Combine(OutputDirectory, "markers.csv"), "repeat,order,condition,retry_seconds,marker,status,calls,total_ms,ms_per_call,ms_per_observed_frame\n");
            states.Clear(); states.AppendLine("repeat,order,condition,retry_seconds,phase,elapsed,frame,registered,awake,sleeping,inactive,hidden,blocked_last_tick,retry_waiting_last_tick,protected_in_view,out_of_bounds_retired");
            File.WriteAllText(Path.Combine(OutputDirectory, "status.txt"), "RUNNING");
            ownsState = true; IsRunning = true; results.Clear(); Application.runInBackground = true;
            WriteProgress("START " + EnvironmentName);
            SuspendControls();
            routine = StartCoroutine(Guarded(Run()));
        }
        catch (Exception ex) { Finish("FAILED: " + ex.Message); Debug.LogError("[FragmentBenchmark] " + ex.Message, this); }
    }
    private string EnvironmentName => Application.isEditor ? "Editor" : "DevelopmentBuild";
    private IEnumerator Guarded(IEnumerator execution)
    {
        while (true)
        {
            bool next = false; object current = null; Exception failure = null;
            try { next = execution.MoveNext(); if (next) current = execution.Current; } catch (Exception ex) { failure = ex; }
            if (failure != null) { Finish("FAILED: " + failure.Message); Debug.LogException(failure, this); yield break; }
            if (!next) { Finish("COMPLETE"); yield break; }
            yield return current;
        }
    }
    private IEnumerator Run()
    {
        var loader = GetComponent<FragmentTestLayoutLoader>();
        if (loader == null) loader = gameObject.AddComponent<FragmentTestLayoutLoader>();
        float warmup = Mathf.Max(warmupSeconds, policy.BenchmarkMinimumWarmup);
        for (int pair = 1; pair <= pairs; pair++)
        for (int order = 1; order <= 4; order++)
        {
            currentCondition = ConditionForRun(pair, order);
            float retry = RetryFor(currentCondition);
            policy.enabled = false;
            phaseRetiredBaseline = cleanup.TotalRetired;
            if (!loader.RestoreLayout(layout, manager, policy, viewCamera, false, out var error)) throw new InvalidOperationException(error);
            MoveToMeasurement();
            yield return null; // Let previous loaded objects finish deferred destruction.
            policy.SetBenchmarkDormancy(DormancyFor(currentCondition));
            policy.BlockedDormancyRetryInterval = retry; policy.enabled = PolicyFor(currentCondition);
            Status = $"{pair}/{pairs}회 · {order}/4 · {currentCondition} · 준비 {warmup:F0}초";
            WriteProgress(Status);
            double until = Time.realtimeSinceStartupAsDouble + warmup;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                CheckConditions();
                RefreshHud(pair, order, retry, "WARMUP", until - Time.realtimeSinceStartupAsDouble);
                yield return null;
            }
            CheckConditions();
            if (PolicyFor(currentCondition) && !policy.Status.StartsWith("Running", StringComparison.Ordinal)) throw new InvalidOperationException("정책 설정 오류: " + policy.Status);
            WriteProgress($"MEASURING repeat={pair}/{pairs} order={order}/4 condition={currentCondition} retry={retry}s duration={measureSeconds}s registered={manager.RegisteredCount}");
            RefreshHud(pair, order, retry, "MEASURING", measureSeconds, true);
            // Flush phase-transition UI/log work before beginning the recorded interval.
            yield return null;
            CheckConditions();
            var result = new RunResult { Pair = pair, Order = order, Retry = retry, Mode = currentCondition, Start = manager.CaptureSnapshot(), StartInactive = policy.InactiveCount, StartFrame = Time.frameCount };
            policy.ResetDormancyDiagnostics();
            AppendState(result, "start", 0, result.Start);
            StartMetrics(); frameTimes.Clear();
            Status = $"{pair}/{pairs}회 · {order}/4 · {currentCondition} · 측정 {measureSeconds:F0}초";
            double started = Time.realtimeSinceStartupAsDouble, last = started, nextSnapshot = started + 1;
            while (Time.realtimeSinceStartupAsDouble - started < measureSeconds)
            {
                yield return null;
                CheckConditions();
                if (!Mathf.Approximately(policy.BlockedDormancyRetryInterval, retry)) throw new InvalidOperationException("측정 중 재시도 간격이 변경됐습니다.");
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - last > 2) throw new InvalidOperationException("2초 넘는 중단/프레임 지연이 발생했습니다. Play 일시정지 없이 다시 측정하세요.");
                if (frameTimes.Count >= Capacity) throw new InvalidOperationException("프레임 기록 용량을 초과했습니다. 측정 시간을 줄이세요.");
                frameTimes.Add((now - last) * 1000d); last = now;
                if (!Application.isFocused) { result.LostFocus++; hasLostFocus = true; }
                RefreshHud(pair, order, retry, "MEASURING", measureSeconds - (now - started));
                if (now >= nextSnapshot)
                {
                    if (policy.BenchmarkConfigurationProblem != null) throw new InvalidOperationException(policy.BenchmarkConfigurationProblem);
                    var sample = manager.CaptureSnapshot();
                    if (sample.MissingBody > 0) throw new InvalidOperationException("측정 중 파편 Rigidbody가 누락됐습니다.");
                    AppendState(result, "sample", now - started, sample); nextSnapshot = now + 1;
                }
            }
            double stopped = Time.realtimeSinceStartupAsDouble;
            foreach (var metric in metrics) metric.Complete();
            result.Seconds = stopped - started; result.Frames = frameTimes.Count; result.EndFrame = Time.frameCount;
            result.End = manager.CaptureSnapshot(); result.EndInactive = policy.InactiveCount;
            result.Queries = policy.TotalNeighbourQueries; result.Blocked = policy.TotalNeighbourBlocked;
            result.Retired = cleanup.TotalRetired - phaseRetiredBaseline;
            result.BufferFull = policy.TotalNeighbourBufferFull; result.Skipped = policy.TotalDormancyRetrySkipped;
            double sum = 0; foreach (double t in frameTimes) sum += t;
            result.FrameMean = sum / result.Frames; frameTimes.Sort(); result.FrameP95 = frameTimes[(int)((frameTimes.Count - 1) * .95)];
            AppendState(result, "end", result.Seconds, result.End);
            SaveResult(result); results.Add(result); DisposeMetrics();
            WriteProgress($"SAVED repeat={pair}/{pairs} order={order}/4 condition={currentCondition} retry={retry}s frames={result.Frames} lostFocusFrames={result.LostFocus} retired={result.Retired}");
            File.WriteAllText(Path.Combine(OutputDirectory, "states.csv"), states.ToString(), Encoding.UTF8);
            yield return null;
        }
        var comparison = new StringBuilder("repeat,reference_condition,test_condition,metric,reference_value,test_value,absolute_delta,change_percent,reference_lost_focus_frames,test_lost_focus_frames\n");
        for (int pair = 1; pair <= pairs; pair++)
        {
            var off = results.Find(x => x.Pair == pair && x.Mode == Condition.PolicyOff);
            var visibility = results.Find(x => x.Pair == pair && x.Mode == Condition.VisibilityOnly);
            var d0 = results.Find(x => x.Pair == pair && x.Mode == Condition.DormancyRetry0);
            var d1 = results.Find(x => x.Pair == pair && x.Mode == Condition.DormancyRetry1);
            CompareRuns(comparison, off, visibility);
            CompareRuns(comparison, off, d0);
            CompareRuns(comparison, off, d1);
            CompareRuns(comparison, visibility, d0);
            CompareRuns(comparison, visibility, d1);
            CompareRuns(comparison, d0, d1);
        }
        File.WriteAllText(Path.Combine(OutputDirectory, "comparison.csv"), comparison.ToString(), Encoding.UTF8);
    }
    private void StartMetrics()
    {
        DisposeMetrics();
        metrics.Add(new Metric("Physics.Simulate", ProfilerCategory.Physics));
        foreach (var name in new[] { "Fragments.VisibilityPolicy.Tick", "Fragments.Dormancy.TryDeactivate", "Fragments.Dormancy.GroundQuery", "Fragments.Dormancy.NeighbourQuery", "Fragments.OutOfBounds.Cleanup", "Fragments.Benchmark.StatusHUD" })
            metrics.Add(new Metric(name, ProfilerCategory.Scripts));
    }
    private void SaveResult(RunResult r)
    {
        File.AppendAllText(Path.Combine(OutputDirectory, "summary.csv"), Csv(EnvironmentName,r.Pair,r.Order,r.Mode,PolicyFor(r.Mode),DormancyFor(r.Mode),RetryCell(r.Mode),r.Seconds,r.Frames,r.StartFrame,r.EndFrame,r.FrameMean,r.FrameP95,r.LostFocus,
            r.Start.Registered,r.Start.Awake,r.Start.Sleeping,r.StartInactive,r.End.Registered,r.End.Awake,r.End.Sleeping,r.EndInactive,r.Queries,r.Blocked,r.BufferFull,r.Skipped,r.Retired),Encoding.UTF8);
        foreach (var m in metrics)
        {
            bool disabled = MarkerDisabled(r.Mode, m.Name);
            if (disabled && m.Calls > 0) throw new InvalidOperationException("Disabled condition recorded unexpected marker: " + m.Name);
            string status = disabled ? "DISABLED_BY_CONDITION" : m.Full ? "BUFFER_FULL" : m.Valid ? "OK" : "UNAVAILABLE_OR_NO_SAMPLES";
            double perCall = m.Valid ? m.TotalMs/m.Calls : double.NaN, perFrame = disabled ? 0 : m.Valid ? m.TotalMs/r.Frames : double.NaN;
            double totalMs = disabled ? 0 : m.Valid ? m.TotalMs : double.NaN;
            File.AppendAllText(Path.Combine(OutputDirectory, "markers.csv"), Csv(r.Pair,r.Order,r.Mode,RetryCell(r.Mode),m.Name,status,m.Calls,totalMs,perCall,perFrame),Encoding.UTF8);
            if (m.Name == "Physics.Simulate") { r.PhysicsPerCall = perCall; r.PhysicsPerSecond = totalMs/r.Seconds; }
            if (m.Name == "Fragments.VisibilityPolicy.Tick") { r.TickPerFrame = perFrame; r.TickPerSecond = totalMs/r.Seconds; }
        }
    }
    private void AppendState(RunResult r,string phase,double elapsed,FragmentSnapshot s) => states.Append(Csv(r.Pair,r.Order,r.Mode,RetryCell(r.Mode),phase,elapsed,Time.frameCount,s.Registered,s.Awake,s.Sleeping,policy.InactiveCount,policy.HiddenCount,policy.BlockedDormancyCount,policy.DormancyRetryWaitingCount,policy.ProtectedInViewCount,cleanup.TotalRetired-phaseRetiredBaseline));
    private enum Condition { PolicyOff, VisibilityOnly, DormancyRetry0, DormancyRetry1 }
    private static Condition ConditionForRun(int repeat, int order)
    {
        if (repeat < 1 || order < 1 || order > 4) throw new ArgumentOutOfRangeException();
        return (Condition)(((repeat - 1) % 4 + order - 1) % 4);
    }
    private static bool PolicyFor(Condition mode) => mode != Condition.PolicyOff;
    private static bool DormancyFor(Condition mode) => mode == Condition.DormancyRetry0 || mode == Condition.DormancyRetry1;
    private static float RetryFor(Condition mode) => mode == Condition.DormancyRetry1 ? 1f : 0f;
    private static object RetryCell(Condition mode) => DormancyFor(mode) ? (object)RetryFor(mode) : "NA";
    private static bool MarkerDisabled(Condition mode, string name) =>
        (name == "Fragments.VisibilityPolicy.Tick" && !PolicyFor(mode)) ||
        (name.StartsWith("Fragments.Dormancy.", StringComparison.Ordinal) && !DormancyFor(mode));
    private static void CompareRuns(StringBuilder output, RunResult a, RunResult b)
    {
        Compare(output,a,b,"physics_ms_per_call",a.PhysicsPerCall,b.PhysicsPerCall);
        Compare(output,a,b,"physics_ms_per_second",a.PhysicsPerSecond,b.PhysicsPerSecond);
        Compare(output,a,b,"policy_ms_per_second",a.TickPerSecond,b.TickPerSecond);
        Compare(output,a,b,"policy_ms_per_observed_frame",a.TickPerFrame,b.TickPerFrame);
        Compare(output,a,b,"frame_interval_mean_ms",a.FrameMean,b.FrameMean);
        Compare(output,a,b,"neighbour_queries_per_second",a.Queries/a.Seconds,b.Queries/b.Seconds);
    }
    private static void Compare(StringBuilder output,RunResult a,RunResult b,string metric,double x,double y) =>
        output.Append(Csv(a.Pair,a.Mode,b.Mode,metric,x,y,y-x,x>0?(y-x)/x*100:double.NaN,a.LostFocus,b.LostFocus));
    private static string Csv(params object[] cells)
    {
        var row = new string[cells.Length];
        for(int i=0;i<cells.Length;i++)
        {
            string v = cells[i] is double d && (double.IsNaN(d)||double.IsInfinity(d)) ? "NA" : Convert.ToString(cells[i],Inv);
            row[i] = "\"" + (v??"").Replace("\"","\"\"") + "\"";
        }
        return string.Join(",",row)+"\n";
    }
    private static bool Finite(float value) => !float.IsNaN(value)&&!float.IsInfinity(value);
    private static Vector3 MeasurementPosition(FragmentTestLayout saved,float distance,FragmentOutOfBoundsCleanup cleanup)
    {
        var bounds = new Bounds();
        bool found = false;
        foreach(var item in saved.items)
        {
            if(item==null || item.mesh==null) throw new InvalidOperationException("배치 메시가 누락됐습니다.");
            if (cleanup.IsBelowBoundary(item.position)) continue;
            if (!found) { bounds = new Bounds(item.position, Vector3.zero); found = true; }
            float radius = item.mesh.bounds.extents.magnitude * Mathf.Max(Mathf.Abs(item.scale.x),Mathf.Abs(item.scale.y),Mathf.Abs(item.scale.z));
            Vector3 meshCenter = item.position + item.rotation * Vector3.Scale(item.mesh.bounds.center,item.scale);
            bounds.Encapsulate(new Bounds(meshCenter,Vector3.one*radius*2));
            bounds.Encapsulate(item.position); // Policy distance uses root position.
        }
        if (!found) throw new InvalidOperationException("배치의 모든 파편이 맵 이탈 높이 아래입니다. 배치를 다시 저장하세요.");
        return new Vector3(bounds.center.x,bounds.center.y,bounds.min.z-distance-20f);
    }
    private Quaternion MeasurementRotation => manualPolicyOff && manualFacingLayout ? Quaternion.identity : Quaternion.Euler(0,180,0);
    private void MoveToMeasurement()
    {
        target.position = fixedCameraPosition;
        viewCamera.transform.SetPositionAndRotation(fixedCameraPosition,MeasurementRotation);
    }
    private static readonly ProfilerMarker ValidationMarker = new ProfilerMarker("Fragments.Benchmark.ValidateConditions");
    private void CheckConditions()
    {
        using (ValidationMarker.Auto()) CheckConditionsCore();
    }
    private void CheckConditionsCore()
    {
        if(manager==null||policy==null||!manager.isActiveAndEnabled||
            policy.enabled != PolicyFor(currentCondition) || policy.BenchmarkDormancyEnabled != DormancyFor(currentCondition) ||
            !Mathf.Approximately(policy.BlockedDormancyRetryInterval, RetryFor(currentCondition)) ||
            cleanup==null || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured || cleanup.MinimumWorldY!=cleanupBoundary ||
            manager.RegisteredCount + cleanup.TotalRetired - phaseRetiredBaseline != layout.items.Length) throw new InvalidOperationException("측정 중 정책/등록 수가 변경됐습니다.");
        if (!PolicyFor(currentCondition) && policy.HiddenCount != 0 ||
            !DormancyFor(currentCondition) && policy.InactiveCount != 0)
            throw new InvalidOperationException("OFF 조건에 이전 숨김/휴면 상태가 남아 있습니다.");
        if(Time.timeScale!=1f||Time.fixedDeltaTime!=fixedStep||Physics.gravity!=originalGravity) throw new InvalidOperationException("측정 중 시간/물리 설정이 변경됐습니다.");
        if((viewCamera.transform.position-fixedCameraPosition).sqrMagnitude>.0001f||Quaternion.Angle(viewCamera.transform.rotation,MeasurementRotation)>.01f||
            (target.position-fixedCameraPosition).sqrMagnitude>.0001f) throw new InvalidOperationException("측정 중 카메라/거리 대상이 이동했습니다.");
    }
    private void SuspendControls()
    {
        foreach(var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            if(behaviour.gameObject.scene!=gameObject.scene||!behaviour.enabled)continue;
            if(behaviour is FragmentRetirementBenchmark || behaviour is FragmentRetirementBuildTest || behaviour is FragmentDecorativeRetirement || behaviour is FractureProjectileTestLauncher || behaviour is FragmentTestFlyCamera || behaviour is FragmentProjectileReplay || behaviour is FractureTestTrigger || behaviour.GetType().Name=="FragmentBuildDiagnostics")
            { suspended.Add(behaviour);behaviour.enabled=false; }
        }
    }
    public void Cancel()
    {
        if(!IsRunning)return;
        if(routine!=null)StopCoroutine(routine);
        Finish("CANCELLED");
    }
    private void DisposeMetrics(){foreach(var m in metrics)m.Dispose();metrics.Clear();}
    private void Finish(string outcome)
    {
        StopRawCapture();
        DisposeMetrics(); IsRunning=false;routine=null;Status=outcome;
        hudText = EnvironmentName + " | " + outcome + "\n" +
            (hasLostFocus ? "Focus was lost during measurement; review lost_focus_frames.\n" : "") +
            (string.IsNullOrEmpty(OutputDirectory) ? "No result folder created. Check the error above." : "Results: " + OutputDirectory);
        if(ownsState)
        {
            ownsState=false;
            if(policy!=null){policy.enabled=false;policy.RestoreAndReset();policy.SetBenchmarkDormancy(previousDormancyEnabled);policy.BlockedDormancyRetryInterval=previousRetry;policy.enabled=previousPolicyEnabled;}
            if(target!=null)target.position=originalTargetPosition;
            if(viewCamera!=null)viewCamera.transform.SetPositionAndRotation(originalCameraPosition,originalCameraRotation);
            foreach(var control in suspended)if(control!=null)control.enabled=true;
            suspended.Clear();Application.runInBackground=previousBackground;
        }
        if(!string.IsNullOrEmpty(OutputDirectory))
        {
            try { File.WriteAllText(Path.Combine(OutputDirectory,"states.csv"),states.ToString(),Encoding.UTF8);File.WriteAllText(Path.Combine(OutputDirectory,"status.txt"),outcome); }
            catch(Exception ex)
            {
                outcome = "FAILED: Result save failed: " + ex.Message;
                Status = outcome;
                hudText = EnvironmentName + " | " + outcome + "\nResults: " + OutputDirectory;
                Debug.LogWarning("[FragmentBenchmark] " + outcome);
            }
            WriteProgress(outcome);
        }
    }

    // Logs only at phase boundaries, never once per frame or per second during measurement.
    private void WriteProgress(string text)
    {
        Debug.Log("[FragmentBenchmark] " + text + "\n" + OutputDirectory, this);
        if (string.IsNullOrEmpty(OutputDirectory)) return;
        try { File.AppendAllText(Path.Combine(OutputDirectory, "progress.log"), DateTime.UtcNow.ToString("O") + " " + text + "\n", Encoding.UTF8); }
        catch (Exception ex) { Debug.LogWarning("[FragmentBenchmark] Progress log unavailable: " + ex.Message, this); }
    }
    private void RefreshHud(int pair, int order, float retry, string phase, double remaining, bool force = false)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (!force && now < nextHudRefresh) return;
        nextHudRefresh = now + 1;
        hudText = $"{EnvironmentName} | {phase} | Run {(pair - 1) * 4 + order}/{pairs * 4}\n" +
            $"{currentCondition} | Repeat {pair}/{pairs} | Remaining: {Math.Max(0, Math.Ceiling(remaining)):0}s | Frame {Time.frameCount}\n" +
            $"Registered: {manager.RegisteredCount} | Dormant: {policy.InactiveCount} | Retired: {cleanup.TotalRetired - phaseRetiredBaseline}\n" +
            (hasLostFocus ? "WARNING: Focus was lost. Keep this game window in front." : "Keep this game window in front. Results save automatically.");
    }
    private void OnGUI()
    {
        if (manualPolicyOff && IsRunning) { DrawManualGUI(); return; }
        using (HudMarker.Auto())
        {
            if (hudStyle == null) hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true };
            float width = Mathf.Max(160, Mathf.Min(800, Screen.width - 24));
            float height = Mathf.Min(Screen.height - 24, IsRunning ? 136 : 230);
            int oldDepth = GUI.depth; GUI.depth = -1000;
            GUI.Box(new Rect(12, 12, width, height), GUIContent.none);
            hudContent.text = hudText;
            GUI.Label(new Rect(24, 20, width - 24, height - 44), hudContent, hudStyle);
            if (!IsRunning && !string.IsNullOrEmpty(OutputDirectory) &&
                GUI.Button(new Rect(24, 12 + height - 32, 190, 25), "Copy result folder path"))
                GUIUtility.systemCopyBuffer = OutputDirectory;
            GUI.depth = oldDepth;
        }
    }
    private void OnDisable(){Cancel();}
    private void OnDestroy(){Cancel();}
}

