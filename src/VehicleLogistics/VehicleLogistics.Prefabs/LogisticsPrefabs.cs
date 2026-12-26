using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;
using VehicleLogistics;
using Zolantris.ModUtils;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the 4 Logistics Storage Crate prefabs (Supply, Demand, Buffer, Collector) using
/// AssetBundle meshes (or color-coded fallback geometry) and native Valheim Container components.
/// </summary>
public class LogisticsPrefabs : RegisterPrefab<LogisticsPrefabs>, IPrefabModule
{
  public static LogisticsPrefabs Instance { get; } = new LogisticsPrefabs();

  public string ModuleId => "VehicleLogistics";
  public string ModGuid => VehicleLogisticsPlugin.ModGuid;
  public int LoadOrder => 110;

  public void RegisterPrefabs() => Register();

  private static bool _subscribedToRecipeChanges;

  internal static void ResetListenerForTests()
  {
    if (_subscribedToRecipeChanges)
    {
      PrefabRecipeConfig.OnRecipeEnabledChanged -= OnRecipeEnabledChanged;
      _subscribedToRecipeChanges = false;
    }
  }

  public override void OnRegister()
  {
    if (!_subscribedToRecipeChanges)
    {
      _subscribedToRecipeChanges = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterPieceData();
    RegisterLogisticsCrate(
      LogisticsPrefabNames.SupplyCrate,
      LoadValheimVehicleAssets.StorageSupply,
      LogisticsCrateRole.Supply,
      new Color(0.95f, 0.62f, 0.15f),
      SpriteNames.Dock);
    RegisterLogisticsCrate(
      LogisticsPrefabNames.DemandCrate,
      LoadValheimVehicleAssets.StorageDemand,
      LogisticsCrateRole.Demand,
      new Color(0.18f, 0.78f, 0.95f),
      SpriteNames.Dock);
    RegisterLogisticsCrate(
      LogisticsPrefabNames.BufferCrate,
      LoadValheimVehicleAssets.StorageBuffer,
      LogisticsCrateRole.Buffer,
      new Color(0.20f, 0.85f, 0.45f),
      SpriteNames.LandVehicle);
    RegisterLogisticsCrate(
      LogisticsPrefabNames.CollectorCrate,
      LoadValheimVehicleAssets.StorageCollector,
      LogisticsCrateRole.Collector,
      new Color(0.75f, 0.30f, 0.95f),
      SpriteNames.Dock);
  }

  public static bool IsLogisticsCrateEnabled(string prefabName)
  {
    return (LogisticsConfig.EnableLogisticsPrefabs?.Value ?? true) &&
           PrefabRecipeConfig.IsRecipeEnabled(prefabName);
  }

  public static void OnEnabledChange()
  {
    UpdatePieceEnabledState(LogisticsPrefabNames.SupplyCrate, IsLogisticsCrateEnabled(LogisticsPrefabNames.SupplyCrate));
    UpdatePieceEnabledState(LogisticsPrefabNames.DemandCrate, IsLogisticsCrateEnabled(LogisticsPrefabNames.DemandCrate));
    UpdatePieceEnabledState(LogisticsPrefabNames.BufferCrate, IsLogisticsCrateEnabled(LogisticsPrefabNames.BufferCrate));
    UpdatePieceEnabledState(LogisticsPrefabNames.CollectorCrate, IsLogisticsCrateEnabled(LogisticsPrefabNames.CollectorCrate));
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (!LogisticsPrefabNames.IsLogisticsPrefab(prefabName)) return;
    UpdatePieceEnabledState(prefabName, IsLogisticsCrateEnabled(prefabName));
  }

  private static void UpdatePieceEnabledState(string prefabName, bool isEnabled)
  {
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(prefabName);
    if (piece?.Piece != null)
    {
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated logistics piece {prefabName} enabled: {isEnabled}");
    }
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

    PrefabRegistryHelpers.PieceDataDictionary[LogisticsPrefabNames.CollectorCrate] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_logistics_collector_crate",
      Description = "$valheim_vehicles_logistics_collector_crate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock)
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
    GameObject? assetPrefab,
    LogisticsCrateRole role,
    Color accentColor,
    string spriteName)
  {
    GameObject prefab;
    if (assetPrefab != null)
    {
      prefab = PrefabManager.Instance.CreateClonedPrefab(prefabName, assetPrefab);
    }
    else
    {
      prefab = PrefabManager.Instance.CreateEmptyPrefab(prefabName, true);
      // Fallback placeholder geometry if AssetBundle prefab is unavailable
      AddCubePart(prefab.transform, "CrateBody", new Vector3(0f, 0.42f, 0f), new Vector3(1.25f, 0.84f, 0.85f), new Color(0.42f, 0.30f, 0.20f));
      AddCubePart(prefab.transform, "CrateLid", new Vector3(0f, 0.88f, 0f), new Vector3(1.30f, 0.14f, 0.90f), new Color(0.32f, 0.23f, 0.16f), withCollider: false);
      AddCubePart(prefab.transform, "RoleTrimFront", new Vector3(0f, 0.42f, 0.44f), new Vector3(1.10f, 0.16f, 0.05f), accentColor, withCollider: false);
      AddCubePart(prefab.transform, "RoleTrimBack", new Vector3(0f, 0.42f, -0.44f), new Vector3(1.10f, 0.16f, 0.05f), accentColor, withCollider: false);
      AddCubePart(prefab.transform, "StatusIndicator", new Vector3(0f, 1.00f, 0f), new Vector3(0.24f, 0.12f, 0.24f), accentColor, withCollider: false);
    }

    var netView = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    if (netView != null) netView.m_distant = true;

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(prefabName, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    // Add LogisticsCrateComponent BEFORE Container so Player.Interact hits our Shift+E / E router first
    var crateComp = prefab.AddComponent<LogisticsCrateComponent>();
    crateComp.DefaultRole = role;

    if (role == LogisticsCrateRole.Collector)
    {
      prefab.AddComponent<LogisticsItemVacuumController>();
    }

    var container = prefab.AddComponent<Container>();
    var (w, h) = LogisticsConfig.GetContainerDimensions(role);
    container.m_name = $"Logistics {role} Crate";
    container.m_width = w;
    container.m_height = h;
    container.m_checkGuardStone = true;
    container.m_autoDestroyEmpty = false;

    var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 1);
    wnt.m_noRoofWear = true;
    wnt.m_noSupportWear = false;
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var icon = RenderManager.Instance.Render(prefab, RenderManager.IsometricRotation)
               ?? LoadValheimVehicleAssets.VehicleSprites.GetSprite(spriteName);
    piece.m_icon = icon;
    if (PrefabRegistryHelpers.PieceDataDictionary.TryGetValue(prefabName, out var pieceData))
    {
      pieceData.Icon = icon;
    }

    var crateEnabled = IsLogisticsCrateEnabled(prefabName);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Storage),
      Icon = icon,
      Enabled = crateEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(prefabName)
    }), crateEnabled);
  }
}
