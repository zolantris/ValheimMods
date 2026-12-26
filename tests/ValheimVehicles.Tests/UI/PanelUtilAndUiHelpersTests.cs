using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class PanelUtilAndUiHelpersTests
{
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyStatic)!;
  private static readonly FieldInfo ScreenSizeChangedEventField =
    typeof(ScreenSizeWatcher).GetField(nameof(ScreenSizeWatcher.OnScreenSizeChanged), AnyStatic)!;
  private static readonly FieldInfo ScreenSizeWatcherInstanceBacking =
    typeof(SingletonBehaviour<ScreenSizeWatcher>).GetProperty("Instance", AnyStatic)!
      .DeclaringType!.GetField("<Instance>k__BackingField", AnyStatic)!;

  private UnityTestHarness _unity = null!;
  private UnityUiHarnessModule _uiModule = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private ConfigFile _config = null!;

  private object? _prevZNet;
  private Delegate? _prevScreenSizeChanged;
  private ScreenSizeWatcher? _prevWatcherInstance;

  private static GUIManager? _mockGuiManager;
  private static Localization? _mockLocalization;
  private static Sprite? _mockSprite;
  private static Material? _mockMaterial;
  private static readonly List<string> StyledButtons = new();
  private static readonly List<(string Name, int FontSize)> StyledInputFields = new();
  private static readonly List<string> StyledTexts = new();
  private static readonly List<string> StyledToggles = new();
  private static readonly List<string> LocalizedInputs = new();
  private static int _dropdownRefreshCalls;
  private static readonly Dictionary<Image, Sprite?> ImageSprites = new();
  private static readonly List<object> RetainedInputEvents = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _uiModule = new UnityUiHarnessModule();
    _unity.UseModule(_uiModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.panelutil.{Guid.NewGuid():N}");
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_panelutil_cfg_{Guid.NewGuid():N}.cfg");
    _config = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevScreenSizeChanged = (Delegate?)ScreenSizeChangedEventField.GetValue(null);
    _prevWatcherInstance = (ScreenSizeWatcher?)ScreenSizeWatcherInstanceBacking.GetValue(null);
    ScreenSizeChangedEventField.SetValue(null, null);
    ScreenSizeWatcherInstanceBacking.SetValue(null, null);

    _mockGuiManager = (GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(GUIManager));
    _mockLocalization = (Localization)RuntimeHelpers.GetUninitializedObject(typeof(Localization));
    _mockSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    _mockMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    StyledButtons.Clear();
    StyledInputFields.Clear();
    StyledTexts.Clear();
    StyledToggles.Clear();
    LocalizedInputs.Clear();
    _dropdownRefreshCalls = 0;
    ImageSprites.Clear();

    PatchHeadlessUi();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ZNetInstanceField.SetValue(null, _prevZNet);
    ScreenSizeChangedEventField.SetValue(null, _prevScreenSizeChanged);
    ScreenSizeWatcherInstanceBacking.SetValue(null, _prevWatcherInstance);
    LoggerProvider.ResetForTesting();
    ImageSprites.Clear();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
      File.Delete(_tempConfigPath);
  }

  private void PatchHeadlessUi()
  {
    void SkipMethod(Type type, string name, Type[]? parameters = null)
    {
      var m = parameters != null
        ? AccessTools.Method(type, name, parameters)
        : AccessTools.DeclaredMethod(type, name);
      if (m != null)
        _harmony.Patch(m, prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(SkipPrefix)));
    }

    void SkipSetter(Type type, string propName)
    {
      var setter = AccessTools.PropertySetter(type, propName);
      if (setter != null)
        _harmony.Patch(setter, prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(SkipPrefix)));
    }

    SkipSetter(typeof(RectTransform), "sendChildDimensionsChange");
    SkipMethod(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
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
    SkipMethod(typeof(Selectable), "OnEnable");
    SkipMethod(typeof(Selectable), "OnDisable");
    SkipMethod(typeof(InputField), "OnEnable");
    SkipMethod(typeof(InputField), "OnDisable");
    SkipMethod(typeof(InputField), "UpdateLabel");
    SkipMethod(typeof(Toggle), "PlayEffect");
    SkipMethod(typeof(Toggle), "OnEnable");
    SkipMethod(typeof(Toggle), "OnDisable");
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

    _harmony.Patch(
      AccessTools.Method(typeof(TMP_Dropdown), nameof(TMP_Dropdown.RefreshShownValue)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(OnDropdownRefresh)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(ReturnNull)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.Instance)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(GetMockGuiManager)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.CreateButton),
        new[] { typeof(string), typeof(Transform), typeof(Vector2), typeof(Vector2), typeof(Vector2), typeof(float), typeof(float) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubCreateButton)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.ApplyButtonStyle), new[] { typeof(Button), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubApplyButtonStyle)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.ApplyInputFieldStyle), new[] { typeof(InputField), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubApplyInputFieldStyle)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.ApplyTextStyle), new[] { typeof(Text), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubApplyTextStyle)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.ApplyToogleStyle), new[] { typeof(Toggle) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubApplyToggleStyle)));
    _harmony.Patch(
      AccessTools.Method(typeof(GUIManager), nameof(GUIManager.GetSprite), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubGetSprite)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Localization), nameof(Localization.instance)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(GetMockLocalization)));
    _harmony.Patch(
      AccessTools.Method(typeof(Localization), nameof(Localization.Localize), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubLocalize)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabManager.Cache), nameof(PrefabManager.Cache.GetPrefab), new[] { typeof(Type), typeof(string) }),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubGetPrefab)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Image), nameof(Image.sprite)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubImageGetSprite)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(Image), nameof(Image.sprite)),
      prefix: new HarmonyMethod(typeof(PanelUtilAndUiHelpersTests), nameof(StubImageSetSprite)));
  }

  private static bool StubImageGetSprite(Image __instance, ref Sprite? __result)
  {
    __result = ImageSprites.TryGetValue(__instance, out var s) ? s : null;
    return false;
  }

  private static bool StubImageSetSprite(Image __instance, Sprite? value)
  {
    ImageSprites[__instance] = value;
    return false;
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool OnDropdownRefresh() { _dropdownRefreshCalls++; return false; }
  private static bool GetMockGuiManager(ref GUIManager? __result) { __result = _mockGuiManager; return false; }
  private static bool GetMockLocalization(ref Localization? __result) { __result = _mockLocalization; return false; }
  private static bool StubLocalize(string text, ref string __result)
  {
    LocalizedInputs.Add(text);
    __result = $"LOC:{text}";
    return false;
  }
  private static bool StubGetSprite(string spriteName, ref Sprite? __result)
  {
    __result = spriteName == "woodpanel_trophys" ? _mockSprite : null;
    return false;
  }
  private static bool StubGetPrefab(Type type, string name, ref UnityEngine.Object? __result)
  {
    __result = type == typeof(Material) && name == "litpanel" ? _mockMaterial : null;
    return false;
  }
  private static bool StubApplyButtonStyle(Button button) { StyledButtons.Add(button.name); return false; }
  private static bool StubApplyInputFieldStyle(InputField field, int fontSize) { StyledInputFields.Add((field.name, fontSize)); return false; }
  private static bool StubApplyTextStyle(Text text) { StyledTexts.Add(text.name); return false; }
  private static bool StubApplyToggleStyle(Toggle toggle) { StyledToggles.Add(toggle.name); return false; }

  private static bool StubCreateButton(string text, Transform parent, ref GameObject __result)
  {
    var go = new GameObject("JotunnButton", typeof(RectTransform), typeof(Image), typeof(Button));
    go.transform.SetParent(parent, false);
    var labelGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
    labelGo.transform.SetParent(go.transform, false);
    labelGo.GetComponent<Text>().text = text;
    __result = go;
    return false;
  }

  private static void SuppressInputFieldEventFinalize(InputField input)
  {
    foreach (var field in typeof(InputField).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (field.FieldType.FullName == "UnityEngine.Event")
      {
        var ev = field.GetValue(input);
        if (ev != null)
        {
          GC.SuppressFinalize(ev);
          RetainedInputEvents.Add(ev);
        }
      }
    }
  }

  // -------------------- DropdownHelpers --------------------

  [Test]
  public void DropdownHelpers_SetupOptionsAndSelectFirst_LogsWarningOnInvalidInputs()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    var ddGo = new GameObject("Dropdown", typeof(RectTransform), typeof(TMP_Dropdown));
    var dropdown = ddGo.GetComponent<TMP_Dropdown>();

    DropdownHelpers.SetupOptionsAndSelectFirst(null!, new List<TMP_Dropdown.OptionData> { new("A") });
    DropdownHelpers.SetupOptionsAndSelectFirst(dropdown, null!);
    DropdownHelpers.SetupOptionsAndSelectFirst(dropdown, new List<TMP_Dropdown.OptionData>());

    Assert.That(logs.Count, Is.EqualTo(3));
    Assert.That(logs, Has.All.Matches<(LogLevel Level, string Message)>(
      l => l.Level == LogLevel.Warning && l.Message.Contains("[DropdownHelpers]")));
  }

  [Test]
  public void DropdownHelpers_SetupOptionsAndSelectFirst_ReplacesOptionsAndSelectsFirst()
  {
    var ddGo = new GameObject("Dropdown", typeof(RectTransform), typeof(TMP_Dropdown));
    var dropdown = ddGo.GetComponent<TMP_Dropdown>();
    var captionGo = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
    var caption = captionGo.GetComponent<TextMeshProUGUI>();
    dropdown.captionText = caption;
    dropdown.options.Add(new TMP_Dropdown.OptionData("OldOption"));
    dropdown.value = 0;

    var newOptions = new List<TMP_Dropdown.OptionData>
    {
      new("FirstOption"),
      new("SecondOption")
    };

    // Measure how many refreshes TMP itself triggers from ClearOptions + AddOptions + value = 0 on an identical dropdown,
    // so the assertion below only depends on the helper's explicit RefreshShownValue call.
    var baselineGo = new GameObject("BaselineDropdown", typeof(RectTransform), typeof(TMP_Dropdown));
    var baseline = baselineGo.GetComponent<TMP_Dropdown>();
    baseline.captionText = caption;
    baseline.options.Add(new TMP_Dropdown.OptionData("OldOption"));
    baseline.value = 0;
    _dropdownRefreshCalls = 0;
    baseline.ClearOptions();
    baseline.AddOptions(newOptions);
    baseline.value = 0;
    var tmpInternalRefreshes = _dropdownRefreshCalls;
    _dropdownRefreshCalls = 0;

    DropdownHelpers.SetupOptionsAndSelectFirst(dropdown, newOptions);

    Assert.That(dropdown.options.Count, Is.EqualTo(2));
    Assert.That(dropdown.options[0].text, Is.EqualTo("FirstOption"));
    Assert.That(dropdown.options[1].text, Is.EqualTo("SecondOption"));
    Assert.That(dropdown.value, Is.EqualTo(0));
    Assert.That(dropdown.captionText.text, Is.EqualTo("FirstOption"));
    // ClearOptions + AddOptions + value = 0 (TMP-internal refreshes) plus exactly one explicit RefreshShownValue
    Assert.That(_dropdownRefreshCalls, Is.EqualTo(tmpInternalRefreshes + 1));
  }

  // -------------------- ScreenSizeWatcher --------------------

  [Test]
  public void ScreenSizeWatcher_FiresOnlyWhenSizeChangesWhileEnabled()
  {
    _uiModule.ScreenWidth = 1280;
    _uiModule.ScreenHeight = 720;

    var received = new List<Vector2Int>();
    ScreenSizeWatcher.OnScreenSizeChanged += size => received.Add(size);

    var go = new GameObject("ScreenSizeWatcher");
    var watcher = go.AddComponent<ScreenSizeWatcher>();
    _unity.StepFrame(); // flushes Start() and runs first WaitForEndOfFrame tick

    Assert.That(received, Is.Empty);

    // Resize triggers event on next LateUpdate coroutine tick
    _uiModule.ScreenWidth = 1920;
    _uiModule.ScreenHeight = 1080;
    _unity.StepLateUpdate();
    Assert.That(received, Is.EqualTo(new[] { new Vector2Int(1920, 1080) }));

    // Unchanged size does not fire again
    _unity.StepLateUpdate();
    Assert.That(received.Count, Is.EqualTo(1));

    // Disable stops watching
    go.SetActive(false);
    _uiModule.ScreenWidth = 1024;
    _uiModule.ScreenHeight = 768;
    _unity.StepLateUpdate();
    Assert.That(received.Count, Is.EqualTo(1));

    // Direct SyncScreenSize while disabled is a no-op
    var syncMethod = typeof(ScreenSizeWatcher).GetMethod("SyncScreenSize", BindingFlags.Instance | BindingFlags.NonPublic)!;
    syncMethod.Invoke(watcher, null);
    Assert.That(received.Count, Is.EqualTo(1));

    // Disabling again with null coroutine is safe
    var onDisable = typeof(ScreenSizeWatcher).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.DoesNotThrow(() => onDisable.Invoke(watcher, null));

    // Re-enable resumes watching and detects pending resize
    go.SetActive(true);
    _unity.StepLateUpdate();
    Assert.That(received, Is.EqualTo(new[]
    {
      new Vector2Int(1920, 1080),
      new Vector2Int(1024, 768)
    }));
  }

  // -------------------- PanelUtil --------------------

  [Test]
  public void PanelUtil_CreateBasicPanel_ConfiguresComponentsAndClampsPreferredHeight()
  {
    _uiModule.ScreenHeight = 800; // 800 - 100 = 700
    var panelWithImg = PanelUtil.CreateBasicPanel("PanelA", hasImage: true);
    var imageA = panelWithImg.GetComponent<Image>();
    var rectA = panelWithImg.GetComponent<RectTransform>();
    var layoutA = panelWithImg.GetComponent<VerticalLayoutGroup>();
    var fitterA = panelWithImg.GetComponent<ContentSizeFitter>();
    var elemA = panelWithImg.GetComponent<LayoutElement>();

    Assert.That(panelWithImg.name, Is.EqualTo("PanelA"));
    Assert.That(imageA.enabled, Is.True);
    Assert.That(rectA.anchorMin, Is.EqualTo(new Vector2(0.5f, 0.5f)));
    Assert.That(rectA.anchorMax, Is.EqualTo(new Vector2(0.5f, 0.5f)));
    Assert.That(rectA.pivot, Is.EqualTo(new Vector2(0.5f, 0.5f)));
    Assert.That(rectA.anchoredPosition, Is.EqualTo(Vector2.zero));
    Assert.That(rectA.sizeDelta, Is.EqualTo(new Vector2(600f, 0f)));
    Assert.That(layoutA.childControlHeight, Is.True);
    Assert.That(layoutA.childForceExpandHeight, Is.False);
    Assert.That(layoutA.childControlWidth, Is.True);
    Assert.That(layoutA.childForceExpandWidth, Is.True);
    Assert.That(layoutA.spacing, Is.EqualTo(10f));
    Assert.That(layoutA.padding.left, Is.EqualTo(20));
    Assert.That(layoutA.padding.top, Is.EqualTo(20));
    Assert.That(fitterA.verticalFit, Is.EqualTo(ContentSizeFitter.FitMode.PreferredSize));
    Assert.That(fitterA.horizontalFit, Is.EqualTo(ContentSizeFitter.FitMode.PreferredSize));
    Assert.That(elemA.preferredHeight, Is.EqualTo(700f));
    Assert.That(elemA.flexibleWidth, Is.EqualTo(1f));
    Assert.That(elemA.minWidth, Is.EqualTo(300f));
    Assert.That(elemA.preferredWidth, Is.EqualTo(500f));
    Assert.That(elemA.flexibleHeight, Is.EqualTo(0f));

    // Low clamp -> 500f, image disabled
    _uiModule.ScreenHeight = 300;
    var panelLow = PanelUtil.CreateBasicPanel("PanelLow", hasImage: false);
    Assert.That(panelLow.GetComponent<Image>().enabled, Is.False);
    Assert.That(panelLow.GetComponent<LayoutElement>().preferredHeight, Is.EqualTo(500f));

    // High clamp -> 800f
    _uiModule.ScreenHeight = 1440;
    var panelHigh = PanelUtil.CreateBasicPanel("PanelHigh", hasImage: false);
    Assert.That(panelHigh.GetComponent<LayoutElement>().preferredHeight, Is.EqualTo(800f));
  }

  [Test]
  public void PanelUtil_OnPanelPositionChange_PersistsAnchoredPosition()
  {
    var go = new GameObject("PosPanel", typeof(RectTransform));
    var rt = go.GetComponent<RectTransform>();
    rt.anchoredPosition = new Vector2(123f, 456f);
    var posEntry = _config.Bind("Gui", "TestPanelPos", Vector2.zero);

    PanelUtil.OnPanelPositionChange(rt, posEntry);

    Assert.That(posEntry.Value, Is.EqualTo(new Vector2(123f, 456f)));
  }

  [Test]
  public void PanelUtil_CreateDraggableHideShowPanel_WiresDragResizeAndDefaultToggle()
  {
    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    _uiModule.ScreenWidth = 1200;
    _uiModule.ScreenHeight = 900;

    var parent = new GameObject("PanelParent", typeof(RectTransform));
    var posEntry = _config.Bind("Gui", "DraggablePos", new Vector2(50f, 60f));
    var panelStyles = new Unity2dViewStyles { width = 320f, height = 240f };
    var buttonStyles = new Unity2dViewStyles { width = null, height = null };

    var panel = PanelUtil.CreateDraggableHideShowPanel(
      "DragPanel",
      parent.transform,
      panelStyles,
      buttonStyles,
      "Hide",
      "Show",
      posEntry,
      onToggle: null,
      isActive: true);

    var rt = (RectTransform)panel.transform;
    Assert.That(rt.parent, Is.SameAs(parent.transform));
    Assert.That(rt.anchoredPosition, Is.EqualTo(new Vector2(50f, 60f)));
    Assert.That(panel.GetComponent<Image>().pixelsPerUnitMultiplier, Is.EqualTo(1f));

    var buttonObj = panel.transform.GetChild(0).gameObject;
    var buttonLayout = buttonObj.GetComponent<LayoutElement>();
    Assert.That(buttonLayout.flexibleWidth, Is.EqualTo(150f));
    Assert.That(buttonLayout.flexibleHeight, Is.EqualTo(0f));
    Assert.That(buttonLayout.preferredHeight, Is.EqualTo(40f));
    Assert.That(buttonLayout.minHeight, Is.EqualTo(32f));

    var text = buttonObj.GetComponentInChildren<Text>();
    Assert.That(text.text, Is.EqualTo("Hide"));

    // Drag callback persists new position
    var drag = panel.GetComponent<DragWindowControllerExtension>();
    rt.anchoredPosition = new Vector2(999f, 888f);
    drag.OnDragCalled!.Invoke(rt);
    Assert.That(posEntry.Value, Is.EqualTo(new Vector2(999f, 888f)));

    // ScreenSizeChanged clamps back into bounds (maxX = 700, maxY = 400)
    var resizeHandler = (Action<Vector2Int>)ScreenSizeChangedEventField.GetValue(null)!;
    resizeHandler.Invoke(new Vector2Int(1200, 900));
    Assert.That(posEntry.Value, Is.EqualTo(new Vector2(700f, 400f)));
    Assert.That(rt.anchoredPosition, Is.EqualTo(new Vector2(700f, 400f)));

    // Default toggle (onToggle == null) flips activeSelf and button text
    var button = buttonObj.GetComponent<Button>();
    button.onClick.Invoke();
    Assert.That(panel.activeSelf, Is.False);
    Assert.That(text.text, Is.EqualTo("Show"));
    button.onClick.Invoke();
    Assert.That(panel.activeSelf, Is.True);
    Assert.That(text.text, Is.EqualTo("Hide"));
  }

  [Test]
  public void PanelUtil_CreateDraggableHideShowPanel_UsesCustomToggleAndGuardsMissingText()
  {
    var parent = new GameObject("PanelParent2", typeof(RectTransform));
    var posEntry = _config.Bind("Gui", "DraggablePos2", new Vector2(20f, 30f));
    var panelStyles = new Unity2dViewStyles { width = null, height = null };
    var buttonStyles = new Unity2dViewStyles { width = 180f, height = 52f };

    Text? toggledText = null;
    var panel = PanelUtil.CreateDraggableHideShowPanel(
      "CustomTogglePanel",
      parent.transform,
      panelStyles,
      buttonStyles,
      "Hide",
      "Show",
      posEntry,
      onToggle: t => toggledText = t,
      isActive: false);

    var buttonObj = panel.transform.GetChild(0).gameObject;
    var buttonLayout = buttonObj.GetComponent<LayoutElement>();
    Assert.That(buttonLayout.preferredHeight, Is.EqualTo(52f));

    var text = buttonObj.GetComponentInChildren<Text>();
    Assert.That(text.text, Is.EqualTo("Show"));

    var button = buttonObj.GetComponent<Button>();
    button.onClick.Invoke();
    Assert.That(toggledText, Is.SameAs(text));
    Assert.That(panel.activeSelf, Is.True);

    // Destroy text child -> click safely returns without re-invoking onToggle
    toggledText = null;
    UnityEngine.Object.DestroyImmediate(text.gameObject);
    button.onClick.Invoke();
    Assert.That(toggledText, Is.Null);
  }

  [Test]
  public void PanelUtil_ApplyPanelStyle_StylesMatchingChildrenAndRootImage()
  {
    var root = new GameObject("EditPanel", typeof(RectTransform), typeof(Image));

    var styledBtn = new GameObject("SaveButton", typeof(RectTransform), typeof(Button));
    styledBtn.transform.SetParent(root.transform, false);
    styledBtn.SetActive(false); // verify inactive children are included

    var plainBtn = new GameObject("OtherControl", typeof(RectTransform), typeof(Button));
    plainBtn.transform.SetParent(root.transform, false);

    var inputGo = new GameObject("NameInput", typeof(RectTransform), typeof(InputField));
    inputGo.transform.SetParent(root.transform, false);
    SuppressInputFieldEventFinalize(inputGo.GetComponent<InputField>());

    var labelGo = new GameObject("HeaderLabel", typeof(RectTransform), typeof(Text));
    labelGo.transform.SetParent(root.transform, false);
    labelGo.GetComponent<Text>().text = "$header_key";

    var plainTextGo = new GameObject("Caption", typeof(RectTransform), typeof(Text));
    plainTextGo.transform.SetParent(root.transform, false);
    plainTextGo.GetComponent<Text>().text = "$caption_key";

    var styledToggle = new GameObject("EnabledToggle", typeof(RectTransform), typeof(Toggle));
    styledToggle.transform.SetParent(root.transform, false);

    var plainToggle = new GameObject("OtherSwitch", typeof(RectTransform), typeof(Toggle));
    plainToggle.transform.SetParent(root.transform, false);

    PanelUtil.ApplyPanelStyle(root);

    Assert.That(StyledButtons, Is.EqualTo(new[] { "SaveButton" }));
    Assert.That(StyledInputFields, Is.EqualTo(new[] { ("NameInput", 16) }));
    Assert.That(LocalizedInputs, Is.EqualTo(new[] { "$header_key", "$caption_key" }));
    Assert.That(labelGo.GetComponent<Text>().text, Is.EqualTo("LOC:$header_key"));
    Assert.That(plainTextGo.GetComponent<Text>().text, Is.EqualTo("LOC:$caption_key"));
    Assert.That(StyledTexts, Is.EqualTo(new[] { "HeaderLabel" }));
    Assert.That(StyledToggles, Is.EqualTo(new[] { "EnabledToggle" }));

    var rootImage = root.GetComponent<Image>();
    Assert.That(rootImage.sprite, Is.SameAs(_mockSprite));
    Assert.That(rootImage.type, Is.EqualTo(Image.Type.Sliced));
    Assert.That(rootImage.material, Is.SameAs(_mockMaterial));
    Assert.That(rootImage.color, Is.EqualTo(Color.white));
  }
}
