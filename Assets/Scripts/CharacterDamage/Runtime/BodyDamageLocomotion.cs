using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 이동 입력에 손상 상태의 속도 배율을 곱해 캐릭터를 움직이고 Animator의 Speed를 쓴다.
    /// 조작이나 AI 코드는 SetMoveInput만 호출하면 된다.
    /// 루트 높이는 아래 바닥(레이캐스트)을 따라가므로 경사로를 오르내린다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    public sealed class BodyDamageLocomotion : MonoBehaviour
    {
        public const string SpeedParameter = "Speed";

        [SerializeField, Min(0f), Tooltip("손상이 없을 때의 이동 속도 (Y Bot 기준 m/s, 체격에 비례). 걷기 클립의 보폭이 체격에 비례하므로 같이 늘려야 발이 미끄러지지 않는다")]
        private float moveSpeed = 2f;

        [SerializeField, Min(0f), Tooltip("이동 방향으로 도는 속도 (도/s)")]
        private float turnSpeed = 360f;

        [SerializeField, Min(0f), Tooltip("한 번에 올라설 수 있는 턱 높이 (Y Bot 기준 m, 체격에 비례)")]
        private float stepHeight = 0.5f;

        [SerializeField, Min(0f), Tooltip("발아래 바닥을 찾는 최대 깊이 (Y Bot 기준 m, 체격에 비례)")]
        private float maxFallCheck = 1.5f;

        [SerializeField, Min(0f), Tooltip("바닥 높이를 따라가는 최대 속도 (m/s)")]
        private float verticalSpeed = 3f;

        private BodyDamageModel model;
        private Animator animator;
        private Rigidbody body;
        private Vector3 moveInput;
        private float scale = 1f; // Y Bot 대비 체격

        /// <summary>손상을 반영한 현재 이동 속도 (m/s)</summary>
        public float CurrentSpeed { get; private set; }

        private void Awake()
        {
            model = GetComponent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
            body = GetComponent<Rigidbody>();
            scale = BodyScale.Of(animator);
        }

        /// <param name="worldDirection">월드 기준 이동 방향. 길이 1이 최대 속도이고 높이는 무시한다.</param>
        public void SetMoveInput(Vector3 worldDirection)
        {
            worldDirection.y = 0f;
            moveInput = Vector3.ClampMagnitude(worldDirection, 1f);
        }

        private void Update()
        {
            BodyCapabilities capabilities = model.Capabilities;
            bool canMove = !capabilities.IsDead && capabilities.Locomotion != LocomotionMode.None;
            float amount = canMove ? moveInput.magnitude : 0f;

            CurrentSpeed = moveSpeed * scale * capabilities.MoveSpeedMultiplier * amount;

            if (animator != null)
                animator.SetFloat(SpeedParameter, amount);

            if (body == null)
                Step(Time.deltaTime);
        }

        // Rigidbody가 있으면 Transform을 직접 옮겨도 물리가 덮어쓰므로 물리 단계에서 옮긴다.
        private void FixedUpdate()
        {
            if (body != null)
                Step(Time.fixedDeltaTime);
        }

        private void Step(float deltaTime)
        {
            // 죽으면 래그돌이 몸을 움직이므로 루트는 그대로 둔다.
            if (model.Capabilities.IsDead)
                return;

            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            if (CurrentSpeed > 0f && moveInput.sqrMagnitude > 1e-6f)
            {
                position += moveInput.normalized * (CurrentSpeed * deltaTime);
                rotation = Quaternion.RotateTowards(rotation, Quaternion.LookRotation(moveInput), turnSpeed * deltaTime);
            }

            // 경사나 턱을 따라 루트 높이를 아래 바닥에 맞춘다. 바닥을 못 찾으면 높이를 유지한다.
            if (GroundProbe.TryGetHeight(transform, position, stepHeight * scale, maxFallCheck * scale, out float ground, out _))
                position.y = Mathf.MoveTowards(position.y, ground, verticalSpeed * deltaTime);

            if (position == transform.position && rotation == transform.rotation)
                return;

            if (body != null)
            {
                body.MovePosition(position);
                body.MoveRotation(rotation);
            }
            else
            {
                transform.SetPositionAndRotation(position, rotation);
            }
        }
    }
}
