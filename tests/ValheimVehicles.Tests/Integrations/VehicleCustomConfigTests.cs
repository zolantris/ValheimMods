using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Enums;
using ValheimVehicles.Interfaces;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Integrations;

[TestFixture]
[NonParallelizable]
public class VehicleCustomConfigTests
{
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;
  private readonly List<ZDO> _createdZdos = new();

  private ConfigEntry<int>? _prevTreadWidth;
  private ConfigEntry<int>? _prevTreadLength;
  private ConfigEntry<float>? _prevTreadScaleX;
  private ConfigEntry<float>? _prevComOffset;
  private ConfigEntry<float>? _prevTreadVerticalOffset;
  private object? _prevZNet;
  private object? _prevIsServer;
  private object? _prevZdoMan;

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private static bool SkipPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _harmony = new Harmony($"test.vehiclecustomconfig.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZDOMan), "SetDirtySector"),
      prefix: new HarmonyMethod(typeof(VehicleCustomConfigTests), nameof(SkipPrefix)));

    _prevZNet = ZNetInstanceField?.GetValue(null);
    _prevIsServer = ZNetIsServerField != null && ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;
    _prevZdoMan = ZdoManInstanceField?.GetValue(null);

    var fakeZnet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetIsServerField?.SetValue(ZNetIsServerField.IsStatic ? null : fakeZnet, false);
    ZNetInstanceField?.SetValue(null, fakeZnet);

    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(fakeZdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(fakeZdoMan, 100L);
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(fakeZdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField?.SetValue(null, fakeZdoMan);

    _prevTreadWidth = PrefabConfig.VehicleLandMaxTreadWidth;
    _prevTreadLength = PrefabConfig.VehicleLandMaxTreadLength;
    _prevTreadScaleX = PrefabConfig.ExperimentalTreadScaleX;
    _prevComOffset = PhysicsConfig.VehicleCenterOfMassOffset;
    _prevTreadVerticalOffset = PhysicsConfig.VehicleLandTreadVerticalOffset;

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_customcfg_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    PrefabConfig.VehicleLandMaxTreadWidth = cfg.Bind("Prefab", "VehicleLandMaxTreadWidth", 18);
    PrefabConfig.VehicleLandMaxTreadLength = cfg.Bind("Prefab", "VehicleLandMaxTreadLength", 20);
    PrefabConfig.ExperimentalTreadScaleX = cfg.Bind("Prefab", "ExperimentalTreadScaleX", 2.5f);
    PhysicsConfig.VehicleCenterOfMassOffset = cfg.Bind("Physics", "VehicleCenterOfMassOffset", -0.5f);
    PhysicsConfig.VehicleLandTreadVerticalOffset = cfg.Bind("Physics", "VehicleLandTreadVerticalOffset", 1.25f);

    _createdZdos.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    PrefabConfig.VehicleLandMaxTreadWidth = _prevTreadWidth!;
    PrefabConfig.VehicleLandMaxTreadLength = _prevTreadLength!;
    PrefabConfig.ExperimentalTreadScaleX = _prevTreadScaleX!;
    PhysicsConfig.VehicleCenterOfMassOffset = _prevComOffset!;
    PhysicsConfig.VehicleLandTreadVerticalOffset = _prevTreadVerticalOffset!;

    ZdoManInstanceField?.SetValue(null, _prevZdoMan);
    if (ZNetIsServerField != null && ZNetIsServerField.IsStatic)
    {
      ZNetIsServerField.SetValue(null, _prevIsServer);
    }
    ZNetInstanceField?.SetValue(null, _prevZNet);

    _harmony.UnpatchAll(_harmony.Id);
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(42L, id);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private static VehicleCustomConfig CreateSampleConfig()
  {
    return new VehicleCustomConfig
    {
      Version = "7.1.2",
      TreadDistance = 9.5f,
      TreadLength = 24.25f,
      TreadHeight = 3.5f,
      TreadScaleX = 4.2f,
      HasCustomFloatationHeight = true,
      CustomFloatationHeight = -12.75f,
      CenterOfMassOffset = 1.8f,
      ForceDocked = true,
      DockZdoId = new ZDOID(777L, 888u),
      VehicleName = "SS Test Harness",
      BuildMode = VehicleBuildMode.Expandable
    };
  }

  [Test]
  public void Properties_EnforceClampingBoundsAndNullNormalization()
  {
    var cfg = new VehicleCustomConfig
    {
      Version = "1.2.3",
      TreadDistance = -100f,
      TreadLength = 0f,
      TreadHeight = -5f,
      TreadScaleX = -2f,
      HasCustomFloatationHeight = true,
      CustomFloatationHeight = -999f,
      CenterOfMassOffset = 4.5f,
      ForceDocked = true,
      DockZdoId = new ZDOID(11L, 22u),
      VehicleName = null!,
      BuildMode = VehicleBuildMode.Fixed
    };

    Assert.That(cfg.Version, Is.EqualTo("1.2.3"));
    Assert.That(cfg.TreadDistance, Is.EqualTo(-5f));
    Assert.That(cfg.TreadLength, Is.EqualTo(3f));
    Assert.That(cfg.TreadHeight, Is.EqualTo(0.1f));
    Assert.That(cfg.TreadScaleX, Is.EqualTo(1f));
    Assert.That(cfg.HasCustomFloatationHeight, Is.True);
    Assert.That(cfg.CustomFloatationHeight, Is.EqualTo(-50f));
    Assert.That(cfg.CenterOfMassOffset, Is.EqualTo(4.5f));
    Assert.That(cfg.ForceDocked, Is.True);
    Assert.That(cfg.DockZdoId, Is.EqualTo(new ZDOID(11L, 22u)));
    Assert.That(cfg.VehicleName, Is.EqualTo(string.Empty));
    Assert.That(cfg.BuildMode, Is.EqualTo(VehicleBuildMode.Fixed));

    cfg.TreadDistance = 99f;
    cfg.TreadLength = 99f;
    cfg.TreadHeight = 99f;
    cfg.TreadScaleX = 99f;
    cfg.CustomFloatationHeight = 99f;
    cfg.VehicleName = "Ironclad";

    Assert.That(cfg.TreadDistance, Is.EqualTo(20f));
    Assert.That(cfg.TreadLength, Is.EqualTo(50f));
    Assert.That(cfg.TreadHeight, Is.EqualTo(10f));
    Assert.That(cfg.TreadScaleX, Is.EqualTo(10f));
    Assert.That(cfg.CustomFloatationHeight, Is.EqualTo(50f));
    Assert.That(cfg.VehicleName, Is.EqualTo("Ironclad"));
  }

  [Test]
  public void GetStableHashCode_IsDeterministicAndChangesWithEachHashedField()
  {
    var a = CreateSampleConfig();
    var b = CreateSampleConfig();
    Assert.That(a.GetStableHashCode(), Is.EqualTo(b.GetStableHashCode()));

    var mutations = new Action<VehicleCustomConfig>[]
    {
      c => c.Version = "9.9.9",
      c => c.TreadDistance = 12f,
      c => c.TreadHeight = 5f,
      c => c.TreadScaleX = 6f,
      c => c.TreadLength = 30f,
      c => c.HasCustomFloatationHeight = false,
      c => c.CustomFloatationHeight = 5f,
      c => c.CenterOfMassOffset = -3f
    };

    var baseline = a.GetStableHashCode();
    foreach (var mutate in mutations)
    {
      var copy = CreateSampleConfig();
      mutate(copy);
      Assert.That(copy.GetStableHashCode(), Is.Not.EqualTo(baseline));
    }
  }

  [Test]
  public void SerializeAndDeserialize_RoundTripsAllFieldsAndResetsPackagePosition()
  {
    var original = CreateSampleConfig();
    var pkg = new ZPackage();

    original.Serialize(pkg);
    // Read cursor sits at end of package after Serialize; Deserialize must reset pos to 0.
    Assert.That(pkg.GetPos(), Is.GreaterThan(0));

    var restored = new VehicleCustomConfig().Deserialize(pkg);

    Assert.That(restored.Version, Is.EqualTo(original.Version));
    Assert.That(restored.CenterOfMassOffset, Is.EqualTo(original.CenterOfMassOffset));
    Assert.That(restored.CustomFloatationHeight, Is.EqualTo(original.CustomFloatationHeight));
    Assert.That(restored.HasCustomFloatationHeight, Is.EqualTo(original.HasCustomFloatationHeight));
    Assert.That(restored.TreadDistance, Is.EqualTo(original.TreadDistance));
    Assert.That(restored.TreadLength, Is.EqualTo(original.TreadLength));
    Assert.That(restored.TreadHeight, Is.EqualTo(original.TreadHeight));
    Assert.That(restored.TreadScaleX, Is.EqualTo(original.TreadScaleX));
    Assert.That(restored.ForceDocked, Is.EqualTo(original.ForceDocked));
    Assert.That(restored.DockZdoId, Is.EqualTo(original.DockZdoId));
    Assert.That(restored.VehicleName, Is.EqualTo(original.VehicleName));
    Assert.That(restored.BuildMode, Is.EqualTo(original.BuildMode));
  }

  [Test]
  public void SaveAndLoad_RoundTripsAllFieldsViaZdo()
  {
    var zdo = CreateZdo(1u);
    var original = CreateSampleConfig();
    original.BuildMode = VehicleBuildMode.Disabled;
    var defaults = new VehicleCustomConfig
    {
      Version = "0.0.1",
      VehicleName = "Default",
      BuildMode = VehicleBuildMode.Fixed
    };

    original.Save(zdo, original);
    var loaded = new VehicleCustomConfig().Load(zdo, defaults);

    Assert.That(loaded.Version, Is.EqualTo(original.Version));
    Assert.That(loaded.TreadDistance, Is.EqualTo(original.TreadDistance));
    Assert.That(loaded.TreadLength, Is.EqualTo(original.TreadLength));
    Assert.That(loaded.TreadHeight, Is.EqualTo(original.TreadHeight));
    Assert.That(loaded.TreadScaleX, Is.EqualTo(original.TreadScaleX));
    Assert.That(loaded.HasCustomFloatationHeight, Is.EqualTo(original.HasCustomFloatationHeight));
    Assert.That(loaded.CustomFloatationHeight, Is.EqualTo(original.CustomFloatationHeight));
    Assert.That(loaded.CenterOfMassOffset, Is.EqualTo(original.CenterOfMassOffset));
    Assert.That(loaded.ForceDocked, Is.EqualTo(original.ForceDocked));
    Assert.That(loaded.DockZdoId, Is.EqualTo(original.DockZdoId));
    Assert.That(loaded.VehicleName, Is.EqualTo(original.VehicleName));
    Assert.That(loaded.BuildMode, Is.EqualTo(VehicleBuildMode.Disabled));

    // Switching back from non-zero to Expandable (0) must overwrite the stored ZDO int and round-trip.
    original.BuildMode = VehicleBuildMode.Expandable;
    original.Save(zdo, original);
    var reloaded = new VehicleCustomConfig().Load(zdo, defaults);
    Assert.That(reloaded.BuildMode, Is.EqualTo(VehicleBuildMode.Expandable));
  }

  [Test]
  public void Load_WhenZdoIsEmpty_UsesComponentAndGlobalConfigDefaults()
  {
    var zdo = CreateZdo(2u);
    var defaults = new VehicleCustomConfig
    {
      TreadDistance = 7f,
      TreadLength = 15f,
      HasCustomFloatationHeight = true,
      CustomFloatationHeight = 8.5f,
      CenterOfMassOffset = -2.2f,
      ForceDocked = true,
      VehicleName = "FallbackShip",
      BuildMode = VehicleBuildMode.Fixed
    };

    var loaded = new VehicleCustomConfig().Load(zdo, defaults);

    Assert.That(loaded.Version, Is.EqualTo(ValheimRAFT_API.GetPluginVersion()));
    Assert.That(loaded.TreadDistance, Is.EqualTo(7f));
    Assert.That(loaded.TreadLength, Is.EqualTo(15f));
    Assert.That(loaded.TreadHeight, Is.EqualTo(PhysicsConfig.VehicleLandTreadVerticalOffset.Value));
    Assert.That(loaded.TreadScaleX, Is.EqualTo(PrefabConfig.ExperimentalTreadScaleX.Value));
    Assert.That(loaded.HasCustomFloatationHeight, Is.True);
    Assert.That(loaded.CustomFloatationHeight, Is.EqualTo(8.5f));
    Assert.That(loaded.CenterOfMassOffset, Is.EqualTo(-2.2f));
    Assert.That(loaded.ForceDocked, Is.True);
    Assert.That(loaded.DockZdoId, Is.EqualTo(ZDOID.None));
    Assert.That(loaded.VehicleName, Is.EqualTo("FallbackShip"));
    Assert.That(loaded.BuildMode, Is.EqualTo(VehicleBuildMode.Fixed));
  }

  [Test]
  public void ApplyFromAndApplyTo_CopyFieldsAndEnforceTargetClamping()
  {
    var source = new RawVehicleConfig
    {
      Version = "8.0.0",
      TreadDistance = -3f,
      TreadLength = 80f,
      TreadHeight = 12f,
      TreadScaleX = 15f,
      HasCustomFloatationHeight = true,
      CustomFloatationHeight = 100f,
      CenterOfMassOffset = -1.5f,
      ForceDocked = true,
      DockZdoId = new ZDOID(123L, 456u),
      VehicleName = "ClampedShip",
      BuildMode = VehicleBuildMode.Fixed
    };

    var cfg = new VehicleCustomConfig();
    cfg.ApplyFrom(source);

    Assert.That(cfg.Version, Is.EqualTo("8.0.0"));
    Assert.That(cfg.TreadDistance, Is.EqualTo(-3f));
    Assert.That(cfg.TreadLength, Is.EqualTo(50f));
    Assert.That(cfg.TreadHeight, Is.EqualTo(10f));
    Assert.That(cfg.TreadScaleX, Is.EqualTo(10f));
    Assert.That(cfg.CustomFloatationHeight, Is.EqualTo(50f));

    var target = new RawVehicleConfig();
    cfg.ApplyTo(target);

    Assert.That(target.Version, Is.EqualTo("8.0.0"));
    // ApplyTo clamps TreadDistance lower bound to 0.2f even though property setter allows -5f.
    Assert.That(target.TreadDistance, Is.EqualTo(0.2f));
    Assert.That(target.TreadLength, Is.EqualTo(50f));
    Assert.That(target.TreadHeight, Is.EqualTo(10f));
    Assert.That(target.TreadScaleX, Is.EqualTo(10f));
    Assert.That(target.HasCustomFloatationHeight, Is.True);
    Assert.That(target.CustomFloatationHeight, Is.EqualTo(50f));
    Assert.That(target.CenterOfMassOffset, Is.EqualTo(-1.5f));
    Assert.That(target.ForceDocked, Is.True);
    Assert.That(target.DockZdoId, Is.EqualTo(new ZDOID(123L, 456u)));
    Assert.That(target.VehicleName, Is.EqualTo("ClampedShip"));
    Assert.That(target.BuildMode, Is.EqualTo(VehicleBuildMode.Fixed));
  }

  private sealed class RawVehicleConfig : IVehicleConfig
  {
    public string Version { get; set; } = string.Empty;
    public float TreadDistance { get; set; }
    public float TreadLength { get; set; }
    public float TreadHeight { get; set; }
    public float TreadScaleX { get; set; }
    public bool HasCustomFloatationHeight { get; set; }
    public float CustomFloatationHeight { get; set; }
    public float CenterOfMassOffset { get; set; }
    public bool ForceDocked { get; set; }
    public ZDOID DockZdoId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public VehicleBuildMode BuildMode { get; set; }
  }
}
