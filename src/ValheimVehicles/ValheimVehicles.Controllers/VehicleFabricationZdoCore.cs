using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Serialization;

namespace ValheimVehicles.Controllers;

public readonly struct FabricationPose
{
  public FabricationPose(Vector3 position, Quaternion rotation)
  {
    Position = position;
    Rotation = rotation;
  }

  public Vector3 Position { get; }
  public Quaternion Rotation { get; }
}

/// <summary>
/// Pure math and cost-planning helpers for ZDO-level (dedicated server) vehicle fabrication.
/// </summary>
public static class VehicleFabricationZdoCore
{
  public static FabricationPose ComputeSpawnPose(
    Vector3 stationPosition,
    Quaternion stationRotation,
    float buildZoneOffsetX,
    float buildZoneOffsetY,
    float buildZoneOffsetZ,
    float buildZoneYaw)
  {
    var offset = new Vector3(buildZoneOffsetX, buildZoneOffsetY, buildZoneOffsetZ);
    var spawnPosition = stationPosition + stationRotation * offset;
    var halfYawRad = buildZoneYaw * Mathf.Deg2Rad * 0.5f;
    var yawRotation = new Quaternion(0f, Mathf.Sin(halfYawRad), 0f, Mathf.Cos(halfYawRad));
    var spawnRotation = stationRotation * yawRotation;
    return new FabricationPose(spawnPosition, spawnRotation);
  }

  public static FabricationPose ComputePieceWorldPose(
    Vector3 vehicleSpawnPosition,
    Quaternion vehicleSpawnRotation,
    Vector3 localPosition,
    Quaternion localRotation)
  {
    var worldPosition = vehicleSpawnPosition + vehicleSpawnRotation * localPosition;
    var worldRotation = vehicleSpawnRotation * localRotation;
    return new FabricationPose(worldPosition, worldRotation);
  }

  public static Dictionary<string, int> ComputeTotalResourceCosts(
    IReadOnlyDictionary<string, int>? resourceCosts,
    float availableEitr,
    float requiredPowerEitr,
    int requiredCoalFallback,
    bool allowCoalFallback)
  {
    var totalCosts = new Dictionary<string, int>(StringComparer.Ordinal);
    if (resourceCosts != null)
    {
      foreach (var kvp in resourceCosts)
      {
        if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value > 0)
        {
          totalCosts[kvp.Key] = kvp.Value;
        }
      }
    }

    if (availableEitr < requiredPowerEitr && allowCoalFallback && requiredCoalFallback > 0)
    {
      totalCosts["Coal"] = totalCosts.TryGetValue("Coal", out var existingCoal)
        ? existingCoal + requiredCoalFallback
        : requiredCoalFallback;
    }

    return totalCosts;
  }

  public static float ComputeScrapBeamDuration(float delayPerPiece)
  {
    if (float.IsNaN(delayPerPiece) || float.IsInfinity(delayPerPiece) || delayPerPiece <= 0f)
    {
      return 0.15f;
    }

    return Mathf.Clamp(delayPerPiece * 1.4f, 0.15f, 1.5f);
  }
}
