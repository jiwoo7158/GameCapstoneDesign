using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>
    /// 씬 단위 파편 레지스트리. Singleton/전역 검색/프레임별 전체 순회가 없다.
    /// 등록된 개수에는 비활성 GameObject도 포함된다.
    /// 모든 API는 Unity 메인 스레드에서 호출한다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FragmentManager : MonoBehaviour
    {
        [SerializeField, Min(1), Tooltip("초기 Dictionary 용량. 최대 파편 수 제한이 아닙니다.")]
        private int initialCapacity = 1024;

        private Dictionary<int, Fragment> fragments;
        private bool isShuttingDown;
        private FragmentLifecycleController lifecycle;
        public FragmentLifecycleController Lifecycle
        {
            get
            {
                if (lifecycle == null) lifecycle = GetComponent<FragmentLifecycleController>();
                if (lifecycle == null) lifecycle = gameObject.AddComponent<FragmentLifecycleController>();
                return lifecycle;
            }
        }

        private static readonly ProfilerMarker RegisterMarker =
            new ProfilerMarker("Fragments.Register");
        private static readonly ProfilerMarker SnapshotMarker =
            new ProfilerMarker("Fragments.CaptureSnapshot");

        public int RegisteredCount => fragments == null ? 0 : fragments.Count;
        /// <summary>등록 목록 변경 세대. 동일 개수의 해제/재등록도 구분한다.</summary>
        public ulong RegistryVersion { get; private set; }

        private void Awake()
        {
            EnsureRegistry();
        }

        private void EnsureRegistry()
        {
            if (fragments == null)
                fragments = new Dictionary<int, Fragment>(Mathf.Max(1, initialCapacity));
        }

        public bool TryRegister(Fragment fragment, FragmentData data, out string error)
        {
            using (RegisterMarker.Auto())
            {
                if (!Application.isPlaying || isShuttingDown || !isActiveAndEnabled)
                {
                    error = "Play 중인 활성 FragmentManager만 새 파편을 등록할 수 있습니다.";
                    return false;
                }

                if (fragment == null || !fragment.isActiveAndEnabled)
                {
                    error = "등록할 Fragment와 GameObject를 먼저 활성화해야 합니다.";
                    return false;
                }

                // 파편보다 매니저 씬이 먼저 언로드되는 수명 불일치를 초기 버전에서 금지한다.
                if (fragment.gameObject.scene != gameObject.scene)
                {
                    error = "Fragment와 FragmentManager는 같은 씬에 있어야 합니다.";
                    return false;
                }

                if (fragment.Owner != null)
                {
                    error = "이미 등록된 파편입니다. 소유권 이전은 TryRelease 후 수행하세요.";
                    return false;
                }

                if (!data.TryValidate(out error) ||
                    !fragment.TryValidateConfiguration(out error))
                    return false;

                EnsureRegistry();
                int id = fragment.RuntimeId;
                if (fragments.ContainsKey(id))
                {
                    error = "레지스트리에 동일한 RuntimeId가 있습니다.";
                    return false;
                }

                fragments.Add(id, fragment);
                fragment.Bind(this, data);
                unchecked { RegistryVersion++; }
                error = null;
                return true;
            }
        }

        /// <summary>
        /// 잔해 관리 소유권만 반환한다. 파괴/비활성화/발사/속도 변경은 하지 않는다.
        /// true를 받은 호출자가 이후 파편의 수명을 책임진다.
        /// </summary>
        public bool TryRelease(Fragment fragment, out FragmentData data)
        {
            data = default;
            if (fragment == null || !ReferenceEquals(fragment.Owner, this) ||
                fragments == null)
                return false;

            if (!fragments.TryGetValue(fragment.RuntimeId, out Fragment found) ||
                !ReferenceEquals(found, fragment))
                return false;

            data = fragment.Data;
            fragments.Remove(fragment.RuntimeId);
            unchecked { RegistryVersion++; }
            fragment.Unbind(this);
            return true;
        }

        public bool TryGetFragment(int runtimeId, out Fragment fragment)
        {
            fragment = null;
            return fragments != null && fragments.TryGetValue(runtimeId, out fragment) &&
                fragment != null;
        }

        /// <summary>
        /// 순회 도중 등록/해제가 필요할 때 호출자의 재사용 List로 복사한다.
        /// 내부 Dictionary는 노출하지 않는다. 결과 순서는 보장하지 않는다.
        /// </summary>
        public void CopyFragmentsTo(List<Fragment> destination)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (fragments == null)
                return;
            foreach (Fragment fragment in fragments.Values)
            {
                if (fragment != null)
                    destination.Add(fragment);
            }
        }

        /// <summary>
        /// O(n) 진단 작업. 매 프레임 호출하지 말 것.
        /// Inactive/Kinematic/Sleeping/Awake/MissingBody는 서로 배타적인 분류다.
        /// </summary>
        public FragmentSnapshot CaptureSnapshot()
        {
            using (SnapshotMarker.Auto())
            {
                int inactive = 0, kinematic = 0, sleeping = 0, awake = 0, missingBody = 0;
                if (fragments != null)
                {
                    foreach (Fragment fragment in fragments.Values)
                    {
                        if (fragment == null || fragment.Body == null)
                            missingBody++;
                        else if (!fragment.gameObject.activeInHierarchy)
                            inactive++;
                        else if (fragment.Body.isKinematic)
                            kinematic++;
                        else if (fragment.Body.IsSleeping())
                            sleeping++;
                        else
                            awake++;
                    }
                }

                return new FragmentSnapshot(RegisteredCount, inactive, kinematic,
                    sleeping, awake, missingBody);
            }
        }

        internal void NotifyDestroyed(Fragment fragment)
        {
            // OnDestroy 중에는 Unity의 == null 의미와 CLR 참조 존재 여부가 다르다.
            if (ReferenceEquals(fragment, null) || fragments == null)
                return;
            if (fragments.TryGetValue(fragment.RuntimeId, out Fragment found) &&
                ReferenceEquals(found, fragment))
            {
                fragments.Remove(fragment.RuntimeId);
                unchecked { RegistryVersion++; }
            }
            fragment.Unbind(this);
        }

        private void OnDestroy()
        {
            isShuttingDown = true;
            if (fragments == null)
                return;
            foreach (Fragment fragment in fragments.Values)
            {
                if (fragment != null)
                    fragment.Unbind(this);
            }
            fragments.Clear();
            unchecked { RegistryVersion++; }
            // 매니저 파괴는 파편 삭제 명령이 아니다. 씬 종료 시 Unity가 정리한다.
        }
    }

    public readonly struct FragmentSnapshot
    {
        public int Registered { get; }
        public int Inactive { get; }
        public int Kinematic { get; }
        public int Sleeping { get; }
        public int Awake { get; }
        public int MissingBody { get; }

        public FragmentSnapshot(int registered, int inactive, int kinematic,
            int sleeping, int awake, int missingBody)
        {
            Registered = registered;
            Inactive = inactive;
            Kinematic = kinematic;
            Sleeping = sleeping;
            Awake = awake;
            MissingBody = missingBody;
        }

        public override string ToString() =>
            $"Registered={Registered}, Awake={Awake}, Sleeping={Sleeping}, " +
            $"Kinematic={Kinematic}, Inactive={Inactive}, MissingBody={MissingBody}";
    }
}
