using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Capstone.Fragments
{
    /// <summary>
    /// 기준 실험용 생성 도구. 진짜 메시 파괴/풀링/물리 최적화는 수행하지 않는다.
    /// 한 번의 호출로 지정 개수를 생성하므로 생성 비용도 Profiler에서 분리할 수 있다.
    /// 입력 API에 의존하지 않는다. Inspector 버튼 또는 UI Button으로 호출한다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FragmentTestSpawner : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private FragmentManager manager;
        [SerializeField] private Fragment fragmentPrefab;
        [SerializeField] private Transform spawnPoint;

        [Header("Quantity")]
        [SerializeField, Min(1)] private int spawnCount = 100;
        [SerializeField, Range(1, 10000)] private int maxOwnedFragments = 3000;
        [SerializeField] private bool spawnOnStart;

        [Header("Grid (world axes)")]
        [SerializeField] private Vector2Int gridSize = new Vector2Int(10, 10);
        [SerializeField, Min(0.01f)] private float gap = 0.1f;
        [SerializeField, Tooltip("균일 배율의 최소/최대. 프리팹 자체 Scale은 (1,1,1).")]
        private Vector2 scaleRange = new Vector2(0.25f, 0.4f);

        [Header("Data and reproducibility")]
        [SerializeField] private int randomSeed = 7035;
        [SerializeField] private FragmentType fragmentType = FragmentType.Heavy;
        [SerializeField, Min(0.001f), Tooltip("파편 1개당 고정 질량. 크기에 따른 질량 추정은 아직 하지 않습니다.")]
        private float massKg = 1f;
        [SerializeField, Tooltip("생성 시 한 번 적용하는 초기 속도(m/s).")]
        private Vector3 initialVelocity = Vector3.zero;

        private readonly List<SpawnedEntry> owned = new List<SpawnedEntry>();
        private bool isSpawning;
        private int nextGridIndex;
        private int batchNumber;

        private static readonly ProfilerMarker SpawnMarker =
            new ProfilerMarker("Fragments.SpawnBatch");

        public bool IsSpawning => isSpawning;

        private void Start()
        {
            if (spawnOnStart)
                SpawnConfigured();
        }

        /// <summary>UnityEvent/UI Button과 Custom Inspector에서 사용할 인자 없는 진입점.</summary>
        public void SpawnConfigured()
        {
            if (!TrySpawn(spawnCount, out string error))
                Debug.LogWarning($"[FragmentTestSpawner] {error}", this);
        }

        public int GetOwnedCount()
        {
            PruneOwnership();
            return owned.Count;
        }

        public bool TrySpawn(int count, out string error)
        {
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                error = "Play 중인 활성 Spawner에서만 생성할 수 있습니다.";
                return false;
            }
            if (isSpawning)
            {
                error = "이미 파편 생성 중입니다.";
                return false;
            }
            if (!TryValidateSettings(out error))
                return false;

            PruneOwnership();
            if (count <= 0 || count > maxOwnedFragments - owned.Count)
            {
                error = $"요청 수량은 1 이상이어야 하고 보유 상한 {maxOwnedFragments}개를 넘을 수 없습니다.";
                return false;
            }
            if (nextGridIndex > int.MaxValue - count || batchNumber == int.MaxValue)
            {
                error = "테스트 카운터 범위를 초과했습니다. Clear Owned 후 재시도하세요.";
                return false;
            }

            int oldCount = owned.Count;
            FragmentManager batchManager = manager;
            var random = new System.Random(randomSeed);
            BoxCollider box = fragmentPrefab.GetComponent<BoxCollider>();
            // 어떤 회전에서도 새 파편끼리 처음부터 겹치지 않도록 보수적인 구를 사용한다.
            float radius = (Abs(box.center) + box.size * 0.5f).magnitude;
            float spacing = radius * 2f * scaleRange.y + gap;
            int layerSize = gridSize.x * gridSize.y;
            Vector3 origin = spawnPoint.position;
            int newBatch = batchNumber + 1;
            var data = new FragmentData(fragmentType, massKg, 0, 0, newBatch);
            Fragment pending = null;
            isSpawning = true;

            try
            {
                using (SpawnMarker.Auto())
                {
                    for (int i = 0; i < count; i++)
                    {
                        int index = nextGridIndex + i;
                        int x = index % gridSize.x;
                        int z = (index / gridSize.x) % gridSize.y;
                        int y = index / layerSize;
                        Vector3 position = origin + new Vector3(
                            (x - (gridSize.x - 1) * 0.5f) * spacing,
                            y * spacing,
                            (z - (gridSize.y - 1) * 0.5f) * spacing);
                        Quaternion rotation = Quaternion.Euler(
                            Next01(random) * 360f, Next01(random) * 360f,
                            Next01(random) * 360f);
                        float scale = Mathf.Lerp(scaleRange.x, scaleRange.y, Next01(random));

                        pending = Instantiate(fragmentPrefab, position, rotation);
                        // Additive 씬에서 활성 씬과 테스트 씬이 다를 수 있으므로 명시한다.
                        SceneManager.MoveGameObjectToScene(pending.gameObject, gameObject.scene);
                        pending.transform.localScale = Vector3.one * scale;
                        pending.name = $"TestFragment_{index:D5}";

                        if (!pending.TryInitialize(batchManager, data, out error))
                        {
                            DestroyPending(pending);
                            pending = null;
                            RollBackFrom(oldCount);
                            return false;
                        }

                        // 등록 후 캐시된 Rigidbody 사용. 프레임마다 속도를 덮어쓰지 않는다.
                        pending.Body.linearVelocity = initialVelocity;
                        pending.Body.angularVelocity = Vector3.zero;
                        owned.Add(new SpawnedEntry(pending, batchManager));
                        pending = null;
                    }
                }

                nextGridIndex += count;
                batchNumber = newBatch;
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                // 배치 도중 실패하면 이번에 생성한 것만 되돌리고 이전 파편은 유지한다.
                DestroyPending(pending);
                RollBackFrom(oldCount);
                error = $"생성 실패: {exception.Message}";
                Debug.LogException(exception, this);
                return false;
            }
            finally
            {
                isSpawning = false;
            }
        }

        /// <summary>
        /// 이 도구가 만든, 아직 잔해 관리 중인 파편만 제거한다.
        /// 타 Spawner/파괴 시스템의 파편, 이미 TryRelease한 투사체는 건드리지 않는다.
        /// </summary>
        public void ClearOwned()
        {
            if (!Application.isPlaying || isSpawning)
                return;
            RollBackFrom(0);
            nextGridIndex = 0;
            batchNumber = 0;
        }

        private void PruneOwnership()
        {
            for (int i = owned.Count - 1; i >= 0; i--)
            {
                if (!owned[i].IsStillOwned)
                    owned.RemoveAt(i);
            }
        }

        private void RollBackFrom(int firstIndex)
        {
            for (int i = owned.Count - 1; i >= firstIndex; i--)
            {
                SpawnedEntry entry = owned[i];
                owned.RemoveAt(i);
                if (!entry.IsStillOwned)
                    continue;
                entry.Manager.TryRelease(entry.Fragment, out _);
                DestroyPending(entry.Fragment);
            }
        }

        private static void DestroyPending(Fragment fragment)
        {
            if (fragment == null)
                return;
            if (fragment.Owner != null)
                fragment.Owner.TryRelease(fragment, out _);
            // Destroy는 프레임 끝에 실행되므로 물리/충돌은 즉시 중단한다.
            fragment.gameObject.SetActive(false);
            Destroy(fragment.gameObject);
        }

        public bool TryValidateSettings(out string error)
        {
            if (manager == null || fragmentPrefab == null || spawnPoint == null)
            {
                error = "Manager / Fragment Prefab / Spawn Point를 모두 연결하세요.";
                return false;
            }
            if (!manager.isActiveAndEnabled || manager.gameObject.scene != gameObject.scene)
            {
                error = "같은 씬의 활성 FragmentManager가 필요합니다.";
                return false;
            }
            if (fragmentPrefab.gameObject.scene.IsValid())
            {
                error = "Hierarchy 오브젝트가 아닌 Project 창의 Prefab 에셋을 연결하세요.";
                return false;
            }
            if (!fragmentPrefab.gameObject.activeSelf || !fragmentPrefab.enabled ||
                fragmentPrefab.transform.childCount != 0 ||
                (fragmentPrefab.transform.localScale - Vector3.one).sqrMagnitude > 0.000001f)
            {
                error = "테스트 Prefab은 활성 루트, 자식 없음, Scale=(1,1,1)이어야 합니다.";
                return false;
            }

            Rigidbody rb = fragmentPrefab.GetComponent<Rigidbody>();
            BoxCollider box = fragmentPrefab.GetComponent<BoxCollider>();
            MeshFilter filter = fragmentPrefab.GetComponent<MeshFilter>();
            if (rb == null || rb.isKinematic || !rb.useGravity || !rb.detectCollisions ||
                rb.constraints != RigidbodyConstraints.None || box == null ||
                !box.enabled || box.isTrigger || filter == null || filter.sharedMesh == null ||
                fragmentPrefab.GetComponents<Collider>().Length != 1)
            {
                error = "테스트 Prefab: Mesh, 중력 ON의 Dynamic Rigidbody(Constraints 없음), " +
                    "비 Trigger BoxCollider 한 개가 필요합니다.";
                return false;
            }

            if (!IsFinite(box.center) || !IsFinite(box.size) ||
                box.size.x <= 0f || box.size.y <= 0f || box.size.z <= 0f ||
                !IsFinite(scaleRange.x) || !IsFinite(scaleRange.y) ||
                scaleRange.x < 0.01f || scaleRange.y < scaleRange.x || scaleRange.y > 10f ||
                !IsFinite(gap) || gap < 0.01f || gap > 100f ||
                gridSize.x < 1 || gridSize.y < 1 || gridSize.x > 100 || gridSize.y > 100 ||
                maxOwnedFragments < 1 || maxOwnedFragments > 10000 ||
                !IsFinite(spawnPoint.position) || !IsFinite(initialVelocity))
            {
                error = "배치 설정 오류: Scale 0.01~10, Gap 0.01~100, Grid 각 축 1~100, " +
                    "상한 1~10000 및 유한한 위치/속도를 사용하세요.";
                return false;
            }

            if (!(new FragmentData(fragmentType, massKg)).TryValidate(out error))
                return false;
            float spacing = (Abs(box.center) + box.size * 0.5f).magnitude * 2f * scaleRange.y + gap;
            if (!IsFinite(spacing) || spacing > 1000f)
            {
                error = "BoxCollider의 크기/중심 때문에 생성 간격이 너무 큽니다.";
                return false;
            }
            error = null;
            return true;
        }

        private static float Next01(System.Random random) => (float)random.NextDouble();
        private static Vector3 Abs(Vector3 value) =>
            new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private readonly struct SpawnedEntry
        {
            public Fragment Fragment { get; }
            public FragmentManager Manager { get; }
            private readonly uint version;

            public SpawnedEntry(Fragment fragment, FragmentManager manager)
            {
                Fragment = fragment;
                Manager = manager;
                version = fragment.RegistrationVersion;
            }

            public bool IsStillOwned => Fragment != null && Manager != null &&
                Fragment.Owner == Manager && Fragment.RegistrationVersion == version;
        }

        private void OnDestroy()
        {
            if (Application.isPlaying)
                ClearOwned();
        }
    }
}
