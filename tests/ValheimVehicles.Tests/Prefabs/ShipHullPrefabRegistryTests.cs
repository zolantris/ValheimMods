using NUnit.Framework;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
public class ShipHullPrefabRegistryTests
{
  [TestCase("hull_wall_2x1_wood", PrefabNames.PrefabSizeVariant.TwoByOne)]
  [TestCase("hull_wall_2x1_iron", PrefabNames.PrefabSizeVariant.TwoByOne)]
  [TestCase("hull_wall_2x2_iron", PrefabNames.PrefabSizeVariant.TwoByTwo)]
  [TestCase("hull_wall_4x4_iron", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_floor_2x2_wood", PrefabNames.PrefabSizeVariant.TwoByTwo)]
  [TestCase("hull_floor_4x4_iron", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_rail_straight_wood", PrefabNames.PrefabSizeVariant.TwoByTwo)]
  public void GetV4PrefabSizeVariant_ReturnsExpectedVariant(
    string prefabName,
    PrefabNames.PrefabSizeVariant expected)
  {
    var registry = new ShipHullPrefabRegistry();
    Assert.That(registry.GetV4PrefabSizeVariant(prefabName), Is.EqualTo(expected));
  }
}
