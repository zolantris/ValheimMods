using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the 3 Logistics Storage Crate prefabs (Supply, Demand, Buffer) using
/// clean color-coded placeholder chest geometry and native Valheim Container components
/// until dedicated Unity AssetBundle meshes are authored.
/// </summary>
public class LogisticsPrefabs : RegisterPrefab<LogisticsPrefabs>
{
  public override void OnRegister()
  {
    RegisterPieceData();
    RegisterLogisticsCrate(
      LogisticsPrefabNames.SupplyCrate,
      LogisticsCrateRole.Supply,
      new Color(0.95f, 0.62f, 0.15f),
      SpriteNames.Dock);
    RegisterLogisticsCrate(
      LogisticsPrefabNames.DemandCrate,
      LogisticsCrateRole.Demand,
      new Color(0.18f, 0.78f, 0.95f),
      SpriteNames.Dock);
    RegisterLogisticsCrate(
      LogisticsPrefabNames.BufferCrate,
      LogisticsCrateRole.Buffer,
      new Color(0.20f, 0.85f, 0.45f),
      SpriteNames.LandVehicle);
  }

  private static void RegisterPieceData()
  {
    PrefabRegistryHelpers.PieceDataDictionary[LogisticsPrefabNames.SupplyCrate] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_logistics_supply_crate",
      Description = "$valheim_vehicles_logistics_supply_crate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock)
    };

    PrefabRegistryHelpers.PieceDataDictionary[LogisticsPrefabNames.DemandCrate] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_logistics_demand_crate",
      Description = "$valheim_vehicles_logistics_demand_crate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock)
    };

    PrefabRegistryHelpers.PieceDataDictionary[LogisticsPrefabNames.BufferCrate] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_logistics_buffer_crate",
      Description = "$valheim_vehicles_logistics_buffer_crate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.LandVehicle)
    };
  }

  private static GameObject AddCubePart(
    Transform parent,
    string partName,
    Vector3 localPosition,
    Vector3 localScale,
    Color tint,
    bool withCollider = true)
  {
    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = partName;
    cube.transform.SetParent(parent, false);
    cube.transform.localPosition = localPosition;
    cube.transform.localScale = localScale;

    if (!withCollider)
    {
      var col = cube.GetComponent<Collider>();
      if (col != null) Object.DestroyImmediate(col);
    }

    var renderer = cube.GetComponent<Renderer>();
    if (renderer != null)
    {
      var baseMat = LoadValheimAssets.woodFloorPiece != null
        ? LoadValheimAssets.woodFloorPiece.GetComponentInChildren<MeshRenderer>(true)?.sharedMaterial
        : null;
      var mat = baseMat != null
        ? new Material(baseMat) { color = tint }
        : new Material(Shader.Find("Custom/Piece") ?? Shader.Find("Sprites/Default")) { color = tint };
      renderer.sharedMaterial = mat;
    }

    return cube;
  }

  private static void RegisterLogisticsCrate(
    string prefabName,
    LogisticsCrateRole role,
    Color accentColor,
    string spriteName)
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(prefabName, true);

    // Base crate body (wood-toned placeholder) + lid + role-colored trim & status indicator
    AddCubePart(prefab.transform, "CrateBody", new Vector3(0f, 0.42f, 0f), new Vector3(1.25f, 0.84f, 0.85f), new Color(0.42f, 0.30f, 0.20f));
    AddCubePart(prefab.transform, "CrateLid", new Vector3(0f, 0.88f, 0f), new Vector3(1.30f, 0.14f, 0.90f), new Color(0.32f, 0.23f, 0.16f), withCollider: false);
    AddCubePart(prefab.transform, "RoleTrimFront", new Vector3(0f, 0.42f, 0.44f), new Vector3(1.10f, 0.16f, 0.05f), accentColor, withCollider: false);
    AddCubePart(prefab.transform, "RoleTrimBack", new Vector3(0f, 0.42f, -0.44f), new Vector3(1.10f, 0.16f, 0.05f), accentColor, withCollider: false);
    AddCubePart(prefab.transform, "StatusIndicator", new Vector3(0f, 1.00f, 0f), new Vector3(0.24f, 0.12f, 0.24f), accentColor, withCollider: false);

    var netView = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    if (netView != null) netView.m_distant = true;

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(prefabName, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    // Add LogisticsCrateComponent BEFORE Container so Player.Interact hits our Shift+E / E router first
    var crateComp = prefab.AddComponent<LogisticsCrateComponent>();
    crateComp.DefaultRole = role;

    var container = prefab.AddComponent<Container>();
    var (w, h) = LogisticsConfig.GetContainerDimensions(role);
    container.m_name = $"Logistics {role} Crate";
    container.m_width = w;
    container.m_height = h;
    container.m_checkGuardStone = true;
    container.m_autoDestroyEmpty = false;

    var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 2);
    wnt.m_noRoofWear = true;
    wnt.m_noSupportWear = true;
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(spriteName),
      Enabled = true,
      Requirements = PrefabRecipeConfig.GetRequirements(prefabName)
    }));
  }
}
