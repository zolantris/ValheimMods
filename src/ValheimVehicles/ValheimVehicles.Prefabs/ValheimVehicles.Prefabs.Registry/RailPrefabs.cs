using System.Diagnostics.CodeAnalysis;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the rail network prefabs using clean placeholder cube/pole+wire
/// geometry until dedicated Unity AssetBundle meshes are authored:
/// 1. Rail Station (ValheimVehicles_RailStation)
/// 2. Rail Pylon Tower (ValheimVehicles_RailRelaySpire)
/// 3. Rail Controller (ValheimVehicles_RailController)
/// </summary>
public class RailPrefabs : RegisterPrefab<RailPrefabs>
{
  private static bool _subscribedToRecipeChanges;

  [ExcludeFromCodeCoverage(Justification = "Jotunn prefab registry lifecycle adapter.")]
  public override void OnRegister()
  {
    if (!_subscribedToRecipeChanges)
    {
      _subscribedToRecipeChanges = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterPieceData();
    RegisterRailPylonTower();
    RegisterRailController();
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager and rail config integration adapter.")]
  public static bool IsRailPieceEnabled(string prefabName)
  {
    return (RailConfig.EnableRailPrefabs?.Value ?? true) &&
           PrefabRecipeConfig.IsRecipeEnabled(prefabName);
  }

  [ExcludeFromCodeCoverage(Justification = "Compatibility forwarding API for rail vehicle requirement consumers.")]
  public static RequirementConfig[] GetRailVehicleRequirements()
  {
    return VehiclePrefabs.GetRailVehicleRequirements();
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager enabled-state integration adapter.")]
  public static void OnEnabledChange()
  {
    UpdatePieceEnabledState(RailPrefabNames.RailRelaySpire, IsRailPieceEnabled(RailPrefabNames.RailRelaySpire));
    UpdatePieceEnabledState(RailPrefabNames.RailController, IsRailPieceEnabled(RailPrefabNames.RailController));
    VehiclePrefabs.OnEnabledChange();
  }

  [ExcludeFromCodeCoverage(Justification = "Prefab recipe config event adapter.")]
  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (!RailPrefabNames.IsRailPrefab(prefabName)) return;
    UpdatePieceEnabledState(prefabName, IsRailPieceEnabled(prefabName));
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager enabled-state integration adapter.")]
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

  [ExcludeFromCodeCoverage(Justification = "Jotunn PieceData and Unity asset registration adapter.")]
  private static void RegisterPieceData()
  {
    PrefabRegistryHelpers.PieceDataDictionary[RailPrefabNames.RailRelaySpire] = new PrefabRegistryHelpers.PieceData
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

  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn placeholder prefab construction adapter.")]
  internal static GameObject CreatePlaceholderRoot(string prefabName)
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

  [ExcludeFromCodeCoverage(Justification = "Unity placeholder mesh construction adapter.")]
  internal static GameObject AddCubePart(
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn nested pylon component adapter.")]
  internal static void ConfigurePylonTowerChild(GameObject pylonChild)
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn nested pylon construction adapter.")]
  internal static void AttachPylonTowerChild(Transform parent, string childName, Vector3 localPosition)
  {
    if (LoadValheimVehicleAssets.PylonTower == null) return;

    var pylonChild = Object.Instantiate(LoadValheimVehicleAssets.PylonTower, parent, false);
    pylonChild.name = childName;
    pylonChild.transform.localPosition = localPosition;
    pylonChild.transform.localRotation = Quaternion.identity;

    ConfigurePylonTowerChild(pylonChild);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn pylon prefab registration adapter.")]
  private static void RegisterRailPylonTower()
  {
    var prefab = CreatePlaceholderRoot(RailPrefabNames.RailRelaySpire);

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
    var piece = PrefabRegistryHelpers.AddPieceForPrefab(RailPrefabNames.RailRelaySpire, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    prefab.AddComponent<RailPylonTowerComponent>();
    if (prefab.GetComponent<PowerPylon>() == null)
    {
      prefab.AddComponent<PowerPylon>();
    }
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var poleEnabled = IsRailPieceEnabled(RailPrefabNames.RailRelaySpire);
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.RailSystem),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PylonTowerMapIcon),
      Enabled = poleEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailRelaySpire)
    }), poleEnabled);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn rail controller prefab registration adapter.")]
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

}