using System;
using DynamicLocations.Constants;
using DynamicLocations.Structs;
using NUnit.Framework;

namespace ValheimVehicles.Tests.DynamicLocations;

[TestFixture]
public class DynamicLocationsStructsTests
{
  [Test]
  public void IntegrationConfig_DefaultConstructor_ThrowsNotSupported()
  {
    var ex = Assert.Throws<Exception>(() => _ = new IntegrationConfig());
    Assert.That(ex!.Message, Does.Contain("not supported"));
  }

  [Test]
  public void DynamicLocation_StoresZonePositionAndVariation()
  {
    var loc = new DynamicLocation
    {
      zoneId = Tuple.Create(1, -2),
      position = Tuple.Create(10f, 20f, 30f),
      locationType = LocationVariation.Logout
    };

    Assert.That(loc.zoneId, Is.EqualTo(Tuple.Create(1, -2)));
    Assert.That(loc.position, Is.EqualTo(Tuple.Create(10f, 20f, 30f)));
    Assert.That(loc.locationType, Is.EqualTo(LocationVariation.Logout));

    Assert.That(LocationVariationUtils.ToLocationVaration("logout"), Is.EqualTo(LocationVariation.Logout));
    Assert.That(LocationVariationUtils.ToLocationVaration("SPAWN"), Is.EqualTo(LocationVariation.Spawn));
    Assert.That(LocationVariationUtils.ToLocationVaration("unknown"), Is.Null);
    Assert.That(LocationVariationUtils.ToLocationVaration(null), Is.Null);
  }
}
