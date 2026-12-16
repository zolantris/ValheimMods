using System.Diagnostics.CodeAnalysis;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the 4 Eitr Rail Network prefabs using clean placeholder cube/pole+wire
/// geometry until dedicated Unity AssetBundle meshes are authored:
/// 1. Rail Station (ValheimVehicles_RailStation)
/// 2. Rail Guide Pole (ValheimVehicles_RailGuidePole)
/// 3. Rail Controller (ValheimVehicles_RailController)
/// 4. Rail Platform (ValheimVehicles_RailPlatform) - buildable kinematic vehicle hull
/// </summary>
[ExcludeFromCodeCoverage]
public class RailPrefabs : RegisterPrefab<RailPrefabs>
{
  private static bool _subscribedToRecipeChanges;

  public override void OnRegister()
  {
    if (!_subscribedToRecipeChanges)
    {
      _subscribedToRecipeChanges = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterPieceData();
    RegisterRailStation();
    RegisterRailPylonTower();
    RegisterRailController();
    RegisterRailPlatform();
  }

  public static bool IsRailPieceEnabled(string prefabName)
  {
    return (RailConfig.EnableRailPrefabs?.Value ?? true) &&
           PrefabRecipeConfig.IsRecipeEnabled(prefabName);
  }

  public static void OnEnabledChange()
  {
    UpdatePieceEnabledState(RailPrefabNames.RailStation, IsRailPieceEnabled(RailPrefabNames.RailStation));
    UpdatePieceEnabledState(RailPrefabNames.RailPylonTower, IsRailPieceEnabled(RailPrefabNames.RailPylonTower));
    UpdatePieceEnabledState(RailPrefabNames.RailController, IsRailPieceEnabled(RailPrefabNames.RailController));
    UpdatePieceEnabledState(PrefabNames.RailVehicle, IsRailPieceEnabled(PrefabNames.RailVehicle));
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (!RailPrefabNames.IsRailPrefab(prefabName)) return;
    UpdatePieceEnabledState(prefabName, IsRailPieceEnabled(prefabName));
  }

  private static void UpdatePieceEnabledState(string prefabName, bool isEnabled)
  {
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(prefabName);
    if (piece?.Piece != null)
    {
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated rail piece {prefabName} enabled: {isEnabled}");
    }
  }

  private static void RegisterPieceData()
  {
    var stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailStation);
    if (stationIcon == null) stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock);

    PrefabRegistryHelpers.PieceDataDictionary[RailPrefabNames.RailStation] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_rail_station",
      Description = "$valheim_vehicles_rail_station_desc",
      Icon = stationIcon
    };

    PrefabRegistryHelpers.PieceDataDictionary[RailPrefabNames.RailPylonTower] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_rail_guide_pole",
      Description = "$valheim_vehicles_rail_guide_pole_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PowerPylon)
    };

    PrefabRegistryHelpers.PieceDataDictionary[RailPrefabNames.RailController] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_rail_controller",
      Description = "$valheim_vehicles_rail_controller_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.MechanismSwitch)
    };

    PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.RailVehicle] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_rail_platform",
      Description = "$valheim_vehicles_rail_platform_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.LandVehicle)
    };
  }

  private static GameObject CreatePlaceholderRoot(string prefabName)
  {
    var root = PrefabManager.Instance.CreateEmptyPrefab(prefabName, true);
    var rootRenderer = root.GetComponent<MeshRenderer>();
    if (rootRenderer != null) Object.DestroyImmediate(rootRenderer);
    var rootFilter = root.GetComponent<MeshFilter>();
    if (rootFilter != null) Object.DestroyImmediate(rootFilter);
    var rootBoxCol = root.GetComponent<BoxCollider>();
    if (rootBoxCol != null) Object.DestroyImmediate(rootBoxCol);
    return root;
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

  private static void RegisterRailStation()
  {
    GameObject prefab;
    if (LoadValheimVehicleAssets.RailStation != null)
    {
      prefab = PrefabManager.Instance.CreateClonedPrefab(
        RailPrefabNames.RailStation,
        LoadValheimVehicleAssets.RailStation);
      PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

      var embeddedPylon = prefab.transform.Find("pylon_tower");
      if (embeddedPylon != null) ConfigurePylonTowerChild(embeddedPylon.gameObject);

      EmbeddedMechanismSwitch.AttachToChild(prefab.transform);
    }
    else
    {
      prefab = CreatePlaceholderRoot(RailPrefabNames.RailStation);

      // Placeholder cube dock platform + glowing cyan terminal pedestal + boarding-edge strip on +X
      AddCubePart(prefab.transform, "StationPlatform", new Vector3(0f, 0.2f, 0f), new Vector3(4f, 0.4f, 4f),
        new Color(0.25f, 0.28f, 0.34f));
      AddCubePart(prefab.transform, "StationTerminal", new Vector3(-1.4f, 1.1f, 0f), new Vector3(0.6f, 1.4f, 0.6f),
        new Color(0.2f, 0.78f, 0.88f));
      AddCubePart(prefab.transform, "BoardingEdgeStrip", new Vector3(1.9f, 0.42f, 0f), new Vector3(0.22f, 0.08f, 3.9f),
        new Color(0.95f, 0.72f, 0.18f), false);

      // Built-in pylon_tower forwarder so every station emits/receives dual lightning streams
      AttachPylonTowerChild(prefab.transform, "StationPylonForwarder", new Vector3(-1.4f, 0.4f, 0f));

      if (LoadValheimVehicleAssets.Mechanism_Switch != null)
      {
        var switchChild = Object.Instantiate(LoadValheimVehicleAssets.Mechanism_Switch, prefab.transform, false);
        switchChild.name = "mechanism_switch";
        switchChild.transform.localPosition = new Vector3(-1.05f, 1.2f, 0f);
        EmbeddedMechanismSwitch.AttachToChild(prefab.transform);
      }
    }

    var stationNetView = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    if (stationNetView != null) stationNetView.m_distant = true;
    var piece = PrefabRegistryHelpers.AddPieceForPrefab(RailPrefabNames.RailStation, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    prefab.AddComponent<RailStationComponent>();
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailStation);
    if (stationIcon == null) stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock);

    var stationEnabled = IsRailPieceEnabled(RailPrefabNames.RailStation);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.RailSystem),
      Icon = stationIcon,
      Enabled = stationEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailStation)
    }), stationEnabled);
  }

  private static void ConfigurePylonTowerChild(GameObject pylonChild)
  {
    // Strip piece/network components so the parent station/pole owns persistence
    var nestedNview = pylonChild.GetComponent<ZNetView>();
    if (nestedNview != null) Object.DestroyImmediate(nestedNview);
    var nestedPiece = pylonChild.GetComponent<Piece>();
    if (nestedPiece != null) Object.DestroyImmediate(nestedPiece);
    var nestedWnt = pylonChild.GetComponent<WearNTear>();
    if (nestedWnt != null) Object.DestroyImmediate(nestedWnt);

    if (pylonChild.GetComponent<RailPylonTowerController>() == null)
      pylonChild.AddComponent<RailPylonTowerController>();
  }

  private static void AttachPylonTowerChild(Transform parent, string childName, Vector3 localPosition)
  {
    if (LoadValheimVehicleAssets.PylonTower == null) return;

    var pylonChild = Object.Instantiate(LoadValheimVehicleAssets.PylonTower, parent, false);
    pylonChild.name = childName;
    pylonChild.transform.localPosition = localPosition;
    pylonChild.transform.localRotation = Quaternion.identity;

    ConfigurePylonTowerChild(pylonChild);
  }

  private static void RegisterRailPylonTower()
  {
    var prefab = CreatePlaceholderRoot(RailPrefabNames.RailPylonTower);

    if (LoadValheimVehicleAssets.PylonTower != null)
    {
      // Jotunn's CreateEmptyPrefab attaches a default 1x1x1 cube MeshFilter/MeshRenderer to the root;
      // strip it so only the pylon_tower asset renders.
      var rootRenderer = prefab.GetComponent<MeshRenderer>();
      if (rootRenderer != null) Object.DestroyImmediate(rootRenderer);
      var rootFilter = prefab.GetComponent<MeshFilter>();
      if (rootFilter != null) Object.DestroyImmediate(rootFilter);
      var rootBoxCol = prefab.GetComponent<BoxCollider>();
      if (rootBoxCol != null) Object.DestroyImmediate(rootBoxCol);

      AttachPylonTowerChild(prefab.transform, "PylonTowerVisual", Vector3.zero);
    }
    else
    {
      // Fallback placeholder pole post if pylon_tower asset is unavailable
      AddCubePart(prefab.transform, "PolePost", new Vector3(0f, 2f, 0f), new Vector3(0.25f, 4f, 0.25f),
        new Color(0.32f, 0.32f, 0.36f));
      AddCubePart(prefab.transform, "WireCap", new Vector3(0f, 3.8f, 0f), new Vector3(0.42f, 0.3f, 0.42f),
        new Color(0.22f, 0.85f, 0.95f), false);
    }

    var poleNetView = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    if (poleNetView != null) poleNetView.m_distant = true;
    var piece = PrefabRegistryHelpers.AddPieceForPrefab(RailPrefabNames.RailPylonTower, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    prefab.AddComponent<RailGuidePoleComponent>();
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var poleEnabled = IsRailPieceEnabled(RailPrefabNames.RailPylonTower);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.RailSystem),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PylonTowerMapIcon),
      Enabled = poleEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailPylonTower)
    }), poleEnabled);
  }

  private static void RegisterRailController()
  {
    GameObject prefab;
    if (LoadValheimVehicleAssets.RailVehicleControls != null)
    {
      prefab = PrefabManager.Instance.CreateClonedPrefab(
        RailPrefabNames.RailController,
        LoadValheimVehicleAssets.RailVehicleControls);
      PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);
      EmbeddedMechanismSwitch.AttachToChild(prefab.transform);
    }
    else
    {
      prefab = CreatePlaceholderRoot(RailPrefabNames.RailController);

      // Placeholder console body cube + amber/cyan indicator cube
      AddCubePart(prefab.transform, "ControllerBody", new Vector3(0f, 0.6f, 0f), new Vector3(0.7f, 1.2f, 0.5f),
        new Color(0.28f, 0.24f, 0.2f));
      AddCubePart(prefab.transform, "ControllerIndicator", new Vector3(0f, 1.25f, 0f), new Vector3(0.45f, 0.18f, 0.35f),
        new Color(0.95f, 0.65f, 0.15f), false);

      if (LoadValheimVehicleAssets.Mechanism_Switch != null)
      {
        var switchChild = Object.Instantiate(LoadValheimVehicleAssets.Mechanism_Switch, prefab.transform, false);
        switchChild.name = "mechanism_switch";
        switchChild.transform.localPosition = new Vector3(0f, 0.85f, 0.26f);
        EmbeddedMechanismSwitch.AttachToChild(prefab.transform);
      }
    }

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    var piece = PrefabRegistryHelpers.AddPieceForPrefab(RailPrefabNames.RailController, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    prefab.AddComponent<RailControllerComponent>();
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var controllerEnabled = IsRailPieceEnabled(RailPrefabNames.RailController);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.RailSystem),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailVehicleControls),
      Enabled = controllerEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailController)
    }), controllerEnabled);
  }

  private static void RegisterRailPlatform()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.RailVehicle,
      LoadValheimVehicleAssets.VehicleRail);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
    PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(prefab);

    var vehicleManager = prefab.GetOrAddComponent<VehicleManager>();
    vehicleManager.SetVehicleVariant(VehicleVariant.Rail);
    vehicleManager.gameObject.layer = LayerHelpers.CustomRaftLayer;

    var rb = prefab.GetComponent<Rigidbody>();
    if (rb != null) rb.isKinematic = true;

    prefab.AddComponent<RailCarMovementDriver>();
    prefab.AddComponent<RailVehicleChassisController>();

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.RailVehicle, prefab);
    piece.m_primaryTarget = false;
    piece.m_randomTarget = true;
    piece.m_targetNonPlayerBuilt = true;
    piece.m_waterPiece = false;
    piece.m_noClipping = true;
    piece.m_canRotate = true;

    var platformEnabled = IsRailPieceEnabled(PrefabNames.RailVehicle);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailVehicle),
      Enabled = platformEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.RailVehicle)
    }), platformEnabled);
  }
}