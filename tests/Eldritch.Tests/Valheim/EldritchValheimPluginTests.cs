using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using Eldritch.Core.Nav;
using Eldritch.Valheim;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class EldritchValheimPluginTests
{
  private const string HarmonyId = "zolantris.eldritch.tests.plugin";

  private static readonly FieldInfo CreaturesEventField =
    AccessTools.Field(typeof(CreatureManager), nameof(CreatureManager.OnVanillaCreaturesAvailable))!;
  private static readonly FieldInfo PrefabsEventField =
    AccessTools.Field(typeof(PrefabManager), nameof(PrefabManager.OnVanillaPrefabsAvailable))!;
  private static readonly FieldInfo PathfindingShimField =
    AccessTools.Field(typeof(Eldritch.Core.Nav.Pathfinding), "_shim")!;

  private static int _registerCreaturesCalls;
  private static int _registerPrefabsCalls;
  private static int _patchApplyCalls;
  private static string? _lastHarmonyGuid;

  private EldritchValheimTestScope _scope = null!;
  private Delegate? _prevCreaturesEvent;
  private Delegate? _prevPrefabsEvent;
  private ManualLogSource? _logSource;

  [SetUp]
  public void SetUp()
  {
    _registerCreaturesCalls = 0;
    _registerPrefabsCalls = 0;
    _patchApplyCalls = 0;
    _lastHarmonyGuid = null;

    _scope = new EldritchValheimTestScope(HarmonyId);
    _scope.ClearXenoBoundKeys();

    _prevCreaturesEvent = CreaturesEventField.GetValue(null) as Delegate;
    _prevPrefabsEvent = PrefabsEventField.GetValue(null) as Delegate;
    CreaturesEventField.SetValue(null, null);
    PrefabsEventField.SetValue(null, null);

    _scope.Harmony.Patch(
      AccessTools.Method(typeof(PatchController), nameof(PatchController.Apply)),
      prefix: new HarmonyMethod(typeof(EldritchValheimPluginTests), nameof(CapturePatchApply)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(EldritchPrefabRegistry), nameof(EldritchPrefabRegistry.RegisterAllCreatures)),
      prefix: new HarmonyMethod(typeof(EldritchValheimPluginTests), nameof(CaptureRegisterCreatures)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(EldritchPrefabRegistry), nameof(EldritchPrefabRegistry.RegisterAllPrefabs)),
      prefix: new HarmonyMethod(typeof(EldritchValheimPluginTests), nameof(CaptureRegisterPrefabs)));
  }

  [TearDown]
  public void TearDown()
  {
    CreaturesEventField.SetValue(null, _prevCreaturesEvent);
    PrefabsEventField.SetValue(null, _prevPrefabsEvent);
    _logSource?.Dispose();
    _logSource = null;
    EldritchValheimTestScope.ResetPatchController();
    _scope.Dispose();
  }

  [Test]
  public void MetadataConstants_MatchExpectedPluginIdentity()
  {
    Assert.That(EldritchValheimPlugin.Author, Is.EqualTo("zolantris"));
    Assert.That(EldritchValheimPlugin.Version, Is.EqualTo("1.0.0"));
    Assert.That(EldritchValheimPlugin.ModName, Is.EqualTo("EldritchValheim"));
    Assert.That(EldritchValheimPlugin.ModGuid, Is.EqualTo("zolantris.EldritchValheim"));
    Assert.That(EldritchValheimPlugin.HarmonyGuid, Is.EqualTo(EldritchValheimPlugin.ModGuid));
    Assert.That(EldritchValheimPlugin.ModConfigSync, Is.Not.Null);
    Assert.That(EldritchValheimPlugin.ModConfigSync.DisplayName, Is.EqualTo(EldritchValheimPlugin.ModName));
    Assert.That(EldritchValheimPlugin.ModConfigSync.CurrentVersion, Is.EqualTo(EldritchValheimPlugin.Version));
    Assert.That(EldritchValheimPlugin.ModConfigSync.ModRequired, Is.True);
    Assert.That(EldritchValheimPlugin.ModConfigSync.IsLocked, Is.True);
  }

  [Test]
  public void Awake_InitializesLoggingPatchesConfigPathfindingAndJotunnCallbacks()
  {
    var plugin = EldritchValheimTestScope.CreateUninitialized<EldritchValheimPlugin>();
    _logSource = new ManualLogSource("EldritchValheimTests");
    var configFile = _scope.CreateTempConfigFile();

    SetBaseProperty(plugin, "Logger", _logSource);
    SetBaseProperty(plugin, nameof(BaseUnityPlugin.Config), configFile);

    plugin.Awake();

    Assert.That(_patchApplyCalls, Is.EqualTo(1));
    Assert.That(_lastHarmonyGuid, Is.EqualTo(EldritchValheimPlugin.HarmonyGuid));
    Assert.That(EldritchBepinExXenoDroneConfig.Enabled, Is.Not.Null);
    Assert.That(EldritchBepinExXenoDroneConfig.XenoHealth, Is.Not.Null);
    Assert.That(PathfindingShimField.GetValue(null), Is.InstanceOf<ValheimPathfindingShim>());

    var creaturesHandler = CreaturesEventField.GetValue(null) as Action;
    var prefabsHandler = PrefabsEventField.GetValue(null) as Action;
    Assert.That(creaturesHandler, Is.Not.Null);
    Assert.That(prefabsHandler, Is.Not.Null);

    creaturesHandler!.Invoke();
    prefabsHandler!.Invoke();

    Assert.That(_registerCreaturesCalls, Is.EqualTo(1));
    Assert.That(_registerPrefabsCalls, Is.EqualTo(1));
  }

  private static void SetBaseProperty(BaseUnityPlugin plugin, string propertyName, object value)
  {
    var backingField = AccessTools.Field(typeof(BaseUnityPlugin), $"<{propertyName}>k__BackingField");
    if (backingField != null)
    {
      backingField.SetValue(plugin, value);
      return;
    }

    var prop = typeof(BaseUnityPlugin).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    var setter = prop?.GetSetMethod(true);
    if (setter != null)
    {
      setter.Invoke(plugin, new[] { value });
      return;
    }

    Assert.Fail($"Unable to set BaseUnityPlugin.{propertyName}");
  }

  private static bool CapturePatchApply(string harmonyGuid)
  {
    _patchApplyCalls++;
    _lastHarmonyGuid = harmonyGuid;
    return false;
  }

  private static bool CaptureRegisterCreatures()
  {
    _registerCreaturesCalls++;
    return false;
  }

  private static bool CaptureRegisterPrefabs()
  {
    _registerPrefabsCalls++;
    return false;
  }
}
