using System;
using System.IO;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class RailMapToggleButtonTests
{
  private Harmony _harmony = null!;
  private UnityTestHarness _harness = null!;
  private ConfigEntry<bool>? _prevShowRoutesOnMap;
  private string? _tempCfgPath;

  private static Vector2 _capturedPivot;
  private static Vector2 _capturedAnchoredPosition;
  private static GUIManager? _mockGuiManager;
  private static Func<string, Transform, Vector2, Vector2, Vector2, float, float, GameObject?>? _createButtonCallback;
  private static int _createButtonCalls;
  private static string? _lastCreatedLabel;

  private static bool SkipPrefix() => false;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (typeof(GUIManager).TypeInitializer != null)
    {
      new Harmony("test.railmaptoggle.staticinit").Patch(
        typeof(GUIManager).TypeInitializer,
        prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(SkipPrefix)));
    }
  }

  [SetUp]
  public void SetUp()
  {
    _harmony = new Harmony($"RailMapToggleButtonTests.{Guid.NewGuid():N}");
    _harness = new UnityTestHarness();
    _prevShowRoutesOnMap = RailConfig.ShowRoutesOnMap;
    _mockGuiManager = null;
    _createButtonCallback = null;
    _createButtonCalls = 0;
    _lastCreatedLabel = null;

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_rail_map_toggle_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    RailConfig.ShowRoutesOnMap = cfg.Bind("Rail", "ShowRoutesOnMap", false, "Test toggle");

    _harmony.Patch(
      AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.pivot)),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(RectTransformPivotSetterPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.pivot)),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(RectTransformPivotGetterPrefix)));
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.anchoredPosition)),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(RectTransformAnchoredPosSetterPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.anchoredPosition)),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(RectTransformAnchoredPosGetterPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.Instance)),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(GuiManagerInstancePrefix)));
    _harmony.Patch(
      AccessTools.Method(
        typeof(GUIManager),
        nameof(GUIManager.CreateButton),
        new[]
        {
          typeof(string),
          typeof(Transform),
          typeof(Vector2),
          typeof(Vector2),
          typeof(Vector2),
          typeof(float),
          typeof(float),
        }),
      prefix: new HarmonyMethod(typeof(RailMapToggleButtonTests), nameof(CreateButtonPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _mockGuiManager = null;
    _createButtonCallback = null;
    RailConfig.ShowRoutesOnMap = _prevShowRoutesOnMap;
    _harness.Dispose();

    if (_tempCfgPath != null && File.Exists(_tempCfgPath))
    {
      try { File.Delete(_tempCfgPath); } catch { /* best-effort */ }
    }
  }

  private static bool RectTransformPivotSetterPrefix(Vector2 value)
  {
    _capturedPivot = value;
    return false;
  }

  private static bool RectTransformPivotGetterPrefix(ref Vector2 __result)
  {
    __result = _capturedPivot;
    return false;
  }

  private static bool RectTransformAnchoredPosSetterPrefix(Vector2 value)
  {
    _capturedAnchoredPosition = value;
    return false;
  }

  private static bool RectTransformAnchoredPosGetterPrefix(ref Vector2 __result)
  {
    __result = _capturedAnchoredPosition;
    return false;
  }

  private static bool GuiManagerInstancePrefix(ref GUIManager? __result)
  {
    __result = _mockGuiManager;
    return false;
  }

  private static bool CreateButtonPrefix(
    string text,
    Transform parent,
    Vector2 anchorMin,
    Vector2 anchorMax,
    Vector2 position,
    float width,
    float height,
    ref GameObject? __result)
  {
    _createButtonCalls++;
    _lastCreatedLabel = text;
    __result = _createButtonCallback != null
      ? _createButtonCallback(text, parent, anchorMin, anchorMax, position, width, height)
      : null;
    return false;
  }

  private static GUIManager CreateDummyGuiManager()
  {
    var go = new GameObject("DummyGUIManager");
    return (GUIManager)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GUIManager));
  }

  [Test]
  public void AttachToMinimap_GuardsNullMinimapRootAndGuiManager()
  {
    var minimapGo = new GameObject("Minimap");
    minimapGo.SetActive(false);
    var minimap = minimapGo.AddComponent<Minimap>();

    RailMapToggleButton.AttachToMinimap(null!);
    RailMapToggleButton.AttachToMinimap(minimap);
    Assert.That(_createButtonCalls, Is.EqualTo(0));

    var largeRoot = new GameObject("LargeRoot");
    minimap.m_largeRoot = largeRoot;
    _mockGuiManager = null;

    RailMapToggleButton.AttachToMinimap(minimap);
    Assert.That(_createButtonCalls, Is.EqualTo(0));
  }

  [Test]
  public void AttachToMinimap_HandlesNullCreatedButton()
  {
    var minimapGo = new GameObject("Minimap");
    minimapGo.SetActive(false);
    var minimap = minimapGo.AddComponent<Minimap>();
    minimap.m_largeRoot = new GameObject("LargeRoot");
    _mockGuiManager = CreateDummyGuiManager();
    _createButtonCallback = (_, _, _, _, _, _, _) => null;

    RailMapToggleButton.AttachToMinimap(minimap);

    Assert.That(_createButtonCalls, Is.EqualTo(1));
    Assert.That(minimap.m_largeRoot.GetComponentInChildren<RailMapToggleButton>(true), Is.Null);
  }

  [Test]
  public void AttachToMinimap_CreatesConfiguresAndDoesNotDuplicateButton()
  {
    var minimapGo = new GameObject("Minimap");
    minimapGo.SetActive(false);
    var minimap = minimapGo.AddComponent<Minimap>();
    minimap.m_largeRoot = new GameObject("LargeRoot");
    _mockGuiManager = CreateDummyGuiManager();
    RailConfig.ShowRoutesOnMap!.Value = true;

    GameObject? created = null;
    _createButtonCallback = (text, parent, _, _, _, _, _) =>
    {
      created = new GameObject("RawButton");
      created.transform.SetParent(parent, false);
      created.AddComponent<RectTransform>();
      return created;
    };

    RailMapToggleButton.AttachToMinimap(minimap);

    Assert.That(_createButtonCalls, Is.EqualTo(1));
    Assert.That(_lastCreatedLabel, Is.EqualTo(RailMapToggleButton.GetButtonLabel(true)));
    Assert.That(created, Is.Not.Null);
    Assert.That(created!.name, Is.EqualTo("ValheimVehicles_RailPylonMapToggle"));
    var rt = created.GetComponent<RectTransform>();
    Assert.That(rt, Is.Not.Null);
    Assert.That(rt.pivot, Is.EqualTo(new Vector2(1f, 0f)));
    Assert.That(rt.anchoredPosition, Is.EqualTo(new Vector2(-18f, 86f)));
    Assert.That(created.GetComponent<RailMapToggleButton>(), Is.Not.Null);

    // Calling again should be a no-op
    RailMapToggleButton.AttachToMinimap(minimap);
    Assert.That(_createButtonCalls, Is.EqualTo(1));
  }

  [Test]
  public void GetButtonLabel_And_ResolveText_DifferByBooleanState()
  {
    var onLabel = RailMapToggleButton.GetButtonLabel(true);
    var offLabel = RailMapToggleButton.GetButtonLabel(false);

    Assert.That(onLabel, Is.Not.EqualTo(offLabel));
    Assert.That(RailMapToggleButton.ResolveText("", "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(RailMapToggleButton.ResolveText("Custom", "Fallback"), Is.EqualTo("Custom"));
  }

  [Test]
  public void OnToggleClicked_And_ConfigChange_ToggleValueAndRefreshVisuals()
  {
    var go = new GameObject("Toggle");
    var toggle = go.AddComponent<RailMapToggleButton>();
    toggle.Initialize(null, null);

    Assert.That(RailConfig.ShowRoutesOnMap!.Value, Is.False);
    toggle.OnToggleClicked();
    Assert.That(RailConfig.ShowRoutesOnMap.Value, Is.True);
    toggle.OnToggleClicked();
    Assert.That(RailConfig.ShowRoutesOnMap.Value, Is.False);

    toggle.HandleConfigChanged(this, EventArgs.Empty);
    toggle.OnDestroy();
  }
}
