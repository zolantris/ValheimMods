using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public sealed class WorldVehicleDebugCoreTests
{
  private static readonly int WaterHash = VehicleDeletionCore.WaterVehiclePrefabHash;
  private static readonly int LandHash = VehicleDeletionCore.LandVehiclePrefabHash;
  private static readonly int RailHash = VehicleDeletionCore.RailVehiclePrefabHash;
  private static readonly int WoodFloorHash = 1001;
  private static readonly int PortalHash = 1002;
  private static readonly int SwivelHash = 1003;

  private static string? ResolveTestPrefab(int hash)
  {
    if (hash == WaterHash) return PrefabNames.WaterVehicleShip;
    if (hash == LandHash) return PrefabNames.LandVehicle;
    if (hash == RailHash) return PrefabNames.RailVehicle;
    if (hash == WoodFloorHash) return "wood_floor";
    if (hash == PortalHash) return "portal_wood";
    if (hash == SwivelHash) return "ValheimVehicles_Swivel";
    return null;
  }

  [Test]
  public void BuildWorldVehicleList_HandlesNullAndEmptySnapshots()
  {
    Assert.That(WorldVehicleDebugCore.BuildWorldVehicleList(null, Vector3.zero, ResolveTestPrefab), Is.Empty);
    Assert.That(WorldVehicleDebugCore.BuildWorldVehicleList(new List<WorldVehicleZdoSnapshot>(), Vector3.zero, ResolveTestPrefab), Is.Empty);
  }

  [Test]
  public void BuildWorldVehicleList_AggregatesDirectAndSwivelChildrenWithCountsAndFallbacks()
  {
    var shipKey = new VehicleZdoKey(1L, 10U);
    var emptyRaftKey = new VehicleZdoKey(1L, 11U);
    var floor1 = new VehicleZdoKey(2L, 20U);
    var floor2 = new VehicleZdoKey(2L, 21U);
    var portal = new VehicleZdoKey(2L, 22U);
    var swivel = new VehicleZdoKey(2L, 23U);
    var swivelChild = new VehicleZdoKey(2L, 24U);
    var unknownHash = 123456789;
    var unknownPiece = new VehicleZdoKey(2L, 25U);

    var snapshots = new List<WorldVehicleZdoSnapshot>
    {
      new(VehicleZdoKey.None, WaterHash, 1, 0, 0, "IgnoredNone", Vector3.zero),
      new(shipKey, WaterHash, 500, 0, 0, "Corrupted Galleon", new Vector3(30f, 0f, 40f)),
      new(emptyRaftKey, LandHash, 501, 0, 0, "  ", new Vector3(float.NaN, 0f, 0f)),
      new(floor1, WoodFloorHash, 0, 500, 0, null, Vector3.zero),
      new(floor2, WoodFloorHash, 0, 500, 0, null, Vector3.zero),
      new(floor2, WoodFloorHash, 0, 500, 0, null, Vector3.zero), // duplicate key ignored
      new(portal, PortalHash, 0, 500, 0, null, Vector3.zero),
      new(swivel, SwivelHash, 600, 500, 0, null, Vector3.zero),
      new(swivelChild, WoodFloorHash, 0, 0, 600, null, Vector3.zero),
      new(unknownPiece, unknownHash, 0, 500, 0, null, Vector3.zero),
      new(new VehicleZdoKey(9L, 99U), WoodFloorHash, 0, 999, 0, null, Vector3.zero) // unrelated vehicle
    };

    var entries = WorldVehicleDebugCore.BuildWorldVehicleList(snapshots, Vector3.zero, ResolveTestPrefab);

    Assert.That(entries.Count, Is.EqualTo(2));

    var ship = entries[0];
    Assert.That(ship.VehicleKey, Is.EqualTo(shipKey));
    Assert.That(ship.PersistentId, Is.EqualTo(500));
    Assert.That(ship.VehicleName, Is.EqualTo("Corrupted Galleon"));
    Assert.That(ship.VehicleType, Is.EqualTo(PrefabNames.WaterVehicleShip));
    Assert.That(ship.Distance, Is.EqualTo(50f).Within(0.01f));
    Assert.That(ship.RegisteredPrefabCount, Is.EqualTo(6));
    Assert.That(ship.PrefabBreakdown.Count, Is.EqualTo(4));
    // Alphabetical: portal_wood, Unknown (123456789), ValheimVehicles_Swivel, wood_floor
    Assert.That(ship.PrefabBreakdown[0].PrefabName, Is.EqualTo("portal_wood"));
    Assert.That(ship.PrefabBreakdown[0].Count, Is.EqualTo(1));
    Assert.That(ship.PrefabBreakdown[1].PrefabName, Is.EqualTo($"Unknown ({unknownHash})"));
    Assert.That(ship.PrefabBreakdown[1].Count, Is.EqualTo(1));
    Assert.That(ship.PrefabBreakdown[2].PrefabName, Is.EqualTo("ValheimVehicles_Swivel"));
    Assert.That(ship.PrefabBreakdown[2].Count, Is.EqualTo(1));
    Assert.That(ship.PrefabBreakdown[3].PrefabName, Is.EqualTo("wood_floor"));
    Assert.That(ship.PrefabBreakdown[3].Count, Is.EqualTo(3));

    var emptyRaft = entries[1];
    Assert.That(emptyRaft.VehicleName, Is.EqualTo("Unnamed"));
    Assert.That(emptyRaft.Distance, Is.EqualTo(0f));
    Assert.That(emptyRaft.RegisteredPrefabCount, Is.EqualTo(0));
    Assert.That(emptyRaft.PrefabBreakdown, Is.Empty);
  }

  [Test]
  public void FilterAndSort_SearchesByNameTypeOrId_AndSortsClosestFirstWithDeterministicTieBreaking()
  {
    Assert.That(WorldVehicleDebugCore.FilterAndSort(null, "test"), Is.Empty);

    var aFar = new WorldVehicleEntry(new VehicleZdoKey(1, 1), 10, "Alpha", PrefabNames.WaterVehicleShip, Vector3.zero, 200f, 5, null);
    var bClose = new WorldVehicleEntry(new VehicleZdoKey(1, 2), 20, "Beta", PrefabNames.LandVehicle, Vector3.zero, 25f, 12, null);
    var cTieNameA = new WorldVehicleEntry(new VehicleZdoKey(2, 5), 30, "AlphaTie", PrefabNames.RailVehicle, Vector3.zero, 50f, 1, null);
    var cTieNameB = new WorldVehicleEntry(new VehicleZdoKey(1, 4), 40, "BetaTie", PrefabNames.RailVehicle, Vector3.zero, 50f, 1, null);
    var cTieId1 = new WorldVehicleEntry(new VehicleZdoKey(1, 3), 30, "AlphaTie", PrefabNames.RailVehicle, Vector3.zero, 50f, 1, null);

    var items = new[] { aFar, bClose, cTieNameB, cTieNameA, cTieId1 };

    var asc = WorldVehicleDebugCore.FilterAndSort(items, string.Empty, sortAscending: true);
    Assert.That(asc[0], Is.SameAs(bClose));
    Assert.That(asc[1], Is.SameAs(cTieId1)); // same distance 50, same name AlphaTie, same persistentId 30, lower UserId (1 < 2)
    Assert.That(asc[2], Is.SameAs(cTieNameA));
    Assert.That(asc[3], Is.SameAs(cTieNameB));
    Assert.That(asc[4], Is.SameAs(aFar));

    var desc = WorldVehicleDebugCore.FilterAndSort(items, "  ", sortAscending: false);
    Assert.That(desc[0], Is.SameAs(aFar));
    Assert.That(desc[4], Is.SameAs(bClose));

    var byName = WorldVehicleDebugCore.FilterAndSort(items, "galleon");
    Assert.That(byName, Is.Empty);

    var byType = WorldVehicleDebugCore.FilterAndSort(items, PrefabNames.LandVehicle);
    Assert.That(byType, Is.EqualTo(new[] { bClose }));

    var byPersistentId = WorldVehicleDebugCore.FilterAndSort(items, "40");
    Assert.That(byPersistentId, Is.EqualTo(new[] { cTieNameB }));
  }

  [Test]
  public void SerializeAndDeserialize_RoundTripsAndHandlesCorruptInputs()
  {
    var entries = new[]
    {
      new WorldVehicleEntry(
        new VehicleZdoKey(42L, 77U),
        900,
        "Portal Ship",
        PrefabNames.WaterVehicleShip,
        new Vector3(100f, 10f, 0f),
        0f,
        4,
        new[]
        {
          new WorldVehiclePrefabEntry("portal_wood", 2),
          new WorldVehiclePrefabEntry("wood_floor", 2)
        })
    };

    var bytes = WorldVehicleDebugCore.SerializeEntries(entries);
    var roundTripped = WorldVehicleDebugCore.DeserializeEntries(bytes, new Vector3(100f, 10f, 25f));

    Assert.That(roundTripped.Count, Is.EqualTo(1));
    Assert.That(roundTripped[0].VehicleKey, Is.EqualTo(new VehicleZdoKey(42L, 77U)));
    Assert.That(roundTripped[0].PersistentId, Is.EqualTo(900));
    Assert.That(roundTripped[0].VehicleName, Is.EqualTo("Portal Ship"));
    Assert.That(roundTripped[0].VehicleType, Is.EqualTo(PrefabNames.WaterVehicleShip));
    Assert.That(roundTripped[0].Distance, Is.EqualTo(25f).Within(0.01f));
    Assert.That(roundTripped[0].RegisteredPrefabCount, Is.EqualTo(4));
    Assert.That(roundTripped[0].PrefabBreakdown.Count, Is.EqualTo(2));
    Assert.That(roundTripped[0].PrefabBreakdown[0].PrefabName, Is.EqualTo("portal_wood"));
    Assert.That(roundTripped[0].PrefabBreakdown[0].Count, Is.EqualTo(2));

    Assert.That(WorldVehicleDebugCore.DeserializeEntries(null, Vector3.zero), Is.Empty);
    Assert.That(WorldVehicleDebugCore.DeserializeEntries(new byte[0], Vector3.zero), Is.Empty);
    Assert.That(WorldVehicleDebugCore.DeserializeEntries(new byte[] { 1, 2 }, Vector3.zero), Is.Empty);
    Assert.That(WorldVehicleDebugCore.DeserializeEntries(new byte[] { 99, 0, 0, 0, 0, 0, 0, 0 }, Vector3.zero), Is.Empty);
  }
}
