using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Abilities;
using Eldritch.Valheim;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class XenoDroneMonsterAITests
{
  private sealed class FakeDestructible : MonoBehaviour, IDestructible
  {
    public readonly List<HitData> ReceivedHits = new();
    public DestructibleType GetDestructibleType() => DestructibleType.Default;
    public void Damage(HitData hit) => ReceivedHits.Add(hit);
  }

  // Test hook state for BaseAI / MonsterAI / Character / world stubs.
  private static bool _baseUpdateAiResult = true;
  private static bool _isSleeping;
  private static int _updateSleepCalls;
  private static bool _huntPlayer;
  private static bool _isAlerted;
  private static bool _canHearTarget;
  private static bool _canSeeTarget;
  private static bool _updateRidingResult;
  private static bool _isSwimming;
  private static bool _despawnInDay;
  private static bool _isDay;
  private static bool _isEventCreature;
  private static bool _haveActiveEvent;
  private static bool _inLava;
  private static bool _avoidFireResult;
  private static bool _isTamed;
  private static EffectArea? _insideNoMonsterArea;
  private static EffectArea? _closeNoMonsterArea;
  private static bool _updateConsumeItemResult;
  private static ItemDrop.ItemData? _selectedAttack;
  private static bool _isTakingOff;
  private static bool _isCharging;
  private static bool _inAttack;
  private static bool _isFlying;
  private static bool _canSeeStaticTarget;
  private static bool _isLookingAt;
  private static bool _pheromoneFlee;
  private static bool _moveToReturnsTrue;
  private static Character? _friendTarget;
  private static bool _isPlayerTarget;
  private static float _targetStealth = 1f;
  private static float _targetRadius = 0.5f;
  private static Vector3 _targetVelocity = Vector3.zero;
  private static float _charHealth = 100f;
  private static float _charMaxHealth = 100f;
  private static float _charHealthPct = 1f;
  private static float _timeSinceLastAttack = 10f;
  private static int _addWeaponCalls;

  private static Collider? _targetCollider;
  private static int _moveToWaterCalls;
  private static int _moveAwayAndDespawnCalls;
  private static int _fleeCalls;
  private static int _stopMovingCalls;
  private static int _doAttackCalls;
  private static int _moveToCalls;
  private static int _chargeStartCalls;
  private static int _chargeStopCalls;
  private static int _followCalls;
  private static int _idleMoveCalls;
  private static int _randomMoveAroundCalls;
  private static int _randomMoveCalls;
  private static int _zlogErrorCalls;
  private static int _setAlertedCalls;
  private static bool _lastSetAlertedValue;
  private static readonly List<HitData> CharacterHits = new();
  private static readonly ZDOID TestAttackerId = new(42L, 7u);

  private EldritchValheimTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    ResetStubs();
    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.monsterai");
    _scope.BindFreshXenoConfig();

    EldritchPrefabRegistry.XenoDroneArmDamage = new HitData.DamageTypes { m_slash = 10f, m_pierce = 5f };
    EldritchPrefabRegistry.XenoDroneTailDamage = new HitData.DamageTypes { m_slash = 20f, m_pierce = 15f };
    EldritchPrefabRegistry.XenoDroneBloodDamage = new HitData.DamageTypes { m_poison = 30f };

    PatchDeclared(typeof(MonsterAI), "Awake", nameof(Skip));
    PatchDeclared(typeof(BaseAI), "OnEnable", nameof(Skip));
    PatchDeclared(typeof(BaseAI), "OnDisable", nameof(Skip));
    PatchDeclared(typeof(MonsterAI), nameof(MonsterAI.UpdateAI), nameof(StubBaseUpdateAI));
    PatchDeclared(typeof(MonsterAI), "UpdateTarget", nameof(StubUpdateTarget));
    PatchDeclared(typeof(MonsterAI), "SelectBestAttack", nameof(StubSelectBestAttack));
    PatchDeclared(typeof(MonsterAI), "DoAttack", nameof(StubDoAttack));
    PatchDeclared(typeof(MonsterAI), "UpdateConsumeItem", nameof(StubUpdateConsumeItem));
    PatchDeclared(typeof(MonsterAI), "DespawnInDay", nameof(StubDespawnInDay));
    PatchDeclared(typeof(MonsterAI), "PheromoneFleeCheck", nameof(StubPheromoneFlee));
    PatchDeclared(typeof(BaseAI), "ChargeStart", nameof(StubChargeStart));
    PatchDeclared(typeof(BaseAI), "ChargeStop", nameof(StubChargeStop));
    PatchDeclared(typeof(BaseAI), "IsCharging", nameof(StubIsCharging));
    PatchDeclared(typeof(BaseAI), "IsTakingOff", nameof(StubIsTakingOff));

    PatchDeclared(typeof(MonsterAI), nameof(MonsterAI.IsSleeping), nameof(StubIsSleeping));
    PatchDeclared(typeof(MonsterAI), "UpdateSleep", nameof(StubUpdateSleep));
    PatchDeclared(typeof(BaseAI), nameof(BaseAI.HuntPlayer), nameof(StubHuntPlayer));
    PatchDeclared(typeof(BaseAI), nameof(BaseAI.SetHuntPlayer), nameof(StubSetHuntPlayer));
    PatchDeclared(typeof(BaseAI), "SetAlerted", nameof(StubSetAlerted));
    PatchDeclared(typeof(BaseAI), nameof(BaseAI.IsAlerted), nameof(StubIsAlerted));
    PatchDeclared(typeof(MonsterAI), "IsEventCreature", nameof(StubIsEventCreature));
    PatchDeclared(typeof(BaseAI), "MoveToWater", nameof(StubMoveToWater));
    PatchDeclared(typeof(BaseAI), "MoveAwayAndDespawn", nameof(StubMoveAwayAndDespawn));
    PatchDeclared(typeof(BaseAI), "Flee", nameof(StubFlee));
    PatchDeclared(typeof(BaseAI), "AvoidFire", nameof(StubAvoidFire));
    PatchDeclared(typeof(BaseAI), "RandomMovementArroundPoint", nameof(StubRandomMoveAround));
    PatchDeclared(typeof(BaseAI), "RandomMovement", nameof(StubRandomMove), new[] { typeof(float), typeof(Vector3), typeof(bool) });
    PatchDeclared(typeof(BaseAI), "Follow", nameof(StubFollow));
    PatchDeclared(typeof(BaseAI), "IdleMovement", nameof(StubIdleMove));
    PatchDeclared(typeof(BaseAI), nameof(BaseAI.CanSeeTarget), nameof(StubCanSeeStaticTarget), new[] { typeof(StaticTarget) });
    PatchDeclared(typeof(BaseAI), "LookAt", nameof(StubLookAt));
    PatchDeclared(typeof(BaseAI), "IsLookingAt", nameof(StubIsLookingAt));
    PatchDeclared(typeof(BaseAI), "StopMoving", nameof(StubStopMoving));
    PatchDeclared(typeof(BaseAI), "MoveTo", nameof(StubMoveTo));
    PatchDeclared(typeof(BaseAI), "HaveHurtFriendInRange", nameof(StubFriendTarget), new[] { typeof(float) });
    PatchDeclared(typeof(BaseAI), "HaveFriendInRange", nameof(StubFriendTarget), new[] { typeof(float) });

    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Humanoid), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetHealth)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetHealth)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetMaxHealth)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetMaxHealth)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetHealthPercentage)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetHealthPct)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetZDOID)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetCollider)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetCollider)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.Damage)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubCharacterDamage)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsSwimming)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsSwimming)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.InLava)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubInLava)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.AboveOrInLava)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubInLava)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsTamed)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsTamed)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.InAttack)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubInAttack)));
    _scope.Harmony.Patch(AccessTools.DeclaredMethod(typeof(Humanoid), nameof(Humanoid.InAttack)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubInAttack)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsFlying)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsFlying)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetTimeSinceLastAttack)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubTimeSinceLastAttack)));
    _scope.Harmony.Patch(AccessTools.DeclaredMethod(typeof(Humanoid), nameof(Humanoid.GetTimeSinceLastAttack)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubTimeSinceLastAttack)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetRadius)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubTargetRadius)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetStealthFactor)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubTargetStealth)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetVelocity)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubTargetVelocity)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetTopPoint)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubGetTopPoint)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsPlayer)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsPlayer)));

    _scope.PatchStrip(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubClosestPoint)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(StaticTarget), nameof(StaticTarget.FindClosestPoint)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubStaticClosestPoint)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(StaticTarget), nameof(StaticTarget.GetCenter)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubStaticCenter)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.IsDay)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsDay)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(RandEventSystem), nameof(RandEventSystem.HaveActiveEvent)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubHaveActiveEvent)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(EffectArea), nameof(EffectArea.IsPointInsideNoMonsterArea)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubIsInsideNoMonsterArea)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(EffectArea), nameof(EffectArea.IsPointCloseToNoMonsterArea)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubCloseNoMonsterArea)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Sadle), nameof(Sadle.UpdateRiding)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubUpdateRiding)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Attack), nameof(Attack.IsDone)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubAttackIsDone)));
    var zlogType = AccessTools.TypeByName("ZLog");
    if (zlogType != null)
    {
      _scope.Harmony.Patch(AccessTools.Method(zlogType, "LogError", new[] { typeof(object) }), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubZLogError)));
    }
    _scope.Harmony.Patch(AccessTools.Method(typeof(EldritchPrefabRegistry), nameof(EldritchPrefabRegistry.AddWeaponItemsToXenoInventory)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubAddWeapons)));

    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnDisable"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), nameof(XenoAIMovementController.Awake)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Tameable), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Sadle), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(EffectArea), "Awake"), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Inventory), nameof(Inventory.GetAllItems)), prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), nameof(StubEmptyInventory)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private static (GameObject go, XenoDrone_MonsterAI ai, XenoDroneAI droneAi, Humanoid character) CreateRig(bool withCharacter = true)
  {
    var go = new GameObject("xeno_rig");
    go.SetActive(false);

    var droneAi = go.AddComponent<XenoDroneAI>();
    var move = go.AddComponent<XenoAIMovementController>();
    var abilityMgr = go.AddComponent<AbilityManager>();
    EldritchValheimTestScope.SetAutoProperty(abilityMgr, nameof(AbilityManager.dodgeAbility),
      new DodgeAbility(abilityMgr, abilityMgr.dodgeAbilityConfig, go.transform, go.AddComponent<Rigidbody>()));
    droneAi.abilityManager = abilityMgr;
    droneAi.CurrentState = XenoDroneAI.XenoAIState.Hunt;

    Humanoid? hum = null;
    if (withCharacter)
    {
      hum = go.AddComponent<Humanoid>();
      EldritchValheimTestScope.SetField(hum, "m_inventory", EldritchValheimTestScope.CreateUninitialized<Inventory>());
    }

    var ai = go.AddComponent<XenoDrone_MonsterAI>();
    ai.DroneAI = droneAi;
    ai.MovementController = move;
    EldritchValheimTestScope.SetField(ai, "m_character", hum);
    ai.xenoCharacter = hum!;

    return (go, ai, droneAi, hum!);
  }

  private static ItemDrop.ItemData CreateAttackItem(
    ItemDrop.ItemData.AiTarget targetType = ItemDrop.ItemData.AiTarget.Enemy,
    float range = 5f,
    float rangeMin = 0f,
    float interval = 1f,
    float maxAngle = 30f,
    string chargeBool = "")
  {
    return new ItemDrop.ItemData
    {
      m_lastAttackTime = -100f,
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "test_atk",
        m_aiTargetType = targetType,
        m_aiAttackRange = range,
        m_aiAttackRangeMin = rangeMin,
        m_aiAttackInterval = interval,
        m_aiAttackMaxAngle = maxAngle,
        m_attack = new Attack { m_chargeAnimationBool = chargeBool }
      }
    };
  }

  [Test]
  public void AwakeOnEnableOnDisable_AndSetupXeno_WireEventsStatsAndModifiers()
  {
    EldritchBepinExXenoDroneConfig.XenoHealth.Value = 250f;
    EldritchBepinExXenoDroneConfig.RunSpeed.Value = 19f;
    EldritchBepinExXenoDroneConfig.XenoSwimSpeed.Value = 8f;
    _charMaxHealth = 120f;
    _charHealth = 95f;

    var (_, ai, droneAi, hum) = CreateRig();
    ai.Awake();
    ai.OnEnable();

    Assert.That(ai.DroneAI, Is.SameAs(droneAi));
    Assert.That(ai.MovementController, Is.Not.Null);
    Assert.That(ai.xenoCharacter, Is.SameAs(hum));
    Assert.That(hum.m_health, Is.EqualTo(250f));
    Assert.That(hum.m_runSpeed, Is.EqualTo(19f));
    Assert.That(hum.m_swimSpeed, Is.EqualTo(8f));
    Assert.That(droneAi.MaxHealth, Is.EqualTo(120f));
    Assert.That(droneAi.Health, Is.EqualTo(95f));
    Assert.That(hum.m_damageModifiers.m_poison, Is.EqualTo(HitData.DamageModifier.Ignore));
    Assert.That(hum.m_damageModifiers.m_frost, Is.EqualTo(HitData.DamageModifier.Immune));
    Assert.That(hum.m_damageModifiers.m_fire, Is.EqualTo(HitData.DamageModifier.SlightlyWeak));

    // Damage callback propagates current health to DroneAI.
    _charHealth = 40f;
    hum.m_onDamaged?.Invoke(55f, null!);
    Assert.That(droneAi.Health, Is.EqualTo(40f));

    ai.OnDisable();
    _charHealth = 10f;
    hum.m_onDamaged?.Invoke(30f, null!);
    Assert.That(droneAi.Health, Is.EqualTo(40f));
  }

  [Test]
  public void SetupXeno_WithoutCharacter_LogsErrorAndReturnsEarly()
  {
    var (_, ai, droneAi, _) = CreateRig(withCharacter: false);
    ai.SetupXeno();

    Assert.That(ai.xenoCharacter == null, Is.True);
    Assert.That(droneAi.OnHitTarget, Is.Not.Null);
    Assert.That(droneAi.OnHitBlood, Is.Not.Null);
  }

  [Test]
  public void HandleHitTarget_AndBloodHitTarget_DamageCharactersDestructiblesAndRejectUnknownType()
  {
    var (_, ai, _, _) = CreateRig();

    var targetCharGo = new GameObject("target_char");
    targetCharGo.transform.position = new Vector3(0f, 0f, 3f);
    targetCharGo.AddComponent<Character>();
    var targetCol = targetCharGo.AddComponent<BoxCollider>();
    _targetCollider = targetCol;

    ai.HandleHitTarget((XenoHitboxType.Tail, null!, targetCol, targetCharGo));
    Assert.That(CharacterHits, Has.Count.EqualTo(1));
    Assert.That(CharacterHits[0].m_damage.m_slash, Is.EqualTo(20f));
    Assert.That(CharacterHits[0].m_toolTier, Is.EqualTo(1));
    Assert.That(CharacterHits[0].m_attacker, Is.EqualTo(TestAttackerId));

    ai.HandleHitTarget((XenoHitboxType.Arm, null!, targetCol, targetCharGo));
    Assert.That(CharacterHits[1].m_damage.m_slash, Is.EqualTo(10f));
    Assert.That(CharacterHits[1].m_toolTier, Is.EqualTo(1));

    ai.HandleBloodHitTarget(targetCharGo);
    Assert.That(CharacterHits[2].m_damage.m_poison, Is.EqualTo(30f));
    Assert.That(CharacterHits[2].m_toolTier, Is.EqualTo(99));

    Assert.Throws<Exception>(() =>
      ai.HandleHitTarget(((XenoHitboxType)999, null!, targetCol, targetCharGo)));

    // Destructible with explicit collider and null collider fallback.
    var destGo = new GameObject("dest");
    destGo.transform.position = new Vector3(2f, 0f, 0f);
    var dest = destGo.AddComponent<FakeDestructible>();
    ai.HandleHitTarget((XenoHitboxType.Arm, null!, null!, destGo));
    Assert.That(dest.ReceivedHits, Has.Count.EqualTo(1));
    Assert.That(dest.ReceivedHits[0].m_point, Is.EqualTo(destGo.transform.position));
    Assert.That(dest.ReceivedHits[0].m_toolTier, Is.EqualTo(1));

    ai.HandleBloodHitTarget(destGo);
    Assert.That(dest.ReceivedHits, Has.Count.EqualTo(2));
    Assert.That(dest.ReceivedHits[1].m_damage.m_poison, Is.EqualTo(30f));
    Assert.That(dest.ReceivedHits[1].m_toolTier, Is.EqualTo(99));

    // Target with neither Character nor IDestructible is a clean no-op.
    var emptyGo = new GameObject("empty");
    Assert.DoesNotThrow(() => ai.HandleHitTarget((XenoHitboxType.Tail, null!, null!, emptyGo)));
    Assert.DoesNotThrow(() => ai.HandleBloodHitTarget(emptyGo));
  }

  [Test]
  public void UpdateAI_EarlyOuts_DodgeBaseFalseSleepSaddleStatesNavAndSkipMovement()
  {
    var (_, ai, droneAi, _) = CreateRig();

    // Base UpdateAI false
    _baseUpdateAiResult = false;
    Assert.That(ai.UpdateAI(0.1f), Is.False);
    _baseUpdateAiResult = true;

    // ShouldSkipUpdateAI bypasses base UpdateAI
    XenoDrone_MonsterAI.ShouldSkipUpdateAI = true;
    _baseUpdateAiResult = false;
    _isSleeping = true;
    Assert.That(ai.UpdateAI(0.1f), Is.True);
    Assert.That(_updateSleepCalls, Is.EqualTo(1));
    Assert.That(_addWeaponCalls, Is.EqualTo(0));
    _isSleeping = false;
    XenoDrone_MonsterAI.ShouldSkipUpdateAI = false;
    _baseUpdateAiResult = true;

    // Empty inventory triggers AddWeaponItemsToXenoInventory; HuntPlayer alerts; Saddle riding early-outs
    _huntPlayer = true;
    var tameGo = new GameObject("tame");
    var tamable = tameGo.AddComponent<Tameable>();
    tamable.m_saddle = tameGo.AddComponent<Sadle>();
    EldritchValheimTestScope.SetField(ai, "m_tamable", tamable);
    _updateRidingResult = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_addWeaponCalls, Is.EqualTo(1));
    Assert.That(_setAlertedCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_lastSetAlertedValue, Is.True);
    _updateRidingResult = false;
    _huntPlayer = false;
    EldritchValheimTestScope.SetField(ai, "m_tamable", null);

    // Idle & Dead early-outs
    droneAi.CurrentState = XenoDroneAI.XenoAIState.Idle;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    droneAi.CurrentState = XenoDroneAI.XenoAIState.Dead;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);

    // Navigation flags early-outs
    droneAi.CurrentState = XenoDroneAI.XenoAIState.Hunt;
    droneAi.huntBehaviorState.State = HuntBehaviorState.Circling;
    XenoDrone_MonsterAI.ShouldUseNavigationOnHunt = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    XenoDrone_MonsterAI.ShouldUseNavigationOnHunt = false;

    droneAi.huntBehaviorState.State = HuntBehaviorState.Chasing;
    XenoDrone_MonsterAI.ShouldUseNavigationOnHuntChargeAttack = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    XenoDrone_MonsterAI.ShouldUseNavigationOnHuntChargeAttack = false;

    droneAi.CurrentState = XenoDroneAI.XenoAIState.Attack;
    XenoDrone_MonsterAI.ShouldUseNavigationOnAttack = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    XenoDrone_MonsterAI.ShouldUseNavigationOnAttack = false;

    // ShouldSkipAiMovement sets primary target and returns true
    var targetGo = new GameObject("target");
    var targetChar = targetGo.AddComponent<Character>();
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", targetChar);
    XenoDrone_MonsterAI.ShouldSkipAiMovement = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(droneAi.PrimaryTarget, Is.SameAs(targetGo.transform));
    XenoDrone_MonsterAI.ShouldSkipAiMovement = false;

    // Static target also sets primary target
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", null);
    var staticGo = new GameObject("static");
    EldritchValheimTestScope.SetField(ai, "m_targetStatic", staticGo.AddComponent<StaticTarget>());
    XenoDrone_MonsterAI.ShouldSkipAiMovement = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(droneAi.PrimaryTarget, Is.SameAs(staticGo.transform));
    XenoDrone_MonsterAI.ShouldSkipAiMovement = false;
  }

  [Test]
  public void MonsterUpdateAIMethod_FleeAvoidanceConsumeAndCircleBranches()
  {
    var (_, ai, _, _) = CreateRig();

    // Avoid land -> MoveToWater
    ai.m_avoidLand = true;
    _isSwimming = false;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_moveToWaterCalls, Is.EqualTo(1));
    ai.m_avoidLand = false;

    // DespawnInDay
    _despawnInDay = true;
    _isDay = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_moveAwayAndDespawnCalls, Is.EqualTo(1));
    _despawnInDay = false;

    // Event creature without active event
    _isEventCreature = true;
    _haveActiveEvent = false;
    _isAlerted = false;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_moveAwayAndDespawnCalls, Is.EqualTo(2));
    _isEventCreature = false;

    // Target setup
    var targetGo = new GameObject("target");
    targetGo.transform.position = new Vector3(100f, 0f, 0f);
    var targetChar = targetGo.AddComponent<Character>();
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", targetChar);

    // Flee if not alerted
    ai.m_fleeIfNotAlerted = true;
    ai.m_alertRange = 5f;
    _huntPlayer = false;
    _isAlerted = false;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(1));
    ai.m_fleeIfNotAlerted = false;

    // Flee if low health
    ai.m_fleeIfLowHealth = 0.5f;
    ai.m_fleeTimeSinceHurt = 5f;
    EldritchValheimTestScope.SetField(ai, "m_timeSinceHurt", 1f);
    _charHealthPct = 0.2f;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(2));
    ai.m_fleeIfLowHealth = 0f;

    // Flee in lava
    ai.m_fleeInLava = true;
    _inLava = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(3));
    ai.m_fleeInLava = false;
    _inLava = false;

    // Afraid of fire clears targets
    ai.m_afraidOfFire = true;
    _avoidFireResult = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(EldritchValheimTestScope.GetField<Character>(ai, "m_targetCreature"), Is.Null);
    Assert.That(EldritchValheimTestScope.GetField<StaticTarget>(ai, "m_targetStatic"), Is.Null);
    ai.m_afraidOfFire = false;
    _avoidFireResult = false;

    // NoMonsterArea with target
    _isTamed = false;
    var insideGo = new GameObject("inside_no_monster");
    _insideNoMonsterArea = insideGo.AddComponent<EffectArea>();
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", targetChar);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(4));
    _insideNoMonsterArea = null;

    // NoMonsterArea without target
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", null);
    var areaGo = new GameObject("no_monster");
    _closeNoMonsterArea = areaGo.AddComponent<EffectArea>();
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(5));
    _closeNoMonsterArea = null;

    // Flee if hurt when target unreachable
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", targetChar);
    ai.m_fleeIfHurtWhenTargetCantBeReached = true;
    EldritchValheimTestScope.SetField(ai, "m_timeSinceAttacking", 40f);
    EldritchValheimTestScope.SetField(ai, "m_timeSinceHurt", 5f);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_fleeCalls, Is.EqualTo(6));
    Assert.That(EldritchValheimTestScope.GetField<float>(ai, "m_updateTargetTimer"), Is.EqualTo(1f));
    ai.m_fleeIfHurtWhenTargetCantBeReached = false;

    // Consume item when unalerted
    _isAlerted = false;
    _updateConsumeItemResult = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    _updateConsumeItemResult = false;

    // Circle target
    ai.m_circleTargetInterval = 1f;
    ai.m_circleTargetDuration = 2f;
    EldritchValheimTestScope.SetField(ai, "m_pauseTimer", 5f);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_randomMoveAroundCalls, Is.EqualTo(1));
  }

  [Test]
  public void MonsterUpdateAIMethod_FollowIdleChargeAndEnemyAndFriendAttackBranches()
  {
    var (_, ai, _, _) = CreateRig();

    // No target + follow
    _selectedAttack = null;
    var followGo = new GameObject("follow");
    EldritchValheimTestScope.SetField(ai, "m_follow", followGo);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_followCalls, Is.EqualTo(1));
    Assert.That(_chargeStopCalls, Is.EqualTo(1));

    // No target + no follow -> IdleMovement
    EldritchValheimTestScope.SetField(ai, "m_follow", null);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_idleMoveCalls, Is.EqualTo(1));

    // Circulate while charging
    var staticGo = new GameObject("static");
    staticGo.transform.position = new Vector3(1f, 0f, 0f);
    EldritchValheimTestScope.SetField(ai, "m_targetStatic", staticGo.AddComponent<StaticTarget>());
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.Enemy, range: 5f, interval: 100f, maxAngle: 0f);
    _selectedAttack.m_lastAttackTime = Time.time;
    ai.m_circulateWhileCharging = true;
    _isFlying = false;
    _inAttack = false;
    Assert.That(EldritchValheimTestScope.GetField<StaticTarget>(ai, "m_targetStatic") != null, Is.True, "m_targetStatic should be assigned");
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_randomMoveAroundCalls, Is.EqualTo(1), $"Expected RandomMovementArroundPoint. _follow={_followCalls}, _idle={_idleMoveCalls}, _flee={_fleeCalls}");
    ai.m_circulateWhileCharging = false;

    // Static target in range + visible + angle 0 logs error + attacks
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.Enemy, range: 10f, interval: 0f, maxAngle: 0f, chargeBool: "charge");
    _canSeeStaticTarget = true;
    _isLookingAt = true;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_chargeStartCalls, Is.EqualTo(1));
    Assert.That(_zlogErrorCalls, Is.EqualTo(1));
    Assert.That(_doAttackCalls, Is.EqualTo(1));

    // Static target in range but not looking -> StopMoving
    _isLookingAt = false;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_stopMovingCalls, Is.EqualTo(1));

    // Static target out of range -> MoveTo + ChargeStop
    _canSeeStaticTarget = false;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_moveToCalls, Is.EqualTo(1));

    // Creature target: can see + in range + alerted + attack
    EldritchValheimTestScope.SetField(ai, "m_targetStatic", null);
    var creatureGo = new GameObject("creature");
    creatureGo.transform.position = new Vector3(2f, 0f, 0f);
    var creature = creatureGo.AddComponent<Character>();
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", creature);
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.Enemy, range: 10f, rangeMin: 0f, interval: 0f, maxAngle: 45f);
    _canSeeTarget = true;
    _isAlerted = true;
    _isLookingAt = true;
    ai.m_alertRange = 20f;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_stopMovingCalls, Is.EqualTo(2));
    Assert.That(_doAttackCalls, Is.EqualTo(2));

    // Creature target: pheromone flee clears target
    _pheromoneFlee = true;
    ai.m_fleePheromoneMin = 2f;
    ai.m_fleePheromoneMax = 2f;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(EldritchValheimTestScope.GetField<Character>(ai, "m_targetCreature"), Is.Null);
    Assert.That(_fleeCalls, Is.EqualTo(1));
    _pheromoneFlee = false;

    // Creature target: hunt intercept + unable to attack timer
    EldritchValheimTestScope.SetField(ai, "m_targetCreature", creature);
    _canSeeTarget = false;
    _canHearTarget = false;
    _huntPlayer = true;
    _isPlayerTarget = true;
    _targetVelocity = new Vector3(2f, 0f, 0f);
    EldritchValheimTestScope.SetField(ai, "m_interceptTime", 1f);
    EldritchValheimTestScope.SetField(ai, "m_timeSinceAttacking", 20f);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(EldritchValheimTestScope.GetField<float>(ai, "m_unableToAttackTargetTimer"), Is.EqualTo(15f));

    // Creature target: unseen, moves to last known pos then sets m_beenAtLastPos
    _huntPlayer = false;
    _isPlayerTarget = false;
    _moveToReturnsTrue = true;
    EldritchValheimTestScope.SetField(ai, "m_beenAtLastPos", false);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(EldritchValheimTestScope.GetField<bool>(ai, "m_beenAtLastPos"), Is.True);

    // Creature target: already at last pos -> RandomMovement
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_randomMoveCalls, Is.EqualTo(1));

    // FriendHurt target in range + flag -> DoAttack(target, true)
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.FriendHurt, range: 10f, interval: 0f);
    _friendTarget = creature;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_doAttackCalls, Is.EqualTo(3));

    // Friend target in range + !flag -> RandomMovement
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.Friend, range: 10f, interval: 999f);
    _selectedAttack.m_lastAttackTime = Time.time;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_randomMoveCalls, Is.EqualTo(2));

    // Friend target out of range -> MoveTo
    _selectedAttack = CreateAttackItem(ItemDrop.ItemData.AiTarget.Friend, range: 0.1f, interval: 0f);
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_moveToCalls, Is.GreaterThanOrEqualTo(2));

    // No friend found -> RandomMovement around self
    _friendTarget = null;
    Assert.That(ai.MonsterUpdateAIMethod(0.1f), Is.True);
    Assert.That(_randomMoveCalls, Is.EqualTo(3));
  }

  private static void ResetStubs()
  {
    _baseUpdateAiResult = true;
    _isSleeping = false;
    _updateSleepCalls = 0;
    _huntPlayer = false;
    _isAlerted = false;
    _canHearTarget = false;
    _canSeeTarget = false;
    _updateRidingResult = false;
    _isSwimming = false;
    _despawnInDay = false;
    _isDay = false;
    _isEventCreature = false;
    _haveActiveEvent = true;
    _inLava = false;
    _avoidFireResult = false;
    _isTamed = false;
    _insideNoMonsterArea = null;
    _closeNoMonsterArea = null;
    _updateConsumeItemResult = false;
    _selectedAttack = null;
    _isTakingOff = false;
    _isCharging = false;
    _inAttack = false;
    _isFlying = false;
    _canSeeStaticTarget = false;
    _isLookingAt = false;
    _pheromoneFlee = false;
    _moveToReturnsTrue = false;
    _friendTarget = null;
    _isPlayerTarget = false;
    _targetStealth = 1f;
    _targetRadius = 0.5f;
    _targetVelocity = Vector3.zero;
    _charHealth = 100f;
    _charMaxHealth = 100f;
    _charHealthPct = 1f;
    _timeSinceLastAttack = 10f;
    _addWeaponCalls = 0;
    _targetCollider = null;
    _moveToWaterCalls = 0;
    _moveAwayAndDespawnCalls = 0;
    _fleeCalls = 0;
    _stopMovingCalls = 0;
    _doAttackCalls = 0;
    _moveToCalls = 0;
    _chargeStartCalls = 0;
    _chargeStopCalls = 0;
    _followCalls = 0;
    _idleMoveCalls = 0;
    _randomMoveAroundCalls = 0;
    _randomMoveCalls = 0;
    _zlogErrorCalls = 0;
    _setAlertedCalls = 0;
    _lastSetAlertedValue = false;
    CharacterHits.Clear();
  }

  private void PatchDeclared(Type type, string methodName, string prefixName, Type[]? paramTypes = null)
  {
    var method = paramTypes != null
      ? AccessTools.Method(type, methodName, paramTypes)
      : AccessTools.Method(type, methodName);
    if (method == null)
    {
      return;
    }
    var target = method.DeclaringType != null && method.DeclaringType != type
      ? AccessTools.DeclaredMethod(method.DeclaringType, methodName, paramTypes) ?? method
      : method;
    _scope.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(XenoDroneMonsterAITests), prefixName));
  }

  private static bool Skip() => false;
  private static bool StubBaseUpdateAI(ref bool __result) { __result = _baseUpdateAiResult; return false; }
  private static bool StubUpdateTarget(out bool canHearTarget, out bool canSeeTarget) { canHearTarget = _canHearTarget; canSeeTarget = _canSeeTarget; return false; }
  private static bool StubSelectBestAttack(ref ItemDrop.ItemData? __result) { __result = _selectedAttack; return false; }
  private static bool StubDoAttack() { _doAttackCalls++; return false; }
  private static bool StubUpdateConsumeItem(ref bool __result) { __result = _updateConsumeItemResult; return false; }
  private static bool StubDespawnInDay(ref bool __result) { __result = _despawnInDay; return false; }
  private static bool StubPheromoneFlee(ref bool __result) { __result = _pheromoneFlee; return false; }
  private static bool StubChargeStart() { _chargeStartCalls++; return false; }
  private static bool StubChargeStop() { _chargeStopCalls++; return false; }
  private static bool StubIsCharging(ref bool __result) { __result = _isCharging; return false; }
  private static bool StubIsTakingOff(ref bool __result) { __result = _isTakingOff; return false; }
  private static bool StubIsSleeping(ref bool __result) { __result = _isSleeping; return false; }
  private static bool StubUpdateSleep() { _updateSleepCalls++; return false; }
  private static bool StubHuntPlayer(ref bool __result) { __result = _huntPlayer; return false; }
  private static bool StubSetHuntPlayer() => false;
  private static bool StubSetAlerted(bool alert) { _setAlertedCalls++; _lastSetAlertedValue = alert; return false; }
  private static bool StubIsAlerted(ref bool __result) { __result = _isAlerted; return false; }
  private static bool StubIsEventCreature(ref bool __result) { __result = _isEventCreature; return false; }
  private static bool StubMoveToWater() { _moveToWaterCalls++; return false; }
  private static bool StubMoveAwayAndDespawn() { _moveAwayAndDespawnCalls++; return false; }
  private static bool StubFlee() { _fleeCalls++; return false; }
  private static bool StubAvoidFire(ref bool __result) { __result = _avoidFireResult; return false; }
  private static bool StubRandomMoveAround() { _randomMoveAroundCalls++; return false; }
  private static bool StubRandomMove() { _randomMoveCalls++; return false; }
  private static bool StubFollow() { _followCalls++; return false; }
  private static bool StubIdleMove() { _idleMoveCalls++; return false; }
  private static bool StubCanSeeStaticTarget(ref bool __result) { __result = _canSeeStaticTarget; return false; }
  private static bool StubLookAt() => false;
  private static bool StubIsLookingAt(ref bool __result) { __result = _isLookingAt; return false; }
  private static bool StubStopMoving() { _stopMovingCalls++; return false; }
  private static bool StubMoveTo(ref bool __result) { _moveToCalls++; __result = _moveToReturnsTrue; return false; }
  private static bool StubFriendTarget(ref Character? __result) { __result = _friendTarget; return false; }
  private static bool StubGetHealth(ref float __result) { __result = _charHealth; return false; }
  private static bool StubGetMaxHealth(ref float __result) { __result = _charMaxHealth; return false; }
  private static bool StubGetHealthPct(ref float __result) { __result = _charHealthPct; return false; }
  private static bool StubGetZDOID(ref ZDOID __result) { __result = TestAttackerId; return false; }
  private static bool StubGetCollider(ref Collider? __result) { __result = _targetCollider; return false; }
  private static bool StubCharacterDamage(HitData hit) { CharacterHits.Add(hit); return false; }
  private static bool StubIsSwimming(ref bool __result) { __result = _isSwimming; return false; }
  private static bool StubInLava(ref bool __result) { __result = _inLava; return false; }
  private static bool StubIsTamed(ref bool __result) { __result = _isTamed; return false; }
  private static bool StubInAttack(ref bool __result) { __result = _inAttack; return false; }
  private static bool StubIsFlying(ref bool __result) { __result = _isFlying; return false; }
  private static bool StubTimeSinceLastAttack(ref float __result) { __result = _timeSinceLastAttack; return false; }
  private static bool StubTargetRadius(ref float __result) { __result = _targetRadius; return false; }
  private static bool StubTargetStealth(ref float __result) { __result = _targetStealth; return false; }
  private static bool StubTargetVelocity(ref Vector3 __result) { __result = _targetVelocity; return false; }
  private static bool StubGetTopPoint(Character __instance, ref Vector3 __result) { __result = __instance.transform.position; return false; }
  private static bool StubIsPlayer(ref bool __result) { __result = _isPlayerTarget; return false; }
  private static bool StubClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result) { __result = __instance.transform.position; return false; }
  private static bool StubStaticClosestPoint(StaticTarget __instance, ref Vector3 __result) { __result = __instance.transform.position; return false; }
  private static bool StubStaticCenter(StaticTarget __instance, ref Vector3 __result) { __result = __instance.transform.position; return false; }
  private static bool StubIsDay(ref bool __result) { __result = _isDay; return false; }
  private static bool StubHaveActiveEvent(ref bool __result) { __result = _haveActiveEvent; return false; }
  private static bool StubIsInsideNoMonsterArea(ref EffectArea? __result) { __result = _insideNoMonsterArea; return false; }
  private static bool StubCloseNoMonsterArea(ref EffectArea? __result) { __result = _closeNoMonsterArea; return false; }
  private static bool StubUpdateRiding(ref bool __result) { __result = _updateRidingResult; return false; }
  private static bool StubAttackIsDone(ref bool __result) { __result = false; return false; }
  private static bool StubZLogError() { _zlogErrorCalls++; return false; }
  private static bool StubAddWeapons() { _addWeaponCalls++; return false; }
  private static bool StubEmptyInventory(ref List<ItemDrop.ItemData> __result) { __result = new List<ItemDrop.ItemData>(); return false; }
}
