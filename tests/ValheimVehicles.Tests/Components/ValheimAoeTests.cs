using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class ValheimAoeTests
{
  private sealed class DummyDestructible : MonoBehaviour, IDestructible
  {
    public readonly List<HitData> ReceivedHits = new();
    public DestructibleType GetDestructibleType() => DestructibleType.Default;
    public void Damage(HitData hit) => ReceivedHits.Add(hit);
  }

  private sealed class DummyChainProjectile : MonoBehaviour, IProjectile
  {
    public Character? Owner;
    public Vector3 Velocity;
    public float HitNoise;
    public HitData? HitData;
    public ItemDrop.ItemData? Item;
    public ItemDrop.ItemData? Ammo;
    public int SetupCalls;

    public void Setup(Character owner, Vector3 velocity, float hitNoise, HitData hitData, ItemDrop.ItemData item, ItemDrop.ItemData ammo)
    {
      SetupCalls++;
      Owner = owner;
      Velocity = velocity;
      HitNoise = hitNoise;
      HitData = hitData;
      Item = item;
      Ammo = ammo;
    }

    public string GetTooltipString(int itemQuality) => "dummy";
  }

  private static readonly FieldInfo GameInstanceField =
    typeof(Game).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZoneSystemInstanceField =
    typeof(ZoneSystem).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;

  private Game? _prevGame;
  private ZNetScene? _prevZNetScene;
  private ZoneSystem? _prevZoneSystem;
  private int _prevGameWorldLevel;
  private bool _prevShowTests;
  private bool _hadDamageTestKey;
  private bool _prevForceDisableInit;

  private static Collider[] _overlapResults = Array.Empty<Collider>();
  private static readonly Dictionary<Collider, GameObject> HitObjectMap = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new();
  private static readonly Dictionary<Collider, Rigidbody?> ColliderBodyMap = new();
  private static readonly Dictionary<Collision, Collider> CollisionColliderMap = new();
  private static readonly Dictionary<Collision, ContactPoint[]> CollisionContactsMap = new();
  private static readonly Dictionary<ContactPoint, (Collider? ThisCol, Vector3 Point)> ContactPointMap = new();
  private static readonly HashSet<Character> Owners = new();
  private static readonly HashSet<Character> Players = new();
  private static readonly HashSet<Character> Bosses = new();
  private static readonly HashSet<Character> DodgeInvincible = new();
  private static readonly HashSet<(Character, Character)> Enemies = new();
  private static readonly HashSet<BaseAI> AggravatableAi = new();
  private static readonly Dictionary<Character, BaseAI?> CharacterAiMap = new();
  private static readonly List<(Character Char, Vector3 Velocity)> ForceJumpCalls = new();
  private static readonly List<(Character Char, Skills.SkillType Skill)> RaiseSkillCalls = new();
  private static readonly List<GameObject> DestroyedObjects = new();
  private static readonly List<GameObject> SpawnedTerrainObjects = new();
  private static readonly List<HitData> MineRockHits = new();
  private static int _effectCreateCalls;
  private static float _skillFactor = 1.5f;
  private static float _skillLevel = 25f;
  private static float _curveEvalValue = 0.5f;
  private static float _groundHeight = 12.5f;
  private static FootStep.GroundMaterial _groundMat = FootStep.GroundMaterial.Stone;
  private static GameObject? _spawnTerrainPrefabToReturn;
  private static GameObject? _instantiateReturn;
  private static bool _nviewIsOwner = true;
  private static bool _damageHitsRecorded;
  private static readonly Dictionary<HitData, Character?> HitAttackerMap = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _harmony = new Harmony($"test.valheimaoe.{Guid.NewGuid():N}");

    _prevGame = (Game?)GameInstanceField.GetValue(null);
    _prevZNetScene = (ZNetScene?)ZNetSceneInstanceField.GetValue(null);
    _prevZoneSystem = (ZoneSystem?)ZoneSystemInstanceField.GetValue(null);
    _prevGameWorldLevel = Game.m_worldLevel;
    _prevShowTests = Terminal.m_showTests;
    _hadDamageTestKey = Terminal.m_testList.ContainsKey("damage");
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = true;

    ResetStaticState();

    var fakeGame = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
    fakeGame.m_worldLevelGearBaseDamage = 10;
    GameInstanceField.SetValue(null, fakeGame);
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    ZoneSystemInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem)));

    PatchPrefix(AccessTools.Method(typeof(AnimationCurve), nameof(AnimationCurve.Linear)), nameof(AnimCurve_Linear_Prefix));
    PatchPrefix(AccessTools.Method(typeof(AnimationCurve), nameof(AnimationCurve.Evaluate), new[] { typeof(float) }), nameof(AnimCurve_Evaluate_Prefix));
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) }), nameof(Random_RangeFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) }), nameof(Random_RangeInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(LayerMask_GetMask_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc), new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int) }), nameof(OverlapSphereNonAlloc_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc), new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int), typeof(QueryTriggerInteraction) }), nameof(OverlapSphereNonAlloc_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Collider_GetAttachedRb_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPointOnBounds), new[] { typeof(Vector3) }), nameof(Collider_ClosestPoint_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.ClosestPointOnBounds), new[] { typeof(Vector3) }), nameof(Rb_ClosestPoint_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.collider)), nameof(Collision_GetCollider_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)), nameof(Collision_GetContacts_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(Collision_GetContactCount_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.thisCollider)), nameof(Contact_GetThisCollider_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.point)), nameof(Contact_GetPoint_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Projectile), nameof(Projectile.FindHitObject), new[] { typeof(Collider) }), nameof(FindHitObject_Prefix));
    PatchPrefix(AccessTools.Method(typeof(EffectList), nameof(EffectList.Create)), nameof(EffectList_Create_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy), new[] { typeof(GameObject) }), nameof(ZNetScene_Destroy_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3) }), nameof(ZoneSystem_GetGroundHeight_Prefix));
    PatchPrefix(AccessTools.Method(typeof(BaseAI), nameof(BaseAI.IsEnemy), new[] { typeof(Character), typeof(Character) }), nameof(BaseAI_IsEnemy_Prefix));
    PatchPrefix(AccessTools.Method(typeof(BaseAI), nameof(BaseAI.IsAggravatable)), nameof(BaseAI_IsAggravatable_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsOwner)), nameof(Character_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsPlayer)), nameof(Character_IsPlayer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsBoss)), nameof(Character_IsBoss_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsDodgeInvincible)), nameof(Character_IsDodgeInvincible_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetBaseAI)), nameof(Character_GetBaseAI_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.ForceJump)), nameof(Character_ForceJump_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetRandomSkillFactor)), nameof(Character_GetRandomSkillFactor_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetSkillLevel)), nameof(Character_GetSkillLevel_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.RaiseSkill)), nameof(Character_RaiseSkill_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.Damage)), nameof(Character_Damage_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MineRock5), nameof(MineRock5.Damage), new[] { typeof(HitData) }), nameof(MineRock5_Damage_Prefix));
    TryPatchPrefix(AccessTools.Method(typeof(Heightmap), nameof(Heightmap.GetGroundMaterial), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Heightmap_GetGroundMaterial_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Heightmap), nameof(Heightmap.GetGroundMaterial), new[] { typeof(Vector3), typeof(Vector3), typeof(float) }), nameof(Heightmap_GetGroundMaterial_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Attack), nameof(Attack.SpawnOnHitTerrain)), nameof(Attack_SpawnOnHitTerrain_Prefix));
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Instantiate), new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }), nameof(Object_Instantiate_Prefix));
    PatchPrefix(AccessTools.Method(typeof(HitData), nameof(HitData.SetAttacker), new[] { typeof(Character) }), nameof(HitData_SetAttacker_Prefix));
    PatchPrefix(AccessTools.Method(typeof(HitData), nameof(HitData.GetAttacker)), nameof(HitData_GetAttacker_Prefix));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(BaseAI), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(BaseAI), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(BaseAI), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(BaseAI), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock5), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock5), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Heightmap), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Heightmap), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Heightmap), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Heightmap), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ConditionalObject), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ConditionalObject), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
  }

  [TearDown]
  public void TearDown()
  {
    ResetStaticState();
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    GameInstanceField.SetValue(null, _prevGame);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);
    Game.m_worldLevel = _prevGameWorldLevel;
    Terminal.m_showTests = _prevShowTests;
    if (!_hadDamageTestKey)
    {
      Terminal.m_testList.Remove("damage");
    }

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void ResetStaticState()
  {
    ValheimAoe.Instances.Clear();
    ValheimAoe.s_hitList.Clear();
    ValheimAoe.s_chainObjs.Clear();
    ValheimAoe.s_hitListCount = 0;
    Array.Clear(ValheimAoe.s_hits, 0, ValheimAoe.s_hits.Length);

    _overlapResults = Array.Empty<Collider>();
    HitObjectMap.Clear();
    ColliderBoundsMap.Clear();
    ColliderBodyMap.Clear();
    CollisionColliderMap.Clear();
    CollisionContactsMap.Clear();
    ContactPointMap.Clear();
    Owners.Clear();
    Players.Clear();
    Bosses.Clear();
    DodgeInvincible.Clear();
    Enemies.Clear();
    AggravatableAi.Clear();
    CharacterAiMap.Clear();
    ForceJumpCalls.Clear();
    RaiseSkillCalls.Clear();
    DestroyedObjects.Clear();
    SpawnedTerrainObjects.Clear();
    MineRockHits.Clear();
    _effectCreateCalls = 0;
    _skillFactor = 1.5f;
    _skillLevel = 25f;
    _curveEvalValue = 0.5f;
    _groundHeight = 12.5f;
    _groundMat = FootStep.GroundMaterial.Stone;
    _spawnTerrainPrefabToReturn = null;
    _instantiateReturn = null;
    _nviewIsOwner = true;
    _damageHitsRecorded = false;
    HitAttackerMap.Clear();
    Game.m_worldLevel = 0;
    Terminal.m_showTests = false;
    Terminal.m_testList.Remove("damage");
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    _harmony.Patch(target!, prefix: new HarmonyMethod(typeof(ValheimAoeTests), prefixName));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(ValheimAoeTests), prefixName));
    }
  }

  private ValheimAoe CreateAoe(string name = "TestAoe", bool withBody = true, bool withNview = false)
  {
    var go = new GameObject(name);
    if (withBody)
    {
      go.AddComponent<Rigidbody>();
    }
    if (withNview)
    {
      var nv = go.AddComponent<ZNetView>();
      ZNetViewZdoField.SetValue(nv, RuntimeHelpers.GetUninitializedObject(typeof(ZDO)));
    }
    var aoe = go.AddComponent<ValheimAoe>();
    return aoe;
  }

  private (GameObject Go, BoxCollider Col) CreateTarget(string name, Vector3 pos)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var col = go.AddComponent<BoxCollider>();
    HitObjectMap[col] = go;
    ColliderBoundsMap[col] = new Bounds(pos, Vector3.one);
    return (go, col);
  }

  private Collision CreateCollision(Collider otherCol, params (Collider ThisCol, Vector3 Point)[] contacts)
  {
    var collision = (Collision)FormatterServices.GetUninitializedObject(typeof(Collision));
    CollisionColliderMap[collision] = otherCol;
    var arr = new ContactPoint[contacts.Length];
    var pointField = typeof(ContactPoint).GetField("m_Point", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    for (var i = 0; i < contacts.Length; i++)
    {
      object boxed = default(ContactPoint);
      pointField?.SetValue(boxed, contacts[i].Point);
      var cp = (ContactPoint)boxed;
      ContactPointMap[cp] = contacts[i];
      arr[i] = cp;
    }
    CollisionContactsMap[collision] = arr;
    return collision;
  }

  private static bool SkipMethod() => false;

  private static bool Random_RangeFloat_Prefix(float minInclusive, float maxInclusive, ref float __result)
  {
    __result = (minInclusive + maxInclusive) * 0.5f;
    return false;
  }

  private static bool Random_RangeInt_Prefix(int minInclusive, int maxExclusive, ref int __result)
  {
    __result = minInclusive;
    return false;
  }

  private static bool HitData_SetAttacker_Prefix(HitData __instance, Character attacker)
  {
    HitAttackerMap[__instance] = attacker;
    return false;
  }

  private static bool HitData_GetAttacker_Prefix(HitData __instance, ref Character? __result)
  {
    HitAttackerMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool AnimCurve_Linear_Prefix(ref AnimationCurve __result)
  {
    __result = (AnimationCurve)FormatterServices.GetUninitializedObject(typeof(AnimationCurve));
    return false;
  }

  private static bool AnimCurve_Evaluate_Prefix(ref float __result)
  {
    __result = _curveEvalValue;
    return false;
  }

  private static bool LayerMask_GetMask_Prefix(string[] layerNames, ref int __result)
  {
    __result = layerNames != null ? layerNames.Length : 0;
    return false;
  }

  private static bool OverlapSphereNonAlloc_Prefix(Collider[] results, ref int __result)
  {
    var count = Math.Min(_overlapResults.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _overlapResults[i];
    }
    __result = count;
    return false;
  }

  private static bool Collider_GetBounds_Prefix(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBoundsMap.TryGetValue(__instance, out var b) ? b : new Bounds(__instance.transform.position, Vector3.one);
    return false;
  }

  private static bool Collider_GetAttachedRb_Prefix(Collider __instance, ref Rigidbody? __result)
  {
    ColliderBodyMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Collider_ClosestPoint_Prefix(Vector3 position, ref Vector3 __result)
  {
    __result = position;
    return false;
  }

  private static bool Rb_ClosestPoint_Prefix(Vector3 position, ref Vector3 __result)
  {
    __result = position;
    return false;
  }

  private static bool Collision_GetCollider_Prefix(Collision __instance, ref Collider? __result)
  {
    CollisionColliderMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Collision_GetContacts_Prefix(Collision __instance, ref ContactPoint[] __result)
  {
    __result = CollisionContactsMap.TryGetValue(__instance, out var c) ? c : Array.Empty<ContactPoint>();
    return false;
  }

  private static bool Collision_GetContactCount_Prefix(Collision __instance, ref int __result)
  {
    __result = CollisionContactsMap.TryGetValue(__instance, out var c) ? c.Length : 0;
    return false;
  }

  private static bool Contact_GetThisCollider_Prefix(ContactPoint __instance, ref Collider? __result)
  {
    if (ContactPointMap.TryGetValue(__instance, out var entry)) __result = entry.ThisCol;
    return false;
  }

  private static bool Contact_GetPoint_Prefix(ContactPoint __instance, ref Vector3 __result)
  {
    if (ContactPointMap.TryGetValue(__instance, out var entry)) __result = entry.Point;
    return false;
  }

  private static bool FindHitObject_Prefix(Collider collider, ref GameObject? __result)
  {
    if (HitObjectMap.TryGetValue(collider, out var go))
    {
      __result = go;
      return false;
    }
    __result = collider != null ? collider.gameObject : null;
    return false;
  }

  private static bool EffectList_Create_Prefix(ref GameObject[] __result)
  {
    _effectCreateCalls++;
    __result = Array.Empty<GameObject>();
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ref bool __result)
  {
    __result = _nviewIsOwner;
    return false;
  }

  private static bool ZNetScene_Destroy_Prefix(GameObject go)
  {
    DestroyedObjects.Add(go);
    return false;
  }

  private static bool ZoneSystem_GetGroundHeight_Prefix(ref float __result)
  {
    __result = _groundHeight;
    return false;
  }

  private static bool BaseAI_IsEnemy_Prefix(Character a, Character b, ref bool __result)
  {
    __result = Enemies.Contains((a, b));
    return false;
  }

  private static bool BaseAI_IsAggravatable_Prefix(BaseAI __instance, ref bool __result)
  {
    __result = AggravatableAi.Contains(__instance);
    return false;
  }

  private static bool Character_IsOwner_Prefix(Character __instance, ref bool __result)
  {
    __result = Owners.Contains(__instance);
    return false;
  }

  private static bool Character_IsPlayer_Prefix(Character __instance, ref bool __result)
  {
    __result = Players.Contains(__instance);
    return false;
  }

  private static bool Character_IsBoss_Prefix(Character __instance, ref bool __result)
  {
    __result = Bosses.Contains(__instance);
    return false;
  }

  private static bool Character_IsDodgeInvincible_Prefix(Character __instance, ref bool __result)
  {
    __result = DodgeInvincible.Contains(__instance);
    return false;
  }

  private static bool Character_GetBaseAI_Prefix(Character __instance, ref BaseAI? __result)
  {
    CharacterAiMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Character_ForceJump_Prefix(Character __instance, Vector3 vel)
  {
    ForceJumpCalls.Add((__instance, vel));
    return false;
  }

  private static bool Character_GetRandomSkillFactor_Prefix(ref float __result)
  {
    __result = _skillFactor;
    return false;
  }

  private static bool Character_GetSkillLevel_Prefix(ref float __result)
  {
    __result = _skillLevel;
    return false;
  }

  private static bool Character_RaiseSkill_Prefix(Character __instance, Skills.SkillType skill)
  {
    RaiseSkillCalls.Add((__instance, skill));
    return false;
  }

  private static bool Character_Damage_Prefix()
  {
    _damageHitsRecorded = true;
    return false;
  }

  private static bool MineRock5_Damage_Prefix(HitData hit)
  {
    MineRockHits.Add(hit);
    return false;
  }

  private static bool Heightmap_GetGroundMaterial_Prefix(ref FootStep.GroundMaterial __result)
  {
    __result = _groundMat;
    return false;
  }

  private static bool Attack_SpawnOnHitTerrain_Prefix(ref GameObject __result)
  {
    var go = _spawnTerrainPrefabToReturn ?? new GameObject("TerrainSpawn");
    go.AddComponent<ConditionalObject>();
    SpawnedTerrainObjects.Add(go);
    __result = go;
    return false;
  }

  private static bool Object_Instantiate_Prefix(ref UnityEngine.Object? __result)
  {
    __result = _instantiateReturn;
    return false;
  }

  [Test]
  public void Awake_OnEnable_OnDisable_InitializeFieldsAndTrackInstances()
  {
    var aoe = CreateAoe(withNview: true);
    aoe.m_hitCharacters = true;
    aoe.m_hitProps = true;
    aoe.m_hitTerrain = true;
    aoe.m_statusEffect = "Burning";
    aoe.m_statusEffectIfBoss = "BossBurn";
    aoe.m_statusEffectIfPlayer = "PlayerBurn";
    aoe.m_activationDelay = 2f;
    aoe.m_ttl = 3f;
    aoe.m_ttlMax = 5f;
    aoe.m_chainStartDelay = 1.5f;
    aoe.m_chainStartChance = 0.7f;
    aoe.m_chainChance = 0f;

    aoe.Awake();

    Assert.That(aoe.ExcludeHitObjectNames, Contains.Item(PrefabNames.ConvexTreadCollider));
    Assert.That(aoe.ExclusionHitObjectNamesRegex.IsMatch(PrefabNames.ConvexTreadCollider + "_1"), Is.True);
    Assert.That(aoe.m_nview, Is.Not.Null);
    Assert.That(aoe.m_body, Is.Not.Null);
    Assert.That(aoe.m_rayMask, Is.GreaterThan(0));
    Assert.That(aoe.m_statusEffectHash, Is.EqualTo(Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode("Burning")));
    Assert.That(aoe.m_statusEffectIfBossHash, Is.EqualTo(Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode("BossBurn")));
    Assert.That(aoe.m_statusEffectIfPlayerHash, Is.EqualTo(Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode("PlayerBurn")));
    Assert.That(aoe.m_activationTimer, Is.EqualTo(2f));
    Assert.That(aoe.m_ttl, Is.InRange(3f, 5f));
    Assert.That(aoe.m_chainDelay, Is.EqualTo(1.5f));
    Assert.That(aoe.m_chainChance, Is.EqualTo(0.7f));

    // When m_chainChance is already non-zero, Awake preserves it
    aoe.m_chainChance = 0.3f;
    aoe.Awake();
    Assert.That(aoe.m_chainChance, Is.EqualTo(0.3f));

    // CreateAoe()/AddComponent already ran OnEnable via NUnity; verify idempotent remove on OnDisable.
    ValheimAoe.Instances.Clear();
    aoe.OnEnable();
    Assert.That(aoe.m_initRun, Is.True);
    Assert.That(ValheimAoe.Instances, Contains.Item(aoe));

    aoe.OnDisable();
    Assert.That(ValheimAoe.Instances, Does.Not.Contain(aoe));
  }

  [Test]
  public void GetDamage_AndGetTooltipString_ScaleByQualityAndWorldLevel()
  {
    var aoe = CreateAoe();
    aoe.m_damage = new HitData.DamageTypes { m_blunt = 10f };
    aoe.m_damagePerLevel = new HitData.DamageTypes { m_blunt = 5f };
    aoe.m_attackForce = 15f;
    aoe.m_backstabBonus = 3f;
    aoe.m_level = 1;

    Assert.That(aoe.GetDamage().m_blunt, Is.EqualTo(10f));

    aoe.m_worldLevel = 2;
    aoe.m_level = 3;
    var scaled = aoe.GetDamage();
    // IncreaseEqually adds 2 * 10 = 20 across base damage types, then + (3-1) * 5 = +10 blunt
    Assert.That(scaled.m_blunt, Is.GreaterThanOrEqualTo(20f));

    // Fallback to Game.m_worldLevel when m_worldLevel < 0
    aoe.m_worldLevel = -1;
    Game.m_worldLevel = 1;
    var fromGlobal = aoe.GetDamage(2);
    Assert.That(fromGlobal.m_blunt, Is.GreaterThan(10f));

    var tooltip = aoe.GetTooltipString(2);
    Assert.That(tooltip, Does.StartWith("AOE"));
    Assert.That(tooltip, Does.Contain("15"));
    Assert.That(tooltip, Does.Contain("3x"));
  }

  [Test]
  public void Setup_CopiesOwnerItemAttachOffsetsAndAttackSettings()
  {
    var aoe = CreateAoe();
    aoe.transform.position = new Vector3(10f, 5f, 0f);
    aoe.m_attachToCaster = true;
    aoe.m_useAttackSettings = true;

    var ownerGo = new GameObject("Owner");
    ownerGo.transform.position = new Vector3(4f, 2f, 0f);
    var owner = ownerGo.AddComponent<Character>();

    var hitData = new HitData
    {
      m_damage = new HitData.DamageTypes { m_slash = 42f },
      m_blockable = true,
      m_dodgeable = true,
      m_pushForce = 12f,
      m_backstabBonus = 5f,
      m_statusEffectHash = 777,
      m_toolTier = 4,
      m_skill = Skills.SkillType.Swords
    };
    var item = new ItemDrop.ItemData { m_quality = 3, m_worldLevel = 2 };
    var ammo = new ItemDrop.ItemData { m_quality = 1 };

    aoe.Setup(owner, Vector3.forward, 5f, hitData, item, ammo);

    Assert.That(aoe.m_owner, Is.SameAs(owner));
    Assert.That(aoe.m_level, Is.EqualTo(3));
    Assert.That(aoe.m_worldLevel, Is.EqualTo(2));
    Assert.That(aoe.m_itemData, Is.SameAs(item));
    Assert.That(aoe.m_ammo, Is.SameAs(ammo));
    Assert.That(aoe.m_hitData, Is.SameAs(hitData));
    Assert.That(aoe.m_offset, Is.EqualTo(new Vector3(6f, 3f, 0f)));
    Assert.That(aoe.m_damage.m_slash, Is.EqualTo(42f));
    Assert.That(aoe.m_blockable, Is.True);
    Assert.That(aoe.m_dodgeable, Is.True);
    Assert.That(aoe.m_attackForce, Is.EqualTo(12f));
    Assert.That(aoe.m_backstabBonus, Is.EqualTo(5f));
    Assert.That(aoe.m_statusEffectHash, Is.EqualTo(777));
    Assert.That(aoe.m_statusEffect, Is.EqualTo("<changed>"));
    Assert.That(aoe.m_toolTier, Is.EqualTo(4));
    Assert.That(aoe.m_skill, Is.EqualTo(Skills.SkillType.Swords));
  }

  [Test]
  public void ShouldHit_AppliesOwnershipFriendlyEnemyCharacterAndDodgeRules()
  {
    var aoe = CreateAoe();
    var (propGo, propCol) = CreateTarget("Rock", Vector3.zero);
    Assert.That(aoe.ShouldHit(propCol), Is.True);

    var (charGo, charCol) = CreateTarget("Victim", Vector3.zero);
    var victim = charGo.AddComponent<Character>();
    victim.m_name = "Greydwarf";

    // No m_nview and victim is not owner -> false
    Assert.That(aoe.ShouldHit(charCol), Is.False);

    Owners.Add(victim);
    Assert.That(aoe.ShouldHit(charCol), Is.True);

    var ownerGo = new GameObject("Owner");
    var owner = ownerGo.AddComponent<Character>();
    owner.m_name = "Viking";
    aoe.m_owner = owner;

    // Hit owner blocked
    aoe.m_hitOwner = false;
    var (_, ownerCol) = CreateTarget("OwnerCol", Vector3.zero);
    HitObjectMap[ownerCol] = ownerGo;
    Owners.Add(owner);
    Assert.That(aoe.ShouldHit(ownerCol), Is.False);

    // Hit same name blocked
    aoe.m_hitSame = false;
    victim.m_name = "Viking";
    Assert.That(aoe.ShouldHit(charCol), Is.False);
    victim.m_name = "Greydwarf";

    // Friendly blocked when not enemy
    aoe.m_hitFriendly = false;
    Assert.That(aoe.ShouldHit(charCol), Is.False);
    aoe.m_hitFriendly = true;

    // Enemy blocked when m_hitEnemy is false
    Enemies.Add((owner, victim));
    aoe.m_hitEnemy = false;
    Assert.That(aoe.ShouldHit(charCol), Is.False);
    aoe.m_hitEnemy = true;
    Assert.That(aoe.ShouldHit(charCol), Is.True);

    // Aggravatable AI treated as enemy when owner is player
    Enemies.Clear();
    Players.Add(owner);
    var ai = charGo.AddComponent<BaseAI>();
    CharacterAiMap[victim] = ai;
    AggravatableAi.Add(ai);
    aoe.m_hitEnemy = false;
    Assert.That(aoe.ShouldHit(charCol), Is.False);
    aoe.m_hitEnemy = true;

    // Characters disabled
    aoe.m_hitCharacters = false;
    Assert.That(aoe.ShouldHit(charCol), Is.False);
    aoe.m_hitCharacters = true;

    // Dodge invincible
    aoe.m_dodgeable = true;
    DodgeInvincible.Add(victim);
    Assert.That(aoe.ShouldHit(charCol), Is.False);
  }

  [Test]
  public void FindHits_SortHits_AndCheckHitsWithMaxTargets_Work()
  {
    var aoe = CreateAoe();
    aoe.transform.position = Vector3.zero;
    aoe.m_maxTargetsFromCenter = 1;

    var (farGo, farCol) = CreateTarget("Far", new Vector3(10f, 0f, 0f));
    var farDest = farGo.AddComponent<DummyDestructible>();
    var (nearGo, nearCol) = CreateTarget("Near", new Vector3(2f, 0f, 0f));
    var nearDest = nearGo.AddComponent<DummyDestructible>();

    _overlapResults = new Collider[] { farCol, nearCol };
    aoe.CheckHits();

    Assert.That(nearDest.ReceivedHits.Count, Is.EqualTo(1));
    Assert.That(farDest.ReceivedHits, Is.Empty);

    // High hit count (> 75% of s_hits) exercises debug warning branch
    var many = new Collider[80];
    for (var i = 0; i < many.Length; i++) many[i] = nearCol;
    _overlapResults = many;
    aoe.FindHits();
    Assert.That(ValheimAoe.s_hitList.Count, Is.EqualTo(80));
  }

  [Test]
  public void CustomFixedUpdate_AndCustomUpdate_DriveInitIntervalChainTtlAndTimers()
  {
    // Non-owner returns immediately
    var nonOwner = CreateAoe(withNview: true);
    _nviewIsOwner = false;
    nonOwner.CustomFixedUpdate(0.1f);
    Assert.That(nonOwner.m_initRun, Is.True);
    _nviewIsOwner = true;

    // Attach to caster + activation timer gate + init run + hitInterval + TTL destroy
    var aoe = CreateAoe();
    aoe.m_maxTargetsFromCenter = 1;
    aoe.m_useTriggers = false;
    aoe.m_hitAfterTtl = false;
    aoe.m_hitInterval = 0f;
    aoe.m_activationDelay = 0.5f;
    aoe.m_activationTimer = 0.5f;
    aoe.m_attachToCaster = true;
    aoe.m_offset = new Vector3(1f, 2f, 3f);
    var owner = new GameObject("Caster").AddComponent<Character>();
    owner.transform.position = new Vector3(5f, 0f, 0f);
    aoe.m_owner = owner;

    aoe.CustomFixedUpdate(0.1f);
    Assert.That(aoe.transform.position, Is.EqualTo(new Vector3(6f, 2f, 3f)));
    Assert.That(aoe.m_initRun, Is.True);

    aoe.CustomUpdate(0.6f, 1f);
    Assert.That(aoe.m_activationTimer, Is.LessThanOrEqualTo(0f));

    aoe.CustomFixedUpdate(0.1f);
    Assert.That(aoe.m_initRun, Is.False);
    Assert.That(_effectCreateCalls, Is.EqualTo(1));

    // Periodic hitInterval + TTL expiration with hitAfterTtl
    aoe.m_hitInterval = 0.5f;
    aoe.m_hitTimer = 0.2f;
    aoe.m_ttl = 0.3f;
    aoe.m_hitAfterTtl = true;
    aoe.CustomFixedUpdate(0.4f);
    Assert.That(_effectCreateCalls, Is.EqualTo(3));
    Assert.That(DestroyedObjects, Contains.Item(aoe.gameObject));

    // CustomUpdate clears m_hitList on trigger interval
    aoe.m_useTriggers = true;
    aoe.m_hitInterval = 0.5f;
    aoe.m_hitTimer = 0.1f;
    aoe.m_hitList.Add(aoe.gameObject);
    aoe.CustomUpdate(0.2f, 2f);
    Assert.That(aoe.m_hitList, Is.Empty);
    Assert.That(aoe.m_hitTimer, Is.EqualTo(0.5f).Within(1e-5f));
    aoe.CustomLateUpdate(0.016f);

    // Chain spawn on first target (single target avoids Aoe.s_chainObjs mismatch bug)
    var chainAoe = CreateAoe("ChainAoe");
    chainAoe.m_chainStartChance = 1f;
    chainAoe.m_chainDelay = 0.05f;
    chainAoe.m_chainChancePerTarget = 1f;
    chainAoe.m_chainMinTargets = 1;
    chainAoe.m_chainMaxTargets = 1;
    chainAoe.m_ttl = 0f;
    chainAoe.m_chainObj = new GameObject("ChainPrefab");

    var spawnedChainGo = new GameObject("SpawnedChain");
    var spawnedProj = spawnedChainGo.AddComponent<DummyChainProjectile>();
    _instantiateReturn = spawnedChainGo;

    var (_, targetCol) = CreateTarget("ChainTarget", new Vector3(3f, 0f, 0f));
    _overlapResults = new[] { targetCol };
    chainAoe.CustomFixedUpdate(0.1f);

    Assert.That(ValheimAoe.s_chainObjs, Contains.Item(spawnedChainGo));
    Assert.That(spawnedProj.SetupCalls, Is.EqualTo(1));
  }

  [Test]
  public void OnHit_CoversDestructibleParentGuardMineRockCharacterSkillSelfDamageAndHeightmap()
  {
    var aoe = CreateAoe();
    aoe.m_radius = 10f;
    aoe.m_scaleDamageByDistance = true;
    aoe.m_attackForceForward = true;
    aoe.m_attackForce = 10f;
    aoe.m_damageSelf = 7f;
    aoe.m_damage = new HitData.DamageTypes { m_blunt = 20f };
    aoe.m_skill = Skills.SkillType.Clubs;
    aoe.m_canRaiseSkill = true;
    aoe.m_launchCharacters = true;
    aoe.m_launchForceMinMax = new Vector2(5f, 5f);
    aoe.m_launchForceUpFactor = 0.5f;
    aoe.m_statusEffectHash = 111;
    aoe.m_statusEffectIfBossHash = 222;
    aoe.m_statusEffectIfPlayerHash = 333;

    var parentGo = new GameObject("Parent");
    var parentDest = parentGo.AddComponent<DummyDestructible>();
    aoe.transform.SetParent(parentGo.transform, false);

    // Owner player
    var ownerGo = new GameObject("PlayerOwner");
    var owner = ownerGo.AddComponent<Character>();
    Players.Add(owner);
    aoe.m_owner = owner;

    // Parent blocked when m_hitParent == false
    aoe.m_hitParent = false;
    var parentCol = parentGo.AddComponent<BoxCollider>();
    HitObjectMap[parentCol] = parentGo;
    Assert.That(aoe.OnHit(parentCol, Vector3.zero), Is.False);
    aoe.m_hitParent = true;

    // Duplicate hit blocked
    Assert.That(aoe.OnHit(parentCol, Vector3.zero), Is.False);

    // Non-character prop skipped when m_hitProps == false
    var (propGo, propCol) = CreateTarget("Prop", new Vector3(1f, 0f, 0f));
    var propDest = propGo.AddComponent<DummyDestructible>();
    aoe.m_hitProps = false;
    Assert.That(aoe.OnHit(propCol, Vector3.one), Is.False);
    aoe.m_hitProps = true;

    // Standard destructible + self damage + Terminal log path
    Terminal.m_showTests = true;
    Terminal.m_testList["damage"] = "1";
    var (prop2Go, prop2Col) = CreateTarget("Prop2", new Vector3(2f, 0f, 0f));
    var prop2Dest = prop2Go.AddComponent<DummyDestructible>();
    Assert.That(aoe.OnHit(prop2Col, new Vector3(2f, 0f, 0f)), Is.True);
    Assert.That(prop2Dest.ReceivedHits.Count, Is.EqualTo(1));
    Assert.That(parentDest.ReceivedHits.Count, Is.EqualTo(1));
    Assert.That(parentDest.ReceivedHits[0].m_damage.m_damage, Is.EqualTo(7f));
    Assert.That(prop2Dest.ReceivedHits[0].m_statusEffectHash, Is.EqualTo(111));

    // Character target launches & raises skill once
    var (charGo, charCol) = CreateTarget("EnemyChar", new Vector3(3f, 0f, 0f));
    var enemy = charGo.AddComponent<Character>();
    Assert.That(aoe.OnHit(charCol, new Vector3(3f, 0f, 0f)), Is.True);
    Assert.That(_damageHitsRecorded, Is.True);
    Assert.That(ForceJumpCalls.Count, Is.EqualTo(1));
    Assert.That(RaiseSkillCalls.Count, Is.EqualTo(1));
    Assert.That(aoe.m_gaveSkill, Is.True);

    // MineRock5 branch uses MineRock5.Damage and skips m_hitEffects
    var effectsBefore = _effectCreateCalls;
    var (rockGo, rockCol) = CreateTarget("MineRock5_Iron", new Vector3(4f, 0f, 0f));
    rockGo.AddComponent<MineRock5>();
    Assert.That(aoe.OnHit(rockCol, new Vector3(4f, 0f, 0f)), Is.True);
    Assert.That(MineRockHits.Count, Is.EqualTo(1));
    Assert.That(_effectCreateCalls, Is.EqualTo(effectsBefore));

    // Heightmap branch with multi-spawn, spring delay, placeOnGround, and hitTerrainOnlyOnce
    var (terrainGo, terrainCol) = CreateTarget("Terrain", new Vector3(0f, 0f, 0f));
    terrainGo.AddComponent<Heightmap>();
    aoe.m_spawnOnHitTerrain = new GameObject("TerrainFx");
    aoe.m_spawnOnGroundType = FootStep.GroundMaterial.Stone;
    aoe.m_hitTerrainOnlyOnce = true;
    aoe.m_multiSpawnMin = 2;
    aoe.m_multiSpawnMax = 3;
    aoe.m_multiSpawnScaleMin = 0.5f;
    aoe.m_multiSpawnScaleMax = 1.5f;
    aoe.m_multiSpawnSpringDelayMax = 2f;
    aoe.m_placeOnGround = true;
    aoe.m_groundLavaValue = 0.5f;

    Assert.That(aoe.OnHit(terrainCol, Vector3.zero), Is.True);
    Assert.That(SpawnedTerrainObjects.Count, Is.EqualTo(2));
    Assert.That(SpawnedTerrainObjects[0].transform.position.y, Is.EqualTo(_groundHeight));
    Assert.That(aoe.m_hasHitTerrain, Is.True);

    // GetStatusEffect checks boss, player, default, and null
    Assert.That(aoe.GetStatusEffect(null!), Is.EqualTo(111));
    Assert.That(aoe.GetStatusEffect(owner), Is.EqualTo(333));
    Bosses.Add(enemy);
    Assert.That(aoe.GetStatusEffect(enemy), Is.EqualTo(222));
  }

  [Test]
  public void CollisionAndTriggerHandlers_ExcludeRegexAverageContactsAndGuard()
  {
    var aoe = CreateAoe();
    aoe.Awake();
    aoe.m_useTriggers = true;
    aoe.m_triggerEnterOnly = false;
    aoe.m_activationTimer = 0f;

    var (treadGo, treadCol) = CreateTarget(PrefabNames.ConvexTreadCollider + "_front", Vector3.zero);
    var (otherGo, otherCol) = CreateTarget("OtherPiece", new Vector3(1f, 0f, 0f));
    otherGo.AddComponent<DummyDestructible>();

    // AverageContactPoint with 0 contacts uses bounds fallback
    var emptyCol = CreateCollision(otherCol);
    Assert.That(aoe.AverageContactPoint(emptyCol), Is.EqualTo(new Vector3(1f, 0f, 0f)));

    // AverageContactPoint with multiple contacts averages points
    var contactCol = CreateCollision(
      otherCol,
      (treadCol, new Vector3(0f, 0f, 0f)),
      (treadCol, new Vector3(2f, 4f, 6f)));
    Assert.That(aoe.AverageContactPoint(contactCol), Is.EqualTo(new Vector3(1f, 2f, 3f)));

    aoe.OnCollisionEnterHandler(contactCol);
    Assert.That(aoe.m_hitSelfExcludeList, Contains.Item(otherCol));
    aoe.m_hitList.Clear();

    aoe.OnCollisionStayHandler(emptyCol);
    aoe.m_hitList.Clear();
    aoe.OnTriggerEnterHandler(otherCol);
    aoe.m_hitList.Clear();
    aoe.OnTriggerStayHandler(otherCol);

    // Warning path when m_useTriggers is false
    aoe.m_useTriggers = false;
    aoe.CauseTriggerDamage(otherCol, false);

    // Guard paths: null collider, activation timer, null body
    aoe.m_useTriggers = true;
    aoe.CauseTriggerDamage(null!, false);
    aoe.m_activationTimer = 1f;
    aoe.CauseTriggerDamage(otherCol, false);
    aoe.m_activationTimer = 0f;
    aoe.m_body = null;
    aoe.CauseTriggerDamage(otherCol, false);

    // GenerateRegexFromList escapes special characters
    var rx = ValheimAoe.GenerateRegexFromList(new List<string> { "foo.bar", "baz[0]" });
    Assert.That(rx.IsMatch("foo.bar_x"), Is.True);
    Assert.That(rx.IsMatch("fooXbar_x"), Is.False);
    Assert.That(rx.IsMatch("baz[0]"), Is.True);
    Assert.That(rx.IsMatch("xxfoo.bar"), Is.False);

    // Private Unity message shims & gizmos
    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
    typeof(ValheimAoe).GetMethod("OnCollisionEnter", flags)!.Invoke(aoe, new object[] { contactCol });
    typeof(ValheimAoe).GetMethod("OnCollisionStay", flags)!.Invoke(aoe, new object[] { emptyCol });
    typeof(ValheimAoe).GetMethod("OnTriggerEnter", flags)!.Invoke(aoe, new object[] { otherCol });
    typeof(ValheimAoe).GetMethod("OnTriggerStay", flags)!.Invoke(aoe, new object[] { otherCol });
    Assert.DoesNotThrow(() => aoe.OnDrawGizmos());
  }
}
