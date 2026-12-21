using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Services;

public enum MapPinSyncPrecondition
{
  Ready,
  Wait,
  Stop
}

/// <summary>
/// Pure, headless precondition and visibility rules for
/// <see cref="ValheimVehicles.Components.MapPinSync"/>.
/// </summary>
public static class MapPinSyncCore
{
  public const float MinBedPinSyncIntervalSeconds = 1f;
  public const float MinVehiclePinSyncIntervalSeconds = 1f;
  public const float RailPinPositionUpdateIntervalSeconds = 0.25f;

  public static MapPinSyncPrecondition EvaluateSyncPreconditions(
    bool hasZNet,
    bool isServer,
    bool isDedicated,
    bool hasLocalPlayer)
  {
    if (!hasZNet) return MapPinSyncPrecondition.Wait;
    if (isServer && isDedicated) return MapPinSyncPrecondition.Stop;
    if (!hasLocalPlayer) return MapPinSyncPrecondition.Wait;
    return MapPinSyncPrecondition.Ready;
  }

  public static bool IsRailVehiclePrefab(string? prefabName)
  {
    return !string.IsNullOrEmpty(prefabName) &&
           prefabName!.StartsWith(PrefabNames.RailVehicle, StringComparison.Ordinal);
  }

  public static bool IsWithinVisibleRadius(
    bool showAllVehicles,
    bool hasLocalPlayer,
    Vector3 playerPosition,
    Vector3 point,
    float visibleRadius)
  {
    if (showAllVehicles) return true;
    if (!hasLocalPlayer) return false;
    if (visibleRadius < 0f) return false;

    var dx = playerPosition.x - point.x;
    var dz = playerPosition.z - point.z;
    return dx * dx + dz * dz <= visibleRadius * visibleRadius;
  }

  public static bool ShouldShowVehiclePin(
    bool isRailVehicle,
    bool showRailCarsOnMap,
    bool showAllVehicles,
    bool hasLocalPlayer,
    Vector3 playerPosition,
    Vector3 point,
    float visibleRadius)
  {
    if (isRailVehicle)
      return showRailCarsOnMap;

    return IsWithinVisibleRadius(showAllVehicles, hasLocalPlayer, playerPosition, point, visibleRadius);
  }

  public static bool ShouldUpdateRailPinPositions(
    float now,
    float nextUpdateTime,
    int trackedRailPinCount)
  {
    return trackedRailPinCount > 0 && now >= nextUpdateTime;
  }

  public static RailCarState? FindRailCar(
    RailNetworkSimulationCore? simulation,
    string? rawCarId,
    long zdoUserId,
    uint zdoId)
  {
    if (simulation == null) return null;

    var carId = RailCarZdoSyncHelper.ResolveCarId(rawCarId ?? string.Empty, zdoUserId, zdoId);
    if (simulation.Cars.TryGetValue(carId, out var matchedById) && matchedById != null)
      return matchedById;

    if (zdoUserId == 0L && zdoId == 0u) return null;

    foreach (var candidate in simulation.Cars.Values)
    {
      if (candidate != null && candidate.ZdoUserId == zdoUserId && candidate.ZdoId == zdoId)
        return candidate;
    }

    return null;
  }

  /// <summary>
  /// Resolves a rail vehicle's live map-pin world position by interpolating along its
  /// active rail route/dock pose at <paramref name="currentTicks"/> instead of relying on
  /// infrequent ZDO position replication. Falls back to <paramref name="fallbackZdoPosition"/>
  /// when the car is not linked to the rail simulation or has no valid route/dock pose.
  /// </summary>
  public static bool TryResolveRailVehiclePose(
    RailNetworkSimulationCore? simulation,
    string? rawCarId,
    long zdoUserId,
    uint zdoId,
    long currentTicks,
    out Vector3 position,
    out Quaternion rotation,
    IDictionary<string, RailCarMovementDriverCore>? evaluatorCache = null)
  {
    position = Vector3.zero;
    rotation = Quaternion.identity;

    var car = FindRailCar(simulation, rawCarId, zdoUserId, zdoId);
    if (car == null || simulation == null) return false;

    RailCarMovementDriverCore evaluator;
    if (evaluatorCache != null)
    {
      if (!evaluatorCache.TryGetValue(car.CarId, out evaluator!) || evaluator == null)
      {
        evaluator = new RailCarMovementDriverCore();
        evaluatorCache[car.CarId] = evaluator;
      }
    }
    else
    {
      evaluator = new RailCarMovementDriverCore();
    }

    if (evaluator.TryEvaluateAuthoritativePose(
          car,
          simulation.Graph,
          simulation.Cars.Values,
          currentTicks,
          0f,
          null,
          0f,
          0f,
          0f,
          out var pose) &&
        pose.HasValidPose &&
        RailSplineEvaluator.IsFinite(pose.Position) &&
        TeleportTargetTrackingCore.IsFinite(pose.Rotation))
    {
      position = pose.Position;
      rotation = pose.Rotation;
      return true;
    }

    return false;
  }

  public static Vector3 ResolveRailVehiclePinPosition(
    RailNetworkSimulationCore? simulation,
    string? rawCarId,
    long zdoUserId,
    uint zdoId,
    long currentTicks,
    Vector3 fallbackZdoPosition,
    IDictionary<string, RailCarMovementDriverCore>? evaluatorCache = null)
  {
    return TryResolveRailVehiclePose(
      simulation,
      rawCarId,
      zdoUserId,
      zdoId,
      currentTicks,
      out var position,
      out _,
      evaluatorCache)
      ? position
      : fallbackZdoPosition;
  }

  public static float ComputeBedSyncInterval(float configuredInterval)
  {
    return Mathf.Max(configuredInterval, MinBedPinSyncIntervalSeconds);
  }

  public static float ComputeVehicleSyncInterval(float configuredInterval)
  {
    return Mathf.Max(configuredInterval, MinVehiclePinSyncIntervalSeconds);
  }
}
