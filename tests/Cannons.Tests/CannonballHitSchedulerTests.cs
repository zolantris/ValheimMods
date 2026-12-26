using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonballHitSchedulerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannonballhitscheduler";
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo GameInstanceField =
    AccessTools.Field(typeof(Game), "<instance>k__BackingField")
    ?? AccessTools.Field(typeof(Game), "m_instance")
    ?? AccessTools.Field(typeof(Game), "s_instance")!;
  private static readonly FieldInfo QueuedDamageField =
    typeof(CannonballHitScheduler).GetField("_queuedDamageInfo", AnyStatic)!;
  private static readonly FieldInfo ApplyDamageCoroutineField =
    typeof(CannonballHitScheduler).GetField("_applyDamageCoroutine", AnyStatic)!;
  private static readonly FieldInfo ApplyAudioCoroutineField =
    typeof(CannonballHitScheduler).GetField("_applyAudioCoroutine", AnyStatic)!;
  private static readonly FieldInfo ApplyShieldCoroutineField =
    typeof(CannonballHitScheduler).GetField("_applyShieldUpdate", AnyStatic)!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo ShieldNViewField = AccessTools.Field(typeof(ShieldGenerator), "m_nview")!;
  private static readonly FieldInfo ShieldEffectsField = AccessTools.Field(typeof(ShieldGenerator), "m_shieldHitEffects")!;
  private static readonly PropertyInfo SchedulerInstanceProperty =
    AccessTools.Property(typeof(SingletonBehaviour<CannonballHitScheduler>), nameof(CannonballHitScheduler.Instance))!;

  private static void SetSchedulerInstance(CannonballHitScheduler? value)
  {
    SchedulerInstanceProperty.SetValue(null, value);
  }

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;

  private object? _origGameInstance;
  private Player? _origLocalPlayer;
  private CannonballHitScheduler? _origInstance;
  private bool _origUseCharacterHit;
  private float _origBaseExplosive;
  private float _origBaseSolid;
  private Cannonball? _origCurrentAudioBall;

  private static readonly List<HitData> MineRock5Hits = new();
  private static readonly List<HitData> MineRockHits = new();
  private static readonly List<HitData> CharacterHits = new();
  private static readonly List<HitData> DestructibleHits = new();
  private static readonly List<(Cannonball Ball, float Velocity, bool OnlyImpact)> ImpactAudioCalls = new();
  private static readonly List<ShieldGenerator> ShieldUpdateCalls = new();
  private static readonly List<(long Peer, string Method)> ShieldRpcCalls = new();
  private static readonly List<(Vector3 Pos, Quaternion Rot)> EffectCreateCalls = new();

  private sealed class TestDestructible : MonoBehaviour, IDestructible
  {
    public readonly List<HitData> Hits = new();
    public DestructibleType GetDestructibleType() => DestructibleType.Default;
    public void Damage(HitData hit)
    {
      Hits.Add(hit);
      DestructibleHits.Add(hit);
    }
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origGameInstance = GameInstanceField.GetValue(null);
    _origLocalPlayer = Player.m_localPlayer;
    _origInstance = CannonballHitScheduler.Instance;
    _origUseCharacterHit = CannonballHitScheduler.UseCharacterHit;
    _origBaseExplosive = CannonballHitScheduler.BaseDamageExplosiveCannonball;
    _origBaseSolid = CannonballHitScheduler.BaseDamageSolidCannonball;
    _origCurrentAudioBall = CannonballHitScheduler.CurrentImpactAudioCannonball;

    ResetSchedulerStatics();

    CannonballHitScheduler.UseCharacterHit = false;
    CannonballHitScheduler.BaseDamageExplosiveCannonball = 50f;
    CannonballHitScheduler.BaseDamageSolidCannonball = 80f;
    Player.m_localPlayer = null;
    GameInstanceField.SetValue(null, null);

    MineRock5Hits.Clear();
    MineRockHits.Clear();
    CharacterHits.Clear();
    DestructibleHits.Clear();
    ImpactAudioCalls.Clear();
    ShieldUpdateCalls.Clear();
    ShieldRpcCalls.Clear();
    EffectCreateCalls.Clear();

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(HarmonyId);
    ResetSchedulerStatics();

    GameInstanceField.SetValue(null, _origGameInstance);
    Player.m_localPlayer = _origLocalPlayer;
    SetSchedulerInstance(_origInstance);
    CannonballHitScheduler.UseCharacterHit = _origUseCharacterHit;
    CannonballHitScheduler.BaseDamageExplosiveCannonball = _origBaseExplosive;
    CannonballHitScheduler.BaseDamageSolidCannonball = _origBaseSolid;
    CannonballHitScheduler.CurrentImpactAudioCannonball = _origCurrentAudioBall!;

    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private static void ResetSchedulerStatics()
  {
    SetSchedulerInstance(null);
    ApplyDamageCoroutineField.SetValue(null, null);
    ApplyAudioCoroutineField.SetValue(null, null);
    ApplyShieldCoroutineField.SetValue(null, null);
    ((Queue<DamageInfo>)QueuedDamageField.GetValue(null)!).Clear();
    CannonballHitScheduler.CannonballImpactAudioQueue.Clear();
    CannonballHitScheduler.m_scheduledShieldUpdates.Clear();
    CannonballHitScheduler.m_scheduledShieldHitPoints.Clear();
    CannonballHitScheduler.CurrentImpactAudioCannonball = null!;
  }

  private void PatchAll()
  {
    TryPatchPrefix(AccessTools.Method(typeof(Game), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Game), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock5), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock5), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(MineRock), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Cannonball), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Cannonball), "FixedUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Cannonball), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Cannonball), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Cannonball), "OnDestroy"), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(MineRock5), nameof(MineRock5.Damage)), nameof(MineRock5_Damage));
    PatchPrefix(AccessTools.Method(typeof(MineRock), nameof(MineRock.Damage)), nameof(MineRock_Damage));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.Damage)), nameof(Character_Damage));
    PatchPrefix(AccessTools.Method(typeof(Cannonball), nameof(Cannonball.StartImpactEffectAudio)), nameof(Cannonball_StartImpactEffectAudio));
    PatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "UpdateShield"), nameof(Shield_UpdateShield));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }), nameof(ZNetView_InvokeRPC));
    foreach (var createMethod in typeof(EffectList).GetMethods(BindingFlags.Public | BindingFlags.Instance))
    {
      if (createMethod.Name == nameof(EffectList.Create))
      {
        PatchPrefix(createMethod, nameof(EffectList_Create));
      }
    }
    PatchStrip(AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value)), nameof(Random_GetValue));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonballHitSchedulerTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(CannonballHitSchedulerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(CannonballHitSchedulerTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool SkipMethod() => false;
  private static bool MineRock5_Damage(HitData hit) { MineRock5Hits.Add(hit); return false; }
  private static bool MineRock_Damage(HitData hit) { MineRockHits.Add(hit); return false; }
  private static bool Character_Damage(HitData hit) { CharacterHits.Add(hit); return false; }
  private static bool Cannonball_StartImpactEffectAudio(Cannonball __instance, float impactVelocity, bool shouldResetAfterSound)
  {
    ImpactAudioCalls.Add((__instance, impactVelocity, shouldResetAfterSound));
    return false;
  }
  private static bool Shield_UpdateShield(ShieldGenerator __instance) { ShieldUpdateCalls.Add(__instance); return false; }
  private static bool ZNetView_InvokeRPC(long targetID, string method)
  {
    ShieldRpcCalls.Add((targetID, method));
    return false;
  }
  private static bool EffectList_Create(Vector3 basePos, Quaternion baseRot, ref GameObject[] __result)
  {
    EffectCreateCalls.Add((basePos, baseRot));
    __result = Array.Empty<GameObject>();
    return false;
  }
  private static bool Random_GetValue(ref float __result) { __result = 0.2f; return false; }

  private static Game SeedGameInstance()
  {
    var gameGo = new GameObject("GameRoot");
    var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
    UnityTestHarness.Current!.Registry.RegisterComponent(gameGo, game);
    GameInstanceField.SetValue(null, game);
    return game;
  }

  private static Player SeedLocalPlayer()
  {
    var playerGo = new GameObject("LocalPlayer");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, nv);
    ZNetViewZdoField.SetValue(nv, new ZDO { m_uid = new ZDOID(1234L, 1u) });
    AccessTools.Field(typeof(Character), "m_nview")!.SetValue(player, nv);
    Player.m_localPlayer = player;
    return player;
  }

  private static (GameObject Go, Cannonball Ball) CreateCannonball(string name, Vector3 pos)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var ball = go.AddComponent<Cannonball>();
    return (go, ball);
  }

  private static ShieldGenerator CreateShield(string name, Vector3 pos)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var shield = (ShieldGenerator)RuntimeHelpers.GetUninitializedObject(typeof(ShieldGenerator));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, shield);

    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, new ZDO());

    ShieldNViewField.SetValue(shield, nv);
    ShieldEffectsField.SetValue(shield, new EffectList());
    return shield;
  }

  [Test]
  public void GetBaseDamageForHit_ScalesWithForceAndClampsToBounds()
  {
    // force = 0 -> lerp = 0.1 -> solid: 8 clamped to 10; explosive: 5 clamped to 10
    Assert.That(CannonballHitScheduler.GetBaseDamageForHit(false, 0f), Is.EqualTo(10f));
    Assert.That(CannonballHitScheduler.GetBaseDamageForHit(true, 0f), Is.EqualTo(10f));

    // force = 90 -> lerp = 1.5 -> solid: 120; explosive: 75
    Assert.That(CannonballHitScheduler.GetBaseDamageForHit(false, 90f), Is.EqualTo(120f).Within(1e-4f));
    Assert.That(CannonballHitScheduler.GetBaseDamageForHit(true, 90f), Is.EqualTo(75f).Within(1e-4f));

    // Huge base damage still clamped to 300
    CannonballHitScheduler.BaseDamageSolidCannonball = 500f;
    Assert.That(CannonballHitScheduler.GetBaseDamageForHit(false, 90f), Is.EqualTo(300f));
  }

  [Test]
  public void SetupCoroutines_AndTryInit_GuardNullGameAndInitializeInstance()
  {
    // Without Instance, SetupCoroutines is a safe no-op
    Assert.DoesNotThrow(() => CannonballHitScheduler.SetupCoroutines());

    // Without Game.instance, scheduling calls safely return without creating an instance
    var (_, ball) = CreateCannonball("Ball", Vector3.zero);
    CannonballHitScheduler.AddDamageToQueue(new DamageInfo());
    CannonballHitScheduler.ScheduleCommitDamage();
    CannonballHitScheduler.ScheduleImpactSound(ball, 10f);
    Assert.That(CannonballHitScheduler.Instance, Is.Null);

    // With Game.instance, scheduler initializes on Game object and lifecycle methods re-validate handles
    var game = SeedGameInstance();
    CannonballHitScheduler.ScheduleCommitDamage();
    Assert.That(CannonballHitScheduler.Instance, Is.Not.Null);
    Assert.That(CannonballHitScheduler.Instance.gameObject, Is.SameAs(game.gameObject));

    CannonballHitScheduler.Instance.OnAwake();
    CannonballHitScheduler.Instance.OnDisable();
    CannonballHitScheduler.Instance.OnEnable();
    Assert.That(ApplyDamageCoroutineField.GetValue(null), Is.Not.Null);
    Assert.That(ApplyAudioCoroutineField.GetValue(null), Is.Not.Null);
    Assert.That(ApplyShieldCoroutineField.GetValue(null), Is.Not.Null);
  }

  [Test]
  public void GetDamageInfoForHit_DetectsTargetTypesAndSelfHitWithLocalPlayer()
  {
    var localPlayer = SeedLocalPlayer();

    // Self-hit player
    var playerCol = localPlayer.gameObject.AddComponent<BoxCollider>();
    var selfInfo = CannonballHitScheduler.GetDamageInfoForHit(
      playerCol, Vector3.one, Vector3.forward, Vector3.forward * 10f, 90f, isExplosionHit: true);
    Assert.That(selfInfo.isCharacterHit, Is.True);
    Assert.That(selfInfo.isSelfHit, Is.True);
    Assert.That(selfInfo.isMineRockHit, Is.False);
    Assert.That(selfInfo.isMineRock5Hit, Is.False);
    Assert.That(selfInfo.isDestructibleHit, Is.True);
    Assert.That(selfInfo.damage, Is.EqualTo(75f).Within(1e-4f));

    // MineRock5 (also IDestructible)
    var mr5Go = new GameObject("MineRock5");
    var mr5 = (MineRock5)RuntimeHelpers.GetUninitializedObject(typeof(MineRock5));
    UnityTestHarness.Current!.Registry.RegisterComponent(mr5Go, mr5);
    var mr5Col = mr5Go.AddComponent<BoxCollider>();
    var mr5Info = CannonballHitScheduler.GetDamageInfoForHit(
      mr5Col, Vector3.zero, Vector3.forward, Vector3.forward, 90f, isExplosionHit: false);
    Assert.That(mr5Info.isMineRock5Hit, Is.True);
    Assert.That(mr5Info.isDestructibleHit, Is.True);
    Assert.That(mr5Info.damage, Is.EqualTo(120f).Within(1e-4f));

    // MineRock (also IDestructible)
    var mrGo = new GameObject("MineRock");
    var mr = (MineRock)RuntimeHelpers.GetUninitializedObject(typeof(MineRock));
    UnityTestHarness.Current!.Registry.RegisterComponent(mrGo, mr);
    var mrCol = mrGo.AddComponent<BoxCollider>();
    var mrInfo = CannonballHitScheduler.GetDamageInfoForHit(
      mrCol, Vector3.zero, Vector3.forward, Vector3.forward, 90f, isExplosionHit: false);
    Assert.That(mrInfo.isMineRockHit, Is.True);
    Assert.That(mrInfo.isDestructibleHit, Is.True);
  }

  [Test]
  public void CommitDamageCoroutine_DispatchesMineRock5_MineRock_Destructible_Character_AndSkipsNullCollider()
  {
    SeedGameInstance();
    SeedLocalPlayer();

    // 1. MineRock5 hit -> zeroes blunt, chop, fire; keeps pickaxe
    var mr5Go = new GameObject("MR5");
    UnityTestHarness.Current!.Registry.RegisterComponent(mr5Go, (MineRock5)RuntimeHelpers.GetUninitializedObject(typeof(MineRock5)));
    var mr5Col = mr5Go.AddComponent<BoxCollider>();
    CannonballHitScheduler.AddDamageToQueue(mr5Col, Vector3.zero, Vector3.forward, Vector3.forward * 20f, 90f, isExplosionHit: false);

    // 2. MineRock hit (explosive) -> pickaxe = 0.25 * damage, zeroes blunt/chop/fire
    var mrGo = new GameObject("MR");
    UnityTestHarness.Current!.Registry.RegisterComponent(mrGo, (MineRock)RuntimeHelpers.GetUninitializedObject(typeof(MineRock)));
    var mrCol = mrGo.AddComponent<BoxCollider>();
    CannonballHitScheduler.AddDamageToQueue(mrCol, Vector3.zero, Vector3.forward, Vector3.forward * 20f, 90f, isExplosionHit: true);

    // 3. Non-self Character with UseCharacterHit enabled -> PlayerHit, zeroes chop/pickaxe
    var enemyGo = new GameObject("Enemy");
    var enemyChar = (Character)RuntimeHelpers.GetUninitializedObject(typeof(Character));
    UnityTestHarness.Current!.Registry.RegisterComponent(enemyGo, enemyChar);
    var enemyCol = enemyGo.AddComponent<BoxCollider>();
    CannonballHitScheduler.UseCharacterHit = true;
    CannonballHitScheduler.AddDamageToQueue(new DamageInfo
    {
      collider = enemyCol,
      damage = 40f,
      isCharacterHit = true,
      isDestructibleHit = true,
      isExplosionHit = true,
      direction = Vector3.right,
      hitPoint = Vector3.up
    });

    // 4. Generic IDestructible wall hit
    var wallGo = new GameObject("Wall");
    wallGo.AddComponent<TestDestructible>();
    var wallCol = wallGo.AddComponent<BoxCollider>();
    CannonballHitScheduler.AddDamageToQueue(new DamageInfo
    {
      collider = wallCol,
      damage = 30f,
      isDestructibleHit = true,
      isExplosionHit = false,
      direction = Vector3.forward,
      hitPoint = Vector3.zero
    });

    // 5. Null collider entry is skipped safely
    CannonballHitScheduler.AddDamageToQueue(new DamageInfo { collider = null, damage = 10f });

    // Pump fixed update + frames until coroutine completes
    _unity.StepFixedUpdate(0.02f);
    for (var i = 0; i < 4; i++) _unity.StepUpdate(0.02f);

    Assert.That(MineRock5Hits, Has.Count.EqualTo(1));
    Assert.That(MineRock5Hits[0].m_damage.m_blunt, Is.EqualTo(0f));
    Assert.That(MineRock5Hits[0].m_damage.m_chop, Is.EqualTo(0f));
    Assert.That(MineRock5Hits[0].m_damage.m_fire, Is.EqualTo(0f));
    Assert.That(MineRock5Hits[0].m_damage.m_pickaxe, Is.EqualTo(120f).Within(1e-4f));

    Assert.That(MineRockHits, Has.Count.EqualTo(1));
    Assert.That(MineRockHits[0].m_damage.m_pickaxe, Is.EqualTo(18.75f).Within(1e-4f));

    Assert.That(CharacterHits, Has.Count.EqualTo(1));
    Assert.That(CharacterHits[0].m_damage.m_chop, Is.EqualTo(0f));
    Assert.That(CharacterHits[0].m_damage.m_pickaxe, Is.EqualTo(0f));
    Assert.That(CharacterHits[0].m_damage.m_fire, Is.EqualTo(40f).Within(1e-4f));
    Assert.That(CharacterHits[0].m_damage.m_blunt, Is.EqualTo(20f).Within(1e-4f));
    Assert.That(CharacterHits[0].m_hitType, Is.EqualTo(HitData.HitType.PlayerHit));

    Assert.That(DestructibleHits, Has.Count.EqualTo(1));
    Assert.That(DestructibleHits[0].m_damage.m_blunt, Is.EqualTo(30f).Within(1e-4f));
    Assert.That(DestructibleHits[0].m_damage.m_chop, Is.EqualTo(15f).Within(1e-4f));
    Assert.That(DestructibleHits[0].m_damage.m_pickaxe, Is.EqualTo(30f).Within(1e-4f));
    Assert.That(DestructibleHits[0].m_damage.m_fire, Is.EqualTo(0f));
  }

  [Test]
  public void CommitDamageCoroutine_PausesAfterTenEntriesPerFrame()
  {
    SeedGameInstance();
    var targetGo = new GameObject("Wall");
    targetGo.AddComponent<TestDestructible>();
    var col = targetGo.AddComponent<BoxCollider>();

    for (var i = 0; i < 12; i++)
    {
      CannonballHitScheduler.AddDamageToQueue(new DamageInfo
      {
        collider = col,
        damage = 20f,
        isDestructibleHit = true
      });
    }

    // First FixedUpdate processes 10 items then yields null when count - lastPauseCount > 10 (at count == 11)
    _unity.StepFixedUpdate(0.02f);
    Assert.That(DestructibleHits.Count, Is.EqualTo(10));

    // Next frame processes the remaining item
    _unity.StepUpdate(0.02f);
    Assert.That(DestructibleHits.Count, Is.EqualTo(12));
  }

  [Test]
  public void ScheduleImpactSound_PlaysActiveCannonballAndSkipsInactive()
  {
    SeedGameInstance();
    var (_, activeBall) = CreateCannonball("ActiveBall", Vector3.zero);
    var (inactiveGo, inactiveBall) = CreateCannonball("InactiveBall", Vector3.one);
    inactiveGo.SetActive(false);

    CannonballHitScheduler.ScheduleImpactSound(activeBall, 25f);
    CannonballHitScheduler.ScheduleImpactSound(inactiveBall, 15f);

    Assert.That(ImpactAudioCalls, Has.Count.EqualTo(1));
    Assert.That(ImpactAudioCalls[0], Is.EqualTo((activeBall, 25f, false)));
    Assert.That(CannonballHitScheduler.CurrentImpactAudioCannonball, Is.SameAs(activeBall));

    // Advance past WaitForSeconds(0.2 * 0.1 = 0.02s)
    _unity.StepUpdate(0.05f);
    Assert.That(ImpactAudioCalls, Has.Count.EqualTo(1));
    Assert.That(CannonballHitScheduler.CurrentImpactAudioCannonball, Is.SameAs(inactiveBall));
  }

  [Test]
  public void AddShieldUpdate_BatchesHitPoints_InvokesRpcAndAudio_AndClearsQueues()
  {
    SeedGameInstance();
    var shield = CreateShield("Shield1", Vector3.zero);
    var (_, ball1) = CreateCannonball("Ball1", new Vector3(0f, 0f, 5f));
    var (_, ball2) = CreateCannonball("Ball2", new Vector3(5f, 0f, 0f));

    CannonballHitScheduler.AddShieldUpdate(ball1, 40f, shield);
    CannonballHitScheduler.AddShieldUpdate(ball2, 60f, shield);

    Assert.That(CannonballHitScheduler.m_scheduledShieldUpdates, Has.Count.EqualTo(1));
    Assert.That(CannonballHitScheduler.m_scheduledShieldHitPoints[shield], Has.Count.EqualTo(2));

    // FixedUpdate triggers UpdateShieldHitRoutine body
    _unity.StepFixedUpdate(0.02f);

    Assert.That(EffectCreateCalls, Has.Count.EqualTo(2));
    Assert.That(ShieldRpcCalls, Has.Count.EqualTo(1));
    Assert.That(ShieldRpcCalls[0], Is.EqualTo((ZNetView.Everybody, "RPC_HitNow")));
    Assert.That(ShieldUpdateCalls, Is.EqualTo(new[] { shield }));
    Assert.That(ImpactAudioCalls, Has.Count.EqualTo(1));
    Assert.That(ImpactAudioCalls[0], Is.EqualTo((ball1, 40f, true)));

    // Next frame clears both dictionaries
    _unity.StepUpdate(0.02f);
    Assert.That(CannonballHitScheduler.m_scheduledShieldUpdates, Is.Empty);
    Assert.That(CannonballHitScheduler.m_scheduledShieldHitPoints, Is.Empty);

    // Also cover null shield/cannonball guard in coroutine
    var destroyedShield = CreateShield("ShieldDestroyed", Vector3.zero);
    CannonballHitScheduler.m_scheduledShieldUpdates[destroyedShield] = (null!, 10f, destroyedShield);
    var routine = CannonballHitScheduler.UpdateShieldHitRoutine();
    Assert.That(routine.MoveNext(), Is.True); // WaitForFixedUpdate
    Assert.That(routine.MoveNext(), Is.True); // WaitForSeconds(0.1f)
    Assert.That(CannonballHitScheduler.m_scheduledShieldUpdates, Is.Empty);
  }
}
