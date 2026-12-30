using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;

public class VehicleHaulHandlePrefabRegistry : RegisterPrefab<VehicleHaulHandlePrefabRegistry>
{
  public override void OnRegister()
  {
    RegisterVehicleHaulHandle();
  }

  private static void RegisterVehicleHaulHandle()
  {
    var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools") ?? LoadValheimVehicleAssets._bundle;
    var prefab =
      PrefabManager.Instance.CreateClonedPrefab(PrefabNames.VehicleHaulHandle,
        bundle.LoadAsset<GameObject>("anchor_rope.prefab"));

    var piece = prefab.AddComponent<Piece>();
    piece.m_name = "$valheim_vehicles_haul_handle";
    piece.m_description = "$valheim_vehicles_haul_handle_desc";
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var haulHandleComponent = prefab.AddComponent<VehicleHaulHandleComponent>();
    var baseRope = LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true);

    haulHandleComponent.m_rope = prefab.AddComponent<LineRenderer>();
    haulHandleComponent.m_rope.material = new Material(baseRope.material);
    haulHandleComponent.m_rope.widthMultiplier = 0.05f;
    haulHandleComponent.m_rope.enabled = false;

    var wearNTear = PrefabRegistryHelpers.SetWearNTear(prefab, 1);
    wearNTear.m_supports = false;

    PrefabRegistryHelpers.FixCollisionLayers(prefab);
    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Description = "$valheim_vehicles_haul_handle_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite("rope_anchor"),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Structure),
      Enabled = true,
      Requirements =
      [
        new RequirementConfig
        {
          Amount = 2,
          Item = "Wood",
          Recover = true
        }
      ]
    }));
  }
}
