using System.Collections.Generic;
using UnityEngine;

/// <summary>Owns only meshes explicitly generated for this object's fracture output.</summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
[ExecuteAlways]
public sealed class GeneratedMeshOwner : MonoBehaviour
{
    // Preserve ownership through Editor reloads. Instance IDs prevent cloned
    // GameObjects from inheriting ownership of the source object's shared mesh.
    [SerializeField, HideInInspector] private List<Mesh> ownedMeshes = new List<Mesh>();
    [SerializeField, HideInInspector] private int ownerInstanceId;
    [SerializeField, HideInInspector] private GameObject meshUser;
    [SerializeField, HideInInspector] private bool hasAwakened;
    private bool destroying;

    private GameObject MeshUser => meshUser != null ? meshUser : gameObject;

    private void Awake()
    {
        EnsureOwnership();
        hasAwakened = true;
    }

    private void EnsureOwnership()
    {
        int instanceId = gameObject.GetInstanceID();
        if (ownerInstanceId == instanceId) return;
        ownedMeshes.Clear();
        ownerInstanceId = instanceId;
        hasAwakened = false;
    }

    internal static GeneratedMeshOwner Adopt(GameObject target, Mesh mesh)
    {
        if (mesh == null || IsPersistent(mesh)) return null;
        var owner = FindOwner(target);
        if (owner == null || (!target.activeInHierarchy && !owner.hasAwakened))
        {
            if (target.activeInHierarchy)
                owner = target.AddComponent<GeneratedMeshOwner>();
            else
            {
                // A component first added to an inactive object may never receive
                // OnDestroy. Awaken an empty child first; deleting its parent then
                // reliably releases ownership without toggling the user's object.
                var lifetime = new GameObject("Generated Mesh Lifetime");
                lifetime.hideFlags = HideFlags.HideInHierarchy;
                owner = lifetime.AddComponent<GeneratedMeshOwner>();
                owner.meshUser = target;
                lifetime.transform.SetParent(target.transform, false);
            }
        }
        owner.EnsureOwnership();
        if (!owner.ownedMeshes.Contains(mesh)) owner.ownedMeshes.Add(mesh);
        return owner;
    }

    private static GeneratedMeshOwner FindOwner(GameObject target)
    {
        var owner = target.GetComponent<GeneratedMeshOwner>();
        if (owner != null)
        {
            owner.EnsureOwnership();
            if (owner.hasAwakened) return owner;
        }
        foreach (Transform child in target.transform)
        {
            var lifetime = child.GetComponent<GeneratedMeshOwner>();
            if (lifetime != null && lifetime.meshUser == target) return lifetime;
        }
        return owner;
    }

    internal void Release(Mesh mesh)
    {
        // A previous renderer mesh may be an imported asset or caller-owned input.
        if (ReferenceEquals(mesh, null) || !ownedMeshes.Contains(mesh)) return;
        if (mesh == null || IsPersistent(mesh))
        {
            ownedMeshes.Remove(mesh);
            return;
        }

        Component reference = FindReference(mesh);
        if (reference != null)
        {
            if (reference.gameObject == MeshUser) return;
            // Transfer lifetime responsibility to a surviving user of the mesh.
            // Asset references remain externally owned and must never be modified.
            if (reference.gameObject.scene.IsValid() && !IsPersistent(reference))
                Adopt(reference.gameObject, mesh);
        }
        ownedMeshes.Remove(mesh);
        if (reference == null) Fragmenter.DestroyGeneratedMesh(mesh);
    }

    private Component FindReference(Mesh mesh)
    {
        // Release-time checks include inactive users. No global registry or polling.
        foreach (var renderer in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            if (renderer.sharedMesh == mesh && IsSurvivingReference(renderer)) return renderer;
        foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
            if (filter.sharedMesh == mesh && IsSurvivingReference(filter)) return filter;
        foreach (var collider in Resources.FindObjectsOfTypeAll<MeshCollider>())
            if (collider.sharedMesh == mesh && IsSurvivingReference(collider)) return collider;
        foreach (var renderer in Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>())
        {
            if (!IsSurvivingReference(renderer) || renderer.meshCount == 0) continue;
            var meshes = new Mesh[renderer.meshCount];
            int count = renderer.GetMeshes(meshes);
            for (int i = 0; i < count; i++) if (meshes[i] == mesh) return renderer;
        }
        return null;
    }

    private bool IsSurvivingReference(Component reference)
    {
        if (destroying && reference.gameObject == MeshUser) return false;
        if (IsPersistent(reference)) return true;
        var owner = FindOwner(reference.gameObject);
        return owner == null || !owner.destroying;
    }

    private static bool IsPersistent(Object value)
    {
#if UNITY_EDITOR
        return UnityEditor.EditorUtility.IsPersistent(value);
#else
        return false;
#endif
    }

    private void OnDestroy()
    {
        EnsureOwnership();
        destroying = true;
        Mesh[] meshes = ownedMeshes.ToArray();
        foreach (Mesh mesh in meshes) Release(mesh);
    }
}
