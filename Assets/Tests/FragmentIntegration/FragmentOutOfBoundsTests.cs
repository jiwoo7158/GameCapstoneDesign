using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Capstone.Fragments;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public class FragmentOutOfBoundsTests
{
    private readonly List<GameObject> objects = new List<GameObject>();
    private GameObject Keep(GameObject go) { objects.Add(go); return go; }
    private static Type Find(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) { var type = assembly.GetType(name); if (type != null) return type; }
        throw new InvalidOperationException(name);
    }
    private static void Set(Component c, string field, object value) => c.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(c, value);
    private static object Call(Component c, string method) => c.GetType().GetMethod(method).Invoke(c, null);
    private Component Setup(out FragmentManager manager, out Component policy)
    {
        var go = Keep(new GameObject("Cleanup test manager"));
        manager = go.AddComponent<FragmentManager>();
        policy = go.AddComponent(Find("Capstone.Fragments.FragmentVisibilityPolicy"));
        ((Behaviour)policy).enabled = false;
        Set(policy, "manager", manager);
        var cleanup = go.AddComponent(Find("FragmentOutOfBoundsCleanup"));
        Set(cleanup, "minimumWorldY", -50f);
        return cleanup;
    }
    private Fragment Create(FragmentManager manager, float y)
    {
        var go = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
        go.transform.position = Vector3.up * y;
        go.AddComponent<Rigidbody>().useGravity = false;
        var fragment = go.AddComponent<Fragment>();
        Assert.That(fragment.TryInitialize(manager, new Capstone.Fragments.FragmentData(FragmentType.Heavy, 1), out var error), Is.True, error);
        return fragment;
    }
    [UnityTest]
    public IEnumerator RetiresAwakeBelowBoundaryOnceAndDoesNotReviveOnPolicyReset()
    {
        var cleanup = Setup(out var manager, out var policy);
        var below = Create(manager, -51);
        var boundary = Create(manager, -50);
        below.Body.WakeUp();
        Assert.That(Call(cleanup,"SweepNow"), Is.EqualTo(1));
        Assert.That(below.Owner, Is.Null);
        Assert.That(below.gameObject.activeSelf, Is.False);
        Assert.That(manager.RegisteredCount, Is.EqualTo(1));
        Call(policy,"RestoreAndReset");
        Assert.That(Call(cleanup,"SweepNow"), Is.EqualTo(0));
        Assert.That(boundary.gameObject.activeSelf, Is.True);
        yield return null;
        Assert.That(below.gameObject.activeSelf, Is.False);
    }
    [UnityTest]
    public IEnumerator LeavesOtherManagersAndNonFragmentsUntouched()
    {
        var cleanup = Setup(out var manager, out _);
        var other = Keep(new GameObject("Other manager")).AddComponent<FragmentManager>();
        var otherFragment = Create(other, -100);
        var character = Keep(new GameObject("Unregistered character")); character.transform.position = Vector3.down * 100;
        Assert.That(Call(cleanup,"SweepNow"), Is.EqualTo(0));
        Assert.That(otherFragment.Owner, Is.SameAs(other));
        Assert.That(otherFragment.gameObject.activeSelf && character.activeSelf, Is.True);
        yield return null;
    }
    [UnityTest]
    public IEnumerator DisabledCleanupDoesNotRetire()
    {
        var cleanup = Setup(out var manager, out _);
        ((Behaviour)cleanup).enabled = false;
        var below = Create(manager, -100);
        Assert.That(Call(cleanup,"SweepNow"), Is.EqualTo(0));
        Assert.That(below.Owner, Is.SameAs(manager));
        yield return null;
    }
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        foreach (var go in objects) if (go != null) Object.Destroy(go);
        objects.Clear(); yield return null;
    }
}
