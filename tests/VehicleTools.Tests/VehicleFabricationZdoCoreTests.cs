using System.Collections.Generic;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Tests.Fabrication;

[TestFixture]
public class VehicleFabricationZdoCoreTests
{
  private static Quaternion YawQuaternion(float degrees)
  {
    var halfRad = degrees * Mathf.Deg2Rad * 0.5f;
    return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
  }

  [Test]
  public void ComputeSpawnPose_AppliesStationRotationAndBuildZoneOffsetAndYaw()
  {
    var stationPos = new Vector3(100f, 10f, -50f);
    var stationRot = YawQuaternion(90f);

    var pose = VehicleFabricationZdoCore.ComputeSpawnPose(
      stationPos,
      stationRot,
      buildZoneOffsetX: 0f,
      buildZoneOffsetY: 2f,
      buildZoneOffsetZ: 10f,
      buildZoneYaw: 45f);

    // 90 deg Y rotation maps local +Z (0, 2, 10) to world +X (10, 2, 0)
    Assert.That(pose.Position.x, Is.EqualTo(110f).Within(0.01f));
    Assert.That(pose.Position.y, Is.EqualTo(12f).Within(0.01f));
    Assert.That(pose.Position.z, Is.EqualTo(-50f).Within(0.01f));
    var expectedRot = YawQuaternion(135f);
    Assert.That(Quaternion.Dot(pose.Rotation, expectedRot), Is.EqualTo(1f).Within(0.001f));
  }

  [Test]
  public void ComputePieceWorldPose_TransformsLocalPieceIntoWorldSpace()
  {
    var spawnPos = new Vector3(20f, 5f, 30f);
    var spawnRot = YawQuaternion(180f);
    var localPos = new Vector3(2f, 1f, 4f);
    var localRot = YawQuaternion(90f);

    var piecePose = VehicleFabricationZdoCore.ComputePieceWorldPose(spawnPos, spawnRot, localPos, localRot);

    Assert.That(piecePose.Position.x, Is.EqualTo(18f).Within(0.01f));
    Assert.That(piecePose.Position.y, Is.EqualTo(6f).Within(0.01f));
    Assert.That(piecePose.Position.z, Is.EqualTo(26f).Within(0.01f));
    var expectedRot = YawQuaternion(270f);
    Assert.That(Mathf.Abs(Quaternion.Dot(piecePose.Rotation, expectedRot)), Is.EqualTo(1f).Within(0.001f));
  }

  [Test]
  public void ComputeTotalResourceCosts_AddsCoalFallbackWhenEitrInsufficient()
  {
    var baseCosts = new Dictionary<string, int>
    {
      ["Wood"] = 20,
      ["Iron"] = 10,
      ["Coal"] = 5,
      [""] = 3,
      ["Zero"] = 0
    };

    var withFallback = VehicleFabricationZdoCore.ComputeTotalResourceCosts(
      baseCosts,
      availableEitr: 5f,
      requiredPowerEitr: 50f,
      requiredCoalFallback: 12,
      allowCoalFallback: true);

    Assert.That(withFallback["Wood"], Is.EqualTo(20));
    Assert.That(withFallback["Iron"], Is.EqualTo(10));
    Assert.That(withFallback["Coal"], Is.EqualTo(5)); // Coal fallback retired; only recipe Coal remains
    Assert.That(withFallback.ContainsKey(""), Is.False);
    Assert.That(withFallback.ContainsKey("Zero"), Is.False);

    var withoutCoalEntry = VehicleFabricationZdoCore.ComputeTotalResourceCosts(
      null,
      availableEitr: 0f,
      requiredPowerEitr: 10f,
      requiredCoalFallback: 4,
      allowCoalFallback: true);
    Assert.That(withoutCoalEntry.ContainsKey("Coal"), Is.False);

    var sufficientEitr = VehicleFabricationZdoCore.ComputeTotalResourceCosts(
      baseCosts,
      availableEitr: 60f,
      requiredPowerEitr: 50f,
      requiredCoalFallback: 12,
      allowCoalFallback: true);
    Assert.That(sufficientEitr["Coal"], Is.EqualTo(5));
  }

  [Test]
  public void ComputeScrapBeamDuration_ClampsAndHandlesInvalidInputs()
  {
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(float.NaN), Is.EqualTo(0.15f));
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(float.PositiveInfinity), Is.EqualTo(0.15f));
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(0f), Is.EqualTo(0.15f));
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(0.05f), Is.EqualTo(0.15f));
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(0.5f), Is.EqualTo(0.7f).Within(0.001f));
    Assert.That(VehicleFabricationZdoCore.ComputeScrapBeamDuration(5f), Is.EqualTo(1.5f));
  }
}
