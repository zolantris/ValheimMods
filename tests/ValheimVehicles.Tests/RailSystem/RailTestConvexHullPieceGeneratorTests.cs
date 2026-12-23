using System;
using System.Collections.Generic;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem.Demo;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailTestConvexHullPieceGeneratorTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _unity.Registry.FixedDeltaTime = 0.02f;
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
  }

  [Test]
  public void AdvanceDebounce_AccumulatesUntilThresholdAndResets()
  {
    var accumulator = 0f;

    Assert.That(RailTestConvexHullPieceGenerator.AdvanceDebounce(ref accumulator, 0.5f, 0.3f), Is.False);
    Assert.That(accumulator, Is.EqualTo(0.3f).Within(0.0001f));

    Assert.That(RailTestConvexHullPieceGenerator.AdvanceDebounce(ref accumulator, 0.5f, 0.3f), Is.False);
    Assert.That(accumulator, Is.EqualTo(0.6f).Within(0.0001f));

    Assert.That(RailTestConvexHullPieceGenerator.AdvanceDebounce(ref accumulator, 0.5f, 0.1f), Is.True);
    Assert.That(accumulator, Is.Zero);
  }

  [Test]
  public void GetPieceOffset_StepsAcrossGridAndStopsPastMaxY()
  {
    var host = new GameObject("Host");
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();
    generator.CenterPiecesOnVehicle = false;
    generator.MaxXGeneration = 1;
    generator.MaxZGeneration = 1;
    generator.MaxYGeneration = 0;

    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(0f, 0f, 0f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(4f, 0f, 0f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(8f, 0f, 0f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(0f, 0f, 4f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(4f, 0f, 4f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(8f, 0f, 4f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(0f, 0f, 8f)));
    Assert.That(generator.GetPieceOffset(), Is.Null);
  }

  [Test]
  public void GetPieceOffset_CentersPiecesOnVehicleWhenEnabled()
  {
    var host = new GameObject("Host");
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();
    generator.CenterPiecesOnVehicle = true;
    generator.MaxXGeneration = 1;
    generator.MaxZGeneration = 2;
    generator.MaxYGeneration = 0;

    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(-2f, 0f, -4f)));
    Assert.That(generator.GetPieceOffset(), Is.EqualTo(new Vector3(2f, 0f, -4f)));
  }

  [Test]
  public void Initialize_CreatesHierarchyAndConfiguresComponents()
  {
    var host = new GameObject("RailSceneConfigurator");
    var vehicleRoot = new GameObject("TestRailVehicle");
    var harness = host.AddComponent<RailTestRailHarness>();
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();

    generator.Initialize(vehicleRoot.transform, harness, null, null);

    Assert.Multiple(() =>
    {
      Assert.That(generator.RailVehicleRoot, Is.EqualTo(vehicleRoot.transform));
      Assert.That(generator.RailHarness, Is.EqualTo(harness));
      Assert.That(generator.PiecesParentObj, Is.Not.Null);
      Assert.That(generator.PiecesParentObj!.transform.parent, Is.EqualTo(vehicleRoot.transform));
      Assert.That(generator.convexHullParentGameObject, Is.Not.Null);
      Assert.That(generator.convexHullParentGameObject!.transform.parent, Is.EqualTo(vehicleRoot.transform));
      Assert.That(generator.basePiecesController, Is.Not.Null);
      Assert.That(generator.convexHullAPI, Is.Not.Null);
      Assert.That(generator.basePiecesController!.m_convexHullAPI, Is.EqualTo(generator.convexHullAPI));
      Assert.That(generator.basePiecesController.m_localRigidbody, Is.Not.Null);
      Assert.That(generator.basePiecesController.m_syncRigidbody, Is.Not.Null);
      Assert.That(generator.basePiecesController.m_shouldSync, Is.True);
    });
  }

  [Test]
  public void SampleSyncJitter_MeasuresPositionRotationDriftAndResetClearsTelemetry()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("TestRailVehicle");
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();
    generator.LogJitterWarnings = true;
    generator.Initialize(vehicleRoot.transform, null, null, null);

    vehicleRoot.transform.position = new Vector3(1.5f, 0f, 0f);
    vehicleRoot.transform.eulerAngles = new Vector3(0f, 15f, 0f);
    generator.PiecesParentObj!.transform.position = Vector3.zero;
    generator.PiecesParentObj.transform.rotation = Quaternion.identity;

    generator.SampleSyncJitter();

    Assert.Multiple(() =>
    {
      Assert.That(generator.PieceRootPositionDelta, Is.EqualTo(1.5f).Within(0.001f));
      Assert.That(generator.MaxPieceRootPositionDelta, Is.EqualTo(1.5f).Within(0.001f));
      Assert.That(generator.PieceRootRotationDeltaDegrees, Is.EqualTo(15f).Within(0.1f));
      Assert.That(generator.MaxPieceRootRotationDeltaDegrees, Is.EqualTo(15f).Within(0.1f));
      Assert.That(generator.JitterSampleCount, Is.EqualTo(1));
      Assert.That(generator.JitterWarningCount, Is.EqualTo(1));
    });

    // When pieces re-align, current delta drops but max retains peak.
    generator.PiecesParentObj.transform.SetPositionAndRotation(
      vehicleRoot.transform.position,
      vehicleRoot.transform.rotation);
    generator.SampleSyncJitter();

    Assert.Multiple(() =>
    {
      Assert.That(generator.PieceRootPositionDelta, Is.EqualTo(0f).Within(0.001f));
      Assert.That(generator.MaxPieceRootPositionDelta, Is.EqualTo(1.5f).Within(0.001f));
      Assert.That(generator.JitterSampleCount, Is.EqualTo(2));
      Assert.That(generator.JitterWarningCount, Is.EqualTo(1));
    });

    generator.ResetJitterTelemetry();

    Assert.Multiple(() =>
    {
      Assert.That(generator.PieceRootPositionDelta, Is.Zero);
      Assert.That(generator.MaxPieceRootPositionDelta, Is.Zero);
      Assert.That(generator.PieceRootRotationDeltaDegrees, Is.Zero);
      Assert.That(generator.MaxPieceRootRotationDeltaDegrees, Is.Zero);
      Assert.That(generator.JitterSampleCount, Is.Zero);
      Assert.That(generator.JitterWarningCount, Is.Zero);
    });
  }

  [Test]
  public void LateUpdate_SyncsPiecesDirectlyWhenFixedUpdateSyncDisabled()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("TestRailVehicle");
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();
    generator.SyncPiecesInFixedUpdate = false;
    generator.Initialize(vehicleRoot.transform, null, null, null);

    vehicleRoot.transform.position = new Vector3(12f, 4f, -7f);
    vehicleRoot.transform.eulerAngles = new Vector3(0f, 45f, 0f);
    generator.PiecesParentObj!.transform.position = Vector3.zero;
    generator.PiecesParentObj.transform.rotation = Quaternion.identity;

    generator.LateUpdate();

    Assert.Multiple(() =>
    {
      Assert.That(generator.PiecesParentObj.transform.position, Is.EqualTo(vehicleRoot.transform.position));
      Assert.That(Quaternion.Angle(generator.PiecesParentObj.transform.rotation, vehicleRoot.transform.rotation),
        Is.LessThan(0.01f));
      Assert.That(generator.PieceRootPositionDelta, Is.EqualTo(0f).Within(0.001f));
    });
  }

  [Test]
  public void AddPieceBatch_ReturnsZeroWhenPrefabsMissingOrCapReached()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("TestRailVehicle");
    var generator = host.AddComponent<RailTestConvexHullPieceGenerator>();
    generator.Initialize(vehicleRoot.transform, null, null, null);

    Assert.That(generator.AddPieceBatch(), Is.Zero);
    Assert.That(generator.GeneratedPieceCount, Is.Zero);
  }

  [Test]
  public void RailTestRailHarness_UpdateVehicleBounds_UpdatesCarStateAndRejectsDegenerateBounds()
  {
    var host = new GameObject("Host");
    var stationA = new GameObject("Station_A");
    stationA.transform.position = new Vector3(0f, 0f, 0f);
    var stationB = new GameObject("Station_B");
    stationB.transform.position = new Vector3(50f, 0f, 0f);
    var vehicleRoot = new GameObject("TestRailVehicle");
    var power = host.AddComponent<RailTestPowerHarness>();
    var harness = host.AddComponent<RailTestRailHarness>();

    harness.Initialize(
      new List<Transform> { stationA.transform, stationB.transform },
      vehicleRoot.transform,
      power,
      new List<string> { "Alpha", "Beta" });

    Assert.That(harness.UpdateVehicleBounds(new Bounds(Vector3.zero, Vector3.zero)), Is.False);

    var newBounds = new Bounds(new Vector3(2f, 1.5f, 4f), new Vector3(8f, 5f, 12f));
    Assert.That(harness.UpdateVehicleBounds(newBounds), Is.True);
    Assert.That(harness.VehicleSize, Is.EqualTo(new Vector3(8f, 5f, 12f)));

    Assert.That(harness.Simulation.TryGetCar("scene_railcar", out var car), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(car!.CarBoundsWidth, Is.EqualTo(8f));
      Assert.That(car.CarBoundsHeight, Is.EqualTo(5f));
      Assert.That(car.CarBoundsLength, Is.EqualTo(12f));
      Assert.That(car.CarBoundsMinY, Is.EqualTo(newBounds.min.y).Within(0.0001f));
      Assert.That(car.HullLocalReferenceOffset, Is.EqualTo(newBounds.center));
      Assert.That(car.HullLocalFrontPoint, Is.EqualTo(new Vector3(2f, 1.5f, 10f)));
      Assert.That(car.HullLocalRearPoint, Is.EqualTo(new Vector3(2f, 1.5f, -2f)));
    });
  }

  [Test]
  public void RailTestRailHarness_UpdateVehicleBounds_ReturnsFalseBeforeInitialization()
  {
    var host = new GameObject("Host");
    var harness = host.AddComponent<RailTestRailHarness>();
    var bounds = new Bounds(Vector3.zero, new Vector3(4f, 2f, 8f));

    Assert.That(harness.UpdateVehicleBounds(bounds), Is.False);
  }
}
