using System;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public static class RailPrefabNames
  {
    public const string RailRelaySpire = "ValheimVehicles_RailRelaySpire";
    public const string RailController = "ValheimVehicles_RailController";

    public static bool IsRailPrefab(string prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(PrefabNames.VehicleStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailRelaySpire, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailController, StringComparison.Ordinal) ||
             prefabName.StartsWith(PrefabNames.RailVehicle, StringComparison.Ordinal);
    }

    public static bool IsDisallowedOnVehicle(string? prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(PrefabNames.VehicleStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailRelaySpire, StringComparison.Ordinal);
    }
  }
}