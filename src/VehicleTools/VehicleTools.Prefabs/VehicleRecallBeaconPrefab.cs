using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using VehicleTools.Components;
using VehicleTools.Config;

namespace VehicleTools.Prefabs;

/// <summary>
/// Registers the buildable Vehicle Recall Beacon (<c>ValheimVehicles_VehicleRecallBeacon</c>).
/// Acts as binding anchor, Priority 1 landing pad, internal Eitr tank, and tool charger.
/// </summary>
public static class VehicleRecallBeaconPrefab
{
  public const string TeleportPointChildName = "teleport_point";
  public const string HandheldPointChildName = "handheld_point";
  public const string HandheldVisualChildName = "recall-beacon-handheld";
  public const string EitrPowerPointTopChildName = "eitr_power_point_top";
  public const string EitrPowerPointBottomChildName = "eitr_power_point_bottom";

  public static bool HasTeleportPoint { get; internal set; }
  public static Vector3 TeleportPointLocalPosition { get; internal set; } = Vector3.zero;
  public static Quaternion TeleportPointLocalRotation { get; internal set; } = Quaternion.identity;
  private static bool _subscribedToRecipeChanges;

  internal static void ResetCachedPoints()
  {
    HasTeleportPoint = false;
    TeleportPointLocalPosition = Vector3.zero;
    TeleportPointLocalRotation = Quaternion.identity;
  }

  public static void UnsubscribeFromRecipeChanges()
  {
    if (_subscribedToRecipeChanges)
    {
      PrefabRecipeConfig.OnRecipeEnabledChanged -= OnRecipeEnabledChanged;
      _subscribedToRecipeChanges = false;
    }
  }

  public static bool IsEnabled()
  {
    return (RecallConfig.EnableVehicleRecallTool == null || RecallConfig.EnableVehicleRecallTool.Value) &&
           PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.VehicleRecallBeacon);
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (prefabName != PrefabNames.VehicleRecallBeacon) return;
    PrefabConfig.UpdatePrefabEnabled(PrefabNames.VehicleRecallBeacon, IsEnabled());
  }

  public static void Register()
  {
    if (RecallConfig.EnableVehicleRecallTool != null && !RecallConfig.EnableVehicleRecallTool.Value)
    {
      return;
    }

    if (!_subscribedToRecipeChanges)
    {
      _subscribedToRecipeChanges = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools") ?? LoadValheimVehicleAssets._bundle;
    GameObject? source = bundle != null ? bundle.LoadAsset<GameObject>("vehicle_recall_beacon.prefab") : null;
    if (source == null || PrefabManager.Instance == null)
    {
      return;
    }

    var prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabNames.VehicleRecallBeacon, source);
    if (prefab == null) return;

    var teleportPoint = Teleport_Patch.FindTeleportPointChild(prefab.transform);
    if (teleportPoint != null)
    {
      HasTeleportPoint = true;
      TeleportPointLocalPosition = teleportPoint.parent == prefab.transform
        ? teleportPoint.localPosition
        : prefab.transform.InverseTransformPoint(teleportPoint.position);
      TeleportPointLocalRotation = teleportPoint.parent == prefab.transform
        ? teleportPoint.localRotation
        : TeleportTargetTrackingCore.InverseSafe(prefab.transform.rotation) * teleportPoint.rotation;
    }
    else
    {
      ResetCachedPoints();
    }

    var handheldPoint = prefab.transform.Find(HandheldPointChildName);
    var handheldVisual = handheldPoint != null ? handheldPoint.Find(HandheldVisualChildName) : null;
    if (handheldVisual != null)
    {
      handheldVisual.gameObject.SetActive(false);
    }

    var piece = prefab.GetComponent<Piece>();
    if (piece == null) piece = prefab.AddComponent<Piece>();
    piece.m_name = "$valheim_vehicles_recall_beacon";
    piece.m_description = "$valheim_vehicles_recall_beacon_desc";
    if (LoadValheimAssets.woodFloorPiece != null)
    {
      piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    }

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    if (prefab.GetComponent<VehicleRecallBeaconComponent>() == null)
    {
      prefab.AddComponent<VehicleRecallBeaconComponent>();
    }

    var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 3);
    if (wnt != null) wnt.m_supports = false;

    PrefabRegistryHelpers.FixCollisionLayers(prefab);
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

    var icon = LoadValheimVehicleAssets.VehicleSprites != null
      ? LoadValheimVehicleAssets.VehicleSprites.GetSprite("vehicle_recall_beacon")
      : null;

    var beaconEnabled = IsEnabled();
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Name = "$valheim_vehicles_recall_beacon",
      Description = "$valheim_vehicles_recall_beacon_desc",
      Icon = icon,
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Structure),
      Enabled = beaconEnabled,
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleRecallBeacon)
    }), beaconEnabled);
  }
}
