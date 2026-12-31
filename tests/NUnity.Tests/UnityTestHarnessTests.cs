using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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

    [RequireComponent(typeof(RectTransform))]
    private sealed class RectTransformRequiringBehaviour : MonoBehaviour
    {
    }

    [Test]
    public void RectTransform_UpgradeLayoutPropertiesAndParentRect_Work()
    {
        var ui = new UnityUiHarnessModule();
        _unity!.UseModule(ui);
        // Re-applying module on a subsequent harness reuses existing Harmony patches cleanly
        _unity.UseModule(ui);

        var canvasGo = new GameObject("Canvas", typeof(RectTransform));
        var canvasRt = (RectTransform)canvasGo.transform;
        Assert.That(canvasGo.GetComponent<RectTransform>(), Is.SameAs(canvasRt));
        Assert.That(canvasGo.AddComponent<RectTransform>(), Is.SameAs(canvasRt));

        canvasRt.anchorMin = Vector2.zero;
        canvasRt.anchorMax = Vector2.zero;
        canvasRt.pivot = new Vector2(0.5f, 0.5f);
        canvasRt.sizeDelta = new Vector2(1920f, 1080f);
        Assert.That(canvasRt.rect.width, Is.EqualTo(1920f).Within(1e-3f));
        Assert.That(canvasRt.rect.height, Is.EqualTo(1080f).Within(1e-3f));

        // Upgrading an existing Transform with parent/child preserves hierarchy
        var panelGo = new GameObject("Panel");
        var childGo = new GameObject("Child");
        panelGo.transform.SetParent(canvasRt, false);
        childGo.transform.SetParent(panelGo.transform, false);

        var uiComp = panelGo.AddComponent<RectTransformRequiringBehaviour>();
        Assert.That(uiComp != null, Is.True);
        var panelRt = (RectTransform)panelGo.transform;
        Assert.That(panelRt.parent, Is.SameAs(canvasRt));
        Assert.That(canvasRt.GetChild(0), Is.SameAs(panelRt));
        Assert.That(childGo.transform.parent, Is.SameAs(panelRt));

        panelRt.anchorMin = new Vector2(0.5f, 0.5f);
        panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.anchoredPosition = new Vector2(40f, -20f);
        panelRt.sizeDelta = new Vector2(980f, 760f);

        Assert.That(panelRt.anchorMin, Is.EqualTo(new Vector2(0.5f, 0.5f)));
        Assert.That(panelRt.anchorMax, Is.EqualTo(new Vector2(0.5f, 0.5f)));
        Assert.That(panelRt.pivot, Is.EqualTo(new Vector2(0.5f, 0.5f)));
        Assert.That(panelRt.anchoredPosition, Is.EqualTo(new Vector2(40f, -20f)));
        Assert.That(panelRt.sizeDelta, Is.EqualTo(new Vector2(980f, 760f)));
        Assert.That(panelRt.rect.width, Is.EqualTo(980f).Within(1e-3f));
        Assert.That(panelRt.rect.height, Is.EqualTo(760f).Within(1e-3f));

        // Stretched child derives rect from parent RectTransform
        var stretchRt = childGo.AddComponent<RectTransform>();
        stretchRt.anchorMin = Vector2.zero;
        stretchRt.anchorMax = Vector2.one;
        stretchRt.offsetMin = new Vector2(10f, 20f);
        stretchRt.offsetMax = new Vector2(-10f, -20f);
        Assert.That(stretchRt.rect.width, Is.EqualTo(960f).Within(1e-3f));
        Assert.That(stretchRt.rect.height, Is.EqualTo(720f).Within(1e-3f));

        // Internal sendChildDimensionsChange property used by UnityEngine.UI.LayoutGroup.OnEnable/OnDisable
        var sendChildProp = typeof(RectTransform).GetProperty("sendChildDimensionsChange", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (sendChildProp != null)
        {
            Assert.That((bool)sendChildProp.GetValue(stretchRt)!, Is.False);
            sendChildProp.SetValue(stretchRt, true);
            Assert.That((bool)sendChildProp.GetValue(stretchRt)!, Is.True);
        }
    }

    [Test]
    public void Transform_SiblingOrdering_ScreenAndUnscaledTime_Work()
    {
        var ui = new UnityUiHarnessModule();
        _unity!.UseModule(ui);

        var parent = new GameObject("Parent");
        var first = new GameObject("First");
        var second = new GameObject("Second");
        var third = new GameObject("Third");
        first.transform.SetParent(parent.transform, false);
        second.transform.SetParent(parent.transform, false);
        third.transform.SetParent(parent.transform, false);

        Assert.That(parent.transform.GetSiblingIndex(), Is.EqualTo(0));
        parent.transform.SetAsLastSibling();
        parent.transform.SetAsFirstSibling();
        Assert.That(first.transform.GetSiblingIndex(), Is.EqualTo(0));
        Assert.That(second.transform.GetSiblingIndex(), Is.EqualTo(1));
        Assert.That(third.transform.GetSiblingIndex(), Is.EqualTo(2));

        first.transform.SetAsLastSibling();
        Assert.That(first.transform.GetSiblingIndex(), Is.EqualTo(2));
        Assert.That(parent.transform.GetChild(2), Is.SameAs(first.transform));

        first.transform.SetAsFirstSibling();
        Assert.That(first.transform.GetSiblingIndex(), Is.EqualTo(0));

        third.transform.SetSiblingIndex(1);
        Assert.That(third.transform.GetSiblingIndex(), Is.EqualTo(1));

        ui.ScreenWidth = 2560;
        ui.ScreenHeight = 1440;
        Assert.That(Screen.width, Is.EqualTo(2560));
        Assert.That(Screen.height, Is.EqualTo(1440));

        _unity.Registry.TimeScale = 0f;
        _unity.StepUpdate(0.25f);
        Assert.That(Time.time, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(Time.unscaledTime, Is.EqualTo(0.25f).Within(1e-4f));

        var padding = new RectOffset(4, 8, 12, 16);
        Assert.Multiple(() =>
        {
            Assert.That(padding.left, Is.EqualTo(4));
            Assert.That(padding.right, Is.EqualTo(8));
            Assert.That(padding.top, Is.EqualTo(12));
            Assert.That(padding.bottom, Is.EqualTo(16));
            Assert.That(padding.horizontal, Is.EqualTo(12));
            Assert.That(padding.vertical, Is.EqualTo(28));
        });
    }

    [Test]
    public void SetActive_True_AllowsAddComponentInsideAwakeWithoutCollectionModifiedException()
    {
        var go = new GameObject("AddInAwakeHost");
        go.SetActive(false);
        var host = go.AddComponent<AddComponentInAwakeBehaviour>();

        Assert.DoesNotThrow(() => go.SetActive(true));
        Assert.That(host.AddedComponent, Is.Not.Null);
    }

    private sealed class AddComponentInAwakeBehaviour : MonoBehaviour
    {
        public DummyChildComponent? AddedComponent;

        private void Awake()
        {
            AddedComponent = gameObject.AddComponent<DummyChildComponent>();
        }
    }

    private sealed class DummyChildComponent : MonoBehaviour { }

    [Test]
    public void Transform_HasChanged_TracksStateViaMathAndHierarchyModule()
    {
        var module = new UnityMathAndHierarchyModule();
        _unity.UseModule(module);

        var go = new GameObject("HasChangedGo");
        var tr = go.transform;
        Assert.That(tr.hasChanged, Is.False);

        tr.hasChanged = true;
        Assert.That(tr.hasChanged, Is.True);

        tr.hasChanged = false;
        Assert.That(tr.hasChanged, Is.False);
    }

    [Test]
    public void Transform_TransformVectorAndInverseTransformVector_ApplyRotationAndScaleWithoutTranslation()
    {
        _unity.UseModule(new UnityMathAndHierarchyModule());

        var go = new GameObject("ScaledRotated");
        go.transform.position = new Vector3(100f, 50f, -25f);
        go.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        go.transform.localScale = new Vector3(2f, 3f, 4f);

        var worldVec = go.transform.TransformVector(new Vector3(1f, 2f, 3f));
        // Local (1,2,3) scaled -> (2,6,12), rotated +90 deg around Y -> (12, 6, -2)
        AssertVectorClose(worldVec, new Vector3(12f, 6f, -2f));

        var localVec = go.transform.InverseTransformVector(worldVec);
        AssertVectorClose(localVec, new Vector3(1f, 2f, 3f));

        // Transform.root walks up to the top-level root
        var child = new GameObject("Child");
        child.transform.SetParent(go.transform, false);
        var grandChild = new GameObject("GrandChild");
        grandChild.transform.SetParent(child.transform, false);
        Assert.That(grandChild.transform.root, Is.SameAs(go.transform));
        Assert.That(go.transform.root, Is.SameAs(go.transform));
    }

    [Test]
    public void GetInstanceID_ReturnsStableDistinctNonZeroIds_AndFallsBackWhenNoActiveRegistry()
    {
        var go1 = new GameObject("One");
        var go2 = new GameObject("Two");
        var comp = go1.AddComponent<MarkerComponent>();

        var id1 = go1.GetInstanceID();
        var id2 = go2.GetInstanceID();
        var compId = comp.GetInstanceID();

        Assert.That(id1, Is.Not.EqualTo(0));
        Assert.That(go1.GetInstanceID(), Is.EqualTo(id1));
        Assert.That(id2, Is.Not.EqualTo(id1));
        Assert.That(compId, Is.Not.EqualTo(id1));
        Assert.That(compId, Is.Not.EqualTo(id2));

        var patchesType = typeof(UnityTestHarness).Assembly.GetType("NUnity.UnityHarmonyPatches")!;
        var activeRegistryProp = patchesType.GetProperty("ActiveRegistry", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var prevRegistry = activeRegistryProp.GetValue(null);
        try
        {
            activeRegistryProp.SetValue(null, null);
            Assert.That(go1.GetInstanceID(), Is.Not.EqualTo(0));
        }
        finally
        {
            activeRegistryProp.SetValue(null, prevRegistry);
        }
    }

    private sealed class ReentrantDestroySpy : MonoBehaviour
    {
        public int OnDestroyCalls;

        private void OnDestroy()
        {
            OnDestroyCalls++;
            UnityEngine.Object.Destroy(gameObject);
        }
    }

    [Test]
    public void Destroy_WhenOnDestroyCallsDestroyOnSelf_DoesNotStackOverflow()
    {
        var go = new GameObject("Reentrant");
        var spy = go.AddComponent<ReentrantDestroySpy>();

        UnityEngine.Object.Destroy(go);

        Assert.That(go == null, Is.True);
        Assert.That(spy == null, Is.True);
        Assert.That(spy.OnDestroyCalls, Is.EqualTo(1));
    }

    [RequireComponent(typeof(BoxCollider))]
    private sealed class BoxColliderRequiringBehaviour : MonoBehaviour
    {
    }

    [Test]
    public void UnityObjectRegistry_DirectRegistrationNamesAndHierarchyActivity_CoverAllBranches()
    {
        var registry = _unity!.Registry;

        // RegisterComponent on an unregistered GameObject initializes component list & tracks object
        var unregGo = (GameObject)RuntimeHelpers.GetUninitializedObject(typeof(GameObject));
        var unregComp = (MarkerComponent)RuntimeHelpers.GetUninitializedObject(typeof(MarkerComponent));
        registry.RegisterComponent(unregGo, unregComp);
        Assert.That(registry.TryGetComponents(unregGo, out var comps), Is.True);
        Assert.That(comps, Does.Contain(unregComp));
        Assert.That(registry.TryGetOwner(unregComp, out var owner), Is.True);
        Assert.That(owner, Is.SameAs(unregGo));

        // GetOrCreateTransformState creates and caches state for an unregistered Transform
        var unregTr = (Transform)RuntimeHelpers.GetUninitializedObject(typeof(Transform));
        var trState1 = registry.GetOrCreateTransformState(unregTr);
        var trState2 = registry.GetOrCreateTransformState(unregTr);
        Assert.That(trState1, Is.Not.Null);
        Assert.That(trState2, Is.SameAs(trState1));

        // GetName returns string.Empty for an unknown object
        var unknownObj = (MarkerComponent)RuntimeHelpers.GetUninitializedObject(typeof(MarkerComponent));
        Assert.That(registry.GetName(unknownObj), Is.EqualTo(string.Empty));

        // GetName / SetName on a registered Component delegate to its owning GameObject
        var namedGo = new GameObject("OriginalName");
        var ownedComp = namedGo.AddComponent<MarkerComponent>();
        Assert.That(registry.GetName(ownedComp), Is.EqualTo("OriginalName"));
        registry.SetName(ownedComp, "RenamedViaComp");
        Assert.That(registry.GetName(namedGo), Is.EqualTo("RenamedViaComp"));
        Assert.That(registry.GetName(ownedComp), Is.EqualTo("RenamedViaComp"));

        // IsActiveInHierarchy returns true when activeSelf is true and no Transform is registered
        registry.SetActiveSelf(unregGo, true);
        Assert.That(registry.IsActiveInHierarchy(unregGo), Is.True);

        // IsActiveInHierarchy returns false when an ancestor is inactive or destroyed
        var parentGo = new GameObject("Parent");
        var childGo = new GameObject("Child");
        childGo.transform.SetParent(parentGo.transform, false);
        Assert.That(registry.IsActiveInHierarchy(childGo), Is.True);

        parentGo.SetActive(false);
        Assert.That(registry.IsActiveInHierarchy(childGo), Is.False);

        parentGo.SetActive(true);
        UnityEngine.Object.Destroy(parentGo);
        Assert.That(registry.IsActiveInHierarchy(childGo), Is.False);
    }

    [Test]
    public void UnityUiHarnessModule_CanvasRendererRequiresRectTransformAndNullRegistryGuards_Work()
    {
        var ui = new UnityUiHarnessModule();
        _unity!.UseModule(ui);

        // CanvasRenderer triggers RectTransform upgrade and tracks color/alpha
        var crGo = new GameObject("CanvasRendererHost");
        var cr = crGo.AddComponent<CanvasRenderer>();
        Assert.That(crGo.transform, Is.InstanceOf<RectTransform>());
        Assert.That(cr.GetColor(), Is.EqualTo(Color.white));
        Assert.That(cr.GetAlpha(), Is.EqualTo(1f).Within(1e-5f));

        cr.SetAlpha(0.35f);
        Assert.That(cr.GetAlpha(), Is.EqualTo(0.35f).Within(1e-5f));
        var alphaOnlyColor = cr.GetColor();
        Assert.That(alphaOnlyColor.r, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(alphaOnlyColor.g, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(alphaOnlyColor.b, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(alphaOnlyColor.a, Is.EqualTo(0.35f).Within(1e-5f));

        cr.SetColor(new Color(0.2f, 0.4f, 0.6f, 0.8f));
        var setColor = cr.GetColor();
        Assert.That(setColor.r, Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(setColor.g, Is.EqualTo(0.4f).Within(1e-5f));
        Assert.That(setColor.b, Is.EqualTo(0.6f).Within(1e-5f));
        Assert.That(cr.GetAlpha(), Is.EqualTo(0.8f).Within(1e-5f));

        cr.SetAlpha(0.5f);
        var updatedColor = cr.GetColor();
        Assert.That(updatedColor.r, Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(updatedColor.g, Is.EqualTo(0.4f).Within(1e-5f));
        Assert.That(updatedColor.b, Is.EqualTo(0.6f).Within(1e-5f));
        Assert.That(updatedColor.a, Is.EqualTo(0.5f).Within(1e-5f));

        // Non-RectTransform RequireComponent does not upgrade transform
        var nonUiGo = new GameObject("NonUiHost");
        nonUiGo.AddComponent<BoxColliderRequiringBehaviour>();
        Assert.That(nonUiGo.transform, Is.Not.InstanceOf<RectTransform>());

        // EnsureRectTransform fallback creates & registers a RectTransform when none exists
        var unregGo = (GameObject)RuntimeHelpers.GetUninitializedObject(typeof(GameObject));
        var createdRt = unregGo.AddComponent<RectTransform>();
        Assert.That(createdRt, Is.InstanceOf<RectTransform>());
        Assert.That(_unity.Registry.TryGetTransform(unregGo, out var storedTr), Is.True);
        Assert.That(storedTr, Is.SameAs(createdRt));

        // Null-registry guards after ui.Reset()
        ui.Reset();
        var noUiGo = new GameObject("NoUi");
        Assert.That(noUiGo.transform.GetSiblingIndex(), Is.EqualTo(0));
        var noUiGo2 = new GameObject("NoUi2");
        Assert.That(noUiGo2.AddComponent<MarkerComponent>(), Is.Not.Null);
    }

    private sealed class AwakeSuppressSpy : MonoBehaviour
    {
        public static int AwakeCalls;
        private void Awake() => AwakeCalls++;
    }

    private static bool SuppressAwakePrefix() => false;

    [Test]
    public void HarmonyAwakeSuppression_RemainsActiveAcrossRepeatedPatchUnpatchCycles()
    {
        var awakeMethod = AccessTools.Method(typeof(AwakeSuppressSpy), "Awake");
        Assert.That(awakeMethod, Is.Not.Null);

        AwakeSuppressSpy.AwakeCalls = 0;
        var patcher = new Harmony($"com.nunity.tests.awakesuppress.{Guid.NewGuid():N}");
        var prefix = new HarmonyMethod(typeof(UnityTestHarnessTests), nameof(SuppressAwakePrefix));

        try
        {
            for (var i = 0; i < 65; i++)
            {
                patcher.Patch(awakeMethod, prefix: prefix);
                var go = new GameObject($"AwakeSuppressed_{i}");
                go.AddComponent<AwakeSuppressSpy>();
                Assert.That(AwakeSuppressSpy.AwakeCalls, Is.EqualTo(0), $"Awake should remain suppressed on iteration {i}.");
                patcher.Unpatch(awakeMethod, HarmonyPatchType.Prefix, patcher.Id);
            }

            // After unpatching, Awake must execute normally again.
            var unpatchedGo = new GameObject("AwakeUnpatched");
            unpatchedGo.AddComponent<AwakeSuppressSpy>();
            Assert.That(AwakeSuppressSpy.AwakeCalls, Is.EqualTo(1));
        }
        finally
        {
            patcher.UnpatchAll(patcher.Id);
            AwakeSuppressSpy.AwakeCalls = 0;
        }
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
