using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 맞은 방향으로 상체와 맞은 부위를 잠깐 밀어 젖히는 반동.
    /// 피격 클립은 한 방향 동작 하나뿐이라, 앞·뒤·좌우 어디서 맞았는지는 이 반동으로 보여 준다.
    /// 파괴 시스템이 NotifyFracture로 넘긴 맞은 위치·방향·세기를 쓰고(BodyDamageModel.Hit),
    /// 애니메이션이 자세를 만든 뒤(LateUpdate) 위에 더하므로 다음 프레임에 쌓이지 않는다.
    /// 사망(래그돌)·기어가기 중에는 쓰지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    [DefaultExecutionOrder(-40)]
    public sealed class HitRecoil : MonoBehaviour
    {
        [SerializeField, Min(0f), Tooltip("세기 1당 젖히는 각도 (도)")]
        private float degreesPerStrength = 1.2f;

        [SerializeField, Range(0f, 60f), Tooltip("최대 젖힘 각도 (도)")]
        private float maxAngle = 20f;

        [SerializeField, Min(0.01f), Tooltip("최대로 젖혀지는 데 걸리는 시간 (초)")]
        private float attack = 0.06f;

        [SerializeField, Min(0.01f), Tooltip("원래 자세로 돌아오는 데 걸리는 시간 (초)")]
        private float release = 0.4f;

        private BodyDamageModel model;
        private Animator animator;
        private Transform spine, chest, neck, head;
        private Transform leftUpperArm, rightUpperArm, leftUpperLeg, rightUpperLeg;

        private Vector3 direction;
        private float angle;
        private float elapsed = float.MaxValue;
        private BodyPart part;

        /// <summary>지금 더하고 있는 반동 각도 (도). 반동이 없으면 0.</summary>
        public float CurrentAngle { get; private set; }

        /// <summary>마지막 반동의 방향(월드, 수평)</summary>
        public Vector3 Direction => direction;

        private void Awake()
        {
            model = GetComponent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                enabled = false;
                return;
            }

            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        }

        private void OnEnable()
        {
            if (model != null)
                model.Hit += OnHit;
        }

        private void OnDisable()
        {
            if (model != null)
                model.Hit -= OnHit;
        }

        private void OnHit(BodyFractureInfo info, BodyPart hitPart)
        {
            Vector3 flat = Vector3.ProjectOnPlane(info.WorldDirection, Vector3.up);
            if (flat.sqrMagnitude < 1e-6f)
                return;

            direction = flat.normalized;
            angle = Mathf.Min(info.Strength * degreesPerStrength, maxAngle);
            part = hitPart;
            elapsed = 0f;
        }

        private void LateUpdate()
        {
            CurrentAngle = 0f;
            if (elapsed > attack + release || !animator.isActiveAndEnabled || model.Capabilities.IsDead)
                return;

            elapsed += Time.deltaTime;
            if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash == AnimatorStates.Crawl)
                return;

            float envelope = elapsed < attack
                ? elapsed / attack
                : 1f - Mathf.SmoothStep(0f, 1f, (elapsed - attack) / release);
            CurrentAngle = angle * envelope;
            if (CurrentAngle <= 0.01f)
                return;

            // 위쪽을 맞은 방향으로 기울이는 축. 앞에서 맞으면 뒤로, 왼쪽에서 맞으면 오른쪽으로 젖혀진다.
            Vector3 axis = Vector3.Cross(Vector3.up, direction);
            Rotate(spine, 0.45f);
            Rotate(chest, 0.35f);

            // 맞은 부위는 조금 더 크게 밀린다.
            switch (part)
            {
                case BodyPart.Head:
                    Rotate(neck, 0.4f);
                    Rotate(head, 0.4f);
                    break;
                case BodyPart.LeftArm:
                case BodyPart.LeftHand:
                    Rotate(leftUpperArm, 1f);
                    break;
                case BodyPart.RightArm:
                case BodyPart.RightHand:
                    Rotate(rightUpperArm, 1f);
                    break;
                case BodyPart.LeftLeg:
                case BodyPart.LeftFoot:
                    Rotate(leftUpperLeg, 0.5f);
                    break;
                case BodyPart.RightLeg:
                case BodyPart.RightFoot:
                    Rotate(rightUpperLeg, 0.5f);
                    break;
            }

            void Rotate(Transform bone, float share)
            {
                if (bone != null && !model.IsDetached(bone))
                    bone.rotation = Quaternion.AngleAxis(CurrentAngle * share, axis) * bone.rotation;
            }
        }
    }
}
