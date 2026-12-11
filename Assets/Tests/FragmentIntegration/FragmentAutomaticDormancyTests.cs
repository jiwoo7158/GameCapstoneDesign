using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Capstone.Fragments;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class FragmentAutomaticDormancyTests
{
    private readonly List<GameObject> objects = new List<GameObject>();
    private GameObject Keep(GameObject obj) { objects.Add(obj); return obj; }
    private FragmentRegistrationBridge Bridge(bool allow)
    {
        var manager = Keep(new GameObject("Manager")).AddComponent<FragmentManager>();
        var bridge = Keep(new GameObject("Character")).AddComponent<FragmentRegistrationBridge>();
        bridge.Configure(manager);
        typeof(FragmentRegistrationBridge).GetField("allowGeneratedDormancyForTesting", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bridge, allow);
        return bridge;
    }
    private MeshRenderer Debris()
    {
        var go = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        go.AddComponent<Rigidbody>().useGravity = false;
        return go.GetComponent<MeshRenderer>();
    }
    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        foreach (var obj in objects) if (obj != null) Object.Destroy(obj);
        objects.Clear();
        yield return null;
    }
    [Test]
    public void DefaultOffDoesNotAddPermission()
    {
        var bridge = Bridge(false);
        var debris = Debris();
        bridge.RegisterGenerated(new Renderer[] {debris});
        Assert.That(bridge.LastRegistered, Is.EqualTo(1));
        Assert.That(debris.GetComponent<FragmentDormancyPermission>(), Is.Null);
    }
    [Test]
    public void OptInAddsOnceWithoutChangingPhysicsOrAnimatedBody()
    {
        var bridge = Bridge(true);
        var debris = Debris();
        var body = debris.GetComponent<Rigidbody>();
        body.linearVelocity = new Vector3(1, 2, 3);
        var collider = debris.GetComponent<Collider>();
        var skin = Keep(new GameObject("Body")).AddComponent<SkinnedMeshRenderer>();
        bridge.RegisterGenerated(new Renderer[] {skin, debris, debris});
        Assert.That(debris.GetComponents<FragmentDormancyPermission>().Length, Is.EqualTo(1));
        Assert.That(debris.GetComponent<FragmentDormancyPermission>().IsAllowed, Is.True);
        Assert.That(skin.GetComponent<FragmentDormancyPermission>(), Is.Null);
        Assert.That(body.linearVelocity, Is.EqualTo(new Vector3(1, 2, 3)));
        Assert.That(debris.GetComponent<Collider>(), Is.SameAs(collider));
        Assert.That(debris.gameObject.activeSelf, Is.True);
    }
    [Test]
    public void FailedRegistrationDoesNotGrantPermission()
    {
        var bridge = Bridge(true);
        var debris = Debris();
        debris.GetComponent<Collider>().enabled = false;
        LogAssert.Expect(LogType.Error, "[FragmentRegistrationBridge] Cube: Debris has no enabled solid collider.");
        bridge.RegisterGenerated(new Renderer[] {debris});
        Assert.That(debris.GetComponent<FragmentDormancyPermission>(), Is.Null);
        Assert.That(debris.GetComponent<Fragment>(), Is.Null);
    }

    private System.Type PolicyType()
    {
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("Capstone.Fragments.FragmentVisibilityPolicy");
            if (type != null) return type;
        }
        throw new System.InvalidOperationException("Policy type missing");
    }
    private void ConfigurePolicy(Component policy, string field, object value) =>
        policy.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(policy, value);
    private long Counter(Component policy, string name) => System.Convert.ToInt64(policy.GetType().GetProperty(name).GetValue(policy));
    private void TickPolicy(Component policy, double now) =>
        policy.GetType().GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(policy, new object[] { now });
    private Component RetryFixture(out MeshRenderer debris, out GameObject blocker, out Transform target, out Camera camera)
    {
        var bridge = Bridge(true);
        debris = Debris();
        debris.transform.position = new Vector3(0, .5f, 0);
        bridge.RegisterGenerated(new Renderer[] { debris });
        var floor = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        floor.transform.position = new Vector3(0, -.5f, 0);
        floor.transform.localScale = new Vector3(20, 1, 20);
        blocker = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        // No physical overlap: blocked only by the existing safety padding.
        blocker.transform.position = new Vector3(1.05f, .5f, 0);
        camera = Keep(new GameObject("Retry camera")).AddComponent<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(0, .5f, -10), Quaternion.Euler(0, 180, 0));
        target = camera.transform;
        var policy = debris.GetComponent<Fragment>().Owner.gameObject.AddComponent(PolicyType());
        ConfigurePolicy(policy, "distanceTarget", target);
        ConfigurePolicy(policy, "viewCamera", camera);
        ConfigurePolicy(policy, "hideDistance", 2f);
        ConfigurePolicy(policy, "showDistance", 1f);
        ConfigurePolicy(policy, "sleepDelay", 0f);
        ConfigurePolicy(policy, "outOfViewDelay", 0f);
        ConfigurePolicy(policy, "enableDormancy", true);
        ConfigurePolicy(policy, "allowedGround", floor.GetComponent<Collider>());
        ConfigurePolicy(policy, "deactivateDistance", 4f);
        ConfigurePolicy(policy, "reactivateDistance", 3f);
        ConfigurePolicy(policy, "dormantSleepDelay", 0f);
        ConfigurePolicy(policy, "dormantOutOfViewDelay", 0f);
        ConfigurePolicy(policy, "blockedDormancyRetryInterval", 1f);
        Physics.SyncTransforms();
        debris.GetComponent<Rigidbody>().Sleep();
        return policy;
    }
    [Test]
    public void NeighbourFailureWaitsThenDeactivatesAfterObstacleRemoved()
    {
        var policy = RetryFixture(out var debris, out var blocker, out _, out _);
        TickPolicy(policy, 100);
        Assert.That(Counter(policy, "TotalNeighbourQueries"), Is.EqualTo(1));
        Assert.That(Counter(policy, "NeighbourBlockedCount"), Is.EqualTo(1));
        Assert.That(debris.enabled, Is.False, "Retry scheduling must not skip ordinary hiding.");
        blocker.SetActive(false);
        Physics.SyncTransforms();
        TickPolicy(policy, 100.25);
        Assert.That(Counter(policy, "TotalNeighbourQueries"), Is.EqualTo(1));
        Assert.That(Counter(policy, "DormancyRetryWaitingCount"), Is.EqualTo(1));
        Assert.That(debris.gameObject.activeSelf, Is.True);
        TickPolicy(policy, 101.01);
        Assert.That(Counter(policy, "TotalNeighbourQueries"), Is.EqualTo(2));
        Assert.That(Counter(policy, "InactiveCount"), Is.EqualTo(1));
        Assert.That(debris.gameObject.activeSelf, Is.False);
        ((Behaviour)policy).enabled = false;
        Assert.That(debris.gameObject.activeSelf, Is.True);
        Assert.That(debris.enabled, Is.True);
        Assert.That(Counter(policy, "InactiveCount"), Is.Zero);
    }
    [Test]
    public void RetryDoesNotDelayViewOrDistanceRestoration()
    {
        var policy = RetryFixture(out var debris, out _, out var target, out var camera);
        TickPolicy(policy, 100);
        camera.transform.rotation = Quaternion.identity;
        TickPolicy(policy, 100.1);
        Assert.That(debris.enabled, Is.True, "Entering view restores during cooldown.");
        camera.transform.rotation = Quaternion.Euler(0, 180, 0);
        TickPolicy(policy, 100.2);
        Assert.That(debris.enabled, Is.False);
        target.position = debris.transform.position;
        TickPolicy(policy, 100.3);
        Assert.That(debris.enabled, Is.True, "Approach restores during cooldown.");
    }
    [Test]
    public void ZeroRetryIntervalRetainsPerTickQueriesAndCountersCanReset()
    {
        var policy = RetryFixture(out _, out _, out _, out _);
        ConfigurePolicy(policy, "blockedDormancyRetryInterval", 0f);
        TickPolicy(policy, 100);
        TickPolicy(policy, 100.25);
        Assert.That(Counter(policy, "TotalNeighbourQueries"), Is.EqualTo(2));
        Assert.That(Counter(policy, "TotalNeighbourBlocked"), Is.EqualTo(2));
        Assert.That(Counter(policy, "TotalDormancyRetrySkipped"), Is.Zero);
        policy.GetType().GetMethod("ResetDormancyDiagnostics").Invoke(policy, null);
        Assert.That(Counter(policy, "TotalNeighbourQueries"), Is.Zero);
        Assert.That(Counter(policy, "TotalNeighbourBlocked"), Is.Zero);
    }


    [Test]
    public void DormantFragmentRestoresOnApproachAndViewEntry()
    {
        var policy = RetryFixture(out var debris, out var blocker, out var target, out var camera);
        blocker.SetActive(false);
        Physics.SyncTransforms();
        TickPolicy(policy, 100);
        Assert.That(debris.gameObject.activeSelf, Is.False);
        target.position = new Vector3(0, .5f, -2);
        TickPolicy(policy, 100.1);
        Assert.That(debris.gameObject.activeSelf, Is.True);
        Assert.That(debris.enabled, Is.True);
        target.position = new Vector3(0, .5f, -10);
        debris.GetComponent<Rigidbody>().Sleep();
        TickPolicy(policy, 100.2);
        Assert.That(debris.gameObject.activeSelf, Is.False);
        camera.transform.rotation = Quaternion.identity;
        TickPolicy(policy, 100.3);
        Assert.That(debris.gameObject.activeSelf, Is.True);
        Assert.That(Counter(policy, "InactiveCount"), Is.Zero);
    }
}
