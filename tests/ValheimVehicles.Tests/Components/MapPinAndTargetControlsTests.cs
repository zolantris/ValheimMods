using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class MapPinAndTargetControlsTests
{
  [TestCase(false, false, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, true, true, false, MapPinSyncPrecondition.Stop)]
  [TestCase(true, true, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, false, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, false, false, true, MapPinSyncPrecondition.Ready)]
  [TestCase(true, true, false, true, MapPinSyncPrecondition.Ready)]
  public void MapPinSyncCore_EvaluateSyncPreconditions_CoversAllStates(
    bool hasZNet, bool isServer, bool isDedicated, bool hasLocalPlayer, MapPinSyncPrecondition expected)
  {
    Assert.That(
      MapPinSyncCore.EvaluateSyncPreconditions(hasZNet, isServer, isDedicated, hasLocalPlayer),
      Is.EqualTo(expected));
  }

  [Test]
  public void MapPinSyncCore_IsWithinVisibleRadius_ChecksXZDistanceAndFlags()
  {
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(true, false, Vector3.zero, new Vector3(999f, 0f, 999f), 10f), Is.True);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, false, Vector3.zero, Vector3.zero, 10f), Is.False);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, Vector3.zero, Vector3.zero, -1f), Is.False);

    // Y difference is ignored; XZ distance = 5 <= 5
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, new Vector3(0f, 100f, 0f), new Vector3(3f, -50f, 4f), 5f), Is.True);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, Vector3.zero, new Vector3(3f, 0f, 4.1f), 5f), Is.False);
  }

  [Test]
  public void MapPinSyncCore_ComputeBedSyncInterval_ClampsToMinimumOneSecond()
  {
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(0f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(-5f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(7.5f), Is.EqualTo(7.5f));
  }

  [TestCase(CannonDirectionGroup.Forward, "Fwd")]
  [TestCase(CannonDirectionGroup.Right, "Right")]
  [TestCase(CannonDirectionGroup.Left, "Left")]
  [TestCase(CannonDirectionGroup.Back, "Back")]
  public void TargetControlsFormatting_ResolveCannonGroupLabel_MapsAllGroups(CannonDirectionGroup group, string expected)
  {
    Assert.That(
      TargetControlsFormatting.ResolveCannonGroupLabel(group, "Fwd", "Right", "Left", "Back"),
      Is.EqualTo(expected));
  }

  [Test]
  public void TargetControlsFormatting_ResolveCannonGroupLabel_InvalidGroup_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      TargetControlsFormatting.ResolveCannonGroupLabel((CannonDirectionGroup)99, "Fwd", "Right", "Left", "Back"));
  }

  [Test]
  public void TargetControlsFormatting_FormatAndShouldUpdate_PreventsDuplicateRedraw()
  {
    var formatted = TargetControlsFormatting.FormatCannonGroupHoverText("Forward", 4);
    Assert.That(formatted, Is.EqualTo("Forward (4)"));

    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText(null, formatted), Is.True);
    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText("Forward (3)", formatted), Is.True);
    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText("Forward (4)", formatted), Is.False);
  }
}
