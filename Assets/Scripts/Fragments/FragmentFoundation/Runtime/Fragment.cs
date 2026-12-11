using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>
    /// 개별 파편의 데이터와 관리 소유권을 보관한다.
    /// Update/FixedUpdate가 없으며 기본 물리 시뮬레이션에 개입하지 않는다.
    /// 등록: TryInitialize. 인계: 현재 Owner.TryRelease.
    /// 비활성화는 보존 상태일 수 있으므로 OnDisable에서 등록 해제하지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody), typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class Fragment : MonoBehaviour
    {
        private Rigidbody body;
        private MeshFilter meshFilter;
        private MeshRenderer meshRenderer;
        private Collider[] colliders;
        private FragmentManager owner;
        private FragmentData data;
        private bool hasData;
        private int runtimeId;
        private uint registrationVersion;

        public FragmentLifecycleState LifecycleState { get; internal set; }
        internal int LastRestoreFrame = -1;
        public Rigidbody Body => body;
        public MeshFilter MeshFilter => meshFilter;
        public MeshRenderer MeshRenderer => meshRenderer;
        public FragmentManager Owner => owner;
        public bool IsRegistered => owner != null;
        public bool HasData => hasData;

        /// <remarks>HasData가 true일 때 유효하다. 반환되는 struct는 복사본이다.</remarks>
        public FragmentData Data => data;

        // GetInstanceID는 이번 실행 안에서만 사용한다. 세이브 파일용 ID가 아니다.
        public int RuntimeId => runtimeId;
        /// <summary>동일 오브젝트의 재등록을 구분하는 실행 중 세대 번호.</summary>
        public uint RegistrationVersion => registrationVersion;

        private void Awake()
        {
            CacheComponents();
        }

        /// <summary>
        /// 활성화된 파편에 메타데이터를 설정하고 매니저에 등록한다.
        /// 동일/다른 매니저에 중복 등록하면 실패한다. 먼저 TryRelease가 필요하다.
        /// 실패 시 소유권과 기존 데이터는 변경하지 않는다.
        /// </summary>
        public bool TryInitialize(FragmentManager manager, FragmentData initialData,
            out string error)
        {
            if (manager == null)
            {
                error = "FragmentManager가 지정되지 않았거나 파괴되었습니다.";
                return false;
            }

            return manager.TryRegister(this, initialData, out error);
        }

        /// <summary>
        /// 명시적으로 구성 검사를 수행한다. 등록 시에만 배열을 캐시하며,
        /// 물리 처리를 끄거나 켜지 않는다. 등록 후 컴포넌트 구성을 바꾸지 않는다.
        /// </summary>
        public bool TryValidateConfiguration(out string error)
        {
            CacheComponents();
            // Awake 이후 파괴 시스템이 Collider를 추가했을 수도 있으므로 등록 시 갱신한다.
            colliders = GetComponentsInChildren<Collider>(true);

            if (body == null || meshFilter == null || meshRenderer == null)
            {
                error = "루트에 Rigidbody, MeshFilter, MeshRenderer가 필요합니다.";
                return false;
            }

            if (meshFilter.sharedMesh == null)
            {
                error = "MeshFilter.sharedMesh가 비어 있습니다.";
                return false;
            }

            bool hasSolidCollider = false;
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider candidate = colliders[i];
                // 다른 Rigidbody가 소유하는 자식 Collider는 이 파편의 일부가 아니다.
                if (candidate == null || candidate.attachedRigidbody != body)
                    continue;

                if (candidate is MeshCollider meshCollider &&
                    (meshCollider.sharedMesh == null || !meshCollider.convex))
                {
                    error = "파편의 MeshCollider에는 Mesh와 Convex 설정이 필요합니다.";
                    return false;
                }

                if (candidate.enabled && candidate.gameObject.activeInHierarchy &&
                    !candidate.isTrigger)
                    hasSolidCollider = true;
            }

            if (!hasSolidCollider)
            {
                error = "이 Rigidbody에 연결된 활성 비 Trigger Collider가 필요합니다.";
                return false;
            }

            error = null;
            return true;
        }

        private void CacheComponents()
        {
            if (runtimeId == 0)
                runtimeId = GetInstanceID();
            if (body == null)
                TryGetComponent(out body);
            if (meshFilter == null)
                TryGetComponent(out meshFilter);
            if (meshRenderer == null)
                TryGetComponent(out meshRenderer);
        }

        // 소유권을 바꾸는 내부 API는 FragmentManager만 사용한다.
        internal void Bind(FragmentManager manager, FragmentData initialData)
        {
            LifecycleState = FragmentLifecycleState.Active;
            LastRestoreFrame = -1;
            body.mass = initialData.MassKg;
            data = initialData;
            hasData = true;
            owner = manager;
            unchecked { registrationVersion++; }
        }

        internal void Unbind(FragmentManager manager)
        {
            if (ReferenceEquals(owner, manager))
                owner = null;
            // 투사체 담당자가 인계받을 수 있도록 data와 컴포넌트 참조는 남긴다.
        }

        private void OnDestroy()
        {
            if (owner != null)
                owner.NotifyDestroyed(this);
            owner = null;
            // Mesh/Material의 Destroy는 하지 않는다. 원본 자원의 수명은 생성자가 관리한다.
        }
    }
}
