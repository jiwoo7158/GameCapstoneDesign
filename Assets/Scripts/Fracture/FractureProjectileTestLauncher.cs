using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Minimal scene launcher used to test projectile-driven local fracture.
/// </summary>
public sealed class FractureProjectileTestLauncher : MonoBehaviour
{
    [SerializeField]
    private GameObject projectilePrefab;

    [SerializeField, Min(0.1f)]
    private float launchSpeed = 15f;

    [SerializeField, Min(0.1f)]
    private float projectileLifetime = 5f;

    [SerializeField, Min(0.1f)]
    private float moveSpeed = 3f;

    [SerializeField, Min(0.01f)]
    private float lookSensitivity = 0.12f;

    private float yaw;
    private float pitch;

    private void Start()
    {
        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = angles.x;
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (keyboard == null)
        {
            return;
        }

        Vector3 movement = Vector3.zero;
        movement += transform.forward * ((keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f));
        movement += transform.right * ((keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f));
        movement += Vector3.up * ((keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f));
        float speed = keyboard.leftShiftKey.isPressed ? moveSpeed * 2f : moveSpeed;
        transform.position += movement.normalized * speed * Time.deltaTime;

        if (mouse != null && mouse.rightButton.isPressed)
        {
            Vector2 lookDelta = mouse.delta.ReadValue() * lookSensitivity;
            yaw += lookDelta.x;
            pitch = Mathf.Clamp(pitch - lookDelta.y, -85f, 85f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        bool firePressed = keyboard.fKey.wasPressedThisFrame;
#else
        float horizontal = Input.GetAxisRaw("Horizontal");
        float vertical = Input.GetAxisRaw("Vertical");
        float height = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
        Vector3 movement = transform.right * horizontal + transform.forward * vertical + Vector3.up * height;
        transform.position += movement.normalized * moveSpeed * Time.deltaTime;
        bool firePressed = Input.GetKeyDown(KeyCode.F);
#endif

        if (firePressed)
        {
            Fire();
        }
    }

    public bool CanFire => projectilePrefab != null;

    [ContextMenu("Fire Test Projectile")]
    private void Fire() => FireAt(transform.position, transform.rotation);

    public void FireAt(Vector3 position, Quaternion rotation)
    {
        if (projectilePrefab == null)
        {
            Debug.LogWarning("Projectile test launcher needs a projectile prefab.", this);
            return;
        }

        Vector3 direction = rotation * Vector3.forward;
        GameObject projectile = Instantiate(
            projectilePrefab,
            position + direction * 0.5f,
            Quaternion.LookRotation(direction));

        if (projectile.TryGetComponent(out Rigidbody projectileRigidbody))
        {
            projectileRigidbody.linearVelocity = direction * launchSpeed;
        }

        Destroy(projectile, projectileLifetime);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, 0.1f);
        Gizmos.DrawLine(transform.position, transform.position + transform.forward * 2f);
    }
}

