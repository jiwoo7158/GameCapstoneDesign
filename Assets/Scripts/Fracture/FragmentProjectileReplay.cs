using System;
using System.Collections;
using Capstone.Fragments;
using Unity.Profiling;
using UnityEngine;

/// <summary>Replays saved inputs once per Play session. Does not reset fractured meshes.</summary>
[DisallowMultipleComponent]
public sealed class FragmentProjectileReplay : MonoBehaviour
{
    [Serializable]
    public struct Shot
    {
        public Vector3 position;
        public Vector3 eulerAngles;
    }

    [SerializeField] private FractureProjectileTestLauncher launcher;
    [SerializeField] private FragmentManager manager;
    [SerializeField] private FragmentVisibilityPolicy policy;
    [SerializeField] private bool policyOn = true;
    [SerializeField] private Shot[] shots = Array.Empty<Shot>();
    [SerializeField, Min(0.1f)] private float shotInterval = 1f;
    [SerializeField, Min(1f)] private float settleSeconds = 10f;
    [SerializeField] private Vector3 observationPosition;
    [SerializeField] private Vector3 observationEulerAngles;
    [SerializeField, Min(0.1f)] private float travelSeconds = 3f;
    [SerializeField, Min(1f)] private float observationWarmupSeconds = 5f;
    [SerializeField, Min(1f)] private float measureSeconds = 15f;
    [SerializeField, TextArea] private string status = "Ready: start a fresh Play session for each OFF/ON run.";

    private static readonly ProfilerMarker MeasurementMarker = new ProfilerMarker("Fragments.Replay.MeasurementFrame");
    private Coroutine routine;
    private bool used, ownsState, originalLauncherEnabled, originalPolicyEnabled, measuring;
    private Vector3 originalPosition;
    private Quaternion originalRotation;
    public bool IsRunning => ownsState;
    public string Status => status;

    public void Configure(FractureProjectileTestLauncher source, FragmentManager registry, FragmentVisibilityPolicy visibility)
    {
        if (Application.isPlaying) throw new InvalidOperationException("Configure outside Play mode.");
        launcher = source;
        manager = registry;
        policy = visibility;
        Shot pose = new Shot { position = source.transform.position, eulerAngles = source.transform.eulerAngles };
        shots = new[] { pose, pose, pose };
        observationPosition = source.transform.position - source.transform.forward * 15f;
        observationEulerAngles = (source.transform.rotation * Quaternion.Euler(0f, 180f, 0f)).eulerAngles;
    }

    [ContextMenu("Replay/Run Once")]
    public void RunOnce()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || ownsState) return;
        if (used || launcher == null || manager == null || policy == null ||
            !launcher.isActiveAndEnabled || !launcher.CanFire || !manager.isActiveAndEnabled ||
            !policy.gameObject.activeInHierarchy || manager.RegisteredCount != 0 ||
            launcher.gameObject.scene != gameObject.scene || manager.gameObject.scene != gameObject.scene ||
            policy.gameObject.scene != gameObject.scene || shots == null || shots.Length == 0 ||
            Time.timeScale != 1f || !ValidSettings())
        {
            Debug.LogWarning("[FragmentReplay] Start a fresh Play session with zero fragments, timeScale=1, valid references, shots and timings.", this);
            return;
        }
        originalPosition = launcher.transform.position;
        originalRotation = launcher.transform.rotation;
        originalLauncherEnabled = launcher.enabled;
        originalPolicyEnabled = policy.enabled;
        used = ownsState = true;
        launcher.enabled = false;
        policy.enabled = policyOn;
        routine = StartCoroutine(Replay());
    }

    private bool ValidSettings()
    {
        if (!Positive(shotInterval) || !Positive(settleSeconds) || !Positive(travelSeconds) ||
            !Positive(observationWarmupSeconds) || !Positive(measureSeconds) ||
            !Finite(observationPosition) || !Finite(observationEulerAngles)) return false;
        foreach (Shot shot in shots)
            if (!Finite(shot.position) || !Finite(shot.eulerAngles)) return false;
        return true;
    }
    private static bool Positive(float n) => n > 0f && !float.IsInfinity(n);
    private static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
        !float.IsNaN(v.y) && !float.IsInfinity(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.z);

    private IEnumerator Replay()
    {
        try
        {
            Phase("Firing");
            foreach (Shot shot in shots)
            {
                yield return new WaitForFixedUpdate();
                launcher.transform.SetPositionAndRotation(shot.position, Quaternion.Euler(shot.eulerAngles));
                launcher.FireAt(shot.position, Quaternion.Euler(shot.eulerAngles));
                yield return new WaitForSeconds(shotInterval);
            }
            Phase("Settling");
            yield return new WaitForSeconds(settleSeconds);
            if (manager.RegisteredCount == 0)
            {
                Phase("INVALID: no registered fragments; adjust saved shot poses");
                yield break;
            }
            Phase("Moving away");
            yield return MoveCamera(observationPosition, Quaternion.Euler(observationEulerAngles));
            Phase("Observation warmup");
            yield return new WaitForSeconds(observationWarmupSeconds);
            Phase("MEASURE BEGIN");
            measuring = true;
            yield return new WaitForSeconds(measureSeconds);
            measuring = false;
            Phase("MEASURE END");
            if (policyOn) policy.CaptureStatus();
            Phase("Returning");
            yield return MoveCamera(originalPosition, originalRotation);
            yield return new WaitForSeconds(observationWarmupSeconds);
            Phase("Complete; restart Play for the next run");
            if (policyOn) policy.CaptureStatus();
        }
        finally { Restore(); routine = null; }
    }

    private IEnumerator MoveCamera(Vector3 destination, Quaternion rotation)
    {
        Vector3 start = launcher.transform.position;
        Quaternion startRotation = launcher.transform.rotation;
        for (float elapsed = 0f; elapsed < travelSeconds; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / travelSeconds);
            launcher.transform.SetPositionAndRotation(Vector3.Lerp(start, destination, t), Quaternion.Slerp(startRotation, rotation, t));
            yield return null;
        }
        launcher.transform.SetPositionAndRotation(destination, rotation);
    }

    private void Update()
    {
        if (!ownsState) return;
        if (launcher == null || manager == null || policy == null || !manager.isActiveAndEnabled ||
            !launcher.gameObject.activeInHierarchy || !policy.gameObject.activeInHierarchy ||
            policy.enabled != policyOn || launcher.enabled || Time.timeScale != 1f)
        { StopReplay(); return; }
        if (measuring) { using (MeasurementMarker.Auto()) { } }
    }

    private void Phase(string phase)
    {
        status = $"{phase}; Policy={(policyOn ? "ON" : "OFF")}; Registered={manager.RegisteredCount}; Hidden={policy.HiddenCount}; Inactive={policy.InactiveCount}; Frame={Time.frameCount}";
        Debug.Log("[FragmentReplay] " + status, this);
    }

    [ContextMenu("Replay/Stop And Restore Controls")]
    public void StopReplay()
    {
        if (!ownsState) return;
        status = "Aborted; restart Play for a valid run.";
        if (routine != null) StopCoroutine(routine);
        routine = null;
        Restore();
    }
    private void Restore()
    {
        measuring = false;
        if (!ownsState) return;
        ownsState = false;
        if (launcher != null)
        {
            launcher.transform.SetPositionAndRotation(originalPosition, originalRotation);
            launcher.enabled = originalLauncherEnabled;
        }
        if (policy != null) policy.enabled = originalPolicyEnabled;
    }
    private void OnDisable() => StopReplay();
}
