using System;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public static class RailPrefabNames
  {
    public const string VehicleStation = "ValheimVehicles_VehicleStation";
    public const string RailVehicle = "ValheimVehicles_RailVehicle";
    public const string RailRelaySpire = "ValheimVehicles_RailRelaySpire";
    public const string RailController = "ValheimVehicles_RailController";

    public static bool IsRailPrefab(string prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(VehicleStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailRelaySpire, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailController, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailVehicle, StringComparison.Ordinal);
    }

    public static bool IsDisallowedOnVehicle(string? prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(VehicleStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailRelaySpire, StringComparison.Ordinal);
    }
  }
}