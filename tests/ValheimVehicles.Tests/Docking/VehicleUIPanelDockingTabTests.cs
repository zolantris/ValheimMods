using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class VehicleUIPanelDockingTabTests
{
  private DockingTestScope _scope = null!;
  private UnityTestHarness _harness => _scope.Harness;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VpcDockClampsField =
    typeof(VehiclePiecesController).GetField("m_dockClamps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo VpcAllCollidersField =
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true, enableUi: true, seedGameGlobals: true);
    DockingTestScope.EnsureDockingConfigBoundAndReset();
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleStationDockRegistry.Reset();
    VehicleStationUIPanel.ResetInstanceForTests();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleStationDockRegistry.Reset();
    VehicleStationUIPanel.ResetInstanceForTests();
    _scope.Dispose();
  }

  private VehicleManager CreateVehicle(string name, int id, Vector3 pos, int clampCount = 2)
  {
    var go = new GameObject(name);
    go.transform.position = pos;

    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(go, body);
    body.position = pos;
    body.rotation = Quaternion.identity;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(go, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _harness.Registry.RegisterComponent(go, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, id);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _harness.Registry.RegisterComponent(go, vm);
    mv.Manager = vm;
    vpc.Manager = vm;
    VehicleManager.VehicleInstances[id] = vm;

    for (var i = 0; i < clampCount; i++)
    {
      var clampGo = new GameObject($"{name}_Clamp_{i}");
      clampGo.transform.SetParent(go.transform, false);
      clampGo.transform.localPosition = new Vector3(i == 0 ? -2f : 2f, 0f, 0f);
      clampGo.AddComponent<VehicleDockClampComponent>().BindToVehicle(vpc);
    }

    return vm;
  }

  [Test]
  public void DockingTab_RendersStationsAndVehicles_ControllerRoles_YawSnap_ClampSelector_AndToasts()
  {
    // Setup 1 station and 2 vehicles
    var stGo = new GameObject("UiStation");
    stGo.transform.position = new Vector3(10f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_gui");
    StationNameField.SetValue(station, "Fjord Terminal");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_gui"] = station;

    var shipA = CreateVehicle("ShipA", 901, Vector3.zero, clampCount: 2);
    var shipB = CreateVehicle("ShipB", 902, new Vector3(12f, 0f, 0f), clampCount: 1);

    var panelGo = new GameObject("TestVehicleUIPanel");
    var panel = panelGo.AddComponent<VehicleUIPanel>();
    panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(true, false, shipA, string.Empty);

    panel.OpenPanel(VehicleGuiTab.Docking);
    Assert.That(panel.State.ActiveTab, Is.EqualTo(VehicleGuiTab.Docking));
    Assert.That(panel.State.DockingListState.SortAscending, Is.True);

    var canvasRootField = typeof(VehicleUIPanel).GetField("_canvasRoot", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var canvasRoot = (GameObject)canvasRootField.GetValue(panel)!;

    // Verify both station and nearby vehicle rows rendered
    var allTexts = canvasRoot.GetComponentsInChildren<Text>(true);
    var joinedText = string.Join("\n", System.Array.ConvertAll(allTexts, t => t.text ?? string.Empty));
    Assert.That(joinedText, Does.Contain("Fjord Terminal"));
    Assert.That(joinedText, Does.Contain("Vehicle #902"));
    Assert.That(joinedText, Does.Contain("Installed Dock Clamps: 2"));

    // Click "Pull Target (This = Controller)" -> ShipA stays Parent, ShipB moves as Child
    Button? pullBtn = null;
    foreach (var btn in canvasRoot.GetComponentsInChildren<Button>(true))
    {
      var label = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (label.Contains("Pull Target")) pullBtn = btn;
    }

    var snapDropdown = canvasRoot.GetComponentInChildren<Dropdown>(true);
    Assert.That(pullBtn, Is.Not.Null);
    Assert.That(snapDropdown, Is.Not.Null);
    Assert.That(snapDropdown!.options.Count, Is.EqualTo(StationDockConstants.WorldYawSnapOptions.Length));

    // Select 135° from dropdown
    var idx135 = StationDockAlignmentCore.GetWorldYawSnapOptionIndex(135);
    snapDropdown.onValueChanged.Invoke(idx135);
    Assert.That(DockingConfig.WorldYawSnapDegrees, Is.EqualTo(135));
    Assert.That(panel.State.StatusIsError, Is.False);
    Assert.That(panel.State.StatusMessage, Does.Contain("Saved"));

    pullBtn!.onClick.Invoke();
    Assert.That(shipA.GetOrAddDockController().CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(shipB.GetOrAddDockController().IsDockingOrDocked, Is.True);
    Assert.That(shipB.GetOrAddDockController().DockedParentVehicleId, Is.EqualTo(901));

    // Close panel resets DockingListState
    panel.State.DockingListState.SetSearchQuery("fjord");
    panel.State.DockingListState.ToggleSortDirection();
    panel.ClosePanel();
    Assert.That(panel.State.DockingListState.SearchQuery, Is.Empty);
    Assert.That(panel.State.DockingListState.SortAscending, Is.True);

    // No-vehicle state shows guidance card cleanly
    panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(false, false, null, "No vehicle");
    panel.OpenPanel(VehicleGuiTab.Docking);
    var noVehTexts = canvasRoot.GetComponentsInChildren<Text>(true);
    var noVehJoined = string.Join("\n", System.Array.ConvertAll(noVehTexts, t => t.text ?? string.Empty));
    Assert.That(noVehJoined, Does.Contain("Board or look at a vehicle"));

    // VehicleStationUIPanel shows Manage Docked Vehicle when a vehicle is docked at the station
    VehicleStationDockRegistry.RegisterStationDock("st_gui", 901);
    var stPanel = VehicleStationUIPanel.EnsureInstance();
    stPanel.BlockInputProvider = _ => { };
    stPanel.IsGamepadActiveProvider = () => false;
    var openedVehicleId = 0;
    stPanel.OpenDockedVehiclePanelProvider = id => openedVehicleId = id;
    stPanel.OpenForStation("st_gui");

    Button? manageDockedBtn = null;
    foreach (var btn in stPanel.CanvasRoot!.GetComponentsInChildren<Button>(true))
    {
      if ((btn.GetComponentInChildren<Text>()?.text ?? string.Empty).Contains("Manage Docked Vehicle"))
      {
        manageDockedBtn = btn;
        break;
      }
    }

    Assert.That(manageDockedBtn, Is.Not.Null);
    manageDockedBtn!.onClick.Invoke();
    Assert.That(openedVehicleId, Is.EqualTo(901));
  }

  [Test]
  public void DockingTab_ExercisesStationDockRealignUndock_ClampSelection_SortToggle_AndParentChildRelease()
  {
    var stGo = new GameObject("DockTabStation");
    stGo.transform.position = new Vector3(10f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_tab2");
    StationNameField.SetValue(station, "South Quay");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_tab2"] = station;

    var shipA = CreateVehicle("ShipA2", 911, Vector3.zero, clampCount: 2);
    var shipB = CreateVehicle("ShipB2", 912, new Vector3(12f, 0f, 0f), clampCount: 1);

    var panelGo = new GameObject("VehicleUiPanelHost2");
    var panel = panelGo.AddComponent<VehicleUIPanel>();
    panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(true, false, shipA, string.Empty);

    var rebuildMethod = typeof(VehicleUIPanel).GetMethod("RebuildContent", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    void Rebuild() => rebuildMethod.Invoke(panel, null);

    panel.OpenPanel(VehicleGuiTab.Docking);
    var canvasRoot = (GameObject)typeof(VehicleUIPanel).GetField("_canvasRoot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;

    Button? FindButton(string containsText)
    {
      foreach (var btn in canvasRoot.GetComponentsInChildren<Button>(true))
      {
        var label = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
        if (label.Contains(containsText)) return btn;
      }
      return null;
    }

    // 1. Toggle Sort field (Distance -> Name -> Distance)
    var sortToggle = FindButton("Sort: Distance");
    Assert.That(sortToggle, Is.Not.Null);
    sortToggle!.onClick.Invoke();
    Assert.That(FindButton("Sort: Name"), Is.Not.Null);
    FindButton("Sort: Name")!.onClick.Invoke();

    // 2. Select Clamp #2 then Auto
    FindButton("Clamp #2")!.onClick.Invoke();
    Assert.That(shipA.GetOrAddDockController().SelectedClampIndex, Is.EqualTo(1));
    FindButton("Auto (Nearest)")!.onClick.Invoke();
    Assert.That(shipA.GetOrAddDockController().SelectedClampIndex, Is.EqualTo(-1));

    // 3. Click "Dock at Nearest" -> docks at South Quay
    FindButton("Dock at Nearest")!.onClick.Invoke();
    var dockA = shipA.GetOrAddDockController();
    Assert.That(dockA.IsDockingOrDocked, Is.True);
    for (var i = 0; i < 120 && dockA.CurrentPhase != StationDockPhase.Docked; i++)
    {
      dockA.TickFixedUpdate(0.25f);
    }
    Assert.That(dockA.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(VehicleUIPanel.FormatDockStatusSummary(dockA), Does.Contain("Docked as Child"));

    // 4. Rebuild while docked -> shows Yaw Snap dropdown, Re-Align & Undock buttons
    Rebuild();
    var dockedDropdown = canvasRoot.GetComponentInChildren<Dropdown>(true);
    Assert.That(dockedDropdown, Is.Not.Null);
    dockedDropdown!.onValueChanged.Invoke(StationDockAlignmentCore.GetWorldYawSnapOptionIndex(225));
    Assert.That(DockingConfig.WorldYawSnapDegrees, Is.EqualTo(225));
    Assert.That(dockA.SnappedWorldYawDegrees, Is.EqualTo(225f).Within(0.01f));
    dockedDropdown = canvasRoot.GetComponentInChildren<Dropdown>(true);
    dockedDropdown!.onValueChanged.Invoke(StationDockAlignmentCore.GetWorldYawSnapOptionIndex(315));
    Assert.That(DockingConfig.WorldYawSnapDegrees, Is.EqualTo(315));
    Assert.That(dockA.SnappedWorldYawDegrees, Is.EqualTo(315f).Within(0.01f));
    for (var i = 0; i < 120 && dockA.CurrentPhase != StationDockPhase.Docked; i++)
    {
      dockA.TickFixedUpdate(0.25f);
    }
    Rebuild();
    var realignBtn = FindButton("Re-Align");
    Assert.That(realignBtn, Is.Not.Null);
    realignBtn!.onClick.Invoke();
    Assert.That(VehicleUIPanel.FormatDockStatusSummary(dockA), Does.Contain("Moving").Or.Contain("Rotating").Or.Contain("Docked"));

    // 5. Undock & Exit via button (enters guided ExitingDock -> Undocking -> Undocked)
    Assert.That(FindButton("Undock & Exit"), Is.Not.Null);
    FindButton("Undock & Exit")!.onClick.Invoke();
    Assert.That(dockA.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
    for (var i = 0; i < 80 && dockA.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dockA.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }

    // 6. Dock ShipA to ShipB as Child via "Dock to Target" -> then Release
    Rebuild();
    FindButton("Dock to Target")!.onClick.Invoke();
    Assert.That(dockA.IsDockingOrDocked, Is.True);
    Rebuild();
    FindButton("Release")!.onClick.Invoke();
    dockA.TickFixedUpdate(2f);

    // 7. Pull ShipB as Child -> ShipA becomes Parent -> shows "Release All Docked Vehicles" and row "Release"
    Rebuild();
    FindButton("Pull Target")!.onClick.Invoke();
    for (var i = 0; i < 120 && shipB.GetOrAddDockController().CurrentPhase != StationDockPhase.Docked; i++)
    {
      shipB.GetOrAddDockController().TickFixedUpdate(0.25f);
    }
    Rebuild();
    Assert.That(VehicleUIPanel.FormatDockStatusSummary(dockA), Does.Contain("Parent Controller"));
    var releaseAll = FindButton("Release All Docked Vehicles");
    Assert.That(releaseAll, Is.Not.Null);
    releaseAll!.onClick.Invoke();
    Assert.That(dockA.HasDockedChildren, Is.False);

    // 8. Empty search filter shows empty-state text
    panel.State.DockingListState.SetSearchQuery("zzzz_nomatch");
    panel.RebuildDockingTargetRows();
    var texts = canvasRoot.GetComponentsInChildren<Text>(true);
    Assert.That(System.Array.Exists(texts, t => (t.text ?? string.Empty).Contains("No Vehicle Stations")), Is.True);
  }

  [Test]
  public void FormatDockFailureReason_CoversAllFailureReasons()
  {
    foreach (StationDockFailureReason reason in System.Enum.GetValues(typeof(StationDockFailureReason)))
    {
      Assert.That(VehicleUIPanel.FormatDockFailureReason(reason), Is.Not.Empty);
    }
  }

  [Test]
  public void DockingTab_QuickActionAndYawButtons_PreventCutoff_AndShowMissingClampGuidance()
  {
    var stGo = new GameObject("LongNameStation");
    stGo.transform.position = new Vector3(6f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_29952");
    StationNameField.SetValue(station, "Vehicle Station _29952");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_29952"] = station;

    var shipNoClamps = CreateVehicle("ShipNoClamps", 931, Vector3.zero, clampCount: 0);

    var panelGo = new GameObject("DockCutoffPanelHost");
    var panel = panelGo.AddComponent<VehicleUIPanel>();
    panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(true, false, shipNoClamps, string.Empty);

    panel.OpenPanel(VehicleGuiTab.Docking);
    var canvasRoot = (GameObject)typeof(VehicleUIPanel).GetField("_canvasRoot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;

    // Dock at Nearest button fits full station name without cutoff and uses single-line best-fit text
    Button? dockNearestBtn = null;
    foreach (var btn in canvasRoot.GetComponentsInChildren<Button>(true))
    {
      var label = btn.GetComponentInChildren<Text>(true)?.text ?? string.Empty;
      if (label.Contains("Dock at Nearest")) dockNearestBtn = btn;
    }

    Assert.That(dockNearestBtn, Is.Not.Null);
    var nearestText = dockNearestBtn!.GetComponentInChildren<Text>(true)!;
    Assert.That(nearestText.text, Is.EqualTo("Dock at Nearest (Vehicle Station _29952)"));
    Assert.That(nearestText.resizeTextForBestFit, Is.True);
    Assert.That(nearestText.horizontalOverflow, Is.EqualTo(HorizontalWrapMode.Overflow));
    Assert.That(dockNearestBtn.GetComponent<LayoutElement>().preferredWidth, Is.GreaterThanOrEqualTo(420f));

    // World Yaw Snap dropdown lists Auto 90°, Auto 45°, and every 45° angle 0°..315° with readable sizing
    var yawDropdown = canvasRoot.GetComponentInChildren<Dropdown>(true);
    Assert.That(yawDropdown, Is.Not.Null);
    Assert.That(yawDropdown!.gameObject.name, Is.EqualTo("DockWorldYawSnapDropdown"));
    var optionTexts = System.Array.ConvertAll(yawDropdown.options.ToArray(), o => o.text);
    Assert.That(optionTexts, Is.EqualTo(new[]
    {
      "Auto (Nearest 90°)",
      "Auto (Nearest 45°)",
      "0°",
      "45°",
      "90°",
      "135°",
      "180°",
      "225°",
      "270°",
      "315°"
    }));
    Assert.That(yawDropdown.captionText.fontSize, Is.GreaterThanOrEqualTo(18));
    Assert.That(yawDropdown.captionText.resizeTextMinSize, Is.GreaterThanOrEqualTo(14));
    Assert.That(yawDropdown.itemText.fontSize, Is.GreaterThanOrEqualTo(18));
    Assert.That(yawDropdown.template.GetComponentInChildren<Toggle>(true).GetComponent<RectTransform>().sizeDelta.y, Is.GreaterThanOrEqualTo(38f));
    Assert.That(VehicleUIPanel.FormatWorldYawSnapOptionLabel(-90), Is.EqualTo("Auto (Nearest 90°)"));
    Assert.That(VehicleUIPanel.FormatWorldYawSnapOptionLabel(-45), Is.EqualTo("Auto (Nearest 45°)"));
    Assert.That(VehicleUIPanel.FormatWorldYawSnapOptionLabel(315), Is.EqualTo("315°"));

    // Missing dock clamp requirement is clearly surfaced in the header card
    var allTexts = canvasRoot.GetComponentsInChildren<Text>(true);
    var joined = string.Join("\n", System.Array.ConvertAll(allTexts, t => t.text ?? string.Empty));
    Assert.That(joined, Does.Contain("Installed Dock Clamps: 0"));
    Assert.That(joined, Does.Contain("Vehicle Dock Clamp is required"));

    // Very long station names truncate cleanly with ellipsis instead of clipping mid-word
    var truncated = VehicleUIPanel.FormatDockAtNearestButtonLabel("Super Ultra Long Harbor Terminal Name 123456789");
    Assert.That(truncated, Does.StartWith("Dock at Nearest ("));
    Assert.That(truncated, Does.Contain("...)"));
    Assert.That(VehicleUIPanel.FormatDockAtNearestButtonLabel(" "), Is.EqualTo("Dock at Nearest (Target)"));
    Assert.That(VehicleUIPanel.ComputeDockButtonWidth(null, 140f, 300f), Is.EqualTo(140f));
  }

  [Test]
  public void DockingTab_OpeningTabOnPreviouslyDockedSpawnedVehicle_ShowsDockedWithoutJumping()
  {
    var stGo = new GameObject("DockedSpawnStation");
    stGo.transform.position = new Vector3(30f, 2f, -10f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_spawn_ui");
    StationNameField.SetValue(station, "Iron Harbor");
    station.ApplyDockOffset(new Vector3(0f, 0f, 4f), persistToZdo: false);
    VehicleStationComponent.ActiveById["st_spawn_ui"] = station;

    var exactDockPos = new Vector3(30f, 2f, -6f);
    var exactDockRot = Quaternion.Euler(0f, 90f, 0f);

    var ship = CreateVehicle("DockedSpawnShip", 941, exactDockPos, clampCount: 1);
    ship.transform.rotation = exactDockRot;
    ship.MovementController!.m_body.position = exactDockPos;
    ship.MovementController.m_body.rotation = exactDockRot;

    var uid = new ZDOID(941L, 1u);
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(zdo, uid);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nv, zdo);
    ship.m_nview = nv;

    var harmony = new Harmony($"com.valheimvehicles.tests.docktabspawn.{System.Guid.NewGuid():N}");
    try
    {
      harmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
        prefix: new HarmonyMethod(typeof(VehicleUIPanelDockingTabTests), nameof(ReturnTruePrefix)));
      harmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)),
        prefix: new HarmonyMethod(typeof(VehicleUIPanelDockingTabTests), nameof(ReturnTruePrefix)));
      harmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }),
        prefix: new HarmonyMethod(typeof(VehicleUIPanelDockingTabTests), nameof(NoOpPrefix)));
      harmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), new[] { typeof(Quaternion) }),
        prefix: new HarmonyMethod(typeof(VehicleUIPanelDockingTabTests), nameof(NoOpPrefix)));
      harmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"),
        prefix: new HarmonyMethod(typeof(VehicleUIPanelDockingTabTests), nameof(NoOpPrefix)));

      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.DockedStationId, "st_spawn_ui");
      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.DockedPosition, exactDockPos);
      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.DockedWorldYaw, 90f);
      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.StationDockedNoDamage, true);

      // Vehicle spawns -> InitializeDockController restores docked state BEFORE opening any UI
      ship.InitializeDockController();
      Assert.That(ship.DockController, Is.Not.Null);
      Assert.That(ship.DockController!.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(ship.IsDocked(), Is.True);
      Assert.That(ship.MovementController.m_body.isKinematic, Is.True);

      // Opening the Docking Tab must show Docked immediately and NEVER trigger a jump or re-approach
      var panelGo = new GameObject("DockedSpawnPanelHost");
      var panel = panelGo.AddComponent<VehicleUIPanel>();
      panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(true, false, ship, string.Empty);
      panel.OpenPanel(VehicleGuiTab.Docking);

      Assert.That(ship.DockController.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(ship.DockController.IsEnteringDock, Is.False);
      Assert.That(Vector3.Distance(ship.MovementController.m_body.position, exactDockPos), Is.LessThan(0.001f));
      Assert.That(Quaternion.Angle(ship.MovementController.m_body.rotation, exactDockRot), Is.LessThan(0.01f));

      ship.DockController.TickFixedUpdate(0.02f);
      _scope.RigidbodyModule!.SimulateStep();
      Assert.That(ship.DockController.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(Vector3.Distance(ship.MovementController.m_body.position, exactDockPos), Is.LessThan(0.001f));

      var canvasRoot = (GameObject)typeof(VehicleUIPanel).GetField("_canvasRoot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
      var texts = canvasRoot.GetComponentsInChildren<Text>(true);
      var joined = string.Join("\n", System.Array.ConvertAll(texts, t => t.text ?? string.Empty));
      Assert.That(joined, Does.Contain("Docked as Child at Iron Harbor"));
    }
    finally
    {
      ZDOExtraData.Release(zdo, uid);
      harmony.UnpatchAll(harmony.Id);
    }
  }

  private static bool ReturnTruePrefix(ref bool __result) { __result = true; return false; }
  private static bool NoOpPrefix() => false;
}
