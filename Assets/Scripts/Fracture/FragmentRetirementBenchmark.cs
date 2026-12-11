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
public sealed class FragmentRetirementBenchmark : MonoBehaviour
{
    [SerializeField] private FragmentTestLayout layout;
    [SerializeField] private Camera viewCamera;
    [SerializeField, Tooltip("Quick: 10s lifetime, 2 repeats. Final: configured gameplay lifetime, 3 repeats.")]
    private bool quickComparison = true;
    private int repeats;
    private float oldLifetime;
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
    private Coroutine routine;
    private string output, status = "Ready";
    private readonly List<Behaviour> suspended = new List<Behaviour>();
    private readonly List<Fragment> fragments = new List<Fragment>();
    private readonly List<double> times = new List<double>(131072);
    private readonly List<Result> results = new List<Result>();
    private readonly List<Metric> metrics = new List<Metric>();
    private readonly StringBuilder rows = new StringBuilder("repeat,condition,phase,seconds,frames,mean_ms,p95_ms,lost_focus_frames,registered_start,registered_end,awake_start,awake_end,retired,retired_in_frustum,out_of_bounds_retired,physics_ms_per_frame,physics_ms_per_call,retirement_ms_per_frame\n");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int Capacity = 131072;
    private enum Mode { Off, LifetimeOnly, LifetimeAndOutsideView }
    private sealed class Result
    {
        public int Repeat, Frames, Lost, StartCount, EndCount, StartAwake, EndAwake;
        public Mode Mode;
        public string Phase;
        public double Seconds, Mean, P95, Physics = double.NaN, PhysicsCall = double.NaN, Retirement = double.NaN;
        public long Retired, Visible, Fallen;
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
            repeats = quickComparison ? 2 : 3;
            manager=GetComponent<FragmentManager>(); policy=GetComponent<FragmentVisibilityPolicy>();
            retirement=GetComponent<FragmentDecorativeRetirement>(); cleanup=GetComponent<FragmentOutOfBoundsCleanup>();
            if (!Debug.isDebugBuild || layout==null || viewCamera==null || manager==null || policy==null || retirement==null || cleanup==null ||
                !manager.isActiveAndEnabled || !viewCamera.isActiveAndEnabled || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured ||
                gameObject.scene.path!=FragmentTestLayoutLoader.TestScene || layout.sourceScene!=FragmentTestLayoutLoader.TestScene ||
                layout.items==null || layout.items.Length==0 || repeats<1 || repeats>5 || Time.timeScale!=1 ||
                !retirement.IsConfigured || retirement.ViewCamera!=viewCamera || retirement.Lifetime<2 || retirement.Lifetime>120)
                throw new InvalidOperationException("Check Development Build, test scene, layout, active camera/manager/cleanup and authorized retirement lifetime 2..120s.");
            if (Profiler.enabled || Profiler.enableBinaryLog) throw new InvalidOperationException("Disable Autoconnect Profiler / external Profiler for this comparison.");
            oldPolicy=policy.enabled; oldRetirement=retirement.enabled; oldMode=retirement.Mode; oldAudit=retirement.AuditView; oldLifetime=retirement.Lifetime;
            oldPosition=viewCamera.transform.position; oldRotation=viewCamera.transform.rotation;
            oldBackground=Application.runInBackground; oldGravity=Physics.gravity; fixedStep=Time.fixedDeltaTime;
            ownsState=true; running=true; Application.runInBackground=true;
            foreach(var b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if(b.gameObject.scene!=gameObject.scene || !b.enabled) continue;
                if(b is FragmentLayoutBenchmark || b is FragmentRetirementBuildTest || b is FractureProjectileTestLauncher ||
                    b is FragmentProjectileReplay || b is FragmentTestFlyCamera || b is FractureTestTrigger || b.GetType().Name=="FragmentBuildDiagnostics")
                { suspended.Add(b); b.enabled=false; }
            }
            retirement.enabled=false; policy.enabled=false; policy.RestoreAndReset(); retirement.AuditView=true;
            if (quickComparison) retirement.SetBenchmarkLifetime(10);
            loader=GetComponent<FragmentTestLayoutLoader>(); if(loader==null)loader=gameObject.AddComponent<FragmentTestLayoutLoader>();
            output=Path.Combine(Application.persistentDataPath,"FragmentRetirementBenchmarks",DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"settings.json"),JsonUtility.ToJson(retirement,true));
            File.WriteAllText(Path.Combine(output,"environment.txt"),$"Preset={(quickComparison ? "QuickScreening" : "FinalMeasurement")}\nOriginalLifetime={oldLifetime.ToString(Inv)}\nEffectiveLifetime={retirement.Lifetime.ToString(Inv)}\nUnity={Application.unityVersion}\nLayout={layout.name}\nFragments={layout.items.Length}\nRepeats={repeats}\nCPU={SystemInfo.processorType}\nGPU={SystemInfo.graphicsDeviceName}\nResolution={Screen.width}x{Screen.height}\nVSync={QualitySettings.vSyncCount}\nTargetFPS={Application.targetFrameRate}\nFixedDeltaTime={fixedStep.ToString(Inv)}\n");
            File.WriteAllText(Path.Combine(output,"README.txt"),"Three conditions: Unity default (Off), lifetime-only retirement, lifetime + outside-view retirement. All use same saved layout, lifetime and work budgets. Order rotates each repeat.\nEach run: restore + 3s warmup; PreExpiry facing for lifetime; Quick: FacingExpiry 3s and Return 5s, 10s lifetime, 2 repeats. Final: FacingExpiry 5s and Return 10s, configured lifetime, 3 repeats. Away duration uses the same conservative budget drain formula in both. Quick results are screening only and must not be combined with final results.\nHUD and disk writes occur outside measured phase intervals. Full phase results include lifecycle transitions, not only the empty-scene steady state. No raw Profiler required.\nRecorder totals may differ slightly at frame boundaries. Missing markers are NA, never zero; Off retirement is intentionally zero. Frustum retirement audit adds small diagnostic cost and is not pixel visibility (occlusion/shadows excluded).\nLifetime-only is a budgeted simple baseline, not an optimized timer queue. Sleeping/contact state is not perfectly deterministic after restoration. Retired objects are now destroyed through a per-frame budget; saved layout meshes are shared assets and remain loaded. This version is not the earlier inactive-only implementation. Phase mean and whole-scenario time-weighted mean are not FPS.\n");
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
            if(!loader.RestoreLayout(layout,manager,policy,viewCamera,false,out var error))throw new InvalidOperationException(error);
            yield return null;
            if(repeat==0 && order==0) FrameLayout();
            viewCamera.transform.SetPositionAndRotation(fixedPosition,Quaternion.identity);
            SetStatus($"{(quickComparison ? "QUICK" : "FINAL")} | Run {repeat*3+order+1}/{repeats*3} | {mode} | warmup");
            double until=Time.realtimeSinceStartupAsDouble+3;
            while(Time.realtimeSinceStartupAsDouble<until) yield return null;
            retirement.SetBenchmarkMode(mode==Mode.LifetimeOnly ? FragmentDecorativeRetirement.RetirementMode.LifetimeOnly : FragmentDecorativeRetirement.RetirementMode.LifetimeAndOutsideView);
            retirement.enabled=mode!=Mode.Off;
            // Same away duration for all conditions; allows the configured bounded retirement budget to drain.
            double away=Math.Max(25,retirement.OutsideDelay+retirement.Interval*(Math.Ceiling((double)layout.items.Length/retirement.CheckBudget)*2+Math.Ceiling((double)layout.items.Length/retirement.RetirementBudget))+5);
            string[] phases={"PreExpiry","FacingExpiry","Away","Return"};
            double[] durations={retirement.Lifetime,quickComparison ? 3 : 5,away,quickComparison ? 5 : 10};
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
            var permission=f.GetComponent<FragmentDormancyPermission>(); var explicitPermission=f.GetComponent<FragmentRetirementPermission>(); if(explicitPermission!=null ? explicitPermission.IsAllowed : permission!=null && permission.IsAllowed)allowed++;
        }
        if(allowed==0)throw new InvalidOperationException("No decorative permissions in saved layout.");
        if(viewCamera.orthographic)throw new InvalidOperationException("Use the test perspective camera.");
        float vertical=viewCamera.fieldOfView*Mathf.Deg2Rad*.5f;
        float horizontal=Mathf.Atan(Mathf.Tan(vertical)*viewCamera.aspect);
        float radius=bounds.extents.magnitude;
        float distance=radius/Mathf.Sin(Mathf.Min(vertical,horizontal)) + viewCamera.nearClipPlane + 2;
        if(distance+radius>=viewCamera.farClipPlane)throw new InvalidOperationException("Camera far clip cannot frame the saved layout.");
        fixedPosition=bounds.center+Vector3.back*distance;
        File.AppendAllText(Path.Combine(output,"environment.txt"),$"Eligible={allowed}\nCameraPosition={fixedPosition}\nFraming=All initial fragment bounds fit perspective frustum; moving fragments may leave it.\n");
    }
    private IEnumerator Measure(int repeat,Mode mode,string phase,double duration,Quaternion rotation)
    {
        var start=manager.CaptureSnapshot();
        var r=new Result{Repeat=repeat,Mode=mode,Phase=phase,StartCount=start.Registered,StartAwake=start.Awake};
        long retired=retirement.TotalRetired,visible=retirement.TotalRetiredInFrustum,fallen=cleanup.TotalRetired;
        times.Clear(); DisposeMetrics();
        metrics.Add(new Metric("Physics.Simulate",ProfilerCategory.Physics));
        metrics.Add(new Metric("Fragments.Retirement.Tick",ProfilerCategory.Scripts));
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
                if(policy.enabled || retirement.enabled!=(mode!=Mode.Off) || Time.timeScale!=1 || Time.fixedDeltaTime!=fixedStep || Physics.gravity!=oldGravity ||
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
            else { if(mode==Mode.Off && calls>0)throw new InvalidOperationException("Retirement ran during Off baseline."); r.Retirement=mode==Mode.Off ? 0 : ms/r.Frames; }
        }
        DisposeMetrics(); measuring=false;
        double sum=0;foreach(double t in times)sum+=t;
        r.Mean=sum/r.Frames;times.Sort();r.P95=times[(int)((times.Count-1)*.95)];
        var end=manager.CaptureSnapshot(); r.EndCount=end.Registered;r.EndAwake=end.Awake;
        r.Retired=retirement.TotalRetired-retired;r.Visible=retirement.TotalRetiredInFrustum-visible;r.Fallen=cleanup.TotalRetired-fallen;
        if(r.StartCount-r.EndCount!=r.Retired+r.Fallen)throw new InvalidOperationException("Fragment count accounting changed unexpectedly.");
        results.Add(r);
        rows.AppendLine(string.Join(",",r.Repeat,r.Mode,r.Phase,N(r.Seconds),r.Frames,N(r.Mean),N(r.P95),r.Lost,r.StartCount,r.EndCount,r.StartAwake,r.EndAwake,r.Retired,r.Visible,r.Fallen,N(r.Physics),N(r.PhysicsCall),N(r.Retirement)));
        File.WriteAllText(Path.Combine(output,"phases.csv"),rows.ToString());
    }
    private static string N(double value) => double.IsNaN(value)||double.IsInfinity(value) ? "NA" : value.ToString("F6",Inv);
    private void WriteSummary()
    {
        var report=new StringBuilder("장식 파편 회수 자동 비교\n\n");
        report.AppendLine(quickComparison
            ? "빠른 탐색 결과: 수명 10초·2회 반복. 최종 성능 입증용이 아니며 실제 수명 설정의 결과와 합산하지 마세요."
            : $"최종 측정: 실제 설정 수명 {oldLifetime}초·3회 반복.");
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
        report.AppendLine("시야 내 회수는 카메라 프러스텀 교차 기준이며 실제 픽셀 가시성/그림자 판정은 아닙니다. 시간만으로 회수는 표시 중 소실을 허용하는 단순 비교군입니다.");
        if(!valid)report.AppendLine("판정 보류: 포커스 이탈 또는 유효하지 않은 값이 있습니다. 성능 개선 근거로 사용하지 마세요.");
        else
        {
            for(int i=0;i<2;i++)report.AppendLine($"{(Mode)(i+1)}: 평균 변화 {N(changes[i]/repeats)}%, 개선 반복 {wins[i]}/{repeats}, 시야 내 회수 합계 {visible[i]}.");
            if(!quickComparison && repeats>=3 && wins[1]==repeats && changes[1]/repeats<=-3 && visible[1]==0)
                report.AppendLine("후보: 시간+시야 회수. 모든 반복에서 감소했고 평균 3% 이상 감소했습니다. 이 시나리오에 한정한 경험적 기준이며 통계적 유의성/다른 장면의 성능을 보장하지 않습니다.");
            else if(quickComparison) report.AppendLine("빠른 탐색에서는 채택을 확정하지 않습니다. 반복별 방향·시야 내 소실·관리 비용을 확인하고 유망한 조건만 최종 설정으로 검증하세요.");
            else report.AppendLine("시간+시야 방식의 채택 근거가 충분하지 않습니다. 자동으로 최적화 성공 판정을 내리지 않으며 OFF 유지 또는 단순 시간 회수의 품질 절충을 검토하세요.");
            if(wins[0]==repeats && changes[0]<changes[1])report.AppendLine("단순 시간 회수가 더 낮은 평균 변화율을 보였습니다. 화면 내 소실을 허용할 수 있다면 복잡한 시야 관리보다 단순 방식을 우선 검토하세요.");
        }
        report.AppendLine("\n주의: 수명/시야 관리에 따른 장면 내용 차이가 포함된 게임 규칙의 비교입니다. Unity 물리 엔진보다 우수한 알고리즘이라는 증거가 아닙니다. 오브젝트 메모리 해제 효과도 측정하지 않았습니다.");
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
        Debug.Log("[RetirementSuite] "+text,this);
    }
    private void DisposeMetrics(){foreach(var metric in metrics)metric.Dispose();metrics.Clear();}
    private void Fail(Exception ex){Debug.LogException(ex,this);Finish("FAILED: "+ex.Message);}
    private void Finish(string text)
    {
        measuring=running=false;routine=null;DisposeMetrics();status=text;
        if(ownsState)
        {
            ownsState=false;
            if(retirement!=null){retirement.enabled=false;retirement.SetBenchmarkMode(oldMode);retirement.SetBenchmarkLifetime(oldLifetime);retirement.AuditView=oldAudit;retirement.enabled=oldRetirement;}
            if(policy!=null)policy.enabled=oldPolicy;
            if(viewCamera!=null)viewCamera.transform.SetPositionAndRotation(oldPosition,oldRotation);
            Application.runInBackground=oldBackground;
            foreach(var b in suspended)if(b!=null)b.enabled=true;suspended.Clear();
        }
        if(!string.IsNullOrEmpty(output))
        {
            try{File.WriteAllText(Path.Combine(output,"status.txt"),text);}catch(Exception ex){Debug.LogWarning(ex.Message);}
            Debug.Log("[RetirementSuite] "+text+"\n"+output,this);
        }
    }
    private void OnGUI()
    {
        if(measuring)return;
        GUI.Box(new Rect(12,12,800,150),"Retirement automatic comparison");
        GUI.Label(new Rect(24,40,770,65),status+"\n"+output);
        if(!running && !string.IsNullOrEmpty(output) && GUI.Button(new Rect(24,115,180,30),"Copy result folder"))GUIUtility.systemCopyBuffer=output;
    }
    private void OnDisable(){if(routine!=null)StopCoroutine(routine);if(ownsState)Finish("CANCELLED");}
}

