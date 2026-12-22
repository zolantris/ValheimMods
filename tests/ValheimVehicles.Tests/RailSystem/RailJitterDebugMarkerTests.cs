#if DEBUG
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailJitterDebugMarkerTests
{
  [Test]
  public void TryComputeOffsets_PlacesMarkersOppositeOnLocalX()
  {
    var ok = RailJitterDebugMarkerLayout.TryComputeOffsets(
      10f,
      3f,
      out var movementOffset,
      out var piecesOffset);

    Assert.That(ok, Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(movementOffset.x, Is.EqualTo(10f));
      Assert.That(piecesOffset.x, Is.EqualTo(-10f));
      Assert.That(movementOffset.y, Is.EqualTo(3f));
      Assert.That(piecesOffset.y, Is.EqualTo(3f));
      Assert.That(movementOffset.z, Is.Zero);
      Assert.That(piecesOffset.z, Is.Zero);
    });
  }

  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void TryComputeOffsets_RejectsNonFiniteInput(float invalid)
  {
    Assert.That(
      RailJitterDebugMarkerLayout.TryComputeOffsets(invalid, 3f, out var movement, out var pieces),
      Is.False);
    Assert.That(movement, Is.EqualTo(Vector3.zero));
    Assert.That(pieces, Is.EqualTo(Vector3.zero));

    Assert.That(
      RailJitterDebugMarkerLayout.TryComputeOffsets(10f, invalid, out _, out _),
      Is.False);
  }

  [Test]
  public void TryComputeOffsets_ClampsTooCloseMarkersAwayFromOrigin()
  {
    RailJitterDebugMarkerLayout.TryComputeOffsets(-0.1f, 0f, out var movement, out var pieces);

    Assert.That(movement.x, Is.EqualTo(0.5f));
    Assert.That(pieces.x, Is.EqualTo(-0.5f));
  }

  [Test]
  public void IsTargetDiscontinuity_SeparatesExpectedMovementFromTargetJump()
  {
    Assert.That(
      RailJitterDebugMarkerLayout.ComputeUnexpectedTargetDistance(
        Vector3.zero,
        new Vector3(1f, 0f, 0f),
        0.02f,
        12f),
      Is.EqualTo(0.76f).Within(0.0001f));

    Assert.That(
      RailJitterDebugMarkerLayout.ComputeUnexpectedTargetDistance(
        Vector3.zero,
        new Vector3(0.2f, 0f, 0f),
        0.02f,
        12f),
      Is.EqualTo(0.04f).Within(0.0001f));
  }

  [Test]
  public void IsTargetDiscontinuity_RejectsInvalidSamples()
  {
    Assert.That(
      RailJitterDebugMarkerLayout.ComputeUnexpectedTargetDistance(
        new Vector3(float.NaN, 0f, 0f),
        Vector3.right,
        0.02f,
        12f),
      Is.Zero);
    Assert.That(
      RailJitterDebugMarkerLayout.ComputeUnexpectedTargetDistance(
        Vector3.zero,
        Vector3.right,
        0f,
        12f),
      Is.Zero);
  }

  [Test]
  public void IsTargetReversal_DetectsDirectionFlipAndIgnoresStationarySteps()
  {
    Assert.That(
      RailJitterDebugMarkerLayout.IsTargetReversal(Vector3.right, Vector3.left),
      Is.True);
    Assert.That(
      RailJitterDebugMarkerLayout.IsTargetReversal(Vector3.zero, Vector3.left),
      Is.False);
    Assert.That(
      RailJitterDebugMarkerLayout.IsTargetReversal(Vector3.right, Vector3.up),
      Is.False);
    Assert.That(
      RailJitterDebugMarkerLayout.IsTargetReversal(
        new Vector3(float.NaN, 0f, 0f),
        Vector3.up),
      Is.False);
  }

  [Test]
  public void ShouldReportTargetDiscontinuity_OnlyFlagsMovingCars()
  {
    Assert.That(
      RailJitterDebugMarkerLayout.ShouldReportTargetDiscontinuity(
        RailCarStatus.Moving,
        0.002f),
      Is.True);
    Assert.That(
      RailJitterDebugMarkerLayout.ShouldReportTargetDiscontinuity(
        RailCarStatus.Docked,
        0.480f),
      Is.False);
    Assert.That(
      RailJitterDebugMarkerLayout.ShouldReportTargetDiscontinuity(
        RailCarStatus.ExitingDock,
        0.417f),
      Is.False);
    Assert.That(
      RailJitterDebugMarkerLayout.ShouldReportTargetDiscontinuity(
        RailCarStatus.Moving,
        float.NaN),
      Is.False);
  }
}
#endif
