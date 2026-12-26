using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Components;
using Zolantris.ModUtils;
using Cannons.Integrations;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class TargetControlsInteractiveTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.targetcontrolsinteractive";
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly Type LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization")!;
  private static readonly FieldInfo LocalizationInstanceField =
    AccessTools.Field(LocalizationType, "m_instance") ?? AccessTools.Field(LocalizationType, "s_instance")!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo PlayerDoodadControllerField = AccessTools.Field(typeof(Player), "m_doodadController")!;
  private static readonly FieldInfo HoverFadeTextTmpField = AccessTools.Field(typeof(HoverFadeText), "textMeshPro")!;
  private static uint _nextZdoId = 100u;
  private static object? _localizationInstance;
  private static int _lastGroupSize = 4;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private object? _origLocalizationInstance;
  private string _origForward = null!;
  private string _origRight = null!;
  private string _origLeft = null!;
  private string _origBackward = null!;
  private string _origTutorial = null!;

  private static readonly Dictionary<ZNetView, bool> NetViewValidMap = new();
  private static readonly Dictionary<Character, bool> IsAttachedMap = new();
  private static readonly List<Character> AttachStopCalls = new();
  private static readonly List<(Character User, Transform Target, string Animation)> AttachStartCalls = new();
  private static int _detectionModeChanges;
  private static int _manualControlCalls;
  private static (Vector3 Move, Vector3 Look, bool Run, bool AutoRun, bool Block) _lastManualControlArgs;
  private static readonly List<(LogLevel Level, string Message)> LoggedMessages = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggedMessages.Clear();
    LoggerProvider.FallbackLogSink = (lvl, msg) => LoggedMessages.Add((lvl, msg));

    _origLocalizationInstance = LocalizationInstanceField.GetValue(null);
    _localizationInstance = null;
    _lastGroupSize = 4;
    _origForward = CannonTranslations.CannonGroup_Forward;
    _origRight = CannonTranslations.CannonGroup_Right;
    _origLeft = CannonTranslations.CannonGroup_Left;
    _origBackward = CannonTranslations.CannonGroup_Backward;
    _origTutorial = CannonTranslations.Vehicle_Cannon_Controls_Tutorial;

    CannonTranslations.CannonGroup_Forward = "Forward";
    CannonTranslations.CannonGroup_Right = "Right";
    CannonTranslations.CannonGroup_Left = "Left";
    CannonTranslations.CannonGroup_Backward = "Backward";
    CannonTranslations.Vehicle_Cannon_Controls_Tutorial = "TutorialText";

    NetViewValidMap.Clear();
    IsAttachedMap.Clear();
    AttachStopCalls.Clear();
    AttachStartCalls.Clear();
    _detectionModeChanges = 0;
    _manualControlCalls = 0;
    _lastManualControlArgs = default;

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);
    LocalizationInstanceField.SetValue(null, _origLocalizationInstance);
    CannonTranslations.CannonGroup_Forward = _origForward;
    CannonTranslations.CannonGroup_Right = _origRight;
    CannonTranslations.CannonGroup_Left = _origLeft;
    CannonTranslations.CannonGroup_Backward = _origBackward;
    CannonTranslations.Vehicle_Cannon_Controls_Tutorial = _origTutorial;
    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchAll()
  {
    // Avoid TMP/Unity font/text native initialization inside HoverFadeText.Awake
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Awake)), nameof(HoverFadeText_Awake));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.UpdateText)), nameof(HoverFadeText_UpdateText));

    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));

    TryPatchPrefix(AccessTools.Method(typeof(TargetController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.OnDetectionModeChange)), nameof(TargetController_OnDetectionModeChange));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.HandleManualCannonControls)), nameof(TargetController_HandleManualCannonControls));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.GetLastManualCannonGroupSize)), nameof(TargetController_GetLastManualCannonGroupSize));

    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsAttached)), nameof(Character_IsAttached));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.AttachStop)), nameof(Character_AttachStop));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.AttachStart)), nameof(Character_AttachStart));
    TryPatchPrefix(AccessTools.DeclaredMethod(typeof(Player), nameof(Character.IsAttached)), nameof(Character_IsAttached));
    TryPatchPrefix(AccessTools.DeclaredMethod(typeof(Player), nameof(Character.AttachStop)), nameof(Character_AttachStop));
    TryPatchPrefix(AccessTools.DeclaredMethod(typeof(Player), nameof(Character.AttachStart)), nameof(Character_AttachStart));

    PatchPrefix(AccessTools.PropertyGetter(LocalizationType, "instance"), nameof(Localization_GetInstance));
    PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(Localization_Localize));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(TargetControlsInteractiveTests), prefixName));
  }

  private static bool SkipMethod() => false;

  private static bool HoverFadeText_Awake(HoverFadeText __instance)
  {
    var handleField = typeof(HoverFadeText).GetField("UpdateTextCoroutine", AnyInstance)!;
    handleField.SetValue(__instance, new CoroutineHandle(__instance));
    HoverFadeTextTmpField.SetValue(__instance, RuntimeHelpers.GetUninitializedObject(typeof(TextMeshPro)));
    return false;
  }

  private static bool HoverFadeText_UpdateText(ref System.Collections.IEnumerator __result)
  {
    __result = EmptyRoutine();
    return false;
  }

  private static System.Collections.IEnumerator EmptyRoutine()
  {
    yield break;
  }

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = NetViewValidMap.TryGetValue(__instance, out var valid) && valid;
    return false;
  }

  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool TargetController_OnDetectionModeChange()
  {
    _detectionModeChanges++;
    return false;
  }

  private static bool TargetController_HandleManualCannonControls(Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block, ref bool __result)
  {
    _manualControlCalls++;
    _lastManualControlArgs = (moveDir, lookDir, run, autoRun, block);
    __result = true;
    return false;
  }

  private static bool Character_IsAttached(Character __instance, ref bool __result)
  {
    __result = IsAttachedMap.TryGetValue(__instance, out var attached) && attached;
    return false;
  }

  private static bool Character_AttachStop(Character __instance)
  {
    AttachStopCalls.Add(__instance);
    return false;
  }

  private static bool Character_AttachStart(Character __instance, Transform attachPoint, string attachAnimation)
  {
    AttachStartCalls.Add((__instance, attachPoint, attachAnimation));
    return false;
  }

  private static bool TargetController_GetLastManualCannonGroupSize(ref int __result)
  {
    __result = _lastGroupSize;
    return false;
  }

  private static bool Localization_GetInstance(ref object? __result)
  {
    __result = _localizationInstance;
    return false;
  }

  private static bool Localization_Localize(string text, ref string __result)
  {
    __result = text;
    return false;
  }

  private static ZNetView AttachZNetView(GameObject go, bool valid = true, ZDO? zdo = null)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    NetViewValidMap[nv] = valid;
    return nv;
  }

  private static (GameObject Parent, TargetController Target, TargetControlsInteractive Controls, ZNetView NView, ZDO Zdo) CreateRig(bool tutorialSetting = true)
  {
    var parentGo = new GameObject("CannonControlCenter");
    var tc = parentGo.AddComponent<TargetController>();
    _lastGroupSize = 4;

    var go = new GameObject("ControlsInteractive");
    go.transform.SetParent(parentGo.transform, false);
    go.transform.position = new Vector3(1f, 2f, 3f);

    var hoverPt = new GameObject("hover_text_point");
    hoverPt.transform.SetParent(go.transform, false);
    hoverPt.transform.position = new Vector3(1f, 4f, 3f);

    var attachPt = new GameObject("attachpoint");
    attachPt.transform.SetParent(go.transform, false);

    var zdo = new ZDO { m_uid = new ZDOID(8001L, _nextZdoId++) };
    zdo.Set(TargetControlsInteractive.Key_ShowTutorial, tutorialSetting);
    var nv = AttachZNetView(go, valid: true, zdo: zdo);

    var controls = go.AddComponent<TargetControlsInteractive>();
    return (parentGo, tc, controls, nv, zdo);
  }

  [Test]
  public void Awake_Start_OnEnable_OnDisable_WireHoverTextAndGroupSubscription()
  {
    var (_, tc, controls, nv, _) = CreateRig(tutorialSetting: false);

    Assert.That(controls.hoverTextPoint, Is.Not.Null);
    Assert.That(controls.attachpoint, Is.Not.Null);
    Assert.That(controls.m_hoverFadeText, Is.Not.Null);
    Assert.That(controls.m_hoverFadeText.transform.parent, Is.SameAs(controls.hoverTextPoint));
    Assert.That(controls.m_hoverFadeText.transform.position, Is.EqualTo(controls.hoverTextPoint.position));
    Assert.That(controls.m_hoverFadeText.canUpdate, Is.False);

    // Trigger Start() -> WaitForZNetView callback
    _unity.StepFixedUpdate(0.02f);
    _unity.StepUpdate(0.02f);

    Assert.That(controls.m_nview, Is.SameAs(nv));
    Assert.That(controls.targetController, Is.SameAs(tc));
    Assert.That(controls.hasTutorial, Is.False);
    Assert.That(controls.IsValid(), Is.True);

    // Invoking OnCannonGroupChange updates hover text
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Left);
    Assert.That(controls.m_hoverFadeText.currentText, Is.EqualTo("Left (4)"));
    Assert.That(controls.m_hoverFadeText.timePassedSinceStateUpdate, Is.EqualTo(0f));

    // Disable unsubscribes, Enable re-subscribes
    controls.gameObject.SetActive(false);
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Right);
    Assert.That(controls.m_hoverFadeText.currentText, Is.EqualTo("Left (4)"));

    controls.gameObject.SetActive(true);
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Right);
    Assert.That(controls.m_hoverFadeText.currentText, Is.EqualTo("Right (4)"));

    // Guard when targetController is cleared before handler fires
    controls.targetController = null!;
    Assert.DoesNotThrow(() =>
      typeof(TargetControlsInteractive).GetMethod("HandleCannonGroupChange", AnyInstance)!
        .Invoke(controls, new object[] { CannonDirectionGroup.Back }));
  }

  [Test]
  public void GetCanShowTutorial_AndGetCannonControlsText_HandleNullAndBothStates()
  {
    Assert.That(TargetControlsInteractive.GetCanShowTutorial(null!), Is.True);

    var goNoZdo = new GameObject("NoZdo");
    var nvNoZdo = AttachZNetView(goNoZdo, valid: false, zdo: null);
    Assert.That(TargetControlsInteractive.GetCanShowTutorial(nvNoZdo), Is.True);

    var zdo = new ZDO { m_uid = new ZDOID(8001L, _nextZdoId++) };
    zdo.Set(TargetControlsInteractive.Key_ShowTutorial, false);
    var goWithZdo = new GameObject("WithZdo");
    var nvWithZdo = AttachZNetView(goWithZdo, valid: true, zdo: zdo);
    Assert.That(TargetControlsInteractive.GetCanShowTutorial(nvWithZdo), Is.False);

    // Null Localization returns empty string
    _localizationInstance = null;
    Assert.That(TargetControlsInteractive.GetCannonControlsText(true), Is.EqualTo(""));

    // Valid Localization includes/omits tutorial text
    _localizationInstance = RuntimeHelpers.GetUninitializedObject(LocalizationType);
    var withTut = TargetControlsInteractive.GetCannonControlsText(true);
    var withoutTut = TargetControlsInteractive.GetCannonControlsText(false);
    Assert.That(withTut, Does.Contain("TutorialText"));
    Assert.That(withTut, Does.Contain("yellow"));
    Assert.That(withoutTut, Does.Not.Contain("TutorialText"));
    Assert.That(withoutTut, Does.Contain("yellow"));
  }

  [Test]
  public void HoverGetters_ToggleTutorial_AndComponentAccessors_WorkAsExpected()
  {
    _localizationInstance = RuntimeHelpers.GetUninitializedObject(LocalizationType);
    var (_, _, controls, nv, zdo) = CreateRig(tutorialSetting: true);
    controls.m_nview = nv;
    controls.hasTutorial = true;

    Assert.That(controls.GetHoverName(), Is.EqualTo(""));
    Assert.That(controls.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(controls.GetControlledComponent(), Is.SameAs(controls));
    Assert.That(controls.GetPosition(), Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(controls.GetHoverText(), Does.Contain("TutorialText"));

    controls.ToggleTutorial();
    Assert.That(controls.hasTutorial, Is.False);
    Assert.That(zdo.GetBool(TargetControlsInteractive.Key_ShowTutorial, true), Is.False);
    Assert.That(controls.GetHoverText(), Does.Not.Contain("TutorialText"));

    // Invalid netview still flips local flag without throwing
    NetViewValidMap[nv] = false;
    controls.ToggleTutorial();
    Assert.That(controls.hasTutorial, Is.True);
    Assert.That(controls.IsValid(), Is.False);
  }

  [Test]
  public void Interact_HandlesAltToggle_HoldAndAttachedDetach_NonPlayer_AndPlayerAttach()
  {
    var (_, tc, controls, nv, zdo) = CreateRig(tutorialSetting: true);
    controls.m_nview = nv;
    controls.targetController = tc;

    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);

    // alt toggles tutorial and returns false
    Assert.That(controls.Interact(player, hold: false, alt: true), Is.False);
    Assert.That(controls.hasTutorial, Is.False);
    Assert.That(zdo.GetBool(TargetControlsInteractive.Key_ShowTutorial, true), Is.False);

    // hold stops attach and returns false
    Assert.That(controls.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(AttachStopCalls, Has.Count.EqualTo(1));

    // already attached stops attach and returns false
    IsAttachedMap[player] = true;
    Assert.That(controls.Interact(player, hold: false, alt: false), Is.False);
    Assert.That(AttachStopCalls, Has.Count.EqualTo(2));
    IsAttachedMap[player] = false;

    // non-Player Humanoid returns false
    var npcGo = new GameObject("Npc");
    var npc = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    UnityTestHarness.Current!.Registry.RegisterComponent(npcGo, npc);
    Assert.That(controls.Interact(npc, hold: false, alt: false), Is.False);

    // valid Player attaches and sets doodadController
    PlayerDoodadControllerField.SetValue(player, null);
    Assert.That(controls.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(_detectionModeChanges, Is.EqualTo(1));
    Assert.That(AttachStartCalls, Has.Count.EqualTo(1));
    Assert.That(AttachStartCalls[0].Target, Is.SameAs(controls.attachpoint));
    Assert.That(AttachStartCalls[0].Animation, Is.EqualTo("Standing Torch Idle right"));
    Assert.That(PlayerDoodadControllerField.GetValue(player), Is.SameAs(controls));
  }

  [Test]
  public void UseItem_OnUseStop_ApplyControlls_AndUpdateTextFromCannonDirectionGroup()
  {
    var (_, tc, controls, _, _) = CreateRig();
    controls.targetController = tc;

    // UseItem returns false and OnUseStop does not throw in both Debug and Release builds
    Assert.That(controls.UseItem(null!, null!), Is.False);
    Assert.DoesNotThrow(() => controls.OnUseStop(null!));

    // ApplyControlls delegates only when targetController != null
    var move = new Vector3(1f, 0f, 0f);
    var look = new Vector3(0f, 0f, 1f);
    controls.ApplyControlls(move, look, true, false, true);
    Assert.That(_manualControlCalls, Is.EqualTo(1));
    Assert.That(_lastManualControlArgs, Is.EqualTo((move, look, true, false, true)));

    controls.targetController = null!;
    controls.ApplyControlls(move, look, false, true, false);
    Assert.That(_manualControlCalls, Is.EqualTo(1));

    // Null hoverFadeText guard
    Assert.DoesNotThrow(() =>
      TargetControlsInteractive.UpdateTextFromCannonDirectionGroup(null!, CannonDirectionGroup.Forward, 2));

    // Same text skips timer reset / show
    controls.m_hoverFadeText.currentText = "Forward (3)";
    controls.m_hoverFadeText.timePassedSinceStateUpdate = 1.5f;
    TargetControlsInteractive.UpdateTextFromCannonDirectionGroup(controls.m_hoverFadeText, CannonDirectionGroup.Forward, 3);
    Assert.That(controls.m_hoverFadeText.timePassedSinceStateUpdate, Is.EqualTo(1.5f));

    // Changed text updates text and resets timer
    TargetControlsInteractive.UpdateTextFromCannonDirectionGroup(controls.m_hoverFadeText, CannonDirectionGroup.Back, 5);
    Assert.That(controls.m_hoverFadeText.currentText, Is.EqualTo("Backward (5)"));
    Assert.That(controls.m_hoverFadeText.timePassedSinceStateUpdate, Is.EqualTo(0f));

    // Empty commented-out method remains safe to call
    Assert.DoesNotThrow(() => controls.AddOrRemoveHotKeyControllers(null!, true));
  }
}
