using DirectWorld;
using NUnit.Framework;

namespace ValheimVehicles.Tests.DirectWorld;

[TestFixture]
public class DirectWorldStartupRulesTests
{
  [TestCase(false, DirectWorldRole.ClientJoin, "Tester", "World")]
  [TestCase(true, DirectWorldRole.Disabled, "Tester", "World")]
  [TestCase(true, DirectWorldRole.ClientJoin, "", "World")]
  [TestCase(true, DirectWorldRole.LanHost, "Tester", "")]
  public void CanStart_ReturnsFalseForInvalidConfiguration(
    bool enabled,
    DirectWorldRole role,
    string playerName,
    string worldName)
  {
    Assert.That(
      DirectWorldStartupRules.CanStart(enabled, role, playerName, worldName),
      Is.False);
  }

  [TestCase(true, DirectWorldRole.ClientJoin, "Tester", "")]
  [TestCase(true, DirectWorldRole.ClientJoin, "Tester", "IgnoredWorld")]
  [TestCase(true, DirectWorldRole.LanHost, "Tester", "World")]
  public void CanStart_ReturnsTrueForValidJoinOrHostConfiguration(
    bool enabled,
    DirectWorldRole role,
    string playerName,
    string worldName)
  {
    Assert.That(
      DirectWorldStartupRules.CanStart(enabled, role, playerName, worldName),
      Is.True);
  }
}
