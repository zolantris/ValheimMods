using System;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Shared ZDO key and serialization codec used by both loaded LogisticsCrateComponent
/// instances and the server-side unloaded ZDO logistics manager.
/// </summary>
[ExcludeFromCodeCoverage]
public static class LogisticsCrateZdoCodec
{
  public const string ZdoKeyCrateId = "VV_LogisticsCrateId";
  public const string ZdoKeyRole = "VV_LogisticsRole";
  public const string ZdoKeySettingsJson = "VV_LogisticsSettingsJson";
  public const string ZdoKeyLoopFlagged = "VV_LogisticsLoopFlagged";
  public const string ZdoKeyLoopReason = "VV_LogisticsLoopReason";
  public const string ZdoKeyLoopItem = "VV_LogisticsLoopItem";
  public const string ZdoKeyInsufficientPower = "VV_LogisticsInsufficientPower";

  public static string GetOrCreateCrateId(ZDO zdo, bool writeIfMissing)
  {
    if (zdo == null) return string.Empty;
    var existing = zdo.GetString(ZdoKeyCrateId, string.Empty);
    if (!string.IsNullOrEmpty(existing)) return existing;

    var generated = $"crate_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
    if (writeIfMissing)
    {
      zdo.Set(ZdoKeyCrateId, generated);
    }
    return generated;
  }

  public static LogisticsCrateSettings ReadSettings(ZDO zdo, LogisticsCrateRole fallbackRole)
  {
    if (zdo == null) return new LogisticsCrateSettings { Role = fallbackRole };

    var json = zdo.GetString(ZdoKeySettingsJson, string.Empty);
    var parsed = LogisticsJsonSerializer.Deserialize<LogisticsCrateSettings>(json);
    if (parsed != null)
    {
      parsed.Role = (LogisticsCrateRole)zdo.GetInt(ZdoKeyRole, (int)fallbackRole);
      parsed.ItemRules ??= new();
      return parsed;
    }

    return new LogisticsCrateSettings
    {
      Role = (LogisticsCrateRole)zdo.GetInt(ZdoKeyRole, (int)fallbackRole),
      Enabled = true
    };
  }

  public static void WriteSettings(ZDO zdo, LogisticsCrateSettings settings)
  {
    if (zdo == null || settings == null) return;
    GetOrCreateCrateId(zdo, writeIfMissing: true);
    zdo.Set(ZdoKeyRole, (int)settings.Role);
    zdo.Set(ZdoKeySettingsJson, LogisticsJsonSerializer.Serialize(settings));
  }

  public static void WriteLoopStatus(ZDO zdo, LogisticsLoopStatus status)
  {
    if (zdo == null) return;
    zdo.Set(ZdoKeyLoopFlagged, status.IsLoopFlagged);
    zdo.Set(ZdoKeyLoopReason, status.Reason ?? string.Empty);
    zdo.Set(ZdoKeyLoopItem, status.FlaggedItemPrefabName ?? string.Empty);
  }

  public static LogisticsLoopStatus ReadLoopStatus(ZDO zdo)
  {
    if (zdo == null) return default;
    var flagged = zdo.GetBool(ZdoKeyLoopFlagged, false);
    if (!flagged) return default;
    return new LogisticsLoopStatus(
      true,
      zdo.GetString(ZdoKeyLoopReason, string.Empty),
      zdo.GetString(ZdoKeyLoopItem, string.Empty),
      0);
  }

  public static void WriteInsufficientPower(ZDO zdo, bool insufficient)
  {
    if (zdo == null) return;
    zdo.Set(ZdoKeyInsufficientPower, insufficient);
  }

  public static bool ReadInsufficientPower(ZDO zdo)
  {
    if (zdo == null) return false;
    return zdo.GetBool(ZdoKeyInsufficientPower, false);
  }
}
