#if DEVELOPMENT_BUILD || UNITY_EDITOR
using Capstone.Fragments;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Development-only helper; attaches at runtime without editing the saved scene.
public sealed class FragmentBuildDiagnostics : MonoBehaviour
{
    private FragmentVisibilityPolicy policy;
    private FragmentManager manager;
    private bool showOverlay;
    private string readout = "";
    private float nextRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Subscribe()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }
    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "FragmentProjectileIntegrationTest") return;
        FragmentVisibilityPolicy found = null;
        foreach (var candidate in Object.FindObjectsByType<FragmentVisibilityPolicy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (candidate.gameObject.scene != scene) continue;
            if (found != null) { Debug.LogWarning("[BuildDiagnostics] Multiple policies; helper not attached."); return; }
            found = candidate;
        }
        if (found == null || !found.gameObject.activeInHierarchy || found.GetComponent<FragmentBuildDiagnostics>() != null) return;
        var retirement = found.GetComponent<FragmentDecorativeRetirement>();
        if (retirement != null && retirement.isActiveAndEnabled && !retirement.UsesLegacyTestPermission) return;
        var helper = found.gameObject.AddComponent<FragmentBuildDiagnostics>();
        helper.policy = found;
        helper.manager = found.GetComponent<FragmentManager>();
        Debug.Log("[BuildDiagnostics] F6: policy ON/OFF; F7: capture counts; F8: overlay. Overlay starts hidden. Wait for policy delays after enabling before recording.");
    }
    private void Update()
    {
        if (policy == null || manager == null) return;
#if ENABLE_INPUT_SYSTEM
        var keys = Keyboard.current;
        if (keys == null) return;
        bool toggle = keys.f6Key.wasPressedThisFrame;
        bool capture = keys.f7Key.wasPressedThisFrame;
        bool overlay = keys.f8Key.wasPressedThisFrame;
#else
        bool toggle = Input.GetKeyDown(KeyCode.F6);
        bool capture = Input.GetKeyDown(KeyCode.F7);
        bool overlay = Input.GetKeyDown(KeyCode.F8);
#endif
        if (toggle)
        {
            var replays = Object.FindObjectsByType<FragmentProjectileReplay>(FindObjectsSortMode.None);
            foreach (var replay in replays)
                if (replay.gameObject.scene == gameObject.scene && replay.IsRunning)
                { Debug.LogWarning("[BuildDiagnostics] Stop automatic replay before manual comparison."); return; }
            policy.enabled = !policy.enabled;
            Capture();
        }
        if (capture) { Capture(); policy.CaptureStatus(); }
        if (overlay) { showOverlay = !showOverlay; nextRefresh = 0f; }
        if (showOverlay && Time.unscaledTime >= nextRefresh)
        {
            readout = $"Policy {(policy.enabled ? "ON" : "OFF")} | Registered {manager.RegisteredCount} | Hidden {policy.HiddenCount} | Inactive {policy.InactiveCount}\nF6 toggle | F7 log | F8 hide (hide while measuring)\n{policy.Status}";
            nextRefresh = Time.unscaledTime + 0.5f;
        }
    }
    private void Capture()
    {
        Debug.Log($"[BuildDiagnostics] Frame={Time.frameCount}; Policy={(policy.enabled ? "ON" : "OFF")}; {manager.CaptureSnapshot()}; Hidden={policy.HiddenCount}; Inactive={policy.InactiveCount}; Status={policy.Status}", this);
    }
    private void OnGUI()
    {
        if (showOverlay) GUI.Box(new Rect(10, 10, 720, 85), readout);
    }
}
#endif

