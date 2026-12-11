using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>
    /// 고정 바닥 위의 독립된 장식용 테스트 파편에만 붙인다.
    /// 상호작용/지지 역할이 없다는 제작자의 명시적 허용이지 자동 안전 증명은 아니다.
    /// Fragment와 같은 루트에 추가. Update/OnDisable에서 등록을 변경하지 않는다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Fragment))]
    public sealed class FragmentDormancyPermission : MonoBehaviour
    {
        [SerializeField, Tooltip("장식용이며 비활성 중 충돌이 없어도 되는 대상에만 체크")]
        private bool allowDormancy;
        // Inactive에서는 isActiveAndEnabled가 false이므로 enabled와 명시적 허용을 읽는다.
        public bool IsAllowed => enabled && allowDormancy;
        /// <summary>Explicit caller opt-in. Does not bypass the policy's safety checks.</summary>
        public void SetAllowed(bool allowed) => allowDormancy = allowed;
    }
}
