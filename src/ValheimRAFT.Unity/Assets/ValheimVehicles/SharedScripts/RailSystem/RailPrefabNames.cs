using System;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public static class RailPrefabNames
  {
    public const string RailStation = "ValheimVehicles_RailStation";
    public const string RailPylonTower = "ValheimVehicles_RailPylonTower";
    public const string RailController = "ValheimVehicles_RailController";
    public const string RailPlatform = "ValheimVehicles_RailPlatform";

    public static bool IsRailPrefab(string prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(RailStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailPylonTower, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailController, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailPlatform, StringComparison.Ordinal);
    }

    public static bool IsDisallowedOnVehicle(string? prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName.StartsWith(RailStation, StringComparison.Ordinal) ||
             prefabName.StartsWith(RailPylonTower, StringComparison.Ordinal);
    }
  }
}