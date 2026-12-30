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
using UnityEngine;
using ValheimMods.TestKit;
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

    var cmAttr = entry.Description.Tags.OfType<global::ConfigurationManagerAttributes>().FirstOrDefault();
    Assert.That(cmAttr, Is.Not.Null);
    Assert.That(cmAttr!.Category, Is.EqualTo("Gameplay"));
    Assert.That(cmAttr.Order, Is.EqualTo(5));
    Assert.That(cmAttr.ReadOnly, Is.True);
    Assert.That(cmAttr.Browsable, Is.False);
    Assert.That(cmAttr.IsAdvanced, Is.True);
    Assert.That(cmAttr.IsAdminOnly, Is.True);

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

    var cmAttr = desc.Tags.OfType<global::ConfigurationManagerAttributes>().Single();
    Assert.That(cmAttr.Category, Is.EqualTo("Physics"));
    Assert.That(cmAttr.Order, Is.EqualTo(2));
    Assert.That(cmAttr.ReadOnly, Is.False);
    Assert.That(cmAttr.Browsable, Is.False);
    Assert.That(cmAttr.IsAdvanced, Is.True);
    Assert.That(cmAttr.IsAdminOnly, Is.True);

    // Null description & null acceptableValues fallback
    var simple = ConfigHelpers.CreateConfigDescription(null, isSynchronized: false);
    Assert.That(simple.Description, Is.EqualTo(string.Empty));
    Assert.That(simple.AcceptableValues, Is.Null);
    var simpleCm = simple.Tags.OfType<global::ConfigurationManagerAttributes>().Single();
    Assert.That(simpleCm.IsAdminOnly, Is.False);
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

  private sealed class SyncedAndClientBaseConfig : BepInExBaseConfig<SyncedAndClientBaseConfig>
  {
    public static ConfigEntry<int>? SyncedEntry;
    public static ConfigEntry<bool>? ClientOnlyEntry;
    public static ConfigEntry<float>? UntaggedEntry;

    public override void OnBindConfig(ConfigFile config)
    {
      SyncedEntry = config.Bind("Mixed", "SyncedVal", 10,
        ConfigHelpers.CreateConfigDescription("synced", isSynchronized: true));
      ClientOnlyEntry = config.Bind("Mixed", "ClientVal", true,
        ConfigHelpers.CreateConfigDescription("client only", isSynchronized: false));
      UntaggedEntry = config.Bind("Mixed", "UntaggedVal", 1.5f, "plain desc");
    }
  }

  [Test]
  public void BepInExBaseConfig_BindConfig_RegistersSyncedEntriesAndClearsJotunnIsAdminOnly()
  {
    var cfg = CreateTempConfig("mixed_sync.cfg");
    var fakeSync = ServerSyncTestHelper.CreateHeadlessConfigSync("MixedTest");
    var originalAction = ServerSyncConfigSyncUtil.AddConfigEntryAction;
    var registered = new List<(ConfigSync Sync, Type ArgType, ConfigEntryBase Entry)>();
    ServerSyncConfigSyncUtil.AddConfigEntryAction = (sync, argType, entry) => registered.Add((sync, argType, entry));

    try
    {
      SyncedAndClientBaseConfig.BindConfig(cfg, fakeSync);

      Assert.That(registered, Has.Count.EqualTo(2));
      Assert.That(registered.Select(r => r.Entry), Is.EquivalentTo(new ConfigEntryBase[]
      {
        SyncedAndClientBaseConfig.SyncedEntry!,
        SyncedAndClientBaseConfig.UntaggedEntry!
      }));
      Assert.That(registered.All(r => ReferenceEquals(r.Sync, fakeSync)), Is.True);

      // ServerSync-managed entry must have Jotunn IsAdminOnly cleared so Jotunn does not double-sync.
      var syncedCm = SyncedAndClientBaseConfig.SyncedEntry!.Description.Tags
        .OfType<global::ConfigurationManagerAttributes>().Single();
      Assert.That(syncedCm.IsAdminOnly, Is.False);

      // UiMetaTag still preserves admin/sync intent for AutoDoc and UI.
      var syncedMeta = SyncedAndClientBaseConfig.SyncedEntry!.Description.Tags
        .OfType<ConfigHelpers.UiMetaTag>().Single();
      Assert.That(syncedMeta.Synchronized, Is.True);
      Assert.That(syncedMeta.IsAdmin, Is.True);
    }
    finally
    {
      ServerSyncConfigSyncUtil.AddConfigEntryAction = originalAction;
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  [Test]
  public void ServerSyncConfigSyncUtil_ScopesDuplicateKeysPerConfigSyncInstance()
  {
    var cfg1 = CreateTempConfig("scope1.cfg");
    var cfg2 = CreateTempConfig("scope2.cfg");
    var sync1 = ServerSyncTestHelper.CreateHeadlessConfigSync("Sync1");
    var sync2 = ServerSyncTestHelper.CreateHeadlessConfigSync("Sync2");

    var originalAction = ServerSyncConfigSyncUtil.AddConfigEntryAction;
    var registered = new List<(ConfigSync Sync, ConfigEntryBase Entry)>();
    ServerSyncConfigSyncUtil.AddConfigEntryAction = (sync, _, entry) => registered.Add((sync, entry));

    try
    {
      TestServerSyncConfig.ValidEntry = cfg1.Bind("ScopedSec", "SameKey", 1, "first");
      TestServerSyncConfig.DuplicateInstance = null;
      TestServerSyncConfig.DuplicateKeyEntry = null;
      ServerSyncConfigSyncUtil.RegisterAllConfigEntries(sync1, typeof(TestServerSyncConfig));

      TestServerSyncConfig.ValidEntry = cfg2.Bind("ScopedSec", "SameKey", 2, "second");
      ServerSyncConfigSyncUtil.RegisterAllConfigEntries(sync2, typeof(TestServerSyncConfig));

      Assert.That(registered, Has.Count.EqualTo(2));
      Assert.That(registered[0].Sync, Is.SameAs(sync1));
      Assert.That(registered[1].Sync, Is.SameAs(sync2));
    }
    finally
    {
      ServerSyncConfigSyncUtil.AddConfigEntryAction = originalAction;
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  private sealed class RealServerSyncTypesConfig : BepInExBaseConfig<RealServerSyncTypesConfig>
  {
    public static ConfigEntry<bool>? BoolVal;
    public static ConfigEntry<int>? IntVal;
    public static ConfigEntry<float>? FloatVal;
    public static ConfigEntry<string>? StringVal;
    public static ConfigEntry<DayOfWeek>? EnumVal;
    public static ConfigEntry<Vector3>? VectorVal;
    public static ConfigEntry<Color>? ColorVal;
    public static ConfigEntry<bool>? ClientOnlyVal;

    public override void OnBindConfig(ConfigFile config)
    {
      BoolVal = config.Bind("RealSS", "BoolVal", true, ConfigHelpers.CreateConfigDescription("bool", isSynchronized: true));
      IntVal = config.Bind("RealSS", "IntVal", 42, ConfigHelpers.CreateConfigDescription("int", isSynchronized: true));
      FloatVal = config.Bind("RealSS", "FloatVal", 3.5f, ConfigHelpers.CreateConfigDescription("float", isSynchronized: true));
      StringVal = config.Bind("RealSS", "StringVal", "hello", ConfigHelpers.CreateConfigDescription("string", isSynchronized: true));
      EnumVal = config.Bind("RealSS", "EnumVal", DayOfWeek.Monday, ConfigHelpers.CreateConfigDescription("enum", isSynchronized: true));
      VectorVal = config.Bind("RealSS", "VectorVal", Vector3.one, ConfigHelpers.CreateConfigDescription("vec3", isSynchronized: true));
      ColorVal = config.Bind("RealSS", "ColorVal", Color.red, ConfigHelpers.CreateConfigDescription("color", isSynchronized: true));
      ClientOnlyVal = config.Bind("RealSS", "ClientOnlyVal", false, ConfigHelpers.CreateConfigDescription("client", isSynchronized: false));
    }
  }

  [Test]
  public void ServerSync_RealAddConfigEntry_AndSettingChanged_SucceedsForAllSupportedTypes()
  {
    var cfg = CreateTempConfig("real_serversync.cfg");
    cfg.SaveOnConfigSet = false;
    var sync = ServerSyncTestHelper.CreateHeadlessConfigSync("RealServerSyncTest");

    try
    {
      RealServerSyncTypesConfig.BindConfig(cfg, sync);

      var registered = ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Has.Count.EqualTo(7));
      Assert.That(registered, Does.Not.Contain(RealServerSyncTypesConfig.ClientOnlyVal));

      // Mutating values fires BepInEx SettingChanged + ServerSync's registered callback.
      // With ServerSync v1.20 (ZRoutedRpc.Everybody fixed), SettingChanged must not throw.
      Assert.DoesNotThrow(() =>
      {
        RealServerSyncTypesConfig.BoolVal!.Value = false;
        RealServerSyncTypesConfig.IntVal!.Value = 99;
        RealServerSyncTypesConfig.FloatVal!.Value = 7.25f;
        RealServerSyncTypesConfig.StringVal!.Value = "updated";
        RealServerSyncTypesConfig.EnumVal!.Value = DayOfWeek.Friday;
        RealServerSyncTypesConfig.VectorVal!.Value = new Vector3(1f, 2f, 3f);
        RealServerSyncTypesConfig.ColorVal!.Value = Color.blue;
      });
    }
    finally
    {
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  private sealed class FieldAdminWrapper
  {
    public sealed class ConfigurationManagerAttributes
    {
      public bool IsAdminOnly = true;
    }
  }

  private sealed class UtilMetaSyncConfig : BepInExBaseConfig<UtilMetaSyncConfig>
  {
    public static ConfigEntry<int>? SyncedUtilEntry;
    public static ConfigEntry<int>? ClientUtilEntry;

    public override void OnBindConfig(ConfigFile config)
    {
      var sec = "UtilSync_" + Guid.NewGuid().ToString("N");
      SyncedUtilEntry = config.BindUnique(sec, "SyncedUtil", 1, "desc",
        new BepInExConfigUtils.BepInExConfigSettings { Synchronize = true, IsAdmin = true });
      ClientUtilEntry = config.BindUnique(sec, "ClientUtil", 2, "desc",
        new BepInExConfigUtils.BepInExConfigSettings { Synchronize = false, IsAdmin = false });
    }
  }

  [Test]
  public void ConfigHelpers_FindConfigurationManagerAttributesType_SkipsServerSyncAndHandlesEmptyAssemblies()
  {
    var findMethod = typeof(ConfigHelpers).GetMethod(
      "FindConfigurationManagerAttributesType",
      BindingFlags.Static | BindingFlags.NonPublic,
      null,
      new[] { typeof(string[]), typeof(Assembly[]) },
      null)!;
    var buildMethod = typeof(ConfigHelpers).GetMethod(
      "BuildConfigurationManagerAttributes",
      BindingFlags.Static | BindingFlags.NonPublic)!;

    // Candidate miss + ServerSync assembly only -> must skip ServerSync.ConfigurationManagerAttributes and return null.
    var skippedServerSync = findMethod.Invoke(null, new object[]
    {
      new[] { "NonExistent.Type, NonExistentAssembly" },
      new[] { typeof(ConfigSync).Assembly }
    });
    Assert.That(skippedServerSync, Is.Null);

    // Fallback scan finds test assembly's ConfigurationManagerAttributes when Jotunn/CM candidates miss.
    var fallbackFound = (Type?)findMethod.Invoke(null, new object[]
    {
      Array.Empty<string>(),
      new[] { typeof(ConfigSync).Assembly, typeof(SharedConfigAndSyncTests).Assembly }
    });
    Assert.That(fallbackFound, Is.EqualTo(typeof(ConfigurationManagerAttributes)));

    // Null assemblies & null cmAttrType return null safely.
    Assert.That(findMethod.Invoke(null, new object?[] { null, null }), Is.Null);
    Assert.That(buildMethod.Invoke(null, new object?[] { null, new ConfigHelpers.UiMetaTag() }), Is.Null);
  }

  [Test]
  public void ServerSyncConfigSyncUtil_RespectsBepInExUtilsMetaAndFieldBasedIsAdminOnly()
  {
    var cfg = CreateTempConfig("util_meta_sync.cfg");
    var sync = ServerSyncTestHelper.CreateHeadlessConfigSync("UtilMetaSync");

    try
    {
      UtilMetaSyncConfig.BindConfig(cfg, sync);

      var registered = ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Has.Count.EqualTo(1));
      Assert.That(registered[0], Is.SameAs(UtilMetaSyncConfig.SyncedUtilEntry));

      // Verify DisableJotunnAdminSyncTag also clears field-based IsAdminOnly on ConfigurationManagerAttributes.
      var disableMethod = typeof(ServerSyncConfigSyncUtil).GetMethod(
        "DisableJotunnAdminSyncTag",
        BindingFlags.Static | BindingFlags.NonPublic)!;
      var fieldAttr = new FieldAdminWrapper.ConfigurationManagerAttributes { IsAdminOnly = true };
      var entryWithField = cfg.Bind("FieldSec", "FieldKey", 1,
        new ConfigDescription("desc", null, fieldAttr));
      disableMethod.Invoke(null, new object[] { entryWithField });
      Assert.That(fieldAttr.IsAdminOnly, Is.False);
    }
    finally
    {
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  private sealed class PropertyBasedSyncConfig : BepInExBaseConfig<PropertyBasedSyncConfig>
  {
    public static ConfigEntry<int> SyncedProperty { get; private set; } = null!;
    public static ConfigEntry<bool> ClientOnlyProperty { get; private set; } = null!;
    public static ConfigEntry<int> DuplicateProperty { get; private set; } = null!;
    public static string NonConfigProperty { get; private set; } = "ignored";
    public static ConfigEntry<int> WriteOnlyProperty
    {
      set { }
    }

    public override void OnBindConfig(ConfigFile config)
    {
      var sec = "PropSync_" + Guid.NewGuid().ToString("N");
      SyncedProperty = config.Bind(sec, "SyncedProp", 1,
        ConfigHelpers.CreateConfigDescription("synced prop", isSynchronized: true));
      ClientOnlyProperty = config.Bind(sec, "ClientProp", true,
        ConfigHelpers.CreateConfigDescription("client prop", isSynchronized: false));
      DuplicateProperty = SyncedProperty;
    }
  }

  [Test]
  public void ServerSyncConfigSyncUtil_RegisterAllConfigEntries_RegistersStaticProperties()
  {
    var cfg = CreateTempConfig("prop_sync.cfg");
    var sync = ServerSyncTestHelper.CreateHeadlessConfigSync("PropSyncTest");

    try
    {
      PropertyBasedSyncConfig.BindConfig(cfg, sync);

      var registered = ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Has.Count.EqualTo(1));
      Assert.That(registered[0], Is.SameAs(PropertyBasedSyncConfig.SyncedProperty));
      Assert.That(registered, Does.Not.Contain(PropertyBasedSyncConfig.ClientOnlyProperty));

      // ServerSync-managed property must have Jotunn IsAdminOnly cleared.
      var cmAttr = PropertyBasedSyncConfig.SyncedProperty.Description.Tags
        .OfType<global::ConfigurationManagerAttributes>().Single();
      Assert.That(cmAttr.IsAdminOnly, Is.False);
    }
    finally
    {
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  private sealed class DictionaryBasedSyncConfig : BepInExBaseConfig<DictionaryBasedSyncConfig>
  {
    public static Dictionary<string, ConfigEntry<string>> Requirements { get; } = new();
    public static Dictionary<string, ConfigEntry<bool>> Toggles { get; } = new();
    public static Dictionary<string, object> Mixed { get; } = new();

    public override void OnBindConfig(ConfigFile config)
    {
      Requirements.Clear();
      Toggles.Clear();
      Mixed.Clear();
      var sec = "DictSync_" + Guid.NewGuid().ToString("N");
      Requirements["ItemA"] = config.Bind(sec, "ItemA", "Wood,1",
        ConfigHelpers.CreateConfigDescription("req", isSynchronized: true));
      Requirements["ClientOnly"] = config.Bind(sec, "ClientOnly", "Stone,1",
        ConfigHelpers.CreateConfigDescription("client", isSynchronized: false));
      Toggles["ItemA"] = config.Bind(sec, "ItemAEnabled", true,
        ConfigHelpers.CreateConfigDescription("toggle", isSynchronized: true));
      Mixed["NotConfig"] = "ignored";
    }
  }

  [Test]
  public void ServerSyncConfigSyncUtil_RegisterAllConfigEntries_RegistersDictionaryEntries()
  {
    var cfg = CreateTempConfig("dict_sync.cfg");
    var sync = ServerSyncTestHelper.CreateHeadlessConfigSync("DictSyncTest");

    try
    {
      DictionaryBasedSyncConfig.BindConfig(cfg, sync);

      var registered = ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Has.Count.EqualTo(2));
      Assert.That(registered, Contains.Item(DictionaryBasedSyncConfig.Requirements["ItemA"]));
      Assert.That(registered, Contains.Item(DictionaryBasedSyncConfig.Toggles["ItemA"]));
      Assert.That(registered, Does.Not.Contain(DictionaryBasedSyncConfig.Requirements["ClientOnly"]));
    }
    finally
    {
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }

  private struct ArrayBackedStruct
  {
    public int[] Values;
  }

  private sealed class UnsupportedTypeSyncConfig : BepInExBaseConfig<UnsupportedTypeSyncConfig>
  {
    public static ConfigEntry<KeyboardShortcut>? Shortcut;
    public static ConfigEntry<ArrayBackedStruct>? ArrayStruct;
    public static ConfigEntry<Vector3>? VectorValue;
    public static ConfigEntry<string>? StringValue;

    public override void OnBindConfig(ConfigFile config)
    {
      var sec = "UnsupportedSync_" + Guid.NewGuid().ToString("N");
      Shortcut = config.Bind(sec, "Shortcut", new KeyboardShortcut(KeyCode.E, KeyCode.LeftShift),
        ConfigHelpers.CreateConfigDescription("shortcut", isSynchronized: true));
      ArrayStruct = config.Bind(sec, "ArrayStruct", new ArrayBackedStruct { Values = Array.Empty<int>() },
        ConfigHelpers.CreateConfigDescription("array struct", isSynchronized: true));
      VectorValue = config.Bind(sec, "VectorValue", Vector3.one,
        ConfigHelpers.CreateConfigDescription("vec3", isSynchronized: true));
      StringValue = config.Bind(sec, "StringValue", "ok",
        ConfigHelpers.CreateConfigDescription("str", isSynchronized: true));
    }
  }

  [Test]
  public void ServerSyncConfigSyncUtil_SkipsKeyboardShortcutAndArrayBackedStructs()
  {
    var cfg = CreateTempConfig("unsupported_sync.cfg");
    cfg.SaveOnConfigSet = false;
    var sync = ServerSyncTestHelper.CreateHeadlessConfigSync("UnsupportedSyncTest");
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    if (!TomlTypeConverter.CanConvert(typeof(ArrayBackedStruct)))
    {
      TomlTypeConverter.AddConverter(typeof(ArrayBackedStruct), new TypeConverter
      {
        ConvertToObject = (str, _) => new ArrayBackedStruct { Values = Array.Empty<int>() },
        ConvertToString = (_, _) => string.Empty
      });
    }

    try
    {
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(KeyboardShortcut)), Is.False);
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(ArrayBackedStruct)), Is.False);
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(KeyCode[])), Is.False);
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(Vector3)), Is.True);
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(string)), Is.True);
      Assert.That(ServerSyncConfigSyncUtil.IsServerSyncSupportedType(typeof(int)), Is.True);

      UnsupportedTypeSyncConfig.BindConfig(cfg, sync);

      var registered = ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Has.Count.EqualTo(2));
      Assert.That(registered, Contains.Item(UnsupportedTypeSyncConfig.VectorValue));
      Assert.That(registered, Contains.Item(UnsupportedTypeSyncConfig.StringValue));
      Assert.That(registered, Does.Not.Contain(UnsupportedTypeSyncConfig.Shortcut));
      Assert.That(registered, Does.Not.Contain(UnsupportedTypeSyncConfig.ArrayStruct));
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Level == LogLevel.Error && l.Message.Contains("KeyboardShortcut")));
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Level == LogLevel.Error && l.Message.Contains("ArrayBackedStruct")));
    }
    finally
    {
      LoggerProvider.ResetForTesting();
      ServerSyncConfigSyncUtil.ResetForTesting();
    }
  }
}
