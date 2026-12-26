using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class DefenseAreaTriggerTests
{
  private static readonly MethodInfo OnTriggerEnterMethod =
    typeof(DefenseAreaTrigger).GetMethod("OnTriggerEnter", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnTriggerExitMethod =
    typeof(DefenseAreaTrigger).GetMethod("OnTriggerExit", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo CurrentEnemiesField =
    typeof(DefenseAreaTrigger).GetField("_currentEnemies", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private int _prevCharacterTriggerLayer;

  private static readonly Dictionary<Character, bool> IsPlayerMap = new();
  private static readonly Dictionary<Character, bool> IsTamedMap = new();
  private static readonly Dictionary<Character, bool> IsDeadMap = new();

  [SetUp]
  public void SetUp()
  {
    _prevCharacterTriggerLayer = LayerHelpers.CharacterTriggerLayer;
    LayerHelpers.CharacterTriggerLayer = 22;

    IsPlayerMap.Clear();
    IsTamedMap.Clear();
    IsDeadMap.Clear();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.defensearea.{Guid.NewGuid():N}");

    var isPlayer = AccessTools.Method(typeof(Character), nameof(Character.IsPlayer), Type.EmptyTypes);
    var isTamed = AccessTools.Method(typeof(Character), nameof(Character.IsTamed), new[] { typeof(float) });
    var isDead = AccessTools.Method(typeof(Character), nameof(Character.IsDead), Type.EmptyTypes);

    if (isPlayer != null)
    {
      _harmony.Patch(isPlayer, prefix: new HarmonyMethod(typeof(DefenseAreaTriggerTests), nameof(Character_IsPlayer)));
    }
    if (isTamed != null)
    {
      _harmony.Patch(isTamed, prefix: new HarmonyMethod(typeof(DefenseAreaTriggerTests), nameof(Character_IsTamed)));
    }
    if (isDead != null)
    {
      _harmony.Patch(isDead, prefix: new HarmonyMethod(typeof(DefenseAreaTriggerTests), nameof(Character_IsDead)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    IsPlayerMap.Clear();
    IsTamedMap.Clear();
    IsDeadMap.Clear();
    LayerHelpers.CharacterTriggerLayer = _prevCharacterTriggerLayer;
    _unity.Dispose();
  }

  private static bool Character_IsPlayer(Character __instance, ref bool __result)
  {
    __result = IsPlayerMap.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool Character_IsTamed(Character __instance, float __0, ref bool __result)
  {
    __result = IsTamedMap.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool Character_IsDead(Character __instance, ref bool __result)
  {
    __result = IsDeadMap.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private (DefenseAreaTrigger trigger, GameObject root, BoxCollider collider) CreateTrigger(string name = "DefenseArea")
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var col = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(go, col);
    var trigger = go.AddComponent<DefenseAreaTrigger>();
    go.SetActive(true);
    return (trigger, go, col);
  }

  private (GameObject root, BoxCollider col, Character character) CreateCharacterWithCollider(
    string name,
    bool isPlayer = false,
    bool isTamed = false,
    bool isDead = false,
    bool childCollider = false)
  {
    var root = new GameObject(name);
    var ch = (Character)RuntimeHelpers.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(root, ch);
    IsPlayerMap[ch] = isPlayer;
    IsTamedMap[ch] = isTamed;
    IsDeadMap[ch] = isDead;

    var colliderGo = root;
    if (childCollider)
    {
      colliderGo = new GameObject($"{name}_Hitbox");
      colliderGo.transform.SetParent(root.transform, false);
    }

    var col = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(colliderGo, col);
    return (root, col, ch);
  }

  private static void InvokeTriggerEnter(DefenseAreaTrigger trigger, Collider col)
  {
    OnTriggerEnterMethod.Invoke(trigger, new object[] { col });
  }

  private static void InvokeTriggerExit(DefenseAreaTrigger trigger, Collider col)
  {
    OnTriggerExitMethod.Invoke(trigger, new object[] { col });
  }

  private static HashSet<Transform> GetInternalEnemies(DefenseAreaTrigger trigger)
  {
    return (HashSet<Transform>)CurrentEnemiesField.GetValue(trigger)!;
  }

  [Test]
  public void Awake_CachesColliderAndAssignsCharacterTriggerLayer()
  {
    var (trigger, root, col) = CreateTrigger();

    Assert.That(trigger.triggerCollider, Is.SameAs(col));
    Assert.That(root.layer, Is.EqualTo(22));
    Assert.That(trigger.CurrentEnemies, Is.Empty);
  }

  [Test]
  public void OnTriggerEnter_AddsHostileAliveCharacterRoot_AndDeduplicates()
  {
    var (trigger, _, _) = CreateTrigger();
    var (enemyRoot, childCol, _) = CreateCharacterWithCollider("Draugr", childCollider: true);

    InvokeTriggerEnter(trigger, childCol);
    InvokeTriggerEnter(trigger, childCol);

    var enemies = trigger.CurrentEnemies.ToList();
    Assert.That(enemies, Has.Count.EqualTo(1));
    Assert.That(enemies[0], Is.SameAs(enemyRoot.transform));
  }

  [Test]
  public void OnTriggerEnter_IgnoresPlayerTamedDeadAndNonCharacterColliders()
  {
    var (trigger, _, _) = CreateTrigger();
    var (_, playerCol, _) = CreateCharacterWithCollider("Player", isPlayer: true);
    var (_, tamedCol, _) = CreateCharacterWithCollider("Wolf", isTamed: true);
    var (_, deadCol, _) = CreateCharacterWithCollider("Skeleton", isDead: true);

    var propGo = new GameObject("EnemyCrate");
    var propCol = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(propGo, propCol);

    InvokeTriggerEnter(trigger, playerCol);
    InvokeTriggerEnter(trigger, tamedCol);
    InvokeTriggerEnter(trigger, deadCol);
    InvokeTriggerEnter(trigger, propCol);

    Assert.That(trigger.CurrentEnemies, Is.Empty);
  }

  [Test]
  public void OnTriggerExit_RemovesTrackedEnemy_AndIgnoresInvalidOrUntracked()
  {
    var (trigger, _, _) = CreateTrigger();
    var (enemyA, colA, _) = CreateCharacterWithCollider("EnemyA");
    var (enemyB, colB, _) = CreateCharacterWithCollider("EnemyB");
    var (_, playerCol, _) = CreateCharacterWithCollider("Player", isPlayer: true);

    InvokeTriggerEnter(trigger, colA);
    InvokeTriggerEnter(trigger, colB);
    Assert.That(trigger.CurrentEnemies.Count(), Is.EqualTo(2));

    InvokeTriggerExit(trigger, playerCol);
    InvokeTriggerExit(trigger, colA);

    var remaining = trigger.CurrentEnemies.ToList();
    Assert.That(remaining, Is.EqualTo(new[] { enemyB.transform }));

    // Exiting again when already removed should be a safe no-op.
    InvokeTriggerExit(trigger, colA);
    Assert.That(trigger.CurrentEnemies.ToList(), Is.EqualTo(new[] { enemyB.transform }));
    Assert.That(enemyA, Is.Not.Null);
  }

  [Test]
  public void FindParent_ResolvesSelfAncestorOrNull()
  {
    var root = new GameObject("EnemyRoot");
    var mid = new GameObject("Body");
    var leaf = new GameObject("Foot");
    mid.transform.SetParent(root.transform, false);
    leaf.transform.SetParent(mid.transform, false);

    Assert.That(DefenseAreaTrigger.FindParent(leaf.transform, t => t.name == "Foot"), Is.SameAs(leaf.transform));
    Assert.That(DefenseAreaTrigger.FindParent(leaf.transform, t => t.name == "Body"), Is.SameAs(mid.transform));
    Assert.That(DefenseAreaTrigger.FindParent(leaf.transform, t => t.name == "EnemyRoot"), Is.SameAs(root.transform));
    Assert.That(DefenseAreaTrigger.FindParent(leaf.transform, t => t.name == "Missing"), Is.Null);
    Assert.That(DefenseAreaTrigger.FindParent(null, _ => true), Is.Null);
  }

  [Test]
  public void Prune_RemovesDeadDestroyedAndInactive_KeepsAliveAndActiveNonCharacter()
  {
    var (trigger, _, _) = CreateTrigger();
    var (aliveEnemy, aliveCol, _) = CreateCharacterWithCollider("AliveEnemy", isDead: false);
    var (deadLaterEnemy, deadLaterCol, deadLaterChar) = CreateCharacterWithCollider("DyingEnemy", isDead: false);
    var (destroyedEnemy, destroyedCol, _) = CreateCharacterWithCollider("DestroyedEnemy", isDead: false);
    var (inactiveEnemy, inactiveCol, _) = CreateCharacterWithCollider("InactiveEnemy", isDead: false);

    InvokeTriggerEnter(trigger, aliveCol);
    InvokeTriggerEnter(trigger, deadLaterCol);
    InvokeTriggerEnter(trigger, destroyedCol);
    InvokeTriggerEnter(trigger, inactiveCol);

    var nonCharActive = new GameObject("ActiveMarker");
    GetInternalEnemies(trigger).Add(nonCharActive.transform);

    // Transition tracked targets into prunable states after entering.
    IsDeadMap[deadLaterChar] = true;
    UnityEngine.Object.Destroy(destroyedEnemy);
    inactiveEnemy.SetActive(false);

    trigger.Prune();

    var remaining = trigger.CurrentEnemies.ToList();
    Assert.That(remaining, Has.Count.EqualTo(2));
    Assert.That(remaining.Any(t => ReferenceEquals(t, aliveEnemy.transform)), Is.True);
    Assert.That(remaining.Any(t => ReferenceEquals(t, nonCharActive.transform)), Is.True);
    Assert.That(remaining.Any(t => ReferenceEquals(t, deadLaterEnemy.transform)), Is.False);
    Assert.That(remaining.Any(t => ReferenceEquals(t, inactiveEnemy.transform)), Is.False);
  }
}
