using UnityEngine;

namespace ValheimVehicles.Shared.Constants
{
  /// <summary>
  /// Seam interface for migrating legacy rail ZDO keys in offline unit tests and at runtime.
  /// </summary>
  public interface IRailZdoKeyStore
  {
    bool TryGetString(string key, out string value);
    void SetString(string key, string value);
    void RemoveString(string key);

    bool TryGetFloat(string key, out float value);
    void SetFloat(string key, float value);
    void RemoveFloat(string key);

    bool TryGetInt(string key, out int value);
    void SetInt(string key, int value);
    void RemoveInt(string key);

    bool TryGetBool(string key, out bool value);
    void SetBool(string key, bool value);
    void RemoveBool(string key);

    bool TryGetVec3(string key, out Vector3 value);
    void SetVec3(string key, Vector3 value);
    void RemoveVec3(string key);
  }

  /// <summary>
  /// Canonical ZDO string keys for the Eitr Rail System, plus legacy "VV_" key migration.
  /// </summary>
  public static class RailZdoVars
  {
    // Rail Car (RailPlatform)
    public const string RailCarId = "ValheimVehicles_RailCarId";
    public const string RailCarStationId = "ValheimVehicles_RailCarStationId";
    public const string RailHeightOffset = "ValheimVehicles_RailHeightOffset";
    public const string RailCarDockOffset = "ValheimVehicles_RailCarDockOffset";
    public const string RailYawSmoothing = "ValheimVehicles_RailYawSmoothing";
    public const string RailAlignMode = "ValheimVehicles_RailAlignMode";
    public const string RailUseMinHeight = "ValheimVehicles_RailUseMinHeight";
    public const string RailMinHeight = "ValheimVehicles_RailMinHeight";
    public const string RailDisableDamageColliders = "ValheimVehicles_RailDisableDamageColliders";

    // Rail Station
    public const string RailStationId = "ValheimVehicles_RailStationId";
    public const string RailStationName = "ValheimVehicles_RailStationName";
    public const string RailDockOffset = "ValheimVehicles_RailDockOffset";
    public const string RailDockYawOffset = "ValheimVehicles_RailDockYawOffset";

    // Rail Guide Pole
    public const string RailPoleId = "ValheimVehicles_RailPoleId";
    public const string RailPoleLineId = "ValheimVehicles_RailPoleLineId";

    // Legacy "VV_" keys (migrated on load)
    public const string LegacyRailCarId = "VV_RailCarId";
    public const string LegacyRailHeightOffset = "VV_RailHeightOffset";
    public const string LegacyRailCarDockOffset = "VV_RailCarDockOffset";
    public const string LegacyRailYawSmoothing = "VV_RailYawSmoothing";
    public const string LegacyRailAlignMode = "VV_RailAlignMode";
    public const string LegacyRailUseMinHeight = "VV_RailUseMinHeight";
    public const string LegacyRailMinHeight = "VV_RailMinHeight";
    public const string LegacyRailDisableDamageColliders = "VV_RailDisableDamageColliders";
    public const string LegacyRailStationId = "VV_RailStationId";
    public const string LegacyRailStationName = "VV_RailStationName";
    public const string LegacyRailDockOffset = "VV_RailDockOffset";
    public const string LegacyRailPoleId = "VV_RailPoleId";
    public const string LegacyRailPoleLineId = "VV_RailPoleLineId";

    /// <summary>
    /// Migrates any legacy "VV_Rail*" keys to their canonical "ValheimVehicles_Rail*" keys.
    /// Returns the number of keys migrated.
    /// </summary>
    public static int MigrateLegacyKeys(IRailZdoKeyStore store)
    {
      if (store == null) return 0;

      var migrated = 0;
      migrated += MigrateString(store, LegacyRailCarId, RailCarId);
      migrated += MigrateString(store, LegacyRailStationId, RailStationId);
      migrated += MigrateString(store, LegacyRailStationName, RailStationName);
      migrated += MigrateString(store, LegacyRailPoleId, RailPoleId);
      migrated += MigrateString(store, LegacyRailPoleLineId, RailPoleLineId);

      migrated += MigrateFloat(store, LegacyRailHeightOffset, RailHeightOffset);
      migrated += MigrateFloat(store, LegacyRailYawSmoothing, RailYawSmoothing);
      migrated += MigrateFloat(store, LegacyRailMinHeight, RailMinHeight);

      migrated += MigrateInt(store, LegacyRailAlignMode, RailAlignMode);

      migrated += MigrateBool(store, LegacyRailUseMinHeight, RailUseMinHeight);
      migrated += MigrateBool(store, LegacyRailDisableDamageColliders, RailDisableDamageColliders);

      migrated += MigrateVec3(store, LegacyRailCarDockOffset, RailCarDockOffset);
      migrated += MigrateVec3(store, LegacyRailDockOffset, RailDockOffset);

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
