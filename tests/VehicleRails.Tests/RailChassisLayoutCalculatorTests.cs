using System.Collections.Generic;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailChassisLayoutCalculatorTests
{
  private UnityTestHarness _unity = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
  }

  [Test]
  public void Calculate_NullBounds_ReturnsDefaultSingleColumnAndThrusterPair()
  {
    var layout = RailChassisLayoutCalculator.Calculate(null);

    Assert.That(layout.PlateColumns, Is.EqualTo(1));
    Assert.That(layout.ThrusterRows, Is.EqualTo(1));
    Assert.That(layout.PlateRows, Is.EqualTo(2));
    Assert.That(layout.CenterX, Is.EqualTo(0f));
    Assert.That(layout.CenterZ, Is.EqualTo(0f));
    Assert.That(layout.BottomY, Is.EqualTo(0f));
    Assert.That(layout.TotalWidth, Is.EqualTo(6f));
    Assert.That(layout.TotalLength, Is.EqualTo(8f));

    Assert.That(layout.PlateLocalPositions, Has.Count.EqualTo(2));
    // Bottom-right corner pivot: plate at (+2, 0, -4) spans X:[-2,+2], Z:[-4,0]; plate at (+2, 0, 0) spans X:[-2,+2], Z:[0,+4]
    Assert.That(layout.PlateLocalPositions[0], Is.EqualTo(new Vector3(2f, 0f, -4f)));
    Assert.That(layout.PlateLocalPositions[1], Is.EqualTo(new Vector3(2f, 0f, 0f)));

    Assert.That(layout.LeftThrusterLocalPositions, Has.Count.EqualTo(1));
    Assert.That(layout.LeftThrusterLocalPositions[0], Is.EqualTo(new Vector3(-2f, 0f, -4f)));

    Assert.That(layout.RightThrusterLocalPositions, Has.Count.EqualTo(1));
    Assert.That(layout.RightThrusterLocalPositions[0], Is.EqualTo(new Vector3(2f, 0f, -4f)));
  }

  [Test]
  public void Calculate_ExpandedHull12x16_TilesThreeColumnsAndTwoThrusterRows()
  {
    var bounds = new Bounds(new Vector3(2f, 3f, -4f), new Vector3(12f, 6f, 16f));
    var layout = RailChassisLayoutCalculator.Calculate(bounds, verticalOffset: -0.5f);

    Assert.That(layout.PlateColumns, Is.EqualTo(3));
    Assert.That(layout.ThrusterRows, Is.EqualTo(2));
    Assert.That(layout.PlateRows, Is.EqualTo(4));
    Assert.That(layout.PlateLocalPositions, Has.Count.EqualTo(12));
    Assert.That(layout.LeftThrusterLocalPositions, Has.Count.EqualTo(2));
    Assert.That(layout.RightThrusterLocalPositions, Has.Count.EqualTo(2));
    Assert.That(layout.TotalWidth, Is.EqualTo(14f));
    Assert.That(layout.TotalLength, Is.EqualTo(16f));

    // Vertical alignment stays fixed at verticalOffset (default 0f) regardless of bounds.min.y
    Assert.That(layout.BottomY, Is.EqualTo(-0.5f));

    // Thrusters flank the 12m wide plate section centered at X = 2 => [-4, +8], Z centered at -4 => [-12, +4]
    Assert.That(layout.LeftThrusterLocalPositions[0], Is.EqualTo(new Vector3(-4f, -0.5f, -12f)));
    Assert.That(layout.LeftThrusterLocalPositions[1], Is.EqualTo(new Vector3(-4f, -0.5f, -4f)));
    Assert.That(layout.RightThrusterLocalPositions[0], Is.EqualTo(new Vector3(8f, -0.5f, -12f)));
    Assert.That(layout.RightThrusterLocalPositions[1], Is.EqualTo(new Vector3(8f, -0.5f, -4f)));
  }

  [Test]
  public void Calculate_SlightlyOverExactSize_RoundsToClosestGridSize()
  {
    // 4.4m wide (just over 4m due to wall thickness) rounds to 1 column (4m), not 2
    // 9.0m long (just over 8m) rounds to 1 thruster row (8m), not 2
    var bounds = new Bounds(Vector3.zero, new Vector3(4.4f, 2f, 9.0f));
    var layout = RailChassisLayoutCalculator.Calculate(bounds);

    Assert.That(layout.PlateColumns, Is.EqualTo(1));
    Assert.That(layout.ThrusterRows, Is.EqualTo(1));
    Assert.That(layout.PlateRows, Is.EqualTo(2));
  }

  [Test]
  public void Calculate_ZeroSizeBounds_FallsBackToDefaultOrigin()
  {
    var bounds = new Bounds(new Vector3(5f, 2f, 5f), Vector3.zero);
    var layout = RailChassisLayoutCalculator.Calculate(bounds);

    Assert.That(layout.PlateColumns, Is.EqualTo(1));
    Assert.That(layout.ThrusterRows, Is.EqualTo(1));
    Assert.That(layout.CenterX, Is.EqualTo(0f));
    Assert.That(layout.CenterZ, Is.EqualTo(0f));
    Assert.That(layout.BottomY, Is.EqualTo(0f));
  }

  [Test]
  public void Calculate_NaNAndInfinityInputs_SanitizesSafely()
  {
    var badBounds = new Bounds(new Vector3(float.NaN, 0f, 0f), new Vector3(10f, 2f, float.PositiveInfinity));
    var layout = RailChassisLayoutCalculator.Calculate(badBounds, float.NaN);

    Assert.That(layout.PlateColumns, Is.EqualTo(1));
    Assert.That(layout.ThrusterRows, Is.EqualTo(1));
    Assert.That(layout.BottomY, Is.EqualTo(0f));
    Assert.That(layout.PlateLocalPositions, Has.Count.EqualTo(2));
  }

  [Test]
  public void ComputeThrusterRailEndpoints_ReturnsMinRearAndMaxFrontWithHalfLengthPadding()
  {
    var positions = new List<Vector3>
    {
      new(-2f, -0.5f, 4f),
      new(-2f, -0.5f, -4f),
      new(-2f, -0.5f, 12f)
    };

    RailVehicleChassisController.ComputeThrusterRailEndpoints(positions, out var rear, out var front);

    Assert.That(RailVehicleChassisController.ActiveInstances, Is.Not.Null);
    Assert.That(rear, Is.EqualTo(new Vector3(-2f, -0.5f, -8f)));
    Assert.That(front, Is.EqualTo(new Vector3(-2f, -0.5f, 16f)));
  }

  [Test]
  public void ConfigureRailGhostPreview_HidesVisualChildrenButKeepsPlacementCollider()
  {
    var vehicle = new GameObject("RailVehicleGhost");
    var ghostContainer = new GameObject(PrefabNames.GhostContainer);
    ghostContainer.transform.SetParent(vehicle.transform, false);
    var placement = new GameObject("placement_collider");
    placement.transform.SetParent(ghostContainer.transform, false);
    var thruster = new GameObject("RailThrusterLeft");
    thruster.transform.SetParent(ghostContainer.transform, false);
    var hull = new GameObject("hull_floor_4x4_iron");
    hull.transform.SetParent(ghostContainer.transform, false);

    RailVehicleChassisController.ConfigureRailGhostPreview(vehicle);

    Assert.That(ghostContainer.activeSelf, Is.True);
    Assert.That(placement.activeSelf, Is.True);
    Assert.That(thruster.activeSelf, Is.False);
    Assert.That(hull.activeSelf, Is.False);
  }
}
