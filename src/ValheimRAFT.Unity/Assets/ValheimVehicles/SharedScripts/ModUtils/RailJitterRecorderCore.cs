using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public readonly struct RailJitterSnapshot
  {
    public readonly long FixedFrame;
    public readonly float UnscaledTime;
    public readonly Vector3 MovementPosition;
    public readonly Vector3 PiecesPosition;
    public readonly Vector3 TargetPosition;
    public readonly Vector3 ZdoPosition;
    public readonly Quaternion MovementRotation;
    public readonly Quaternion PiecesRotation;
    public readonly Quaternion TargetRotation;

    public RailJitterSnapshot(
      long fixedFrame,
      float unscaledTime,
      Vector3 movementPosition,
      Vector3 piecesPosition,
      Vector3 targetPosition,
      Vector3 zdoPosition,
      Quaternion movementRotation,
      Quaternion piecesRotation,
      Quaternion targetRotation)
    {
      FixedFrame = fixedFrame;
      UnscaledTime = unscaledTime;
      MovementPosition = movementPosition;
      PiecesPosition = piecesPosition;
      TargetPosition = targetPosition;
      ZdoPosition = zdoPosition;
      MovementRotation = movementRotation;
      PiecesRotation = piecesRotation;
      TargetRotation = targetRotation;
    }
  }

  public readonly struct RailJitterDetection
  {
    public readonly bool IsDetected;
    public readonly string Reason;
    public readonly float MovementReversalDistance;
    public readonly float PiecesReversalDistance;
    public readonly float RigidbodyDivergence;
    public readonly float MovementTargetDivergence;
    public readonly float PiecesTargetDivergence;

    public RailJitterDetection(
      bool isDetected,
      string reason,
      float movementReversalDistance,
      float piecesReversalDistance,
      float rigidbodyDivergence,
      float movementTargetDivergence,
      float piecesTargetDivergence)
    {
      IsDetected = isDetected;
      Reason = reason;
      MovementReversalDistance = movementReversalDistance;
      PiecesReversalDistance = piecesReversalDistance;
      RigidbodyDivergence = rigidbodyDivergence;
      MovementTargetDivergence = movementTargetDivergence;
      PiecesTargetDivergence = piecesTargetDivergence;
    }

    public static RailJitterDetection None => new(false, string.Empty, 0f, 0f, 0f, 0f, 0f);
  }

  public sealed class RailJitterRecorderCore
  {
    private readonly List<RailJitterSnapshot> _samples;
    private RailJitterSnapshot _previous;
    private Vector3 _previousMovementDelta;
    private Vector3 _previousPiecesDelta;
    private bool _hasPrevious;

    public RailJitterRecorderCore(int capacity = 1200)
    {
      _samples = new List<RailJitterSnapshot>(Mathf.Clamp(capacity, 60, 3600));
      Capacity = _samples.Capacity;
    }

    public int Capacity { get; }
    public int Count => _samples.Count;
    public bool IsRecording { get; private set; }

    public void Start()
    {
      _samples.Clear();
      _hasPrevious = false;
      _previousMovementDelta = Vector3.zero;
      _previousPiecesDelta = Vector3.zero;
      IsRecording = true;
    }

    public void Stop()
    {
      IsRecording = false;
    }

    public RailJitterDetection Record(RailJitterSnapshot snapshot)
    {
      if (!IsRecording)
      {
        return RailJitterDetection.None;
      }

      if (_samples.Count >= Capacity)
      {
        _samples.RemoveAt(0);
      }
      _samples.Add(snapshot);

      var detection = RailJitterDetection.None;
      if (_hasPrevious)
      {
        var movementDelta = snapshot.MovementPosition - _previous.MovementPosition;
        var piecesDelta = snapshot.PiecesPosition - _previous.PiecesPosition;
        var movementReversal = GetReverseDistance(_previousMovementDelta, movementDelta);
        var piecesReversal = GetReverseDistance(_previousPiecesDelta, piecesDelta);
        var rigidbodyDivergence = Vector3.Distance(snapshot.MovementPosition, snapshot.PiecesPosition);
        var movementTargetDivergence = Vector3.Distance(snapshot.MovementPosition, snapshot.TargetPosition);
        var piecesTargetDivergence = Vector3.Distance(snapshot.PiecesPosition, snapshot.TargetPosition);

        var reason = string.Empty;
        if (movementReversal >= 0.15f || piecesReversal >= 0.15f)
        {
          reason = "position reversed between fixed frames";
        }
        else if (rigidbodyDivergence >= 0.05f)
        {
          reason = "movement and pieces rigidbodies diverged";
        }
        else if (movementTargetDivergence >= 1.5f || piecesTargetDivergence >= 1.5f)
        {
          reason = "rigidbody diverged from canonical rail target";
        }

        if (!string.IsNullOrEmpty(reason))
        {
          detection = new RailJitterDetection(
            true,
            reason,
            movementReversal,
            piecesReversal,
            rigidbodyDivergence,
            movementTargetDivergence,
            piecesTargetDivergence);
        }
      }

      if (_hasPrevious)
      {
        _previousMovementDelta = snapshot.MovementPosition - _previous.MovementPosition;
        _previousPiecesDelta = snapshot.PiecesPosition - _previous.PiecesPosition;
      }
      _previous = snapshot;
      _hasPrevious = true;
      return detection;
    }

    private static float GetReverseDistance(Vector3 previousDelta, Vector3 currentDelta)
    {
      var previousSq = previousDelta.sqrMagnitude;
      var currentSq = currentDelta.sqrMagnitude;
      if (previousSq < 0.0001f || currentSq < 0.0001f)
      {
        return 0f;
      }
      if (Vector3.Dot(previousDelta, currentDelta) >= 0f)
      {
        return 0f;
      }
      return Mathf.Min(Mathf.Sqrt(previousSq), Mathf.Sqrt(currentSq));
    }

    public string BuildReport(RailJitterDetection? latestDetection = null)
    {
      var sb = new StringBuilder();
      sb.Append("[RailJitterRecorder] ");
      sb.Append(IsRecording ? "RECORDING" : "STOPPED");
      sb.Append(" | Samples=").Append(_samples.Count);
      if (latestDetection.HasValue)
      {
        sb.Append(" | Latest=").Append(latestDetection.Value.Reason);
      }
      sb.AppendLine();

      var start = Mathf.Max(0, _samples.Count - 200);
      for (var i = start; i < _samples.Count; i++)
      {
        var s = _samples[i];
        sb.Append("frame=").Append(s.FixedFrame)
          .Append(" t=").Append(s.UnscaledTime.ToString("F3"))
          .Append(" movement=").Append(VectorToString(s.MovementPosition))
          .Append(" pieces=").Append(VectorToString(s.PiecesPosition))
          .Append(" target=").Append(VectorToString(s.TargetPosition))
          .Append(" zdo=").Append(VectorToString(s.ZdoPosition))
          .Append(" moveRot=").Append(s.MovementRotation.eulerAngles.ToString("F2"))
          .Append(" piecesRot=").Append(s.PiecesRotation.eulerAngles.ToString("F2"))
          .Append(" targetRot=").Append(s.TargetRotation.eulerAngles.ToString("F2"))
          .AppendLine();
      }
      return sb.ToString();
    }

    private static string VectorToString(Vector3 value)
    {
      return $"({value.x:F3},{value.y:F3},{value.z:F3})";
    }
  }
}
