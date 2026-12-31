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
    var asset = primaryBundle != null ? primaryBundle.LoadAsset<GameObject>("dock_tie_off.prefab") : null;
    if (asset != null) return asset;

    var coreBundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-core");
    asset = coreBundle != null ? coreBundle.LoadAsset<GameObject>("dock_tie_off.prefab") : null;
    if (asset != null) return asset;

    var toolsBundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools");
    return toolsBundle != null ? toolsBundle.LoadAsset<GameObject>("dock_tie_off.prefab") : null;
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
      LoggerProvider.LogWarning("dock_tie_off.prefab not found in core/tools bundles; creating placeholder Dock Tie-Off prefab.");
      prefab = PlaceholderPrefabBuilder.CreatePlaceholderRoot(PrefabNames.DockAttachpoint);
      PlaceholderPrefabBuilder.AddCubePart(
        prefab.transform,
        "DockClampBody",
        new Vector3(0.5f, 0.226f, 0.14f),
        new Vector3(0.75f, 0.25f, 0.28f),
        new Color(0.45f, 0.34f, 0.24f));
      CreatePlaceholderWrapPoint(prefab.transform, "wrap_point_left", new Vector3(0.33f, 0.21f, 0.14f));
      CreatePlaceholderWrapPoint(prefab.transform, "wrap_point_right", new Vector3(0.678f, 0.21f, 0.14f));
      CreatePlaceholderWrapPoint(prefab.transform, "wrap_point_front", new Vector3(0.504f, 0.21f, 0.286f));
      CreatePlaceholderWrapPoint(prefab.transform, "wrap_point_back", new Vector3(0.504f, 0.21f, 0f));
    }

    var piece = prefab.GetComponent<Piece>();
    if (piece == null)
    {
      piece = prefab.AddComponent<Piece>();
    }
    piece.m_name = "$valheim_vehicles_dock_anchor_point";
    piece.m_description = "$valheim_vehicles_dock_anchor_point_desc";
    if (LoadValheimAssets.woodFloorPiece != null)
    {
      piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    }

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var dockClamp = prefab.GetComponent<VehicleDockClampComponent>();
    if (dockClamp == null)
    {
      dockClamp = prefab.AddComponent<VehicleDockClampComponent>();
    }
    var haulRope = prefab.GetComponent<LineRenderer>();
    if (haulRope == null)
    {
      haulRope = prefab.AddComponent<LineRenderer>();
    }
    ConfigureHaulRopeRenderer(haulRope);
    dockClamp.m_haulRope = haulRope;

    var wearNTear = PrefabRegistryHelpers.SetWearNTear(prefab, 1);
    wearNTear.m_supports = false;

    PrefabRegistryHelpers.FixCollisionLayers(prefab);
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

    var dockIcon = ResolveDockClampIcon();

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

  private static void CreatePlaceholderWrapPoint(Transform parent, string name, Vector3 localPosition)
  {
    var point = new GameObject(name);
    point.transform.SetParent(parent, false);
    point.transform.localPosition = localPosition;
  }

  private static void ConfigureHaulRopeRenderer(LineRenderer lineRenderer)
  {
    lineRenderer.useWorldSpace = true;
    lineRenderer.loop = false;
    lineRenderer.widthMultiplier = 0.05f;
    lineRenderer.enabled = false;

    if (LoadValheimAssets.raftMast != null)
    {
      var baseRope = LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true);
      if (baseRope != null && baseRope.material != null)
      {
        lineRenderer.material = new Material(baseRope.material);
      }
    }
  }

  private static Sprite? ResolveDockClampIcon()
  {
    var sprites = LoadValheimVehicleAssets.VehicleSprites;
    if (sprites == null) return null;

    var icon = sprites.GetSprite("dock_tie_off");
    if (icon != null) return icon;

    icon = sprites.GetSprite(SpriteNames.Dock);
    if (icon != null) return icon;

    return sprites.GetSprite("rope_anchor");
  }
}
