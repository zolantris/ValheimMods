using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailDriverStepOutput
  {
    public bool HasValidPose;
    public Vector3 Position;
    public Quaternion Rotation;
    public float YawDegrees;
    public float ProgressDistance;
    public float VerticalOffset;
    public bool HasArrivedAtLegEnd;
  }

  /// <summary>
  /// Pure C# per-frame deterministic driver for a Rail Car hull.
  /// Evaluates timeline progress, spline pose, oncoming vertical clearance,
  /// and smooth level yaw rotation with zero per-frame allocations.
  /// </summary>
  public class RailCarMovementDriverCore
  {
    private readonly RailSplineEvaluator _spline = new();
    private string _cachedLineId = string.Empty;
    private RailTravelDirection _cachedDirection = RailTravelDirection.Forward;
    private int _cachedPoleCount = -1;
    private float _cachedLineLength = -1f;
    private float _currentYawDegrees;
    private bool _hasInitializedYaw;

    public float CurrentYawDegrees => _currentYawDegrees;

    public void ResetCache()
    {
      _cachedLineId = string.Empty;
      _cachedPoleCount = -1;
      _cachedLineLength = -1f;
      _hasInitializedYaw = false;
    }

    public bool TryStep(
      RailCarState car,
      RailNetworkGraph graph,
      long currentTicks,
      float deltaTime,
      IReadOnlyList<RailCarPassingSnapshot>? allActiveCars,
      float encounterDistance,
      float clearancePadding,
      float yawTurnSpeedDegreesPerSec,
      out RailDriverStepOutput output)
    {
      output = default;
      if (car == null || graph == null)
      {
        return false;
      }

      // Docked at a station with no active line: hold exact station dock pose.
      if (car.Status == RailCarStatus.Docked && string.IsNullOrEmpty(car.ActiveLineId))
      {
        if (!graph.TryGetStation(car.CurrentStationId, out var dockStation) || dockStation == null)
        {
          return false;
        }

        _currentYawDegrees = dockStation.DockYawDegrees;
        _hasInitializedYaw = true;
        var dockPos = dockStation.Position;
        dockPos.y = ApplyHeightConstraints(dockPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight);
        output = new RailDriverStepOutput
        {
          HasValidPose = true,
          Position = dockPos,
          Rotation = RailSplineEvaluator.CreateYawQuaternion(_currentYawDegrees),
          YawDegrees = _currentYawDegrees,
          ProgressDistance = 0f,
          VerticalOffset = 0f,
          HasArrivedAtLegEnd = true
        };
        return true;
      }

      if (!graph.TryGetLine(car.ActiveLineId, out var line) || line == null)
      {
        return false;
      }

      if (!graph.TryGetStation(line.StationAId, out var stationA) || stationA == null ||
          !graph.TryGetStation(line.StationBId, out var stationB) || stationB == null)
      {
        return false;
      }

      EnsureSplineBuilt(line, stationA.Position, stationB.Position, car.Direction, graph.SplineSubdivisions);

      var progressDistance = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out var hasArrived);

      var subjectSnapshot = new RailCarPassingSnapshot
      {
        CarId = car.CarId,
        LineId = car.ActiveLineId,
        Direction = car.Direction,
        ProgressDistance = progressDistance,
        LineLength = _spline.TotalLength,
        CarBoundsHeight = car.CarBoundsHeight,
        IsActiveOnLine = car.Status == RailCarStatus.Moving || car.Status == RailCarStatus.Stopped
      };

      var verticalOffset = RailPassingResolver.ComputeVerticalOffset(
        in subjectSnapshot,
        allActiveCars,
        encounterDistance,
        clearancePadding);

      var fallbackYaw = _hasInitializedYaw ? _currentYawDegrees : stationA.DockYawDegrees;
      var pose = _spline.EvaluateAtDistance(progressDistance, 0f, fallbackYaw);
      var finalPos = pose.Position;
      finalPos.y = ApplyHeightConstraints(finalPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight) + verticalOffset;

      if (!_hasInitializedYaw || yawTurnSpeedDegreesPerSec <= 0f || deltaTime <= 0f)
      {
        _currentYawDegrees = pose.YawDegrees;
        _hasInitializedYaw = true;
      }
      else
      {
        var maxStep = yawTurnSpeedDegreesPerSec * deltaTime;
        _currentYawDegrees = Mathf.MoveTowardsAngle(_currentYawDegrees, pose.YawDegrees, maxStep);
      }

      output = new RailDriverStepOutput
      {
        HasValidPose = true,
        Position = finalPos,
        Rotation = RailSplineEvaluator.CreateYawQuaternion(_currentYawDegrees),
        YawDegrees = _currentYawDegrees,
        ProgressDistance = pose.ProgressDistance,
        VerticalOffset = verticalOffset,
        HasArrivedAtLegEnd = hasArrived || pose.IsComplete
      };
      return true;
    }

    public static float ApplyHeightConstraints(float baseY, float heightOffset, bool useMinHeight, float minHeight)
    {
      var y = baseY + (float.IsNaN(heightOffset) || float.IsInfinity(heightOffset) ? 0f : heightOffset);
      if (useMinHeight && !float.IsNaN(minHeight) && !float.IsInfinity(minHeight))
      {
        y = Mathf.Max(y, minHeight);
      }
      return y;
    }

    private void EnsureSplineBuilt(
      RailLineData line,
      Vector3 stationAPos,
      Vector3 stationBPos,
      RailTravelDirection direction,
      int subdivisions)
    {
      var poleCount = line.GuidePoles?.Count ?? 0;
      if (string.Equals(_cachedLineId, line.LineId, StringComparison.Ordinal) &&
          _cachedDirection == direction &&
          _cachedPoleCount == poleCount &&
          Mathf.Abs(_cachedLineLength - line.CachedArcLength) < 0.001f)
      {
        return;
      }

      var controlPoints = RailSplineEvaluator.BuildControlPoints(stationAPos, stationBPos, line.GuidePoles, direction);
      _spline.Build(controlPoints, subdivisions);
      _cachedLineId = line.LineId;
      _cachedDirection = direction;
      _cachedPoleCount = poleCount;
      _cachedLineLength = line.CachedArcLength;
    }
  }
}
