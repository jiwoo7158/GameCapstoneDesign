using Capstone.CharacterDamage;
using Capstone.Fragments;
using TMPro;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>FinalScene의 시연 입력만 연결합니다. 절단·손상·파편 정책은 기존 컴포넌트가 처리합니다.</summary>
[DefaultExecutionOrder(-100)]
public sealed class FinalSceneDemoController : MonoBehaviour
{
    [SerializeField] private FractureProjectileTestLauncher[] projectileLaunchers;
    [SerializeField] private BodyDamageLocomotion[] characters;
    [SerializeField] private TMP_Text projectileStatus;
    [SerializeField] private TMP_Text characterStatus;
    [SerializeField] private TMP_Text debrisStatus;
    [SerializeField] private FragmentManager fragmentManager;
    [SerializeField] private FragmentVisibilityPolicy visibilityPolicy;
    [SerializeField] private FragmentLifecycleController lifecycle;
    [SerializeField, Min(0.25f)] private float patrolHalfLength = 1.2f;
    [SerializeField, Range(0.1f, 1f)] private float movementInput = 0.45f;
    [SerializeField] private bool patrolEnabled = true;
    [SerializeField, Min(0.1f)] private float cameraMoveSpeed = 4f;
    [SerializeField, Min(0.01f)] private float cameraLookSensitivity = 0.12f;

    private Vector3[] patrolCenters;
    private int[] patrolDirections;
    private BodyDamageModel[] damageModels;
    private int selectedProjectile;
    private float nextStatusUpdate;

    public int SelectedProjectile => selectedProjectile;
    public bool PatrolEnabled => patrolEnabled;

    private void Awake()
    {
        int count = characters == null ? 0 : characters.Length;
        patrolCenters = new Vector3[count];
        patrolDirections = new int[count];
        damageModels = new BodyDamageModel[count];
        for (int i = 0; i < count; i++)
        {
            if (characters[i] == null) continue;
            patrolCenters[i] = characters[i].transform.position;
            patrolDirections[i] = -1;
            damageModels[i] = characters[i].GetComponent<BodyDamageModel>();
        }
        SelectProjectile(0);
    }

    public void SelectProjectile(int index)
    {
        if (projectileLaunchers == null || index < 0 || index >= projectileLaunchers.Length ||
            projectileLaunchers[index] == null) return;
        selectedProjectile = index;
        // Launcher의 기존 FireAt을 재사용합니다. 카메라 입력은 이 컴포넌트만
        // 처리하여 세 Launcher의 이동 중복과 전환 시 이전 yaw 복원을 막습니다.
        for (int i = 0; i < projectileLaunchers.Length; i++)
            if (projectileLaunchers[i] != null) projectileLaunchers[i].enabled = false;
        if (projectileStatus != null)
            projectileStatus.text = "PROJECTILE  /  " + (index == 0 ? "[1] PENETRATION" :
                index == 1 ? "[2] BLUNT" : "[3] BLADE") + "\n1 / 2 / 3  SELECT     F  FIRE";
    }

    public void SetPatrolEnabled(bool value)
    {
        patrolEnabled = value;
        if (!value && characters != null)
            foreach (var character in characters)
                if (character != null) character.SetMoveInput(Vector3.zero);
        nextStatusUpdate = 0f;
    }

    private void Update()
    {
        Vector3 movement = Vector3.zero;
        Vector2 look = Vector2.zero;
        bool looking = false, fast = false, firing = false;
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame) SelectProjectile(0);
            if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame) SelectProjectile(1);
            if (keyboard.digit3Key.wasPressedThisFrame || keyboard.numpad3Key.wasPressedThisFrame) SelectProjectile(2);
            if (keyboard.pKey.wasPressedThisFrame) SetPatrolEnabled(!patrolEnabled);
            movement = new Vector3((keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f),
                (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f),
                (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f));
            fast = keyboard.leftShiftKey.isPressed;
            firing = keyboard.fKey.wasPressedThisFrame;
        }
        var mouse = Mouse.current;
        looking = mouse != null && mouse.rightButton.isPressed;
        if (looking) look = mouse.delta.ReadValue() * cameraLookSensitivity;
#else
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) SelectProjectile(0);
        if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) SelectProjectile(1);
        if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) SelectProjectile(2);
        if (Input.GetKeyDown(KeyCode.P)) SetPatrolEnabled(!patrolEnabled);
        movement = new Vector3(Input.GetAxisRaw("Horizontal"),
            (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f), Input.GetAxisRaw("Vertical"));
        fast = Input.GetKey(KeyCode.LeftShift);
        firing = Input.GetKeyDown(KeyCode.F);
        looking = Input.GetMouseButton(1);
        if (looking) look = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 2f;
#endif
        transform.position += (transform.right * movement.x + Vector3.up * movement.y + transform.forward * movement.z).normalized *
            (cameraMoveSpeed * (fast ? 2f : 1f) * Time.deltaTime);
        if (looking)
        {
            Vector3 angles = transform.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x) - look.y, -85f, 85f);
            transform.rotation = Quaternion.Euler(pitch, angles.y + look.x, 0f);
        }
        if (firing && projectileLaunchers != null && selectedProjectile < projectileLaunchers.Length &&
            projectileLaunchers[selectedProjectile] != null)
            projectileLaunchers[selectedProjectile].FireAt(transform.position, transform.rotation);
        for (int i = 0; i < patrolCenters.Length; i++)
        {
            var character = characters[i];
            if (character == null) continue;
            if (!patrolEnabled || (damageModels[i] != null && damageModels[i].Capabilities.IsDead))
            {
                character.SetMoveInput(Vector3.zero);
                continue;
            }
            float offset = character.transform.position.z - patrolCenters[i].z;
            if (patrolDirections[i] > 0 && offset >= patrolHalfLength) patrolDirections[i] = -1;
            else if (patrolDirections[i] < 0 && offset <= -patrolHalfLength) patrolDirections[i] = 1;
            character.SetMoveInput(Vector3.forward * (patrolDirections[i] * movementInput));
        }
        if (Time.unscaledTime < nextStatusUpdate) return;
        nextStatusUpdate = Time.unscaledTime + 0.25f;
        if (characterStatus != null)
        {
            string text = "NPC PATROL " + (patrolEnabled ? "ON" : "PAUSED") + "  /  P TO TOGGLE";
            for (int i = 0; i < damageModels.Length; i++)
            {
                if (damageModels[i] == null) continue;
                var state = damageModels[i].Capabilities;
                text += "\n" + (char)('A' + i) + "  " + (state.IsDead ? "DEAD / RAGDOLL" : state.Locomotion.ToString().ToUpperInvariant()) +
                    "  /  SPEED x" + state.MoveSpeedMultiplier.ToString("0.0");
            }
            characterStatus.text = text;
        }
        if (debrisStatus != null && fragmentManager != null && visibilityPolicy != null && lifecycle != null)
            debrisStatus.text = "DEBRIS DEMO / 80 TEST CUBES\nREGISTERED " + fragmentManager.RegisteredCount +
                "   DORMANT " + visibilityPolicy.InactiveCount + "\nRESTORED " + lifecycle.RestoreTransitions;
    }

    private void OnDisable()
    {
        if (characters == null) return;
        foreach (var character in characters)
            if (character != null) character.SetMoveInput(Vector3.zero);
    }
}
