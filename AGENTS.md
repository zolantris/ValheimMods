# Repository Engineering & Code Instructions

This monorepo contains modular **Unity / BepInEx C#** mods for *Valheim* (such as `ValheimRAFT` / `ValheimVehicles`, `Eldritch`, `YggdrasilTerrain`, `DynamicLocations`, `ZdoWatcher`, and shared libraries under `src/` and `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/`), managed via the root `.\mod.ps1` CLI.

## Mandatory C# Testing & Coverage Requirements

1. **Centralized Test Suite (`tests/`)**
   - All C# NUnit / **NUnity** unit and regression tests live under `tests/` (never create standalone console test apps or duplicate test projects under `src/`).
   - Shared test settings, `.NET 8` SDK configuration, and the real `libs/UnityEngine.CoreModule.dll` reference are inherited automatically from `tests/Directory.Build.props`.
   - Shared runtime assembly resolution (`GameLibsAssemblyResolver` + `[ModuleInitializer]` resolving `libs/` and `dependencies/` and silencing `LoggerProvider` in headless runs) lives in `tests/ValheimMods.TestKit/`.
   - Test projects reference production mod `.csproj` projects directly via `<ProjectReference>` (no hardcoded `<Compile Include>` source links).
   - Use **NUnit 3**, **NSubstitute** (for mocking interfaces/seams), and **coverlet.collector** (Cobertura XML).

2. **Tests Required for All New Features & Fixes**
   - Every new feature, behavior change, simulation rule, helper, geometry/math routine, or bug fix **must** include NUnit / **NUnity** tests under `tests/<ModName>.Tests/`.
   - Every bug fix **must** include a regression test that reproduces the original failure mode and verifies the fix prevents recurrence.
   - Never delete, skip, or weaken existing assertions just to make a test pass.
   - **DO NOT BYPASS CODE JUST TO AVOID ADDING TESTS.** Do not disable, exclude, route around, or otherwise bypass working production code solely to avoid testing it.
   - **ALL METHODS MUST BE TESTED—INCLUDING `[ExcludeFromCodeCoverage]` METHODS ON `MonoBehaviour`s.** Do not accept `[SKIP]` in the coverage gate for a method that contains logic, orchestration, state mutation, or bug investigation scope (e.g., `ApplyKinematicPose`). Testing a `*Core` helper does **not** substitute for testing the real caller method directly. When modifying or investigating a method that already carries `[ExcludeFromCodeCoverage]`, remove the exclusion and test the real method directly via NUnit / `NUnity` (extending `NUnity` first if a required Unity API is missing).
   - **DO NOT ACTIVELY DUPLICATE CODE THAT IS PERFECTLY FINE SO YOU DO NOT HAVE TO TEST A FILE.** Reuse and extend existing working production logic through the smallest appropriate seam instead of creating parallel implementations to avoid changed-file coverage or test work.

3. **All Tests & Changed-File Coverage Gate Must Pass Before Finishing**
   - Before finishing any code change, run the CI-parity test command and confirm **zero failures** across both `Debug` and `Release` and across the entire branch diff vs `origin/main` + uncommitted edits:
     ```powershell
     .\mod.ps1 test -CI
     ```
   - For faster inner-loop iteration, `.\mod.ps1 test -CoverageDetails` runs `Debug` while still automatically evaluating `origin/main...HEAD` plus local uncommitted changes on feature branches (pass `-UncommittedOnly` to inspect only uncommitted files). **Never treat a `-Filter` or `-Project` run as a final pass**—scoped runs do not validate the PR-wide changed-file coverage gate.
   - **Coverage Policy (`tests/test-coverage.json`)**:
     - **Hard minimum (physical guard): 90% line coverage** on every changed `.cs` file matching `includePatterns` (and not excluded by `excludePatterns`).
     - **Ideal target: 100% line coverage** on every new or modified file—including Unity `Component` / `MonoBehaviour` classes tested via `NUnity` (`src/NUnity/`). Bail above **95%** only when remaining lines are genuinely unreachable defensive guards (files between 90% and 95% emit a warning).
     - **Untested changed files fail the gate**: If a modified `.cs` file matches `includePatterns` and is not instrumented/covered by any test project, the gate fails at `0.00%`.
     - Global repo-wide 90% enforcement (`enforceGlobalMin`) is currently disabled while legacy files are incrementally covered, but all newly touched files matching the coverage patterns are strictly gated.

4. **Test Quality & Unity Testability Standards**
   - **Use real Unity value types**: `Vector3`, `Quaternion`, `Bounds`, `Mathf`, `Matrix4x4`, `Color`, `Plane`, and `Ray` run directly against `libs/UnityEngine.CoreModule.dll` under `dotnet test`—never hand-roll fake `Mathf` or `Vector3` mocks.
   - **Test real Unity Components with `NUnity` (never skip or ignore them)**: Do not ignore, bypass, or exclude `GameObject`, `Transform`, `Component`, `Behaviour`, or `MonoBehaviour` classes from testing. Use `NUnity` (`src/NUnity/`, `UnityTestHarness`) to test real Unity components, hierarchies, fake-null lifetimes, coroutines, and lifecycles (`Awake`, `OnEnable`, `Start`, `FixedUpdate`, `Update`, `LateUpdate`, `OnDisable`, `OnDestroy`). **If `NUnity` does not yet support a Unity API or component required by a test, improve `NUnity` (via patches, `IUnityHarnessModule`, or `RegisterProperty<TComponent, TValue>`) instead of skipping or excluding the component.** Pure C# `*Core` / `I*Host` seams remain encouraged for hot-loop math and clean decoupling, with `NSubstitute` for non-Unity boundaries (`ZNetView`, `ZDO`, etc.).
   - **Behavior over implementation**: Assert specific outputs, invariants, and post-conditions (`Assert.That(...)`). Cover edge cases: `NaN`/infinity, empty collections, degenerate geometry, boundary clamps, and recovery after failure.
   - **Isolation & determinism**: Use fixed `Random` seeds, reset static state in `[TearDown]`/`finally`, and avoid real-time sleeps or order-dependent tests.
   - **Use production game logic in tests and simulations**: NUnit fixtures, standalone Unity scenes, test scenes, and harnesses must call the same production cores/controllers/components used in-game. Do not copy or reimplement domain rules such as scheduling, routing, dispatch, power/fuel, timeline, charging, or movement in a harness.
   - **Mock only integration boundaries**: Mock game-specific Valheim/Unity/BepInEx/platform integration code (ZNet/ZDO, native Unity lifecycle or physics APIs, persistence, etc.) in NUnity tests. A mock must supply the integration contract/state to production logic, not replace or reproduce production domain behavior.
   - **Thin adapters, not parallel game logic**: Standalone scenes and test harnesses may seed state and translate commands/results to/from Unity objects, but must not introduce scene-only booleans or duplicate domain algorithms that can diverge from runtime behavior.

## Unity & Valheim Crash Prevention / Defensive C# Rules

Mods must **never** crash the game, corrupt world ZDOs, or break vanilla Unity/Valheim update loops:

1. **Unity Fake-Null Checks (`UnityEngine.Object`)**
   - Destroyed `UnityEngine.Object` instances (`GameObject`, `Component`, `Transform`, `Rigidbody`, `Collider`, `ZNetView`, `Player`, `Piece`) overload `== null` / `!= null` to return `true`/`false` when destroyed, **even though the C# reference is non-null**.
   - **Never** use C# null-conditional (`?.`), null-coalescing (`??`), or `is null` / `is not null` on `UnityEngine.Object` subclasses—always use explicit `obj != null` / `obj == null` (or `(bool)obj`).

2. **Guard `ZNetView`, `ZDO`, and Multiplayer Ownership**
   - Always check `m_nview != null && m_nview.IsValid()` (and `var zdo = m_nview.GetZDO(); if (zdo == null) return;`) before reading/writing ZDO keys or sending RPCs.
   - Check `m_nview.IsOwner()` before mutating authoritative network state, and never assume `Player.m_localPlayer != null` on dedicated servers or during scene transitions.

3. **Defensive Harmony Patches & Coroutines**
   - Validate `__instance` and parameters in Harmony `Prefix`/`Postfix` methods before dereferencing.
   - Catch and log unexpected exceptions cleanly via `LoggerProvider` rather than letting unhandled exceptions abort Valheim's `FixedUpdate`/`Update` or world-save loops.
   - Never invoke Unity engine APIs (`Transform`, `GameObject`, `Rigidbody`, `Physics`, `AudioSource`) from background threads or `Task.Run`—marshal back to Unity's main thread.

## Performance & GC Stutter Prevention Rules

Valheim runs on Unity Mono; per-frame GC allocations and heavy physics scans cause visible frame hitches:

1. **Avoid Per-Frame Allocations in `Update`, `FixedUpdate`, and `LateUpdate`**
   - Avoid LINQ (`Where`, `Select`, `ToList`, `OrderBy`), `foreach` over boxed interfaces, closure allocations, and repeated string formatting inside hot per-frame loops.
   - Reuse pre-allocated `List<T>` / array buffers and non-alloc physics APIs (`Physics.OverlapBoxNonAlloc`, `Physics.RaycastNonAlloc`, `GetComponentsInChildren(list)`).

2. **Cache Lookups & Cheap Math First**
   - Never call `GameObject.Find`, `FindObjectsOfType`, or repeated `GetComponent<T>()` inside tick loops—cache references in `Awake`/`Start` or on piece registration.
   - Prefer `sqrMagnitude` comparisons over `Vector3.Distance` / `magnitude` when checking radii or thresholds.

## Repository Conventions

- **Unity C# 9.0 Compatibility (`src/ValheimRAFT.Unity/**`, Block-Scoped Namespaces Required)**: Unity compiles all scripts under `src/ValheimRAFT.Unity/` with **`-langversion:9.0`** (even though mod `.csproj` projects build with `<LangVersion>12</LangVersion>`). Every `.cs` file under `src/ValheimRAFT.Unity/` (as well as mirrored Unity `.asmdef` folders `src/ModUtils/` and `src/Eldritch.Core/`) **must** use **block-scoped namespaces with curly braces (`namespace Foo.Bar { ... }`)**—never C# 10+ file-scoped namespaces (`namespace Foo.Bar;`)—and **must not** use any C# 10/11/12 syntax (`global using`, `record struct`, `required`, `file` types, raw string literals `"""`, collection expressions `[]`, primary constructors on non-record types, list patterns, extended property patterns, etc.). Enforced automatically by `.\mod.ps1 test` / `.\mod.ps1 test -CI` and `UnityCSharp9CompatibilityTests` (see `.agents/rules/unity-csharp9.md`).
- **Unity Stub Prefabs & Split AssetBundle Wiring Required**: Whenever adding a new prefab, buildable piece, handheld item, or `bundle.LoadAsset<GameObject>("*.prefab")` call, always create the stub `.prefab` and `.prefab.meta` (with a unique 32-hex `guid` and `assetBundleName` set to the owning `valheim-vehicles-*` split bundle) under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Prefabs/` and wire the C# registry to load it from that bundle (see `.agents/rules/unity-prefabs-and-bundles.md`).
- **Branch Naming Convention (`<type>/<slug>`, No Timestamps)**: When creating git branches (manually, via agents, or via scripts), always use the format `<feat|fix|chore|epic>/<short-kebab-slug>` (e.g. `feat/nunity-release-automation`, `fix/storage-sync`, `chore/update-ci-cache`). Reserve `epic/` strictly for massive multi-feature efforts spanning many subsystems. Never append timestamps, random IDs, or datetime hashes to branch names so branches stay easy to find and reuse.
- **Canonical `ValheimVehicles_` Prefix (Never Use `VV_` Alias)**: All `ValheimVehicles` prefab names, ZDO keys, and runtime `GameObject` names **must** use the full `ValheimVehicles_` prefix—never abbreviate to `VV_` (or `vv_`). When renaming any existing persisted ZDO key to `ValheimVehicles_*`, keep `*ZdoVars` classes free of legacy constants and register the temporary mapping in `LegacyZdoKeyMapper` (auto-migrated on ZDO load/read) with NUnit / NUnity tests so existing saves and multiplayer clients are not broken.
- **Dedicated `<Namespace>.Patches` Files for Harmony Patches**: Never place `[HarmonyPatch]` classes inline inside a file with non-patch code. Every Harmony patch class must live in its own file under a `<Namespace>.Patches/` folder and use the `<Namespace>.Patches` namespace (e.g., `PowerSystem.Patches/PowerRpcManagerPatches.cs` in namespace `PowerSystem.Patches`, `ZdoWatcher.Patches/`, `DynamicLocations.Patches/`, `ValheimVehicles.Patches/`).
- **Extend Reusable Helper Components Instead of Duplicating Logic**: Before writing new lifecycle, placement-ghost, or self-cleanup boilerplate on a `MonoBehaviour`, check for an existing helper component and extend it via virtual hooks (for example, subclass `DelayedSelfDeletingComponent` and override `OnGhostStart()` / `OnPlaced()` instead of attaching both `DelayedSelfDeletingComponent` and a separate component that duplicates `ZNetView` / `m_ghost` checks and `Destroy`).
- **Wire New BepInEx Configs in `ValheimVehiclesPlugin.cs`**: Any new `BepInExBaseConfig<T>` class added to `VehicleCore` (`ValheimVehicles`) **must** call `<ConfigClass>.BindConfig(config, ModConfigSync)` in `src\VehicleCore\ValheimVehiclesPlugin.cs`.
- **Shared Recipe & Enable/Disable Config Required (`PrefabRecipeConfig` — Single Source of Truth)**: `PrefabRecipeConfig` (`src/VehicleCore/ValheimVehicles.BepInExConfig/PrefabRecipeConfig.cs`, `[RecipeConfig]`) is the **single source of truth** for ALL buildable piece, craftable item, and **upgrade** materials and per-level costs—**never** add duplicate or parallel recipe cost config keys (e.g. `BaseTierBaseBronze`, `AshlandsBaseFlametal`, etc.) in mod-specific `*Config.cs` classes. Every new buildable piece or craftable item prefab **must** be registered in `PrefabRecipeConfig.DefaultRequirements` so players and server admins automatically get a ServerSync'd customizable recipe (`[RecipeConfig]`, format `Item,Amount[,Recover][,AmountPerLevel]|...`) and enable/disable toggle (`[RecipeConfig: Enabled]`). Items with multi-tier upgrade materials **must** use inline **tier ranges** in that single `[RecipeConfig]` entry (`PrefabRecipeConfig.DefaultTieredRequirements`, format `Min-Max:Item,Amount[,Recover][,AmountPerLevel]|...;Min-Max:...`, also supporting `N:` and `N+:`, no biome-specific key names) and read requirements exclusively via `PrefabRecipeConfig.GetRequirements(...)` / `PrefabRecipeConfig.GetRequirementsForQuality(prefabName, quality, out tierStartQuality)` so tier ranges, upgrade materials, and costs are customizable and ServerSync'd from one place. Prefab and item registries must also read `PrefabRecipeConfig.IsRecipeEnabled(prefabName)` and subscribe to `PrefabRecipeConfig.OnRecipeEnabledChanged` for live runtime toggling (matching `LogisticsPrefabs`, `RailPrefabs`, and `CannonPrefabs`).
- **Reusable GUI Lists**: Before creating a data list, reuse `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore` under `src/VehicleCore/`. Use searchable rows, an explicit `ASC`/`DESC` sort control, and primary actions on the right unless the user explicitly requests otherwise. Default distance sorting is closest first (`ASC`).
- **Localized User-Facing GUI Strings (`ModTranslations`, Sync Changed Keys)**: All user-facing GUI labels, descriptions, button text, hover text, and status/toast messages must use `ModTranslations` (`ModTranslations.Shared.cs` + `ModTranslations.Integration.cs`) rather than hardcoded text. When **adding** localization keys, update the English source-of-truth file (`Translations/English/*.json`, e.g. `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` or `src/VehicleCore/Assets/Translations/English/vehiclecore.json`) and sync via `.\mod.ps1 translations --fix`. When **renaming or editing the English text of existing keys**, the standard audit will not catch semantic drift—always run targeted verify + fix on the changed keys via `.\mod.ps1 translations --changed --verify --fix-verify` (add `--changed-ref origin/main` for committed branch diffs), or update those specific changed keys directly across sibling language files if Ollama is unavailable.
- Use `.\mod.ps1` for testing, building, deploying, versioning, and releasing mods (`.\mod.ps1 help` for all commands).
- **Workflow Scripts Rule**: Keep GitHub Actions workflows thin—put non-trivial logic in `scripts/` and add script tests under `scripts/tests/` (see `.agents/rules/github-workflows.md`).
- Keep `tests/` strictly runnable via `dotnet test` (and `.\mod.ps1 test`) using the `libs/` submodule without requiring a running Valheim or Unity Editor instance.
- Consult `.agents/rules/csharp-testing.md` for detailed NUnit, NSubstitute, Coverlet, and changed-file coverage gate conventions.
- Consult `.agents/rules/mod-documentation.md` when adding or modifying player-registered prefabs, items, large feature sets, or mod READMEs (all new prefabs must be documented with locally verified GitHub `main` icon links, large features need dedicated linked guides, and all README content must remain parsable by `MarkdownDocumentParser`).
- Consult `.agents/rules/debugging.md` when inspecting crashes, runtime errors, `LogOutput.log`, or Unity `Player.log`.
