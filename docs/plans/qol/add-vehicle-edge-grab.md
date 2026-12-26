# Add Vehicle Edge Grab & Convex-Hull Climbing

> **Specification & Implementation Plan**: [vehicle-edge-grab-spec.md](./vehicle-edge-grab-spec.md)

## Features
- Allow players to grab and climb the outer edges of **all vehicles** (`Water`, `Land`, `Air`, `Sub`, `Rail`) when swimming up to them.
- Players can swim up to a vehicle's edge, look at the vehicle, and press **`E` / `Use`** to grab the edge and climb upwards onto the deck.
- Supports free-directional climbing around the **entire vehicle perimeter** (up, down, left, right, wrapping smoothly around corners, bows, and sterns) in whatever direction the player wants to go.
- Uses each vehicle's **convex hull collider(s)** (`ConvexHullComponent.convexHullMeshColliders`) as the authoritative climb surface so the player always stays on the **true outer edge** rather than snagging on recessed pieces or clipping inside the hull.
- Automatically vaults/mantles onto the deck upon reaching the top edge (with headroom and deck-surface verification) and registers the player cleanly with `VehicleOnboardController`.

## Balance & Controls
- **Swimming-Only Raycast Prompt (`E` / `Use`)**: Shown only when the player is swimming, raycasting into a vehicle within grab range, and **no other `Interactable` / `Hoverable` raycast handler** (such as a Rope Ladder, Steering Wheel, Door, or Chest) is targeted.
- **No Stamina Required**: Pure QoL boarding & perimeter climbing with zero stamina drain.
- **Full Character Animation & Multiplayer Sync**: Procedural 4-limb climbing IK (like `RopeLadderComponent`) combined with `ZSyncTransform` / `ZSyncAnimation` and a lightweight climb-state RPC so remote players also see smooth climbing & vaulting animations.
- Configurable climb/sprint speeds and grab distance (ServerSync-backed).

