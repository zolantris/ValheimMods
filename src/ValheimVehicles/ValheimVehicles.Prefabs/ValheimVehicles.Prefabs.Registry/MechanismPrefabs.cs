using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;

namespace ValheimVehicles.Prefabs.Registry;

/**
 * example registry of a prefab
 */
[ExcludeFromCodeCoverage]
public class MechanismPrefabs : RegisterPrefab<MechanismPrefabs>
{
  private static bool _recipeListenerRegistered;

  private static readonly HashSet<string> MechanismPrefabNames =
  [
    PrefabNames.Mechanism_Power_Storage_Eitr,
    PrefabNames.Mechanism_Power_Source_Eitr,
    PrefabNames.Mechanism_Power_Conduit_Charge_Plate,
    PrefabNames.Mechanism_Power_Conduit_Drain_Plate,
    PrefabNames.Mechanism_Power_Pylon,
    PrefabNames.Mechanism_ToggleSwitch
  ];

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (!MechanismPrefabNames.Contains(prefabName)) return;
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(prefabName);
    if (piece?.Piece != null)
    {
      var isEnabled = PrefabRecipeConfig.IsRecipeEnabled(prefabName);
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated {prefabName} enabled: {isEnabled}");
    }
  }
  private void RegisterPowerStorageEitr()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_Power_Storage_Eitr,
      LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Storage_Eitr, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_power_storage_eitr",
      Description = "$valheim_vehicles_mechanism_power_storage_eitr_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .Power_Storage_Icon)
    });
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Storage_Eitr, prefab);

    // main toggle switch.
    prefab.AddComponent<PowerStorageBridge>();
    prefab.AddComponent<PowerHoverComponent>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_Power_Storage_Eitr),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Storage_Eitr)
    }));
  }

  private void RegisterPowerSourceEitr()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_Power_Source_Eitr,
      LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Source_Eitr, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_power_source_eitr",
      Description = "$valheim_vehicles_mechanism_power_source_eitr_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .Power_Source_Icon)
    });
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Source_Eitr, prefab);

    // todo set values based on a config for these prefabs.
    var powerSource = prefab.AddComponent<PowerSourceBridge>();
    // var powerStorage = prefab.AddComponent<PowerStorageComponentIntegration>();
    prefab.AddComponent<PowerHoverComponent>();

    // powerSource.Logic.IsStorage = true;
    // powerStorage.Logic.IsSource = true;

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_Power_Source_Eitr),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Source_Eitr)
    }));
  }

  private void RegisterPowerChargePlate()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_Power_Conduit_Charge_Plate,
      LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Conduit_Charge_Plate, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_power_charge_plate",
      Description = "$valheim_vehicles_mechanism_power_charge_plate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .MechanismActivatorPlate)
    });
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Conduit_Charge_Plate, prefab);
    // conduit plate modes are determined by the prefab name.
    prefab.AddComponent<PowerConduitPlateBridge>();
    prefab.AddComponent<PowerConduitHover>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_Power_Conduit_Charge_Plate),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Conduit_Charge_Plate)
    }));
  }

  private void RegisterPowerDrainPlate()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_Power_Conduit_Drain_Plate,
      LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Conduit_Drain_Plate, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_power_drain_plate",
      Description = "$valheim_vehicles_mechanism_power_drain_plate_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .MechanismActivatorPlate)
    });
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Conduit_Drain_Plate, prefab);

    // conduit plate modes are determined by the prefab name.
    prefab.AddComponent<PowerConduitPlateBridge>();
    prefab.AddComponent<PowerConduitHover>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_Power_Conduit_Drain_Plate),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Conduit_Drain_Plate)
    }));
  }

  // private void RegisterCoalEngine()
  // {
  //   var prefab = PrefabManager.Instance.CreateClonedPrefab(
  //     PrefabNames.Mechanism_Power_Source_Coal,
  //     LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr);
  //
  //   PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
  //   PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Source_Coal, new PrefabRegistryHelpers.PieceData
  //   {
  //     Name = "$valheim_vehicles_mechanism_engine_coal",
  //     Description = "$valheim_vehicles_mechanism_engine_coal_desc",
  //     Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
  //       .PowerSourceCoal)
  //   });
  //   PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Source_Coal, prefab);
  //
  //   // main toggle switch.
  //   prefab.AddComponent<VehicleEngineIntegration>();
  //
  //   PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
  //   {
  //     PieceTable = PrefabRegistryController.GetPieceTableName(),
  //     Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
  //     Enabled = true,
  //     Requirements =
  //     [
  //       new RequirementConfig
  //       {
  //         Amount = 2,
  //         Item = "Iron",
  //         Recover = true
  //       },
  //       new RequirementConfig
  //       {
  //         Amount = 4,
  //         Item = "Wood",
  //         Recover = true
  //       }
  //     ]
  //   }));
  // }


  /// <summary>
  /// Todo an alternative way to add any command via placement. The item must not have a ZDO and must be a Temp netview.
  /// </summary>
  private static void CreateCommandPrefabAction()
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(
      "ValheimVehicles_CommandsMenuToggleOnPlace", false);

    PrefabRegistryHelpers.AddTempNetView(prefab);
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Pylon, prefab);
  }

  private void RegisterPowerPylonPrefab()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_Power_Pylon,
      LoadValheimVehicleAssets.Mechanism_PowerPylon);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab);
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_Power_Pylon, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_power_pylon",
      Description = "$valheim_vehicles_mechanism_power_pylon_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .PowerPylon)
    });
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_Power_Pylon, prefab);

    // main toggle switch.
    prefab.AddComponent<PowerPylonComponentIntegration>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_Power_Pylon),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Pylon)
    }));
  }


  // ToggleSwitch and possibly a register multi-level switches
  private void RegisterToggleSwitch()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_ToggleSwitch,
      LoadValheimVehicleAssets.Mechanism_Switch);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab, AnimatedLeverMechanism.GetSnappointsContainer(prefab));
    PrefabRegistryHelpers.SetWearNTear(prefab);
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_ToggleSwitch, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_toggle_switch",
      Description = "$valheim_vehicles_mechanism_toggle_switch_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .MechanismSwitch)
    });

    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_ToggleSwitch, prefab);

    // main toggle switch.
    prefab.AddComponent<MechanismSwitch>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_ToggleSwitch),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_ToggleSwitch)
    }));
  }

  public override void OnRegister()
  {
    if (!_recipeListenerRegistered)
    {
      _recipeListenerRegistered = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterToggleSwitch();

    RegisterPowerPylonPrefab();
    // RegisterCoalEngine();
    RegisterPowerSourceEitr();
    RegisterPowerStorageEitr();

    RegisterPowerDrainPlate();
    RegisterPowerChargePlate();

    LoggerProvider.LogInfo($"Registering PowerStorageComponentIntegration prefab at: {Time.time}");
  }
}