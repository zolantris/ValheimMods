using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class WaterZoneMembershipCoreTests
{
  private class Zone { }

  private WaterZoneMembershipCore<long, Zone> _core = null!;
  private Zone _a = null!;
  private Zone _b = null!;

  [SetUp]
  public void SetUp()
  {
    _core = new WaterZoneMembershipCore<long, Zone>();
    _a = new Zone();
    _b = new Zone();
  }

  [Test]
  public void EnterThenExit_RemovesMembership()
  {
    Assert.That(_core.Enter(1, _a), Is.True);
    Assert.That(_core.IsMember(1), Is.True);
    Assert.That(_core.Exit(1, _a), Is.True);
    Assert.That(_core.IsMember(1), Is.False);
  }

  [Test]
  public void Exit_KeyedByCharacterNotZone_RegressionForExitBug()
  {
    // zone id (99) must never be used as the member key
    _core.Enter(1, _a);
    Assert.That(_core.Exit(99, _a), Is.False);
    Assert.That(_core.IsMember(1), Is.True);
  }

  [Test]
  public void OverlappingZones_ExitOneKeepsMember()
  {
    _core.Enter(1, _a);
    Assert.That(_core.Enter(1, _b), Is.False);
    Assert.That(_core.GetZoneCount(1), Is.EqualTo(2));
    Assert.That(_core.Exit(1, _a), Is.False);
    Assert.That(_core.IsMember(1), Is.True);
    Assert.That(_core.GetAnyZone(1), Is.SameAs(_b));
    Assert.That(_core.Exit(1, _b), Is.True);
    Assert.That(_core.GetAnyZone(1), Is.Null);
  }

  [Test]
  public void ExitWithoutEnter_IsNoop()
  {
    Assert.That(_core.Exit(1, _a), Is.False);
    _core.Enter(1, _b);
    Assert.That(_core.Exit(1, _a), Is.False);
    Assert.That(_core.IsMember(1), Is.True);
  }

  [Test]
  public void DuplicateEnter_DoesNotDoubleCount()
  {
    _core.Enter(1, _a);
    _core.Enter(1, _a);
    Assert.That(_core.GetZoneCount(1), Is.EqualTo(1));
    Assert.That(_core.IsInZone(1, _a), Is.True);
    Assert.That(_core.IsInZone(1, _b), Is.False);
    Assert.That(_core.Exit(1, _a), Is.True);
  }

  [Test]
  public void RemoveZone_ReleasesOnlyMembersWithoutOtherZones()
  {
    _core.Enter(1, _a);
    _core.Enter(2, _a);
    _core.Enter(2, _b);
    var released = _core.RemoveZone(_a);
    Assert.That(released, Is.EqualTo(new long[] { 1 }));
    Assert.That(_core.IsMember(1), Is.False);
    Assert.That(_core.IsMember(2), Is.True);
    Assert.That(_core.MemberCount, Is.EqualTo(1));
    _core.Clear();
    Assert.That(_core.MemberCount, Is.EqualTo(0));
  }
}
