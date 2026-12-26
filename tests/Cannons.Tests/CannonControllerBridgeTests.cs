using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Cannons.Integrations;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonControllerBridgeTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannoncontrollerbridge";
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo AmmoSolidField = AccessTools.Field(typeof(AmmoController), "_solidAmmo")!;
  private static readonly FieldInfo AmmoExplosiveField = AccessTools.Field(typeof(AmmoController), "_explosiveAmmo")!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private GameObject? _origBridgeSolid;
  private GameObject? _origBridgeExplosive;
  private GameObject? _origPrefabSolid;
  private GameObject? _origPrefabExplosive;
  private string _origSolidName = null!;
  private string _origExplosiveName = null!;
  private string _origAmmoText = null!;
  private string _origSwapText = null!;
  private string _origMissingBarrel = null!;

  private static readonly Dictionary<ZNetView, bool> NetViewValidMap = new();
  private static int _configLoadCalls;
  private static readonly List<CannonPersistentConfig> CommittedConfigs = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origBridgeSolid = CannonController.CannonballSolidPrefab;
    _origBridgeExplosive = CannonController.CannonballExplosivePrefab;
    _origPrefabSolid = CannonPrefabs.CannonballSolidProjectile;
    _origPrefabExplosive = CannonPrefabs.CannonballExplosiveProjectile;
    _origSolidName = CannonTranslations.VehicleCannon_CannonBallItemSolid;
    _origExplosiveName = CannonTranslations.VehicleCannon_CannonBallItemExplosive;
    _origAmmoText = CannonTranslations.VehicleCannon_AmmoText;
    _origSwapText = CannonTranslations.VehicleCannon_SwapCannonBallType;
    _origMissingBarrel = CannonTranslations.VehicleCannon_CannonMissingNearbyPowderBarrel;

    CannonTranslations.VehicleCannon_CannonBallItemSolid = "Solid Ball";
    CannonTranslations.VehicleCannon_CannonBallItemExplosive = "Explosive Ball";
    CannonTranslations.VehicleCannon_AmmoText = "Ammo";
    CannonTranslations.VehicleCannon_SwapCannonBallType = "Swap Type";
    CannonTranslations.VehicleCannon_CannonMissingNearbyPowderBarrel = "Missing Barrel";

    CannonPrefabs.CannonballSolidProjectile = new GameObject("SolidProjectile");
    CannonPrefabs.CannonballExplosiveProjectile = new GameObject("ExplosiveProjectile");

    NetViewValidMap.Clear();
    _configLoadCalls = 0;
    CommittedConfigs.Clear();

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    CannonController.CannonballSolidPrefab = _origBridgeSolid;
    CannonController.CannonballExplosivePrefab = _origBridgeExplosive;
    CannonPrefabs.CannonballSolidProjectile = _origPrefabSolid!;
    CannonPrefabs.CannonballExplosiveProjectile = _origPrefabExplosive!;
    CannonTranslations.VehicleCannon_CannonBallItemSolid = _origSolidName;
    CannonTranslations.VehicleCannon_CannonBallItemExplosive = _origExplosiveName;
    CannonTranslations.VehicleCannon_AmmoText = _origAmmoText;
    CannonTranslations.VehicleCannon_SwapCannonBallType = _origSwapText;
    CannonTranslations.VehicleCannon_CannonMissingNearbyPowderBarrel = _origMissingBarrel;

    CannonController.Instances.Clear();
    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchAll()
  {
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Awake)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Start)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.FixedUpdate)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnEnable)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnDisable)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnDestroy)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnAmmoVariantUpdate)), nameof(SkipMethod));

    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDestroy"), nameof(SkipMethod));

    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));

    var syncType = typeof(PrefabConfigSync<CannonPersistentConfig, ValheimVehicles.SharedScripts.UI.ICannonPersistentConfig>);
    TryPatchPrefix(AccessTools.Method(syncType, nameof(CannonConfigSync.Awake)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(syncType, nameof(CannonConfigSync.OnEnable)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(syncType, nameof(CannonConfigSync.OnDisable)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(syncType, nameof(CannonConfigSync.Load), new[] { typeof(string[]), typeof(bool) }), nameof(ConfigSync_Load));
    PatchPrefix(AccessTools.Method(syncType, nameof(CannonConfigSync.Request_CommitConfigChange), new[] { typeof(CannonPersistentConfig) }), nameof(ConfigSync_RequestCommit));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonControllerBridgeTests), prefixName));
  }

  private static bool SkipMethod() => false;

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = NetViewValidMap.TryGetValue(__instance, out var valid) && valid;
    return false;
  }

  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool ConfigSync_Load()
  {
    _configLoadCalls++;
    return false;
  }

  private static bool ConfigSync_RequestCommit(CannonPersistentConfig newConfig)
  {
    CommittedConfigs.Add(newConfig);
    return false;
  }

  private static ZNetView AttachZNetView(GameObject go, bool valid = true)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, valid ? new ZDO() : null);
    NetViewValidMap[nv] = valid;
    return nv;
  }

  [Test]
  public void Awake_ResolvesParentZNetView_SetsPrefabs_AndInitializesConfigSync()
  {
    var parentGo = new GameObject("VehicleParent");
    var parentNv = AttachZNetView(parentGo, valid: true);

    var cannonGo = new GameObject("CannonBridge");
    cannonGo.transform.SetParent(parentGo.transform, false);
    var ammo = cannonGo.AddComponent<AmmoController>();
    AmmoSolidField.SetValue(ammo, 7);
    AmmoExplosiveField.SetValue(ammo, 3);

    var bridge = cannonGo.AddComponent<CannonControllerBridge>();

    Assert.That(CannonController.CannonballSolidPrefab, Is.SameAs(CannonPrefabs.CannonballSolidProjectile));
    Assert.That(CannonController.CannonballExplosivePrefab, Is.SameAs(CannonPrefabs.CannonballExplosiveProjectile));
    Assert.That(bridge.m_nview, Is.SameAs(parentNv));
    Assert.That(bridge.prefabConfigSync, Is.Not.Null);
    Assert.That(bridge.PersistentConfig, Is.SameAs(bridge.prefabConfigSync.Config));

    // Start() wires ammoController and schedules WaitForZNetView -> Load()
    _unity.StepFixedUpdate(0.02f);
    _unity.StepUpdate(0.02f);
    Assert.That(bridge.ammoController, Is.SameAs(ammo));
    Assert.That(_configLoadCalls, Is.GreaterThanOrEqualTo(1));

    // OnEnable / OnDisable lifecycle calls execute cleanly
    cannonGo.SetActive(false);
    cannonGo.SetActive(true);
  }

  [Test]
  public void AmmoVariant_AndToggleAmmoVariant_UpdateConfigAndCommitWhenValid()
  {
    var go = new GameObject("CannonBridgeLocal");
    var nv = AttachZNetView(go, valid: true);
    var bridge = go.AddComponent<CannonControllerBridge>();
    bridge.m_zdo = nv.GetZDO();
    Assert.That(bridge.m_zdo, Is.SameAs(nv.GetZDO()));

    bridge.AmmoVariant = CannonballVariant.Explosive;
    Assert.That(bridge.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
    Assert.That(bridge.PersistentConfig.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
    Assert.That(bridge.CannonballNameFromType(), Is.EqualTo("Explosive Ball"));

    // Toggle Explosive -> Solid
    bridge.ToggleAmmoVariant();
    Assert.That(CommittedConfigs, Has.Count.EqualTo(1));
    Assert.That(CommittedConfigs[0].AmmoVariant, Is.EqualTo(CannonballVariant.Solid));
    Assert.That(_configLoadCalls, Is.GreaterThanOrEqualTo(1));

    // Toggle Solid -> Explosive
    bridge.AmmoVariant = CannonballVariant.Solid;
    Assert.That(bridge.CannonballNameFromType(), Is.EqualTo("Solid Ball"));
    bridge.ToggleAmmoVariant();
    Assert.That(CommittedConfigs, Has.Count.EqualTo(2));
    Assert.That(CommittedConfigs[1].AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));

    // Invalid netview skips commit
    NetViewValidMap[nv] = false;
    bridge.ToggleAmmoVariant();
    Assert.That(CommittedConfigs, Has.Count.EqualTo(2));
  }

  [Test]
  public void HoverMethods_AndInteract_UseItem_BehaveAsExpected()
  {
    var go = new GameObject("CannonBridgeHover");
    AttachZNetView(go, valid: true);
    var bridge = go.AddComponent<CannonControllerBridge>();
    bridge.hasNearbyPowderBarrel = false;
    bridge.ammoController = null;
    bridge.AmmoVariant = CannonballVariant.Solid;

    var textNoAmmo = bridge.GetHoverText();
    Assert.That(textNoAmmo, Does.Contain("Swap Type"));
    Assert.That(textNoAmmo, Does.Contain("Ammo: Solid Ball"));
    Assert.That(textNoAmmo, Does.Not.Contain("("));
    Assert.That(textNoAmmo, Does.Contain("Missing Barrel"));

    var ammo = go.AddComponent<AmmoController>();
    AmmoSolidField.SetValue(ammo, 5);
    AmmoExplosiveField.SetValue(ammo, 2);
    bridge.ammoController = ammo;
    bridge.hasNearbyPowderBarrel = true;

    var textWithAmmo = bridge.GetHoverText();
    Assert.That(textWithAmmo, Does.Contain("Solid Ball(5)"));
    Assert.That(textWithAmmo, Does.Not.Contain("Missing Barrel"));

    Assert.That(bridge.GetHoverName(), Is.EqualTo("CannonController Hover (Should not be visible)"));
    Assert.That(bridge.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(bridge.UseItem(null!, null!), Is.False);

    // Interact: hold -> false, alt -> toggles & true, normal -> true without toggle
    Assert.That(bridge.Interact(null!, hold: true, alt: false), Is.False);
    Assert.That(CommittedConfigs, Is.Empty);

    Assert.That(bridge.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(CommittedConfigs, Is.Empty);

    Assert.That(bridge.Interact(null!, hold: false, alt: true), Is.True);
    Assert.That(CommittedConfigs, Has.Count.EqualTo(1));
    Assert.That(CommittedConfigs[0].AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
  }
}
