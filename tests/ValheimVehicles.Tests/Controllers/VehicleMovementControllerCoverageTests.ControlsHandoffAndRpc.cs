using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehicleMovementControllerCoverageTests
{
  [Test]
  public void ControlRequestsAndHandoff_ClientAndDedicatedServer_CoversRpcAndCoroutine()
  {
    var rig = CreateVehicleRig();
    var p1 = CreateTestPlayer(1, ownerUid: 100L, name: "PrevCaptain", onboard: true);
    var p2 = CreateTestPlayer(2, ownerUid: 200L, name: "NewCaptain", onboard: true);
    Player.m_localPlayer = p1;

    var wheelGo = new GameObject("SteeringWheel");
    var attachGo = new GameObject("attachpoint");
    attachGo.transform.SetParent(wheelGo.transform, false);
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    wheel.AttachPoint = attachGo.transform;
    wheel.wheelTransform = wheelGo.transform;
    rig.Pieces._steeringWheelPiece = wheel;
    rig.Pieces.targetController = rig.Pieces.gameObject.AddComponent<TargetController>();

    // InitializeWheelWithShip & AssignShipControls & RemoveAllShipControls
    rig.Movement.InitializeWheelWithShip(wheel);
    Assert.That(rig.Movement.AttachPoint, Is.EqualTo(attachGo.transform));

    rig.Movement.AssignShipControls(p1);
    Assert.That(GetPrivateField<IDoodadController?>(p1, "m_doodadController"), Is.EqualTo(wheel));

    rig.Onboard.m_localPlayers.Add(p1);
    VehicleMovementController.RemoveAllShipControls(rig.Movement);
    Assert.That(GetPrivateField<IDoodadController?>(p1, "m_doodadController"), Is.Null);
    VehicleMovementController.RemoveAllShipControls(null);

    // SendRequestControl sends RPC_RequestControl
    rig.Movement.SendRequestControl(2L);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_RequestControl"));
    rig.Movement.CancelDebounceTakeoverControls();

    // RPC_RequestControl as owner with onboard target sends RPC_RequestResponse(true, ...)
    _rpcCalls.Clear();
    ZDOExtraData.Set(rig.Zdo.m_uid, ZDOVars.s_user, 1L);
    InvokePrivate(rig.Movement, "RPC_RequestControl", 200L, 2L);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(
      c => c.Item2 == "RPC_RequestResponse" && (bool)c.Item3[0]));

    // RPC_RequestControl on dedicated server sets s_user and responds granted
    _fakeIsDedicated = true;
    _fakeIsServer = true;
    _rpcCalls.Clear();
    InvokePrivate(rig.Movement, "RPC_RequestControl", 200L, 2L);
    Assert.That(rig.Zdo.GetLong(ZDOVars.s_user), Is.EqualTo(2L));
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(
      c => c.Item2 == "RPC_RequestResponse" && (bool)c.Item3[0]));

    // OnControlsHandOff on dedicated server keeps body kinematic and transfers ownership
    rig.Movement.OnControlsHandOff(p2, p1);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.useGravity, Is.False);
    _fakeIsDedicated = false;
    _fakeIsServer = false;

    // RPC_RequestResponse granted -> runs OnControlsHandOff and notifies ejected local player
    _playerMessages.Clear();
    rig.Body.isKinematic = false;
    InvokePrivate(rig.Movement, "RPC_RequestResponse", 0L, true, 2L, 1L);
    Assert.That(rig.Onboard.playerControllingVehicle, Is.EqualTo(2L));
    Assert.That(_playerMessages, Has.Some.Matches<(Player, MessageHud.MessageType, string)>(
      m => m.Item1 == p1 && m.Item3 == "$valheim_vehicles_wheel_ejected"));

    // Drain ControlHandoffPhysicsReleaseRoutine -> restores non-kinematic for owner
    rig.Zdo.SetOwner(_fakeSessionId);
    var releaseRoutine = (System.Collections.IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!;
    DrainCoroutine(releaseRoutine);
    Assert.That(rig.Body.isKinematic, Is.False);

    // RPC_RequestResponse denied -> notifies WheelInUse for local player
    _playerMessages.Clear();
    InvokePrivate(rig.Movement, "RPC_RequestResponse", 0L, false, 1L, 2L);
    Assert.That(_playerMessages, Has.Some.Matches<(Player, MessageHud.MessageType, string)>(
      m => m.Item1 == p1 && m.Item3 == "$msg_inuse"));

    // SendReleaseControl & RPC_ReleaseControl
    _rpcCalls.Clear();
    rig.Movement.SendReleaseControl(p2);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_ReleaseControl"));
    InvokePrivate(rig.Movement, "RPC_ReleaseControl", 0L, 2L);
    Assert.That(rig.Zdo.GetLong(ZDOVars.s_user), Is.EqualTo(0L));

    // ForceTakeoverControls & DebouncedForceTakeoverControls
    rig.Movement.ForceTakeoverControls(2L);
    DrainCoroutine(rig.Movement.DebouncedForceTakeoverControls(2L));
  }

  [Test]
  public void TeleportSyncAndWatchdog_CoversOwnerDisconnected_Connected_Dedicated_AndNormalClear()
  {
    var rig = CreateVehicleRig();

    // SetIsTeleporting sets ZDO and sends RPC
    rig.Movement.SetIsTeleporting(true);
    Assert.That(rig.Movement.IsTeleporting, Is.True);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_SetIsTeleporting"));

    // RPC_SetIsTeleporting(true) freezes body
    rig.Body.isKinematic = false;
    rig.Body.linearVelocity = new Vector3(3f, 0f, 0f);
    rig.Movement.RPC_SetIsTeleporting(0L, true);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.linearVelocity, Is.EqualTo(Vector3.zero));

    // RPC_SetIsTeleporting(false) unfreezes for owner
    rig.Movement.RPC_SetIsTeleporting(0L, false);
    Assert.That(rig.Body.isKinematic, Is.False);

    // Dedicated server always stays kinematic
    _fakeIsDedicated = true;
    rig.Movement.RPC_SetIsTeleporting(0L, false);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.useGravity, Is.False);
    _fakeIsDedicated = false;

    // Watchdog: clears early if IsTeleporting becomes false
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 0);
    DrainCoroutine((System.Collections.IEnumerator)InvokePrivate(rig.Movement, "TeleportStuckWatchdog")!);

    // Watchdog: owner stuck for 20s -> calls SetIsTeleporting(false)
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 1);
    DrainCoroutine((System.Collections.IEnumerator)InvokePrivate(rig.Movement, "TeleportStuckWatchdog")!, maxSteps: 30);
    Assert.That(rig.Movement.IsTeleporting, Is.False);

    // Watchdog: non-owner with disconnected owner -> claims ownership and clears
    rig.Zdo.SetOwner(999L);
    _connectedPeers.Clear();
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 1);
    DrainCoroutine((System.Collections.IEnumerator)InvokePrivate(rig.Movement, "TeleportStuckWatchdog")!, maxSteps: 30);
    Assert.That(rig.Movement.IsTeleporting, Is.False);
    Assert.That(rig.Zdo.GetOwner(), Is.EqualTo(_fakeSessionId));

    // Watchdog: non-owner with connected owner -> does not clear ZDO
    rig.Zdo.SetOwner(999L);
    _connectedPeers.Add(999L);
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = true;
    rig.Body.isKinematic = true;
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 1);
    DrainCoroutine((System.Collections.IEnumerator)InvokePrivate(rig.Movement, "TeleportStuckWatchdog")!, maxSteps: 30);
    Assert.That(rig.Movement.IsTeleporting, Is.True);
    Assert.That(rig.Body.isKinematic, Is.False);
  }

  [Test]
  public void PlayerInBoat_SharedProperties_AndDeprecatedRudderInit()
  {
    var rig = CreateVehicleRig();
    var p1 = CreateTestPlayer(1, onboard: false);
    var p2 = CreateTestPlayer(2, onboard: true);

    Assert.That(rig.Movement.IsPlayerInBoat(p1), Is.False);
    Assert.That(rig.Movement.IsPlayerInBoat(p2), Is.True);
    Assert.That(rig.Movement.IsPlayerInBoat(2L), Is.True);
    Assert.That(rig.Movement.IsPlayerInBoat(999L), Is.False);

    rig.Onboard.m_localPlayers.Add(p1);
    Assert.That(rig.Movement.IsPlayerOnboardLocalShip(p1), Is.True);
    Assert.That(rig.Movement.IsPlayerInBoat(p1), Is.True);
    Assert.That(rig.Movement.IsPlayerInBoat(p1.GetZDOID()), Is.True);
    Assert.That(rig.Movement.IsPlayerInBoat(new ZDOID(999, 999)), Is.False);

    // HaveValidUser
    ZDOExtraData.Set(rig.Zdo.m_uid, ZDOVars.s_user, 2L);
    Assert.That(rig.Movement.HaveValidUser(), Is.True);
    ZDOExtraData.Set(rig.Zdo.m_uid, ZDOVars.s_user, 0L);
    Assert.That(rig.Movement.HaveValidUser(), Is.False);

    // FixPlayerParent & UpdatePlayerOnShip
    rig.Movement.UpdatePlayerOnShip(p2);
    Assert.That(p2.transform.parent, Is.EqualTo(rig.Pieces.transform));

    // Shared properties
    Assert.That(rig.Movement.rigidbody, Is.EqualTo(rig.Body));
    rig.Movement.ControlGuiPosition = rig.RootGo.transform;
    Assert.That(rig.Movement.ControlGuiPosition, Is.EqualTo(rig.RootGo.transform));
    Assert.That(rig.Movement.IsInitialized, Is.True);
    Assert.That(rig.Movement.IsDestroying, Is.False);
    Assert.That(rig.Movement.IsControllerValid, Is.EqualTo(rig.Manager.IsControllerValid));

    // DEPRECATED_InitializeRudderWithShip
    var shipGo = new GameObject("LegacyShip");
    var legacyShip = (Ship)FormatterServices.GetUninitializedObject(typeof(Ship));
    _unity.Registry.RegisterComponent(shipGo, legacyShip);
    SetPrivateField(legacyShip, "m_nview", rig.NView);
    var wheelGo = new GameObject("LegacyWheel");
    var attachGo = new GameObject("attachpoint");
    attachGo.transform.SetParent(wheelGo.transform, false);
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);

    rig.Movement.DEPRECATED_InitializeRudderWithShip(wheel, legacyShip);
    Assert.That(rig.Movement.AttachPoint, Is.EqualTo(attachGo.transform));
  }
}
