using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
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
public class SwivelUIPanelComponentIntegrationTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    typeof(Zolantris.ModUtils.SingletonBehaviour<SwivelUIPanelComponent>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
    SwivelComponent.Instances.Clear();
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.swivelpanel.{Guid.NewGuid():N}");
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(SkipMethod)));
    }
    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor), new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(SkipMethod)));
    }
    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.Instance));
    if (guiManagerGetInstance != null)
    {
      _harmony.Patch(guiManagerGetInstance, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(ReturnNullGuiManager)));
    }
    PatchSetterIfExists(typeof(Canvas), nameof(Canvas.renderMode));
    PatchSetterIfExists(typeof(Canvas), nameof(Canvas.sortingOrder));
    PatchSetterIfExists(typeof(Canvas), nameof(Canvas.overrideSorting));
    PatchSetterIfExists(typeof(Canvas), nameof(Canvas.scaleFactor));
    PatchSetterIfExists(typeof(Canvas), nameof(Canvas.referencePixelsPerUnit));
    PatchGetterBool(typeof(Canvas), nameof(Canvas.isRootCanvas), nameof(ReturnTrue));
    PatchMethodIfExists(typeof(CanvasScaler), "OnEnable");
    PatchMethodIfExists(typeof(CanvasScaler), "OnDisable");
    PatchMethodIfExists(typeof(CanvasScaler), "Handle");
    PatchMethodIfExists(typeof(RectMask2D), "OnEnable");
    PatchMethodIfExists(typeof(RectMask2D), "OnDisable");
    PatchMethodIfExists(typeof(UnityEngine.EventSystems.BaseRaycaster), "OnEnable");
    PatchMethodIfExists(typeof(UnityEngine.EventSystems.BaseRaycaster), "OnDisable");
    PatchMethodIfExists(typeof(Slider), "UpdateVisuals");
    PatchSetterIfExists(typeof(CanvasRenderer), nameof(CanvasRenderer.cullTransparentMesh));
    PatchMethodIfExists(typeof(CanvasRenderer), nameof(CanvasRenderer.Clear));
    PatchMethodIfExists(typeof(CanvasRenderer), nameof(CanvasRenderer.SetColor));
    PatchMethodIfExists(typeof(CanvasRenderer), nameof(CanvasRenderer.SetAlpha));
    PatchMethodIfExists(typeof(Graphic), "OnEnable");
    PatchMethodIfExists(typeof(Graphic), "OnDisable");
    PatchMethodIfExists(typeof(Graphic), "SetAllDirty");
    PatchMethodIfExists(typeof(Graphic), "SetLayoutDirty");
    PatchMethodIfExists(typeof(Graphic), "SetVerticesDirty");
    PatchMethodIfExists(typeof(Graphic), "SetMaterialDirty");
    PatchMethodIfExists(typeof(MaskableGraphic), "OnEnable");
    PatchMethodIfExists(typeof(MaskableGraphic), "OnDisable");
    PatchMethodIfExists(typeof(Image), "OnEnable");
    PatchMethodIfExists(typeof(Image), "OnDisable");
    PatchMethodIfExists(typeof(Text), "OnEnable");
    PatchMethodIfExists(typeof(Text), "OnDisable");
    PatchMethodIfExists(typeof(LayoutGroup), "OnEnable");
    PatchMethodIfExists(typeof(LayoutGroup), "OnDisable");
    PatchMethodIfExists(typeof(LayoutGroup), "SetDirty");
    PatchMethodIfExists(typeof(LayoutElement), "OnEnable");
    PatchMethodIfExists(typeof(LayoutElement), "OnDisable");
    PatchMethodIfExists(typeof(LayoutElement), "SetDirty");
    PatchMethodIfExists(typeof(ContentSizeFitter), "OnEnable");
    PatchMethodIfExists(typeof(ContentSizeFitter), "OnDisable");
    PatchMethodIfExists(typeof(ContentSizeFitter), "SetDirty");
    PatchMethodIfExists(typeof(ScrollRect), "OnEnable");
    PatchMethodIfExists(typeof(ScrollRect), "OnDisable");
    PatchMethodIfExists(typeof(Selectable), "OnEnable");
    PatchMethodIfExists(typeof(Selectable), "OnDisable");
    PatchMethodIfExists(typeof(Slider), "OnEnable");
    PatchMethodIfExists(typeof(Slider), "OnDisable");
    var dogEar = AccessTools.Method(typeof(PanelResizeHandle), "GetOrCreateDogEarSprite");
    if (dogEar != null)
    {
      _harmony.Patch(dogEar, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(ReturnNullSprite)));
    }
  }

  private static bool ReturnNullSprite(ref Sprite? __result)
  {
    __result = null;
    return false;
  }

  private static bool ReturnTrue(ref bool __result)
  {
    __result = true;
    return false;
  }

  private void PatchGetterBool(Type type, string propertyName, string prefixName)
  {
    var getter = AccessTools.PropertyGetter(type, propertyName);
    if (getter != null)
    {
      _harmony.Patch(getter, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), prefixName));
    }
  }

  private void PatchMethodIfExists(Type type, string methodName)
  {
    var method = AccessTools.DeclaredMethod(type, methodName);
    if (method != null)
    {
      _harmony.Patch(method, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(SkipMethod)));
    }
  }

  private void PatchSetterIfExists(Type type, string propertyName)
  {
    var setter = AccessTools.PropertySetter(type, propertyName);
    if (setter != null)
    {
      _harmony.Patch(setter, prefix: new HarmonyMethod(typeof(SwivelUIPanelComponentIntegrationTests), nameof(SkipMethod)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    typeof(Zolantris.ModUtils.SingletonBehaviour<SwivelUIPanelComponent>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
    _harmony.UnpatchAll(_harmony.Id);
    SwivelComponent.Instances.Clear();
    _rbModule.Reset();
    _unity.Dispose();
  }

  private static bool SkipMethod() => false;
  private static bool ReturnNullGuiManager(ref Jotunn.Managers.GUIManager? __result)
  {
    __result = null;
    return false;
  }

  private SwivelComponent CreateSwivel()
  {
    var root = new GameObject("SwivelTarget");
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);
    return root.AddComponent<SwivelComponent>();
  }

  private SwivelUIPanelComponentIntegration CreatePanel(
    out List<(SwivelComponent swivel, SwivelCustomConfig config)> savedConfigs)
  {
    var commits = new List<(SwivelComponent, SwivelCustomConfig)>();
    savedConfigs = commits;

    var host = new GameObject("SwivelPanelHost");
    var panel = host.AddComponent<SwivelUIPanelComponentIntegration>();
    panel.IsGamepadActiveProvider = () => false;
    panel.GetJoyButtonDownProvider = _ => false;
    panel.IsConsoleVisibleProvider = () => false;
    panel.GetKeyDownProvider = _ => false;
    panel.BlockInputProvider = _ => { };
    panel.IsSwivelValidProvider = _ => true;
    panel.CommitSwivelConfigProvider = (swivel, config) => commits.Add((swivel, config));
    panel.WoodpanelFactoryProvider = parent =>
    {
      var go = new GameObject("TestWoodPanel", typeof(RectTransform), typeof(Image));
      go.transform.SetParent(parent, false);
      ((RectTransform)go.transform).sizeDelta = new Vector2(SwivelPanelState.DefaultPanelWidth, SwivelPanelState.DefaultPanelHeight);
      return go;
    };
    return panel;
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

  private static bool HasButtonByText(Transform root, string label)
  {
    return root.GetComponentsInChildren<Button>(true)
      .Any(btn =>
      {
        var txt = btn.GetComponentInChildren<Text>(true);
        return txt != null && string.Equals(txt.text, label, StringComparison.Ordinal);
      });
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

  [Test]
  public void ConfigTab_FullPositionRotationTriggerAndLoopControls_CommitExpectedConfig()
  {
    var swivel = CreateSwivel();
    swivel.SetMode(SwivelMode.Rotate);
    swivel.SetHingeAxes(HingeAxis.Y);
    swivel.SetMaxEuler(new Vector3(0f, 180f, 0f));

    var panel = CreatePanel(out var savedConfigs);
    panel.BindUnified(swivel);

    Assert.That(panel.IsOpen, Is.True);
    var panelRoot = panel.CanvasRoot!.transform;

    // 0. Swivel Name input updates config and commits cleanly on Save.
    var nameInput = panelRoot.GetComponentsInChildren<InputField>(true)
      .First(input => string.Equals(input.gameObject.name, "SwivelNameInput", StringComparison.Ordinal));
    nameInput.onValueChanged.Invoke("  Portside Ramp  ");

    // 1. Activation Trigger: toggle to Vehicle Station -> Dock Condition buttons appear.
    Assert.That(HasButtonByText(panelRoot, "Docked = Target (Exit = Start)"), Is.False);
    FindButtonByText(panelRoot, "Vehicle Station").onClick.Invoke();
    Assert.That(HasButtonByText(panelRoot, "Docked = Target (Exit = Start)"), Is.True);
    Assert.That(HasButtonByText(panelRoot, "Docked = Start (Exit = Target)"), Is.True);
    FindButtonByText(panelRoot, "Docked = Start (Exit = Target)").onClick.Invoke();

    // 2. Loop Settings: Off / Infinite / Max Loops mutual exclusivity.
    Assert.That(FindSliderByName(panelRoot, "Max Loops"), Is.Null);
    Assert.That(HasButtonByText(panelRoot, "Instant"), Is.False);

    // Select Infinite -> Turnaround buttons appear, Max Loops slider remains hidden!
    FindButtonByText(panelRoot, "Infinite").onClick.Invoke();
    Assert.That(FindSliderByName(panelRoot, "Max Loops"), Is.Null);
    Assert.That(HasButtonByText(panelRoot, "Instant"), Is.True);
    Assert.That(HasButtonByText(panelRoot, "Delayed"), Is.True);
    Assert.That(FindSliderByName(panelRoot, "Loop Delay"), Is.Null);

    // Select Max Loops -> Max Loops slider appears!
    FindButtonByText(panelRoot, "Max Loops").onClick.Invoke();
    var maxLoopsSlider = FindSliderByName(panelRoot, "Max Loops");
    Assert.That(maxLoopsSlider, Is.Not.Null);
    maxLoopsSlider!.onValueChanged.Invoke(5f);

    // Select Delayed -> Loop Delay slider appears; Instant hides it again.
    FindButtonByText(panelRoot, "Delayed").onClick.Invoke();
    var delaySlider = FindSliderByName(panelRoot, "Loop Delay");
    Assert.That(delaySlider, Is.Not.Null);
    delaySlider!.onValueChanged.Invoke(3.5f);

    // 3. Position Settings: collapsed by default, expand to edit Start Position X/Y/Z sliders + Reset Start Pos button.
    Assert.That(FindSliderByName(panelRoot, "Start X Position"), Is.Null);
    panelRoot.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
    FindSliderByName(panelRoot, "Start X Position")!.onValueChanged.Invoke(2.5f);
    FindSliderByName(panelRoot, "Start Y Position")!.onValueChanged.Invoke(-1.5f);
    FindSliderByName(panelRoot, "Start Z Position")!.onValueChanged.Invoke(4f);

    // 4. Rotation Settings: collapsed by default, expand to edit Start Rotation X/Y/Z sliders + Max Y Angle slider.
    Assert.That(FindSliderByName(panelRoot, "Start X Rotation"), Is.Null);
    panelRoot.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();
    FindSliderByName(panelRoot, "Start X Rotation")!.onValueChanged.Invoke(15f);
    FindSliderByName(panelRoot, "Start Y Rotation")!.onValueChanged.Invoke(90f);
    FindSliderByName(panelRoot, "Start Z Rotation")!.onValueChanged.Invoke(-30f);
    FindSliderByName(panelRoot, "Max Y Angle")!.onValueChanged.Invoke(270f);

    // 5. Save Config and verify committed values.
    FindButtonByText(panelRoot, "Save Config").onClick.Invoke();
    Assert.That(savedConfigs.Count, Is.EqualTo(1));

    var committed = savedConfigs[0].config;
    Assert.Multiple(() =>
    {
      Assert.That(committed.SwivelName, Is.EqualTo("Portside Ramp"));
      Assert.That(swivel.SwivelName, Is.EqualTo("Portside Ramp"));
      Assert.That(committed.Mode, Is.EqualTo(SwivelMode.Rotate));
      Assert.That(committed.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
      Assert.That(committed.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
      Assert.That(committed.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
      Assert.That(committed.MaxLoops, Is.EqualTo(5));
      Assert.That(committed.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
      Assert.That(committed.LoopDelaySeconds, Is.EqualTo(3.5f));
      Assert.That(committed.StartPosition, Is.EqualTo(new Vector3(2.5f, -1.5f, 4f)));
      Assert.That(committed.StartEuler, Is.EqualTo(new Vector3(15f, 90f, -30f)));
      Assert.That(committed.MaxEuler.y, Is.EqualTo(270f));
      Assert.That(panel.State.HasUnsavedConfigChanges, Is.False);
      Assert.That(panel.State.StatusIsError, Is.False);
      Assert.That(panel.State.StatusMessage, Does.StartWith("Saved"));
    });

    // 6. Reset Start Pos & Reset Start Rot buttons zero out the configured start pose.
    FindButtonByText(panelRoot, "Reset Start Pos").onClick.Invoke();
    FindButtonByText(panelRoot, "Reset Start Rot").onClick.Invoke();
    FindButtonByText(panelRoot, "Save Config").onClick.Invoke();

    Assert.Multiple(() =>
    {
      Assert.That(savedConfigs[1].config.StartPosition, Is.EqualTo(Vector3.zero));
      Assert.That(savedConfigs[1].config.StartEuler, Is.EqualTo(Vector3.zero));
    });

    // 7. Switching to Move mode shows Target Offset sliders alongside Start Position and Start Rotation.
    FindButtonByText(panelRoot, "Move").onClick.Invoke();
    Assert.That(FindSliderByName(panelRoot, "Start X Position"), Is.Not.Null);
    Assert.That(FindSliderByName(panelRoot, "Target X Offset"), Is.Not.Null);
    Assert.That(FindSliderByName(panelRoot, "Start Y Rotation"), Is.Not.Null);

    // 8. Switching to Instant hides Loop Delay slider; switching to Off hides Turnaround buttons.
    FindButtonByText(panelRoot, "Instant").onClick.Invoke();
    Assert.That(FindSliderByName(panelRoot, "Loop Delay"), Is.Null);
    FindButtonByText(panelRoot, "Off").onClick.Invoke();
    Assert.That(HasButtonByText(panelRoot, "Instant"), Is.False);

    panel.HideUnified();
    Assert.That(panel.IsOpen, Is.False);
  }

  private MechanismSwitch CreateMechanismSwitch(
    Vector3 position,
    MechanismAction action,
    int targetSwivelId = 0,
    SwivelComponent? targetSwivel = null)
  {
    var go = new GameObject("MechanismSwitchTest");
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

  [Test]
  public void ConnectionTab_Tabs_Modes_Errors_Toggle_And_Lifecycle_WorkEndToEnd()
  {
    var swivel1 = CreateSwivel();
    swivel1.SwivelPersistentId = 101;
    swivel1.SwivelName = "Bow Drawbridge";
    swivel1.transform.position = new Vector3(3f, 0f, 0f);
    swivel1.SetMode(SwivelMode.Rotate);
    swivel1.SetHingeAxes(HingeAxis.Y);

    var swivel2 = CreateSwivel();
    swivel2.SwivelPersistentId = 202;
    swivel2.SwivelName = "Stern Lift";
    swivel2.transform.position = new Vector3(8f, 0f, 0f);
    swivel2.SetMode(SwivelMode.TargetWind);

    var mech = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, 101, swivel1);
    var savedConnections = new List<MechanismSwitchCustomConfig>();
    var blockedStates = new List<bool>();
    var escapeDown = false;

    var panel = CreatePanel(out var savedConfigs);
    panel.NearbySwivelsProvider = _ => new List<SwivelComponent> { swivel1, swivel2 };
    panel.SwivelResolverProvider = id => id == 101 ? swivel1 : (id == 202 ? swivel2 : null);
    panel.IsMechanismValidProvider = _ => true;
    panel.CommitConnectionProvider = (_, cfg) => savedConnections.Add(cfg);
    panel.BlockInputProvider = blocked => blockedStates.Add(blocked);
    panel.GetKeyDownProvider = key => key == KeyCode.Escape && escapeDown;

    // 1. Open Connection tab via mechanism switch.
    panel.BindUnified(mech, SwivelPanelTab.Connection);
    Assert.That(panel.IsOpen, Is.True);
    var root = panel.CanvasRoot!.transform;

    // Verify panel title uses "Mechanism Toggle Controls" and legacy "Edit Swivel" mode is not offered.
    var headerTexts = root.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(headerTexts, Has.Member("Mechanism Toggle Controls"));
    Assert.That(HasButtonByText(root, "Edit Swivel"), Is.False);
    Assert.That(HasButtonByText(root, "[SELECTED] Activate Swivel"), Is.True);

    // Connect swivel2 as well (multi-select), switch trigger mode to Custom States, cycle per-swivel mode,
    // verify Config tab Editing Swivel bar, then Clear All and save connection.
    FindButtonByText(root, "Sync All").onClick.Invoke();
    FindButtonByText(root, "Toggle Each").onClick.Invoke();
    FindButtonByText(root, "Custom States").onClick.Invoke();
    FindButtonByText(root, "Connect").onClick.Invoke();
    Assert.That(panel.State.HasUnsavedConnectionChanges, Is.True);

    // Cycle swivel 202's target mode from Start -> End to End -> Start (re-query after row rebuild)
    var targetModeBtn = root.GetComponentsInChildren<Button>(true)
      .First(b => b.gameObject.name == "TargetModeButton_202");
    targetModeBtn.onClick.Invoke();
    var rebuiltModeBtn = root.GetComponentsInChildren<Button>(true)
      .First(b => b.gameObject.name == "TargetModeButton_202");
    Assert.That(rebuiltModeBtn.GetComponentInChildren<Text>(true)!.text, Is.EqualTo("End -> Start"));

    FindButtonByText(root, "Save Connection").onClick.Invoke();
    Assert.Multiple(() =>
    {
      Assert.That(savedConnections.Count, Is.EqualTo(1));
      Assert.That(savedConnections[0].SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
      Assert.That(savedConnections[0].SwivelTargets, Has.Count.EqualTo(2));
      Assert.That(savedConnections[0].SwivelTargets[1].TargetMode, Is.EqualTo(MechanismSwivelTargetMode.EndToStart));
      Assert.That(panel.State.HasUnsavedConnectionChanges, Is.False);
    });

    // Switch to SwivelConfig tab with 2 connected swivels -> Editing Swivel selector bar allows switching target.
    Assert.That(HasButtonByText(root, "Swivel Config"), Is.True);
    FindButtonByText(root, "Swivel Config").onClick.Invoke();
    Assert.That(panel.State.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));
    root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "EditSwivelButton_101").onClick.Invoke();
    Assert.That(panel.CurrentSwivel, Is.SameAs(swivel1));

    // Switch back to Connection tab, Clear All, and save connection.
    FindButtonByText(root, "Connection").onClick.Invoke();
    FindButtonByText(root, "Clear All").onClick.Invoke();
    FindButtonByText(root, "Save Connection").onClick.Invoke();
    Assert.That(savedConnections.Count, Is.EqualTo(2));
    Assert.That(savedConnections[1].TargetSwivelId, Is.EqualTo(0));
    Assert.That(savedConnections[1].SwivelTargets, Is.Empty);

    // Switch to SwivelConfig tab with no swivel selected -> shows unavailable card.
    Assert.That(HasButtonByText(root, "Swivel Config"), Is.True);
    FindButtonByText(root, "Swivel Config").onClick.Invoke();
    Assert.That(panel.State.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));

    // Switch back to Connection tab, switch action to non-swivel mode (Open Vehicle GUI).
    FindButtonByText(root, "Connection").onClick.Invoke();
    FindButtonByText(root, "Open Vehicle GUI").onClick.Invoke();
    // SwivelConfig tab is hidden for non-swivel modes.
    Assert.That(HasButtonByText(root, "Swivel Config"), Is.False);
    FindButtonByText(root, "Save Connection").onClick.Invoke();
    Assert.That(savedConnections[2].SelectedAction, Is.EqualTo(MechanismAction.CommandsHud));

    // Opening a non-swivel mechanism with SwivelPanelTab.Config falls back to Connection tab.
    var noneMech = CreateMechanismSwitch(Vector3.zero, MechanismAction.None, 0, null);
    panel.BindUnified(noneMech, SwivelPanelTab.Config);
    Assert.That(panel.State.ActiveTab, Is.EqualTo(SwivelPanelTab.Connection));
    Assert.That(HasButtonByText(root, "Swivel Config"), Is.False);

    // Error toast when mechanism becomes invalid.
    panel.IsMechanismValidProvider = _ => false;
    FindButtonByText(root, "Save Connection").onClick.Invoke();
    Assert.That(panel.State.StatusIsError, Is.True);

    // Open directly to swivel via BindTo + expand Rotation Settings + HingeAxes toggle + TargetWind + RotateAndMove + None + slider +/- buttons.
    panel.BindTo(swivel1);
    // Verify Save Config is in the fixed StatusBar footer (not inside the scroll content).
    var footerSaveBtn = root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "FooterSaveButton");
    Assert.That(footerSaveBtn.transform.parent.name, Is.EqualTo("StatusBar"));
    Assert.That(footerSaveBtn.gameObject.activeSelf, Is.True);

    root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();
    FindButtonByText(root, "X: OFF").onClick.Invoke();
    Assert.That(HasButtonByText(root, "X: ON"), Is.True);

    // Click + and - buttons on slider row.
    FindButtonByText(root, "+").onClick.Invoke();
    FindButtonByText(root, "-").onClick.Invoke();

    // Switch to Rotate & Move mode and verify both Position and Rotation controls appear when expanded.
    root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
    FindButtonByText(root, "Rotate & Move").onClick.Invoke();
    Assert.That(FindSliderByName(root, "Target X Offset"), Is.Not.Null);
    Assert.That(FindSliderByName(root, "Max X Angle"), Is.Not.Null);

    // Switch to TargetWind and None modes.
    FindButtonByText(root, "Target Wind").onClick.Invoke();
    Assert.That(FindSliderByName(root, "Max Y Angle"), Is.Not.Null);
    Assert.That(FindSliderByName(root, "Max X Angle"), Is.Null);
    FindButtonByText(root, "None").onClick.Invoke();
    Assert.That(FindSliderByName(root, "Start X Position"), Is.Null);

    // SyncUIFromPartialConfig skips when unsaved changes exist, applies when saved.
    panel.SyncUIFromPartialConfig(new SwivelCustomConfig { Mode = SwivelMode.Move });
    Assert.That(panel.State.HasUnsavedConfigChanges, Is.True);

    // Invalid swivel triggers error toast on Save Config.
    panel.IsSwivelValidProvider = _ => false;
    FindButtonByText(root, "Save Config").onClick.Invoke();
    Assert.That(panel.State.StatusIsError, Is.True);

    // Valid save clears unsaved flag, then SyncUIFromPartialConfig updates UI.
    panel.IsSwivelValidProvider = _ => true;
    FindButtonByText(root, "Save Config").onClick.Invoke();
    Assert.That(savedConfigs.Count, Is.EqualTo(1));
    panel.SyncUIFromPartialConfig(new SwivelCustomConfig { Mode = SwivelMode.Rotate, HingeAxes = HingeAxis.Z });

    // BindUnified with isToggle closes when already open on same target/tab.
    panel.BindUnified(swivel1, isToggle: true);
    Assert.That(panel.IsOpen, Is.False);

    // BindTo(null) hides cleanly.
    panel.BindTo(null!);
    Assert.That(panel.IsOpen, Is.False);

    // Open Connection tab without mechanism -> info card.
    panel.BindUnified(null, SwivelPanelTab.Connection);
    Assert.That(panel.IsOpen, Is.True);

    // Escape key on a subsequent frame closes the panel via Update().
    _unity.Registry.FrameCount += 2;
    escapeDown = true;
    _unity.StepUpdate(0.02f);
    Assert.That(panel.IsOpen, Is.False);

    // OnDisable and Destroy clean up input block and canvas root.
    panel.OnDisable();
    UnityEngine.Object.DestroyImmediate(panel.gameObject);
    Assert.That(panel.CanvasRoot, Is.Null);
  }

  [Test]
  public void ConfigTab_SaveConfig_PersistsStartRotationAndStartPositionThroughZdoRoundTripInRotateAndMoveModes()
  {
    var zdoManInstanceField =
      typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
      ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    var zdoManSessionIdField = typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    var zdoManClientChangeQueueField = typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    var zdoManObjectsByIdField = typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    var zdoPositionField = typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    var znetInstanceField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    var znetIsServerField = typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    var prevZdoMan = zdoManInstanceField.GetValue(null);
    var prevZNet = znetInstanceField.GetValue(null);
    var prevIsServer = znetIsServerField.IsStatic ? znetIsServerField.GetValue(null) : null;
    ZDO? zdo = null;
    try
    {
      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      znetInstanceField.SetValue(null, znet);
      znetIsServerField.SetValue(znetIsServerField.IsStatic ? null : znet, true);

      var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      zdoManSessionIdField.SetValue(zdoMan, 777L);
      zdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
      zdoManObjectsByIdField.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
      zdoManInstanceField.SetValue(null, zdoMan);

      zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      zdo.m_uid = new ZDOID(777L, 42u);
      zdoPositionField.SetValue(zdo, Vector3.zero);
      zdo.SetOwner(777L);

      var swivel = CreateSwivel();
      swivel.Mode = SwivelMode.Rotate;
      var panel = CreatePanel(out var savedConfigs);
      SwivelCustomConfig? lastReloaded = null;
      panel.CommitSwivelConfigProvider = (target, committed) =>
      {
        savedConfigs.Add((target, committed));
        // Mirror PrefabConfigSync.CommitConfigChange: write to ZDO, reload from ZDO, apply to component.
        committed.Save(zdo, committed, null);
        lastReloaded = committed.Load(zdo, target, null);
        lastReloaded.ApplyTo(target);
      };

      panel.BindUnified(swivel);
      var root = panel.panelRoot!.transform;

      // Expand Position and Rotation settings (collapsed by default).
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();

      // 1. Rotate mode: edit Start Rotation and Start Position and save.
      FindSliderByName(root, "Start X Rotation")!.onValueChanged.Invoke(25f);
      FindSliderByName(root, "Start Y Rotation")!.onValueChanged.Invoke(-45f);
      FindSliderByName(root, "Start Z Rotation")!.onValueChanged.Invoke(60f);
      FindSliderByName(root, "Start X Position")!.onValueChanged.Invoke(1.5f);
      FindSliderByName(root, "Start Y Position")!.onValueChanged.Invoke(-2f);
      FindSliderByName(root, "Start Z Position")!.onValueChanged.Invoke(3.5f);

      FindButtonByText(root, "Save Config").onClick.Invoke();
      // Simulate RPC_Load callback arriving right after SaveUnifiedConfig marks config saved.
      panel.SyncUIFromPartialConfig(lastReloaded!);

      var expectedRot1 = new Vector3(25f, -45f, 60f);
      var expectedPos1 = new Vector3(1.5f, -2f, 3.5f);
      Assert.Multiple(() =>
      {
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartEuler, Vector3.zero), Is.EqualTo(expectedRot1));
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartPosition, Vector3.zero), Is.EqualTo(expectedPos1));
        Assert.That(swivel.StartEuler, Is.EqualTo(expectedRot1));
        Assert.That(swivel.StartPosition, Is.EqualTo(expectedPos1));
        Assert.That(FindSliderByName(root, "Start X Rotation")!.value, Is.EqualTo(25f));
        Assert.That(FindSliderByName(root, "Start Y Rotation")!.value, Is.EqualTo(-45f));
        Assert.That(FindSliderByName(root, "Start Z Rotation")!.value, Is.EqualTo(60f));
        Assert.That(FindSliderByName(root, "Start X Position")!.value, Is.EqualTo(1.5f));
        Assert.That(FindSliderByName(root, "Start Y Position")!.value, Is.EqualTo(-2f));
        Assert.That(FindSliderByName(root, "Start Z Position")!.value, Is.EqualTo(3.5f));
      });

      // 2. Switch to Move mode, edit Start Position & Start Rotation, save, and verify persistence across close + reopen.
      FindButtonByText(root, "Move").onClick.Invoke();
      FindSliderByName(root, "Start X Position")!.onValueChanged.Invoke(-4f);
      FindSliderByName(root, "Start Y Position")!.onValueChanged.Invoke(2.5f);
      FindSliderByName(root, "Start Z Position")!.onValueChanged.Invoke(-1.5f);
      FindSliderByName(root, "Start X Rotation")!.onValueChanged.Invoke(10f);
      FindSliderByName(root, "Start Y Rotation")!.onValueChanged.Invoke(90f);
      FindSliderByName(root, "Start Z Rotation")!.onValueChanged.Invoke(-30f);

      FindButtonByText(root, "Save Config").onClick.Invoke();
      panel.SyncUIFromPartialConfig(lastReloaded!);

      panel.HideUnified();
      panel.BindTo(swivel);
      // Reopening resets Position and Rotation settings to collapsed; expand to inspect slider values.
      Assert.That(FindSliderByName(root, "Start X Position"), Is.Null);
      Assert.That(FindSliderByName(root, "Start X Rotation"), Is.Null);
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();

      var expectedPos2 = new Vector3(-4f, 2.5f, -1.5f);
      var expectedRot2 = new Vector3(10f, 90f, -30f);
      Assert.Multiple(() =>
      {
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartPosition, Vector3.zero), Is.EqualTo(expectedPos2));
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartEuler, Vector3.zero), Is.EqualTo(expectedRot2));
        Assert.That(swivel.Mode, Is.EqualTo(SwivelMode.Move));
        Assert.That(swivel.StartPosition, Is.EqualTo(expectedPos2));
        Assert.That(swivel.StartEuler, Is.EqualTo(expectedRot2));
        Assert.That(FindSliderByName(root, "Start X Position")!.value, Is.EqualTo(-4f));
        Assert.That(FindSliderByName(root, "Start Y Position")!.value, Is.EqualTo(2.5f));
        Assert.That(FindSliderByName(root, "Start Z Position")!.value, Is.EqualTo(-1.5f));
        Assert.That(FindSliderByName(root, "Start X Rotation")!.value, Is.EqualTo(10f));
        Assert.That(FindSliderByName(root, "Start Y Rotation")!.value, Is.EqualTo(90f));
        Assert.That(FindSliderByName(root, "Start Z Rotation")!.value, Is.EqualTo(-30f));
      });

      // 3. Verify BindTo(SwivelComponentBridge) reloads the target bridge's ZDO config before opening.
      var bridgeRoot = new GameObject("BridgeTarget");
      var bridgeAnim = new GameObject(SwivelComponent.AnimatedContainerName);
      bridgeAnim.transform.SetParent(bridgeRoot.transform, false);
      var bridgePieces = new GameObject("piece_container");
      bridgePieces.transform.SetParent(bridgeAnim.transform, false);

      var bridgeNv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
      _unity.Registry.RegisterComponent(bridgeRoot, bridgeNv);
      typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(bridgeNv, zdo);

      var bridge = (SwivelComponentBridge)RuntimeHelpers.GetUninitializedObject(typeof(SwivelComponentBridge));
      _unity.Registry.RegisterComponent(bridgeRoot, bridge);
      bridge.m_nview = bridgeNv;
      bridge.animatedTransform = bridgeAnim.transform;
      bridge.piecesContainer = bridgePieces.transform;

      var bridgeSync = (SwivelConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(SwivelConfigSync));
      _unity.Registry.RegisterComponent(bridgeRoot, bridgeSync);
      bridgeSync.controller = bridge;
      bridgeSync.m_nview = bridgeNv;
      bridge.prefabConfigSync = bridgeSync;
      typeof(SwivelComponentBridge).GetField("_hasInitPrefabSync", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(bridge, true);

      panel.HideUnified();
      panel.BindTo(bridge);
      // Reopening resets Position and Rotation settings to collapsed; expand to inspect slider values.
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "TogglePositionSettingsButton").onClick.Invoke();
      root.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "ToggleRotationSettingsButton").onClick.Invoke();
      Assert.Multiple(() =>
      {
        Assert.That(panel.CurrentSwivel, Is.SameAs(bridge));
        Assert.That(bridge.StartPosition, Is.EqualTo(expectedPos2));
        Assert.That(bridge.StartEuler, Is.EqualTo(expectedRot2));
        Assert.That(FindSliderByName(root, "Start X Position")!.value, Is.EqualTo(-4f));
        Assert.That(FindSliderByName(root, "Start Y Rotation")!.value, Is.EqualTo(90f));
      });
    }
    finally
    {
      if (zdo != null)
      {
        ZDOExtraData.Release(zdo, zdo.m_uid);
      }
      zdoManInstanceField.SetValue(null, prevZdoMan);
      znetInstanceField.SetValue(null, prevZNet);
      if (znetIsServerField.IsStatic && prevIsServer != null)
      {
        znetIsServerField.SetValue(null, prevIsServer);
      }
    }
  }

  [Test]
  public void SwivelModeButtons_WrapAndUseSmallerBestFitText()
  {
    var panel = CreatePanel(out _);
    var swivel = CreateSwivel();
    panel.BindTo(swivel);

    var root = panel.CanvasRoot!.transform;

    var modeCard = root.GetComponentsInChildren<Transform>(true)
      .First(t => t.name == "SwivelModeCard");
    var expectedModes = global::ValheimVehicles.SharedScripts.Helpers.EnumDisplay.GetSwivelModeNames();
    var modeButtons = modeCard.GetComponentsInChildren<Button>(true)
      .Where(b => b.GetComponentInChildren<Text>(true) is Text t && expectedModes.Contains(t.text))
      .ToList();

    Assert.That(modeButtons.Count, Is.EqualTo(expectedModes.Length));
    var modeRowLe = modeButtons[0].transform.parent.GetComponent<LayoutElement>();
    Assert.That(modeRowLe.minHeight, Is.EqualTo(54f));
    Assert.That(modeRowLe.preferredHeight, Is.EqualTo(54f));

    foreach (var btn in modeButtons)
    {
      var btnLe = btn.GetComponent<LayoutElement>();
      var txt = btn.GetComponentInChildren<Text>(true);
      Assert.Multiple(() =>
      {
        Assert.That(btnLe.minHeight, Is.EqualTo(50f));
        Assert.That(btnLe.preferredHeight, Is.EqualTo(50f));
        Assert.That(txt.fontSize, Is.EqualTo(15));
        Assert.That(txt.resizeTextForBestFit, Is.True);
        Assert.That(txt.resizeTextMinSize, Is.EqualTo(11));
        Assert.That(txt.resizeTextMaxSize, Is.EqualTo(15));
        Assert.That(txt.horizontalOverflow, Is.EqualTo(HorizontalWrapMode.Wrap));
        Assert.That(txt.verticalOverflow, Is.EqualTo(VerticalWrapMode.Truncate));
      });
    }
  }

  [Test]
  public void BindUnified_LegacySwivelEditMode_NormalizesToActivateSwivelAndHidesEditOption()
  {
    var swivel = CreateSwivel();
    swivel.SwivelPersistentId = 303;
    var mech = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelEditMode, 303, swivel);
    var savedConnections = new List<MechanismSwitchCustomConfig>();

    var panel = CreatePanel(out _);
    panel.NearbySwivelsProvider = _ => new List<SwivelComponent> { swivel };
    panel.SwivelResolverProvider = id => id == 303 ? swivel : null;
    panel.IsMechanismValidProvider = _ => true;
    panel.CommitConnectionProvider = (_, cfg) => savedConnections.Add(cfg);

    panel.BindUnified(mech, SwivelPanelTab.Connection);
    var root = panel.CanvasRoot!.transform;

    Assert.Multiple(() =>
    {
      Assert.That(HasButtonByText(root, "Edit Swivel"), Is.False);
      Assert.That(HasButtonByText(root, "[SELECTED] Activate Swivel"), Is.True);
    });

    FindButtonByText(root, "Save Connection").onClick.Invoke();
    Assert.That(savedConnections, Has.Count.EqualTo(1));
    Assert.That(savedConnections[0].SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
  }
}
