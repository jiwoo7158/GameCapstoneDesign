using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Capstone.Fragments
{
    /// <summary>우클릭 유지 중 비행 조작. 파편 정책이나 물리 상태는 변경하지 않는다.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class FragmentTestFlyCamera : MonoBehaviour
    {
        [SerializeField, Min(0.01f)] private float moveSpeed = 10f;
        [SerializeField, Min(1f)] private float fastMultiplier = 3f;
        [SerializeField, Min(0.001f), Tooltip("새 Input System 마우스 delta 픽셀당 회전 각도")]
        private float mouseSensitivity = 0.15f;
        [SerializeField, Min(0.001f), Tooltip("기존 Input Manager Mouse X/Y 축 단위당 회전 각도")]
        private float legacyMouseSensitivity = 2f;
        [SerializeField, Range(1f, 89f)] private float pitchLimit = 85f;

        private bool controlling;
        private bool waitForRelease;
        private bool focused = true;
        private CursorLockMode previousLock;
        private bool previousVisible;
        private float yaw;
        private float pitch;

        private void OnEnable()
        {
            focused = Application.isFocused;
            waitForRelease = false;
            SyncAngles();
        }

        private void SyncAngles()
        {
            Vector3 angles = transform.eulerAngles;
            yaw = angles.y;
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x), -pitchLimit, pitchLimit);
        }

        private void Update()
        {
            if (!focused) return;
            if (!ReadInput(out bool held, out bool escape, out Vector2 look,
                out Vector3 movement, out bool fast))
            {
                StopControl();
                return;
            }
            if (escape)
            {
                StopControl();
                waitForRelease = true;
                return;
            }
            if (!held)
            {
                StopControl();
                waitForRelease = false;
                return;
            }
            if (waitForRelease) return;
            if (!controlling)
            {
                previousLock = Cursor.lockState;
                previousVisible = Cursor.visible;
                SyncAngles();
                controlling = true;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                // 잠금 전환 프레임의 마우스 delta는 버린다.
                return;
            }
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                StopControl();
                waitForRelease = true;
                return;
            }

            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -pitchLimit, pitchLimit);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 direction = transform.right * movement.x + Vector3.up * movement.y
                + transform.forward * movement.z;
            direction = Vector3.ClampMagnitude(direction, 1f);
            transform.position += direction * moveSpeed * (fast ? fastMultiplier : 1f)
                * Time.unscaledDeltaTime;
        }

        private bool ReadInput(out bool held, out bool escape, out Vector2 look,
            out Vector3 movement, out bool fast)
        {
            held = escape = fast = false;
            look = Vector2.zero;
            movement = Vector3.zero;
#if ENABLE_INPUT_SYSTEM
            // Both 설정에서도 새 입력만 읽어 중복 회전을 방지한다.
            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            if (mouse == null || keyboard == null) return false;
            held = mouse.rightButton.isPressed;
            escape = keyboard.escapeKey.wasPressedThisFrame;
            if (!held) return true;
            look = mouse.delta.ReadValue() * mouseSensitivity;
            movement.x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            movement.y = (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f);
            movement.z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
            fast = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            return true;
#elif ENABLE_LEGACY_INPUT_MANAGER
            held = Input.GetMouseButton(1);
            escape = Input.GetKeyDown(KeyCode.Escape);
            if (!held) return true;
            look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"))
                * legacyMouseSensitivity;
            movement.x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            movement.y = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            movement.z = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
            fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            return true;
#else
            return false;
#endif
        }

        private void StopControl()
        {
            if (!controlling) return;
            controlling = false;
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (!hasFocus)
            {
                StopControl();
                waitForRelease = true;
            }
        }

        private void OnDisable() => StopControl();
    }
}
