using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallVehicleListCoreTests
{
  [Test]
  public void FilterAndSort_DefaultsToDistanceAscWithDeterministicTieBreak()
  {
    var entries = new List<RecallVehicleListEntry>
    {
      new() { VehiclePersistentId = 3, DisplayName = "Bravo", Variant = "Water", DistanceMeters = 200f },
      new() { VehiclePersistentId = 2, DisplayName = "Alpha", Variant = "Land", DistanceMeters = 200f },
      new() { VehiclePersistentId = 1, DisplayName = "Charlie", Variant = "Air", DistanceMeters = 50f }
    };

    var sorted = RecallVehicleListCore.FilterAndSort(entries, null);
    Assert.That(sorted[0].VehiclePersistentId, Is.EqualTo(1));
    Assert.That(sorted[1].VehiclePersistentId, Is.EqualTo(2));
    Assert.That(sorted[2].VehiclePersistentId, Is.EqualTo(3));

    var desc = RecallVehicleListCore.FilterAndSort(entries, null, RecallListSortField.Distance, sortAscending: false);
    Assert.That(desc[0].DistanceMeters, Is.EqualTo(200f));
    Assert.That(desc[2].VehiclePersistentId, Is.EqualTo(1));

    var filtered = RecallVehicleListCore.FilterAndSort(entries, "  air ");
    Assert.That(filtered.Count, Is.EqualTo(1));
    Assert.That(filtered[0].DisplayName, Is.EqualTo("Charlie"));
  }

  [Test]
  public void ResolvePinVisualStyle_CoversAllEligibilityAndHighlightStates()
  {
    RecallVehicleListCore.ResolvePinVisualStyle(null, false, out var nullTint, out var nullSize, out var nullTag);
    Assert.That(nullSize, Is.EqualTo(28f));
    Assert.That(nullTag, Is.Empty);
    Assert.That(nullTint.a, Is.EqualTo(1f));

    var normal = new RecallVehicleListEntry { DisplayName = "Skiff", DistanceMeters = 120f, Eligibility = RecallEligibilityStatus.Eligible };
    RecallVehicleListCore.ResolvePinVisualStyle(normal, false, out var normalTint, out var normalSize, out var normalTag);
    Assert.That(normalSize, Is.EqualTo(28f));
    Assert.That(normalTag, Is.Empty);
    Assert.That(normalTint.b, Is.EqualTo(1f));

    RecallVehicleListCore.ResolvePinVisualStyle(normal, true, out var focusedTint, out var focusedSize, out _);
    Assert.That(focusedSize, Is.EqualTo(34f));
    Assert.That(focusedTint.r, Is.EqualTo(1f));

    var defaultEntry = new RecallVehicleListEntry { IsSelected = true, Eligibility = RecallEligibilityStatus.Eligible };
    RecallVehicleListCore.ResolvePinVisualStyle(defaultEntry, false, out var defTint, out var defSize, out _);
    Assert.That(defSize, Is.EqualTo(30f));
    Assert.That(defTint.g, Is.EqualTo(1f));

    var outOfRange = new RecallVehicleListEntry { IsOutOfRange = true, Eligibility = RecallEligibilityStatus.Eligible };
    RecallVehicleListCore.ResolvePinVisualStyle(outOfRange, false, out var oorTint, out var oorSize, out _);
    Assert.That(oorSize, Is.EqualTo(26f));
    Assert.That(oorTint.r, Is.EqualTo(1f));

    var noBeacon = new RecallVehicleListEntry { Eligibility = RecallEligibilityStatus.NoBeacon };
    RecallVehicleListCore.ResolvePinVisualStyle(noBeacon, false, out _, out var nbSize, out var nbTag);
    Assert.That(nbSize, Is.EqualTo(24f));
    Assert.That(nbTag, Is.EqualTo("NoBeacon"));

    var reset = new RecallVehicleListEntry { Eligibility = RecallEligibilityStatus.Reset };
    RecallVehicleListCore.ResolvePinVisualStyle(reset, false, out _, out _, out var resetTag);
    Assert.That(resetTag, Is.EqualTo("Reset"));

    var missing = new RecallVehicleListEntry { Eligibility = RecallEligibilityStatus.Destroyed };
    RecallVehicleListCore.ResolvePinVisualStyle(missing, false, out _, out _, out var missingTag);
    Assert.That(missingTag, Is.EqualTo("Missing"));

    var locked = new RecallVehicleListEntry { IsLockedByFabricationOrScrap = true, Eligibility = RecallEligibilityStatus.Eligible };
    RecallVehicleListCore.ResolvePinVisualStyle(locked, false, out _, out _, out var lockedTag);
    Assert.That(lockedTag, Is.EqualTo("Locked"));
  }

  [Test]
  public void FormatMapPinLabel_FormatsValidMissingAndInvalidDistances()
  {
    Assert.That(RecallVehicleListCore.FormatMapPinLabel(null), Is.Empty);
    Assert.That(RecallVehicleListCore.FormatMapPinLabel(new RecallVehicleListEntry { DisplayName = "Sloop", DistanceMeters = 420.4f }), Is.EqualTo("Sloop (420m)"));
    Assert.That(RecallVehicleListCore.FormatMapPinLabel(new RecallVehicleListEntry { DisplayName = "Sloop", DistanceMeters = -5f }), Is.EqualTo("Sloop"));
    Assert.That(RecallVehicleListCore.FormatMapPinLabel(new RecallVehicleListEntry { DisplayName = "Sloop", DistanceMeters = float.NaN }), Is.EqualTo("Sloop"));
    Assert.That(RecallVehicleListCore.FormatMapPinLabel(new RecallVehicleListEntry { DisplayName = "", DistanceMeters = 90f }), Is.EqualTo("90m"));
  }

  [Test]
  public void SanitizeAnchorName_TrimsControlCharsAndClampsLength()
  {
    Assert.That(RecallVehicleListCore.SanitizeAnchorName(null), Is.Empty);
    Assert.That(RecallVehicleListCore.SanitizeAnchorName("   \t\n  "), Is.Empty);
    Assert.That(RecallVehicleListCore.SanitizeAnchorName("  North\tDock\nBeacon  "), Is.EqualTo("North Dock Beacon"));

    var overlong = new string('A', RecallConstants.MaxAnchorNameLength + 15);
    var sanitized = RecallVehicleListCore.SanitizeAnchorName(overlong);
    Assert.That(sanitized.Length, Is.EqualTo(RecallConstants.MaxAnchorNameLength));
  }
}
