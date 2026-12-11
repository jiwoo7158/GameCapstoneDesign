using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Capstone.Fragments;

public static class FragmentRetirementSetup
{

    public static void ConfigureConditionalGameplay()
    {
        ConfigureGameplay();
        FragmentTestLayoutWindow.FindContext(out var manager, out _, out _);
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        Undo.RecordObject(retirement, "Enable conditional retirement");
        var settings = new SerializedObject(retirement);
        settings.FindProperty("mode").enumValueIndex = 2;
        settings.ApplyModifiedProperties();
        Selection.activeGameObject = manager.gameObject;
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        Debug.Log("[FragmentRetirement] Conditional mode selected. Assign Player Target explicitly (camera is not assumed to be the player). Tune distance/speed thresholds; save scene. Old saved Dormancy layouts require explicit Legacy Test Fallback. Existing benchmarks still compare the original modes only.");
    }

    public static void ConfigureGameplay()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before applying gameplay settings.");
        FragmentTestLayoutWindow.FindContext(out var manager, out var policy, out var camera);
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        if (retirement == null || camera == null) throw new InvalidOperationException("Retirement component and camera are required.");
        foreach (var behaviour in manager.GetComponents<MonoBehaviour>())
            if (behaviour is FragmentLayoutBenchmark || behaviour is FragmentRetirementBenchmark || behaviour is FragmentRetirementBuildTest)
            { Undo.RecordObject(behaviour,"Disable test runner"); behaviour.enabled=false; }
        Undo.RecordObject(policy,"Disable reversible policy for retirement gameplay"); policy.enabled=false;
        Undo.RecordObject(retirement,"Configure gameplay retirement");
        var settings = new SerializedObject(retirement);
        settings.FindProperty("retireDormancyPermittedFragments").boolValue=false;
        settings.FindProperty("mode").enumValueIndex=1;
        settings.FindProperty("lifetimeSeconds").floatValue=30;
        settings.FindProperty("outsideViewSeconds").floatValue=2;
        settings.FindProperty("viewCamera").objectReferenceValue=camera;
        settings.ApplyModifiedProperties(); retirement.enabled=true;
        foreach(var replay in UnityEngine.Object.FindObjectsByType<FragmentProjectileReplay>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            if(replay.gameObject.scene==manager.gameObject.scene){Undo.RecordObject(replay,"Disable test replay"); replay.enabled=false;}
        int bridges=0;
        foreach(var bridge in UnityEngine.Object.FindObjectsByType<FragmentRegistrationBridge>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            if(bridge.gameObject.scene!=manager.gameObject.scene || bridge.Manager!=manager)continue;
            // Only migrate already-designated decorative sources. Never opt in every character blindly.
            if(!bridge.AllowGeneratedDormancyForTesting)continue;
            Undo.RecordObject(bridge,"Migrate decorative retirement consent");
            var source=new SerializedObject(bridge);
            source.FindProperty("allowGeneratedRetirement").boolValue=true;
            source.FindProperty("allowGeneratedDormancyForTesting").boolValue=false;
            source.ApplyModifiedProperties();bridges++;
        }
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        Debug.Log($"[FragmentRetirement] Gameplay configured. Migrated {bridges} explicitly decorative sources. Save scene. Test runners OFF; lifetime 30s; outside 2s. Unmarked/denied fragments are protected. Old saved test layouts require test mode, not gameplay mode.");
    }

    public static void ConfigureSuite() => ConfigureSuite(true);

    public static void ConfigureFinalSuite() => ConfigureSuite(false);
    private static void ConfigureSuite(bool quick)
    {
        ConfigureBuild();
        FragmentTestLayoutWindow.FindContext(out var manager, out _, out var camera);
        var tester = manager.GetComponent<FragmentRetirementBuildTest>();
        var data = new SerializedObject(tester).FindProperty("layout").objectReferenceValue;
        Undo.RecordObject(tester,"Disable manual retirement test"); tester.enabled = false;
        var suite = manager.GetComponent<FragmentRetirementBenchmark>();
        if (suite == null) suite = Undo.AddComponent<FragmentRetirementBenchmark>(manager.gameObject);
        Undo.RecordObject(suite,"Configure automatic retirement comparison");
        var settings = new SerializedObject(suite);
        settings.FindProperty("layout").objectReferenceValue = data;
        settings.FindProperty("viewCamera").objectReferenceValue = camera;
        settings.FindProperty("quickComparison").boolValue = quick;
        settings.ApplyModifiedProperties(); suite.enabled = true;
        EditorUserBuildSettings.development = true;
        EditorUserBuildSettings.connectProfiler = false;
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        Debug.Log("[RetirementSuite] " + (quick ? "QUICK: 10s lifetime, 2 repeats (~4-5 min for 1004 fragments)." : "FINAL: configured lifetime, 3 repeats (~11-12 min at 30s / 1004 fragments).") + " Save scene and Build And Run (Development Build, Autoconnect Profiler OFF). No manual camera input needed. Summary and CSV are written automatically to FragmentRetirementBenchmarks.");
    }

    public static void ConfigureBuild()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
        FragmentTestLayoutWindow.FindContext(out var manager, out _, out var camera);
        var scenes = Array.FindAll(EditorBuildSettings.scenes, scene => scene.enabled);
        if (scenes.Length != 1 || scenes[0].path != FragmentTestLayoutLoader.TestScene)
            throw new InvalidOperationException("Build Profiles Scene List must contain only FragmentProjectileIntegrationTest. Check profile-specific overrides too.");
        var selected = Selection.activeObject as FragmentTestLayout;
        var benchmark = manager.GetComponent<FragmentLayoutBenchmark>();
        if (selected == null && benchmark != null)
            selected = new SerializedObject(benchmark).FindProperty("layout").objectReferenceValue as FragmentTestLayout;
        if (selected == null || selected.sourceScene != FragmentTestLayoutLoader.TestScene || selected.items == null || selected.items.Length == 0)
            throw new InvalidOperationException("Select a saved FragmentTestLayout asset in Project, then run this menu again.");
        Configure();
        var suite = manager.GetComponent<FragmentRetirementBenchmark>();
        if (suite != null) { Undo.RecordObject(suite,"Disable automatic retirement comparison"); suite.enabled = false; }
        var tester = manager.GetComponent<FragmentRetirementBuildTest>();
        if (tester == null) tester = Undo.AddComponent<FragmentRetirementBuildTest>(manager.gameObject);
        Undo.RecordObject(tester,"Configure retirement build test");
        var settings = new SerializedObject(tester);
        settings.FindProperty("layout").objectReferenceValue = selected;
        settings.FindProperty("viewCamera").objectReferenceValue = camera;
        settings.ApplyModifiedProperties(); tester.enabled = true;
        if (benchmark != null) { Undo.RecordObject(benchmark,"Disable old benchmark HUD"); benchmark.enabled = false; }
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        Debug.Log("[FragmentRetirement] Development test configured with " + selected.name + ". Save scene, enable Development Build, then Build And Run. Build restores layout automatically and displays retirement counts; results go to FragmentRetirementTests. Functional test only, not a performance benchmark.");
    }

    public static void Configure()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before configuring the retirement test.");
        FragmentTestLayoutWindow.FindContext(out var manager, out var policy, out var camera);
        if (camera == null) throw new InvalidOperationException("Assign the policy View Camera first.");
        Undo.SetCurrentGroupName("Configure decorative retirement test");
        var suite = manager.GetComponent<FragmentRetirementBenchmark>();
        if (suite != null) { Undo.RecordObject(suite,"Disable automatic comparison"); suite.enabled = false; }
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        if (retirement == null) retirement = Undo.AddComponent<FragmentDecorativeRetirement>(manager.gameObject);
        Undo.RecordObject(retirement, "Configure retirement");
        var settings = new SerializedObject(retirement);
        settings.FindProperty("manager").objectReferenceValue = manager;
        settings.FindProperty("policy").objectReferenceValue = policy;
        settings.FindProperty("viewCamera").objectReferenceValue = camera;
        settings.FindProperty("retireDormancyPermittedFragments").boolValue = true;
        settings.ApplyModifiedProperties(); retirement.enabled = true;
        Undo.RecordObject(policy, "Isolate retirement from Dormancy"); policy.enabled = false;
        var runner = manager.GetComponent<FragmentLayoutBenchmark>();
        if (runner != null)
        {
            var benchmark = new SerializedObject(runner);
            benchmark.FindProperty("runOnStart").boolValue = false;
            benchmark.ApplyModifiedProperties();
        }
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        Selection.activeGameObject = manager.gameObject;
        Debug.Log("[FragmentRetirement] Test configured. Save scene. In Fragment Layout Test choose current policy settings, then Play + restore. Default: 30s minimum lifetime + 2s outside the assigned camera, with bounded checks. Only Dormancy-permitted fragments can retire; no neighbour queries. Use Capture Retirement Status to inspect. Existing automatic benchmarks suspend this component.");
    }
}

[CustomEditor(typeof(FragmentDecorativeRetirement))]
public sealed class FragmentDecorativeRetirementEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var retirement = (FragmentDecorativeRetirement)target;
        EditorGUILayout.HelpBox("Enabled FragmentRetirementPermission is required in gameplay. Legacy Dormancy consent is accepted only when the test fallback is checked; explicit retirement denial always wins. Age starts when tracked and resets when this component is disabled/re-enabled. LifetimeOnly may remove visible fragments; LifetimeAndOutsideView protects the assigned camera only. Sampling and budgets can delay retirement. Terminal objects are queued for budgeted disposal; only explicitly owned generated meshes are destroyed. Shared assets remain; no neighbour/ground queries.", MessageType.Info);
        EditorGUILayout.LabelField("Configured", retirement.IsConfigured.ToString());
        EditorGUILayout.LabelField("Total Retired", retirement.TotalRetired.ToString());
        EditorGUILayout.LabelField("Normal / Aged Retired", retirement.TotalNormalRetired + " / " + retirement.TotalAgedRetired);
        EditorGUILayout.HelpBox("Aged Retirement applies only in Conditional mode with explicit Retirement permission. After max(Lifetime, Aged Retirement Seconds), motion/stability may be relaxed; view, outside delay and player distance remain required. This is not overlap detection or a guaranteed deletion deadline. Tracking resets when disabled/reconfigured.", MessageType.Info);
        EditorGUILayout.LabelField("Last Checked / Retired", retirement.LastChecked + " / " + retirement.LastRetired);
        EditorGUILayout.HelpBox("ConditionalRetirement requires Player Target and protects nearby/moving fragments. Distance uses renderer bounds. Stability is sampled; between-check movement is not observed. Thresholds are initial tuning values. Counters below cover only the LAST batch, not all registered fragments. Live Inspector edits restart tracking timers.", MessageType.Info);
        EditorGUILayout.LabelField("Runtime Status", retirement.RuntimeStatus);
        foreach (FragmentDecorativeRetirement.BlockReason reason in Enum.GetValues(typeof(FragmentDecorativeRetirement.BlockReason)))
            EditorGUILayout.LabelField(reason.ToString(), retirement.LastCount(reason).ToString());
        if (!string.IsNullOrEmpty(retirement.LastReleaseError)) EditorGUILayout.HelpBox(retirement.LastReleaseError, MessageType.Warning);
        if (GUILayout.Button("Capture Retirement Status")) retirement.CaptureStatus();
    }
}

