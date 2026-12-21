using System;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsTypesAndConfigTests
{
  [Test]
  public void PrefabNames_IdentifyRolesAndRoundTrip()
  {
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab(LogisticsPrefabNames.SupplyCrate), Is.True);
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab(LogisticsPrefabNames.DemandCrate + "(Clone)"), Is.True);
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab(LogisticsPrefabNames.BufferCrate), Is.True);
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab("piece_chest_wood"), Is.False);
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab(null), Is.False);
    Assert.That(LogisticsPrefabNames.IsLogisticsPrefab(string.Empty), Is.False);

    Assert.That(LogisticsPrefabNames.TryGetRoleFromPrefabName(LogisticsPrefabNames.SupplyCrate, out var supply), Is.True);
    Assert.That(supply, Is.EqualTo(LogisticsCrateRole.Supply));
    Assert.That(LogisticsPrefabNames.TryGetRoleFromPrefabName(LogisticsPrefabNames.DemandCrate, out var demand), Is.True);
    Assert.That(demand, Is.EqualTo(LogisticsCrateRole.Demand));
    Assert.That(LogisticsPrefabNames.TryGetRoleFromPrefabName(LogisticsPrefabNames.BufferCrate, out var buffer), Is.True);
    Assert.That(buffer, Is.EqualTo(LogisticsCrateRole.Buffer));

    Assert.That(LogisticsPrefabNames.GetPrefabNameForRole(LogisticsCrateRole.Supply), Is.EqualTo(LogisticsPrefabNames.SupplyCrate));
    Assert.That(LogisticsPrefabNames.GetPrefabNameForRole(LogisticsCrateRole.Demand), Is.EqualTo(LogisticsPrefabNames.DemandCrate));
    Assert.That(LogisticsPrefabNames.GetPrefabNameForRole(LogisticsCrateRole.Buffer), Is.EqualTo(LogisticsPrefabNames.BufferCrate));
    Assert.That(LogisticsPrefabNames.GetPrefabNameForRole((LogisticsCrateRole)99), Is.EqualTo(LogisticsPrefabNames.SupplyCrate));
  }

  [Test]
  public void ItemRule_NormalizeCloneMatchesAndEquals()
  {
    var rule = new LogisticsItemRule("  Wood  ", -10, -5, 2, true, 0);
    Assert.That(rule.ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(rule.TargetQuantity, Is.EqualTo(0));
    Assert.That(rule.MinReserve, Is.EqualTo(0));
    Assert.That(rule.Quality, Is.EqualTo(1));

    var raw = new LogisticsItemRule { ItemPrefabName = " Iron ", TargetQuantity = -1, MinReserve = -2, Quality = -3 };
    raw.Normalize();
    Assert.That(raw.ItemPrefabName, Is.EqualTo("Iron"));
    Assert.That(raw.TargetQuantity, Is.EqualTo(0));
    Assert.That(raw.MinReserve, Is.EqualTo(0));
    Assert.That(raw.Quality, Is.EqualTo(1));

    var clone = rule.Clone();
    Assert.That(rule.EqualsRule(clone), Is.True);
    Assert.That(rule.EqualsRule(null), Is.False);
    clone.Quality = 2;
    Assert.That(rule.EqualsRule(clone), Is.False);

    var slotMatch = new LogisticsSlotSnapshot("Wood", 20, 50, quality: 1);
    var slotWrongQuality = new LogisticsSlotSnapshot("Wood", 20, 50, quality: 2);
    var slotWrongItem = new LogisticsSlotSnapshot("Stone", 20, 50, quality: 1);

    Assert.That(rule.MatchesSlot(slotMatch), Is.True);
    Assert.That(rule.MatchesSlot(slotWrongQuality), Is.False);
    Assert.That(rule.MatchesSlot(slotWrongItem), Is.False);

    var emptyRule = new LogisticsItemRule(string.Empty);
    Assert.That(emptyRule.MatchesSlot(slotMatch), Is.False);
  }

  [Test]
  public void ThreeTierConfigResolution_InheritsPerTypeAndOverridesAndClampsInvalid()
  {
    var defaults = new LogisticsGlobalDefaults
    {
      DefaultTransferRadius = 12f,
      MaxAllowedTransferRadius = 30f,
      SupplyDefaultRadius = 18f,
      DemandDefaultRadius = 15f,
      BufferDefaultRadius = 10f,
      DefaultRequireDockedAtStation = false,
      BufferDefaultRequireDockedAtStation = true,
      DefaultProximityDwellSeconds = 5f,
      DefaultTransferIntervalSeconds = 5f,
      DefaultStacksPerTransfer = 1
    };

    var supply = new LogisticsCrateSettings { Role = LogisticsCrateRole.Supply };
    var demand = new LogisticsCrateSettings { Role = LogisticsCrateRole.Demand };
    var buffer = new LogisticsCrateSettings { Role = LogisticsCrateRole.Buffer };

    Assert.That(supply.ResolveTransferRadius(defaults), Is.EqualTo(18f));
    Assert.That(demand.ResolveTransferRadius(defaults), Is.EqualTo(15f));
    Assert.That(buffer.ResolveTransferRadius(defaults), Is.EqualTo(10f));

    // Per-crate override clamps to MaxAllowedTransferRadius
    buffer.TransferRadiusOverride = 100f;
    Assert.That(buffer.ResolveTransferRadius(defaults), Is.EqualTo(30f));

    // Invalid NaN override falls back to role/global default
    buffer.TransferRadiusOverride = float.NaN;
    Assert.That(buffer.ResolveTransferRadius(defaults), Is.EqualTo(10f));

    // RequireDockedAtStation 3-tier resolution
    Assert.That(supply.ResolveRequireDockedAtStation(defaults), Is.False);
    Assert.That(buffer.ResolveRequireDockedAtStation(defaults), Is.True);
    buffer.RequireDockedAtStation = false;
    Assert.That(buffer.ResolveRequireDockedAtStation(defaults), Is.False);

    // Dwell, Interval, Stacks resolution and clamping
    Assert.That(buffer.ResolveProximityDwellSeconds(defaults), Is.EqualTo(5f));
    buffer.ProximityDwellOverride = 0f;
    Assert.That(buffer.ResolveProximityDwellSeconds(defaults), Is.EqualTo(0f));
    buffer.ProximityDwellOverride = float.PositiveInfinity;
    Assert.That(buffer.ResolveProximityDwellSeconds(defaults), Is.EqualTo(5f));

    Assert.That(buffer.ResolveTransferIntervalSeconds(defaults), Is.EqualTo(5f));
    buffer.TransferIntervalOverride = 0.05f;
    Assert.That(buffer.ResolveTransferIntervalSeconds(defaults), Is.EqualTo(0.5f));
    defaults.MinTransferIntervalSeconds = 0.25f;
    Assert.That(buffer.ResolveTransferIntervalSeconds(defaults), Is.EqualTo(0.25f));
    defaults.MinTransferIntervalSeconds = 2.0f;
    Assert.That(buffer.ResolveTransferIntervalSeconds(defaults), Is.EqualTo(2.0f));
    defaults.MinTransferIntervalSeconds = 0.5f;

    Assert.That(buffer.ResolveStacksPerTransfer(defaults), Is.EqualTo(1));
    buffer.StacksPerTransferOverride = 3;
    Assert.That(buffer.ResolveStacksPerTransfer(defaults), Is.EqualTo(3));

    // Null defaults fallback & ClearOverridesToDefaults
    buffer.ClearOverridesToDefaults();
    Assert.That(buffer.ResolveTransferRadius(null), Is.EqualTo(12f));
    Assert.That(buffer.ResolveRequireDockedAtStation(null), Is.False);
    Assert.That(buffer.ResolveProximityDwellSeconds(null), Is.EqualTo(5f));
    Assert.That(buffer.ResolveTransferIntervalSeconds(null), Is.EqualTo(5f));
    Assert.That(buffer.ResolveStacksPerTransfer(null), Is.EqualTo(1));

    // Invalid global defaults gracefully fall back
    var badDefaults = new LogisticsGlobalDefaults
    {
      DefaultTransferRadius = float.NaN,
      MaxAllowedTransferRadius = float.NaN,
      DefaultProximityDwellSeconds = float.NaN,
      DefaultTransferIntervalSeconds = -2f,
      DefaultStacksPerTransfer = 0
    };
    Assert.That(supply.ResolveTransferRadius(badDefaults), Is.EqualTo(12f));
    Assert.That(supply.ResolveProximityDwellSeconds(badDefaults), Is.EqualTo(5f));
    Assert.That(supply.ResolveTransferIntervalSeconds(badDefaults), Is.EqualTo(5f));
    Assert.That(supply.ResolveStacksPerTransfer(badDefaults), Is.EqualTo(1));
    Assert.That(badDefaults.GetDefaultRadiusForRole((LogisticsCrateRole)99), Is.EqualTo(12f));
  }

  [Test]
  public void CrateSettings_PresetApplyForkUpsertRemoveDetachAndClone()
  {
    var settings = new LogisticsCrateSettings { ChannelId = "  " };
    Assert.That(settings.NormalizedChannelId, Is.EqualTo(LogisticsCrateSettings.DefaultChannelId));
    Assert.That(settings.PresetId, Is.Empty);
    Assert.That(settings.IsPresetForked, Is.False);

    var preset = new LogisticsPreset
    {
      Id = "iron-run",
      Name = "Iron Run",
      Rules =
      {
        new LogisticsItemRule("Iron", 60),
        new LogisticsItemRule("") // ignored
      }
    };

    settings.ApplyPreset(preset);
    Assert.That(settings.PresetId, Is.EqualTo("iron-run"));
    Assert.That(settings.IsPresetForked, Is.False);
    Assert.That(settings.ItemRules.Count, Is.EqualTo(1));

    // Upserting identical rule does not fork
    settings.UpsertRule(new LogisticsItemRule("Iron", 60));
    Assert.That(settings.IsPresetForked, Is.False);

    // Modifying rule marks preset as forked
    settings.UpsertRule(new LogisticsItemRule("Iron", 90));
    Assert.That(settings.IsPresetForked, Is.True);
    Assert.That(settings.ItemRules[0].TargetQuantity, Is.EqualTo(90));

    // Adding a new rule works; empty prefab is ignored
    settings.UpsertRule(new LogisticsItemRule("Wood", 50));
    settings.UpsertRule(new LogisticsItemRule(" "));
    Assert.That(settings.ItemRules.Count, Is.EqualTo(2));

    // RemoveRule
    Assert.That(settings.RemoveRule("Wood"), Is.True);
    Assert.That(settings.RemoveRule("NonExistent"), Is.False);
    Assert.That(settings.RemoveRule(""), Is.False);

    // Clone preserves fields independently
    Assert.That(settings.SupplyAllItems, Is.True);
    settings.SupplyAllItems = false;
    var cloned = settings.Clone();
    Assert.That(cloned.SupplyAllItems, Is.False);
    Assert.That(cloned.PresetId, Is.EqualTo("iron-run"));
    Assert.That(cloned.IsPresetForked, Is.True);
    Assert.That(cloned.ItemRules.Count, Is.EqualTo(1));

    // DetachPreset clears link and fork state
    settings.DetachPreset();
    Assert.That(settings.PresetId, Is.Empty);
    Assert.That(settings.IsPresetForked, Is.False);

    Assert.Throws<ArgumentNullException>(() => settings.ApplyPreset(null!));
    Assert.Throws<ArgumentNullException>(() => settings.UpsertRule(null!));
  }

  [Test]
  public void AddPullFilterItemsFromPreset_AddsUniqueItemIdsAndIgnoresQuantities()
  {
    var settings = new LogisticsCrateSettings
    {
      Role = LogisticsCrateRole.Collector,
      PullFilterMode = LogisticsPullFilterMode.AllowList
    };

    Assert.That(settings.AddPullFilterItemsFromPreset(null), Is.EqualTo(0));
    Assert.That(settings.AddPullFilterItemsFromPreset(new LogisticsPreset { Rules = null! }), Is.EqualTo(0));
    Assert.That(settings.AddPullFilterItemsFromPreset(new LogisticsPreset()), Is.EqualTo(0));

    settings.AddPullFilterItem("Wood");

    var preset = new LogisticsPreset
    {
      Id = "farm-drops",
      Name = "Farm Drops",
      Rules = new()
      {
        new LogisticsItemRule("RawMeat", 50, 10),
        new LogisticsItemRule("Wood", 100, 20), // already in PullFilterItems
        new LogisticsItemRule("LeatherScraps", 0, 0),
        new LogisticsItemRule("RawMeat", 25, 5), // duplicate in preset
        null!,
        new LogisticsItemRule("   ", 10, 0)
      }
    };

    var added = settings.AddPullFilterItemsFromPreset(preset);

    Assert.That(added, Is.EqualTo(2));
    Assert.That(settings.PullFilterItems, Is.EqualTo(new[] { "Wood", "RawMeat", "LeatherScraps" }));
    Assert.That(settings.ItemRules, Is.Empty);
    Assert.That(settings.MatchesPullFilter("RawMeat"), Is.True);
    Assert.That(settings.MatchesPullFilter("LeatherScraps"), Is.True);
    Assert.That(settings.MatchesPullFilter("Stone"), Is.False);
  }
}

