using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// Y Bot 체격을 1로 본 상대 체격. m 단위 설정값(Y Bot 기준)에 곱해 다른 아바타에도 맞춘다.
    /// </summary>
    public static class BodyScale
    {
        /// <summary>Y Bot Humanoid Avatar의 humanScale</summary>
        public const float ReferenceHumanScale = 1.035f;

        public static float Of(Animator animator) =>
            animator != null && animator.isHuman && animator.humanScale > 0f
                ? animator.humanScale / ReferenceHumanScale
                : 1f;
    }
}
