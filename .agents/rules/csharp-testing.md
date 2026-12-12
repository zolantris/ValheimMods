---
trigger: model_decision
description: Use when writing, modifying, or reviewing C# mod code, NUnit tests, NSubstitute mocks, Unity test seams, or Coverlet code coverage.
---

# C# & Unity Testing / Coverage Playbook

## Running Tests & Coverage

Always run the centralized test suite and changed-file coverage gate from the repo root:

```powershell
# Default: run all tests under tests/, print coverage table, enforce changed-file gate (90% min / 95% target)
.\mod.ps1 test

# Show uncovered line ranges for every instrumented source file
.\mod.ps1 test -CoverageDetails

# Run a single test project or NUnit filter
.\mod.ps1 test ValheimVehicles.Tests -Filter "FullyQualifiedName~ConvexHull"

# Run changed-file coverage gate against a specific git base branch (matches GitHub Actions CI)
.\mod.ps1 test -CoverageDetails -BaseRef origin/main

# Enforce global 90% minimum across all instrumented files (opt-in)
.\mod.ps1 test -EnforceGlobal -MinCoverage 90

# Verify the coverage gate PowerShell script itself
powershell -File scripts/tests/test-coverage-gate.ps1
```

## Centralized Test Architecture (`tests/`)

- `tests/Directory.Build.props`: Shared properties for all test projects (`net8.0`, `LangVersion 12`, `TEST` define, `SolutionDir`, real `libs/UnityEngine.CoreModule.dll`, and automatic `TestAssemblyBootstrap.cs` module initializer).
- `tests/ValheimMods.TestKit/`: Shared `GameLibsAssemblyResolver` that resolves `libs/*.dll` and `dependencies/*.dll` at test runtime and silences `Zolantris.Shared.LoggerProvider` so headless tests never hit Unity logger ICalls.
- `tests/ValheimVehicles.Tests/`: Consolidated NUnit 3 + NSubstitute + Coverlet test suite referencing `ValheimVehicles.csproj` directly via `<ProjectReference>` (zero hardcoded source file links).
- `tests/coverlet.runsettings`: Configures Coverlet (`XPlat Code Coverage` Cobertura XML), excluding `tests/**`, `ValheimMods.TestKit`, and third-party/Unity assemblies while instrumenting all linked/referenced production source files.
- `tests/test-coverage.json`: Central coverage policy (`minLineCoverage: 90`, `targetLineCoverage: 95`, `includePatterns`, `excludePatterns`).

### Adding a New Test Project for Another Mod (e.g., `Eldritch`)

1. Create `tests/<ModName>.Tests/<ModName>.Tests.csproj` (it automatically inherits `tests/Directory.Build.props`).
2. Add standard packages (`Microsoft.NET.Test.Sdk`, `NUnit`, `NUnit3TestAdapter`, `NUnit.Analyzers`, `NSubstitute`, `coverlet.collector`) and reference `..\ValheimMods.TestKit\ValheimMods.TestKit.csproj`.
3. Reference the pure/shared production `.csproj` (or link specific `.cs` files if the mod `.csproj` pulls in non-headless native dependencies).
4. Add the project to `ValheimMods.sln`. `scripts/test-mods.ps1` automatically discovers every `tests/**/*.Tests.csproj` and merges their Cobertura XML reports.

## Testing Unity & Valheim Code Headlessly

### What Runs Directly in `dotnet test`
- All pure C# classes, structs, enums, algorithms, state machines, and data models.
- All **Unity value types** from `libs/UnityEngine.CoreModule.dll`: `Vector3`, `Vector2`, `Vector4`, `Quaternion`, `Matrix4x4`, `Bounds`, `Rect`, `Color`, `Color32`, `Plane`, `Ray`, `Mathf`.
- **Never** write hand-rolled `UnityEngine.Mathf` or `Vector3` mocks—use the real `UnityEngine.CoreModule.dll` already referenced by `tests/Directory.Build.props`.

### What Requires a Thin Seam Interface (Mocked with `NSubstitute`)
UnityEngine native `InternalCall` (ICall) types throw `SecurityException` / `MissingMethodException` outside the Unity Player/Editor:
- `GameObject`, `Transform`, `MonoBehaviour`, `Component`, `Rigidbody`, `Collider`, `Physics`, `Mesh`, `AudioSource`
- Valheim runtime singletons/components: `ZNetView`, `ZDO`, `ZNet`, `Player`, `ZoneSystem`

To test controller logic that touches these:
1. **Snapshot-In → Command-Out (Hot `Update`/`FixedUpdate` Physics & Transform Math)**:
   - Define stack-allocated `struct` snapshots (e.g. `VehiclePhysicsSnapshot`) and command outputs (`VehiclePhysicsOutput`) passed by `in` / `out` to a pure C# `*Core` / `*Math` class — **zero heap allocations, zero GC pressure**, and fewer Unity native marshalling crossings.
   - Keep `FixedUpdate`/`Update` as a thin ~5-line adapter: read Unity state into the snapshot, call `_core.Step(in snapshot, out var output)`, and apply `output` to `Rigidbody`/`Transform`.
2. **Thin Host Seam Interface (`I*Host`) (Multi-Step Orchestration, Rebuilds, ZDOs)**:
   - Extract stateful orchestration into a plain C# `*Core` class taking a small interface (e.g., `IBasePiecesHost`, `IZdoAccessor`, `IVehicleLifecycleHost`).
   - Keep the `MonoBehaviour` as a thin adapter that forwards Unity lifecycle callbacks (`Awake`/`OnDestroy`) and implements `I*Host`.
   - For components under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/` that must run standalone in Unity, keep `*Core` and `I*Host` inside `SharedScripts/` with **no Valheim or BepInEx references**.
3. **Unit-Test with `NSubstitute`**:
   - Test `*Core` in `tests/` using `NSubstitute` (`Substitute.For<IBasePiecesHost>()`, `Substitute.For<IZdoAccessor>()`) to verify exact call ordering, boundary clamps, ownership guards, and rollback behavior at **95%+ line coverage**.

For true scene/physics integration tests (e.g., `MeshCollider` cooking, `Rigidbody` joint dynamics), use Unity Test Framework inside `src/ValheimRAFT.Unity`.

## Test Quality Checklist

- [ ] **Feature coverage**: Every new method, branch, config flag, and state transition has targeted NUnit `[Test]` / `[TestCase]` tests.
- [ ] **Regression coverage**: Bug fixes reproduce the exact failing input/state (e.g., `NaN`/infinity, degenerate geometry, empty lists, destroyed/null state).
- [ ] **Edge cases & error paths**: Verify invalid inputs return cleanly or throw expected exceptions without corrupting prior state.
- [ ] **Isolation & determinism**: No shared mutable static state across tests; fixed `Random` seeds; no `Thread.Sleep`.
- [ ] **No mock-of-SUT**: Mock external boundaries/interfaces with `NSubstitute` only—call real production classes under test.
- [ ] **No bug-cementing assertions**: Never write tests that assert buggy or unexpected behavior just to hit 90–95% coverage. Follow the `.agents/skills/csharp-coverage-audit/SKILL.md` skill to flag and fix unexpected behaviors instead of locking them in.
- [ ] **Changed-file coverage verified**: Run `.\mod.ps1 test -CoverageDetails` and confirm every modified file matching `tests/test-coverage.json` meets the **90% hard minimum**, striving for **100% line coverage** ideally (bailing above **95%** only when remaining lines are unreachable Unity native ICalls).
