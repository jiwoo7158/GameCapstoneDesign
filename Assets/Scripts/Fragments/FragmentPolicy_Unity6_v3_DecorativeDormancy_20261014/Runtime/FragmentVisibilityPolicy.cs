using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Capstone.Fragments
{
    /// <summary>
    /// Manager 옆에서 동작하는 중앙 렌더링 정책. Fragment에는 Update를 추가하지 않는다.
    /// 일정 간격으로 전체 등록 목록을 검사하는 최소 버전(O(n)/검사).
    /// 명시적으로 허용한 장식용 파편만 선택적으로 SetActive한다. 위치/속도는 쓰지 않는다.
    /// 등록 후 Renderer 구성 변경 및 다른 시스템의 Renderer 동시 제어는 지원하지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FragmentManager))]
    public sealed class FragmentVisibilityPolicy : MonoBehaviour, IFragmentLifecycleObserver
    {
        [Header("References")]
        [SerializeField, Tooltip("같은 GameObject의 FragmentManager. 자동 연결됩니다.")]
        private FragmentManager manager;
        private FragmentLifecycleController Lifecycle
        {
            get { var value = manager.Lifecycle; value.Observer = this; return value; }
        }
        [SerializeField, Tooltip("거리 기준. 플레이어 또는 테스트용 PolicyTarget을 연결합니다.")]
        private Transform distanceTarget;
        [SerializeField, Tooltip("선택: 기존 A/B/C 실험 Controller를 연결. 활성화되어 있으면 자동 정책을 중단합니다.")]
        private Behaviour manualExperiment;

        [Header("Policy")]
        [SerializeField, Min(0.1f)] private float hideDistance = 20f;
        [SerializeField, Min(0f)] private float showDistance = 15f;
        [SerializeField, Min(0f)] private float sleepDelay = 3f;
        [SerializeField, Min(0.02f)] private float checkInterval = 0.25f;

        [Header("View Protection")]
        [SerializeField, Tooltip("지정 카메라 시야와 겹치는 파편은 숨기지 않습니다.")]
        private bool protectInView = true;
        [SerializeField, Tooltip("Game 화면을 그리는 Camera. Scene 뷰 카메라가 아닙니다.")]
        private Camera viewCamera;
        [SerializeField, Min(0f), Tooltip("Renderer Bounds의 각 방향에 더할 여유 거리(m).")]
        private float viewBoundsPadding = 0.5f;
        [SerializeField, Min(0f), Tooltip("시야 밖으로 관찰된 후 숨기기까지 기다릴 시간(s).")]
        private float outOfViewDelay = 0.5f;

        [Header("Decorative Dormancy (Opt In)")]
        [SerializeField, Tooltip("기본 OFF. 허용 마커가 붙은 독립된 장식 큐브만 비활성화합니다.")]
        private bool enableDormancy;
        [SerializeField, Tooltip("테스트의 고정 Ground Collider. Rigidbody가 없어야 합니다.")]
        private Collider allowedGround;
        [SerializeField, Min(0.1f)] private float deactivateDistance = 40f;
        [SerializeField, Min(0f)] private float reactivateDistance = 30f;
        [SerializeField, Min(0f)] private float dormantSleepDelay = 5f;
        [SerializeField, Min(0f)] private float dormantOutOfViewDelay = 2f;
        [SerializeField, Min(0.001f)] private float groundTolerance = 0.15f;
        [SerializeField, Min(0.001f)] private float neighbourPadding = 0.1f;
        [SerializeField, Min(0f), Tooltip("주변 콜라이더로 비활성화가 거부된 뒤 재시도 간격(초). 0은 기존 매 Tick 재시도. 숨김/복구 간격은 유지됩니다.")]
        private float blockedDormancyRetryInterval = 1f;
        private readonly Collider[] neighbours = new Collider[32];
        private bool sessionDormancy;
        private Collider sessionGround;

        private readonly Plane[] frustumPlanes = new Plane[6];
        private Camera sessionCamera;
        private bool sessionProtectInView;

        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>(1024);
        private readonly List<Fragment> fragments = new List<Fragment>(1024);
        private readonly List<int> staleIds = new List<int>(1024);
        private FragmentManager sessionManager;
        private Transform sessionTarget;
        private double nextCheck;
        private int scan;
        private ulong copiedRegistryVersion;
        private bool hasFragmentSnapshot;
        // Tick 단위 값만 공유한다. 다음 검사에서는 바닥 변경을 다시 관찰한다.
        private Vector3 tickGroundPosition, tickGroundScale;
        private Quaternion tickGroundRotation;
        private static readonly ProfilerMarker TickMarker =
            new ProfilerMarker("Fragments.VisibilityPolicy.Tick");
        private static readonly ProfilerMarker CopyRegistryMarker =
            new ProfilerMarker("Fragments.VisibilityPolicy.CopyRegistry");

        private static readonly ProfilerMarker CreateEntryMarker = new ProfilerMarker("Fragments.VisibilityPolicy.CreateEntry");
        private static readonly ProfilerMarker EvaluateMarker = new ProfilerMarker("Fragments.VisibilityPolicy.Evaluate");
        private static readonly ProfilerMarker ViewTestMarker = new ProfilerMarker("Fragments.VisibilityPolicy.ViewTest");
        private static readonly ProfilerMarker CleanupMarker = new ProfilerMarker("Fragments.VisibilityPolicy.Cleanup");
        private static readonly ProfilerMarker FrustumMarker = new ProfilerMarker("Fragments.VisibilityPolicy.Frustum");

        private static readonly ProfilerMarker DormancyAttemptMarker = new ProfilerMarker("Fragments.Dormancy.TryDeactivate");
        private static readonly ProfilerMarker GroundQueryMarker = new ProfilerMarker("Fragments.Dormancy.GroundQuery");
        private static readonly ProfilerMarker NeighbourQueryMarker = new ProfilerMarker("Fragments.Dormancy.NeighbourQuery");

        private sealed class Entry
        {
            public Fragment Fragment;
            public Transform Transform;
            public FragmentManager Owner;
            public uint Version;
            public Renderer[] Renderers;
            // 숨기는 순간의 값을 보관. 처음부터 꺼져 있던 Renderer는 켜지 않는다.
            public bool[] EnabledBeforeHide;
            public bool Hidden;
            public bool Dormant;
            public bool DormancyStructure;
            public FragmentDormancyPermission Permission;
            public BoxCollider Box;
            public Bounds DormantBounds;
            public Vector3 SavedPosition, SavedScale, GroundPosition, GroundScale;
            public Quaternion SavedRotation, GroundRotation;
            public bool Supported;
            public double SleepSince = -1;
            public double OutsideSince = -1;
            public int LastScan;
            public double NextDormancyAttempt;
        }

        // Test runner API: condition switches require a disabled policy; safety checks stay intact.
        public float BlockedDormancyRetryInterval
        {
            get => blockedDormancyRetryInterval;
            set
            {
                if (!IsFinite(value) || value < 0) throw new System.ArgumentOutOfRangeException(nameof(value));
                blockedDormancyRetryInterval = value;
            }
        }
        public bool BenchmarkDormancyEnabled => enableDormancy;
        public void SetBenchmarkDormancy(bool value)
        {
            if (enabled) throw new System.InvalidOperationException("Disable the policy before changing benchmark conditions.");
            RestoreAndReset();
            enableDormancy = value;
        }
        public string BenchmarkFullConfigurationProblem => GetProblem(true);
        public Camera BenchmarkCamera => viewCamera;
        public Transform BenchmarkTarget => distanceTarget;
        public float BenchmarkDeactivateDistance => deactivateDistance;
        public float BenchmarkMinimumWarmup => Mathf.Max(dormantSleepDelay, dormantOutOfViewDelay) + checkInterval * 2 + 1;
        public string BenchmarkConfigurationProblem => GetProblem();
        public int TrackedCount => entries.Count;
        public int HiddenCount { get; private set; }
        public int WaitingCount { get; private set; }
        public int SkippedCount { get; private set; }
        public int ProtectedInViewCount { get; private set; }
        public int WaitingOutOfViewCount { get; private set; }
        public int InactiveCount { get; private set; }
        public int EligibleDormancyCount { get; private set; }
        public int WaitingDormancyCount { get; private set; }
        public int BlockedDormancyCount { get; private set; }
        // Current completed Tick counts; totals are explicit measurement-window counters.
        public int DormancyRetryWaitingCount { get; private set; }
        public int NeighbourQueryCount { get; private set; }
        public int NeighbourBlockedCount { get; private set; }
        public int NeighbourBufferFullCount { get; private set; }
        public long TotalNeighbourQueries { get; private set; }
        public long TotalNeighbourBlocked { get; private set; }
        public long TotalNeighbourBufferFull { get; private set; }
        public long TotalDormancyRetrySkipped { get; private set; }
        public int DeactivateTransitions { get; private set; }
        public int ReactivateTransitions { get; private set; }
        public string LastDormancyReason { get; private set; } = "None";
        public int HideTransitions { get; private set; }
        public int RestoreTransitions { get; private set; }
        public string Status { get; private set; } = "Not running";

        private void Reset() => manager = GetComponent<FragmentManager>();

        private void OnEnable()
        {
            if (manager == null) manager = GetComponent<FragmentManager>();
            nextCheck = 0;
            Status = "Waiting for first check";
        }

        private void LateUpdate()
        {
            // 중앙 컴포넌트 하나만 매 프레임 시간을 확인. 전체 순회는 검사 시점에만 수행.
            if (!Application.isPlaying) return;
            double now = Time.timeAsDouble;
            if (now < nextCheck) return;
            nextCheck = now + (IsFinite(checkInterval) ? Mathf.Max(0.02f, checkInterval) : 0.25f);
            using (TickMarker.Auto()) Tick(now);
        }

        private string GetProblem(bool requireDormancy = false)
        {
            if (manager == null || manager.gameObject != gameObject)
                return "Manager must be on this GameObject";
            if (!manager.isActiveAndEnabled) return "Manager is disabled";
            if (distanceTarget == null) return "Assign Distance Target";
            if (manualExperiment != null && manualExperiment.isActiveAndEnabled)
                return "Disable the manual A/B/C controller first";
            if (!IsFinite(hideDistance) || !IsFinite(showDistance) ||
                !IsFinite(sleepDelay) || !IsFinite(checkInterval) ||
                showDistance < 0 || hideDistance <= showDistance ||
                sleepDelay < 0 || checkInterval < 0.02f)
                return "Require: Hide > Show >= 0; Sleep >= 0; Interval >= 0.02";
            if (protectInView)
            {
                if (viewCamera == null || !viewCamera.isActiveAndEnabled)
                    return "Assign an enabled View Camera (or disable Protect In View)";
                if (!IsFinite(viewBoundsPadding) || viewBoundsPadding < 0 ||
                    !IsFinite(outOfViewDelay) || outOfViewDelay < 0)
                    return "Require: View Padding >= 0; Out Of View Delay >= 0";
            }
            if (enableDormancy || requireDormancy)
            {
                if (!protectInView) return "Dormancy requires Protect In View ON";
                if (allowedGround == null || !allowedGround.enabled ||
                    !allowedGround.gameObject.activeInHierarchy || allowedGround.isTrigger ||
                    allowedGround.attachedRigidbody != null || allowedGround.gameObject.scene != gameObject.scene)
                    return "Assign enabled static Ground Collider in this scene (no Rigidbody)";
                if (!gameObject.scene.GetPhysicsScene().Equals(Physics.defaultPhysicsScene))
                    return "Dormancy prototype requires the default Physics Scene";
                if (!IsFinite(deactivateDistance) || !IsFinite(reactivateDistance) ||
                    !IsFinite(dormantSleepDelay) || !IsFinite(dormantOutOfViewDelay) ||
                    !IsFinite(groundTolerance) || !IsFinite(neighbourPadding) ||
                    deactivateDistance <= reactivateDistance || reactivateDistance < showDistance ||
                    deactivateDistance < hideDistance || dormantSleepDelay < sleepDelay ||
                    dormantOutOfViewDelay < outOfViewDelay || groundTolerance <= 0 || neighbourPadding <= 0 ||
                    !IsFinite(blockedDormancyRetryInterval) || blockedDormancyRetryInterval < 0)
                    return "Dormancy: Off > On >= Show; Off >= Hide; delays >= visibility delays; margins > 0";
            }
            Vector3 p = distanceTarget.position;
            if (!IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(p.z))
                return "Distance Target position is invalid";
            return null;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void Tick(double now)
        {
            if (manager != null && manager.GetComponent<FragmentLifecycleController>() is FragmentLifecycleController lifecycle && lifecycle.CaptureProtectionEnabled)
            {
                RestoreAndReset(); Status = "Layout capture protection: hiding/dormancy suspended"; return;
            }
            string problem = GetProblem();
            if (problem != null)
            {
                RestoreAndReset();
                Status = problem;
                return;
            }
            if (sessionManager != manager || sessionTarget != distanceTarget ||
                sessionCamera != viewCamera || sessionProtectInView != protectInView ||
                sessionDormancy != enableDormancy || sessionGround != allowedGround)
                RestoreAndReset();
            sessionManager = manager;
            sessionTarget = distanceTarget;
            sessionCamera = viewCamera;
            sessionProtectInView = protectInView;
            sessionDormancy = enableDormancy;
            sessionGround = allowedGround;
            if (protectInView)
            {
                using (FrustumMarker.Auto()) GeometryUtility.CalculateFrustumPlanes(viewCamera, frustumPlanes);
                foreach (Plane plane in frustumPlanes)
                {
                    if (!IsFinite(plane.normal) || !IsFinite(plane.distance) ||
                        plane.normal.sqrMagnitude < 0.0001f)
                    {
                        RestoreAndReset();
                        Status = "Invalid camera frustum; restored";
                        return;
                    }
                }
            }

            if (!hasFragmentSnapshot || copiedRegistryVersion != manager.RegistryVersion)
            {
                using (CopyRegistryMarker.Auto()) manager.CopyFragmentsTo(fragments);
                copiedRegistryVersion = manager.RegistryVersion;
                hasFragmentSnapshot = true;
            }
            if (enableDormancy)
            {
                Transform groundTransform = allowedGround.transform;
                tickGroundPosition = groundTransform.position;
                tickGroundRotation = groundTransform.rotation;
                tickGroundScale = groundTransform.lossyScale;
            }
            unchecked { scan++; }
            WaitingCount = 0;
            SkippedCount = 0;
            ProtectedInViewCount = WaitingOutOfViewCount = 0;
            EligibleDormancyCount = WaitingDormancyCount = BlockedDormancyCount = 0;
            DormancyRetryWaitingCount = NeighbourQueryCount = NeighbourBlockedCount = NeighbourBufferFullCount = 0;
            Vector3 targetPosition = distanceTarget.position;
            float hideSquared = hideDistance * hideDistance;
            float showSquared = showDistance * showDistance;

            foreach (Fragment fragment in fragments)
            {
                if (fragment == null || fragment.Owner != manager) continue;
                int id = fragment.RuntimeId;
                if (entries.TryGetValue(id, out Entry e) &&
                    (e.Fragment != fragment || e.Version != fragment.RegistrationVersion))
                {
                    // 새 소유자/등록 세대에는 이전 Renderer 상태를 덮어쓰지 않는다.
                    Restore(e);
                    entries.Remove(id);
                    e = null;
                }
                if (e == null)
                {
            using (CreateEntryMarker.Auto())
            {
                    Renderer[] renderers = fragment.GetComponentsInChildren<Renderer>(true);
                    e = new Entry { Fragment = fragment, Transform = fragment.transform,
                        Owner = manager, Version = fragment.RegistrationVersion,
                        Renderers = renderers, EnabledBeforeHide = new bool[renderers.Length],
                        Supported = renderers.Length > 0 &&
                            fragment.GetComponentsInChildren<Fragment>(true).Length == 1 &&
                            fragment.GetComponentsInChildren<Rigidbody>(true).Length == 1 };
                    e.Permission = fragment.GetComponent<FragmentDormancyPermission>();
                    e.Box = fragment.GetComponent<BoxCollider>();
                    // 이번 범위는 단일 루트 테스트 큐브. 추가 콜백 스크립트도 제외한다.
                    e.DormancyStructure = e.Transform.childCount == 0 &&
                        renderers.Length == 1 && renderers[0] is MeshRenderer && e.Box != null &&
                        fragment.GetComponents<Collider>().Length == 1 &&
                        fragment.GetComponent<Joint>() == null;
                    foreach (MonoBehaviour behaviour in fragment.GetComponents<MonoBehaviour>())
                        if (behaviour == null || !(behaviour is Fragment) &&
                            !(behaviour is FragmentDormancyPermission) &&
                            !(behaviour is FragmentRetirementPermission) &&
                            !(behaviour is GeneratedFragmentMeshOwner)) e.DormancyStructure = false;
                    entries.Add(id, e);
                }
        }
                e.LastScan = scan;
                Evaluate(e, now, targetPosition, hideSquared, showSquared);
            }

            using (CleanupMarker.Auto())
            {
            staleIds.Clear();
            foreach (KeyValuePair<int, Entry> pair in entries)
            {
                if (pair.Value.LastScan == scan) continue;
                Restore(pair.Value);
                staleIds.Add(pair.Key);
            }
            foreach (int id in staleIds) entries.Remove(id);
            }
            Status = enableDormancy ? "Running; decorative dormancy" :
                (protectInView ? "Running; view protected" : "Running; distance only");
        }

        private void Evaluate(Entry e, double now, Vector3 target, float hideSquared, float showSquared)
        {
            using (EvaluateMarker.Auto())
            {
            Fragment f = e.Fragment;
            // 정책 소유 Inactive는 활성 검사/IsSleeping보다 먼저 처리한다.
            if (e.Dormant)
            {
                EvaluateDormant(e, target);
                return;
            }
            Rigidbody body = f.Body;
            if (!e.Supported || !f.isActiveAndEnabled || body == null || body.isKinematic)
            {
                Restore(e);
                e.SleepSince = -1;
                e.OutsideSince = -1;
                e.NextDormancyAttempt = 0;
                SkippedCount++;
                return;
            }

            bool sleeping = body.IsSleeping();
            float distanceSquared = (e.Transform.position - target).sqrMagnitude;
            if (!IsFinite(distanceSquared))
            {
                Restore(e);
                e.SleepSince = -1;
                e.OutsideSince = -1;
                e.NextDormancyAttempt = 0;
                SkippedCount++;
                return;
            }
            if (!sleeping)
            {
                Restore(e);
                e.SleepSince = -1;
                e.OutsideSince = -1;
                e.NextDormancyAttempt = 0;
                return;
            }
            // 검사 사이의 짧은 Awake는 놓칠 수 있다. 연속 Sleep의 엄밀한 증명은 아니다.
            if (e.SleepSince < 0) e.SleepSince = now;
            if (protectInView)
            {
                if (IntersectsView(e))
                {
                    e.OutsideSince = -1;
                    e.NextDormancyAttempt = 0;
                    ProtectedInViewCount++;
                    Restore(e);
                    return;
                }
                if (e.OutsideSince < 0) e.OutsideSince = now;
            }
            else e.OutsideSince = -1;

            if (distanceSquared <= reactivateDistance * reactivateDistance) e.NextDormancyAttempt = 0;
            if (enableDormancy && e.Permission != null && e.Permission.IsAllowed)
            {
                EligibleDormancyCount++;
                if (distanceSquared >= deactivateDistance * deactivateDistance)
                {
                    if (now - e.SleepSince < dormantSleepDelay ||
                        e.OutsideSince < 0 || now - e.OutsideSince < dormantOutOfViewDelay)
                        WaitingDormancyCount++;
                    else if (blockedDormancyRetryInterval > 0 && now < e.NextDormancyAttempt)
                    {
                        DormancyRetryWaitingCount++;
                        TotalDormancyRetrySkipped++;
                    }
                    else
                    {
                        e.NextDormancyAttempt = 0;
                        using (DormancyAttemptMarker.Auto())
                            if (TryDeactivate(e, now)) return;
                    }
                }
            }
            if (e.Hidden)
            {
                if (distanceSquared <= showSquared) Restore(e);
                return;
            }
            if (distanceSquared < hideSquared) return;
            if (now - e.SleepSince < sleepDelay)
            {
                WaitingCount++;
                return;
            }
            if (protectInView && now - e.OutsideSince < outOfViewDelay)
            {
                WaitingOutOfViewCount++;
                return;
            }
            Hide(e);
        }
        }

        private bool TryDeactivate(Entry e, double now)
        {
            Fragment f = e.Fragment;
            if (!e.DormancyStructure || e.Transform.parent != null || e.Box == null ||
                !e.Box.enabled || e.Box.isTrigger || !f.Body.detectCollisions ||
                f.Body.isKinematic || !f.Body.IsSleeping())
                return BlockDormancy("Unsupported structure or physical state");

            Bounds bounds = e.Box.bounds;
            if (!ValidBounds(bounds)) return BlockDormancy("Invalid bounds");
            // 시작점은 BoxCollider 중심 내부. Raycast는 자신을 검출하지 않는다.
            bool groundHit;
            RaycastHit hit;
            using (GroundQueryMarker.Auto())
                groundHit = Physics.Raycast(bounds.center, Vector3.down, out hit,
                    bounds.extents.y + groundTolerance, ~0, QueryTriggerInteraction.Ignore);
            if (!groundHit || hit.collider != allowedGround || Vector3.Dot(hit.normal, Vector3.up) < 0.95f)
                return BlockDormancy("Not settled on the specified flat Ground");

            int count;
            NeighbourQueryCount++;
            TotalNeighbourQueries++;
            using (NeighbourQueryMarker.Auto())
                count = Physics.OverlapBoxNonAlloc(bounds.center,
                    bounds.extents + Vector3.one * neighbourPadding, neighbours,
                    Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            if (count >= neighbours.Length)
            {
                NeighbourBufferFullCount++;
                TotalNeighbourBufferFull++;
                e.NextDormancyAttempt = now + blockedDormancyRetryInterval;
                return BlockDormancy("Neighbour query buffer full");
            }
            for (int i = 0; i < count; i++)
                if (neighbours[i] != e.Box && neighbours[i] != allowedGround)
                {
                    NeighbourBlockedCount++;
                    TotalNeighbourBlocked++;
                    e.NextDormancyAttempt = now + blockedDormancyRetryInterval;
                    return BlockDormancy("Another collider is too close (stack/contact)");
                }

            // 비활성 Renderer.bounds에 의존하지 않도록 미리 저장한다.
            bounds.Encapsulate(e.Renderers[0].bounds);
            if (!ValidBounds(bounds)) return BlockDormancy("Invalid render bounds");
            e.DormantBounds = bounds;
            e.SavedPosition = e.Transform.position;
            e.SavedRotation = e.Transform.rotation;
            e.SavedScale = e.Transform.lossyScale;
            e.GroundPosition = tickGroundPosition;
            e.GroundRotation = tickGroundRotation;
            e.GroundScale = tickGroundScale;
            // Renderer-only 소유 상태를 먼저 해제해 두 상태를 배타적으로 유지한다.
            RestoreVisual(e);
            if (!Lifecycle.TryEnterDormancy(f, out string transitionError)) return BlockDormancy(transitionError);
            e.Dormant = true;
            InactiveCount++;
            DeactivateTransitions++;
            LastDormancyReason = "Far + sleeping + outside + permitted + isolated on Ground";
            // Lifecycle owns GameObject activation.
            return true;
        }

        private bool BlockDormancy(string reason)
        {
            BlockedDormancyCount++;
            LastDormancyReason = reason;
            return false;
        }

        private static bool ValidBounds(Bounds b) => IsFinite(b.center) &&
            IsFinite(b.extents) && b.extents.x > 0 && b.extents.y > 0 && b.extents.z > 0;

        private void EvaluateDormant(Entry e, Vector3 target)
        {
            Fragment f = e.Fragment;
            Transform t = e.Transform;
            if (!enableDormancy || e.Permission == null || !e.Permission.IsAllowed ||
                !f.enabled || f.Body == null || f.Body.isKinematic || e.Box == null ||
                !e.Box.enabled || e.Box.isTrigger || t.parent != null ||
                t.position != e.SavedPosition || t.rotation != e.SavedRotation ||
                t.lossyScale != e.SavedScale || allowedGround == null ||
                tickGroundPosition != e.GroundPosition ||
                tickGroundRotation != e.GroundRotation ||
                tickGroundScale != e.GroundScale || f.gameObject.activeSelf)
            {
                LastDormancyReason = "Configuration or transform changed; restored";
                Restore(e);
                return;
            }
            float distanceSquared = (e.SavedPosition - target).sqrMagnitude;
            Bounds bounds = e.DormantBounds;
            bounds.Expand(viewBoundsPadding * 2f);
            bool inView = !ValidBounds(bounds) || GeometryUtility.TestPlanesAABB(frustumPlanes, bounds);
            if (!IsFinite(distanceSquared) || distanceSquared <= reactivateDistance * reactivateDistance || inView)
            {
                LastDormancyReason = inView ? "Entered view; restored" : "Approached; restored";
                Restore(e);
            }
        }

        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        // Hidden Renderer의 bounds도 검사한다. Renderer.isVisible에 의존하지 않는다.
        // 하나라도 겹치면 파편 전체를 보호한다. 벽에 가려지는지는 판단하지 않는다.
        private bool IntersectsView(Entry e)
        {
            using (ViewTestMarker.Auto())
            {
            bool hasRelevantRenderer = false;
            for (int i = 0; i < e.Renderers.Length; i++)
            {
                Renderer r = e.Renderers[i];
                if (r == null || !r.gameObject.activeInHierarchy ||
                    !(e.Hidden ? e.EnabledBeforeHide[i] : r.enabled)) continue;
                hasRelevantRenderer = true;
                Bounds bounds = r.bounds;
                bounds.Expand(viewBoundsPadding * 2f);
                // 잘못된 bounds는 숨김 대신 보수적으로 보호한다.
                if (!IsFinite(bounds.center) || !IsFinite(bounds.extents) ||
                    GeometryUtility.TestPlanesAABB(frustumPlanes, bounds)) return true;
            }
            // 그릴 Renderer가 없는 대상도 정책이 새로 숨기지 않는다.
            return !hasRelevantRenderer;
        }
        }

        private void Hide(Entry e)
        {
            bool changed = false;
            for (int i = 0; i < e.Renderers.Length; i++)
            {
                Renderer r = e.Renderers[i];
                e.EnabledBeforeHide[i] = r != null && r.gameObject.activeInHierarchy && r.enabled;
                if (!e.EnabledBeforeHide[i]) continue;
                r.enabled = false;
                changed = true;
            }
            if (!changed) return;
            e.Hidden = true;
            HiddenCount++;
            HideTransitions++;
        }

        private bool StillOwned(Entry e) => e.Fragment != null &&
            e.Fragment.RegistrationVersion == e.Version &&
            ReferenceEquals(e.Fragment.Owner, e.Owner);

        private void Restore(Entry e)
        {
            e.NextDormancyAttempt = 0;
            if (e.Dormant)
            {
                e.Dormant = false;
                InactiveCount--;
                // 직접 해제/재등록된 객체나 Destroy 대기 객체를 다시 켜지 않는다.
                if (StillOwned(e))
                {
                    if (Lifecycle.TryRestore(e.Fragment, out _)) ReactivateTransitions++;
                }
                e.SleepSince = e.OutsideSince = -1;
            }
            RestoreVisual(e);
        }

        private void RestoreVisual(Entry e)
        {
            if (!e.Hidden) return;
            // 동일 등록 세대만 복원. 다른 시스템에 재등록된 파편은 변경하지 않는다.
            if (StillOwned(e))
            {
                for (int i = 0; i < e.Renderers.Length; i++)
                    if (e.Renderers[i] != null && e.EnabledBeforeHide[i])
                        e.Renderers[i].enabled = true;
                RestoreTransitions++;
            }
            e.Hidden = false;
            HiddenCount--;
        }

        /// <summary>
        /// 다른 담당자에게 인계하기 직전에 호출하고, 이어서 Manager.TryRelease를 호출한다.
        /// 등록을 유지하면 다음 검사에서 새롭게 추적을 시작한다.
        /// </summary>
        public void RestoreBeforeRelease(Fragment fragment)
        {
            if (fragment == null || !entries.TryGetValue(fragment.RuntimeId, out Entry e)) return;
            Restore(e);
            entries.Remove(fragment.RuntimeId);
        }

        public bool PrepareRetirement(Fragment fragment, out string reason)
        {
            reason = null;
            if (!entries.TryGetValue(fragment.RuntimeId, out Entry e) || !e.Dormant) return true;
            if (!StillOwned(e)) { reason = "Ownership changed"; return false; }
            if (!isActiveAndEnabled || GetProblem() != null)
            { Restore(e); reason = "Dormancy configuration changed; restored"; return false; }
            // Retirement runs in Update; refresh these rather than using the previous LateUpdate.
            GeometryUtility.CalculateFrustumPlanes(viewCamera, frustumPlanes);
            tickGroundPosition = allowedGround.transform.position;
            tickGroundRotation = allowedGround.transform.rotation;
            tickGroundScale = allowedGround.transform.lossyScale;
            EvaluateDormant(e, distanceTarget.position);
            if (!e.Dormant) { reason = "Restoration takes priority"; return false; }
            return true;
        }

        public bool TryGetDormantBounds(Fragment fragment, out Bounds bounds)
        {
            bounds = default;
            if (!entries.TryGetValue(fragment.RuntimeId, out Entry e) || !e.Dormant || !StillOwned(e)) return false;
            bounds = e.DormantBounds;
            return true;
        }

        public void ForgetForRetirement(Fragment fragment)
        {
            if (!entries.TryGetValue(fragment.RuntimeId, out Entry e)) return;
            // Restore renderer flags only, while still inactive. Never call Restore here.
            RestoreVisual(e);
            if (e.Dormant) { e.Dormant = false; InactiveCount--; }
            entries.Remove(fragment.RuntimeId);
        }

        public bool TryRetireFragment(Fragment fragment, bool mapExit, out string error)
            => Lifecycle.TryRetire(fragment, mapExit, out error);

        /// <summary>Renderer 복원과 소유권 해제를 묶은 팀 협업용 API.</summary>
        public bool TryReleaseFragment(Fragment fragment, out FragmentData data)
        {
            data = default;
            if (manager == null || fragment == null || fragment.Owner != manager) return false;
            RestoreBeforeRelease(fragment);
            return manager.TryRelease(fragment, out data);
        }

        [ContextMenu("Policy/Restore And Reset")]
        public void RestoreAndReset()
        {
            foreach (Entry e in entries.Values) Restore(e);
            entries.Clear();
            fragments.Clear();
            hasFragmentSnapshot = false;
            staleIds.Clear();
            HiddenCount = WaitingCount = SkippedCount = InactiveCount = 0;
            ProtectedInViewCount = WaitingOutOfViewCount = 0;
            EligibleDormancyCount = WaitingDormancyCount = BlockedDormancyCount = 0;
            DormancyRetryWaitingCount = NeighbourQueryCount = NeighbourBlockedCount = NeighbourBufferFullCount = 0;
            sessionManager = null;
            sessionTarget = null;
            sessionCamera = null;
            sessionProtectInView = false;
            sessionDormancy = false;
            sessionGround = null;
            Status = "Restored; sleep observation reset";
        }

        public void ResetDormancyDiagnostics()
        {
            TotalNeighbourQueries = TotalNeighbourBlocked = TotalNeighbourBufferFull = TotalDormancyRetrySkipped = 0;
        }

        [ContextMenu("Policy/Capture Status")]
        public void CaptureStatus()
        {
            Debug.Log($"[FragmentVisibilityPolicy] {Status}; Tracked={TrackedCount}, " +
                $"Hidden={HiddenCount}, Waiting={WaitingCount}, Skipped={SkippedCount}, " +
                $"InactiveByPolicy={InactiveCount}, EligibleDormancy={EligibleDormancyCount}, " +
                $"BlockedDormancy={BlockedDormancyCount}, LastReason={LastDormancyReason}, " +
                $"RetryWaiting={DormancyRetryWaitingCount}, NeighbourQueries={NeighbourQueryCount}, NeighbourBlocked={NeighbourBlockedCount}, BufferFull={NeighbourBufferFullCount}, " +
                $"TotalQueries={TotalNeighbourQueries}, TotalNeighbourBlocked={TotalNeighbourBlocked}, TotalBufferFull={TotalNeighbourBufferFull}, TotalRetrySkipped={TotalDormancyRetrySkipped}, " +
                $"ProtectedInView={ProtectedInViewCount}, WaitingOutOfView={WaitingOutOfViewCount}, " +
                $"HideTransitions={HideTransitions}, RestoreTransitions={RestoreTransitions}", this);
        }

        private void OnDisable()
        {
            RestoreAndReset();
            Status = "Disabled; restored";
        }

        private void OnDrawGizmosSelected()
        {
            if (distanceTarget == null) return;
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(distanceTarget.position, Mathf.Max(0, showDistance));
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(distanceTarget.position, Mathf.Max(0, hideDistance));
        }
    }
}
