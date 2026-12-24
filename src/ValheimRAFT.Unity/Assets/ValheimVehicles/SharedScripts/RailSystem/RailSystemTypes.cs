using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailTravelDirection
  {
    Forward = 0,
    Reverse = 1
  }

  public enum RailLineDirectionMode
  {
    BiDirectional = 0,
    OneWay = 1
  }

  public enum RailCarStatus
  {
    Docked = 0,
    Moving = 1,
    Stopped = 2,
    OutOfFuel = 3,
    WaitingForPower = 4,
    EnteringDock = 5,
    ExitingDock = 6,
    Transitioning = 7
  }

  [Serializable]
  public class VehicleStationData
  {
    public static readonly Vector3 DefaultDockOffset = new(5.5f, 0f, 0f);

    public string StationId = string.Empty;
    public string Name = string.Empty;
    public Vector3 Position;
    public float DockYawDegrees;
    public float DockYawOffsetDegrees;
    public Vector3 DockOffset = DefaultDockOffset;
    public string PowerNetworkId = string.Empty;
    public string RailNetworkId = "default";

    public VehicleStationData() { }

    public VehicleStationData(
      string stationId,
      string name,
      Vector3 position,
      float dockYawDegrees = 0f,
      string powerNetworkId = "",
      string railNetworkId = "default",
      Vector3? dockOffset = null,
      float dockYawOffsetDegrees = 0f)
    {
      StationId = stationId ?? string.Empty;
      Name = name ?? string.Empty;
      Position = position;
      DockYawDegrees = dockYawDegrees;
      DockYawOffsetDegrees = NormalizeYawDegrees(dockYawOffsetDegrees);
      DockOffset = dockOffset ?? DefaultDockOffset;
      PowerNetworkId = powerNetworkId ?? string.Empty;
      RailNetworkId = string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim();
    }

    public static float NormalizeYawDegrees(float degrees)
    {
      if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return 0f;
      var normalized = degrees % 360f;
      if (normalized < 0f) normalized += 360f;
      return normalized;
    }

    /// <summary>
    /// Returns the effective world Y-axis rotation (degrees) for a vehicle docked at this station,
    /// combining the station's placed yaw with its customizable <see cref="DockYawOffsetDegrees"/>.
    /// </summary>
    public float GetEffectiveDockYawDegrees()
    {
      var baseYaw = float.IsNaN(DockYawDegrees) || float.IsInfinity(DockYawDegrees) ? 0f : DockYawDegrees;
      var offsetYaw = float.IsNaN(DockYawOffsetDegrees) || float.IsInfinity(DockYawOffsetDegrees) ? 0f : DockYawOffsetDegrees;
      return NormalizeYawDegrees(baseYaw + offsetYaw);
    }

    /// <summary>
    /// Returns the world-space docking midpoint alongside the station where a rail
    /// vehicle's center aligns for loading/unloading without overlapping the station.
    /// </summary>
    public Vector3 GetDockWorldPosition() => GetDockWorldPosition(Vector3.zero);

    /// <summary>
    /// Returns the world-space docking position combining the station's universal
    /// <see cref="DockOffset"/> with a per-vehicle local <paramref name="carLocalDockOffset"/>.
    /// </summary>
    public Vector3 GetDockWorldPosition(Vector3 carLocalDockOffset)
    {
      var stationOffset = RailSplineEvaluator.IsFinite(DockOffset) ? DockOffset : DefaultDockOffset;
      var extraOffset = RailSplineEvaluator.IsFinite(carLocalDockOffset) ? carLocalDockOffset : Vector3.zero;
      var totalOffset = stationOffset + extraOffset;
      var rad = DockYawDegrees * Mathf.Deg2Rad;
      var cos = Mathf.Cos(rad);
      var sin = Mathf.Sin(rad);
      var rotatedX = totalOffset.x * cos + totalOffset.z * sin;
      var rotatedZ = -totalOffset.x * sin + totalOffset.z * cos;
      return new Vector3(Position.x + rotatedX, Position.y + totalOffset.y, Position.z + rotatedZ);
    }
  }

  [Serializable]
  public class RailPylonTowerData
  {
    public string PoleId = string.Empty;
    public Vector3 Position;
    public string AssignedLineId = string.Empty;
    public string RailNetworkId = "default";

    public RailPylonTowerData() { }

    public RailPylonTowerData(string poleId, Vector3 position, string assignedLineId = "", string railNetworkId = "default")
    {
      PoleId = poleId ?? string.Empty;
      Position = position;
      AssignedLineId = assignedLineId ?? string.Empty;
      RailNetworkId = string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim();
    }
  }

  [Serializable]
  public class RailLineData
  {
    public string LineId = string.Empty;
    public string StationAId = string.Empty;
    public string StationBId = string.Empty;
    public List<Vector3> PylonTowers = new();
    public string ColorHex = "#3498DB";
    public float CachedArcLength;
    public bool IsRemoteBuilt;
    public RailLineDirectionMode DirectionMode = RailLineDirectionMode.BiDirectional;

    public bool CanTraverse(string fromStationId, string toStationId)
    {
      if (string.IsNullOrEmpty(fromStationId) || string.IsNullOrEmpty(toStationId))
      {
        return false;
      }

      if (string.Equals(StationAId, fromStationId, StringComparison.Ordinal) &&
          string.Equals(StationBId, toStationId, StringComparison.Ordinal))
      {
        return true;
      }

      if (DirectionMode == RailLineDirectionMode.BiDirectional &&
          string.Equals(StationBId, fromStationId, StringComparison.Ordinal) &&
          string.Equals(StationAId, toStationId, StringComparison.Ordinal))
      {
        return true;
      }

      return false;
    }

    public bool Connects(string stationIdA, string stationIdB)
    {
      if (string.IsNullOrEmpty(stationIdA) || string.IsNullOrEmpty(stationIdB))
      {
        return false;
      }

      return (string.Equals(StationAId, stationIdA, StringComparison.Ordinal) &&
              string.Equals(StationBId, stationIdB, StringComparison.Ordinal)) ||
             (string.Equals(StationAId, stationIdB, StringComparison.Ordinal) &&
              string.Equals(StationBId, stationIdA, StringComparison.Ordinal));
    }

    public bool ConnectsStation(string stationId)
    {
      if (string.IsNullOrEmpty(stationId)) return false;
      return string.Equals(StationAId, stationId, StringComparison.Ordinal) ||
             string.Equals(StationBId, stationId, StringComparison.Ordinal);
    }

    public string GetOtherStationId(string stationId)
    {
      if (string.Equals(StationAId, stationId, StringComparison.Ordinal)) return StationBId;
      if (string.Equals(StationBId, stationId, StringComparison.Ordinal)) return StationAId;
      return string.Empty;
    }

    /// <summary>
    /// Returns the deterministic canonical travel direction along this line.
    /// Forward is always StationA -> StationB; Reverse is StationB -> StationA.
    /// </summary>
    public RailTravelDirection GetDirection(string fromStationId, string toStationId)
    {
      if (string.Equals(fromStationId, StationAId, StringComparison.Ordinal) &&
          string.Equals(toStationId, StationBId, StringComparison.Ordinal))
      {
        return RailTravelDirection.Forward;
      }

      if (string.Equals(fromStationId, StationBId, StringComparison.Ordinal) &&
          string.Equals(toStationId, StationAId, StringComparison.Ordinal))
      {
        return RailTravelDirection.Reverse;
      }

      throw new ArgumentException($"Line '{LineId}' does not connect '{fromStationId}' and '{toStationId}'.");
    }
  }

  [Serializable]
  public class RailRouteLeg
  {
    public string LineId = string.Empty;
    public string FromStationId = string.Empty;
    public string ToStationId = string.Empty;
    public RailTravelDirection Direction;
    public float ArcLength;
    public float EstimatedSeconds;
  }

  [Serializable]
  public class RailItinerary
  {
    public List<RailRouteLeg> Legs = new();
    public float TotalDistance;
    public float TotalEstimatedSeconds;
    public bool IsValid;
    public string FailureReason = string.Empty;

    public static RailItinerary Invalid(string reason)
    {
      return new RailItinerary
      {
        IsValid = false,
        FailureReason = reason ?? "Unknown routing error."
      };
    }
  }

  [Serializable]
  public class RailCarState
  {
    public string CarId = string.Empty;
    public string Name = "Rail Car";
    public string CurrentStationId = string.Empty;
    public string ActiveLineId = string.Empty;
    public RailTravelDirection Direction = RailTravelDirection.Forward;
    public RailCarStatus Status = RailCarStatus.Docked;

    public long DepartureTicks;
    public float Speed = 12f;
    public float LineLength;
    public float StopProgressDistance;
    public float ConsumedDistance;

    public long DockingStartTicks;
    public float DockingDurationSeconds;
    public float DockingTurnFraction;
    public Vector3 DockingStartPosition;
    public float DockingStartYawDegrees;
    public float DockingStartPitchDegrees;

    public long ExitingStartTicks;
    public float ExitingDurationSeconds;
    public float ExitingTargetProgressDistance;
    public Vector3 ExitingStartPosition;
    public float ExitingStartYawDegrees;
    public float ExitingStartPitchDegrees;

    public RailCarStatus TransitionTargetStatus = RailCarStatus.Moving;
    public long TransitionStartTicks;
    public float TransitionDurationSeconds;
    public float TransitionTurnFraction;
    public Vector3 TransitionStartPosition;
    public float TransitionStartYawDegrees;
    public float TransitionStartPitchDegrees;
    public Vector3 TransitionTargetPosition;
    public float TransitionTargetYawDegrees;
    public float TransitionTargetPitchDegrees;
    public float TransitionTargetProgressDistance;

    public bool HasStoppedPose;
    public Vector3 StoppedPosition;
    public float StoppedYawDegrees;
    public float StoppedPitchDegrees;

    public bool HasDepartureYaw;
    public float DepartureYawDegrees;
    public float TravelYawOffsetDegrees;

    public List<string> ItineraryStationIds = new();
    public int CurrentLegIndex;

    public const float DefaultOnboardEitrCapacity = 0f;

    public float LocalWoodFuel;
    public float LocalWoodCapacity = 200f;
    public float OnboardEitr;
    public float OnboardEitrCapacity = DefaultOnboardEitrCapacity;
    public float OnboardStorageEitr;
    public float OnboardStorageCapacity;

    public float TotalAvailableEitr => Mathf.Max(0f, OnboardEitr) + Mathf.Max(0f, OnboardStorageEitr);
    public float TotalEitrCapacity => Mathf.Max(0f, OnboardEitrCapacity) + Mathf.Max(0f, OnboardStorageCapacity);

    public bool IsAutoDispatch;
    public float CarBoundsHeight = 4f;
    public float CarBoundsWidth = 4f;
    public float CarBoundsLength = 6f;
    public float CarBoundsMinY = 0f;
    public Vector3 HullLocalReferenceOffset = Vector3.zero;
    public Vector3 HullLocalFrontPoint = Vector3.zero;
    public Vector3 HullLocalRearPoint = Vector3.zero;

    public float HeightOffset;
    public Vector3 StationDockOffset = Vector3.zero;
    public bool UseMinHeight;
    public float MinHeight;
    public bool DisableDamageColliders = true;
    public float YawSmoothingSeconds = 0.5f;
    public RailVerticalAlignMode VerticalAlignMode = RailVerticalAlignMode.Bottom;
    public string SubscribedNetworkId = "default";
    public long ZdoUserId;
    public uint ZdoId;
    public RailPlatformSchedule Schedule = new();
  }

  public struct RailPose
  {
    public Vector3 Position;
    public Quaternion Rotation;
    public float YawDegrees;
    public float PitchDegrees;
    public Vector3 HorizontalTangent;
    public Vector3 TravelDirection;
    public float ProgressDistance;
    public float NormalizedProgress;
    public float VerticalOffset;
    public bool IsComplete;
  }
}
