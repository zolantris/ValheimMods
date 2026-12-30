using System;
using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Fabrication;

namespace ValheimVehicles.Tests.Fabrication;

[TestFixture]
public class FabricationCoreTests
{
  [Test]
  public void HologramSync_RebuildsOnlyForChangedOrMissingBlueprintMeshes()
  {
    Assert.Multiple(() =>
    {
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint("", "", false), Is.False);
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint("same", "same", true), Is.False);
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint("same", "same", false), Is.True);
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint("old", "new", true), Is.True);
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint(null, null, false), Is.False);
      Assert.That(FabricationHologramSyncCore.ShouldRebuildBlueprint("old", null, true), Is.True);
    });
  }

  [Test]
  public void StateMachine_SetsAndSanitizesSpawnVehicleType()
  {
    var state = new FabricationStateMachine();
    var station = state.GetOrCreateStation("station-1");

    Assert.That(station.SpawnVehicleType, Is.EqualTo(SpawnVehicleTypeOverride.Inherit));

    state.SetSpawnVehicleType("station-1", SpawnVehicleTypeOverride.Rail);
    Assert.That(station.SpawnVehicleType, Is.EqualTo(SpawnVehicleTypeOverride.Rail));

    state.SetSpawnVehicleType("station-1", (SpawnVehicleTypeOverride)999);
    Assert.That(station.SpawnVehicleType, Is.EqualTo(SpawnVehicleTypeOverride.Inherit));
  }

  [Test]
  public void CostCalculator_AggregatesResourcesPrefabsAndPower()
  {
    var pieces = new List<FabricationPieceDescriptor>
    {
      new() { OriginalIndex = 0, PrefabName = "hull_slab", PersistentId = 1 },
      new() { OriginalIndex = 1, PrefabName = "wood_floor", PersistentId = 2 },
      new() { OriginalIndex = 2, PrefabName = "wood_floor", PersistentId = 3 },
      new() { OriginalIndex = 3, PrefabName = "rope_anchor", PersistentId = 4, HasRope = true },
      new() { OriginalIndex = 4, PrefabName = "" }
    };

    var recipes = new Dictionary<string, IReadOnlyList<FabricationRecipeRequirement>>
    {
      ["hull_slab"] = new[] { new FabricationRecipeRequirement("Wood", 10), new FabricationRecipeRequirement("Iron", 2) },
      ["wood_floor"] = new[] { new FabricationRecipeRequirement("Wood", 2), new FabricationRecipeRequirement("", 5), new FabricationRecipeRequirement("Stone", 0) },
      ["rope_anchor"] = new[] { new FabricationRecipeRequirement("FineWood", 4) }
    };

    var summary = FabricationCostCalculator.ComputePlanSummary(
      "hash-1",
      "  Longship  ",
      "Water",
      pieces,
      name => recipes.TryGetValue(name, out var r) ? r : Array.Empty<FabricationRecipeRequirement>(),
      FabricationPowerConfig.Default);

    Assert.That(summary.BlueprintHash, Is.EqualTo("hash-1"));
    Assert.That(summary.VehicleName, Is.EqualTo("Longship"));
    Assert.That(summary.TotalPieceCount, Is.EqualTo(5));
    Assert.That(summary.PrefabCounts["wood_floor"], Is.EqualTo(2));
    Assert.That(summary.PrefabCounts["hull_slab"], Is.EqualTo(1));
    Assert.That(summary.ResourceCosts["Wood"], Is.EqualTo(14));
    Assert.That(summary.ResourceCosts["Iron"], Is.EqualTo(2));
    Assert.That(summary.ResourceCosts["FineWood"], Is.EqualTo(4));
    Assert.That(summary.RequiredPowerEitr, Is.EqualTo(38f)); // ceil(25 + 5*1.5 + 1*5 = 37.5)
    Assert.That(summary.RequiredCoalFallback, Is.EqualTo(0)); // Coal fallback retired
  }

  [Test]
  public void CostCalculator_HandlesEmptyPiecesAndNullLookup()
  {
    Assert.Throws<ArgumentNullException>(() =>
      FabricationCostCalculator.ComputePlanSummary("h", "v", "", null, null!, FabricationPowerConfig.Default));

    var empty = FabricationCostCalculator.ComputePlanSummary(
      null, " ", null, Array.Empty<FabricationPieceDescriptor>(), _ => Array.Empty<FabricationRecipeRequirement>(), FabricationPowerConfig.Default);

    Assert.That(empty.VehicleName, Is.EqualTo("Unnamed Vehicle"));
    Assert.That(empty.RequiredPowerEitr, Is.EqualTo(0f));
    Assert.That(empty.RequiredCoalFallback, Is.EqualTo(0));
  }

  [Test]
  public void CostCalculator_ValidatesResourcesAndPower()
  {
    var required = new Dictionary<string, int> { ["Wood"] = 10, ["Iron"] = 2, ["Zero"] = 0 };
    var haveEnough = new Dictionary<string, int> { ["Wood"] = 12, ["Iron"] = 2 };
    var missingIron = new Dictionary<string, int> { ["Wood"] = 12, ["Iron"] = 1 };

    Assert.That(FabricationCostCalculator.HasAllResources(required, haveEnough), Is.True);
    Assert.That(FabricationCostCalculator.HasAllResources(required, missingIron), Is.False);
    Assert.That(FabricationCostCalculator.HasAllResources(required, null), Is.False);
    Assert.That(FabricationCostCalculator.HasAllResources(new Dictionary<string, int>(), null), Is.True);

    var plan = new FabricationPlanSummary { RequiredPowerEitr = 40f, RequiredCoalFallback = 0 };
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 40f, 0, allowCoalFallback: false), Is.True);
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 10f, 20, allowCoalFallback: true), Is.False);
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 10f, 20, allowCoalFallback: false), Is.False);
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 10f, 19, allowCoalFallback: true), Is.False);
    Assert.That(FabricationCostCalculator.HasSufficientPower(null, 0f, 0, false), Is.True);

    var config = FabricationPowerConfig.Default;
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 0f, 40f, isPowerSystemActive: false, config), Is.True);
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 0f, 39f, isPowerSystemActive: false, config), Is.False);
    Assert.That(FabricationCostCalculator.HasSufficientPower(plan, 40f, 0f, isPowerSystemActive: true, config), Is.True);
  }

  [Test]
  public void BlueprintCache_LruEvictionAndLookup()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => new FabricationBlueprintCache(0));

    var cache = new FabricationBlueprintCache(2);
    var p1 = new FabricationPlanSummary { BlueprintHash = "a", VehicleName = "A" };
    var p2 = new FabricationPlanSummary { BlueprintHash = "b", VehicleName = "B" };
    var p3 = new FabricationPlanSummary { BlueprintHash = "c", VehicleName = "C" };

    Assert.Throws<ArgumentException>(() => cache.Set(" ", p1));
    Assert.Throws<ArgumentNullException>(() => cache.Set("a", null!));

    cache.Set("a", p1);
    cache.Set("b", p2);
    // Access "a" so "b" becomes least recently used.
    Assert.That(cache.TryGet("a", out var gotA), Is.True);
    Assert.That(gotA.VehicleName, Is.EqualTo("A"));

    // Updating existing key keeps count at 2.
    cache.Set("a", p1);
    Assert.That(cache.Count, Is.EqualTo(2));

    // Adding "c" evicts "b".
    cache.Set("c", p3);
    Assert.That(cache.Count, Is.EqualTo(2));
    Assert.That(cache.TryGet("b", out _), Is.False);
    Assert.That(cache.TryGet("a", out _), Is.True);
    Assert.That(cache.TryGet("c", out _), Is.True);

    Assert.That(cache.Remove("a"), Is.True);
    Assert.That(cache.Remove("missing"), Is.False);
    Assert.That(cache.EvictOldest(0), Is.EqualTo(0));
    Assert.That(cache.EvictOldest(5), Is.EqualTo(1));
    Assert.That(cache.Count, Is.EqualTo(0));

    cache.Set("c", p3);
    cache.Clear();
    Assert.That(cache.Count, Is.EqualTo(0));
  }

  [Test]
  public void PieceSorter_OrdersByComplexityAndSwivelDependencies()
  {
    var pieces = new List<FabricationPieceDescriptor>
    {
      new() { OriginalIndex = 0, PrefabName = "swivel_child_floor", PersistentId = 10, SwivelParentId = 20 },
      new() { OriginalIndex = 1, PrefabName = "wood_roof_45", PersistentId = 11 },
      new() { OriginalIndex = 2, PrefabName = "ship_hull_center", PersistentId = 12 },
      new() { OriginalIndex = 3, PrefabName = "wood_floor", PersistentId = 13 },
      new() { OriginalIndex = 4, PrefabName = "piece_chest", PersistentId = 14 },
      new() { OriginalIndex = 5, PrefabName = "swivel_base", PersistentId = 20, HasSwivel = true }
    };

    var sorted = FabricationPieceSorter.SortForFabrication(pieces);
    Assert.That(sorted.Count, Is.EqualTo(6));
    Assert.That(sorted[0].PrefabName, Is.EqualTo("ship_hull_center"));
    Assert.That(sorted[1].PrefabName, Is.EqualTo("wood_floor"));
    Assert.That(sorted[2].PrefabName, Is.EqualTo("wood_roof_45"));
    Assert.That(sorted[3].PrefabName, Is.EqualTo("piece_chest"));
    Assert.That(sorted[4].PrefabName, Is.EqualTo("swivel_base"));
    Assert.That(sorted[5].PrefabName, Is.EqualTo("swivel_child_floor"));
  }

  [Test]
  public void PieceSorter_HandlesCyclesAndEmptyInput()
  {
    Assert.That(FabricationPieceSorter.SortForFabrication(null), Is.Empty);

    var cyclic = new List<FabricationPieceDescriptor>
    {
      new() { OriginalIndex = 0, PrefabName = "swivel_a", PersistentId = 1, SwivelParentId = 2, HasSwivel = true },
      new() { OriginalIndex = 1, PrefabName = "swivel_b", PersistentId = 2, SwivelParentId = 1, HasSwivel = true }
    };

    var sorted = FabricationPieceSorter.SortForFabrication(cyclic);
    Assert.That(sorted.Count, Is.EqualTo(2));

    // Negative signed 32-bit swivel PersistentId / SwivelParentId must still sort parent before child.
    var negativeSwivel = new List<FabricationPieceDescriptor>
    {
      new() { OriginalIndex = 0, PrefabName = "wood_floor", PersistentId = -200, SwivelParentId = -100 },
      new() { OriginalIndex = 1, PrefabName = "swivel_base", PersistentId = -100, HasSwivel = true }
    };
    var negSorted = FabricationPieceSorter.SortForFabrication(negativeSwivel);
    Assert.That(negSorted[0].PrefabName, Is.EqualTo("swivel_base"));
    Assert.That(negSorted[1].PrefabName, Is.EqualTo("wood_floor"));
  }

  [Test]
  public void ScrapSlotCalculator_ComputesExactRequiredAndMissingSlots()
  {
    var manifest = new ScrapManifest
    {
      RefundResources = new Dictionary<string, int>
      {
        ["Wood"] = 120, // 50/stack -> 3 stacks (or combined with onboard Wood)
        ["Iron"] = 30   // 30/stack -> 1 stack
      },
      OnboardContainerItems = new List<ScrapItemStack>
      {
        new("Wood", 30, 50),              // merges with 120 -> 150 Wood = 3 stacks
        new("SwordBlackmetal", 1, 1, true), // unique -> 1 slot
        new("Torch", 1, 1, true)          // unique -> 1 slot
      }
    };

    int LookupMax(string name) => name switch
    {
      "Wood" => 50,
      "Iron" => 30,
      _ => 1
    };

    // Total slots = 3 (Wood) + 1 (Iron) + 1 (Sword) + 1 (Torch) = 6 slots.
    ScrapSlotCalculator.PopulateSlotRequirements(manifest, availableFreeSlots: 4, LookupMax);
    Assert.That(manifest.RequiredSlots, Is.EqualTo(6));
    Assert.That(manifest.AvailableSlots, Is.EqualTo(4));
    Assert.That(manifest.MissingSlots, Is.EqualTo(2));
    Assert.That(manifest.CanSafelyScrap, Is.False);

    ScrapSlotCalculator.PopulateSlotRequirements(manifest, availableFreeSlots: 6, LookupMax);
    Assert.That(manifest.MissingSlots, Is.EqualTo(0));
    Assert.That(manifest.CanSafelyScrap, Is.True);
  }

  [Test]
  public void PayloadCodec_CompressesDecompressesAndHashes()
  {
    var json = "{\"VehicleName\":\"TestShip\",\"Pieces\":[{\"PrefabName\":\"wood_floor\"}]}";
    var compressed = FabricationPayloadCodec.CompressJson(json);
    var roundTrip = FabricationPayloadCodec.DecompressJson(compressed);

    Assert.That(roundTrip, Is.EqualTo(json));

    var hash1 = FabricationPayloadCodec.ComputeContentHash(json);
    var hash2 = FabricationPayloadCodec.ComputeContentHash(json);
    Assert.That(hash1, Is.Not.Empty);
    Assert.That(hash1, Is.EqualTo(hash2));
    Assert.That(FabricationPayloadCodec.ComputeContentHash(""), Is.EqualTo(string.Empty));

    Assert.Throws<ArgumentException>(() => FabricationPayloadCodec.CompressJson(""));
    Assert.Throws<ArgumentException>(() => FabricationPayloadCodec.DecompressJson(Array.Empty<byte>()));
    Assert.Throws<InvalidOperationException>(() => FabricationPayloadCodec.CompressJson(json, maxUncompressedBytes: 10));
    Assert.Throws<InvalidOperationException>(() => FabricationPayloadCodec.DecompressJson(compressed, maxUncompressedBytes: 10));
  }

  [Test]
  public void ScrapSlotCalculator_HandlesNullAndEmptyEdgeCases()
  {
    Assert.Throws<ArgumentNullException>(() =>
      ScrapSlotCalculator.ComputeRequiredSlots(null, null!, null));
    Assert.Throws<ArgumentNullException>(() =>
      ScrapSlotCalculator.PopulateSlotRequirements(null!, 5, _ => 1));

    var manifest = new ScrapManifest
    {
      RefundResources = new Dictionary<string, int> { [""] = 5, ["Zero"] = 0 },
      OnboardContainerItems = new List<ScrapItemStack>
      {
        new("", 5, 10),
        new("Stone", 0, 50),
        new("Stone", 10, 50)
      }
    };

    ScrapSlotCalculator.PopulateSlotRequirements(manifest, availableFreeSlots: -2, _ => 50);
    Assert.That(manifest.RequiredSlots, Is.EqualTo(1));
    Assert.That(manifest.AvailableSlots, Is.EqualTo(0));
    Assert.That(manifest.MissingSlots, Is.EqualTo(1));
  }

  [Test]
  public void StateMachine_EnforcesTransitionsAndPreventsDoubleScrap()
  {
    var sm = new FabricationStateMachine();
    var plan = new FabricationPlanSummary { BlueprintHash = "h1", VehicleName = "Raft", TotalPieceCount = 10 };

    Assert.Throws<ArgumentException>(() => sm.GetOrCreateStation(" "));
    Assert.That(sm.TryPinBlueprint("st1", null!, out _), Is.False);
    Assert.That(sm.TryBeginFabrication("st1", out _), Is.False);
    Assert.That(sm.TryPinBlueprint("st1", plan, out _), Is.True);
    Assert.That(sm.TryUnpinBlueprint("st1", out _), Is.True);
    Assert.That(sm.GetOrCreateStation("st1").State, Is.EqualTo(FabricationState.Idle));
    Assert.That(sm.TryPinBlueprint("st1", plan, out _), Is.True);
    Assert.That(sm.TryBeginFabrication("st1", out _), Is.True);

    // Cannot pin/unpin/scrap while fabricating.
    Assert.That(sm.TryPinBlueprint("st1", plan, out _), Is.False);
    Assert.That(sm.TryUnpinBlueprint("st1", out _), Is.False);
    Assert.That(sm.TryBeginScrap("st1", 0, 10, out _), Is.False);
    Assert.That(sm.TryBeginScrap("st1", 99, 10, out _), Is.False);

    sm.UpdateFabricationProgress("st1", 5);
    Assert.That(sm.GetOrCreateStation("st1").BuiltPieceCount, Is.EqualTo(5));
    sm.AbortFabrication("st1", "failed");
    Assert.That(sm.GetOrCreateStation("st1").State, Is.EqualTo(FabricationState.Pinned));

    // No-op when not fabricating/scrapping.
    sm.UpdateFabricationProgress("st1", 3);
    sm.CompleteFabrication("st1");
    sm.UpdateScrapProgress("st1", 2);

    Assert.That(sm.TryBeginFabrication("st1", out _), Is.True);
    sm.CompleteFabrication("st1");
    Assert.That(sm.GetOrCreateStation("st1").State, Is.EqualTo(FabricationState.Pinned));

    // Scrap vehicle 99 once -> succeeds; second attempt -> rejected.
    Assert.That(sm.TryBeginScrap("st1", 99, 10, out _), Is.True);
    Assert.That(sm.IsVehicleScrapLocked(99), Is.True);
    Assert.That(sm.TryBeginScrap("st2", 99, 10, out _), Is.False);

    sm.UpdateScrapProgress("st1", 4);
    sm.CompleteScrap("st1", 99, keepVehicleLocked: true);
    Assert.That(sm.IsVehicleScrapLocked(99), Is.True);
    Assert.That(sm.TryBeginScrap("st1", 99, 10, out _), Is.False);

    // CompleteScrap with keepVehicleLocked: false unlocks it.
    Assert.That(sm.TryBeginScrap("st1", 101, 10, out _), Is.True);
    sm.CompleteScrap("st1", 101, keepVehicleLocked: false);
    Assert.That(sm.IsVehicleScrapLocked(101), Is.False);

    // Negative persistent IDs (valid signed 32-bit ZdoWatcher IDs) are supported.
    Assert.That(sm.TryBeginScrap("st2", -123456, 10, out _), Is.True);
    Assert.That(sm.IsVehicleScrapLocked(-123456), Is.True);
    sm.CompleteScrap("st2", -123456, keepVehicleLocked: true);
    Assert.That(sm.TryBeginScrap("st2", -123456, 10, out _), Is.False);

    // Build zone clamping and yaw normalization.
    sm.SetBuildZone("st1", 100f, -50f, float.NaN, -30f);
    var st1 = sm.GetOrCreateStation("st1");
    Assert.That(st1.BuildZoneOffsetX, Is.EqualTo(60f));
    Assert.That(st1.BuildZoneOffsetY, Is.EqualTo(-20f));
    Assert.That(st1.BuildZoneOffsetZ, Is.EqualTo(0f));
    Assert.That(st1.BuildZoneYaw, Is.EqualTo(330f));

    // Abort unlocks vehicle.
    Assert.That(sm.TryBeginScrap("st1", 100, 10, out _), Is.True);
    sm.AbortScrap("st1", 100, "cancelled");
    Assert.That(sm.IsVehicleScrapLocked(100), Is.False);
    Assert.That(sm.TryBeginScrap("st1", 100, 10, out _), Is.True);
  }

  [Test]
  public void ScrapContainerFilter_ExcludesBuiltInAndRegexMatches()
  {
    Assert.That(ScrapContainerFilter.NormalizePrefabName("piece_chest_wood(Clone)"), Is.EqualTo("piece_chest_wood"));
    Assert.That(ScrapContainerFilter.NormalizePrefabName("  "), Is.EqualTo(string.Empty));

    // Normal chests are allowed.
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("piece_chest_wood(Clone)"), Is.False);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("piece_chest_blackmetal"), Is.False);

    // Empty and built-in logistics / deletion chests are ignored.
    Assert.That(ScrapContainerFilter.IsPrefabIgnored(""), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("ValheimVehicles_Logistics_Supply_Crate(Clone)"), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("ValheimVehicles_Logistics_Demand_Crate"), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("ValheimVehicles_Logistics_Buffer_Crate"), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("VehicleDeletionChest(Clone)"), Is.True);

    // Custom regex ignores 3rd-party mod containers.
    const string pattern = "^(kg_|azumatt_.*chest|drawer_)";
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("kg_ItemDrawer(Clone)", pattern), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("azumatt_magic_chest", pattern), Is.True);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("piece_chest_wood", pattern), Is.False);

    // Invalid regex does not throw and falls back to not ignoring normal chests.
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("piece_chest_wood", "[invalid("), Is.False);
    Assert.That(ScrapContainerFilter.IsPrefabIgnored("piece_chest_wood", "[invalid("), Is.False);
  }
}
