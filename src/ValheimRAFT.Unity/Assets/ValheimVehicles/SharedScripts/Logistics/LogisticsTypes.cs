using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  public enum LogisticsCrateRole
  {
    Supply = 0,
    Demand = 1,
    Buffer = 2,
    Collector = 3
  }

  public enum LogisticsPullFilterMode
  {
    AllowAll = 0,
    AllowList = 1,
    ExcludeList = 2
  }

  public enum LogisticsPresetScope
  {
    Local = 0,
    ServerSynced = 1
  }

  [Serializable]
  public class LogisticsItemRule
  {
    public string ItemPrefabName = string.Empty;
    /// <summary>
    /// For Demand / Buffer crates: desired target quantity to maintain in the crate.
    /// For Supply crates: 0 means export all items above MinReserve; > 0 caps max exportable amount.
    /// </summary>
    public int TargetQuantity = 50;
    /// <summary>
    /// Minimum quantity kept in a Supply crate (never exported below this floor).
    /// </summary>
    public int MinReserve;
    /// <summary>
    /// Higher priority rules are served first when supply or transfer budget is limited.
    /// </summary>
    public int Priority;
    public bool MatchExactQuality;
    public int Quality = 1;

    public LogisticsItemRule() { }

    public LogisticsItemRule(
      string itemPrefabName,
      int targetQuantity = 50,
      int minReserve = 0,
      int priority = 0,
      bool matchExactQuality = false,
      int quality = 1)
    {
      ItemPrefabName = (itemPrefabName ?? string.Empty).Trim();
      TargetQuantity = Math.Max(0, targetQuantity);
      MinReserve = Math.Max(0, minReserve);
      Priority = priority;
      MatchExactQuality = matchExactQuality;
      Quality = Math.Max(1, quality);
    }

    public LogisticsItemRule Clone()
    {
      return new LogisticsItemRule(
        ItemPrefabName,
        TargetQuantity,
        MinReserve,
        Priority,
        MatchExactQuality,
        Quality);
    }

    public void Normalize()
    {
      ItemPrefabName = (ItemPrefabName ?? string.Empty).Trim();
      if (TargetQuantity < 0) TargetQuantity = 0;
      if (MinReserve < 0) MinReserve = 0;
      if (Quality < 1) Quality = 1;
    }

    public bool MatchesSlot(in LogisticsSlotSnapshot slot)
    {
      if (string.IsNullOrEmpty(ItemPrefabName)) return false;
      if (!string.Equals(slot.ItemPrefabName, ItemPrefabName, StringComparison.Ordinal)) return false;
      if (MatchExactQuality && slot.Quality != Quality) return false;
      return true;
    }

    public bool EqualsRule(LogisticsItemRule? other)
    {
      if (other == null) return false;
      return string.Equals(ItemPrefabName, other.ItemPrefabName, StringComparison.Ordinal) &&
             TargetQuantity == other.TargetQuantity &&
             MinReserve == other.MinReserve &&
             Priority == other.Priority &&
             MatchExactQuality == other.MatchExactQuality &&
             Quality == other.Quality;
    }
  }

  /// <summary>
  /// Global and per-crate-type default configuration values resolved in a 3-tier chain:
  /// Per-Crate ZDO Override -> Per-Crate-Type Default -> Global Default.
  /// </summary>
  [Serializable]
  public class LogisticsGlobalDefaults
  {
    public float DefaultTransferIntervalSeconds = 5.0f;
    public float MinTransferIntervalSeconds = 0.5f;
    public int DefaultStacksPerTransfer = 1;
    public float DefaultProximityDwellSeconds = 5.0f;
    public bool SkipDwellWhenDocked = true;
    public bool DefaultRequireDockedAtStation;
    public float DefaultTransferRadius = 12.0f;
    public float MaxAllowedTransferRadius = 50.0f;

    // Per-crate-type defaults (<= 0 falls back to DefaultTransferRadius)
    public float SupplyDefaultRadius;
    public float DemandDefaultRadius;
    public float BufferDefaultRadius;
    public float CollectorDefaultRadius;
    public bool? BufferDefaultRequireDockedAtStation;

    // Loop detection defaults
    public int LoopChurnThreshold = 4;
    public float LoopChurnWindowSeconds = 30.0f;

    // Eitr power cost defaults
    public bool RequireEitrPower = true;
    public float EitrCostPerTransfer = 0.1f;
    public float CollectorEitrCostPerStack = 0.1f;
    public float CollectorEitrCostPerMeter = 0.02f;
    public bool RequireBothCratesPowered;

    // Collector pull travel duration defaults
    public float CollectorBasePullDurationSeconds = 0.35f;
    public float CollectorPullDurationPerMeterSeconds = 0.08f;

    public static LogisticsGlobalDefaults CreateDefault() => new();

    public float GetDefaultRadiusForRole(LogisticsCrateRole role)
    {
      var typeRadius = role switch
      {
        LogisticsCrateRole.Supply => SupplyDefaultRadius,
        LogisticsCrateRole.Demand => DemandDefaultRadius,
        LogisticsCrateRole.Buffer => BufferDefaultRadius,
        LogisticsCrateRole.Collector => CollectorDefaultRadius,
        _ => 0f
      };

      var baseRadius = IsPositiveFinite(typeRadius) ? typeRadius : DefaultTransferRadius;
      var maxRadius = IsPositiveFinite(MaxAllowedTransferRadius) ? MaxAllowedTransferRadius : 50f;
      if (!IsPositiveFinite(baseRadius)) baseRadius = 12f;
      return Mathf.Clamp(baseRadius, 1f, Mathf.Max(1f, maxRadius));
    }

    public bool GetDefaultRequireDockedForRole(LogisticsCrateRole role)
    {
      if (role == LogisticsCrateRole.Buffer && BufferDefaultRequireDockedAtStation.HasValue)
      {
        return BufferDefaultRequireDockedAtStation.Value;
      }
      return DefaultRequireDockedAtStation;
    }

    public static bool IsPositiveFinite(float value)
    {
      return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
    }

    public static bool IsNonNegativeFinite(float value)
    {
      return !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
    }
  }

  /// <summary>
  /// Per-crate settings persisted on the crate's ZDO and synced across multiplayer.
  /// Nullable/non-positive overrides inherit from LogisticsGlobalDefaults.
  /// </summary>
  [Serializable]
  public class LogisticsCrateSettings
  {
    public const string DefaultChannelId = "default";

    public LogisticsCrateRole Role = LogisticsCrateRole.Supply;
    public bool Enabled = true;
    public string ChannelId = DefaultChannelId;

    // Per-crate overrides (null or <= 0 inherits global / per-type default)
    public bool? RequireDockedAtStation;
    public float? TransferRadiusOverride;
    public float? ProximityDwellOverride;
    public float? TransferIntervalOverride;
    public int? StacksPerTransferOverride;
    public bool AllowSameVehicleTransfer = true;

    // Preset linkage & fork state
    public string PresetId = string.Empty;
    public bool IsPresetForked;

    // Collector / Vacuum settings
    public bool ActAsSupplyCrate = true;
    public bool SupplyAllItems = true;
    public LogisticsPullFilterMode PullFilterMode = LogisticsPullFilterMode.AllowAll;
    public List<string> PullFilterItems = new();

    public List<LogisticsItemRule> ItemRules = new();

    public string NormalizedChannelId =>
      string.IsNullOrWhiteSpace(ChannelId) ? DefaultChannelId : ChannelId.Trim();

    public float ResolveTransferRadius(LogisticsGlobalDefaults? defaults)
    {
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      var maxRadius = LogisticsGlobalDefaults.IsPositiveFinite(cfg.MaxAllowedTransferRadius)
        ? Mathf.Max(1f, cfg.MaxAllowedTransferRadius)
        : 50f;

      if (TransferRadiusOverride.HasValue && LogisticsGlobalDefaults.IsPositiveFinite(TransferRadiusOverride.Value))
      {
        return Mathf.Clamp(TransferRadiusOverride.Value, 1f, maxRadius);
      }

      return cfg.GetDefaultRadiusForRole(Role);
    }

    public bool ResolveRequireDockedAtStation(LogisticsGlobalDefaults? defaults)
    {
      if (RequireDockedAtStation.HasValue) return RequireDockedAtStation.Value;
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      return cfg.GetDefaultRequireDockedForRole(Role);
    }

    public float ResolveProximityDwellSeconds(LogisticsGlobalDefaults? defaults)
    {
      if (ProximityDwellOverride.HasValue && LogisticsGlobalDefaults.IsNonNegativeFinite(ProximityDwellOverride.Value))
      {
        return Mathf.Clamp(ProximityDwellOverride.Value, 0f, 300f);
      }
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      var fallback = LogisticsGlobalDefaults.IsNonNegativeFinite(cfg.DefaultProximityDwellSeconds)
        ? cfg.DefaultProximityDwellSeconds
        : 5.0f;
      return Mathf.Clamp(fallback, 0f, 300f);
    }

    public float ResolveTransferIntervalSeconds(LogisticsGlobalDefaults? defaults)
    {
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      var minInterval = LogisticsGlobalDefaults.IsPositiveFinite(cfg.MinTransferIntervalSeconds)
        ? Mathf.Clamp(cfg.MinTransferIntervalSeconds, 0.25f, 10f)
        : 0.25f;
      if (TransferIntervalOverride.HasValue && LogisticsGlobalDefaults.IsPositiveFinite(TransferIntervalOverride.Value))
      {
        return Mathf.Clamp(Mathf.Max(minInterval, TransferIntervalOverride.Value), minInterval, 300f);
      }
      var fallback = LogisticsGlobalDefaults.IsPositiveFinite(cfg.DefaultTransferIntervalSeconds)
        ? cfg.DefaultTransferIntervalSeconds
        : 5.0f;
      return Mathf.Clamp(Mathf.Max(minInterval, fallback), minInterval, 300f);
    }

    public int ResolveStacksPerTransfer(LogisticsGlobalDefaults? defaults)
    {
      if (StacksPerTransferOverride.HasValue && StacksPerTransferOverride.Value > 0)
      {
        return Mathf.Clamp(StacksPerTransferOverride.Value, 1, 64);
      }
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      var fallback = cfg.DefaultStacksPerTransfer > 0 ? cfg.DefaultStacksPerTransfer : 1;
      return Mathf.Clamp(fallback, 1, 64);
    }

    public void ApplyPreset(LogisticsPreset preset)
    {
      if (preset == null) throw new ArgumentNullException(nameof(preset));
      PresetId = preset.Id ?? string.Empty;
      IsPresetForked = false;
      ItemRules.Clear();
      if (preset.Rules != null)
      {
        for (var i = 0; i < preset.Rules.Count; i++)
        {
          var rule = preset.Rules[i];
          if (rule == null || string.IsNullOrWhiteSpace(rule.ItemPrefabName)) continue;
          var copy = rule.Clone();
          copy.Normalize();
          ItemRules.Add(copy);
        }
      }
    }

    public void UpsertRule(LogisticsItemRule rule)
    {
      if (rule == null) throw new ArgumentNullException(nameof(rule));
      var normalized = rule.Clone();
      normalized.Normalize();
      if (string.IsNullOrEmpty(normalized.ItemPrefabName)) return;

      for (var i = 0; i < ItemRules.Count; i++)
      {
        var existing = ItemRules[i];
        if (string.Equals(existing.ItemPrefabName, normalized.ItemPrefabName, StringComparison.Ordinal) &&
            existing.MatchExactQuality == normalized.MatchExactQuality &&
            (!normalized.MatchExactQuality || existing.Quality == normalized.Quality))
        {
          if (!existing.EqualsRule(normalized))
          {
            ItemRules[i] = normalized;
            MarkForkedIfLinked();
          }
          return;
        }
      }

      ItemRules.Add(normalized);
      MarkForkedIfLinked();
    }

    public bool RemoveRule(string itemPrefabName, bool matchExactQuality = false, int quality = 1)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName)) return false;
      var trimmed = itemPrefabName.Trim();
      for (var i = 0; i < ItemRules.Count; i++)
      {
        var existing = ItemRules[i];
        if (string.Equals(existing.ItemPrefabName, trimmed, StringComparison.Ordinal) &&
            existing.MatchExactQuality == matchExactQuality &&
            (!matchExactQuality || existing.Quality == quality))
        {
          ItemRules.RemoveAt(i);
          MarkForkedIfLinked();
          return true;
        }
      }
      return false;
    }

    public void DetachPreset()
    {
      PresetId = string.Empty;
      IsPresetForked = false;
    }

    public void MarkForkedIfLinked()
    {
      if (!string.IsNullOrEmpty(PresetId))
      {
        IsPresetForked = true;
      }
    }

    public void ClearOverridesToDefaults()
    {
      RequireDockedAtStation = null;
      TransferRadiusOverride = null;
      ProximityDwellOverride = null;
      TransferIntervalOverride = null;
      StacksPerTransferOverride = null;
      AllowSameVehicleTransfer = true;
    }

    public bool AddPullFilterItem(string itemPrefabName)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName)) return false;
      var trimmed = itemPrefabName.Trim();
      for (var i = 0; i < PullFilterItems.Count; i++)
      {
        if (string.Equals(PullFilterItems[i], trimmed, StringComparison.Ordinal))
        {
          return false;
        }
      }

      PullFilterItems.Add(trimmed);
      return true;
    }

    /// <summary>
    /// Adds all unique item prefab IDs from a preset's rules into <see cref="PullFilterItems"/>,
    /// ignoring rule quantities and reserves.
    /// </summary>
    public int AddPullFilterItemsFromPreset(LogisticsPreset? preset)
    {
      if (preset?.Rules == null || preset.Rules.Count == 0) return 0;
      var added = 0;
      for (var i = 0; i < preset.Rules.Count; i++)
      {
        var rule = preset.Rules[i];
        if (rule == null) continue;
        if (AddPullFilterItem(rule.ItemPrefabName))
        {
          added++;
        }
      }

      return added;
    }

    public bool RemovePullFilterItem(string itemPrefabName)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName)) return false;
      var trimmed = itemPrefabName.Trim();
      for (var i = 0; i < PullFilterItems.Count; i++)
      {
        if (string.Equals(PullFilterItems[i], trimmed, StringComparison.Ordinal))
        {
          PullFilterItems.RemoveAt(i);
          return true;
        }
      }

      return false;
    }

    public void ClearPullFilterItems()
    {
      PullFilterItems.Clear();
    }

    public bool MatchesPullFilter(string? itemPrefabName)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName)) return false;
      if (PullFilterMode == LogisticsPullFilterMode.AllowAll) return true;

      var trimmed = itemPrefabName!.Trim();
      var contains = false;
      for (var i = 0; i < PullFilterItems.Count; i++)
      {
        if (string.Equals(PullFilterItems[i], trimmed, StringComparison.Ordinal))
        {
          contains = true;
          break;
        }
      }

      return PullFilterMode == LogisticsPullFilterMode.AllowList ? contains : !contains;
    }

    public LogisticsCrateSettings Clone()
    {
      var copy = new LogisticsCrateSettings
      {
        Role = Role,
        Enabled = Enabled,
        ChannelId = NormalizedChannelId,
        RequireDockedAtStation = RequireDockedAtStation,
        TransferRadiusOverride = TransferRadiusOverride,
        ProximityDwellOverride = ProximityDwellOverride,
        TransferIntervalOverride = TransferIntervalOverride,
        StacksPerTransferOverride = StacksPerTransferOverride,
        AllowSameVehicleTransfer = AllowSameVehicleTransfer,
        PresetId = PresetId ?? string.Empty,
        IsPresetForked = IsPresetForked,
        ActAsSupplyCrate = ActAsSupplyCrate,
        SupplyAllItems = SupplyAllItems,
        PullFilterMode = PullFilterMode,
        PullFilterItems = new List<string>(PullFilterItems?.Count ?? 0),
        ItemRules = new List<LogisticsItemRule>(ItemRules.Count)
      };

      if (PullFilterItems != null)
      {
        for (var i = 0; i < PullFilterItems.Count; i++)
        {
          if (!string.IsNullOrWhiteSpace(PullFilterItems[i]))
          {
            copy.PullFilterItems.Add(PullFilterItems[i].Trim());
          }
        }
      }

      for (var i = 0; i < ItemRules.Count; i++)
      {
        if (ItemRules[i] != null)
        {
          copy.ItemRules.Add(ItemRules[i].Clone());
        }
      }

      return copy;
    }
  }

  public readonly struct LogisticsSlotSnapshot
  {
    public readonly string ItemPrefabName;
    public readonly int Stack;
    public readonly int MaxStackSize;
    public readonly int Quality;
    public readonly int Variant;
    public readonly bool HasCustomData;

    public LogisticsSlotSnapshot(
      string itemPrefabName,
      int stack,
      int maxStackSize,
      int quality = 1,
      int variant = 0,
      bool hasCustomData = false)
    {
      ItemPrefabName = itemPrefabName ?? string.Empty;
      Stack = Math.Max(0, stack);
      MaxStackSize = Math.Max(1, maxStackSize);
      Quality = Math.Max(1, quality);
      Variant = variant;
      HasCustomData = hasCustomData;
    }
  }

  public class LogisticsContainerSnapshot
  {
    public string CrateId = string.Empty;
    public Vector3 Position;
    public int ParentVehicleId;
    public bool IsVehicleDocked;
    public bool IsInUse;
    public int Width = 6;
    public int Height = 4;
    public LogisticsCrateSettings Settings = new();
    public List<LogisticsSlotSnapshot> Slots = new();
    public double LastTransferTimeSeconds = double.NegativeInfinity;

    public bool IsOnVehicle => ParentVehicleId != 0;
    public int TotalSlots => Math.Max(0, Width) * Math.Max(0, Height);
  }

  public readonly struct LogisticsTransferOrder
  {
    public readonly string SourceCrateId;
    public readonly string DestCrateId;
    public readonly string ItemPrefabName;
    public readonly int Count;
    public readonly int MaxStackSize;
    public readonly bool MatchExactQuality;
    public readonly int Quality;
    public readonly LogisticsCrateRole SourceRole;
    public readonly LogisticsCrateRole DestRole;

    public LogisticsTransferOrder(
      string sourceCrateId,
      string destCrateId,
      string itemPrefabName,
      int count,
      int maxStackSize,
      bool matchExactQuality,
      int quality,
      LogisticsCrateRole sourceRole,
      LogisticsCrateRole destRole)
    {
      SourceCrateId = sourceCrateId;
      DestCrateId = destCrateId;
      ItemPrefabName = itemPrefabName;
      Count = count;
      MaxStackSize = Math.Max(1, maxStackSize);
      MatchExactQuality = matchExactQuality;
      Quality = Math.Max(1, quality);
      SourceRole = sourceRole;
      DestRole = destRole;
    }
  }

  public readonly struct LogisticsLoopStatus
  {
    public readonly bool IsLoopFlagged;
    public readonly string Reason;
    public readonly string FlaggedItemPrefabName;
    public readonly double FlaggedAtSeconds;

    public LogisticsLoopStatus(bool isLoopFlagged, string reason, string flaggedItemPrefabName, double flaggedAtSeconds)
    {
      IsLoopFlagged = isLoopFlagged;
      Reason = reason ?? string.Empty;
      FlaggedItemPrefabName = flaggedItemPrefabName ?? string.Empty;
      FlaggedAtSeconds = flaggedAtSeconds;
    }
  }

  [Serializable]
  public class LogisticsPreset
  {
    public string Id = string.Empty;
    public string Name = string.Empty;
    public string Description = string.Empty;
    public LogisticsPresetScope Scope = LogisticsPresetScope.Local;
    public int Version = 1;
    public string Author = string.Empty;
    public string UpdatedUtcIso = string.Empty;
    public LogisticsCrateRole? RecommendedRole;
    public List<LogisticsItemRule> Rules = new();

    public LogisticsPreset Clone()
    {
      var copy = new LogisticsPreset
      {
        Id = Id ?? string.Empty,
        Name = Name ?? string.Empty,
        Description = Description ?? string.Empty,
        Scope = Scope,
        Version = Version,
        Author = Author ?? string.Empty,
        UpdatedUtcIso = UpdatedUtcIso ?? string.Empty,
        RecommendedRole = RecommendedRole,
        Rules = new List<LogisticsItemRule>(Rules?.Count ?? 0)
      };

      if (Rules != null)
      {
        for (var i = 0; i < Rules.Count; i++)
        {
          if (Rules[i] != null)
          {
            copy.Rules.Add(Rules[i].Clone());
          }
        }
      }

      return copy;
    }
  }
}

