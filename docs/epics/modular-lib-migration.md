# Modular Migration Plan: Splitting `ValheimVehicles` / `ValheimRAFT` into Standalone Mods

This plan migrates the current ~155k LOC monolith (`ValheimVehicles` + `SharedScripts` + `ValheimRAFT` wrapper + 66.7 MB AssetBundle) into **modular assemblies** (published as a smaller set of Thunderstore and Hexium.gg packages — see Section 0) with clean dependency boundaries, optional cross-mod integrations, and zero save-game breakage.

Critical: Files should not be ignored in migration just because they would require test updates.

---

## 0. Packaging & Distribution Strategy (v7 Revision — supersedes package counts below)

> [!NOTE]
> Sections 1–6 describe the **code/assembly** split. This section decides what is actually **published on Thunderstore and Hexium.gg** (both consume the same Thunderstore-compatible zip archive format: root `manifest.json`, `README.md`, `icon.png`, plain `X.Y.Z` SemVer, and `Author-Name-X.Y.Z` dependencies). Code modularity and package count are deliberately decoupled: many internal assemblies, few user-facing packages.

### 0.1 Principles
1. **Users install one package** (`ValheimRAFT` for lite, `ValheimVehicles` for complete). Thunderstore/r2modman/Thunderstore App (and Hexium.gg using the same `manifest.json` `dependencies` format) resolve `dependencies` automatically, so a deep dependency chain is invisible to the player. The real cost of many packages is *release coordination*, not install friction.
2. **Publish only what has an independent audience or an independent release cadence.** Everything else is bundled inside a package as an extra DLL/AssetBundle until a second consumer exists.
3. **Hybrid SemVer with Major-ABI compatibility (no cascading patch/minor releases).** Thunderstore `dependencies` (`Author-Name-X.Y.Z`) and BepInEx `[BepInDependency(guid, "X.Y.Z")]` act as **minimum versions**, not exact locks. Patch and minor updates to a base library (`VehicleCore`, `ModUtils`, `ConvexHullLib`) **never** force child packages to re-release as long as binary compatibility is preserved within the same `MAJOR` version. Coordinated multi-package releases only happen on breaking `MAJOR` bumps or when multiple packages actually changed (see 0.4).
4. **Keep `ValheimVehicles_*` prefab names and ZDO keys unchanged** (Section 5 still applies).

### 0.2 Proposed Thunderstore Packages (v7)

| Package | Role | Depends on | Contains (bundled DLLs/bundles) |
|---|---|---|---|
| **`zolantris-ValheimRAFT`** | **Lite raft/water-vehicle package** (sails, masts, rudders, anchors, hulls, steering, plus classic ropes/ladders/dock anchors via `VehicleTools`). Matches the "keep it simple" requests: no cannons, power, logistics, rails, or land. | `VehicleCore`, `VehicleTools` | Raft/sail/mast/rudder/anchor/hull code + `valheim-vehicles-raft` bundle |
| **`zolantris-ValheimVehicles`** | **Metapackage (no code).** "Complete" install = today's full feature set. | `ValheimRAFT`, `VehicleLand`, `Cannons`, `PowerSystem`, `Logistics`, `VehicleRails`, `VehicleTools`, `VehicleUnderwater` | Manifest, icon, README only |
| **`zolantris-VehicleCore`** | Auto-pulled library mod. Not marketed as something to install directly. | `ModUtils` (and `ServerSync`/Jötunn as today) | `ValheimVehicles` core, `DynamicLocations.dll`, `ZdoWatcher.dll`, **`ConvexHullLib.dll`** (bundled for now), core bundles, `LegacyZdoKeyMapper`, legacy prefab catalog |
| **`zolantris-Cannons`** | Feature package (cannons, handheld cannon, targeting, firing hotkeys). | `VehicleCore` (for swivels/mechanisms, vehicle velocity/ownership) | Cannon code/prefabs/config + `valheim-vehicles-cannons` bundle |
| **`zolantris-PowerSystem`** | Standalone Eitr/power network. Zero dependency on vehicles. | `ModUtils` | Power code/prefabs + bundle |
| **`zolantris-Logistics`** | Logistics storage/routing. | `VehicleCore`, soft `PowerSystem` | Logistics code/prefabs + bundle |
| **`zolantris-ModUtils`** *(renamed from `Zolantris.Shared`)* | Shared utilities + cross-mod interface contracts (`IPowerService`, `ILogisticsBridge`, ...). Also used by Eldritch / YggdrasilTerrain. | — | `Zolantris.ModUtils.dll` |
| **`zolantris-VehicleLand`** | Land vehicles (treads, wheels). Mix-and-match add-on. | `VehicleCore` (soft `PowerSystem`) | Land code/prefabs + bundle |
| **`zolantris-VehicleRails`** | Rails/trains. Mix-and-match add-on. | `VehicleCore` (soft `PowerSystem`, `Logistics`) | Rail code/prefabs + bundle |
| **`zolantris-VehicleTools`** | Harness, ropes/ladders, fabrication/scrap. Mix-and-match add-on. | `VehicleCore` (soft `Logistics`) | Tools code/prefabs + bundle |
| **`zolantris-VehicleUnderwater`** | Submarines + underwater terrain. | `VehicleCore` (hard) | Underwater code/prefabs/patches |

**Decided:** `ValheimRAFT` stays as the base package users already have, now the lite experience (raft only); `ValheimVehicles` is the everything install; users can also mix and match any add-ons on top of `VehicleCore`. Swivels and mechanisms stay in `VehicleCore` (they are general-purpose vehicle/build mechanisms, not cannon-specific), and `Cannons` depends on `VehicleCore`. `ValheimRAFTBETA` is deprecated only after `ValheimVehicles-Beta` and v7 are published.

**Not published as separate packages in v7 (bundled/folded in):** `ConvexHullLib` (inside `VehicleCore`), `DynamicLocations` / `ZdoWatcher` (inside `VehicleCore`).

> [!IMPORTANT]
> **Remaining open decision:**
> - **`ModUtils` rename:** `Zolantris.Shared` → `Zolantris.ModUtils` changes the assembly name; do the rename as its own phase (Phase 0.6) with a type-forwarding stub or a coordinated rebuild of Eldritch/YggdrasilTerrain so no mod hits `TypeLoadException`.

### 0.3 `ConvexHullLib`
- Create `ConvexHullLib` as its **own assembly + `.csproj` + `tests/ConvexHullLib.Tests/`** now (clean API: `ConvexHullAPI`, `ConvexHullCalculator`, `ConvexHullJob*`, `ConvexHullResultData`, serialization). It may reference `Zolantris.ModUtils` but **must not** reference `ValheimVehicles`, Valheim, or BepInEx types.
- Keep `ConvexHullComponent` and `ConvexHullBoundaryConstraint` (vehicle/Valheim-specific) in `VehicleCore`; only generic geometry moves to the lib.
- **Ship inside `VehicleCore`'s zip** until a second Thunderstore package needs it. Promoting to its own package later is then only a manifest change (assembly name and namespace do not change).
- **Independent versioning once standalone:** `ConvexHullLib` uses its own SemVer (`1.x.y`), independent of `VehicleCore` v7. Performance tweaks or bugfixes ship as `1.0.x` with `<AssemblyVersion>1.0.0.0</AssemblyVersion>` and automated API-compat checks (see 0.4.4), so `VehicleCore` and add-ons pick up the improvement without needing to rebuild or re-release.

### 0.4 Versioning, API Compatibility, Betas & Release Workflow

#### 0.4.1 Two-Tier Versioning Policy (Preventing Cascading Updates & Mismatches)
- **Tier 1 — Independent Foundation Libraries (`ModUtils`, standalone `ConvexHullLib`):**
  - Own SemVer (`1.x.y`), completely decoupled from `ValheimVehicles` major versions so internal perf tweaks or fixes never force vehicle mods to bump.
- **Tier 2 — `VehicleCore` & Vehicle Add-ons (`ValheimRAFT`, `VehicleLand`, `VehicleRails`, `Logistics`, `VehicleTools`, `VehicleUnderwater`, `Cannons`, `PowerSystem`):**
  - **Independent `MINOR`/`PATCH`, shared `MAJOR` ABI** (e.g. `7.x.y`).
  - **`PATCH` (`7.0.x`) — Bugfixes / perf tweaks:** Strictly binary-compatible. **Only the changed package(s) release.** Updating `VehicleCore` `7.0.0` → `7.0.1` does **not** require re-releasing `ValheimRAFT` or any add-on.
  - **`MINOR` (`7.x.0`) — Additive features / new API:** Strictly backwards-compatible with existing `7.y` children. Only packages that changed (or add-ons that opt into the new `7.1.0` API) release and bump their minimum dependency (`manifest.json` + `[BepInDependency(..., "7.1.0")]`).
  - **`MAJOR` (`8.0.0`) — Breaking API/ABI changes:** Coordinated suite release of all vehicle-family packages in dependency order.
  - **`ValheimVehicles` metapackage:** Only needs a release when adding/removing an add-on from the bundle, on a `MAJOR` bump, or when bumping a minimum baseline.
- **Preventing Version Mismatches at Runtime:**
  - **Minimum-version guard:** Each add-on declares `[BepInDependency("zolantris.VehicleCore", "<minVersion>")]` matching the exact `VehicleCore` version its API calls require; BepInEx refuses to load if `VehicleCore` is too old.
  - **Major-ABI guard:** `VehicleCore` exposes a `VehicleCoreApi.MajorVersion` constant (and `<AssemblyVersion>7.0.0.0</AssemblyVersion>`). Add-ons check this on `Awake()` (or fail fast via CLR assembly major mismatch) and surface a clear incompatibility notice in `ModMessageCatalog` / BepInEx log instead of crashing mid-game with `MissingMethodException`.
- **Major-Break Cascade Matrix** *(a breaking `MAJOR` only cascades to direct/transitive consumers of the changed API—never sideways to siblings and never past a wrapper that shields it)*:

| Where the breaking `MAJOR` happens | Must update | Does **not** need to update |
|---|---|---|
| **`ConvexHullLib` (`1.x` → `2.0.0`)** *(utility leveraged only by `VehicleCore`)* | `ConvexHullLib` + `VehicleCore` (normal `7.x` patch/minor if `VehicleCore`'s public API didn't break) | All vehicle add-ons (`ValheimRAFT`, `Land`, `Rails`, etc.) |
| **`VehicleCore` (`7.x` → `8.0.0`)** | `VehicleCore` + all add-ons depending on `VehicleCore` + `ValheimVehicles` metapackage | `ModUtils`, `ConvexHullLib`, standalone `PowerSystem` |
| **`ModUtils` (`1.x` → `2.0.0`)** | Every mod directly referencing `ModUtils` (vehicle suite + `Eldritch`/`YggdrasilTerrain`) | *(Keep `ModUtils` additive-only; prefer new overloads or `IPowerService2` over breaking majors)* |
| **Single add-on** (e.g., `VehicleRails` internal/config break, `VehicleCore` unchanged) | Just that add-on | `VehicleCore` and all sibling add-ons |

#### 0.4.2 Tag Hygiene: Umbrella GitHub Releases (No Tag Explosion)
Creating one Git tag per package would produce 11+ tags per release. Instead:
- **Multi-package / Suite releases use ONE Git tag and ONE GitHub Release** (e.g., `ValheimVehicles-Suite-v7.1.0` or `ValheimVehicles-Suite-2026.05.01` when mixed versions ship together):
  - All changed package `.zip` archives are attached to that single GitHub Release alongside a generated `release-manifest.json` listing each package's `modFolder`, `packageName`, `version`, `zipAsset`, and topological `publishOrder`.
  - Both [publish-thunderstore.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-thunderstore.yml) and [publish-hexium.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-hexium.yml) detect `release-manifest.json` on the GitHub Release and publish every listed archive to Thunderstore and Hexium.gg **in dependency order** (`ModUtils` → `ConvexHullLib` → `VehicleCore`/`PowerSystem` → `Cannons`/`Logistics`/`VehicleUnderwater` → `ValheimRAFT`/`VehicleLand`/`VehicleRails`/`VehicleTools` → `ValheimVehicles` metapackage) in one workflow run per registry.
- **Single-package hotfixes** (e.g., `ConvexHullLib-v1.0.2` or `VehicleRails-v7.0.2`) can either use a single `<Mod>-v<X.Y.Z>` tag (supported by both `.\mod.ps1 thunderstore <Mod>` and `.\mod.ps1 hexium <Mod>`) or ride in an umbrella release.

#### 0.4.3 Batch Release Tooling (`build/packages.json` + `scripts/release-suite.ps1`)
- Maintain a single declarative package registry ([build/packages.json](file:///c:/Users/fre/dev/repos/ValheimMods/build/packages.json)) defining each package's `id`, `folder`, `csproj`, `manifestPath`, optional `hexiumConfigPath` (`src/<Mod>/hexium.json`, falling back to `thunderstore.json` / defaults when omitted), `tier` (`lib` | `core` | `addon` | `meta`), and `dependsOn` edges, validated by [validate-packages.mjs](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/validate-packages.mjs) and consumed by [release-suite.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/release-suite.ps1) / [release-suite.mjs](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/release-suite.mjs).
- Add `.\mod.ps1 release-suite` (backed by `scripts/release-suite.ps1` with Pester/script tests under `scripts/tests/`):
  - **Default (`-ChangedOnly`):** Detects packages with commits since their last release (plus any downstream package whose required minimum dependency bumped), bumps only those versions, runs `.\mod.ps1 test` + API-compat + dependency-invariant validators, packs zips, and creates **one** umbrella GitHub Release + `release-manifest.json`.
  - **Full suite (`-All -Bump major`):** Bumps all Tier-2 packages to the new major version, rewrites `manifest.json` and `[BepInDependency]` minimums across the graph, validates, and creates one umbrella release.
  - **`-DryRun`:** Prints the computed dependency order, changed packages, version bumps, and release manifest without mutating git tags or uploading.
- Keep GitHub Actions workflows thin; all dependency-sorting, manifest rewriting, and validation logic lives in `scripts/` (per `.agents/rules/github-workflows.md`).

#### 0.4.4 Automated Breaking-Change Prevention (API/ABI Gate)
Decoupled patch/minor updates are only safe if breaking changes cannot slip into `ModUtils`, `ConvexHullLib`, or `VehicleCore`:
1. **Pin `<AssemblyVersion>` to Major only (`<Major>.0.0.0`):** e.g., `ConvexHullLib` `1.0.1` and `1.2.0` both compile with `<AssemblyVersion>1.0.0.0</AssemblyVersion>`, while `<FileVersion>`, `<InformationalVersion>`, and Thunderstore `manifest.json` carry the full `1.2.0`. Child DLLs compiled against `1.0.0.0` bind cleanly to `1.2.0` in Mono without recompilation.
2. **Release-Time Public API Snapshot Diff (`scripts/check-public-api.mjs` + `PublicApiSurfaceContractTests`):** Rather than committing noisy `PublicAPI.*.txt` files to git history (ignored via `**/PublicAPI.*.txt`), export `*.api.txt` snapshots for `Zolantris.ModUtils`, `ConvexHullLib`, and `VehicleCore` on each release and diff against the previous GitHub Release's snapshots (`--from-github-release <prev-tag>`).
   - Removing/renaming a public type or member, changing return/parameter types, changing a field to a property, or **adding an optional parameter to an existing method** (a common silent `MissingMethodException` binary break in C#/Mono—must use method overloads instead) fails the release ABI check unless `--allow-breaking` is explicitly passed for a `MAJOR` bump.
   - Purely additive public APIs pass automatically with zero per-commit snapshot churn.
3. **Behavioral Contract Tests:** Keep focused NUnit contract/invariant tests for `ConvexHullLib` and `ModUtils` interfaces (`IPowerService`, `ILogisticsBridge`, etc.) so internal performance rewrites cannot alter geometry tolerances, threading contracts, or null/edge-case behavior.

#### 0.4.5 Thunderstore Batching Upload Checker & Dependency-Chain Graph
Thunderstore has **no atomic multi-package transaction** and can reject, throttle (`429`), or stall an individual upload mid-batch. Uploading a dependent before its upstream dependency is live (or continuing after an upstream rejection) causes broken chains.

- **Dependency-Chain Graph Tracking:**
  - Model the package DAG (`build/packages.json` → topological tiers + per-release chain state) and expose/query it as a structured graph (e.g., GraphQL schema/query layer or graph state manifest per release run) tracking each node's `package`, `version`, `tier`, `dependsOn[]`, `submissionState` (`pending` | `uploaded` | `verified_live` | `rejected` | `skipped_already_live`), `attemptCount`, and `lastError`.
- **Pre-Flight Gate (before uploading package #1):**
  - Validate every package in the batch locally (`tcli build`, `manifest.json` schema, icon size, README/zip limits) and query Thunderstore to confirm target versions do not conflict. Abort the entire batch before the first upload if any package fails pre-flight.
- **Per-Tier Availability Checker (between dependency chain levels):**
  - Publish strictly bottom-up by DAG tier (`ModUtils` → `ConvexHullLib` → `VehicleCore`/`PowerSystem` → `Cannons`/`Logistics`/`VehicleUnderwater` → `ValheimRAFT`/`VehicleLand`/`VehicleRails`/`VehicleTools` → `ValheimVehicles` metapackage) with pacing (~5–10s between uploads) and exponential backoff on `429`/`5xx`.
  - **Before starting any dependent tier**, verify every upstream package in the previous tier is **actually accepted and live** on Thunderstore:
    - Check submission status / poll `GET /api/experimental/package/{namespace}/{name}/{version}/` (and submission async-poll endpoint when available) until HTTP `200` with matching version metadata or timeout/rejection.
    - If an upstream package is rejected or fails verification within the timeout, **halt the batch immediately**—do not upload downstream dependents—and persist the chain state.
- **Idempotent Resume:**
  - Before uploading any node, check `GET /api/experimental/package/{namespace}/{name}/{version}/`. If already `200`, mark `skipped_already_live` and continue. Re-running the same workflow after a Thunderstore outage or fix resumes from the first un-published node with no new git tag or version bump.
- **Known Thunderstore Limitation (Non-Atomic `MAJOR` Window):**
  - Even with polling `GET /api/experimental/package/{namespace}/{name}/{version}/`, Thunderstore lacks atomic multi-package commits: during a breaking `MAJOR` release (e.g. `VehicleCore 7.0.0` + `ValheimRAFT 7.0.0`), if `VehicleCore 7.0.0` goes live and `ValheimRAFT 7.0.0` is subsequently rejected/blocked, players who manually update `VehicleCore` while `ValheimRAFT` stays on `6.0.0` will hit a mismatch until `7.0.0` lands.
  - **Mitigations:** (1) keep `VehicleCore` `MAJOR` bumps rare (use additive APIs + deprecations), (2) pre-flight validate all downstream zips before uploading `VehicleCore`, (3) surface a clear runtime `MajorVersion` mismatch notice (0.4.1), and (4) keep the All-in-One GitHub Release / Nexus zip as a self-contained fallback.

#### 0.4.6 Betas
- **Betas are monolith-only:** publish a single `ValheimVehicles-Beta` package (all DLLs and bundles in one zip, built from the same sources) and **never** publish `-Beta` versions of library/add-on packages. Thunderstore versions must be plain `MAJOR.MINOR.PATCH` (no `-beta` suffix) and there is no pre-release flag, so beta versions live only on the beta listing. Deprecate `ValheimRAFTBETA` **after** `ValheimVehicles-Beta` is published.

#### 0.4.7 Hexium.gg Per-Module Publishing & Suite Parity
- **Shared archive format (zero duplicate builds):** Hexium.gg consumes the exact same `*Thunderstore*.zip` archive attached to each GitHub Release. [publish-hexium.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/publish-hexium.ps1) validates each archive via `Test-HexiumPackageArchive` (root `manifest.json`, `README.md`, `icon.png`, and plain `X.Y.Z` `version_number`) and uploads via Hexium's multipart upload + submission API (`initiate-upload/` → part `PUT`s → `finish-upload/` → `submission/submit/`).
- **Per-module `hexium.json` requirement:** Every publishable module added to the suite must ship its own `src/<Mod>/hexium.json` (modeled on [src/ValheimRAFT/hexium.json](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT/hexium.json)) specifying `authorName` (`"zolantris"`), `communityCategories.valheim`, and `hasNsfwContent: false`, rather than falling back to the generic default (`["Client & Server", "Open Source"]`).
- **Per-module Hexium config mapping:**

| Package | `hexium.json` Path | Baseline `communityCategories.valheim` |
|---|---|---|
| **`zolantris-ModUtils`** | `src/ModUtils/hexium.json` | `["Client & Server", "Open Source", "Tools"]` |
| **`zolantris-ConvexHullLib`** *(when standalone)* | `src/ConvexHullLib/hexium.json` | `["Client & Server", "Open Source", "Tools"]` |
| **`zolantris-VehicleCore`** | `src/VehicleCore/hexium.json` | `["Client & Server", "Open Source", "Transportation", "Vehicles"]` |
| **`zolantris-PowerSystem`** | `src/PowerSystem/hexium.json` | `["Building", "Client & Server", "Open Source"]` |
| **`zolantris-ValheimRAFT`** *(exists)* | [src/ValheimRAFT/hexium.json](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT/hexium.json) | `["Building", "Client & Server", "Open Source", "Transportation", "Vehicles"]` |
| **`zolantris-Cannons`** | `src/Cannons/hexium.json` | `["Client & Server", "Open Source", "Vehicles"]` |
| **`zolantris-Logistics`** | `src/VehicleLogistics/hexium.json` | `["Building", "Client & Server", "Open Source", "Transportation"]` |
| **`zolantris-VehicleUnderwater`** | `src/VehicleUnderwater/hexium.json` | `["Client & Server", "Open Source", "Transportation", "Vehicles"]` |
| **`zolantris-VehicleLand`** | `src/VehicleLand/hexium.json` | `["Client & Server", "Open Source", "Transportation", "Vehicles"]` |
| **`zolantris-VehicleRails`** | `src/VehicleRails/hexium.json` | `["Building", "Client & Server", "Open Source", "Transportation", "Vehicles"]` |
| **`zolantris-VehicleTools`** | `src/VehicleTools/hexium.json` | `["Building", "Client & Server", "Open Source", "Tools"]` |
| **`zolantris-ValheimVehicles`** / **`zolantris-ValheimVehiclesFull`** *(metapackage)* | `src/ValheimVehiclesFull/hexium.json` | `["Building", "Client & Server", "Open Source", "Transportation", "Vehicles"]` |

> [!NOTE]
> The table above uses only Valheim category slugs already verified in this repository (`Building`, `Client & Server`, `Open Source`, `Tools`, `Transportation`, `Vehicles`). Verify any additional slugs against Hexium's live Valheim category catalog and preview with `.\mod.ps1 hexium <Mod> --dry-run` before publishing.

- **Umbrella / Suite DAG publishing parity ([publish-hexium.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-hexium.yml) + suite publisher):**
  - Mirror [publish-thunderstore.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-thunderstore.yml): detect `release-manifest.json` on umbrella GitHub Releases and invoke a DAG suite publisher (e.g., `scripts/publish-hexium-suite.mjs` or a suite mode in [publish-hexium.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/publish-hexium.ps1), with unit tests under `scripts/tests/` alongside [test-publish-hexium.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/tests/test-publish-hexium.ps1)) using `HEXIUM_AUTH_TOKEN`.
  - Pre-flight validate every package archive and `hexium.json` before uploading package #1.
  - Publish strictly bottom-up by `dagTierIndex` (`ModUtils` → `ConvexHullLib` → `VehicleCore`/`PowerSystem` → `Cannons`/`Logistics`/`VehicleUnderwater` → `ValheimRAFT`/`VehicleLand`/`VehicleRails`/`VehicleTools` → metapackage) with pacing/backoff and multipart `abort-upload/` cleanup on failure.
  - Verify upstream availability between tiers (skipping already-live versions for idempotent resume) and halt downstream tiers immediately if any upstream package fails or is rejected.
  - Single-package releases continue to work via `.\mod.ps1 hexium <Mod> [--dry-run]`, and betas remain monolith-only (`ValheimVehicles-Beta`) per Section 0.4.6.

### 0.5 All-in-One Packaging & Nexus Mods Strategy
Do **not** maintain two codebases, and do **not** publish 11 separate mod pages on Nexus Mods (Nexus has no automatic dependency resolver, so separate pages hurt both maintenance and players). Keep one modular source tree with two **packaging outputs**:
- **Thunderstore & Hexium.gg (modular):** the package set in 0.2, published via the DAG batch checkers in 0.4.5 and 0.4.7.
- **Nexus Mods & All-in-One flavor (single Nexus page, betas, manual installs):** a build target that zips every DLL and AssetBundle together with no inter-package dependencies beyond BepInEx + Jötunn:
  - **Nexus Main File:** `ValheimVehicles Complete (All-in-One).zip` uploaded to the existing single `ValheimRAFT` Nexus page via `.\mod.ps1 nexus ValheimRAFT`.
  - **Nexus Optional File (optional):** `ValheimRAFT Lite (Water Only).zip` (`ModUtils` + `VehicleCore` + `VehicleTools` + `ValheimRAFT`) on the same Nexus page.
  - Do not publish both flavors to the same Thunderstore listing, and note in README not to mix the Nexus All-in-One zip with individual Thunderstore sub-packages in the same profile.

### 0.6 Existing v6 Users & Lite vs Complete
Users asked for a simple raft-only install, so v7 uses **`ValheimRAFT` = lite** and a code-free **`ValheimVehicles` metapackage = complete** (supersedes the earlier "no metapackage" idea; a manifest-only package is cheap and has no versioning/DLL risk).
- Players who want everything install `ValheimVehicles`; players who want a raft install `ValheimRAFT`; players who want to mix install `ValheimRAFT` + any add-ons (`VehicleLand`, `Cannons`, `PowerSystem`, ...).
- **Risk:** v6 users auto-updating `ValheimRAFT` to a lite v7 silently lose cannons/power/logistics/rails/land. Mitigations: major version bump (v7) with a prominent changelog on the Thunderstore page, Section 5 preservation stubs (pieces and ZDO state are kept and hover text names the package to install), and a one-time in-game warning when stubs are detected pointing to `ValheimVehicles`. The warning is delivered through the VehicleGUI **Mod Info > Mod Messages** tab (`ModMessageCatalog`), auto-opened on first hammer equip and remembered per client in `ClientState.json` (not a server-synced BepInEx config); register new warnings there with a stable message ID.
- `ValheimRAFT` and a separate "WaterVehicles" package would be the same thing, so do **not** publish both; the raft package is the water-vehicle package.
- **Third-party dependents:** keep the BepInEx GUID `zolantris.ValheimRAFT` on the water plugin, and keep public types that other mods reference loadable (type forwarders from the old assembly if they moved into `VehicleCore`), so mods that list `zolantris-ValheimRAFT` as a dependency keep working and only pull in `ValheimRAFT` + `VehicleCore`.

### 0.7 `VehicleUnderwater`
Depends on `VehicleCore` for vehicle-aware features (submarines, water zones) and also hosts underwater terrain features. Terrain-only users still pull `VehicleCore`; revisit splitting terrain into its own package only if that becomes a complaint.

### 0.8 Dependency Rules (Invariants)
1. **Add-ons never depend on `ValheimRAFT` or on the `ValheimVehicles` metapackage** (not in Thunderstore `dependencies`, `[BepInDependency]`, or `<ProjectReference>`). `ValheimRAFT` is just one peer add-on (the water vehicle); depending on it would drag in everything it pulls and break lite installs.
2. **Allowed hard dependencies only point down:** add-on → `VehicleCore` (or `ModUtils`/`PowerSystem` where listed in 0.2). No add-on → add-on hard dependencies except `ValheimRAFT` → `VehicleTools` (so `ValheimRAFT` includes classic ropes, ladders, and dock anchors); cross-add-on features (e.g. Rails ↔ Logistics, anything ↔ PowerSystem) use soft-dep interface bridges in `ModUtils` with graceful fallback.
3. **Only the `ValheimVehicles` metapackage may list add-ons**, and it contains no code.
4. **Enforcement (scripted, not by convention):** a `scripts/` validator (with tests under `scripts/tests/`) run in `.\mod.ps1 test` and the release workflow fails when any `manifest.json` or `.csproj` violates rules 1–3.

### 0.9 `ValheimRAFT.Unity` & `SharedScripts` Layout (per-module folders)

**Today:** [VehicleCore.csproj](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/VehicleCore.csproj) compiles `SharedScripts\**\*.cs` as one blob. ~103 files sit loose in the `SharedScripts` root, mixing cannons, swivels/mechanisms, land, power, convex hull and generic utils. Only `RailSystem`, `Logistics`, `PowerSystem*`, `Fabrication` and `VehicleGui` are already in their own folders. The only `.asmdef` in the Unity project is `Zolantris.ModUtils` (under `Assets/Plugins`).

**Plan:** keep **one Unity project** (scenes and simulations still need every module together), but organize the scripts **by owning package** and make each package's `.csproj` include only its own folder:

```text
Assets/ValheimVehicles/SharedScripts/
  ModUtils/        -> Zolantris.ModUtils (generic math/collider/physics/extension utils)
  ConvexHullLib/   -> ConvexHullLib (no Valheim/BepInEx types)
  Core/            -> VehicleCore (BasePieces*, Swivel*/Mechanism*, VehicleGui, panels, snapshots)
  Water/           -> ValheimRAFT (AnchorMechanismController, sail/rudder logic)
  Land/            -> VehicleLand (VehicleLandMovement*, MovingTreadComponent, VehicleWheel*, LandVehiclePowerModel)
  Cannons/         -> Cannons (CannonController, CannonBall, Ammo, Target*, PowderBarrel, ICannonConfig)
  PowerSystem/     -> PowerSystem (merge the 4 existing PowerSystem* folders)
  Logistics/  RailSystem/  Fabrication/ (+ Tools)  -> their packages
```

- **Enforcement is free:** each package `.csproj` compiles only its folder, so a Cannons file that references a Land type fails to build. This enforces the Section 0.8 invariants on the code side. Sibling folders may only reference `Core` / `ModUtils` (never each other); cross-add-on calls go through the interface bridges in `ModUtils`.
- **`.asmdef` per folder in Unity is optional.** It would mirror the csproj graph for editor-time enforcement, but see the risk below. Start with folders only. The `Zolantris.Shared` asmdef under `Plugins` is the precedent for library folders (`ModUtils`, `ConvexHullLib`).
- **Shared-by-both files** (e.g. swivel/mechanism code used by Cannons) go in `Core` (open decision #1). Never copy files between module folders.
- **Prefab/bundle safety:** moving a script with its `.meta` keeps the GUID, so prefabs stay linked. Move files in the Unity Editor (or `git mv` both the `.cs` and `.meta`). **Do not change assemblies for components serialized in bundles.** Bundle-serialized components can record their assembly name, so adding an `.asmdef` or moving the 3 production-prefab components (`AnchorMechanismController`, `MovingTreadComponent`, `VehicleUISectionItem`) to another assembly can break them in-game. That is why Section 0.5 recommends attaching them via `AddComponent<T>()` first. Verify with an in-game load before enabling asmdefs.
- **Sequencing:** re-folder in Phase 0 while `VehicleCore.csproj` still globs everything (no behavior change, `.\mod.ps1 test` green). Each extraction phase then narrows its new csproj to one folder.
- **Tests, NUnity and Unity scenes:** `tests/` already use `<ProjectReference>`, so they follow the new csprojs. Unity test scenes keep compiling every folder together and must still call the same production code (no scene-only copies).

### 0.10 Per-Mod Localization (`ModTranslations` Split)

**Today:** [ModTranslations.Shared.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core/ModTranslations.Shared.cs) and [ModTranslations.Integration.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Integrations/ModTranslations.Integration.cs) form a single `partial class ModTranslations` in `VehicleCore` backed by `src/ValheimRAFT/Assets/Translations/<Lang>/valheimraft.json`. Because a `partial class` cannot span assemblies—and `PowerSystem` has zero dependency on `VehicleCore`—translations must split along the same package boundaries as Section 0.9.

**Plan:**
1. **Shared localization helper in `Zolantris.ModUtils`:** Extract generic plumbing (`SafeLocalize`, `CanRunLocalization`, language-change detection, `ClassValidator` health check, and a language-reload callback registry) into a lightweight `LocalizationHelper` in `ModUtils` so every mod shares the same behavior without duplicating boilerplate.
2. **One `<Mod>Translations` class + one `Assets/Translations/<Lang>/<mod>.json` per mod:** Keep the existing `Shared` + `Integration` partial-class pattern *within* each mod (static fields/defaults in `SharedScripts/<Module>/<Mod>Translations.Shared.cs` for Unity/NUnity, `SafeLocalize(...)` bindings in `src/<Mod>/<Mod>Translations.Integration.cs`).

| Package | Translation Class | Owns (moved out of current `ModTranslations`) | JSON Path |
|---|---|---|---|
| **`Zolantris.ModUtils`** | `LocalizationHelper` *(utility only)* | `SafeLocalize`, language-change tracking, health-check helper | *(none)* |
| **`VehicleCore`** | `ModTranslations` *(core/shared)* | `SharedKeys_*`, `Gui*`, `VehicleCommand_*`, shared `VehicleConfig_*`, `Swivel*`, `Mechanism*`, `DockingMessages_*`, legacy stub hover text | `src/VehicleCore/Assets/Translations/<Lang>/vehiclecore.json` |
| **`PowerSystem`** *(standalone)* | `PowerTranslations` | `PowerState_*`, `Power_NetworkInfo_*`, `PowerPylon_*`, `PowerConduit_*`, `PowerSource_*` (+ its own copies of any 2–3 tiny shared keys so it stays decoupled from `VehicleCore`) | `src/PowerSystem/Assets/Translations/<Lang>/powersystem.json` |
| **`ValheimRAFT`** | `RaftTranslations` | `Sail*`, `Anchor*`, water `WheelControls_*`, `VehicleConfig_WaterVehicle_Section`, `VehicleConfig_Beached` | `src/ValheimRAFT/Assets/Translations/<Lang>/valheimraft.json` |
| **`VehicleLand`** | `LandTranslations` | `VehicleConfig_Treads*`, `VehicleConfig_LandVehicle_Section`, land-specific HUD/config | `src/VehicleLand/Assets/Translations/<Lang>/vehicleland.json` |
| **`Cannons`** | `CannonTranslations` | `CannonGroup_*`, `Cannon_*`, `VehicleCannon_*` | `src/Cannons/Assets/Translations/<Lang>/cannons.json` |
| **`VehicleRails`** | `RailTranslations` | `RailUI_*`, `StationMap_*` | `src/VehicleRails/Assets/Translations/<Lang>/vehiclerails.json` |
| **`VehicleLogistics`** | `LogisticsTranslations` | Logistics crate/routing/network UI strings | `src/VehicleLogistics/Assets/Translations/<Lang>/vehiclelogistics.json` |
| **`VehicleTools`** | `ToolsTranslations` | `Harness_*`, `StationBuilder_*`, ropes/ladders/fabrication/scrap strings | `src/VehicleTools/Assets/Translations/<Lang>/vehicletools.json` |
| **`VehicleUnderwater`** | `UnderwaterTranslations` | Submarine/ballast (`WheelControls_BallastActivation`, etc.) & water-zone strings | `src/VehicleUnderwater/Assets/Translations/<Lang>/vehicleunderwater.json` |
| **`ValheimVehicles`** *(metapackage)* | *(none)* | Manifest, icon, README only | *(none)* |

3. **Keep JSON key names unchanged (`$valheim_vehicles_*`):** Jötunn merges each mod's `Assets/Translations/<Lang>/*.json` into Valheim's global `Localization.instance` dictionary. Keeping existing key names intact lets a one-off script partition the existing multi-language `valheimraft.json` files by key prefix without re-translating any language.
4. **Tooling (`sync-translations.ts`):** [scripts/translations/sync-translations.ts](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/translations/sync-translations.ts) already discovers multiple mod translation sets under `src/*/Assets/Translations` (e.g., `Eldritch.Valheim` and `ValheimRAFT`), so each new mod's `Assets/Translations/English/<mod>.json` is picked up automatically once created.

---

## 1. Target Module Topology & Dependency Graph

> Note: the diagram below shows **assembly-level** boundaries. Thunderstore packaging is defined in Section 0.

```mermaid
flowchart TD
    SH["Zolantris.Shared + ZdoWatcher\n(Shared Foundation Package)"]
    DL["DynamicLocations\n(Bundled in vehicle-core or standalone)"]
    PS["power-system (Optional Standalone)\nzolantris.PowerSystem"]
    CORE["vehicle-core (Base Dependency)\nzolantris.VehicleCore"]
    RAFT["raft (ValheimRAFT)\nzolantris.ValheimRAFT"]
    LAND["land\nzolantris.VehicleLand"]
    RAILS["rails\nzolantris.VehicleRails"]
    LOGI["logistic-storage\nzolantris.VehicleLogistics"]
    TOOLS["vehicle-tools\nzolantris.VehicleTools"]
    SUB["underwater\nzolantris.VehicleUnderwater"]

    DL --> SH
    PS --> SH
    CORE --> SH
    CORE --> DL

    RAFT --> CORE
    LAND --> CORE
    RAILS --> CORE
    LOGI --> CORE
    TOOLS --> CORE
    SUB --> CORE

    CORE -. "soft dep (free-energy fallback)" .-> PS
    LAND -. "soft dep (free-energy fallback)" .-> PS
    RAILS -. "soft dep (free-energy fallback)" .-> PS
    LOGI -. "soft dep (free-energy fallback)" .-> PS
    RAILS -. "soft dep (cargo loading)" .-> LOGI
    TOOLS -. "soft dep (scrap/fab containers)" .-> LOGI
```

*(Solid arrows = hard BepInEx/Thunderstore dependency; dashed arrows = optional soft dependency via interface bridges in `Zolantris.Shared.dll` with graceful fallback.)*

### Shared Foundation Dependencies (`Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`)
Today, [ValheimRAFT's Thunderstore manifest](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT/Thunderstore/manifest.json) bundles `Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`, `ServerSync.dll`, and `Newtonsoft.Json.dll` inside one zip. Once split into separate Thunderstore mods, **do not duplicate shared DLLs across zips** (duplicate `ZdoWatcher.dll` plugins trigger BepInEx skip warnings, and mismatched `Zolantris.Shared.dll` versions cause Mono `MissingMethodException`/`TypeLoadException`).

- **`Zolantris.Shared.dll` + `ZdoWatcher.dll`** *(required by both standalone `power-system` — via `PowerSystemClusterManager.cs` — and `vehicle-core`)*:
  - Ship as a single shared Thunderstore dependency package (e.g., `zolantris-ZdoWatcher` bundling `Zolantris.Shared.dll`, or two separate packages `zolantris-Shared` + `zolantris-ZdoWatcher` if other mods like `Eldritch`/`YggdrasilTerrain` also depend on them).
  - `Zolantris.Shared.dll` hosts the cross-mod interface contracts (`IPowerService`, `PowerServiceRegistry`, `ILogisticsBridge`, `LegacyConfigMigrator`) so mods talk cleanly without circular references. Keep its public API strictly backwards-compatible across minor updates.
- **`DynamicLocations.dll`** *(only needed by `vehicle-core`, not by standalone `power-system`)*:
  - Either keep bundled inside `vehicle-core` (simplest) or publish as its own standalone Thunderstore dependency if you want other mods to use it independently.
- **All 6 vehicle satellite mods** (`raft`, `land`, `rails`, `logistic-storage`, `vehicle-tools`, `submarines`) only need to declare `vehicle-core` in their Thunderstore `dependencies` and inherit `Zolantris.Shared`, `ZdoWatcher`, and `DynamicLocations` transitively.

### Module Ownership Matrix

| Mod / Assembly | BepInEx GUID (Suggested) | Owns |
|---|---|---|
| **`power-system`** | `zolantris.PowerSystem` | Standalone game-wide Eitr/power network (`SharedScripts/PowerSystem*`, `Integrations.PowerSystem`, generators, pylons, conduits, storage, `PowerNetworkController`). **Zero dependency on `vehicle-core`.** |
| **`vehicle-core`** | `zolantris.VehicleCore` | `VehicleManager`, `VehiclePiecesController`, `VehicleMovementController`, `VehicleOnboardController`, `VehicleZSyncTransform`, `VehicleHammerTable` API, `VehicleStation`, `VehicleSnapshots`, `LegacyZdoKeyMapper`, extensible `PrefabRegistryController`, shared AssetBundle (shaders, common materials, UI, sounds), core extension seams. |
| **`vehicle-tools`** | `zolantris.VehicleTools` | Harness (`HarnessCore`, `HarnessMechanismComponent`), Ropes & Ladders (`RopeAnchorComponent`, `RopeLadderComponent`), Blueprint/Fabrication & Scrap tools (`VehicleFabricationController`, `VehicleScrapController`). |
| **`rails`** | `zolantris.VehicleRails` | `SharedScripts/RailSystem`, `Integrations/RailSystem`, `RailPrefabs`, `RailConfig`, `RailZdoVars`, `RailUIPanel`, `RailMovementProvider`, train/track/station prefabs. |
| **`logistic-storage`** | `zolantris.VehicleLogistics` | `SharedScripts/Logistics`, `Integrations/Logistics`, `LogisticsPrefabs`, `LogisticsConfig`, `LogisticsZdoVars`, `Logistics_Patches`. |
| **`underwater`** | `zolantris.VehicleUnderwater` | `WaterZoneController`, `CustomMeshPrefabs` (water masks/cutouts), underwater camera/rendering/building patches (`WaterVolume_*`, `GameCamera_WaterPatches`, `Character_WaterPatches`, `Fireplace_WaterPatches`), `SubmarineBallastProvider`. |
| **`land`** | `zolantris.VehicleLand` | `VehicleLandMovementController`, `MovingTreadComponent`, land vehicle prefabs, tread/wheel prefabs, `LandMovementProvider`, land Eitr charging bridge. |
| **`raft` (`ValheimRAFT`)** | `zolantris.ValheimRAFT` | Sailing/raft movement (`RaftMovementProvider`), sails, masts, rudders, steering wheels, anchors, boarding ramps, ship hulls (`ShipHullPrefabRegistry`, `SailPrefabs`, `ShipRudderPrefabs`), legacy `MoveableBase*` migration. |

> [!IMPORTANT]
> **Existing `ValheimRAFT` Thunderstore Users:** Because existing players have `zolantris.ValheimRAFT` installed and expect all current features, when you ship the split on Thunderstore you should either:
> 1. Make `ValheimRAFT` v7.0 list `vehicle-core` as its dependency and publish a **"ValheimVehicles Complete"** metapackage that pulls all 8 mods, **or**
> 2. Clearly communicate the v7.0 modular split in release notes and keep `ValheimVehicles_*` prefab names & ZDO keys identical so worlds upgrade cleanly once the user installs the modules they use.
>
> **Superseded by Section 0.6:** `ValheimRAFT` v7 is the lite raft package (depends on `VehicleCore` only); the full feature set ships as the code-free `ValheimVehicles` metapackage.

---

## 2. Phase 0: Carve Internal Seams First (Same DLL, Zero Breaking Changes)

Do **not** create new `.csproj` files yet. Refactor inside `ValheimVehicles` while keeping `.\mod.ps1 test` green at every commit.

### 0.1 Optional `PowerSystem` Contract & Free-Energy Fallback
- Define lightweight, engine-agnostic interfaces in `src/Shared` (e.g., `Zolantris.Shared.Power`):
  - `IPowerService` (query network power, consume/supply energy, register/unregister consumer/producer, `bool IsPowerSystemActive`)
  - `IPowerConsumerAdapter` / `PowerServiceRegistry` (static locator defaulting to `FreeEnergyPowerService`, where `IsPowerSystemActive == false`, `TryConsumeEnergy(...)` returns `true`, and HUD displays `"Free Power"` or hides Eitr bars).
- Migrate all 4 consumers to call `PowerServiceRegistry.Current` instead of concrete `PowerSystem` classes:
  - Core swivels/mechanisms (39 refs)
  - Land Eitr charging in [VehicleManager.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Controllers/VehicleManager.cs) & [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Controllers/VehicleMovementController.cs)
  - `RailNetworkController.cs` (117 refs)
  - `LogisticsManager.cs` (18 refs) and invert `PowerSystemClusterManager.cs`'s 19 refs to Logistics into an `IPowerClusterParticipant` callback.
- **Unit tests:** Add NUnit tests verifying free-energy fallback behavior when no `IPowerService` is registered, and real consumption when a mock/real `IPowerService` is registered.

### 0.2 Movement Provider Seam (`IVehicleMovementProvider`)
- Break up [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Controllers/VehicleMovementController.cs) (5,610 LOC) by extracting domain-specific physics and controls behind `IVehicleMovementProvider`:
  - `VehicleVariant` / string `MovementModeId` registration via `VehicleMovementRegistry.Register(id, factory)`.
  - Methods: `FixedUpdatePhysics(ctx)`, `UpdateControls(ctx)`, `UpdateHud(ctx)`, `CanMove(ctx)`, `OnVariantChanged(ctx)`.
- Extract 4 concrete providers (still inside `ValheimVehicles` during Phase 0):
  1. `RaftMovementProvider` (buoyancy, sails, wind, rudder)
  2. `LandMovementProvider` (treads, wheels, slope/grounding, optional power check)
  3. `SubmarineBallastProvider` (ballast, target depth, underwater buoyancy/flight)
  4. `RailMovementProvider` (rail bypass / track-locked handoff)

### 0.3 Piece Lifecycle & Vehicle Feature Hooks (`IVehiclePieceModule`)
- Decouple [VehiclePiecesController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Controllers/VehiclePiecesController.cs) (5,384 LOC) from hard-coded piece collections (`m_sailPieces`, `m_mastPieces`, `m_rudderPieces`, `m_anchorPieces`, `m_dockAnchor`, `m_ladders`, `m_boardingRamps`, etc.):
  - Introduce `IVehiclePieceModule` (attached per vehicle instance via `VehicleModuleRegistry`):
    - `OnPieceAdded(Piece, ZNetView)`
    - `OnPieceRemoved(Piece, ZNetView)`
    - `OnVehicleBoundsRecalculated(Bounds)`
    - `OnVehicleDestroyed()`
  - Move sail/mast/rudder/anchor tracking into `RaftPieceModule`, dock-rope/ladder tracking into `ToolsPieceModule`, water-mask/convex-hull water tracking into `UnderwaterPieceModule`, etc.
- Decouple [VehiclePrefabs.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/VehiclePrefabs.cs) so `CreateBaseVehiclePrefab(variantId)` lives in `vehicle-core`, and `land`, `raft`, and `rails` each compose on top of it instead of `RegisterLandVehiclePrefab()` calling `CreateWaterVehiclePrefab()`.

### 0.4 Extensible `PrefabRegistryController`, Multi-Bundle Loader & Shared Patches
- Refactor [PrefabRegistryController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Prefabs/PrefabRegistryController.cs) to support module registration:
  - `PrefabRegistryController.RegisterModule(IPrefabModule module)` (each module supplies its own `AssetBundle`, `ConfigFile`, and `RegisterPrefabs()` callback).
  - Keep `VehicleHammerTable` registration API in `vehicle-core` so any module can add pieces to the shared hammer table.
- Refactor `LoadValheimVehiclesAssets.cs` to load a named core bundle (`valheim-vehicles-core`) plus per-module bundles (`valheim-vehicles-rails`, `valheim-vehicles-land`, etc.) via `AssetBundleRegistry`.
- Split multi-domain Harmony patches ([Player_Patch.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Patches/Player_Patch.cs), `WearNTear_Patch.cs`, `ZNetScene_Patch.cs`, `Character_Patch.cs`) by exposing lightweight static hook events in `vehicle-core` or moving domain-specific patches into their own Harmony classes.

### 0.5 Unity Prefab & Config/Translation Prep
- **Unity `SharedScripts` serialization (only 3 production prefabs):**
  - `anchor_full_chain.prefab` (`AnchorMechanismController`)
  - `tank_treads.prefab` (`MovingTreadComponent`)
  - `edit_config_toggle_panel.prefab` (`VehicleUISectionItem`)
  - Either attach these 3 components in C# (`AddComponent<T>()`) during prefab registration (recommended—avoids `.asmdef` fragility) or create matching `.asmdef` files in `ValheimRAFT.Unity`.
- **Config migration helper:** Create a reusable `LegacyConfigMigrator` in `src/Shared` that copies existing keys from `BepInEx/config/zolantris.ValheimRAFT.cfg` into each new mod's `<ModGuid>.cfg` on first boot (so users keep their settings without manual edits).
- **Per-module translations (see Section 0.10):** Extract shared localization plumbing (`SafeLocalize`, language-change tracking, health checks) into `Zolantris.ModUtils`, split `ModTranslations` into per-mod `<Mod>Translations` classes as each module is extracted, and partition the existing `Assets/Translations/<Lang>/valheimraft.json` keys into each mod's `Assets/Translations/<Lang>/<mod>.json` (keeping `$valheim_vehicles_*` key names unchanged; `scripts/translations/sync-translations.ts` already auto-discovers `src/*/Assets/Translations`).

---

## 3. Phased Mod Extraction Order (Phases 1 → 6)

Extract one mod at a time, starting with the cleanest boundaries. After each phase: build, add the module's own `src/<Mod>/hexium.json` (alongside `Thunderstore/manifest.json`), verify `.\mod.ps1 hexium <Mod> --dry-run`, run `.\mod.ps1 test` (90%+ changed-file coverage), and smoke-test in-game both **with** and **without** the extracted mod installed.

### Phase 1 — Extract `power-system` (`zolantris.PowerSystem`)
- **Move:** `SharedScripts/PowerSystem*`, `Integrations.PowerSystem*`, `PowerSystemConfig`, power prefabs/assets.
- **Wire:** `PowerSystemPlugin` registers `PowerNetworkService` into `PowerServiceRegistry` on `Awake()`.
- **Verify:** Run Valheim with `power-system` **removed** → swivels, land vehicles, rails, and logistics still operate using `FreeEnergyPowerService`. Run with `power-system` **installed** → real Eitr generation/storage/consumption activates.

### Phase 2 — Extract `rails` (`zolantris.VehicleRails`)
- **Move:** `SharedScripts/RailSystem`, `Integrations/RailSystem`, `RailPrefabs`, `RailConfig`, `RailZdoVars`, `RailMovementProvider`, `RailUIPanel`, rail Unity assets into `valheim-vehicles-rails` bundle.
- **Wire:** Register `RailMovementProvider`, rail prefabs, and `VehicleStationMapTabView` rail tab via `vehicle-core` extension hooks. Soft-bind to `IPowerService` and `ILogisticsBridge`.
- **Tests:** Create `tests/VehicleRails.Tests/` referencing `VehicleRails.csproj`.

### Phase 3 — Extract `logistic-storage` (`zolantris.VehicleLogistics`)
- **Move:** `SharedScripts/Logistics`, `Integrations/Logistics`, `LogisticsPrefabs`, `LogisticsConfig`, `LogisticsZdoVars`, `Logistics_Patches`, logistics Unity assets into `valheim-vehicles-logistics` bundle.
- **Wire:** Expose `ILogisticsBridge` in `src/Shared` (so `rails` and `vehicle-tools` interact with logistics containers optionally without a hard DLL reference).
- **Tests:** Create `tests/VehicleLogistics.Tests/`.

### Phase 4 — Extract `vehicle-tools` (`zolantris.VehicleTools`)
- **Move:** Harness (`HarnessCore`, `HarnessMechanismComponent`, `HarnessFallDamagePatch`), Ropes & Ladders (`RopeAnchorComponent`, `RopeLadderComponent`), Blueprint/Fabrication/Scrap (`SharedScripts/Fabrication`, `VehicleFabricationController`, `VehicleScrapController`), tool prefabs/assets into `valheim-vehicles-tools` bundle.
- **Wire:** Register `ToolsPieceModule` with `vehicle-core` for dock anchors and ladders; register tool prefabs into `vehicle-core`'s `VehicleHammerTable`.
- **Tests:** Create `tests/VehicleTools.Tests/`.

### Phase 5 — Extract `vehicle-underwater` (`zolantris.VehicleUnderwater`)
- **Move:** `WaterZoneController`, `CustomMeshPrefabs` (water masks), `WaterVolume_*`, `GameCamera_WaterPatches`, `Character_WaterPatches`, `Fireplace_WaterPatches`, `SubmarineBallastProvider`, `WaterConfig`, underwater prefabs/shaders.
- **Wire:** Expose `IWaterZoneService` in `vehicle-core` (default no-op implementation when `vehicle-underwater` isn't installed) so `VehicleOnboardController`, `ConvexHullComponent`, and `VehicleHammerInputListener` query underwater state cleanly.
- **Tests:** Create `tests/VehicleUnderwater.Tests/`.

### Phase 6 — Extract `land` (`zolantris.VehicleLand`) & Pivot `ValheimRAFT` (`zolantris.ValheimRAFT`) + `vehicle-core` (`zolantris.VehicleCore`)
- **Promote `ValheimVehicles` → `vehicle-core` (`zolantris.VehicleCore`):** Make `ValheimVehiclesPlugin` a full `[BepInPlugin]` owning core setup, `VehicleHammerTable`, `VehicleStation`, `VehicleSnapshots`, and the core AssetBundle (`valheim-vehicles-core`).
- **Extract `land` (`zolantris.VehicleLand`):** Move `VehicleLandMovementController`, `MovingTreadComponent`, `LandMovementProvider`, land prefabs, tread/wheel assets, and `LandConfig`.
- **Pivot `ValheimRAFT` (`zolantris.ValheimRAFT`):** Move `RaftMovementProvider`, `RaftPieceModule`, `ShipHullPrefabRegistry`, `SailPrefabs`, `ShipRudderPrefabs`, `SteeringWheelComponent`, `AnchorMechanismController`, boarding ramps, and raft-specific configs into `src/ValheimRAFT`, declaring `[BepInDependency("zolantris.VehicleCore")]`.
- **Tests:** `tests/VehicleCore.Tests/`, `tests/VehicleLand.Tests/`, `tests/ValheimRAFT.Tests/`.

---

## 4. Unity AssetBundle Split Strategy

To prevent duplicating shared textures, shaders, and materials across 8 bundles (which would balloon total download size):

1. **`valheim-vehicles-core` + `valheim-vehicles-shaders`** (shipped with `vehicle-core`):
   - Shared shaders, shared wood/iron/rope/canvas materials & textures, common GUI prefabs, shared sounds, vehicle station & hammer assets.
2. **Per-module bundles** (`valheim-vehicles-power`, `-rails`, `-logistics`, `-tools`, `-underwater`, `-land`, `-raft`, `-cannons`):
   - Contain **only** prefabs, meshes, and unique textures/materials for that module.
   - Build via **AssetBundle Browser** (`com.unity.assetbundlebrowser` / `BuildPipeline.BuildAssetBundles`, **not** `FastAssetBundleBuilder`/SBP).
   - Automate `.meta` `assetBundleName` assignment from the C# prefab registries and dependency graph: any asset (texture, material, mesh, shader) referenced by 2+ module bundles is automatically labeled `valheim-vehicles-core` (or `valheim-vehicles-shaders`) so `BuildPipeline.BuildAssetBundles` deduplicates cross-bundle references cleanly with zero duplicate warnings in AssetBundle Browser. Single-module dependencies remain unlabeled and are pulled implicitly into their owning module bundle.
   - Optionally trigger the same `BuildPipeline.BuildAssetBundles` pass via Unity `-batchmode -nographics -quit -executeMethod` when Unity Editor is closed.
3. **Runtime loading order:** `vehicle-core` loads `valheim-vehicles-shaders` and `valheim-vehicles-core` in `Awake()` before any dependent mod loads its own bundle (guaranteed by `[BepInDependency("zolantris.VehicleCore")]`).

---

## 5. Prefab Identity, Jötunn `SourceMod` Risks, & v6 → v7 Preservation Stubs

### Why Moving Registration Across Plugins Can Break Matching
Even though Valheim's `ZNetScene.m_namedPrefabs` hashes `prefab.name.GetStableHashCode()`, moving prefab registration from `ValheimRAFT` to a new plugin has several real failure modes we must guard against:
1. **Jötunn `BepInExUtils.GetSourceModMetadata()`:** Jötunn tags every `CustomPrefab`, `CustomPiece`, `CustomItem`, and `CustomRPC` with `SourceMod` by resolving the calling assembly's `[BepInPlugin]`. (This is why registering from `ValheimVehicles` while `[BepInPlugin]` was commented out failed to match cleanly.)
2. **Jötunn `CustomRPC` & Localization Scoping:** `NetworkManager.AddRPC` scopes RPC names using `SourceMod.GUID`, and `PrefabRegistryController` scopes snapshots/config keys by `_modGuid`.
3. **Prefab Renames & Missing Split Modules:** Any prefab renamed for its new package (e.g., `ValheimVehicles_PowerPylon` → `PowerSystem_Pylon`) gets a new hash, and any v6 player who upgrades `ValheimRAFT` without installing a newly split module (`power-system`, `rails`, `land`, `logistic-storage`, `vehicle-tools`, `submarines`) will have missing hashes in `ZNetScene`.

> [!NOTE]
> **Live v6 Save Verification (Pre-Phase 1 Probe Removed):** The standalone throwaway `MigrationProbe` scaffold was removed as obsolete once all real modular plugins were extracted. Run live in-game v6 save verification directly against the actual modular builds (Full suite, Lite-only install to verify preservation stubs, and standalone `PowerSystem`).

### Two-Layer Migration & Stub Architecture (Lives in `vehicle-core`, NOT `ValheimRAFT`)

Keeping the migration/stub catalog in `vehicle-core` (not `ValheimRAFT`) means `ValheimRAFT` / WaterVehicle is **never** forced into a player's modset just to preserve legacy pointers.

`vehicle-core` maintains a lightweight **Legacy Prefab Catalog** of all v6 prefabs that moved out of `ValheimRAFT`:
```csharp
public readonly record struct LegacyPrefabEntry(
  string LegacyPrefabName,
  string TargetPrefabName,      // same as LegacyPrefabName if not renamed
  string TargetModGuid,         // e.g. "zolantris.PowerSystem"
  string TargetPackageName      // e.g. "zolantris-PowerSystem"
);
```

At `ZNetScene.Awake` (postfix, **after** all installed mods have registered their real prefabs with Jötunn):

1. **Case A — Target Module IS Installed (`ZNetScene` has `TargetPrefabName`):**
   - If `LegacyPrefabName != TargetPrefabName` (or if any legacy hash differs from the registered target hash), register `PrefabRegistryController.AddPrefabAlias(LegacyPrefabName, TargetPrefabName)`.
   - Extend [ZDO_Patch.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Patches/ZDO_Patch.cs) + a one-pass sweep on `ZDOMan.Load` (with an empty-map fast-path and `zdo.IsOwner()` guard) to rewrite `zdo.SetPrefab(newHash)` so worlds permanently auto-migrate to the new pointer on load.
   - **No stub is registered.**

2. **Case B — Target Module is NOT Installed (`ZNetScene` has neither `LegacyPrefabName` nor `TargetPrefabName`):**
   - Register a **non-destructive Preservation Stub Prefab** under `LegacyPrefabName` (registered with `ZNetScene`, **not** added to any Hammer/PieceTable):
     - **`ZNetView` (`m_persistent = true`):** Keeps the ZDO alive and preserves all existing ZDO keys, position, rotation, inventory, and `MBParentId` untouched in the world `.db`.
     - **`LegacyMovedPrefabStubComponent`:** Indestructible (no `WearNTear` decay/damage, non-colliding or minimal placeholder visual), safely attaches to a parent vehicle if `MBParentId != 0` without affecting physics/hull bounds, and displays hover text: `"[Missing Mod: <TargetPackageName>] Piece preserved — install to restore"`.
     - **Throttled Warning:** Logs a single clear warning per missing module per session (and optional admin/local chat notice) listing how many saved pieces were preserved and which Thunderstore mod to install.
   - **Zero-loss recovery:** As soon as the player installs the missing mod and reloads, the real prefab claims the hash (or auto-migrates via Case A), the stub is skipped, and every piece restores with full ZDO state intact.

> [!TIP]
> For standalone `power-system` installations **without** `vehicle-core`, `power-system` itself can also register its own `LegacyPrefabName → TargetPrefabName` aliases so a player who removes `ValheimRAFT` entirely and keeps only `power-system` still gets automatic ZDO migration.

---

## 6. Build, Test, & Save-Safety Checklist

- **Save Compatibility:**
  - Keep all existing `ValheimVehicles_*` prefab names and `*ZdoVars` keys **100% identical**.
  - Keep `LegacyZdoKeyMapper` in `vehicle-core` (with an API for modules to register legacy key aliases if needed).
- **Testing & Coverage Gate (`tests/test-coverage.json`):**
  - Every new `.csproj` gets a corresponding `tests/<ModName>.Tests/` project inheriting `tests/Directory.Build.props`.
  - Keep pure logic in plain C# classes so every phase maintains the **90% minimum / 95%+ target** changed-file coverage gate via `.\mod.ps1 test -CoverageDetails`.
- **`mod.ps1`, Thunderstore, & Hexium.gg Packaging:**
  - Define the package dependency graph in [build/packages.json](file:///c:/Users/fre/dev/repos/ValheimMods/build/packages.json) (each publishable mod having its own `Thunderstore/manifest.json`, `src/<Mod>/hexium.json`, and shared `build/valheimvehicles_common.props`).
  - Use `.\mod.ps1 release-suite` ([release-suite.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/release-suite.ps1)) for `-ChangedOnly` incremental releases and `-All -Bump major` coordinated releases, producing **one** umbrella GitHub Release + `release-manifest.json` that both [publish-thunderstore.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-thunderstore.yml) and [publish-hexium.yml](file:///c:/Users/fre/dev/repos/ValheimMods/.github/workflows/publish-hexium.yml) publish in dependency order.
  - Enforce release-time public API snapshot diffing ([check-public-api.mjs](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/check-public-api.mjs), zero `PublicAPI.*.txt` in git) + major-only `<AssemblyVersion>` + contract tests ([PublicApiSurfaceContractTests.cs](file:///c:/Users/fre/dev/repos/ValheimMods/tests/ValheimVehicles.Tests/Shared/PublicApiSurfaceContractTests.cs)) on `ModUtils`, `ConvexHullLib`, and `VehicleCore`.
- **Verification Matrix per Phase:**
  - `.\mod.ps1 test` passes with zero failures.
  - `.\mod.ps1 hexium <Mod> --dry-run` succeeds for the extracted module, and Hexium publish script tests ([test-publish-hexium.ps1](file:///c:/Users/fre/dev/repos/ValheimMods/scripts/tests/test-publish-hexium.ps1) + suite publisher tests once added) pass.
  - Dedicated server + client boot with **all 8 mods** installed (existing save loads cleanly, zero missing prefabs/ZDO errors).
  - Boot with **only `vehicle-core` + `ValheimRAFT`** (no `power-system`, `rails`, `land`, `logistics`, `tools`, `underwater`) — zero `NullReferenceException`s, free-energy fallback active.
