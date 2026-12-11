using System.Collections.Generic;
using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>
    /// Receives completed fracture results. Never scans the scene, replaces physics,
    /// or transfers ownership. Decorative dormancy requires an explicit test opt-in.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FragmentRegistrationBridge : MonoBehaviour
    {
        [SerializeField] private FragmentManager manager;
        [SerializeField] private FragmentType fragmentType = FragmentType.Heavy;
        [SerializeField] private int sourceEnemyId;
        [SerializeField] private int sourceRegionId;
        [Header("Decorative Dormancy Test")]
        [SerializeField, Tooltip("테스트 전용: 새로 등록된 파편에 Dormancy 허용을 자동 부여합니다. 비활성 중 충돌이 없어도 되는 테스트에만 사용하세요. 기존 파편에는 소급 적용되지 않습니다.")]
        private bool allowGeneratedDormancyForTesting;
        public bool AllowGeneratedDormancyForTesting => allowGeneratedDormancyForTesting;
        [Header("Decorative Retirement")]
        [SerializeField, Tooltip("분리된 장식 파편에만 영구 회수 허용을 부여합니다. 중요한 상호작용 파편을 만드는 캐릭터에서는 끄세요.")]
        private bool allowGeneratedRetirement;
        public bool AllowGeneratedRetirement => allowGeneratedRetirement;
        private int fractureSequence;

        public FragmentManager Manager => manager;
        public int LastRegistered { get; private set; }
        public int LastSkipped { get; private set; }
        public int LastFailed { get; private set; }
        public string LastError { get; private set; }

        public void Configure(FragmentManager destination) => manager = destination;

        public bool CanRegister(out string error)
        {
            if (!Application.isPlaying || !isActiveAndEnabled)
                error = "Registration bridge must be enabled in Play Mode.";
            else if (manager == null || !manager.isActiveAndEnabled)
                error = "Assign an active FragmentManager before fracturing.";
            else if (manager.gameObject.scene != gameObject.scene)
                error = "Character and FragmentManager must belong to the same scene.";
            else
                return new FragmentData(fragmentType, 1f).TryValidate(out error);
            return false;
        }

        /// <summary>Skinned body renderers are deliberately skipped. Duplicate delivery is harmless.</summary>
        public void RegisterGenerated(IReadOnlyList<Renderer> generated)
        {
            LastRegistered = LastSkipped = LastFailed = 0;
            LastError = null;
            if (!CanRegister(out string error))
            {
                Fail(error);
                return;
            }
            if (generated == null)
            {
                Fail("Fracture result list is null.");
                return;
            }
            unchecked { fractureSequence++; }
            int enemyId = sourceEnemyId != 0 ? sourceEnemyId : gameObject.GetInstanceID();
            foreach (Renderer renderer in generated)
            {
                if (renderer is SkinnedMeshRenderer)
                {
                    LastSkipped++;
                    continue;
                }
                if (!(renderer is MeshRenderer meshRenderer))
                {
                    Fail("Fracture result contains a missing or unsupported renderer.");
                    continue;
                }
                if (TryRegisterDebris(meshRenderer, enemyId, fractureSequence, out bool added, out error))
                {
                    if (added) LastRegistered++;
                    else LastSkipped++;
                }
                else Fail($"{renderer.name}: {error}");
            }
        }

        private bool TryRegisterDebris(MeshRenderer renderer, int enemyId, int fractureId,
            out bool added, out string error)
        {
            added = false;
            GameObject debris = renderer.gameObject;
            if (debris.scene != manager.gameObject.scene)
            {
                error = "Debris belongs to another scene; ownership was not changed.";
                return false;
            }
            if (debris.transform.IsChildOf(transform))
            {
                error = "Debris is still attached to the character.";
                return false;
            }
            if (!debris.activeInHierarchy || !debris.TryGetComponent(out Rigidbody body) ||
                body.isKinematic || !debris.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
            {
                error = "Expected active, detached debris with a mesh and a dynamic Rigidbody.";
                return false;
            }

            // Preserve mass, velocity, collider and mesh produced by the fracture system.
            var data = new FragmentData(fragmentType, body.mass, enemyId, sourceRegionId, fractureId);
            if (!data.TryValidate(out error)) return false;
            if (debris.TryGetComponent(out Fragment existing))
            {
                if (existing.Owner == manager)
                {
                    error = null;
                    return true;
                }
                if (existing.Owner != null)
                {
                    error = "Already registered with a different manager.";
                    return false;
                }
            }
            // Validate colliders before adding a component, so malformed input stays unchanged.
            bool hasSolidCollider = false;
            foreach (Collider collider in debris.GetComponentsInChildren<Collider>(true))
            {
                if (collider == null || collider.attachedRigidbody != body) continue;
                if (collider is MeshCollider mesh && (mesh.sharedMesh == null || !mesh.convex))
                {
                    error = "A dynamic debris MeshCollider must have a convex mesh.";
                    return false;
                }
                hasSolidCollider |= collider.enabled && collider.gameObject.activeInHierarchy && !collider.isTrigger;
            }
            if (!hasSolidCollider)
            {
                error = "Debris has no enabled solid collider.";
                return false;
            }
            Fragment fragment = existing != null ? existing : debris.AddComponent<Fragment>();
            added = fragment.TryInitialize(manager, data, out error);
            if (added && allowGeneratedRetirement)
            {
                var permission = debris.GetComponent<FragmentRetirementPermission>();
                // Never override an existing explicit denial or disabled permission.
                if (permission == null)
                {
                    permission = debris.AddComponent<FragmentRetirementPermission>();
                    permission.SetAllowed(true);
                }
            }
            if (added && allowGeneratedDormancyForTesting)
            {
                var permission = debris.GetComponent<FragmentDormancyPermission>();
                if (permission == null) permission = debris.AddComponent<FragmentDormancyPermission>();
                permission.enabled = true;
                permission.SetAllowed(true);
            }
            return added;
        }

        private void Fail(string error)
        {
            LastFailed++;
            LastError = error;
            Debug.LogError($"[FragmentRegistrationBridge] {error}", this);
        }

        [ContextMenu("Capture Registration Status")]
        public void CaptureStatus()
        {
            Debug.Log($"[FragmentRegistrationBridge] LastRegistered={LastRegistered}, " +
                $"LastSkipped={LastSkipped}, LastFailed={LastFailed}, LastError={LastError ?? "None"}; " +
                (manager != null ? manager.CaptureSnapshot().ToString() : "Manager missing"), this);
        }
    }
}
