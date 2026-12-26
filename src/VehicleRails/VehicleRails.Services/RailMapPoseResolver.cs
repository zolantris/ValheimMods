using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Resolves live interpolated rail vehicle poses from <see cref="RailNetworkSimulationCore"/>
/// for world map pins and vehicle portal exits.
/// </summary>
public static class RailMapPoseResolver
{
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
}
