using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the canonical <c>ValheimVehicles_DockAttachpoint</c> dock clamp prefab
/// natively inside <c>VehicleCore</c> so vehicle and station docking work standalone
/// without requiring <c>VehicleTools</c>.
/// </summary>
public class DockClampPrefabs : RegisterPrefab<DockClampPrefabs>
{
  private static bool _recipeListenerRegistered;

  public override void OnRegister()
  {
    if (!_recipeListenerRegistered)
    {
      _recipeListenerRegistered = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterDockClampPrefab();
  }

  public static bool IsDockClampEnabled()
  {
    return PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.DockAttachpoint);
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (prefabName != PrefabNames.DockAttachpoint) return;
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(PrefabNames.DockAttachpoint);
    if (piece?.Piece != null)
    {
      piece.Piece.m_enabled = IsDockClampEnabled();
    }
  }

  internal static GameObject? ResolveDockClampAsset()
  {
    var primaryBundle = LoadValheimVehicleAssets._bundle;
    var asset = primaryBundle != null ? primaryBundle.LoadAsset<GameObject>("anchor_dock.prefab") : null;
    if (asset != null) return asset;

    var toolsBundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools");
    return toolsBundle != null ? toolsBundle.LoadAsset<GameObject>("anchor_dock.prefab") : null;
  }

  private static void RegisterDockClampPrefab()
  {
    var asset = ResolveDockClampAsset();
    GameObject prefab;
    if (asset != null)
    {
      prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabNames.DockAttachpoint, asset);
    }
    else
    {
      LoggerProvider.LogWarning("anchor_dock.prefab not found in core/tools bundles; creating placeholder Dock Clamp prefab.");
      prefab = PlaceholderPrefabBuilder.CreatePlaceholderRoot(PrefabNames.DockAttachpoint);
      PlaceholderPrefabBuilder.AddCubePart(
        prefab.transform,
        "DockClampBody",
        new Vector3(0f, 0.25f, 0f),
        new Vector3(0.6f, 0.5f, 0.6f),
        new Color(0.35f, 0.38f, 0.42f));
      var attachPoint = new GameObject("attachpoint");
      attachPoint.transform.SetParent(prefab.transform, false);
      attachPoint.transform.localPosition = new Vector3(0f, 0.25f, 0.35f);
    }

    var piece = prefab.GetComponent<Piece>() ?? prefab.AddComponent<Piece>();
    piece.m_name = "$valheim_vehicles_dock_anchor_point";
    piece.m_description = "$valheim_vehicles_dock_anchor_point_desc";

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    if (prefab.GetComponent<VehicleDockClampComponent>() == null)
    {
      prefab.AddComponent<VehicleDockClampComponent>();
    }

    var wearNTear = PrefabRegistryHelpers.SetWearNTear(prefab, 3);
    wearNTear.m_supports = false;

    PrefabRegistryHelpers.FixCollisionLayers(prefab);
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

    var dockIcon = LoadValheimVehicleAssets.VehicleSprites != null
      ? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock)
      : null;

    var enabled = IsDockClampEnabled();
    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Name = "$valheim_vehicles_dock_anchor_point",
      Description = "$valheim_vehicles_dock_anchor_point_desc",
      Icon = dockIcon,
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Structure),
      Enabled = enabled,
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.DockAttachpoint)
    }), enabled);
  }
}
