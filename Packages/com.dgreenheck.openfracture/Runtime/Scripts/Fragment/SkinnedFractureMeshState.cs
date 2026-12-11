using UnityEngine;

//GameCapstoneDesign
/// <summary>
/// Stores the imported material-submesh count after a runtime mesh replaces the
/// original asset. This lets later fractures reuse one cut-face submesh instead
/// of treating old cut surfaces as new source materials.
/// </summary>
[DisallowMultipleComponent]
public sealed class SkinnedFractureMeshState : MonoBehaviour
{
    [SerializeField, HideInInspector]
    private int originalSubMeshCount;

    public int OriginalSubMeshCount => Mathf.Max(1, originalSubMeshCount);

    public void Initialize(int value)
    {
        originalSubMeshCount = Mathf.Max(1, value);
    }
}
