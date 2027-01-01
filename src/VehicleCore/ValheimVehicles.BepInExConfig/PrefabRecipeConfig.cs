using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Jotunn.Configs;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Modules;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class PrefabRecipeConfig : BepInExBaseConfig<PrefabRecipeConfig>
{
  private const string BaseSectionName = "RecipeConfig";
  private const string SectionNameRecipeEnabled = "RecipeConfig: Enabled";
  private const string SectionNameHullMaterial = "RecipeConfig: HullMaterial";
  private const string HullMaterialRecipePrefix = "hull_base_recipe_";

  public sealed class RecipeTierRange
  {
    public int MinQuality { get; }
    public int MaxQuality { get; }
    public RequirementConfig[] Requirements { get; }

    public RecipeTierRange(int minQuality, int maxQuality, RequirementConfig[] requirements)
    {
      MinQuality = minQuality;
      MaxQuality = maxQuality;
      Requirements = requirements;
    }
  }

  /// <summary>
  /// Default tiered recipe strings using the format:
  /// <c>Min-Max:Item,Amount[,Recover][,AmountPerLevel]|...;Min-Max:...</c>
  /// (also supports <c>N:</c> for a single quality and <c>N+:</c> for open-ended ranges).
  /// </summary>
  public static readonly Dictionary<string, string> DefaultTieredRequirements = new()
  {
    {
      PrefabNames.VehicleRecallTool,
      "1-3:Bronze,1,false,1|SurtlingCore,1,false,1;4-6:FlametalNew,1,false,1|Eitr,1,false,1"
    }
  };
  public static ConfigEntry<float> HullMaterialIronRatio = null!;
  public static ConfigEntry<float> HullMaterialBronzeRatio = null!;
  public static ConfigEntry<float> HullMaterialWoodRatio = null!;
  public static ConfigEntry<float> HullMaterialYggdrasilWoodRatio = null!;
  public static ConfigEntry<float> HullMaterialNailsRatio = null!;

  public static readonly Dictionary<string, RequirementConfig[]> DefaultRequirements = new()
  {
    {
      PrefabNames.CannonballExplosive, new[]
      {
        new RequirementConfig { Item = "BlackMetal", Amount = 1, Recover = true },
        new RequirementConfig { Item = "Coal", Amount = 1, Recover = true }
      }
    },
    {
      PrefabNames.CannonballSolid, new[]
      {
        new RequirementConfig { Item = "Bronze", Amount = 1, Recover = true }
      }
    },
    {
      PrefabNames.CannonFixedTier1, [
        new RequirementConfig
        {
          Amount = 4,
          Item = "Bronze",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 6,
          Item = "Wood",
          Recover = true
        }
      ]
    },
    {
      PrefabNames.CannonTurretTier1, [
        new RequirementConfig
        {
          Amount = 4,
          Item = "Bronze",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 1,
          Item = "Chain",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 2,
          Item = "Iron",
          Recover = true
        }
      ]
    },
    {
      PrefabNames.CannonControlCenter, [
        new RequirementConfig
        {
          Amount = 2,
          Item = "Bronze",
          Recover = true
        }
      ]
    },
    {
      PrefabNames.CannonHandHeldItem, [
        new RequirementConfig
        {
          Amount = 4,
          Item = "Bronze",
          Recover = true,
          AmountPerLevel = 1
        },
        new RequirementConfig
        {
          Amount = 1,
          Item = "Chain",
          Recover = true
        }
      ]
    },
    {
      PrefabNames.VehicleStation, [
        new RequirementConfig { Item = "Copper", Amount = 3, Recover = true },
        new RequirementConfig { Item = "BlackMetal", Amount = 6, Recover = true },
        new RequirementConfig { Item = "SurtlingCore", Amount = 1, Recover = true }
      ]
    },
    {
      PrefabNames.DockAttachpoint, [
        new RequirementConfig { Item = "RoundLog", Amount = 8, Recover = true }
      ]
    },
    {
      RailPrefabNames.RailRelaySpire, [
        new RequirementConfig { Item = "Copper", Amount = 2, Recover = true },
        new RequirementConfig { Item = "BlackMetal", Amount = 2, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 1, Recover = true }
      ]
    },
    {
      RailPrefabNames.RailController, [
        new RequirementConfig { Item = "Copper", Amount = 1, Recover = true },
        new RequirementConfig { Item = "BlackMetal", Amount = 2, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 1, Recover = true }
      ]
    },
    {
      PrefabNames.RailVehicle, [
        new RequirementConfig { Item = "BlackMetal", Amount = 24, Recover = true },
        new RequirementConfig { Item = "Iron", Amount = 10, Recover = true }
      ]
    },
    {
      LogisticsPrefabNames.SupplyCrate, [
        new RequirementConfig { Item = "FineWood", Amount = 10, Recover = true },
        new RequirementConfig { Item = "IronNails", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      LogisticsPrefabNames.DemandCrate, [
        new RequirementConfig { Item = "FineWood", Amount = 10, Recover = true },
        new RequirementConfig { Item = "IronNails", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      LogisticsPrefabNames.BufferCrate, [
        new RequirementConfig { Item = "FineWood", Amount = 10, Recover = true },
        new RequirementConfig { Item = "Iron", Amount = 2, Recover = true },
        new RequirementConfig { Item = "IronNails", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      LogisticsPrefabNames.CollectorCrate, [
        new RequirementConfig { Item = "FineWood", Amount = 10, Recover = true },
        new RequirementConfig { Item = "Iron", Amount = 2, Recover = true },
        new RequirementConfig { Item = "IronNails", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.PowderBarrel, [
        new RequirementConfig { Item = "Wood", Amount = 4, Recover = true },
        new RequirementConfig { Item = "Coal", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Resin", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Storage_Eitr, [
        new RequirementConfig { Item = "BlackMetal", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 20, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 6, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Source_Eitr, [
        new RequirementConfig { Item = "BlackMetal", Amount = 8, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 15, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 6, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Conduit_Charge_Plate, [
        new RequirementConfig { Item = "BlackMetal", Amount = 4, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Conduit_Drain_Plate, [
        new RequirementConfig { Item = "BlackMetal", Amount = 4, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Pylon, [
        new RequirementConfig { Item = "BlackMetal", Amount = 2, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 6, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Shield_Generator, [
        new RequirementConfig { Item = "BlackMetal", Amount = 8, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 8, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 12, Recover = true },
        new RequirementConfig { Item = "SurtlingCore", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Shield_Emitter_Dome, [
        new RequirementConfig { Item = "BlackMetal", Amount = 6, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 4, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 8, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Shield_Emitter_4x4, [
        new RequirementConfig { Item = "BlackMetal", Amount = 4, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 4, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Shield_Emitter_8x8, [
        new RequirementConfig { Item = "BlackMetal", Amount = 8, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 8, Recover = true }
      ]
    },
    {
      PrefabNames.Mechanism_Power_Shield_Emitter_Custom, [
        new RequirementConfig { Item = "BlackMetal", Amount = 8, Recover = true },
        new RequirementConfig { Item = "BlackMarble", Amount = 6, Recover = true },
        new RequirementConfig { Item = "Eitr", Amount = 10, Recover = true }
      ]
    },
    {
      PrefabNames.Item_Power_Shield_Remote, [
        new RequirementConfig { Item = "BlackMetal", Amount = 2, Recover = false },
        new RequirementConfig { Item = "Eitr", Amount = 2, Recover = false }
      ]
    },
    {
      PrefabNames.Mechanism_ToggleSwitch, [
        new RequirementConfig { Item = "Wood", Amount = 2, Recover = true }
      ]
    },
    {
      PrefabNames.VehicleRecallTool, [
        new RequirementConfig { Item = "Bronze", Amount = 1, Recover = false, AmountPerLevel = 1 },
        new RequirementConfig { Item = "SurtlingCore", Amount = 1, Recover = false, AmountPerLevel = 1 }
      ]
    },
    {
      PrefabNames.VehicleRecallBeacon, [
        new RequirementConfig { Item = "Bronze", Amount = 6, Recover = true },
        new RequirementConfig { Item = "SurtlingCore", Amount = 2, Recover = true }
      ]
    },
    // hull materials
    {
      GetHullMaterialRecipe(HullMaterial.Iron), [
        new RequirementConfig
        {
          Amount = 1,
          Item = "Iron",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 1,
          Item = "Bronze",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 2, Item = "BronzeNails", Recover = true
        },
        new RequirementConfig
          { Amount = 1, Item = "YggdrasilWood", Recover = true }
      ]
    },
    {
      GetHullMaterialRecipe(HullMaterial.Wood), [
        new RequirementConfig
          { Amount = 2, Item = "Wood", Recover = true }
      ]
    }
    // end <hull-materials>
  };

  public static string GetHullMaterialRecipe(string hullMaterialVariant)
  {
    return $"{HullMaterialRecipePrefix}{hullMaterialVariant}";
  }

  public static bool IsHullMaterialRecipe(string recipeKey)
  {
    return !string.IsNullOrEmpty(recipeKey) &&
           recipeKey.StartsWith(HullMaterialRecipePrefix, StringComparison.Ordinal);
  }

  public static bool IsDisabledRecipeValue(string? configValue)
  {
    if (string.IsNullOrWhiteSpace(configValue)) return false;
    var trimmed = configValue!.Trim();
    return string.Equals(trimmed, "disabled", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase);
  }

  public static int GetHullMaterialAmountByItem(string ItemId, int materialCount)
  {
    return ItemId switch
    {
      "Iron" => Mathf.RoundToInt(Mathf.Clamp(materialCount * HullMaterialIronRatio.Value, 0, 100)),
      "Bronze" => Mathf.RoundToInt(Mathf.Clamp(materialCount * HullMaterialBronzeRatio.Value, 0, 100)),
      "YggdrasilWood" => Mathf.RoundToInt(Mathf.Clamp(materialCount * HullMaterialYggdrasilWoodRatio.Value, 0, 100)),
      "BronzeNails" => Mathf.RoundToInt(Mathf.Clamp(materialCount * HullMaterialNailsRatio.Value, 0, 100)),
      "Wood" => Mathf.RoundToInt(Mathf.Clamp(materialCount * HullMaterialWoodRatio.Value, 0, 100)),
      _ => 1
    };
  }

  public static RequirementConfig[] GetHullMaterialRecipeConfig(string hullMaterialVariant, int materialCount)
  {
    var materialRecipeName = GetHullMaterialRecipe(hullMaterialVariant);
    var baseRequirements = GetRequirements(materialRecipeName);
    if (baseRequirements.Length == 0)
    {
      LoggerProvider.LogError(
        $"No base requirements set for hull material {materialRecipeName} of variant <{hullMaterialVariant}>");
      return baseRequirements;
    }

    return baseRequirements
      .Select(r => new RequirementConfig
      {
        Item = r.Item,
        Amount = GetHullMaterialAmountByItem(r.Item, materialCount),
        Recover = r.Recover,
        AmountPerLevel = r.AmountPerLevel
      })
      .Where(r => r.Amount > 0)
      .ToArray();
  }

  // Map: prefabName => config entry
  public static Dictionary<string, ConfigEntry<string>> RecipeRequirementConfigs { get; } = new();
  public static Dictionary<string, ConfigEntry<bool>> RecipeEnabledConfigs { get; } = new();
  public static event Action<string, bool>? OnRecipeEnabledChanged;
  public static event Action? OnHullRecipeConfigChanged;

  private const string ratioDescription =
    "For configuring hull size ratio. EG materialValue 2x2=4 but ratio 1/4 would get 1 of <itemName>. (rounds to lowets 0 or nearest int). This is meant for the default recipe. Customize the base recipe if you want to override things.";

  private const string ratioDescriptionShort = "For configuring hull size ratio";

  public void AddHullRecipeModifierConfig(ConfigFile config)
  {
    HullMaterialIronRatio = config.Bind(
      SectionNameHullMaterial,
      "IronRatio",
      0.25f,
      ratioDescription
    );
    HullMaterialBronzeRatio = config.Bind(
      SectionNameHullMaterial,
      "BronzeRatio",
      0.25f,
      ratioDescriptionShort
    );
    HullMaterialWoodRatio = config.Bind(
      SectionNameHullMaterial,
      "WoodRatio",
      2f,
      ratioDescriptionShort
    );
    HullMaterialYggdrasilWoodRatio = config.Bind(
      SectionNameHullMaterial,
      "YggdrasilWoodRatio",
      1f,
      ratioDescriptionShort
    );

    HullMaterialNailsRatio = config.Bind(
      SectionNameHullMaterial,
      "NailsRatio",
      1f,
      ratioDescriptionShort
    );

    HullMaterialIronRatio.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
    HullMaterialBronzeRatio.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
    HullMaterialWoodRatio.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
    HullMaterialYggdrasilWoodRatio.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
    HullMaterialNailsRatio.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
  }

  public override void OnBindConfig(ConfigFile config)
  {
    AddHullRecipeModifierConfig(config);

    var isFirst = true;
    foreach (var kvp in DefaultRequirements)
    {
      var prefabName = kvp.Key;
      var defaultArray = kvp.Value;
      var defaultString = DefaultTieredRequirements.TryGetValue(prefabName, out var tieredDefault)
        ? tieredDefault
        : ToConfigString(defaultArray);

      var description = isFirst
        ? $"Recipe requirements for {prefabName}.\n" +
          "Format: ItemName,Amount[,Recover][,AmountPerLevel]|... (e.g., BlackPowder,2,true|Bronze,1,true)\n" +
          "Optional upgrade tier ranges: Min-Max:Item,Amount[,Recover][,AmountPerLevel]|...;Min-Max:... (also supports N: or N+:).\n" +
          "Recover is optional (defaults true). AmountPerLevel is optional (defaults 0). Amount is clamped between 0 and 100. No decimals are allowed. Set to 'disabled' or 'none' (or use [RecipeConfig: Enabled]) to disable this recipe."
        : $"Recipe requirements for {prefabName}. Set to 'disabled' or 'none' to disable.";

      var reqEntry = config.Bind(
        BaseSectionName,
        prefabName,
        defaultString,
        ConfigHelpers.CreateConfigDescription(description, true, false)
      );
      RecipeRequirementConfigs[prefabName] = reqEntry;

      if (!IsHullMaterialRecipe(prefabName))
      {
        var enabledEntry = config.Bind(
          SectionNameRecipeEnabled,
          prefabName,
          true,
          ConfigHelpers.CreateConfigDescription(
            $"Enable or disable the {prefabName} recipe. When false, players cannot place or craft this prefab.",
            true,
            false)
        );
        RecipeEnabledConfigs[prefabName] = enabledEntry;
        enabledEntry.SettingChanged += (_, _) =>
          OnRecipeEnabledChanged?.Invoke(prefabName, IsRecipeEnabled(prefabName));
        reqEntry.SettingChanged += (_, _) =>
          OnRecipeEnabledChanged?.Invoke(prefabName, IsRecipeEnabled(prefabName));
      }
      else
      {
        reqEntry.SettingChanged += (_, _) => OnHullRecipeConfigChanged?.Invoke();
      }

      isFirst = false;
    }
  }

  public static bool IsRecipeEnabled(string prefabName)
  {
    if (string.IsNullOrWhiteSpace(prefabName)) return false;

    if (RecipeEnabledConfigs.TryGetValue(prefabName, out var enabledEntry) && !enabledEntry.Value) return false;

    if (RecipeRequirementConfigs.TryGetValue(prefabName, out var reqEntry) &&
        IsDisabledRecipeValue(reqEntry.Value)) return false;

    return true;
  }

  public static RequirementConfig[] GetRequirements(string prefabName)
  {
    return GetRequirementsForQuality(prefabName, 1, out _);
  }

  public static RequirementConfig[] GetRequirementsForQuality(string prefabName, int targetQuality, out int tierStartQuality)
  {
    tierStartQuality = 1;
    var quality = targetQuality < 1 ? 1 : targetQuality;
    string? rawValue = null;

    if (RecipeRequirementConfigs.TryGetValue(prefabName, out var entry))
    {
      rawValue = entry.Value?.Trim();
      if (IsDisabledRecipeValue(rawValue)) return [];
    }

    if (string.IsNullOrEmpty(rawValue) && DefaultTieredRequirements.TryGetValue(prefabName, out var tieredDefault))
    {
      rawValue = tieredDefault;
    }

    if (!string.IsNullOrEmpty(rawValue))
    {
      var tiers = ParseTieredRequirements(rawValue!);
      if (tiers.Length > 0)
      {
        RecipeTierRange? matched = null;
        for (var i = 0; i < tiers.Length; i++)
        {
          if (quality >= tiers[i].MinQuality && quality <= tiers[i].MaxQuality)
          {
            matched = tiers[i];
            break;
          }
        }

        // Clamp to nearest boundary tier if quality falls outside configured ranges.
        if (matched == null)
        {
          matched = quality < tiers[0].MinQuality ? tiers[0] : tiers[tiers.Length - 1];
        }

        tierStartQuality = matched.MinQuality;
        return matched.Requirements;
      }
    }

    // Fallback to in-memory default array
    return DefaultRequirements.TryGetValue(prefabName, out var def) ? def : [];
  }

  public static RecipeTierRange[] ParseTieredRequirements(string configValue)
  {
    if (string.IsNullOrWhiteSpace(configValue) || IsDisabledRecipeValue(configValue))
      return [];

    var segments = configValue.Split(';');
    var tiers = new List<RecipeTierRange>(segments.Length);

    for (var i = 0; i < segments.Length; i++)
    {
      var segment = segments[i].Trim();
      if (string.IsNullOrEmpty(segment)) continue;

      var colonIdx = segment.IndexOf(':');
      if (colonIdx > 0 && TryParseTierRange(segment.Substring(0, colonIdx).Trim(), out var minQ, out var maxQ))
      {
        var reqs = ParseRequirements(segment.Substring(colonIdx + 1).Trim());
        if (reqs.Length > 0)
        {
          tiers.Add(new RecipeTierRange(minQ, maxQ, reqs!));
        }
      }
      else
      {
        var reqs = ParseRequirements(segment);
        if (reqs.Length > 0)
        {
          tiers.Add(new RecipeTierRange(1, int.MaxValue, reqs!));
        }
      }
    }

    return tiers.ToArray();
  }

  private static bool TryParseTierRange(string rangeText, out int minQuality, out int maxQuality)
  {
    minQuality = 1;
    maxQuality = int.MaxValue;
    if (string.IsNullOrWhiteSpace(rangeText)) return false;

    if (rangeText.EndsWith("+", StringComparison.Ordinal))
    {
      if (int.TryParse(rangeText.Substring(0, rangeText.Length - 1).Trim(), out var openMin) && openMin >= 1)
      {
        minQuality = openMin;
        maxQuality = int.MaxValue;
        return true;
      }

      return false;
    }

    var dashIdx = rangeText.IndexOf('-');
    if (dashIdx > 0)
    {
      var left = rangeText.Substring(0, dashIdx).Trim();
      var right = rangeText.Substring(dashIdx + 1).Trim();
      if (int.TryParse(left, out var parsedMin) && int.TryParse(right, out var parsedMax) &&
          parsedMin >= 1 && parsedMax >= parsedMin)
      {
        minQuality = parsedMin;
        maxQuality = parsedMax;
        return true;
      }

      return false;
    }

    if (int.TryParse(rangeText, out var single) && single >= 1)
    {
      minQuality = single;
      maxQuality = single;
      return true;
    }

    return false;
  }

  // Parser supporting: Item,Amount[,Recover][,AmountPerLevel]
  public static RequirementConfig?[] ParseRequirements(string configValue)
  {
    if (string.IsNullOrEmpty(configValue))
      return [];

    return configValue.Split('|')
      .Where(req =>
      {
        var parts = req.Split(',');
        if (parts.Length < 2)
        {
          LoggerProvider.LogWarning(
            $"Invalid requirement entry: \"{req}\". Format should be Item,Amount[,Recover][,AmountPerLevel]");
          return false;
        }

        return true;
      })
      .Select(req =>
      {
        var parts = req.Split(',');
        return new RequirementConfig
        {
          Item = parts[0].Trim(),
          Amount = MathX.Clamp(int.TryParse(parts[1], out var amt) ? amt : 1, 0, 100),
          Recover = parts.Length <= 2 || !bool.TryParse(parts[2], out var recover) || recover,
          AmountPerLevel = parts.Length > 3 && int.TryParse(parts[3], out var perLvl) ? perLvl : 0
        };
      })
      .ToArray();
  }

  // Serializes RequirementConfig[] to a config string
  private static string ToConfigString(RequirementConfig[] reqs)
  {
    return string.Join("|", reqs.Select(r =>
      $"{r.Item},{r.Amount},{r.Recover.ToString().ToLower()}{(r.AmountPerLevel > 0 ? $",{r.AmountPerLevel}" : "")}"));
  }
}