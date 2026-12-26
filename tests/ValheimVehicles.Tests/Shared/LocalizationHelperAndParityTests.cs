using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Prefabs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class LocalizationHelperAndParityTests
{
  private static string FindRepoRoot()
  {
    var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir.FullName, "ValheimMods.sln")))
      {
        return dir.FullName;
      }

      dir = dir.Parent;
    }

    Assert.Fail("Could not locate ValheimMods.sln.");
    return string.Empty;
  }

  private static class SampleTranslations
  {
    public const string ConstIgnore = "";
    public static string? Valid = "OK";
    public static string? Missing = null;
    public static string? Empty = "";
  }

  private sealed class FakeResourceAssembly : Assembly
  {
    private readonly string[] _names;
    private readonly Dictionary<string, byte[]> _streams;

    public FakeResourceAssembly(Dictionary<string, byte[]> resources)
    {
      _streams = resources;
      _names = resources.Keys.ToArray();
    }

    public override string[] GetManifestResourceNames() => _names;

    public override Stream? GetManifestResourceStream(string name)
    {
      return _streams.TryGetValue(name, out var data) ? new MemoryStream(data) : null;
    }
  }

  [SetUp]
  public void SetUp()
  {
    LocalizationHelper.Reset();
    AssetBundleRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    LocalizationHelper.Reset();
    AssetBundleRegistry.Reset();
  }

  [Test]
  public void LocalizationHelper_CoversGuardsFallbacksCallbacksAndRegistry()
  {
    Assert.That(LocalizationHelper.CanRunLocalization(), Is.False);
    Assert.That(LocalizationHelper.SafeLocalize("", "fb"), Is.EqualTo("fb"));
    Assert.That(LocalizationHelper.SafeLocalize("$missing", "fb"), Is.EqualTo("fb"));

    LocalizationHelper.CanRunLocalizationOverride = () => true;
    Assert.That(LocalizationHelper.CanRunLocalization(), Is.True);
    LocalizationHelper.CanRunLocalizationOverride = null;

    LocalizationHelper.LocalizeDelegate = k =>
      k == "$ok" ? "Localized"
      : k == "$empty" ? ""
      : k == "$throw" ? throw new InvalidOperationException("boom")
      : k == "$bracket" ? "[bracket]"
      : k;
    Assert.That(LocalizationHelper.CanRunLocalization(), Is.True);

    LocalizationHelper.SelectedLanguageProvider = () => "";
    Assert.That(LocalizationHelper.CanRunLocalization(), Is.False);
    LocalizationHelper.SelectedLanguageProvider = () => "English";
    Assert.That(LocalizationHelper.CanRunLocalization(), Is.True);

    Assert.That(LocalizationHelper.SafeLocalize("$ok", "fb"), Is.EqualTo("Localized"));
    Assert.That(LocalizationHelper.SafeLocalize("$empty", "fb"), Is.EqualTo("fb"));
    Assert.That(LocalizationHelper.SafeLocalize("$throw", "fb"), Is.EqualTo("fb"));
    Assert.That(LocalizationHelper.SafeLocalize("$bracket", "fb"), Is.EqualTo("fb"));
    Assert.That(LocalizationHelper.SafeLocalize("$echo", "fb"), Is.EqualTo("fb"));
    Assert.That(LocalizationHelper.SafeLocalize("$echo", ""), Is.EqualTo("$echo"));

    var calls = 0;
    LocalizationHelper.RegisterLanguageChangedCallback("", () => calls++);
    LocalizationHelper.RegisterLanguageChangedCallback("owner", () => calls++);
    LocalizationHelper.RegisterLanguageChangedCallback("boom", () => throw new InvalidOperationException("cb"));
    LocalizationHelper.NotifyLanguageChanged("German");
    Assert.That(LocalizationHelper.CurrentLanguage, Is.EqualTo("German"));
    Assert.That(calls, Is.EqualTo(1));

    LocalizationHelper.UnregisterLanguageChangedCallback("");
    LocalizationHelper.UnregisterLanguageChangedCallback("owner");
    LocalizationHelper.NotifyLanguageChanged("French");
    Assert.That(calls, Is.EqualTo(1));

    LocalizationHelper.RegisterModuleTranslationSource("", "dir");
    LocalizationHelper.RegisterModuleTranslationSource("mod.a", "path/a");
    Assert.That(LocalizationHelper.GetModuleTranslationSources()["mod.a"], Is.EqualTo("path/a"));
    LocalizationHelper.ClearModuleTranslationSources();
    Assert.That(LocalizationHelper.GetModuleTranslationSources(), Is.Empty);

    Assert.That(LocalizationHelper.ResolveTranslationsDirectory(null), Is.Null);
    Assert.That(LocalizationHelper.ResolveTranslationsDirectory("   "), Is.Null);
    var resolved = LocalizationHelper.ResolveTranslationsDirectory(Path.Combine("plugins", "MyMod", "MyMod.dll"));
    Assert.That(resolved, Is.EqualTo(Path.Combine("plugins", "MyMod", "Assets", "Translations")));

    var invalid = LocalizationHelper.ValidateTranslationClass(typeof(SampleTranslations));
    Assert.That(invalid, Is.EquivalentTo(new[] { "Missing", "Empty" }));
    Assert.That(LocalizationHelper.ValidateTranslationClass(null!), Is.Empty);
  }

  [Test]
  public void AssetBundleRegistry_CoversEmbeddedLoadingManifestExclusionCachingAndErrors()
  {
    Assert.That(AssetBundleRegistry.LoadOptionalBundleFromResources("", typeof(AssetBundleRegistry).Assembly), Is.Null);
    Assert.That(AssetBundleRegistry.LoadOptionalBundleFromResources("valheim-vehicles-test", null), Is.Null);
    Assert.That(AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle("", typeof(AssetBundleRegistry).Assembly), Is.Null);

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    // Mark fake UnityEngine.Object alive via non-zero m_CachedPtr for Unity fake-null != checks.
    typeof(UnityEngine.Object)
      .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(fakeBundle, new IntPtr(1));
    var asm = new FakeResourceAssembly(new Dictionary<string, byte[]>
    {
      ["MyMod.valheim-vehicles-test.manifest"] = new byte[] { 1, 2 },
      ["MyMod.valheim-vehicles-test"] = new byte[] { 3, 4, 5 },
    });

    // Should ignore .manifest and load the binary bundle resource.
    var loaded = AssetBundleRegistry.LoadOptionalBundleFromResources(
      "valheim-vehicles-test",
      asm,
      s =>
      {
        Assert.That(s.Length, Is.EqualTo(3));
        return fakeBundle;
      });
    Assert.That(loaded, Is.SameAs(fakeBundle));

    // Missing resource returns null.
    Assert.That(AssetBundleRegistry.LoadOptionalBundleFromResources("missing-bundle", asm, _ => fakeBundle), Is.Null);

    // Stream loader returning null disposes cleanly and returns null.
    Assert.That(AssetBundleRegistry.LoadOptionalBundleFromResources("valheim-vehicles-test", asm, _ => null), Is.Null);

    // Stream loader throwing propagates cleanly and disposes stream.
    Assert.Throws<InvalidOperationException>(() =>
      AssetBundleRegistry.LoadOptionalBundleFromResources(
        "valheim-vehicles-test",
        asm,
        _ => throw new InvalidOperationException("load failed")));

    // TryLoadAndRegisterEmbeddedBundle registers on first call and caches on second.
    var loaderCalls = 0;
    var first = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-test",
      asm,
      _ =>
      {
        loaderCalls++;
        return fakeBundle;
      });
    var second = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-test",
      asm,
      _ =>
      {
        loaderCalls++;
        return null;
      });
    Assert.Multiple(() =>
    {
      Assert.That(first, Is.SameAs(fakeBundle));
      Assert.That(second, Is.SameAs(fakeBundle));
      Assert.That(loaderCalls, Is.EqualTo(1));
      Assert.That(AssetBundleRegistry.TryGetBundle("valheim-vehicles-test", out var got), Is.True);
      Assert.That(got, Is.SameAs(fakeBundle));
    });

    AssetBundleRegistry.Reset();
    Assert.That(AssetBundleRegistry.TryGetBundle("valheim-vehicles-test", out _), Is.False);
  }

  [Test]
  public void PerModTranslations_AllNineModsAndSevenLanguagesPartitionedWithoutOverlap()
  {
    var root = FindRepoRoot();
    var modSpecs = new[]
    {
      (Name: "VehicleCore", Rel: "src/VehicleCore/Assets/Translations", File: "vehiclecore.json", VehicleFamily: true),
      (Name: "PowerSystem", Rel: "src/PowerSystem/Assets/Translations", File: "powersystem.json", VehicleFamily: false),
      (Name: "ValheimRAFT", Rel: "src/ValheimRAFT/Assets/Translations", File: "valheimraft.json", VehicleFamily: true),
      (Name: "VehicleLand", Rel: "src/VehicleLand/Assets/Translations", File: "vehicleland.json", VehicleFamily: true),
      (Name: "Cannons", Rel: "src/Cannons/Assets/Translations", File: "cannons.json", VehicleFamily: true),
      (Name: "VehicleRails", Rel: "src/VehicleRails/Assets/Translations", File: "vehiclerails.json", VehicleFamily: true),
      (Name: "VehicleLogistics", Rel: "src/VehicleLogistics/Assets/Translations", File: "vehiclelogistics.json", VehicleFamily: true),
      (Name: "VehicleTools", Rel: "src/VehicleTools/Assets/Translations", File: "vehicletools.json", VehicleFamily: true),
      (Name: "VehicleUnderwater", Rel: "src/VehicleUnderwater/Assets/Translations", File: "vehicleunderwater.json", VehicleFamily: true),
    };
    var targetLanguages = new[] { "Chinese", "French", "German", "Russian", "Spanish", "Ukrainian" };

    var allKeys = new HashSet<string>(StringComparer.Ordinal);
    var familySeen = new Dictionary<string, string>(StringComparer.Ordinal);
    var englishByMod = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

    foreach (var spec in modSpecs)
    {
      var enPath = Path.Combine(root, spec.Rel.Replace('/', Path.DirectorySeparatorChar), "English", spec.File);
      Assert.That(File.Exists(enPath), Is.True, $"Missing English translation JSON: {enPath}");
      var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(enPath))!;
      Assert.That(dict.Count, Is.GreaterThan(0), $"Empty English translation JSON: {enPath}");
      englishByMod[spec.Name] = dict;

      foreach (var k in dict.Keys)
      {
        allKeys.Add(k);
        if (spec.VehicleFamily)
        {
          Assert.That(
            familySeen.TryGetValue(k, out var existingOwner),
            Is.False,
            $"Duplicate English key '{k}' in VehicleCore-family mods: '{existingOwner}' and '{spec.Name}'");
          familySeen[k] = spec.Name;
        }
      }

      // Verify all 6 non-English languages exist and have zero extra/orphaned keys.
      foreach (var lang in targetLanguages)
      {
        var langPath = Path.Combine(root, spec.Rel.Replace('/', Path.DirectorySeparatorChar), lang, spec.File);
        Assert.That(File.Exists(langPath), Is.True, $"Missing {lang} translation JSON for {spec.Name}: {langPath}");
        var langDict = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(langPath))!;
        foreach (var lk in langDict.Keys)
        {
          Assert.That(dict.ContainsKey(lk), Is.True, $"Orphaned {lang} key '{lk}' in {spec.Name}/{spec.File}");
        }
      }
    }

    Assert.Multiple(() =>
    {
      Assert.That(allKeys.Count, Is.GreaterThanOrEqualTo(1119));
      Assert.That(englishByMod["ValheimRAFT"].Count, Is.LessThan(200), "ValheimRAFT English JSON must be pruned to raft-only keys.");
    });

    // Verify all PowerLocalization keys exist in standalone powersystem.json.
    var powerDict = englishByMod["PowerSystem"];
    var powerLocSource = File.ReadAllText(Path.Combine(root, "src", "ModUtils", "Zolantris.ModUtils.Power", "PowerLocalization.cs"));
    var referencedPowerKeys = Regex.Matches(powerLocSource, @"\$(valheim_vehicles_[a-z0-9_]+)")
      .Select(m => m.Groups[1].Value)
      .Distinct(StringComparer.Ordinal)
      .ToList();
    Assert.That(referencedPowerKeys.Count, Is.GreaterThanOrEqualTo(50));
    foreach (var key in referencedPowerKeys)
    {
      Assert.That(powerDict.ContainsKey(key), Is.True, $"PowerLocalization key missing in powersystem.json: {key}");
    }
  }

  [Test]
  public void AllSatelliteTranslationClasses_InitializeAndPassValidation()
  {
    LocalizationHelper.LocalizeDelegate = key => key switch
    {
      "$valheim_vehicles_cannon_control_center" => "Cannon Center",
      "$valheim_vehicles_water_vehicle" => "Ship",
      _ => string.Empty
    };

    global::Cannons.Integrations.CannonTranslations.Initialize("path/cannons");
    global::ValheimRAFT.Integrations.RaftTranslations.Initialize("path/raft");
    global::VehicleLand.Integrations.LandTranslations.Initialize("path/land");
    global::VehicleRails.Integrations.RailTranslations.Initialize("path/rails");
    global::VehicleTools.Integrations.ToolsTranslations.Initialize("path/tools");
    global::VehicleUnderwater.Integrations.UnderwaterTranslations.Initialize("path/underwater");
    global::PowerSystem.Integrations.PowerTranslations.Initialize("path/power");

    var types = new[]
    {
      typeof(global::Cannons.Integrations.CannonTranslations),
      typeof(global::ValheimRAFT.Integrations.RaftTranslations),
      typeof(global::VehicleLand.Integrations.LandTranslations),
      typeof(global::VehicleRails.Integrations.RailTranslations),
      typeof(global::VehicleTools.Integrations.ToolsTranslations),
      typeof(global::VehicleUnderwater.Integrations.UnderwaterTranslations),
      typeof(global::PowerSystem.Integrations.PowerTranslations),
    };

    Assert.Multiple(() =>
    {
      Assert.That(global::Cannons.Integrations.CannonTranslations.CannonControlTitle, Is.EqualTo("Cannon Center"));
      Assert.That(global::ValheimRAFT.Integrations.RaftTranslations.WaterVehicleName, Is.EqualTo("Ship"));
      foreach (var type in types)
      {
        Assert.That(
          LocalizationHelper.ValidateTranslationClass(type),
          Is.Empty,
          $"Translation class '{type.Name}' has null or empty public static string fields.");
      }
      Assert.That(LocalizationHelper.GetModuleTranslationSources().Count, Is.EqualTo(7));
    });
  }
}
