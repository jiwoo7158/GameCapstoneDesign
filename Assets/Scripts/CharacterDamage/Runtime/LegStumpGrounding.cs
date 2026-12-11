using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 서 있는 동안 발을 바닥에 맞춘다.
    ///  - 경사면: 각 발 아래 바닥 높이를 읽어 발을 올리거나 내리고, 낮은 쪽 발이 닿도록 골반을 내린다.
    ///  - 한쪽 발이 떨어져 나가면 원래 다리 길이로 서 있지 않도록 골반을 발목 높이만큼 낮춘다.
    ///    남은 다리는 Foot IK로 무릎을 굽혀 디딘 자리에 두고, 발이 없는 다리는 발목이 바닥에 닿는다.
    /// 정강이가 끊기거나 양쪽 발이 모두 없으면 서지 않고 기어가므로(Crawl) 보정하지 않는다.
    /// Locomotion 레이어의 IK Pass가 켜져 있어야 한다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    public sealed class LegStumpGrounding : MonoBehaviour
    {
        [SerializeField, Min(0f), Tooltip("골반을 낮추는 데 걸리는 시간(초)")]
        private float blendDuration = 0.3f;

        private BodyDamageModel model;
        private Animator animator;

        private readonly Leg[] legs = new Leg[2];
        private float missingRamp;
        private float drop;

        /// <summary>현재 골반을 낮춘 거리 (m)</summary>
        public float Drop => drop;

        [SerializeField, Min(0f), Tooltip("경사면에서 발을 루트 바닥보다 올리거나 내릴 수 있는 최대 높이 (Y Bot 기준 m, 체격에 비례)")]
        private float maxSlopeOffset = 0.4f;

        [SerializeField, Min(0f), Tooltip("경사면 발 높이를 따라가는 시간 (초)")]
        private float slopeSmoothing = 0.05f;

        /// <summary>경사면 때문에 각 발을 올린(+)·내린(-) 높이 (m). [0] 왼발, [1] 오른발</summary>
        public float SlopeOffset(int leg) => legs[leg].SlopeOffset;

        private struct Leg
        {
            public AvatarIKGoal Goal;
            public AvatarIKHint KneeHint;
            public Transform Hip;
            public Transform Ankle;
            public float AnkleHeight;
            public float Length;
            public float SlopeOffset;
            public float SlopeVelocity;
            public Vector3 Normal;
        }

        [SerializeField, Range(0.8f, 1f), Tooltip("발 목표가 골반에서 다리 길이의 이 비율보다 멀면 골반을 더 내린다")]
        private float maxReach = 0.96f;

        private float reachDrop;
        private float appliedDrop;
        private float scale = 1f; // Y Bot 대비 체격

        private void Awake()
        {
            model = GetComponent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
            scale = BodyScale.Of(animator);
        }

        private void Start()
        {
            legs[0] = CaptureLeg(AvatarIKGoal.LeftFoot, AvatarIKHint.LeftKnee, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            legs[1] = CaptureLeg(AvatarIKGoal.RightFoot, AvatarIKHint.RightKnee, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
        }

        // 시작 자세에서 바닥(캐릭터 루트)으로부터의 발목 높이를 잘린 길이로 쓴다.
        private Leg CaptureLeg(AvatarIKGoal goal, AvatarIKHint hint, HumanBodyBones hip, HumanBodyBones knee, HumanBodyBones ankle)
        {
            Transform hipBone = animator.GetBoneTransform(hip);
            Transform kneeBone = animator.GetBoneTransform(knee);
            Transform ankleBone = animator.GetBoneTransform(ankle);
            return new Leg
            {
                Goal = goal,
                KneeHint = hint,
                Hip = hipBone,
                Ankle = ankleBone,
                AnkleHeight = transform.InverseTransformPoint(ankleBone.position).y,
                Length = Vector3.Distance(hipBone.position, kneeBone.position) + Vector3.Distance(kneeBone.position, ankleBone.position)
            };
        }

        private float MissingLength(in Leg leg) => model.IsDetached(leg.Ankle) ? leg.AnkleHeight : 0f;

        private void Update()
        {
            if (animator == null || legs[0].Ankle == null)
                return;

            // 사망해 래그돌로 바뀌면 Animator가 꺼지므로 보정하지 않는다.
            if (!animator.isActiveAndEnabled)
            {
                drop = 0f;
                return;
            }

            // 발이 막 떨어져 나가면 발목 높이까지 blendDuration 동안 일정한 속도로 내려간다.
            float target = Mathf.Max(MissingLength(legs[0]), MissingLength(legs[1]));
            float maxDrop = Mathf.Max(legs[0].AnkleHeight, legs[1].AnkleHeight);
            float step = blendDuration <= 0f ? float.MaxValue : maxDrop / blendDuration * Time.deltaTime;
            missingRamp = Mathf.MoveTowards(missingRamp, target, step);

            // 서 있는 상태의 비중만큼만 낮춘다. Crawl·Dead는 바닥에 디딜 다리가 없으므로 0이고,
            // 상태 전환 중에는 Animator의 전환 진행도를 그대로 따라가 자세와 골반 높이가 함께 바뀐다.
            drop = missingRamp * UprightWeight();
        }

        private float UprightWeight() =>
            1f - AnimatorStates.Weight(animator, AnimatorStates.Crawl, AnimatorStates.Dead);

        private void OnAnimatorIK(int layerIndex)
        {
            // 꺼져 있거나 아직 Start 전이면 다리 정보가 없다.
            if (layerIndex != 0 || !isActiveAndEnabled || legs[0].Hip == null)
                return;

            float upright = animator.isActiveAndEnabled ? UprightWeight() : 0f;
            UpdateSlopeOffsets(upright);

            // 경사면에서 낮은 쪽 발이 바닥에 닿도록 그만큼 골반을 더 내린다.
            // 그래도 발까지 다리가 다 펴져야 닿는다면(reachDrop) 조금 더 내려 무릎이 뒤로 꺾이지 않게 한다.
            float slopeDrop = Mathf.Max(0f, -Mathf.Min(legs[0].SlopeOffset, legs[1].SlopeOffset));
            float totalDrop = drop + slopeDrop + reachDrop * upright;
            bool slope = Mathf.Abs(legs[0].SlopeOffset) > 0.005f || Mathf.Abs(legs[1].SlopeOffset) > 0.005f;

            if (totalDrop <= 0f && !slope)
            {
                for (int i = 0; i < legs.Length; i++)
                {
                    animator.SetIKPositionWeight(legs[i].Goal, 0f);
                    animator.SetIKRotationWeight(legs[i].Goal, 0f);
                    animator.SetIKHintPositionWeight(legs[i].KneeHint, 0f);
                }
                reachDrop = Mathf.MoveTowards(reachDrop, 0f, Time.deltaTime);
                appliedDrop = 0f;
                return;
            }

            animator.bodyPosition -= transform.up * totalDrop;

            // 각 발(발이 없으면 발목)을 그 자리 바닥 높이로 옮긴다.
            //  - 경사: 루트 바닥보다 높은/낮은 만큼 올리거나 내리고, 발바닥을 경사면에 맞춘다.
            //  - 발이 잘림: 발이 없는 다리는 발목 높이만큼 더 내려와 발목이 바닥에 닿고,
            //    발이 남은 다리는 그 자리에 고정되어 무릎을 굽힌다.
            //  - 무릎은 항상 몸 앞쪽으로 굽도록 방향(Hint)을 준다.
            float ratio = 0f;
            float maxMissing = Mathf.Max(MissingLength(legs[0]), MissingLength(legs[1]));
            if (maxMissing > 0f)
                ratio = drop / maxMissing;
            float overReach = 0f;
            for (int i = 0; i < legs.Length; i++)
            {
                float lower = MissingLength(legs[i]) * ratio - legs[i].SlopeOffset;
                Vector3 animated = animator.GetIKPosition(legs[i].Goal);
                Vector3 target = animated - transform.up * lower;
                Quaternion align = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, legs[i].Normal, upright));
                animator.SetIKPosition(legs[i].Goal, target);
                animator.SetIKRotation(legs[i].Goal, align * animator.GetIKRotation(legs[i].Goal));
                animator.SetIKPositionWeight(legs[i].Goal, 1f);
                animator.SetIKRotationWeight(legs[i].Goal, 1f);

                // 직전 프레임 골반 위치에 이번 프레임에 더 내린 만큼을 반영해 고관절 위치를 어림한다.
                Vector3 hip = legs[i].Hip.position - transform.up * (totalDrop - appliedDrop);
                animator.SetIKHintPosition(legs[i].KneeHint, Vector3.Lerp(hip, target, 0.5f) + transform.forward * (legs[i].Length * 0.5f));
                animator.SetIKHintPositionWeight(legs[i].KneeHint, 1f);

                // 걷기 동작은 원래 다리를 거의 다 편다. 애니메이션보다 더 멀리, 그리고 한계보다 멀리 닿아야 할 때만 내린다.
                if (MissingLength(legs[i]) <= 0f)
                {
                    // 애니메이션 그대로였다면 고관절은 지금보다 totalDrop만큼 위에 있었다.
                    float animatedReach = Vector3.Distance(hip + transform.up * totalDrop, animated);
                    float allowed = Mathf.Max(legs[i].Length * maxReach, animatedReach);
                    overReach = Mathf.Max(overReach, Vector3.Distance(hip, target) - allowed);
                }
            }

            appliedDrop = totalDrop;
            // 닿지 않는 만큼은 다음 프레임부터 골반을 더 내리고, 여유가 생기면 천천히 되돌린다.
            float reachTarget = Mathf.Clamp(reachDrop + overReach, 0f, maxSlopeOffset * scale);
            reachDrop = Mathf.MoveTowards(reachDrop, reachTarget, (overReach > 0f ? 2f : 0.5f) * Time.deltaTime);
        }

        // 애니메이션의 발 위치 아래 바닥이 루트 바닥(캐릭터가 선 높이)보다 얼마나 높은지 잰다.
        // 평지에서는 0이므로 기존 동작과 같다.
        private void UpdateSlopeOffsets(float upright)
        {
            float rootGround = transform.position.y;
            for (int i = 0; i < legs.Length; i++)
            {
                float target = 0f;
                Vector3 normal = Vector3.up;
                // 수평 위치만 발에서 가져오고 높이는 루트 기준으로 쏜다. 발 높이에서 쏘면 IK로 내린 발 아래를
                // 다시 읽어 보정이 계속 커진다.
                Vector3 probe = animator.GetIKPosition(legs[i].Goal);
                probe.y = rootGround;
                if (upright > 0f && GroundProbe.TryGetHeight(transform, probe, (maxSlopeOffset + 0.3f) * scale, (maxSlopeOffset + 0.3f) * scale,
                        out float ground, out Vector3 hitNormal))
                {
                    target = Mathf.Clamp(ground - rootGround, -maxSlopeOffset * scale, maxSlopeOffset * scale) * upright;
                    normal = hitNormal;
                }

                legs[i].SlopeOffset = Mathf.SmoothDamp(legs[i].SlopeOffset, target, ref legs[i].SlopeVelocity, slopeSmoothing);
                legs[i].Normal = Vector3.Slerp(legs[i].Normal == Vector3.zero ? Vector3.up : legs[i].Normal, normal, 0.3f);
            }
        }
    }
}
