using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonFiringHotkeysTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannonfiringhotkeys";
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo AmmoSolidField = AccessTools.Field(typeof(AmmoController), "_solidAmmo")!;
  private static readonly FieldInfo ManualGroupTiltField = AccessTools.Field(typeof(TargetController), "_manualGroupTilt")!;
  private static readonly FieldInfo ManualCannonGroupsField = AccessTools.Field(typeof(TargetController), "_manualCannonGroups")!;
  private static readonly FieldInfo SyncSchedulerRoutineField = AccessTools.Field(typeof(TargetController), "_cannonGroupSyncScheduler")!;
  private static uint _nextZdoId = 500u;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private LogLevel _previousActiveLogLevel;
  private LogLevel _previousGlobalLogLevel;
  private static readonly FieldInfo GlobalLogLevelField =
    AccessTools.Field(typeof(LoggerProvider), "GlobalLogLevel")!;
  private bool _origShouldBlock;
  private ValheimVehicles.RPC.RPCEntity? _origFireGroupRpc;

  private static bool _patchesActive;
  private static bool _gamepadActive;
  private static readonly HashSet<KeyCode> HeldKeys = new();
  private static readonly HashSet<KeyCode> DownKeys = new();
  private static readonly HashSet<KeyCode> UpKeys = new();
  private static readonly HashSet<string> HeldButtons = new();
  private static readonly HashSet<string> DownButtons = new();
  private static readonly HashSet<string> UpButtons = new();
  private static Vector2 _mouseScrollDelta;
  private static float _joyRightStickY;
  private static float _unscaledTime;

  private static readonly List<CannonDirectionGroup> FireCalls = new();
  private static readonly List<(LogLevel Level, string Message)> LoggedMessages = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    _previousActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _previousGlobalLogLevel = (LogLevel)(GlobalLogLevelField.GetValue(null) ?? LogLevel.All);
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    GlobalLogLevelField.SetValue(null, LogLevel.All);
    LoggedMessages.Clear();
    LoggerProvider.FallbackLogSink = (level, msg) => LoggedMessages.Add((level, msg));

    _origShouldBlock = ZInput_Patches.ShouldBlockInputForAlpha1234Keys;
    _origFireGroupRpc = TargetController.FireCannonGroup_RPC;
    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = false;
    TargetController.FireCannonGroup_RPC = new ValheimVehicles.RPC.RPCEntity("RPC_FireAllCannonsInGroup", (_, _) => EmptyRoutine());

    _gamepadActive = false;
    HeldKeys.Clear();
    DownKeys.Clear();
    UpKeys.Clear();
    HeldButtons.Clear();
    DownButtons.Clear();
    UpButtons.Clear();
    _mouseScrollDelta = Vector2.zero;
    _joyRightStickY = 0f;
    _unscaledTime = 1f;
    FireCalls.Clear();

    _harmony = new Harmony(HarmonyId);
    _patchesActive = true;
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _patchesActive = false;
    _harmony.UnpatchAll(HarmonyId);
    TargetController.FireCannonGroup_RPC = _origFireGroupRpc!;
    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = _origShouldBlock;
    LoggerProvider.ActiveLogLevel = _previousActiveLogLevel;
    GlobalLogLevelField.SetValue(null, _previousGlobalLogLevel);
    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchAll()
  {
    var zInputType = AccessTools.TypeByName("ZInput");
    Assert.That(zInputType, Is.Not.Null, "ZInput type not found.");
    var inputType = Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule") ?? AccessTools.TypeByName("UnityEngine.Input");
    Assert.That(inputType, Is.Not.Null, "UnityEngine.Input type not found.");

    PatchPrefix(AccessTools.Method(zInputType, "IsGamepadActive"), nameof(ZInput_IsGamepadActive));
    PatchPrefix(AccessTools.Method(zInputType, "GetKey", new[] { typeof(KeyCode), typeof(bool) }), nameof(ZInput_GetKey));
    PatchPrefix(AccessTools.Method(zInputType, "GetKeyDown", new[] { typeof(KeyCode), typeof(bool) }), nameof(ZInput_GetKeyDown));
    PatchPrefix(AccessTools.Method(zInputType, "GetKeyUp", new[] { typeof(KeyCode), typeof(bool) }), nameof(ZInput_GetKeyUp));
    PatchPrefix(AccessTools.Method(zInputType, "GetButton", new[] { typeof(string) }), nameof(ZInput_GetButton));
    PatchPrefix(AccessTools.Method(zInputType, "GetButtonDown", new[] { typeof(string) }), nameof(ZInput_GetButtonDown));
    PatchPrefix(AccessTools.Method(zInputType, "GetButtonUp", new[] { typeof(string) }), nameof(ZInput_GetButtonUp));
    PatchPrefix(AccessTools.Method(zInputType, "GetJoyRightStickY", Type.EmptyTypes), nameof(ZInput_GetJoyRightStickY));

    // Also handle single-arg overloads if present in assembly_utils
    TryPatchPrefix(AccessTools.Method(zInputType, "GetKey", new[] { typeof(KeyCode) }), nameof(ZInput_GetKey));
    TryPatchPrefix(AccessTools.Method(zInputType, "GetKeyDown", new[] { typeof(KeyCode) }), nameof(ZInput_GetKeyDown));
    TryPatchPrefix(AccessTools.Method(zInputType, "GetKeyUp", new[] { typeof(KeyCode) }), nameof(ZInput_GetKeyUp));

    PatchStrip(AccessTools.PropertyGetter(inputType, "mouseScrollDelta"), nameof(Input_GetMouseScrollDelta));
    PatchStrip(AccessTools.PropertyGetter(typeof(Time), nameof(Time.unscaledTime)), nameof(Time_GetUnscaledTime));

    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership));
    PatchPrefix(AccessTools.Method(typeof(ValheimVehicles.RPC.RPCEntity), nameof(ValheimVehicles.RPC.RPCEntity.Send), new[] { typeof(ZPackage), typeof(bool) }), nameof(RPCEntity_Send));

    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(AmmoController), nameof(AmmoController.OnAmmoChanged)), nameof(AmmoController_OnAmmoChanged));

    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "FixedUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.CanFire)), nameof(CannonController_CanFire));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.SetManualTilt)), nameof(CannonController_SetManualTilt));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonFiringHotkeysTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(CannonFiringHotkeysTests), prefixName),
      transpiler: new HarmonyMethod(typeof(CannonFiringHotkeysTests), nameof(StripOriginalBody)));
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

  private static bool SkipMethod() => !_patchesActive;
  private static bool ZInput_IsGamepadActive(ref bool __result) { __result = _gamepadActive; return false; }
  private static bool ZInput_GetKey(KeyCode key, ref bool __result) { __result = HeldKeys.Contains(key); return false; }
  private static bool ZInput_GetKeyDown(KeyCode key, ref bool __result) { __result = DownKeys.Contains(key); return false; }
  private static bool ZInput_GetKeyUp(KeyCode key, ref bool __result) { __result = UpKeys.Contains(key); return false; }
  private static bool ZInput_GetButton(string name, ref bool __result) { __result = HeldButtons.Contains(name); return false; }
  private static bool ZInput_GetButtonDown(string name, ref bool __result) { __result = DownButtons.Contains(name); return false; }
  private static bool ZInput_GetButtonUp(string name, ref bool __result) { __result = UpButtons.Contains(name); return false; }
  private static bool ZInput_GetJoyRightStickY(ref float __result) { __result = _joyRightStickY; return false; }
  private static bool Input_GetMouseScrollDelta(ref Vector2 __result) { __result = _mouseScrollDelta; return false; }
  private static bool Time_GetUnscaledTime(ref float __result) { __result = _unscaledTime; return false; }

  private static System.Collections.IEnumerator EmptyRoutine()
  {
    yield break;
  }

  private static bool ZNetView_IsValid(ref bool __result) { __result = true; return false; }
  private static bool ZNetView_IsOwner(ref bool __result) { __result = true; return false; }
  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result) { __result = (ZDO?)ZNetViewZdoField.GetValue(__instance); return false; }
  private static bool ZNetView_ClaimOwnership() => false;
  private static bool AmmoController_OnAmmoChanged() => false;
  private static bool CannonController_CanFire(ref bool __result) { __result = true; return false; }
  private static bool CannonController_SetManualTilt(float yaw)
  {
    return false;
  }

  private static bool RPCEntity_Send(ZPackage pkg)
  {
    pkg.SetPos(0);
    pkg.ReadZDOID();
    var group = (CannonDirectionGroup)pkg.ReadInt();
    FireCalls.Add(group);
    return false;
  }

  private static ZNetView AttachZNetView(GameObject go)
  {
    var nv = (ZNetView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, new ZDO { m_uid = new ZDOID(4444L, _nextZdoId++) });
    return nv;
  }

  private static CannonController CreateManualCannon(string name, float yaw)
  {
    var go = new GameObject(name);
    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    var cannon = go.AddComponent<CannonController>();
    cannon.cannonFiringMode = CannonFiringMode.Manual;
    cannon.AmmoVariant = CannonballVariant.Solid;
    cannon.m_nview = AttachZNetView(go);
    var aim = new GameObject($"{name}_Aim");
    aim.transform.SetParent(go.transform, false);
    cannon.cannonShooterAimPoint = aim.transform;
    var rot = new GameObject($"{name}_Rot");
    rot.transform.SetParent(go.transform, false);
    cannon.cannonRotationalTransform = rot.transform;
    var loader = new GameObject($"{name}_Loader");
    loader.transform.SetParent(go.transform, false);
    cannon.shootingBarrelParts.Add(new CannonController.BarrelPart { projectileLoader = loader.transform });
    return cannon;
  }

  private static (CannonFiringHotkeys Hotkeys, TargetController Target) CreateRig()
  {
    var go = new GameObject("CannonHotkeysHost");
    var hotkeys = go.AddComponent<CannonFiringHotkeys>();
    var tcGo = new GameObject("TargetControllerHost");
    var tc = tcGo.AddComponent<TargetController>();
    tc.m_nview = AttachZNetView(tcGo);
    AmmoSolidField.SetValue(tc.ammoController, 20);
    var groups = (Dictionary<CannonDirectionGroup, HashSet<CannonController>>)ManualCannonGroupsField.GetValue(tc)!;
    groups[CannonDirectionGroup.Forward].Add(CreateManualCannon("Fwd", 0f));
    groups[CannonDirectionGroup.Right].Add(CreateManualCannon("Right", 90f));
    groups[CannonDirectionGroup.Back].Add(CreateManualCannon("Back", 180f));
    groups[CannonDirectionGroup.Left].Add(CreateManualCannon("Left", 270f));
    return (hotkeys, tc);
  }

  private static float GetGroupTilt(TargetController tc, CannonDirectionGroup group)
  {
    var dict = (Dictionary<CannonDirectionGroup, float>)ManualGroupTiltField.GetValue(tc)!;
    return dict[group];
  }

  [Test]
  public void SetTargetController_SetInputActive_AndOnDestroy_ManageStateAndInputBlock()
  {
    var (hotkeys, tc) = CreateRig();

    hotkeys.SetTargetController(tc);
    Assert.That(hotkeys.targetController, Is.SameAs(tc));
    Assert.That(hotkeys.inputActive, Is.True);

    hotkeys.SetInputActive(false);
    Assert.That(hotkeys.inputActive, Is.False);

    hotkeys.SetTargetController(null!);
    Assert.That(hotkeys.targetController, Is.Null);
    Assert.That(hotkeys.inputActive, Is.False);

    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = true;
    hotkeys.OnDestroy();
    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);
  }

  [Test]
  public void Update_DoesNothing_WhenInactiveOrTargetNull()
  {
    var (hotkeys, tc) = CreateRig();
    HeldKeys.Add(KeyCode.LeftShift);
    DownKeys.Add(KeyCode.Alpha2);
    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = false;

    // Inactive and null target
    _unity.StepUpdate(0.02f);
    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);
    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Forward));

    // Active but null target
    hotkeys.SetInputActive(true);
    _unity.StepUpdate(0.02f);
    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);

    // Target set but deactivated
    hotkeys.SetTargetController(tc);
    hotkeys.SetInputActive(false);
    _unity.StepUpdate(0.02f);
    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);
  }

  [Test]
  public void KeyboardInput_RequiresShiftAndBlocksOnlyWhenShiftHeld()
  {
    var (hotkeys, tc) = CreateRig();
    hotkeys.SetTargetController(tc);

    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = true;
    DownKeys.Add(KeyCode.Alpha2);
    _unity.StepUpdate(0.02f);

    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);
    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Forward));

    // Alt shift (RightShift) also enables keyboard handling
    HeldKeys.Add(KeyCode.RightShift);
    _unity.StepUpdate(0.02f);

    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.True);
    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Left));
  }

  [Test]
  public void KeyboardInput_ShortTapFires_LongHoldDoesNotFire_AndGroupChangeFiresEvent()
  {
    var (hotkeys, tc) = CreateRig();
    hotkeys.SetTargetController(tc);
    hotkeys.holdToAdjustThreshold = 0.5f;

    var changedGroups = new List<CannonDirectionGroup>();
    hotkeys.OnCannonGroupChange += g => changedGroups.Add(g);

    HeldKeys.Add(KeyCode.LeftShift);

    // Press Alpha2 (Left) at t = 1.0 -> changes group from Forward to Left
    _unscaledTime = 1.0f;
    DownKeys.Add(KeyCode.Alpha2);
    _unity.StepUpdate(0.02f);
    DownKeys.Clear();

    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Left));
    Assert.That(changedGroups, Is.EqualTo(new[] { CannonDirectionGroup.Left }));

    // Release within threshold (0.3s <= 0.5s) -> fires Left
    _unscaledTime = 1.3f;
    UpKeys.Add(KeyCode.Alpha2);
    _unity.StepUpdate(0.02f);
    UpKeys.Clear();

    Assert.That(FireCalls, Is.EqualTo(new[] { CannonDirectionGroup.Left }));

    // Pressing same group again does not emit OnCannonGroupChange
    _unscaledTime = 2.0f;
    DownKeys.Add(KeyCode.Alpha2);
    _unity.StepUpdate(0.02f);
    DownKeys.Clear();
    Assert.That(changedGroups, Has.Count.EqualTo(1));

    // Release after threshold (0.8s > 0.5s) -> does not fire
    _unscaledTime = 2.8f;
    UpKeys.Add(KeyCode.Alpha2);
    _unity.StepUpdate(0.02f);
    UpKeys.Clear();
    Assert.That(FireCalls, Has.Count.EqualTo(1));

    // Scroll up adjusts tilt for lastManualGroup (Left)
    _mouseScrollDelta = new Vector2(0f, 1f);
    _unity.StepUpdate(0.02f);
    Assert.That(GetGroupTilt(tc, CannonDirectionGroup.Left), Is.EqualTo(17f).Within(1e-4f));
    Assert.That(SyncSchedulerRoutineField.GetValue(tc), Is.Not.Null);
  }

  [Test]
  public void GamepadInput_HandlesShiftGuard_DpadTapAndHold_AndRightStickTilt()
  {
    var (hotkeys, tc) = CreateRig();
    hotkeys.SetTargetController(tc);
    hotkeys.tiltStep = 4f;
    hotkeys.tiltSpeed = 30f;
    hotkeys.holdToAdjustThreshold = 0.5f;
    _gamepadActive = true;

    var changedGroups = new List<CannonDirectionGroup>();
    hotkeys.OnCannonGroupChange += g => changedGroups.Add(g);

    // Without gamepad shift, clears block flag and exits early
    ZInput_Patches.ShouldBlockInputForAlpha1234Keys = true;
    DownButtons.Add("JoyDPadRight");
    _unity.StepUpdate(0.02f);
    Assert.That(ZInput_Patches.ShouldBlockInputForAlpha1234Keys, Is.False);
    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Forward));

    // Hold gamepad shift and press DPadRight at t = 1.0
    HeldButtons.Add("JoyLTrigger");
    _unscaledTime = 1.0f;
    _unity.StepUpdate(0.02f);
    DownButtons.Clear();

    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Right));
    Assert.That(changedGroups, Is.EqualTo(new[] { CannonDirectionGroup.Right }));

    // Release within threshold -> fires Right
    _unscaledTime = 1.2f;
    UpButtons.Add("JoyDPadRight");
    _unity.StepUpdate(0.02f);
    UpButtons.Clear();
    Assert.That(FireCalls, Is.EqualTo(new[] { CannonDirectionGroup.Right }));

    // Right stick tilt + DPadUp held (not just pressed): 15 + 3.75 + 1.0 = 19.75
    _joyRightStickY = 0.5f; // 0.5 * 30 * 0.25 = 3.75 deg
    HeldButtons.Add("JoyDPadUp"); // +4 * 0.25 = +1.0
    _unity.StepUpdate(0.25f);

    Assert.That(GetGroupTilt(tc, CannonDirectionGroup.Right), Is.EqualTo(19.75f).Within(1e-3f));
    Assert.That(SyncSchedulerRoutineField.GetValue(tc), Is.Not.Null);
  }

  [Test]
  public void AdjustManualGroupTilt_GetNextGroup_SetGroup_AndFireManualGroup_EnforceGuards()
  {
    var (hotkeys, tc) = CreateRig();
    var changed = new List<CannonDirectionGroup>();
    hotkeys.OnCannonGroupChange += g => changed.Add(g);

    // Null targetController guards
    hotkeys.AdjustManualGroupTilt(CannonDirectionGroup.Forward, 5f);
    Assert.That(GetGroupTilt(tc, CannonDirectionGroup.Forward), Is.EqualTo(0f));

    hotkeys.FireManualGroup(CannonDirectionGroup.Forward);
    Assert.That(FireCalls, Is.Empty);
    Assert.That(LoggedMessages.Exists(m => m.Level == LogLevel.Warning), Is.True);

    // SetGroup skips unchanged group and emits on change
    hotkeys.SetGroup(CannonDirectionGroup.Forward);
    Assert.That(changed, Is.Empty);
    hotkeys.SetGroup(CannonDirectionGroup.Back);
    Assert.That(hotkeys.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Back));
    Assert.That(changed, Is.EqualTo(new[] { CannonDirectionGroup.Back }));

    Assert.That(hotkeys.GetNextGroup(1), Is.EqualTo(CannonDirectionGroup.Left));
    Assert.That(hotkeys.GetNextGroup(-1), Is.EqualTo(CannonDirectionGroup.Forward));

    // With targetController, tilt clamps to [minPitch, maxPitch]
    hotkeys.SetTargetController(tc);
    hotkeys.minPitch = -10f;
    hotkeys.maxPitch = 20f;
    hotkeys.AdjustManualGroupTilt(CannonDirectionGroup.Back, 100f);
    Assert.That(GetGroupTilt(tc, CannonDirectionGroup.Back), Is.EqualTo(20f));
    hotkeys.AdjustManualGroupTilt(CannonDirectionGroup.Back, -100f);
    Assert.That(GetGroupTilt(tc, CannonDirectionGroup.Back), Is.EqualTo(-10f));
  }
}
