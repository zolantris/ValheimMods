using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Patches;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class Step4ModularWiringTests
{
  private string _tempDir = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_step4_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    LegacyPrefabCatalog.Reset();
    LegacyPrefabRuntimeCoordinator.Reset();
    LegacyMovedPrefabStubComponent.ResetSessionTracking();
    AssetBundleRegistry.Reset();
    VehiclePatchHooks.Reset();
    ModMessageCatalog.ClearRuntimeMessages();
    ModTranslations.ClearModuleTranslationSources();
    ZDO_Patch.ActiveHashMigrationMap = null;
  }

  [TearDown]
  public void TearDown()
  {
    LegacyPrefabCatalog.Reset();
    LegacyPrefabRuntimeCoordinator.Reset();
    LegacyMovedPrefabStubComponent.ResetSessionTracking();
    AssetBundleRegistry.Reset();
    VehiclePatchHooks.Reset();
    ModMessageCatalog.ClearRuntimeMessages();
    ModTranslations.ClearModuleTranslationSources();
    ZDO_Patch.ActiveHashMigrationMap = null;
    if (Directory.Exists(_tempDir))
    {
      Directory.Delete(_tempDir, true);
    }
  }

  [Test]
  public void LegacyPrefabCatalogDefaults_RegistersAllMovedV6Prefabs()
  {
    var count = LegacyPrefabCatalogDefaults.RegisterV6MovedPrefabs();
    Assert.That(count, Is.GreaterThanOrEqualTo(18));
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(PrefabNames.LandVehicle, out var land), Is.True);
    Assert.That(land.TargetPackageName, Is.EqualTo(LegacyPrefabCatalogDefaults.LandPackage));
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(PrefabNames.CannonFixedTier1, out var cannon), Is.True);
    Assert.That(cannon.TargetPackageName, Is.EqualTo(LegacyPrefabCatalogDefaults.CannonsPackage));
  }

  [Test]
  public void VehiclePatchHooks_DispatchesAndIgnoresNulls()
  {
    using var harness = new UnityTestHarness();
    var playerCalls = 0;
    var charCalls = 0;
    var wntCalls = 0;
    var sceneCalls = 0;

    VehiclePatchHooks.OnPlayerUpdate += _ => playerCalls++;
    VehiclePatchHooks.OnCharacterUpdate += _ => charCalls++;
    VehiclePatchHooks.OnWearNTearDamaged += (_, _) => wntCalls++;
    VehiclePatchHooks.OnZNetSceneAwake += _ => sceneCalls++;

    VehiclePatchHooks.RaisePlayerUpdate(null!);
    VehiclePatchHooks.RaiseCharacterUpdate(null!);
    VehiclePatchHooks.RaiseWearNTearDamaged(null!, null);
    VehiclePatchHooks.RaiseZNetSceneAwake(null!);
    Assert.That(playerCalls + charCalls + wntCalls + sceneCalls, Is.EqualTo(0));

    static T MakeFakeUnityObj<T>() where T : UnityEngine.Object
    {
      var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
      typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(obj, new IntPtr(1));
      return obj;
    }

    VehiclePatchHooks.RaisePlayerUpdate(MakeFakeUnityObj<Player>());
    VehiclePatchHooks.RaiseCharacterUpdate(MakeFakeUnityObj<Character>());
    VehiclePatchHooks.RaiseWearNTearDamaged(MakeFakeUnityObj<WearNTear>(), null);
    VehiclePatchHooks.RaiseZNetSceneAwake(MakeFakeUnityObj<ZNetScene>());
    Assert.That(playerCalls, Is.EqualTo(1));
    Assert.That(charCalls, Is.EqualTo(1));
    Assert.That(wntCalls, Is.EqualTo(1));
    Assert.That(sceneCalls, Is.EqualTo(1));
  }

  [Test]
  public void AssetBundleRegistry_ResolveBundleOrFallback_PrefersModuleBundle()
  {
    var coreBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    var railBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(coreBundle, new IntPtr(1));
    typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(railBundle, new IntPtr(2));

    Assert.That(AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-rails"), Is.Null);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles", coreBundle);
    Assert.That(AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-rails"), Is.SameAs(coreBundle));
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-rails", railBundle);
    Assert.That(AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-rails"), Is.SameAs(railBundle));
    Assert.That(AssetBundleRegistry.ResolveBundleOrFallback("missing", ""), Is.Null);
  }

  [Test]
  public void ModMessageCatalog_And_VehicleCoreApi_HandleRuntimeMessagesAndAbiGuard()
  {
    var baselineCount = ModMessageCatalog.Messages.Count;
    Assert.That(VehicleCoreApi.ValidateCompatibility("TestAddon", VehicleCoreApi.MajorVersion, out var okErr), Is.True);
    Assert.That(okErr, Is.Null);
    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baselineCount));

    Assert.That(VehicleCoreApi.ValidateCompatibility("OldAddon", 6, out var err), Is.False);
    Assert.That(err, Does.Contain("v6").And.Contain($"v{VehicleCoreApi.MajorVersion}"));
    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baselineCount + 1));

    // Re-registering same ID replaces in place
    ModMessageCatalog.RegisterRuntimeMessage(new ModMessage("abi-mismatch-oldaddon-v6", "Updated", "New body"));
    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baselineCount + 1));
    ModMessageCatalog.RegisterRuntimeMessage(null!);

    ModMessageCatalog.ClearRuntimeMessages();
    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baselineCount));
  }

  [Test]
  public void LegacyMovedPrefabStubComponent_Awake_RegistersRuntimeWarningOncePerPackage()
  {
    using var harness = new UnityTestHarness();
    var baseline = ModMessageCatalog.Messages.Count;

    var go1 = new GameObject("Stub1");
    var stub1 = go1.AddComponent<LegacyMovedPrefabStubComponent>();
    stub1.Configure("OldPrefab", "NewPrefab", "zolantris.VehicleRails", "zolantris-VehicleRails");
    typeof(LegacyMovedPrefabStubComponent).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(stub1, null);

    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baseline + 1));

    var go2 = new GameObject("Stub2");
    var stub2 = go2.AddComponent<LegacyMovedPrefabStubComponent>();
    stub2.Configure("OldPrefab2", "NewPrefab2", "zolantris.VehicleRails", "zolantris-VehicleRails");
    typeof(LegacyMovedPrefabStubComponent).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(stub2, null);

    // Throttled to once per missing package
    Assert.That(ModMessageCatalog.Messages, Has.Count.EqualTo(baseline + 1));
    Assert.That(LegacyMovedPrefabStubComponent.GetPreservedCountsByPackage()["zolantris-VehicleRails"], Is.EqualTo(2));
  }

  [Test]
  public void ZdoPatch_HandlesAliasLookupAndWorldLoadSweep()
  {
    // Null guards
    int res = 0;
    ZDO_Patch.ZDO_GetPrefab_AliasMigrationPatch(null!, ref res);
    ZDO_Patch.ZDOMan_Load_LegacyPrefabSweep(null!);

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZDO_Patch.ActiveHashMigrationMap = null;
    ZDO_Patch.ZDOMan_Load_LegacyPrefabSweep(zdoMan);

    ZDO_Patch.ActiveHashMigrationMap = new Dictionary<int, int>();
    ZDO_Patch.ZDOMan_Load_LegacyPrefabSweep(zdoMan);

    // Non-matching prefab stays unchanged
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var prefabField = typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    prefabField.SetValue(zdo, 999);
    int result = 999;
    ZDO_Patch.ZDO_GetPrefab_AliasMigrationPatch(zdo, ref result);
    Assert.That(result, Is.EqualTo(999));

    // Matching alias rewrites prefab hash and __result
    PrefabRegistryController.AddPrefabAlias("ValheimVehicles_TestLegacyOld", "ValheimVehicles_TestLegacyNew");
    var oldEntry = new LegacyPrefabEntry("ValheimVehicles_TestLegacyOld", "ValheimVehicles_TestLegacyNew", "g", "p");
    prefabField.SetValue(zdo, oldEntry.LegacyPrefabHash);
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(zdo, new ZDOID(1L, 77777u));
    // Set ZNet.instance + ZDOMan.instance + m_clientChangeQueue + m_sessionID so ZDO.IncreaseDataRevision() succeeds
    var znetInstField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevZnet = znetInstField?.GetValue(null);
    var fakeZnet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(fakeZnet, false);
    znetInstField?.SetValue(null, fakeZnet);
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(zdoMan, 100L);
    var zdoManInstField = typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevZdoMan = zdoManInstField?.GetValue(null);
    zdoManInstField?.SetValue(null, zdoMan);
    try
    {
      var aliasResult = oldEntry.LegacyPrefabHash;
      ZDO_Patch.ZDO_GetPrefab_AliasMigrationPatch(zdo, ref aliasResult);
      Assert.That(aliasResult, Is.EqualTo(oldEntry.TargetPrefabHash));
      Assert.That((int)prefabField.GetValue(zdo)!, Is.EqualTo(oldEntry.TargetPrefabHash));
    }
    finally
    {
      zdoManInstField?.SetValue(null, prevZdoMan);
      znetInstField?.SetValue(null, prevZnet);
    }

    // Active map runs sweep cleanly (no matching owned ZDOs in empty map)
    ZDO_Patch.ActiveHashMigrationMap = new Dictionary<int, int> { { 111, 222 } };
    ZDO_Patch.ZDOMan_Load_LegacyPrefabSweep(zdoMan);
  }

  [Test]
  public void LegacyConfigMigrator_MigrateFromValheimRaft_And_ModTranslationsSources()
  {
    var legacyPath = Path.Combine(_tempDir, LegacyConfigMigrator.DefaultLegacyValheimRaftConfigName);
    var targetPath = Path.Combine(_tempDir, "zolantris.PowerSystem.cfg");
    File.WriteAllText(legacyPath, "[PowerSystem]\nPowerPylonRange = 45\n[Other]\nFoo = Bar\n");

    Assert.That(LegacyConfigMigrator.MigrateFromValheimRaft("", "PowerSystem", _tempDir), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFromValheimRaft(targetPath, "", _tempDir), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFromValheimRaft(targetPath, "PowerSystem", _tempDir), Is.EqualTo(1));
    Assert.That(File.ReadAllText(targetPath), Does.Contain("PowerPylonRange = 45").And.Not.Contain("Foo = Bar"));

    ModTranslations.RegisterModuleTranslationSource("", _tempDir);
    ModTranslations.RegisterModuleTranslationSource("PowerSystem", _tempDir);
    Assert.That(ModTranslations.GetModuleTranslationSources(), Has.Count.EqualTo(1));
    Assert.That(ModTranslations.GetModuleTranslationSources()["PowerSystem"], Is.EqualTo(_tempDir));
    ModTranslations.ClearModuleTranslationSources();
    Assert.That(ModTranslations.GetModuleTranslationSources(), Is.Empty);
  }
}
