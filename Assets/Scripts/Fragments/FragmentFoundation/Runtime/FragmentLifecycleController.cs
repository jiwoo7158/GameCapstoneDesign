using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Capstone.Fragments
{
    public enum FragmentLifecycleState { Active, Dormant, Retired }

    public interface IFragmentLifecycleObserver
    {
        bool PrepareRetirement(Fragment fragment, out string reason);
        void ForgetForRetirement(Fragment fragment);
    }

    /// <summary>
    /// Main-thread transition authority. Policies validate eligibility immediately before requesting.
    /// No per-fragment Update. Terminal objects stay queued only until budgeted disposal.
    /// Explicit registration starts a new lifecycle generation (pool/loader responsibility).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FragmentManager))]
    public sealed class FragmentLifecycleController : MonoBehaviour
    {
        private FragmentManager manager;
        private bool transitioning;
        // Runtime-only capture lock; never serialized into scene/build settings.
        public bool CaptureProtectionEnabled { get; set; }
        [SerializeField, Min(1)] private int disposalChecksPerFrame = 4;
        private readonly Queue<PendingDisposal> pendingDisposal = new();
        private readonly struct PendingDisposal
        {
            public readonly Fragment Fragment;
            public readonly uint Version;
            public PendingDisposal(Fragment fragment) { Fragment = fragment; Version = fragment.RegistrationVersion; }
        }
        private static readonly ProfilerMarker DisposalMarker = new("Fragments.Retirement.Disposal");
        // Nonserialized experiment switch. Gameplay always defaults to disposal enabled.
        public bool DisposeRetiredObjects { get; set; } = true;
        public int PendingDisposals => pendingDisposal.Count;
        public long DisposalRequests { get; private set; }
        public long CancelledDisposals { get; private set; }
        public int DisposalBudget => Mathf.Max(1, disposalChecksPerFrame);
        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            using (DisposalMarker.Auto()) DrainDisposals(DisposalBudget);
        }
        private void DrainDisposals(int budget)
        {
            for (int i = 0; i < budget && pendingDisposal.Count > 0; i++)
            {
                var pending = pendingDisposal.Dequeue();
                var fragment = pending.Fragment;
                if (fragment == null) continue;
                // Explicit reuse/re-registration cancels the old terminal generation's disposal.
                if (!CanDispose(fragment.LifecycleState, fragment.Owner != null,
                    fragment.RegistrationVersion, pending.Version, fragment.gameObject.activeSelf))
                { CancelledDisposals++; continue; }
                Destroy(fragment.gameObject);
                DisposalRequests++; // Destroy is deferred by Unity; this is a request count.
            }
        }
        internal static bool CanDispose(FragmentLifecycleState state, bool owned, uint version, uint queuedVersion, bool active)
            => state == FragmentLifecycleState.Retired && !owned && version == queuedVersion && !active;
        private void OnDestroy()
        {
            // No future ticks after manager destruction: drain only already retired objects.
            // Normal gameplay uses the per-frame budget; scene shutdown is a separate boundary.
            if (Application.isPlaying) DrainDisposals(pendingDisposal.Count);
            pendingDisposal.Clear();
            Observer = null;
        }
        public IFragmentLifecycleObserver Observer { get; set; }
        public long DormancyTransitions { get; private set; }
        public long RestoreTransitions { get; private set; }
        public long RetirementTransitions { get; private set; }
        public long MapExitTransitions { get; private set; }
        public string LastReason { get; private set; } = "None";
        private void Awake() { manager = GetComponent<FragmentManager>(); }

        private bool Owns(Fragment f) => f != null && manager != null && f.Owner == manager &&
            manager.TryGetFragment(f.RuntimeId, out Fragment found) && ReferenceEquals(f, found);
        private bool Reject(string reason, out string error)
        { LastReason = error = reason; return false; }

        public bool TryEnterDormancy(Fragment f, out string error)
        {
            if (CaptureProtectionEnabled || transitioning || !Owns(f) || f.LifecycleState != FragmentLifecycleState.Active ||
                !f.gameObject.activeInHierarchy || f.LastRestoreFrame == Time.frameCount)
                return Reject("Dormancy rejected: ownership/state/restore priority", out error);
            var permission = f.GetComponent<FragmentDormancyPermission>();
            if (permission == null || !permission.IsAllowed || f.Body == null || !f.Body.IsSleeping())
                return Reject("Dormancy requires permission and sleeping body", out error);
            transitioning = true;
            try
            {
                f.LifecycleState = FragmentLifecycleState.Dormant;
                f.gameObject.SetActive(false);
                DormancyTransitions++; LastReason = "Active -> Dormant";
                error = null; return true;
            }
            finally { transitioning = false; }
        }

        public bool TryRestore(Fragment f, out string error)
        {
            if (transitioning || !Owns(f) || f.LifecycleState != FragmentLifecycleState.Dormant)
                return Reject("Restore rejected: not owned Dormant", out error);
            transitioning = true;
            try
            {
                f.LifecycleState = FragmentLifecycleState.Active;
                f.LastRestoreFrame = Time.frameCount;
                f.gameObject.SetActive(true);
                RestoreTransitions++; LastReason = "Dormant -> Active";
                error = null; return true;
            }
            finally { transitioning = false; }
        }

        public bool TryRetire(Fragment f, bool mapExit, out string error)
        {
            if (CaptureProtectionEnabled && !mapExit)
                return Reject("Layout capture protection: normal retirement blocked", out error);
            if (transitioning || !Owns(f) || f.LifecycleState == FragmentLifecycleState.Retired)
                return Reject("Retirement rejected: ownership/state", out error);
            // Observer may restore; keep this before the transition lock.
            if (!mapExit && Observer != null && !Observer.PrepareRetirement(f, out error))
            { LastReason = error; return false; }
            if (!mapExit && f.LastRestoreFrame == Time.frameCount)
                return Reject("Restored this frame; retirement deferred", out error);
            if (!Owns(f)) return Reject("Ownership changed during validation", out error);
            transitioning = true;
            try
            {
                Observer?.ForgetForRetirement(f);
                if (!manager.TryRelease(f, out _))
                    return Reject("Registry release failed", out error);
                f.LifecycleState = FragmentLifecycleState.Retired;
                // Already dormant objects never receive an OnEnable pulse.
                if (f.gameObject.activeSelf) f.gameObject.SetActive(false);
                if (DisposeRetiredObjects) pendingDisposal.Enqueue(new PendingDisposal(f));
                RetirementTransitions++;
                if (mapExit) MapExitTransitions++;
                LastReason = mapExit ? "Terminal: map exit" : "Terminal: retirement policy";
                error = null; return true;
            }
            finally { transitioning = false; }
        }

        [ContextMenu("Capture Lifecycle Status")]
        public void CaptureStatus() => Debug.Log($"[FragmentLifecycle] Dormancy={DormancyTransitions}; Restored={RestoreTransitions}; Retired={RetirementTransitions}; MapExit={MapExitTransitions}; PendingDisposal={PendingDisposals}; DestroyRequested={DisposalRequests}; DisposalCancelled={CancelledDisposals}; Budget={DisposalBudget}; LastReason={LastReason}", this);
    }
}
