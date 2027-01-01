using PowerSystem.Components;
using PowerSystem.Integrations;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Prefabs
{
  /// <summary>
  /// Standalone prefab registry for all PowerSystem pieces (storage, source, charge/drain plates, pylon).
  /// Uses <see cref="PowerRuntimeHost"/> so <c>PowerSystem</c> carries zero compile-time dependency
  /// on <c>VehicleCore</c>, while seamlessly integrating with VehicleCore's hammer table, recipes,
  /// and asset bundle when both mods are installed.
  /// </summary>
  public sealed class PowerSystemPrefabs
  {
    public static PowerSystemPrefabs Instance { get; } = new PowerSystemPrefabs();

    public string ModuleId => "PowerSystem";
    public string ModGuid => "zolantris.PowerSystem";
    public int LoadOrder => 100;

    private static bool _recipeListenerRegistered;
    public static bool HasRegisteredPrefabs { get; private set; }

    private static readonly HashSet<string> PowerPrefabNamesSet =
    [
      PowerPrefabNames.Mechanism_Power_Storage_Eitr,
      PowerPrefabNames.Mechanism_Power_Source_Eitr,
      PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate,
      PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate,
      PowerPrefabNames.Mechanism_Power_Pylon,
      PowerPrefabNames.Mechanism_Power_Shield_Generator,
      PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome,
      PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4,
      PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8,
      PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom,
      PowerPrefabNames.Item_Power_Shield_Remote
    ];

    internal static void ResetListenerForTests()
    {
      if (_recipeListenerRegistered)
      {
        PowerRuntimeHost.UnsubscribeRecipeChanged?.Invoke(OnRecipeEnabledChanged);
        _recipeListenerRegistered = false;
      }
      HasRegisteredPrefabs = false;
    }

    internal static void OnRecipeEnabledChanged(string prefabName, bool _)
    {
      if (!PowerPrefabNamesSet.Contains(prefabName)) return;
      var isEnabled = PowerRuntimeHost.IsRecipeEnabledProvider != null
        ? PowerRuntimeHost.IsRecipeEnabledProvider(prefabName)
        : true;

      if (prefabName == PowerPrefabNames.Item_Power_Shield_Remote)
      {
        if (ItemManager.Instance == null) return;
        var recipe = ItemManager.Instance.GetRecipe(prefabName);
        if (recipe?.Recipe != null)
        {
          recipe.Recipe.m_enabled = isEnabled;
          LoggerProvider.LogMessage($"Updated {prefabName} enabled: {isEnabled}");
        }
        return;
      }

      if (PieceManager.Instance == null) return;
      var piece = PieceManager.Instance.GetPiece(prefabName);
      if (piece?.Piece != null)
      {
        piece.Piece.m_enabled = isEnabled;
        LoggerProvider.LogMessage($"Updated {prefabName} enabled: {isEnabled}");
      }
    }

    public void RegisterPrefabsIfNeeded()
    {
      if (HasRegisteredPrefabs) return;
      RegisterPrefabs();
    }

    public void RegisterPrefabs()
    {
      if (!_recipeListenerRegistered)
      {
        _recipeListenerRegistered = true;
        PowerRuntimeHost.SubscribeRecipeChanged?.Invoke(OnRecipeEnabledChanged);
      }

      var registeredAny = false;
      registeredAny |= RegisterPowerPylonPrefab();
      registeredAny |= RegisterPowerSourceEitr();
      registeredAny |= RegisterPowerStorageEitr();
      registeredAny |= RegisterPowerDrainPlate();
      registeredAny |= RegisterPowerChargePlate();
      registeredAny |= RegisterPowerShieldGenerator();
      registeredAny |= RegisterPowerShieldEmitterDome();
      registeredAny |= RegisterPowerShieldEmitter4x4();
      registeredAny |= RegisterPowerShieldEmitter8x8();
      registeredAny |= RegisterPowerShieldEmitterCustom();
      registeredAny |= RegisterPowerShieldRemoteItem();

      if (registeredAny)
      {
        HasRegisteredPrefabs = true;
      }

      LoggerProvider.LogInfo($"Registered PowerSystem prefabs at: {Time.time}");
    }

    private static GameObject? CreatePowerPrefab(string prefabName, string assetKey)
    {
      var template = PowerRuntimeHost.PrefabAssetProvider != null
        ? PowerRuntimeHost.PrefabAssetProvider(assetKey)
        : null;
      if (template == null)
      {
        LoggerProvider.LogWarning($"[PowerSystem] Asset '{assetKey}' unavailable for prefab '{prefabName}'; skipping registration.");
        return null;
      }

      return PrefabManager.Instance.CreateClonedPrefab(prefabName, template);
    }

    private static void PrepareAndAddPiece(
      string prefabName,
      GameObject prefab,
      string displayName,
      string description,
      string spriteKey,
      Action<GameObject> attachComponents,
      bool hoistSnapPoints = false)
    {
      if (hoistSnapPoints)
      {
        PowerRuntimeHost.HoistSnapPointsHandler?.Invoke(prefab);
      }

      var icon = PowerRuntimeHost.SpriteAssetProvider != null
        ? PowerRuntimeHost.SpriteAssetProvider(spriteKey)
        : null;

      if (PowerRuntimeHost.PreparePiecePrefabHandler != null)
      {
        PowerRuntimeHost.PreparePiecePrefabHandler(prefabName, prefab, displayName, description, icon);
      }
      else
      {
        var nview = prefab.GetComponent<ZNetView>();
        if (nview == null) nview = prefab.AddComponent<ZNetView>();
        nview.m_persistent = true;

        var piece = prefab.GetComponent<Piece>();
        if (piece == null) piece = prefab.AddComponent<Piece>();
        piece.m_name = displayName;
        piece.m_description = description;
        if (icon != null) piece.m_icon = icon;
      }

      attachComponents(prefab);

      var pieceTable = PowerRuntimeHost.PieceTableNameProvider != null
        ? PowerRuntimeHost.PieceTableNameProvider()
        : "Hammer";
      var category = PowerRuntimeHost.PowerCategoryNameProvider != null
        ? PowerRuntimeHost.PowerCategoryNameProvider()
        : "Misc";
      var enabled = PowerRuntimeHost.IsRecipeEnabledProvider != null
        ? PowerRuntimeHost.IsRecipeEnabledProvider(prefabName)
        : true;
      var requirements = PowerRuntimeHost.RecipeRequirementsProvider?.Invoke(prefabName) as RequirementConfig[]
        ?? Array.Empty<RequirementConfig>();

      var customPiece = new CustomPiece(prefab, true, new PieceConfig
      {
        PieceTable = pieceTable,
        Category = category,
        Icon = icon,
        Enabled = enabled,
        Requirements = requirements
      });

      if (PowerRuntimeHost.AddCustomPieceHandler != null)
      {
        PowerRuntimeHost.AddCustomPieceHandler(customPiece, enabled);
      }
      else if (PieceManager.Instance != null)
      {
        PieceManager.Instance.AddPiece(customPiece);
      }
    }

    private bool RegisterPowerStorageEitr()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Storage_Eitr, "Mechanism_Power_Storage_Eitr");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Storage_Eitr,
        prefab,
        "$valheim_vehicles_mechanism_power_storage_eitr",
        "$valheim_vehicles_mechanism_power_storage_eitr_desc",
        "power_storage",
        go =>
        {
          go.AddComponent<PowerStorageBridge>();
          go.AddComponent<PowerHoverComponent>();
        });
      return true;
    }

    private bool RegisterPowerSourceEitr()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Source_Eitr, "Mechanism_Power_Source_Eitr");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Source_Eitr,
        prefab,
        "$valheim_vehicles_mechanism_power_source_eitr",
        "$valheim_vehicles_mechanism_power_source_eitr_desc",
        "power_source",
        go =>
        {
          go.AddComponent<PowerSourceBridge>();
          go.AddComponent<PowerHoverComponent>();
        });
      return true;
    }

    private bool RegisterPowerChargePlate()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate, "Mechanism_Power_Activator_Plate");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate,
        prefab,
        "$valheim_vehicles_mechanism_power_charge_plate",
        "$valheim_vehicles_mechanism_power_charge_plate_desc",
        "mechanism_activator_plate",
        go =>
        {
          go.AddComponent<PowerConduitPlateBridge>();
          go.AddComponent<PowerConduitHover>();
        });
      return true;
    }

    private bool RegisterPowerDrainPlate()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate, "Mechanism_Power_Activator_Plate");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate,
        prefab,
        "$valheim_vehicles_mechanism_power_drain_plate",
        "$valheim_vehicles_mechanism_power_drain_plate_desc",
        "mechanism_activator_plate",
        go =>
        {
          go.AddComponent<PowerConduitPlateBridge>();
          go.AddComponent<PowerConduitHover>();
        });
      return true;
    }

    private bool RegisterPowerPylonPrefab()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Pylon, "Mechanism_PowerPylon");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Pylon,
        prefab,
        "$valheim_vehicles_mechanism_power_pylon",
        "$valheim_vehicles_mechanism_power_pylon_desc",
        "mechanism_power_pylon",
        go => go.AddComponent<PowerPylonComponentIntegration>(),
        hoistSnapPoints: true);
      return true;
    }

    private bool RegisterPowerShieldGenerator()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Shield_Generator, "Mechanism_Power_Shield_Generator");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Shield_Generator,
        prefab,
        PowerLocalization.Key_ShieldGeneratorName,
        PowerLocalization.Key_ShieldGeneratorDesc,
        "mechanism_power_shield_generator",
        go => go.AddComponent<PowerShieldGeneratorBridge>());
      return true;
    }

    private bool RegisterPowerShieldEmitterDome()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, "Mechanism_Power_Shield_Emitter_Dome");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome,
        prefab,
        PowerLocalization.Key_ShieldEmitterDomeName,
        PowerLocalization.Key_ShieldEmitterDomeDesc,
        "mechanism_power_shield_emitter_dome",
        go => go.AddComponent<PowerShieldEmitterBridge>());
      return true;
    }

    private bool RegisterPowerShieldEmitter4x4()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4, "Mechanism_Power_Shield_Emitter_4x4");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4,
        prefab,
        PowerLocalization.Key_ShieldEmitter4x4Name,
        PowerLocalization.Key_ShieldEmitter4x4Desc,
        "mechanism_power_shield_emitter_4x4",
        go => go.AddComponent<PowerShieldEmitterBridge>(),
        hoistSnapPoints: true);
      return true;
    }

    private bool RegisterPowerShieldEmitter8x8()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8, "Mechanism_Power_Shield_Emitter_8x8");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8,
        prefab,
        PowerLocalization.Key_ShieldEmitter8x8Name,
        PowerLocalization.Key_ShieldEmitter8x8Desc,
        "mechanism_power_shield_emitter_8x8",
        go => go.AddComponent<PowerShieldEmitterBridge>(),
        hoistSnapPoints: true);
      return true;
    }

    private bool RegisterPowerShieldEmitterCustom()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom, "Mechanism_Power_Shield_Emitter_Custom");
      if (prefab == null) return false;

      PrepareAndAddPiece(
        PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom,
        prefab,
        PowerLocalization.Key_ShieldEmitterCustomName,
        PowerLocalization.Key_ShieldEmitterCustomDesc,
        "mechanism_power_shield_emitter_custom",
        go => go.AddComponent<PowerShieldEmitterBridge>());
      return true;
    }

    private bool RegisterPowerShieldRemoteItem()
    {
      var prefab = CreatePowerPrefab(PowerPrefabNames.Item_Power_Shield_Remote, "Item_Power_Shield_Remote");
      if (prefab == null) return false;

      var nview = prefab.GetComponent<ZNetView>();
      if (nview == null) nview = prefab.AddComponent<ZNetView>();
      nview.m_persistent = true;

      if (prefab.GetComponent<ZSyncTransform>() == null)
      {
        var zSync = prefab.AddComponent<ZSyncTransform>();
        zSync.m_syncPosition = true;
        zSync.m_syncRotation = true;
        zSync.m_syncBodyVelocity = false;
      }

      var itemDrop = prefab.GetComponent<ItemDrop>();
      if (itemDrop == null) itemDrop = prefab.AddComponent<ItemDrop>();
      if (itemDrop.m_nview == null) itemDrop.m_nview = nview;
      itemDrop.m_itemData ??= new ItemDrop.ItemData();
      itemDrop.m_itemData.m_shared ??= new ItemDrop.ItemData.SharedData();

      var icon = PowerRuntimeHost.SpriteAssetProvider != null
        ? PowerRuntimeHost.SpriteAssetProvider("item_power_shield_remote")
        : null;

      var shared = itemDrop.m_itemData.m_shared;
      shared.m_name = PowerLocalization.Key_ShieldRemoteName;
      shared.m_description = PowerLocalization.Key_ShieldRemoteDesc;
      shared.m_itemType = ItemDrop.ItemData.ItemType.Tool;
      shared.m_buildPieces = null;
      shared.m_animationState = ItemDrop.ItemData.AnimationState.OneHanded;
      shared.m_equipDuration = 0.2f;
      shared.m_useDurability = false;
      shared.m_maxQuality = 1;
      shared.m_weight = 0.5f;
      if (icon != null)
      {
        shared.m_icons = new[] { icon };
      }

      var enabled = PowerRuntimeHost.IsRecipeEnabledProvider != null
        ? PowerRuntimeHost.IsRecipeEnabledProvider(PowerPrefabNames.Item_Power_Shield_Remote)
        : true;
      var requirements = PowerRuntimeHost.RecipeRequirementsProvider?.Invoke(PowerPrefabNames.Item_Power_Shield_Remote) as RequirementConfig[]
        ?? new[]
        {
          new RequirementConfig { Item = "BlackMetal", Amount = 2, Recover = false },
          new RequirementConfig { Item = "Eitr", Amount = 2, Recover = false }
        };

      var itemConfig = new ItemConfig
      {
        Name = PowerLocalization.Key_ShieldRemoteName,
        Description = PowerLocalization.Key_ShieldRemoteDesc,
        CraftingStation = "piece_workbench",
        MinStationLevel = 1,
        Enabled = enabled,
        Icon = icon,
        Requirements = requirements
      };

      if (ItemManager.Instance != null)
      {
        ItemManager.Instance.AddItem(new CustomItem(prefab, true, itemConfig));
      }
      return true;
    }
  }
}
