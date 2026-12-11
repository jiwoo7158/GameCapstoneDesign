using System.Collections.Generic;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 떨어져 나간 본을 숨긴다. 남은 메시 조각은 Scale 0으로 접히고, 그 본의 히트박스도 꺼진다.
    /// 떨어진 파편은 캐릭터 계층 밖의 별도 오브젝트이므로 영향을 받지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyDamageModel))]
    public sealed class DetachedBoneHider : MonoBehaviour
    {
        private BodyDamageModel model;
        private readonly List<Transform> hiddenBones = new();

        private BodyDamageModel Model => model != null ? model : model = GetComponent<BodyDamageModel>();

        private void OnEnable()
        {
            Model.DetachedBonesChanged += Apply;
            Apply();
        }

        private void OnDisable()
        {
            Model.DetachedBonesChanged -= Apply;
        }

        /// <summary>Animator가 Scale을 덮어써도 스키닝 전에 다시 0으로 맞춘다.</summary>
        private void LateUpdate()
        {
            for (int i = 0; i < hiddenBones.Count; i++)
                hiddenBones[i].localScale = Vector3.zero;
        }

        public void Apply()
        {
            foreach (Transform bone in Model.DetachedBones)
            {
                if (bone == null || hiddenBones.Contains(bone))
                    continue;

                hiddenBones.Add(bone);
                bone.localScale = Vector3.zero;

                foreach (Collider hitbox in bone.GetComponentsInChildren<Collider>(true))
                    hitbox.enabled = false;
            }
        }
    }
}
