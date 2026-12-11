using System;
using System.Collections.Generic;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 본(Transform)이 어느 신체 부위에 속하는지 결정한다.
    /// 부위마다 루트 본만 지정하면 그 아래 계층 전체가 해당 부위가 된다.
    /// 루트가 중첩되면 가장 가까운 조상 루트가 우선한다. (예: Hips 아래의 LeftUpLeg)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BodyPartMap : MonoBehaviour
    {
        [Serializable]
        public sealed class PartDefinition
        {
            public BodyPart part;

            [Tooltip("이 본과 모든 하위 본이 이 부위에 속합니다.")]
            public Transform rootBone;

            [Tooltip("이 본들 중 하나라도 크게 손실되면 면적 손실률과 관계없이 부위를 파괴 상태로 봅니다. (예: 손, 발)")]
            public Transform[] criticalBones = Array.Empty<Transform>();
        }

        [SerializeField]
        private List<PartDefinition> parts = new();

        private readonly Dictionary<Transform, BodyPart> resolveCache = new();
        private Dictionary<Transform, BodyPart> roots;

        public IReadOnlyList<PartDefinition> Parts => parts;

        /// <summary>
        /// 본이 속한 부위를 반환한다. 어느 루트 아래에도 없으면 None.
        /// </summary>
        public BodyPart Resolve(Transform bone)
        {
            if (bone == null)
                return BodyPart.None;

            if (resolveCache.TryGetValue(bone, out BodyPart cached))
                return cached;

            EnsureRoots();

            BodyPart result = BodyPart.None;
            for (Transform current = bone; current != null; current = current.parent)
            {
                if (roots.TryGetValue(current, out BodyPart part))
                {
                    result = part;
                    break;
                }

                if (current == transform)
                    break;
            }

            resolveCache[bone] = result;
            return result;
        }

        public PartDefinition GetDefinition(BodyPart part)
        {
            foreach (PartDefinition definition in parts)
            {
                if (definition != null && definition.part == part)
                    return definition;
            }

            return null;
        }

        /// <summary>
        /// 코드나 테스트에서 부위 정의를 교체한다. 캐시도 초기화된다.
        /// </summary>
        public void SetDefinitions(IEnumerable<PartDefinition> definitions)
        {
            parts = new List<PartDefinition>(definitions);
            InvalidateCache();
        }

        public void InvalidateCache()
        {
            resolveCache.Clear();
            roots = null;
        }

        public bool TryValidate(out string error)
        {
            var seen = new HashSet<BodyPart>();
            foreach (PartDefinition definition in parts)
            {
                if (definition == null || definition.part == BodyPart.None)
                {
                    error = "부위가 None인 정의가 있습니다.";
                    return false;
                }

                if (definition.rootBone == null)
                {
                    error = $"{definition.part}의 Root Bone이 비어 있습니다.";
                    return false;
                }

                if (!seen.Add(definition.part))
                {
                    error = $"{definition.part} 부위가 두 번 정의되었습니다.";
                    return false;
                }
            }

            error = null;
            return true;
        }

        [ContextMenu("Auto Assign (Mixamo Bone Names)")]
        public void AssignFromMixamoNames()
        {
            Transform Find(string boneName) => FindBoneBySuffix(transform, boneName);

            AssignParts(
                Find("Hips"),
                Find("Neck"), Find("Head"),
                Find("LeftArm"), Find("LeftHand"),
                Find("RightArm"), Find("RightHand"),
                Find("LeftUpLeg"), Find("LeftFoot"),
                Find("RightUpLeg"), Find("RightFoot"),
                "Mixamo 본 이름");
        }

        [ContextMenu("Auto Assign (Humanoid Avatar)")]
        private void AssignFromOwnHumanoid()
        {
            AssignFromHumanoid(GetComponentInChildren<Animator>());
        }

        /// <summary>
        /// Humanoid Avatar의 본 정의로 부위를 지정한다. 본 이름 규칙과 무관하게 동작한다.
        /// </summary>
        public bool AssignFromHumanoid(Animator animator)
        {
            if (animator == null || !animator.isHuman)
            {
                Debug.LogWarning("Humanoid Avatar가 설정된 Animator가 필요합니다.", this);
                return false;
            }

            Transform Bone(HumanBodyBones bone) => animator.GetBoneTransform(bone);

            AssignParts(
                Bone(HumanBodyBones.Hips),
                Bone(HumanBodyBones.Neck) ?? Bone(HumanBodyBones.Head), Bone(HumanBodyBones.Head),
                Bone(HumanBodyBones.LeftUpperArm), Bone(HumanBodyBones.LeftHand),
                Bone(HumanBodyBones.RightUpperArm), Bone(HumanBodyBones.RightHand),
                Bone(HumanBodyBones.LeftUpperLeg), Bone(HumanBodyBones.LeftFoot),
                Bone(HumanBodyBones.RightUpperLeg), Bone(HumanBodyBones.RightFoot),
                "Humanoid Avatar");
            return TryValidate(out _);
        }

        private void AssignParts(
            Transform hips,
            Transform neck, Transform head,
            Transform leftUpperArm, Transform leftHand,
            Transform rightUpperArm, Transform rightHand,
            Transform leftUpperLeg, Transform leftFoot,
            Transform rightUpperLeg, Transform rightFoot,
            string source)
        {
            parts = new List<PartDefinition>
            {
                Define(BodyPart.Torso, hips),
                Define(BodyPart.Head, neck, head),
                Define(BodyPart.LeftArm, leftUpperArm),
                Define(BodyPart.RightArm, rightUpperArm),
                Define(BodyPart.LeftLeg, leftUpperLeg),
                Define(BodyPart.RightLeg, rightUpperLeg),
                Define(BodyPart.LeftHand, leftHand),
                Define(BodyPart.RightHand, rightHand),
                Define(BodyPart.LeftFoot, leftFoot),
                Define(BodyPart.RightFoot, rightFoot)
            };

            InvalidateCache();

            if (!TryValidate(out string error))
                Debug.LogWarning($"{source} 기준 부위 자동 지정이 일부 실패했습니다: {error}", this);
            else
                Debug.Log($"{source} 기준으로 {parts.Count}개 부위를 지정했습니다.", this);
        }

        private static PartDefinition Define(BodyPart part, Transform root, Transform critical = null)
        {
            return new PartDefinition
            {
                part = part,
                rootBone = root,
                criticalBones = critical != null ? new[] { critical } : Array.Empty<Transform>()
            };
        }

        /// <summary>
        /// "mixamorig:LeftArm"처럼 접두사가 붙은 이름도 ':' 뒤 부분으로 비교한다.
        /// </summary>
        public static Transform FindBoneBySuffix(Transform root, string boneName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                string name = child.name;
                int separator = name.LastIndexOf(':');
                string shortName = separator >= 0 ? name.Substring(separator + 1) : name;
                if (string.Equals(shortName, boneName, StringComparison.Ordinal))
                    return child;
            }

            return null;
        }

        private void EnsureRoots()
        {
            if (roots != null)
                return;

            roots = new Dictionary<Transform, BodyPart>();
            foreach (PartDefinition definition in parts)
            {
                if (definition?.rootBone != null && definition.part != BodyPart.None)
                    roots[definition.rootBone] = definition.part;
            }
        }

        private void OnValidate()
        {
            InvalidateCache();
        }
    }
}
