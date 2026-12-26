using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using GenericConfigUtil;
using NSubstitute;
using NUnit.Framework;
using ServerSync;
using Zolantris.ModUtils;
using Zolantris.ModUtils.BepInExAutoDoc;

namespace ValheimVehicles.Tests.Shared;

/// <summary>
/// Test-only ConfigurationManagerAttributes type discovered by reflection in
/// ConfigHelpers, BepInExConfigUtils, and ConfigRegistry so UI attribute wiring is verified.
/// </summary>
public class ConfigurationManagerAttributes
{
  public string? Category { get; set; }
  public int? Order { get; set; }
  public bool? ReadOnly { get; set; }
  public bool? Browsable { get; set; }
  public bool? IsAdvanced { get; set; }
  public bool? IsAdminOnly { get; set; }
  public string? Tooltip { get; set; }
}

[TestFixture]
public class SharedConfigAndSyncTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), "vv-shared-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, true);
  }

  private ConfigFile CreateTempConfig(string name = "test.cfg")
  {
    return new ConfigFile(Path.Combine(_tempDir, name), true);
  }

  // -------------------- BepInExAutoDoc --------------------

  [Test]
  public void BepInExConfigAutoDoc_Generate_WritesMarkdownWithSectionsAndStrippedTags()
  {
    var cfg = CreateTempConfig("autodoc.cfg");
    cfg.Bind("General", "EnableFeature", true, "Enables the feature [Synced with Server]");
    cfg.Bind("General", "PlainKey", 42, "Plain description without brackets");
    cfg.Bind("Audio", "Volume", 0.5f, "Master volume [Not Synced with Server]");

    var docName = "TestAutoDoc_" + Guid.NewGuid().ToString("N");
    var asmDir = Path.GetDirectoryName(typeof(BepInExConfigAutoDoc).Assembly.Location)!;
    var expectedPath = Path.Combine(asmDir, $"{docName}_AutoDoc.md");

    try
    {
      var autoDoc = new BepInExConfigAutoDoc();
      autoDoc.Generate(null!, cfg, docName);

      Assert.That(File.Exists(expectedPath), Is.True);
      var content = File.ReadAllText(expectedPath);
      Assert.That(content, Does.Contain("## General"));
      Assert.That(content, Does.Contain("### EnableFeature [Synced with Server]"));
      Assert.That(content, Does.Contain("- Description: Enables the feature "));
      Assert.That(content, Does.Contain("- Default Value: True"));
      Assert.That(content, Does.Contain("### PlainKey"));
      Assert.That(content, Does.Not.Contain("### PlainKey []"));
      Assert.That(content, Does.Contain("## Audio"));
    }
    finally
    {
      if (File.Exists(expectedPath))
        File.Delete(expectedPath);
    }
  }

  // -------------------- BepInExBaseConfig --------------------

  private sealed class SampleBaseConfig : BepInExBaseConfig<SampleBaseConfig>
  {
    public static ConfigEntry<int>? SampleEntry;

    public override void OnBindConfig(ConfigFile config)
    {
      SampleEntry = config.Bind("Sample", "Value", 7, "desc");
    }
  }

  private sealed class UnimplementedBaseConfig : BepInExBaseConfig<UnimplementedBaseConfig>
  {
  }

  [Test]
  public void BepInExBaseConfig_BindConfig_BindsValidatesAndResetsSkipFlag()
  {
    var cfg = CreateTempConfig("baseconfig.cfg");
    SampleBaseConfig.ShouldSkipSyncOnBind = true;

    SampleBaseConfig.BindConfig(cfg, null!);

    Assert.That(SampleBaseConfig.SampleEntry, Is.Not.Null);
    Assert.That(SampleBaseConfig.SampleEntry!.Value, Is.EqualTo(7));
    Assert.That(SampleBaseConfig.ShouldSkipSyncOnBind, Is.False);
  }

  [Test]
  public void BepInExBaseConfig_DefaultOnBindConfig_LogsError()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));
    try
    {
      var cfg = CreateTempConfig("unimpl.cfg");
      UnimplementedBaseConfig.BindConfig(cfg, null!);

      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Level == LogLevel.Error && l.Message.Contains("No implementation of OnBindConfig")));
    }
    finally
    {
      LoggerProvider.ResetForTesting();
    }
  }

  // -------------------- BepInExConfigUtils --------------------

  private sealed class SampleJsonPayload
  {
    public string Name { get; set; } = "";
    public int Count { get; set; }
  }

  [Test]
  public void BepInExConfigUtils_BindReadWriteJson_RoundTripsPayload()
  {
    var cfg = CreateTempConfig("json.cfg");
    var entry = cfg.BindJson("JsonSec", "Payload", new SampleJsonPayload { Name = "Init", Count = 3 }, "json desc");

    var initial = entry.ReadJson<SampleJsonPayload>();
    Assert.That(initial.Name, Is.EqualTo("Init"));
    Assert.That(initial.Count, Is.EqualTo(3));

    entry.WriteJson(new SampleJsonPayload { Name = "Updated", Count = 99 });
    var updated = entry.ReadJson<SampleJsonPayload>();
    Assert.That(updated.Name, Is.EqualTo("Updated"));
    Assert.That(updated.Count, Is.EqualTo(99));
  }

  [Test]
  public void BepInExConfigUtils_BindUnique_OverloadsAndDuplicateDetection()
  {
    var cfg = CreateTempConfig("unique.cfg");
    var sec = "Unique_" + Guid.NewGuid().ToString("N");

    var b = cfg.BindUnique(sec, "BoolKey", true, "bool desc");
    var i = cfg.BindUnique(sec, "IntKey", 10, "int desc");
    var f = cfg.BindUnique(sec, "FloatKey", 2.5f, "float desc");
    var s = cfg.BindUnique(sec, "StringKey", "abc", "str desc");
    var g = cfg.BindUnique(sec, "GenericKey", 5, new ConfigDescription("gen desc"));

    Assert.That(b.Value, Is.True);
    Assert.That(i.Value, Is.EqualTo(10));
    Assert.That(f.Value, Is.EqualTo(2.5f));
    Assert.That(s.Value, Is.EqualTo("abc"));
    Assert.That(g.Value, Is.EqualTo(5));

    Assert.Throws<InvalidOperationException>(() => cfg.BindUnique(sec, "IntKey", 20, "dup"));
  }

  [Test]
  public void BepInExConfigUtils_BindUniqueWithSync_WiresMetadataAndAdapter()
  {
    var cfg = CreateTempConfig("sync.cfg");
    var sec = "Sync_" + Guid.NewGuid().ToString("N");
    var adapter = Substitute.For<BepInExConfigUtils.IConfigSyncAdapter>();

    var settings = new BepInExConfigUtils.BepInExConfigSettings
    {
      AcceptableValues = new AcceptableValueRange<int>(0, 100),
      Synchronize = true,
      IsAdmin = true,
      IsAdvanced = true,
      Category = "Gameplay",
      Order = 5,
      ReadOnly = true,
      Hidden = true,
      Tooltip = "Admin tooltip"
    };

    var entry = cfg.BindUniqueWithSync(sec, "SyncedKey", 50, "desc", settings, adapter);
    Assert.That(entry.Value, Is.EqualTo(50));
    adapter.Received(1).Register(entry, true, true);

    var cmAttr = entry.Description.Tags.OfType<ConfigurationManagerAttributes>().FirstOrDefault();
    Assert.That(cmAttr, Is.Not.Null);
    Assert.That(cmAttr!.Category, Is.EqualTo("Gameplay"));
    Assert.That(cmAttr.Order, Is.EqualTo(5));
    Assert.That(cmAttr.ReadOnly, Is.True);
    Assert.That(cmAttr.Browsable, Is.False);
    Assert.That(cmAttr.IsAdvanced, Is.True);
    Assert.That(cmAttr.IsAdminOnly, Is.True);
    Assert.That(cmAttr.Tooltip, Is.EqualTo("Admin tooltip"));

    // Null adapter should not throw
    var entryNoSync = cfg.BindUniqueWithSync(sec, "NoSyncKey", 1, "desc", new BepInExConfigUtils.BepInExConfigSettings(), null);
    Assert.That(entryNoSync.Value, Is.EqualTo(1));
  }

  // -------------------- ConfigHelpers --------------------

  [Test]
  public void ConfigHelpers_CreateConfigDescription_PopulatesUiMetaTagAndCmAttributes()
  {
    var range = new AcceptableValueRange<float>(0f, 10f);
    var desc = ConfigHelpers.CreateConfigDescription(
      "Speed multiplier",
      isSynchronized: true,
      isAdvanced: true,
      acceptableValues: range,
      category: "Physics",
      order: 2,
      readOnly: false,
      hidden: true,
      tooltip: "Adjusts speed");

    Assert.That(desc.Description, Is.EqualTo("Speed multiplier"));
    Assert.That(desc.AcceptableValues, Is.SameAs(range));

    var meta = desc.Tags.OfType<ConfigHelpers.UiMetaTag>().Single();
    Assert.That(meta.IsAdmin, Is.True);
    Assert.That(meta.Synchronized, Is.True);
    Assert.That(meta.IsAdvanced, Is.True);
    Assert.That(meta.Category, Is.EqualTo("Physics"));
    Assert.That(meta.Order, Is.EqualTo(2));
    Assert.That(meta.ReadOnly, Is.False);
    Assert.That(meta.Hidden, Is.True);
    Assert.That(meta.Tooltip, Is.EqualTo("Adjusts speed"));

    var cmAttr = desc.Tags.OfType<ConfigurationManagerAttributes>().Single();
    Assert.That(cmAttr.Category, Is.EqualTo("Physics"));
    Assert.That(cmAttr.Order, Is.EqualTo(2));
    Assert.That(cmAttr.ReadOnly, Is.False);
    Assert.That(cmAttr.Browsable, Is.False);
    Assert.That(cmAttr.IsAdvanced, Is.True);
    Assert.That(cmAttr.IsAdminOnly, Is.True);
    Assert.That(cmAttr.Tooltip, Is.EqualTo("Adjusts speed"));

    // Null description & null acceptableValues fallback
    var simple = ConfigHelpers.CreateConfigDescription(null, isSynchronized: false);
    Assert.That(simple.Description, Is.EqualTo(string.Empty));
    Assert.That(simple.AcceptableValues, Is.Null);
  }

  // -------------------- GenericConfig (ConfigRegistry) --------------------

  [Test]
  public void ConfigRegistry_Constructor_NullConfigThrows()
  {
    Assert.Throws<ArgumentNullException>(() => _ = new ConfigRegistry(null!));
  }

  [Test]
  public void ConfigRegistry_RoleVisibilityEditabilityAndRefreshUiAttributes()
  {
    var cfg = CreateTempConfig("registry.cfg");
    var reg = new ConfigRegistry(cfg) { CurrentRole = ConfigRole.User };

    var basic = reg.CreateEntry("Cat", "Basic", 1, "basic");
    var adv = reg.CreateAdvanced("Cat", "Adv", 2, "adv", new AcceptableValueRange<int>(0, 10), "AdvCat", 1);
    var admin = reg.CreateAdmin("Cat", "Admin", 3, "admin", category: "AdminCat", order: 2, lockReadOnly: true);

    bool dynamicVisible = true;
    bool dynamicReadOnly = false;
    var dynamicEntry = reg.CreateEntry("Cat", "Dyn", 4, "dyn", new ConfigMeta
    {
      Tooltip = "DynTip",
      IsVisibleWhen = () => dynamicVisible,
      IsReadOnlyWhen = () => dynamicReadOnly
    });
    var hiddenEntry = reg.CreateEntry("Cat", "Hidden", 5, "hid", new ConfigMeta { Hidden = true });

    // Unknown definition defaults to visible & editable
    var unknownDef = new ConfigDefinition("None", "Unknown");
    Assert.That(reg.IsVisible(unknownDef), Is.True);
    Assert.That(reg.IsEditable(unknownDef), Is.True);

    // User role
    Assert.That(reg.IsVisible(basic.Definition), Is.True);
    Assert.That(reg.IsVisible(adv.Definition), Is.False);
    Assert.That(reg.IsVisible(admin.Definition), Is.False);
    Assert.That(reg.IsVisible(dynamicEntry.Definition), Is.True);
    Assert.That(reg.IsVisible(hiddenEntry.Definition), Is.False);
    Assert.That(reg.VisibleEntries().Select(e => e.Definition.Key), Is.EquivalentTo(new[] { "Basic", "Dyn" }));

    // Dynamic guards
    dynamicVisible = false;
    Assert.That(reg.IsVisible(dynamicEntry.Definition), Is.False);
    dynamicVisible = true;
    dynamicReadOnly = true;
    Assert.That(reg.IsEditable(dynamicEntry.Definition), Is.False);
    dynamicReadOnly = false;
    Assert.That(reg.IsEditable(dynamicEntry.Definition), Is.True);

    // Role guard reverts unauthorized edits on admin entry even when SaveOnConfigSet is true (BepInEx default)
    Assert.That(cfg.SaveOnConfigSet, Is.True);
    Assert.That(reg.IsEditable(admin.Definition), Is.False);
    admin.Value = 999;
    Assert.That(admin.Value, Is.EqualTo(3));

    // Editable entry accepts authorized changes and updates lastValidValue
    dynamicEntry.Value = 42;
    Assert.That(dynamicEntry.Value, Is.EqualTo(42));
    dynamicReadOnly = true;
    dynamicEntry.Value = 100;
    Assert.That(dynamicEntry.Value, Is.EqualTo(42));
    dynamicReadOnly = false;

    // Upgrade to Admin role & refresh UI attributes
    reg.CurrentRole = ConfigRole.Admin;
    Assert.That(reg.IsVisible(adv.Definition), Is.True);
    Assert.That(reg.IsVisible(admin.Definition), Is.True);
    // Still readOnly because lockReadOnly: true
    Assert.That(reg.IsEditable(admin.Definition), Is.False);

    reg.RefreshUiAttributes();
    var advCm = adv.Description.Tags.OfType<ConfigurationManagerAttributes>().Single();
    Assert.That(advCm.Browsable, Is.Null);
    Assert.That(advCm.IsAdvanced, Is.True);
  }

  // -------------------- ServerSyncConfigSyncUtil --------------------

  private static class TestServerSyncConfig
  {
    public static ConfigEntry<int>? ValidEntry;
    public static ConfigEntry<int>? DuplicateInstance;
    public static ConfigEntry<int>? DuplicateKeyEntry;
    public static string NotAConfigEntry = "ignored";
  }

  [Test]
  public void ServerSyncConfigSyncUtil_RegisterAllConfigEntries_RegistersValidAndSkipsDuplicates()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    try
    {
      var cfg1 = CreateTempConfig("ss1.cfg");
      var cfg2 = CreateTempConfig("ss2.cfg");
      var sec = "SS_" + Guid.NewGuid().ToString("N");

      TestServerSyncConfig.ValidEntry = cfg1.Bind(sec, "Key1", 10, "valid");
      TestServerSyncConfig.DuplicateInstance = TestServerSyncConfig.ValidEntry;
      TestServerSyncConfig.DuplicateKeyEntry = cfg2.Bind(sec, "Key1", 20, "dup key");

      var originalAction = ServerSyncConfigSyncUtil.AddConfigEntryAction;
      var registered = new List<(Type ArgType, ConfigEntryBase Entry)>();
      ServerSyncConfigSyncUtil.AddConfigEntryAction = (_, argType, entry) => registered.Add((argType, entry));

      try
      {
        ServerSyncConfigSyncUtil.RegisterAllConfigEntries(null!, typeof(TestServerSyncConfig));

        Assert.That(registered, Has.Count.EqualTo(1));
        Assert.That(registered[0].ArgType, Is.EqualTo(typeof(int)));
        Assert.That(registered[0].Entry, Is.SameAs(TestServerSyncConfig.ValidEntry));
        Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
          l => l.Level == LogLevel.Warning && l.Message.Contains("DUPLICATE ConfigEntry instance skipped")));
        Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
          l => l.Level == LogLevel.Warning && l.Message.Contains("DUPLICATE Config key skipped")));
      }
      finally
      {
        ServerSyncConfigSyncUtil.AddConfigEntryAction = originalAction;
      }
    }
    finally
    {
      LoggerProvider.ResetForTesting();
    }
  }
}
