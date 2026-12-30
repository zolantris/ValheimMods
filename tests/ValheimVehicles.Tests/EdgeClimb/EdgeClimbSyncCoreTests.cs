using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.EdgeClimb;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
public class EdgeClimbSyncCoreTests
{
  [Test]
  public void SerializeAndDeserialize_RoundTripsPayloadAndRejectsCorruptData()
  {
    var original = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      SurfaceMode = EdgeClimbSurfaceMode.PieceSurface,
      VehiclePersistentId = -123456,
      LocalPoint = new Vector3(1.25f, -2.5f, 4.75f),
      LocalNormal = new Vector3(0f, 0.25f, 0.9682f),
      MoveInput = new Vector2(-0.6f, 0.8f),
      IsSprinting = true
    };

    var bytes = EdgeClimbSyncCore.SerializePayload(in original);
    Assert.That(bytes.Length, Is.EqualTo(EdgeClimbSyncCore.PayloadByteLength));

    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(bytes, out var decoded), Is.True);
    Assert.That(decoded.State, Is.EqualTo(original.State));
    Assert.That(decoded.SurfaceMode, Is.EqualTo(EdgeClimbSurfaceMode.PieceSurface));
    Assert.That(decoded.VehiclePersistentId, Is.EqualTo(original.VehiclePersistentId));
    Assert.That(decoded.LocalPoint, Is.EqualTo(original.LocalPoint));
    Assert.That(decoded.LocalNormal, Is.EqualTo(original.LocalNormal));
    Assert.That(decoded.MoveInput, Is.EqualTo(original.MoveInput));
    Assert.That(decoded.IsSprinting, Is.True);

    // Reject null, truncated, invalid enum, invalid surfaceMode, and NaN bytes
    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(null!, out _), Is.False);
    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(new byte[10], out _), Is.False);

    var badEnum = (byte[])bytes.Clone();
    badEnum[0] = 99;
    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(badEnum, out _), Is.False);

    var badMode = (byte[])bytes.Clone();
    badMode[1] = 99;
    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(badMode, out _), Is.False);

    var nanBytes = (byte[])bytes.Clone();
    var nanFloat = System.BitConverter.GetBytes(float.NaN);
    System.Array.Copy(nanFloat, 0, nanBytes, 6, 4);
    Assert.That(EdgeClimbSyncCore.TryDeserializePayload(nanBytes, out _), Is.False);
  }

  [Test]
  public void ShouldSendUpdate_ImmediateOnChanges_ThrottledWhileMoving_SilentWhenHangingOrIdle()
  {
    var idle = new EdgeClimbSyncPayload { State = EdgeClimbState.Idle };
    var hanging = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      VehiclePersistentId = 42,
      LocalPoint = new Vector3(0f, 1f, 2f),
      LocalNormal = Vector3.forward,
      MoveInput = Vector2.zero,
      IsSprinting = false
    };
    var moving = hanging;
    moving.MoveInput = new Vector2(0f, 1f);

    // First send always allowed
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in idle, in hanging, hasSentBefore: false, timeSinceLastSend: 0f), Is.True);

    // State change sends immediately even at dt=0
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in hanging, in idle, hasSentBefore: true, timeSinceLastSend: 0f), Is.True);

    // Idle repeated -> zero network spam
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in idle, in idle, hasSentBefore: true, timeSinceLastSend: 5.0f), Is.False);

    // Hanging still -> silent below keepalive interval, sends 1 Hz keepalive so remote clients never time out
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in hanging, in hanging, hasSentBefore: true, timeSinceLastSend: 0.5f), Is.False);
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in hanging, in hanging, hasSentBefore: true, timeSinceLastSend: 1.0f), Is.True);

    // Direction change -> immediate
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in hanging, in moving, hasSentBefore: true, timeSinceLastSend: 0.01f), Is.True);

    // Sprint toggle -> immediate
    var sprinting = moving;
    sprinting.IsSprinting = true;
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in moving, in sprinting, hasSentBefore: true, timeSinceLastSend: 0.01f), Is.True);

    // Surface mode toggle -> immediate
    var pieceMode = hanging;
    pieceMode.SurfaceMode = EdgeClimbSurfaceMode.PieceSurface;
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in hanging, in pieceMode, hasSentBefore: true, timeSinceLastSend: 0.01f), Is.True);

    // Continuous movement -> throttled to 10 Hz (0.1s)
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in moving, in moving, hasSentBefore: true, timeSinceLastSend: 0.05f), Is.False);
    Assert.That(EdgeClimbSyncCore.ShouldSendUpdate(in moving, in moving, hasSentBefore: true, timeSinceLastSend: 0.11f), Is.True);
  }

  [Test]
  public void StepRemoteSimulationAndTimeout_SimulatesTangentMotionAndExpiresStaleState()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();
    var remote = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      VehiclePersistentId = 7,
      LocalPoint = new Vector3(0f, 1f, 3f),
      LocalNormal = Vector3.forward,
      MoveInput = new Vector2(1f, 0f),
      IsSprinting = false
    };

    var travel = EdgeClimbSyncCore.StepRemoteSimulation(ref remote, in cfg, 0.25f);
    Assert.That(travel, Is.EqualTo(cfg.HorizontalSpeed * 0.25f).Within(1e-4f));
    Assert.That(remote.LocalPoint.x, Is.EqualTo(-cfg.HorizontalSpeed * 0.25f).Within(1e-4f));

    // Idle or non-positive dt -> 0 travel
    var idle = remote;
    idle.State = EdgeClimbState.Idle;
    Assert.That(EdgeClimbSyncCore.StepRemoteSimulation(ref idle, in cfg, 0.25f), Is.EqualTo(0f));
    Assert.That(EdgeClimbSyncCore.StepRemoteSimulation(ref remote, in cfg, 0f), Is.EqualTo(0f));

    // Timeout checks
    Assert.That(EdgeClimbSyncCore.IsRemoteSyncTimedOut(4.0f, 3.0f, EdgeClimbState.Idle), Is.False);
    Assert.That(EdgeClimbSyncCore.IsRemoteSyncTimedOut(2.0f, 3.0f, EdgeClimbState.Climbing), Is.False);
    Assert.That(EdgeClimbSyncCore.IsRemoteSyncTimedOut(3.0f, 3.0f, EdgeClimbState.Climbing), Is.True);
    Assert.That(EdgeClimbSyncCore.IsRemoteSyncTimedOut(5.0f, 0f, EdgeClimbState.Climbing), Is.False);
  }
}
