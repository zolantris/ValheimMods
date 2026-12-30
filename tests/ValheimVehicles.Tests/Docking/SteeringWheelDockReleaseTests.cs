using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class SteeringWheelDockReleaseTests
{
  private DockingTestScope _scope = null!;
  private UnityTestHarness _harness => _scope.Harness;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VpcDockClampsField =
    typeof(VehiclePiecesController).GetField("m_dockClamps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo VpcAllCollidersField =
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true, seedGameGlobals: true);
    DockingTestScope.EnsureDockingConfigBoundAndReset();
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleStationDockRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleStationDockRegistry.Reset();
    _scope.Dispose();
  }

  [Test]
  public void SteeringWheel_BuildDockReleaseHoverLine_AndAltInteract_ReleasesChildAndParentDocks()
  {
    // Setup station
    var stGo = new GameObject("DockStation");
    stGo.transform.position = new Vector3(6f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_wheel");
    StationNameField.SetValue(station, "West Quay");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_wheel"] = station;

    // Setup vehicle + steering wheel
    var go = new GameObject("WheelShip");
    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(go, body);
    body.position = Vector3.zero;
    body.rotation = Quaternion.identity;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(go, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _harness.Registry.RegisterComponent(go, vpc);

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _harness.Registry.RegisterComponent(go, onboard);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, 601);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    vm.OnboardController = onboard;
    _harness.Registry.RegisterComponent(go, vm);
    mv.Manager = vm;
    vpc.Manager = vm;
    VehicleManager.VehicleInstances[601] = vm;

    var clampGo = new GameObject("Clamp");
    clampGo.transform.SetParent(go.transform, false);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    clamp.BindToVehicle(vpc);

    var dock = vm.GetOrAddDockController();
    Assert.That(dock.BeginStationDock(station, -1, 90, out _), Is.True);

    // Child docked hover line includes target station name
    var childLine = SteeringWheelComponent.BuildDockReleaseHoverLine(dock);
    Assert.That(childLine, Does.Contain("Release Dock (West Quay)"));

    // Wheel alt-interact releases dock cleanly
    var wheelGo = new GameObject("Wheel");
    var wheel = (SteeringWheelComponent)RuntimeHelpers.GetUninitializedObject(typeof(SteeringWheelComponent));
    _harness.Registry.RegisterComponent(wheelGo, wheel);
    wheel.ControllersInstance = vm;

    var humanoid = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    Assert.That(wheel.Interact(humanoid, hold: false, alt: true), Is.True);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

    // Parent hosting docked children shows children release line
    for (var i = 0; i < 80 && dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dock.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    VehicleManager.AddVehicleChildToParentMap(602, 601);
    var parentLine = SteeringWheelComponent.BuildDockReleaseHoverLine(dock);
    Assert.That(parentLine, Does.Contain("Release Docked Vehicle(s) (1)"));

    Assert.That(wheel.Interact(humanoid, hold: false, alt: true), Is.True);
    Assert.That(dock.HasDockedChildren, Is.False);
  }
}
