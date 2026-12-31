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
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Patches;
using VehicleTools.RPC;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallFlowTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private Player? _prevLocalPlayer;
  private Action<Player, ItemDrop.ItemData, bool>? _prevOnRecallToolUsed;

  private static bool _isSwimming;
  private static bool _isTeleportable;
  private static bool _isDead;
  private static bool _inCutscene;
  private static bool _inGodMode;
  private static float _health;
  private static bool _takeInput;
  private static bool _attackButtonDown;
  private static bool _leftMouseDown;
  private static bool _blockButtonDown;
  private static bool _rightMouseDown;
  private static bool _shiftDown;
  private static ItemDrop.ItemData? _rightItem;
  private static RecallVehicleStatus _mockVehicleStatus = new();
  private static readonly List<string> EmotesStarted = new();
  private static int _emotesStopped;
  private static readonly List<string> Messages = new();
  private static readonly List<(MessageHud.MessageType Type, string Text)> MessageEntries = new();
  private static readonly List<(int Hash, bool Value)> ZAnimBoolCalls = new();
  private static readonly Dictionary<Renderer, bool> RendererEnabledStates = new();
  private static readonly Dictionary<LineRenderer, float> LineWidthMultipliers = new();
  private static readonly Dictionary<LineRenderer, Color> LineStartColors = new();
  private static readonly Dictionary<LineRenderer, Vector3[]> LinePositions = new();

  private static bool SetLinePositionsPrefix(LineRenderer __instance, Vector3[] __0)
  {
    if (__0 != null) LinePositions[__instance] = (Vector3[])__0.Clone();
    return false;
  }
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, float>> MpbFloats = new();
  private static readonly List<(int PropId, float Value)> MpbFloatHistory = new();
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, Color>> MpbColors = new();
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, Vector4>> MpbVectors = new();
  private static readonly List<Vector4> MpbVectorHistory = new();
  private static readonly Dictionary<Renderer, MaterialPropertyBlock?> RendererPropBlocks = new();
  private static bool _inRadial;
  private static bool _openRadialHeld;
  private static bool _openEmoteHeld;
  private static bool _menuVisible;
  private static bool _inventoryVisible;
  private static bool _minimapOpen;
  private static bool _consoleVisible;
  private static bool _textInputVisible;
  private static bool _storeVisible;
  private static bool _tKeyHeld;
  private static bool _gKeyHeld;
  private static bool _rbUseGravity = true;
  private static Vector3 _rbVelocity;

  private static readonly FieldInfo ZNetInstanceField = typeof(ZNet).GetField("m_instance", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo? ZInputInstanceField = typeof(ZInput).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo ChannelComponentField = typeof(VehicleRecallController).GetField("_channelComponent", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo CharacterBodyField = typeof(Character).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo CharacterZAnimField = typeof(Character).GetField("m_zanim", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private object? _prevZNet;
  private object? _prevZInput;
  private static bool _isServer = true;

  private static bool IsServerPrefix(ref bool __result) { __result = _isServer; return false; }
  private static bool IsSwimmingPrefix(ref bool __result) { __result = _isSwimming; return false; }
  private static bool IsTeleportablePrefix(ref bool __result) { __result = _isTeleportable; return false; }
  private static bool IsDeadPrefix(ref bool __result) { __result = _isDead; return false; }
  private static bool InCutscenePrefix(ref bool __result) { __result = _inCutscene; return false; }
  private static bool InGodModePrefix(ref bool __result) { __result = _inGodMode; return false; }
  private static bool GetHealthPrefix(ref float __result) { __result = _health; return false; }
  private static bool GetPlayerIdPrefix(ref long __result) { __result = 42L; return false; }
  private static bool TakeInputPrefix(ref bool __result) { __result = _takeInput; return false; }
  private static bool GetRightItemPrefix(ref ItemDrop.ItemData? __result) { __result = _rightItem; return false; }
  private static bool BuildVehicleStatusPrefix(ref RecallVehicleStatus __result) { __result = _mockVehicleStatus; return false; }
  private static bool StartEmotePrefix(string __0) { EmotesStarted.Add(__0); return false; }
  private static bool StopEmotePrefix() { _emotesStopped++; return false; }
  private static bool MessagePrefix(MessageHud.MessageType __0, string __1)
  {
    Messages.Add(__1);
    MessageEntries.Add((__0, __1));
    return false;
  }
  private static bool GetKeyPrefix(KeyCode __0, ref bool __result)
  {
    __result = (_shiftDown && (__0 == KeyCode.LeftShift || __0 == KeyCode.RightShift)) ||
               (_tKeyHeld && __0 == KeyCode.T) ||
               (_gKeyHeld && __0 == KeyCode.G);
    return false;
  }
  private static bool GetRbUseGravityPrefix(ref bool __result) { __result = _rbUseGravity; return false; }
  private static bool SetRbUseGravityPrefix(bool __0) { _rbUseGravity = __0; return false; }
  private static bool GetRbVelocityPrefix(ref Vector3 __result) { __result = _rbVelocity; return false; }
  private static bool SetRbVelocityPrefix(Vector3 __0) { _rbVelocity = __0; return false; }
  private static bool GetRbIsKinematicPrefix(ref bool __result) { __result = false; return false; }
  private static bool SetRbIsKinematicPrefix() => false;
  private static bool GetButtonPrefix(string __0, ref bool __result) { __result = (__0 == "OpenRadial" && _openRadialHeld) || (__0 == "OpenEmote" && _openEmoteHeld); return false; }
  private static bool GetButtonDownPrefix(string __0, ref bool __result) { __result = (__0 == "Block" && _blockButtonDown) || (__0 == "Attack" && _attackButtonDown); return false; }
  private static bool GetMouseButtonDownPrefix(int __0, ref bool __result) { __result = (__0 == 1 && _rightMouseDown) || (__0 == 0 && _leftMouseDown); return false; }
  private static bool InRadialPrefix(ref bool __result) { __result = _inRadial; return false; }
  private static bool MenuVisiblePrefix(ref bool __result) { __result = _menuVisible; return false; }
  private static bool InventoryVisiblePrefix(ref bool __result) { __result = _inventoryVisible; return false; }
  private static bool MinimapOpenPrefix(ref bool __result) { __result = _minimapOpen; return false; }
  private static bool ConsoleVisiblePrefix(ref bool __result) { __result = _consoleVisible; return false; }
  private static bool TextInputVisiblePrefix(ref bool __result) { __result = _textInputVisible; return false; }
  private static bool StoreVisiblePrefix(ref bool __result) { __result = _storeVisible; return false; }
  private static bool ZAnimSetBoolPrefix(int __0, bool __1) { ZAnimBoolCalls.Add((__0, __1)); return false; }
  private static bool SetRendererEnabledPrefix(Renderer __instance, bool __0) { RendererEnabledStates[__instance] = __0; return false; }
  private static bool SetLineWidthMultiplierPrefix(LineRenderer __instance, float __0) { LineWidthMultipliers[__instance] = __0; return false; }
  private static bool SetLineStartColorPrefix(LineRenderer __instance, Color __0) { LineStartColors[__instance] = __0; return false; }
  private static bool SetPropertyBlockPrefix(Renderer __instance, MaterialPropertyBlock? __0) { RendererPropBlocks[__instance] = __0; return false; }
  private static bool MpbSetFloatPrefix(MaterialPropertyBlock __instance, int __0, float __1)
  {
    if (!MpbFloats.TryGetValue(__instance, out var dict)) { dict = new Dictionary<int, float>(); MpbFloats[__instance] = dict; }
    dict[__0] = __1;
    MpbFloatHistory.Add((__0, __1));
    return false;
  }
  private static bool MpbSetColorPrefix(MaterialPropertyBlock __instance, int __0, Color __1)
  {
    if (!MpbColors.TryGetValue(__instance, out var dict)) { dict = new Dictionary<int, Color>(); MpbColors[__instance] = dict; }
    dict[__0] = __1;
    return false;
  }
  private static bool MpbSetVectorPrefix(MaterialPropertyBlock __instance, int __0, Vector4 __1)
  {
    if (!MpbVectors.TryGetValue(__instance, out var dict)) { dict = new Dictionary<int, Vector4>(); MpbVectors[__instance] = dict; }
    dict[__0] = __1;
    MpbVectorHistory.Add(__1);
    return false;
  }
  private static bool NoOpPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony($"test.vehicletools.recallflow.{Guid.NewGuid():N}");
    _prevLocalPlayer = Player.m_localPlayer;
    _prevOnRecallToolUsed = RecallWaterUse_Patches.OnRecallToolUsed;
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZInput = ZInputInstanceField?.GetValue(null);
    ZInputInstanceField?.SetValue(null, FormatterServices.GetUninitializedObject(typeof(ZInput)));
    _isServer = true;

    _isSwimming = false;
    _isTeleportable = true;
    _isDead = false;
    _inCutscene = false;
    _inGodMode = false;
    _health = 100f;
    _takeInput = true;
    _attackButtonDown = false;
    _leftMouseDown = false;
    _blockButtonDown = false;
    _rightMouseDown = false;
    _shiftDown = false;
    _rightItem = null;
    _mockVehicleStatus = new RecallVehicleStatus { Exists = false };
    _inRadial = false;
    _openRadialHeld = false;
    _openEmoteHeld = false;
    _menuVisible = false;
    _inventoryVisible = false;
    _minimapOpen = false;
    _consoleVisible = false;
    _textInputVisible = false;
    _storeVisible = false;
    _tKeyHeld = false;
    _gKeyHeld = false;
    _rbUseGravity = true;
    _rbVelocity = Vector3.zero;
    _harness.Registry.FrameCount = 100;
    EmotesStarted.Clear();
    _emotesStopped = 0;
    Messages.Clear();
    MessageEntries.Clear();
    ZAnimBoolCalls.Clear();
    RendererEnabledStates.Clear();
    LineWidthMultipliers.Clear();
    LineStartColors.Clear();
    MpbFloats.Clear();
    MpbFloatHistory.Clear();
    MpbColors.Clear();
    MpbVectors.Clear();
    MpbVectorHistory.Clear();
    RendererPropBlocks.Clear();
    VehicleRecallController.ResetCooldowns();
    RecallWaterUse_Patches.ResetInputGuardsForTests();

    var noOp = new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(NoOpPrefix));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsSwimming)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(IsSwimmingPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(IsServerPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.IsTeleportable)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(IsTeleportablePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.IsDead)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(IsDeadPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(IsDeadPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InCutscene)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(InCutscenePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InGodMode)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(InGodModePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetHealth)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetHealthPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetPlayerIdPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "TakeInput"), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(TakeInputPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), "GetRightItem"), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetRightItemPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleRecallRPC), nameof(VehicleRecallRPC.BuildVehicleStatus)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(BuildVehicleStatusPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.StartEmote)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(StartEmotePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "StopEmote"), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(StopEmotePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.Message)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MessagePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetKeyPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZInput), nameof(ZInput.GetButton), new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetButtonPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZInput), nameof(ZInput.GetButtonDown), new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetButtonDownPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Input), nameof(Input.GetMouseButtonDown), new[] { typeof(int) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetMouseButtonDownPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Hud), nameof(Hud.InRadial)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(InRadialPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MenuVisiblePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(InventoryVisiblePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), nameof(Minimap.IsOpen)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MinimapOpenPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Console), nameof(Console.IsVisible)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(ConsoleVisiblePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(TextInput), nameof(TextInput.IsVisible)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(TextInputVisiblePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(StoreGui), nameof(StoreGui.IsVisible)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(StoreVisiblePrefix)));
    var zanimSetBool = AccessTools.Method(typeof(ZSyncAnimation), nameof(ZSyncAnimation.SetBool), new[] { typeof(int), typeof(bool) });
    if (zanimSetBool != null)
    {
      _harmony.Patch(zanimSetBool, prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(ZAnimSetBoolPrefix)));
    }
    _harmony.Patch(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetLinePositionsPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetRendererEnabledPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetLineStartColorPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetLineWidthMultiplierPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: noOp);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), prefix: noOp);
    _harmony.Patch(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetPropertyBlockPrefix)));
    _harmony.Patch(AccessTools.Constructor(typeof(MaterialPropertyBlock), Type.EmptyTypes), prefix: noOp);
    var mpbDestroy = AccessTools.Method(typeof(MaterialPropertyBlock), "DestroyImpl");
    if (mpbDestroy != null) _harmony.Patch(mpbDestroy, prefix: noOp);
    _harmony.Patch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MpbSetFloatPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MpbSetColorPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(MpbSetVectorPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetRbUseGravityPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetRbUseGravityPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetRbVelocityPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetRbVelocityPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(GetRbIsKinematicPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), prefix: new HarmonyMethod(typeof(VehicleRecallFlowTests), nameof(SetRbIsKinematicPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    RecallWaterUse_Patches.OnRecallToolUsed = _prevOnRecallToolUsed;
    Player.m_localPlayer = _prevLocalPlayer;
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZInputInstanceField?.SetValue(null, _prevZInput);
    var ch = ChannelComponentField?.GetValue(null) as VehicleRecallChannelComponent;
    if (ch != null && ch.gameObject != null)
    {
      UnityEngine.Object.Destroy(ch.gameObject);
    }
    ChannelComponentField?.SetValue(null, null);
    VehicleRecallController.ResetCooldowns();
    RecallWaterUse_Patches.ResetInputGuardsForTests();
    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private Player CreatePlayer()
  {
    var go = new GameObject("TestPlayer");
    go.transform.position = Vector3.zero;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(go, player);
    Player.m_localPlayer = player;
    return player;
  }

  private static ItemDrop.ItemData CreateBoundTool(int quality = 1, float charge = 100f)
  {
    var dropPrefab = new GameObject(PrefabNames.VehicleRecallTool);
    var item = new ItemDrop.ItemData
    {
      m_dropPrefab = dropPrefab,
      m_quality = quality,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$valheim_vehicles_recall_tool", m_maxDurability = 100f }
    };
    RecallItemDataCodec.Write(item.m_customData, new RecallBindingState
    {
      VehiclePersistentId = 55,
      RecallEpoch = 1,
      StoredCharge = charge,
      VehicleName = "Drakkar"
    });
    return item;
  }

  [Test]
  public void TryValidateBeforeChannel_ImmediatelyWarnsOnPortalRestriction_OutOfRange_InsufficientCharge_AndCooldown()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 100f);

    // Portal restriction (needs Lv 4+ upgrade) warns immediately
    _isTeleportable = false;
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out var reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.PortalRestricted));
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(Messages, Has.Some.Contains("Upgrade"));

    // Lv 4 bypasses portal restriction
    tool.m_quality = 4;
    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = true, WorldPosition = new Vector3(100f, 0f, 0f) };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.True);

    // Out of range warns immediately (Lv 1 max = 1000m, vehicle at 2500m)
    _isTeleportable = true;
    tool.m_quality = 1;
    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = true, WorldPosition = new Vector3(2500f, 0f, 0f) };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out var dist, out var maxDist), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.OutOfRange));
    Assert.That(dist, Is.EqualTo(2500f).Within(0.1f));
    Assert.That(maxDist, Is.EqualTo(1000f).Within(0.1f));

    // Missing beacon warns immediately
    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = false, WorldPosition = new Vector3(50f, 0f, 0f) };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.NoBeaconOnVehicle));

    // Insufficient charge warns immediately
    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = true, WorldPosition = new Vector3(50f, 0f, 0f) };
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 5f, 100f);
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.InsufficientCharge));

    // Cooldown warns immediately
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 100f, 100f);
    VehicleRecallController.SetCooldown(42L, Time.time, 30f);
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.CooldownActive));
  }

  [Test]
  public void ChannelComponent_DoesNotForcePlayerAnimation_AndEscalatesRecallVfxBeforeTeleport()
  {
    var player = CreatePlayer();
    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(player.gameObject, body);
    body.useGravity = true;
    body.isKinematic = false;
    body.linearVelocity = new Vector3(0f, -2f, 0f);
    CharacterBodyField.SetValue(player, body);

    var zanim = (ZSyncAnimation)FormatterServices.GetUninitializedObject(typeof(ZSyncAnimation));
    _harness.Registry.RegisterComponent(player.gameObject, zanim);
    CharacterZAnimField.SetValue(player, zanim);

    var tool = CreateBoundTool();
    var go = new GameObject("ChannelHost");
    var channel = go.AddComponent<VehicleRecallChannelComponent>();

    var completed = false;
    channel.BeginChannel(player, tool, 1.0f, (_, _) => completed = true);
    Assert.That(channel.IsChanneling, Is.True);
    Assert.That(EmotesStarted, Is.Empty);
    Assert.That(_emotesStopped, Is.EqualTo(0));
    Assert.That(ZAnimBoolCalls, Is.Empty);
    Assert.That(body.useGravity, Is.True);
    Assert.That(body.linearVelocity.y, Is.EqualTo(-2f).Within(0.001f));

    // Early channel: 3 base rings active, surge rings inactive
    var earlyEnabledCount = 0;
    var earlyMaxWidth = 0f;
    foreach (var kv in RendererEnabledStates)
    {
      if (kv.Value && kv.Key.gameObject.name != "UnderwaterPass") earlyEnabledCount++;
    }
    foreach (var kv in LineWidthMultipliers)
    {
      if (kv.Value > earlyMaxWidth) earlyMaxWidth = kv.Value;
    }
    Assert.That(earlyEnabledCount, Is.EqualTo(3));

    channel.Step(0.5f);
    Assert.That(channel.Progress01, Is.EqualTo(0.5f).Within(0.01f));
    Assert.That(EmotesStarted, Is.Empty);
    Assert.That(ZAnimBoolCalls, Is.Empty);
    Assert.That(body.useGravity, Is.True);

    // Just before teleport (90% progress): all 5 rings ignite, width & intensity swell smoothly without speeding up
    channel.Step(0.4f);
    Assert.That(channel.Progress01, Is.EqualTo(0.9f).Within(0.01f));
    Assert.That(channel.EffectElapsed, Is.EqualTo(channel.Elapsed).Within(0.001f));
    Assert.That(channel.CurrentIntensity.SpeedScale, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(channel.CurrentIntensity.IntensityMultiplier, Is.GreaterThan(1.5f));

    var surgeEnabledCount = 0;
    var surgeMaxWidth = 0f;
    foreach (var kv in RendererEnabledStates)
    {
      if (kv.Value && kv.Key.gameObject.name != "UnderwaterPass") surgeEnabledCount++;
    }
    foreach (var kv in LineWidthMultipliers)
    {
      if (kv.Value > surgeMaxWidth) surgeMaxWidth = kv.Value;
    }
    Assert.That(surgeEnabledCount, Is.EqualTo(5));
    Assert.That(surgeMaxWidth, Is.GreaterThan(earlyMaxWidth * 1.6f));

    channel.Step(0.15f);
    Assert.That(completed, Is.True);
    Assert.That(channel.IsChanneling, Is.False);
    Assert.That(EmotesStarted, Is.Empty);
    Assert.That(ZAnimBoolCalls, Is.Empty);
    Assert.That(body.useGravity, Is.True);
    foreach (var kv in RendererEnabledStates)
    {
      Assert.That(kv.Value, Is.False);
    }

    // Cancel on damage
    RecallFailureReason? cancelReason = null;
    channel.BeginChannel(player, tool, 2.0f, (_, _) => { }, r => cancelReason = r);
    Assert.That(channel.Elapsed, Is.EqualTo(0f));
    Assert.That(channel.Duration, Is.EqualTo(2.0f));
    _health = 80f;
    channel.Step(0.1f);
    Assert.That(cancelReason, Is.EqualTo(RecallFailureReason.CancelledByDamage));
    Assert.That(channel.IsBreakEffectActive, Is.True);
    Assert.That(EmotesStarted, Is.Empty);
    Assert.That(ZAnimBoolCalls, Is.Empty);
    channel.Step(0.4f);
    Assert.That(channel.IsBreakEffectActive, Is.False);
    foreach (var kv in RendererEnabledStates)
    {
      Assert.That(kv.Value, Is.False);
    }

    // God mode ignores health drop during channel (even at 1 health)
    cancelReason = null;
    var godModeCompleted = false;
    _inGodMode = true;
    _health = 1f;
    channel.BeginChannel(player, tool, 0.2f, (_, _) => godModeCompleted = true, r => cancelReason = r);
    _health = 0.5f;
    channel.Step(0.25f);
    Assert.That(cancelReason, Is.Null);
    Assert.That(godModeCompleted, Is.True);
    _inGodMode = false;

    // Movement drift cancels channel
    _health = 100f;
    channel.BeginChannel(player, tool, 2.0f, (_, _) => { }, r => cancelReason = r);
    player.transform.position = new Vector3(5f, 0f, 0f);
    channel.Step(0.1f);
    Assert.That(cancelReason, Is.EqualTo(RecallFailureReason.CancelledByMovement));

    // Dead player cancels channel
    player.transform.position = Vector3.zero;
    channel.BeginChannel(player, tool, 2.0f, (_, _) => { }, r => cancelReason = r);
    _isDead = true;
    channel.Step(0.1f);
    Assert.That(cancelReason, Is.EqualTo(RecallFailureReason.CancelledByPlayer));
    _isDead = false;

    // Update drives Step via NUnity
    channel.BeginChannel(player, tool, 0.5f, (_, _) => { }, r => cancelReason = r);
    _harness.StepUpdate(0.1f);
    Assert.That(channel.Elapsed, Is.GreaterThan(0f));
    channel.CancelChannel(RecallFailureReason.CancelledByPlayer);

    UnityEngine.Object.Destroy(go);
  }

  [Test]
  public void RecallInputGuards_BlockTriggersDuringRadialEmoteOrUi()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool();
    _rightItem = tool;

    var calls = 0;
    RecallWaterUse_Patches.OnRecallToolUsed = (_, _, _) => calls++;

    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(null), Is.True);
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.False);

    _inCutscene = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    _inCutscene = false;

    // Holding T/G radial or emote menu blocks both PlayerUpdate and StartAttack clicks
    _leftMouseDown = true;
    _openRadialHeld = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(RecallWaterUse_Patches.StartAttack_Prefix(player, null!, false), Is.False);
    Assert.That(calls, Is.EqualTo(0));
    _openRadialHeld = false;

    _openEmoteHeld = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.EqualTo(0));
    _openEmoteHeld = false;

    _inRadial = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.EqualTo(0));
    _inRadial = false;

    // Open UI states block triggers
    _inventoryVisible = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    _inventoryVisible = false;

    _menuVisible = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    _menuVisible = false;

    _minimapOpen = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    _minimapOpen = false;

    // Holding T or G keys directly blocks both PlayerUpdate and UseItem triggers
    _tKeyHeld = true;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.EqualTo(0));
    _tKeyHeld = false;

    // Immediately after T/G radial releases (same frame, within 2-frame grace window), clicks remain suppressed
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.EqualTo(0));

    // After grace frames elapse, clicks are allowed again
    _harness.Registry.FrameCount += 3;
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.False);

    _gKeyHeld = true;
    _isSwimming = true;
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.False);
    Assert.That(calls, Is.EqualTo(0));
    _isSwimming = false;
    _gKeyHeld = false;

    // Equipping on land via hotbar quick-slot sets grace window suppressing accidental same-frame Left Click
    RecallWaterUse_Patches.ResetInputGuardsForTests();
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.True);
    Assert.That(RecallWaterUse_Patches.ShouldBlockRecallInput(player), Is.True);
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.EqualTo(0));

    // Clicking from inventory UI while swimming does NOT trigger recall
    RecallWaterUse_Patches.ResetInputGuardsForTests();
    _isSwimming = true;
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, fromInventoryGui: true), Is.True);
    Assert.That(calls, Is.EqualTo(0));
    _isSwimming = false;

    _leftMouseDown = false;
  }

  [Test]
  public void Controller_ChargeConsumeFormatAndStartChannel_CoversAllBranches()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 50f);

    // TryValidateBeforeChannel: null/unbound/fabricating/fallback min-cost
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(null!, tool, out var r0, out _, out _), Is.False);
    Assert.That(r0, Is.EqualTo(RecallFailureReason.InvalidRequest));

    var unbound = new ItemDrop.ItemData { m_quality = 1, m_customData = new Dictionary<string, string>() };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, unbound, out var r1, out _, out _), Is.False);
    Assert.That(r1, Is.EqualTo(RecallFailureReason.Unbound));

    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = true, IsLockedByFabricationOrScrap = true, WorldPosition = Vector3.zero };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out var r2, out _, out _), Is.False);
    Assert.That(r2, Is.EqualTo(RecallFailureReason.VehicleFabricatingOrScrapping));

    _mockVehicleStatus = new RecallVehicleStatus { Exists = false };
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 5f, 100f);
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out var r3, out _, out _), Is.False);
    Assert.That(r3, Is.EqualTo(RecallFailureReason.InsufficientCharge));

    // TryConsumeToolCharge
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 60f, 100f);
    Assert.That(VehicleRecallController.TryConsumeToolCharge(null, 10f, out _), Is.False);
    Assert.That(VehicleRecallController.TryConsumeToolCharge(tool, 80f, out var rem1), Is.False);
    Assert.That(rem1, Is.EqualTo(60f).Within(0.01f));
    Assert.That(VehicleRecallController.TryConsumeToolCharge(tool, 25f, out var rem2), Is.True);
    Assert.That(rem2, Is.EqualTo(35f).Within(0.01f));

    // ChargeToolFromNearestNetwork: invalid, already full, missing power system, no network, empty network, success
    Assert.That(VehicleRecallController.ChargeToolFromNearestNetwork(null, Vector3.zero).Reason, Is.EqualTo(RecallFailureReason.InvalidRequest));
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 100f, 100f);
    Assert.That(VehicleRecallController.ChargeToolFromNearestNetwork(tool, Vector3.zero).Success, Is.True);

    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 20f, 100f);
    Zolantris.ModUtils.Power.PowerServiceRegistry.Reset();
    Assert.That(VehicleRecallController.ChargeToolFromNearestNetwork(tool, Vector3.zero).Reason, Is.EqualTo(RecallFailureReason.PowerSystemMissing));

    var power = NSubstitute.Substitute.For<Zolantris.ModUtils.Power.IPowerService>();
    power.IsPowerSystemActive.Returns(true);
    Zolantris.ModUtils.Power.PowerServiceRegistry.Register(power);
    Assert.That(VehicleRecallController.ChargeToolFromNearestNetwork(tool, Vector3.zero).Reason, Is.EqualTo(RecallFailureReason.NoNetworkInRange));

    power.TryFindNearestNetwork(NSubstitute.Arg.Any<Vector3>(), NSubstitute.Arg.Any<float>(), out NSubstitute.Arg.Any<string?>())
      .Returns(call => { call[2] = "net-1"; return true; });
    power.ConsumeNetworkEnergy("net-1", NSubstitute.Arg.Any<float>()).Returns(0f);
    Assert.That(VehicleRecallController.ChargeToolFromNearestNetwork(tool, Vector3.zero).Reason, Is.EqualTo(RecallFailureReason.InsufficientCharge));

    power.ConsumeNetworkEnergy("net-1", NSubstitute.Arg.Any<float>()).Returns(80f);
    var charged = VehicleRecallController.ChargeToolFromNearestNetwork(tool, Vector3.zero, maxRangeOverride: 10f);
    Assert.That(charged.Success, Is.True);
    Zolantris.ModUtils.Power.PowerServiceRegistry.Reset();

    // StartChannel + damage/movement cancel messages + SetCooldown(0)
    VehicleRecallController.SetCooldown(42L, 0f, 0f);
    Assert.That(VehicleRecallController.GetRemainingCooldown(42L, 0f), Is.EqualTo(0f));
    RecallFailureReason? cancelled = null;
    VehicleRecallController.StartChannel(player, tool, (_, _) => { }, r => cancelled = r);
    _health = 50f;
    _harness.StepUpdate(0.05f);
    Assert.That(cancelled, Is.EqualTo(RecallFailureReason.CancelledByDamage));

    // FormatFailureReason covers all enum values
    foreach (RecallFailureReason reason in Enum.GetValues(typeof(RecallFailureReason)))
    {
      Assert.That(VehicleRecallController.FormatFailureReason(reason, 1500f, 1000f), Is.Not.Empty);
    }

    // Detailed formatting messages
    Assert.That(
      VehicleRecallController.FormatFailureReason(RecallFailureReason.InsufficientCharge, 800f, 1000f, 20f, 65f),
      Does.Contain("20/65").And.Contain("800m"));
    Assert.That(
      VehicleRecallController.FormatFailureReason(RecallFailureReason.InsufficientCharge, 0f, 1000f, 10f, 25f),
      Does.Contain("10/25"));
    Assert.That(
      VehicleRecallController.FormatFailureReason(RecallFailureReason.CooldownActive, 0f, 1000f, 0f, 0f, 4.2f),
      Does.Contain("5s"));
    Assert.That(
      VehicleRecallController.FormatFailureReason(RecallFailureReason.OutOfRange, 1500f, 1000f),
      Does.Contain("1500m").And.Contain("1000m"));
    Assert.That(
      VehicleRecallController.FormatFailureReason(RecallFailureReason.PortalRestricted),
      Does.Contain("Lv 4+"));

    // ToolsTranslations.UpdateTranslations covers all newly wired recall strings cleanly
    Assert.DoesNotThrow(ToolsTranslations.UpdateTranslations);
  }

  [Test]
  public void HandleToolUse_ShowsChannelingFeedback_BlocksRestartWhileChanneling_AndRespectsServerVsClientValidation()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 100f);

    // Server/singleplayer rejects missing vehicle & epoch mismatch immediately before channeling
    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);
    _isServer = true;

    _mockVehicleStatus = new RecallVehicleStatus { Exists = false };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out var reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.VehicleNotFound));

    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = true, CurrentEpoch = 3, LiveName = "Drakkar", WorldPosition = new Vector3(100f, 0f, 0f) };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.False);
    Assert.That(reason, Is.EqualTo(RecallFailureReason.BindingReset));

    // Remote client skips local NoBeaconOnVehicle when distant vehicle is not instantiated locally
    _isServer = false;
    _mockVehicleStatus = new RecallVehicleStatus { Exists = true, HasActiveBeacon = false, CurrentEpoch = 1, LiveName = "Distant Ship", WorldPosition = new Vector3(200f, 0f, 0f) };
    Assert.That(VehicleRecallController.TryValidateBeforeChannel(player, tool, out reason, out _, out _), Is.True);

    // Valid recall shows start feedback with name/distance/cost and re-clicking cancels & restarts cleanly with fresh VFX
    Messages.Clear();
    MessageEntries.Clear();
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(VehicleRecallController.IsChanneling, Is.True);
    Assert.That(Messages, Has.Some.Contains("Distant Ship").And.Some.Contains("200m"));

    _harness.StepUpdate(0.4f);
    var ch = (VehicleRecallChannelComponent)ChannelComponentField.GetValue(null)!;
    Assert.That(ch.Elapsed, Is.GreaterThan(0f));

    Messages.Clear();
    MessageEntries.Clear();
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(VehicleRecallController.IsChanneling, Is.True);
    Assert.That(ch.Elapsed, Is.EqualTo(0f).Within(0.001f));
    Assert.That(Messages, Has.Some.Contains("Distant Ship"));

    // Player cancel shows cancelled feedback
    Messages.Clear();
    MessageEntries.Clear();
    ch.CancelChannel(RecallFailureReason.CancelledByPlayer);
    Assert.That(VehicleRecallController.IsChanneling, Is.False);
    Assert.That(Messages, Contains.Item(ToolsTranslations.Recall_ErrorCancelledPlayer));

    // Movement cancel through StartChannel shows moved-too-far feedback
    Messages.Clear();
    MessageEntries.Clear();
    player.transform.position = Vector3.zero;
    RecallFailureReason? moveCancelReason = null;
    VehicleRecallController.StartChannel(player, tool, (_, _) => { }, r => moveCancelReason = r);
    player.transform.position = new Vector3(10f, 0f, 0f);
    _harness.StepUpdate(0.05f);
    Assert.That(moveCancelReason, Is.EqualTo(RecallFailureReason.CancelledByMovement));
    Assert.That(Messages, Contains.Item(ToolsTranslations.Recall_ErrorCancelledMoved));

    // Channel-start fallback message when distance == 0 (remote client with unknown local status)
    Messages.Clear();
    MessageEntries.Clear();
    player.transform.position = Vector3.zero;
    _mockVehicleStatus = new RecallVehicleStatus { Exists = false };
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(VehicleRecallController.IsChanneling, Is.True);
    Assert.That(Messages, Contains.Item(string.Format(ToolsTranslations.Recall_StatusChannelingFormat, "Drakkar")));
    ch.CancelChannel(RecallFailureReason.CancelledByPlayer);

    // FindRecallToolInInventory prefers equipped right-hand recall tool
    var inv = new Inventory("Inv", null, 8, 4);
    var invField = typeof(Humanoid).GetField("m_inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    invField.SetValue(player, inv);
    var bagTool = CreateBoundTool(quality: 1, charge: 10f);
    bagTool.m_stack = 1;
    bagTool.m_shared.m_maxStackSize = 1;
    bagTool.m_shared.m_useDurability = true;
    inv.AddItem(bagTool);
    _rightItem = tool;
    Assert.That(VehicleRecallController.FindRecallToolInInventory(player), Is.SameAs(tool));
    _rightItem = null;
    Assert.That(VehicleRecallController.FindRecallToolInInventory(player), Is.SameAs(bagTool));
  }

  [Test]
  public void RecallWaterUse_AllowsEquipOnLand_TriggersTeleportOnLeftClick_AndOpensConfiguratorOnRightClick()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool();
    _rightItem = tool;

    var calls = new List<bool>();
    RecallWaterUse_Patches.OnRecallToolUsed = (_, _, openUi) => calls.Add(openUi);

    // On land, UseItem returns true so vanilla equips/unequips the tool
    _isSwimming = false;
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.True);
    Assert.That(calls, Is.Empty);

    // Same-frame Left Click right after hotbar equip is suppressed by the quick-slot grace window
    _leftMouseDown = true;
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls, Is.Empty);
    _leftMouseDown = false;

    // On land with Shift held, UseItem opens configurator
    _shiftDown = true;
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.False);
    Assert.That(calls[calls.Count - 1], Is.True);
    _shiftDown = false;
    calls.Clear();

    // While swimming, UseItem intercepts so player can still recall in water
    _isSwimming = true;
    Assert.That(RecallWaterUse_Patches.UseItem_Prefix(player, null!, tool, false), Is.False);
    Assert.That(calls, Is.EqualTo(new[] { false }));

    // Advance past quick-slot equip grace window before testing world Left/Right Click
    _harness.Registry.FrameCount += 3;

    // Left click in PlayerUpdate (Attack / Mouse0) -> teleports to default bound vehicle (openUi = false)
    _isSwimming = false;
    _leftMouseDown = true;
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls[calls.Count - 1], Is.False);
    _leftMouseDown = false;

    // Right click (Block / Mouse1 in PlayerUpdate) -> opens map + configurator (openUi = true)
    _rightMouseDown = true;
    RecallWaterUse_Patches.PlayerUpdate_Postfix(player);
    Assert.That(calls[calls.Count - 1], Is.True);
    _rightMouseDown = false;

    // StartAttack_Prefix suppresses vanilla swing cleanly AND must NEVER dispatch OnRecallToolUsed
    // even across repeated FixedUpdate attack-queue retries (~26 ticks per click in Valheim).
    calls.Clear();
    for (var tick = 0; tick < 26; tick++)
    {
      _harness.Registry.FrameCount++;
      Assert.That(RecallWaterUse_Patches.StartAttack_Prefix(player, null!, secondaryAttack: false), Is.False);
    }

    Assert.That(calls, Is.Empty, "StartAttack_Prefix must only suppress vanilla swing and never re-trigger recall across queued FixedUpdate ticks");
  }

  [Test]
  public void FillRisingLightningRingVertices_PopulatesBufferAndTravelsUpward()
  {
    var buf0 = new Vector3[36];
    var buf1 = new Vector3[36];
    var c0 = RecallSwirlVfxCore.FillRisingLightningRingVertices(buf0, Vector3.zero, 0.95f, 0.1f, 0f, out var alpha0);
    var c1 = RecallSwirlVfxCore.FillRisingLightningRingVertices(buf1, Vector3.zero, 0.95f, 0.5f, 0f, out var alpha1);

    Assert.That(c0, Is.EqualTo(36));
    Assert.That(c1, Is.EqualTo(36));
    Assert.That(alpha0, Is.GreaterThan(0f));
    Assert.That(alpha1, Is.GreaterThan(0f));
    Assert.That(buf1[0].y, Is.GreaterThan(buf0[0].y));
    Assert.That(RecallSwirlVfxCore.FillRisingLightningRingVertices(null, Vector3.zero, 1f, 0f, 0f, out _), Is.EqualTo(0));
  }

  [Test]
  public void ChannelComponent_SupportsAnimationSetAndBeamConfigOverrides()
  {
    var prevAnimOverride = VehicleRecallChannelComponent.AnimationSetOverride;
    var prevBeamOverride = VehicleRecallChannelComponent.BeamConfigOverride;
    var prevMatProvider = PowerRuntimeHost.BeamMaterialProvider;

    try
    {
      var go = new GameObject("RecallChannelOverridesTest");
      var player = CreatePlayer();
      var tool = CreateBoundTool();
      var comp = go.AddComponent<VehicleRecallChannelComponent>();

      // Test HelixSpiral, LightningPillar, OrbitalSwirl, and None overrides
      var sets = new[]
      {
        RecallTeleportAnimationSet.HelixSpiral,
        RecallTeleportAnimationSet.LightningPillar,
        RecallTeleportAnimationSet.OrbitalSwirl,
        RecallTeleportAnimationSet.None
      };

      foreach (var animSet in sets)
      {
        VehicleRecallChannelComponent.AnimationSetOverride = () => animSet;
        VehicleRecallChannelComponent.BeamConfigOverride = () =>
        {
          var cfg = EitrTransferBeamConfig.CreateRecallTeleportPreset();
          cfg.Color = new Color(1f, 0.5f, 0.1f, 0.9f);
          return cfg;
        };

        var completed = false;
        comp.BeginChannel(player, tool, 0.5f, (_, _) => completed = true);
        comp.Step(0.25f);
        comp.Step(0.30f);
        Assert.That(completed, Is.True);
      }

      // Null BeamConfigOverride fallback should not throw
      VehicleRecallChannelComponent.AnimationSetOverride = () => RecallTeleportAnimationSet.RisingRings;
      VehicleRecallChannelComponent.BeamConfigOverride = () => null!;
      var fallbackCompleted = false;
      comp.BeginChannel(player, tool, 0.2f, (_, _) => fallbackCompleted = true);
      comp.Step(0.25f);
      Assert.That(fallbackCompleted, Is.True);

      // With an active beam material, shader intensity/pulse properties surge sharply just before teleport
      var fakeMat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
      PowerRuntimeHost.BeamMaterialProvider = () => fakeMat;
      VehicleRecallChannelComponent.AnimationSetOverride = () => RecallTeleportAnimationSet.RisingRings;
      VehicleRecallChannelComponent.BeamConfigOverride = () => EitrTransferBeamConfig.CreateRecallTeleportPreset();

      static float ReadMaxShaderFloat(int shaderId, int strideIndex)
      {
        var max = 0f;
        if (EitrTransferBeamController.IntensityShaderId != EitrTransferBeamController.PulseSpeedShaderId)
        {
          foreach (var dict in MpbFloats.Values)
          {
            if (dict.TryGetValue(shaderId, out var v) && v > max)
              max = v;
          }

          return max;
        }

        // In headless NUnity, Shader.PropertyToID returns 0 for all names; fall back to the 8-float call order in ApplyBeamShaderProperties.
        for (var i = strideIndex; i < MpbFloatHistory.Count; i += 8)
        {
          if (MpbFloatHistory[i].Value > max)
            max = MpbFloatHistory[i].Value;
        }

        return max;
      }

      MpbFloats.Clear();
      MpbFloatHistory.Clear();
      comp.BeginChannel(player, tool, 1.0f, (_, _) => { });
      var earlyIntensity = ReadMaxShaderFloat(EitrTransferBeamController.IntensityShaderId, strideIndex: 0);
      var earlyPulseSpeed = ReadMaxShaderFloat(EitrTransferBeamController.PulseSpeedShaderId, strideIndex: 2);
      var earlyPulseIntensity = ReadMaxShaderFloat(EitrTransferBeamController.PulseIntensityShaderId, strideIndex: 4);

      MpbFloats.Clear();
      MpbFloatHistory.Clear();
      comp.Step(0.92f);
      var lateIntensity = ReadMaxShaderFloat(EitrTransferBeamController.IntensityShaderId, strideIndex: 0);
      var latePulseSpeed = ReadMaxShaderFloat(EitrTransferBeamController.PulseSpeedShaderId, strideIndex: 2);
      var latePulseIntensity = ReadMaxShaderFloat(EitrTransferBeamController.PulseIntensityShaderId, strideIndex: 4);

      Assert.That(earlyIntensity, Is.GreaterThan(0f));
      Assert.That(lateIntensity, Is.GreaterThan(earlyIntensity * 2.0f));
      // Regression guards: _PulseSpeed and _PulseIntensity stay constant so _Time.y * _PulseSpeed never strobes or flickers
      Assert.That(latePulseSpeed, Is.EqualTo(earlyPulseSpeed).Within(0.001f));
      Assert.That(latePulseIntensity, Is.EqualTo(earlyPulseIntensity).Within(0.001f));
      Assert.That(latePulseSpeed, Is.LessThanOrEqualTo(1.0f));
      Assert.That(latePulseIntensity, Is.LessThanOrEqualTo(0.5f));

      comp.CancelChannel();
      UnityEngine.Object.Destroy(go);
    }
    finally
    {
      VehicleRecallChannelComponent.AnimationSetOverride = prevAnimOverride;
      VehicleRecallChannelComponent.BeamConfigOverride = prevBeamOverride;
      PowerRuntimeHost.BeamMaterialProvider = prevMatProvider;
    }
  }

  [Test]
  public void ChannelComponent_PlaysBreakEffectOnCancel_RecoversOnRapidRestart_AndResetsOutOfArea()
  {
    var player = CreatePlayer();
    var playerGo = player.gameObject;
    playerGo.transform.position = Vector3.zero;
    Player.m_localPlayer = player;
    var tool = CreateBoundTool();

    var go = new GameObject("BreakEffectChannelHost");
    var comp = go.AddComponent<VehicleRecallChannelComponent>();
    var targetPos = new Vector3(500f, 5f, 0f);
    var completed = false;

    // 1. Cancel triggers break effect, stepping finishes it cleanly
    comp.BeginChannel(player, tool, 1.0f, (_, _) => completed = true, targetWorldPosition: targetPos);
    Assert.That(comp.IsChanneling, Is.True);
    Assert.That(comp.IsBreakEffectActive, Is.False);
    comp.Step(0.2f);
    comp.CancelChannel(RecallFailureReason.CancelledByMovement);
    Assert.That(comp.IsChanneling, Is.False);
    Assert.That(comp.IsBreakEffectActive, Is.True);

    comp.Step(0.15f);
    Assert.That(comp.IsBreakEffectActive, Is.True);
    comp.Step(0.30f);
    Assert.That(comp.IsBreakEffectActive, Is.False);

    // 2. Rapidly restarting during an active break effect clears break state immediately and completes cleanly
    comp.BeginChannel(player, tool, 0.5f, (_, _) => completed = true, targetWorldPosition: targetPos);
    comp.CancelChannel(RecallFailureReason.CancelledByPlayer);
    Assert.That(comp.IsBreakEffectActive, Is.True);

    comp.BeginChannel(player, tool, 0.5f, (_, _) => completed = true, targetWorldPosition: targetPos);
    Assert.That(comp.IsChanneling, Is.True);
    Assert.That(comp.IsBreakEffectActive, Is.False);
    comp.Step(0.6f);
    Assert.That(completed, Is.True);
    Assert.That(comp.IsChanneling, Is.False);
    Assert.That(comp.IsBreakEffectActive, Is.False);

    // 3. Moving far away during break effect resets immediately
    comp.BeginChannel(player, tool, 1.0f, (_, _) => { }, targetWorldPosition: targetPos);
    comp.CancelChannel(RecallFailureReason.CancelledByMovement);
    Assert.That(comp.IsBreakEffectActive, Is.True);
    playerGo.transform.position = new Vector3(200f, 0f, 0f);
    comp.Step(0.05f);
    Assert.That(comp.IsBreakEffectActive, Is.False);

    UnityEngine.Object.Destroy(go);
  }

  [Test]
  public void ChannelComponent_RemoteChannel_PlaysVisualsWithSkyBeam_StopsWithBreak_AndAutoExpires()
  {
    var go = new GameObject("RemoteChannelHost");
    var comp = go.AddComponent<VehicleRecallChannelComponent>();
    var startPos = new Vector3(10f, 2f, 30f);
    var targetPos = new Vector3(610f, 5f, 30f);

    // Start remote channel without a Player instance (fallback center)
    comp.BeginRemoteChannel(null, startPos, 1.0f, targetPos);
    Assert.That(comp.IsChanneling, Is.True);
    Assert.That(comp.IsRemoteVisualOnly, Is.True);
    Assert.That(comp.HasTargetWorldPosition, Is.True);

    comp.Step(0.4f);
    Assert.That(comp.IsChanneling, Is.True);
    comp.Step(0.7f);
    Assert.That(comp.IsChanneling, Is.False);
    Assert.That(comp.IsRemoteVisualOnly, Is.False);

    // Cancel with break effect
    comp.BeginRemoteChannel(null, startPos, 2.0f, targetPos);
    comp.StopRemoteChannel(playBreakEffect: true);
    Assert.That(comp.IsChanneling, Is.False);
    Assert.That(comp.IsBreakEffectActive, Is.True);

    // Clean stop without break effect
    comp.BeginRemoteChannel(null, startPos, 2.0f, targetPos);
    comp.StopRemoteChannel(playBreakEffect: false);
    Assert.That(comp.IsChanneling, Is.False);
    Assert.That(comp.IsBreakEffectActive, Is.False);

    UnityEngine.Object.Destroy(go);
  }

  [Test]
  public void ChannelComponent_RepeatedCancelAndRestart_RestoresFullWidthOpacityAndRenderers_AndResolvesSameFrameDrift()
  {
    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 100f);
    _mockVehicleStatus = new RecallVehicleStatus
    {
      Exists = true,
      HasActiveBeacon = true,
      CurrentEpoch = 1,
      LiveName = "Drakkar",
      WorldPosition = new Vector3(300f, 5f, 0f)
    };

    var expectedInitialWidth = RecallSwirlVfxCore.EvaluateChannelIntensity(0f).WidthMultiplier;

    // 1. Repeatedly start, advance into break-fade (where width shrinks to 0.2 and alpha approaches 0),
    //    and restart immediately across 5 cycles; every restart must create brand-new renderers at full initial width.
    LineRenderer? previousFirstRing = null;
    var ringArrayField = typeof(VehicleRecallChannelComponent).GetField("_ringRenderers", BindingFlags.Instance | BindingFlags.NonPublic)!;
    for (var cycle = 0; cycle < 5; cycle++)
    {
      RendererEnabledStates.Clear();
      LineWidthMultipliers.Clear();
      Messages.Clear();
    MessageEntries.Clear();

      player.transform.position = new Vector3(cycle * 5f, 0f, 0f);
      VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
      Assert.That(VehicleRecallController.IsChanneling, Is.True, $"Cycle {cycle} should start channeling");

      var currentCh = (VehicleRecallChannelComponent)ChannelComponentField.GetValue(null)!;
      var currentRings = (LineRenderer?[]?)ringArrayField.GetValue(currentCh);
      Assert.That(currentRings, Is.Not.Null);
      Assert.That(currentRings![0], Is.Not.Null);
      if (previousFirstRing != null)
      {
        Assert.That(currentRings[0], Is.Not.SameAs(previousFirstRing), $"Cycle {cycle} must allocate fresh LineRenderers instead of reusing stale ones");
      }

      previousFirstRing = currentRings[0];

      var activeEnabled = 0;
      foreach (var kv in RendererEnabledStates)
      {
        if (kv.Value && kv.Key.gameObject.name != "UnderwaterPass") activeEnabled++;
      }

      // 3 base rings + 2 sky beams = 5 active primary renderers at full initial width
      Assert.That(activeEnabled, Is.EqualTo(5), $"Cycle {cycle} should have 3 rings + 2 sky beams enabled");
      var maxWidth = 0f;
      foreach (var kv in LineWidthMultipliers)
      {
        if (kv.Value > maxWidth) maxWidth = kv.Value;
      }

      Assert.That(maxWidth, Is.GreaterThanOrEqualTo(expectedInitialWidth), $"Cycle {cycle} width should not shrink");

      // Move beyond drift threshold in the SAME frame (before Update runs) and click again:
      // HandleToolUse must flush the stale channel and start a fresh one instead of saying "Recall already in progress..."
      player.transform.position = new Vector3(cycle * 5f + 3f, 0f, 0f);
      Messages.Clear();
    MessageEntries.Clear();
      VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
      Assert.That(Messages, Does.Not.Contain(ToolsTranslations.Recall_StatusAlreadyChanneling));
      Assert.That(VehicleRecallController.IsChanneling, Is.True);

      // Cancel into break effect and step near the end of fade-out before the next cycle restarts
      var ch = (VehicleRecallChannelComponent)ChannelComponentField.GetValue(null)!;
      ch.CancelChannel(RecallFailureReason.CancelledByMovement);
      Assert.That(ch.IsBreakEffectActive, Is.True);
      ch.Step(0.18f);
      Assert.That(ch.IsBreakEffectActive, Is.True);
    }

    // 2. Reactivating a disabled channel host component still starts cleanly
    var channelHost = (VehicleRecallChannelComponent)ChannelComponentField.GetValue(null)!;
    channelHost.CancelChannel(RecallFailureReason.CancelledByPlayer);
    channelHost.Step(0.5f);
    channelHost.enabled = false;
    channelHost.gameObject.SetActive(false);

    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(channelHost.gameObject.activeSelf, Is.True);
    Assert.That(channelHost.enabled, Is.True);
    Assert.That(VehicleRecallController.IsChanneling, Is.True);

    // 3. Re-casting midway through an active channel cancels the previous channel and spawns brand-new VFX cleanly;
    //    SyncVisualsToCurrentState also rebuilds any lost renderers at the exact midway intensity if called directly.
    channelHost.Step(1.5f);
    var midwayElapsed = channelHost.Elapsed;
    var midwayExpectedWidth = channelHost.CurrentIntensity.WidthMultiplier;
    Assert.That(channelHost.Progress01, Is.GreaterThan(0.4f));

    // Simulate all ring renderers being destroyed/cleared mid-channel -> SyncVisualsToCurrentState restores them midway
    var ringField = typeof(VehicleRecallChannelComponent).GetField("_ringRenderers", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var existingRings = (LineRenderer?[]?)ringField.GetValue(channelHost);
    if (existingRings != null)
    {
      for (var i = 0; i < existingRings.Length; i++)
      {
        if (existingRings[i] != null)
        {
          UnityEngine.Object.Destroy(existingRings[i]!.gameObject);
          existingRings[i] = null;
        }
      }
    }

    RendererEnabledStates.Clear();
    LineWidthMultipliers.Clear();
    channelHost.SyncVisualsToCurrentState();
    Assert.That(channelHost.Elapsed, Is.EqualTo(midwayElapsed).Within(0.001f));

    var resumedMaxWidth = 0f;
    var resumedEnabled = 0;
    foreach (var kv in RendererEnabledStates)
    {
      if (kv.Value) resumedEnabled++;
    }

    foreach (var kv in LineWidthMultipliers)
    {
      if (kv.Value > resumedMaxWidth) resumedMaxWidth = kv.Value;
    }

    Assert.That(resumedEnabled, Is.GreaterThanOrEqualTo(3), "Midway sync must re-enable active rings");
    Assert.That(resumedMaxWidth, Is.GreaterThanOrEqualTo(midwayExpectedWidth), "Midway sync must preserve midway width");

    // Re-casting via HandleToolUse cancels the previous channel and immediately starts fresh VFX at elapsed=0
    RendererEnabledStates.Clear();
    Messages.Clear();
    MessageEntries.Clear();
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
    Assert.That(VehicleRecallController.IsChanneling, Is.True);
    Assert.That(channelHost.Elapsed, Is.EqualTo(0f).Within(0.001f));
    Assert.That(Messages, Does.Not.Contain(ToolsTranslations.Recall_StatusAlreadyChanneling));

    // 4. Stopping visuals clears MaterialPropertyBlocks so no stale break-fade state carries over
    channelHost.CancelChannel(RecallFailureReason.CancelledByPlayer);
    channelHost.SyncVisualsToCurrentState();
    Assert.That(channelHost.IsBreakEffectActive, Is.True);
    channelHost.Step(0.5f);
    Assert.That(channelHost.IsBreakEffectActive, Is.False);
    channelHost.SyncVisualsToCurrentState();
    foreach (var kv in RendererPropBlocks)
    {
      Assert.That(kv.Value, Is.Null);
    }
  }

  [Test]
  public void ShowRecallMessage_UsesTopLeftAndRespectsLocalConfig()
  {
    var player = CreatePlayer();
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall_msg_test_{Guid.NewGuid():N}.cfg");
    try
    {
      var configFile = new ConfigFile(tempPath, false);
      var boundKeysField = typeof(Zolantris.ModUtils.BepInExConfigUtils).GetField(
        "BoundKeys",
        BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
      (boundKeysField?.GetValue(null) as HashSet<string>)?.Clear();
      new RecallConfig().OnBindConfig(configFile);

      // Default is enabled and uses TopLeft (never Center).
      Assert.That(RecallConfig.EnableRecallMessages.Value, Is.True);
      MessageEntries.Clear();
      VehicleRecallController.ShowRecallMessage(player, "Test recall message");
      Assert.That(MessageEntries, Is.EqualTo(new[] { (MessageHud.MessageType.TopLeft, "Test recall message") }));

      // Null player and empty message are ignored safely.
      MessageEntries.Clear();
      VehicleRecallController.ShowRecallMessage(null, "Ignored");
      VehicleRecallController.ShowRecallMessage(player, string.Empty);
      Assert.That(MessageEntries, Is.Empty);

      // Disabling locally suppresses all recall messages.
      RecallConfig.EnableRecallMessages.Value = false;
      MessageEntries.Clear();
      VehicleRecallController.ShowRecallMessage(player, "Suppressed message");
      Assert.That(MessageEntries, Is.Empty);
    }
    finally
    {
      typeof(RecallConfig).GetProperty(nameof(RecallConfig.EnableRecallMessages))?.SetValue(null, null);
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  [Test]
  public void ChannelComponent_ForcesZeroVerticalScroll_AndResetsIdenticallyAcrossThreeConsecutiveRecallsAndRemoteCycles()
  {
    var prevAnimOverride = VehicleRecallChannelComponent.AnimationSetOverride;
    var prevBeamOverride = VehicleRecallChannelComponent.BeamConfigOverride;
    var prevMatProvider = PowerRuntimeHost.BeamMaterialProvider;

    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 100f);
    var targetPos = new Vector3(300f, 5f, 0f);
    var hostGo = new GameObject("ConsecutiveRecallChannelHost");
    var remoteGo = new GameObject("ConsecutiveRemoteChannelHost");

    try
    {
      var fakeMat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
      PowerRuntimeHost.BeamMaterialProvider = () => fakeMat;
      VehicleRecallChannelComponent.AnimationSetOverride = () => RecallTeleportAnimationSet.RisingRings;
      // Intentionally supply a non-zero ScrollSpeed.y to confirm ApplyBeamShaderProperties clamps it to 0
      VehicleRecallChannelComponent.BeamConfigOverride = () =>
      {
        var cfg = EitrTransferBeamConfig.CreateRecallTeleportPreset();
        cfg.ScrollSpeed = new Vector2(-1.1f, 0.25f);
        return cfg;
      };

      var localComp = hostGo.AddComponent<VehicleRecallChannelComponent>();
      var remoteComp = remoteGo.AddComponent<VehicleRecallChannelComponent>();
      var expectedInitialWidth = RecallSwirlVfxCore.EvaluateChannelIntensity(0f).WidthMultiplier;

      int? firstLocalEnabledCount = null;
      float? firstLocalMaxWidth = null;
      float? firstLocalMaxColorAlpha = null;

      void AssertAllScrollSpeedVectorsHaveZeroY(string context)
      {
        var scrollVectorCount = 0;
        for (var i = 0; i < MpbVectorHistory.Count; i++)
        {
          var vec = MpbVectorHistory[i];
          // _ScrollSpeed has x < 0, z == 0, w == 0 (distinct from _MainTex_ST where x > 0, y == 1).
          if (vec.x < 0f && Mathf.Approximately(vec.z, 0f) && Mathf.Approximately(vec.w, 0f))
          {
            scrollVectorCount++;
            Assert.That(vec.y, Is.EqualTo(0f), $"{context}: ScrollSpeed.y must remain 0 so UV never drifts into black border");
          }
        }

        Assert.That(scrollVectorCount, Is.GreaterThan(0), $"{context}: Expected at least one _ScrollSpeed vector update");
      }

      for (var cycle = 0; cycle < 3; cycle++)
      {
        // Local recall start
        RendererEnabledStates.Clear();
        LineWidthMultipliers.Clear();
        MpbColors.Clear();
        MpbVectors.Clear();
        MpbVectorHistory.Clear();

        localComp.BeginChannel(player, tool, 3.0f, (_, _) => { }, targetWorldPosition: targetPos);
        Assert.That(localComp.IsChanneling, Is.True);
        Assert.That(localComp.IsBreakEffectActive, Is.False);
        Assert.That(localComp.Elapsed, Is.EqualTo(0f));
        Assert.That(localComp.EffectElapsed, Is.EqualTo(0f));

        var enabledCount = 0;
        foreach (var kv in RendererEnabledStates)
        {
          if (kv.Value) enabledCount++;
        }

        var maxWidth = 0f;
        foreach (var kv in LineWidthMultipliers)
        {
          if (kv.Value > maxWidth) maxWidth = kv.Value;
        }

        var maxAlpha = 0f;
        foreach (var dict in MpbColors.Values)
        {
          foreach (var c in dict.Values)
          {
            if (c.a > maxAlpha) maxAlpha = c.a;
          }
        }

        Assert.That(enabledCount, Is.EqualTo(5), $"Local cycle {cycle} should enable 3 rings + 2 sky beams");
        Assert.That(maxWidth, Is.GreaterThanOrEqualTo(expectedInitialWidth));
        Assert.That(maxAlpha, Is.GreaterThan(0.5f));
        AssertAllScrollSpeedVectorsHaveZeroY($"Local cycle {cycle} start");

        if (firstLocalEnabledCount == null)
        {
          firstLocalEnabledCount = enabledCount;
          firstLocalMaxWidth = maxWidth;
          firstLocalMaxColorAlpha = maxAlpha;
        }
        else
        {
          Assert.That(enabledCount, Is.EqualTo(firstLocalEnabledCount.Value), $"Local cycle {cycle} enabled renderer count diverged");
          Assert.That(maxWidth, Is.EqualTo(firstLocalMaxWidth!.Value).Within(0.001f), $"Local cycle {cycle} width diverged");
          Assert.That(maxAlpha, Is.EqualTo(firstLocalMaxColorAlpha!.Value).Within(0.001f), $"Local cycle {cycle} alpha diverged");
        }

        // Advance and cancel into break effect on cycle 0 and 1, verifying break effect also enforces ScrollSpeed.y == 0
        if (cycle < 2)
        {
          localComp.Step(0.8f);
          MpbVectors.Clear();
          MpbVectorHistory.Clear();
          localComp.CancelChannel(RecallFailureReason.CancelledByMovement);
          Assert.That(localComp.IsBreakEffectActive, Is.True);
          AssertAllScrollSpeedVectorsHaveZeroY($"Local cycle {cycle} break effect");
          localComp.Step(0.1f);
        }
        else
        {
          localComp.Step(3.1f);
          Assert.That(localComp.IsChanneling, Is.False);
        }

        // Remote recall start & clean stop
        RendererEnabledStates.Clear();
        LineWidthMultipliers.Clear();
        MpbColors.Clear();
        MpbVectors.Clear();
        MpbVectorHistory.Clear();

        remoteComp.BeginRemoteChannel(player, Vector3.zero, 3.0f, targetPos);
        Assert.That(remoteComp.IsChanneling, Is.True);
        Assert.That(remoteComp.IsBreakEffectActive, Is.False);
        Assert.That(remoteComp.Elapsed, Is.EqualTo(0f));
        Assert.That(remoteComp.EffectElapsed, Is.EqualTo(0f));
        AssertAllScrollSpeedVectorsHaveZeroY($"Remote cycle {cycle} start");

        remoteComp.StopRemoteChannel(playBreakEffect: cycle == 0);
        if (cycle == 0)
        {
          Assert.That(remoteComp.IsBreakEffectActive, Is.True);
          // Clean stop while only break effect is active must clear the lingering break effect
          remoteComp.StopRemoteChannel(playBreakEffect: false);
          Assert.That(remoteComp.IsBreakEffectActive, Is.False);
        }
      }
    }
    finally
    {
      VehicleRecallChannelComponent.AnimationSetOverride = prevAnimOverride;
      VehicleRecallChannelComponent.BeamConfigOverride = prevBeamOverride;
      PowerRuntimeHost.BeamMaterialProvider = prevMatProvider;
      UnityEngine.Object.Destroy(hostGo);
      UnityEngine.Object.Destroy(remoteGo);
    }
  }

  [Test]
  public void ChannelComponent_BreakEffect_InheritsTeleportVfxColorAndOpacityFromConfig()
  {
    var prevAnimOverride = VehicleRecallChannelComponent.AnimationSetOverride;
    var prevBeamOverride = VehicleRecallChannelComponent.BeamConfigOverride;
    var prevMatProvider = PowerRuntimeHost.BeamMaterialProvider;

    var tempPath = Path.Combine(Path.GetTempPath(), $"recall_break_color_test_{Guid.NewGuid():N}.cfg");
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic);
    var boundKeysSet = boundKeysField?.GetValue(null) as HashSet<string>;
    var prevBoundKeys = boundKeysSet != null ? new HashSet<string>(boundKeysSet, boundKeysSet.Comparer) : null;
    var configProps = typeof(RecallConfig).GetProperties(BindingFlags.Public | BindingFlags.Static);
    var prevConfigValues = new object?[configProps.Length];
    for (var i = 0; i < configProps.Length; i++)
    {
      prevConfigValues[i] = configProps[i].GetValue(null);
    }

    var player = CreatePlayer();
    var tool = CreateBoundTool(quality: 1, charge: 100f);
    var targetPos = new Vector3(300f, 5f, 0f);
    var hostGo = new GameObject("BreakColorLocalChannelHost");
    var remoteGo = new GameObject("BreakColorRemoteChannelHost");

    try
    {
      boundKeysSet?.RemoveWhere(static k => k.StartsWith("Vehicle Recall.", StringComparison.Ordinal));
      var configFile = new ConfigFile(tempPath, false);
      new RecallConfig().OnBindConfig(configFile);

      VehicleRecallChannelComponent.BeamConfigOverride = null;
      VehicleRecallChannelComponent.AnimationSetOverride = () => RecallTeleportAnimationSet.RisingRings;
      RecallConfig.TeleportVfxColor.Value = new Color(0.15f, 0.85f, 0.95f, 0.8f);
      RecallConfig.TeleportVfxOpacity.Value = 0.5f;

      var fakeMat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
      PowerRuntimeHost.BeamMaterialProvider = () => fakeMat;

      var localComp = hostGo.AddComponent<VehicleRecallChannelComponent>();
      localComp.BeginChannel(player, tool, 3.0f, (_, _) => { }, targetWorldPosition: targetPos);
      localComp.Step(0.2f);

      MpbColors.Clear();
      localComp.CancelChannel(RecallFailureReason.CancelledByMovement);
      Assert.That(localComp.IsBreakEffectActive, Is.True);
      Assert.That(MpbColors, Is.Not.Empty);

      var maxInitialAlpha = 0f;
      foreach (var dict in MpbColors.Values)
      {
        foreach (var c in dict.Values)
        {
          Assert.That(c.r, Is.EqualTo(0.15f).Within(0.001f));
          Assert.That(c.g, Is.EqualTo(0.85f).Within(0.001f));
          Assert.That(c.b, Is.EqualTo(0.95f).Within(0.001f));
          Assert.That(c.a, Is.GreaterThan(0f).And.LessThanOrEqualTo(0.401f));
          if (c.a > maxInitialAlpha) maxInitialAlpha = c.a;
        }
      }

      Assert.That(maxInitialAlpha, Is.EqualTo(0.4f).Within(0.001f));

      MpbColors.Clear();
      localComp.Step(0.11f);
      Assert.That(localComp.IsBreakEffectActive, Is.True);
      Assert.That(MpbColors, Is.Not.Empty);

      var maxMidAlpha = 0f;
      foreach (var dict in MpbColors.Values)
      {
        foreach (var c in dict.Values)
        {
          Assert.That(c.r, Is.EqualTo(0.15f).Within(0.001f));
          Assert.That(c.g, Is.EqualTo(0.85f).Within(0.001f));
          Assert.That(c.b, Is.EqualTo(0.95f).Within(0.001f));
          Assert.That(c.a, Is.LessThanOrEqualTo(0.201f));
          if (c.a > maxMidAlpha) maxMidAlpha = c.a;
        }
      }

      Assert.That(maxMidAlpha, Is.EqualTo(0.2f).Within(0.001f));

      // Fallback vertex-color path + mid-channel config update + remote break
      PowerRuntimeHost.BeamMaterialProvider = () => null!;
      var remoteComp = remoteGo.AddComponent<VehicleRecallChannelComponent>();
      remoteComp.BeginRemoteChannel(player, Vector3.zero, 2.0f, targetPos);

      RecallConfig.TeleportVfxColor.Value = new Color(0.25f, 0.90f, 0.35f, 1.0f);
      RecallConfig.TeleportVfxOpacity.Value = 0.6f;

      LineStartColors.Clear();
      remoteComp.StopRemoteChannel(playBreakEffect: true);
      Assert.That(remoteComp.IsBreakEffectActive, Is.True);
      Assert.That(LineStartColors, Is.Not.Empty);

      var maxFallbackAlpha = 0f;
      foreach (var c in LineStartColors.Values)
      {
        Assert.That(c.r, Is.EqualTo(0.25f).Within(0.001f));
        Assert.That(c.g, Is.EqualTo(0.90f).Within(0.001f));
        Assert.That(c.b, Is.EqualTo(0.35f).Within(0.001f));
        Assert.That(c.a, Is.LessThanOrEqualTo(0.601f));
        if (c.a > maxFallbackAlpha) maxFallbackAlpha = c.a;
      }

      Assert.That(maxFallbackAlpha, Is.EqualTo(0.6f).Within(0.001f));
    }
    finally
    {
      if (boundKeysSet != null && prevBoundKeys != null)
      {
        boundKeysSet.Clear();
        foreach (var k in prevBoundKeys)
        {
          boundKeysSet.Add(k);
        }
      }

      for (var i = 0; i < configProps.Length; i++)
      {
        configProps[i].SetValue(null, prevConfigValues[i]);
      }

      if (File.Exists(tempPath)) File.Delete(tempPath);
      VehicleRecallChannelComponent.AnimationSetOverride = prevAnimOverride;
      VehicleRecallChannelComponent.BeamConfigOverride = prevBeamOverride;
      PowerRuntimeHost.BeamMaterialProvider = prevMatProvider;
      UnityEngine.Object.Destroy(hostGo);
      UnityEngine.Object.Destroy(remoteGo);
    }
  }

  [Test]
  public void RecallChannel_SameAreaUsesDirectConnectionBeam_AndDestinationBeamUsesSkyArcAndBreakEffect()
  {
    var hostGo = new GameObject("DirectBeamHost");
    var comp = hostGo.AddComponent<VehicleRecallChannelComponent>();
    var playerGo = new GameObject("SameAreaPlayer");
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var prevAnim = VehicleRecallChannelComponent.AnimationSetOverride;
    var prevBeam = VehicleRecallChannelComponent.BeamConfigOverride;
    var prevMat = PowerRuntimeHost.BeamMaterialProvider;

    try
    {
      PowerRuntimeHost.BeamMaterialProvider = () => null!;
      VehicleRecallChannelComponent.AnimationSetOverride = null;
      VehicleRecallChannelComponent.BeamConfigOverride = null;

      var startPos = new Vector3(0f, 0f, 0f);
      var nearTarget = new Vector3(18f, 2f, 0f);
      var expectedStart = startPos + Vector3.up * 1.1f;
      var expectedEnd = nearTarget + Vector3.up * 1.35f;

      // Same-area remote channel connects directly between player and recall zone
      LinePositions.Clear();
      comp.BeginRemoteChannel(
        player,
        startPos,
        durationSeconds: 2.0f,
        targetWorldPosition: nearTarget,
        animationSetOverride: RecallTeleportAnimationSet.OrbitalSwirl,
        colorOverride: new Color(0.1f, 0.8f, 1.0f, 0.9f),
        widthScaleOverride: 1.25f);

      Assert.That(comp.IsChanneling, Is.True);
      Assert.That(comp.IsDestinationBeamOnly, Is.False);
      Assert.That(comp.ActiveAnimationSet, Is.EqualTo(RecallTeleportAnimationSet.OrbitalSwirl));

      var foundDirect = false;
      foreach (var arr in LinePositions.Values)
      {
        if (arr.Length == 28 &&
            Vector3.Distance(arr[0], expectedStart) < 0.01f &&
            Vector3.Distance(arr[arr.Length - 1], expectedEnd) < 0.01f)
        {
          foundDirect = true;
          break;
        }
      }

      Assert.That(foundDirect, Is.True, "Expected direct connection beam touching player and near target.");

      // Break effect in same area also keeps direct connection endpoints
      LinePositions.Clear();
      comp.StopRemoteChannel(playBreakEffect: true);
      Assert.That(comp.IsBreakEffectActive, Is.True);
      var foundDirectBreak = false;
      foreach (var arr in LinePositions.Values)
      {
        if (arr.Length == 28 &&
            Vector3.Distance(arr[0], expectedStart) < 0.01f &&
            Vector3.Distance(arr[arr.Length - 1], expectedEnd) < 0.01f)
        {
          foundDirectBreak = true;
          break;
        }
      }

      Assert.That(foundDirectBreak, Is.True, "Expected break effect to keep direct beam endpoints.");

      // Destination-only beam arcs skyward from beacon toward far-off player origin
      var farOrigin = new Vector3(500f, 4f, 0f);
      LinePositions.Clear();
      comp.BeginRemoteDestinationBeam(
        nearTarget,
        farOrigin,
        durationSeconds: 2.0f,
        animationSetOverride: RecallTeleportAnimationSet.RisingRings,
        colorOverride: new Color(1.0f, 0.4f, 0.2f, 0.95f),
        widthScaleOverride: 1.1f);

      Assert.That(comp.IsChanneling, Is.True);
      Assert.That(comp.IsDestinationBeamOnly, Is.True);

      var foundSky = false;
      foreach (var arr in LinePositions.Values)
      {
        if (arr.Length == 28 &&
            Vector3.Distance(arr[0], expectedEnd) < 0.01f &&
            arr[arr.Length - 1].y > expectedEnd.y + 40f)
        {
          foundSky = true;
          break;
        }
      }

      Assert.That(foundSky, Is.True, "Expected destination sky beam arcing upward from beacon toward far-off player.");

      var enabledSkyCount = 0;
      var matchedArrivalWidth = false;
      foreach (var kv in LineWidthMultipliers)
      {
        if (RendererEnabledStates.TryGetValue(kv.Key, out var isOn) &&
            isOn &&
            kv.Key.gameObject.name != "UnderwaterPass")
        {
          enabledSkyCount++;
          if (Mathf.Approximately(kv.Value, RecallTransferVfxPool.SkyTeleportBeamWidth))
          {
            matchedArrivalWidth = true;
          }
        }
      }

      Assert.That(enabledSkyCount, Is.EqualTo(1), "Expected single arrival-style sky beam strand.");
      Assert.That(matchedArrivalWidth, Is.True, "Expected destination sky beam width to match RecallTransferVfxPool.SkyTeleportBeamWidth.");

      // Even if recalling player has TeleportAnimationSet.None, destination sky beam still renders
      LinePositions.Clear();
      comp.BeginRemoteDestinationBeam(
        nearTarget,
        farOrigin,
        durationSeconds: 2.0f,
        animationSetOverride: RecallTeleportAnimationSet.None,
        colorOverride: Color.cyan);
      Assert.That(LinePositions, Is.Not.Empty);

      // Break effect on destination beam keeps sky arc origin at beacon top
      LinePositions.Clear();
      comp.StopRemoteChannel(playBreakEffect: true);
      Assert.That(comp.IsBreakEffectActive, Is.True);
      comp.StopChannelImmediate();
      Assert.That(comp.IsDestinationBeamOnly, Is.False);

      // Moving live targetTransform updates direct beam endpoint dynamically on each Step
      var movingBeaconGo = new GameObject("MovingBeaconTransform");
      try
      {
        movingBeaconGo.transform.position = new Vector3(10f, 1f, 0f);
        comp.BeginRemoteChannel(
          player,
          startPos,
          durationSeconds: 3.0f,
          targetWorldPosition: Vector3.zero,
          targetTransform: movingBeaconGo.transform);

        movingBeaconGo.transform.position = new Vector3(22f, 3f, 5f);
        LinePositions.Clear();
        comp.Step(0.1f);

        var movedEnd = movingBeaconGo.transform.position + Vector3.up * 1.35f;
        var trackedMoved = false;
        foreach (var arr in LinePositions.Values)
        {
          if (arr.Length == 28 &&
              Vector3.Distance(arr[0], expectedStart) < 0.01f &&
              Vector3.Distance(arr[arr.Length - 1], movedEnd) < 0.01f)
          {
            trackedMoved = true;
            break;
          }
        }

        Assert.That(trackedMoved, Is.True, "Expected direct connection beam to track moved live beacon Transform.");
        comp.StopChannelImmediate();
      }
      finally
      {
        UnityEngine.Object.Destroy(movingBeaconGo);
      }
    }
    finally
    {
      VehicleRecallChannelComponent.AnimationSetOverride = prevAnim;
      VehicleRecallChannelComponent.BeamConfigOverride = prevBeam;
      PowerRuntimeHost.BeamMaterialProvider = prevMat;
      UnityEngine.Object.Destroy(hostGo);
      UnityEngine.Object.Destroy(playerGo);
    }
  }
}
