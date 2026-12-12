using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class CameraCullingAndCubeTests
{
  [Test]
  public void IsNeverOccludedPrefabName_MatchesAnchorAndSteeringWheelOnly()
  {
    Assert.That(VehicleCameraCullingCore.IsNeverOccludedPrefabName(null), Is.False);
    Assert.That(VehicleCameraCullingCore.IsNeverOccludedPrefabName(""), Is.False);
    Assert.That(VehicleCameraCullingCore.IsNeverOccludedPrefabName("wood_floor(Clone)"), Is.False);
    Assert.That(VehicleCameraCullingCore.IsNeverOccludedPrefabName(PrefabNames.ShipAnchorWood + "(Clone)"), Is.True);
    Assert.That(VehicleCameraCullingCore.IsNeverOccludedPrefabName(PrefabNames.ShipSteeringWheel + "(Clone)"), Is.True);
  }

  [Test]
  public void IsWithinKeepDistance_ChecksSquaredDistanceAndNonPositiveThreshold()
  {
    Assert.That(VehicleCameraCullingCore.IsWithinKeepDistance(Vector3.zero, Vector3.zero, 0f), Is.False);
    Assert.That(VehicleCameraCullingCore.IsWithinKeepDistance(Vector3.zero, Vector3.zero, -5f), Is.False);
    Assert.That(VehicleCameraCullingCore.IsWithinKeepDistance(new Vector3(3f, 0f, 4f), Vector3.zero, 6f), Is.True);
    Assert.That(VehicleCameraCullingCore.IsWithinKeepDistance(new Vector3(3f, 0f, 4f), Vector3.zero, 5f), Is.False);
  }

  [Test]
  public void StepDebounce_AccumulatesUntilIntervalAndResets()
  {
    var debounce = 0f;
    Assert.That(VehicleCameraCullingCore.StepDebounce(ref debounce, 0.2f, 0.5f, out var e1), Is.False);
    Assert.That(e1, Is.EqualTo(0f));
    Assert.That(debounce, Is.EqualTo(0.2f).Within(1e-5f));

    Assert.That(VehicleCameraCullingCore.StepDebounce(ref debounce, 0.35f, 0.5f, out _), Is.False);
    Assert.That(debounce, Is.EqualTo(0.55f).Within(1e-5f));

    Assert.That(VehicleCameraCullingCore.StepDebounce(ref debounce, 0.1f, 0.5f, out var e3), Is.True);
    Assert.That(e3, Is.EqualTo(0.55f).Within(1e-5f));
    Assert.That(debounce, Is.EqualTo(0f));
  }

  [Test]
  public void UpdateOcclusionTimer_TracksThresholdResetsAndClears()
  {
    var core = new VehicleCameraCullingCore();
    Assert.That(core.GetAccumulatedOcclusionTime(42), Is.EqualTo(0f));

    // Not occluded when unseen does not add entry
    Assert.That(core.UpdateOcclusionTimer(42, false, 0.5f, 0.5f), Is.False);
    Assert.That(core.GetAccumulatedOcclusionTime(42), Is.EqualTo(0f));

    // Accumulate up to 3 * 0.5 = 1.5s
    Assert.That(core.UpdateOcclusionTimer(42, true, 0.5f, 0.5f), Is.False);
    Assert.That(core.UpdateOcclusionTimer(42, true, 1.0f, 0.5f), Is.False);
    Assert.That(core.GetAccumulatedOcclusionTime(42), Is.EqualTo(1.5f).Within(1e-5f));

    // Exceeds 1.5s -> should disable
    Assert.That(core.UpdateOcclusionTimer(42, true, 0.1f, 0.5f), Is.True);

    // Becoming visible resets accumulated time
    Assert.That(core.UpdateOcclusionTimer(42, false, 0.1f, 0.5f), Is.False);
    Assert.That(core.GetAccumulatedOcclusionTime(42), Is.EqualTo(0f));

    core.UpdateOcclusionTimer(99, true, 1f, 0.5f);
    core.Clear();
    Assert.That(core.GetAccumulatedOcclusionTime(99), Is.EqualTo(0f));
  }

  [Test]
  public void ScalableCubeMath_ResolvesScaleWaterAlignmentAndHeight()
  {
    var existing = new Vector3(2f, 3f, 4f);
    Assert.That(ScalableCubeMath.ResolveScaleFromZdo(Vector3.one, existing), Is.EqualTo(existing));
    var custom = new Vector3(5f, 6f, 7f);
    Assert.That(ScalableCubeMath.ResolveScaleFromZdo(custom, existing), Is.EqualTo(custom));

    // Cube centered at y=10 with scaleY=4 -> [8, 12]
    Assert.That(ScalableCubeMath.TryComputeWaterAlignedY(10f, 4f, 9.5f, out var yIn), Is.True);
    Assert.That(yIn, Is.EqualTo(9.5f));

    Assert.That(ScalableCubeMath.TryComputeWaterAlignedY(10f, 4f, 7.9f, out var yLow), Is.False);
    Assert.That(yLow, Is.EqualTo(10f));

    Assert.That(ScalableCubeMath.TryComputeWaterAlignedY(10f, 4f, 12.1f, out var yHigh), Is.False);
    Assert.That(yHigh, Is.EqualTo(10f));

    Assert.That(ScalableCubeMath.ResolveTargetWaterHeight(true, 30f, 12f), Is.EqualTo(30f));
    Assert.That(ScalableCubeMath.ResolveTargetWaterHeight(false, 30f, 12f), Is.EqualTo(12f));
  }
}
