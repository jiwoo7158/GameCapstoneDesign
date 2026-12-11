using UnityEngine;

/// <summary>
/// Owns only the two private runtime meshes created by CreateStaticPhysicsFragment.
/// Does not infer ownership from sharedMesh, names, permissions, or asset location.
/// Never share these meshes with another object; copies must receive their own meshes.
/// Nonserialized fields deliberately prevent prefab/Instantiate copies claiming the same resources.
/// </summary>
[DisallowMultipleComponent]
public sealed class GeneratedFragmentMeshOwner : MonoBehaviour
{
    private Mesh sourceFragment;
    private Mesh bakedFragment;
    private bool initialized;
    private Mesh replayCollider;
    public Mesh SourceMesh => sourceFragment;

    // Replay owns fresh copies; the saved asset meshes are never claimed/destroyed.
    public void InitializeReplay(Mesh renderAsset, Mesh sourceAsset, Mesh colliderAsset,
        out Mesh renderCopy, out Mesh colliderCopy)
    {
        if (initialized || renderAsset == null) throw new System.InvalidOperationException("Invalid replay ownership initialization.");
        initialized = true;
        renderCopy = colliderCopy = null;
        try
        {
            bakedFragment = Instantiate(renderAsset);
            sourceFragment = sourceAsset == null ? null : sourceAsset == renderAsset ? bakedFragment : Instantiate(sourceAsset);
            replayCollider = colliderAsset == null ? null : colliderAsset == renderAsset ? bakedFragment :
                colliderAsset == sourceAsset ? sourceFragment : Instantiate(colliderAsset);
            renderCopy = bakedFragment; colliderCopy = replayCollider;
        }
        catch { ReleaseOwnedMeshes(); throw; }
    }
    public void ReleaseOwnedMeshes()
    {
        Release(sourceFragment);
        if (bakedFragment != sourceFragment) Release(bakedFragment);
        if (replayCollider != sourceFragment && replayCollider != bakedFragment) Release(replayCollider);
        sourceFragment = bakedFragment = replayCollider = null;
    }

    internal void Initialize(Mesh generatedSource, Mesh generatedBake)
    {
        if (initialized) throw new System.InvalidOperationException("Mesh ownership is single-assignment.");
        if (generatedSource == null || generatedBake == null)
            throw new System.ArgumentException("Expected newly generated fragment meshes.");
        initialized = true;
        sourceFragment = generatedSource;
        bakedFragment = generatedBake;
    }

    private void OnDestroy()
    {
        // Dormancy only disables the object, so it never enters this path.
        // Materials, source character meshes and saved-layout asset meshes are not owned here.
        ReleaseOwnedMeshes();
    }

    private static void Release(Mesh mesh)
    {
        if (mesh == null) return;
        if (Application.isPlaying) Destroy(mesh);
        else DestroyImmediate(mesh);
    }
}
