using System;
using System.IO;
using System.Globalization;
using Capstone.Fragments;
using UnityEngine;

// Functional smoke test only: periodic diagnostics/HUD are not a performance benchmark.
[DisallowMultipleComponent]
public sealed class FragmentRetirementBuildTest : MonoBehaviour
{
    [SerializeField] private FragmentTestLayout layout;
    [SerializeField] private Camera viewCamera;
    private FragmentManager manager;
    private FragmentVisibilityPolicy policy;
    private FragmentDecorativeRetirement retirement;
    private FragmentTestLayoutLoader loader;
    private string directory, status = "Not started", hud = "";
    private bool running;
    private double started, nextSample;
    private int resetCount;
    private long retiredBaseline;
    private Vector3 layoutCenter;
    private GUIStyle style;
    private void Start()
    {
        if (Application.isEditor) { enabled = false; return; }
        try
        {
            if (!Debug.isDebugBuild) throw new InvalidOperationException("Development Build required.");
            if (gameObject.scene.path != FragmentTestLayoutLoader.TestScene || layout == null || layout.items == null || layout.items.Length == 0 || viewCamera == null)
                throw new InvalidOperationException("Test scene, saved layout and camera are required.");
            manager = GetComponent<FragmentManager>(); policy = GetComponent<FragmentVisibilityPolicy>();
            retirement = GetComponent<FragmentDecorativeRetirement>();
            if (manager == null || policy == null || retirement == null || !manager.isActiveAndEnabled)
                throw new InvalidOperationException("Missing active manager / policy / retirement component.");
            var benchmark = GetComponent<FragmentLayoutBenchmark>();
            if (benchmark != null && benchmark.IsRunning) throw new InvalidOperationException("Another benchmark is running.");
            if (benchmark != null) benchmark.enabled = false;
            loader = GetComponent<FragmentTestLayoutLoader>();
            if (loader == null) loader = gameObject.AddComponent<FragmentTestLayoutLoader>();
            directory = Path.Combine(Application.persistentDataPath,"FragmentRetirementTests",DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"retirement-settings.json"),JsonUtility.ToJson(retirement,true));
            File.WriteAllText(Path.Combine(directory,"samples.csv"),"reset,elapsed_seconds,focused,registered,awake,sleeping,inactive,retired,checked_last_tick,retired_last_tick\n");
            File.WriteAllText(Path.Combine(directory,"README.txt"),$"Development functional test; Unity={Application.unityVersion}; Layout={layout.name}; SavedFragments={layout.items.Length}\nHUD, logging and manual camera movement are enabled: do not use this CSV as a performance benchmark.\nRetired objects are queued for budgeted destruction; saved layout meshes remain shared assets. Camera buttons change direction, not distance. Reset restores the saved fragment layout and restarts lifetime tracking.\n");
            ResetLayout(); running = true;
        }
        catch (Exception ex) { Fail(ex); }
    }
    private void ResetLayout()
    {
        retirement.enabled = false;
        policy.enabled = false; policy.RestoreAndReset();
        if (!loader.RestoreLayout(layout,manager,policy,viewCamera,true,out var error)) throw new InvalidOperationException(error);
        if (!retirement.IsConfigured) throw new InvalidOperationException("Retirement configuration invalid.");
        // Ignore already-retired out-of-bounds layout entries when choosing a look target.
        var bounds = new Bounds(); bool found = false;
        int permissions = 0;
        var fragments = new System.Collections.Generic.List<Fragment>(); manager.CopyFragmentsTo(fragments);
        foreach (var f in fragments)
        {
            if (!found) { bounds = new Bounds(f.transform.position,Vector3.zero); found = true; }
            if (f.MeshRenderer != null) bounds.Encapsulate(f.MeshRenderer.bounds);
            var permission = f.GetComponent<FragmentDormancyPermission>();
            var explicitPermission = f.GetComponent<FragmentRetirementPermission>();
            if (explicitPermission != null ? explicitPermission.IsAllowed : permission != null && permission.IsAllowed) permissions++;
        }
        layoutCenter = found ? bounds.center : viewCamera.transform.position + viewCamera.transform.forward;
        retirement.enabled = true;
        started = Time.timeAsDouble; nextSample = 0; resetCount++; retiredBaseline = retirement.TotalRetired;
        status = $"RUNNING | Eligible permission: {permissions}/{manager.RegisteredCount}";
        File.WriteAllText(Path.Combine(directory,"status.txt"),status);
        Log("RESET " + status); retirement.CaptureStatus();
    }
    private void Update()
    {
        if (!running || Time.unscaledTimeAsDouble < nextSample) return;
        nextSample = Time.unscaledTimeAsDouble + 1;
        try
        {
            var s = manager.CaptureSnapshot(); double elapsed = Time.timeAsDouble-started;
            long retired = retirement.TotalRetired-retiredBaseline;
            hud = $"RETIREMENT DEVELOPMENT TEST\n{status}\nElapsed: {elapsed:F1}s | Registered: {s.Registered} | Retired: {retired}\nAwake: {s.Awake} | Sleeping: {s.Sleeping} | Inactive: {s.Inactive}\nDefault: lifetime 30s + outside view 2s. Budgeting can delay cleanup.\n{directory}";
            string line = string.Join(",",resetCount.ToString(),elapsed.ToString("F3",CultureInfo.InvariantCulture),Application.isFocused ? "1" : "0",s.Registered.ToString(),s.Awake.ToString(),s.Sleeping.ToString(),s.Inactive.ToString(),retired.ToString(),retirement.LastChecked.ToString(),retirement.LastRetired.ToString());
            File.AppendAllText(Path.Combine(directory,"samples.csv"),line+"\n");
        }
        catch(Exception ex) { Fail(ex); }
    }
    private void Log(string text)
    {
        Debug.Log("[RetirementBuildTest] " + text + "\n" + directory,this);
        File.AppendAllText(Path.Combine(directory,"events.log"),DateTime.UtcNow.ToString("O")+" "+text+"\n");
    }
    private void Fail(Exception ex)
    {
        running = false; status = "FAILED: " + ex.Message; hud = status;
        if (retirement != null) retirement.enabled = false;
        if (!string.IsNullOrEmpty(directory))
            try { File.WriteAllText(Path.Combine(directory,"status.txt"),status); } catch (IOException) { }
        Debug.LogException(ex,this);
    }
    private void Look(bool away)
    {
        Vector3 direction = layoutCenter-viewCamera.transform.position;
        if (direction.sqrMagnitude < .001f) direction = Vector3.forward;
        viewCamera.transform.rotation = Quaternion.LookRotation(away ? -direction : direction);
        Log(away ? "LOOK_AWAY" : "LOOK_AT_LAYOUT");
    }
    private void OnGUI()
    {
        if (style == null) style = new GUIStyle(GUI.skin.label){fontSize=16,wordWrap=true};
        float width = Mathf.Min(850,Screen.width-24);
        GUI.Box(new Rect(12,12,width,285),GUIContent.none);
        GUI.Label(new Rect(24,22,width-24,205),hud,style);
        GUI.enabled = running;
        try
        {
            if(GUI.Button(new Rect(24,235,130,34),"Look at fragments")) Look(false);
            if(GUI.Button(new Rect(160,235,100,34),"Look away")) Look(true);
            if(GUI.Button(new Rect(266,235,130,34),"Reset layout")) ResetLayout();
            if(GUI.Button(new Rect(402,235,110,34),"Capture log")) { retirement.CaptureStatus(); Log(manager.CaptureSnapshot().ToString()); }
            if(GUI.Button(new Rect(518,235,140,34),"Copy result folder")) GUIUtility.systemCopyBuffer=directory;
        }
        catch(Exception ex) { Fail(ex); }
        GUI.enabled = true;
    }
    private void OnDisable() { running = false; }
}
