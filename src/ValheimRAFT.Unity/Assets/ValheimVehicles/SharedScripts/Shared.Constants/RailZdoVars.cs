using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace ValheimVehicles.Shared.Constants
{
  /// <summary>
  /// Seam interface for migrating legacy ZDO keys in offline unit tests and at runtime.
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
  /// Canonical ZDO string keys for the Eitr Rail System.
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
    public const string RailCarSubscribedNetworkId = "ValheimVehicles_RailCarSubscribedNetworkId";
    public const string RailCarSchedule = "ValheimVehicles_RailCarSchedule";
    public const string RailCarScheduleEnabled = "ValheimVehicles_RailCarScheduleEnabled";
    public const string RailCarTripState = "ValheimVehicles_RailCarTripState";

    // Rail Station
    public const string RailStationId = "ValheimVehicles_RailStationId";
    public const string RailStationName = "ValheimVehicles_RailStationName";
    public const string RailDockOffset = "ValheimVehicles_RailDockOffset";
    public const string RailDockYawOffset = "ValheimVehicles_RailDockYawOffset";
    public const string StationMinDockClearance = "ValheimVehicles_StationMinDockClearance";
    public const string StationEntryExitOffset = "ValheimVehicles_StationEntryExitOffset";
    public const string StationExitYawOffset = "ValheimVehicles_StationExitYawOffset";
    public const string StationAutoDockEnabled = "ValheimVehicles_StationAutoDockEnabled";
    public const string StationAutoDockRadius = "ValheimVehicles_StationAutoDockRadius";
    public const string StationSafeDockRadius = "ValheimVehicles_StationSafeDockRadius";
    public const string StationMaxDockDistance = "ValheimVehicles_StationMaxDockDistance";
    public const string StationKeepOutBoxEnabled = "ValheimVehicles_StationKeepOutBoxEnabled";
    public const string StationKeepOutBoxOffset = "ValheimVehicles_StationKeepOutBoxOffset";
    public const string StationKeepOutBoxSize = "ValheimVehicles_StationKeepOutBoxSize";
    public const string StationKeepOutBoxYawOffset = "ValheimVehicles_StationKeepOutBoxYawOffset";
    public const string StationDockChannels = "ValheimVehicles_StationDockChannels";
    public const string RailStationNetworkId = "ValheimVehicles_RailStationNetworkId";
    public const string RailStationLines = "ValheimVehicles_RailStationLines";

    // Rail Pylon Tower
    public const string RailPoleId = "ValheimVehicles_RailPoleId";
    public const string RailPoleLineId = "ValheimVehicles_RailPoleLineId";

    public static bool HasCanonicalPrefix(string key) =>
      !string.IsNullOrEmpty(key) && key.StartsWith("ValheimVehicles_", System.StringComparison.Ordinal);
  }
}
