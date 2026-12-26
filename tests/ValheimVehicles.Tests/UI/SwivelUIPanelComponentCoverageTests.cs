using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class SwivelUIPanelComponentCoverageTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private bool _prevShouldDestroyOnNewTarget;
  private bool _prevForceDisableInit;

  [SetUp]
  public void SetUp()
  {
    _prevShouldDestroyOnNewTarget = SwivelUIPanelComponent.ShouldDestroyOnNewTarget;
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    SwivelUIPanelComponent.ShouldDestroyOnNewTarget = true;
    ZNetView.m_forceDisableInit = false;

    ClearSingletonInstance();
    SwivelComponent.Instances.Clear();

    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.swivelpanelcov.{Guid.NewGuid():N}");
    PatchUiAndTmpForHeadless(_harmony);
  }

  [TearDown]
  public void TearDown()
  {
    SwivelUIPanelComponent.ShouldDestroyOnNewTarget = _prevShouldDestroyOnNewTarget;
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    ClearSingletonInstance();
    _harmony.UnpatchAll(_harmony.Id);
    SwivelComponent.Instances.Clear();
    _rbModule.Reset();
    _unity.Dispose();
  }

  private static void ClearSingletonInstance()
  {
    typeof(Zolantris.ModUtils.SingletonBehaviour<SwivelUIPanelComponent>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
  }

  private static void PatchUiAndTmpForHeadless(Harmony harmony)
  {
    void SkipMethod(Type type, string methodName, Type[]? paramTypes = null)
    {
      var method = paramTypes != null
        ? AccessTools.Method(type, methodName, paramTypes)
        : AccessTools.DeclaredMethod(type, methodName);
      if (method != null)
      {
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(SkipPrefix)));
      }
    }

    void SkipSetter(Type type, string propName)
    {
      var setter = AccessTools.PropertySetter(type, propName);
      if (setter != null)
      {
        harmony.Patch(setter, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(SkipPrefix)));
      }
    }

    SkipSetter(typeof(RectTransform), "sendChildDimensionsChange");
    SkipMethod(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });

    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.Instance));
    if (guiManagerGetInstance != null)
    {
      harmony.Patch(guiManagerGetInstance, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnNullGuiManager)));
    }

    var defaultFontAsset = AccessTools.PropertyGetter(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset));
    if (defaultFontAsset != null)
    {
      harmony.Patch(defaultFontAsset, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnNullFontAsset)));
    }

    var isRootCanvas = AccessTools.PropertyGetter(typeof(Canvas), nameof(Canvas.isRootCanvas));
    if (isRootCanvas != null)
    {
      harmony.Patch(isRootCanvas, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnTrue)));
    }

    var dogEar = AccessTools.Method(typeof(PanelResizeHandle), "GetOrCreateDogEarSprite");
    if (dogEar != null)
    {
      harmony.Patch(dogEar, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnNullSprite)));
    }

    SkipSetter(typeof(Canvas), nameof(Canvas.renderMode));
    SkipSetter(typeof(Canvas), nameof(Canvas.sortingOrder));
    SkipSetter(typeof(Canvas), nameof(Canvas.overrideSorting));
    SkipSetter(typeof(Canvas), nameof(Canvas.scaleFactor));
    SkipSetter(typeof(Canvas), nameof(Canvas.referencePixelsPerUnit));
    SkipMethod(typeof(CanvasScaler), "OnEnable");
    SkipMethod(typeof(CanvasScaler), "OnDisable");
    SkipMethod(typeof(CanvasScaler), "Handle");
    SkipMethod(typeof(RectMask2D), "OnEnable");
    SkipMethod(typeof(RectMask2D), "OnDisable");
    SkipMethod(typeof(Mask), "OnEnable");
    SkipMethod(typeof(Mask), "OnDisable");
    SkipMethod(typeof(BaseRaycaster), "OnEnable");
    SkipMethod(typeof(BaseRaycaster), "OnDisable");
    SkipMethod(typeof(Slider), "UpdateVisuals");
    SkipMethod(typeof(Toggle), "PlayEffect");
    SkipMethod(typeof(Toggle), "OnEnable");
    SkipMethod(typeof(Toggle), "OnDisable");
    SkipSetter(typeof(CanvasRenderer), nameof(CanvasRenderer.cullTransparentMesh));
    SkipMethod(typeof(CanvasRenderer), nameof(CanvasRenderer.Clear));
    SkipMethod(typeof(CanvasRenderer), nameof(CanvasRenderer.SetColor));
    SkipMethod(typeof(CanvasRenderer), nameof(CanvasRenderer.SetAlpha));
    SkipMethod(typeof(Graphic), "OnEnable");
    SkipMethod(typeof(Graphic), "OnDisable");
    SkipMethod(typeof(Graphic), "SetAllDirty");
    SkipMethod(typeof(Graphic), "SetLayoutDirty");
    SkipMethod(typeof(Graphic), "SetVerticesDirty");
    SkipMethod(typeof(Graphic), "SetMaterialDirty");
    SkipMethod(typeof(MaskableGraphic), "OnEnable");
    SkipMethod(typeof(MaskableGraphic), "OnDisable");
    SkipMethod(typeof(Image), "OnEnable");
    SkipMethod(typeof(Image), "OnDisable");
    SkipMethod(typeof(Text), "OnEnable");
    SkipMethod(typeof(Text), "OnDisable");
    SkipMethod(typeof(LayoutGroup), "OnEnable");
    SkipMethod(typeof(LayoutGroup), "OnDisable");
    SkipMethod(typeof(LayoutGroup), "SetDirty");
    SkipMethod(typeof(LayoutElement), "OnEnable");
    SkipMethod(typeof(LayoutElement), "OnDisable");
    SkipMethod(typeof(LayoutElement), "SetDirty");
    SkipMethod(typeof(ContentSizeFitter), "OnEnable");
    SkipMethod(typeof(ContentSizeFitter), "OnDisable");
    SkipMethod(typeof(ContentSizeFitter), "SetDirty");
    SkipMethod(typeof(ScrollRect), "OnEnable");
    SkipMethod(typeof(ScrollRect), "OnDisable");
    SkipMethod(typeof(Selectable), "OnEnable");
    SkipMethod(typeof(Selectable), "OnDisable");
    SkipMethod(typeof(Slider), "OnEnable");
    SkipMethod(typeof(Slider), "OnDisable");
    SkipMethod(typeof(TextMeshProUGUI), "Awake");
    SkipMethod(typeof(TextMeshProUGUI), "OnEnable");
    SkipMethod(typeof(TextMeshProUGUI), "OnDisable");
    SkipMethod(typeof(TextMeshProUGUI), "SetAllDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetLayoutDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetVerticesDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetMaterialDirty");
    SkipMethod(typeof(TextMeshProUGUI), "Rebuild");
    SkipMethod(typeof(TMP_Dropdown), "Awake");
    SkipMethod(typeof(TMP_Dropdown), "OnEnable");
    SkipMethod(typeof(TMP_Dropdown), "OnDisable");
    SkipMethod(typeof(TMP_Dropdown), nameof(TMP_Dropdown.RefreshShownValue));
    SkipMethod(typeof(TMP_InputField), "Awake");
    SkipMethod(typeof(TMP_InputField), "OnEnable");
    SkipMethod(typeof(TMP_InputField), "OnDisable");
    SkipMethod(typeof(TMP_InputField), "UpdateLabel");
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnNullSprite(ref Sprite? __result) { __result = null; return false; }
  private static bool ReturnNullFontAsset(ref TMP_FontAsset? __result) { __result = null; return false; }
  private static bool ReturnNullGuiManager(ref Jotunn.Managers.GUIManager? __result) { __result = null; return false; }
  private static bool ReturnScreenWidth(ref int __result) { __result = 1920; return false; }
  private static bool ReturnScreenHeight(ref int __result) { __result = 1080; return false; }

  private SwivelComponent CreateSwivel(string name = "SwivelTarget")
  {
    var root = new GameObject(name);
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);
    return root.AddComponent<SwivelComponent>();
  }

  private MechanismSwitch CreateMechanismSwitch(
    Vector3 position,
    MechanismAction action,
    int targetSwivelId = 0,
    SwivelComponent? targetSwivel = null)
  {
    var go = new GameObject("MechanismSwitchCov");
    go.transform.position = position;
    var sw = (MechanismSwitch)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitch));
    _unity.Registry.RegisterComponent(go, sw);
    sw.prefabConfigSync = (MechanismSwitchConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitchConfigSync));
    _unity.Registry.RegisterComponent(go, sw.prefabConfigSync);
    typeof(MechanismSwitchConfigSync).BaseType!
      .GetField("_customConfig", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(sw.prefabConfigSync, new MechanismSwitchCustomConfig { SelectedAction = action, TargetSwivelId = targetSwivelId });
    sw.hasInitPrefabConfigSync = true;
    typeof(MechanismSwitch)
      .GetField("targetSwivelId", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(sw, targetSwivelId);
    sw.TargetSwivel = targetSwivel;
    return sw;
  }

  private static Button FindButtonByText(Transform root, string label)
  {
    foreach (var btn in root.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<Text>(true);
      if (txt != null && string.Equals(txt.text, label, StringComparison.Ordinal))
      {
        return btn;
      }
    }
    throw new AssertionException($"Button '{label}' not found under '{root.name}'.");
  }

  private static Button FindTmpButtonByText(Transform root, string label)
  {
    foreach (var btn in root.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<TextMeshProUGUI>(true);
      if (txt != null && string.Equals(txt.text, label, StringComparison.Ordinal))
      {
        return btn;
      }
    }
    throw new AssertionException($"TMP Button '{label}' not found under '{root.name}'.");
  }

  private static Slider? FindSliderByName(Transform root, string sliderLabel)
  {
    var targetName = $"Slider_{sliderLabel}";
    foreach (var slider in root.GetComponentsInChildren<Slider>(true))
    {
      if (string.Equals(slider.gameObject.name, targetName, StringComparison.Ordinal))
      {
        return slider;
      }
    }
    return null;
  }

  // =========================================================================
  // Part 1: SwivelUIPanelComponent (base class) full behavioral coverage
  // =========================================================================

  [Test]
  public void BasePanel_BindTo_AllControlsCallbacksAndSave_UpdatePanelConfigAndState()
  {
    var host = new GameObject("BaseSwivelPanelHost");
    var panel = host.AddComponent<SwivelUIPanelComponent>();

    var swivel = CreateSwivel("SwivelA");
    swivel.SetMode(SwivelMode.Rotate);
    swivel.SetHingeAxes(HingeAxis.Y);
    swivel.SetMaxEuler(new Vector3(10f, 90f, 20f));
    swivel.SetMovementOffset(new Vector3(1f, 2f, 3f));
    swivel.SetStartPosition(new Vector3(0.5f, -0.5f, 1.5f));
    swivel.SetStartEuler(new Vector3(5f, 15f, -10f));
    swivel.SetInterpolationSpeed(12f);
    swivel.SetActivationTrigger(SwivelActivationTrigger.Manual);
    swivel.SetStationDockedState(SwivelStationDockedState.AtTarget);
    swivel.SetLoopMode(SwivelLoopMode.None);
    swivel.SetMaxLoops(3);
    swivel.SetLoopDelayMode(SwivelLoopDelayMode.Instant);
    swivel.SetLoopDelaySeconds(2f);

    // Null BindTo does nothing and does not create panelRoot.
    panel.BindTo(null!);
    Assert.That(panel.CurrentSwivel, Is.Null);
    Assert.That(panel.panelRoot, Is.Null);

    // Toggle before UI creation is a safe no-op.
    panel.Toggle();
    Assert.That(panel.panelRoot, Is.Null);

    // First BindTo creates UI, populates controls, and shows panel.
    panel.BindTo(swivel);
    Assert.That(panel.CurrentSwivel, Is.SameAs(swivel));
    Assert.That(panel.panelRoot, Is.Not.Null);
    Assert.That(panel.panelRoot.activeSelf, Is.True);

    // Exercise every dropdown callback.
    panel.modeDropdown.onValueChanged.Invoke((int)SwivelMode.Move);
    Assert.That(panel._currentPanelConfig.Mode, Is.EqualTo(SwivelMode.Move));
    Assert.That(panel.IsEditing, Is.True);
    Assert.That(panel.targetDistanceXRow.activeSelf, Is.True);
    Assert.That(panel.hingeAxisRow.activeSelf, Is.False);

    panel.motionStateDropdown.onValueChanged.Invoke((int)MotionState.AtTarget);
    Assert.That(panel._currentPanelConfig.MotionState, Is.EqualTo(MotionState.AtTarget));

    panel.triggerDropdown.onValueChanged.Invoke((int)SwivelActivationTrigger.VehicleStationDock);
    Assert.That(panel._currentPanelConfig.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
    Assert.That(panel.stationDockedStateDropdown.transform.parent.gameObject.activeSelf, Is.True);

    panel.stationDockedStateDropdown.onValueChanged.Invoke((int)SwivelStationDockedState.AtStart);
    Assert.That(panel._currentPanelConfig.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));

    panel.loopModeDropdown.onValueChanged.Invoke((int)SwivelLoopMode.MaxLoops);
    Assert.That(panel._currentPanelConfig.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
    Assert.That(panel.maxLoopsRow.activeSelf, Is.True);
    Assert.That(panel.loopDelayModeDropdown.transform.parent.gameObject.activeSelf, Is.True);

    panel.maxLoopsRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(7f);
    Assert.That(panel._currentPanelConfig.MaxLoops, Is.EqualTo(7));

    panel.loopDelayModeDropdown.onValueChanged.Invoke((int)SwivelLoopDelayMode.Delayed);
    Assert.That(panel._currentPanelConfig.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
    Assert.That(panel.loopDelaySecondsRow.activeSelf, Is.True);

    panel.loopDelaySecondsRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(4.5f);
    Assert.That(panel._currentPanelConfig.LoopDelaySeconds, Is.EqualTo(4.5f));

    // Exercise interpolation speed slider (clamping bounds).
    panel.movementLerpRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(50f);
    Assert.That(panel._currentPanelConfig.InterpolationSpeed, Is.EqualTo(50f));

    // Exercise Start Rotation X/Y/Z sliders.
    panel.startRotXRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(15f);
    panel.startRotYRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(-30f);
    panel.startRotZRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(45f);
    Assert.That(panel._currentPanelConfig.StartEuler, Is.EqualTo(new Vector3(15f, -30f, 45f)));

    // Exercise Hinge Axis multi-toggle (X, Y, Z).
    var hingeToggles = panel.hingeAxisRow.GetComponentsInChildren<Toggle>(true);
    Assert.That(hingeToggles.Length, Is.EqualTo(3));
    hingeToggles[0].onValueChanged.Invoke(true);
    hingeToggles[1].onValueChanged.Invoke(true);
    hingeToggles[2].onValueChanged.Invoke(true);
    Assert.That(panel._currentPanelConfig.HingeAxes, Is.EqualTo(HingeAxis.X | HingeAxis.Y | HingeAxis.Z));

    // Exercise Max Euler X/Y/Z sliders.
    panel.maxXRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(100f);
    panel.maxYRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(200f);
    panel.maxZRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(300f);
    Assert.That(panel._currentPanelConfig.MaxEuler, Is.EqualTo(new Vector3(100f, 200f, 300f)));

    // Exercise Start Position X/Y/Z sliders.
    panel.startPosXRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(2f);
    panel.startPosYRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(-3.5f);
    panel.startPosZRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(4.5f);
    Assert.That(panel._currentPanelConfig.StartPosition, Is.EqualTo(new Vector3(2f, -3.5f, 4.5f)));

    // Exercise Target Distance X/Y/Z sliders.
    panel.targetDistanceXRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(5f);
    panel.targetDistanceYRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(-6f);
    panel.targetDistanceZRow.GetComponentInChildren<Slider>(true).onValueChanged.Invoke(7.5f);
    Assert.That(panel._currentPanelConfig.MovementOffset, Is.EqualTo(new Vector3(5f, -6f, 7.5f)));

    // Exercise Save button callback -> calls OnPanelSave and SetSavedState.
    var saveBtn = FindTmpButtonByText(panel.panelRoot.transform, SwivelUIPanelStrings.Save);
    saveBtn.onClick.Invoke();
    Assert.That(panel.IsEditing, Is.False);
    var saveText = saveBtn.GetComponentInChildren<TextMeshProUGUI>(true);
    Assert.That(saveText.text, Is.EqualTo(SwivelUIPanelStrings.Saved));

    // Exercise Close ("X") button callback -> calls Hide.
    var closeBtn = FindTmpButtonByText(panel.panelRoot.transform, "X");
    closeBtn.onClick.Invoke();
    Assert.That(panel.panelRoot.activeSelf, Is.False);

    // Toggle re-opens and closes panel.
    panel.Toggle();
    Assert.That(panel.panelRoot.activeSelf, Is.True);
    panel.Toggle();
    Assert.That(panel.panelRoot.activeSelf, Is.False);

    // BindTo with isToggle=true on same swivel toggles it open.
    panel.BindTo(swivel, isToggle: true);
    Assert.That(panel.panelRoot.activeSelf, Is.True);
  }

  [Test]
  public void BasePanel_InitialDropdownBranches_DestroyOnNewTarget_And_RefreshModes()
  {
    var host = new GameObject("BaseSwivelPanelBranches");
    var panel = host.AddComponent<SwivelUIPanelComponent>();

    // First swivel with VehicleStationDock, AtStart, Infinite, Delayed -> hits alternate initializers in CreateUI.
    var swivel1 = CreateSwivel("Swivel1");
    swivel1.SetMode(SwivelMode.TargetWind);
    swivel1.SetActivationTrigger(SwivelActivationTrigger.VehicleStationDock);
    swivel1.SetStationDockedState(SwivelStationDockedState.AtStart);
    swivel1.SetLoopMode(SwivelLoopMode.Infinite);
    swivel1.SetLoopDelayMode(SwivelLoopDelayMode.Delayed);

    panel.BindTo(swivel1);
    var firstRoot = panel.panelRoot;
    Assert.Multiple(() =>
    {
      Assert.That(panel.motionStateDropdown.gameObject.activeSelf, Is.False);
      Assert.That(panel.maxYRow.activeSelf, Is.True);
      Assert.That(panel.maxXRow.activeSelf, Is.False);
      Assert.That(panel.maxZRow.activeSelf, Is.False);
      Assert.That(panel.rotationSectionLabel.activeSelf, Is.True);
      Assert.That(panel.movementSectionLabel.activeSelf, Is.True);
    });

    // Second swivel with MaxLoops -> ShouldDestroyOnNewTarget destroys firstRoot and recreates UI.
    var swivel2 = CreateSwivel("Swivel2");
    swivel2.SetMode(SwivelMode.None);
    swivel2.SetLoopMode(SwivelLoopMode.MaxLoops);

    panel.BindTo(swivel2);
    Assert.That(panel.panelRoot, Is.Not.SameAs(firstRoot));
    Assert.Multiple(() =>
    {
      Assert.That(panel.motionStateDropdown.gameObject.activeSelf, Is.True);
      Assert.That(panel.rotationSectionLabel.activeSelf, Is.False);
      Assert.That(panel.movementSectionLabel.activeSelf, Is.False);
      Assert.That(panel.maxYRow.activeSelf, Is.False);
    });

    // Show() when panelRoot is null creates UI automatically.
    UnityEngine.Object.DestroyImmediate(panel.panelRoot);
    panel.panelRoot = null;
    panel.Show();
    Assert.That(panel.panelRoot, Is.Not.Null);
    Assert.That(panel.panelRoot.activeSelf, Is.True);
  }

  [Test]
  public void SwivelUIPanelStrings_AllPropertiesReturnNonEmptyStrings()
  {
    string[] allStrings =
    {
      SwivelUIPanelStrings.Saved,
      SwivelUIPanelStrings.Save,
      SwivelUIPanelStrings.SwivelConfig,
      SwivelUIPanelStrings.SwivelMode,
      SwivelUIPanelStrings.MotionState,
      SwivelUIPanelStrings.InterpolationSpeed,
      SwivelUIPanelStrings.RotationSettings,
      SwivelUIPanelStrings.HingeAxes,
      SwivelUIPanelStrings.MaxXAngle,
      SwivelUIPanelStrings.MaxYAngle,
      SwivelUIPanelStrings.MaxZAngle,
      SwivelUIPanelStrings.MovementSettings,
      SwivelUIPanelStrings.TargetXOffset,
      SwivelUIPanelStrings.TargetYOffset,
      SwivelUIPanelStrings.TargetZOffset,
      SwivelUIPanelStrings.StartXPosition,
      SwivelUIPanelStrings.StartYPosition,
      SwivelUIPanelStrings.StartZPosition,
      SwivelUIPanelStrings.StartXRotation,
      SwivelUIPanelStrings.StartYRotation,
      SwivelUIPanelStrings.StartZRotation,
      SwivelUIPanelStrings.ActivationTrigger,
      SwivelUIPanelStrings.TriggerManual,
      SwivelUIPanelStrings.TriggerVehicleStation,
      SwivelUIPanelStrings.StationDockCondition,
      SwivelUIPanelStrings.StationDockedAtTarget,
      SwivelUIPanelStrings.StationDockedAtStart,
      SwivelUIPanelStrings.LoopSettings,
      SwivelUIPanelStrings.LoopModeOff,
      SwivelUIPanelStrings.LoopModeInfinite,
      SwivelUIPanelStrings.LoopModeMaxLoops,
      SwivelUIPanelStrings.MaxLoops,
      SwivelUIPanelStrings.LoopDelayMode,
      SwivelUIPanelStrings.LoopDelayInstant,
      SwivelUIPanelStrings.LoopDelayDelayed,
      SwivelUIPanelStrings.LoopDelaySeconds,
      SwivelUIPanelStrings.SwivelMode_None,
      SwivelUIPanelStrings.SwivelMode_Rotate,
      SwivelUIPanelStrings.SwivelMode_Move,
      SwivelUIPanelStrings.SwivelMode_TargetEnemy,
      SwivelUIPanelStrings.SwivelMode_TargetWind
    };

    Assert.That(allStrings, Has.All.Not.Null.And.Not.Empty);
  }

  // =========================================================================
  // Part 2: SwivelUIPanelComponentIntegration remaining uncovered branches
  // =========================================================================

  [Test]
  public void Integration_Init_OnAwake_FallbackPanel_And_DefaultProviders()
  {
    var prevGame = Game.instance;
    var gameInstanceField = typeof(Game).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
      .First(f => f.FieldType == typeof(Game));
    try
    {
      var gameGo = new GameObject("GameHost");
      var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
      _unity.Registry.RegisterComponent(gameGo, game);
      gameInstanceField.SetValue(null, game);

      // Init creates SwivelUIPanelComponentIntegration on Game.instance.
      SwivelUIPanelComponentIntegration.Init();
      Assert.That(SwivelUIPanelComponentIntegration.Instance, Is.Not.Null);

      var panel = SwivelUIPanelComponentIntegration.Instance!;

      // OnAwake handles ZNetView.m_forceDisableInit both true and false.
      ZNetView.m_forceDisableInit = true;
      panel.OnAwake();
      ZNetView.m_forceDisableInit = false;
      panel.OnAwake();

      // BindUnified(SwivelComponent) with null hides cleanly.
      panel.BindUnified((SwivelComponent)null!);
      Assert.That(panel.IsOpen, Is.False);

      // Exercise fallback panel creation (no WoodpanelFactoryProvider and GUIManager.Instance == null)
      // AND default providers (ZInput.instance == null, Console.instance == null, GUIManager.Instance == null).
      var swivel = CreateSwivel("FallbackSwivel");
      swivel.SetMode(SwivelMode.Rotate);
      panel.BindUnified(swivel);
      Assert.That(panel.IsOpen, Is.True);
      Assert.That(panel.panelRoot, Is.Not.Null);
      Assert.That(panel.panelRoot!.name, Is.EqualTo("ValheimVehicles_SwivelPanel"));

      // Step Update with default providers (Escape false, JoyButtonB false, Gamepad inactive).
      _unity.StepUpdate(0.02f);
      Assert.That(panel.IsOpen, Is.True);

      // Save Config with default CheckSwivelValid on non-bridge SwivelComponent -> error status.
      FindButtonByText(panel.CanvasRoot!.transform, "Save Config").onClick.Invoke();
      Assert.That(panel.State.StatusIsError, Is.True);

      panel.HideUnified();
      Assert.That(panel.IsOpen, Is.False);
    }
    finally
    {
      gameInstanceField.SetValue(null, prevGame);
    }
  }

  [Test]
  public void Integration_MissingSliders_SearchNoMatch_DisconnectedSwivel_GamepadFocus_And_JoyB()
  {
    var host = new GameObject("IntegrationCovHost");
    var panel = host.AddComponent<SwivelUIPanelComponentIntegration>();

    var gamepadActive = false;
    var joyBDown = false;
    var savedConfigs = new List<(SwivelComponent swivel, SwivelCustomConfig config)>();

    panel.IsGamepadActiveProvider = () => gamepadActive;
    panel.GetJoyButtonDownProvider = btn => btn == "JoyButtonB" && joyBDown;
    panel.IsConsoleVisibleProvider = () => false;
    panel.GetKeyDownProvider = _ => false;
    panel.BlockInputProvider = _ => { };
    panel.IsSwivelValidProvider = _ => true;
    panel.IsMechanismValidProvider = _ => true;
    panel.CommitSwivelConfigProvider = (s, c) => savedConfigs.Add((s, c));
    panel.CommitConnectionProvider = (_, _) => { };

    // 1. Mechanism with connected swivel NOT in nearby list -> RefreshAvailableSwivels appends it.
    var connectedSwivel = CreateSwivel("RemoteSwivel");
    connectedSwivel.SwivelPersistentId = 777;
    connectedSwivel.SwivelName = "Remote Gate";
    connectedSwivel.SetMode(SwivelMode.Rotate);

    var mech = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, 777, connectedSwivel);
    panel.NearbySwivelsProvider = _ => new List<SwivelComponent>();
    panel.SwivelResolverProvider = id => id == 777 ? connectedSwivel : null;

    panel.BindUnified(mech, SwivelPanelTab.Connection);
    var root = panel.CanvasRoot!.transform;

    // Search for a non-matching term -> "No swivels match your search."
    var searchInput = root.GetComponentsInChildren<InputField>(true).First();
    searchInput.onValueChanged.Invoke("zzzz_no_match");
    var texts = root.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts, Has.Some.Contains("No swivels match your search."));

    // Now test empty nearby + no connected swivel -> "No swivels found nearby."
    var emptyMech = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, 0, null);
    panel.SwivelResolverProvider = _ => null;
    panel.BindUnified(emptyMech, SwivelPanelTab.Connection);
    texts = root.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts, Has.Some.Contains("No swivels found nearby."));

    // Mechanism has TargetSwivelId != 0 but resolver returns null -> Config tab shows SwivelUnavailable message.
    var brokenMech = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, 999, null);
    panel.BindUnified(brokenMech, SwivelPanelTab.Config);
    texts = root.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts, Has.Some.Contains("unavailable"));

    // No mechanism and no swivel -> Config tab shows NoSwivel fallback message.
    panel.CurrentSwivel = null;
    panel.BindUnified(null, SwivelPanelTab.Config);
    texts = root.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts, Has.Some.Contains("No valid swivel"));

    // 2. Config tab: Interpolation Speed, Max X/Z Angle, and Move Target X/Y/Z Offset sliders.
    panel.BindUnified(connectedSwivel);
    // Position and Rotation settings are collapsed by default; expand them first.
    Assert.That(FindSliderByName(root, "Max X Angle"), Is.Null);
    root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();
    root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
    FindSliderByName(root, "Interpolation Speed")!.onValueChanged.Invoke(42f);
    FindSliderByName(root, "Max X Angle")!.onValueChanged.Invoke(120f);
    FindSliderByName(root, "Max Z Angle")!.onValueChanged.Invoke(240f);
    FindButtonByText(root, "Save Config").onClick.Invoke();
    Assert.Multiple(() =>
    {
      Assert.That(savedConfigs.Count, Is.EqualTo(1));
      Assert.That(savedConfigs[0].config.InterpolationSpeed, Is.EqualTo(42f));
      Assert.That(savedConfigs[0].config.MaxEuler.x, Is.EqualTo(120f));
      Assert.That(savedConfigs[0].config.MaxEuler.z, Is.EqualTo(240f));
    });

    // Switch to Move mode and exercise Target X/Y/Z Offset sliders.
    FindButtonByText(root, "Move").onClick.Invoke();
    FindSliderByName(root, "Target X Offset")!.onValueChanged.Invoke(3.5f);
    FindSliderByName(root, "Target Y Offset")!.onValueChanged.Invoke(-2.5f);
    FindSliderByName(root, "Target Z Offset")!.onValueChanged.Invoke(6f);

    // Clear StatusMessage while HasUnsavedConfigChanges is true -> RefreshStatusBar shows Unsaved text.
    panel.State.SetStatus(string.Empty, isError: false);
    typeof(SwivelUIPanelComponentIntegration)
      .GetMethod("RefreshStatusBar", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(panel, null);

    FindButtonByText(root, "Save Config").onClick.Invoke();
    Assert.That(savedConfigs[1].config.MovementOffset, Is.EqualTo(new Vector3(3.5f, -2.5f, 6f)));

    // 3. Gamepad focus restoration when EventSystem.current has no selected object.
    GameObject? esGo = null;
    try
    {
      esGo = new GameObject("TestEventSystem");
      var es = (EventSystem)RuntimeHelpers.GetUninitializedObject(typeof(EventSystem));
      _unity.Registry.RegisterComponent(esGo, es);
      _hookEventSystem = es;

      var getCurrent = AccessTools.PropertyGetter(typeof(EventSystem), nameof(EventSystem.current));
      var setSelected = AccessTools.Method(typeof(EventSystem), nameof(EventSystem.SetSelectedGameObject), new[] { typeof(GameObject) });
      var getSelected = AccessTools.PropertyGetter(typeof(EventSystem), nameof(EventSystem.currentSelectedGameObject));
      _harmony.Patch(getCurrent, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnHookEventSystem)));
      _harmony.Patch(getSelected, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(ReturnNullGameObject)));
      _harmony.Patch(setSelected, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentCoverageTests), nameof(CaptureSelectedGameObject)));
      _capturedSelectedGo = null;

      gamepadActive = true;
      _unity.StepUpdate(0.02f);
      Assert.That(_capturedSelectedGo, Is.Not.Null);

      // JoyButtonB closes panel on a later frame.
      _unity.Registry.FrameCount += 2;
      joyBDown = true;
      _unity.StepUpdate(0.02f);
      Assert.That(panel.IsOpen, Is.False);
    }
    finally
    {
      _hookEventSystem = null;
      if (esGo != null) UnityEngine.Object.DestroyImmediate(esGo);
    }
  }

  private static EventSystem? _hookEventSystem;
  private static GameObject? _capturedSelectedGo;
  private static bool ReturnHookEventSystem(ref EventSystem? __result) { __result = _hookEventSystem; return false; }
  private static bool ReturnNullGameObject(ref GameObject? __result) { __result = null; return false; }
  private static bool CaptureSelectedGameObject(GameObject selected) { _capturedSelectedGo = selected; return false; }
}
