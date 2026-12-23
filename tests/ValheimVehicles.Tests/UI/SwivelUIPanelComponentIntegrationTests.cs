using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class SwivelUIPanelComponentIntegrationTests
{
  private UnityTestHarness _unity = null!;
  private UnityUiHarnessModule _ui = null!;
  private GameObject _hostGo = null!;
  private SwivelUIPanelComponentIntegration _panel = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _ui = new UnityUiHarnessModule();
    _unity.UseModule(_ui);

    _hostGo = new GameObject("SwivelPanelHost");
    _panel = _hostGo.AddComponent<SwivelUIPanelComponentIntegration>();
    _panel.IsGamepadActiveProvider = () => false;
    _panel.GetJoyButtonDownProvider = _ => false;
    _panel.IsConsoleVisibleProvider = () => false;
    _panel.GetKeyDownProvider = _ => false;
    _panel.BlockInputProvider = _ => { };
  }

  [TearDown]
  public void TearDown()
  {
    _ui.Reset();
    _unity.Dispose();
  }

  private (GameObject go, MechanismSwitch sw) CreateMechanismSwitch(
    Vector3 position,
    MechanismAction action,
    int targetSwivelId = 0,
    SwivelComponent? targetSwivel = null)
  {
    var go = new GameObject("MechanismSwitch");
    go.transform.position = position;
    var sw = (MechanismSwitch)FormatterServices.GetUninitializedObject(typeof(MechanismSwitch));
    _unity.Registry.RegisterComponent(go, sw);
    sw.prefabConfigSync = (MechanismSwitchConfigSync)FormatterServices.GetUninitializedObject(typeof(MechanismSwitchConfigSync));
    _unity.Registry.RegisterComponent(go, sw.prefabConfigSync);
    typeof(MechanismSwitchConfigSync).BaseType!
      .GetField("Config", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(sw.prefabConfigSync, new MechanismSwitchCustomConfig { SelectedAction = action, TargetSwivelId = targetSwivelId });
    sw.hasInitPrefabConfigSync = true;
    typeof(MechanismSwitch)
      .GetField("targetSwivelId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(sw, targetSwivelId);
    sw.TargetSwivel = targetSwivel;
    return (go, sw);
  }

  private (GameObject go, SwivelComponentBridge swivel) CreateSwivel(
    int persistentId,
    Vector3 position,
    SwivelMode mode = SwivelMode.Rotate,
    HingeAxis hingeAxes = HingeAxis.Y,
    float speed = 10f)
  {
    var go = new GameObject($"Swivel_{persistentId}");
    go.transform.position = position;
    var swivel = (SwivelComponentBridge)FormatterServices.GetUninitializedObject(typeof(SwivelComponentBridge));
    _unity.Registry.RegisterComponent(go, swivel);
    swivel.SwivelPersistentId = persistentId;
    swivel.mode = mode;
    swivel.hingeAxes = hingeAxes;
    swivel.InterpolationSpeed = speed;
    swivel.maxRotationEuler = new Vector3(0f, 90f, 0f);
    swivel.movementOffset = new Vector3(1f, 2f, 3f);
    swivel.currentMotionState = MotionState.AtStart;
    return (go, swivel);
  }

  private static List<Button> FindButtons(GameObject root)
  {
    return root.GetComponentsInChildren<Button>(includeInactive: true).ToList();
  }

  private static Button FindButtonByText(GameObject root, string textContains)
  {
    var match = FindButtons(root).FirstOrDefault(btn =>
    {
      var label = btn.GetComponentInChildren<Text>(includeInactive: true);
      return label != null && label.text != null &&
             label.text.IndexOf(textContains, StringComparison.OrdinalIgnoreCase) >= 0;
    });
    Assert.That(match, Is.Not.Null, $"Expected button containing '{textContains}'.");
    return match!;
  }

  private static Text FindStatusText(GameObject root)
  {
    var statusBar = root.transform.Find("StatusBar");
    Assert.That(statusBar, Is.Not.Null, "StatusBar should exist on panel root.");
    var txt = statusBar!.GetComponentInChildren<Text>(includeInactive: true);
    Assert.That(txt, Is.Not.Null, "StatusBar text should exist.");
    return txt!;
  }

  [Test]
  public void BindUnified_BuildsDedicatedScaledCanvasCenteredAndClampsOffscreenTopRightPosition()
  {
    var (_, sw) = CreateMechanismSwitch(Vector3.zero, MechanismAction.CommandsHud);
    _panel.NearbySwivelsProvider = _ => new List<SwivelComponent>();
    _panel.SwivelResolverProvider = _ => null;

    var blockHistory = new List<bool>();
    _panel.BlockInputProvider = blocked => blockHistory.Add(blocked);

    _panel.BindUnified(sw, SwivelPanelTab.Connection);

    Assert.Multiple(() =>
    {
      Assert.That(_panel.IsOpen, Is.True);
      Assert.That(_panel.CanvasRoot != null, Is.True);
      Assert.That(_panel.panelRoot != null, Is.True);
      Assert.That(_panel.panelRoot.activeSelf, Is.True);
      Assert.That(blockHistory, Is.EqualTo(new[] { true }));
    });

    // Dedicated overlay canvas matches VehicleUIPanel setup
    var canvas = _panel.CanvasRoot!.GetComponent<Canvas>();
    var scaler = _panel.CanvasRoot.GetComponent<CanvasScaler>();
    var raycaster = _panel.CanvasRoot.GetComponent<GraphicRaycaster>();
    Assert.Multiple(() =>
    {
      Assert.That(canvas != null, Is.True);
      Assert.That(canvas!.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
      Assert.That(canvas.sortingOrder, Is.EqualTo(520));
      Assert.That(scaler != null, Is.True);
      Assert.That(scaler!.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
      Assert.That(scaler.referenceResolution, Is.EqualTo(new Vector2(1920f, 1080f)));
      Assert.That(scaler.matchWidthOrHeight, Is.EqualTo(1f));
      Assert.That(raycaster != null, Is.True);
    });

    // Root panel is centered and uses modern PanelDragHandle + PanelResizeHandle (never DragWindowControllerExtension)
    var rt = (RectTransform)_panel.panelRoot!.transform;
    Assert.Multiple(() =>
    {
      Assert.That(rt.anchorMin, Is.EqualTo(new Vector2(0.5f, 0.5f)));
      Assert.That(rt.anchorMax, Is.EqualTo(new Vector2(0.5f, 0.5f)));
      Assert.That(rt.pivot, Is.EqualTo(new Vector2(0.5f, 0.5f)));
      Assert.That(rt.anchoredPosition, Is.EqualTo(Vector2.zero));
      Assert.That(_panel.panelRoot.GetComponent<PanelDragHandle>() != null, Is.True);
      Assert.That(_panel.panelRoot.GetComponent<DragWindowControllerExtension>() == null, Is.True);
      Assert.That(_panel.panelRoot.GetComponentInChildren<PanelResizeHandle>(true) != null, Is.True);
      Assert.That(_panel.panelRoot.transform.Find("Header")!.GetComponent<PanelDragHandle>() != null, Is.True);
      Assert.That(_panel.panelRoot.transform.Find("Body/Viewport")!.GetComponent<RectMask2D>() != null, Is.True);
    });

    // Regression: even if dragged or pushed way offscreen to top-right, re-opening clamps safely inside canvas
    rt.anchoredPosition = new Vector2(1500f, 950f);
    _panel.CanvasRoot.SetActive(false);
    _panel.BindUnified(sw, SwivelPanelTab.Connection, isToggle: false);

    Assert.Multiple(() =>
    {
      Assert.That(_panel.CanvasRoot.activeSelf, Is.True);
      Assert.That(rt.anchoredPosition.x, Is.EqualTo(462f).Within(1e-3f));
      Assert.That(rt.anchoredPosition.y, Is.EqualTo(152f).Within(1e-3f));
    });

    // Toggle on same switch & tab closes panel and releases input block
    _panel.BindUnified(sw, SwivelPanelTab.Connection, isToggle: true);
    Assert.Multiple(() =>
    {
      Assert.That(_panel.IsOpen, Is.False);
      Assert.That(_panel.panelRoot.activeSelf, Is.False);
      Assert.That(blockHistory, Is.EqualTo(new[] { true, false }));
    });
  }

  [Test]
  public void ConnectionTab_SearchSortSelectClearAndSave_WorksEndToEnd()
  {
    var (_, swFar) = CreateSwivel(200, new Vector3(25f, 0f, 0f));
    var (_, swNear) = CreateSwivel(100, new Vector3(4f, 0f, 0f));
    var (_, swMid) = CreateSwivel(150, new Vector3(12f, 0f, 0f));
    var (_, mechanism) = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, targetSwivelId: 150, targetSwivel: swMid);

    var swivelsById = new Dictionary<int, SwivelComponent>
    {
      [100] = swNear,
      [150] = swMid,
      [200] = swFar
    };
    _panel.NearbySwivelsProvider = _ => new List<SwivelComponent> { swFar, swNear, swMid };
    _panel.SwivelResolverProvider = id => swivelsById.TryGetValue(id, out var found) ? found : null;
    _panel.IsMechanismValidProvider = _ => true;

    MechanismSwitchCustomConfig? committed = null;
    _panel.CommitConnectionProvider = (_, cfg) => committed = cfg;

    _panel.BindUnified(mechanism, SwivelPanelTab.Connection);

    // Default sort is closest first (ASC): 100 (4m), 150 (12m, selected), 200 (25m)
    var rowsRoot = _panel.panelRoot!.transform.Find("Body/Viewport/Content/Columns/RightColumn/SwivelRows");
    Assert.That(rowsRoot, Is.Not.Null);
    Assert.That(rowsRoot!.childCount, Is.EqualTo(3));
    Assert.That(rowsRoot.GetChild(0).name, Is.EqualTo("SwivelRow_100"));
    Assert.That(rowsRoot.GetChild(1).name, Is.EqualTo("SwivelRow_150"));
    Assert.That(rowsRoot.GetChild(2).name, Is.EqualTo("SwivelRow_200"));

    // Selected row has [SELECTED] indicator
    var selectedRowText = rowsRoot.GetChild(1).GetComponentInChildren<Text>(true);
    Assert.That(selectedRowText!.text, Does.StartWith("[SELECTED]"));

    // Toggle sort direction button -> DESC: 200, 150, 100
    var sortBtn = FindButtonByText(_panel.panelRoot, "↑");
    sortBtn.onClick.Invoke();
    Assert.That(rowsRoot.GetChild(0).name, Is.EqualTo("SwivelRow_200"));
    Assert.That(sortBtn.GetComponentInChildren<Text>(true)!.text, Is.EqualTo("↓"));

    // Search filters rows without destroying the search InputField
    var searchInput = _panel.panelRoot.GetComponentInChildren<InputField>(true);
    Assert.That(searchInput != null, Is.True);
    searchInput!.onValueChanged.Invoke("100");
    Assert.That(searchInput != null, Is.True);
    Assert.That(rowsRoot.childCount, Is.EqualTo(1));
    Assert.That(rowsRoot.GetChild(0).name, Is.EqualTo("SwivelRow_100"));

    // Non-matching search shows empty search message
    searchInput.onValueChanged.Invoke("99999");
    Assert.That(rowsRoot.GetComponentInChildren<Text>(true)!.text, Does.Contain("No swivels match"));

    // Clear search and select Swivel #100
    searchInput.onValueChanged.Invoke(string.Empty);
    Assert.That(rowsRoot.childCount, Is.EqualTo(3));
    var selectNearBtn = rowsRoot.Find("SwivelRow_100")!.GetComponentInChildren<Button>(true);
    selectNearBtn!.onClick.Invoke();
    Assert.That(_panel.State.HasUnsavedConnectionChanges, Is.True);
    Assert.That(FindStatusText(_panel.panelRoot).text, Is.EqualTo("Unsaved changes"));

    // Clear connection button resets selection to 0
    var clearBtn = FindButtonByText(_panel.panelRoot, "No Connection");
    clearBtn.onClick.Invoke();
    Assert.That(_panel.CurrentSwivel, Is.Null);
    Assert.That(clearBtn.interactable, Is.False);

    // Re-select Swivel #100 and change mechanism mode to Edit Swivel
    rowsRoot.Find("SwivelRow_100")!.GetComponentInChildren<Button>(true)!.onClick.Invoke();
    FindButtonByText(_panel.panelRoot, "Edit Swivel").onClick.Invoke();
    Assert.That(_panel.State.HasUnsavedConnectionChanges, Is.True);

    // Save connection fails cleanly with Error toast when invalid
    _panel.IsMechanismValidProvider = _ => false;
    FindButtonByText(_panel.panelRoot, "Save Connection").onClick.Invoke();
    Assert.That(FindStatusText(_panel.panelRoot).text, Does.StartWith("Error:"));
    Assert.That(_panel.State.StatusIsError, Is.True);
    Assert.That(committed, Is.Null);

    // Save connection succeeds when valid (using targetSwivelId = 0 so setter does not require live ZdoWatchController)
    FindButtonByText(_panel.panelRoot, "No Connection").onClick.Invoke();
    _panel.IsMechanismValidProvider = _ => true;
    FindButtonByText(_panel.panelRoot, "Save Connection").onClick.Invoke();

    Assert.Multiple(() =>
    {
      Assert.That(committed, Is.Not.Null);
      Assert.That(committed!.SelectedAction, Is.EqualTo(MechanismAction.SwivelEditMode));
      Assert.That(committed.TargetSwivelId, Is.EqualTo(0));
      Assert.That(_panel.State.HasUnsavedConnectionChanges, Is.False);
      Assert.That(_panel.State.StatusIsError, Is.False);
      Assert.That(FindStatusText(_panel.panelRoot).text, Does.StartWith("Saved"));
    });
  }

  [Test]
  public void ConfigTab_ModesHingeAxesSlidersSyncAndSave_WorkEndToEnd()
  {
    var (_, swivel) = CreateSwivel(42, Vector3.zero, SwivelMode.Rotate, HingeAxis.Y, speed: 12f);
    var (_, mechanism) = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelEditMode, targetSwivelId: 42, targetSwivel: swivel);

    _panel.NearbySwivelsProvider = _ => new List<SwivelComponent> { swivel };
    _panel.SwivelResolverProvider = id => id == 42 ? swivel : null;
    _panel.IsSwivelValidProvider = _ => true;

    SwivelCustomConfig? savedConfig = null;
    _panel.CommitSwivelConfigProvider = (_, cfg) => savedConfig = cfg;

    // Open on Connection tab, then switch to Config tab
    _panel.BindUnified(mechanism, SwivelPanelTab.Connection);
    FindButtonByText(_panel.panelRoot!, "Config").onClick.Invoke();
    Assert.That(_panel.State.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));

    // Toggle X hinge axis ON without clearing existing Y axis (regression against old AddMultiToggleRow bug)
    FindButtonByText(_panel.panelRoot!, "X: OFF").onClick.Invoke();
    Assert.That(FindButtonByText(_panel.panelRoot!, "X: ON"), Is.Not.Null);
    Assert.That(FindButtonByText(_panel.panelRoot!, "Y: ON"), Is.Not.Null);
    Assert.That(_panel.State.HasUnsavedConfigChanges, Is.True);

    // Adjust slider via Slider.onValueChanged and via '+' step button
    var sliders = _panel.panelRoot!.GetComponentsInChildren<Slider>(true);
    Assert.That(sliders.Length, Is.EqualTo(4)); // Speed + MaxX + MaxY + MaxZ
    sliders[0].onValueChanged.Invoke(25.3f); // normalizes to 25.5
    sliders[1].onValueChanged.Invoke(45f);
    sliders[2].onValueChanged.Invoke(120f);
    sliders[3].onValueChanged.Invoke(30f);

    FindButtonByText(_panel.panelRoot!, "+").onClick.Invoke();
    FindButtonByText(_panel.panelRoot!, "-").onClick.Invoke();

    // SyncUIFromPartialConfig ignores remote overwrite while editing
    _panel.SyncUIFromPartialConfig(new SwivelCustomConfig { Mode = SwivelMode.Move, InterpolationSpeed = 99f });
    Assert.That(_panel.State.HasUnsavedConfigChanges, Is.True);

    // Invalid swivel shows Error toast
    _panel.IsSwivelValidProvider = _ => false;
    FindButtonByText(_panel.panelRoot!, "Save Config").onClick.Invoke();
    Assert.That(FindStatusText(_panel.panelRoot!).text, Does.StartWith("Error:"));
    Assert.That(savedConfig, Is.Null);

    // Valid swivel saves normalized config and updates toast to Saved
    _panel.IsSwivelValidProvider = _ => true;
    FindButtonByText(_panel.panelRoot!, "Save Config").onClick.Invoke();

    Assert.Multiple(() =>
    {
      Assert.That(savedConfig, Is.Not.Null);
      Assert.That(savedConfig!.Mode, Is.EqualTo(SwivelMode.Rotate));
      Assert.That(savedConfig.HingeAxes, Is.EqualTo(HingeAxis.X | HingeAxis.Y));
      Assert.That(savedConfig.InterpolationSpeed, Is.EqualTo(25.5f));
      Assert.That(savedConfig.MaxEuler, Is.EqualTo(new Vector3(45f, 120f, 30f)));
      Assert.That(_panel.State.HasUnsavedConfigChanges, Is.False);
      Assert.That(FindStatusText(_panel.panelRoot!).text, Does.StartWith("Saved"));
    });

    // Switch to Move mode -> Movement Settings sliders appear and save
    FindButtonByText(_panel.panelRoot!, "Move").onClick.Invoke();
    var moveSliders = _panel.panelRoot!.GetComponentsInChildren<Slider>(true);
    Assert.That(moveSliders.Length, Is.EqualTo(4)); // Speed + TargetX + TargetY + TargetZ
    moveSliders[1].onValueChanged.Invoke(5.5f);
    moveSliders[2].onValueChanged.Invoke(-3f);
    moveSliders[3].onValueChanged.Invoke(8f);
    FindButtonByText(_panel.panelRoot!, "Save Config").onClick.Invoke();
    Assert.That(savedConfig!.Mode, Is.EqualTo(SwivelMode.Move));
    Assert.That(savedConfig.MovementOffset, Is.EqualTo(new Vector3(5.5f, -3f, 8f)));

    // SyncUIFromPartialConfig updates UI once clean (no unsaved changes)
    _panel.SyncUIFromPartialConfig(new SwivelCustomConfig { Mode = SwivelMode.TargetWind, InterpolationSpeed = 20f });
    var windSliders = _panel.panelRoot!.GetComponentsInChildren<Slider>(true);
    Assert.That(windSliders.Length, Is.EqualTo(2)); // Speed + MaxY only for TargetWind
  }

  [Test]
  public void UnavailableStates_DirectBindTo_EscapeClose_AndDestroyCleanup_Work()
  {
    // Direct BindTo(null) hides cleanly
    _panel.BindTo(null!);
    Assert.That(_panel.IsOpen, Is.False);

    // Direct BindUnified(null SwivelComponent) hides cleanly
    _panel.BindUnified((SwivelComponent)null!);
    Assert.That(_panel.IsOpen, Is.False);

    // No mechanism context on Connection tab
    _panel.BindUnified((MechanismSwitch?)null, SwivelPanelTab.Connection);
    Assert.That(_panel.IsOpen, Is.True);
    Assert.That(_panel.panelRoot!.GetComponentInChildren<Text>(true), Is.Not.Null);

    // Switch to Config tab -> NoMechanismContext message
    FindButtonByText(_panel.panelRoot!, "Config").onClick.Invoke();
    Assert.That(
      _panel.panelRoot!.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("No valid swivel")),
      Is.True);

    // Mechanism switch with no swivel -> NoSwivelSelected message
    var (_, unlinkedSwitch) = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, targetSwivelId: 0);
    _panel.NearbySwivelsProvider = _ => new List<SwivelComponent>();
    _panel.SwivelResolverProvider = _ => null;
    _panel.BindUnified(unlinkedSwitch, SwivelPanelTab.Config);
    Assert.That(
      _panel.panelRoot!.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("No swivel is connected")),
      Is.True);

    // Mechanism switch with missing swivel id -> SwivelUnavailable message
    var (_, brokenSwitch) = CreateMechanismSwitch(Vector3.zero, MechanismAction.SwivelActivateMode, targetSwivelId: 999);
    _panel.BindUnified(brokenSwitch, SwivelPanelTab.Config);
    Assert.That(
      _panel.panelRoot!.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("unavailable")),
      Is.True);

    // Direct BindTo(valid swivel) opens on Config tab
    var (_, directSwivel) = CreateSwivel(77, Vector3.zero);
    _panel.BindTo(directSwivel);
    Assert.That(_panel.IsOpen, Is.True);
    Assert.That(_panel.State.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));

    // Escape on same frame does not close
    _panel.GetKeyDownProvider = key => key == KeyCode.Escape;
    _unity.StepUpdate(0.016f);
    Assert.That(_panel.IsOpen, Is.True);

    // Escape while Console is visible does not close
    _panel.IsConsoleVisibleProvider = () => true;
    _unity.StepUpdate(0.016f);
    Assert.That(_panel.IsOpen, Is.True);

    // Escape on later frame with console closed hides panel
    _panel.IsConsoleVisibleProvider = () => false;
    _unity.StepUpdate(0.016f);
    Assert.That(_panel.IsOpen, Is.False);

    // JoyButtonB closes panel too
    _panel.GetKeyDownProvider = _ => false;
    _panel.BindTo(directSwivel);
    _unity.StepUpdate(0.016f);
    _panel.GetJoyButtonDownProvider = btn => btn == "JoyButtonB";
    _unity.StepUpdate(0.016f);
    Assert.That(_panel.IsOpen, Is.False);

    // Close button in Header hides panel
    _panel.GetJoyButtonDownProvider = _ => false;
    _panel.BindTo(directSwivel);
    FindButtonByText(_panel.panelRoot!, "Close").onClick.Invoke();
    Assert.That(_panel.IsOpen, Is.False);

    // OnDestroy cleans up dedicated CanvasRoot
    var canvasRoot = _panel.CanvasRoot;
    Assert.That(canvasRoot != null, Is.True);
    UnityEngine.Object.Destroy(_hostGo);
    Assert.That(canvasRoot == null, Is.True);
  }

  [Test]
  public void VehicleGuiListComponent_RowSpacerAndSearchControls_WorkHeadlessly()
  {
    var parent = new GameObject("ListParent", typeof(RectTransform));
    var state = new GuiListState(sortAscending: true);
    var rebuildCount = 0;

    var search = VehicleGuiListComponent.CreateListControls(
      parent.transform,
      state,
      "Sort: Distance",
      "Search items...",
      () => rebuildCount++);

    Assert.That(search != null, Is.True);
    search!.onValueChanged.Invoke("alpha");
    Assert.That(state.SearchQuery, Is.EqualTo("alpha"));
    Assert.That(rebuildCount, Is.EqualTo(1));

    // Duplicate query does not trigger redundant rebuild
    search.onValueChanged.Invoke("  alpha ");
    Assert.That(rebuildCount, Is.EqualTo(1));

    var sortBtn = parent.GetComponentInChildren<Button>(true);
    Assert.That(sortBtn != null, Is.True);
    sortBtn!.onClick.Invoke();
    Assert.That(state.SortAscending, Is.False);
    Assert.That(rebuildCount, Is.EqualTo(2));

    var row = VehicleGuiListComponent.CreateHorizontalRow(parent.transform, 40f);
    VehicleGuiListComponent.AddActionSpacer(row);
    Assert.That(row.Find("ActionSpacer"), Is.Not.Null);
  }

  [Test]
  public void WoodpanelFactory_AndDefaultPlatformBoundaries_WorkSafelyWhenValheimStaticsAreNull()
  {
    var host = new GameObject("DefaultBoundariesHost");
    var panel = host.AddComponent<SwivelUIPanelComponentIntegration>();
    panel.WoodpanelFactoryProvider = parent =>
    {
      var go = new GameObject("CustomWoodpanel", typeof(RectTransform), typeof(Image));
      go.transform.SetParent(parent, false);
      ((RectTransform)go.transform).sizeDelta = new Vector2(980f, 760f);
      return go;
    };

    // Exercise default providers safely when Valheim statics (GUIManager, ZInput, Console, Game) are null
    SwivelUIPanelComponentIntegration.Init();
    panel.BindUnified((MechanismSwitch?)null, SwivelPanelTab.Connection);
    _unity.StepUpdate(0.016f);
    _unity.StepUpdate(0.016f);
    Assert.That(panel.IsOpen, Is.True);

    panel.OnDisable();
    UnityEngine.Object.Destroy(host);
  }
}
