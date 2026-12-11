using System.Collections.Generic;
using Capstone.Fragments;
using Unity.Profiling;
using UnityEngine;

// Terminal map-exit cleanup, independent of visibility/Dormancy state.
// Released objects stay inactive until the scene/loader/pool explicitly disposes them.
[DisallowMultipleComponent]
[RequireComponent(typeof(FragmentManager))]
public sealed class FragmentOutOfBoundsCleanup : MonoBehaviour
{
    [SerializeField] private FragmentManager manager;
    [SerializeField] private FragmentVisibilityPolicy policy;
    [SerializeField, Tooltip("World Y below which registered fragments leave this map permanently.")]
    private float minimumWorldY = -50f;
    [SerializeField, Min(0.05f)] private float checkInterval = 0.25f;
    private readonly List<Fragment> buffer = new List<Fragment>(1024);
    private double nextCheck;
    private static readonly ProfilerMarker Marker = new ProfilerMarker("Fragments.OutOfBounds.Cleanup");
    public long TotalRetired { get; private set; }
    public float MinimumWorldY => minimumWorldY;
    public bool IsConfigured => manager != null && policy != null && manager.gameObject == gameObject &&
        policy.gameObject == gameObject && !float.IsNaN(minimumWorldY) && !float.IsInfinity(minimumWorldY);
    private void Reset() { manager = GetComponent<FragmentManager>(); policy = GetComponent<FragmentVisibilityPolicy>(); }
    private void Awake() { if (manager == null) manager = GetComponent<FragmentManager>(); if (policy == null) policy = GetComponent<FragmentVisibilityPolicy>(); }
    private void OnEnable() { nextCheck = 0; }
    public bool IsBelowBoundary(Vector3 position) => position.y < minimumWorldY;
    private void Update()
    {
        if (Time.unscaledTimeAsDouble < nextCheck) return;
        nextCheck = Time.unscaledTimeAsDouble + (float.IsNaN(checkInterval) || float.IsInfinity(checkInterval) ? 0.25f : Mathf.Max(0.05f, checkInterval));
        SweepNow();
    }
    public int SweepNow()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || !IsConfigured || !manager.isActiveAndEnabled) return 0;
        using (Marker.Auto())
        {
            nextCheck = Time.unscaledTimeAsDouble + (float.IsNaN(checkInterval) || float.IsInfinity(checkInterval) ? 0.25f : Mathf.Max(0.05f, checkInterval));
            int retired = 0;
            manager.CopyFragmentsTo(buffer);
            foreach (var fragment in buffer)
            {
                if (fragment == null || fragment.Owner != manager || !IsBelowBoundary(fragment.transform.position)) continue;
                // Map exit is an explicit terminal rule, independent of decorative permission.
                if (!policy.TryRetireFragment(fragment, true, out _)) continue;

                TotalRetired++; retired++;
            }
            buffer.Clear();
            return retired;
        }
    }
    [ContextMenu("Capture Cleanup Status")]
    private void CaptureStatus() => Debug.Log($"[FragmentOutOfBounds] Enabled={isActiveAndEnabled}; Configured={IsConfigured}; MinimumWorldY={minimumWorldY}; TotalRetired={TotalRetired}; Registered={(manager == null ? 0 : manager.RegisteredCount)}", this);
}
