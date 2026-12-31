using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.SharedScripts.UI;
using ZdoWatcher;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class MechanismSelectorPanelTests
{
  private sealed class BaseRootMechanismSelectorPanel : MechanismSelectorPanel
  {
    public void InvokeBaseOnPanelSave() => OnPanelSave();
  }

  private sealed class TestableMechanismSelectorPanel : MechanismSelectorPanel
  {
    public int CreateUIRootCallCount { get; private set; }
    public int SaveCallCount { get; private set; }

    public override GameObject CreateUIRoot()
    {
      CreateUIRootCallCount++;
      var root = new GameObject("MechanismPanelRoot", typeof(RectTransform));
      return root;
    }

    protected override void OnPanelSave()
    {
      SaveCallCount++;
    }
  }

  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo SaveStatusField =
    typeof(MechanismSelectorPanel).GetField("_saveStatus", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private object? _prevZdoWatchInstance;

  private static Localization? _fakeLocalization;
  private static ZdoWatchController? _fakeZdoWatch;
  private static readonly Dictionary<int, ZNetView> ResolvedNetViews = new();

  [SetUp]
  public void SetUp()
  {
    _prevZdoWatchInstance = ZdoWatchInstanceField.GetValue(null);
    _fakeZdoWatch = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    ZdoWatchInstanceField.SetValue(null, _fakeZdoWatch);
    ResolvedNetViews.Clear();

    _fakeLocalization = (Localization)RuntimeHelpers.GetUninitializedObject(typeof(Localization));
    SwivelComponent.Instances.Clear();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    ClearSingletonInstance();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.mechanismpanel.{Guid.NewGuid():N}");
    PatchUiAndValheimDependencies();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ZdoWatchInstanceField.SetValue(null, _prevZdoWatchInstance);
    ResolvedNetViews.Clear();
    _fakeLocalization = null;
    _fakeZdoWatch = null;
    SwivelComponent.Instances.Clear();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
    ClearSingletonInstance();
    _unity.Dispose();
  }

  private static void ClearSingletonInstance()
  {
    typeof(Zolantris.ModUtils.SingletonBehaviour<MechanismSelectorPanel>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
  }

  private void PatchUiAndValheimDependencies()
  {
    void SkipMethod(Type type, string methodName, Type[]? paramTypes = null)
    {
      var method = paramTypes != null
        ? AccessTools.Method(type, methodName, paramTypes)
        : AccessTools.DeclaredMethod(type, methodName);
      if (method != null)
      {
        _harmony.Patch(method, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(SkipPrefix)));
      }
    }

    void SkipSetter(Type type, string propName)
    {
      var setter = AccessTools.PropertySetter(type, propName);
      if (setter != null)
      {
        _harmony.Patch(setter, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(SkipPrefix)));
      }
    }

    SkipSetter(typeof(RectTransform), "sendChildDimensionsChange");
    SkipMethod(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });

    var defaultFontAsset = AccessTools.PropertyGetter(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset));
    if (defaultFontAsset != null)
    {
      _harmony.Patch(defaultFontAsset, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(ReturnNullFontAsset)));
    }

    var locGetter = AccessTools.PropertyGetter(typeof(Localization), nameof(Localization.instance));
    if (locGetter != null)
    {
      _harmony.Patch(locGetter, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(GetFakeLocalization)));
    }

    var localizeMethod = AccessTools.Method(typeof(Localization), nameof(Localization.Localize), new[] { typeof(string) });
    if (localizeMethod != null)
    {
      _harmony.Patch(localizeMethod, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(EchoLocalize)));
    }

    var zdoGetInstance = AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetInstance), new[] { typeof(int) });
    if (zdoGetInstance != null)
    {
      _harmony.Patch(zdoGetInstance, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(ZdoWatch_GetInstance)));
    }

    var zdoGetPersistentId = AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) });
    if (zdoGetPersistentId != null)
    {
      _harmony.Patch(zdoGetPersistentId, prefix: new HarmonyMethod(typeof(MechanismSelectorPanelTests), nameof(ReturnZeroInt)));
    }

    SkipSetter(typeof(Canvas), nameof(Canvas.renderMode));
    SkipSetter(typeof(Canvas), nameof(Canvas.sortingOrder));
    SkipSetter(typeof(Canvas), nameof(Canvas.overrideSorting));
    SkipSetter(typeof(Canvas), nameof(Canvas.scaleFactor));
    SkipSetter(typeof(Canvas), nameof(Canvas.referencePixelsPerUnit));
    SkipMethod(typeof(RectMask2D), "OnEnable");
    SkipMethod(typeof(RectMask2D), "OnDisable");
    SkipMethod(typeof(Mask), "OnEnable");
    SkipMethod(typeof(Mask), "OnDisable");
    SkipMethod(typeof(BaseRaycaster), "OnEnable");
    SkipMethod(typeof(BaseRaycaster), "OnDisable");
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
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnNullFontAsset(ref TMP_FontAsset? __result) { __result = null; return false; }
  private static bool GetFakeLocalization(ref Localization? __result) { __result = _fakeLocalization; return false; }
  private static bool EchoLocalize(string __0, ref string __result) { __result = __0; return false; }
  private static bool ReturnZeroInt(ref int __result) { __result = 0; return false; }
  private static bool ZdoWatch_GetInstance(int id, ref ZNetView? __result)
  {
    ResolvedNetViews.TryGetValue(id, out __result);
    return false;
  }

  private TestableMechanismSelectorPanel CreatePanel()
  {
    var go = new GameObject("MechanismSelectorPanelHost");
    return go.AddComponent<TestableMechanismSelectorPanel>();
  }

  private SwivelComponent CreateSwivel(string name, int persistentId, Vector3 position)
  {
    var go = new GameObject(name);
    go.transform.position = position;
    var swivel = (SwivelComponent)RuntimeHelpers.GetUninitializedObject(typeof(SwivelComponent));
    _unity.Registry.RegisterComponent(go, swivel);
    swivel.SwivelPersistentId = persistentId;
    return swivel;
  }

  private IMechanismActionSetter CreateActionSetter(
    Vector3 position,
    MechanismAction action,
    List<SwivelComponent>? nearestSwivels = null,
    SwivelComponent? targetSwivel = null,
    int targetSwivelId = 0)
  {
    var go = new GameObject("MechanismActionSetter");
    go.transform.position = position;

    var setter = Substitute.For<IMechanismActionSetter>();
    setter.transform.Returns(go.transform);
    setter.gameObject.Returns(go);
    setter.SelectedAction.Returns(action);
    setter.TargetSwivel.Returns(targetSwivel);
    setter.TargetSwivelId.Returns(targetSwivelId);
    setter.GetNearestSwivels().Returns(nearestSwivels?.ConvertAll(s => (Component)s) ?? new List<Component>());
    return setter;
  }

  private static Button FindButtonByText(Transform root, string label)
  {
    foreach (var btn in root.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<TextMeshProUGUI>(true);
      if (txt != null && string.Equals(txt.text, label, StringComparison.Ordinal))
      {
        return btn;
      }
    }
    throw new AssertionException($"Button '{label}' not found under '{root.name}'.");
  }

  [Test]
  public void BaseCreateUIRootAndOnPanelSave_HandleUnimplementedDefaultsSafely()
  {
    var go = new GameObject("BasePanel");
    var panel = go.AddComponent<BaseRootMechanismSelectorPanel>();

    Assert.That(panel.CreateUIRoot(), Is.Null);
    Assert.DoesNotThrow(() => panel.InvokeBaseOnPanelSave());

    // Show/Toggle/Hide safely no-op when CreateUIRoot returns null.
    panel.Show();
    Assert.That(panel.panelRoot, Is.Null);
    Assert.DoesNotThrow(() => panel.Toggle());
    Assert.DoesNotThrow(() => panel.Hide());
    Assert.DoesNotThrow(() => panel.HideShowSwivelFinder());
  }

  [Test]
  public void BindTo_CreatesUIShowsPanelAndPopulatesSwivels()
  {
    var panel = CreatePanel();
    var swivelNear = CreateSwivel("Near", 101, new Vector3(3f, 0f, 4f)); // 5.0m
    var swivelFar = CreateSwivel("Far", 202, new Vector3(0f, 0f, 12f));  // 12.0m
    var setter = CreateActionSetter(Vector3.zero, MechanismAction.SwivelActivateMode,
      new List<SwivelComponent> { swivelNear, swivelFar });

    panel.BindTo(setter);

    Assert.That(panel.CreateUIRootCallCount, Is.EqualTo(1));
    Assert.That(panel.panelRoot, Is.Not.Null);
    Assert.That(panel.panelRoot.activeSelf, Is.True);
    Assert.That(panel.actionDropdown.value, Is.EqualTo((int)MechanismAction.SwivelActivateMode));
    Assert.That(panel.swivelSelectorDropdown.gameObject.activeSelf, Is.True);
    Assert.That(panel.swivelSelectorDropdown.options.Select(o => o.text).ToList(), Is.EqualTo(new[]
    {
      MechanismSelectorPanel.unsetSwivelId,
      "(5.0m) 101",
      "(12.0m) 202"
    }));
    Assert.That(panel.swivelSelectorDropdown.value, Is.EqualTo(0));
    Assert.That(panel.SelectedSwivel, Is.Null);
    Assert.That(panel._currentPanelConfig.TargetSwivelId, Is.EqualTo(0));
  }

  [Test]
  public void BindTo_WithIsToggle_TogglesVisibilityAfterInitialCreation()
  {
    var panel = CreatePanel();
    var setter = CreateActionSetter(Vector3.zero, MechanismAction.CommandsHud);

    // First bind with isToggle = true still shows panel.
    panel.BindTo(setter, isToggle: true);
    Assert.That(panel.panelRoot.activeSelf, Is.True);
    Assert.That(panel.swivelSelectorDropdown.gameObject.activeSelf, Is.False);

    // Second bind with isToggle = true hides panel without recreating root.
    panel.BindTo(setter, isToggle: true);
    Assert.That(panel.panelRoot.activeSelf, Is.False);
    Assert.That(panel.CreateUIRootCallCount, Is.EqualTo(1));

    // Third bind with isToggle = true shows panel again.
    panel.BindTo(setter, isToggle: true);
    Assert.That(panel.panelRoot.activeSelf, Is.True);
  }

  [Test]
  public void AddOrUpdateSwivelDropdown_WhenMechanismActionIsNull_AddsUnsetOnlyOption()
  {
    var panel = CreatePanel();
    var content = new GameObject("Content", typeof(RectTransform));
    panel.panelContent = content;

    panel.AddOrUpdateSwivelDropdown();

    Assert.That(panel.swivelSelectorDropdown, Is.Not.Null);
    Assert.That(panel.swivelSelectorDropdown.options.Select(o => o.text).ToList(),
      Is.EqualTo(new[] { MechanismSelectorPanel.unsetSwivelId }));
  }

  [Test]
  public void CreateUI_WhenMechanismActionIsNull_AbortsWithoutCreatingRoot()
  {
    var panel = CreatePanel();

    panel.CreateUI();

    Assert.That(panel.CreateUIRootCallCount, Is.EqualTo(0));
    Assert.That(panel.panelRoot, Is.Null);
  }

  [Test]
  public void OnMechanismSwivelSelected_HandlesValidUnsetNullAndOutOfBoundsIndices()
  {
    var panel = CreatePanel();
    var swivel = CreateSwivel("SwivelA", 777, Vector3.right * 2f);
    var setter = CreateActionSetter(Vector3.zero, MechanismAction.SwivelEditMode,
      new List<SwivelComponent> { swivel, null! });
    panel.BindTo(setter);

    var events = new List<Component?>();
    panel.OnSwivelSelectedChanged = s => events.Add(s);

    // Out-of-bounds indices are ignored.
    panel.OnMechanismSwivelSelected(-1);
    panel.OnMechanismSwivelSelected(3);
    Assert.That(events, Is.Empty);

    // Select valid swivel at index 1.
    panel.OnMechanismSwivelSelected(1);
    Assert.That(panel.SelectedSwivel, Is.SameAs(swivel));
    Assert.That(panel._currentPanelConfig.TargetSwivelId, Is.EqualTo(777));
    Assert.That(panel.IsEditing, Is.True);
    Assert.That(events, Has.Count.EqualTo(1));
    Assert.That(events[0], Is.SameAs(swivel));

    // Selecting null slot at index 2 returns early without invoking callback.
    panel.OnMechanismSwivelSelected(2);
    Assert.That(panel.SelectedSwivel, Is.Null);
    Assert.That(panel._currentPanelConfig.TargetSwivelId, Is.EqualTo(777));
    Assert.That(events, Has.Count.EqualTo(1));

    // Index 0 clears selection and resets TargetSwivelId.
    panel.OnMechanismSwivelSelected(0);
    Assert.That(panel.SelectedSwivel, Is.Null);
    Assert.That(panel._currentPanelConfig.TargetSwivelId, Is.EqualTo(0));
    Assert.That(events, Has.Count.EqualTo(2));
    Assert.That(events[1], Is.Null);
  }

  [Test]
  public void OnActionChanged_UpdatesSelectedActionRebuildsUIAndUpdatesSwivelVisibility()
  {
    var panel = CreatePanel();
    var setter = CreateActionSetter(Vector3.zero, MechanismAction.CommandsHud);
    panel.BindTo(setter);

    var initialRoot = panel.panelRoot;
    Assert.That(panel.swivelSelectorDropdown.gameObject.activeSelf, Is.False);

    panel.OnActionChanged((int)MechanismAction.SwivelEditMode);

    Assert.That(panel._currentPanelConfig.SelectedAction, Is.EqualTo(MechanismAction.SwivelEditMode));
    Assert.That(panel.IsEditing, Is.True);
    Assert.That(panel.CreateUIRootCallCount, Is.EqualTo(2));
    Assert.That(initialRoot == null, Is.True);
    Assert.That(panel.swivelSelectorDropdown.gameObject.activeSelf, Is.True);
  }

  [Test]
  public void SaveAndCloseButtons_InvokePanelSaveUpdateSavedStatusAndHidePanel()
  {
    var panel = CreatePanel();
    var setter = CreateActionSetter(Vector3.zero, MechanismAction.SwivelActivateMode);
    panel.BindTo(setter);

    panel.UnsetSavedState();
    var saveStatus = (TextMeshProUGUI)SaveStatusField.GetValue(panel)!;
    Assert.That(panel.IsEditing, Is.True);
    Assert.That(saveStatus.text, Is.EqualTo(SwivelUIPanelStrings.Save));

    var saveButton = FindButtonByText(panel.panelContent.transform, SwivelUIPanelStrings.Save);
    saveButton.onClick.Invoke();

    Assert.That(panel.SaveCallCount, Is.EqualTo(1));
    Assert.That(panel.IsEditing, Is.False);
    Assert.That(saveStatus.text, Is.EqualTo(SwivelUIPanelStrings.Saved));

    var closeButton = FindButtonByText(panel.panelContent.transform, "X");
    closeButton.onClick.Invoke();

    Assert.That(panel.panelRoot.activeSelf, Is.False);
  }

  [Test]
  public void PersistentIdToString_FormatsIntegerId()
  {
    var panel = CreatePanel();
    Assert.That(panel.PersistentIdToString(42), Is.EqualTo("42"));
    Assert.That(panel.PersistentIdToString(0), Is.EqualTo("0"));
  }

  [Test]
  public void AddOrUpdateSwivelDropdown_WhenTargetSwivelNotInNearestList_SelectsUnsetOption()
  {
    var panel = CreatePanel();
    var nearby = CreateSwivel("Nearby", 111, new Vector3(1f, 0f, 0f));
    var unrelated = CreateSwivel("Unrelated", 999, new Vector3(50f, 0f, 0f));
    var setter = CreateActionSetter(
      Vector3.zero,
      MechanismAction.SwivelActivateMode,
      new List<SwivelComponent> { nearby },
      targetSwivel: unrelated,
      targetSwivelId: 999);

    panel.BindTo(setter);

    Assert.That(panel.swivelSelectorDropdown.value, Is.EqualTo(0));
    Assert.That(panel.SelectedSwivel, Is.Null);
    Assert.That(panel._currentPanelConfig.TargetSwivelId, Is.EqualTo(0));
  }
}
