using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 이동 레이어(0번)의 상태 이름 해시와 상태 비중 계산.
    /// 매 프레임 이름 문자열로 비교하지 않도록 해시를 미리 구해 둔다.
    /// </summary>
    public static class AnimatorStates
    {
        public static readonly int Crawl = Animator.StringToHash("Crawl");
        public static readonly int Dead = Animator.StringToHash("Dead");

        /// <summary>
        /// 0번 레이어가 지정한 상태(a 또는 b)에 있는 정도. 전환 중이면 진행도만큼 섞는다.
        /// </summary>
        public static float Weight(Animator animator, int a, int b = 0)
        {
            float current = Is(animator.GetCurrentAnimatorStateInfo(0), a, b);
            if (!animator.IsInTransition(0))
                return current;

            float next = Is(animator.GetNextAnimatorStateInfo(0), a, b);
            float t = Mathf.Clamp01(animator.GetAnimatorTransitionInfo(0).normalizedTime);
            return Mathf.Lerp(current, next, t);
        }

        private static float Is(in AnimatorStateInfo state, int a, int b)
        {
            int hash = state.shortNameHash;
            return hash == a || (b != 0 && hash == b) ? 1f : 0f;
        }
    }
}
