using NUnit.Framework;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallBeaconStorageCoreTests
{
  [Test]
  public void ApplyManualEitrFuel_ClampsToCapacity()
  {
    var added = RecallBeaconStorageCore.ApplyManualEitrFuel(270f, 300f, 2, 50f, out var newEnergy, out var consumed);
    Assert.That(added, Is.EqualTo(30f).Within(0.001f));
    Assert.That(newEnergy, Is.EqualTo(300f).Within(0.001f));
    Assert.That(consumed, Is.EqualTo(1));

    var fullAdded = RecallBeaconStorageCore.ApplyManualEitrFuel(300f, 300f, 2, 50f, out _, out var fullConsumed);
    Assert.That(fullAdded, Is.EqualTo(0f));
    Assert.That(fullConsumed, Is.EqualTo(0));
  }

  [Test]
  public void ComputeAutoPullRequest_RespectsRateAndMissing()
  {
    Assert.That(RecallBeaconStorageCore.ComputeAutoPullRequest(290f, 300f, 25f, 1f), Is.EqualTo(10f).Within(0.001f));
    Assert.That(RecallBeaconStorageCore.ComputeAutoPullRequest(100f, 300f, 25f, 0.5f), Is.EqualTo(12.5f).Within(0.001f));
    Assert.That(RecallBeaconStorageCore.ComputeAutoPullRequest(300f, 300f, 25f, 1f), Is.EqualTo(0f));
  }

  [Test]
  public void TransferToTool_MovesAtomicallyAndHandlesNaN()
  {
    var moved = RecallBeaconStorageCore.TransferToTool(40f, 300f, 80f, 100f, 50f, 1f, out var newBeacon, out var newTool);
    Assert.That(moved, Is.EqualTo(20f).Within(0.001f));
    Assert.That(newBeacon, Is.EqualTo(20f).Within(0.001f));
    Assert.That(newTool, Is.EqualTo(100f).Within(0.001f));

    var bad = RecallBeaconStorageCore.TransferToTool(float.NaN, 300f, 0f, 100f, 50f, 1f, out var badBeacon, out var badTool);
    Assert.That(bad, Is.EqualTo(0f));
    Assert.That(badBeacon, Is.EqualTo(0f));
    Assert.That(badTool, Is.EqualTo(0f));
  }
}
