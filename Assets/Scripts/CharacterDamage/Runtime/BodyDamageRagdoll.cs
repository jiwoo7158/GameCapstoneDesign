using System.Collections.Generic;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 사망하는 순간 Animator를 끄고 래그돌 물리로 바꿔, 그때의 자세 그대로 쓰러지게 한다.
    /// Death 클립은 서 있는 자세에서 시작하므로 기어가거나 누운 상태에서 죽으면 일어났다가 쓰러지는데,
    /// 래그돌은 현재 자세에서 이어지므로 어떤 상태에서 죽어도 자연스럽다.
    ///
    /// 시작할 때 Humanoid 본 11개에 Rigidbody와 CharacterJoint를 만들고, 살아 있는 동안은 Kinematic으로 두어
    /// 애니메이션이 움직인다. 본에 붙은 기존 Collider(파괴 쪽 히트박스)는 그대로 쓰고, 없을 때만 새로 만든다.
    /// 떨어져 나가 숨긴 본은 물리에서 뺀다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    public sealed class BodyDamageRagdoll : MonoBehaviour
    {
        private struct BoneSpec
        {
            public HumanBodyBones Bone;
            public HumanBodyBones Parent;
            public HumanBodyBones Child;   // Collider 크기를 정할 다음 본 (없으면 None)
            public float MassShare;
            public Axis TwistAxis;         // 캐릭터 기준 축
            public Axis SwingAxis;
            public float LowTwist, HighTwist, Swing;
        }

        private enum Axis { Right, Up, Forward }

        // Unity Ragdoll Wizard와 같은 관절 축·제한값을 Humanoid 본에 맞춘 것.
        private static readonly BoneSpec[] Specs =
        {
            Spec(HumanBodyBones.Hips, HumanBodyBones.LastBone, HumanBodyBones.Spine, 0.20f, Axis.Right, Axis.Forward, 0, 0, 0),
            Spec(HumanBodyBones.Spine, HumanBodyBones.Hips, HumanBodyBones.Neck, 0.20f, Axis.Right, Axis.Forward, -20, 20, 10),
            Spec(HumanBodyBones.Head, HumanBodyBones.Spine, HumanBodyBones.LastBone, 0.08f, Axis.Right, Axis.Forward, -40, 25, 25),
            Spec(HumanBodyBones.LeftUpperArm, HumanBodyBones.Spine, HumanBodyBones.LeftLowerArm, 0.05f, Axis.Right, Axis.Forward, -70, 10, 50),
            Spec(HumanBodyBones.RightUpperArm, HumanBodyBones.Spine, HumanBodyBones.RightLowerArm, 0.05f, Axis.Right, Axis.Forward, -70, 10, 50),
            Spec(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand, 0.03f, Axis.Forward, Axis.Up, -90, 0, 0),
            Spec(HumanBodyBones.RightLowerArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand, 0.03f, Axis.Forward, Axis.Up, -90, 0, 0),
            Spec(HumanBodyBones.LeftUpperLeg, HumanBodyBones.Hips, HumanBodyBones.LeftLowerLeg, 0.12f, Axis.Right, Axis.Forward, -20, 70, 30),
            Spec(HumanBodyBones.RightUpperLeg, HumanBodyBones.Hips, HumanBodyBones.RightLowerLeg, 0.12f, Axis.Right, Axis.Forward, -20, 70, 30),
            Spec(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot, 0.05f, Axis.Right, Axis.Forward, -80, 0, 0),
            Spec(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightFoot, 0.05f, Axis.Right, Axis.Forward, -80, 0, 0),
        };

        private static BoneSpec Spec(HumanBodyBones bone, HumanBodyBones parent, HumanBodyBones child, float mass,
            Axis twist, Axis swing, float low, float high, float swingLimit) => new BoneSpec
        {
            Bone = bone, Parent = parent, Child = child, MassShare = mass,
            TwistAxis = twist, SwingAxis = swing, LowTwist = low, HighTwist = high, Swing = swingLimit
        };

        [SerializeField, Min(1f), Tooltip("래그돌 전체 질량 (Y Bot 기준 kg, 체격의 세제곱에 비례)")]
        private float totalMass = 60f;

        [Header("사망 넉백")]
        [SerializeField, Min(0f), Tooltip("맞은 뒤 이 시간(초) 안에 죽으면 맞은 방향으로 민다")]
        private float knockbackWindow = 0.5f;

        [SerializeField, Min(0f), Tooltip("파괴 시스템이 넘긴 충격 세기 1당 충격량 (N·s)")]
        private float knockbackPerStrength = 2f;

        [SerializeField, Min(0f), Tooltip("한 번에 줄 수 있는 최대 충격량 (N·s)")]
        private float maxKnockback = 60f;

        [SerializeField, Range(0f, 1f), Tooltip("맞은 부위 외에 골반에도 나눠 줄 비율")]
        private float bodyShare = 0.5f;

        private BodyDamageModel model;
        private Animator animator;
        private float scale = 1f; // Y Bot 대비 체격

        private readonly List<Part> parts = new();
        private bool isRagdoll;

        private sealed class Part
        {
            public Transform Bone;
            public Rigidbody Body;
            public CharacterJoint Joint;
            public Vector3 PreviousPosition;
            public Vector3 Velocity;
        }

        /// <summary>래그돌 물리로 전환됐는지</summary>
        public bool IsRagdoll => isRagdoll;

        /// <summary>래그돌 본의 Rigidbody 목록</summary>
        public IEnumerable<Rigidbody> Bodies
        {
            get
            {
                foreach (Part part in parts)
                    yield return part.Body;
            }
        }

        private void Awake()
        {
            model = GetComponent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
            scale = BodyScale.Of(animator);
            if (animator == null || !animator.isHuman)
            {
                Debug.LogWarning("Humanoid Animator가 없어 래그돌을 만들지 않습니다.", this);
                enabled = false;
                return;
            }

            Build();
        }

        private void OnEnable()
        {
            if (model == null)
                return;
            model.CapabilitiesChanged += OnCapabilitiesChanged;
            model.DetachedBonesChanged += OnDetachedBonesChanged;
        }

        private void OnDisable()
        {
            if (model == null)
                return;
            model.CapabilitiesChanged -= OnCapabilitiesChanged;
            model.DetachedBonesChanged -= OnDetachedBonesChanged;
        }

        private void Start()
        {
            // 처음부터 죽은 상태로 시작하는 경우
            if (model.Capabilities.IsDead)
                ragdollRequested = true;
        }

        // 래그돌로 바뀌는 순간 애니메이션이 움직이던 속도를 이어받기 위해 본 속도를 기록한다.
        private void LateUpdate()
        {
            if (isRagdoll || Time.deltaTime <= 0f)
                return;

            foreach (Part part in parts)
            {
                Vector3 position = part.Bone.position;
                part.Velocity = (position - part.PreviousPosition) / Time.deltaTime;
                part.PreviousPosition = position;
            }
        }

        // 사망과 절단은 투사체 충돌 처리 도중에 일어나므로, 그 안에서는 관절을 지울 수 없다.
        // 표시만 해 두고 다음 Update에서 처리한다.
        private void OnCapabilitiesChanged(BodyCapabilities capabilities)
        {
            if (capabilities.IsDead)
                ragdollRequested = true;
        }

        private void OnDetachedBonesChanged()
        {
            detachedDirty = true;
        }

        private bool ragdollRequested;
        private bool detachedDirty;

        private void Update()
        {
            if (ragdollRequested && !isRagdoll)
                EnableRagdoll();
            else if (detachedDirty && isRagdoll)
                RemoveDetachedParts();
            detachedDirty = false;
        }

        /// <summary>
        /// Animator를 끄고 물리로 쓰러지게 한다. 한 번 바뀌면 되돌리지 않는다.
        /// 물리 충돌 콜백 안에서는 호출하지 않는다(관절을 지울 수 없음). 사망은 다음 Update에서 자동으로 호출된다.
        /// </summary>
        public void EnableRagdoll()
        {
            if (isRagdoll || parts.Count == 0)
                return;

            isRagdoll = true;
            animator.enabled = false;
            RemoveDetachedParts();

            foreach (Part part in parts)
            {
                if (part.Body.detectCollisions == false)
                    continue; // 떨어져 나가 물리에서 뺀 본

                part.Body.isKinematic = false;
                part.Body.interpolation = RigidbodyInterpolation.Interpolate;
                part.Body.linearVelocity = part.Velocity;
                part.Body.angularVelocity = Vector3.zero;
            }

            ApplyKnockback();
        }

        // 죽게 만든 타격의 위치·방향으로 래그돌을 민다. 파괴 시스템이 NotifyFracture로 넘긴 정보를 쓴다.
        private void ApplyKnockback()
        {
            if (model.LastFracture is not BodyFractureInfo hit || Time.time - model.LastFractureTime > knockbackWindow)
                return;

            Vector3 direction = hit.WorldDirection.sqrMagnitude > 1e-6f ? hit.WorldDirection.normalized : Vector3.zero;
            if (direction == Vector3.zero)
                return;

            float impulse = Mathf.Clamp(hit.Strength * knockbackPerStrength, 0f, maxKnockback);
            Part struck = NearestPart(hit.WorldHitPoint);
            if (struck != null)
                struck.Body.AddForceAtPosition(direction * impulse, hit.WorldHitPoint, ForceMode.Impulse);

            // 맞은 부위만 밀면 그 자리에서 꺾이기만 하므로 몸 전체에도 일부를 나눠 준다.
            Part hips = parts.Count > 0 ? parts[0] : null;
            if (hips != null && hips != struck && hips.Body.detectCollisions)
                hips.Body.AddForce(direction * (impulse * bodyShare), ForceMode.Impulse);

            LastKnockback = direction * impulse;
        }

        private Part NearestPart(Vector3 point)
        {
            Part best = null;
            float bestDistance = float.MaxValue;
            foreach (Part part in parts)
            {
                if (!part.Body.detectCollisions)
                    continue;
                float distance = Vector3.Distance(part.Bone.position, point);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = part;
                }
            }
            return best;
        }

        /// <summary>사망할 때 준 넉백 충격량 (방향 × 크기). 넉백이 없었으면 0.</summary>
        public Vector3 LastKnockback { get; private set; }

        // 숨긴 본은 크기가 0이라 물리에 두면 관절이 흔들린다. 관절을 끊고 물리에서 뺀다.
        private void RemoveDetachedParts()
        {
            foreach (Part part in parts)
            {
                if (!model.IsDetached(part.Bone) || part.Body.detectCollisions == false)
                    continue;

                if (part.Joint != null)
                {
                    DestroyImmediate(part.Joint);
                    part.Joint = null;
                }

                part.Body.isKinematic = true;
                part.Body.detectCollisions = false;
            }
        }

        private void Build()
        {
            var boneSet = new HashSet<Transform>();
            foreach (BoneSpec spec in Specs)
            {
                Transform bone = animator.GetBoneTransform(spec.Bone);
                if (bone != null)
                    boneSet.Add(bone);
            }

            var bodies = new Dictionary<HumanBodyBones, Rigidbody>();
            var ownColliders = new List<Collider>();

            foreach (BoneSpec spec in Specs)
            {
                Transform bone = animator.GetBoneTransform(spec.Bone);
                if (bone == null)
                    continue;

                if (!HasOwnCollider(bone, boneSet))
                    AddCollider(spec, bone);

                Rigidbody body = bone.GetComponent<Rigidbody>();
                if (body == null)
                    body = bone.gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.mass = totalMass * scale * scale * scale * spec.MassShare;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.maxDepenetrationVelocity = 1f; // 바닥과 조금 겹쳐 있어도 튀지 않고 천천히 빠져나오게 한다.
                bodies[spec.Bone] = body;

                CharacterJoint joint = null;
                if (spec.Parent != HumanBodyBones.LastBone && bodies.TryGetValue(spec.Parent, out Rigidbody parentBody))
                    joint = AddJoint(spec, bone, parentBody);

                parts.Add(new Part { Bone = bone, Body = body, Joint = joint, PreviousPosition = bone.position });
            }

            // 한 몸의 Collider끼리 겹쳐 밀어내지 않게 한다.
            foreach (Part part in parts)
            {
                foreach (Collider collider in part.Bone.GetComponentsInChildren<Collider>(true))
                {
                    if (OwnerBone(collider.transform, boneSet) == part.Bone)
                        ownColliders.Add(collider);
                }
            }

            for (int i = 0; i < ownColliders.Count; i++)
                for (int j = i + 1; j < ownColliders.Count; j++)
                    Physics.IgnoreCollision(ownColliders[i], ownColliders[j]);
        }

        // 이 본에 붙은 Collider가 있는지. 하위 래그돌 본 아래의 Collider는 그 본의 것이다.
        private static bool HasOwnCollider(Transform bone, HashSet<Transform> boneSet)
        {
            foreach (Collider collider in bone.GetComponentsInChildren<Collider>(true))
            {
                if (OwnerBone(collider.transform, boneSet) == bone)
                    return true;
            }
            return false;
        }

        private static Transform OwnerBone(Transform transform, HashSet<Transform> boneSet)
        {
            for (Transform current = transform; current != null; current = current.parent)
            {
                if (boneSet.Contains(current))
                    return current;
            }
            return null;
        }

        private void AddCollider(BoneSpec spec, Transform bone)
        {
            Transform child = spec.Child != HumanBodyBones.LastBone ? animator.GetBoneTransform(spec.Child) : null;
            var capsule = bone.gameObject.AddComponent<CapsuleCollider>();

            if (child == null)
            {
                // 머리: 목에서 머리까지 길이를 지름으로 한 구
                Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
                float size = neck != null ? Vector3.Distance(neck.position, bone.position) : 0.2f * scale;
                capsule.radius = Mathf.Max(size, 0.08f * scale);
                capsule.height = capsule.radius * 2f;
                capsule.center = bone.InverseTransformVector(transform.up * capsule.radius * 0.8f);
                return;
            }

            Vector3 local = bone.InverseTransformPoint(child.position);
            int direction = LargestAxis(local);
            float length = Mathf.Abs(local[direction]);
            capsule.direction = direction;
            capsule.center = local * 0.5f;
            capsule.height = length;
            capsule.radius = length * 0.18f;

            // 몸통은 길이보다 두께가 중요하다. 엎드린 자세에서 바닥에 파고들면 물리 전환 순간 튀어 오르므로
            // 실제 몸 두께(골반 폭의 절반 정도)에 맞춘다.
            if (spec.Bone == HumanBodyBones.Hips || spec.Bone == HumanBodyBones.Spine)
            {
                Transform leftLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform rightLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                float hipWidth = leftLeg != null && rightLeg != null ? Vector3.Distance(leftLeg.position, rightLeg.position) : 0.2f * scale;
                capsule.radius = hipWidth * 0.5f;
                capsule.height = Mathf.Max(length, capsule.radius * 2f);
            }
        }

        private static int LargestAxis(Vector3 v)
        {
            Vector3 a = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            return a.x >= a.y && a.x >= a.z ? 0 : a.y >= a.z ? 1 : 2;
        }

        private CharacterJoint AddJoint(BoneSpec spec, Transform bone, Rigidbody parentBody)
        {
            var joint = bone.gameObject.AddComponent<CharacterJoint>();
            joint.connectedBody = parentBody;
            joint.axis = bone.InverseTransformDirection(WorldAxis(spec.TwistAxis));
            joint.swingAxis = bone.InverseTransformDirection(WorldAxis(spec.SwingAxis));
            joint.lowTwistLimit = new SoftJointLimit { limit = spec.LowTwist };
            joint.highTwistLimit = new SoftJointLimit { limit = spec.HighTwist };
            joint.swing1Limit = new SoftJointLimit { limit = spec.Swing };
            joint.swing2Limit = new SoftJointLimit { limit = spec.Swing };
            joint.enableProjection = true;
            return joint;
        }

        private Vector3 WorldAxis(Axis axis) => axis switch
        {
            Axis.Right => transform.right,
            Axis.Up => transform.up,
            _ => transform.forward
        };
    }
}
