using UnityEngine;
using UnityEngine.InputSystem;

public sealed class FractureTestTrigger : MonoBehaviour
{
    private void Update()
    {
        if (Keyboard.current?.spaceKey.wasPressedThisFrame != true)
            return;

        foreach (Fracture target in GetComponentsInChildren<Fracture>())
            target.CauseFracture();

        foreach (CharacterDestructionController target in
                 FindObjectsByType<CharacterDestructionController>(FindObjectsSortMode.None))
            target.TestSliceSkinnedMeshRenderers();
    }
}
