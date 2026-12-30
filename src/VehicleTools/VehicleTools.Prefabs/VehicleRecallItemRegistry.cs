using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using VehicleTools.Config;
using VehicleTools.Integrations;

namespace VehicleTools.Prefabs;

/// <summary>
/// Registers the craftable, 6-level Eitr-charged Vehicle Recall Tool item
/// (<c>ValheimVehicles_VehicleRecallTool</c>).
/// </summary>
public static class VehicleRecallItemRegistry
{
  private static bool _subscribedToRecipeChanges;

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
           PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.VehicleRecallTool);
  }

  private static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (prefabName != PrefabNames.VehicleRecallTool) return;
    if (ItemManager.Instance == null) return;
    var recipe = ItemManager.Instance.GetRecipe(PrefabNames.VehicleRecallTool);
    if (recipe?.Recipe != null)
    {
      recipe.Recipe.m_enabled = IsEnabled();
    }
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

    GameObject? source = null;
    try
    {
      var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools") ?? LoadValheimVehicleAssets._bundle;
      source = bundle != null ? bundle.LoadAsset<GameObject>("vehicle_recall_beacon_handheld.prefab") : null;
    }
    catch
    {
      source = null;
    }

    if (source == null || PrefabManager.Instance == null)
    {
      return;
    }

    var cloned = PrefabManager.Instance.CreateClonedPrefab(PrefabNames.VehicleRecallTool, source);
    if (cloned == null) return;

    var nv = PrefabRegistryHelpers.AddNetViewWithPersistence(cloned);
    if (cloned.GetComponent<ZSyncTransform>() == null)
    {
      var zSync = cloned.AddComponent<ZSyncTransform>();
      zSync.m_syncPosition = true;
      zSync.m_syncRotation = true;
      zSync.m_syncBodyVelocity = false;
    }

    var itemDrop = cloned.GetComponent<ItemDrop>();
    if (itemDrop == null)
    {
      itemDrop = cloned.AddComponent<ItemDrop>();
    }

    if (itemDrop.m_nview == null)
    {
      itemDrop.m_nview = nv;
    }

    if (itemDrop.m_itemData == null)
    {
      itemDrop.m_itemData = new ItemDrop.ItemData();
    }

    if (itemDrop.m_itemData.m_shared == null)
    {
      itemDrop.m_itemData.m_shared = new ItemDrop.ItemData.SharedData();
    }

    var shared = itemDrop.m_itemData.m_shared;
    shared.m_name = "$valheim_vehicles_recall_tool";
    shared.m_description = "$valheim_vehicles_recall_tool_desc";
    shared.m_itemType = ItemDrop.ItemData.ItemType.Tool;
    shared.m_buildPieces = null;
    shared.m_animationState = ItemDrop.ItemData.AnimationState.OneHanded;
    shared.m_equipDuration = 0.2f;
    shared.m_useDurability = true;
    shared.m_maxDurability = 100f;
    shared.m_durabilityPerLevel = 0f;
    shared.m_maxQuality = RecallConfig.MaxToolQuality != null ? RecallConfig.MaxToolQuality.Value : 6;
    shared.m_destroyBroken = false;
    shared.m_canBeReparied = false;
    shared.m_weight = 1.0f;

    Sprite? sprite = null;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
    {
      sprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite("vehicle_recall_beacon_handheld");
      if (sprite == null)
      {
        sprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite("vehicle_recall_tool");
      }

      if (sprite == null)
      {
        sprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite("vehicle_recall_beacon");
      }
    }

    if (sprite != null)
    {
      shared.m_icons = new[] { sprite };
    }

    var toolEnabled = IsEnabled();
    var itemConfig = new ItemConfig
    {
      Name = "$valheim_vehicles_recall_tool",
      Description = "$valheim_vehicles_recall_tool_desc",
      CraftingStation = "forge",
      RepairStation = "",
      MinStationLevel = 1,
      Enabled = toolEnabled,
      Icon = sprite,
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleRecallTool)
    };

    ItemManager.Instance.AddItem(new CustomItem(cloned, true, itemConfig));
  }
}
