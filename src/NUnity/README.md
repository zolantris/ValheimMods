# NUnity

**Headless, Harmony-backed `UnityEngine` test harness for `dotnet test`.**

Write fast, deterministic unit tests against real `GameObject`, `Transform`, `RectTransform`, `Component`, and `MonoBehaviour` classes in **NUnit**, **xUnit**, or **MSTest**—without launching the Unity Editor, a Unity Player, or a game client.

Works for **any** Unity project, shared Unity C# library, or Unity game mod (BepInEx, MelonLoader, etc.).

---

## Why Use NUnity?

- **Milliseconds instead of minutes**: Run real `MonoBehaviour` tests via `dotnet test` locally or in CI without waiting for Unity Editor domain reloads, batchmode startups, or game launches.
- **Zero Unity Editor licenses in CI**: Runs on standard `ubuntu-latest`, `windows-latest`, and `macos-latest` runners using only the .NET SDK.
- **Test real Unity code, not fragile abstractions**: Keep using real `GameObject`, `Transform`, `Vector3`, `Quaternion`, `Bounds`, `Mathf`, `Coroutine`, and Unity fake-null (`obj == null`) checks instead of wrapping every Unity API behind hand-rolled mocks.
- **Deterministic simulation**: Explicitly step `FixedUpdate`, `Update`, `LateUpdate`, `Time`, `WaitForSeconds`, and delayed `Destroy(obj, delay)` with zero wall-clock sleeps or flaky timing.
- **Drop-in .NET 8+ support**: Automatically strips Unity's native `InternalCall` methods at build time so `UnityEngine.*.dll` loads cleanly under CoreCLR without `SecurityException: ECall methods must be packaged into a system module`.
- **Legally clean**: `NUnity` never redistributes proprietary Unity binaries—it operates against the `UnityEngine.*.dll` assemblies your project already references.

---

## Installation & Setup

### 1. Install the NuGet package

```bash
dotnet add package NUnity
```

### 2. Reference your `UnityEngine` assemblies in your test `.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.0" />
    <PackageReference Include="NUnit" Version="3.14.0" />
    <PackageReference Include="NUnit3TestAdapter" Version="5.0.0" />
    <PackageReference Include="NUnity" Version="0.1.0" />
  </ItemGroup>

  <ItemGroup>
    <!-- Point to your Unity install, game Managed/ folder, or UnityEngine.Modules package -->
    <Reference Include="UnityEngine.CoreModule">
      <HintPath>$(UnityManagedPath)\UnityEngine.CoreModule.dll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
```

Where to find `UnityEngine.CoreModule.dll` (and any other `UnityEngine.*Module.dll` your code uses):
- **Unity game / library developers**: `<UnityInstall>/Editor/Data/Managed/UnityEngine/UnityEngine.CoreModule.dll`
- **Unity game modders**: `<GameDir>/<Game>_Data/Managed/UnityEngine.CoreModule.dll` (or a `UnityEngine.Modules` NuGet package)

> **Harmony note**: `NUnity` pulls `Lib.Harmony` and `Mono.Cecil` transitively via NuGet. Do **not** also reference a separate `0Harmony.dll` from your game/BepInEx folder in the same test project (if inherited from a shared `Directory.Build.props`, remove it with `<Reference Remove="0Harmony" />`).

---

## Quickstart (NUnit)

```csharp
using NUnit.Framework;
using NUnity;
using UnityEngine;

[TestFixture]
[NonParallelizable] // Harmony patches are process-wide; avoid running NUnity fixtures in parallel
public class TurretControllerTests
{
    private UnityTestHarness _unity = null!;

    [SetUp]
    public void SetUp() => _unity = new UnityTestHarness();

    [TearDown]
    public void TearDown() => _unity.Dispose();

    [Test]
    public void RunsLifecycleTransformHierarchyAndFakeNullDestroy()
    {
        var parent = new GameObject("Ship");
        parent.transform.position = new Vector3(10f, 0f, 0f);

        var child = new GameObject("Turret");
        child.transform.SetParent(parent.transform, worldPositionStays: false);
        child.transform.localPosition = new Vector3(0f, 5f, 0f);

        var behaviour = child.AddComponent<MyBehaviour>(); // Triggers Awake + OnEnable
        _unity.StepFrame(deltaTime: 0.02f);                // Triggers Start + FixedUpdate + Update + LateUpdate

        Assert.That(child.transform.position, Is.EqualTo(new Vector3(10f, 5f, 0f)));
        Assert.That(behaviour != null, Is.True);

        Object.Destroy(child, 0.5f);
        _unity.StepUpdate(0.5f);

        // Unity fake-null semantics: C# reference is non-null, but UnityEngine.Object == null is true
        Assert.That(behaviour == null, Is.True);
    }
}
```

> **Using xUnit or MSTest?** `NUnity` is test-framework agnostic—just create `new UnityTestHarness()` in your setup/constructor, call `Dispose()` in teardown, and disable parallel execution for tests sharing the harness (e.g., `[Collection("NUnity")]` in xUnit or `[DoNotParallelize]` in MSTest).

---

## Built-in Modules & Extensibility

### Optional Built-in Modules

Chain `.UseModule(...)` on `UnityTestHarness` when your code uses extra Unity subsystems:

```csharp
_unity = new UnityTestHarness()
    .UseModule(new UnityMathAndHierarchyModule()) // Transform.root, TransformVector, hasChanged, Quaternion.Euler/Slerp/LookRotation
    .UseModule(new UnityUiHarnessModule());       // RectTransform, RectOffset, Screen.width/height, Time.unscaledTime
```

### Stubbing Additional Component Properties

For `UnityEngine` properties outside `CoreModule` (such as `Renderer.enabled` or `AudioSource.volume`), register an in-memory backing store in one line:

```csharp
_unity.RegisterProperty<Renderer, bool>("enabled", defaultValue: true);
```

### Custom Modules (`IUnityHarnessModule`)

To patch additional Unity modules (e.g., `UnityEngine.PhysicsModule`, `AudioModule`) or game-specific types without forking `NUnity`, implement `IUnityHarnessModule`:

```csharp
public sealed class MyPhysicsModule : IUnityHarnessModule
{
    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
        // Install Harmony patches against UnityEngine.Rigidbody, Collider, etc.
    }

    public void Reset()
    {
        // Clear per-test state when UnityTestHarness.Dispose() runs
    }
}
```

---

## Core Features

- **`GameObject` & `Component` hierarchy**: `new GameObject()`, `AddComponent<T>()`, `GetComponent<T>()`, `TryGetComponent<T>()`, `GetComponents<T>()`, `GetComponentInChildren<T>()`, `GetComponentsInChildren<T>()`, `GetComponentInParent<T>()`, `GetComponentsInParent<T>()`, `SetActive`, `activeSelf`, `activeInHierarchy`, `tag`, `layer`, `name`.
- **Unity fake-null lifetime**: `Object.Destroy`, `Object.DestroyImmediate`, `Object.DontDestroyOnLoad`, delayed `Destroy(obj, delay)`, and `== null` / `!= null` checks via `IsNativeObjectAlive` / `CompareBaseObjects`.
- **`Transform` hierarchy & math**: `parent`, `SetParent(parent, worldPositionStays)`, `childCount`, `GetChild`, `IsChildOf`, `Find`, `localPosition`, `localRotation`, `localEulerAngles`, `localScale`, `position`, `rotation`, `eulerAngles`, `forward`, `right`, `up`, `TransformPoint`, `InverseTransformPoint`, `TransformDirection`, `InverseTransformDirection`, `SetPositionAndRotation`.
- **`MonoBehaviour` lifecycle**: Automatic `Awake`, `OnEnable`, `Start`, `OnDisable`, `OnDestroy`, plus deterministic `StepFixedUpdate(dt)`, `StepUpdate(dt)`, `StepLateUpdate()`, and `StepFrame(dt, fixedSteps)`.
- **Coroutines**: Deterministic `StartCoroutine(IEnumerator)`, `StopCoroutine`, `StopAllCoroutines` supporting `null`, `WaitForSeconds`, `WaitForFixedUpdate`, and `WaitForEndOfFrame`.
- **Time**: Deterministic `Time.time`, `deltaTime`, `fixedTime`, `fixedDeltaTime`, `unscaledDeltaTime`, `timeScale`, `frameCount`, `realtimeSinceStartup` (and `unscaledTime` via `UnityUiHarnessModule`).

---

## Support Matrix

| Area / Feature | Status | Notes |
| --- | --- | --- |
| **Test Frameworks** (NUnit, xUnit, MSTest) | Supported | Test-runner agnostic; run `NUnity` fixtures non-parallel because Harmony patches are process-wide. |
| **Target Runtimes** (.NET 8+, .NET Standard 2.1) | Supported | Multi-targeted (`net8.0;netstandard2.1`). CoreCLR (.NET 5+) auto-strips `InternalCall`s via bundled `buildTransitive/NUnity.targets`. |
| **Unity Projects & Mods** | Supported | Completely game-agnostic (no Valheim, BepInEx, or engine-fork coupling). Tested primarily against Unity 2022.3 LTS `UnityEngine.CoreModule`. |
| **GameObject / Component / MonoBehaviour** | Supported | Lifecycle (`Awake`, `OnEnable`, `Start`, `FixedUpdate`, `Update`, `LateUpdate`, `OnDisable`, `OnDestroy`), hierarchy, component queries, fake-null lifetime, coroutines. |
| **Transform & Core Value Types** | Supported | `Vector3`, `Quaternion`, `Bounds`, `Mathf`, `Matrix4x4`, `Color`, `Plane`, `Ray`, plus `UnityMathAndHierarchyModule` for native `Quaternion` helpers & `Transform.root`. |
| **uGUI / RectTransform Basics** | Partial | Via `UnityUiHarnessModule` (`RectTransform`, `RectOffset`, `Screen`). Full canvas layout/rendering is not simulated. |
| **Time** | Supported | Deterministic `time`, `deltaTime`, `fixedTime`, `fixedDeltaTime`, `unscaledDeltaTime`, `timeScale`, `frameCount`, `realtimeSinceStartup`. |
| **Physics / Audio / Animation / Rendering** | Extensible (Not Built-in) | Not simulated out of the box; stub properties via `RegisterProperty<T, V>()` or custom `IUnityHarnessModule`. No native PhysX/GPU execution. |
| **ScriptableObject / AssetBundles / Addressables / Resources** | Not Supported | No native asset serialization or resource loading pipeline. |
| **Unity DOTS / ECS (`Unity.Entities`, `Unity.Collections`, `Unity.Jobs`, `Unity.Burst`)** | **Not Supported** | ECS relies on Unity's native C++ memory allocator (`UnsafeUtility.Malloc`, `AtomicSafetyHandle`), native Job Scheduler, and Burst rather than managed `GameObject`/`MonoBehaviour` wrappers. *(Note: `Unity.Mathematics` is pure managed C# and already works in `dotnet test` without `NUnity`.)* |

---

## How Automatic `InternalCall` Stripping Works (.NET 5+ / .NET 8+)

On CoreCLR (.NET 5+), invoking or Harmony-patching Unity methods marked `[MethodImpl(MethodImplOptions.InternalCall)]` normally throws `SecurityException: ECall methods must be packaged into a system module`.

To solve this transparently, the `NUnity` NuGet package bundles `NUnity.StubGen` (`tools/net8.0/`) and a `buildTransitive/NUnity.targets` MSBuild target that **automatically** strips native `InternalCall` flags from any `UnityEngine*.dll` copied into your test project's `$(TargetDir)` after build.

### Advanced / Opt-Out
If you prefer to reference Unity DLLs with `<Private>false</Private>` and load them dynamically at runtime via `AssemblyLoadContext.Default.Resolving`, you can disable post-build stubbing and use `UnityAssemblyRewriter` directly:

```xml
<PropertyGroup>
  <NUnityAutoStub>false</NUnityAutoStub>
</PropertyGroup>
```

```csharp
Assembly stubbed = UnityAssemblyRewriter.LoadStubbed(unityDllPath);
```

---

## Questions, Bugs & Source Code

NuGet.org doesn't have comments, so please use GitHub for questions, feature requests, or bug reports:

- **Source code**: [github.com/Zolantris/ValheimMods/tree/main/src/NUnity](https://github.com/Zolantris/ValheimMods/tree/main/src/NUnity)
- **Report a bug / request a Unity API**: [Open a GitHub Issue](https://github.com/Zolantris/ValheimMods/issues)
- **Questions & feedback**: [GitHub Discussions](https://github.com/Zolantris/ValheimMods/discussions)

## License

MIT — see the [repository](https://github.com/Zolantris/ValheimMods/tree/main/src/NUnity) for full details.
