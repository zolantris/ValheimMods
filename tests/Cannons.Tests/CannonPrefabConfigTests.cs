using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
[NonParallelizable]
public class CannonPrefabConfigTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private static PrefabManager? _fakePrefabManager;
  private static ItemManager? _fakeItemManager;
  private static bool _returnNullPrefabManager;
  private static bool _returnNullItemManager;
  private static readonly Dictionary<string, CustomItem> FakeItems = new(StringComparer.Ordinal);
  private static int _cannonPrefabsRegisterCalls;
  private static int _cannonPrefabsOnEnabledChangeCalls;

  // Saved static state to restore in TearDown
  private float _prevHandheldReloadTime;
  private float _prevHandheldMaxYaw;
  private float _prevHandheldMinYaw;
  private float _prevHandheldFireAudioStartTime;
  private float _prevCannonballSpeed;
  private float _prevReloadTimeOverride;
  private float _prevDiscoveryRadius;
  private float _prevMaxDefendSearchRadius;
  private float _prevAimingCenterOffsetY;
  private float _prevCannonVolume;
  private bool _prevHasFireAudio;
  private float _prevFireAudioVolume;
  private bool _prevHasReloadAudio;
  private float _prevReloadAudioVolume;
  private float _prevFiringDelayPerCannon;
  private float _prevCannonAimSpeed;
  private float _prevMaxFiringRotationY;
  private float _prevMinFiringPitch;
  private float _prevMaxFiringPitch;
  private float _prevBarrelExplosionChainDelay;
  private float _prevExplosionShellRadius;
  private float _prevBaseDamageSolid;
  private float _prevBaseDamageExplosive;
  private bool _prevHasUnlimitedAmmo;
  private bool _prevHasWindAudio;
  private float _prevWindAudioVolume;
  private bool _prevHasExplosionAudio;
  private float _prevExplosionAudioVolume;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    SaveStaticState();

    _returnNullPrefabManager = false;
    _returnNullItemManager = false;
    FakeItems.Clear();
    _cannonPrefabsRegisterCalls = 0;
    _cannonPrefabsOnEnabledChangeCalls = 0;

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_cannon_cfg_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _harmony = new Harmony($"com.valheimvehicles.tests.cannonprefabconfig.{Guid.NewGuid():N}");
    ClearCannonBoundKeys();
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakeItemManager = (ItemManager)RuntimeHelpers.GetUninitializedObject(typeof(ItemManager));

    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(PrefabManager_GetInstance)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(ItemManager), nameof(ItemManager.Instance)),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(ItemManager_GetInstance)));
    _harmony.Patch(
      AccessTools.Method(typeof(ItemManager), nameof(ItemManager.GetItem), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(ItemManager_GetItem)));
    _harmony.Patch(
      AccessTools.Method(typeof(CannonPrefabs), nameof(CannonPrefabs.Register)),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(CannonPrefabs_Register)));
    _harmony.Patch(
      AccessTools.Method(typeof(CannonPrefabs), nameof(CannonPrefabs.OnEnabledChange)),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(CannonPrefabs_OnEnabledChange)));
    _harmony.Patch(
      AccessTools.Method(typeof(ItemDrop), "Awake"),
      prefix: new HarmonyMethod(typeof(CannonPrefabConfigTests), nameof(SkipMethod)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    FakeItems.Clear();
    ClearCannonBoundKeys();
    RestoreStaticState();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    _unity.Dispose();
  }

  private static void ClearCannonBoundKeys()
  {
    var field = typeof(Zolantris.ModUtils.BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic);
    if (field?.GetValue(null) is HashSet<string> boundKeys)
    {
      boundKeys.RemoveWhere(k =>
        k.StartsWith("PrefabConfig: VehicleCannons.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: Cannonballs.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: CannonHandheld.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: CannonControlCenter.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: PowderBarrel.", StringComparison.Ordinal) ||
        k == $"{PrefabConfig.PrefabConfigKey}.CannonPrefabs_Enabled");
    }
  }

  private void SaveStaticState()
  {
    _prevHandheldReloadTime = CannonController.CannonHandHeld_ReloadTime;
    _prevHandheldMaxYaw = CannonHandHeldController.maxYaw;
    _prevHandheldMinYaw = CannonHandHeldController.minYaw;
    _prevHandheldFireAudioStartTime = CannonController.CannonHandheld_FireAudioStartTime;
    _prevCannonballSpeed = CannonController.cannonballSpeed;
    _prevReloadTimeOverride = CannonController.ReloadTimeOverride;
    _prevDiscoveryRadius = TargetController.CannonControlCenterDiscoveryRadius;
    _prevMaxDefendSearchRadius = TargetController.MAX_DEFEND_SEARCH_RADIUS;
    _prevAimingCenterOffsetY = CannonController.CannonAimingCenterOffsetY;
    _prevCannonVolume = CannonAudioVolume.CannonVolume;
    _prevHasFireAudio = CannonController.HasFireAudio;
    _prevFireAudioVolume = CannonController.CannonFireAudioVolume;
    _prevHasReloadAudio = CannonController.HasReloadAudio;
    _prevReloadAudioVolume = CannonController.CannonReloadAudioVolume;
    _prevFiringDelayPerCannon = TargetController.FiringDelayPerCannon;
    _prevCannonAimSpeed = CannonController.CannonAimSpeed;
    _prevMaxFiringRotationY = CannonController.MaxFiringRotationYOverride;
    _prevMinFiringPitch = CannonController.MinFiringPitchOverride;
    _prevMaxFiringPitch = CannonController.MaxFiringPitchOverride;
    _prevBarrelExplosionChainDelay = PowderBarrel.BarrelExplosionChainDelay;
    _prevExplosionShellRadius = Cannonball.ExplosionShellRadius;
    _prevBaseDamageSolid = CannonballHitScheduler.BaseDamageSolidCannonball;
    _prevBaseDamageExplosive = CannonballHitScheduler.BaseDamageExplosiveCannonball;
    _prevHasUnlimitedAmmo = AmmoController.HasUnlimitedAmmo;
    _prevHasWindAudio = Cannonball.HasCannonballWindAudio;
    _prevWindAudioVolume = Cannonball.CannonballWindAudioVolume;
    _prevHasExplosionAudio = Cannonball.HasExplosionAudio;
    _prevExplosionAudioVolume = Cannonball.ExplosionAudioVolume;
  }

  private void RestoreStaticState()
  {
    CannonController.CannonHandHeld_ReloadTime = _prevHandheldReloadTime;
    CannonHandHeldController.maxYaw = _prevHandheldMaxYaw;
    CannonHandHeldController.minYaw = _prevHandheldMinYaw;
    CannonController.CannonHandheld_FireAudioStartTime = _prevHandheldFireAudioStartTime;
    CannonController.cannonballSpeed = _prevCannonballSpeed;
    CannonController.ReloadTimeOverride = _prevReloadTimeOverride;
    TargetController.CannonControlCenterDiscoveryRadius = _prevDiscoveryRadius;
    TargetController.MAX_DEFEND_SEARCH_RADIUS = _prevMaxDefendSearchRadius;
    CannonController.CannonAimingCenterOffsetY = _prevAimingCenterOffsetY;
    CannonAudioVolume.CannonVolume = _prevCannonVolume;
    CannonController.HasFireAudio = _prevHasFireAudio;
    CannonController.CannonFireAudioVolume = _prevFireAudioVolume;
    CannonController.HasReloadAudio = _prevHasReloadAudio;
    CannonController.CannonReloadAudioVolume = _prevReloadAudioVolume;
    TargetController.FiringDelayPerCannon = _prevFiringDelayPerCannon;
    CannonController.CannonAimSpeed = _prevCannonAimSpeed;
    CannonController.MaxFiringRotationYOverride = _prevMaxFiringRotationY;
    CannonController.MinFiringPitchOverride = _prevMinFiringPitch;
    CannonController.MaxFiringPitchOverride = _prevMaxFiringPitch;
    PowderBarrel.BarrelExplosionChainDelay = _prevBarrelExplosionChainDelay;
    Cannonball.ExplosionShellRadius = _prevExplosionShellRadius;
    CannonballHitScheduler.BaseDamageSolidCannonball = _prevBaseDamageSolid;
    CannonballHitScheduler.BaseDamageExplosiveCannonball = _prevBaseDamageExplosive;
    AmmoController.HasUnlimitedAmmo = _prevHasUnlimitedAmmo;
    Cannonball.HasCannonballWindAudio = _prevHasWindAudio;
    Cannonball.CannonballWindAudioVolume = _prevWindAudioVolume;
    Cannonball.HasExplosionAudio = _prevHasExplosionAudio;
    Cannonball.ExplosionAudioVolume = _prevExplosionAudioVolume;
  }

  private static bool SkipMethod() => false;

  private static bool PrefabManager_GetInstance(ref PrefabManager? __result)
  {
    __result = _returnNullPrefabManager ? null : _fakePrefabManager;
    return false;
  }

  private static bool ItemManager_GetInstance(ref ItemManager? __result)
  {
    __result = _returnNullItemManager ? null : _fakeItemManager;
    return false;
  }

  private static bool ItemManager_GetItem(string __0, ref CustomItem? __result)
  {
    FakeItems.TryGetValue(__0, out __result);
    return false;
  }

  private static bool CannonPrefabs_Register()
  {
    _cannonPrefabsRegisterCalls++;
    return false;
  }

  private static bool CannonPrefabs_OnEnabledChange()
  {
    _cannonPrefabsOnEnabledChangeCalls++;
    return false;
  }

  private static CustomItem CreateFakeCustomItem(string goName, string sharedName, bool attachItemDrop = true, bool attachItemData = true)
  {
    var customItem = (CustomItem)RuntimeHelpers.GetUninitializedObject(typeof(CustomItem));
    if (attachItemDrop)
    {
      var go = new GameObject(goName);
      var itemDrop = go.AddComponent<ItemDrop>();
      if (attachItemData)
      {
        itemDrop.m_itemData = new ItemDrop.ItemData
        {
          m_shared = new ItemDrop.ItemData.SharedData
          {
            m_name = sharedName,
            m_weight = 1f
          }
        };
      }
      else
      {
        itemDrop.m_itemData = null!;
      }

      var propField = typeof(CustomItem).GetField("<ItemDrop>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
      propField?.SetValue(customItem, itemDrop);
    }

    return customItem;
  }

  [Test]
  public void OnBindConfig_BindsAllEntriesAndPropagatesInitialValues()
  {
    var config = new CannonPrefabConfig();
    config.OnBindConfig(_configFile);

    Assert.That(CannonPrefabConfig.EnableCannons.Value, Is.True);
    Assert.That(CannonPrefabConfig.Cannon_HasFireAudio.Value, Is.True);
    Assert.That(CannonPrefabConfig.Cannon_HasReloadAudio.Value, Is.False);
    Assert.That(CannonPrefabConfig.Cannon_FireVelocity.Value, Is.EqualTo(90f));
    Assert.That(CannonPrefabConfig.Cannon_FiringDelayPerCannon.Value, Is.EqualTo(0.1f));
    Assert.That(CannonPrefabConfig.Cannon_ReloadTime.Value, Is.EqualTo(6f));
    Assert.That(CannonPrefabConfig.CannonAutoAimYOffset.Value, Is.EqualTo(1f));
    Assert.That(CannonPrefabConfig.CannonAutoAimSpeed.Value, Is.EqualTo(10f));
    Assert.That(CannonPrefabConfig.CannonAimMaxYRotation.Value, Is.EqualTo(15f));
    Assert.That(CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed.Value, Is.EqualTo(0.5f));
    Assert.That(CannonPrefabConfig.CannonPlayerProtectionRangeRadius.Value, Is.EqualTo(15f));
    Assert.That(CannonPrefabConfig.CannonAutoTargetVehicleProtectionRange.Value, Is.EqualTo(Vector3.one));
    Assert.That(CannonPrefabConfig.CannonVolume.Value, Is.EqualTo(1f));
    Assert.That(CannonPrefabConfig.Cannon_ReloadAudioVolume.Value, Is.EqualTo(1f));
    Assert.That(CannonPrefabConfig.Cannon_FireAudioVolume.Value, Is.EqualTo(1f));

    Assert.That(CannonPrefabConfig.CannonHandHeld_ReloadTime.Value, Is.EqualTo(6f));
    Assert.That(CannonPrefabConfig.CannonHandHeld_AttackStamina.Value, Is.EqualTo(5f));
    Assert.That(CannonPrefabConfig.CannonHandHeld_ReloadStamina.Value, Is.EqualTo(5f));
    Assert.That(CannonPrefabConfig.CannonHandheld_AudioStartPosition.Value, Is.EqualTo(0.25f));

    Assert.That(CannonPrefabConfig.Cannonball_ShieldGeneratorDamageMultiplier.Value, Is.EqualTo(0.25f));
    Assert.That(CannonPrefabConfig.CannonBallInventoryWeight.Value, Is.EqualTo(4f));
    Assert.That(CannonPrefabConfig.Cannonball_ExplosiveRadius.Value, Is.EqualTo(7.5f));
    Assert.That(CannonPrefabConfig.Cannonball_SolidBaseDamage.Value, Is.EqualTo(85f));
    Assert.That(CannonPrefabConfig.Cannonball_ExplosiveBaseDamage.Value, Is.EqualTo(50f));
    Assert.That(CannonPrefabConfig.DEBUG_Cannonball_UnlimitedAmmo.Value, Is.False);
    Assert.That(CannonPrefabConfig.Cannonball_ExplosionAudioVolume.Value, Is.EqualTo(1f));
    Assert.That(CannonPrefabConfig.Cannonball_WindAudio_Enabled.Value, Is.True);
    Assert.That(CannonPrefabConfig.Cannonball_WindAudioVolume.Value, Is.EqualTo(0.2f));
    Assert.That(CannonPrefabConfig.Cannonball_ExplosionAudio_Enabled.Value, Is.True);
    Assert.That(CannonPrefabConfig.PowderBarrelExplosiveChainDelay.Value, Is.EqualTo(0.25f));

    // Propagated initial runtime values
    Assert.That(CannonController.cannonballSpeed, Is.EqualTo(90f));
    Assert.That(CannonController.ReloadTimeOverride, Is.EqualTo(6f));
    Assert.That(CannonAudioVolume.CannonVolume, Is.EqualTo(1f));
    Assert.That(CannonController.HasFireAudio, Is.True);
    Assert.That(CannonController.CannonFireAudioVolume, Is.EqualTo(1f));
    Assert.That(CannonController.HasReloadAudio, Is.False);
    Assert.That(CannonController.CannonReloadAudioVolume, Is.EqualTo(1f));
    Assert.That(CannonController.CannonHandHeld_ReloadTime, Is.EqualTo(6f));
    Assert.That(CannonController.CannonHandheld_FireAudioStartTime, Is.EqualTo(0.25f));
    Assert.That(PowderBarrel.BarrelExplosionChainDelay, Is.EqualTo(0.25f));
    Assert.That(Cannonball.ExplosionShellRadius, Is.EqualTo(7.5f));
    Assert.That(CannonballHitScheduler.BaseDamageSolidCannonball, Is.EqualTo(85f));
    Assert.That(CannonballHitScheduler.BaseDamageExplosiveCannonball, Is.EqualTo(50f));
    Assert.That(Cannonball.HasCannonballWindAudio, Is.True);
    Assert.That(Cannonball.CannonballWindAudioVolume, Is.EqualTo(0.2f));
    Assert.That(Cannonball.HasExplosionAudio, Is.True);
    Assert.That(Cannonball.ExplosionAudioVolume, Is.EqualTo(1f));
  }

  [Test]
  public void SetupCannonPrefab_SettingChangedCallbacks_UpdateRuntimeState()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);

    CannonPrefabConfig.Cannon_FireVelocity.Value = 160f;
    Assert.That(CannonController.cannonballSpeed, Is.EqualTo(160f));

    CannonPrefabConfig.Cannon_ReloadTime.Value = 3.5f;
    Assert.That(CannonController.ReloadTimeOverride, Is.EqualTo(3.5f));

    CannonPrefabConfig.CannonControlCenter_DiscoveryRadius.Value = 45f;
    Assert.That(TargetController.CannonControlCenterDiscoveryRadius, Is.EqualTo(45f));

    CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed.Value = 0.75f;
    Assert.That(CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed.Value, Is.EqualTo(0.75f));

    CannonPrefabConfig.CannonPlayerProtectionRangeRadius.Value = 42f;
    Assert.That(TargetController.MAX_DEFEND_SEARCH_RADIUS, Is.EqualTo(42f));

    CannonPrefabConfig.CannonAutoAimYOffset.Value = 0.4f;
    Assert.That(CannonController.CannonAimingCenterOffsetY, Is.EqualTo(0.4f));

    CannonPrefabConfig.CannonVolume.Value = 0.35f;
    Assert.That(CannonAudioVolume.CannonVolume, Is.EqualTo(0.35f));

    CannonPrefabConfig.Cannon_HasFireAudio.Value = false;
    Assert.That(CannonController.HasFireAudio, Is.False);

    CannonPrefabConfig.Cannon_FireAudioVolume.Value = 0.65f;
    Assert.That(CannonController.CannonFireAudioVolume, Is.EqualTo(0.65f));

    CannonPrefabConfig.Cannon_HasReloadAudio.Value = true;
    Assert.That(CannonController.HasReloadAudio, Is.True);

    CannonPrefabConfig.Cannon_ReloadAudioVolume.Value = 0.45f;
    Assert.That(CannonController.CannonReloadAudioVolume, Is.EqualTo(0.45f));

    CannonPrefabConfig.Cannon_FiringDelayPerCannon.Value = 0.8f;
    Assert.That(TargetController.FiringDelayPerCannon, Is.EqualTo(0.8f));

    CannonPrefabConfig.CannonAutoAimSpeed.Value = 24f;
    Assert.That(CannonController.CannonAimSpeed, Is.EqualTo(24f));

    CannonPrefabConfig.CannonAimMaxYRotation.Value = 30f;
    Assert.That(CannonController.MaxFiringRotationYOverride, Is.EqualTo(30f));

    CannonPrefabConfig.CannonBarrelAimMinTiltRotation.Value = 12f;
    Assert.That(CannonController.MinFiringPitchOverride, Is.EqualTo(12f));

    CannonPrefabConfig.CannonBarrelAimMaxTiltRotation.Value = 40f;
    Assert.That(CannonController.MaxFiringPitchOverride, Is.EqualTo(40f));
  }

  [Test]
  public void SetupCannonHandheld_SettingChangedCallbacks_UpdateControllersAndItemData()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);

    var handheldItem = CreateFakeCustomItem(PrefabNames.CannonHandHeldItem, PrefabItemNameToken.CannonHandHeldName);
    FakeItems[PrefabNames.CannonHandHeldItem] = handheldItem;

    CannonPrefabConfig.CannonHandheld_AimYRotationMax.Value = 95f;
    Assert.That(CannonHandHeldController.maxYaw, Is.EqualTo(95f));

    CannonPrefabConfig.CannonHandheld_AimYRotationMin.Value = -95f;
    Assert.That(CannonHandHeldController.minYaw, Is.EqualTo(-95f));

    CannonPrefabConfig.CannonHandheld_AudioStartPosition.Value = 0.6f;
    Assert.That(CannonController.CannonHandheld_FireAudioStartTime, Is.EqualTo(0.6f));

    CannonPrefabConfig.CannonHandHeld_ReloadTime.Value = 4.5f;
    Assert.That(CannonController.CannonHandHeld_ReloadTime, Is.EqualTo(4.5f));
    Assert.That(handheldItem.ItemDrop.m_itemData.m_shared.m_attack.m_reloadTime, Is.EqualTo(4.5f));

    CannonPrefabConfig.CannonHandHeld_ReloadStamina.Value = 9.5f;
    Assert.That(handheldItem.ItemDrop.m_itemData.m_shared.m_attack.m_reloadStaminaDrain, Is.EqualTo(9.5f));

    CannonPrefabConfig.CannonHandHeld_AttackStamina.Value = 12.5f;
    Assert.That(handheldItem.ItemDrop.m_itemData.m_shared.m_attack.m_attackStamina, Is.EqualTo(12.5f));
  }

  [Test]
  public void SyncHandheldItemData_HandlesNullsWrongNameAndInitializesAttacks()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);
    CannonPrefabConfig.CannonHandHeld_ReloadTime.Value = 3.2f;
    CannonPrefabConfig.CannonHandHeld_AttackStamina.Value = 7.4f;
    CannonPrefabConfig.CannonHandHeld_ReloadStamina.Value = 6.1f;

    Assert.DoesNotThrow(() => CannonPrefabConfig.SyncHandheldItemData(null));

    var noShared = new ItemDrop.ItemData { m_shared = null };
    Assert.DoesNotThrow(() => CannonPrefabConfig.SyncHandheldItemData(noShared));

    var wrongName = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_other", m_attack = null }
    };
    CannonPrefabConfig.SyncHandheldItemData(wrongName);
    Assert.That(wrongName.m_shared.m_attack, Is.Null);

    var matchingMissingAttacks = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = PrefabItemNameToken.CannonHandHeldName,
        m_attack = null,
        m_secondaryAttack = null
      }
    };
    CannonPrefabConfig.SyncHandheldItemData(matchingMissingAttacks);
    Assert.That(matchingMissingAttacks.m_shared.m_attack, Is.Not.Null);
    Assert.That(matchingMissingAttacks.m_shared.m_secondaryAttack, Is.Not.Null);
    Assert.That(matchingMissingAttacks.m_shared.m_attack.m_reloadTime, Is.EqualTo(3.2f));
    Assert.That(matchingMissingAttacks.m_shared.m_attack.m_attackStamina, Is.EqualTo(7.4f));
    Assert.That(matchingMissingAttacks.m_shared.m_attack.m_reloadStaminaDrain, Is.EqualTo(6.1f));

    // Existing attacks are preserved and updated in place
    var existingPrimary = matchingMissingAttacks.m_shared.m_attack;
    var existingSecondary = matchingMissingAttacks.m_shared.m_secondaryAttack;
    CannonPrefabConfig.CannonHandHeld_ReloadTime.Value = 8.8f;
    CannonPrefabConfig.SyncHandheldItemData(matchingMissingAttacks);
    Assert.That(matchingMissingAttacks.m_shared.m_attack, Is.SameAs(existingPrimary));
    Assert.That(matchingMissingAttacks.m_shared.m_secondaryAttack, Is.SameAs(existingSecondary));
    Assert.That(existingPrimary.m_reloadTime, Is.EqualTo(8.8f));
  }

  [Test]
  public void OnCannonHandheldItemUpdate_HandlesNullManagersAndIncompleteItem()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);
    CannonPrefabConfig.CannonHandHeld_ReloadTime.Value = 5.5f;

    _returnNullPrefabManager = true;
    CannonController.CannonHandHeld_ReloadTime = 0f;
    CannonPrefabConfig.OnCannonHandheldItemUpdate();
    Assert.That(CannonController.CannonHandHeld_ReloadTime, Is.EqualTo(5.5f));

    _returnNullPrefabManager = false;
    _returnNullItemManager = true;
    CannonController.CannonHandHeld_ReloadTime = 0f;
    CannonPrefabConfig.OnCannonHandheldItemUpdate();
    Assert.That(CannonController.CannonHandHeld_ReloadTime, Is.EqualTo(5.5f));

    _returnNullItemManager = false;
    // Missing item
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonHandheldItemUpdate);

    // Null ItemDrop
    FakeItems[PrefabNames.CannonHandHeldItem] = CreateFakeCustomItem(PrefabNames.CannonHandHeldItem, PrefabItemNameToken.CannonHandHeldName, attachItemDrop: false);
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonHandheldItemUpdate);

    // Null m_itemData
    FakeItems[PrefabNames.CannonHandHeldItem] = CreateFakeCustomItem(PrefabNames.CannonHandHeldItem, PrefabItemNameToken.CannonHandHeldName, attachItemDrop: true, attachItemData: false);
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonHandheldItemUpdate);
  }

  [Test]
  public void SetupCannonballAndPowderBarrel_SettingChangedCallbacks_UpdateRuntimeStateAndWeights()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);

    var solid = CreateFakeCustomItem(PrefabNames.CannonballSolid, "$item_solid");
    var explosive = CreateFakeCustomItem(PrefabNames.CannonballExplosive, "$item_explosive");
    FakeItems[PrefabNames.CannonballSolid] = solid;
    FakeItems[PrefabNames.CannonballExplosive] = explosive;

    CannonPrefabConfig.PowderBarrelExplosiveChainDelay.Value = 1.1f;
    Assert.That(PowderBarrel.BarrelExplosionChainDelay, Is.EqualTo(1.1f));

    CannonPrefabConfig.CannonBallInventoryWeight.Value = 14f;
    Assert.That(solid.ItemDrop.m_itemData.m_shared.m_weight, Is.EqualTo(14f));
    Assert.That(explosive.ItemDrop.m_itemData.m_shared.m_weight, Is.EqualTo(14f));

    CannonPrefabConfig.Cannonball_ExplosiveRadius.Value = 12f;
    Assert.That(Cannonball.ExplosionShellRadius, Is.EqualTo(12f));

    CannonPrefabConfig.Cannonball_SolidBaseDamage.Value = 135f;
    Assert.That(CannonballHitScheduler.BaseDamageSolidCannonball, Is.EqualTo(135f));

    CannonPrefabConfig.Cannonball_ExplosiveBaseDamage.Value = 95f;
    Assert.That(CannonballHitScheduler.BaseDamageExplosiveCannonball, Is.EqualTo(95f));

    CannonPrefabConfig.DEBUG_Cannonball_UnlimitedAmmo.Value = true;
    Assert.That(AmmoController.HasUnlimitedAmmo, Is.True);

    CannonPrefabConfig.Cannonball_WindAudio_Enabled.Value = false;
    Assert.That(Cannonball.HasCannonballWindAudio, Is.False);

    CannonPrefabConfig.Cannonball_WindAudioVolume.Value = 0.12f;
    Assert.That(Cannonball.CannonballWindAudioVolume, Is.EqualTo(0.12f));

    CannonPrefabConfig.Cannonball_ExplosionAudio_Enabled.Value = false;
    Assert.That(Cannonball.HasExplosionAudio, Is.False);

    CannonPrefabConfig.Cannonball_ExplosionAudioVolume.Value = 0.55f;
    Assert.That(Cannonball.ExplosionAudioVolume, Is.EqualTo(0.55f));
  }

  [Test]
  public void OnCannonballItemChange_HandlesNullManagersAndMissingItems()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);
    CannonPrefabConfig.CannonBallInventoryWeight.Value = 9f;

    _returnNullPrefabManager = true;
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonballItemChange);

    _returnNullPrefabManager = false;
    _returnNullItemManager = true;
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonballItemChange);

    _returnNullItemManager = false;
    // Neither item registered
    Assert.DoesNotThrow(CannonPrefabConfig.OnCannonballItemChange);

    // Only solid registered
    var solid = CreateFakeCustomItem(PrefabNames.CannonballSolid, "$item_solid");
    FakeItems[PrefabNames.CannonballSolid] = solid;
    CannonPrefabConfig.OnCannonballItemChange();
    Assert.That(solid.ItemDrop.m_itemData.m_shared.m_weight, Is.EqualTo(9f));
  }

  [Test]
  public void EnableCannons_SettingChanged_InvokesCannonPrefabsRegisterAndOnEnabledChange()
  {
    new CannonPrefabConfig().OnBindConfig(_configFile);

    Assert.That(_cannonPrefabsRegisterCalls, Is.EqualTo(0));
    Assert.That(_cannonPrefabsOnEnabledChangeCalls, Is.EqualTo(0));

    CannonPrefabConfig.EnableCannons.Value = false;

    Assert.That(_cannonPrefabsRegisterCalls, Is.EqualTo(1));
    Assert.That(_cannonPrefabsOnEnabledChangeCalls, Is.EqualTo(1));
  }
}
