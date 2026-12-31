using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Prefabs;
using VehicleTools.RPC;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallBeaconComponentTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;

  private static readonly FieldInfo ZNetInstanceField = typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetViewZdoField = typeof(ZNetView).GetField("m_zdo", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo CharacterAnimatorField = typeof(Character).GetField("m_animator", AnyMember)!;
  private static readonly FieldInfo HumanoidInventoryField = typeof(Humanoid).GetField("m_inventory", AnyMember)!;

  private object? _prevZNet;
  private object? _prevZdoMan;
  private Player? _prevLocalPlayer;
  private Action<ItemDrop.ItemData>? _prevOnOpenConfigurator;
  private readonly List<ZDO> _createdZdos = new();

  private static readonly List<(AvatarIKGoal Goal, Vector3 Pos)> IkPositions = new();
  private static readonly List<(AvatarIKGoal Goal, float Weight)> IkWeights = new();
  private static readonly List<Vector3> LookAtPositions = new();
  private static readonly List<float> LookAtWeights = new();
  private static readonly List<string> PlayerMessages = new();
  private static readonly List<(MessageHud.MessageType Type, string Text)> PlayerMessageEntries = new();
  private static readonly List<ItemDrop.ItemData> UnequippedItems = new();
  private static readonly List<ItemDrop.ItemData> EquippedItems = new();
  private static int _broadcastVfxCalls;
  private static bool _isPlayerDead;
  private static bool _isOwnerOverride = true;
  private static int _claimOwnershipCalls;
  private static int _rendererSetPropertyBlockCalls;
  private static readonly Dictionary<Light, float> LightIntensities = new();
  private static readonly Dictionary<Light, bool> LightEnabled = new();

  private static bool SkipPrefix() => false;

  private static bool IsDeadPrefix(ref bool __result)
  {
    __result = _isPlayerDead;
    return false;
  }

  private static bool IsOwnerPrefix(ref bool __result)
  {
    __result = _isOwnerOverride;
    return false;
  }

  private static bool ClaimOwnershipPrefix()
  {
    _claimOwnershipCalls++;
    _isOwnerOverride = true;
    return false;
  }

  private static bool ShaderPropertyToIDPrefix(string __0, ref int __result)
  {
    __result = 42;
    return false;
  }

  private static bool RendererSetPropertyBlockPrefix()
  {
    _rendererSetPropertyBlockCalls++;
    return false;
  }

  private static bool LightSetIntensityPrefix(Light __instance, float __0)
  {
    LightIntensities[__instance] = __0;
    return false;
  }

  private static bool LightSetEnabledPrefix(Behaviour __instance, bool __0)
  {
    if (__instance is Light light)
    {
      LightEnabled[light] = __0;
      return false;
    }

    return true;
  }

  private static bool UnequipItemPrefix(ItemDrop.ItemData __0)
  {
    if (__0 != null)
    {
      __0.m_equipped = false;
      UnequippedItems.Add(__0);
    }

    return false;
  }

  private static bool EquipItemPrefix(ItemDrop.ItemData __0, ref bool __result)
  {
    if (__0 != null)
    {
      __0.m_equipped = true;
      EquippedItems.Add(__0);
    }

    __result = true;
    return false;
  }

  private static bool SetIKPositionPrefix(AvatarIKGoal __0, Vector3 __1)
  {
    IkPositions.Add((__0, __1));
    return false;
  }

  private static bool SetIKPositionWeightPrefix(AvatarIKGoal __0, float __1)
  {
    IkWeights.Add((__0, __1));
    return false;
  }

  private static bool SetLookAtPositionPrefix(Vector3 __0)
  {
    LookAtPositions.Add(__0);
    return false;
  }

  private static bool SetLookAtWeightPrefix(float __0)
  {
    LookAtWeights.Add(__0);
    return false;
  }

  private static bool PlayerMessagePrefix(MessageHud.MessageType __0, string __1)
  {
    PlayerMessages.Add(__1);
    PlayerMessageEntries.Add((__0, __1));
    return false;
  }

  private static bool BroadcastVfxPrefix()
  {
    _broadcastVfxCalls++;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony($"test.vehicletools.recallbeaconcomp.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevOnOpenConfigurator = VehicleRecallController.OnOpenConfiguratorRequested;

    IkPositions.Clear();
    IkWeights.Clear();
    LookAtPositions.Clear();
    LookAtWeights.Clear();
    PlayerMessages.Clear();
    PlayerMessageEntries.Clear();
    UnequippedItems.Clear();
    EquippedItems.Clear();
    LightIntensities.Clear();
    LightEnabled.Clear();
    _broadcastVfxCalls = 0;
    _isPlayerDead = false;
    _isOwnerOverride = true;
    _claimOwnershipCalls = 0;
    _rendererSetPropertyBlockCalls = 0;
    _createdZdos.Clear();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();
    PowerServiceRegistry.Reset();
    VehicleRecallController.OnOpenConfiguratorRequested = null;

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    var skip = new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(
      AccessTools.Method(typeof(Animator), nameof(Animator.SetIKPosition), new[] { typeof(AvatarIKGoal), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SetIKPositionPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Animator), nameof(Animator.SetIKPositionWeight), new[] { typeof(AvatarIKGoal), typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SetIKPositionWeightPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Animator), nameof(Animator.SetLookAtPosition), new[] { typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SetLookAtPositionPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Animator), nameof(Animator.SetLookAtWeight), new[] { typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SetLookAtWeightPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Animator), nameof(Animator.SetLookAtWeight), new[] { typeof(float), typeof(float), typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SetLookAtWeightPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsDead)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(IsDeadPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsDead)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(IsDeadPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(IsOwnerPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(ClaimOwnershipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(ShaderPropertyToIDPrefix)));
    _harmony.Patch(AccessTools.Constructor(typeof(MaterialPropertyBlock)), prefix: skip);
    _harmony.Patch(
      AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }),
      prefix: skip);
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)),
      prefix: skip);
    _harmony.Patch(
      AccessTools.Method(typeof(Renderer), nameof(Renderer.GetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      prefix: skip);
    _harmony.Patch(
      AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(RendererSetPropertyBlockPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Light), nameof(Light.type)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Light), nameof(Light.color)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Light), nameof(Light.range)), prefix: skip);
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Light), nameof(Light.intensity)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(LightSetIntensityPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(LightSetEnabledPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.Message)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(PlayerMessagePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.Message)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(PlayerMessagePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleRecallRPC), nameof(VehicleRecallRPC.BroadcastVfxToNearbyPeers)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(BroadcastVfxPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Humanoid), nameof(Humanoid.UnequipItem)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(UnequipItemPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Humanoid), nameof(Humanoid.EquipItem)),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(EquipItemPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    RecallTransferVfxPool.ClearAll();
    VehicleRecallBeaconComponent.ClearActiveBeacons();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();
    PowerServiceRegistry.Reset();
    VehicleRecallController.OnOpenConfiguratorRequested = _prevOnOpenConfigurator;
    Player.m_localPlayer = _prevLocalPlayer;
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, id);
    zdo.SetOwner(100L);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject root, VehicleRecallBeaconComponent beacon, Transform teleportPoint, Transform handheldPoint, Transform handheldVisual, ZDO zdo)
    CreateBeacon(bool withPoints = true, int parentVehicleId = 0, float storedEnergy = 0f)
  {
    var root = new GameObject("vehicle_recall_beacon");
    root.transform.position = new Vector3(10f, 2f, 20f);

    Transform? tp = null;
    Transform? hp = null;
    Transform? visual = null;
    if (withPoints)
    {
      var tpGo = new GameObject(VehicleRecallBeaconPrefab.TeleportPointChildName);
      tpGo.transform.SetParent(root.transform, false);
      tpGo.transform.localPosition = new Vector3(0f, 1.029f, -1f);
      tp = tpGo.transform;

      var hpGo = new GameObject(VehicleRecallBeaconPrefab.HandheldPointChildName);
      hpGo.transform.SetParent(root.transform, false);
      hpGo.transform.localPosition = new Vector3(-0.011f, 0.798f, -0.373f);
      hp = hpGo.transform;

      var visualGo = new GameObject(VehicleRecallBeaconPrefab.HandheldVisualChildName);
      visualGo.transform.SetParent(hp, false);
      visualGo.transform.localPosition = new Vector3(0.004f, 0.02f, -0.016f);
      var halfPitch = 55.6f * 0.5f * Mathf.Deg2Rad;
      visualGo.transform.localRotation = new Quaternion(Mathf.Sin(halfPitch), 0f, 0f, Mathf.Cos(halfPitch));
      visual = visualGo.transform;
    }

    var zdo = CreateZdo(1u);
    if (parentVehicleId > 0) zdo.Set(VehicleZdoVars.MBParentId, parentVehicleId);
    if (storedEnergy > 0f) zdo.Set(VehicleZdoVars.RecallBeaconEnergy, storedEnergy);

    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _harness.Registry.RegisterComponent(root, nv);
    ZNetViewZdoField.SetValue(nv, zdo);

    var beacon = root.AddComponent<VehicleRecallBeaconComponent>();
    return (root, beacon, tp!, hp!, visual!, zdo);
  }

  private (GameObject go, Player player, Animator animator, Inventory inventory) CreatePlayerWithInventory()
  {
    var go = new GameObject("TestPlayer");
    go.SetActive(false);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(go, player);

    var animator = (Animator)FormatterServices.GetUninitializedObject(typeof(Animator));
    _harness.Registry.RegisterComponent(go, animator);
    CharacterAnimatorField.SetValue(player, animator);

    var inv = new Inventory("PlayerInv", null, 8, 4);
    HumanoidInventoryField.SetValue(player, inv);

    return (go, player, animator, inv);
  }

  private static ItemDrop.ItemData CreateRecallToolItem(float charge = 0f, int quality = 1)
  {
    var dropPrefab = new GameObject(PrefabNames.VehicleRecallTool);
    var item = new ItemDrop.ItemData
    {
      m_dropPrefab = dropPrefab,
      m_quality = quality,
      m_stack = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxStackSize = 1,
        m_maxDurability = 100f,
        m_useDurability = true
      }
    };
    RecallItemDataCodec.WriteChargeOnly(item.m_customData, charge, 100f);
    return item;
  }

  private static ItemDrop.ItemData CreateEitrItem(int stack = 2)
  {
    return new ItemDrop.ItemData
    {
      m_stack = stack,
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$item_eitr",
        m_maxStackSize = 20
      }
    };
  }

  private static ItemDrop.ItemData CreateSurtlingCoreItem(int stack = 2)
  {
    return new ItemDrop.ItemData
    {
      m_stack = stack,
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$item_surtlingcore",
        m_maxStackSize = 10
      }
    };
  }

  [Test]
  public void Interact_WhenBeaconEmpty_NotifiesPlayer_AndAcceptsSurtlingCoreFueling()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 0f);
    var (_, player, _, inv) = CreatePlayerWithInventory();
    var tool = CreateRecallToolItem(charge: 0f);
    inv.AddItem(tool);

    // Interacting with empty beacon still binds without requiring power, shows both the bound message
    // and the empty beacon energy notice on TopLeft (never Center).
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    var bindingAfterEmptyInteract = RecallItemDataCodec.Read(tool.m_customData);
    Assert.That(bindingAfterEmptyInteract.IsBound, Is.True);
    Assert.That(bindingAfterEmptyInteract.VehiclePersistentId, Is.EqualTo(77));
    Assert.That(
      PlayerMessageEntries,
      Has.Some.EqualTo((MessageHud.MessageType.TopLeft, ToolsTranslations.Recall_StatusBound)));
    Assert.That(
      PlayerMessageEntries,
      Has.Some.EqualTo((MessageHud.MessageType.TopLeft, ToolsTranslations.RecallBeacon_ErrorNoEnergy)));
    Assert.That(
      PlayerMessageEntries,
      Has.None.Matches<(MessageHud.MessageType Type, string Text)>(entry => entry.Type == MessageHud.MessageType.Center));
    Assert.That(PlayerMessages, Has.Some.Contains("no energy"));

    // Feed Surtling Core directly via UseItem (1-8)
    var cores = CreateSurtlingCoreItem(2);
    inv.AddItem(cores);
    Assert.That(beacon.UseItem(player, cores), Is.True);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(25f).Within(0.01f));

    // Feed Surtling Core directly via UseItem even if Eitr is also in inventory
    inv.AddItem(CreateEitrItem(1));
    Assert.That(beacon.UseItem(player, cores), Is.True);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(50f).Within(0.01f));

    // Shift+E (alt) opens configurator; Hold E does nothing
    ItemDrop.ItemData? openedTool = null;
    VehicleRecallController.OnOpenConfiguratorRequested = item => openedTool = item;
    Assert.That(beacon.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(openedTool, Is.Null);
    Assert.That(beacon.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(openedTool, Is.SameAs(tool));

    // FindNearestBeaconTransform finds active beacon within range
    Assert.That(VehicleRecallBeaconComponent.FindNearestBeaconTransform(beacon.transform.position + Vector3.right, 3f), Is.SameAs(beacon.transform));
    Assert.That(VehicleRecallBeaconComponent.FindNearestBeaconTransform(beacon.transform.position + Vector3.right * 20f, 3f), Is.Null);
    Assert.That(visual.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void Interact_UnequipsToolWhileSlotted_ChargesContinuously_PreservesBaseScale_AndReEquips()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    visual.localScale = new Vector3(0.25f, 0.25f, 0.25f);
    beacon.CacheHierarchyPoints();

    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    var tool = CreateRecallToolItem(charge: 0f);
    tool.m_equipped = true;
    inv.AddItem(tool);

    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(UnequippedItems, Contains.Item(tool));
    Assert.That(tool.m_equipped, Is.False);
    Assert.That(visual.localScale, Is.EqualTo(new Vector3(0.25f, 0.25f, 0.25f)));

    // Step through SlottingIn and full ActiveChargingDuration -> tool charges continuously to full 100
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 0.05f);
    beacon.StepHandheldAnimation(0.5f);
    beacon.StepHandheldAnimation(beacon.ActiveChargingDuration - 0.5f);
    var chargedState = RecallItemDataCodec.Read(tool.m_customData);
    Assert.That(chargedState.StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(visual.localScale, Is.EqualTo(new Vector3(0.25f, 0.25f, 0.25f)));

    // Finish animation -> tool is re-equipped, charged message shown, and visual hidden
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(beacon.ActiveChargingDuration));
    Assert.That(EquippedItems, Contains.Item(tool));
    Assert.That(tool.m_equipped, Is.True);
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_StatusCharged));
  }

  [Test]
  public void ProximityCharge_IsDisabledByDefault_AndWaitForInteractSlotsAndChargesDuringChargingPhase()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 25f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    Player.m_localPlayer = player;

    var tool = CreateRecallToolItem(charge: 0f);
    inv.AddItem(tool);

    // Standing right next to a 25-energy beacon must NOT silently drain it before pressing [E]
    _harness.StepUpdate(0.6f);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(25f).Within(0.01f));
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.EqualTo(0f).Within(0.01f));
    Assert.That(beacon.IsSlotAnimationActive, Is.False);

    // Pressing [E] starts slot animation with ZERO upfront energy drained
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    Assert.That(visual.gameObject.activeSelf, Is.True);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(25f).Within(0.01f));
    Assert.That(_broadcastVfxCalls, Is.EqualTo(0));

    // Duplicate [E] during active slot animation does not reset or interrupt it
    beacon.StepHandheldAnimation(0.25f);
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);

    // Entering Charging emits VFX immediately and transfers energy during Charging
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds);
    Assert.That(_broadcastVfxCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.GreaterThan(0f));

    // Stepping into SlottingOut flushes any remaining transfer cleanly
    beacon.StepHandheldAnimation(beacon.ActiveChargingDuration);
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.EqualTo(25f).Within(0.01f));
    Assert.That(beacon.StoredEnergy, Is.EqualTo(0f).Within(0.01f));

    // Completing returns to idle
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotOutDurationSeconds + 0.1f);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void SlotAnimation_AbortsCleanlyWhenPlayerMovesAwayOrDies_AndRestoresEquippedTool()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 200f);
    var (playerGo, player, animator, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    var tool = CreateRecallToolItem(charge: 0f);
    tool.m_equipped = true;
    inv.AddItem(tool);

    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    Assert.That(tool.m_equipped, Is.False);

    // Moving beyond abort distance aborts cleanly and restores equipped tool
    playerGo.transform.position = beacon.transform.position + Vector3.right * 10f;
    beacon.StepHandheldAnimation(0.1f);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(beacon.CurrentGlowIntensity, Is.EqualTo(0f));
    Assert.That(beacon.CurrentHandIkWeight, Is.EqualTo(0f));
    Assert.That(beacon.CurrentLookAtWeight, Is.EqualTo(0f));
    Assert.That(tool.m_equipped, Is.True);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);

    // Dying mid-slot also aborts cleanly
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    _isPlayerDead = true;
    beacon.StepHandheldAnimation(0.1f);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void AlreadyFullTool_UseItemFallback_FallbackHierarchy_GlowRenderer_AndOwnershipClaim()
  {
    // Ground beacon with already-full tool reports already full
    var (_, groundBeacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 100f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = groundBeacon.transform.position + Vector3.right;
    var fullTool = CreateRecallToolItem(charge: 100f);
    inv.AddItem(fullTool);
    Assert.That(groundBeacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_StatusAlreadyFull));

    // UseItem matches Recall Tool via shared name even when m_dropPrefab is null
    var sharedOnlyTool = new ItemDrop.ItemData
    {
      m_dropPrefab = null,
      m_quality = 1,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxDurability = 100f
      }
    };
    RecallItemDataCodec.WriteChargeOnly(sharedOnlyTool.m_customData, 0f, 100f);
    Assert.That(groundBeacon.UseItem(player, sharedOnlyTool), Is.True);
    Assert.That(groundBeacon.IsSlotAnimationActive, Is.True);

    // Non-owner StoredEnergy write claims ownership
    _isOwnerOverride = false;
    groundBeacon.StoredEnergy = 80f;
    Assert.That(_claimOwnershipCalls, Is.EqualTo(1));
    Assert.That(groundBeacon.StoredEnergy, Is.EqualTo(80f).Within(0.01f));

    // Nested (Clone) hierarchy discovery + renderer emission glow update
    var nestedRoot = new GameObject("beacon_nested");
    var wrapper = new GameObject("wrapper");
    wrapper.transform.SetParent(nestedRoot.transform, false);
    var nestedHp = new GameObject(VehicleRecallBeaconPrefab.HandheldPointChildName + "(Clone)");
    nestedHp.transform.SetParent(wrapper.transform, false);
    var nestedVisual = new GameObject(VehicleRecallBeaconPrefab.HandheldVisualChildName + "(Clone)");
    nestedVisual.transform.SetParent(nestedHp.transform, false);
    var fakeRenderer = (MeshRenderer)FormatterServices.GetUninitializedObject(typeof(MeshRenderer));
    _harness.Registry.RegisterComponent(nestedVisual, fakeRenderer);

    var zdo = CreateZdo(99u);
    zdo.Set(VehicleZdoVars.RecallBeaconEnergy, 150f);
    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _harness.Registry.RegisterComponent(nestedRoot, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    var nestedBeacon = nestedRoot.AddComponent<VehicleRecallBeaconComponent>();
    playerGo.transform.position = nestedRoot.transform.position + Vector3.right;

    Assert.That(nestedBeacon.HandheldPoint, Is.SameAs(nestedHp.transform));
    Assert.That(nestedBeacon.HandheldVisual, Is.SameAs(nestedVisual.transform));
    RecallItemDataCodec.WriteChargeOnly(sharedOnlyTool.m_customData, 0f, 100f);
    Assert.That(nestedBeacon.UseItem(player, sharedOnlyTool), Is.True);
    nestedBeacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds * 0.5f);
    Assert.That(_rendererSetPropertyBlockCalls, Is.GreaterThan(0));
    UnityEngine.Object.Destroy(nestedRoot);

    // Fallback GetChild(0) when child name under handheld_point does not match HandheldVisualChildName
    var fallbackRoot = new GameObject("beacon_fallback_child");
    var fallbackHp = new GameObject(VehicleRecallBeaconPrefab.HandheldPointChildName);
    fallbackHp.transform.SetParent(fallbackRoot.transform, false);
    var unnamedVisual = new GameObject("custom_handheld_mesh");
    unnamedVisual.transform.SetParent(fallbackHp.transform, false);
    var fallbackBeacon = fallbackRoot.AddComponent<VehicleRecallBeaconComponent>();
    Assert.That(fallbackBeacon.HandheldVisual, Is.SameAs(unnamedVisual.transform));
    UnityEngine.Object.Destroy(fallbackRoot);

    // Opt-in AllowBeaconProximityCharge = true charges via Update when idle
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-beacon-prox-{Guid.NewGuid():N}.cfg");
    var prevProp = RecallConfig.AllowBeaconProximityCharge;
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.AllowBeaconProximityCharge))
        ?.Invoke(null, new object?[] { cfg.Bind("Recall", "AllowBeaconProximityCharge", true) });
      var (_, proxBeacon, _, _, _, _) = CreateBeacon(withPoints: false, parentVehicleId: 0, storedEnergy: 100f);
      var (pGo, p, _, pInv) = CreatePlayerWithInventory();
      pGo.transform.position = proxBeacon.transform.position + Vector3.right;
      var emptyTool = CreateRecallToolItem(charge: 0f);
      pInv.AddItem(emptyTool);
      Player.m_localPlayer = p;
      _harness.StepUpdate(0.6f);
      Assert.That(RecallItemDataCodec.Read(emptyTool.m_customData).StoredCharge, Is.GreaterThan(0f));
    }
    finally
    {
      AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.AllowBeaconProximityCharge))
        ?.Invoke(null, new object?[] { prevProp });
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  [Test]
  public void Awake_CachesHierarchyPointsAndHidesHandheldVisual()
  {
    var (_, beacon, tp, hp, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 42, storedEnergy: 120f);

    Assert.That(beacon.TeleportPoint, Is.SameAs(tp));
    Assert.That(beacon.HandheldPoint, Is.SameAs(hp));
    Assert.That(beacon.HandheldVisual, Is.SameAs(visual));
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(beacon.ParentVehicleId, Is.EqualTo(42));
    Assert.That(beacon.StoredEnergy, Is.EqualTo(120f).Within(0.01f));
    Assert.That(beacon.GetHoverName(), Is.Not.Empty);
    Assert.That(beacon.GetHoverOffset(), Is.EqualTo(0.5f));
    var hoverText = beacon.GetHoverText();
    Assert.That(hoverText, Is.Not.Empty);
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>E</b></color>]"));
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>Shift + E</b></color>]"));
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>1-8</b></color>]"));
  }

  [Test]
  public void Interact_SlotsHandheldVisual_TwistsLocalZ_AndDrivesPlayerRightHandIK()
  {
    var (root, beacon, _, hp, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    var (playerGo, player, animator, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    var tool = CreateRecallToolItem(charge: 0f);
    inv.AddItem(tool);

    var baseLocalPos = visual.localPosition;
    var baseLocalRot = visual.localRotation;

    var handled = beacon.Interact(player, hold: false, alt: false);
    Assert.That(handled, Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    Assert.That(visual.gameObject.activeSelf, Is.True);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.True);

    // Advance into SlottingIn midpoint: hand IK reaches toward live handheldVisual.position, head looks at slot
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds * 0.5f);
    Assert.That(beacon.CurrentHandIkWeight, Is.GreaterThan(0.4f));
    Assert.That(beacon.CurrentLookAtWeight, Is.GreaterThan(0.3f));
    Assert.That(beacon.CurrentGlowIntensity, Is.GreaterThan(0.1f));
    beacon.UpdateIK(animator);
    Assert.That(IkPositions.Count, Is.EqualTo(1));
    Assert.That(IkPositions[0].Goal, Is.EqualTo(AvatarIKGoal.RightHand));
    Assert.That(IkPositions[0].Pos, Is.EqualTo(visual.position));
    Assert.That(IkWeights[0].Weight, Is.EqualTo(beacon.CurrentHandIkWeight).Within(0.001f));
    Assert.That(LookAtPositions[0], Is.EqualTo(hp.position));
    Assert.That(LookAtWeights[0], Is.EqualTo(beacon.CurrentLookAtWeight).Within(0.001f));

    // Advance to Charging first negative peak (u = 0.125 -> local Z = -25 deg directly on recall-beacon-handheld)
    var toNegPeak = RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds * 0.5f +
                    beacon.ActiveChargingDuration * 0.125f;
    beacon.StepHandheldAnimation(toNegPeak);
    Assert.That(beacon.CurrentGlowIntensity, Is.GreaterThanOrEqualTo(0.55f));
    var halfNeg25 = -25f * 0.5f * Mathf.Deg2Rad;
    var expectedNeg25 = baseLocalRot * new Quaternion(0f, 0f, Mathf.Sin(halfNeg25), Mathf.Cos(halfNeg25));
    Assert.That(Mathf.Abs(Quaternion.Dot(visual.localRotation, expectedNeg25)), Is.EqualTo(1f).Within(1e-4f));

    // Advance to Charging first positive peak (u = 0.375 -> local Z = +25 deg directly on recall-beacon-handheld)
    // Hand IK has released while head LookAt remains active -> covers hand-off IK branch.
    beacon.StepHandheldAnimation(beacon.ActiveChargingDuration * 0.25f);
    var halfPos25 = 25f * 0.5f * Mathf.Deg2Rad;
    var expectedPos25 = baseLocalRot * new Quaternion(0f, 0f, Mathf.Sin(halfPos25), Mathf.Cos(halfPos25));
    Assert.That(Mathf.Abs(Quaternion.Dot(visual.localRotation, expectedPos25)), Is.EqualTo(1f).Within(1e-4f));
    Assert.That(beacon.CurrentHandIkWeight, Is.EqualTo(0f).Within(0.001f));
    Assert.That(beacon.CurrentLookAtWeight, Is.GreaterThan(0.5f));
    beacon.UpdateIK(animator);
    Assert.That(IkWeights[IkWeights.Count - 1].Weight, Is.EqualTo(0f));
    Assert.That(LookAtWeights[LookAtWeights.Count - 1], Is.EqualTo(beacon.CurrentLookAtWeight).Within(0.001f));

    // Advance past total duration -> hidden, base pose restored, IK unregistered
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(beacon.ActiveChargingDuration));
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(visual.localPosition, Is.EqualTo(baseLocalPos));
    Assert.That(Mathf.Abs(Quaternion.Dot(visual.localRotation, baseLocalRot)), Is.EqualTo(1f).Within(1e-4f));
    Assert.That(beacon.CurrentGlowIntensity, Is.EqualTo(0f));
    Assert.That(beacon.CurrentLookAtWeight, Is.EqualTo(0f));
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);

    // UpdateIK when idle zeros weight and removes animator
    CharacterAnimEvent_Patch.m_animatedHumanoids[animator] = beacon;
    beacon.UpdateIK(animator);
    Assert.That(IkWeights[IkWeights.Count - 1].Weight, Is.EqualTo(0f));
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);
    beacon.UpdateIK(null!);

    // Destroy cleans up active grab animator safely
    beacon.StartHandheldSlotAnimation(player, slotHandheldVisual: false);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.True);
    UnityEngine.Object.Destroy(root);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);
  }

  [Test]
  public void Interact_WhenToolAlreadyFull_PlaysGrabOnlyWithoutSlottingVisual()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    var (_, player, animator, inv) = CreatePlayerWithInventory();
    var fullTool = CreateRecallToolItem(charge: 100f);
    inv.AddItem(fullTool);

    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.True);

    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultGrabOnlyDurationSeconds * 0.5f);
    Assert.That(beacon.CurrentHandIkWeight, Is.EqualTo(1f).Within(0.01f));

    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultGrabOnlyDurationSeconds);
    Assert.That(beacon.CurrentHandIkWeight, Is.EqualTo(0f));
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);
  }

  [Test]
  public void InteractHoldAlt_UseItem_PowerPull_AndUpdateProximityCharging_WorkAsExpected()
  {
    var (_, beacon, _, _, _, _) = CreateBeacon(withPoints: false, parentVehicleId: 12, storedEnergy: 0f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;

    // Non-player interact returns false
    Assert.That(beacon.Interact(null!, false, false), Is.False);
    Assert.That(beacon.UseItem(null!, null!), Is.False);

    // Hold returns false; normal and alt without tool return false
    Assert.That(beacon.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.False);
    Assert.That(beacon.Interact(player, hold: false, alt: true), Is.False);

    // TryFeedEitrFromInventory without Eitr/Surtling Core returns false
    Assert.That(beacon.TryFeedEitrFromInventory(player), Is.False);

    // Add Eitr and feed via UseItem
    var eitr = CreateEitrItem(2);
    inv.AddItem(eitr);
    Assert.That(beacon.UseItem(player, eitr), Is.True);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(50f).Within(0.01f));
    Assert.That(_broadcastVfxCalls, Is.EqualTo(1));

    // Fill to capacity and verify TryFeedEitrFromInventory reports full
    beacon.StoredEnergy = beacon.EnergyCapacity;
    Assert.That(beacon.TryFeedEitrFromInventory(player), Is.False);

    // Add tool: Shift+E (alt) opens configurator, Hold E returns false, UseItem binds & charges
    var tool = CreateRecallToolItem(charge: 0f);
    inv.AddItem(tool);
    ItemDrop.ItemData? openedTool = null;
    VehicleRecallController.OnOpenConfiguratorRequested = item => openedTool = item;
    Assert.That(beacon.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(openedTool, Is.Null);
    Assert.That(beacon.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(openedTool, Is.SameAs(tool));
    Assert.That(beacon.UseItem(player, tool), Is.True);

    // Unrecognized item returns false
    var otherItem = new ItemDrop.ItemData { m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood" } };
    Assert.That(beacon.UseItem(player, otherItem), Is.False);

    // PowerSystem auto-pull from onboard storage and nearest network
    beacon.StoredEnergy = 0f;
    var power = Substitute.For<IPowerService>();
    power.IsPowerSystemActive.Returns(true);
    power.ConsumeVehicleOnboardStorageEnergy(12, Arg.Any<float>()).Returns(5f);
    power.TryFindNearestNetwork(Arg.Any<Vector3>(), Arg.Any<float>(), out Arg.Any<string?>())
      .Returns(call =>
      {
        call[2] = "net-1";
        return true;
      });
    power.ConsumeNetworkEnergy("net-1", Arg.Any<float>()).Returns(7.5f);
    PowerServiceRegistry.Register(power);
    var hoverText = beacon.GetHoverText();
    Assert.That(hoverText, Is.Not.Empty);
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>E</b></color>]"));
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>Shift + E</b></color>]"));
    Assert.That(hoverText, Does.Contain("[<color=yellow><b>1-8</b></color>]"));

    // Drive Update via NUnity Time to exercise both power pull and proximity charge
    Player.m_localPlayer = player;
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 0f, 100f);
    _harness.StepUpdate(0.6f);
    Assert.That(beacon.StoredEnergy, Is.GreaterThanOrEqualTo(0f));
  }

  [Test]
  public void StandaloneBeacon_WithoutParentVehicle_AllocatesPersistentIdAndBindsTool()
  {
    var prevWatch = ZdoWatcher.ZdoWatchController.Instance;
    var watchGo = new GameObject("StandaloneZdoWatch");
    watchGo.SetActive(false);
    var watch = (ZdoWatcher.ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatcher.ZdoWatchController));
    _harness.Registry.RegisterComponent(watchGo, watch);
    var registry = new ZdoWatcher.ZdoWatcher.Services.PersistentIdRegistry();
    typeof(ZdoWatcher.ZdoWatchController).GetField("_registry", AnyMember)!.SetValue(watch, registry);
    ZdoWatcher.ZdoWatchController.Instance = watch;

    try
    {
      var (_, beacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 0f);
      var (_, player, _, inv) = CreatePlayerWithInventory();
      typeof(Player).GetField("m_customData", AnyMember)?.SetValue(player, new Dictionary<string, string>());
      var tool = CreateRecallToolItem(charge: 100f);
      inv.AddItem(tool);

      Assert.That(beacon.ParentVehicleId, Is.EqualTo(0));
      Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);

      var binding = RecallItemDataCodec.Read(tool.m_customData);
      Assert.That(binding.IsBound, Is.True);
      Assert.That(binding.VehiclePersistentId, Is.Not.EqualTo(0));
      Assert.That(binding.VehicleVariant, Is.EqualTo("Beacon"));
      Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_StatusBoundBeacon));
    }
    finally
    {
      ZdoWatcher.ZdoWatchController.Instance = prevWatch!;
    }
  }

  [Test]
  public void StepAutoPullFromPowerSystem_EmitsTopToBottomVisualOnlyWhenPowerSystemActive()
  {
    var (root, beacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 42, storedEnergy: 0f);
    var topGo = new GameObject(VehicleRecallBeaconPrefab.EitrPowerPointTopChildName);
    topGo.transform.SetParent(root.transform, false);
    topGo.transform.localPosition = new Vector3(0f, 2.25f, 0f);
    var bottomGo = new GameObject(VehicleRecallBeaconPrefab.EitrPowerPointBottomChildName);
    bottomGo.transform.SetParent(root.transform, false);
    bottomGo.transform.localPosition = new Vector3(0f, 0.35f, 0f);
    beacon.CacheHierarchyPoints();

    Assert.That(beacon.EitrPowerPointTop, Is.SameAs(topGo.transform));
    Assert.That(beacon.EitrPowerPointBottom, Is.SameAs(bottomGo.transform));

    // When PowerSystem is inactive (not loaded), no visual is emitted and no energy is pulled.
    var inactivePower = Substitute.For<IPowerService>();
    inactivePower.IsPowerSystemActive.Returns(false);
    PowerServiceRegistry.Register(inactivePower);

    beacon.StepAutoPullFromPowerSystem(0.5f);
    inactivePower.DidNotReceiveWithAnyArgs().EmitNodePowerTransferVisual(default!, default, default, default, default, default);

    // When PowerSystem is active and energy is pulled, visual is emitted with exact top/bottom points.
    var activePower = Substitute.For<IPowerService>();
    activePower.IsPowerSystemActive.Returns(true);
    activePower.ConsumeVehicleOnboardStorageEnergy(42, Arg.Any<float>()).Returns(4f);
    activePower.TryFindNearestNetwork(Arg.Any<Vector3>(), Arg.Any<float>(), out Arg.Any<string?>())
      .Returns(call =>
      {
        call[2] = "net-beacon";
        return true;
      });
    activePower.ConsumeNetworkEnergy("net-beacon", Arg.Any<float>()).Returns(6f);
    PowerServiceRegistry.Register(activePower);

    beacon.StepAutoPullFromPowerSystem(0.5f);

    Assert.That(beacon.StoredEnergy, Is.EqualTo(10f).Within(0.01f));
    activePower.Received(1).EmitNodePowerTransferVisual(
      "net-beacon",
      42,
      topGo.transform.position,
      bottomGo.transform.position,
      Arg.Any<float>(),
      Arg.Is<float>(v => Mathf.Abs(v - 10f) < 0.01f));
  }

  [Test]
  public void TriggerTeleportPulse_AnimatesBeaconGlow_AndDoesNotInterruptSlotAnimation()
  {
    var (_, beacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 200f);
    beacon.TriggerTeleportPulse(durationSeconds: 1.0f);
    Assert.That(beacon.IsTeleportPulseActive, Is.True);
    Assert.That(beacon.CurrentGlowIntensity, Is.GreaterThan(0.5f));

    beacon.StepHandheldAnimation(0.5f);
    Assert.That(beacon.IsTeleportPulseActive, Is.True);
    Assert.That(beacon.CurrentGlowIntensity, Is.GreaterThan(0.3f));

    beacon.StepHandheldAnimation(0.6f);
    Assert.That(beacon.IsTeleportPulseActive, Is.False);
    Assert.That(beacon.CurrentGlowIntensity, Is.EqualTo(0f));

    // When slot animation is active, TriggerTeleportPulse records active state without overwriting slot glow
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    inv.AddItem(CreateRecallToolItem(charge: 0f));
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    var slotGlowBefore = beacon.CurrentGlowIntensity;
    beacon.TriggerTeleportPulse(durationSeconds: 0.5f);
    Assert.That(beacon.CurrentGlowIntensity, Is.EqualTo(slotGlowBefore).Within(0.001f));
  }

  [Test]
  public void StartRemoteHandheldSlotAnimation_AnimatesWithoutEnergyTransfer_AndIgnoresWhenAlreadyActive()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 100f);
    var (playerGo, player, _, _) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;

    beacon.StartRemoteHandheldSlotAnimation(player, slotHandheldVisual: true, chargingDuration: 1.5f);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    Assert.That(beacon.ActiveChargingDuration, Is.EqualTo(1.5f).Within(0.01f));
    Assert.That(visual.gameObject.activeSelf, Is.True);

    // Duplicate remote call while active is ignored
    beacon.StartRemoteHandheldSlotAnimation(player, slotHandheldVisual: true, chargingDuration: 3.0f);
    Assert.That(beacon.ActiveChargingDuration, Is.EqualTo(1.5f).Within(0.01f));

    // Stepping remote animation transfers zero energy from beacon
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 1.0f);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(100f).Within(0.01f));

    // Completes cleanly back to idle
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(1.5f));
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void Interact_WithMultipleHandhelds_ChargesUnchargedTool_AndSkipsAlreadyFullTool()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;

    var fullTool = CreateRecallToolItem(charge: 100f);
    var lowTool = CreateRecallToolItem(charge: 20f);
    inv.AddItem(fullTool);
    inv.AddItem(lowTool);

    // First item is full, second is below max -> must charge the second singular item
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);
    Assert.That(visual.gameObject.activeSelf, Is.True);

    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 0.05f);
    beacon.StepHandheldAnimation(beacon.ActiveChargingDuration + RecallBeaconChargeAnimationCore.DefaultSlotOutDurationSeconds + 0.1f);

    Assert.That(RecallItemDataCodec.Read(fullTool.m_customData).StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(RecallItemDataCodec.Read(lowTool.m_customData).StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(beacon.StoredEnergy, Is.EqualTo(120f).Within(0.01f));
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_StatusCharged));
  }

  [Test]
  public void Interact_WithMultipleHandhelds_EquippedFullAndBagLow_ChargesOnlyBagTool()
  {
    var (_, beacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 200f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;

    var equippedFull = CreateRecallToolItem(charge: 100f);
    var bagLow = CreateRecallToolItem(charge: 40f);
    inv.AddItem(equippedFull);
    inv.AddItem(bagLow);
    typeof(Humanoid).GetField("m_rightItem", AnyMember)?.SetValue(player, equippedFull);

    var found = VehicleRecallController.FindChargeableRecallToolInInventory(player, out var count, out var allCharged);
    Assert.That(found, Is.SameAs(bagLow));
    Assert.That(count, Is.EqualTo(2));
    Assert.That(allCharged, Is.False);

    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.True);

    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 0.05f);
    beacon.StepHandheldAnimation(beacon.ActiveChargingDuration + RecallBeaconChargeAnimationCore.DefaultSlotOutDurationSeconds + 0.1f);

    Assert.That(RecallItemDataCodec.Read(equippedFull.m_customData).StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(RecallItemDataCodec.Read(bagLow.m_customData).StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(beacon.StoredEnergy, Is.EqualTo(140f).Within(0.01f));
  }

  [Test]
  public void Interact_WithMultipleHandhelds_WhenAllAreCharged_NotifiesPlayerAllItemsAreCharged()
  {
    var (_, beacon, _, _, visual, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;

    var fullToolA = CreateRecallToolItem(charge: 100f);
    var fullToolB = CreateRecallToolItem(charge: 100f);
    inv.AddItem(fullToolA);
    inv.AddItem(fullToolB);
    typeof(Humanoid).GetField("m_rightItem", AnyMember)?.SetValue(player, fullToolA);

    var found = VehicleRecallController.FindChargeableRecallToolInInventory(player, out var count, out var allCharged);
    Assert.That(found, Is.SameAs(fullToolA));
    Assert.That(count, Is.EqualTo(2));
    Assert.That(allCharged, Is.True);

    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(visual.gameObject.activeSelf, Is.False);
    Assert.That(beacon.StoredEnergy, Is.EqualTo(200f).Within(0.01f));
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.RecallBeacon_StatusAllToolsCharged));
  }

  [Test]
  public void Interact_AltWithoutTool_ShowsNoToolError_AndNullPlayerReturnsNull()
  {
    var (_, beacon, _, _, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 0, storedEnergy: 100f);
    var (_, player, _, _) = CreatePlayerWithInventory();

    Assert.That(VehicleRecallController.FindChargeableRecallToolInInventory(null, out var nullCount, out var nullAllCharged), Is.Null);
    Assert.That(nullCount, Is.EqualTo(0));
    Assert.That(nullAllCharged, Is.False);
    Assert.That(VehicleRecallController.IsRecallToolChargeable(null), Is.False);

    Assert.That(beacon.Interact(player, hold: false, alt: true), Is.False);
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.RecallBeacon_ErrorNoTool));
  }

  [Test]
  public void ChargingHandheldTool_EmitsPortSwirlOnly_AndStopsSwirlOnCompleteAbortAndDestroy()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: new HarmonyMethod(typeof(VehicleRecallBeaconComponentTests), nameof(SkipPrefix)));

    var (root, beacon, _, hp, _, _) = CreateBeacon(withPoints: true, parentVehicleId: 77, storedEnergy: 200f);
    var (playerGo, player, _, inv) = CreatePlayerWithInventory();
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    var tool = CreateRecallToolItem(charge: 0f);
    inv.AddItem(tool);

    // 1. Completing charge spawns port swirl (zero beams) and stops swirl on Idle
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 0.05f);
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      beacon.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 1.1f,
      beaconTransform: beacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveBeamCount, Is.EqualTo(0));
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));

    beacon.StepHandheldAnimation(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(beacon.ActiveChargingDuration));
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));

    // 2. Aborting mid-charge (player walks away) stops swirl
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 0f, 100f);
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      beacon.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 1.1f,
      beaconTransform: beacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    playerGo.transform.position = beacon.transform.position + Vector3.right * 10f;
    beacon.StepHandheldAnimation(0.1f);
    Assert.That(beacon.IsSlotAnimationActive, Is.False);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));

    // 3. Destroying beacon mid-charge stops swirl
    playerGo.transform.position = beacon.transform.position + Vector3.right;
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 0f, 100f);
    Assert.That(beacon.Interact(player, hold: false, alt: false), Is.True);
    RecallTransferVfxPool.PlayTransferVfx(
      RecallVfxKind.BeaconToPlayer,
      beacon.transform.position,
      playerGo.transform.position,
      playerGo.transform,
      durationSeconds: 1.1f,
      beaconTransform: beacon.transform);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(1));
    Assert.That(hp, Is.Not.Null);
    UnityEngine.Object.Destroy(root);
    Assert.That(RecallTransferVfxPool.ActiveSwirlCount, Is.EqualTo(0));
  }
}
