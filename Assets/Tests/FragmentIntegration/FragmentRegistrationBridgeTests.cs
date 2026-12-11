using System.Collections;
using System.Collections.Generic;
using Capstone.Fragments;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

public class FragmentRegistrationBridgeTests
{
    private readonly List<Object> owned = new List<Object>();
    private FragmentManager manager;
    private FragmentRegistrationBridge bridge;

    private T Keep<T>(T value) where T : Object { owned.Add(value); return value; }

    [SetUp]
    public void Setup()
    {
        manager = Keep(new GameObject("Manager")).AddComponent<FragmentManager>();
        bridge = Keep(new GameObject("Character")).AddComponent<FragmentRegistrationBridge>();
        bridge.Configure(manager);
    }

    [UnityTearDown]
    public IEnumerator Teardown()
    {
        for (int i = owned.Count - 1; i >= 0; i--)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
        yield return null;
    }

    private MeshRenderer Debris()
    {
        var go = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        go.name = "Debris";
        go.AddComponent<Rigidbody>().useGravity = false;
        return go.GetComponent<MeshRenderer>();
    }

    [Test]
    public void RegistersOncePreservesPhysicsAndSkipsAnimatedBody()
    {
        var debris = Debris();
        var body = debris.GetComponent<Rigidbody>();
        body.mass = 2.5f;
        body.linearVelocity = new Vector3(1, 2, 3);
        var mesh = debris.GetComponent<MeshFilter>().sharedMesh;
        var collider = debris.GetComponent<Collider>();
        var animated = Keep(new GameObject("Animated body")).AddComponent<SkinnedMeshRenderer>();
        bridge.RegisterGenerated(new Renderer[] { animated, debris, debris });
        Assert.That(manager.RegisteredCount, Is.EqualTo(1));
        Assert.That(bridge.LastRegistered, Is.EqualTo(1));
        Assert.That(bridge.LastSkipped, Is.EqualTo(2));
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(animated.GetComponent<Fragment>(), Is.Null);
        Assert.That(body.mass, Is.EqualTo(2.5f));
        Assert.That(body.linearVelocity, Is.EqualTo(new Vector3(1, 2, 3)));
        Assert.That(debris.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        Assert.That(debris.GetComponent<Collider>(), Is.SameAs(collider));
        Assert.That(debris.GetComponent<Fragment>().Data.SourceEnemyId, Is.EqualTo(bridge.gameObject.GetInstanceID()));
    }

    [UnityTest]
    public IEnumerator InactiveStaysRegisteredAndDestructionUnregisters()
    {
        var debris = Debris();
        bridge.RegisterGenerated(new Renderer[] { debris });
        debris.gameObject.SetActive(false);
        yield return null;
        Assert.That(manager.RegisteredCount, Is.EqualTo(1));
        Object.Destroy(debris.gameObject);
        yield return null;
        Assert.That(manager.RegisteredCount, Is.Zero);
    }

    [Test]
    public void OtherOwnerIsNeverOverwritten()
    {
        var debris = Debris();
        var other = Keep(new GameObject("Other manager")).AddComponent<FragmentManager>();
        var fragment = debris.gameObject.AddComponent<Fragment>();
        Assert.That(fragment.TryInitialize(other, new Capstone.Fragments.FragmentData(FragmentType.Blade, 3f), out _), Is.True);
        LogAssert.Expect(LogType.Error, "[FragmentRegistrationBridge] Debris: Already registered with a different manager.");
        bridge.RegisterGenerated(new Renderer[] { debris });
        Assert.That(fragment.Owner, Is.SameAs(other));
        Assert.That(manager.RegisteredCount, Is.Zero);
        Assert.That(fragment.Body.mass, Is.EqualTo(3f));
    }

    [Test]
    public void MissingColliderIsRejectedWithoutAddingFragment()
    {
        var debris = Debris();
        debris.GetComponent<Collider>().enabled = false;
        LogAssert.Expect(LogType.Error, "[FragmentRegistrationBridge] Debris: Debris has no enabled solid collider.");
        bridge.RegisterGenerated(new Renderer[] { debris });
        Assert.That(debris.GetComponent<Fragment>(), Is.Null);
        Assert.That(manager.RegisteredCount, Is.Zero);
    }

    [Test]
    public void DisabledManagerFailsPreflight()
    {
        manager.enabled = false;
        Assert.That(bridge.CanRegister(out var error), Is.False);
        Assert.That(error, Does.Contain("active FragmentManager"));
    }

    [UnityTest]
    public IEnumerator DifferentSceneIsRejected()
    {
        var scene = SceneManager.CreateScene("BridgeOtherScene");
        var debris = Debris();
        SceneManager.MoveGameObjectToScene(debris.gameObject, scene);
        LogAssert.Expect(LogType.Error, "[FragmentRegistrationBridge] Debris: Debris belongs to another scene; ownership was not changed.");
        bridge.RegisterGenerated(new Renderer[] { debris });
        Assert.That(manager.RegisteredCount, Is.Zero);
        Assert.That(debris.GetComponent<Fragment>(), Is.Null);
        yield return SceneManager.UnloadSceneAsync(scene);
    }

    private SkinnedMeshRenderer SkinnedCube()
    {
        var primitive = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        var mesh = Keep(Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh));
        primitive.SetActive(false);
        var body = Keep(new GameObject("Skinned cube"));
        body.transform.SetParent(bridge.transform, false);
        var renderer = body.AddComponent<SkinnedMeshRenderer>();
        var weights = new BoneWeight[mesh.vertexCount];
        for (int i = 0; i < weights.Length; i++) weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
        mesh.boneWeights = weights;
        mesh.bindposes = new[] { Matrix4x4.identity };
        renderer.sharedMesh = mesh;
        renderer.bones = new[] { bridge.transform };
        renderer.rootBone = bridge.transform;
        renderer.sharedMaterials = primitive.GetComponent<MeshRenderer>().sharedMaterials;
        return renderer;
    }

    private void KeepResults(IReadOnlyList<Renderer> renderers)
    {
        foreach (Renderer renderer in renderers)
        {
            if (renderer is SkinnedMeshRenderer skin) Keep(skin.sharedMesh);
            else Keep(renderer.GetComponent<MeshFilter>().sharedMesh);
            if (!renderer.transform.IsChildOf(bridge.transform)) Keep(renderer.gameObject);
        }
    }

    // These project components are in Assembly-CSharp. Reflection keeps the test
    // assembly independent of the predefined assembly while exercising the real code.
    private Component AddProjectComponent(GameObject target, string name)
    {
        var type = System.Type.GetType(name + ", Assembly-CSharp");
        Assert.That(type, Is.Not.Null, name);
        return target.AddComponent(type);
    }

    private static void SetField(Component component, string name, object value)
    {
        var field = component.GetType().GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, name);
        field.SetValue(component, value);
    }

    [UnityTest]
    public IEnumerator ControllerSliceCallsRegistrationBridge()
    {
        var source = SkinnedCube();
        var controller = AddProjectComponent(bridge.gameObject, "CharacterDestructionController");
        controller.GetType().GetMethod("TestSliceSkinnedMeshRenderers").Invoke(controller, null);
        var fragments = new List<Fragment>();
        manager.CopyFragmentsTo(fragments);
        foreach (var fragment in fragments)
        {
            Keep(fragment.MeshFilter.sharedMesh);
            Keep(fragment.gameObject);
        }
        Keep(source.sharedMesh);
        yield return null;
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.GreaterThan(0));
        Assert.That(source.GetComponent<Fragment>(), Is.Null);
    }

    [UnityTest]
    public IEnumerator ControllerLocalCageCallsRegistrationBridge()
    {
        SkinnedCube();
        var controller = AddProjectComponent(bridge.gameObject, "CharacterDestructionController");
        SetField(controller, "testLocalCageCenterOffset", new Vector3(0.4f, 0, 0));
        SetField(controller, "testLocalCageSize", Vector3.one * 0.6f);
        controller.GetType().GetMethod("TestLocalFractureCage").Invoke(controller, null);
        var fragments = new List<Fragment>();
        manager.CopyFragmentsTo(fragments);
        foreach (var fragment in fragments)
        {
            Keep(fragment.MeshFilter.sharedMesh);
            Keep(fragment.gameObject);
        }
        foreach (var skin in bridge.GetComponentsInChildren<SkinnedMeshRenderer>()) Keep(skin.sharedMesh);
        yield return null;
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.GreaterThan(0));
        Assert.That(bridge.GetComponentsInChildren<Fragment>().Length, Is.Zero);
    }

    [UnityTest]
    public IEnumerator RegisteredDebrisHidesAndRestoresWithoutDisablingPhysics()
    {
        var debris = Debris();
        bridge.RegisterGenerated(new Renderer[] { debris });
        var camera = Keep(new GameObject("Policy camera")).AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(0, 0, -10), Quaternion.Euler(0, 180, 0));
        var target = Keep(new GameObject("Distance target")).transform;
        target.position = Vector3.right * 10;
        var policy = (Behaviour)AddProjectComponent(manager.gameObject, "Capstone.Fragments.FragmentVisibilityPolicy");
        SetField(policy, "distanceTarget", target);
        SetField(policy, "viewCamera", camera);
        SetField(policy, "hideDistance", 2f);
        SetField(policy, "showDistance", 1f);
        SetField(policy, "sleepDelay", 0f);
        SetField(policy, "outOfViewDelay", 0f);
        SetField(policy, "checkInterval", 0.02f);
        var body = debris.GetComponent<Rigidbody>();
        body.Sleep();
        yield return new WaitForSeconds(0.1f);
        Assert.That(debris.enabled, Is.False, "Sleeping distant debris outside the camera should hide.");
        Assert.That(debris.gameObject.activeSelf, Is.True);
        Assert.That(debris.GetComponent<Collider>().enabled, Is.True);
        Assert.That(body.isKinematic, Is.False);

        target.position = debris.transform.position;
        yield return new WaitForSeconds(0.1f);
        Assert.That(debris.enabled, Is.True, "Approaching should restore visibility.");
        target.position = Vector3.right * 10;
        yield return new WaitForSeconds(0.1f);
        Assert.That(debris.enabled, Is.False);
        camera.transform.rotation = Quaternion.identity;
        yield return new WaitForSeconds(0.1f);
        Assert.That(debris.enabled, Is.True, "Entering the camera view should restore visibility.");
        camera.transform.rotation = Quaternion.Euler(0, 180, 0);
        yield return new WaitForSeconds(0.1f);
        Assert.That(debris.enabled, Is.False);
        policy.enabled = false;
        Assert.That(debris.enabled, Is.True, "Disabling the policy must restore visibility.");
    }

    private bool ApplyImpact(Component controller)
    {
        return (bool)controller.GetType().GetMethod("TryApplyLocalFractureImpact").Invoke(
            controller, new object[] { new Vector3(0, 0, -0.5f), Vector3.back,
                Vector3.forward, 0.3f, 0.4f, 10f });
    }

    private void KeepImpactResults()
    {
        foreach (var renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            if (renderer.GetComponent<Rigidbody>() != null)
            {
                Keep(renderer.GetComponent<MeshFilter>().sharedMesh);
                Keep(renderer.gameObject);
            }
        foreach (var skin in bridge.GetComponentsInChildren<SkinnedMeshRenderer>()) Keep(skin.sharedMesh);
    }

    [UnityTest]
    public IEnumerator PhysicalProjectileCollisionRegistersGeneratedDebris()
    {
        SkinnedCube();
        AddProjectComponent(bridge.gameObject, "CharacterDestructionController");
        bridge.gameObject.AddComponent<BoxCollider>();
        var projectile = Keep(GameObject.CreatePrimitive(PrimitiveType.Sphere));
        projectile.transform.position = new Vector3(0, 0, -2);
        projectile.transform.localScale = Vector3.one * 0.1f;
        var body = projectile.AddComponent<Rigidbody>();
        body.useGravity = false;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        AddProjectComponent(projectile, "ProjectileFractureImpact");
        body.linearVelocity = Vector3.forward * 10f;
        yield return new WaitForSeconds(0.5f);
        KeepImpactResults();
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.GreaterThan(0), "Real OnCollisionEnter must reach fragment registration.");
        Assert.That(bridge.GetComponentsInChildren<Fragment>().Length, Is.Zero);
    }

    [UnityTest]
    public IEnumerator ProjectileImpactRegistersDebrisAndPreservesDamageNotification()
    {
        SkinnedCube();
        System.Type damageType = null;
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
            damageType ??= assembly.GetType("Capstone.CharacterDamage.BodyDamageModel");
        Assert.That(damageType, Is.Not.Null);
        var damage = bridge.gameObject.AddComponent(damageType);
        var controller = AddProjectComponent(bridge.gameObject, "CharacterDestructionController");
        bool succeeded = ApplyImpact(controller);
        KeepImpactResults();
        Assert.That(succeeded, Is.True);
        Assert.That(damageType.GetProperty("HasBaseline").GetValue(damage), Is.True);
        Assert.That(damageType.GetProperty("LastFracture").GetValue(damage), Is.Not.Null);
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.GreaterThan(0));
        Assert.That(manager.RegisteredCount, Is.EqualTo(bridge.LastRegistered));
        Assert.That(bridge.GetComponentsInChildren<Fragment>().Length, Is.Zero);
        yield return null;
    }

    [UnityTest]
    public IEnumerator ProjectileImpactRejectsInvalidManagerBeforeMeshChanges()
    {
        var source = SkinnedCube();
        var original = source.sharedMesh;
        var controller = AddProjectComponent(bridge.gameObject, "CharacterDestructionController");
        manager.enabled = false;
        LogAssert.Expect(LogType.Error, "[CharacterDestructionController] Assign an active FragmentManager before fracturing. Fracture cancelled before mesh changes.");
        Assert.That(ApplyImpact(controller), Is.False);
        Assert.That(source.sharedMesh, Is.SameAs(original));
        Assert.That(manager.RegisteredCount, Is.Zero);
        yield return null;
    }

    [UnityTest]
    public IEnumerator ProjectileImpactStillWorksWithoutRegistrationBridge()
    {
        SkinnedCube();
        var character = bridge.gameObject;
        Object.DestroyImmediate(bridge);
        var controller = AddProjectComponent(character, "CharacterDestructionController");
        bool succeeded = ApplyImpact(controller);
        foreach (var renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            if (renderer.GetComponent<Rigidbody>() != null)
            {
                Keep(renderer.GetComponent<MeshFilter>().sharedMesh);
                Keep(renderer.gameObject);
            }
        foreach (var skin in character.GetComponentsInChildren<SkinnedMeshRenderer>()) Keep(skin.sharedMesh);
        Assert.That(succeeded, Is.True);
        Assert.That(manager.RegisteredCount, Is.Zero);
        yield return null;
    }

    [UnityTest]
    public IEnumerator ActualSliceRegistersOnlyDetachedDebris()
    {
        var source = SkinnedCube();
        var result = Fragmenter.SliceSkinnedMesh(source, Vector3.right, Vector3.zero,
            new SliceOptions { detectFloatingFragments = false });
        KeepResults(result);
        Assert.That(result.Count, Is.GreaterThan(1));
        bridge.RegisterGenerated(result);
        yield return null;
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.EqualTo(result.Count - 1));
        Assert.That(source.GetComponent<Fragment>(), Is.Null);
        Assert.That(source.gameObject.activeSelf, Is.True);
    }

    [UnityTest]
    public IEnumerator ActualLocalCageRegistersDebrisAndKeepsBodyUnmanaged()
    {
        var source = SkinnedCube();
        Vector3 center = new Vector3(0.4f, 0, 0);
        Vector3 half = new Vector3(0.3f, 0.3f, 0.3f);
        var directions = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        var planes = new Plane[6];
        for (int i = 0; i < planes.Length; i++)
            planes[i] = new Plane(directions[i], center + Vector3.Scale(directions[i], half));
        var result = Fragmenter.FractureSkinnedMeshLocalCage(source, planes,
            new SliceOptions { detectFloatingFragments = false });
        KeepResults(result.BodyRenderers);
        KeepResults(result.DebrisRenderers);
        Assert.That(result.Succeeded, Is.True);
        bridge.RegisterGenerated(result.DebrisRenderers);
        yield return null;
        Assert.That(bridge.LastFailed, Is.Zero);
        Assert.That(manager.RegisteredCount, Is.EqualTo(result.DebrisRenderers.Count));
        foreach (var body in result.BodyRenderers) Assert.That(body.GetComponent<Fragment>(), Is.Null);
    }
}
