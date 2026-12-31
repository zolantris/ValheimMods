---
trigger: model_decision
description: Use whenever adding, renaming, or wiring a new ValheimVehicles prefab, item, piece, or AssetBundle.LoadAsset call across VehicleCore, VehicleTools, VehicleLand, VehicleRails, VehicleUnderwater, Cannons, PowerSystem, or ValheimRAFT.
---

# Unity Stub Prefabs & Split AssetBundle Wiring Rules

Whenever you add a new prefab, buildable piece, handheld item, or `bundle.LoadAsset<GameObject>("*.prefab")` call in C#, **you must also create the Unity stub `.prefab` and `.prefab.meta` files and wire `assetBundleName` to the owning split bundle** in the same change. Never leave a new `LoadAsset<GameObject>(...)` pointing to a missing prefab or an unlabeled `.meta` file.

## 1. Create the Stub `.prefab` Under `src/ValheimRAFT.Unity/`

- Place new prefabs under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Prefabs/` (or a feature subfolder matching adjacent prefabs).
- Use valid Unity YAML (`%YAML 1.1`) with unique positive `fileID` values:
  - **Buildable piece / world object**: root `GameObject` + `Transform` (`m_Name` matching the prefab filename without `.prefab`), plus a simple visual/collider child (e.g., `BoxCollider` + placeholder primitive or mesh child) so it is immediately inspectable and placeable in Unity and in-game.
  - **Handheld item**: root `GameObject` + `Transform` (layer `12` / `item`), a `collider` child, and an `attach` child for hand positioning (matching existing handheld prefabs such as `vehicle_recall_beacon_handheld.prefab`).
- Do **not** clone vanilla prefabs like `"Hammer"` as a permanent stand-in when the feature expects a dedicated custom prefab—create the stub `.prefab` and load it from the split bundle instead.

## 2. Create the `.prefab.meta` File With `assetBundleName` Wired

Every new `.prefab` file **must** have a sibling `<name>.prefab.meta` file with:
- A freshly generated, unique 32-character lowercase hex `guid` (verify it does not collide with existing `.meta` files).
- `assetBundleName` set to the owning split AssetBundle:

| Mod / Feature Project | Split AssetBundle (`assetBundleName`) |
| --- | --- |
| `VehicleCore` | `valheim-vehicles-core` |
| `VehicleTools` | `valheim-vehicles-tools` |
| `VehicleLand` | `valheim-vehicles-land` |
| `VehicleRails` | `valheim-vehicles-rails` |
| `VehicleUnderwater` | `valheim-vehicles-underwater` |
| `Cannons` | `valheim-vehicles-cannons` |
| `PowerSystem` | `power-system` |
| `SwivelMechanisms` | `valheim-vehicles-swivels` |
| `ValheimRAFT` | `valheim-vehicles-raft` |
| Shared shaders | `valheim-vehicles-shaders` |

Example `<name>.prefab.meta`:
```yaml
fileFormatVersion: 2
guid: 0123456789abcdef0123456789abcdef
PrefabImporter:
  externalObjects: {}
  userData: 
  assetBundleName: valheim-vehicles-tools
  assetBundleVariant: 
```

## 3. Match C# Bundle Loading Exactly

- Resolve the split bundle with fallback to the legacy monolith bundle:
  ```csharp
  var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools") ?? LoadValheimVehicleAssets._bundle;
  var source = bundle != null ? bundle.LoadAsset<GameObject>("my_new_prefab.prefab") : null;
  ```
- Keep the exact filename (including `.prefab`) consistent between the C# `LoadAsset<GameObject>(...)` call and the file under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Prefabs/`.
- Never assign unsupported assets (`.cs`, `.asmdef`, `.md`, `.txt`, `.unity`, etc.) to any AssetBundle.

## 4. Manual Unity Assignment (For Developers)

If assigning or reassigning assets manually inside Unity Editor:
- Open **Tools -> ValheimVehicles -> Split AssetBundle Builder** (`SplitAssetBundleBuilderWindow`) and drag & drop prefabs/assets onto the target bundle row (left pane) or into the **Included Assets** drop zone (right pane), or select assets in the Project window and click **+ Add Selected**. Use the `-` button on any row to remove an asset.
- Alternatively, select the asset in the Unity Project window and set the **AssetBundle** dropdown at the bottom of the Inspector.
