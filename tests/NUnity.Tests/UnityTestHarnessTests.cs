using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityTestHarnessTests
{
    private UnityTestHarness? _unity;

    [SetUp]
    public void SetUp()
    {
        _unity = new UnityTestHarness();
    }

    [TearDown]
    public void TearDown()
    {
        _unity?.Dispose();
    }

    private sealed class LifecycleSpy : MonoBehaviour
    {
        public readonly List<string> Events = new();
        public int FixedUpdateCount;
        public int UpdateCount;
        public int LateUpdateCount;

        private void Awake() => Events.Add("Awake");
        private void OnEnable() => Events.Add("OnEnable");
        private void Start() => Events.Add("Start");
        private void FixedUpdate()
        {
            FixedUpdateCount++;
            Events.Add("FixedUpdate");
        }
        private void Update()
        {
            UpdateCount++;
            Events.Add("Update");
        }
        private void LateUpdate()
        {
            LateUpdateCount++;
            Events.Add("LateUpdate");
        }
        private void OnDisable() => Events.Add("OnDisable");
        private void OnDestroy() => Events.Add("OnDestroy");
    }

    private sealed class MarkerComponent : MonoBehaviour
    {
        public string Id = string.Empty;
    }

    private sealed class CoroutineHost : MonoBehaviour
    {
        public readonly List<string> Log = new();

        public IEnumerator YieldNullRoutine()
        {
            Log.Add("start");
            yield return null;
            Log.Add("after-null");
        }

        public IEnumerator WaitSecondsRoutine(float seconds)
        {
            Log.Add("before-wait");
            yield return new WaitForSeconds(seconds);
            Log.Add("after-wait");
        }

        public IEnumerator WaitFixedRoutine()
        {
            Log.Add("before-fixed");
            yield return new WaitForFixedUpdate();
            Log.Add("after-fixed");
        }

        public IEnumerator WaitEndOfFrameRoutine()
        {
            Log.Add("before-eof");
            yield return new WaitForEndOfFrame();
            Log.Add("after-eof");
        }

        public IEnumerator NestedRoutine()
        {
            Log.Add("outer-start");
            yield return InnerRoutine();
            Log.Add("outer-end");
        }

        private IEnumerator InnerRoutine()
        {
            Log.Add("inner-start");
            yield return null;
            Log.Add("inner-end");
        }

        public IEnumerator InfiniteRoutine()
        {
            while (true)
            {
                Log.Add("tick");
                yield return null;
            }
        }
    }

    [Test]
    public void Diagnostic_PrintFailedPatches()
    {
        foreach (var (target, error) in UnityHarmonyPatches.FailedPatches)
        {
            TestContext.WriteLine($"FAIL: {target} -> {error}");
        }
        TestContext.WriteLine($"Total failed patches: {UnityHarmonyPatches.FailedPatches.Count}");
        Assert.That(UnityHarmonyPatches.FailedPatches, Is.Empty);
    }

    [Test]
    public void GameObject_CreationMetadataAndComponents_Work()
    {
        var empty = new GameObject();
        Assert.That(empty != null, Is.True);
        Assert.That(empty.name, Is.EqualTo("New Game Object"));
        Assert.That(empty.tag, Is.EqualTo("Untagged"));
        Assert.That(empty.layer, Is.EqualTo(0));
        Assert.That(empty.activeSelf, Is.True);
        Assert.That(empty.activeInHierarchy, Is.True);

        var named = new GameObject("Ship", typeof(MarkerComponent));
        Assert.That(named.name, Is.EqualTo("Ship"));
        named.name = "Longship";
        named.tag = "Player";
        named.layer = 8;
        Assert.That(named.name, Is.EqualTo("Longship"));
        Assert.That(named.tag, Is.EqualTo("Player"));
        Assert.That(named.layer, Is.EqualTo(8));

        var marker = named.GetComponent<MarkerComponent>();
        Assert.That(marker != null, Is.True);
        Assert.That(marker.gameObject, Is.SameAs(named));
        Assert.That(marker.transform, Is.SameAs(named.transform));
        Assert.That(marker.GetComponent<MarkerComponent>(), Is.SameAs(marker));
        Assert.That(named.TryGetComponent<MarkerComponent>(out var found), Is.True);
        Assert.That(found, Is.SameAs(marker));
        Assert.That(named.TryGetComponent<LifecycleSpy>(out _), Is.False);
    }

    [Test]
    public void ComponentQueries_ChildrenAndParents_RespectIncludeInactive()
    {
        var root = new GameObject("Root");
        var rootMarker = root.AddComponent<MarkerComponent>();
        rootMarker.Id = "root";

        var child = new GameObject("Child");
        child.transform.SetParent(root.transform, worldPositionStays: false);
        var childMarker = child.AddComponent<MarkerComponent>();
        childMarker.Id = "child";

        var inactiveChild = new GameObject("InactiveChild");
        inactiveChild.transform.SetParent(root.transform, worldPositionStays: false);
        var inactiveMarker = inactiveChild.AddComponent<MarkerComponent>();
        inactiveMarker.Id = "inactive";
        inactiveChild.SetActive(false);

        Assert.That(root.GetComponentsInChildren<MarkerComponent>(false), Has.Length.EqualTo(2));
        Assert.That(root.GetComponentsInChildren<MarkerComponent>(true), Has.Length.EqualTo(3));

        Assert.That(root.GetComponentInChildren<MarkerComponent>(false).Id, Is.EqualTo("root"));
        Assert.That(inactiveChild.GetComponentInParent<MarkerComponent>(false).Id, Is.EqualTo("root"));
        Assert.That(inactiveChild.GetComponentInParent<MarkerComponent>(true).Id, Is.EqualTo("inactive"));
        Assert.That(child.GetComponentsInParent<MarkerComponent>(false), Has.Length.EqualTo(2));
        Assert.That(inactiveChild.GetComponentsInParent<MarkerComponent>(true), Has.Length.EqualTo(2));

        var list = new List<MarkerComponent>();
        child.GetComponents(list);
        Assert.That(list, Has.Count.EqualTo(1));
        Assert.That(list[0], Is.SameAs(childMarker));
    }

    [Test]
    public void Lifecycle_RunsInUnityOrder_AndRespectsActiveAndEnabled()
    {
        var go = new GameObject("Actor");
        var spy = go.AddComponent<LifecycleSpy>();

        Assert.That(spy.Events, Is.EqualTo(new[] { "Awake", "OnEnable" }));
        Assert.That(spy.enabled, Is.True);
        Assert.That(spy.isActiveAndEnabled, Is.True);

        _unity.StepFrame(deltaTime: 0.02f, fixedSteps: 1);
        Assert.That(spy.Events, Is.EqualTo(new[] { "Awake", "OnEnable", "Start", "FixedUpdate", "Update", "LateUpdate" }));

        // Second frame must not re-run Start
        _unity.StepFrame(deltaTime: 0.02f, fixedSteps: 1);
        Assert.That(spy.Events.FindAll(e => e == "Start"), Has.Count.EqualTo(1));
        Assert.That(spy.FixedUpdateCount, Is.EqualTo(2));
        Assert.That(spy.UpdateCount, Is.EqualTo(2));
        Assert.That(spy.LateUpdateCount, Is.EqualTo(2));

        // Disabling suppresses ticks and fires OnDisable
        spy.enabled = false;
        Assert.That(spy.enabled, Is.False);
        Assert.That(spy.isActiveAndEnabled, Is.False);
        Assert.That(spy.Events[^1], Is.EqualTo("OnDisable"));
        _unity.StepFrame(0.02f, 1);
        Assert.That(spy.UpdateCount, Is.EqualTo(2));

        // Re-enabling fires OnEnable and resumes ticks
        spy.enabled = true;
        Assert.That(spy.Events[^1], Is.EqualTo("OnEnable"));
        _unity.StepUpdate(0.02f);
        Assert.That(spy.UpdateCount, Is.EqualTo(3));

        // Deactivating GameObject fires OnDisable
        go.SetActive(false);
        Assert.That(go.activeSelf, Is.False);
        Assert.That(go.activeInHierarchy, Is.False);
        Assert.That(spy.Events[^1], Is.EqualTo("OnDisable"));
    }

    [Test]
    public void Destroy_SetsFakeNull_DestroysChildren_AndSupportsDelay()
    {
        var parent = new GameObject("Parent");
        var parentSpy = parent.AddComponent<LifecycleSpy>();
        var child = new GameObject("Child");
        child.transform.SetParent(parent.transform, worldPositionStays: false);
        var childSpy = child.AddComponent<LifecycleSpy>();

        UnityEngine.Object.DontDestroyOnLoad(parent);
        Assert.That(_unity.Registry.DontDestroyOnLoadObjects, Contains.Item(parent));

        UnityEngine.Object.Destroy(parent);
        Assert.That(parent == null, Is.True);
        Assert.That(parentSpy == null, Is.True);
        Assert.That(child == null, Is.True);
        Assert.That(childSpy == null, Is.True);
        Assert.That(parentSpy.Events, Contains.Item("OnDisable"));
        Assert.That(parentSpy.Events, Contains.Item("OnDestroy"));
        Assert.That(childSpy.Events, Contains.Item("OnDestroy"));
        Assert.That(_unity.Registry.DontDestroyOnLoadObjects, Does.Not.Contain(parent));

        // Delayed destroy
        var temp = new GameObject("Temp");
        var tempSpy = temp.AddComponent<LifecycleSpy>();
        UnityEngine.Object.Destroy(temp, 0.5f);
        Assert.That(temp != null, Is.True);

        _unity.StepUpdate(0.25f);
        Assert.That(temp != null, Is.True);

        _unity.StepUpdate(0.30f);
        Assert.That(temp == null, Is.True);
        Assert.That(tempSpy == null, Is.True);
        Assert.That(tempSpy.Events, Contains.Item("OnDestroy"));

        // DestroyImmediate on a single component leaves GameObject alive
        var host = new GameObject("Host");
        var marker = host.AddComponent<MarkerComponent>();
        UnityEngine.Object.DestroyImmediate(marker);
        Assert.That(marker == null, Is.True);
        Assert.That(host != null, Is.True);
        Assert.That(host.GetComponent<MarkerComponent>() == null, Is.True);
    }

    [Test]
    public void TransformHierarchy_ComputesWorldSpaceAndWorldPositionStays()
    {
        var parent = new GameObject("Parent");
        parent.transform.position = new Vector3(10f, 2f, 0f);
        parent.transform.eulerAngles = new Vector3(0f, 90f, 0f);
        parent.transform.localScale = new Vector3(2f, 2f, 2f);

        var child = new GameObject("Child");
        child.transform.SetParent(parent.transform, worldPositionStays: false);
        child.transform.localPosition = new Vector3(0f, 0f, 5f);

        Assert.That(parent.transform.childCount, Is.EqualTo(1));
        Assert.That(parent.transform.GetChild(0), Is.SameAs(child.transform));
        Assert.That(child.transform.parent, Is.SameAs(parent.transform));

        // Parent rotated +90 deg around Y with scale 2: local (0,0,5) -> world offset (10,0,0)
        AssertVectorClose(child.transform.position, new Vector3(20f, 2f, 0f));
        AssertVectorClose(child.transform.forward, new Vector3(1f, 0f, 0f));
        AssertVectorClose(child.transform.right, new Vector3(0f, 0f, -1f));
        AssertVectorClose(child.transform.up, new Vector3(0f, 1f, 0f));

        // TransformPoint / InverseTransformPoint round-trip
        var worldPt = parent.transform.TransformPoint(new Vector3(1f, 0f, 0f));
        AssertVectorClose(parent.transform.InverseTransformPoint(worldPt), new Vector3(1f, 0f, 0f));

        // TransformDirection / InverseTransformDirection round-trip
        var worldDir = parent.transform.TransformDirection(Vector3.forward);
        AssertVectorClose(parent.transform.InverseTransformDirection(worldDir), Vector3.forward);

        // Detaching with worldPositionStays: true preserves world position
        var prevWorld = child.transform.position;
        child.transform.SetParent(null, worldPositionStays: true);
        AssertVectorClose(child.transform.position, prevWorld);
        Assert.That(parent.transform.childCount, Is.EqualTo(0));
    }

    [Test]
    public void Transform_SetPositionRotationAndDirections_Work()
    {
        var go = new GameObject("Mover");
        var tr = go.transform;

        tr.localEulerAngles = new Vector3(0f, 90f, 0f);
        AssertVectorClose(tr.localEulerAngles, new Vector3(0f, 90f, 0f));

        tr.eulerAngles = new Vector3(0f, 180f, 0f);
        AssertVectorClose(tr.eulerAngles, new Vector3(0f, 180f, 0f));

        tr.forward = Vector3.right;
        AssertVectorClose(tr.forward, Vector3.right);

        tr.right = Vector3.forward;
        AssertVectorClose(tr.right, Vector3.forward);

        tr.up = Vector3.right;
        AssertVectorClose(tr.up, Vector3.right);
    }

    [Test]
    public void Coroutines_SupportNullWaitSecondsFixedEndOfFrameNestedAndStop()
    {
        var go = new GameObject("Runner");
        var host = go.AddComponent<CoroutineHost>();

        // yield return null
        host.StartCoroutine(host.YieldNullRoutine());
        Assert.That(host.Log, Is.EqualTo(new[] { "start" }));
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Is.EqualTo(new[] { "start", "after-null" }));

        // WaitForSeconds
        host.Log.Clear();
        host.StartCoroutine(host.WaitSecondsRoutine(0.5f));
        Assert.That(host.Log, Is.EqualTo(new[] { "before-wait" }));
        _unity.StepUpdate(0.3f);
        Assert.That(host.Log, Is.EqualTo(new[] { "before-wait" }));
        _unity.StepUpdate(0.25f);
        Assert.That(host.Log, Is.EqualTo(new[] { "before-wait", "after-wait" }));

        // WaitForFixedUpdate
        host.Log.Clear();
        host.StartCoroutine(host.WaitFixedRoutine());
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Is.EqualTo(new[] { "before-fixed" }));
        _unity.StepFixedUpdate(0.02f);
        Assert.That(host.Log, Is.EqualTo(new[] { "before-fixed", "after-fixed" }));

        // WaitForEndOfFrame
        host.Log.Clear();
        host.StartCoroutine(host.WaitEndOfFrameRoutine());
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Is.EqualTo(new[] { "before-eof" }));
        _unity.StepLateUpdate();
        Assert.That(host.Log, Is.EqualTo(new[] { "before-eof", "after-eof" }));

        // Nested coroutine
        host.Log.Clear();
        host.StartCoroutine(host.NestedRoutine());
        Assert.That(host.Log, Is.EqualTo(new[] { "outer-start", "inner-start" }));
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Is.EqualTo(new[] { "outer-start", "inner-start", "inner-end", "outer-end" }));

        // StopCoroutine & StopAllCoroutines
        host.Log.Clear();
        var handle = host.StartCoroutine(host.InfiniteRoutine());
        Assert.That(host.Log, Has.Count.EqualTo(1));
        host.StopCoroutine(handle);
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Has.Count.EqualTo(1));

        host.StartCoroutine(host.InfiniteRoutine());
        host.StopAllCoroutines();
        _unity.StepUpdate(0.016f);
        Assert.That(host.Log, Has.Count.EqualTo(2));
    }

    [Test]
    public void Extensibility_UseModuleAndRegisterProperty_Work()
    {
        var module = Substitute.For<IUnityHarnessModule>();
        _unity.UseModule(module);
        module.Received(1).Apply(Arg.Any<Harmony>(), _unity.Registry);

        _unity.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic), defaultValue: false);
        var go = new GameObject("Body");
        var rb = go.AddComponent<Rigidbody>();
        Assert.That(rb.isKinematic, Is.False);
        rb.isKinematic = true;
        Assert.That(rb.isKinematic, Is.True);

        _unity.Dispose();
        module.Received(1).Reset();
    }

    [Test]
    public void Dispose_ThrowsOnSubsequentStepCalls()
    {
        _unity.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _unity.StepUpdate());
        Assert.Throws<ObjectDisposedException>(() => _unity.StepFixedUpdate());
        Assert.Throws<ObjectDisposedException>(() => _unity.StepLateUpdate());
        Assert.Throws<ObjectDisposedException>(() => _unity.StepFrame());
    }

    private static void AssertVectorClose(Vector3 actual, Vector3 expected, float eps = 1e-3f)
    {
        Assert.That(actual.x, Is.EqualTo(expected.x).Within(eps), $"x mismatch: actual={actual} expected={expected}");
        Assert.That(actual.y, Is.EqualTo(expected.y).Within(eps), $"y mismatch: actual={actual} expected={expected}");
        Assert.That(actual.z, Is.EqualTo(expected.z).Within(eps), $"z mismatch: actual={actual} expected={expected}");
    }
}
