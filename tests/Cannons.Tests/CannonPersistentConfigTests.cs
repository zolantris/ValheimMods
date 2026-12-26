using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonPersistentConfigTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannonpersistentconfig";

  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private LogLevel _previousActiveLogLevel;
  private LogLevel _previousGlobalLogLevel;
  private static readonly System.Reflection.FieldInfo GlobalLogLevelField =
    AccessTools.Field(typeof(LoggerProvider), "GlobalLogLevel")!;
  private readonly List<(LogLevel Level, string Message)> _logged = new();

  [SetUp]
  public void SetUp()
  {
    _previousLogSink = LoggerProvider.FallbackLogSink;
    _previousActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _previousGlobalLogLevel = (LogLevel)(GlobalLogLevelField.GetValue(null) ?? LogLevel.All);
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    GlobalLogLevelField.SetValue(null, LogLevel.All);
    _logged.Clear();
    LoggerProvider.FallbackLogSink = (lvl, msg) => _logged.Add((lvl, msg));

    _harmony = new Harmony(HarmonyId);
    var inc = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
    if (inc != null)
    {
      _harmony.Patch(inc, prefix: new HarmonyMethod(typeof(CannonPersistentConfigTests), nameof(SkipMethod)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(HarmonyId);
    LoggerProvider.ActiveLogLevel = _previousActiveLogLevel;
    GlobalLogLevelField.SetValue(null, _previousGlobalLogLevel);
    LoggerProvider.FallbackLogSink = _previousLogSink;
  }

  private static uint _nextZdoId = 1u;
  private static ZDO CreateZdo() => new() { m_uid = new ZDOID(9001L, _nextZdoId++) };

  private static bool SkipMethod() => false;

  [Test]
  public void GetStableHashCode_IsDeterministicAndDiffersForDifferentConfigs()
  {
    var a = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Auto,
      AmmoVariant = CannonballVariant.Explosive
    };
    var b = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Auto,
      AmmoVariant = CannonballVariant.Explosive
    };
    var c = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Solid
    };

    Assert.That(a.GetStableHashCode(), Is.EqualTo(b.GetStableHashCode()));
    Assert.That(a.GetStableHashCode(), Is.Not.EqualTo(c.GetStableHashCode()));
  }

  [Test]
  public void Serialize_AndDeserialize_RoundTripFieldsAndResetPackagePosition()
  {
    var source = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };
    var pkg = new ZPackage();

    source.Serialize(pkg);
    Assert.That(pkg.GetPos(), Is.EqualTo(0));

    // Move cursor to end to verify Deserialize resets position before reading
    pkg.SetPos(pkg.Size());
    var restored = new CannonPersistentConfig().Deserialize(pkg);

    Assert.That(restored.CannonFiringMode, Is.EqualTo(CannonFiringMode.Manual));
    Assert.That(restored.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
  }

  [Test]
  public void Serialize_LogsErrorAndReturns_WhenPackageIsNull()
  {
    var cfg = new CannonPersistentConfig();
    Assert.DoesNotThrow(() => cfg.Serialize(null!));
    Assert.That(_logged.Exists(l => l.Level == LogLevel.Error), Is.True);
  }

  [Test]
  public void SaveAll_AndSaveWithNullOrEmptyFilterKeys_PersistAllFields()
  {
    var cfg = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };

    var zdo1 = CreateZdo();
    cfg.Save(zdo1, cfg, null);
    Assert.That((CannonballVariant)zdo1.GetInt(CannonPersistentConfig.Key_AmmoVariant), Is.EqualTo(CannonballVariant.Explosive));
    Assert.That((CannonFiringMode)zdo1.GetInt(CannonPersistentConfig.Key_CannonFiringMode), Is.EqualTo(CannonFiringMode.Manual));

    var zdo2 = CreateZdo();
    cfg.Save(zdo2, cfg, Array.Empty<string>());
    Assert.That((CannonballVariant)zdo2.GetInt(CannonPersistentConfig.Key_AmmoVariant), Is.EqualTo(CannonballVariant.Explosive));
    Assert.That((CannonFiringMode)zdo2.GetInt(CannonPersistentConfig.Key_CannonFiringMode), Is.EqualTo(CannonFiringMode.Manual));
  }

  [Test]
  public void Save_WithFilterKeys_OnlyWritesRequestedKeys_AndIgnoresUnknownKey()
  {
    var cfg = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };

    var zdoAmmoOnly = CreateZdo();
    cfg.Save(zdoAmmoOnly, cfg, new[] { CannonPersistentConfig.Key_AmmoVariant, "unknown_key" });
    Assert.That((CannonballVariant)zdoAmmoOnly.GetInt(CannonPersistentConfig.Key_AmmoVariant, -1), Is.EqualTo(CannonballVariant.Explosive));
    Assert.That(zdoAmmoOnly.GetInt(CannonPersistentConfig.Key_CannonFiringMode, -1), Is.EqualTo(-1));

    var zdoModeOnly = CreateZdo();
    cfg.Save(zdoModeOnly, cfg, new[] { CannonPersistentConfig.Key_CannonFiringMode });
    Assert.That((CannonFiringMode)zdoModeOnly.GetInt(CannonPersistentConfig.Key_CannonFiringMode, -1), Is.EqualTo(CannonFiringMode.Manual));
    Assert.That(zdoModeOnly.GetInt(CannonPersistentConfig.Key_AmmoVariant, -1), Is.EqualTo(-1));
  }

  [Test]
  public void LoadAll_AndLoadWithNullOrEmptyFilterKeys_UseZdoValuesOrComponentDefaults()
  {
    var component = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };

    // Missing ZDO values fall back to component defaults
    var emptyZdo = CreateZdo();
    var fromEmpty = new CannonPersistentConfig().Load(emptyZdo, component, null);
    Assert.That(fromEmpty.CannonFiringMode, Is.EqualTo(CannonFiringMode.Manual));
    Assert.That(fromEmpty.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));

    // Present ZDO values override component defaults
    var populatedZdo = CreateZdo();
    populatedZdo.Set(CannonPersistentConfig.Key_CannonFiringMode, (int)CannonFiringMode.Auto);
    populatedZdo.Set(CannonPersistentConfig.Key_AmmoVariant, (int)CannonballVariant.Solid);

    var fromPopulated = new CannonPersistentConfig().Load(populatedZdo, component, Array.Empty<string>());
    Assert.That(fromPopulated.CannonFiringMode, Is.EqualTo(CannonFiringMode.Auto));
    Assert.That(fromPopulated.AmmoVariant, Is.EqualTo(CannonballVariant.Solid));
  }

  [Test]
  public void LoadByKeys_AndLoadByKey_UpdateOnlyFilteredKeys_AndIgnoreUnknownKey()
  {
    var component = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };

    var zdo = CreateZdo();
    zdo.Set(CannonPersistentConfig.Key_CannonFiringMode, (int)CannonFiringMode.Auto);
    zdo.Set(CannonPersistentConfig.Key_AmmoVariant, (int)CannonballVariant.Solid);

    var ammoOnly = new CannonPersistentConfig().Load(zdo, component, new[] { CannonPersistentConfig.Key_AmmoVariant, "unknown_key" });
    Assert.That(ammoOnly.AmmoVariant, Is.EqualTo(CannonballVariant.Solid));
    Assert.That(ammoOnly.CannonFiringMode, Is.EqualTo(CannonFiringMode.Manual));

    var modeOnly = new CannonPersistentConfig().LoadByKeys(zdo, component, new[] { CannonPersistentConfig.Key_CannonFiringMode });
    Assert.That(modeOnly.CannonFiringMode, Is.EqualTo(CannonFiringMode.Auto));
    Assert.That(modeOnly.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
  }

  [Test]
  public void ApplyTo_AndApplyFrom_CopyAllConfigProperties()
  {
    var src = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Manual,
      AmmoVariant = CannonballVariant.Explosive
    };
    var dst = new CannonPersistentConfig();

    src.ApplyTo(dst);
    Assert.That(dst.CannonFiringMode, Is.EqualTo(CannonFiringMode.Manual));
    Assert.That(dst.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));

    var other = new CannonPersistentConfig
    {
      CannonFiringMode = CannonFiringMode.Auto,
      AmmoVariant = CannonballVariant.Solid
    };
    dst.ApplyFrom(other);
    Assert.That(dst.CannonFiringMode, Is.EqualTo(CannonFiringMode.Auto));
    Assert.That(dst.AmmoVariant, Is.EqualTo(CannonballVariant.Solid));
  }
}
