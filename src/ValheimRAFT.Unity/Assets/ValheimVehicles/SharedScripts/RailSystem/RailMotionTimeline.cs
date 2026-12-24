using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# deterministic timeline calculator converting server/client synchronized ticks
  /// into exact arc distance along the active rail line.
  /// </summary>
  public static class RailMotionTimeline
  {
    public static float ComputeProgressDistance(RailCarState car, long currentTicks, out bool hasArrived)
    {
      hasArrived = false;
      if (car == null) return 0f;

      var lineLength = Mathf.Max(0f, car.LineLength);

      if (car.Status == RailCarStatus.ExitingDock)
      {
        var targetProgress = float.IsNaN(car.ExitingTargetProgressDistance) || float.IsInfinity(car.ExitingTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(car.ExitingTargetProgressDistance, 0f, lineLength);
        var t = ComputeExitingNormalizedProgress(car, currentTicks, out var isExitComplete);
        if (!isExitComplete)
        {
          var s = t * t * (3f - 2f * t);
          return Mathf.Clamp(targetProgress * s, 0f, lineLength);
        }

        if (car.Speed <= 0f || lineLength <= 0.0001f)
        {
          hasArrived = lineLength <= 0.0001f;
          return targetProgress;
        }

        var exitDur = float.IsNaN(car.ExitingDurationSeconds) || float.IsInfinity(car.ExitingDurationSeconds)
          ? 0f
          : Mathf.Max(0f, car.ExitingDurationSeconds);
        var exitEndTicks = car.ExitingStartTicks + TimeSpan.FromSeconds(exitDur).Ticks;
        var moveElapsedSec = (float)(Math.Max(0L, currentTicks - exitEndTicks) / (double)TimeSpan.TicksPerSecond);
        var rawExitMoveDist = targetProgress + moveElapsedSec * car.Speed;
        if (rawExitMoveDist >= lineLength)
        {
          hasArrived = true;
          return lineLength;
        }

        return Mathf.Max(0f, rawExitMoveDist);
      }

      if (car.Status == RailCarStatus.Transitioning)
      {
        var targetProg = float.IsNaN(car.TransitionTargetProgressDistance) || float.IsInfinity(car.TransitionTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(car.TransitionTargetProgressDistance, 0f, lineLength);
        return targetProg;
      }

      if (car.Status != RailCarStatus.Moving)
      {
        var stopped = Mathf.Clamp(car.StopProgressDistance, 0f, lineLength);
        hasArrived = car.Status == RailCarStatus.Docked || car.Status == RailCarStatus.EnteringDock;
        return stopped;
      }

      if (car.Speed <= 0f || lineLength <= 0.0001f)
      {
        hasArrived = lineLength <= 0.0001f;
        return Mathf.Clamp(car.StopProgressDistance, 0f, lineLength);
      }

      var elapsedTicks = Math.Max(0L, currentTicks - car.DepartureTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      var rawDistance = car.StopProgressDistance + elapsedSeconds * car.Speed;

      if (rawDistance >= lineLength)
      {
        hasArrived = true;
        return lineLength;
      }

      return Mathf.Max(0f, rawDistance);
    }

    public static void PauseAtCurrentTime(RailCarState car, long currentTicks, RailCarStatus newStatus = RailCarStatus.Stopped)
    {
      if (car == null) return;
      var currentDist = ComputeProgressDistance(car, currentTicks, out _);
      car.StopProgressDistance = currentDist;
      car.Status = newStatus;
    }

    public static void ResumeAtCurrentTime(RailCarState car, long currentTicks)
    {
      if (car == null) return;
      car.DepartureTicks = currentTicks;
      car.Status = RailCarStatus.Moving;
    }

    public static void StartLeg(
      RailCarState car,
      string lineId,
      RailTravelDirection direction,
      float lineLength,
      float speed,
      long startTicks,
      bool isAutoDispatch)
    {
      StartLegAtProgress(car, lineId, direction, lineLength, 0f, speed, startTicks, isAutoDispatch);
    }

    public static void StartLegAtProgress(
      RailCarState car,
      string lineId,
      RailTravelDirection direction,
      float lineLength,
      float startProgressDistance,
      float speed,
      long startTicks,
      bool isAutoDispatch)
    {
      if (car == null) return;
      var clampedLength = Mathf.Max(0f, lineLength);
      car.ActiveLineId = lineId ?? string.Empty;
      car.Direction = direction;
      car.LineLength = clampedLength;
      car.Speed = Mathf.Max(0.1f, speed);
      car.StopProgressDistance = Mathf.Clamp(startProgressDistance, 0f, clampedLength);
      car.DepartureTicks = startTicks;
      car.IsAutoDispatch = isAutoDispatch;
      car.Status = RailCarStatus.Moving;
    }

    /// <summary>
    /// Returns true when the car is positioned mid-way along an active rail line (strictly between
    /// its departure and arrival endpoints) and outputs its current progress distance along the active line.
    /// </summary>
    public static bool IsMidLine(RailCarState? car, long currentTicks, out float progressDistance)
    {
      progressDistance = 0f;
      if (car == null ||
          car.Status == RailCarStatus.Docked ||
          car.Status == RailCarStatus.EnteringDock ||
          car.Status == RailCarStatus.ExitingDock)
      {
        return false;
      }
      if (string.IsNullOrEmpty(car.ActiveLineId)) return false;

      var lineLength = Mathf.Max(0f, car.LineLength);
      if (lineLength <= 0.02f) return false;

      var dist = ComputeProgressDistance(car, currentTicks, out _);
      if (dist <= 0.01f || dist >= lineLength - 0.01f) return false;

      progressDistance = dist;
      return true;
    }

    /// <summary>
    /// Returns true if a Rail Station UI should offer the Eitr summon button to bring
    /// <paramref name="car"/> to <paramref name="stationId"/>.
    /// Returns false if the car is already at the station or currently moving.
    /// </summary>
    public static bool CanSummonCarToStation(RailCarState? car, string? stationId)
    {
      if (car == null || string.IsNullOrEmpty(stationId)) return false;
      if (car.Status == RailCarStatus.Moving ||
          car.Status == RailCarStatus.EnteringDock ||
          car.Status == RailCarStatus.ExitingDock ||
          car.Status == RailCarStatus.Transitioning)
      {
        return false;
      }
      if (string.IsNullOrEmpty(car.CurrentStationId)) return false;
      return !string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Computes the deterministic normalized progress [0..1] of a car's EnteringDock alignment sequence.
    /// Returns 1 and <paramref name="isComplete"/> = true when entering dock has finished or is not active.
    /// </summary>
    public static float ComputeDockingNormalizedProgress(RailCarState? car, long currentTicks, out bool isComplete)
    {
      if (car == null || car.Status != RailCarStatus.EnteringDock)
      {
        isComplete = true;
        return 1f;
      }

      var duration = car.DockingDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f)
      {
        isComplete = true;
        return 1f;
      }

      var elapsedTicks = Math.Max(0L, currentTicks - car.DockingStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      if (elapsedSeconds >= duration)
      {
        isComplete = true;
        return 1f;
      }

      isComplete = false;
      return Mathf.Clamp01(elapsedSeconds / duration);
    }

    /// <summary>
    /// Returns remaining seconds in the current EnteringDock sequence, or 0 if not entering dock or complete.
    /// </summary>
    public static float ComputeDockingRemainingSeconds(RailCarState? car, long currentTicks)
    {
      if (car == null || car.Status != RailCarStatus.EnteringDock) return 0f;
      var duration = car.DockingDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f) return 0f;

      var elapsedTicks = Math.Max(0L, currentTicks - car.DockingStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      return Mathf.Max(0f, duration - elapsedSeconds);
    }

    /// <summary>
    /// Computes the deterministic normalized progress [0..1] of a car's ExitingDock clearance sequence.
    /// Returns 1 and <paramref name="isComplete"/> = true when exiting dock has finished or is not active.
    /// </summary>
    public static float ComputeExitingNormalizedProgress(RailCarState? car, long currentTicks, out bool isComplete)
    {
      if (car == null || car.Status != RailCarStatus.ExitingDock)
      {
        isComplete = true;
        return 1f;
      }

      var duration = car.ExitingDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f)
      {
        isComplete = true;
        return 1f;
      }

      var elapsedTicks = Math.Max(0L, currentTicks - car.ExitingStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      if (elapsedSeconds >= duration)
      {
        isComplete = true;
        return 1f;
      }

      isComplete = false;
      return Mathf.Clamp01(elapsedSeconds / duration);
    }

    /// <summary>
    /// Returns remaining seconds in the current ExitingDock sequence, or 0 if not exiting dock or complete.
    /// </summary>
    public static float ComputeExitingRemainingSeconds(RailCarState? car, long currentTicks)
    {
      if (car == null || car.Status != RailCarStatus.ExitingDock) return 0f;
      var duration = car.ExitingDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f) return 0f;

      var elapsedTicks = Math.Max(0L, currentTicks - car.ExitingStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      return Mathf.Max(0f, duration - elapsedSeconds);
    }

    public static float ComputeTransitionNormalizedProgress(RailCarState? car, long currentTicks, out bool isComplete)
    {
      if (car == null || car.Status != RailCarStatus.Transitioning)
      {
        isComplete = true;
        return 1f;
      }

      var duration = car.TransitionDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f)
      {
        isComplete = true;
        return 1f;
      }

      var elapsedTicks = Math.Max(0L, currentTicks - car.TransitionStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      if (elapsedSeconds >= duration)
      {
        isComplete = true;
        return 1f;
      }

      isComplete = false;
      return Mathf.Clamp01(elapsedSeconds / duration);
    }

    public static float ComputeTransitionRemainingSeconds(RailCarState? car, long currentTicks)
    {
      if (car == null || car.Status != RailCarStatus.Transitioning) return 0f;
      var duration = car.TransitionDurationSeconds;
      if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0.0001f) return 0f;

      var elapsedTicks = Math.Max(0L, currentTicks - car.TransitionStartTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      return Mathf.Max(0f, duration - elapsedSeconds);
    }

    public static float ComputeTransitionPhaseDurations(
      Vector3 startPosition,
      float startYawDegrees,
      float startPitchDegrees,
      Vector3 targetPosition,
      float targetYawDegrees,
      float targetPitchDegrees,
      float linearSpeed,
      float yawTurnSpeed,
      out float turnDurationSeconds,
      out float moveDurationSeconds)
    {
      turnDurationSeconds = 0f;
      moveDurationSeconds = 0f;

      var safeStartYaw = float.IsNaN(startYawDegrees) || float.IsInfinity(startYawDegrees) ? 0f : startYawDegrees;
      var safeTargetYaw = float.IsNaN(targetYawDegrees) || float.IsInfinity(targetYawDegrees) ? 0f : targetYawDegrees;
      var safeStartPitch = float.IsNaN(startPitchDegrees) || float.IsInfinity(startPitchDegrees) ? 0f : startPitchDegrees;
      var safeTargetPitch = float.IsNaN(targetPitchDegrees) || float.IsInfinity(targetPitchDegrees) ? 0f : targetPitchDegrees;

      var yawDelta = Mathf.Abs(Mathf.DeltaAngle(safeStartYaw, safeTargetYaw));
      var pitchDelta = Mathf.Abs(Mathf.DeltaAngle(safeStartPitch, safeTargetPitch));
      var posDelta = RailSplineEvaluator.IsFinite(startPosition) && RailSplineEvaluator.IsFinite(targetPosition)
        ? Vector3.Distance(startPosition, targetPosition)
        : 0f;

      var needsTurn = yawDelta > 0.5f || pitchDelta > 0.5f;
      var needsMove = posDelta > 0.05f;
      if (!needsTurn && !needsMove)
      {
        return 0f;
      }

      var safeLinear = float.IsNaN(linearSpeed) || float.IsInfinity(linearSpeed) || linearSpeed <= 0.01f
        ? RailCarMovementDriverCore.DefaultDockingLinearSpeed
        : linearSpeed;
      var safeTurn = float.IsNaN(yawTurnSpeed) || float.IsInfinity(yawTurnSpeed) || yawTurnSpeed <= 0.01f
        ? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed
        : yawTurnSpeed;

      const float smoothstepPeakFactor = 1.5f;
      turnDurationSeconds = needsTurn
        ? Mathf.Max((yawDelta * smoothstepPeakFactor) / safeTurn, (pitchDelta * smoothstepPeakFactor) / safeTurn)
        : 0f;
      moveDurationSeconds = needsMove
        ? (posDelta * smoothstepPeakFactor) / safeLinear
        : 0f;

      var rawTotal = turnDurationSeconds + moveDurationSeconds;
      if (rawTotal < 0.5f)
      {
        var scale = 0.5f / Mathf.Max(0.0001f, rawTotal);
        turnDurationSeconds *= scale;
        moveDurationSeconds *= scale;
        return 0.5f;
      }

      return rawTotal;
    }

    public static void ClearTransitionState(RailCarState? car)
    {
      if (car == null) return;
      car.TransitionStartTicks = 0L;
      car.TransitionDurationSeconds = 0f;
      car.TransitionTurnFraction = 0f;
      car.TransitionTargetProgressDistance = 0f;
    }

    public static void ClearStoppedPose(RailCarState? car)
    {
      if (car == null) return;
      car.HasStoppedPose = false;
    }

    /// <summary>
    /// Computes a gentle, smoothstep-safe duration (seconds) for gliding out of a station dock
    /// to the departure clearance point without rotating in place.
    /// </summary>
    public static float ComputeExitingDurationSeconds(
      Vector3 startPosition,
      Vector3 targetPosition,
      float exitingLinearSpeed)
    {
      var posDelta = RailSplineEvaluator.IsFinite(startPosition) && RailSplineEvaluator.IsFinite(targetPosition)
        ? Vector3.Distance(startPosition, targetPosition)
        : 0f;
      if (posDelta <= 0.05f)
      {
        return 0f;
      }

      var safeLinear = float.IsNaN(exitingLinearSpeed) || float.IsInfinity(exitingLinearSpeed) || exitingLinearSpeed <= 0.01f
        ? RailCarMovementDriverCore.DefaultDockingLinearSpeed
        : exitingLinearSpeed;

      const float smoothstepPeakFactor = 1.5f;
      return Mathf.Max(0.5f, (posDelta * smoothstepPeakFactor) / safeLinear);
    }

    /// <summary>
    /// Computes the sequential turn-then-move phase durations (seconds) for docking a vehicle
    /// from its arrival pose into the station dock pose so it finishes rotating outside the dock
    /// before translating into the base.
    /// </summary>
    public static float ComputeDockingPhaseDurations(
      Vector3 startPosition,
      float startYawDegrees,
      float startPitchDegrees,
      Vector3 targetPosition,
      float targetYawDegrees,
      float dockingLinearSpeed,
      float dockingYawTurnSpeed,
      out float turnDurationSeconds,
      out float moveDurationSeconds)
    {
      turnDurationSeconds = 0f;
      moveDurationSeconds = 0f;

      var safeStartYaw = float.IsNaN(startYawDegrees) || float.IsInfinity(startYawDegrees) ? 0f : startYawDegrees;
      var safeTargetYaw = float.IsNaN(targetYawDegrees) || float.IsInfinity(targetYawDegrees) ? 0f : targetYawDegrees;
      var safeStartPitch = float.IsNaN(startPitchDegrees) || float.IsInfinity(startPitchDegrees) ? 0f : startPitchDegrees;

      var yawDelta = Mathf.Abs(Mathf.DeltaAngle(safeStartYaw, safeTargetYaw));
      var pitchDelta = Mathf.Abs(Mathf.DeltaAngle(safeStartPitch, 0f));
      var posDelta = RailSplineEvaluator.IsFinite(startPosition) && RailSplineEvaluator.IsFinite(targetPosition)
        ? Vector3.Distance(startPosition, targetPosition)
        : 0f;

      var needsTurn = yawDelta > 0.5f || pitchDelta > 0.5f;
      var needsMove = posDelta > 0.05f;
      if (!needsTurn && !needsMove)
      {
        return 0f;
      }

      var safeLinear = float.IsNaN(dockingLinearSpeed) || float.IsInfinity(dockingLinearSpeed) || dockingLinearSpeed <= 0.01f
        ? RailCarMovementDriverCore.DefaultDockingLinearSpeed
        : dockingLinearSpeed;
      var safeTurn = float.IsNaN(dockingYawTurnSpeed) || float.IsInfinity(dockingYawTurnSpeed) || dockingYawTurnSpeed <= 0.01f
        ? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed
        : dockingYawTurnSpeed;

      // Smoothstep peak derivative is 1.5x the average rate, so scaling by 1.5 guarantees
      // peak linear and angular velocities never exceed the gentle docking caps.
      const float smoothstepPeakFactor = 1.5f;
      turnDurationSeconds = needsTurn
        ? Mathf.Max((yawDelta * smoothstepPeakFactor) / safeTurn, (pitchDelta * smoothstepPeakFactor) / safeTurn)
        : 0f;
      moveDurationSeconds = needsMove
        ? (posDelta * smoothstepPeakFactor) / safeLinear
        : 0f;

      var rawTotal = turnDurationSeconds + moveDurationSeconds;
      if (rawTotal < 0.5f)
      {
        var scale = 0.5f / Mathf.Max(0.0001f, rawTotal);
        turnDurationSeconds *= scale;
        moveDurationSeconds *= scale;
        return 0.5f;
      }

      return rawTotal;
    }

    /// <summary>
    /// Computes a gentle, smoothstep-safe duration (seconds) for sequentially turning and then
    /// moving a vehicle from its arrival pose into the station dock pose without whipping around
    /// inside the base. Returns 0 when the vehicle is already aligned with the dock.
    /// </summary>
    public static float ComputeDockingDurationSeconds(
      Vector3 startPosition,
      float startYawDegrees,
      float startPitchDegrees,
      Vector3 targetPosition,
      float targetYawDegrees,
      float dockingLinearSpeed,
      float dockingYawTurnSpeed)
    {
      return ComputeDockingPhaseDurations(
        startPosition,
        startYawDegrees,
        startPitchDegrees,
        targetPosition,
        targetYawDegrees,
        dockingLinearSpeed,
        dockingYawTurnSpeed,
        out _,
        out _);
    }

    /// <summary>
    /// Splits normalized docking progress [0..1] into sequential turn-then-move smoothstep
    /// factors so rotation completes at the start position before translation into the dock begins.
    /// </summary>
    public static void ComputeDockingPhaseProgress(
      Vector3 startPosition,
      float startYawDegrees,
      float startPitchDegrees,
      Vector3 targetPosition,
      float targetYawDegrees,
      float normalizedProgress,
      float explicitTurnFraction,
      out float turnSmoothT,
      out float moveSmoothT)
    {
      var t = float.IsNaN(normalizedProgress) || float.IsInfinity(normalizedProgress)
        ? 1f
        : Mathf.Clamp01(normalizedProgress);

      float split;
      if (!float.IsNaN(explicitTurnFraction) && !float.IsInfinity(explicitTurnFraction) &&
          explicitTurnFraction > 0.0001f && explicitTurnFraction < 0.9999f)
      {
        split = explicitTurnFraction;
      }
      else
      {
        var total = ComputeDockingPhaseDurations(
          startPosition,
          startYawDegrees,
          startPitchDegrees,
          targetPosition,
          targetYawDegrees,
          RailCarMovementDriverCore.DefaultDockingLinearSpeed,
          RailCarMovementDriverCore.DefaultDockingYawTurnSpeed,
          out var turnDur,
          out var moveDur);
        if (total <= 0.0001f)
        {
          turnSmoothT = 1f;
          moveSmoothT = 1f;
          return;
        }

        if (turnDur <= 0.0001f)
        {
          turnSmoothT = 1f;
          moveSmoothT = t * t * (3f - 2f * t);
          return;
        }

        if (moveDur <= 0.0001f)
        {
          var smooth = t * t * (3f - 2f * t);
          turnSmoothT = smooth;
          moveSmoothT = smooth;
          return;
        }

        split = Mathf.Clamp(turnDur / total, 0.0001f, 0.9999f);
      }

      if (t <= split)
      {
        var turnT = Mathf.Clamp01(t / split);
        turnSmoothT = turnT * turnT * (3f - 2f * turnT);
        moveSmoothT = 0f;
      }
      else
      {
        turnSmoothT = 1f;
        var moveT = Mathf.Clamp01((t - split) / (1f - split));
        moveSmoothT = moveT * moveT * (3f - 2f * moveT);
      }
    }

    /// <summary>
    /// Returns the final destination station ID of the car's active itinerary, or empty if none.
    /// </summary>
    public static string GetDestinationStationId(RailCarState? car)
    {
      if (car == null || car.ItineraryStationIds == null || car.ItineraryStationIds.Count == 0)
      {
        return string.Empty;
      }

      return car.ItineraryStationIds[car.ItineraryStationIds.Count - 1] ?? string.Empty;
    }

    /// <summary>
    /// Computes the remaining travel time in seconds for the car's current active leg.
    /// Returns 0 if the car is not moving or has already arrived.
    /// </summary>
    public static float ComputeRemainingLegSeconds(RailCarState? car, long currentTicks)
    {
      if (car == null || car.Speed <= 0f) return 0f;

      if (car.Status == RailCarStatus.ExitingDock)
      {
        var exitingRemaining = ComputeExitingRemainingSeconds(car, currentTicks);
        var targetProg = float.IsNaN(car.ExitingTargetProgressDistance) || float.IsInfinity(car.ExitingTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(car.ExitingTargetProgressDistance, 0f, Mathf.Max(0f, car.LineLength));
        var movingRemainingDist = Mathf.Max(0f, Mathf.Max(0f, car.LineLength) - targetProg);
        return exitingRemaining + movingRemainingDist / car.Speed;
      }

      if (car.Status == RailCarStatus.Transitioning)
      {
        var transitionRemaining = ComputeTransitionRemainingSeconds(car, currentTicks);
        if (car.TransitionTargetStatus != RailCarStatus.Moving)
        {
          return transitionRemaining;
        }
        var targetProg = float.IsNaN(car.TransitionTargetProgressDistance) || float.IsInfinity(car.TransitionTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(car.TransitionTargetProgressDistance, 0f, Mathf.Max(0f, car.LineLength));
        var movingRemainingDist = Mathf.Max(0f, Mathf.Max(0f, car.LineLength) - targetProg);
        return transitionRemaining + movingRemainingDist / car.Speed;
      }

      if (car.Status != RailCarStatus.Moving) return 0f;

      var progress = ComputeProgressDistance(car, currentTicks, out var hasArrived);
      if (hasArrived) return 0f;

      var remainingDistance = Mathf.Max(0f, Mathf.Max(0f, car.LineLength) - progress);
      return remainingDistance / car.Speed;
    }

    /// <summary>
    /// Computes the total remaining travel time in seconds across the current leg and any
    /// remaining legs in <see cref="RailCarState.ItineraryStationIds"/>, including dwell time.
    /// </summary>
    public static float ComputeRemainingTripSeconds(
      RailCarState? car,
      RailNetworkGraph? graph,
      long currentTicks,
      float dwellSeconds = 0f)
    {
      if (car == null || (car.Status != RailCarStatus.Moving && car.Status != RailCarStatus.ExitingDock)) return 0f;

      var remaining = ComputeRemainingLegSeconds(car, currentTicks);
      if (graph == null || car.ItineraryStationIds == null || car.Speed <= 0f)
      {
        return remaining;
      }

      var clampedDwell = Mathf.Max(0f, dwellSeconds);
      var nextLegStart = Math.Max(0, car.CurrentLegIndex + 1);
      for (var i = nextLegStart; i < car.ItineraryStationIds.Count - 1; i++)
      {
        var fromId = car.ItineraryStationIds[i];
        var toId = car.ItineraryStationIds[i + 1];
        var legItinerary = graph.FindShortestTimeItinerary(fromId, toId, car.Speed, 0f);
        if (legItinerary.IsValid)
        {
          remaining += clampedDwell + legItinerary.TotalEstimatedSeconds;
        }
      }

      return remaining;
    }

    /// <summary>
    /// Computes the live ETA in seconds for <paramref name="car"/> to reach <paramref name="targetStationId"/>.
    /// When the car is already moving toward another station, this returns the live remaining time
    /// to finish its current trip plus dwell and the shortest route from that destination to
    /// <paramref name="targetStationId"/>.
    /// </summary>
    public static float ComputeEtaToStationSeconds(
      RailCarState? car,
      string? targetStationId,
      RailNetworkGraph? graph,
      long currentTicks,
      float speed,
      float dwellSeconds = 0f)
    {
      if (car == null || string.IsNullOrEmpty(targetStationId)) return 0f;

      var effectiveSpeed = speed > 0f ? speed : (car.Speed > 0f ? car.Speed : 12f);
      var clampedDwell = Mathf.Max(0f, dwellSeconds);

      if (car.Status == RailCarStatus.Moving || car.Status == RailCarStatus.ExitingDock)
      {
        var remainingToDest = ComputeRemainingTripSeconds(car, graph, currentTicks, clampedDwell);
        var destId = GetDestinationStationId(car);
        if (string.IsNullOrEmpty(destId) || string.Equals(destId, targetStationId, StringComparison.Ordinal))
        {
          return remainingToDest;
        }

        if (graph != null)
        {
          var returnItinerary = graph.FindShortestTimeItinerary(destId, targetStationId, effectiveSpeed, clampedDwell);
          if (returnItinerary.IsValid && returnItinerary.Legs.Count > 0)
          {
            return remainingToDest + clampedDwell + returnItinerary.TotalEstimatedSeconds;
          }
        }

        return remainingToDest;
      }

      if (car.Status == RailCarStatus.EnteringDock)
      {
        if (string.Equals(car.CurrentStationId, targetStationId, StringComparison.Ordinal))
        {
          return 0f;
        }

        var dockingRemaining = ComputeDockingRemainingSeconds(car, currentTicks);
        if (graph != null && !string.IsNullOrEmpty(car.CurrentStationId))
        {
          var afterDockItinerary = graph.FindShortestTimeItinerary(car.CurrentStationId, targetStationId, effectiveSpeed, clampedDwell);
          if (afterDockItinerary.IsValid)
          {
            return dockingRemaining + afterDockItinerary.TotalEstimatedSeconds;
          }
        }

        return dockingRemaining;
      }

      if (string.Equals(car.CurrentStationId, targetStationId, StringComparison.Ordinal))
      {
        return 0f;
      }

      if (graph != null && !string.IsNullOrEmpty(car.CurrentStationId))
      {
        var itinerary = graph.FindShortestTimeItinerary(car.CurrentStationId, targetStationId, effectiveSpeed, clampedDwell);
        if (itinerary.IsValid)
        {
          return itinerary.TotalEstimatedSeconds;
        }
      }

      return 0f;
    }

    /// <summary>
    /// Formats a remaining ETA in seconds into a concise human-readable countdown string.
    /// </summary>
    public static string FormatEta(float remainingSeconds)
    {
      if (float.IsNaN(remainingSeconds) || float.IsInfinity(remainingSeconds) || remainingSeconds <= 0f)
      {
        return "Arriving";
      }

      var totalSeconds = Mathf.CeilToInt(remainingSeconds);
      if (totalSeconds < 60)
      {
        return $"{totalSeconds}s";
      }

      var minutes = totalSeconds / 60;
      var seconds = totalSeconds % 60;
      return seconds > 0 ? $"{minutes}m {seconds:00}s" : $"{minutes}m";
    }
  }
}
