using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# terrain-floor clamping and collider-based obstacle avoidance solver
  /// for kinematic Rail Vehicles. Zero per-frame heap allocations.
  /// </summary>
  public static class RailObstacleAvoidanceHelper
  {
    public const float DefaultTerrainClearance = 1.25f;
    public const float DefaultMaxLiftHeight = 24f;
    public const float DefaultMaxLateralOffset = 16f;
    public const float DefaultRiseSpeed = 12f;
    public const float DefaultReturnSpeed = 4f;

    /// <summary>
    /// Ensures the vehicle's bottom (<c>y + carBoundsMinY</c>) stays at least
    /// <paramref name="terrainClearance"/> above both <paramref name="terrainY"/>
    /// and <paramref name="waterLevel"/>.
    /// </summary>
    public static float ComputeTerrainFloorY(
      float desiredY,
      float terrainY,
      float waterLevel,
      float carBoundsMinY,
      float terrainClearance = DefaultTerrainClearance)
    {
      if (float.IsNaN(desiredY) || float.IsInfinity(desiredY))
      {
        desiredY = 0f;
      }

      var hasTerrain = !float.IsNaN(terrainY) && !float.IsInfinity(terrainY);
      var hasWater = !float.IsNaN(waterLevel) && !float.IsInfinity(waterLevel);
      if (!hasTerrain && !hasWater)
      {
        return desiredY;
      }

      var floorSurface = hasTerrain && hasWater
        ? Mathf.Max(terrainY, waterLevel)
        : (hasTerrain ? terrainY : waterLevel);

      var safeMinY = float.IsNaN(carBoundsMinY) || float.IsInfinity(carBoundsMinY) ? 0f : carBoundsMinY;
      var safeClearance = float.IsNaN(terrainClearance) || float.IsInfinity(terrainClearance) || terrainClearance < 0f
        ? 0f
        : terrainClearance;

      // Vehicle bottom in world space is (rootY + safeMinY); require rootY + safeMinY >= floorSurface + safeClearance
      var minRootY = floorSurface + safeClearance - safeMinY;
      return desiredY < minRootY ? minRootY : desiredY;
    }

    /// <summary>
    /// Given a desired target position and travel forward direction, checks if the vehicle's
    /// collider box is blocked. If blocked, probes upward (over walls/terrain) and laterally
    /// (around obstacles) and returns the closest unobstructed offset from <paramref name="targetPos"/>.
    /// </summary>
    public static Vector3 ComputeClearanceOffset(
      Vector3 targetPos,
      Vector3 forwardDir,
      Vector3 halfExtents,
      Func<Vector3, Vector3, bool> isBoxBlocked,
      float maxLiftHeight = DefaultMaxLiftHeight,
      float maxLateralOffset = DefaultMaxLateralOffset,
      float verticalStep = 2.0f,
      float lateralStep = 2.5f)
    {
      if (isBoxBlocked == null)
      {
        return Vector3.zero;
      }

      if (!isBoxBlocked(targetPos, halfExtents))
      {
        return Vector3.zero;
      }

      var safeVertStep = verticalStep > 0.25f ? verticalStep : 2.0f;
      var safeLatStep = lateralStep > 0.25f ? lateralStep : 2.5f;
      var safeMaxLift = maxLiftHeight > 0f ? maxLiftHeight : DefaultMaxLiftHeight;
      var safeMaxLat = maxLateralOffset > 0f ? maxLateralOffset : DefaultMaxLateralOffset;

      // Compute horizontal right vector perpendicular to travel direction
      var flatFwd = new Vector3(forwardDir.x, 0f, forwardDir.z);
      if (flatFwd.sqrMagnitude < 0.0001f)
      {
        flatFwd = Vector3.forward;
      }
      else
      {
        flatFwd.Normalize();
      }
      var rightDir = new Vector3(flatFwd.z, 0f, -flatFwd.x);

      var found = false;
      var bestOffset = Vector3.zero;
      var bestDistSq = float.MaxValue;

      // 1. Probe straight up (lift over walls, cliffs, or structures)
      for (var lift = safeVertStep; lift <= safeMaxLift + 0.01f; lift += safeVertStep)
      {
        var offset = new Vector3(0f, lift, 0f);
        if (!isBoxBlocked(targetPos + offset, halfExtents))
        {
          var dSq = offset.sqrMagnitude;
          if (dSq < bestDistSq)
          {
            bestDistSq = dSq;
            bestOffset = offset;
            found = true;
          }
          break; // lowest clear vertical lift found
        }
      }

      // 2. Probe laterally left & right (steer around walls/pillars) at base height and slight lift
      for (var lat = safeLatStep; lat <= safeMaxLat + 0.01f; lat += safeLatStep)
      {
        if (lat * lat >= bestDistSq) break;

        for (var sign = -1; sign <= 1; sign += 2)
        {
          var offset = rightDir * (lat * sign);
          if (!isBoxBlocked(targetPos + offset, halfExtents))
          {
            var dSq = offset.sqrMagnitude;
            if (dSq < bestDistSq)
            {
              bestDistSq = dSq;
              bestOffset = offset;
              found = true;
            }
          }
        }
      }

      // 3. If still blocked, probe combined diagonal (lift + lateral)
      if (!found)
      {
        for (var lift = safeVertStep; lift <= safeMaxLift + 0.01f; lift += safeVertStep * 2f)
        {
          for (var lat = safeLatStep; lat <= safeMaxLat + 0.01f; lat += safeLatStep * 2f)
          {
            for (var sign = -1; sign <= 1; sign += 2)
            {
              var offset = rightDir * (lat * sign) + new Vector3(0f, lift, 0f);
              var dSq = offset.sqrMagnitude;
              if (dSq >= bestDistSq) continue;

              if (!isBoxBlocked(targetPos + offset, halfExtents))
              {
                bestDistSq = dSq;
                bestOffset = offset;
                found = true;
              }
            }
          }
        }
      }

      // Fallback: if completely enclosed, lift to maxLiftHeight so it clears upward
      return found ? bestOffset : new Vector3(0f, safeMaxLift, 0f);
    }

    /// <summary>
    /// Smoothly moves <paramref name="currentOffset"/> toward <paramref name="desiredOffset"/>,
    /// rising quickly when avoiding an obstacle and relaxing gently when returning to the spline.
    /// </summary>
    public static Vector3 SmoothAvoidanceOffset(
      Vector3 currentOffset,
      Vector3 desiredOffset,
      float deltaTime,
      float riseSpeed = DefaultRiseSpeed,
      float returnSpeed = DefaultReturnSpeed)
    {
      if (deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
      {
        return currentOffset;
      }

      var speed = desiredOffset.sqrMagnitude > currentOffset.sqrMagnitude ? riseSpeed : returnSpeed;
      if (speed <= 0f)
      {
        return desiredOffset;
      }

      return Vector3.MoveTowards(currentOffset, desiredOffset, speed * deltaTime);
    }
  }
}
