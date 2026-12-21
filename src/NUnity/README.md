# NUnity

Headless, Harmony-backed `UnityEngine` harness for unit-testing real `GameObject`, `Transform`, `Component`, and `MonoBehaviour` classes in NUnit, xUnit, or MSTest without the Unity Editor.

## Features

- **`GameObject` & `Component` hierarchy**: `new GameObject()`, `AddComponent<T>()`, `GetComponent<T>()`, `TryGetComponent<T>()`, `GetComponents<T>()`, `GetComponentInChildren<T>()`, `GetComponentsInChildren<T>()`, `GetComponentInParent<T>()`, `GetComponentsInParent<T>()`, `SetActive`, `activeSelf`, `activeInHierarchy`, `tag`, `layer`, `name`.
- **Unity fake-null lifetime**: `Object.Destroy`, `Object.DestroyImmediate`, `Object.DontDestroyOnLoad`, delayed `Destroy(obj, delay)`, and `== null` / `!= null` checks via `IsNativeObjectAlive` / `CompareBaseObjects`.
- **`Transform` hierarchy & math**: `parent`, `SetParent(parent, worldPositionStays)`, `childCount`, `GetChild`, `localPosition`, `localRotation`, `localEulerAngles`, `localScale`, `position`, `rotation`, `eulerAngles`, `forward`, `right`, `up`, `TransformPoint`, `InverseTransformPoint`, `TransformDirection`, `InverseTransformDirection` using real `UnityEngine.CoreModule` math types.
- **`MonoBehaviour` lifecycle**: Automatic `Awake`, `OnEnable`, `Start`, `OnDisable`, `OnDestroy`, plus deterministic `StepFixedUpdate(dt)`, `StepUpdate(dt)`, `StepLateUpdate()`, and `StepFrame(dt, fixedSteps)`.
- **Coroutines**: Deterministic `StartCoroutine(IEnumerator)`, `StopCoroutine`, `StopAllCoroutines` supporting `null`, `WaitForSeconds`, `WaitForFixedUpdate`, and `WaitForEndOfFrame`.
- **Extensibility**: `RegisterProperty<TComponent, TValue>(propertyName, defaultValue)` and `IUnityHarnessModule` for patching additional Unity modules (e.g. `PhysicsModule`, `AudioModule`) without forking `NUnity`.

## Quickstart (NUnit)

```csharp
using NUnit.Framework;
using NUnity;
using UnityEngine;

[TestFixture]
[NonParallelizable]
public class MyBehaviourTests
{
    private UnityTestHarness _unity = null!;

    [SetUp]
    public void SetUp() => _unity = new UnityTestHarness();

    [TearDown]
    public void TearDown() => _unity.Dispose();

    [Test]
    public void RunsLifecycleAndHierarchy()
    {
        var parent = new GameObject("Parent");
        parent.transform.position = new Vector3(10f, 0f, 0f);

        var child = new GameObject("Child");
        child.transform.SetParent(parent.transform, worldPositionStays: false);
        child.transform.localPosition = new Vector3(0f, 5f, 0f);

        var behaviour = child.AddComponent<MyBehaviour>();
        _unity.StepFrame(0.02f);

        Assert.That(child.transform.position, Is.EqualTo(new Vector3(10f, 5f, 0f)));
        Assert.That(behaviour != null, Is.True);
    }
}
```

## Requirements

`NUnity` does **not** redistribute proprietary Unity binaries. Your test project must reference:

- `UnityEngine.CoreModule.dll` (from your game/Unity `Managed/` directory or `UnityEngine.Modules`)
- `0Harmony.dll` (or `Lib.Harmony`)
