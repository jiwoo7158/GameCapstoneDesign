using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Capstone.Fragments;
using Unity.Profiling;
using UnityEngine;
using Profiler = UnityEngine.Profiling.Profiler;

// End-to-end Development Build scenario. Same lifetime, budgets, layout and camera for all conditions.
[DisallowMultipleComponent]
public sealed class FragmentDisposalBenchmark : MonoBehaviour
{
    [SerializeField] private FragmentTestLayout layout;
    [SerializeField] private Camera viewCamera;
    [SerializeField, Tooltip("Quick: 5s lifetime, 10s aged threshold, 1 repeat (~60s plus loading). Final: configured gameplay lifetime, 3 repeats.")]
    private bool quickComparison = true;
    private int repeats;
    private float oldLifetime, oldAgedRetirement;
    private FragmentLifecycleController lifecycle;
    private bool oldDisposal;
    private FragmentManager manager;
    private FragmentVisibilityPolicy policy;
    private FragmentDecorativeRetirement retirement;
    private FragmentTestLayoutLoader loader;
    private FragmentOutOfBoundsCleanup cleanup;
    private bool running, measuring, ownsState, oldPolicy, oldRetirement, oldAudit, oldBackground;
    private FragmentDecorativeRetirement.RetirementMode oldMode;
    private Vector3 oldPosition, fixedPosition, oldGravity;
    private Quaternion oldRotation;
    private float fixedStep;
    private float oldFov, oldNear, oldFar, oldSize;
    private bool oldOrtho;
    private Coroutine routine;
    private string output, status = "Ready";
    private readonly List<Behaviour> suspended = new List<Behaviour>();
    private readonly List<Fragment> fragments = new List<Fragment>();
    private readonly List<double> times = new List<double>(131072);
    private readonly List<Result> results = new List<Result>();
    private readonly List<Metric> metrics = new List<Metric>();
    private readonly StringBuilder rows = new StringBuilder("repeat,condition,phase,seconds,frames,mean_ms,p95_ms,lost_focus_frames,registered_start,registered_end,awake_start,awake_end,retired,retired_in_frustum,out_of_bounds_retired,physics_ms_per_frame,physics_ms_per_call,retirement_ms_per_frame,disposal_ms_per_frame,owned_objects_start,owned_objects_end,runtime_meshes_start,runtime_meshes_end,runtime_mesh_bytes_start,runtime_mesh_bytes_end,max_frame_ms,pending_disposals_end\n");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int Capacity = 131072;
    private enum Mode { Off, InactiveOnly, DestroyOwned }
    private sealed class Result
    {
        public int Repeat, Frames, Lost, StartCount, EndCount, StartAwake, EndAwake;
        public Mode Mode;
        public string Phase;
        public double Seconds, Mean, P95, Physics = double.NaN, PhysicsCall = double.NaN, Retirement = double.NaN;
        public long Retired, Visible, Fallen, MeshBytesStart, MeshBytesEnd;
        public int ObjectsStart, ObjectsEnd, MeshesStart, MeshesEnd;
        public double Disposal = double.NaN;
    }
    private sealed class Metric : IDisposable
    {
        public string Name;
        public ProfilerRecorder Recorder;
        public Metric(string name, ProfilerCategory category)
        {
            Name = name;
            Recorder = ProfilerRecorder.StartNew(category,name,Capacity,ProfilerRecorderOptions.StartImmediately |
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.SumAllSamplesInFrame);
        }
        public void Read(out double ms, out long calls)
        {
            ms = double.NaN; calls = 0;
            if (!Recorder.Valid) return;
            Recorder.Stop();
            if (Recorder.Count >= Recorder.Capacity) return;
            double sum = 0;
            for (int i=0;i<Recorder.Count;i++) { var s=Recorder.GetSample(i); sum+=s.Value/1000000d; calls+=s.Count; }
            if (calls>0) ms=sum;
        }
        public void Dispose() { Recorder.Dispose(); }
    }
    internal static int ConditionIndex(int repeat, int order) => (repeat + order) % 3;
    private void Start()
    {
        if (Application.isEditor) { status="Build-only test. Use Development Build."; return; }
        try
        {
            repeats = quickComparison ? 1 : 3;
            manager=GetComponent<FragmentManager>(); policy=GetComponent<FragmentVisibilityPolicy>();
            retirement=GetComponent<FragmentDecorativeRetirement>(); cleanup=GetComponent<FragmentOutOfBoundsCleanup>();
            if (!Debug.isDebugBuild || layout==null || viewCamera==null || manager==null || policy==null || retirement==null || cleanup==null ||
                !manager.isActiveAndEnabled || !viewCamera.isActiveAndEnabled || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured ||
                gameObject.scene.path!=FragmentTestLayoutLoader.TestScene || layout.sourceScene!=FragmentTestLayoutLoader.TestScene ||
                layout.items==null || layout.items.Length==0 || repeats<1 || repeats>5 || Time.timeScale!=1 ||
                !retirement.IsConfigured || retirement.ViewCamera!=viewCamera || retirement.Lifetime<2 || retirement.Lifetime>120)
                throw new InvalidOperationException("Check Development Build, test scene, layout, active camera/manager/cleanup and authorized retirement lifetime 2..120s.");
            if (layout.version != 2 || !layout.hasCamera) throw new InvalidOperationException("Capture a new v2 layout with original colliders and private runtime mesh copies.");
            if (retirement.Mode != FragmentDecorativeRetirement.RetirementMode.ConditionalRetirement || retirement.PlayerTarget != viewCamera.transform)
                throw new InvalidOperationException("For this fixed-camera comparison use ConditionalRetirement and Player Target = View Camera. This is a test proxy, not an automatic player assignment.");
            lifecycle = manager.Lifecycle; oldDisposal = lifecycle.DisposeRetiredObjects;
            if (Profiler.enabled || Profiler.enableBinaryLog) throw new InvalidOperationException("Disable Autoconnect Profiler / external Profiler for this comparison.");
            oldPolicy=policy.enabled; oldRetirement=retirement.enabled; oldMode=retirement.Mode; oldAudit=retirement.AuditView; oldLifetime=retirement.Lifetime; oldAgedRetirement=retirement.AgedRetirementSeconds;
            oldFov=viewCamera.fieldOfView; oldNear=viewCamera.nearClipPlane; oldFar=viewCamera.farClipPlane; oldSize=viewCamera.orthographicSize; oldOrtho=viewCamera.orthographic;
            oldPosition=viewCamera.transform.position; oldRotation=viewCamera.transform.rotation;
            oldBackground=Application.runInBackground; oldGravity=Physics.gravity; fixedStep=Time.fixedDeltaTime;
            ownsState=true; running=true; Application.runInBackground=true;
            foreach(var b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if(b.gameObject.scene!=gameObject.scene || !b.enabled) continue;
                if(b is FragmentRetirementBenchmark || b is FragmentLayoutBenchmark || b is FragmentRetirementBuildTest || b is FractureProjectileTestLauncher ||
                    b is FragmentProjectileReplay || b is FragmentTestFlyCamera || b is FractureTestTrigger || b.GetType().Name=="FragmentBuildDiagnostics")
                { suspended.Add(b); b.enabled=false; }
            }
            retirement.enabled=false; policy.enabled=false; policy.RestoreAndReset(); retirement.AuditView=true;
            if (quickComparison) { retirement.SetBenchmarkLifetime(5); retirement.SetBenchmarkAgedRetirement(10); }
            loader=GetComponent<FragmentTestLayoutLoader>(); if(loader==null)loader=gameObject.AddComponent<FragmentTestLayoutLoader>();
            output=Path.Combine(Application.persistentDataPath,"FragmentDisposalBenchmarks",DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"settings.json"),JsonUtility.ToJson(retirement,true));
            File.WriteAllText(Path.Combine(output,"environment.txt"),$"Preset={(quickComparison ? "QuickScreening" : "FinalMeasurement")}\nOriginalLifetime={oldLifetime.ToString(Inv)}\nEffectiveLifetime={retirement.Lifetime.ToString(Inv)}\nOriginalAgedThreshold={oldAgedRetirement.ToString(Inv)}\nEffectiveAgedThreshold={retirement.EffectiveAgedRetirementSeconds.ToString(Inv)}\nQuickFixedSecondsPerCondition=20\nUnity={Application.unityVersion}\nLayout={layout.name}\nFragments={layout.items.Length}\nRepeats={repeats}\nCPU={SystemInfo.processorType}\nGPU={SystemInfo.graphicsDeviceName}\nResolution={Screen.width}x{Screen.height}\nVSync={QualitySettings.vSyncCount}\nTargetFPS={Application.targetFrameRate}\nFixedDeltaTime={fixedStep.ToString(Inv)}\n");
            File.WriteAllText(Path.Combine(output,"README.txt"), "Quick: one repeat, 5s lifetime, 10s aged threshold if enabled, fixed 20s per condition including warmup; restoration/loading adds time. Quick may end with pending retirement/disposal and is not final evidence. Final retains gameplay timings and three repeats. OFF / InactiveOnly / DestroyOwned. Both retirement conditions use identical ConditionalRetirement settings; only lifecycle disposal differs. No projectile automation. Each condition restores the same manually captured v2 layout, with original collider geometry and private runtime mesh copies. Restore/mesh cooking, warmup, logging and owned-mesh enumeration are outside measured intervals. Shared source layout assets remain resident in every condition and are excluded from runtime-mesh byte counts. Mesh bytes use Profiler.GetRuntimeMemorySizeLong estimates, not OS process memory. Physics contact caches, random solver ordering, character destruction state and projectiles are not replayed. Camera path is fixed from initial layout bounds; scene environment must remain unchanged. Framing uses View Camera as the explicit test distance target. Only fragment maintenance/retirement is compared; creation/fracture cost is excluded. Earlier retirement benchmark results use different semantics and must not be combined.\n");
            routine=StartCoroutine(Guarded(Run()));
        }
        catch(Exception ex) { Fail(ex); }
    }
    private IEnumerator Guarded(IEnumerator iterator)
    {
        while(true)
        {
            object current;
            try { if(!iterator.MoveNext()) break; current=iterator.Current; }
            catch(Exception ex) { Fail(ex); yield break; }
            yield return current;
        }
        Finish("COMPLETE - summary.txt saved");
    }
    private IEnumerator Run()
    {
        for(int repeat=0;repeat<repeats;repeat++)
        for(int order=0;order<3;order++)
        {
            Mode mode=(Mode)ConditionIndex(repeat,order);
            retirement.enabled=false; policy.enabled=false;
            lifecycle.DisposeRetiredObjects = mode == Mode.DestroyOwned;
            if(!loader.RestoreLayout(layout,manager,policy,viewCamera,true,out var error))throw new InvalidOperationException(error);
            yield return null;
            if(repeat==0 && order==0) FrameLayout();
            viewCamera.transform.SetPositionAndRotation(fixedPosition,Quaternion.identity);
            SetStatus($"{(quickComparison ? "QUICK" : "FINAL")} | Run {repeat*3+order+1}/{repeats*3} | {mode} | warmup");
            double until=Time.realtimeSinceStartupAsDouble+(quickComparison ? 2 : 3);
            while(Time.realtimeSinceStartupAsDouble<until) yield return null;
            retirement.enabled=mode!=Mode.Off;
            // Same away duration for all conditions; allows the configured bounded retirement budget to drain.
            double away=quickComparison ? 10 : Math.Max(retirement.AgedRetirementEnabled ? retirement.EffectiveAgedRetirementSeconds + 5 : 25,retirement.OutsideDelay+retirement.Interval*(Math.Ceiling((double)layout.items.Length/retirement.CheckBudget)*2+Math.Ceiling((double)layout.items.Length/retirement.RetirementBudget))+5);
            string[] phases={"PreExpiry","FacingExpiry","Away","Return"};
            double[] durations={retirement.Lifetime,quickComparison ? 1 : 5,away,quickComparison ? 2 : 10};
            for(int phase=0;phase<4;phase++)
            {
                Quaternion rotation=phase==2 ? Quaternion.Euler(0,180,0) : Quaternion.identity;
                viewCamera.transform.SetPositionAndRotation(fixedPosition,rotation);
                SetStatus($"{(quickComparison ? "QUICK" : "FINAL")} | Run {repeat*3+order+1}/{repeats*3} | {mode} | {phases[phase]} ({durations[phase]:F0}s)");
                yield return null; // Flush transition HUD and logging before interval.
                var part=Measure(repeat+1,mode,phases[phase],durations[phase],rotation);
                while(part.MoveNext()) yield return part.Current;
            }
            retirement.enabled=false;
        }
        WriteSummary();
    }
    private void FrameLayout()
    {
        manager.CopyFragmentsTo(fragments);
        if(fragments.Count==0)throw new InvalidOperationException("Restored layout has no registered fragments.");
        Bounds bounds=fragments[0].MeshRenderer.bounds; int allowed=0;
        foreach(var f in fragments)
        {
            bounds.Encapsulate(f.MeshRenderer.bounds);
            var permission=f.GetComponent<FragmentDormancyPermission>(); var explicitPermission=f.GetComponent<FragmentRetirementPermission>(); if(explicitPermission!=null ? explicitPermission.IsAllowed : retirement.UsesLegacyTestPermission && permission!=null && permission.IsAllowed)allowed++;
        }
        if(allowed==0)throw new InvalidOperationException("No decorative permissions in saved layout.");
        if(viewCamera.orthographic)throw new InvalidOperationException("Use the test perspective camera.");
        float vertical=viewCamera.fieldOfView*Mathf.Deg2Rad*.5f;
        float horizontal=Mathf.Atan(Mathf.Tan(vertical)*viewCamera.aspect);
        float radius=bounds.extents.magnitude;
        float distance=Mathf.Max(radius/Mathf.Sin(Mathf.Min(vertical,horizontal)) + viewCamera.nearClipPlane + 2, radius + retirement.MinimumPlayerDistance + 2);
        if(distance+radius>=viewCamera.farClipPlane)throw new InvalidOperationException("Camera far clip cannot frame the saved layout.");
        fixedPosition=bounds.center+Vector3.back*distance;
        File.AppendAllText(Path.Combine(output,"environment.txt"),$"Eligible={allowed}\nCameraPosition={fixedPosition}\nFraming=All initial fragment bounds fit perspective frustum; moving fragments may leave it.\n");
    }
    private IEnumerator Measure(int repeat,Mode mode,string phase,double duration,Quaternion rotation)
    {
        var start=manager.CaptureSnapshot();
        var r=new Result{Repeat=repeat,Mode=mode,Phase=phase,StartCount=start.Registered,StartAwake=start.Awake};
        loader.CaptureOwnedResources(out r.ObjectsStart, out r.MeshesStart, out r.MeshBytesStart);
        long retired=retirement.TotalRetired,visible=retirement.TotalRetiredInFrustum,fallen=cleanup.TotalRetired;
        times.Clear(); DisposeMetrics();
        metrics.Add(new Metric("Physics.Simulate",ProfilerCategory.Physics));
        metrics.Add(new Metric("Fragments.Retirement.Tick",ProfilerCategory.Scripts));
        metrics.Add(new Metric("Fragments.Retirement.Disposal",ProfilerCategory.Scripts));
        double begin=Time.realtimeSinceStartupAsDouble,last=begin,nextCheck=begin;
        measuring=true;
        while(Time.realtimeSinceStartupAsDouble-begin<duration)
        {
            yield return null;
            double now=Time.realtimeSinceStartupAsDouble;
            if(now-last>2 || times.Count>=Capacity)throw new InvalidOperationException("Capture stalled or frame capacity exceeded.");
            times.Add((now-last)*1000);last=now;
            if(!Application.isFocused)r.Lost++;
            if(now>=nextCheck)
            {
                if(lifecycle.DisposeRetiredObjects != (mode==Mode.DestroyOwned) || policy.enabled || retirement.enabled!=(mode!=Mode.Off) || Time.timeScale!=1 || Time.fixedDeltaTime!=fixedStep || Physics.gravity!=oldGravity ||
                    !manager.isActiveAndEnabled || !cleanup.isActiveAndEnabled || !viewCamera.isActiveAndEnabled || !retirement.IsConfigured ||
                    (viewCamera.transform.position-fixedPosition).sqrMagnitude>.0001f || Quaternion.Angle(viewCamera.transform.rotation,rotation)>.01f || Profiler.enabled)
                    throw new InvalidOperationException("Benchmark settings/camera/Profiler changed during measurement.");
                nextCheck=now+1;
            }
        }
        r.Seconds=Time.realtimeSinceStartupAsDouble-begin; r.Frames=times.Count;
        foreach(var metric in metrics)
        {
            metric.Read(out double ms,out long calls);
            if(metric.Name=="Physics.Simulate") { r.Physics=ms/r.Frames;r.PhysicsCall=ms/calls; }
            else if(metric.Name=="Fragments.Retirement.Disposal") r.Disposal = ms/r.Frames;
            else { if(mode==Mode.Off && calls>0)throw new InvalidOperationException("Retirement ran during Off baseline."); r.Retirement=mode==Mode.Off ? 0 : ms/r.Frames; }
        }
        DisposeMetrics(); measuring=false;
        double sum=0;foreach(double t in times)sum+=t;
        r.Mean=sum/r.Frames;times.Sort();r.P95=times[(int)((times.Count-1)*.95)];
        var end=manager.CaptureSnapshot(); r.EndCount=end.Registered;r.EndAwake=end.Awake;
        r.Retired=retirement.TotalRetired-retired;r.Visible=retirement.TotalRetiredInFrustum-visible;r.Fallen=cleanup.TotalRetired-fallen;
        if(r.StartCount-r.EndCount!=r.Retired+r.Fallen)throw new InvalidOperationException("Fragment count accounting changed unexpectedly.");
        loader.CaptureOwnedResources(out r.ObjectsEnd, out r.MeshesEnd, out r.MeshBytesEnd);
        results.Add(r);
        rows.AppendLine(string.Join(",",r.Repeat,r.Mode,r.Phase,N(r.Seconds),r.Frames,N(r.Mean),N(r.P95),r.Lost,r.StartCount,r.EndCount,r.StartAwake,r.EndAwake,r.Retired,r.Visible,r.Fallen,N(r.Physics),N(r.PhysicsCall),N(r.Retirement),N(r.Disposal),r.ObjectsStart,r.ObjectsEnd,r.MeshesStart,r.MeshesEnd,r.MeshBytesStart,r.MeshBytesEnd,N(times[times.Count-1]),lifecycle.PendingDisposals));
        File.WriteAllText(Path.Combine(output,"phases.csv"),rows.ToString());
    }
    private static string N(double value) => double.IsNaN(value)||double.IsInfinity(value) ? "NA" : value.ToString("F6",Inv);
    private void WriteSummary()
    {
        var report=new StringBuilder("장식 파편 회수 자동 비교\n\n");
        report.AppendLine(quickComparison
            ? "빠른 탐색 결과: 수명 5초·장기 잔존 기준 10초·1회 반복. 조건당 준비 2초 + 측정 18초. 최종 성능 입증용이 아니며 실제 수명 설정의 결과와 합산하지 마세요."
            : $"최종 측정: 실제 설정 수명 {oldLifetime}초·3회 반복.");
        if (quickComparison) report.AppendLine("빠른 비교는 고정 시간의 기능/방향 확인용입니다. 검사·삭제 예산으로 인해 회수/삭제가 끝나지 않을 수 있습니다. registered_end, owned_objects_end, pending_disposals_end를 확인하고 최종 성능 또는 전체 메모리 해제의 근거로 사용하지 마세요. 최종 비교와 수명 조건이 다르므로 결과를 합치지 마세요.");
        var compare=new StringBuilder("repeat,test,scenario_time_weighted_mean_ms,off_time_weighted_mean_ms,change_percent,lost_focus_frames,retired_in_frustum\n");
        double[] changes=new double[2];int[] wins=new int[2];long[] visible=new long[2];bool valid=true;
        for(int repeat=1;repeat<=repeats;repeat++)
        {
            double baseline=ScenarioMean(repeat,Mode.Off);
            for(int m=1;m<=2;m++)
            {
                double mean=ScenarioMean(repeat,(Mode)m),change=(mean-baseline)/baseline*100;
                int lost=0;long popped=0;
                foreach(var r in results)if(r.Repeat==repeat && (r.Mode==(Mode)m || r.Mode==Mode.Off)){lost+=r.Lost;if(r.Mode==(Mode)m)popped+=r.Visible;}
                valid &= lost==0 && !double.IsNaN(change);changes[m-1]+=change;if(change<0)wins[m-1]++;visible[m-1]+=popped;
                compare.AppendLine(string.Join(",",repeat,(Mode)m,N(mean),N(baseline),N(change),lost,popped));
                report.AppendLine($"반복 {repeat} {(Mode)m}: 전체 시나리오 {N(mean)} ms / OFF {N(baseline)} ms / 변화 {N(change)}% / 시야 내 회수 {popped} / 포커스 이탈 {lost}프레임");
            }
        }
        report.AppendLine("\n위 값은 네 구간의 실제 지속시간으로 가중한 프레임 시간 평균입니다. 빈 장면의 마지막 구간만 비교하지 않았습니다. 구간별 평균·P95·파편 수·물리·관리 비용은 phases.csv에 있습니다.");
        report.AppendLine("동일 회수 규칙의 OFF / 비활성화만 / 삭제까지 비교입니다. 소유 런타임 메시 수·바이트, 잔존 객체 수와 삭제 구간의 P95/max를 함께 확인하세요. 감소율만으로 자동 채택 판정을 하지 않습니다.");
        if (!valid) report.AppendLine("포커스 이탈 또는 유효하지 않은 값: 성능 결론을 보류하세요.");
        report.AppendLine("메모리는 저장 에셋을 제외한 배치 복원 객체의 고유 메시 추정치입니다. 전체 프로세스/GPU 메모리 또는 정확한 실제 해제 바이트가 아닙니다. 파괴 생성 비용은 측정하지 않았습니다.");
        File.WriteAllText(Path.Combine(output,"comparison.csv"),compare.ToString());
        File.WriteAllText(Path.Combine(output,"summary.txt"),report.ToString());
    }
    private double ScenarioMean(int repeat,Mode mode)
    {
        double weighted=0,seconds=0;
        foreach(var r in results)if(r.Repeat==repeat && r.Mode==mode){weighted+=r.Mean*r.Seconds;seconds+=r.Seconds;}
        return seconds>0 ? weighted/seconds : double.NaN;
    }
    private void SetStatus(string text)
    {
        status=text;
        File.WriteAllText(Path.Combine(output,"status.txt"),text);
        Debug.Log("[DisposalSuite] "+text,this);
    }
    private void DisposeMetrics(){foreach(var metric in metrics)metric.Dispose();metrics.Clear();}
    private void Fail(Exception ex){Debug.LogException(ex,this);Finish("FAILED: "+ex.Message);}
    private void Finish(string text)
    {
        measuring=running=false;routine=null;DisposeMetrics();status=text;
        if(ownsState)
        {
            ownsState=false;
            if(retirement!=null){retirement.enabled=false;retirement.SetBenchmarkMode(oldMode);retirement.SetBenchmarkLifetime(oldLifetime);if(quickComparison)retirement.SetBenchmarkAgedRetirement(oldAgedRetirement);retirement.AuditView=oldAudit;retirement.enabled=oldRetirement;}
            if(lifecycle!=null) lifecycle.DisposeRetiredObjects=oldDisposal;
            if(policy!=null)policy.enabled=oldPolicy;
            if(viewCamera!=null){viewCamera.transform.SetPositionAndRotation(oldPosition,oldRotation);viewCamera.fieldOfView=oldFov;viewCamera.nearClipPlane=oldNear;viewCamera.farClipPlane=oldFar;viewCamera.orthographicSize=oldSize;viewCamera.orthographic=oldOrtho;}
            Application.runInBackground=oldBackground;
            foreach(var b in suspended)if(b!=null)b.enabled=true;suspended.Clear();
        }
        if(!string.IsNullOrEmpty(output))
        {
            try{File.WriteAllText(Path.Combine(output,"status.txt"),text);}catch(Exception ex){Debug.LogWarning(ex.Message);}
            Debug.Log("[DisposalSuite] "+text+"\n"+output,this);
        }
    }
    private void OnGUI()
    {
        if(measuring)return;
        GUI.Box(new Rect(12,12,800,150),"Fragment disposal comparison: OFF / Inactive / Destroy");
        GUI.Label(new Rect(24,40,770,65),status+"\n"+output);
        if(!running && !string.IsNullOrEmpty(output) && GUI.Button(new Rect(24,115,180,30),"Copy result folder"))GUIUtility.systemCopyBuffer=output;
    }
    private void OnDisable(){if(routine!=null)StopCoroutine(routine);if(ownsState)Finish("CANCELLED");}
}

