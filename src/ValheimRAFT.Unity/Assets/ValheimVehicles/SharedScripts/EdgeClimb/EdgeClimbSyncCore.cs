// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  /// <summary>
  /// Pure C# 9.0 RPC payload codec, delta/throttle send gate, and remote-client
  /// hull-tangent simulation helper for multiplayer edge-climb animation synchronization.
  /// </summary>
  public static class EdgeClimbSyncCore
  {
    public const int PayloadByteLength = 39; // 1 (state) + 1 (surfaceMode) + 4 (vehicleId) + 12 (localPoint) + 12 (localNormal) + 8 (moveInput) + 1 (isSprinting)
    public const float DefaultMoveHeartbeatIntervalSeconds = 0.1f;
    public const float DefaultIdleHeartbeatIntervalSeconds = 1.0f;
    public const float DefaultPositionDeltaThreshold = 0.05f;
    public const float DefaultInputDeltaThreshold = 0.15f;

    public static byte[] SerializePayload(in EdgeClimbSyncPayload payload)
    {
      var buffer = new byte[PayloadByteLength];
      var offset = 0;

      buffer[offset++] = (byte)payload.State;
      buffer[offset++] = (byte)payload.SurfaceMode;
      WriteInt32(buffer, ref offset, payload.VehiclePersistentId);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalPoint.x) ? payload.LocalPoint.x : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalPoint.y) ? payload.LocalPoint.y : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalPoint.z) ? payload.LocalPoint.z : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalNormal.x) ? payload.LocalNormal.x : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalNormal.y) ? payload.LocalNormal.y : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.LocalNormal.z) ? payload.LocalNormal.z : 1f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.MoveInput.x) ? payload.MoveInput.x : 0f);
      WriteFloat(buffer, ref offset, EdgeClimbSurfaceCore.IsFinite(payload.MoveInput.y) ? payload.MoveInput.y : 0f);
      buffer[offset] = payload.IsSprinting ? (byte)1 : (byte)0;

      return buffer;
    }

    public static bool TryDeserializePayload(byte[] data, out EdgeClimbSyncPayload payload)
    {
      payload = default;
      if (data == null || data.Length < PayloadByteLength)
      {
        return false;
      }

      var stateByte = data[0];
      var surfaceModeByte = data[1];
      if (stateByte > (byte)EdgeClimbState.Vaulting ||
          surfaceModeByte > (byte)EdgeClimbSurfaceMode.PieceSurface)
      {
        return false;
      }

      var offset = 2;
      var vehicleId = ReadInt32(data, ref offset);
      var px = ReadFloat(data, ref offset);
      var py = ReadFloat(data, ref offset);
      var pz = ReadFloat(data, ref offset);
      var nx = ReadFloat(data, ref offset);
      var ny = ReadFloat(data, ref offset);
      var nz = ReadFloat(data, ref offset);
      var ix = ReadFloat(data, ref offset);
      var iy = ReadFloat(data, ref offset);
      var isSprinting = data[offset] != 0;

      var localPoint = new Vector3(px, py, pz);
      var localNormal = new Vector3(nx, ny, nz);
      var moveInput = new Vector2(ix, iy);

      if (!EdgeClimbSurfaceCore.IsFinite(localPoint) ||
          !EdgeClimbSurfaceCore.IsFinite(localNormal) ||
          !EdgeClimbSurfaceCore.IsFinite(moveInput))
      {
        return false;
      }

      payload = new EdgeClimbSyncPayload
      {
        State = (EdgeClimbState)stateByte,
        SurfaceMode = (EdgeClimbSurfaceMode)surfaceModeByte,
        VehiclePersistentId = vehicleId,
        LocalPoint = localPoint,
        LocalNormal = localNormal,
        MoveInput = moveInput,
        IsSprinting = isSprinting
      };
      return true;
    }

    public static bool ShouldSendUpdate(
      in EdgeClimbSyncPayload lastSent,
      in EdgeClimbSyncPayload current,
      bool hasSentBefore,
      float timeSinceLastSend,
      float heartbeatIntervalSeconds = DefaultMoveHeartbeatIntervalSeconds)
    {
      if (!hasSentBefore)
      {
        return true;
      }

      if (lastSent.State != current.State ||
          lastSent.SurfaceMode != current.SurfaceMode ||
          lastSent.VehiclePersistentId != current.VehiclePersistentId ||
          lastSent.IsSprinting != current.IsSprinting)
      {
        return true;
      }

      if (current.State == EdgeClimbState.Idle)
      {
        return false;
      }

      var inputDeltaSqr = (current.MoveInput - lastSent.MoveInput).sqrMagnitude;
      if (inputDeltaSqr >= DefaultInputDeltaThreshold * DefaultInputDeltaThreshold)
      {
        return true;
      }

      var isMoving = current.MoveInput.sqrMagnitude > 0.0001f || current.State == EdgeClimbState.Vaulting;
      var posDeltaSqr = (current.LocalPoint - lastSent.LocalPoint).sqrMagnitude;
      var hasMovedSignificantly = posDeltaSqr >= DefaultPositionDeltaThreshold * DefaultPositionDeltaThreshold;

      if (!isMoving && !hasMovedSignificantly)
      {
        return EdgeClimbSurfaceCore.IsFinite(timeSinceLastSend) &&
               timeSinceLastSend >= DefaultIdleHeartbeatIntervalSeconds;
      }

      var safeInterval = EdgeClimbSurfaceCore.IsFinite(heartbeatIntervalSeconds) && heartbeatIntervalSeconds > 0f
        ? heartbeatIntervalSeconds
        : DefaultMoveHeartbeatIntervalSeconds;
      return EdgeClimbSurfaceCore.IsFinite(timeSinceLastSend) && timeSinceLastSend >= safeInterval;
    }

    public static float StepRemoteSimulation(
      ref EdgeClimbSyncPayload remoteState,
      in EdgeClimbConfigSnapshot config,
      float deltaTime)
    {
      if (remoteState.State != EdgeClimbState.Climbing ||
          !EdgeClimbSurfaceCore.IsFinite(deltaTime) ||
          deltaTime <= 0f)
      {
        return 0f;
      }

      var stepRequest = new EdgeClimbStepRequest
      {
        CurrentLocalPoint = remoteState.LocalPoint,
        CurrentLocalNormal = remoteState.LocalNormal,
        MoveInput = remoteState.MoveInput,
        CameraRightLocal = Vector3.zero,
        HasCameraRight = false,
        IsSprinting = remoteState.IsSprinting,
        DeltaTime = deltaTime
      };

      var plan = EdgeClimbMovementCore.ComputeStepPlan(in stepRequest, in config);
      if (!plan.HasMovement)
      {
        return 0f;
      }

      remoteState.LocalPoint = plan.CandidateLocalPoint;
      return plan.RequestedTravelDistance;
    }

    public static bool IsRemoteSyncTimedOut(
      float timeSinceLastPacket,
      float timeoutSeconds,
      EdgeClimbState currentState)
    {
      if (currentState == EdgeClimbState.Idle)
      {
        return false;
      }

      if (!EdgeClimbSurfaceCore.IsFinite(timeSinceLastPacket) ||
          !EdgeClimbSurfaceCore.IsFinite(timeoutSeconds) ||
          timeoutSeconds <= 0f)
      {
        return false;
      }

      return timeSinceLastPacket >= timeoutSeconds;
    }

    private static void WriteInt32(byte[] buffer, ref int offset, int value)
    {
      buffer[offset++] = (byte)(value & 0xFF);
      buffer[offset++] = (byte)((value >> 8) & 0xFF);
      buffer[offset++] = (byte)((value >> 16) & 0xFF);
      buffer[offset++] = (byte)((value >> 24) & 0xFF);
    }

    private static int ReadInt32(byte[] buffer, ref int offset)
    {
      var value =
        buffer[offset] |
        (buffer[offset + 1] << 8) |
        (buffer[offset + 2] << 16) |
        (buffer[offset + 3] << 24);
      offset += 4;
      return value;
    }

    private static void WriteFloat(byte[] buffer, ref int offset, float value)
    {
      WriteInt32(buffer, ref offset, BitConverter.SingleToInt32Bits(value));
    }

    private static float ReadFloat(byte[] buffer, ref int offset)
    {
      return BitConverter.Int32BitsToSingle(ReadInt32(buffer, ref offset));
    }
  }
}
