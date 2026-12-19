using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests;

[TestFixture]
public class DeletionChestPackerTests
{
  [Test]
  public void Pack_NullOrEmpty_ReturnsEmptyList()
  {
    Assert.That(DeletionChestPacker.Pack(null), Is.Empty);
    Assert.That(DeletionChestPacker.Pack(new List<RefundItemEntry>()), Is.Empty);
  }

  [Test]
  public void Pack_IgnoresInvalidEntriesAndAggregatesMatchingItems()
  {
    var items = new List<RefundItemEntry>
    {
      null!,
      new() { ItemPrefabName = "", Stack = 10, MaxStackSize = 50 },
      new() { ItemPrefabName = "Wood", Stack = 0, MaxStackSize = 50 },
      new() { ItemPrefabName = "Wood", Stack = 30, MaxStackSize = 50 },
      new() { ItemPrefabName = "Wood", Stack = 45, MaxStackSize = 50 },
      new() { ItemPrefabName = "Iron", Stack = 10, MaxStackSize = 30, Quality = 2, Variant = 1 }
    };

    var chests = DeletionChestPacker.Pack(items);

    Assert.That(chests, Has.Count.EqualTo(1));
    Assert.That(chests[0].LocalOffset, Is.EqualTo(Vector3.zero));
    Assert.That(chests[0].Stacks, Has.Count.EqualTo(3));

    Assert.That(chests[0].Stacks[0].ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(chests[0].Stacks[0].Stack, Is.EqualTo(50));
    Assert.That(chests[0].Stacks[1].ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(chests[0].Stacks[1].Stack, Is.EqualTo(25));
    Assert.That(chests[0].Stacks[2].ItemPrefabName, Is.EqualTo("Iron"));
    Assert.That(chests[0].Stacks[2].Stack, Is.EqualTo(10));
    Assert.That(chests[0].Stacks[2].Quality, Is.EqualTo(2));
    Assert.That(chests[0].Stacks[2].Variant, Is.EqualTo(1));
  }

  [Test]
  public void Pack_OverflowsIntoMultipleChestsWithNonOverlappingGridOffsets()
  {
    var items = new List<RefundItemEntry>
    {
      // 49 stacks of Wood (50 * 49 = 2450) => 48 in chest 1, 1 in chest 2
      new() { ItemPrefabName = "Wood", Stack = 2450, MaxStackSize = 50 }
    };

    var chests = DeletionChestPacker.Pack(items, slotsPerChest: 48, chestSpacing: 2f);

    Assert.That(chests, Has.Count.EqualTo(2));
    Assert.That(chests[0].Stacks, Has.Count.EqualTo(48));
    Assert.That(chests[1].Stacks, Has.Count.EqualTo(1));
    Assert.That(chests[0].LocalOffset, Is.EqualTo(new Vector3(-1f, 0f, 0f)));
    Assert.That(chests[1].LocalOffset, Is.EqualTo(new Vector3(1f, 0f, 0f)));
  }

  [Test]
  public void Pack_NormalizesInvalidCapacitySpacingAndMaxStack()
  {
    var items = new List<RefundItemEntry>
    {
      new() { ItemPrefabName = "ShieldWood", Stack = 2, MaxStackSize = 0, Quality = 0, Variant = -1 },
      new() { ItemPrefabName = "ShieldWood", Stack = 1, MaxStackSize = 2, Quality = 1, Variant = 0 }
    };

    var chests = DeletionChestPacker.Pack(items, slotsPerChest: 0, chestSpacing: float.NaN);

    // Aggregated 3 items with upgraded maxStackSize 2 => 2 stacks (2 and 1), capacity clamped to 1 => 2 chests
    Assert.That(chests, Has.Count.EqualTo(2));
    Assert.That(chests[0].Stacks[0].Stack, Is.EqualTo(2));
    Assert.That(chests[1].Stacks[0].Stack, Is.EqualTo(1));
    Assert.That(chests[0].LocalOffset.x, Is.LessThan(0f));
    Assert.That(chests[1].LocalOffset.x, Is.GreaterThan(0f));
  }
}
