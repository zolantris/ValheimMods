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
    public Vector3 TravelDirection;
  }

  public enum RailVerticalAlignMode
  {
    Bottom = 0,
    Center = 1,
    Top = 2
  }

  /// <summary>
  /// Pure C# per-frame deterministic driver for a Rail Car hull.
  /// Evaluates timeline progress, spline pose, oncoming vertical clearance,
  /// and smooth level yaw rotation with zero per-frame allocations.
  /// </summary>
  public class RailCarMovementDriverCore
  {
    public const float DefaultPylonClearanceHeight = 7.5f;
    public const float DefaultSnapResyncDistance = 3f;
    public const float DefaultDockingYawTurnSpeed = 25f;
    public const float DefaultDockingLinearSpeed = 3f;
    public const float MinDepartureClearanceDistance = 12f;
    public const float DepartureYawBlendDistance = 12f;
    public const float DefaultAntiThrashCatchUpGain = 4f;

    private readonly RailSplineEvaluator _spline = new();
    private string _cachedLineId = string.Empty;
    private RailTravelDirection _cachedDirection = RailTravelDirection.Forward;
    private int _cachedPoleCount = -1;
    private float _cachedLineLength = -1f;
    private Vector3 _cachedStationAPos;
    private Vector3 _cachedStationBPos;
    private float _currentYawDegrees;
    private float _currentPitchDegrees;
    private bool _hasInitializedYaw;
    private float _cachedPylonClearanceHeight = -1f;
    private string _monotonicCarId = string.Empty;
    private string _monotonicLineId = string.Empty;
    private RailTravelDirection _monotonicDirection = RailTravelDirection.Forward;
    private long _monotonicDepartureTicks;
    private float _monotonicStopProgress;
    private float _lastMonotonicProgress;
    private bool _hasMonotonicProgress;
    private float _lastDockingMoveSmoothT = 1f;

    public float CurrentYawDegrees => _currentYawDegrees;

    public void ResetCache()
    {
      _cachedLineId = string.Empty;
      _cachedPoleCount = -1;
      _cachedLineLength = -1f;
      _cachedPylonClearanceHeight = -1f;
      _hasInitializedYaw = false;
      _currentPitchDegrees = 0f;
      ResetMonotonicLegProgress();
    }

    private void ResetMonotonicLegProgress()
    {
      _monotonicCarId = string.Empty;
      _monotonicLineId = string.Empty;
      _monotonicDepartureTicks = 0L;
      _monotonicStopProgress = 0f;
      _lastMonotonicProgress = 0f;
      _hasMonotonicProgress = false;
    }

    private float ClampMonotonicLegProgress(RailCarState car, float candidateProgress)
    {
      var sameLeg = _hasMonotonicProgress &&
                    string.Equals(_monotonicCarId, car.CarId, StringComparison.Ordinal) &&
                    string.Equals(_monotonicLineId, car.ActiveLineId, StringComparison.Ordinal) &&
                    _monotonicDirection == car.Direction &&
                    _monotonicDepartureTicks == car.DepartureTicks &&
                    Mathf.Abs(_monotonicStopProgress - car.StopProgressDistance) <= 0.001f;

      if (!sameLeg)
      {
        _monotonicCarId = car.CarId ?? string.Empty;
        _monotonicLineId = car.ActiveLineId ?? string.Empty;
        _monotonicDirection = car.Direction;
        _monotonicDepartureTicks = car.DepartureTicks;
        _monotonicStopProgress = car.StopProgressDistance;
        _lastMonotonicProgress = candidateProgress;
        _hasMonotonicProgress = true;
        return candidateProgress;
      }

      if (candidateProgress < _lastMonotonicProgress)
      {
        return _lastMonotonicProgress;
      }

      _lastMonotonicProgress = candidateProgress;
      return candidateProgress;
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
      out RailDriverStepOutput output,
      float yawSmoothingSeconds = 0f,
      RailVerticalAlignMode alignMode = RailVerticalAlignMode.Bottom,
      float pylonClearanceHeight = 0f,
      bool enforceMonotonicProgress = false)
    {
      output = default;
      if (car == null || graph == null)
      {
        return false;
      }

      // Transitioning between any two poses/states (e.g. mid-line route change, resuming from
      // a mid-exit stop, or aligning onto a new leg): smoothly turn and translate at gentle
      // docking speeds so riders and items are never flung off the vehicle.
      if (car.Status == RailCarStatus.Transitioning)
      {
        ResetMonotonicLegProgress();
        var t = RailMotionTimeline.ComputeTransitionNormalizedProgress(car, currentTicks, out var isComplete);

        var targetPos = RailSplineEvaluator.IsFinite(car.TransitionTargetPosition)
          ? car.TransitionTargetPosition
          : (RailSplineEvaluator.IsFinite(car.TransitionStartPosition) ? car.TransitionStartPosition : Vector3.zero);
        var startPos = RailSplineEvaluator.IsFinite(car.TransitionStartPosition)
          ? car.TransitionStartPosition
          : targetPos;
        var transitionTargetYaw = float.IsNaN(car.TransitionTargetYawDegrees) || float.IsInfinity(car.TransitionTargetYawDegrees)
          ? 0f
          : VehicleStationData.NormalizeYawDegrees(car.TransitionTargetYawDegrees);
        var startYaw = float.IsNaN(car.TransitionStartYawDegrees) || float.IsInfinity(car.TransitionStartYawDegrees)
          ? transitionTargetYaw
          : VehicleStationData.NormalizeYawDegrees(car.TransitionStartYawDegrees);
        var targetPitch = float.IsNaN(car.TransitionTargetPitchDegrees) || float.IsInfinity(car.TransitionTargetPitchDegrees)
          ? 0f
          : car.TransitionTargetPitchDegrees;
        var startPitch = float.IsNaN(car.TransitionStartPitchDegrees) || float.IsInfinity(car.TransitionStartPitchDegrees)
          ? targetPitch
          : car.TransitionStartPitchDegrees;

        RailMotionTimeline.ComputeDockingPhaseProgress(
          startPos,
          startYaw,
          startPitch,
          targetPos,
          transitionTargetYaw,
          t,
          car.TransitionTurnFraction,
          out var turnSmoothT,
          out var moveSmoothT);

        _currentYawDegrees = VehicleStationData.NormalizeYawDegrees(Mathf.LerpAngle(startYaw, transitionTargetYaw, turnSmoothT));
        _currentPitchDegrees = Mathf.Lerp(startPitch, targetPitch, turnSmoothT);
        _hasInitializedYaw = true;

        var transitionRot = RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees);
        var transitionPos = Vector3.Lerp(startPos, targetPos, moveSmoothT);
        var transitionDelta = targetPos - startPos;
        var transitionDir = !isComplete && transitionDelta.sqrMagnitude > 0.0001f
          ? transitionDelta.normalized
          : Vector3.zero;
        output = new RailDriverStepOutput
        {
          HasValidPose = true,
          Position = transitionPos,
          Rotation = transitionRot,
          YawDegrees = _currentYawDegrees,
          ProgressDistance = Mathf.Max(0f, car.TransitionTargetProgressDistance),
          VerticalOffset = 0f,
          HasArrivedAtLegEnd = isComplete,
          TravelDirection = transitionDir
        };
        return true;
      }

      // Stopped / OutOfFuel / WaitingForPower with a captured pose: hold exact stopped pose
      // so stopping mid-exit, mid-dock, or mid-transition never jumps position or snaps yaw.
      if ((car.Status == RailCarStatus.Stopped ||
           car.Status == RailCarStatus.OutOfFuel ||
           car.Status == RailCarStatus.WaitingForPower) &&
          car.HasStoppedPose &&
          RailSplineEvaluator.IsFinite(car.StoppedPosition))
      {
        ResetMonotonicLegProgress();
        _currentYawDegrees = float.IsNaN(car.StoppedYawDegrees) || float.IsInfinity(car.StoppedYawDegrees)
          ? 0f
          : VehicleStationData.NormalizeYawDegrees(car.StoppedYawDegrees);
        _currentPitchDegrees = float.IsNaN(car.StoppedPitchDegrees) || float.IsInfinity(car.StoppedPitchDegrees)
          ? 0f
          : car.StoppedPitchDegrees;
        _hasInitializedYaw = true;

        var stoppedRot = RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees);
        output = new RailDriverStepOutput
        {
          HasValidPose = true,
          Position = car.StoppedPosition,
          Rotation = stoppedRot,
          YawDegrees = _currentYawDegrees,
          ProgressDistance = Mathf.Max(0f, car.StopProgressDistance),
          VerticalOffset = 0f,
          HasArrivedAtLegEnd = false,
          TravelDirection = Vector3.zero
        };
        return true;
      }

      // EnteringDock at a station: smoothly ease-in-out position, yaw, and pitch from the
      // arrival pose into the exact station dock pose so colliders never smash riders.
      if (car.Status == RailCarStatus.EnteringDock)
      {
        ResetMonotonicLegProgress();
        if (!graph.TryGetStation(car.CurrentStationId, out var dockingStation) || dockingStation == null)
        {
          return false;
        }

        var targetDockYaw = dockingStation.GetEffectiveDockYawDegrees();
        var targetDockRot = RailSplineEvaluator.CreateYawPitchQuaternion(targetDockYaw, 0f);
        var targetDockPos = dockingStation.GetDockWorldPosition(car.StationDockOffset);
        targetDockPos.y = ApplyHeightConstraints(targetDockPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight)
          + ComputeAlignOffset(alignMode, car.CarBoundsHeight, car.CarBoundsMinY);
        targetDockPos = ApplyHullReferenceOffset(targetDockPos, targetDockRot, car);

        var t = RailMotionTimeline.ComputeDockingNormalizedProgress(car, currentTicks, out var isComplete);

        var startYaw = float.IsNaN(car.DockingStartYawDegrees) || float.IsInfinity(car.DockingStartYawDegrees)
          ? targetDockYaw
          : car.DockingStartYawDegrees;
        var startPitch = float.IsNaN(car.DockingStartPitchDegrees) || float.IsInfinity(car.DockingStartPitchDegrees)
          ? 0f
          : car.DockingStartPitchDegrees;
        var startPos = RailSplineEvaluator.IsFinite(car.DockingStartPosition)
          ? car.DockingStartPosition
          : targetDockPos;

        RailMotionTimeline.ComputeDockingPhaseProgress(
          startPos,
          startYaw,
          startPitch,
          targetDockPos,
          targetDockYaw,
          t,
          car.DockingTurnFraction,
          out var turnSmoothT,
          out var moveSmoothT);
        _lastDockingMoveSmoothT = moveSmoothT;

        _currentYawDegrees = VehicleStationData.NormalizeYawDegrees(Mathf.LerpAngle(startYaw, targetDockYaw, turnSmoothT));
        _currentPitchDegrees = Mathf.Lerp(startPitch, 0f, turnSmoothT);
        _hasInitializedYaw = true;

        var dockingRot = RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees);
        var dockingPos = Vector3.Lerp(startPos, targetDockPos, moveSmoothT);
        output = new RailDriverStepOutput
        {
          HasValidPose = true,
          Position = dockingPos,
          Rotation = dockingRot,
          YawDegrees = _currentYawDegrees,
          ProgressDistance = 0f,
          VerticalOffset = 0f,
          HasArrivedAtLegEnd = isComplete
        };
        return true;
      }

      // Docked at a station with no active line: hold exact station dock pose.
      if (car.Status == RailCarStatus.Docked && string.IsNullOrEmpty(car.ActiveLineId))
      {
        ResetMonotonicLegProgress();
        if (!graph.TryGetStation(car.CurrentStationId, out var dockStation) || dockStation == null)
        {
          return false;
        }

        _currentYawDegrees = dockStation.GetEffectiveDockYawDegrees();
        _currentPitchDegrees = 0f;
        _hasInitializedYaw = true;
        var dockPos = dockStation.GetDockWorldPosition(car.StationDockOffset);
        dockPos.y = ApplyHeightConstraints(dockPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight)
          + ComputeAlignOffset(alignMode, car.CarBoundsHeight, car.CarBoundsMinY);
        dockPos = ApplyHullReferenceOffset(
          dockPos,
          RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees),
          car);
        output = new RailDriverStepOutput
        {
          HasValidPose = true,
          Position = dockPos,
          Rotation = RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees),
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

      EnsureSplineBuilt(
        line,
        stationA.GetDockWorldPosition(car.StationDockOffset),
        stationB.GetDockWorldPosition(car.StationDockOffset),
        car.Direction,
        graph.SplineSubdivisions,
        pylonClearanceHeight);

      // ExitingDock: glide smoothly out from the exact station/mid-dock pose to the
      // departure clearance point on the spline while holding yaw steady (zero spin in place).
      if (car.Status == RailCarStatus.ExitingDock)
      {
        var t = RailMotionTimeline.ComputeExitingNormalizedProgress(car, currentTicks, out var isExitComplete);
        if (!isExitComplete)
        {
          var s = t * t * (3f - 2f * t);
          var targetProg = float.IsNaN(car.ExitingTargetProgressDistance) || float.IsInfinity(car.ExitingTargetProgressDistance)
            ? 0f
            : Mathf.Clamp(car.ExitingTargetProgressDistance, 0f, _spline.TotalLength);
          var currentExitProgress = targetProg * s;

          var exitSubjectSnapshot = new RailCarPassingSnapshot
          {
            CarId = car.CarId,
            LineId = car.ActiveLineId,
            Direction = car.Direction,
            ProgressDistance = currentExitProgress,
            LineLength = _spline.TotalLength,
            CarBoundsHeight = car.CarBoundsHeight,
            IsActiveOnLine = true
          };
          var exitVerticalOffset = RailPassingResolver.ComputeVerticalOffset(
            in exitSubjectSnapshot,
            allActiveCars,
            encounterDistance,
            clearancePadding);

          var exitFallbackYaw = _hasInitializedYaw ? _currentYawDegrees : stationA.GetEffectiveDockYawDegrees();
          var exitTargetSplinePose = _spline.EvaluateAtDistance(targetProg, 0f, exitFallbackYaw);
          var exitStartYaw = float.IsNaN(car.ExitingStartYawDegrees) || float.IsInfinity(car.ExitingStartYawDegrees)
            ? exitTargetSplinePose.YawDegrees
            : VehicleStationData.NormalizeYawDegrees(car.ExitingStartYawDegrees);
          var exitStartPitch = float.IsNaN(car.ExitingStartPitchDegrees) || float.IsInfinity(car.ExitingStartPitchDegrees)
            ? 0f
            : car.ExitingStartPitchDegrees;
          var exitTargetPitch = IsReverseOriented(car.TravelYawOffsetDegrees)
            ? -exitTargetSplinePose.PitchDegrees
            : exitTargetSplinePose.PitchDegrees;

          var exitTargetPos = exitTargetSplinePose.Position;
          exitTargetPos.y = ApplyHeightConstraints(exitTargetPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight)
            + exitVerticalOffset
            + ComputeAlignOffset(alignMode, car.CarBoundsHeight, car.CarBoundsMinY);
          var exitTargetRot = RailSplineEvaluator.CreateYawPitchQuaternion(exitStartYaw, exitTargetPitch);
          exitTargetPos = ApplyHullReferenceOffset(exitTargetPos, exitTargetRot, car);

          var exitStartPos = RailSplineEvaluator.IsFinite(car.ExitingStartPosition)
            ? car.ExitingStartPosition
            : exitTargetPos;

          _currentYawDegrees = exitStartYaw;
          _currentPitchDegrees = Mathf.Lerp(exitStartPitch, exitTargetPitch, s);
          _hasInitializedYaw = true;

          var exitingRot = RailSplineEvaluator.CreateYawPitchQuaternion(_currentYawDegrees, _currentPitchDegrees);
          var exitingPos = Vector3.Lerp(exitStartPos, exitTargetPos, s);
          var exitDelta = exitTargetPos - exitStartPos;
          var exitDir = exitDelta.sqrMagnitude > 0.0001f ? exitDelta.normalized : Vector3.zero;
          ResetMonotonicLegProgress();
          output = new RailDriverStepOutput
          {
            HasValidPose = true,
            Position = exitingPos,
            Rotation = exitingRot,
            YawDegrees = _currentYawDegrees,
            ProgressDistance = currentExitProgress,
            VerticalOffset = exitVerticalOffset,
            HasArrivedAtLegEnd = false,
            TravelDirection = exitDir
          };
          return true;
        }
      }

      var progressDistance = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out var hasArrived);
      if (enforceMonotonicProgress && car.Status == RailCarStatus.Moving && deltaTime > 0f)
      {
        progressDistance = ClampMonotonicLegProgress(car, progressDistance);
      }
      else if (car.Status != RailCarStatus.Moving)
      {
        ResetMonotonicLegProgress();
      }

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

      var fallbackYaw = _hasInitializedYaw ? _currentYawDegrees : stationA.GetEffectiveDockYawDegrees();
      var pose = _spline.EvaluateAtDistance(progressDistance, 0f, fallbackYaw);
      var finalPos = pose.Position;
      finalPos.y = ApplyHeightConstraints(finalPos.y, car.HeightOffset, car.UseMinHeight, car.MinHeight)
        + verticalOffset
        + ComputeAlignOffset(alignMode, car.CarBoundsHeight, car.CarBoundsMinY);

      var targetYaw = ComputeMovingTargetYaw(car, pose.YawDegrees, progressDistance, _spline.TotalLength);
      var isReverseOriented = IsReverseOriented(car.TravelYawOffsetDegrees);
      var targetSplinePitch = isReverseOriented ? -pose.PitchDegrees : pose.PitchDegrees;

      if (!_hasInitializedYaw || yawTurnSpeedDegreesPerSec <= 0f || deltaTime <= 0f)
      {
        _currentYawDegrees = targetYaw;
        _currentPitchDegrees = targetSplinePitch;
        _hasInitializedYaw = true;
      }
      else
      {
        var maxStep = yawTurnSpeedDegreesPerSec * deltaTime;
        var target = targetYaw;
        if (yawSmoothingSeconds > 0f)
        {
          var t = 1f - Mathf.Exp(-deltaTime / yawSmoothingSeconds);
          target = Mathf.LerpAngle(_currentYawDegrees, targetYaw, t);
        }
        _currentYawDegrees = Mathf.MoveTowardsAngle(_currentYawDegrees, target, maxStep);

        var targetPitch = targetSplinePitch;
        if (yawSmoothingSeconds > 0f)
        {
          var t = 1f - Mathf.Exp(-deltaTime / yawSmoothingSeconds);
          targetPitch = Mathf.Lerp(_currentPitchDegrees, targetSplinePitch, t);
        }
        _currentPitchDegrees = Mathf.MoveTowards(
          _currentPitchDegrees,
          targetPitch,
          maxStep);
      }

      var smoothedRotation = RailSplineEvaluator.CreateYawPitchQuaternion(
        _currentYawDegrees,
        _currentPitchDegrees);
      finalPos = ApplyHullReferenceOffset(finalPos, smoothedRotation, car);

      output = new RailDriverStepOutput
      {
        HasValidPose = true,
        Position = finalPos,
        Rotation = smoothedRotation,
        YawDegrees = _currentYawDegrees,
        ProgressDistance = pose.ProgressDistance,
        VerticalOffset = verticalOffset,
        HasArrivedAtLegEnd = hasArrived || pose.IsComplete,
        TravelDirection = car.Status == RailCarStatus.Moving ? pose.TravelDirection : Vector3.zero
      };
      return true;
    }

    /// <summary>
    /// Evaluates the single canonical server-authoritative pose for a rail vehicle,
    /// combining spline/dock pose, vertical align mode, pylon clearance, and upward-only
    /// station dock stacking so server ZDO positioning and client animation agree identically.
    /// </summary>
    public bool TryEvaluateAuthoritativePose(
      RailCarState car,
      RailNetworkGraph graph,
      IEnumerable<RailCarState>? allCars,
      long currentTicks,
      float deltaTime,
      IReadOnlyList<RailCarPassingSnapshot>? allActiveCars,
      float encounterDistance,
      float clearancePadding,
      float yawTurnSpeedDegreesPerSec,
      out RailDriverStepOutput output,
      float pylonClearanceHeight = DefaultPylonClearanceHeight,
      bool enforceMonotonicProgress = false)
    {
      if (!TryStep(
            car,
            graph,
            currentTicks,
            deltaTime,
            allActiveCars,
            encounterDistance,
            clearancePadding,
            yawTurnSpeedDegreesPerSec,
            out output,
            car?.YawSmoothingSeconds ?? 0f,
            car?.VerticalAlignMode ?? RailVerticalAlignMode.Bottom,
            pylonClearanceHeight,
            enforceMonotonicProgress) || !output.HasValidPose)
      {
        return false;
      }

      if (car != null &&
          allCars != null &&
          (car.Status == RailCarStatus.Docked || car.Status == RailCarStatus.EnteringDock) &&
          !string.IsNullOrEmpty(car.CurrentStationId))
      {
        var dockStackOffset = RailPassingResolver.ComputeDockStackVerticalOffset(
          car.CarId,
          car.CarBoundsHeight,
          car.CurrentStationId,
          allCars,
          RailPassingResolver.DefaultDockStackPadding);
        if (dockStackOffset > 0f)
        {
          var stackFactor = 1f;
          if (car.Status == RailCarStatus.EnteringDock)
          {
            stackFactor = _lastDockingMoveSmoothT;
          }

          var appliedOffset = dockStackOffset * stackFactor;
          output.Position += Vector3.up * appliedOffset;
          output.VerticalOffset += appliedOffset;
        }
      }

      return true;
    }

    public static bool ShouldSyncAuthoritativeZdoPose(
      Vector3 currentZdoPosition,
      Quaternion currentZdoRotation,
      Vector3 targetPosition,
      Quaternion targetRotation,
      float positionThresholdSq = 0.0025f,
      float rotationAngleThresholdDeg = 0.25f)
    {
      if (!RailSplineEvaluator.IsFinite(targetPosition)) return false;
      if (!RailSplineEvaluator.IsFinite(currentZdoPosition)) return true;

      var posThreshSq = Mathf.Max(0f, positionThresholdSq);
      if ((currentZdoPosition - targetPosition).sqrMagnitude > posThreshSq) return true;

      var rotThresh = Mathf.Max(0f, rotationAngleThresholdDeg);
      return Quaternion.Angle(currentZdoRotation, targetRotation) > rotThresh;
    }

    public static bool SanitizeHullBounds(
      float width,
      float height,
      float length,
      float minY,
      Vector3 hullReference,
      Vector3 hullFront,
      Vector3 hullRear,
      out float safeWidth,
      out float safeHeight,
      out float safeLength,
      out float safeMinY,
      out Vector3 safeHullReference,
      out Vector3 safeHullFront,
      out Vector3 safeHullRear)
    {
      safeWidth = 4f;
      safeHeight = 4f;
      safeLength = 8f;
      safeMinY = 0f;
      safeHullReference = Vector3.zero;
      safeHullFront = Vector3.zero;
      safeHullRear = Vector3.zero;

      if (float.IsNaN(width) || float.IsInfinity(width) ||
          float.IsNaN(height) || float.IsInfinity(height) ||
          float.IsNaN(length) || float.IsInfinity(length) ||
          float.IsNaN(minY) || float.IsInfinity(minY) ||
          !RailSplineEvaluator.IsFinite(hullReference) ||
          !RailSplineEvaluator.IsFinite(hullFront) ||
          !RailSplineEvaluator.IsFinite(hullRear))
      {
        return false;
      }

      safeWidth = Mathf.Clamp(width, 0.5f, 128f);
      safeHeight = Mathf.Clamp(height, 0.5f, 128f);
      safeLength = Mathf.Clamp(length, 0.5f, 256f);
      safeMinY = Mathf.Clamp(minY, -64f, 64f);
      safeHullReference = ClampVector(hullReference, 128f);
      safeHullFront = ClampVector(hullFront, 128f);
      safeHullRear = ClampVector(hullRear, 128f);
      return true;
    }

    private static Vector3 ClampVector(Vector3 v, float maxAbs)
    {
      return new Vector3(
        Mathf.Clamp(v.x, -maxAbs, maxAbs),
        Mathf.Clamp(v.y, -maxAbs, maxAbs),
        Mathf.Clamp(v.z, -maxAbs, maxAbs));
    }

    private static Vector3 ApplyHullReferenceOffset(Vector3 splinePosition, Quaternion splineRotation, RailCarState car)
    {
      var reference = RailSplineEvaluator.IsFinite(car.HullLocalReferenceOffset)
        ? car.HullLocalReferenceOffset
        : Vector3.zero;
      var front = car.HullLocalFrontPoint;
      var rear = car.HullLocalRearPoint;
      if (!RailSplineEvaluator.IsFinite(front) || !RailSplineEvaluator.IsFinite(rear) ||
          (front.sqrMagnitude <= 0.0001f && rear.sqrMagnitude <= 0.0001f))
      {
        return splinePosition;
      }

      var targetLocal = car.Direction == RailTravelDirection.Forward ? front : rear;
      var offsetFromReference = targetLocal - reference;
      return splinePosition - splineRotation * offsetFromReference;
    }

    /// <summary>
    /// Vertical shift so the car's bottom/center/top sits on the guide line / dock.
    /// Accounts for local-space hull bottom (<paramref name="boundsMinY"/>) so building
    /// below the platform pivot lifts the vehicle to prevent collisions.
    /// </summary>
    public static float ComputeAlignOffset(RailVerticalAlignMode mode, float boundsHeight, float boundsMinY = 0f)
    {
      if (float.IsNaN(boundsHeight) || float.IsInfinity(boundsHeight) || boundsHeight <= 0f) return 0f;
      var safeMinY = float.IsNaN(boundsMinY) || float.IsInfinity(boundsMinY) ? 0f : boundsMinY;
      switch (mode)
      {
        case RailVerticalAlignMode.Center: return -(safeMinY + boundsHeight * 0.5f);
        case RailVerticalAlignMode.Top: return -(safeMinY + boundsHeight);
        default: return -safeMinY;
      }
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

    public static bool TryParseCarIdZdo(string carId, out long userId, out uint id)
    {
      userId = 0L;
      id = 0u;
      if (string.IsNullOrEmpty(carId) || !carId.StartsWith("railcar_", StringComparison.Ordinal))
      {
        return false;
      }

      var rest = carId.Substring("railcar_".Length);
      var sep = rest.IndexOf('_');
      if (sep <= 0 || sep >= rest.Length - 1)
      {
        return false;
      }

      return long.TryParse(rest.Substring(0, sep), out userId) &&
             uint.TryParse(rest.Substring(sep + 1), out id) &&
             (userId != 0L || id != 0u);
    }

    public static bool IsWithinDockingRange(Vector3 carPosition, Vector3 stationPosition, float maxDockingDistance)
    {
      if (maxDockingDistance <= 0f || float.IsNaN(maxDockingDistance) || float.IsInfinity(maxDockingDistance))
      {
        return false;
      }
      if (!RailSplineEvaluator.IsFinite(carPosition) || !RailSplineEvaluator.IsFinite(stationPosition))
      {
        return false;
      }

      return (carPosition - stationPosition).sqrMagnitude <= maxDockingDistance * maxDockingDistance;
    }

    /// <summary>
    /// Computes a smooth, monotonic kinematic step toward <paramref name="targetPosition"/>
    /// that prevents backward thrashing along <paramref name="travelDirection"/> and smooths
    /// small catch-up offsets instead of abruptly lunging at 1.5x speed.
    /// </summary>
    public static void ComputeAntiThrashKinematicStep(
      Vector3 currentPosition,
      Quaternion currentRotation,
      Vector3 targetPosition,
      Quaternion targetRotation,
      Vector3 travelDirection,
      float baseMoveSpeed,
      float maxMoveSpeed,
      float maxTurnDegreesPerSec,
      float deltaTime,
      out Vector3 nextPosition,
      out Quaternion nextRotation,
      float catchUpGain = DefaultAntiThrashCatchUpGain)
    {
      if (!RailSplineEvaluator.IsFinite(currentPosition) ||
          !RailSplineEvaluator.IsFinite(targetPosition) ||
          float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f ||
          float.IsNaN(maxMoveSpeed) || float.IsInfinity(maxMoveSpeed) || maxMoveSpeed <= 0f)
      {
        nextPosition = currentPosition;
        nextRotation = currentRotation;
        return;
      }

      if (!RailSplineEvaluator.IsFinite(travelDirection) || travelDirection.sqrMagnitude <= 0.0001f)
      {
        ComputeSafeKinematicStep(
          currentPosition,
          currentRotation,
          targetPosition,
          targetRotation,
          maxMoveSpeed,
          maxTurnDegreesPerSec,
          deltaTime,
          out nextPosition,
          out nextRotation);
        return;
      }

      var dir = travelDirection.normalized;
      var safeBaseSpeed = float.IsNaN(baseMoveSpeed) || float.IsInfinity(baseMoveSpeed) || baseMoveSpeed < 0f
        ? maxMoveSpeed
        : Mathf.Min(baseMoveSpeed, maxMoveSpeed);
      var safeGain = float.IsNaN(catchUpGain) || float.IsInfinity(catchUpGain) || catchUpGain < 0f
        ? DefaultAntiThrashCatchUpGain
        : catchUpGain;

      var delta = targetPosition - currentPosition;
      var forwardError = Vector3.Dot(delta, dir);
      var lateralDelta = delta - dir * forwardError;
      var maxStep = maxMoveSpeed * deltaTime;
      var nominalStep = safeBaseSpeed * deltaTime;

      float forwardStep;
      if (forwardError <= 0f)
      {
        // Anti-reversal guard: never yank a moving rail vehicle backward along its track.
        forwardStep = 0f;
      }
      else if (forwardError <= nominalStep)
      {
        forwardStep = forwardError;
      }
      else
      {
        var excess = forwardError - nominalStep;
        var smoothExtra = excess * (1f - Mathf.Exp(-safeGain * deltaTime));
        forwardStep = Mathf.Min(forwardError, Mathf.Min(maxStep, nominalStep + smoothExtra));
      }

      var lateralDist = lateralDelta.magnitude;
      var lateralStepVec = lateralDist > maxStep && lateralDist > 0.00001f
        ? lateralDelta * (maxStep / lateralDist)
        : lateralDelta;

      var combinedStep = dir * forwardStep + lateralStepVec;
      var combinedDist = combinedStep.magnitude;
      if (combinedDist > maxStep && combinedDist > 0.00001f)
      {
        combinedStep *= maxStep / combinedDist;
      }

      nextPosition = currentPosition + combinedStep;

      if (maxTurnDegreesPerSec <= 0f)
      {
        nextRotation = targetRotation;
      }
      else
      {
        var currentYaw = ExtractYawDegrees(currentRotation);
        var targetYaw = ExtractYawDegrees(targetRotation);
        var currentPitch = ExtractPitchDegrees(currentRotation);
        var targetPitch = ExtractPitchDegrees(targetRotation);
        var nextYaw = Mathf.MoveTowardsAngle(currentYaw, targetYaw, maxTurnDegreesPerSec * deltaTime);
        var nextPitch = Mathf.MoveTowardsAngle(currentPitch, targetPitch, maxTurnDegreesPerSec * deltaTime);
        nextRotation = RailSplineEvaluator.CreateYawPitchQuaternion(nextYaw, nextPitch);
      }
    }

    /// <summary>
    /// Caps per-FixedUpdate kinematic displacement and rotation so Rigidbody.MovePosition
    /// never imparts a huge impulse that flings players standing on deck.
    /// </summary>
    public static void ComputeSafeKinematicStep(
      Vector3 currentPosition,
      Quaternion currentRotation,
      Vector3 targetPosition,
      Quaternion targetRotation,
      float maxMoveSpeed,
      float maxTurnDegreesPerSec,
      float deltaTime,
      out Vector3 nextPosition,
      out Quaternion nextRotation)
    {
      if (deltaTime <= 0f || maxMoveSpeed <= 0f)
      {
        nextPosition = currentPosition;
        nextRotation = currentRotation;
        return;
      }

      var maxStep = maxMoveSpeed * deltaTime;
      nextPosition = Vector3.MoveTowards(currentPosition, targetPosition, maxStep);

      if (maxTurnDegreesPerSec <= 0f)
      {
        nextRotation = targetRotation;
      }
      else
      {
        var currentYaw = ExtractYawDegrees(currentRotation);
        var targetYaw = ExtractYawDegrees(targetRotation);
        var currentPitch = ExtractPitchDegrees(currentRotation);
        var targetPitch = ExtractPitchDegrees(targetRotation);
        var nextYaw = Mathf.MoveTowardsAngle(currentYaw, targetYaw, maxTurnDegreesPerSec * deltaTime);
        var nextPitch = Mathf.MoveTowardsAngle(currentPitch, targetPitch, maxTurnDegreesPerSec * deltaTime);
        nextRotation = RailSplineEvaluator.CreateYawPitchQuaternion(nextYaw, nextPitch);
      }
    }

    /// <summary>
    /// Returns true when the visual vehicle pose has fallen far enough behind its
    /// authoritative timeline pose (for example after unpausing, a lag spike, or zone load)
    /// that it should snap atomically to stay true to its promised route ETA rather than
    /// lagging behind under the normal kinematic speed cap.
    /// </summary>
    public static bool ShouldSnapResyncPose(
      Vector3 currentPosition,
      Vector3 targetPosition,
      float maxMoveSpeed,
      float deltaTime,
      float minSnapDistance = DefaultSnapResyncDistance)
    {
      if (!RailSplineEvaluator.IsFinite(currentPosition) || !RailSplineEvaluator.IsFinite(targetPosition))
      {
        return false;
      }

      var safeMin = float.IsNaN(minSnapDistance) || float.IsInfinity(minSnapDistance)
        ? DefaultSnapResyncDistance
        : Mathf.Max(0.25f, minSnapDistance);
      var safeSpeed = float.IsNaN(maxMoveSpeed) || float.IsInfinity(maxMoveSpeed) ? 0f : Mathf.Max(0f, maxMoveSpeed);
      var safeDt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) ? 0f : Mathf.Max(0f, deltaTime);
      var threshold = Mathf.Max(safeMin, safeSpeed * safeDt * 4f);
      return (targetPosition - currentPosition).sqrMagnitude > threshold * threshold;
    }

    public static bool ShouldSnapKinematicResync(
      bool allowSnapResync,
      Vector3 currentPosition,
      Vector3 targetPosition,
      float maxMoveSpeed,
      float deltaTime,
      float minSnapDistance = DefaultSnapResyncDistance)
    {
      if (!allowSnapResync)
      {
        return false;
      }

      return ShouldSnapResyncPose(
        currentPosition,
        targetPosition,
        maxMoveSpeed,
        deltaTime,
        minSnapDistance);
    }

    public static bool ShouldSnapScheduledResync(
      bool allowSnapResync,
      bool hasAppliedCanonicalPose,
      Vector3 currentPosition,
      Vector3 targetPosition,
      float maxMoveSpeed,
      float deltaTime)
    {
      return !hasAppliedCanonicalPose &&
             ShouldSnapKinematicResync(
               allowSnapResync,
               currentPosition,
               targetPosition,
               maxMoveSpeed,
               deltaTime);
    }

    public static void ConfigureRailKinematicRigidbody(
      Rigidbody? body,
      RigidbodyInterpolation interpolation = RigidbodyInterpolation.Interpolate)
    {
      if (body == null)
      {
        return;
      }

      if (!body.isKinematic)
      {
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
      }
      body.isKinematic = true;
      body.useGravity = false;
      body.interpolation = interpolation;
    }

    /// <summary>
    /// Computes a passenger's new world position when their vehicle atomically snaps from
    /// (<paramref name="oldVehiclePos"/>, <paramref name="oldVehicleRot"/>) to
    /// (<paramref name="newVehiclePos"/>, <paramref name="newVehicleRot"/>), preserving
    /// their exact local offset without imparting physics acceleration.
    /// </summary>
    public static void ComputePassengerResyncTransform(
      Vector3 oldVehiclePos,
      Quaternion oldVehicleRot,
      Vector3 newVehiclePos,
      Quaternion newVehicleRot,
      Vector3 passengerWorldPos,
      out Vector3 newPassengerWorldPos)
    {
      if (!RailSplineEvaluator.IsFinite(oldVehiclePos) ||
          !RailSplineEvaluator.IsFinite(newVehiclePos) ||
          !RailSplineEvaluator.IsFinite(passengerWorldPos))
      {
        newPassengerWorldPos = passengerWorldPos;
        return;
      }

      var normSq =
        oldVehicleRot.x * oldVehicleRot.x +
        oldVehicleRot.y * oldVehicleRot.y +
        oldVehicleRot.z * oldVehicleRot.z +
        oldVehicleRot.w * oldVehicleRot.w;
      var invOldRot = normSq > 1e-8f
        ? new Quaternion(
          -oldVehicleRot.x / normSq,
          -oldVehicleRot.y / normSq,
          -oldVehicleRot.z / normSq,
          oldVehicleRot.w / normSq)
        : Quaternion.identity;
      var localOffset = invOldRot * (passengerWorldPos - oldVehiclePos);
      newPassengerWorldPos = newVehiclePos + newVehicleRot * localOffset;
    }


    public static float ExtractPitchDegrees(Quaternion q)
    {
      var sinp = Mathf.Clamp(2f * (q.w * q.x - q.y * q.z), -1f, 1f);
      return Mathf.Asin(sinp) * Mathf.Rad2Deg;
    }

    public static float ExtractYawDegrees(Quaternion q)
    {
      var sinyCosp = 2f * (q.w * q.y + q.x * q.z);
      var cosyCosp = 1f - 2f * (q.y * q.y + q.z * q.z);
      return Mathf.Atan2(sinyCosp, cosyCosp) * Mathf.Rad2Deg;
    }

    /// <summary>
    /// Chooses 0 or 180 degrees travel yaw offset so a departing vehicle does not perform
    /// a 180-degree spin in place when exiting a station onto a line pointing behind it.
    /// </summary>
    public static float ComputeDepartureTravelYawOffset(float departureYawDegrees, float outgoingSplineYawDegrees)
    {
      var safeDep = float.IsNaN(departureYawDegrees) || float.IsInfinity(departureYawDegrees) ? 0f : departureYawDegrees;
      var safeOut = float.IsNaN(outgoingSplineYawDegrees) || float.IsInfinity(outgoingSplineYawDegrees) ? 0f : outgoingSplineYawDegrees;
      return Mathf.Abs(Mathf.DeltaAngle(safeDep, safeOut)) > 90f ? 180f : 0f;
    }

    public static bool IsReverseOriented(float travelYawOffsetDegrees)
    {
      if (float.IsNaN(travelYawOffsetDegrees) || float.IsInfinity(travelYawOffsetDegrees)) return false;
      return Mathf.Abs(Mathf.DeltaAngle(travelYawOffsetDegrees, 180f)) < 45f;
    }

    /// <summary>
    /// Computes the distance a departing vehicle travels straight out of its station
    /// holding its docked yaw before smoothly aligning to the rail spline tangent.
    /// </summary>
    public static float ComputeDepartureClearanceDistance(float boundsLength, float boundsWidth, float lineLength)
    {
      if (float.IsNaN(lineLength) || float.IsInfinity(lineLength) || lineLength <= 0f) return 0f;
      var safeLen = float.IsNaN(boundsLength) || float.IsInfinity(boundsLength) ? 0f : Mathf.Max(0f, boundsLength);
      var safeWid = float.IsNaN(boundsWidth) || float.IsInfinity(boundsWidth) ? 0f : Mathf.Max(0f, boundsWidth);
      var desired = Mathf.Max(MinDepartureClearanceDistance, Mathf.Max(safeLen, safeWid) * 1.25f);
      return Mathf.Min(desired, lineLength * 0.35f);
    }

    /// <summary>
    /// Computes the desired moving yaw along the spline, holding the departure station's
    /// dock yaw while exiting the station so the hull never spins in place into players or objects.
    /// </summary>
    public static float ComputeMovingTargetYaw(
      RailCarState car,
      float splineYawDegrees,
      float progressDistance,
      float lineLength)
    {
      var safeSplineYaw = float.IsNaN(splineYawDegrees) || float.IsInfinity(splineYawDegrees) ? 0f : splineYawDegrees;
      var yawOffset = float.IsNaN(car.TravelYawOffsetDegrees) || float.IsInfinity(car.TravelYawOffsetDegrees)
        ? 0f
        : car.TravelYawOffsetDegrees;
      var travelYaw = VehicleStationData.NormalizeYawDegrees(safeSplineYaw + yawOffset);

      if (!car.HasDepartureYaw)
      {
        return travelYaw;
      }

      var departureYaw = float.IsNaN(car.DepartureYawDegrees) || float.IsInfinity(car.DepartureYawDegrees)
        ? travelYaw
        : VehicleStationData.NormalizeYawDegrees(car.DepartureYawDegrees);

      var clearance = ComputeDepartureClearanceDistance(car.CarBoundsLength, car.CarBoundsWidth, lineLength);
      if (progressDistance <= clearance)
      {
        return departureYaw;
      }

      var blendDist = Mathf.Min(DepartureYawBlendDistance, Mathf.Max(1f, Mathf.Max(0f, lineLength) * 0.2f));
      var blendT = Mathf.Clamp01((progressDistance - clearance) / blendDist);
      var smoothT = blendT * blendT * (3f - 2f * blendT);
      return VehicleStationData.NormalizeYawDegrees(Mathf.LerpAngle(departureYaw, travelYaw, smoothT));
    }

    private void EnsureSplineBuilt(
      RailLineData line,
      Vector3 stationAPos,
      Vector3 stationBPos,
      RailTravelDirection direction,
      int subdivisions,
      float pylonClearanceHeight)
    {
      var poleCount = line.PylonTowers?.Count ?? 0;
      var clampedClearance = Mathf.Max(0f, pylonClearanceHeight);
      if (string.Equals(_cachedLineId, line.LineId, StringComparison.Ordinal) &&
          _cachedDirection == direction &&
          _cachedPoleCount == poleCount &&
          Mathf.Abs(_cachedLineLength - line.CachedArcLength) < 0.001f &&
          Mathf.Abs(_cachedPylonClearanceHeight - clampedClearance) < 0.001f &&
          (_cachedStationAPos - stationAPos).sqrMagnitude < 0.0001f &&
          (_cachedStationBPos - stationBPos).sqrMagnitude < 0.0001f)
      {
        return;
      }

      var controlPoints = RailSplineEvaluator.BuildControlPoints(stationAPos, stationBPos, line.PylonTowers, direction);
      if (clampedClearance > 0f && controlPoints.Count > 2)
      {
        for (var i = 1; i < controlPoints.Count - 1; i++)
        {
          var pt = controlPoints[i];
          pt.y += clampedClearance;
          controlPoints[i] = pt;
        }
      }

      _spline.Build(controlPoints, subdivisions);
      _cachedLineId = line.LineId;
      _cachedDirection = direction;
      _cachedPoleCount = poleCount;
      _cachedLineLength = line.CachedArcLength;
      _cachedPylonClearanceHeight = clampedClearance;
      _cachedStationAPos = stationAPos;
      _cachedStationBPos = stationBPos;
    }
  }

  /// <summary>
  /// Maintains a smooth, monotonic tick clock for client-side kinematic rail motion.
  /// Absorbs Update/FixedUpdate frame-pacing stalls, periodic network-time adjustments,
  /// and small forward/backward jumps by gently adjusting playback rate instead of
  /// snapping or reversing the vehicle along its spline.
  /// </summary>
  public sealed class RailSmoothedClock
  {
    public const double DefaultCatchUpGain = 2.0;
    public const double DefaultMaxCatchUpFraction = 0.25;
    public const double DefaultMaxSlowDownFraction = 0.25;
    public const double DefaultHardResyncThresholdSeconds = 5.0;

    private long _smoothedTicks;
    private bool _initialized;

    public bool IsInitialized => _initialized;
    public long CurrentTicks => _smoothedTicks;
    public double LastErrorSeconds { get; private set; }
    public int HardResyncCount { get; private set; }

    public void Reset()
    {
      _smoothedTicks = 0L;
      _initialized = false;
      LastErrorSeconds = 0.0;
      HardResyncCount = 0;
    }

    public long Step(
      long rawNetworkTicks,
      float deltaTime,
      double catchUpGain = DefaultCatchUpGain,
      double maxCatchUpFraction = DefaultMaxCatchUpFraction,
      double maxSlowDownFraction = DefaultMaxSlowDownFraction,
      double hardResyncThresholdSeconds = DefaultHardResyncThresholdSeconds,
      bool allowBackwardHardResync = true)
    {
      if (!_initialized)
      {
        _smoothedTicks = rawNetworkTicks;
        _initialized = true;
        LastErrorSeconds = 0.0;
        return _smoothedTicks;
      }

      if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
      {
        return _smoothedTicks;
      }

      var dt = (double)deltaTime;
      var safeGain = double.IsNaN(catchUpGain) || double.IsInfinity(catchUpGain) || catchUpGain < 0.0
        ? DefaultCatchUpGain
        : catchUpGain;
      var safeMaxCatchUp = double.IsNaN(maxCatchUpFraction) || double.IsInfinity(maxCatchUpFraction) || maxCatchUpFraction < 0.0
        ? DefaultMaxCatchUpFraction
        : Math.Min(maxCatchUpFraction, 1.0);
      var safeMaxSlowDown = double.IsNaN(maxSlowDownFraction) || double.IsInfinity(maxSlowDownFraction) || maxSlowDownFraction < 0.0
        ? DefaultMaxSlowDownFraction
        : Math.Min(maxSlowDownFraction, 0.9);
      var safeHardThreshold = double.IsNaN(hardResyncThresholdSeconds) || double.IsInfinity(hardResyncThresholdSeconds) || hardResyncThresholdSeconds <= 0.0
        ? DefaultHardResyncThresholdSeconds
        : hardResyncThresholdSeconds;

      var predictedTicks = _smoothedTicks + (long)Math.Round(dt * TimeSpan.TicksPerSecond);
      var errorSeconds = (rawNetworkTicks - predictedTicks) / (double)TimeSpan.TicksPerSecond;
      LastErrorSeconds = errorSeconds;

      if (Math.Abs(errorSeconds) >= safeHardThreshold && (errorSeconds > 0.0 || allowBackwardHardResync))
      {
        _smoothedTicks = rawNetworkTicks;
        HardResyncCount++;
        return _smoothedTicks;
      }

      var rawCorrection = errorSeconds * safeGain * dt;
      var maxAdvance = dt * safeMaxCatchUp;
      var maxSlowdown = -dt * safeMaxSlowDown;
      var clampedCorrection = Math.Max(maxSlowdown, Math.Min(maxAdvance, rawCorrection));

      var effectiveDt = dt + clampedCorrection;
      _smoothedTicks += (long)Math.Round(effectiveDt * TimeSpan.TicksPerSecond);
      return _smoothedTicks;
    }
  }
}
