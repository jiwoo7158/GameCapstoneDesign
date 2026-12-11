using System;
using System.Collections.Generic;
using Capstone.Fragments;
using UnityEngine;
using UnityEngine.SceneManagement;

// Only owns objects created by this loader. Never deletes manually generated fragments.
public sealed class FragmentTestLayoutLoader : MonoBehaviour
{
    public const string TestScene = "Assets/Scenes/FragmentProjectileIntegrationTest.unity";
    private readonly List<Fragment> owned = new List<Fragment>();
    private readonly List<Fragment> registry = new List<Fragment>();
    public int LoadedCount => owned.Count;
    // Called outside frame timing intervals. Counts replay-owned objects and unique runtime meshes only.
    public void CaptureOwnedResources(out int objects, out int meshes, out long bytes)
    {
        objects = 0; bytes = 0;
        var unique = new HashSet<Mesh>();
        foreach (var fragment in owned)
        {
            if (fragment == null) continue;
            objects++;
            if (fragment.MeshFilter != null && fragment.MeshFilter.sharedMesh != null) unique.Add(fragment.MeshFilter.sharedMesh);
            var collider = fragment.GetComponent<MeshCollider>();
            if (collider != null && collider.sharedMesh != null) unique.Add(collider.sharedMesh);
            var owner = fragment.GetComponent<GeneratedFragmentMeshOwner>();
            if (owner != null && owner.SourceMesh != null) unique.Add(owner.SourceMesh);
        }
        foreach (var mesh in unique) bytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
        meshes = unique.Count;
    }

    public bool RestoreLayout(FragmentTestLayout layout, FragmentManager manager,
        FragmentVisibilityPolicy policy, Camera camera, bool restoreCamera, out string error)
    {
        error = null;
        if (!Application.isPlaying || manager == null || !manager.isActiveAndEnabled ||
            policy == null || policy.gameObject != manager.gameObject || gameObject != manager.gameObject)
            return Fail("Play 중 같은 Manager 오브젝트의 Loader/Policy가 필요합니다.", out error);
        if (manager.gameObject.scene.path != TestScene || layout == null || layout.sourceScene != TestScene)
            return Fail("기존 FragmentProjectileIntegrationTest 씬의 배치만 복원합니다.", out error);
        if ((layout.version != 1 && layout.version != FragmentTestLayout.CurrentVersion) || layout.items == null || layout.items.Length == 0)
            return Fail("지원하지 않는 버전이거나 빈 배치입니다.", out error);
        if (restoreCamera && layout.hasCamera && (camera == null || camera.gameObject.scene != gameObject.scene))
            return Fail("이 씬의 정책 View Camera를 지정하세요.", out error);
        foreach (var item in layout.items)
            if (item == null || item.mesh == null || item.materials == null || !item.data.TryValidate(out _) ||
                !Finite(item.position) || !Finite(item.scale) || !Finite(item.velocity) || !Finite(item.angularVelocity) ||
                !ValidCollider(item, layout.version) ||
                !Finite(item.mass) || item.mass <= 0)
                return Fail("배치에 누락되거나 유효하지 않은 파편 데이터가 있습니다.", out error);
        manager.CopyFragmentsTo(registry);
        foreach (var fragment in registry)
            if (!owned.Contains(fragment))
                return Fail("수동 생성된 파편이 있습니다. Play를 종료한 뒤 ‘Play + 복원’을 사용하세요. 기존 파편은 삭제하지 않았습니다.", out error);

        bool wasEnabled = policy.enabled;
        policy.enabled = false;
        policy.RestoreAndReset();
        ClearOwned(manager, policy);
        GameObject building = null;
        try
        {
            foreach (var item in layout.items)
            {
                var go = new GameObject("Layout_" + item.name);
                building = go;
                go.SetActive(false);
                SceneManager.MoveGameObjectToScene(go, manager.gameObject.scene);
                go.layer = item.layer;
                go.transform.SetPositionAndRotation(item.position, item.rotation);
                go.transform.localScale = item.scale;
                Mesh renderMesh = item.mesh, colliderMesh = item.colliderMesh;
                if (layout.version >= 2)
                    go.AddComponent<GeneratedFragmentMeshOwner>().InitializeReplay(item.mesh, item.generatedSourceMesh,
                        item.colliderMesh, out renderMesh, out colliderMesh);
                go.AddComponent<MeshFilter>().sharedMesh = renderMesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = item.materials;
                renderer.shadowCastingMode = item.shadowCasting;
                renderer.receiveShadows = item.receiveShadows;
                renderer.lightProbeUsage = item.lightProbeUsage;
                renderer.reflectionProbeUsage = item.reflectionProbeUsage;
                renderer.renderingLayerMask = item.renderingLayerMask;
                Collider box;
                if (layout.version >= 2 && item.colliderKind == FragmentTestLayout.Item.ColliderKind.ConvexMesh)
                {
                    var mesh = go.AddComponent<MeshCollider>();
                    mesh.cookingOptions = item.cookingOptions;
                    mesh.convex = true; mesh.sharedMesh = colliderMesh;
                    box = mesh;
                }
                else
                {
                    var shape = go.AddComponent<BoxCollider>();
                    shape.center = item.boxCenter; shape.size = item.boxSize; box = shape;
                }
                box.contactOffset = item.contactOffset;
                box.sharedMaterial = item.physicsMaterial;
                box.includeLayers = item.colliderIncludeLayers; box.excludeLayers = item.colliderExcludeLayers;
                box.layerOverridePriority = item.layerOverridePriority;
                var body = go.AddComponent<Rigidbody>();
                body.mass = item.mass; body.useGravity = item.useGravity;
                body.detectCollisions = item.detectCollisions;
                body.linearDamping = item.linearDamping; body.angularDamping = item.angularDamping;
                body.constraints = item.constraints; body.interpolation = item.interpolation;
                body.collisionDetectionMode = item.collisionDetection;
                body.sleepThreshold = item.sleepThreshold;
                body.maxAngularVelocity = item.maxAngularVelocity; body.maxLinearVelocity = item.maxLinearVelocity;
                body.maxDepenetrationVelocity = item.maxDepenetrationVelocity;
                body.solverIterations = item.solverIterations; body.solverVelocityIterations = item.solverVelocityIterations;
                body.includeLayers = item.bodyIncludeLayers; body.excludeLayers = item.bodyExcludeLayers;
                body.automaticCenterOfMass = item.automaticCenterOfMass;
                if (!item.automaticCenterOfMass) body.centerOfMass = item.centerOfMass;
                body.automaticInertiaTensor = item.automaticInertiaTensor;
                if (!item.automaticInertiaTensor) { body.inertiaTensor = item.inertiaTensor; body.inertiaTensorRotation = item.inertiaTensorRotation; }
                var fragment = go.AddComponent<Fragment>();
                owned.Add(fragment);
                building = null;
                if (item.permissionPresent) go.AddComponent<FragmentDormancyPermission>().SetAllowed(item.permissionAllowed);
                if (item.retirementPermissionPresent) go.AddComponent<FragmentRetirementPermission>().SetAllowed(item.retirementPermissionAllowed);
                go.SetActive(true);
                var data = new Capstone.Fragments.FragmentData(item.data.Type, item.mass, item.data.SourceEnemyId, item.data.SourceRegionId, item.data.FractureId);
                if (!fragment.TryInitialize(manager, data, out var registrationError)) throw new InvalidOperationException(registrationError);
                body.linearVelocity = item.velocity; body.angularVelocity = item.angularVelocity;
            }
            Physics.SyncTransforms();
            for (int i = 0; i < owned.Count; i++)
                if (layout.items[i].sleeping) owned[i].Body.Sleep(); else owned[i].Body.WakeUp();
            var cleanup = manager.GetComponent<FragmentOutOfBoundsCleanup>();
            int retired = cleanup != null ? cleanup.SweepNow() : 0;
            if (restoreCamera && layout.hasCamera)
            {
                camera.transform.SetPositionAndRotation(layout.cameraPosition, layout.cameraRotation);
                camera.orthographic = layout.cameraOrthographic; camera.fieldOfView = layout.cameraFieldOfView;
                camera.orthographicSize = layout.cameraOrthoSize; camera.nearClipPlane = layout.cameraNear; camera.farClipPlane = layout.cameraFar;
            }
            policy.ResetDormancyDiagnostics();
            if (!Mathf.Approximately(Time.fixedDeltaTime, layout.fixedDeltaTime) || Physics.gravity != layout.gravity)
                Debug.LogWarning("[FragmentLayout] 저장 당시 Fixed Timestep/Gravity와 다릅니다. 전역 설정은 변경하지 않았습니다.");
            Debug.Log($"[FragmentLayout] Restored={owned.Count}; OutOfBoundsRetired={retired}; Registered={manager.RegisteredCount}; Camera={restoreCamera}; 정책 대기 시간 후 측정하세요. 캐릭터/공/접촉 캐시는 복원하지 않습니다.");
            return true;
        }
        catch (Exception ex)
        {
            if (building != null) { building.GetComponent<GeneratedFragmentMeshOwner>()?.ReleaseOwnedMeshes(); building.SetActive(false); Destroy(building); }
            ClearOwned(manager, policy);
            return Fail("복원 실패: " + ex.Message, out error);
        }
        finally { policy.enabled = wasEnabled; }
    }

    private void ClearOwned(FragmentManager manager, FragmentVisibilityPolicy policy)
    {
        foreach (var fragment in owned)
        {
            if (fragment == null) continue;
            // Ownership may have been transferred by another system after loading.
            if (fragment.Owner != null && fragment.Owner != manager) continue;
            if (fragment.Owner == manager) policy.TryReleaseFragment(fragment, out _);
            fragment.GetComponent<GeneratedFragmentMeshOwner>()?.ReleaseOwnedMeshes();
            fragment.gameObject.SetActive(false);
            Destroy(fragment.gameObject);
        }
        owned.Clear();
    }
    private static bool ValidCollider(FragmentTestLayout.Item item, int version)
    {
        if (version >= 2 && item.colliderKind == FragmentTestLayout.Item.ColliderKind.ConvexMesh)
            return item.colliderMesh != null && item.colliderMesh.isReadable;
        return (version == 1 || item.colliderKind == FragmentTestLayout.Item.ColliderKind.Box) &&
            Finite(item.boxCenter) && Finite(item.boxSize) && item.boxSize.x > 0 && item.boxSize.y > 0 && item.boxSize.z > 0;
    }
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
    private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
    private static bool Fail(string message, out string error) { error = message; return false; }
}
