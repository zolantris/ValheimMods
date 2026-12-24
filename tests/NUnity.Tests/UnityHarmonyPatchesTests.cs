using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace NUnity.Tests;

[TestFixture]
[NonParallelizable]
public class UnityHarmonyPatchesTests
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

    private sealed class TagComponent : MonoBehaviour
    {
        public string Label = string.Empty;
    }

    private sealed class OtherComponent : MonoBehaviour
    {
    }

    private sealed class LifecycleCounter : MonoBehaviour
    {
        public int EnableCount;
        public int DisableCount;

        private void OnEnable() => EnableCount++;
        private void OnDisable() => DisableCount++;
    }

    private sealed class CoroutineAndInvokeBehaviour : MonoBehaviour
    {
        public int TickCount;

        public IEnumerator CountingRoutine()
        {
            while (true)
            {
                TickCount++;
                yield return null;
            }
        }
    }

    [Test]
    public void Object_ImplicitBoolAndDestroyOverloads_BehaveConsistently()
    {
        var go = new GameObject("AliveObj");
        Assert.That((bool)go, Is.True);

        // Destroy with <= 0 delay destroys immediately
        UnityEngine.Object.Destroy(go, 0f);
        Assert.That((bool)go, Is.False);
        Assert.That(go == null, Is.True);

        // Destroying null or already-destroyed object with delay is a safe no-op
        Assert.DoesNotThrow(() => UnityEngine.Object.Destroy(null, 1f));
        Assert.DoesNotThrow(() => UnityEngine.Object.Destroy(go, 1f));

        // DestroyImmediate 2-argument overload
        var go2 = new GameObject("ImmediateObj");
        Assert.That((bool)go2, Is.True);
        UnityEngine.Object.DestroyImmediate(go2, allowDestroyingAssets: true);
        Assert.That((bool)go2, Is.False);
        Assert.DoesNotThrow(() => UnityEngine.Object.DestroyImmediate(go2, allowDestroyingAssets: false));
        Assert.DoesNotThrow(() => UnityEngine.Object.DestroyImmediate(null, allowDestroyingAssets: true));
    }

    [Test]
    public void Object_FindObjectsOfType_FiltersActiveInactiveAndDestroyed()
    {
        var activeGo = new GameObject("Active");
        var activeTag = activeGo.AddComponent<TagComponent>();
        activeTag.Label = "active";

        var inactiveGo = new GameObject("Inactive");
        var inactiveTag = inactiveGo.AddComponent<TagComponent>();
        inactiveTag.Label = "inactive";
        inactiveGo.SetActive(false);

        var destroyedGo = new GameObject("Destroyed");
        destroyedGo.AddComponent<TagComponent>();
        UnityEngine.Object.DestroyImmediate(destroyedGo);

        var activeTags = UnityEngine.Object.FindObjectsOfType(typeof(TagComponent), includeInactive: false);
        Assert.That(activeTags, Has.Length.EqualTo(1));
        Assert.That(activeTags[0], Is.SameAs(activeTag));

        var allTags = UnityEngine.Object.FindObjectsOfType(typeof(TagComponent), includeInactive: true);
        Assert.That(allTags, Has.Length.EqualTo(2));
        Assert.That(allTags, Contains.Item(activeTag));
        Assert.That(allTags, Contains.Item(inactiveTag));

        var activeGameObjects = UnityEngine.Object.FindObjectsOfType(typeof(GameObject), includeInactive: false);
        Assert.That(activeGameObjects, Has.Length.EqualTo(1));
        Assert.That(activeGameObjects[0], Is.SameAs(activeGo));

        var allGameObjects = UnityEngine.Object.FindObjectsOfType(typeof(GameObject), includeInactive: true);
        Assert.That(allGameObjects, Has.Length.EqualTo(2));
        Assert.That(allGameObjects, Contains.Item(activeGo));
        Assert.That(allGameObjects, Contains.Item(inactiveGo));
    }

    [Test]
    public void ComponentQueries_NonGenericListRecursionAndDestroyedGuards_Work()
    {
        var root = new GameObject("Root");
        var child = new GameObject("Child");
        child.transform.SetParent(root.transform, worldPositionStays: false);
        var grandChild = new GameObject("GrandChild");
        grandChild.transform.SetParent(child.transform, worldPositionStays: false);

        var grandTag = grandChild.AddComponent<TagComponent>();
        grandTag.Label = "grand";
        var secondTag = grandChild.AddComponent<TagComponent>();
        secondTag.Label = "second";

        // Non-generic GetComponent on GameObject and Component
        Assert.That(grandChild.GetComponent(typeof(TagComponent)), Is.SameAs(grandTag));
        Assert.That(grandChild.GetComponent(typeof(OtherComponent)), Is.Null);
        Assert.That(grandTag.GetComponent(typeof(TagComponent)), Is.SameAs(grandTag));
        Assert.That(grandTag.GetComponent(typeof(OtherComponent)), Is.Null);

        // Component.GetComponents(List<T>) hits Comp_GetComponentsForListInternal
        var compList = new List<TagComponent>();
        grandTag.GetComponents(compList);
        Assert.That(compList, Is.EqualTo(new[] { grandTag, secondTag }));

        // Recursive GetComponentInChildren when root lacks the component
        Assert.That(root.GetComponentInChildren<TagComponent>(includeInactive: false), Is.SameAs(grandTag));
        Assert.That(root.GetComponentInChildren<OtherComponent>(includeInactive: true), Is.Null);

        // Inactive grandchild skipped when includeInactive is false, found when true
        grandChild.SetActive(false);
        Assert.That(root.GetComponentInChildren<TagComponent>(includeInactive: false), Is.Null);
        Assert.That(root.GetComponentInChildren<TagComponent>(includeInactive: true), Is.SameAs(grandTag));

        // GetComponentInParent returns null when absent from entire ancestor chain
        Assert.That(grandChild.GetComponentInParent<OtherComponent>(includeInactive: true), Is.Null);

        // Destroyed GameObject queries return null / empty safely
        var doomed = new GameObject("Doomed");
        doomed.AddComponent<TagComponent>();
        UnityEngine.Object.DestroyImmediate(doomed);
        Assert.That(doomed.GetComponentInChildren<TagComponent>(includeInactive: true), Is.Null);
        Assert.That(doomed.GetComponents<TagComponent>(), Is.Empty);
        Assert.That(doomed.GetComponentsInChildren<TagComponent>(includeInactive: true), Is.Empty);
    }

    [Test]
    public void ActiveAndEnabled_IdempotentSetters_DoNotDuplicateLifecycleCallbacks()
    {
        var go = new GameObject("Idempotent");
        var counter = go.AddComponent<LifecycleCounter>();
        Assert.That(counter.EnableCount, Is.EqualTo(1));
        Assert.That(counter.DisableCount, Is.EqualTo(0));

        // Setting active/enabled to their current values must be a no-op
        go.SetActive(true);
        counter.enabled = true;
        Assert.That(counter.EnableCount, Is.EqualTo(1));
        Assert.That(counter.DisableCount, Is.EqualTo(0));

        go.SetActive(false);
        go.SetActive(false);
        Assert.That(counter.DisableCount, Is.EqualTo(1));

        counter.enabled = false;
        counter.enabled = false;
        Assert.That(counter.DisableCount, Is.EqualTo(1));
    }

    [Test]
    public void MonoBehaviour_StopCoroutineByEnumeratorAndInvokeStubs_Work()
    {
        var go = new GameObject("CoroutineInvoker");
        var host = go.AddComponent<CoroutineAndInvokeBehaviour>();

        var enumerator = host.CountingRoutine();
        host.StartCoroutine(enumerator);
        Assert.That(host.TickCount, Is.EqualTo(1));

        _unity!.StepUpdate(0.016f);
        Assert.That(host.TickCount, Is.EqualTo(2));

        host.StopCoroutine(enumerator);
        _unity.StepUpdate(0.016f);
        Assert.That(host.TickCount, Is.EqualTo(2));

        // Invoke / CancelInvoke / IsInvoking stubs
        Assert.DoesNotThrow(() => host.Invoke("DummyMethod", 0.5f));
        Assert.That(host.IsInvoking("DummyMethod"), Is.False);
        Assert.DoesNotThrow(() => host.CancelInvoke("DummyMethod"));
        Assert.DoesNotThrow(() => host.CancelInvoke());
    }

    [Test]
    public void Transform_HierarchyQueriesWorldReparentingAndLocalAccessors_Work()
    {
        var parentA = new GameObject("ParentA");
        parentA.transform.position = new Vector3(10f, 0f, 0f);
        parentA.transform.rotation = YawQuat(90f);

        var parentB = new GameObject("ParentB");
        parentB.transform.position = new Vector3(0f, 5f, 0f);
        parentB.transform.rotation = YawQuat(-90f);

        var child = new GameObject("Child");
        child.transform.SetParent(parentA.transform, worldPositionStays: false);
        // Re-setting same parent is a no-op
        child.transform.SetParent(parentA.transform, worldPositionStays: true);

        var expectedLocalRot = YawQuat(45f);
        child.transform.localPosition = new Vector3(1f, 2f, 3f);
        child.transform.localRotation = expectedLocalRot;
        child.transform.localScale = new Vector3(2f, 3f, 4f);

        AssertVectorClose(child.transform.localPosition, new Vector3(1f, 2f, 3f));
        Assert.That(Quaternion.Angle(child.transform.localRotation, expectedLocalRot), Is.LessThan(1e-2f));
        AssertVectorClose(child.transform.localScale, new Vector3(2f, 3f, 4f));

        // IsChildOf
        Assert.That(child.transform.IsChildOf(parentA.transform), Is.True);
        Assert.That(child.transform.IsChildOf(child.transform), Is.True);
        Assert.That(parentA.transform.IsChildOf(child.transform), Is.False);
        Assert.That(child.transform.IsChildOf(parentB.transform), Is.False);

        // Reparenting to another non-null parent with worldPositionStays: true preserves world pose
        var worldPosBefore = child.transform.position;
        var worldRotBefore = child.transform.rotation;
        child.transform.SetParent(parentB.transform, worldPositionStays: true);
        AssertVectorClose(child.transform.position, worldPosBefore);
        Assert.That(Quaternion.Angle(child.transform.rotation, worldRotBefore), Is.LessThan(1e-2f));

        // Setting world position & rotation on a parented child updates local values accordingly
        var targetWorldPos = new Vector3(4f, 6f, -2f);
        var targetWorldRot = YawQuat(30f);
        child.transform.SetPositionAndRotation(targetWorldPos, targetWorldRot);
        AssertVectorClose(child.transform.position, targetWorldPos);
        Assert.That(Quaternion.Angle(child.transform.rotation, targetWorldRot), Is.LessThan(1e-2f));
    }

    [Test]
    public void Transform_EulerGimbalLockZeroQuaternionAndFromToEdgeCases_Work()
    {
        var go = new GameObject("RotationEdges");
        var tr = go.transform;

        // Zero quaternion yields zero euler angles
        tr.localRotation = new Quaternion(0f, 0f, 0f, 0f);
        AssertVectorClose(tr.localEulerAngles, Vector3.zero);

        // Gimbal lock (+90 deg pitch and -90 deg pitch)
        tr.localEulerAngles = new Vector3(90f, 0f, 0f);
        Assert.That(tr.localEulerAngles.x, Is.EqualTo(90f).Within(1e-2f));

        tr.localEulerAngles = new Vector3(-90f, 0f, 0f);
        Assert.That(tr.localEulerAngles.x, Is.EqualTo(270f).Within(1e-2f));

        // QuatFromTo: identical direction (dot ~ +1)
        tr.right = Vector3.right;
        AssertVectorClose(tr.right, Vector3.right);

        // QuatFromTo: exact opposite direction along X (triggers UnitY ortho fallback)
        tr.right = -Vector3.right;
        AssertVectorClose(tr.right, -Vector3.right);

        // QuatFromTo: exact opposite direction along Y (uses UnitX ortho)
        tr.up = -Vector3.up;
        AssertVectorClose(tr.up, -Vector3.up);
    }

    [Test]
    public void Transform_Find_ResolvesNestedPathsEmptySegmentsAndMissingTargets()
    {
        var root = new GameObject("Root");
        var branch = new GameObject("Branch");
        branch.transform.SetParent(root.transform, worldPositionStays: false);

        var leaf = new GameObject("Leaf");
        leaf.transform.SetParent(branch.transform, worldPositionStays: false);

        var inactiveLeaf = new GameObject("InactiveLeaf");
        inactiveLeaf.transform.SetParent(branch.transform, worldPositionStays: false);
        inactiveLeaf.SetActive(false);

        Assert.That(root.transform.Find("Branch"), Is.SameAs(branch.transform));
        Assert.That(root.transform.Find("Branch/Leaf"), Is.SameAs(leaf.transform));
        Assert.That(root.transform.Find("Branch//Leaf"), Is.SameAs(leaf.transform));
        Assert.That(root.transform.Find("Branch/InactiveLeaf"), Is.SameAs(inactiveLeaf.transform));
        Assert.That(root.transform.Find("Branch/Missing"), Is.Null);
        Assert.That(root.transform.Find(string.Empty), Is.Null);
    }

    [Test]
    public void Time_PropertiesAndSetters_ReflectHarnessClock()
    {
        Time.fixedDeltaTime = 0.025f;
        Assert.That(Time.fixedDeltaTime, Is.EqualTo(0.025f).Within(1e-5f));

        Time.timeScale = 0.5f;
        Assert.That(Time.timeScale, Is.EqualTo(0.5f).Within(1e-5f));

        var initialFrame = Time.frameCount;
        _unity!.StepFrame(deltaTime: 0.1f, fixedSteps: 2);

        Assert.That(Time.frameCount, Is.EqualTo(initialFrame + 1));
        Assert.That(Time.unscaledDeltaTime, Is.EqualTo(0.1f).Within(1e-5f));
        Assert.That(Time.deltaTime, Is.EqualTo(0.05f).Within(1e-5f));
        Assert.That(Time.fixedTime, Is.GreaterThan(0f));
        Assert.That(Time.realtimeSinceStartup, Is.EqualTo(0.1f).Within(1e-5f));
    }

    [Test]
    public void UnsafeUtility_NativeArrayAndDirectMemoryOperations_WorkSafely()
    {
        // High-level NativeArray<int> exercises Malloc/Free/MemCpy through Unity.Collections
        var native = new NativeArray<int>(4, Allocator.Temp);
        try
        {
            Assert.That(native.Length, Is.EqualTo(4));
            for (int i = 0; i < native.Length; i++)
            {
                Assert.That(native[i], Is.EqualTo(0));
                native[i] = (i + 1) * 10;
            }

            var managed = native.ToArray();
            Assert.That(managed, Is.EqualTo(new[] { 10, 20, 30, 40 }));
        }
        finally
        {
            native.Dispose();
        }

        // Direct UnsafeUtility Malloc/MallocTracked/MemCpy/Free/FreeTracked & edge cases
        unsafe
        {
            void* src = UnsafeUtility.Malloc(sizeof(int) * 3, 4, Allocator.Temp);
            void* dst = UnsafeUtility.MallocTracked(sizeof(int) * 3, 4, Allocator.Temp, 0);
            Assert.That((IntPtr)src, Is.Not.EqualTo(IntPtr.Zero));
            Assert.That((IntPtr)dst, Is.Not.EqualTo(IntPtr.Zero));

            int* srcInts = (int*)src;
            int* dstInts = (int*)dst;
            srcInts[0] = 7;
            srcInts[1] = 14;
            srcInts[2] = 21;

            UnsafeUtility.MemCpy(dst, src, sizeof(int) * 3);
            Assert.That(dstInts[0], Is.EqualTo(7));
            Assert.That(dstInts[1], Is.EqualTo(14));
            Assert.That(dstInts[2], Is.EqualTo(21));

            // Zero-size and null MemCpy are safe no-ops
            UnsafeUtility.MemCpy(dst, src, 0);
            UnsafeUtility.MemCpy(null, src, sizeof(int));
            UnsafeUtility.MemCpy(dst, null, sizeof(int));

            // Zero-size Malloc allocates safely and can be freed
            void* zeroAlloc = UnsafeUtility.Malloc(0, 4, Allocator.Temp);
            Assert.That((IntPtr)zeroAlloc, Is.Not.EqualTo(IntPtr.Zero));
            UnsafeUtility.Free(zeroAlloc, Allocator.Temp);

            // Free, FreeTracked, double-free, and null-free are all safe
            UnsafeUtility.Free(src, Allocator.Temp);
            UnsafeUtility.Free(src, Allocator.Temp);
            UnsafeUtility.FreeTracked(dst, Allocator.Temp);
            UnsafeUtility.Free(null, Allocator.Temp);
        }
    }

    private static Quaternion YawQuat(float degrees)
    {
        float halfRad = degrees * Mathf.Deg2Rad * 0.5f;
        return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
    }

    private static void AssertVectorClose(Vector3 actual, Vector3 expected, float eps = 1e-3f)
    {
        Assert.That(actual.x, Is.EqualTo(expected.x).Within(eps), $"x mismatch: actual={actual} expected={expected}");
        Assert.That(actual.y, Is.EqualTo(expected.y).Within(eps), $"y mismatch: actual={actual} expected={expected}");
        Assert.That(actual.z, Is.EqualTo(expected.z).Within(eps), $"z mismatch: actual={actual} expected={expected}");
    }
}
