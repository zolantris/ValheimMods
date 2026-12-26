# Vehicle Edge Grab & Convex-Hull Climbing — Technical Specification & Implementation Plan

## Goal

Add universal **Vehicle Edge Grab & Perimeter Climbing** in `VehicleCore` so swimming players can look at the outer edge of **any vehicle** (`Water`, `Land`, `Air`, `Sub`, `Rail`), press **`E` / `Use`** (shown only while swimming when no other interaction handler is hit by the raycast), climb upward and traverse 360° around the entire vehicle in any direction they want to go, and smoothly mantle/vault onto the deck at the top — using the vehicle's **convex hull collider(s)** (`ConvexHullComponent.convexHullMeshColliders`) to guarantee the player stays on the vehicle's true outer edge.

> **Source Plan**: [add-vehicle-edge-grab.md](./add-vehicle-edge-grab.md)

---

## Architecture Overview

Following the repository's `VehicleCore` / `SharedScripts` boundaries, all pure surface-projection, tangent-frame movement, top-edge vault detection, multiplayer animation sync codecs, state-machine, and procedural limb-IK math live in pure **C# 9.0** (`SharedScripts/EdgeClimb/`, block-scoped namespaces), while Unity/Valheim runtime components, convex-hull physics sampling, `ZSyncTransform`/`ZSyncAnimation` + RPC state sync, and Harmony patches live in `src/VehicleCore/`.

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/EdgeClimb/)"]
        Models["EdgeClimbModels & State"]
        SurfaceCore["EdgeClimbSurfaceCore"]
        MoveCore["EdgeClimbMovementCore"]
        VaultCore["EdgeClimbVaultCore"]
        SyncCore["EdgeClimbSyncCore"]
        IKCore["EdgeClimbIKCore"]
    end

    subgraph Runtime["VehicleCore Runtime (src/VehicleCore/)"]
        Config["EdgeClimbConfig (ServerSync)"]
        Sampler["ConvexHullSurfaceSampler"]
        HoverTarget["VehicleEdgeGrabHoverTarget (Hoverable, Interactable)"]
        ClimbComp["VehicleEdgeClimbComponent (IAnimatorHandler + RPC)"]
        Patches["ValheimVehicles.Patches/EdgeClimb_Patches"]
    end

    subgraph Existing["Existing VehicleCore Infrastructure"]
        Hull["ConvexHullComponent (convexHullMeshColliders)"]
        Onboard["VehicleOnboardController"]
        AnimPatch["CharacterAnimEvent_Patch (OnAnimatorIK)"]
        PlayerPatch["Player_Patch (FindHoverObject / AttachStop / SetControls)"]
        ZSync["ZSyncTransform & ZSyncAnimation (m_zanim)"]
    end

    Config --> ClimbComp
    Hull --> Sampler
    Sampler --> SurfaceCore
    PlayerPatch -->|"Fallback when swimming & no Interactable"| HoverTarget
    HoverTarget -->|"E / Use Interact"| ClimbComp
    Patches --> ClimbComp
    ClimbComp --> Sampler
    ClimbComp --> MoveCore
    ClimbComp --> VaultCore
    ClimbComp --> SyncCore
    ClimbComp --> IKCore
    ClimbComp --> ZSync
    AnimPatch -->|"IAnimatorHandler (Local + Remote)"| ClimbComp
    PlayerPatch --> ClimbComp
    ClimbComp -->|"On Mantle / Board"| Onboard
```

### Key Design Decisions

1. **Lives in `VehicleCore` (Zero Add-On Dependencies)**:
   - Edge climb must work on **all vehicles** regardless of whether satellite mods (`VehicleTools`, `PowerSystem`, etc.) are installed.
   - Pure C# 9.0 math lives under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/EdgeClimb/` (automatically compiled into `VehicleCore.csproj` and Unity-compatible with `-langversion:9.0` and block-scoped namespaces).
   - Runtime components, configs, and dedicated patches live under `src/VehicleCore/`.
2. **Convex Hull as the True-Edge Authoritative Surface**:
   - Every vehicle variant (`Water`, `Land`, `Air`, `Sub`, `Rail`, `All`) builds convex hull `MeshCollider` clusters via `VehiclePiecesController.convexHullComponent` (`ConvexHullAPI.convexHullMeshColliders`, `convex = true`, `LayerHelpers.CustomRaftLayer`).
   - Individual build pieces have recessed planks, trim, decorative gaps, stairs, and concave interior pockets that snag a player. Projecting onto the convex hull via `MeshCollider.ClosestPoint` + outward normal raycasting guarantees the player always clings to the **true outer perimeter** of the vehicle.
   - Note that `convexHullMeshColliders` sets `excludeLayers = LayerHelpers.BlockingColliderExcludeLayers` (which excludes `character` so hulls don't physically push characters away), while `MeshCollider.ClosestPoint` and `MeshCollider.Raycast` remain directly queryable against every `MeshCollider` in `convexHullMeshColliders` with zero false hits on unrelated world geometry.
3. **Zero-Jitter Vehicle-Local Attachment (`Player.AttachStart`)**:
   - Reuses Valheim's native `Player.AttachStart(attachPoint, ...)` mechanism (matching `RopeLadderComponent`), where `attachPoint` is a lightweight per-player `Transform` parented to the vehicle's `convexHullComponent.parentTransform` (the movement/physics body transform).
   - Because the climb pose is tracked in **vehicle-local coordinates**, sailing, pitching, rolling, driving, flying, or riding rails carries the climbing player smoothly with zero jitter and automatic multiplayer position sync via `ZSyncTransform`.
4. **Reuse Existing IK & Onboard Infrastructure (No Duplication)**:
   - Implements `IAnimatorHandler` (`ValheimVehicles.Interfaces`) so `CharacterAnimEvent_Patch.OnAnimatorIK` automatically drives procedural 4-limb climbing IK without duplicating animator hooks.
   - Calls `VehicleOnboardController.AddPlayerToLocalShip(player)` on top-edge mantle completion so camera collision exclusion, zoom overrides, and vehicle parenting engage immediately.
   - Uses `WaterZoneUtils.RestoreColliderCollisionsAfterDetach(player)` on detach (already wired in `Player_Patch.AttachStop`).
5. **Raycast Fallback Priority (`E` / `Use`, Swimming-Only)**:
   - Integrates directly at the end of `Player_Patch.FindHoverObject` as a lowest-priority fallback:
     - **Only active when `player.IsSwimming()` is `true`**.
     - **Only shown when no further raycast interaction handler exists** (if the raycast resolves to any `Interactable` or `Hoverable` such as a `RopeLadderComponent`, `SteeringWheelComponent`, door, hatch, lever, or container, that handler always wins).
     - Exposes a lightweight `VehicleEdgeGrabHoverTarget` (`Hoverable, Interactable`) so Valheim's native HUD displays `[<Use>] Grab Vehicle Edge` (`$KEY_Use`, respecting keyboard rebinds and gamepad `JoyUse`) and pressing **`E` / `Use`** triggers `Interact(...)` cleanly.
6. **Zero Per-Frame GC Allocations & Defensive Unity Checks**:
   - All hot-path queries (`Update`, `FixedUpdate`, `SetControls`) use pre-allocated arrays/lists (`RaycastHit[]`, `List<MeshCollider>`), `for` loops (no LINQ), `sqrMagnitude` distance culling, and explicit Unity fake-null checks (`obj != null` / `obj == null`, never `?.` or `??` on `UnityEngine.Object`).

---

## Core Design

### 1. Convex Hull Surface Detection & Multi-Cluster True-Edge Sampling

Vehicles can have **one or multiple** convex hull `MeshCollider`s in `convexHullComponent.convexHullMeshColliders` (e.g., long ships, catamarans, multi-car rail builds, or land vehicles with `LandMovementController.CollectTreadConvexHullColliders`).

- **Candidate Vehicle Culling (`ConvexHullSurfaceSampler`)**:
  - Iterate `VehicleManager.VehicleInstances` (using an index `for` loop, zero allocation).
  - Skip vehicles that are null, destroyed, uninitialized (`PiecesController == null || PiecesController.convexHullComponent == null`), actively fabricating/scrapping, or whose inflated `GetConvexHullBounds(isRelative: false)` is outside `EdgeGrabDetectDistance + 2f`.
  - Optional speed guard: skip vehicles whose relative velocity vs. the player exceeds `MaxRelativeGrabSpeed` (when `MaxRelativeGrabSpeed > 0f`).
- **Multi-Hull Closest-Point & Outward-Normal Query**:
  - For each active `MeshCollider` in `convexHullComponent.convexHullMeshColliders` (checking `collider != null && collider.enabled && collider.sharedMesh != null`):
    1. Compute `closestWorld = collider.ClosestPoint(queryWorldPos)`.
    2. Compute `delta = queryWorldPos - closestWorld` and `distSqr = delta.sqrMagnitude`.
    3. Keep the collider with the smallest `distSqr`.
  - **Accurate Face Normal Extraction (`ResolveSurfaceNormal`)**:
    - When `queryWorldPos` is strictly outside the hull (`distSqr > 1e-5f`), cast a short `collider.Raycast` from `queryWorldPos` toward `closestWorld` (extending slightly past `closestWorld` by `0.25f`) to obtain the exact outward triangle `hit.normal`.
    - If the player is nearly touching or slightly inside the hull (`distSqr <= 1e-5f`), probe inward from `closestWorld + fallbackOutwardDir * 0.5f` back toward `closestWorld` via `collider.Raycast` to recover the exact outward face normal; fall back to normalized `(closestWorld - collider.bounds.center)` if degenerate.
  - Convert `(closestWorld, worldNormal)` into **vehicle-local space** (`localPoint`, `localNormal`) relative to `hullParentTransform` (`convexHullComponent.parentTransform`).
- **Surface Climbability Filter (`EdgeClimbSurfaceCore.IsClimbableNormal`)**:
  - Compute `upDot = Vector3.Dot(localNormal, Vector3.up)`.
  - **Climbable side wall / flared hull**: `upDot` within `[MinClimbableNormalUpDot, MaxClimbableNormalUpDot]` (default `[-0.45f, 0.55f]`, allowing steep overhangs up to ~27° and sloped bows/flared hulls up to ~57°).
  - **Top deck face**: `upDot > MaxClimbableNormalUpDot` → triggers top-edge mantle/vault evaluation (see §4).
  - **Underside / keel**: `upDot < MinClimbableNormalUpDot` → rejected for initial grab and prevents climbing underneath the keel of a hull.

---

### 2. Entry Triggers, Swimming-Only Raycast Fallback & `E` / `Use` Interaction

Edge grab is initiated exclusively via **`E` / `Use`** when the player is **swimming** and raycasting into a vehicle with no higher-priority interaction handler beneath/on the raycast.

- **Eligible Entry States (`EdgeClimbSurfaceCore.CanInitiateGrab`)**:
  - **Swimming Required**: `player.IsSwimming()` must be `true`. (Players standing on land or on deck do not see the edge-grab prompt.)
  - **Raycast Into Vehicle**: The camera raycast in `Player_Patch.FindHoverObject` (within `EdgeGrabDetectDistance`, default `2.5f` m, or `player.m_maxInteractDistance`) hits either a vehicle piece (`VehiclePiecesController`) or a vehicle convex hull (`ConvexHullComponent`), **and** the player is within reach of a climbable convex-hull surface point on that vehicle.
  - **Lowest-Priority Interaction Handler**:
    - Normal `FindHoverObject` resolution runs first across all sorted raycast hits.
    - If **any** hit resolves to an `Interactable` or `Hoverable` (e.g., `RopeLadderComponent`, `SteeringWheelComponent`, door, hatch, lever, container, recall beacon, or character/creature interaction), **edge grab is suppressed** so the underlying interaction handler always wins.
    - Only when no `Interactable` / `Hoverable` handler matched along the raycast does `FindHoverObject` fall back to `VehicleEdgeGrabHoverTarget`.
  - **Disqualifiers**:
    - Player is dead, already attached (`player.IsAttached()`), sitting, dodging, or currently inside a UI panel blocking game input.
    - Grab cooldown (`RegrabCooldownSeconds`, default `0.45f`) has not elapsed since the player last detached (prevents accidental instant re-grab right after letting go).
    - Vehicle relative speed exceeds `MaxRelativeGrabSpeed` (when `MaxRelativeGrabSpeed > 0f`).
- **Native `Hoverable` + `Interactable` Integration (`VehicleEdgeGrabHoverTarget`)**:
  - `GetHoverName()` returns the localized vehicle edge label (e.g., `$valheim_vehicles_edge_climb_hover_name` → `"Vehicle Edge"`).
  - `GetHoverText()` returns the native Valheim `$KEY_Use` prompt (`"[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_edge_climb_prompt_grab"`), automatically reflecting keyboard rebinds and gamepad `JoyUse`.
  - `Interact(Humanoid user, bool hold, bool alt)`:
    - Re-validates `player.IsSwimming()`, grab range, and climbable convex-hull sample at the raycasted vehicle.
    - Calls `VehicleEdgeClimbComponent.TryStartClimb(player, targetVehicle, initialSample)`.
  - While actively climbing, subtle localized control hints (`$valheim_vehicles_edge_climb_prompt_controls`: Climb / Shimmy / Sprint / Drop) can be shown via `Hud.UpdateCrosshair` when `ShowEdgeClimbHints` is `true`.

---

### 3. 360° Free-Directional Perimeter Climbing

Supports the requirement: *"Edge climb should support climbing around entire vehicle in direction player wants to go. Convexhull would be used to ensure the player is on the true edge."*

- **Input Mapping (`EdgeClimbMovementCore`)**:
  - Intercepted cleanly in `Player.SetControls` (via `EdgeClimb_Patches` when `VehicleEdgeClimbComponent.IsClimbing(player)` is `true`):
    - `movedir.z` (Forward / Back): climb **up** (`+`) or **down** (`-`) along the hull surface.
    - `movedir.x` (Right / Left): shimmy/traverse **right** (`+`) or **left** (`-`) around the vehicle perimeter.
    - Diagonal input (`W+D`, `W+A`, `S+D`, `S+A`, or analog gamepad stick) blends smoothly in any 360° direction on the hull tangent plane, normalized so diagonal climbing does not exceed max speed.
  - **Camera-Relative vs. Hull-Relative Direction**:
    - Compute the hull's local orthonormal tangent basis at `(localPoint, localNormal)`:
      - `upTangent = Vector3.ProjectOnPlane(Vector3.up, localNormal).normalized` (handles vertical walls and sloped/flared bows seamlessly).
      - `rightTangent = Vector3.Cross(localNormal, upTangent).normalized` (points to the player's right when facing into the hull `-localNormal`).
    - When the player is looking roughly toward the hull (normal case), `movedir.x` maps directly to `rightTangent` and `movedir.z` maps to `upTangent`.
    - Optional camera-aligned horizontal assist (`UseCameraAlignedTraversal`, default `true`): if the player orbits the camera around the side/back of the character while looking along the hull, project the camera's desired horizontal direction onto `rightTangent` so pressing Left/Right always moves in the intuitive screen direction around the entire vehicle!
- **Corner Wrapping & Multi-Hull Seam Transitions**:
  - Each physics/update step computes:
    - `stepDist = speed * dt` (with `ClimbSpeed` default `2.2f` m/s, `HorizontalClimbSpeed` default `2.0f` m/s, multiplied by `ClimbRunSpeedMultiplier` default `1.5f` when holding Run/Sprint).
    - `candidateLocal = localPoint + (rightTangent * inputX + upTangent * inputZ) * stepDist`.
  - Re-project `candidateLocal` (transformed to world space) through `ConvexHullSurfaceSampler.SampleNearestSurface(...)` across **all** `convexHullMeshColliders` on the vehicle.
  - **Sharp Corner Handling**:
    - When wrapping around a 90° bow/stern/transom corner, the candidate point overshoots the current face slightly into free air; `MeshCollider.ClosestPoint` snaps it cleanly onto the adjacent convex-hull face, and `ResolveSurfaceNormal` returns the new face's outward normal `localNormalNew`.
    - To avoid stalling on sharp creases, if the projected travel distance is less than `35%` of `stepDist` while `inputX != 0`, perform a **corner-wrap probe** stepped slightly inward (`candidateLocal - localNormal * cornerWrapInset`, e.g. `0.35m`) and re-sample `ClosestPoint` so the player wraps smoothly around acute prows and 90° stern corners without ever getting stuck!
  - **Smooth Pose & Facing**:
    - Smoothly slerp the player's `attachPoint.localRotation` toward `Quaternion.LookRotation(-localNormalNew, Vector3.up)` at `FacingTurnSpeedDegPerSec` (default `540°/s`) so corner transitions look fluid rather than snapping abruptly.
    - Position `attachPoint.localPosition = localPointNew + localNormalNew * PlayerHullStandOff` (default `0.38f` m) so the character's torso/arms sit cleanly on the outside of the hull without clipping into planks.
  - **Obstacle / Piece Clearance Check**:
    - Before committing `localPointNew`, run a lightweight non-alloc `Physics.CheckCapsule` at the player's new stand-off position against `LayerHelpers.GroundLayers` (excluding the player's own collider and the convex hull trigger) so the player cannot shimmy *through* protruding exterior beams, docked stations, or terrain cliffs — sliding smoothly along the unobstructed axis instead.

---

### 4. Top-Edge Detection & Automatic Deck Mantle / Vault

When the player climbs to the top edge (gunwale/roof) of any vehicle, they should seamlessly climb onto the deck rather than getting stuck on the rim or falling back into the water.

- **Top-Edge Detection (`EdgeClimbVaultCore.EvaluateTopEdge`)**:
  - Triggered when the player is pressing **Up (`movedir.z > 0.1f`)** or **Jump** while climbing, and **either**:
    1. **Normal Crest**: The newly sampled convex-hull normal tilts upward (`Vector3.Dot(localNormalNew, Vector3.up) > MaxClimbableNormalUpDot`, default `0.55f`), indicating the player has reached the top face of the hull; **OR**
    2. **Height Crest**: The player's chest height (`localPoint.y + PlayerChestOffset`) reaches within `TopEdgeCrestMargin` (default `0.45f` m) of the local hull bounds top at that perimeter XZ coordinate, and upward projection stops gaining height.
- **Safe Deck Landing & Headroom Verification**:
  1. Compute a candidate landing probe point inward from the hull edge and above the crest:
     - `inwardDir = Vector3.ProjectOnPlane(-localNormal, Vector3.up).normalized`
     - `probeOrigin = worldPoint + inwardDir * VaultInwardOffset + vehicleUp * VaultProbeHeight` (defaults: `0.85f` m inward, `1.4f` m up).
  2. Cast a non-alloc downward ray (`Physics.RaycastNonAlloc`) from `probeOrigin` along `-vehicleUp` for `VaultProbeHeight + 1.5f` against `LayerHelpers.PieceAndCustomVehicleMask` (ignoring player collider and triggers) to find the exact walkable deck surface `deckHitPoint`.
  3. Verify **headroom clearance** with `Physics.CheckCapsule` at `deckHitPoint` (`radius = 0.35f`, `height = 1.75f`) so the player does **not** vault into a solid wall, closed cabin ceiling, or overhanging roof.
     - If blocked at `0.85f` inward, retry once at a tighter rim offset (`0.45f` inward); if still blocked (e.g., player climbed up to an enclosed overhang/roof), remain clamped at the edge so the player can shimmy sideways around the vehicle to an open deck section!
- **Smooth Mantle Interpolation (`EdgeClimbState.Vaulting`)**:
  - Interpolate `attachPoint.localPosition` over `VaultDurationSeconds` (default `0.30f` s) along a gentle two-segment arc (rise vertically to clear the gunwale lip, then step inward onto `deckLocalPos`), preventing the player from clipping through railings or slipping back off the edge.
  - On completion:
    1. Set `player.transform.position` to the resolved world deck point (with vehicle velocity preserved).
    2. Call `player.AttachStop()`.
    3. Call `vehiclePiecesController.OnboardController?.AddPlayerToLocalShip(player)` so the player is immediately registered onboard.
    4. Trigger a subtle footstep/land SFX and start `RegrabCooldownSeconds`.

---

### 5. Detach, Water/Bottom Release & Safety Cancellation (Zero Stamina Cost)

- **No Stamina Required**:
  - Edge grabbing, climbing, hanging, sprinting along the hull, and mantling onto the deck consume **zero stamina**, keeping boarding smooth and reliable even after a long swim.
- **Intentional Detach**:
  - **Jump-Off**: Pressing **Jump** while holding **Back** (`movedir.z < -0.1f`) or while **not** at the top edge detaches and applies a gentle push-off velocity along `worldNormal * JumpOffHorizontalSpeed + Vector3.up * JumpOffVerticalSpeed` (defaults `2.5f` m/s outward, `3.0f` m/s up) so the player cleanly kicks off into water or onto land.
  - **Drop / Release**: Pressing **Crouch**, **Block**, **Dodge**, or **Interact** (when not hovering an interactable) detaches cleanly in place.
  - **Bottom Edge / Water Submersion**: Climbing downward (`movedir.z < -0.1f`) past the bottom of the convex hull (`localPoint.y <= hullMinY + 0.15f`) or below `waterLevel - SubmergeReleaseDepth` (default `0.6f` m, unless `WaterZoneServiceRegistry.Current.IsUnderwaterAccessEnabled` is active for submarine hulls) smoothly releases the player back into swimming or onto ground.
- **Safety & Edge-Case Cancellation**:
  - **Incoming Damage**: When `CancelClimbOnDamage` is `true` (default `true`), taking damage exceeding `CancelDamageThreshold` (default `5f`) cancels the climb cleanly.
  - **Convex Hull Rebuild Mid-Climb**: If pieces are added/removed on the vehicle and `convexHullComponent` regenerates its meshes mid-climb, `VehicleEdgeClimbComponent` detects that the tracked `MeshCollider` is null/disabled or re-samples onto the refreshed hull; if the vehicle has no valid hull colliders left (or distance jumps `> 3.0f`), it detaches safely.
  - **Vehicle Destroyed / Unloaded / Player Death / Logout**: Automatically invokes `StopClimb(player)` via `OnDisable`/`OnDestroy` and `Player_Patch.AttachStop` / `ReleasePlayerVehicleControl`, broadcasts the `Idle` state RPC, zeroes all IK weights, and restores collider collisions.

---

### 6. Character Animation, Procedural 4-Limb IK & Multiplayer Sync (`ZSyncTransform` / `ZSyncAnimation` / RPC)

Matches and extends `RopeLadderComponent`'s animation pipeline so **both the local player and remote multiplayer peers** see smooth, lifelike climbing and vaulting movement around the hull.

- **Base Character Animation (`ZSyncAnimation` / `player.m_zanim`)**:
  - On `TryStartClimb`, attaches via `player.AttachStart(attachPoint, null, true, false, false, "Movement", Vector3.zero)` (matching `RopeLadderComponent`) and updates `player.m_zanim` (`ZSyncAnimation`):
    - Clears swimming animation (`inWater = false`) so the character transitions immediately out of the swim stroke.
    - Drives `forward_speed` and `sideway_speed` smoothly from the player's climb/shimmy velocity so the character's torso, shoulders, and hips subtly lean and move in the climb direction.
- **Procedural 4-Limb Climbing IK (`EdgeClimbIKCore` + `IAnimatorHandler`)**:
  - Reuses `IAnimatorHandler` + `CharacterAnimEvent_Patch.OnAnimatorIK` (`CharacterAnimEvent_Patch.m_animatedHumanoids`).
  - Tracks accumulated 2D travel distance `travelAccumulator` across both vertical (`upTangent`) and horizontal (`rightTangent`) movement (so limbs animate realistically whether climbing straight up, descending, or shimmying sideways around the bow/stern!).
  - Alternates left/right limb pairs every `IKStrideDistance` (default `0.45f` m) with smooth `SmoothStep` interpolation between previous and target holds.
  - Places `LeftHand`, `RightHand`, `LeftFoot`, `RightFoot` in the hull tangent plane at `localPoint` (offset laterally by `±0.28f` along `rightTangent`, vertically by `+1.35f` / `+0.25f` along `upTangent`, and inset to the hull surface along `-localNormal`).
  - During `EdgeClimbState.Vaulting`, smoothly blends hand IK onto the top gunwale lip while fading foot IK weight to `0` for a clean pull-up look.
  - On `AttachStop`, resets all 4 `AvatarIKGoal` position and rotation weights to `0` and unregisters from `CharacterAnimEvent_Patch.m_animatedHumanoids`.
- **Networked Climb Animation & Movement Simulation (`ZSyncTransform` + `RPC_EdgeClimb_SyncState`)**:
  - **Transform Sync (`ZSyncTransform`)**: `Player.AttachStart` + `ZSyncTransform` (with `ZSyncTransform_VehiclePatches`) continuously synchronizes the climbing player's world/vehicle-relative position and hull-facing rotation across clients.
  - **Animation State RPC (`RPC_EdgeClimb_SyncState` on `player.m_nview`)**:
    - Guarded by `m_nview != null && m_nview.IsValid() && m_nview.IsOwner()` on send; managed by pure C# `EdgeClimbSyncCore` (delta/throttle gate so it fires immediately on state changes `Idle`/`Climbing`/`Vaulting`, on input direction changes, and at a throttled ~10 Hz heartbeat while actively moving — zero network spam while hanging still!).
    - Payload (`ZPackage` via `EdgeClimbSyncCore`):
      - `state` (`byte`: `Idle`, `Climbing`, `Vaulting`)
      - `vehiclePersistentId` (`int`)
      - `localPoint` (`Vector3`) & `localNormal` (`Vector3`)
      - `moveInput` (`Vector2`: horizontal shimmy + vertical climb)
      - `isSprinting` (`bool`)
    - **Remote Client Simulation**:
      - On non-owner peers (`!m_nview.IsOwner()`), receiving `RPC_EdgeClimb_SyncState` resolves the target `VehicleManager` via `ZdoWatchController`, registers the remote player's `VehicleEdgeClimbComponent` in `CharacterAnimEvent_Patch.m_animatedHumanoids`, and **locally simulates** the player's hull-tangent motion, `m_zanim` movement blend, and 4-limb `EdgeClimbIKCore` stride between RPC updates!
      - On `Idle` receipt, remote player disconnect, vehicle unload, or stale-packet timeout (`RemoteSyncTimeoutSeconds`, default `3.0f` s), remote clients cleanly stop simulation, unregister `IAnimatorHandler`, and zero all IK weights.

---

### 7. Configuration & Balance (`EdgeClimbConfig.cs`)

Create `src/VehicleCore/ValheimVehicles.BepInExConfig/EdgeClimbConfig.cs` extending `BepInExBaseConfig<EdgeClimbConfig>` and **bind it in `src/VehicleCore/ValheimVehiclesPlugin.cs`** (`EdgeClimbConfig.BindConfig(Config, ModConfigSync)`):

| Config Key | Type | Default | Sync | Description |
|---|---|---|---|---|
| `EnableVehicleEdgeClimb` | `bool` | `true` | ServerSync | Master toggle for vehicle convex-hull edge grab & climbing |
| `EdgeGrabDetectDistance` | `float` | `2.5f` | ServerSync | Maximum raycast / grab distance (meters) from a vehicle edge while swimming |
| `ClimbVerticalSpeed` | `float` | `2.2f` | ServerSync | Base upward/downward climb speed (m/s) |
| `ClimbHorizontalSpeed` | `float` | `2.0f` | ServerSync | Base sideways shimmy speed around the vehicle perimeter (m/s) |
| `ClimbRunSpeedMultiplier` | `float` | `1.5f` | ServerSync | Speed multiplier when holding Run/Sprint while climbing |
| `CancelClimbOnDamage` | `bool` | `true` | ServerSync | Cancel edge climb if player takes damage |
| `MaxRelativeGrabSpeed` | `float` | `12.0f` | ServerSync | Max relative vehicle speed (m/s) allowing an edge grab (`<= 0` = unlimited) |
| `UseCameraAlignedTraversal` | `bool` | `true` | Client | Align horizontal left/right climb direction with camera facing |
| `ShowEdgeClimbHints` | `bool` | `true` | Client | Show climbing control hints on HUD while actively climbing |

---

### 8. Multiplayer, Performance & Unity Safety

- **Multiplayer Ownership & Animation Sync**:
  - `VehicleEdgeClimbComponent` attaches to every `Player` (skipping dedicated servers for local input/HUD).
  - The local owner (`player == Player.m_localPlayer && m_nview.IsOwner()`) drives input, hull projection, `ZSyncTransform` / `ZSyncAnimation` updates, and sends throttled/delta-compressed `RPC_EdgeClimb_SyncState` broadcasts.
  - Remote clients receive `RPC_EdgeClimb_SyncState` and locally simulate the remote player's climbing motion, `m_zanim` movement blend, and 4-limb `EdgeClimbIKCore` animation in vehicle-local space between updates.
  - Dedicated servers never execute local input, IK, or HUD prompt code (`if (ZNet.instance != null && ZNet.instance.IsDedicated()) return;`).
- **Performance (Zero Per-Frame GC Allocations)**:
  - Pre-allocate `private readonly RaycastHit[] _raycastBuffer = new RaycastHit[16];` and `private readonly List<MeshCollider> _hullColliderBuffer = new List<MeshCollider>(8);`.
  - Perform proximity detection for the HUD prompt at a throttled cadence (e.g., every `0.1f` s or when swimming/airborne near vehicles), and perform full surface projection every `FixedUpdate`/`SetControls` only while actively climbing.
- **Dedicated Harmony Patch File**:
  - Place all edge-climb Harmony patches in `src/VehicleCore/ValheimVehicles.Patches/EdgeClimb_Patches.cs` (namespace `ValheimVehicles.Patches`) rather than mixing `[HarmonyPatch]` classes with non-patch code:
    - `Player.Awake` postfix: attach `VehicleEdgeClimbComponent` to `Player` (skip on dedicated server).
    - `Player.FindHoverObject` fallback hook (delegated from `Player_Patch.FindHoverObject` after normal hover resolution): when `player.IsSwimming()` and no `Interactable` / `Hoverable` handler was matched, check if the raycast hit a vehicle within `EdgeGrabDetectDistance` and bind `hover` to `VehicleEdgeGrabHoverTarget`.
    - `Player.SetControls` prefix: intercept movement/jump/crouch/block inputs while `VehicleEdgeClimbComponent.IsClimbing` is `true`.
    - `Player.AttachStop` prefix: cleanly tear down climb state and zero `AvatarIKGoal` weights when detached from a `VehicleEdgeClimbComponent` attach point.
    - `Character.Damage` postfix (or `RPC_Damage`): trigger damage-cancel check when `CancelClimbOnDamage` is enabled.
    - `Hud.UpdateCrosshair` postfix: render optional climbing control hints while actively climbing (`ShowEdgeClimbHints`).

---

## Phased Implementation Breakdown

### Phase 1: Pure C# 9.0 Edge-Climb Core (`SharedScripts/EdgeClimb/`)
- Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/EdgeClimb/` (strict C# 9.0, **block-scoped namespaces** `namespace ValheimVehicles.SharedScripts.EdgeClimb { ... }`):
  - `EdgeClimbModels.cs`: `EdgeClimbState` (`Idle`, `Climbing`, `Vaulting`), `EdgeClimbSurfaceSample`, `EdgeClimbConfigSnapshot`, `EdgeClimbStepResult`, `EdgeClimbVaultDecision`, `EdgeClimbIKPose`.
  - `EdgeClimbSurfaceCore.cs`: Climbable normal filtering (`IsClimbableNormal`), grab eligibility checks (`CanInitiateGrab` — requires swimming, no competing `Interactable`/`Hoverable`, cooldown, speed cap), orthonormal tangent-frame builder (`BuildTangentFrame`), and facing rotation calculation.
  - `EdgeClimbMovementCore.cs`: 2D input normalization, camera-aligned vs. hull-relative horizontal direction mapping, candidate step calculation, corner-wrap inset probe decision, and stand-off position calculation.
  - `EdgeClimbVaultCore.cs`: Top-edge crest detection (normal tilt + height margin), inward deck probe origin calculation, two-segment mantle arc interpolation (`EvaluateVaultArc`), and bottom-edge / water-submersion release checks.
  - `EdgeClimbSyncCore.cs`: Pure RPC payload packing/unpacking (`EdgeClimbSyncPayload`), delta/throttle send gate (immediate on state or direction change, ~10 Hz while moving, zero spam when idle/hanging), and remote-client interpolation/simulation step + stale-timeout check.
  - `EdgeClimbIKCore.cs`: Distance-driven alternating 4-limb hand/foot target generator in the hull tangent plane, vault-state IK blending, and clean zero-weight reset.
- Verify `VehicleCore.csproj` automatically compiles `SharedScripts/EdgeClimb/**/*.cs` and `UnityCSharp9CompatibilityTests` passes.

### Phase 2: Config & Localization
- Create `src/VehicleCore/ValheimVehicles.BepInExConfig/EdgeClimbConfig.cs` and wire `EdgeClimbConfig.BindConfig(Config, ModConfigSync)` in `src/VehicleCore/ValheimVehiclesPlugin.cs` (also add section name to `LegacyCoreConfigSections` if needed).
- Add localized user-facing strings to `ModTranslations.Shared.cs`, `ModTranslations.Integration.cs`, and **English-only** `src/ValheimRAFT/Assets/Translations/English/valheimraft.json`:
  - Hover name (`$valheim_vehicles_edge_climb_hover_name`)
  - Grab prompt (`$valheim_vehicles_edge_climb_prompt_grab`)
  - Climbing control hints (`$valheim_vehicles_edge_climb_prompt_controls`)

### Phase 3: Convex Hull Surface Sampler, Hover Target & `VehicleEdgeClimbComponent`
- Create `src/VehicleCore/ValheimVehicles.Helpers/ConvexHullSurfaceSampler.cs`:
  - Zero-allocation multi-hull sampler across `VehicleManager.VehicleInstances` and `convexHullComponent.convexHullMeshColliders` (plus `LandMovementController.CollectTreadConvexHullColliders` when present).
  - Exact outward face normal resolution via `MeshCollider.ClosestPoint` + `MeshCollider.Raycast`.
  - Non-alloc deck raycast and capsule clearance probes (`Physics.RaycastNonAlloc`, `Physics.CheckCapsule`).
- Create `src/VehicleCore/ValheimVehicles.Components/VehicleEdgeGrabHoverTarget.cs` implementing `Hoverable, Interactable`:
  - Lightweight fallback target returned by `FindHoverObject` only when `player.IsSwimming()`, raycast hits a vehicle within `EdgeGrabDetectDistance`, and no other `Interactable` / `Hoverable` handler matched.
  - Displays localized `$KEY_Use` grab prompt and starts `VehicleEdgeClimbComponent.TryStartClimb(...)` on `E` / `Use`.
- Create `src/VehicleCore/ValheimVehicles.Components/VehicleEdgeClimbComponent.cs` implementing `IAnimatorHandler`:
  - Manages dynamic per-player `attachPoint` `Transform` parented to the target vehicle's `convexHullComponent.parentTransform`.
  - Drives `TryStartClimb`, `UpdateClimbControls`, `UpdateVault`, `StopClimb`, hull-rebuild recovery, `ZSyncAnimation` (`m_zanim`) movement parameters, `RPC_EdgeClimb_SyncState` broadcast + remote-peer simulation, and `UpdateIK(Animator)` for both local and remote climbing players.
  - Registers player with `VehicleOnboardController.AddPlayerToLocalShip(player)` upon vault completion.

### Phase 4: Dedicated Harmony Patches & HUD Integration
- Create `src/VehicleCore/ValheimVehicles.Patches/EdgeClimb_Patches.cs` (namespace `ValheimVehicles.Patches`):
  - `Player.Awake` (attach `VehicleEdgeClimbComponent`)
  - `TryResolveSwimmingEdgeGrabHover(...)` invoked at the end of `Player_Patch.FindHoverObject` when `player.IsSwimming()` and no `Interactable`/`Hoverable` handler was matched
  - `Player.SetControls` (climb input routing while `IsClimbing`)
  - `Player.AttachStop` (cleanup + IK weight reset)
  - `Character.Damage` (damage-cancel check)
  - `Hud.UpdateCrosshair` (optional climb control hints while climbing)
- Register `CharacterAnimEvent_Patch.m_animatedHumanoids` (or parent `IAnimatorHandler` resolution via `m_attachPoint`) so `UpdateIK` runs seamlessly while climbing and cleans up on detach.

### Phase 5: Automated Testing & Verification
- Implement full NUnit and `NUnity` test coverage under `tests/ValheimVehicles.Tests/EdgeClimb/` (see Testing & Verification Plan below).
- Run `.\mod.ps1 test -CI` and confirm zero failures and ≥95% line coverage on every new/modified `.cs` file.

### Phase 6: Mod Documentation
- Create a dedicated feature guide and link it from the main `README.md` (see Documentation & Localization Checklist below).

---

## Testing & Verification Plan

All tests live under `tests/ValheimVehicles.Tests/EdgeClimb/`:

- `EdgeClimbSurfaceCoreTests.cs`: Climbable normal bounds (vertical, flared bow, steep overhang, top deck, underside keel), `CanInitiateGrab` (requires `isSwimming == true`, rejects when not swimming, rejects when a competing `Interactable`/`Hoverable` exists, cooldown, relative speed cap), tangent-frame orthonormality on sloped/curved hulls, degenerate/NaN normal guards.
- `EdgeClimbMovementCoreTests.cs`: Up/down/left/right/diagonal movement normalization, sprint multiplier, camera-aligned horizontal projection (front, side, rear camera angles), corner-wrap inset probe trigger when travel stalls on 90° corners, stand-off offset calculation.
- `EdgeClimbVaultCoreTests.cs`: Top-edge detection via normal tilt and via height crest, inward deck probe coordinates, vault arc start/mid/end continuity, blocked-headroom rejection (keeps player clamped so they can shimmy sideways), bottom-edge and water-submersion release rules.
- `EdgeClimbSyncCoreTests.cs`: RPC payload round-trip serialization, immediate send on state/direction change, 10 Hz throttle while moving, zero spam while hanging still, remote-peer pose/movement simulation between packets, and stale-timeout cleanup.
- `EdgeClimbIKCoreTests.cs`: Alternating left/right hand & foot progression on both vertical climb and horizontal shimmy, vault-state hand/foot blend, zero-distance stability.
- `ConvexHullSurfaceSamplerTests.cs` (`NUnity`): Real `GameObject` / `MeshCollider` convex hull queries across single-hull and multi-cluster hulls, closest-point selection, outward normal recovery, hull disabled/null collider resilience.
- `VehicleEdgeClimbComponentTests.cs` (`NUnity`): Real `MonoBehaviour` lifecycle (`Awake`, `OnDisable`, `OnDestroy`), `TryStartClimb` → `UpdateClimbControls` (360° perimeter traversal) → top-edge `Vaulting` → `VehicleOnboardController.AddPlayerToLocalShip` handoff, jump-off detach, damage cancel, convex hull rebuild mid-climb recovery, `ZSyncAnimation` / `RPC_EdgeClimb_SyncState` broadcast & remote-client IK simulation, and IK weight reset on `AttachStop`.
- `EdgeClimbPatchesTests.cs`: `FindHoverObject` fallback behavior (returns `VehicleEdgeGrabHoverTarget` only when swimming + raycast hits vehicle + no `Interactable`/`Hoverable` handler below/on it; yields to `RopeLadderComponent`, `SteeringWheelComponent`, doors, containers; returns nothing when not swimming), `SetControls` interception while climbing vs. idle, HUD hint formatting, dedicated-server no-op guard.

**Mandatory CI Gate**:
```powershell
.\mod.ps1 test -CI
```
- Confirm **zero failures** across both `Debug` and `Release`.
- Confirm **≥ 95% line coverage** (100% target on pure C# cores, hard 90% minimum) on every changed `.cs` file.
- Confirm `UnityCSharp9CompatibilityTests` passes for all files under `SharedScripts/EdgeClimb/`.
- Do **not** use `[ExcludeFromCodeCoverage]` to skip `VehicleEdgeClimbComponent`, `ConvexHullSurfaceSampler`, or `EdgeClimb_Patches` — extend `NUnity` if a required Unity API is missing.

---

## Documentation & Localization Checklist

Per `.agents/rules/mod-documentation.md`:
- Create a dedicated feature guide (e.g., `src/ValheimRAFT/docs/vehicle-edge-climb.md`) covering *Overview*, *How Edge Grab Works (Convex Hull True Edge)*, *Controls & HUD Prompts*, *Vehicle Support (`Water`, `Land`, `Air`, `Sub`, `Rail`)*, *Config Options*, and *Multiplayer / Known Limitations*.
- Link the guide from `src/ValheimRAFT/README.md` using a full GitHub `main` URL (`https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/vehicle-edge-climb.md`).
- Keep all markdown compatible with `MarkdownDocumentParser` (simple table cells, no nested `<div>`/`<details>`/`<ul>` inside tables).
- Update **only English** translation JSON (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json`) and `ModTranslations` (`ModTranslations.Shared.cs` + `ModTranslations.Integration.cs`); run `.\mod.ps1 translations --fix` only when requested.

---

## Resolved Decisions

- **Module Placement**: Lives in `VehicleCore` with pure C# 9.0 logic under `SharedScripts/EdgeClimb/` so every vehicle type works out of the box with zero add-on dependencies.
- **Grab Trigger & Priority (`E` / `Use`, Swimming-Only)**: Triggered strictly via **`E` / `Use`** (`$KEY_Use`) via a lowest-priority `FindHoverObject` fallback (`VehicleEdgeGrabHoverTarget`) that only appears when `player.IsSwimming()`, the player raycasts into a vehicle within grab range, and **no further `Interactable` / `Hoverable` raycast handler** exists on/below the hit.
- **Zero Stamina Cost**: Edge grabbing, climbing, hanging, and vaulting require **no stamina** (pure QoL boarding).
- **Authoritative Edge Geometry**: Samples all `MeshCollider`s in `ConvexHullComponent.convexHullMeshColliders` (plus land tread hulls when present) so the player always traverses the true outer perimeter without snagging on recessed pieces.
- **Character Animation & Multiplayer Sync**: Combines vehicle-local `Player.AttachStart` + `ZSyncTransform`, `ZSyncAnimation` (`player.m_zanim` movement blend), procedural 4-limb IK (`EdgeClimbIKCore` via `IAnimatorHandler` / `CharacterAnimEvent_Patch`), and a throttled/delta-compressed `RPC_EdgeClimb_SyncState` (`EdgeClimbSyncCore`) so remote players also simulate smooth climbing & vaulting animations.
