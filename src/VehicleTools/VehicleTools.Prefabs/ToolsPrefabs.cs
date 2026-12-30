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
    VehicleHaulHandlePrefabRegistry.Register();
    VehicleRecallItemRegistry.Register();
    VehicleRecallBeaconPrefab.Register();
  }
}
