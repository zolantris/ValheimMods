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
      PowerPrefabNames.Mechanism_Power_Pylon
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
      if (PieceManager.Instance == null) return;
      var piece = PieceManager.Instance.GetPiece(prefabName);
      if (piece?.Piece != null)
      {
        var isEnabled = PowerRuntimeHost.IsRecipeEnabledProvider != null
          ? PowerRuntimeHost.IsRecipeEnabledProvider(prefabName)
          : true;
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
      if (!_recipeListenerRegistered && PowerRuntimeHost.SubscribeRecipeChanged != null)
      {
        _recipeListenerRegistered = true;
        PowerRuntimeHost.SubscribeRecipeChanged.Invoke(OnRecipeEnabledChanged);
      }

      var registeredAny = false;
      registeredAny |= RegisterPowerPylonPrefab();
      registeredAny |= RegisterPowerSourceEitr();
      registeredAny |= RegisterPowerStorageEitr();
      registeredAny |= RegisterPowerDrainPlate();
      registeredAny |= RegisterPowerChargePlate();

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
        : "Power";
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
        if (PowerRuntimeHost.PowerCategoryNameProvider == null)
        {
          PieceManager.Instance.AddPieceCategory(pieceTable, category);
        }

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
  }
}
