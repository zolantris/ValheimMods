using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class MechanismSwivelTriggerCoreTests
{
  [Test]
  public void MechanismSwivelTargetEntry_AndCommand_EqualityAndToString()
  {
    var a = new MechanismSwivelTargetEntry(42, MechanismSwivelTargetMode.EndToStart);
    var b = new MechanismSwivelTargetEntry(42, MechanismSwivelTargetMode.EndToStart);
    var c = new MechanismSwivelTargetEntry(42, (MechanismSwivelTargetMode)99);
    var d = new MechanismSwivelTargetEntry(-7, MechanismSwivelTargetMode.ForceToEnd);

    Assert.Multiple(() =>
    {
      Assert.That(a, Is.EqualTo(b));
      Assert.That(a == b, Is.True);
      Assert.That(a != c, Is.True);
      Assert.That(a.Equals((object)b), Is.True);
      Assert.That(a.Equals("not-an-entry"), Is.False);
      Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
      Assert.That(c.TargetMode, Is.EqualTo(MechanismSwivelTargetMode.StartToEnd));
      Assert.That(a.ToString(), Is.EqualTo("42:1"));
      Assert.That(d.ToString(), Is.EqualTo("-7:3"));
    });

    var cmd1 = new MechanismSwivelCommand(10, MechanismSwivelCommandKind.DriveToEnd);
    var cmd2 = new MechanismSwivelCommand(10, MechanismSwivelCommandKind.DriveToEnd);
    var cmd3 = new MechanismSwivelCommand(10, MechanismSwivelCommandKind.DriveToStart);

    Assert.Multiple(() =>
    {
      Assert.That(cmd1, Is.EqualTo(cmd2));
      Assert.That(cmd1 == cmd2, Is.True);
      Assert.That(cmd1 != cmd3, Is.True);
      Assert.That(cmd1.Equals((object)cmd2), Is.True);
      Assert.That(cmd1.Equals(null), Is.False);
      Assert.That(cmd1.GetHashCode(), Is.EqualTo(cmd2.GetHashCode()));
      Assert.That(cmd1.ToString(), Is.EqualTo("10->DriveToEnd"));
    });
  }

  [Test]
  public void Codec_RoundTrip_Deduplicates_PreservesNegativeIds_AndHandlesMalformedInputs()
  {
    var entries = new List<MechanismSwivelTargetEntry>
    {
      new(101, MechanismSwivelTargetMode.StartToEnd),
      new(0, MechanismSwivelTargetMode.ForceToEnd), // skipped
      new(101, MechanismSwivelTargetMode.EndToStart), // duplicate skipped (first wins)
      new(-202, MechanismSwivelTargetMode.EndToStart), // negative persistent ID preserved
      new(303, MechanismSwivelTargetMode.ToggleCurrent),
      new(404, MechanismSwivelTargetMode.ForceToEnd),
      new(505, MechanismSwivelTargetMode.ForceToStart)
    };

    var serialized = MechanismSwivelTargetsCodec.Serialize(entries);
    Assert.That(serialized, Is.EqualTo("101:0,-202:1,303:2,404:3,505:4"));

    var deserialized = MechanismSwivelTargetsCodec.Deserialize(serialized);
    Assert.That(deserialized, Is.EqualTo(new[]
    {
      new MechanismSwivelTargetEntry(101, MechanismSwivelTargetMode.StartToEnd),
      new MechanismSwivelTargetEntry(-202, MechanismSwivelTargetMode.EndToStart),
      new MechanismSwivelTargetEntry(303, MechanismSwivelTargetMode.ToggleCurrent),
      new MechanismSwivelTargetEntry(404, MechanismSwivelTargetMode.ForceToEnd),
      new MechanismSwivelTargetEntry(505, MechanismSwivelTargetMode.ForceToStart)
    }));

    // Empty / null list serialization
    Assert.That(MechanismSwivelTargetsCodec.Serialize(null), Is.EqualTo(string.Empty));
    Assert.That(MechanismSwivelTargetsCodec.Serialize(new List<MechanismSwivelTargetEntry>()), Is.EqualTo(string.Empty));

    // Legacy single-target fallback when raw is empty
    var legacy = MechanismSwivelTargetsCodec.Deserialize("", legacySingleTargetId: 777);
    Assert.That(legacy, Is.EqualTo(new[] { new MechanismSwivelTargetEntry(777, MechanismSwivelTargetMode.StartToEnd) }));
    var legacyNeg = MechanismSwivelTargetsCodec.Deserialize(null, legacySingleTargetId: -55);
    Assert.That(legacyNeg, Is.EqualTo(new[] { new MechanismSwivelTargetEntry(-55, MechanismSwivelTargetMode.StartToEnd) }));
    Assert.That(MechanismSwivelTargetsCodec.Deserialize("  ", legacySingleTargetId: 0), Is.Empty);

    // Malformed tokens, missing mode, invalid mode int, zero ID, duplicate IDs
    var noisy = MechanismSwivelTargetsCodec.Deserialize("bad, , 0:2, 12, 12:3, 15:999, 16:nope, abc:1");
    Assert.That(noisy, Is.EqualTo(new[]
    {
      new MechanismSwivelTargetEntry(12, MechanismSwivelTargetMode.StartToEnd),
      new MechanismSwivelTargetEntry(15, MechanismSwivelTargetMode.StartToEnd),
      new MechanismSwivelTargetEntry(16, MechanismSwivelTargetMode.StartToEnd)
    }));
  }

  [Test]
  public void Codec_RemapIds_MapsAllValidTargets_SkipsMissingAndZero_AndDeduplicates()
  {
    var entries = new List<MechanismSwivelTargetEntry>
    {
      new(0, MechanismSwivelTargetMode.StartToEnd),
      new(10, MechanismSwivelTargetMode.EndToStart),
      new(20, MechanismSwivelTargetMode.ForceToEnd), // missing from map
      new(30, MechanismSwivelTargetMode.ToggleCurrent), // maps to 0
      new(40, MechanismSwivelTargetMode.ForceToStart) // collides with 10 -> 100
    };
    var map = new Dictionary<int, int>
    {
      [10] = 100,
      [30] = 0,
      [40] = 100
    };

    var remapped = MechanismSwivelTargetsCodec.RemapIds(entries, map);
    Assert.That(remapped, Is.EqualTo(new[]
    {
      new MechanismSwivelTargetEntry(100, MechanismSwivelTargetMode.EndToStart)
    }));

    Assert.That(MechanismSwivelTargetsCodec.RemapIds(null, map), Is.Empty);
    Assert.That(MechanismSwivelTargetsCodec.RemapIds(entries, null), Is.Empty);
    Assert.That(MechanismSwivelTargetsCodec.RemapIds(entries, new Dictionary<int, int>()), Is.Empty);
  }

  [Test]
  public void ResolveNextSwitchPhase_SyncAll_SnapsMixedAndAvoidsDoublePressOnUnanimousStates()
  {
    Assert.Multiple(() =>
    {
      // Normalization
      Assert.That(MechanismSwivelTriggerCore.NormalizeTriggerMode((MechanismSwivelTriggerMode)99), Is.EqualTo(MechanismSwivelTriggerMode.SyncAll));
      Assert.That(MechanismSwivelTriggerCore.NormalizeTriggerMode(MechanismSwivelTriggerMode.ToggleCurrent), Is.EqualTo(MechanismSwivelTriggerMode.ToggleCurrent));
      Assert.That(MechanismSwivelTriggerCore.NormalizeTriggerMode(MechanismSwivelTriggerMode.CustomPerSwivel), Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));

      Assert.That(MechanismSwivelTriggerCore.NormalizeTargetMode((MechanismSwivelTargetMode)99), Is.EqualTo(MechanismSwivelTargetMode.StartToEnd));

      // Non-SyncAll always flips currentPhaseAtTarget
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.ToggleCurrent, true, new[] { MotionState.AtStart }),
        Is.False);
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.CustomPerSwivel, false, new[] { MotionState.AtTarget }),
        Is.True);

      // SyncAll with empty/null states flips phase
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(MechanismSwivelTriggerMode.SyncAll, false, null),
        Is.True);
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(MechanismSwivelTriggerMode.SyncAll, true, new MotionState[0]),
        Is.False);

      // SyncAll unanimous states avoid double-press when swivels were manually moved
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.SyncAll, false, new[] { MotionState.AtTarget, MotionState.ToTarget }),
        Is.False);
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.SyncAll, true, new[] { MotionState.AtStart, MotionState.ToStart }),
        Is.True);

      // SyncAll mixed states flip stored phase to snap all swivels together
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.SyncAll, false, new[] { MotionState.AtStart, MotionState.AtTarget }),
        Is.True);
      Assert.That(
        MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
          MechanismSwivelTriggerMode.SyncAll, true, new[] { MotionState.AtStart, MotionState.AtTarget }),
        Is.False);
    });
  }

  [Test]
  public void ResolveCommands_HandlesAllThreeTriggerModesAndAllFiveTargetModes()
  {
    var targets = new List<MechanismSwivelTargetEntry>
    {
      new(1, MechanismSwivelTargetMode.StartToEnd),
      new(2, MechanismSwivelTargetMode.EndToStart),
      new(3, MechanismSwivelTargetMode.ToggleCurrent),
      new(4, MechanismSwivelTargetMode.ForceToEnd),
      new(5, MechanismSwivelTargetMode.ForceToStart)
    };

    var syncOn = MechanismSwivelTriggerCore.ResolveCommands(MechanismSwivelTriggerMode.SyncAll, targets, true);
    var syncOff = MechanismSwivelTriggerCore.ResolveCommands(MechanismSwivelTriggerMode.SyncAll, targets, false);
    Assert.That(syncOn.TrueForAll(c => c.Kind == MechanismSwivelCommandKind.DriveToEnd), Is.True);
    Assert.That(syncOff.TrueForAll(c => c.Kind == MechanismSwivelCommandKind.DriveToStart), Is.True);

    var toggle = MechanismSwivelTriggerCore.ResolveCommands(MechanismSwivelTriggerMode.ToggleCurrent, targets, true);
    Assert.That(toggle.TrueForAll(c => c.Kind == MechanismSwivelCommandKind.ToggleNext), Is.True);

    var customOn = MechanismSwivelTriggerCore.ResolveCommands(MechanismSwivelTriggerMode.CustomPerSwivel, targets, true);
    Assert.That(customOn, Is.EqualTo(new[]
    {
      new MechanismSwivelCommand(1, MechanismSwivelCommandKind.DriveToEnd),
      new MechanismSwivelCommand(2, MechanismSwivelCommandKind.DriveToStart),
      new MechanismSwivelCommand(3, MechanismSwivelCommandKind.ToggleNext),
      new MechanismSwivelCommand(4, MechanismSwivelCommandKind.DriveToEnd),
      new MechanismSwivelCommand(5, MechanismSwivelCommandKind.DriveToStart)
    }));

    var customOff = MechanismSwivelTriggerCore.ResolveCommands(MechanismSwivelTriggerMode.CustomPerSwivel, targets, false);
    Assert.That(customOff, Is.EqualTo(new[]
    {
      new MechanismSwivelCommand(1, MechanismSwivelCommandKind.DriveToStart),
      new MechanismSwivelCommand(2, MechanismSwivelCommandKind.DriveToEnd),
      new MechanismSwivelCommand(3, MechanismSwivelCommandKind.ToggleNext),
      new MechanismSwivelCommand(4, MechanismSwivelCommandKind.DriveToEnd),
      new MechanismSwivelCommand(5, MechanismSwivelCommandKind.DriveToStart)
    }));
  }

  [Test]
  public void MechanismSwitchCore_BuildHoverText_MultiSwivelAndPartialPower()
  {
    var multiPartial = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      CurrentActionPrefix = "[E] Activate",
      ActionLabel = "Swivel",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold+Shift+E] Edit",
      NoMechanismNearbyLabel = "None nearby",
      HasTargetSwivel = true,
      HasPowerConsumer = true,
      RequiredPowerStatus = "Powered",
      ConnectedSwivelCount = 3,
      SwivelTriggerModeLabel = "Sync All",
      PoweredSwivelCount = 2,
      PowerDeniedSwivelCount = 1
    });

    Assert.That(multiPartial, Does.Contain("3 Swivels Connected — Sync All"));
    Assert.That(multiPartial, Does.Contain("[2/3 Powered]"));

    var multiAllPowered = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      CurrentActionPrefix = "[E] Activate",
      ActionLabel = "Swivel",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold+Shift+E] Edit",
      NoMechanismNearbyLabel = "None nearby",
      HasTargetSwivel = true,
      HasPowerConsumer = true,
      RequiredPowerStatus = "Powered",
      ConnectedSwivelCount = 2,
      SwivelTriggerModeLabel = "Toggle Each",
      PoweredSwivelCount = 2,
      PowerDeniedSwivelCount = 0
    });

    Assert.That(multiAllPowered, Does.Contain("2 Swivels Connected — Toggle Each"));
    Assert.That(multiAllPowered, Does.Contain("[Powered]"));
  }
}
