using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class ServerPieceSyncHelperTests
{
  [Test]
  public void ResolveVehiclePosition_UsesLivePositionWhenAvailable()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(1, 2, 3), new Vector3(9, 9, 9));
    Assert.That(r, Is.EqualTo(new Vector3(1, 2, 3)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackToZdoWhenVehicleUnloaded()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(null, new Vector3(9, 9, 9));
    Assert.That(r, Is.EqualTo(new Vector3(9, 9, 9)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackWhenLiveIsNaN()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(float.NaN, 0, 0), new Vector3(4, 5, 6));
    Assert.That(r, Is.EqualTo(new Vector3(4, 5, 6)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackWhenLiveIsInfinite()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(0, float.PositiveInfinity, 0), new Vector3(4, 5, 6));
    Assert.That(r, Is.EqualTo(new Vector3(4, 5, 6)));
  }

  [Test]
  public void GetSweepDelaySeconds_IsNeverMinutesLong_Regression()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(10, 1f), Is.EqualTo(0.99f).Within(1e-4f));
  }

  [Test]
  public void GetSweepDelaySeconds_ClampsToZeroWhenSweepSlowerThanInterval()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(5000, 1f), Is.EqualTo(0f));
  }

  [Test]
  public void GetSweepDelaySeconds_HandlesNaNAndTinyIntervals()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(0, float.NaN), Is.EqualTo(0.1f).Within(1e-4f));
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(0, 0f), Is.EqualTo(0.1f).Within(1e-4f));
  }
}
