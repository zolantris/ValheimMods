using System;
using ValheimVehicles.Enums;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;

namespace ValheimVehicles.Services;

public static class VehicleSpawnPositionCore
{
  public static VehicleVariant ResolveVehicleVariant(
    VehicleVariant inheritedVariant,
    SpawnVehicleTypeOverride spawnVehicleType)
  {
    return spawnVehicleType switch
    {
      SpawnVehicleTypeOverride.Water => VehicleVariant.Water,
      SpawnVehicleTypeOverride.Land => VehicleVariant.Land,
      SpawnVehicleTypeOverride.Rail => VehicleVariant.Rail,
      _ => inheritedVariant
    };
  }

  public static string ResolveVehiclePrefabName(VehicleVariant vehicleVariant)
  {
    return vehicleVariant switch
    {
      VehicleVariant.Land => PrefabNames.LandVehicle,
      VehicleVariant.Air => PrefabNames.AirVehicle,
      VehicleVariant.Rail => PrefabNames.RailVehicle,
      VehicleVariant.Water => PrefabNames.WaterVehicleShip,
      VehicleVariant.Sub => PrefabNames.WaterVehicleShip,
      VehicleVariant.All => PrefabNames.WaterVehicleShip,
      _ => PrefabNames.WaterVehicleShip
    };
  }

  public static bool TryResolveSafeY(float desiredY, float groundY, float clearance, out float safeY)
  {
    safeY = desiredY;
    if (!IsFinite(desiredY) || !IsFinite(groundY) || !IsFinite(clearance) || clearance < 0f)
    {
      return false;
    }

    var minimumY = groundY + clearance;
    safeY = desiredY < minimumY ? minimumY : desiredY;
    return true;
  }

  private static bool IsFinite(float value)
  {
    return !float.IsNaN(value) && !float.IsInfinity(value);
  }
}
