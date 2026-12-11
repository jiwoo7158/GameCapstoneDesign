using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>
    /// 수동 A/B/C 비교 도구. 별도 활성 GameObject에 배치한다.
    /// Update/FixedUpdate, 강제 Sleep, 위치/속도 재설정, Destroy는 없다.
    /// 기준 캡처 이후에는 파편 추가/인계/삭제/구성 변경을 하지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FragmentExperimentController : MonoBehaviour
    {
        public enum ExperimentMode { NoSession, A_Baseline, B_RenderersOff, C_GameObjectsOff }

        [SerializeField] private FragmentManager manager;
        [SerializeField, TextArea(3, 10)] private string lastReport = "Play에서 기준 상태를 캡처하세요.";
        private readonly List<Fragment> scratch = new List<Fragment>();
        private readonly List<Entry> entries = new List<Entry>();
        private FragmentManager sessionManager;
        private bool busy;
        private ExperimentMode mode;
        private double lastTransitionTime;

        private static readonly ProfilerMarker TransitionMarker =
            new ProfilerMarker("Fragments.Experiment.Transition");
        private static readonly ProfilerMarker CaptureMarker =
            new ProfilerMarker("Fragments.Experiment.CaptureBaseline");

        private sealed class Entry
        {
            public Fragment Fragment;
            public uint Version;
            public Rigidbody Body;
            public Transform Parent;
            public Renderer[] Renderers;
            public bool[] Enabled;
        }

        public bool HasSession => entries.Count != 0;
        public ExperimentMode Mode => mode;
        public string LastReport => lastReport;
        public int CapturedCount => entries.Count;

        private bool Ready()
        {
            if (busy) return false;
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                Report("실패: Play 중인 활성 Controller가 필요합니다.", true);
                return false;
            }
            return true;
        }

        [ContextMenu("Experiment/1 Capture Sleeping Baseline")]
        public void CaptureBaseline()
        {
            if (!Ready()) return;
            if (HasSession) { Report("먼저 End And Restore로 기존 실험을 종료하세요.", true); return; }
            if (manager == null || !manager.isActiveAndEnabled)
            { Report("활성 FragmentManager를 지정하세요.", true); return; }
            if (manager.gameObject.scene != gameObject.scene)
            { Report("Controller와 Manager는 같은 씬에 배치하세요.", true); return; }
            FragmentSnapshot snapshot = manager.CaptureSnapshot();
            if (snapshot.Registered == 0 || snapshot.Sleeping != snapshot.Registered)
            { Report("기준 캡처 거부: 모든 등록 파편이 활성·동적·Sleeping이어야 합니다. " + snapshot, true); return; }

            manager.CopyFragmentsTo(scratch);
            var pending = new List<Entry>(scratch.Count);
            using (CaptureMarker.Auto())
            {
                foreach (Fragment f in scratch)
                {
                    // Controller/Manager까지 꺼지거나 중첩 파편을 이중 조작하지 않도록 제한.
                    if (transform.IsChildOf(f.transform) || manager.transform.IsChildOf(f.transform) ||
                        f.GetComponentsInChildren<Fragment>(true).Length != 1 ||
                        f.GetComponentsInChildren<Rigidbody>(true).Length != 1)
                    { Report("중첩 파편/Rigidbody 또는 파편 아래 Controller/Manager는 지원하지 않습니다.", true); return; }
                    Renderer[] renderers = f.GetComponentsInChildren<Renderer>(true);
                    var enabled = new bool[renderers.Length];
                    for (int i = 0; i < renderers.Length; i++) enabled[i] = renderers[i].enabled;
                    pending.Add(new Entry { Fragment = f, Version = f.RegistrationVersion,
                        Body = f.Body, Parent = f.transform.parent, Renderers = renderers, Enabled = enabled });
                }
            }
            sessionManager = manager;
            entries.AddRange(pending);
            mode = ExperimentMode.A_Baseline;
            lastTransitionTime = Time.realtimeSinceStartupAsDouble;
            CaptureStatus();
        }

        private bool Owns(Entry e) => sessionManager != null && e.Fragment != null &&
            e.Fragment.Owner == sessionManager && e.Fragment.RegistrationVersion == e.Version;

        // 전체를 먼저 검사한다. 실패하면 전환 전에 중단한다.
        private bool ValidateSession(out string error)
        {
            if (!HasSession || sessionManager == null || manager != sessionManager ||
                !sessionManager.isActiveAndEnabled)
            { error = "유효한 실험 세션/Manager가 없습니다."; return false; }
            if (sessionManager.RegisteredCount != entries.Count)
            { error = "등록 수가 바뀌었습니다. 실험을 종료하고 다시 캡처하세요."; return false; }
            foreach (Entry e in entries)
            {
                if (!Owns(e) || e.Body == null || e.Fragment.Body != e.Body || e.Body.isKinematic ||
                    !e.Fragment.enabled || e.Fragment.transform.parent != e.Parent)
                { error = "파편 소유권/세대/구성이 바뀌었습니다. 실험을 종료하세요."; return false; }
                if (e.Parent != null && !e.Parent.gameObject.activeInHierarchy)
                { error = "파편 부모가 비활성화되어 있습니다. 부모를 복원하세요."; return false; }
                foreach (Renderer renderer in e.Renderers)
                    if (renderer == null)
                    { error = "Renderer가 제거되었습니다. 실험을 종료하세요."; return false; }
            }
            error = null;
            return true;
        }

        [ContextMenu("Experiment/2 A Restore Baseline Flags")]
        public void ApplyA() => Apply(ExperimentMode.A_Baseline);
        [ContextMenu("Experiment/3 B Renderers OFF")]
        public void ApplyB() => Apply(ExperimentMode.B_RenderersOff);
        [ContextMenu("Experiment/4 C GameObjects OFF")]
        public void ApplyC() => Apply(ExperimentMode.C_GameObjectsOff);

        private void Apply(ExperimentMode target)
        {
            if (!Ready()) return;
            if (!ValidateSession(out string error)) { Report(error, true); return; }
            busy = true;
            try
            {
                using (TransitionMarker.Auto())
                {
                    foreach (Entry e in entries)
                    {
                        // SetActive의 사용자 콜백이 소유권을 바꿀 가능성까지 확인한다.
                        if (!Owns(e)) throw new InvalidOperationException("전환 도중 소유권이 변경되었습니다.");
                        bool active = target != ExperimentMode.C_GameObjectsOff;
                        if (!active) e.Fragment.gameObject.SetActive(false);
                        if (!Owns(e)) throw new InvalidOperationException("비활성화 콜백이 소유권을 변경했습니다.");
                        for (int i = 0; i < e.Renderers.Length; i++)
                            e.Renderers[i].enabled = target == ExperimentMode.B_RenderersOff ? false : e.Enabled[i];
                        if (active && !e.Fragment.gameObject.activeSelf)
                            e.Fragment.gameObject.SetActive(true);
                    }
                }
                if (!ValidateSession(out error)) throw new InvalidOperationException(error);
                mode = target;
                lastTransitionTime = Time.realtimeSinceStartupAsDouble;
            }
            catch (Exception ex)
            {
                // 임의 사용자 콜백까지 원자적으로 되돌리는 도구는 아니다.
                // 보유 중인 대상만 best effort 복원하고 해당 실험을 무효화한다.
                RestoreOwned();
                entries.Clear(); sessionManager = null; mode = ExperimentMode.NoSession;
                Report("전환 실패. 이번 회차 무효: " + ex.Message, true);
                return;
            }
            finally { busy = false; }
            CaptureStatus();
        }

        [ContextMenu("Experiment/5 Capture Status")]
        public void CaptureStatus()
        {
            if (!Ready()) return;
            if (!ValidateSession(out string error)) { Report(error, true); return; }
            int enabledRenderers = 0, activeRenderers = 0, totalRenderers = 0;
            bool flagsMatch = true;
            foreach (Entry e in entries)
            {
                bool expectedActive = mode != ExperimentMode.C_GameObjectsOff;
                if (e.Fragment.gameObject.activeInHierarchy != expectedActive) flagsMatch = false;
                for (int i = 0; i < e.Renderers.Length; i++)
                {
                    Renderer r = e.Renderers[i]; totalRenderers++;
                    if (r.enabled) enabledRenderers++;
                    if (r.enabled && r.gameObject.activeInHierarchy) activeRenderers++;
                    if (r.enabled != (mode == ExperimentMode.B_RenderersOff ? false : e.Enabled[i])) flagsMatch = false;
                }
            }
            FragmentSnapshot snapshot = sessionManager.CaptureSnapshot();
            bool stateReady = flagsMatch && (mode == ExperimentMode.C_GameObjectsOff
                ? snapshot.Inactive == entries.Count : snapshot.Sleeping == entries.Count);
            Report($"Mode={mode}, Captured={entries.Count}, ElapsedReal={Time.realtimeSinceStartupAsDouble - lastTransitionTime:F1}s\n" +
                snapshot + $"\nRendererEnabled={enabledRenderers}/{totalRenderers}, ActiveEnabledRenderers={activeRenderers}" +
                $"\nFlagsMatch={flagsMatch}, ReadyAtSnapshot={stateReady} (누른 순간의 확인값. 지속 안정 보장 아님)");
        }

        [ContextMenu("Experiment/6 End And Restore")]
        public void EndAndRestore()
        {
            if (!Ready()) return;
            EndSession();
        }

        private void EndSession()
        {
            if (!HasSession) return;
            busy = true;
            int skipped;
            try { skipped = RestoreOwned(); }
            finally { entries.Clear(); sessionManager = null; mode = ExperimentMode.NoSession; busy = false; }
            Report($"실험 종료. 원래 Renderer 설정과 activeSelf=true 복원. 복원 제외={skipped}. " +
                "위치·속도·Sleep 상태는 되돌리지 않습니다.", skipped != 0);
        }

        private int RestoreOwned()
        {
            int skipped = 0;
            foreach (Entry e in entries)
            {
                if (!Owns(e)) { skipped++; continue; }
                try
                {
                    for (int i = 0; i < e.Renderers.Length; i++)
                        if (e.Renderers[i] != null) e.Renderers[i].enabled = e.Enabled[i];
                    e.Fragment.gameObject.SetActive(true);
                }
                catch (Exception ex) { skipped++; Debug.LogException(ex, this); }
            }
            return skipped;
        }

        private void Report(string message, bool warning = false)
        {
            lastReport = message;
            if (warning) Debug.LogWarning("[FragmentExperiment] " + message, this);
            else Debug.Log("[FragmentExperiment] " + message, this);
        }

        private void OnDisable()
        {
            // 에디터 스크립트 재로드 시에도 변경한 표시/활성 플래그를 복원한다.
            if (!busy && HasSession) EndSession();
        }
    }
}
