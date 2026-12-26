using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Valheim;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.U2D;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class EldritchPrefabRegistryTests
{
  private static AssetBundle? _mockBundleFromEntry;
  private static GameObject? _bundlePrefab;
  private static SpriteAtlas? _bundleAtlas;
  private static Sprite? _mockSprite;
  private static GameObject? _clonedPrefabResult;
  private static CustomCreature? _mockSeekerCreature;
  private static GameObject? _mockSeekerPrefab;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly List<CustomCreature> AddedCreatures = new();
  private static readonly List<ItemDrop.ItemData> CapturedInventoryItems = new();
  private static int _getPrefabCalls;
  private static string? _lastGetPrefabName;
  private static int _entryLoadCalls;

  private static PrefabManager _mockPrefabManager = null!;
  private static PieceManager _mockPieceManager = null!;
  private static CreatureManager _mockCreatureManager = null!;

  private EldritchValheimTestScope _scope = null!;
  private Type _animatorType = null!;

  [SetUp]
  public void SetUp()
  {
    _mockBundleFromEntry = null;
    _bundlePrefab = null;
    _bundleAtlas = null;
    _mockSprite = EldritchValheimTestScope.CreateUninitialized<Sprite>();
    _clonedPrefabResult = null;
    _mockSeekerCreature = null;
    _mockSeekerPrefab = null;
    AddedPieces.Clear();
    AddedCreatures.Clear();
    CapturedInventoryItems.Clear();
    _getPrefabCalls = 0;
    _lastGetPrefabName = null;
    _entryLoadCalls = 0;

    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.registry");
    _scope.BindFreshXenoConfig();
    _animatorType = EldritchValheimTestScope.AnimatorType;

    _mockPrefabManager = EldritchValheimTestScope.CreateUninitialized<PrefabManager>();
    _mockPieceManager = EldritchValheimTestScope.CreateUninitialized<PieceManager>();
    _mockCreatureManager = EldritchValheimTestScope.CreateUninitialized<CreatureManager>();

    _scope.Harmony.Patch(
      AccessTools.Method(typeof(Entry), nameof(Entry.LoadAssembly)),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchEntryLoadAssembly)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadAsset), new[] { typeof(string), typeof(Type) }),
      new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchLoadAssetInternal)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }),
      new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchGetSprite)));

    _scope.Harmony.Patch(
      AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(GetMockPrefabManager)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchCreateClonedPrefab)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchGetPrefab)));

    _scope.Harmony.Patch(
      AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(GetMockPieceManager)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPiece), new[] { typeof(CustomPiece) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchAddPiece)));

    _scope.Harmony.Patch(
      AccessTools.PropertyGetter(typeof(CreatureManager), nameof(CreatureManager.Instance)),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(GetMockCreatureManager)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(CreatureManager), nameof(CreatureManager.GetCreature), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchGetCreature)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(CreatureManager), nameof(CreatureManager.GetCreaturePrefab), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchGetCreaturePrefab)));
    _scope.Harmony.Patch(
      AccessTools.Method(typeof(CreatureManager), nameof(CreatureManager.AddCreature), new[] { typeof(CustomCreature) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchAddCreature)));

    // Keep Valheim MonoBehaviours from touching missing scene singletons when added.
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Humanoid), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "OnEnable"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZSyncTransform), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZSyncAnimation), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(MonsterAI), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(BaseAI), "OnEnable"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDrone_MonsterAI), nameof(XenoDrone_MonsterAI.SetupXeno)), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(CharacterAnimEvent), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Piece), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Tameable), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(ItemDrop), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneSpawnHandler), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "Awake"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "OnEnable"), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Inventory), nameof(Inventory.AddItem), new[] { typeof(ItemDrop.ItemData) }), prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchInventoryAddItem)));
    _scope.Harmony.Patch(
      AccessTools.Constructor(typeof(CustomPiece), new[] { typeof(GameObject), typeof(bool), typeof(Jotunn.Configs.PieceConfig) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchCustomPieceCtor)));
    _scope.Harmony.Patch(
      AccessTools.Constructor(typeof(CustomCreature), new[] { typeof(GameObject), typeof(bool), typeof(Jotunn.Configs.CreatureConfig) }),
      prefix: new HarmonyMethod(typeof(EldritchPrefabRegistryTests), nameof(PatchCustomCreatureCtor)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void UpdateSpawnConfig_CopiesValuesFromConfigToBothSpawnConfigs()
  {
    EldritchBepinExXenoDroneConfig.BiomeSpawn.Value = Heightmap.Biome.Mountain;
    EldritchBepinExXenoDroneConfig.BiomesAlwaysSpawn.Value = Heightmap.Biome.AshLands;
    EldritchBepinExXenoDroneConfig.SpawnChance.Value = 33f;
    EldritchBepinExXenoDroneConfig.MinGroupSize.Value = 2;
    EldritchBepinExXenoDroneConfig.MaxGroupSize.Value = 6;
    EldritchBepinExXenoDroneConfig.SpawnInterval.Value = 450f;
    EldritchBepinExXenoDroneConfig.SpawnAtDay.Value = false;
    EldritchBepinExXenoDroneConfig.SpawnAtNight.Value = true;
    EldritchBepinExXenoDroneConfig.MaxAltitude.Value = 2222f;
    EldritchBepinExXenoDroneConfig.MinAltitude.Value = 15f;
    EldritchBepinExXenoDroneConfig.HuntPlayer.Value = false;
    EldritchBepinExXenoDroneConfig.MaxLevel.Value = 7;

    EldritchPrefabRegistry.UpdateSpawnConfig();

    var globalCfg = EldritchPrefabRegistry.xenoGlobalModifierSpawnConfig;
    Assert.That(globalCfg.Name, Is.EqualTo(EldritchPrefabRegistry.droneConfigName));
    Assert.That(globalCfg.Biome, Is.EqualTo(Heightmap.Biome.Mountain));
    Assert.That(globalCfg.SpawnChance, Is.EqualTo(33f));
    Assert.That(globalCfg.MinGroupSize, Is.EqualTo(2));
    Assert.That(globalCfg.MaxGroupSize, Is.EqualTo(6));
    Assert.That(globalCfg.SpawnInterval, Is.EqualTo(450f));
    Assert.That(globalCfg.SpawnAtDay, Is.False);
    Assert.That(globalCfg.SpawnAtNight, Is.True);
    Assert.That(globalCfg.MaxAltitude, Is.EqualTo(2222f));
    Assert.That(globalCfg.MinAltitude, Is.EqualTo(15f));
    Assert.That(globalCfg.HuntPlayer, Is.False);
    Assert.That(globalCfg.MaxLevel, Is.EqualTo(7));

    var noModCfg = EldritchPrefabRegistry.xenoNoModifierSpawnConfig;
    Assert.That(noModCfg.Biome, Is.EqualTo(Heightmap.Biome.AshLands));
    Assert.That(noModCfg.SpawnChance, Is.EqualTo(33f));
    Assert.That(noModCfg.MaxLevel, Is.EqualTo(7));
  }

  [Test]
  public void LoadAssemblies_WhenBundleNullOrPresent_HandlesBothPaths()
  {
    EldritchPrefabRegistry.assetBundle = null!;
    EldritchPrefabRegistry.Sprites = null!;
    _mockBundleFromEntry = null;

    EldritchPrefabRegistry.LoadAssemblies();
    Assert.That(_entryLoadCalls, Is.EqualTo(1));
    Assert.That(EldritchPrefabRegistry.assetBundle, Is.Null);
    Assert.That(EldritchPrefabRegistry.Sprites, Is.Null);

    _bundleAtlas = CreateFakeSpriteAtlas();
    _mockBundleFromEntry = CreateFakeAssetBundle();

    EldritchPrefabRegistry.LoadAssemblies();
    Assert.That(_entryLoadCalls, Is.EqualTo(2));
    Assert.That(EldritchPrefabRegistry.assetBundle, Is.SameAs(_mockBundleFromEntry));
    Assert.That(EldritchPrefabRegistry.Sprites, Is.SameAs(_bundleAtlas));

    // When assetBundle is already cached, Entry.LoadAssembly is not called again.
    EldritchPrefabRegistry.LoadAssemblies();
    Assert.That(_entryLoadCalls, Is.EqualTo(2));
  }

  [Test]
  public void RegisterPlaceableAlien_NullGuards_SkipRegistration()
  {
    EldritchPrefabRegistry.assetBundle = null!;
    EldritchPrefabRegistry.RegisterPlaceableAlien();
    Assert.That(AddedPieces, Is.Empty);

    EldritchPrefabRegistry.assetBundle = CreateFakeAssetBundle();
    _bundlePrefab = null;
    EldritchPrefabRegistry.RegisterPlaceableAlien();
    Assert.That(AddedPieces, Is.Empty);

    _bundlePrefab = new GameObject("drone_asset");
    _clonedPrefabResult = null;
    EldritchPrefabRegistry.RegisterPlaceableAlien();
    Assert.That(AddedPieces, Is.Empty);
  }

  [Test]
  public void RegisterPlaceableAlien_ValidBundleAndPrefab_AddsPieceAndComponents()
  {
    EldritchPrefabRegistry.assetBundle = CreateFakeAssetBundle();
    EldritchPrefabRegistry.Sprites = CreateFakeSpriteAtlas();
    _bundlePrefab = new GameObject("drone_asset");
    _clonedPrefabResult = new GameObject("Eldritch_XenoAdult_Piece");

    EldritchPrefabRegistry.RegisterPlaceableAlien();

    Assert.That(AddedPieces, Has.Count.EqualTo(1));
    Assert.That(_clonedPrefabResult.GetComponent<ZNetView>() != null, Is.True);
    Assert.That(_clonedPrefabResult.GetComponent<XenoDroneSpawnHandler>() != null, Is.True);
    var piece = _clonedPrefabResult.GetComponent<Piece>();
    Assert.That(piece != null, Is.True);
    Assert.That(piece.m_name, Is.EqualTo("Eldritch_XenoAdult_Piece"));
    Assert.That(piece.m_icon, Is.SameAs(_mockSprite));
  }

  [Test]
  public void OnConfigUpdateSpawnSettings_UpdatesSpawnConfigAndQueriesPrefabManager()
  {
    EldritchBepinExXenoDroneConfig.SpawnChance.Value = 88f;
    EldritchPrefabRegistry.OnConfigUpdateSpawnSettings();

    Assert.That(EldritchPrefabRegistry.xenoGlobalModifierSpawnConfig.SpawnChance, Is.EqualTo(88f));
    Assert.That(_getPrefabCalls, Is.EqualTo(1));
    Assert.That(_lastGetPrefabName, Is.EqualTo(EldritchPrefabRegistry.droneConfigName));
  }

  [Test]
  public void RegisterXenoSpawn_MissingAssetOrSeekerOrClone_ReturnsEarly()
  {
    EldritchPrefabRegistry.assetBundle = CreateFakeAssetBundle();

    _bundlePrefab = null;
    EldritchPrefabRegistry.RegisterXenoSpawn();
    Assert.That(AddedCreatures, Is.Empty);

    _bundlePrefab = new GameObject("drone_asset");
    _mockSeekerCreature = null;
    _mockSeekerPrefab = null;
    EldritchPrefabRegistry.RegisterXenoSpawn();
    Assert.That(AddedCreatures, Is.Empty);

    _mockSeekerPrefab = BuildSeekerPrefab();
    _clonedPrefabResult = null;
    EldritchPrefabRegistry.RegisterXenoSpawn();
    Assert.That(AddedCreatures, Is.Empty);
  }

  [Test]
  public void RegisterXenoSpawn_TameableEnabled_WiresHumanoidAnimEventTameableAndRegistersCreature()
  {
    EldritchPrefabRegistry.assetBundle = CreateFakeAssetBundle();
    EldritchBepinExXenoDroneConfig.IsTameable.Value = true;
    EldritchBepinExXenoDroneConfig.Enabled.Value = true;
    EldritchBepinExXenoDroneConfig.XenoHealth.Value = 321f;
    EldritchBepinExXenoDroneConfig.RunSpeed.Value = 18f;
    EldritchBepinExXenoDroneConfig.XenoSwimSpeed.Value = 9f;

    _bundlePrefab = new GameObject("drone_asset");
    _mockSeekerPrefab = BuildSeekerPrefab();
    var seekerHum = _mockSeekerPrefab.GetComponent<Humanoid>();
    _mockSeekerCreature = EldritchValheimTestScope.CreateUninitialized<CustomCreature>();
    EldritchValheimTestScope.SetAutoProperty(_mockSeekerCreature, nameof(CustomCreature.Prefab), _mockSeekerPrefab);

    _clonedPrefabResult = BuildXenoClonePrefab();

    EldritchPrefabRegistry.RegisterXenoSpawn();

    Assert.That(AddedCreatures, Has.Count.EqualTo(1));
    var hum = _clonedPrefabResult.GetComponent<Humanoid>();
    var nv = _clonedPrefabResult.GetComponent<ZNetView>();
    var ai = _clonedPrefabResult.GetComponent<XenoDrone_MonsterAI>();
    var syncAnim = _clonedPrefabResult.GetComponent<ZSyncAnimation>();
    var tameable = _clonedPrefabResult.GetComponent<Tameable>();
    var animEvent = _clonedPrefabResult.GetComponentInChildren<CharacterAnimEvent>();

    Assert.That(nv.m_type, Is.EqualTo(ZDO.ObjectType.Default));
    Assert.That(nv.m_persistent, Is.False);
    Assert.That(hum.m_health, Is.EqualTo(321f));
    Assert.That(hum.m_runSpeed, Is.EqualTo(18f));
    Assert.That(hum.m_swimSpeed, Is.EqualTo(9f));
    Assert.That(hum.m_deathEffects, Is.SameAs(seekerHum.m_deathEffects));
    Assert.That(hum.m_critHitEffects, Is.SameAs(seekerHum.m_critHitEffects));
    Assert.That(hum.m_eye != null && hum.m_eye.name == "EyePos", Is.True);
    Assert.That(EldritchValheimTestScope.GetField<CharacterAnimEvent>(hum, "m_animEvent"), Is.SameAs(animEvent));
    Assert.That(
      EldritchValheimTestScope.GetField<object>(syncAnim, "m_animator"),
      Is.SameAs(EldritchValheimTestScope.GetField<object>(hum, "m_animator")));

    Assert.That(tameable != null, Is.True);
    Assert.That(tameable.m_commandable, Is.True);
    Assert.That(EldritchValheimTestScope.GetField<MonsterAI>(tameable, "m_monsterAI"), Is.SameAs(ai));
    Assert.That(EldritchValheimTestScope.GetField<MonsterAI>(hum, "m_tameableMonsterAI"), Is.SameAs(ai));

    Assert.That(EldritchValheimTestScope.GetField<bool>(ai, "m_huntPlayer"), Is.True);
    Assert.That(ai.m_enableHuntPlayer, Is.True);
    Assert.That(animEvent.m_feets, Has.Length.EqualTo(2));
    var leftGoal = Enum.Parse(EldritchValheimTestScope.AvatarIKGoalType, "LeftFoot");
    var rightGoal = Enum.Parse(EldritchValheimTestScope.AvatarIKGoalType, "RightFoot");
    var goals = new[]
    {
      EldritchValheimTestScope.GetField<object>(animEvent.m_feets[0], "m_ikHandle"),
      EldritchValheimTestScope.GetField<object>(animEvent.m_feets[1], "m_ikHandle")
    };
    Assert.That(goals, Is.EquivalentTo(new[] { leftGoal, rightGoal }));
  }

  [Test]
  public void RegisterXenoSpawn_FallbackSeekerPrefabAndDisabledSpawn_DoesNotAddTameable()
  {
    EldritchPrefabRegistry.assetBundle = CreateFakeAssetBundle();
    EldritchBepinExXenoDroneConfig.IsTameable.Value = false;
    EldritchBepinExXenoDroneConfig.Enabled.Value = false;

    _bundlePrefab = new GameObject("drone_asset");
    _mockSeekerCreature = null;
    _mockSeekerPrefab = BuildSeekerPrefab();
    _clonedPrefabResult = BuildXenoClonePrefab();

    EldritchPrefabRegistry.RegisterXenoSpawn();

    Assert.That(AddedCreatures, Has.Count.EqualTo(1));
    Assert.That(_clonedPrefabResult.GetComponent<Tameable>() == null, Is.True);
  }

  [Test]
  public void UpdateDamage_MapsConfiguredValues()
  {
    EldritchBepinExXenoDroneConfig.attackDamageArmsSlash.Value = 11f;
    EldritchBepinExXenoDroneConfig.attackDamageArmsPierce.Value = 12f;
    EldritchBepinExXenoDroneConfig.attackDamageBloodAcid.Value = 13f;
    EldritchBepinExXenoDroneConfig.attackDamageTailPierce.Value = 14f;
    EldritchBepinExXenoDroneConfig.attackDamageTailSlash.Value = 15f;

    EldritchPrefabRegistry.UpdateDamage();

    Assert.That(EldritchPrefabRegistry.XenoDroneArmDamage.m_slash, Is.EqualTo(11f));
    Assert.That(EldritchPrefabRegistry.XenoDroneArmDamage.m_pierce, Is.EqualTo(12f));
    Assert.That(EldritchPrefabRegistry.XenoDroneBloodDamage.m_poison, Is.EqualTo(13f));
    Assert.That(EldritchPrefabRegistry.XenoDroneTailDamage.m_pierce, Is.EqualTo(14f));
    Assert.That(EldritchPrefabRegistry.XenoDroneTailDamage.m_slash, Is.EqualTo(15f));
  }

  [Test]
  public void AddWeaponItemsToXenoInventory_AddsArmAndTailWeaponsWithConfiguredDamage()
  {
    EldritchPrefabRegistry.Sprites = CreateFakeSpriteAtlas();
    EldritchPrefabRegistry.XenoDroneArmDamage = new HitData.DamageTypes { m_slash = 7f, m_pierce = 8f };
    EldritchPrefabRegistry.XenoDroneTailDamage = new HitData.DamageTypes { m_slash = 9f, m_pierce = 10f };

    var go = new GameObject("xeno_hum");
    var humanoid = go.AddComponent<Humanoid>();
    EldritchValheimTestScope.SetField(humanoid, "m_inventory", EldritchValheimTestScope.CreateUninitialized<Inventory>());

    EldritchPrefabRegistry.AddWeaponItemsToXenoInventory(humanoid);

    Assert.That(CapturedInventoryItems, Has.Count.EqualTo(2));
    Assert.That(CapturedInventoryItems[0].m_shared.m_name, Is.EqualTo("xeno_arms_weapon"));
    Assert.That(CapturedInventoryItems[0].m_shared.m_damages.m_slash, Is.EqualTo(7f));
    Assert.That(CapturedInventoryItems[0].m_shared.m_icons[0], Is.SameAs(_mockSprite));
    Assert.That(CapturedInventoryItems[1].m_shared.m_name, Is.EqualTo("xeno_tail_weapon"));
    Assert.That(CapturedInventoryItems[1].m_shared.m_damages.m_pierce, Is.EqualTo(10f));
    Assert.That(CapturedInventoryItems[1].m_shared.m_icons[0], Is.SameAs(_mockSprite));
  }

  [Test]
  public void RegisterAllPrefabs_UpdatesDamage()
  {
    EldritchBepinExXenoDroneConfig.attackDamageBloodAcid.Value = 44f;
    EldritchPrefabRegistry.RegisterAllPrefabs();
    Assert.That(EldritchPrefabRegistry.XenoDroneBloodDamage.m_poison, Is.EqualTo(44f));
  }

  [Test]
  public void RegisterAllCreatures_LoadsAssembliesAndRegistersSpawn()
  {
    _bundleAtlas = CreateFakeSpriteAtlas();
    _bundlePrefab = new GameObject("drone_asset");
    _mockBundleFromEntry = CreateFakeAssetBundle();
    EldritchPrefabRegistry.assetBundle = null!;
    _mockSeekerPrefab = BuildSeekerPrefab();
    _clonedPrefabResult = BuildXenoClonePrefab();

    EldritchPrefabRegistry.RegisterAllCreatures();

    Assert.That(EldritchPrefabRegistry.assetBundle, Is.SameAs(_mockBundleFromEntry));
    Assert.That(EldritchPrefabRegistry.Sprites, Is.SameAs(_bundleAtlas));
    Assert.That(AddedCreatures, Has.Count.EqualTo(1));
  }

  private static GameObject BuildSeekerPrefab()
  {
    var go = new GameObject("Seeker");
    var hum = go.AddComponent<Humanoid>();
    hum.m_deathEffects = new EffectList();
    hum.m_dropEffects = new EffectList();
    hum.m_waterEffects = new EffectList();
    hum.m_critHitEffects = new EffectList();
    return go;
  }

  private GameObject BuildXenoClonePrefab()
  {
    var go = new GameObject("Eldritch_XenoAdult_Creature");
    var eye = new GameObject("EyePos");
    eye.transform.SetParent(go.transform, false);

    var animGo = new GameObject("Visual");
    animGo.transform.SetParent(go.transform, false);
    animGo.AddComponent(_animatorType);

    var neck = new GameObject("NeckPivot");
    neck.transform.SetParent(animGo.transform, false);

    var leftParent = new GameObject("leg_l_hip");
    leftParent.transform.SetParent(animGo.transform, false);
    var leftFoot = new GameObject("foot_l");
    leftFoot.transform.SetParent(leftParent.transform, false);
    var leftCol = leftFoot.AddComponent<BoxCollider>();

    var rightParent = new GameObject("leg_r_hip");
    rightParent.transform.SetParent(animGo.transform, false);
    var rightFoot = new GameObject("foot_r");
    rightFoot.transform.SetParent(rightParent.transform, false);
    var rightCol = rightFoot.AddComponent<BoxCollider>();

    var animCtrl = animGo.AddComponent<XenoAnimationController>();
    animCtrl.neckPivot = neck.transform;
    animCtrl.footColliders = new HashSet<Collider> { leftCol, rightCol };
    return go;
  }

  private static AssetBundle CreateFakeAssetBundle()
  {
    var ab = EldritchValheimTestScope.CreateUninitialized<AssetBundle>();
    EldritchValheimTestScope.MarkNativeAlive(ab);
    return ab;
  }

  private static SpriteAtlas CreateFakeSpriteAtlas()
  {
    var sa = EldritchValheimTestScope.CreateUninitialized<SpriteAtlas>();
    EldritchValheimTestScope.MarkNativeAlive(sa);
    return sa;
  }

  private static bool Skip() => false;

  private static bool PatchEntryLoadAssembly(ref AssetBundle? __result)
  {
    _entryLoadCalls++;
    __result = _mockBundleFromEntry;
    return false;
  }

  private static bool PatchLoadAssetInternal(string name, Type type, ref UnityEngine.Object? __result)
  {
    if (type == typeof(SpriteAtlas) && name == "icons")
    {
      __result = _bundleAtlas;
      return false;
    }
    if (type == typeof(GameObject) && name == EldritchPrefabRegistry.droneAssetName)
    {
      __result = _bundlePrefab;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool PatchGetSprite(string name, ref Sprite? __result)
  {
    __result = _mockSprite;
    return false;
  }

  private static bool GetMockPrefabManager(ref PrefabManager __result)
  {
    __result = _mockPrefabManager;
    return false;
  }

  private static bool PatchCreateClonedPrefab(ref GameObject? __result)
  {
    __result = _clonedPrefabResult;
    return false;
  }

  private static bool PatchGetPrefab(string name, ref GameObject? __result)
  {
    _getPrefabCalls++;
    _lastGetPrefabName = name;
    __result = _clonedPrefabResult;
    return false;
  }

  private static bool GetMockPieceManager(ref PieceManager __result)
  {
    __result = _mockPieceManager;
    return false;
  }

  private static bool PatchAddPiece(CustomPiece customPiece)
  {
    AddedPieces.Add(customPiece);
    return false;
  }

  private static bool GetMockCreatureManager(ref CreatureManager __result)
  {
    __result = _mockCreatureManager;
    return false;
  }

  private static bool PatchGetCreature(ref CustomCreature? __result)
  {
    __result = _mockSeekerCreature;
    return false;
  }

  private static bool PatchGetCreaturePrefab(ref GameObject? __result)
  {
    __result = _mockSeekerPrefab;
    return false;
  }

  private static bool PatchAddCreature(CustomCreature customCreature)
  {
    AddedCreatures.Add(customCreature);
    return false;
  }

  private static bool PatchInventoryAddItem(ItemDrop.ItemData item, ref bool __result)
  {
    CapturedInventoryItems.Add(item);
    __result = true;
    return false;
  }

  private static bool PatchCustomPieceCtor() => false;
  private static bool PatchCustomCreatureCtor() => false;
}
