using System.Collections.Generic;
using Capstone.Fragments;
using Unity.Profiling;
using UnityEngine;

// Terminal retirement is distinct from reversible Dormancy; lifecycle queues object disposal.
[DisallowMultipleComponent]
[RequireComponent(typeof(FragmentManager))]
public sealed class FragmentDecorativeRetirement : MonoBehaviour
{
    public enum RetirementMode { LifetimeOnly, LifetimeAndOutsideView, ConditionalRetirement }
    [SerializeField] private FragmentManager manager;
    [SerializeField] private FragmentVisibilityPolicy policy;
    [SerializeField] private Camera viewCamera;
    [SerializeField, Tooltip("LEGACY TEST ONLY: also accept Dormancy permission. Production uses FragmentRetirementPermission; leave this unchecked.")]
    private bool retireDormancyPermittedFragments;
    [SerializeField] private RetirementMode mode = RetirementMode.LifetimeAndOutsideView;
    [SerializeField, Min(0)] private float lifetimeSeconds = 30;
    [SerializeField, Min(0)] private float outsideViewSeconds = 2;
    [SerializeField, Min(0.05f)] private float checkInterval = 0.25f;
    [SerializeField, Min(1)] private int checksPerTick = 128;
    [SerializeField, Min(1)] private int retirementsPerTick = 16;
    [Header("Conditional Retirement Only")]
    [SerializeField, Tooltip("Explicit player reference, independent of the viewing camera.")] private Transform playerTarget;
    [SerializeField, Min(0)] private float minimumPlayerDistance = 8f;
    [SerializeField, Min(0)] private float maximumLinearSpeed = 0.1f;
    [SerializeField, Min(0)] private float maximumAngularSpeed = 0.2f;
    [SerializeField, Min(0)] private float stableSeconds = 2f;
    [Header("Aged Decorative Retirement · Conditional Mode Only")]
    [SerializeField, Tooltip("Explicit Retirement permission required. Relaxes only motion/stability after the age threshold; view and distance protections remain.")]
    private bool enableAgedRetirement = true;
    [SerializeField, Min(0), Tooltip("Seconds since this policy began tracking. Effective threshold is max(Lifetime, this value), not a hard deletion deadline.")]
    private float agedRetirementSeconds = 60f;
    public bool AgedRetirementEnabled => UsesConditions && enableAgedRetirement;
    public float AgedRetirementSeconds => agedRetirementSeconds;
    public void SetBenchmarkAgedRetirement(float seconds)
    {
        if (enabled || !Finite(seconds) || seconds < 0)
            throw new System.InvalidOperationException("Disable retirement and supply finite age >= 0.");
        agedRetirementSeconds = seconds;
    }
    public float EffectiveAgedRetirementSeconds => Mathf.Max(lifetimeSeconds, agedRetirementSeconds);
    public long TotalNormalRetired { get; private set; }
    public long TotalAgedRetired { get; private set; }
    public enum BlockReason { PermissionDenied, InvalidFragment, InView, LifetimeWaiting, OutsideWaiting, NearPlayer, Moving, StabilityWaiting, ReleaseFailed, Retired, AgedRetired }
    private readonly int[] lastReasons = new int[11];
    public int LastCount(BlockReason reason) => lastReasons[(int)reason];
    public string LastReleaseError { get; private set; }
    public string RuntimeStatus => !isActiveAndEnabled ? "Disabled" : !IsConfigured ? "Invalid references/settings (check camera and player target)" : !manager.isActiveAndEnabled ? "Manager disabled" : Time.timeScale <= 0 ? "Paused" : "Running (counts are last sampled batch)";
    private bool resetRequested;
    private void OnValidate() { resetRequested = true; }
    private void Count(BlockReason reason) { lastReasons[(int)reason]++; }
    private bool NeedsView => mode != RetirementMode.LifetimeOnly || AuditView;
    private bool UsesConditions => mode == RetirementMode.ConditionalRetirement;
    private sealed class Entry
    {
        public Fragment Fragment;
        public uint Version;
        public FragmentDormancyPermission Permission;
        public FragmentRetirementPermission RetirementPermission;
        public double Born, OutsideSince = -1, StableSince = -1;
        public ulong Seen;
    }
    private readonly List<Fragment> snapshot = new List<Fragment>(1024);
    private readonly List<Entry> entries = new List<Entry>(1024);
    private readonly Dictionary<int, Entry> lookup = new Dictionary<int, Entry>(1024);
    private readonly List<int> removed = new List<int>();
    private readonly Plane[] planes = new Plane[6];
    private ulong version, syncGeneration;
    private bool synchronized;
    private int cursor;
    private double nextCheck;
    public long TotalRetired { get; private set; }
    public long TotalRetiredInFrustum { get; private set; }
    public bool AuditView { get; set; }
    public bool UsesLegacyTestPermission => retireDormancyPermittedFragments;
    public Transform PlayerTarget => playerTarget;
    public float MinimumPlayerDistance => minimumPlayerDistance;
    public Camera ViewCamera => viewCamera;
    public RetirementMode Mode => mode;
    public float Lifetime => lifetimeSeconds;
    public float OutsideDelay => outsideViewSeconds;
    public float Interval => checkInterval;
    public int CheckBudget => checksPerTick;
    public int RetirementBudget => retirementsPerTick;
    public void SetBenchmarkLifetime(float seconds)
    {
        if (enabled || !Finite(seconds) || seconds < 2 || seconds > 120)
            throw new System.InvalidOperationException("Disable retirement and use lifetime 2..120s.");
        lifetimeSeconds = seconds;
    }
    public void SetBenchmarkMode(RetirementMode value)
    {
        if (enabled) throw new System.InvalidOperationException("Disable retirement before changing benchmark mode.");
        if (value < RetirementMode.LifetimeOnly || value > RetirementMode.ConditionalRetirement)
            throw new System.ArgumentOutOfRangeException(nameof(value));
        mode = value;
    }
    public int LastChecked { get; private set; }
    public int LastRetired { get; private set; }
    private static readonly ProfilerMarker TickMarker = new ProfilerMarker("Fragments.Retirement.Tick");
    private static readonly ProfilerMarker SyncMarker = new ProfilerMarker("Fragments.Retirement.RegistrySync");
    public bool IsConfigured => manager != null && policy != null && manager.gameObject == gameObject &&
        policy.gameObject == gameObject && Finite(lifetimeSeconds) && lifetimeSeconds >= 0 &&
        Finite(outsideViewSeconds) && outsideViewSeconds >= 0 && Finite(checkInterval) && checkInterval >= 0.05f &&
        checksPerTick > 0 && retirementsPerTick > 0 &&
        (!AgedRetirementEnabled || Finite(agedRetirementSeconds) && agedRetirementSeconds >= 0) &&
        mode >= RetirementMode.LifetimeOnly && mode <= RetirementMode.ConditionalRetirement &&
        (!NeedsView || viewCamera != null && viewCamera.isActiveAndEnabled && viewCamera.gameObject.scene == gameObject.scene) &&
        (!UsesConditions || playerTarget != null && playerTarget.gameObject.activeInHierarchy &&
            playerTarget.gameObject.scene == gameObject.scene &&
            Finite(minimumPlayerDistance) && minimumPlayerDistance >= 0 &&
            Finite(maximumLinearSpeed) && maximumLinearSpeed >= 0 &&
            Finite(maximumAngularSpeed) && maximumAngularSpeed >= 0 && Finite(stableSeconds) && stableSeconds >= 0);
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private void Reset() { manager = GetComponent<FragmentManager>(); policy = GetComponent<FragmentVisibilityPolicy>(); }
    private void Awake() { Reset(); }
    private void OnEnable() { ClearTracking(); }
    private void OnDisable() { ClearTracking(); }
    private void ClearTracking()
    {
        snapshot.Clear(); entries.Clear(); lookup.Clear(); removed.Clear();
        synchronized = false; cursor = 0; nextCheck = 0;
        resetRequested = false; LastChecked = LastRetired = 0; LastReleaseError = null;
        System.Array.Clear(lastReasons, 0, lastReasons.Length);
    }
    private void Update()
    {
        if (resetRequested) ClearTracking();
        if (!IsConfigured || !manager.isActiveAndEnabled || Time.timeScale <= 0)
        {
            // Invalid/pause gaps must not count as sampled stable or outside time.
            ClearTracking();
            return;
        }
        double now = Time.timeAsDouble; // Pause/slow motion follows gameplay time.
        if (now < nextCheck) return;
        nextCheck = now + checkInterval;
        using (TickMarker.Auto())
        {
            LastChecked = LastRetired = 0; LastReleaseError = null;
            System.Array.Clear(lastReasons, 0, lastReasons.Length);
            if (!synchronized || version != manager.RegistryVersion) SyncRegistry(now);
            if (entries.Count == 0) return;
            if (NeedsView) GeometryUtility.CalculateFrustumPlanes(viewCamera, planes);
            int count = Mathf.Min(checksPerTick, entries.Count);
            for (int i = 0; i < count && entries.Count > 0 && LastRetired < retirementsPerTick; i++)
            {
                if (cursor >= entries.Count) cursor = 0;
                Entry e = entries[cursor++]; LastChecked++;
                Fragment f = e.Fragment;
                if (f == null || f.Owner != manager || f.RegistrationVersion != e.Version ||
                    (!f.gameObject.activeInHierarchy && f.LifecycleState != FragmentLifecycleState.Dormant) || f.Body == null || f.Body.isKinematic || f.MeshRenderer == null)
                { e.StableSince = e.OutsideSince = -1; Count(BlockReason.InvalidFragment); continue; }
                // Observe newly attached explicit denial as well as permission changes.
                if (e.RetirementPermission == null) e.RetirementPermission = f.GetComponent<FragmentRetirementPermission>();
                if (retireDormancyPermittedFragments && e.Permission == null) e.Permission = f.GetComponent<FragmentDormancyPermission>();
                bool allowed = IsRetirementAllowed(e.RetirementPermission != null,
                    e.RetirementPermission != null && e.RetirementPermission.IsAllowed,
                    retireDormancyPermittedFragments, e.Permission != null && e.Permission.IsAllowed);
                if (!allowed) { e.Born = now; e.OutsideSince = e.StableSince = -1; Count(BlockReason.PermissionDenied); continue; }
                if (!policy.PrepareRetirement(f, out string restoreReason))
                { e.StableSince = e.OutsideSince = -1; LastReleaseError = restoreReason; Count(BlockReason.ReleaseFailed); continue; }
                Bounds bounds = policy.TryGetDormantBounds(f, out Bounds savedBounds) ? savedBounds : f.MeshRenderer.bounds;
                float linearSqr = f.Body.linearVelocity.sqrMagnitude;
                float angularSqr = f.Body.angularVelocity.sqrMagnitude;
                if (UsesConditions && (!Finite(linearSqr) || !Finite(angularSqr)))
                { e.StableSince = e.OutsideSince = -1; Count(BlockReason.InvalidFragment); continue; }
                bool lowMotion = !UsesConditions || MotionWithinLimits(linearSqr,
                    angularSqr, maximumLinearSpeed, maximumAngularSpeed);
                e.StableSince = AdvanceStability(now, e.StableSince, lowMotion);
                bool outside = mode == RetirementMode.LifetimeOnly || !GeometryUtility.TestPlanesAABB(planes, bounds);
                if (!outside) { e.OutsideSince = -1; Count(BlockReason.InView); continue; }
                if (e.OutsideSince < 0) e.OutsideSince = now;
                if (now - e.Born < lifetimeSeconds) { Count(BlockReason.LifetimeWaiting); continue; }
                double delay = mode == RetirementMode.LifetimeOnly ? 0 : outsideViewSeconds;
                if (!IsDue(now, e.Born, lifetimeSeconds, e.OutsideSince, delay)) { Count(BlockReason.OutsideWaiting); continue; }
                bool agedRetirement = false;
                if (UsesConditions)
                {
                    // Distance to nearest renderer bounds, not pivot; large nearby pieces stay protected.
                    float distanceSqr = bounds.SqrDistance(playerTarget.position);
                    if (!Finite(distanceSqr) || distanceSqr <= minimumPlayerDistance * minimumPlayerDistance)
                    { Count(BlockReason.NearPlayer); continue; }
                    bool stable = lowMotion && StableLongEnough(now, e.StableSince, stableSeconds);
                    // All permission, lifetime, outside dwell and distance gates above still apply.
                    // Legacy Dormancy consent alone never authorizes the relaxed motion path.
                    agedRetirement = !stable && CanUseAgeFallback(enableAgedRetirement,
                        e.RetirementPermission != null && e.RetirementPermission.IsAllowed,
                        now, e.Born, lifetimeSeconds, agedRetirementSeconds);
                    if (!agedRetirement)
                    {
                        if (!lowMotion) { Count(BlockReason.Moving); continue; }
                        if (!stable) { Count(BlockReason.StabilityWaiting); continue; }
                    }
                }
                // The lifecycle commits terminal retirement without waking a dormant object.
                bool inFrustum = AuditView && f.MeshRenderer != null && GeometryUtility.TestPlanesAABB(planes, bounds);
                ulong beforeRelease = manager.RegistryVersion;
                if (!policy.TryRetireFragment(f, false, out string error))
                { LastReleaseError = error; Count(BlockReason.ReleaseFailed); continue; }

                if (inFrustum) TotalRetiredInFrustum++;
                // Remove our own retired entry in O(1), without rebuilding the entire registry next tick.
                int index = cursor - 1;
                entries[index] = entries[entries.Count - 1]; entries.RemoveAt(entries.Count - 1);
                lookup.Remove(f.RuntimeId); cursor = index;
                if (version == beforeRelease && manager.RegistryVersion == unchecked(beforeRelease + 1))
                    version = manager.RegistryVersion;
                TotalRetired++; LastRetired++;
                if (agedRetirement) { TotalAgedRetired++; Count(BlockReason.AgedRetired); }
                else { TotalNormalRetired++; Count(BlockReason.Retired); }
            }
        }
    }
    internal static bool CanUseAgeFallback(bool enabled, bool explicitAllowed, double now, double born, float lifetime, float ageLimit) =>
        enabled && explicitAllowed && !double.IsNaN(now) && !double.IsInfinity(now) &&
        !double.IsNaN(born) && !double.IsInfinity(born) && Finite(lifetime) && Finite(ageLimit) &&
        lifetime >= 0 && ageLimit >= 0 && now >= born && now - born >= System.Math.Max(lifetime, ageLimit);
    internal static bool MotionWithinLimits(float linearSqr, float angularSqr, float linearLimit, float angularLimit) =>
        Finite(linearSqr) && Finite(angularSqr) && Finite(linearLimit) && Finite(angularLimit) &&
        linearSqr >= 0 && angularSqr >= 0 && linearLimit >= 0 && angularLimit >= 0 &&
        linearSqr <= linearLimit * linearLimit && angularSqr <= angularLimit * angularLimit;
    internal static double AdvanceStability(double now, double since, bool lowMotion) =>
        !lowMotion ? -1 : since < 0 ? now : since;
    internal static bool StableLongEnough(double now, double since, double required) =>
        since >= 0 && required >= 0 && now >= since && now - since >= required;
    // An explicit retirement denial takes priority over legacy test consent.
    internal static bool IsRetirementAllowed(bool explicitPresent, bool explicitAllowed, bool legacyEnabled, bool legacyAllowed) =>
        explicitPresent ? explicitAllowed : legacyEnabled && legacyAllowed;
    internal static bool IsDue(double now, double born, double lifetime, double outsideSince, double delay) =>
        outsideSince >= 0 && now - born >= lifetime && now - outsideSince >= delay;
    private void SyncRegistry(double now)
    {
        using (SyncMarker.Auto())
        {
            version = manager.RegistryVersion;
            unchecked { syncGeneration++; }
            manager.CopyFragmentsTo(snapshot); entries.Clear();
            foreach (Fragment f in snapshot)
            {
                if (!lookup.TryGetValue(f.RuntimeId, out Entry e) || e.Fragment != f || e.Version != f.RegistrationVersion)
                {
                    e = new Entry { Fragment = f, Version = f.RegistrationVersion, Born = now,
                        Permission = f.GetComponent<FragmentDormancyPermission>(), RetirementPermission = f.GetComponent<FragmentRetirementPermission>() };
                    lookup[f.RuntimeId] = e;
                }
                e.Seen = syncGeneration; entries.Add(e);
            }
            removed.Clear();
            foreach (var pair in lookup) if (pair.Value.Seen != syncGeneration) removed.Add(pair.Key);
            foreach (int id in removed) lookup.Remove(id);
            // Preserve cursor to avoid starving late entries during frequent registration changes.
            if (cursor >= entries.Count) cursor = 0;
            synchronized = true;
        }
    }
    private string ReasonSummary()
    {
        var text = new System.Text.StringBuilder();
        foreach (BlockReason reason in System.Enum.GetValues(typeof(BlockReason))) text.Append(reason).Append("=").Append(LastCount(reason)).Append("; ");
        return text.ToString();
    }
    [ContextMenu("Capture Retirement Status")]
    public void CaptureStatus() => Debug.Log($"[FragmentRetirement] Enabled={isActiveAndEnabled}; LegacyTestFallback={retireDormancyPermittedFragments}; Configured={IsConfigured}; Mode={mode}; Lifetime={lifetimeSeconds}; OutsideDelay={outsideViewSeconds}; Checked={LastChecked}; RetiredThisTick={LastRetired}; TotalRetired={TotalRetired}; NormalRetired={TotalNormalRetired}; AgedRetired={TotalAgedRetired}; AgedEnabled={AgedRetirementEnabled}; AgedThreshold={EffectiveAgedRetirementSeconds}; Registered={(manager == null ? 0 : manager.RegisteredCount)}; Status={RuntimeStatus}; Player={(playerTarget == null ? "None" : playerTarget.name)}; MinDistance={minimumPlayerDistance}; MaxSpeed={maximumLinearSpeed}; MaxAngularSpeed={maximumAngularSpeed}; StableDelay={stableSeconds}; LastBatch: {ReasonSummary()}ReleaseError={LastReleaseError ?? "None"}; Retired objects are queued for budgeted disposal; shared assets are preserved; motion stability uses sampled checks, not continuous observation.", this);
}


