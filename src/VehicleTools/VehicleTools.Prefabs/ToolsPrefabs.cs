using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;

namespace VehicleTools.Prefabs;

/// <summary>
/// Registers all VehicleTools prefabs (player harness, rope anchor, rope ladder, dock attachment)
/// behind <see cref="IPrefabModule"/>.
/// </summary>
public sealed class ToolsPrefabs : IPrefabModule
{
  public const string Id = "VehicleTools";
  public string ModuleId => Id;
  public string ModGuid => VehicleToolsPlugin.ModGuid;
  public int LoadOrder => 104;

  public static ToolsPrefabs Instance { get; } = new();

  public void RegisterPrefabs() => Register();

  public void Register()
  {
    HarnessMechanismPrefab.Register();
    RopeAnchorPrefabRegistry.Register();
    RopeLadderPrefabRegistry.Register();
    RegisterAnchorDockingAttachment();
  }

  public static void RegisterAnchorDockingAttachment()
  {
    var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools") ?? LoadValheimVehicleAssets._bundle;
    var asset = bundle != null
      ? bundle.LoadAsset<GameObject>("anchor_dock.prefab")
      : null;
    if (asset == null)
    {
      LoggerProvider.LogError("error loading DockAnchor prefab");
      return;
    }

    var prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabNames.DockAttachpoint, asset);
    var mbRopeAnchorPrefabPiece = prefab.AddComponent<Piece>();
    mbRopeAnchorPrefabPiece.m_name = "$valheim_vehicles_dock_anchor_point";
    mbRopeAnchorPrefabPiece.m_description = "$valheim_vehicles_dock_anchor_point_desc";

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var ropeAnchorComponent = prefab.AddComponent<RopeAnchorComponent>();
    var baseRope = LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true);

    ropeAnchorComponent.m_rope = prefab.AddComponent<LineRenderer>();
    ropeAnchorComponent.m_rope.material = new Material(baseRope.material);
    ropeAnchorComponent.m_rope.widthMultiplier = 0.2f;
    ropeAnchorComponent.m_rope.enabled = false;

    var ropeAnchorComponentWearNTear = PrefabRegistryHelpers.SetWearNTear(prefab, 3);
    ropeAnchorComponentWearNTear.m_supports = false;

    PrefabRegistryHelpers.FixCollisionLayers(prefab);
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Name = "$valheim_vehicles_dock_anchor_point",
      Description = "$valheim_vehicles_dock_anchor_point_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.Dock),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Structure),
      Enabled = true,
      Requirements =
      [
        new RequirementConfig
        {
          Amount = 2,
          Item = "Iron",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 4,
          Item = "IronNails",
          Recover = true
        }
      ]
    }));
  }
}
