---
trigger: model_decision
description: Use when writing, modifying, or reviewing C# mod code, NUnit tests, NSubstitute mocks, Unity test seams, or Coverlet code coverage.
---

# C# & Unity Testing / Coverage Playbook

## `[ExcludeFromCodeCoverage]` Policy (Strict)

Never use `[ExcludeFromCodeCoverage]` to bypass the 90% changed-file coverage gate.

**Testing integrity:** Do not bypass production code, disable coverage, or add exclusions solely to avoid adding tests. Do not actively duplicate working production code solely to avoid testing or covering an existing file. Reuse and extend the existing implementation, or extract the smallest testable shared seam and test it through the real production behavior.

- **Never exclude at the class level** if the class contains any state mutations, conditional logic, calculations, event wiring, or registry updates (e.g., `Update*()` methods inside `*Config` classes).
- **Never exclude Unity Components or `MonoBehaviour` lifecycle/orchestration methods.** Use `NUnity` (`src/NUnity/`, `UnityTestHarness`) to test `Awake`, `OnEnable`, `Start`, `Update`, `FixedUpdate`, `LateUpdate`, `OnDisable`, `OnDestroy`, `GameObject`, `Transform`, `Component`, and private orchestration methods (such as `ApplyKinematicPose`). **All methods must be tested directly**—testing a `*Core` helper alone does not satisfy testing the caller method. If a method you modify or investigate already has `[ExcludeFromCodeCoverage]`, remove the attribute and test it directly instead of accepting `[SKIP]` in the coverage gate. If `NUnity` lacks support for a required Unity API or component (e.g., `Rigidbody`), improve `NUnity` instead of adding or keeping `[ExcludeFromCodeCoverage]`.
- **Allowed only on isolated, untestable framework glue methods** (for example, `BepInEx` `OnBindConfig(ConfigFile config)` file-binding wrappers; extract any state-sync logic into testable `Update*()` methods first).
- **Required justification:** Every `[ExcludeFromCodeCoverage]` attribute **must** include an explicit `Justification` property explaining why a test or harness cannot cover it:
  ```csharp
  [ExcludeFromCodeCoverage(Justification = "BepInEx ConfigFile binding wrapper; state updates are tested via Update*() methods.")]
  ```


## Running Tests & Coverage

Always run the centralized test suite and changed-file coverage gate from the repo root:

```powershell
# CI-parity (MANDATORY before finishing/pushing): runs Debug + Release, prints uncovered lines,
# and enforces the changed-file gate + [ExcludeFromCodeCoverage] policy across origin/main...HEAD + local edits
.\mod.ps1 test -CI

# Default inner-loop: runs Debug across all tests/, prints coverage table, and auto-gates
# origin/main...HEAD + local changes on feature branches (use -UncommittedOnly to opt out)
.\mod.ps1 test

# Show uncovered line ranges for every instrumented source file
.\mod.ps1 test -CoverageDetails

# Run a single test project or NUnit filter (does NOT validate the full PR changed-file gate!)
.\mod.ps1 test ValheimVehicles.Tests -Filter "FullyQualifiedName~ConvexHull"

# Run changed-file coverage gate against an explicit git base branch (+ local uncommitted edits)
.\mod.ps1 test -CoverageDetails -BaseRef origin/main

# Enforce global 90% minimum across all instrumented files (opt-in)
.\mod.ps1 test -EnforceGlobal -MinCoverage 90

# Verify the test runner & coverage gate unit tests
npx vitest run scripts/tests/test-mods.test.ts
```

## Centralized Test Architecture (`tests/`)

- `tests/Directory.Build.props`: Shared properties for all test projects (`net8.0`, `LangVersion 12`, `TEST` define, `SolutionDir`, real `libs/UnityEngine.CoreModule.dll`, and automatic `TestAssemblyBootstrap.cs` module initializer).
- `tests/ValheimMods.TestKit/`: Shared `GameLibsAssemblyResolver` that resolves `libs/*.dll` and `dependencies/*.dll` at test runtime and silences `Zolantris.ModUtils.LoggerProvider` so headless tests never hit Unity logger ICalls.
- `tests/ValheimVehicles.Tests/`: Consolidated NUnit 3 + NSubstitute + Coverlet test suite referencing `ValheimVehicles.csproj` directly via `<ProjectReference>` (zero hardcoded source file links).
- `tests/coverlet.runsettings`: Configures Coverlet (`XPlat Code Coverage` Cobertura XML), excluding `tests/**`, `ValheimMods.TestKit`, and third-party/Unity assemblies while instrumenting all linked/referenced production source files.
- `tests/test-coverage.json`: Central coverage policy (`minLineCoverage: 90`, `targetLineCoverage: 95`, `includePatterns`, `excludePatterns`).

### Adding a New Test Project for Another Mod (e.g., `Eldritch`)

1. Create `tests/<ModName>.Tests/<ModName>.Tests.csproj` (it automatically inherits `tests/Directory.Build.props`).
2. Add standard packages (`Microsoft.NET.Test.Sdk`, `NUnit`, `NUnit3TestAdapter`, `NUnit.Analyzers`, `NSubstitute`, `coverlet.collector`) and reference `..\ValheimMods.TestKit\ValheimMods.TestKit.csproj`.
3. Reference the pure/shared production `.csproj` (or link specific `.cs` files if the mod `.csproj` pulls in non-headless native dependencies).
4. Add the project to `ValheimMods.sln`. `scripts/test-mods.ps1` automatically discovers every `tests/**/*.Tests.csproj` and merges their Cobertura XML reports.

## Testing Unity & Valheim Code Headlessly

### Production Logic vs. Test/Scene Simulations
- Test scenes, standalone Unity simulations, NUnity / NUnit fixtures, and other harnesses must exercise the same production shared/game logic used by controllers/components. Do not copy or reimplement schedules, routing, dispatch, power/fuel, timeline, movement, charging, combat, or other domain rules in a harness.
- Build test scenes and simulations as thin adapters over production cores/shared classes: register real production state, call real production methods/steps, and apply their commands/results to Unity objects or test hosts.
- If a standalone harness needs different host data or lifecycle services, adapt/seed those services at the integration boundary; do not fork the production domain rules.
- Mock only game-specific integration code required to connect production logic to Valheim or Unity host services (for example ZNet/ZDO, BepInEx, native Unity lifecycle/physics APIs, or platform persistence). Mocks must provide the integration contract/state consumed by production logic, not replace or duplicate production domain behavior.
- Do not create mock implementations of domain cores, schedules, route planners, power networks, physics calculations, state machines, or other production game logic solely to make a harness runnable.
- Unity scene and standalone test behavior must remain attributable to production shared logic. Scene-only boolean toggles, route-distance animators, fake charge counters, or separately implemented schedule/dispatch rules are not acceptable substitutes.
- Before adding harness logic, locate the production core/controller/component used in-game and wire it or extract a shared seam. If a seam is missing for a legitimate integration boundary, add the smallest shared pure-C# seam and keep the integration adapter thin.

### What Runs Directly in `dotnet test`
- All pure C# classes, structs, enums, algorithms, state machines, and data models.
- All **Unity value types** from `libs/UnityEngine.CoreModule.dll`: `Vector3`, `Vector2`, `Vector4`, `Quaternion`, `Matrix4x4`, `Bounds`, `Rect`, `Color`, `Color32`, `Plane`, `Ray`, `Mathf`.
- **Never** write hand-rolled `UnityEngine.Mathf` or `Vector3` mocks—use the real `UnityEngine.CoreModule.dll` already referenced by `tests/Directory.Build.props`.

### Testing Unity Components with `NUnity` (Required — Do Not Ignore)
- **Never skip, ignore, or exclude Unity Components from testing.** `GameObject`, `Transform`, `Component`, `Behaviour`, and `MonoBehaviour` classes **must** be tested using **`NUnity`** (`src/NUnity/`, `UnityTestHarness`), which strips native `InternalCall`s via `UnityAssemblyRewriter` and simulates Unity's object graph, fake-null lifetime, `Transform` hierarchy, `Time`, coroutines, and lifecycle callbacks (`Awake`, `OnEnable`, `Start`, `FixedUpdate`, `Update`, `LateUpdate`, `OnDisable`, `OnDestroy`).
- **Improve the mock when support is missing:** If a test needs a Unity component, property, or method that `NUnity` does not yet support, extend `NUnity` (add the Harmony patch in `UnityHarmonyPatches`, implement an `IUnityHarnessModule`, or register a property with `RegisterProperty<TComponent, TValue>`) **with unit tests in `tests/NUnity.Tests/`** rather than ignoring or excluding the component under test.
- **Non-Unity Valheim runtime boundaries** (`ZNetView`, `ZDO`, `ZNet`, `Player`, `ZoneSystem`) may be mocked behind thin seam interfaces (`I*Host`) with `NSubstitute`.

### Recommended Patterns for Clean, Fast Tests
1. **Snapshot-In → Command-Out (Hot `Update`/`FixedUpdate` Physics & Transform Math)**:
   - Define stack-allocated `struct` snapshots (e.g. `VehiclePhysicsSnapshot`) and command outputs (`VehiclePhysicsOutput`) passed by `in` / `out` to a pure C# `*Core` / `*Math` class — **zero heap allocations, zero GC pressure**.
   - Test both the `*Core` math **and** the `MonoBehaviour` lifecycle adapter (via `NUnity`).
2. **Thin Host Seam Interface (`I*Host`) (Multi-Step Orchestration, Rebuilds, ZDOs)**:
   - Extract stateful orchestration into a plain C# `*Core` class taking a small interface (e.g., `IBasePiecesHost`, `IZdoAccessor`, `IVehicleLifecycleHost`).
   - Test `*Core` with `NSubstitute` and test the `MonoBehaviour` adapter wiring with `NUnity`.
   - For components under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/` that must run standalone in Unity, keep `*Core` and `I*Host` inside `SharedScripts/` with **no Valheim or BepInEx references**.

For true scene/physics integration tests (e.g., `MeshCollider` cooking, `Rigidbody` joint dynamics) that go beyond NUnity tests, use Unity Test Framework inside `src/ValheimRAFT.Unity`.

## Test Quality Checklist

- [ ] **Feature coverage**: Every new method, branch, config flag, and state transition has targeted NUnit `[Test]` / `[TestCase]` tests.
- [ ] **Regression coverage**: Bug fixes reproduce the exact failing input/state (e.g., `NaN`/infinity, degenerate geometry, empty lists, destroyed/null state).
- [ ] **Edge cases & error paths**: Verify invalid inputs return cleanly or throw expected exceptions without corrupting prior state.
- [ ] **Isolation & determinism**: No shared mutable static state across tests; fixed `Random` seeds; no `Thread.Sleep`.
- [ ] **No mock-of-SUT**: Mock external boundaries/interfaces with `NSubstitute` only—call real production classes under test.
- [ ] **No bug-cementing assertions**: Never write tests that assert buggy or unexpected behavior just to hit 90–95% coverage. Follow the `.agents/skills/csharp-coverage-audit/SKILL.md` skill to flag and fix unexpected behaviors instead of locking them in.
- [ ] **CI-parity changed-file coverage verified**: Run `.\mod.ps1 test -CI` (Debug + Release + full `origin/main...HEAD` + local changes + exclusion policy) and confirm every modified file matching `tests/test-coverage.json` meets the **90% hard minimum**, striving for **100% line coverage** (including Unity Components tested via `NUnity`, improving `NUnity` whenever a required Unity API is missing). Never rely on a `-Filter` or `-Project` run alone as final verification.
