using UnityEngine;

namespace Capstone.Fragments
{
    /// <summary>Explicit gameplay consent to permanently retire decorative debris. Independent of reversible Dormancy.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Fragment))]
    public sealed class FragmentRetirementPermission : MonoBehaviour
    {
        [SerializeField, Tooltip("장식 파편이며 수명 이후 영구 회수되어도 되는 경우에만 허용")]
        private bool allowRetirement;
        public bool IsAllowed => enabled && allowRetirement;
        public void SetAllowed(bool value) => allowRetirement = value;
    }
}
