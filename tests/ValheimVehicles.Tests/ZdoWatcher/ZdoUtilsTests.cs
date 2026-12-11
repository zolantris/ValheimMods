using NUnit.Framework;
using ZdoWatcher.ZdoWatcher.Utils;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class ZdoUtilsTests
{
  [Test]
  public void ZdoIdToId_CombinesUserIdAndId()
  {
    var zdoid = new ZDOID(100L, 42u);
    Assert.That(ZdoUtils.ZdoIdToId(zdoid), Is.EqualTo(142));
  }

  [Test]
  public void IsPlayerOwner_ReturnsFalseForNullZdo()
  {
    Assert.That(ZdoUtils.IsPlayerOwner(null), Is.False);
  }
}
