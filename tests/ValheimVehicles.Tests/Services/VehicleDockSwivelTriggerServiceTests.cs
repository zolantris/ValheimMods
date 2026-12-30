using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleDockSwivelTriggerServiceTests
{
  private sealed class ZdoTestEnv : IDisposable
  {
    private static readonly FieldInfo ZdoManInstanceField =
      typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
      ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    private static readonly FieldInfo ZdoManSessionIdField =
      typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    private static readonly FieldInfo ZdoManObjectsByIdField =
      typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    private static readonly FieldInfo ZdoManClientChangeQueueField =
      typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    private static readonly FieldInfo ZdoPositionField =
      typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    private static readonly FieldInfo ZNetInstanceField =
      typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    private static readonly FieldInfo ZNetIsServerField =
      typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    private readonly object? _prevZdoMan;
    private readonly object? _prevZNet;
    private readonly object? _prevIsServer;

    public ZdoTestEnv(long sessionId)
    {
      _prevZdoMan = ZdoManInstanceField.GetValue(null);
      _prevZNet = ZNetInstanceField.GetValue(null);
      _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;

      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      ZNetInstanceField.SetValue(null, znet);
      ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);

      var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      ZdoManSessionIdField.SetValue(zdoMan, sessionId);
      ZdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
      ZdoManObjectsByIdField.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    public ZDO CreateZdo(long userId, uint id)
    {
      var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      zdo.m_uid = new ZDOID(userId, id);
      ZdoPositionField.SetValue(zdo, Vector3.zero);
      zdo.SetOwner(userId);
      return zdo;
    }

    public void Dispose()
    {
      ZdoManInstanceField.SetValue(null, _prevZdoMan);
      ZNetInstanceField.SetValue(null, _prevZNet);
      if (ZNetIsServerField.IsStatic)
      {
        ZNetIsServerField.SetValue(null, _prevIsServer);
      }
    }
  }
  [SetUp]
  public void SetUp()
  {
    VehicleDockSwivelTriggerService.Reset();
    VehicleStationDockRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleDockSwivelTriggerService.Reset();
    VehicleStationDockRegistry.Reset();
  }

  [TestCase(StationDockPhase.Undocked, false)]
  [TestCase(StationDockPhase.ExitingDock, false)]
  [TestCase(StationDockPhase.Undocking, false)]
  [TestCase(StationDockPhase.Docked, true)]
  [TestCase(StationDockPhase.StagingToEntry, null)]
  [TestCase(StationDockPhase.Rotating, null)]
  [TestCase(StationDockPhase.Translating, null)]
  public void EvaluatePhaseDockedCondition_MapsPhasesSafely(StationDockPhase phase, bool? expected)
  {
    Assert.That(VehicleDockSwivelTriggerService.EvaluatePhaseDockedCondition(phase), Is.EqualTo(expected));
  }

  [Test]
  public void HandleDockPhaseTransition_StationDock_TriggersVehicleAndNearbyWorldSwivelsOnly()
  {
    using var env = new ZdoTestEnv(101L);
    var shipSwivel = env.CreateZdo(101L, 1u);
    var otherShipSwivel = env.CreateZdo(101L, 2u);
    var nearWorldSwivel = env.CreateZdo(101L, 3u);
    var farWorldSwivel = env.CreateZdo(101L, 4u);

    var triggered = new List<(ZDOID Uid, bool IsDocked)>();
    VehicleDockSwivelTriggerService.IsServerProvider = () => true;
    VehicleDockSwivelTriggerService.MaxDockDistanceProvider = () => 30f;
    VehicleDockSwivelTriggerService.StationPositionProvider = id => id == "station-a" ? Vector3.zero : null;
    VehicleDockSwivelTriggerService.CollectSwivelsProvider = results =>
    {
      results.Add(new DockSwivelTarget(shipSwivel, 500, Vector3.zero));
      results.Add(new DockSwivelTarget(otherShipSwivel, 999, Vector3.zero));
      results.Add(new DockSwivelTarget(nearWorldSwivel, 0, new Vector3(12f, 0f, 0f)));
      results.Add(new DockSwivelTarget(farWorldSwivel, 0, new Vector3(80f, 0f, 0f)));
    };
    VehicleDockSwivelTriggerService.TriggerSwivelProvider = (zdo, isDocked) =>
    {
      triggered.Add((zdo.m_uid, isDocked));
      return true;
    };

    // Approach phases do not fire before lock-in.
    Assert.That(
      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
        500, StationDockPhase.Translating, StationDockTargetKind.Station, "station-a", 0),
      Is.EqualTo(0));
    Assert.That(triggered, Is.Empty);

    // Docking fires ship swivel + nearby world swivel.
    var dockCount = VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      500, StationDockPhase.Docked, StationDockTargetKind.Station, "station-a", 0);
    Assert.That(dockCount, Is.EqualTo(2));
    Assert.That(triggered, Is.EqualTo(new[]
    {
      (shipSwivel.m_uid, true),
      (nearWorldSwivel.m_uid, true)
    }));

    // Duplicate Docked event is ignored.
    triggered.Clear();
    Assert.That(
      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
        500, StationDockPhase.Docked, StationDockTargetKind.Station, "station-a", 0),
      Is.EqualTo(0));
    Assert.That(triggered, Is.Empty);

    // Undocking with cleared stationId still resolves the previous station and triggers false.
    var undockCount = VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      500, StationDockPhase.Undocking, StationDockTargetKind.Station, string.Empty, 0);
    Assert.That(undockCount, Is.EqualTo(2));
    Assert.That(triggered, Is.EqualTo(new[]
    {
      (shipSwivel.m_uid, false),
      (nearWorldSwivel.m_uid, false)
    }));

    // Subsequent Undocked after Undocking is a no-op.
    triggered.Clear();
    Assert.That(
      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
        500, StationDockPhase.Undocked, StationDockTargetKind.Station, string.Empty, 0),
      Is.EqualTo(0));
    Assert.That(triggered, Is.Empty);
  }

  [Test]
  public void HandleDockPhaseTransition_VehicleToVehicle_TriggersChildAndParentSwivels()
  {
    using var env = new ZdoTestEnv(202L);
    var childSwivel = env.CreateZdo(202L, 1u);
    var parentSwivel = env.CreateZdo(202L, 2u);

    var triggered = new List<(ZDOID Uid, bool IsDocked)>();
    VehicleDockSwivelTriggerService.IsServerProvider = () => true;
    VehicleDockSwivelTriggerService.CollectSwivelsProvider = results =>
    {
      results.Add(new DockSwivelTarget(childSwivel, 700, Vector3.zero));
      results.Add(new DockSwivelTarget(parentSwivel, 800, Vector3.zero));
    };
    VehicleDockSwivelTriggerService.TriggerSwivelProvider = (zdo, isDocked) =>
    {
      triggered.Add((zdo.m_uid, isDocked));
      return true;
    };

    var dockCount = VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      700, StationDockPhase.Docked, StationDockTargetKind.Vehicle, string.Empty, 800);
    Assert.That(dockCount, Is.EqualTo(2));
    Assert.That(triggered, Is.EqualTo(new[]
    {
      (childSwivel.m_uid, true),
      (parentSwivel.m_uid, true)
    }));

    triggered.Clear();
    var undockCount = VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      700, StationDockPhase.Undocked, StationDockTargetKind.Station, string.Empty, 0);
    Assert.That(undockCount, Is.EqualTo(2));
    Assert.That(triggered, Is.EqualTo(new[]
    {
      (childSwivel.m_uid, false),
      (parentSwivel.m_uid, false)
    }));
  }

  [Test]
  public void HandleDockPhaseTransition_NonServerAndInvalidInputs_DoNotTrigger()
  {
    using var env = new ZdoTestEnv(303L);
    var swivel = env.CreateZdo(303L, 1u);
    var called = false;

    VehicleDockSwivelTriggerService.IsServerProvider = () => false;
    VehicleDockSwivelTriggerService.CollectSwivelsProvider = r => r.Add(new DockSwivelTarget(swivel, 500, Vector3.zero));
    VehicleDockSwivelTriggerService.TriggerSwivelProvider = (_, _) => { called = true; return true; };

    Assert.That(VehicleDockSwivelTriggerService.HandleVehicleDockStateChanged(null), Is.EqualTo(0));
    Assert.That(
      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
        0, StationDockPhase.Docked, StationDockTargetKind.Station, "s1", 0),
      Is.EqualTo(0));
    Assert.That(
      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
        500, StationDockPhase.Docked, StationDockTargetKind.Station, "s1", 0),
      Is.EqualTo(0));
    Assert.That(called, Is.False);
  }

  [Test]
  public void ReconcileSwivel_TriggersImmediatelyWhenParentOrChildVehicleAlreadyDocked()
  {
    using var env = new ZdoTestEnv(404L);
    var parentSwivel = env.CreateZdo(404L, 1u);
    parentSwivel.Set(VehicleZdoVars.MBParentId, 800);

    var triggered = new List<(ZDOID Uid, bool IsDocked)>();
    VehicleDockSwivelTriggerService.IsServerProvider = () => true;
    VehicleDockSwivelTriggerService.TriggerSwivelProvider = (zdo, isDocked) =>
    {
      triggered.Add((zdo.m_uid, isDocked));
      return true;
    };

    // Before docking, reconcile returns false.
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(parentSwivel, Vector3.zero), Is.False);
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(null, Vector3.zero), Is.False);

    // Child 700 docks to parent 800.
    VehicleDockSwivelTriggerService.CollectSwivelsProvider = _ => { };
    VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      700, StationDockPhase.Docked, StationDockTargetKind.Vehicle, string.Empty, 800);

    // Reconciling parent swivel immediately detects child dock and fires isDocked=true.
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(parentSwivel, Vector3.zero), Is.True);
    Assert.That(triggered, Is.EqualTo(new[] { (parentSwivel.m_uid, true) }));

    // Reconciling when non-server does nothing.
    VehicleDockSwivelTriggerService.IsServerProvider = () => false;
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(parentSwivel, Vector3.zero), Is.False);
  }

  [Test]
  public void CollectCandidateSwivels_DefaultZdoManScan_And_WorldStationReconcile()
  {
    using var env = new ZdoTestEnv(505L);
    var swivelZdo = env.CreateZdo(505L, 10u);
    swivelZdo.Set(VehicleZdoVars.MBParentId, 600);

    var prefabField = typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    prefabField?.SetValue(swivelZdo, PrefabNameHashes.Mechanism_Power_Consumer_Swivel);

    var objectsById = (Dictionary<ZDOID, ZDO>)typeof(ZDOMan)
      .GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
      .GetValue(ZDOMan.instance)!;
    objectsById[swivelZdo.m_uid] = swivelZdo;

    var triggered = new List<(ZDOID Uid, bool IsDocked)>();
    VehicleDockSwivelTriggerService.IsServerProvider = () => true;
    VehicleDockSwivelTriggerService.TriggerSwivelProvider = (zdo, isDocked) =>
    {
      triggered.Add((zdo.m_uid, isDocked));
      return true;
    };

    // Uses default CollectCandidateSwivels (ZDOMan scan) and default IsServerProvider / GetMaxDockDistance / ResolveStationPosition.
    var count = VehicleDockSwivelTriggerService.HandleDockPhaseTransition(
      600, StationDockPhase.Docked, StationDockTargetKind.Station, "unknown-station", 0);
    Assert.That(count, Is.EqualTo(1));
    Assert.That(triggered, Is.EqualTo(new[] { (swivelZdo.m_uid, true) }));

    // World-placed swivel reconcile when no stations are active returns false.
    var worldSwivel = env.CreateZdo(505L, 11u);
    worldSwivel.Set(VehicleZdoVars.MBParentId, 0);
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(worldSwivel, Vector3.zero), Is.False);

    // Direct registry-based vehicle dock check works during ReconcileSwivel.
    VehicleStationDockRegistry.RegisterStationDock("reg-station", 601);
    var regSwivel = env.CreateZdo(505L, 12u);
    regSwivel.Set(VehicleZdoVars.MBParentId, 601);
    triggered.Clear();
    Assert.That(VehicleDockSwivelTriggerService.ReconcileSwivel(regSwivel, Vector3.zero), Is.True);
    Assert.That(triggered, Is.EqualTo(new[] { (regSwivel.m_uid, true) }));
  }
}
