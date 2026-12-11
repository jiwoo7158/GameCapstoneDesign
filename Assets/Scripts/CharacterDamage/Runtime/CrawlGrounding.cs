using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 기어가는(Crawl) 동안 팔과 가슴이 바닥 아래로 파고들지 않게 자세를 보정한다.
    /// Crawl 클립은 다른 캐릭터에서 옮겨 온 것이라 Y Bot에서는 팔이 20~30cm, 몸을 끌어당길 때 가슴이
    /// 최대 20cm 바닥 아래로 내려간다. 다리는 바닥에 맞게 닿아 있으므로 몸 전체를 올리지 않고,
    /// 1) 가슴이 들어간 만큼 척추를 젖혀 상체를 올리고 2) 그래도 바닥 아래에 있는 손은 두 본 IK로 바닥에 짚게 한다.
    /// 다리가 긴 아바타는 같은 클립에서 골반이 높이 떠 엉덩이가 솟으므로, 그 전에 골반 평균 높이를
    /// Y Bot 비율로 내리고 바닥에 닿는 무릎은 허벅지를 눕혀 바닥 위에 둔다.
    ///
    /// 바닥 높이는 손·가슴 등 각 지점 아래로 레이캐스트해 따로 읽으므로 경사면에서도 맞는다.
    /// 자기 Collider와 굴러다니는 파편은 무시하고, 못 찾으면 캐릭터 루트 높이를 쓴다.
    /// 애니메이션이 본을 쓴 뒤인 LateUpdate에서 고치므로 보정이 다음 프레임에 쌓이지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    [DefaultExecutionOrder(-50)] // 래그돌이 본 속도를 기록하기 전에 자세를 고친다.
    public sealed class CrawlGrounding : MonoBehaviour
    {

        [SerializeField, Min(0f), Tooltip("가슴 본이 바닥에서 떨어져 있어야 하는 높이 (Y Bot 기준 m, 체격에 비례)")]
        private float chestClearance = 0.15f;

        [SerializeField, Min(0f), Tooltip("어깨·목·머리 본이 바닥에서 떨어져 있어야 하는 높이 (Y Bot 기준 m, 체격에 비례)")]
        private float upperClearance = 0.09f;

        [SerializeField, Min(0f), Tooltip("손목 본이 바닥에서 떨어져 있어야 하는 높이 (손바닥 두께, Y Bot 기준 m, 체격에 비례)")]
        private float palmClearance = 0.04f;

        [SerializeField, Min(0f), Tooltip("기어갈 때 골반 본의 평균 높이 (Y Bot 기준 m, 체격에 비례). 이보다 높이 뜨는 아바타는 내린다")]
        private float hipHeight = 0.22f;

        [SerializeField, Min(0f), Tooltip("무릎 본이 바닥에서 떨어져 있어야 하는 높이 (Y Bot 기준 m, 체격에 비례)")]
        private float kneeClearance = 0.09f;

        [SerializeField, Range(0f, 60f), Tooltip("상체를 젖힐 수 있는 최대 각도")]
        private float maxLiftAngle = 40f;

        [SerializeField, Min(0f), Tooltip("상체 올림을 부드럽게 따라가는 시간 (초)")]
        private float liftSmoothing = 0.08f;

        private BodyDamageModel model;
        private Animator animator;
        private float scale = 1f; // Y Bot 대비 체격

        private Transform hips, spine, chest, neck, head;
        private Arm left, right;
        private Transform leftThigh, leftKnee, rightThigh, rightKnee;

        private float hipAverage = -1f; // 기어가는 동안 골반 높이 이동 평균 (음수 = 아직 없음)
        private float hipDrop;

        /// <summary>이번 프레임에 골반을 내린 높이 (m)</summary>
        public float HipDrop => hipDrop;

        private float liftAngle;
        private float liftVelocity;

        /// <summary>이번 프레임에 상체를 젖힌 각도 (도)</summary>
        public float LiftAngle => liftAngle;

        private struct Arm
        {
            public Transform Upper, Lower, Hand;
        }

        private void Awake()
        {
            model = GetComponent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                enabled = false;
                return;
            }

            scale = BodyScale.Of(animator);
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null)
                chest = spine;
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            left = new Arm
            {
                Upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                Lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm),
                Hand = animator.GetBoneTransform(HumanBodyBones.LeftHand)
            };
            right = new Arm
            {
                Upper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm),
                Lower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm),
                Hand = animator.GetBoneTransform(HumanBodyBones.RightHand)
            };
            leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            rightKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        }

        private void LateUpdate()
        {
            float weight = animator.isActiveAndEnabled ? AnimatorStates.Weight(animator, AnimatorStates.Crawl) : 0f;
            if (weight <= 0f)
            {
                liftAngle = 0f;
                liftVelocity = 0f;
                hipAverage = -1f;
                hipDrop = 0f;
                return;
            }

            AlignToSlope(weight);
            LowerHips(weight);
            LiftUpperBody(weight);
            PlantHand(left, weight);
            PlantHand(right, weight);
        }

        // 경사면에서는 엎드린 몸 전체를 골반을 중심으로 경사 기울기에 맞춰 눕힌다.
        // 맞추지 않으면 오르막 앞쪽 바닥에 가슴이 계속 박혀 척추만 크게 젖히게 된다.
        private void AlignToSlope(float weight)
        {
            Vector3 normal = Vector3.up;
            float rise = 0f;
            if (GroundProbe.TryGetHeight(transform, hips.position, 0.6f * scale, 1.2f * scale, out float hipsGround, out Vector3 hitNormal))
            {
                normal = hitNormal;
                // 루트는 루트 바로 아래 바닥에 서 있지만 엎드린 몸은 루트보다 앞에 있다.
                // 오르막에서는 골반 아래 바닥이 그만큼 높으므로 몸 전체를 올린다.
                rise = Mathf.Clamp(hipsGround - transform.position.y, -0.5f * scale, 0.5f * scale);
            }
            slopeNormal = Vector3.Slerp(slopeNormal, normal, Mathf.Clamp01(Time.deltaTime * 8f));
            slopeRise = Mathf.Lerp(slopeRise, rise, Mathf.Clamp01(Time.deltaTime * 8f));

            if (Mathf.Abs(slopeRise) > 0.002f)
                hips.position += Vector3.up * (slopeRise * weight);

            Quaternion align = Quaternion.FromToRotation(Vector3.up, slopeNormal);
            if (Quaternion.Angle(Quaternion.identity, align) < 0.5f)
                return;
            hips.rotation = Quaternion.Slerp(Quaternion.identity, align, weight) * hips.rotation;
        }

        private Vector3 slopeNormal = Vector3.up;
        private float slopeRise;

        // 다리가 긴 아바타는 같은 Crawl 클립에서 골반이 Y Bot보다 높이 떠 엉덩이가 솟는다.
        // 골반의 평균 높이가 Y Bot 비율보다 높은 만큼 몸 전체를 내린다. 매 프레임 값이 아니라 평균과 비교하므로
        // 클립의 출렁임은 그대로 남는다. 내려서 바닥에 닿는 무릎은 허벅지를 눕혀 바닥 위에 둔다.
        private void LowerHips(float weight)
        {
            // 서 있다가 넘어가는 중에는 골반이 높으므로 Crawl로 완전히 넘어간 뒤의 높이만 평균에 넣는다.
            if (weight >= 0.99f)
            {
                float height = hips.position.y - GroundAt(hips.position);
                hipAverage = hipAverage < 0f ? height : Mathf.Lerp(hipAverage, height, Mathf.Clamp01(Time.deltaTime * 0.5f));
            }
            hipDrop = hipAverage < 0f ? 0f : Mathf.Max(0f, hipAverage - hipHeight * scale) * weight;
            if (hipDrop <= 0.002f)
                return;

            hips.position -= Vector3.up * hipDrop;
            KeepKneeAboveGround(leftThigh, leftKnee, weight);
            KeepKneeAboveGround(rightThigh, rightKnee, weight);
        }

        private void KeepKneeAboveGround(Transform thigh, Transform knee, float weight)
        {
            if (thigh == null || knee == null || IsHidden(knee))
                return;
            Vector3 kneePos = knee.position;
            float floor = GroundAt(kneePos) + kneeClearance * scale;
            if (kneePos.y >= floor)
                return;
            Vector3 hip = thigh.position;
            Vector3 lifted = kneePos + Vector3.up * ((floor - kneePos.y) * weight);
            thigh.rotation = Quaternion.FromToRotation(kneePos - hip, lifted - hip) * thigh.rotation;
        }

        // 가장 많이 들어간 상체 부위만큼 척추를 젖힌다. 골반과 다리는 그대로 둔다.
        private void LiftUpperBody(float weight)
        {
            float need = 0f;
            Vector3 lowest = chest.position;
            Check(chest, chestClearance * scale);
            Check(neck, upperClearance * scale);
            Check(head, upperClearance * scale);
            Check(left.Upper, upperClearance * scale);
            Check(right.Upper, upperClearance * scale);

            void Check(Transform bone, float clearance)
            {
                if (bone == null || IsHidden(bone))
                    return;
                float depth = GroundAt(bone.position) + clearance - bone.position.y;
                if (depth > need)
                {
                    need = depth;
                    lowest = bone.position;
                }
            }

            Vector3 arm = lowest - spine.position;
            Vector3 flat = Vector3.ProjectOnPlane(arm, Vector3.up);
            float reach = flat.magnitude;
            float target = 0f;
            if (need > 0f && reach > 0.05f)
                target = Mathf.Min(Mathf.Asin(Mathf.Clamp01(need / reach)) * Mathf.Rad2Deg, maxLiftAngle);

            // 파고들 때는 바로 올리고(늦으면 그만큼 박힌다), 내려놓을 때만 부드럽게 따라간다.
            if (target >= liftAngle || liftSmoothing <= 0f)
            {
                liftAngle = target;
                liftVelocity = 0f;
            }
            else
            {
                liftAngle = Mathf.SmoothDamp(liftAngle, target, ref liftVelocity, liftSmoothing);
            }
            if (liftAngle <= 0.01f || reach <= 0.05f)
                return;

            // 몸이 향한 방향(척추→아래로 들어간 부위)을 위로 들어 올리는 축
            Vector3 axis = Vector3.Cross(flat / reach, Vector3.up);
            spine.rotation = Quaternion.AngleAxis(liftAngle * weight, axis) * spine.rotation;
        }

        private void PlantHand(in Arm arm, float weight)
        {
            if (arm.Upper == null || arm.Lower == null || arm.Hand == null || IsHidden(arm.Lower) || IsHidden(arm.Hand))
                return;

            Vector3 hand = arm.Hand.position;
            float floor = GroundAt(hand) + palmClearance * scale;
            if (hand.y >= floor)
                return;

            Vector3 target = Vector3.Lerp(hand, new Vector3(hand.x, floor, hand.z), weight);
            SolveTwoBone(arm.Upper, arm.Lower, arm.Hand, target);

            // 손을 옮기면 앞뒤 위치도 조금 바뀐다. 경사면에서는 옮긴 자리 바닥이 더 높을 수 있으므로 한 번 더 맞춘다.
            hand = arm.Hand.position;
            floor = GroundAt(hand) + palmClearance * scale;
            if (hand.y < floor)
                SolveTwoBone(arm.Upper, arm.Lower, arm.Hand, Vector3.Lerp(hand, new Vector3(hand.x, floor, hand.z), weight));
        }

        // 상완·전완을 돌려 손이 target에 오게 한다. 팔꿈치는 원래 굽은 쪽으로 굽힌다.
        private static void SolveTwoBone(Transform upper, Transform lower, Transform end, Vector3 target)
        {
            Vector3 a = upper.position;
            Vector3 b = lower.position;
            Vector3 c = end.position;
            float ab = Vector3.Distance(a, b);
            float bc = Vector3.Distance(b, c);
            Vector3 toTarget = target - a;
            float distance = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(ab - bc) + 1e-4f, ab + bc - 1e-4f);
            if (toTarget.sqrMagnitude < 1e-8f)
                return;
            Vector3 direction = toTarget.normalized;

            Vector3 bendNormal = Vector3.Cross(direction, b - a);
            if (bendNormal.sqrMagnitude < 1e-8f)
                bendNormal = Vector3.Cross(direction, Vector3.up);
            bendNormal.Normalize();

            float cos = (ab * ab + distance * distance - bc * bc) / (2f * ab * distance);
            float angle = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 elbow = a + Quaternion.AngleAxis(angle, bendNormal) * direction * ab;

            upper.rotation = Quaternion.FromToRotation(b - a, elbow - a) * upper.rotation;
            b = lower.position;
            c = end.position;
            Vector3 hand = a + direction * distance;
            lower.rotation = Quaternion.FromToRotation(c - b, hand - b) * lower.rotation;
        }

        // 그 지점 아래 바닥 높이. 경사면에서는 손·가슴마다 바닥 높이가 다르다. 못 찾으면 캐릭터 루트 높이.
        private float GroundAt(Vector3 point)
        {
            return GroundProbe.TryGetHeight(transform, point, 0.6f * scale, 1.2f * scale, out float height, out _)
                ? height
                : transform.position.y;
        }

        private bool IsHidden(Transform bone) => model.IsDetached(bone);
    }
}
