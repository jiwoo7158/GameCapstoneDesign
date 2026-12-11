using System;
using System.Collections;
using System.IO;
using UnityEngine;
using Unity.Profiling;
using Profiler = UnityEngine.Profiling.Profiler;

public sealed partial class FragmentLayoutBenchmark
{
    [SerializeField] private bool manualPolicyOff;
    private bool manualReady, captureRequested, rawCapturing, rawOwned;
    private bool oldProfilerEnabled, oldBinaryLog;
    private string oldProfilerPath, rawPath;
    private int oldProfilerMemory;
    private int captureNumber;
    private bool manualFacingLayout, pairedCaptureRequested;
    private int pairedCaptureIndex, pairedCaptureTotal;
    private string rawReportedPath;
    private static readonly ProfilerMarker CaptureStateMarker = new ProfilerMarker("Fragments.Benchmark.ValidateProfilerState");
    private static readonly ProfilerMarker CapturePathMarker = new ProfilerMarker("Fragments.Benchmark.ValidateProfilerPath");
    // Reverse the order every repeat to reduce systematic first/second-run bias.
    private static bool FacingForCapture(int index) => ((index / 2 + index % 2) % 2) == 0;
    private const float RawCaptureSeconds = 5f;

    private void StartManualProfiling()
    {
        OutputDirectory = ""; states.Clear(); hasLostFocus = false;
        manualReady = captureRequested = pairedCaptureRequested = manualFacingLayout = false;
        pairedCaptureIndex = pairedCaptureTotal = 0;
        try
        {
            if (!Application.isPlaying || !isActiveAndEnabled || manager == null || policy == null || layout == null || viewCamera == null ||
                manager.gameObject != gameObject || policy.gameObject != gameObject || !manager.isActiveAndEnabled ||
                gameObject.scene.path != FragmentTestLayoutLoader.TestScene || layout.sourceScene != FragmentTestLayoutLoader.TestScene ||
                layout.items == null || layout.items.Length == 0)
                throw new InvalidOperationException("테스트 씬의 배치/Manager/Policy/Camera 연결을 확인하세요.");
            if (!Application.isEditor && !Debug.isDebugBuild) throw new InvalidOperationException("Development Build가 필요합니다.");
            if (!Finite(warmupSeconds) || warmupSeconds < 1 || warmupSeconds > 120 || Time.timeScale != 1f)
                throw new InvalidOperationException("준비 시간 1~120초, Time Scale 1이 필요합니다.");
            if (policy.BenchmarkTarget == null || policy.BenchmarkCamera != viewCamera || !viewCamera.isActiveAndEnabled || viewCamera.gameObject.scene != gameObject.scene)
                throw new InvalidOperationException("View Camera와 Distance Target 연결을 확인하세요.");
            foreach (var replay in FindObjectsByType<FragmentProjectileReplay>(FindObjectsSortMode.None))
                if (replay.gameObject.scene == gameObject.scene && replay.IsRunning) throw new InvalidOperationException("자동 발사를 먼저 중지하세요.");
            cleanup = GetComponent<FragmentOutOfBoundsCleanup>();
            if (cleanup == null || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured) throw new InvalidOperationException("활성 맵 이탈 정리 설정이 필요합니다.");
            cleanupBoundary = cleanup.MinimumWorldY;
            target = policy.BenchmarkTarget;
            previousRetry = policy.BlockedDormancyRetryInterval; previousPolicyEnabled = policy.enabled;
            previousDormancyEnabled = policy.BenchmarkDormancyEnabled; previousBackground = Application.runInBackground;
            originalCameraPosition = viewCamera.transform.position; originalCameraRotation = viewCamera.transform.rotation;
            originalTargetPosition = target.position; fixedStep = Time.fixedDeltaTime; originalGravity = Physics.gravity;
            fixedCameraPosition = MeasurementPosition(layout, policy.BenchmarkDeactivateDistance, cleanup);
            OutputDirectory = Path.Combine(Application.persistentDataPath, "FragmentProfiles", DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory,"environment.txt"),
                $"Mode=ManualPolicyOff\nEnvironment={EnvironmentName}\nUnity={Application.unityVersion}\nLayout={layout.name}\nFragments={layout.items.Length}\nFixedDeltaTime={fixedStep.ToString(Inv)}\nGravity={originalGravity}\nCamera={fixedCameraPosition}\nCleanupMinimumY={cleanupBoundary.ToString(Inv)}\nVSync={QualitySettings.vSyncCount}\nTargetFPS={Application.targetFrameRate}\nCPU={SystemInfo.processorType}\nGPU={SystemInfo.graphicsDeviceName}\n");
            File.WriteAllText(Path.Combine(OutputDirectory,"README.txt"),
                "Policy and Dormancy remain OFF until Stop or exit. Map-exit cleanup remains ON. Camera is fixed outside the fragments, matching the benchmark; paired capture changes orientation only.\n" +
                "Click Capture 5s RAW in the Development Build. HUD is hidden while recording; reappears when saved. Repeat capture does not reload or reset physics.\n" +
                "Load the .raw file in Unity Profiler. Recording adds overhead: use it for bottleneck diagnosis, not direct FPS comparison with benchmark CSV.\n" +
                "CPU/physics/render-thread samples are captured. GPU timeline availability depends on platform/profiler settings; missing GPU data is not zero.\n" +
                "Capture view pairs restores the same layout before EACH capture, warms up, and alternates facing/away order per repeat. FacingLayout does not guarantee every fragment is visible.\n" +
                "Check each capture .txt for lost focus and stalled frames. Do not combine invalid captures.\n");
            ownsState = IsRunning = true; Application.runInBackground = true;
            SuspendControls();
            routine = StartCoroutine(Guarded(ManualRun()));
        }
        catch (Exception ex) { Finish("FAILED: " + ex.Message); Debug.LogException(ex,this); }
    }

    private IEnumerator ManualRun()
    {
        currentCondition = Condition.PolicyOff;
        policy.enabled = false; policy.SetBenchmarkDormancy(false); policy.BlockedDormancyRetryInterval = 0;
        var preparation = PrepareManualLayout();
        while (preparation.MoveNext()) yield return preparation.Current;
        manualReady = true;
        ShowManualReady("READY - waiting for capture");
        while (true)
        {
            CheckConditions();
            if (pairedCaptureRequested)
            {
                pairedCaptureRequested = false;
                if (pairs < 1 || pairs > 10) throw new InvalidOperationException("Capture repeats must be 1..10.");
                pairedCaptureIndex = 0; pairedCaptureTotal = pairs * 2;
                captureRequested = true;
            }
            if (captureRequested)
            {
                captureRequested = false;
                if (Application.isEditor) { pairedCaptureTotal = 0; ShowManualReady("RAW capture is available in Development Build only."); yield return null; continue; }
                if (Profiler.enabled || Profiler.enableBinaryLog) { pairedCaptureTotal = 0; manualReady = true; ShowManualReady("Profiler already active. Disconnect/stop it before local capture."); yield return null; continue; }
                if (pairedCaptureTotal > 0)
                {
                    manualReady = false;
                    manualFacingLayout = FacingForCapture(pairedCaptureIndex);
                    var reset = PrepareManualLayout();
                    while (reset.MoveNext()) yield return reset.Current;
                    // Recheck after warmup; an external Profiler might have connected.
                    if (Profiler.enabled || Profiler.enableBinaryLog) throw new InvalidOperationException("External Profiler became active during warmup. Disconnect it and restart the capture.");
                }
                string view = manualFacingLayout ? "FacingLayout" : "Away";
                rawCapturing = true;
                yield return null; // Let the capture-button frame and HUD finish before recording.
                CheckConditions();
                var before = manager.CaptureSnapshot();
                rawPath = Path.GetFullPath(Path.Combine(OutputDirectory,$"PolicyOff_{view}_{++captureNumber:00}.raw"));
                int startFrame = Time.frameCount, lostFocus = 0, stalledFrames = 0;
                double started = Time.realtimeSinceStartupAsDouble, last = started;
                StartRawCapture();
                while (Time.realtimeSinceStartupAsDouble-started < RawCaptureSeconds)
                {
                    yield return null;
                    CheckConditions();
                    CheckRawCaptureState();
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now-last > 2) stalledFrames++;
                    last = now;
                    if (!Application.isFocused) lostFocus++;
                }
                double duration = Time.realtimeSinceStartupAsDouble-started;
                int endFrame = Time.frameCount;
                StopRawCapture();
                var after = manager.CaptureSnapshot();
                bool exists = File.Exists(rawPath) && new FileInfo(rawPath).Length > 0;
                string result = !exists ? "FAILED_NO_RAW_FILE" : lostFocus>0 || stalledFrames>0 ? "INVALID_FOCUS_OR_STALL" : "CAPTURE_SAVED";
                File.WriteAllText(Path.ChangeExtension(rawPath,"txt"),
                    $"Status={result}\nView={view}\nPairRepeat={(pairedCaptureTotal > 0 ? pairedCaptureIndex / 2 + 1 : 0)}\nCameraPosition={fixedCameraPosition}\nCameraRotation={MeasurementRotation.eulerAngles}\nLayoutRestoredForCapture={pairedCaptureTotal > 0}\nSeconds={duration.ToString(Inv)}\nStartFrame={startFrame}\nEndFrame={endFrame}\nLostFocusFrames={lostFocus}\nStalledFrames={stalledFrames}\nBefore={before}\nAfter={after}\nOutOfBoundsRetired={cleanup.TotalRetired-phaseRetiredBaseline}\n");
                WriteProgress(result + " " + rawPath);
                if (pairedCaptureTotal > 0)
                {
                    pairedCaptureIndex++;
                    if (result != "CAPTURE_SAVED") pairedCaptureTotal = 0; // Do not silently continue an invalid batch.
                    else if (pairedCaptureIndex < pairedCaptureTotal) captureRequested = true;
                    else { pairedCaptureTotal = 0; result = "VIEW_PAIRS_COMPLETE"; }
                }
                manualReady = pairedCaptureTotal == 0;
                ShowManualReady(result + " / " + Path.GetFileName(rawPath));
            }
            yield return null;
        }
    }
    private IEnumerator PrepareManualLayout()
    {
        var loader = GetComponent<FragmentTestLayoutLoader>();
        if (loader == null) loader = gameObject.AddComponent<FragmentTestLayoutLoader>();
        phaseRetiredBaseline = cleanup.TotalRetired;
        if (!loader.RestoreLayout(layout,manager,policy,viewCamera,false,out var error)) throw new InvalidOperationException(error);
        MoveToMeasurement();
        yield return null; // Allow deferred destruction from the previous layout to finish.
        double until = Time.realtimeSinceStartupAsDouble + warmupSeconds;
        while (Time.realtimeSinceStartupAsDouble < until)
        {
            CheckConditions();
            Status = "Manual Policy OFF / WARMUP";
            string progress = pairedCaptureTotal > 0 ? $"Capture {pairedCaptureIndex + 1}/{pairedCaptureTotal}." : "Initial preparation.";
            hudText = $"{EnvironmentName} | POLICY OFF | {(manualFacingLayout ? "FacingLayout" : "Away")} | WARMUP\nRemaining: {Math.Ceiling(until-Time.realtimeSinceStartupAsDouble)}s\n{progress} Do not move the camera. Capture controls appear when ready.";
            yield return null;
        }
    }
    private void CheckRawCaptureState()
    {
        using (CaptureStateMarker.Auto())
        {
            bool enabled = Profiler.enabled, binary = Profiler.enableBinaryLog;
            string actual = Profiler.logFile;
            bool pathMatches;
            using (CapturePathMarker.Auto())
            {
                // Canonicalize only when Unity reports a different string, not on every frame.
                pathMatches = (!string.IsNullOrEmpty(rawReportedPath) && string.Equals(actual, rawReportedPath, StringComparison.Ordinal)) || SameCapturePath(actual, rawPath);
                if (pathMatches) rawReportedPath = actual;
            }
            if (enabled && binary && pathMatches) return;
            string diagnostic = $"Profiler capture interrupted: Enabled={enabled}; BinaryLog={binary}; ExpectedPath={rawPath}; ActualPath={actual}";
            File.WriteAllText(Path.ChangeExtension(rawPath,"txt"), "Status=FAILED_PROFILER_STATE\n" + diagnostic);
            throw new InvalidOperationException(diagnostic);
        }
    }
    private void StartRawCapture()
    {
        oldProfilerEnabled=Profiler.enabled; oldBinaryLog=Profiler.enableBinaryLog;
        oldProfilerPath=Profiler.logFile; oldProfilerMemory=Profiler.maxUsedMemory; rawOwned=true;
        Profiler.logFile=rawPath; Profiler.enableBinaryLog=true;
        Profiler.maxUsedMemory=Math.Max(oldProfilerMemory,256*1024*1024);
        Profiler.enabled=true;
        rawReportedPath = null;
        CheckRawCaptureState();
    }
    private static bool SameCapturePath(string actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(actual) || string.IsNullOrWhiteSpace(expected)) return false;
        try
        {
            string a = Path.GetFullPath(actual.Replace('\\', '/')).Replace('\\', '/');
            string b = Path.GetFullPath(expected.Replace('\\', '/')).Replace('\\', '/');
            return string.Equals(a, b, Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }
    private void StopRawCapture()
    {
        if (rawOwned)
        {
            rawOwned=false;
            Profiler.enabled=false; Profiler.enableBinaryLog=false; Profiler.logFile="";
            Profiler.maxUsedMemory=oldProfilerMemory; Profiler.logFile=oldProfilerPath;
            Profiler.enableBinaryLog=oldBinaryLog; Profiler.enabled=oldProfilerEnabled;
        }
        rawCapturing=false;
    }
    private void ShowManualReady(string notice)
    {
        Status="Manual Policy OFF / " + notice;
        hudText=$"{EnvironmentName} | POLICY OFF HELD | {(manualFacingLayout ? "FacingLayout" : "Away")}\n{notice}\nRegistered: {manager.RegisteredCount} | Retired: {cleanup.TotalRetired-phaseRetiredBaseline}\nCapture hides this overlay for 5 seconds, then returns.\n{OutputDirectory}";
        File.WriteAllText(Path.Combine(OutputDirectory,"status.txt"),Status);
    }
    private void DrawManualGUI()
    {
        if (rawCapturing) return;
        if (hudStyle==null) hudStyle=new GUIStyle(GUI.skin.label){fontSize=16,wordWrap=true};
        float width=Mathf.Max(160,Mathf.Min(820,Screen.width-24));
        GUI.Box(new Rect(12,12,width,306),GUIContent.none);
        hudContent.text=hudText;
        GUI.Label(new Rect(24,22,width-24,186),hudContent,hudStyle);
        GUI.enabled=manualReady && !Application.isEditor;
        if(GUI.Button(new Rect(24,220,180,30),"Capture 5s RAW"))captureRequested=true;
        if(GUI.Button(new Rect(24,260,280,30),$"Capture view pairs ({pairs} repeats)"))pairedCaptureRequested=true;
        GUI.enabled=true;
        if(GUI.Button(new Rect(214,220,180,30),"Copy result folder"))GUIUtility.systemCopyBuffer=OutputDirectory;
        if(GUI.Button(new Rect(404,220,180,30),"Stop and restore"))Cancel();
    }
}
