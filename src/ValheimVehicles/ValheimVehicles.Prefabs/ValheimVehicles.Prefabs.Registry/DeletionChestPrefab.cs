using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers the dedicated high-capacity Vehicle Deletion Chest prefab
/// (<see cref="PrefabNames.VehicleDeletionChest"/>) spawned when a vehicle
/// self-destructs to safely hold refunded build materials and onboard loot.
/// </summary>
[ExcludeFromCodeCoverage]
public class DeletionChestPrefab : RegisterPrefab<DeletionChestPrefab>
{
  public override void OnRegister()
  {
    var sourcePrefab = PrefabManager.Instance.GetPrefab("piece_chest_blackmetal") ??
                       PrefabManager.Instance.GetPrefab("piece_chest");

    if (sourcePrefab == null)
    {
      LoggerProvider.LogWarning("[DeletionChestPrefab] Could not find vanilla chest prefab to clone.");
      return;
    }

    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.VehicleDeletionChest,
      sourcePrefab);

    if (prefab == null) return;

    var container = prefab.GetComponent<Container>();
    if (container != null)
    {
      container.m_name = "$valheim_vehicles_deletion_chest";
      container.m_width = DeletionChestPacker.DefaultChestWidth;
      container.m_height = DeletionChestPacker.DefaultChestHeight;
      container.m_checkGuardStone = false;
    }

    var piece = prefab.GetComponent<Piece>();
    if (piece != null)
    {
      piece.m_name = "$valheim_vehicles_deletion_chest";
      piece.m_description = "$valheim_vehicles_deletion_chest_desc";
      piece.m_resources = System.Array.Empty<Piece.Requirement>();
    }

    var wnt = prefab.GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_noRoofWear = false;
      wnt.m_noSupportWear = false;
    }

    PrefabManager.Instance.AddPrefab(prefab);
  }
}
