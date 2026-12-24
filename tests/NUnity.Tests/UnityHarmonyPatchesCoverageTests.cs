using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityHarmonyPatchesCoverageTests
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

    private sealed class ProbeComponent : MonoBehaviour
    {
        public string Label = string.Empty;
    }

    private sealed class SecondaryComponent : MonoBehaviour
    {
    }

    private sealed class CoroutineRunner : MonoBehaviour
    {
        public int Ticks;

        public IEnumerator CountForever()
        {
            while (true)
            {
                Ticks++;
                yield return null;
            }
        }
    }

    [Test]
    public void Object_CompareDestroyedAndDestroyOverloads_BehaveLikeUnity()
    {
        var a = new GameObject("A");
        var b = new GameObject("B");
        var alive = new GameObject("Alive");

        // DestroyImmediate(obj, allowDestroyingAssets: true)
        UnityEngine.Object.DestroyImmediate(a, allowDestroyingAssets: true);
        // Destroy(obj, t <= 0f) destroys immediately
        UnityEngine.Object.Destroy(b, 0f);

        Assert.That(a == null, Is.True);
        Assert.That(b == null, Is.True);
        // Two destroyed objects compare equal in Unity's CompareBaseObjects
        Assert.That(a == b, Is.True);
        Assert.That(a == alive, Is.False);

        // Delayed destroy on null or already-destroyed objects is a safe no-op
        Assert.DoesNotThrow(() => UnityEngine.Object.Destroy(null, 1f));
        Assert.DoesNotThrow(() => UnityEngine.Object.Destroy(a, 1f));

        // Negative delay also destroys immediately
        var c = new GameObject("C");
        UnityEngine.Object.Destroy(c, -0.5f);
        Assert.That(c == null, Is.True);
    }

    [Test]
    public void Object_FindObjectsOfType_FiltersActiveInactiveAndDestroyed()
    {
        var activeGo = new GameObject("Active");
        var activeProbe = activeGo.AddComponent<ProbeComponent>();

        var inactiveGo = new GameObject("Inactive");
        var inactiveProbe = inactiveGo.AddComponent<ProbeComponent>();
        inactiveGo.SetActive(false);

        var destroyedGo = new GameObject("Destroyed");
        destroyedGo.AddComponent<ProbeComponent>();
        UnityEngine.Object.Destroy(destroyedGo);

        var activeGameObjects = UnityEngine.Object.FindObjectsOfType(typeof(GameObject), includeInactive: false);
        Assert.That(activeGameObjects, Does.Contain(activeGo));
        Assert.That(activeGameObjects, Does.Not.Contain(inactiveGo));
        Assert.That(activeGameObjects, Does.Not.Contain(destroyedGo));

        var allGameObjects = UnityEngine.Object.FindObjectsOfType(typeof(GameObject), includeInactive: true);
        Assert.That(allGameObjects, Does.Contain(activeGo));
        Assert.That(allGameObjects, Does.Contain(inactiveGo));
        Assert.That(allGameObjects, Does.Not.Contain(destroyedGo));

        var activeProbes = UnityEngine.Object.FindObjectsOfType(typeof(ProbeComponent), includeInactive: false);
        Assert.That(activeProbes, Is.EquivalentTo(new UnityEngine.Object[] { activeProbe }));

        var allProbes = UnityEngine.Object.FindObjectsOfType(typeof(ProbeComponent), includeInactive: true);
        Assert.That(allProbes, Is.EquivalentTo(new UnityEngine.Object[] { activeProbe, inactiveProbe }));
    }

    [Test]
    public void GameObjectAndComponent_NonGenericAndHierarchyQueries_CoverAllPaths()
    {
        var root = new GameObject("Root");
        var child = new GameObject("Child");
        child.transform.SetParent(root.transform, false);
        var inactiveChild = new GameObject("InactiveChild");
        inactiveChild.transform.SetParent(root.transform, false);
        var inactiveProbe = inactiveChild.AddComponent<ProbeComponent>();
        inactiveProbe.Label = "inactive";
        inactiveChild.SetActive(false);

        var activeGrandChild = new GameObject("ActiveGrandChild");
        activeGrandChild.transform.SetParent(child.transform, false);
        var activeProbe = activeGrandChild.AddComponent<ProbeComponent>();
        activeProbe.Label = "active";

        // Recursive GetComponentInChildren when root itself has no ProbeComponent
        var foundActive = root.GetComponentInChildren(typeof(ProbeComponent), includeInactive: false) as ProbeComponent;
        Assert.That(foundActive, Is.SameAs(activeProbe));

        var foundMissing = root.GetComponentInChildren(typeof(SecondaryComponent), includeInactive: true);
        Assert.That(foundMissing, Is.Null);

        // Inactive-only branch finds inactive component only when includeInactive is true
        var inactiveOnlyRoot = new GameObject("InactiveOnlyRoot");
        var hiddenChild = new GameObject("HiddenChild");
        hiddenChild.transform.SetParent(inactiveOnlyRoot.transform, false);
        var hiddenProbe = hiddenChild.AddComponent<ProbeComponent>();
        hiddenChild.SetActive(false);

        Assert.That(inactiveOnlyRoot.GetComponentInChildren<ProbeComponent>(false), Is.Null);
        Assert.That(inactiveOnlyRoot.GetComponentInChildren<ProbeComponent>(true), Is.SameAs(hiddenProbe));

        // GetComponentInParent when absent walks to root and returns null
        Assert.That(activeGrandChild.GetComponentInParent<SecondaryComponent>(false), Is.Null);

        // Non-generic GetComponent / GetComponents on GameObject and Component
        Assert.That(activeGrandChild.GetComponent(typeof(ProbeComponent)), Is.SameAs(activeProbe));
        Assert.That(activeProbe.GetComponent(typeof(ProbeComponent)), Is.SameAs(activeProbe));

        var nonGenericArr = activeGrandChild.GetComponents(typeof(ProbeComponent));
        Assert.That(nonGenericArr, Has.Length.EqualTo(1));
        Assert.That(nonGenericArr[0], Is.SameAs(activeProbe));

        // Component.GetComponents(list) hits Comp_GetComponentsForListInternal
        var compList = new List<ProbeComponent>();
        activeProbe.GetComponents(compList);
        Assert.That(compList, Is.EqualTo(new[] { activeProbe }));

        // Idempotent SetActive and Behaviour.enabled no-op paths
        root.SetActive(true);
        Assert.That(root.activeSelf, Is.True);
        activeProbe.enabled = true;
        Assert.That(activeProbe.enabled, Is.True);

        // Destroyed GameObject queries return null / empty
        var doomed = new GameObject("Doomed");
        doomed.AddComponent<ProbeComponent>();
        UnityEngine.Object.Destroy(doomed);
        Assert.That(doomed.GetComponentInChildren<ProbeComponent>(true), Is.Null);
        Assert.That(doomed.GetComponentInParent<ProbeComponent>(true), Is.Null);
        Assert.That(doomed.GetComponents<ProbeComponent>(), Is.Empty);

        // Unregistered component returns null transform / component cleanly
        var orphan = (ProbeComponent)RuntimeHelpers.GetUninitializedObject(typeof(ProbeComponent));
        Assert.That(orphan.transform, Is.Null);
        Assert.That(orphan.GetComponent(typeof(ProbeComponent)), Is.Null);
        Assert.That(orphan.GetComponent<ProbeComponent>(), Is.Null);
    }

    [Test]
    public void MonoBehaviour_StopCoroutineByEnumerator_AndInvokeStubs_Work()
    {
        var go = new GameObject("Runner");
        var runner = go.AddComponent<CoroutineRunner>();

        var enumerator = runner.CountForever();
        runner.StartCoroutine(enumerator);
        Assert.That(runner.Ticks, Is.EqualTo(1));

        _unity!.StepUpdate(0.016f);
        Assert.That(runner.Ticks, Is.EqualTo(2));

        // StopCoroutine(IEnumerator) stops ticking
        runner.StopCoroutine(enumerator);
        _unity.StepUpdate(0.016f);
        Assert.That(runner.Ticks, Is.EqualTo(2));

        // Invoke / CancelInvoke / IsInvoking stubs do not throw
        Assert.DoesNotThrow(() => runner.Invoke("NonExistent", 1f));
        Assert.DoesNotThrow(() => runner.InvokeRepeating("NonExistent", 1f, 1f));
        Assert.That(runner.IsInvoking("NonExistent"), Is.False);
        Assert.DoesNotThrow(() => runner.CancelInvoke("NonExistent"));
        Assert.DoesNotThrow(() => runner.CancelInvoke());
    }

    [Test]
    public void Transform_ParentingLocalWorldPoseIsChildOfAndFind_Work()
    {
        _unity!.UseModule(new UnityMathAndHierarchyModule());

        var grandParent = new GameObject("GrandParent");
        grandParent.transform.position = new Vector3(10f, 0f, 0f);
        grandParent.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

        var parent = new GameObject("Parent");
        parent.transform.SetParent(grandParent.transform, worldPositionStays: false);
        parent.transform.localPosition = new Vector3(0f, 2f, 4f);
        parent.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
        parent.transform.localScale = new Vector3(2f, 2f, 2f);

        Assert.That(parent.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
        Assert.That(Quaternion.Angle(parent.transform.localRotation, Quaternion.Euler(0f, 90f, 0f)), Is.LessThan(0.1f));

        // Re-setting the same parent is a no-op
        parent.transform.SetParent(grandParent.transform, worldPositionStays: true);
        Assert.That(parent.transform.parent, Is.SameAs(grandParent.transform));

        var child = new GameObject("Child");
        child.transform.SetPositionAndRotation(new Vector3(5f, 3f, -2f), Quaternion.Euler(0f, 45f, 0f));

        // Reparenting to a non-null parent with worldPositionStays: true preserves world position & rotation
        var expectedWorldPos = child.transform.position;
        var expectedWorldRot = child.transform.rotation;
        child.transform.SetParent(parent.transform, worldPositionStays: true);
        AssertVectorClose(child.transform.position, expectedWorldPos);
        Assert.That(Quaternion.Angle(child.transform.rotation, expectedWorldRot), Is.LessThan(0.1f));

        // Setting world position & rotation on a parented child updates local pose accurately
        var newWorldPos = new Vector3(20f, 10f, -5f);
        var newWorldRot = Quaternion.Euler(0f, 135f, 0f);
        child.transform.SetPositionAndRotation(newWorldPos, newWorldRot);
        AssertVectorClose(child.transform.position, newWorldPos);
        Assert.That(Quaternion.Angle(child.transform.rotation, newWorldRot), Is.LessThan(0.1f));

        // IsChildOf checks self, parent, grandparent, and unrelated transform
        var unrelated = new GameObject("Unrelated");
        Assert.That(child.transform.IsChildOf(child.transform), Is.True);
        Assert.That(child.transform.IsChildOf(parent.transform), Is.True);
        Assert.That(child.transform.IsChildOf(grandParent.transform), Is.True);
        Assert.That(child.transform.IsChildOf(unrelated.transform), Is.False);

        // Transform.Find relative path lookup
        Assert.That(grandParent.transform.Find("Parent/Child"), Is.SameAs(child.transform));
        Assert.That(grandParent.transform.Find("Parent//Child"), Is.SameAs(child.transform));
        Assert.That(grandParent.transform.Find(""), Is.Null);
        Assert.That(grandParent.transform.Find("Parent/Missing"), Is.Null);

        child.SetActive(false);
        Assert.That(grandParent.transform.Find("Parent/Child"), Is.SameAs(child.transform));
    }

    [Test]
    public void Transform_EulerGimbalLockZeroQuaternionAndQuatFromToEdgeCases_Work()
    {
        var go = new GameObject("Rotations");
        var tr = go.transform;

        // Zero quaternion returns Vector3.zero euler angles instead of NaN
        tr.localRotation = new Quaternion(0f, 0f, 0f, 0f);
        Assert.That(tr.localEulerAngles, Is.EqualTo(Vector3.zero));

        // Gimbal lock (+90 deg and -90 deg pitch)
        tr.localEulerAngles = new Vector3(90f, 30f, 0f);
        var posGimbal = tr.localEulerAngles;
        Assert.That(posGimbal.x, Is.EqualTo(90f).Within(0.1f));
        Assert.That(float.IsNaN(posGimbal.y), Is.False);

        tr.localEulerAngles = new Vector3(-90f, 45f, 0f);
        var negGimbal = tr.localEulerAngles;
        Assert.That(negGimbal.x, Is.EqualTo(270f).Within(0.1f));
        Assert.That(float.IsNaN(negGimbal.y), Is.False);

        // QuatFromTo: identical direction (dot > 0.999999)
        tr.right = Vector3.right;
        AssertVectorClose(tr.right, Vector3.right);

        // QuatFromTo: opposite direction along X (dot < -0.999999, UnitX x a == 0 fallback)
        tr.right = Vector3.left;
        AssertVectorClose(tr.right, Vector3.left);

        // QuatFromTo: opposite direction along Y (dot < -0.999999, UnitX x a != 0 path)
        tr.up = Vector3.down;
        AssertVectorClose(tr.up, Vector3.down);

        // QuatFromTo: identical up direction
        tr.up = Vector3.up;
        AssertVectorClose(tr.up, Vector3.up);
    }

    [Test]
    public void Time_GettersAndSetters_ReflectHarnessClock()
    {
        Time.fixedDeltaTime = 0.025f;
        Time.timeScale = 0.5f;

        Assert.That(Time.fixedDeltaTime, Is.EqualTo(0.025f).Within(1e-5f));
        Assert.That(Time.timeScale, Is.EqualTo(0.5f).Within(1e-5f));

        _unity!.StepFrame(deltaTime: 0.1f, fixedSteps: 2);

        Assert.Multiple(() =>
        {
            Assert.That(Time.deltaTime, Is.EqualTo(0.05f).Within(1e-4f));
            Assert.That(Time.unscaledDeltaTime, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(Time.fixedTime, Is.EqualTo(0.05f).Within(1e-4f));
            Assert.That(Time.frameCount, Is.EqualTo(1));
            Assert.That(Time.realtimeSinceStartup, Is.GreaterThan(0f));
        });
    }

    [Test]
    public void UnsafeUtility_NativeArrayAllocationCopyAndDispose_WorkHeadlessly()
    {
        var arr = new NativeArray<int>(4, Allocator.Temp);
        try
        {
            NativeArray<int>.Copy(new[] { 10, 20, 30, 40 }, 0, arr, 0, 4);
            Assert.That(arr[0], Is.EqualTo(10));
            Assert.That(arr[1], Is.EqualTo(20));
            Assert.That(arr[2], Is.EqualTo(30));
            Assert.That(arr[3], Is.EqualTo(40));
        }
        finally
        {
            arr.Dispose();
        }
    }

    private static void AssertVectorClose(Vector3 actual, Vector3 expected, float eps = 1e-3f)
    {
        Assert.That(actual.x, Is.EqualTo(expected.x).Within(eps), $"x mismatch: actual={actual} expected={expected}");
        Assert.That(actual.y, Is.EqualTo(expected.y).Within(eps), $"y mismatch: actual={actual} expected={expected}");
        Assert.That(actual.z, Is.EqualTo(expected.z).Within(eps), $"z mismatch: actual={actual} expected={expected}");
    }
}
