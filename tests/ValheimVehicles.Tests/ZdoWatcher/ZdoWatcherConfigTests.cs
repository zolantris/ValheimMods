using System;
using BepInEx.Configuration;
using NUnit.Framework;
using global::ZdoWatcher;
using global::ZdoWatcher.ZdoWatcher.Config;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class ZdoWatcherConfigTests
{
  [Test]
  public void CreateConfigDescription_SetsDescriptionAndFlags()
  {
    var d = ConfigHelpers.CreateConfigDescription("desc", true, true);
    Assert.That(d.Description, Is.EqualTo("desc"));
    var attr = (ConfigurationManagerAttributes)d.Tags[0];
    Assert.That(attr.IsAdminOnly, Is.True);
    Assert.That(attr.IsAdvanced, Is.True);
  }

  [Test]
  public void CreateConfigDescription_DefaultsFalse()
  {
    var d = ConfigHelpers.CreateConfigDescription("x");
    var attr = (ConfigurationManagerAttributes)d.Tags[0];
    Assert.That(attr.IsAdminOnly, Is.False);
    Assert.That(attr.IsAdvanced, Is.False);
  }

  [Test]
  public void BindConfig_BindsGuardEntryDefaultTrue()
  {
    var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".cfg");
    try
    {
      var cfg = new ConfigFile(path, false);
      ZdoWatcherConfig.BindConfig(cfg);
      Assert.That(ZdoWatcherConfig.Config, Is.SameAs(cfg));
      Assert.That(ZdoWatcherConfig.GuardAgainstInvalidZNetSceneSpam, Is.Not.Null);
      Assert.That(ZdoWatcherConfig.GuardAgainstInvalidZNetSceneSpam!.Value, Is.True);
    }
    finally
    {
      if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
    }
  }
}
