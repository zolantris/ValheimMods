using System;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Shared ZDO key and serialization codec used by both loaded LogisticsCrateComponent
/// instances and the server-side unloaded ZDO logistics manager.
/// </summary>
public static class LogisticsCrateZdoCodec
{
  public const string ZdoKeyCrateId = LogisticsZdoVars.CrateId;
  public const string ZdoKeyRole = LogisticsZdoVars.Role;
  public const string ZdoKeySettingsJson = LogisticsZdoVars.SettingsJson;
  public const string ZdoKeyLoopFlagged = LogisticsZdoVars.LoopFlagged;
  public const string ZdoKeyLoopReason = LogisticsZdoVars.LoopReason;
  public const string ZdoKeyLoopItem = LogisticsZdoVars.LoopItem;
  public const string ZdoKeyInsufficientPower = LogisticsZdoVars.InsufficientPower;

  /// <summary>
  /// Auto-migrates any legacy "VV_Logistics*" ZDO keys to their canonical "ValheimVehicles_Logistics*" keys.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO key migration adapter; key mappings are tested in LogisticsZdoVarsTests.")]
  public static int MigrateIfNeeded(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return 0;
    return LegacyZdoKeyMapper.MigrateLogisticsKeys(RailZdoMigration.CreateAdapter(zdo));
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO crate-ID read/write adapter.")]
  public static string GetOrCreateCrateId(ZDO zdo, bool writeIfMissing)
  {
    if (zdo == null) return string.Empty;
    MigrateIfNeeded(zdo);
    var existing = zdo.GetString(ZdoKeyCrateId, string.Empty);
    if (!string.IsNullOrEmpty(existing)) return existing;

    var generated = $"crate_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
    if (writeIfMissing)
    {
      zdo.Set(ZdoKeyCrateId, generated);
    }
    return generated;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO crate-settings reader adapter.")]
  public static LogisticsCrateSettings ReadSettings(ZDO zdo, LogisticsCrateRole authoritativeRole)
  {
    if (zdo == null) return new LogisticsCrateSettings { Role = authoritativeRole };
    MigrateIfNeeded(zdo);

    var json = zdo.GetString(ZdoKeySettingsJson, string.Empty);
    var parsed = LogisticsJsonSerializer.Deserialize<LogisticsCrateSettings>(json);
    if (parsed != null)
    {
      // The crate's prefab hash (Supply / Demand / Buffer / Collector) is immutable and authoritative,
      // especially on dedicated servers where no MonoBehaviour components are mounted.
      parsed.Role = authoritativeRole;
      parsed.ItemRules ??= new();
      return parsed;
    }

    return new LogisticsCrateSettings
    {
      Role = authoritativeRole,
      Enabled = true
    };
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO crate-settings writer adapter.")]
  public static void WriteSettings(ZDO zdo, LogisticsCrateSettings settings)
  {
    if (zdo == null || settings == null) return;
    GetOrCreateCrateId(zdo, writeIfMissing: true);
    zdo.Set(ZdoKeyRole, (int)settings.Role);
    zdo.Set(ZdoKeySettingsJson, LogisticsJsonSerializer.Serialize(settings));
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO loop-status writer adapter.")]
  public static void WriteLoopStatus(ZDO zdo, LogisticsLoopStatus status)
  {
    if (zdo == null) return;
    zdo.Set(ZdoKeyLoopFlagged, status.IsLoopFlagged);
    zdo.Set(ZdoKeyLoopReason, status.Reason ?? string.Empty);
    zdo.Set(ZdoKeyLoopItem, status.FlaggedItemPrefabName ?? string.Empty);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO loop-status reader adapter.")]
  public static LogisticsLoopStatus ReadLoopStatus(ZDO zdo)
  {
    if (zdo == null) return default;
    MigrateIfNeeded(zdo);
    var flagged = zdo.GetBool(ZdoKeyLoopFlagged, false);
    if (!flagged) return default;
    return new LogisticsLoopStatus(
      true,
      zdo.GetString(ZdoKeyLoopReason, string.Empty),
      zdo.GetString(ZdoKeyLoopItem, string.Empty),
      0);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO insufficient-power writer adapter.")]
  public static void WriteInsufficientPower(ZDO zdo, bool insufficient)
  {
    if (zdo == null) return;
    zdo.Set(ZdoKeyInsufficientPower, insufficient);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO insufficient-power reader adapter.")]
  public static bool ReadInsufficientPower(ZDO zdo)
  {
    if (zdo == null) return false;
    MigrateIfNeeded(zdo);
    return zdo.GetBool(ZdoKeyInsufficientPower, false);
  }
}
