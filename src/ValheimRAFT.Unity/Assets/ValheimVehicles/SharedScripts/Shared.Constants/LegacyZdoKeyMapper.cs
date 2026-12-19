using System.Collections.Generic;

namespace ValheimVehicles.Shared.Constants
{
  public enum ZdoKeyValueType
  {
    String,
    Float,
    Int,
    Bool,
    Vec3
  }

  /// <summary>
  /// Declarative association between a deprecated ZDO key and its canonical replacement.
  /// </summary>
  public readonly struct LegacyZdoKeyMapping
  {
    public readonly string LegacyKey;
    public readonly string CanonicalKey;
    public readonly ZdoKeyValueType ValueType;

    public LegacyZdoKeyMapping(string legacyKey, string canonicalKey, ZdoKeyValueType valueType)
    {
      LegacyKey = legacyKey;
      CanonicalKey = canonicalKey;
      ValueType = valueType;
    }
  }

  /// <summary>
  /// Centralized temporary mapper that auto-migrates deprecated "VV_*" ZDO keys to their
  /// canonical "ValheimVehicles_*" keys so ZdoVars classes stay free of legacy constants.
  /// Delete this file and its call sites when legacy save migration is no longer needed.
  /// </summary>
  public static class LegacyZdoKeyMapper
  {
    public static readonly IReadOnlyList<LegacyZdoKeyMapping> RailKeys = new[]
    {
      new LegacyZdoKeyMapping("VV_RailCarId", RailZdoVars.RailCarId, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_RailStationId", RailZdoVars.RailStationId, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_RailStationName", RailZdoVars.RailStationName, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_RailPoleId", RailZdoVars.RailPoleId, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_RailPoleLineId", RailZdoVars.RailPoleLineId, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_RailHeightOffset", RailZdoVars.RailHeightOffset, ZdoKeyValueType.Float),
      new LegacyZdoKeyMapping("VV_RailYawSmoothing", RailZdoVars.RailYawSmoothing, ZdoKeyValueType.Float),
      new LegacyZdoKeyMapping("VV_RailMinHeight", RailZdoVars.RailMinHeight, ZdoKeyValueType.Float),
      new LegacyZdoKeyMapping("VV_RailAlignMode", RailZdoVars.RailAlignMode, ZdoKeyValueType.Int),
      new LegacyZdoKeyMapping("VV_RailUseMinHeight", RailZdoVars.RailUseMinHeight, ZdoKeyValueType.Bool),
      new LegacyZdoKeyMapping("VV_RailDisableDamageColliders", RailZdoVars.RailDisableDamageColliders, ZdoKeyValueType.Bool),
      new LegacyZdoKeyMapping("VV_RailCarDockOffset", RailZdoVars.RailCarDockOffset, ZdoKeyValueType.Vec3),
      new LegacyZdoKeyMapping("VV_RailDockOffset", RailZdoVars.RailDockOffset, ZdoKeyValueType.Vec3)
    };

    public static readonly IReadOnlyList<LegacyZdoKeyMapping> LogisticsKeys = new[]
    {
      new LegacyZdoKeyMapping("VV_LogisticsCrateId", LogisticsZdoVars.CrateId, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_LogisticsRole", LogisticsZdoVars.Role, ZdoKeyValueType.Int),
      new LegacyZdoKeyMapping("VV_LogisticsSettingsJson", LogisticsZdoVars.SettingsJson, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_LogisticsLoopFlagged", LogisticsZdoVars.LoopFlagged, ZdoKeyValueType.Bool),
      new LegacyZdoKeyMapping("VV_LogisticsLoopReason", LogisticsZdoVars.LoopReason, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_LogisticsLoopItem", LogisticsZdoVars.LoopItem, ZdoKeyValueType.String),
      new LegacyZdoKeyMapping("VV_LogisticsInsufficientPower", LogisticsZdoVars.InsufficientPower, ZdoKeyValueType.Bool)
    };

    public static readonly IReadOnlyList<LegacyZdoKeyMapping> FabricationKeys = new[]
    {
      new LegacyZdoKeyMapping("VV_Fab_BuildZoneOffset", FabricationZdoVars.BuildZoneOffset, ZdoKeyValueType.Vec3),
      new LegacyZdoKeyMapping("VV_Fab_BuildZoneYaw", FabricationZdoVars.BuildZoneYaw, ZdoKeyValueType.Float),
      new LegacyZdoKeyMapping("VV_Fab_BuildZoneSet", FabricationZdoVars.BuildZoneSet, ZdoKeyValueType.Bool),
      new LegacyZdoKeyMapping("VV_FabricationProtected", FabricationZdoVars.FabricationProtected, ZdoKeyValueType.Bool)
    };

    public static int MigrateRailKeys(IRailZdoKeyStore store) => Migrate(store, RailKeys);
    public static int MigrateLogisticsKeys(IRailZdoKeyStore store) => Migrate(store, LogisticsKeys);
    public static int MigrateFabricationKeys(IRailZdoKeyStore store) => Migrate(store, FabricationKeys);

    /// <summary>
    /// Copies any present legacy keys to their canonical keys (without overwriting existing
    /// canonical values) and removes the legacy keys. Returns the number of keys migrated.
    /// </summary>
    public static int Migrate(IRailZdoKeyStore store, IReadOnlyList<LegacyZdoKeyMapping> mappings)
    {
      if (store == null || mappings == null) return 0;

      var migrated = 0;
      for (var i = 0; i < mappings.Count; i++)
      {
        var mapping = mappings[i];
        migrated += mapping.ValueType switch
        {
          ZdoKeyValueType.String => MigrateString(store, mapping.LegacyKey, mapping.CanonicalKey),
          ZdoKeyValueType.Float => MigrateFloat(store, mapping.LegacyKey, mapping.CanonicalKey),
          ZdoKeyValueType.Int => MigrateInt(store, mapping.LegacyKey, mapping.CanonicalKey),
          ZdoKeyValueType.Bool => MigrateBool(store, mapping.LegacyKey, mapping.CanonicalKey),
          ZdoKeyValueType.Vec3 => MigrateVec3(store, mapping.LegacyKey, mapping.CanonicalKey),
          _ => 0
        };
      }

      return migrated;
    }

    private static int MigrateString(IRailZdoKeyStore store, string legacyKey, string canonicalKey)
    {
      if (!store.TryGetString(legacyKey, out var value)) return 0;
      if (!store.TryGetString(canonicalKey, out _))
      {
        store.SetString(canonicalKey, value);
      }
      store.RemoveString(legacyKey);
      return 1;
    }

    private static int MigrateFloat(IRailZdoKeyStore store, string legacyKey, string canonicalKey)
    {
      if (!store.TryGetFloat(legacyKey, out var value)) return 0;
      if (!store.TryGetFloat(canonicalKey, out _))
      {
        store.SetFloat(canonicalKey, value);
      }
      store.RemoveFloat(legacyKey);
      return 1;
    }

    private static int MigrateInt(IRailZdoKeyStore store, string legacyKey, string canonicalKey)
    {
      if (!store.TryGetInt(legacyKey, out var value)) return 0;
      if (!store.TryGetInt(canonicalKey, out _))
      {
        store.SetInt(canonicalKey, value);
      }
      store.RemoveInt(legacyKey);
      return 1;
    }

    private static int MigrateBool(IRailZdoKeyStore store, string legacyKey, string canonicalKey)
    {
      if (!store.TryGetBool(legacyKey, out var value)) return 0;
      if (!store.TryGetBool(canonicalKey, out _))
      {
        store.SetBool(canonicalKey, value);
      }
      store.RemoveBool(legacyKey);
      return 1;
    }

    private static int MigrateVec3(IRailZdoKeyStore store, string legacyKey, string canonicalKey)
    {
      if (!store.TryGetVec3(legacyKey, out var value)) return 0;
      if (!store.TryGetVec3(canonicalKey, out _))
      {
        store.SetVec3(canonicalKey, value);
      }
      store.RemoveVec3(legacyKey);
      return 1;
    }
  }
}
