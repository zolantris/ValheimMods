using System;
using System.Collections.Generic;
using BepInEx.Logging;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class ValheimVehiclesPureComponentsTests
{
  private Action<LogLevel, string>? _previousLogHandler;

  [SetUp]
  public void SetUp()
  {
    _previousLogHandler = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
  }

  [TearDown]
  public void TearDown()
  {
    LoggerProvider.FallbackLogSink = _previousLogHandler;
  }
  [Test]
  public void ShipStats_Defaults_MatchExpectedBaseValues()
  {
    var stats = new ShipStats();

    Assert.That(stats.baseShipMass, Is.EqualTo(500f));
    Assert.That(stats.shipMassPerWoodFloorItem, Is.EqualTo(50f));
    Assert.That(stats.shipMassPerStoneItem, Is.EqualTo(200f));
    Assert.That(stats.baseShipFloatation, Is.EqualTo(500f));
    Assert.That(stats.shipFloationPerWoodFloorItem, Is.EqualTo(100f));
    Assert.That(stats.shipFloatationPerStoneItem, Is.EqualTo(-200f));
  }

  [Test]
  public void ShipStats_GetShipFloatation_EmptyList_ReturnsBaseAndCachesResult()
  {
    var stats = new ShipStats();

    var first = stats.GetShipFloatation(new List<ZNetView>());
    var second = stats.GetShipFloatation(new List<ZNetView>());

    Assert.That(first, Is.EqualTo(1000f));
    Assert.That(second, Is.EqualTo(1000f));
  }

  [Test]
  public void WaterZoneCharacterData_NullControllerAndCharacter_DoesNotThrowAndInitializesDefaults()
  {
    var data = new WaterZoneCharacterData(null!, (WaterZoneController?)null);

    Assert.That(data.character, Is.Null);
    Assert.That(data.WaterZoneController, Is.Null);
    Assert.That(data.OnboardController, Is.Null);
    Assert.That(data.VehicleShip, Is.Null);
    Assert.That(data.zdoId, Is.EqualTo(ZDOID.None));
    Assert.That(data.controllerZdoId, Is.EqualTo(ZDOID.None));
  }

  [Test]
  public void WaterZoneCharacterData_OnboardControllerCtor_InitializesFields()
  {
    var data = new WaterZoneCharacterData(null!, (global::ValheimVehicles.Controllers.VehicleOnboardController?)null);

    Assert.That(data.OnboardController, Is.Null);
    Assert.That(data.VehicleShip, Is.Null);
    Assert.That(data.zdoId, Is.EqualTo(ZDOID.None));
  }

  [Test]
  public void WaterZoneCharacterData_UpdateUnderwaterStatus_ForcedValue_UpdatesIsUnderwaterAndIsSwimming()
  {
    var data = new WaterZoneCharacterData(null!, (WaterZoneController?)null);

    data.UpdateUnderwaterStatus(true);
    Assert.That(data.IsUnderwater, Is.True);
    Assert.That(data.IsSwimming, Is.False);

    data.UpdateUnderwaterStatus(false);
    Assert.That(data.IsUnderwater, Is.False);
  }

  [Test]
  public void ValheimInventoryCompat_RemoveItemFromListWithRemainder_RemovesAcrossStacksAndReportsRemainder()
  {
    var items = new List<ItemDrop.ItemData>
    {
      new()
      {
        m_stack = 3,
        m_worldLevel = 1,
        m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_cannonball" }
      },
      new()
      {
        m_stack = 5,
        m_worldLevel = 1,
        m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_cannonball" }
      },
      new()
      {
        m_stack = 4,
        m_worldLevel = 0,
        m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_cannonball" }
      },
      new()
      {
        m_stack = 4,
        m_worldLevel = 1,
        m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood" }
      }
    };

    ValheimInventoryCompat.RemoveItemFromListWithRemainder(items, "$item_cannonball", 6, 1, out var remainder);

    Assert.That(remainder, Is.EqualTo(0));
    Assert.That(items, Has.Count.EqualTo(3));
    Assert.That(items[0].m_shared.m_name, Is.EqualTo("$item_cannonball"));
    Assert.That(items[0].m_stack, Is.EqualTo(2));
    // Lower worldLevel item is untouched
    Assert.That(items[1].m_worldLevel, Is.EqualTo(0));
    Assert.That(items[1].m_stack, Is.EqualTo(4));
    Assert.That(items[2].m_shared.m_name, Is.EqualTo("$item_wood"));

    // Request more than remaining at worldLevel >= 1
    ValheimInventoryCompat.RemoveItemFromListWithRemainder(items, "$item_cannonball", 5, 1, out var remainder2);

    Assert.That(remainder2, Is.EqualTo(3));
    Assert.That(items, Has.Count.EqualTo(2));
    Assert.That(items[0].m_worldLevel, Is.EqualTo(0));
    Assert.That(items[1].m_shared.m_name, Is.EqualTo("$item_wood"));
  }
}
