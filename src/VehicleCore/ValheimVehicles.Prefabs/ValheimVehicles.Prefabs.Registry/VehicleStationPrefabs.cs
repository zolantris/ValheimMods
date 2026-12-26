using System.Diagnostics.CodeAnalysis;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the centralized Vehicle Station prefab under the Vehicles hammer category.
/// Decoupled from RailConfig.EnableRailPrefabs so all vehicle types can use station
/// fabrication, scrapping, docking, and map features independently.
/// </summary>
public class VehicleStationPrefabs : RegisterPrefab<VehicleStationPrefabs>
{
  private static bool _recipeListenerRegistered;

  public override void OnRegister()
  {
    if (!_recipeListenerRegistered)
    {
      _recipeListenerRegistered = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    PrefabRegistryController.AddPrefabAlias("ValheimVehicles_RailStation", PrefabNames.VehicleStation);
    RegisterPieceData();
    RegisterVehicleStation();
  }

  public static bool IsVehicleStationEnabled()
  {
    return PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.VehicleStation);
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (prefabName != PrefabNames.VehicleStation) return;
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(PrefabNames.VehicleStation);
    if (piece?.Piece != null)
    {
      var isEnabled = IsVehicleStationEnabled();
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated Vehicle Station enabled: {isEnabled}");
    }
  }

  private static void RegisterPieceData()
  {
    var stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStation);
    if (stationIcon == null) stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock);

    PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.VehicleStation] = new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_vehicle_station",
      Description = "$valheim_vehicles_vehicle_station_desc",
      Icon = stationIcon
    };
  }

  private static void RegisterVehicleStation()
  {
    GameObject prefab;
    if (LoadValheimVehicleAssets.VehicleStation != null)
    {
      prefab = PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.VehicleStation,
        LoadValheimVehicleAssets.VehicleStation);
      PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

      var embeddedPylon = prefab.transform.Find("pylon_tower");
      if (embeddedPylon != null) RailServiceRegistry.Current.ConfigureStationPylonChild(embeddedPylon.gameObject);

      EmbeddedMechanismSwitch.AttachToChild(prefab.transform);
    }
    else
    {
      prefab = PlaceholderPrefabBuilder.CreatePlaceholderRoot(PrefabNames.VehicleStation);

      PlaceholderPrefabBuilder.AddCubePart(prefab.transform, "StationPlatform", new Vector3(0f, 0.2f, 0f), new Vector3(4f, 0.4f, 4f),
        new Color(0.25f, 0.28f, 0.34f));
      PlaceholderPrefabBuilder.AddCubePart(prefab.transform, "StationTerminal", new Vector3(-1.4f, 1.1f, 0f), new Vector3(0.6f, 1.4f, 0.6f),
        new Color(0.2f, 0.78f, 0.88f));
      PlaceholderPrefabBuilder.AddCubePart(prefab.transform, "BoardingEdgeStrip", new Vector3(1.9f, 0.42f, 0f), new Vector3(0.22f, 0.08f, 3.9f),
        new Color(0.95f, 0.72f, 0.18f), false);

      RailServiceRegistry.Current.AttachStationPylonChild(prefab.transform, "StationPylonForwarder", new Vector3(-1.4f, 0.4f, 0f));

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
    var piece = PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.VehicleStation, prefab);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    prefab.AddComponent<global::ValheimVehicles.Integrations.RailSystem.VehicleStationComponent>();
    PowerConsumerHookRegistry.AttachPylon(prefab);
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    var stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStation);
    if (stationIcon == null) stationIcon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock);

    var stationEnabled = IsVehicleStationEnabled();
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
      Icon = stationIcon,
      Enabled = stationEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleStation)
    }), stationEnabled);
  }
}
