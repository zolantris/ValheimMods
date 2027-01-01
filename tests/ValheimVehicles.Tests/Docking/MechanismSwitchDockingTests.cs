using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class MechanismSwitchDockingTests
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
    VehiclePowerConfigBridge.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleStationDockRegistry.Reset();
    VehiclePowerConfigBridge.Reset();
    _scope.Dispose();
  }

  private (GameObject Go, VehicleManager Manager, VehiclePiecesController Pieces, Rigidbody Body, VehicleDockController Dock)
    CreateVehicle(string name, int id, Vector3 pos)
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

    var clampGo = new GameObject($"{name}_Clamp");
    clampGo.transform.SetParent(go.transform, false);
    clampGo.AddComponent<VehicleDockClampComponent>().BindToVehicle(vpc);

    var dock = vm.GetOrAddDockController();
    return (go, vm, vpc, body, dock);
  }

  private static readonly FieldInfo SwitchCustomConfigField =
    typeof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>)
      .GetField("_customConfig", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private MechanismSwitch CreateSwitch(Transform? parent = null)
  {
    var swGo = new GameObject("MechanismSwitch");
    if (parent != null) swGo.transform.SetParent(parent, false);
    var sync = (MechanismSwitchConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitchConfigSync));
    SwitchCustomConfigField.SetValue(sync, new MechanismSwitchCustomConfig());
    _harness.Registry.RegisterComponent(swGo, sync);

    var sw = (MechanismSwitch)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitch));
    sw.prefabConfigSync = sync;
    sw.hasInitPrefabConfigSync = true;
    _harness.Registry.RegisterComponent(swGo, sw);
    return sw;
  }

  [Test]
  public void MechanismSwitch_DefaultsToNoneDisabled_ClickDoesNothing_AndHoverShowsDisabled()
  {
    Assert.That(VehiclePowerConfigBridge.MechanismSwitchDefaultAction, Is.EqualTo(MechanismAction.None));

    var sw = CreateSwitch();
    Assert.That(sw.SelectedAction, Is.EqualTo(MechanismAction.None));

    var humanoid = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    Assert.That(sw.OnPressHandler(humanoid), Is.False);

    var hover = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.None,
      CurrentActionPrefix = "[E]",
      ActionLabel = "None",
      AltActionLabel = "[Alt+E] Configure Switch"
    });
    Assert.That(hover, Does.Contain("Disabled"));
    Assert.That(hover, Does.Contain("Configure Switch"));
  }

  [Test]
  public void MechanismSwitchCustomConfig_RoundTripsDockRoleAndTargetStationIdViaZPackage()
  {
    var original = new MechanismSwitchCustomConfig
    {
      SelectedAction = MechanismAction.VehicleDock,
      TargetSwivelId = 0,
      DockRole = VehicleDockRole.Parent,
      TargetStationId = "st_alpha"
    };

    var pkg = new ZPackage();
    original.Serialize(pkg);
    var restored = new MechanismSwitchCustomConfig().Deserialize(pkg);

    Assert.That(restored.SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
    Assert.That(restored.DockRole, Is.EqualTo(VehicleDockRole.Parent));
    Assert.That(restored.TargetStationId, Is.EqualTo("st_alpha"));
    Assert.That(restored.GetStableHashCode(), Is.EqualTo(original.GetStableHashCode()));
  }

  [Test]
  public void MechanismSwitch_DockRoleChild_DockRoleParent_AndBoundStation_RouteThroughUnifiedDockController()
  {
    var shipA = CreateVehicle("ShipA", 701, Vector3.zero);
    var shipB = CreateVehicle("ShipB", 702, new Vector3(10f, 0f, 0f));

    var stGo = new GameObject("BoundStation");
    stGo.transform.position = new Vector3(8f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_bound");
    StationNameField.SetValue(station, "Bound Pier");
    station.ApplyDockOffset(Vector3.zero, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_bound"] = station;

    var messages = new List<string>();
    var sw = CreateSwitch(shipA.Go.transform);
    sw.PlayerMessageHandler = m => messages.Add(m);
    sw.SelectedAction = MechanismAction.VehicleDock;

    // 1. Bound TargetStationId -> docks ShipA specifically at st_bound
    sw.TargetStationId = "st_bound";
    sw.DockRole = VehicleDockRole.Child;
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.DockedStationId, Is.EqualTo("st_bound"));
    Assert.That(shipA.Dock.IsDockingOrDocked, Is.True);

    // Flipping again undocks in place (Undocking -> Undocked)
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));
    for (var i = 0; i < 80 && shipA.Dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      shipA.Dock.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }

    // 2. Parent role (unbound station) -> ShipA stays stationary as Parent, pulls ShipB as Child!
    sw.TargetStationId = string.Empty;
    sw.DockRole = VehicleDockRole.Parent;
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(shipA.Body.isKinematic, Is.False);
    Assert.That(shipB.Dock.IsDockingOrDocked, Is.True);
    Assert.That(shipB.Dock.DockedParentVehicleId, Is.EqualTo(701));

    // Complete docking of ShipB, then flipping Parent switch again releases docked children!
    for (var i = 0; i < 120 && shipB.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      shipB.Dock.TickFixedUpdate(0.25f);
    }
    Assert.That(shipA.Dock.HasDockedChildren, Is.True);
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.HasDockedChildren, Is.False);
    shipB.Dock.TickFixedUpdate(2f);

    // 3. Bound missing station returns false with failure message
    sw.TargetStationId = "st_missing";
    sw.DockRole = VehicleDockRole.Child;
    Assert.That(sw.TriggerDockSequence(), Is.False);

    // 4. Unbound Child role docks to nearest Station, then after removing station docks to nearest Vehicle!
    // Return ShipB to its starting distance (10m) so st_bound (8m) is genuinely the closer target.
    shipB.Body.position = new Vector3(10f, 0f, 0f);
    shipB.Go.transform.position = new Vector3(10f, 0f, 0f);
    sw.TargetStationId = string.Empty;
    sw.DockRole = VehicleDockRole.Child;
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.DockedStationId, Is.EqualTo("st_bound"));
    Assert.That(sw.TriggerDockSequence(), Is.True);
    shipA.Dock.TickFixedUpdate(2f);

    VehicleStationComponent.ActiveById.Remove("st_bound");
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(shipA.Dock.DockedParentVehicleId, Is.EqualTo(702));
    Assert.That(sw.TriggerDockSequence(), Is.True);
    shipA.Dock.TickFixedUpdate(2f);

    // 5. No targets in range -> returns false cleanly for both Child and Parent roles
    VehicleManager.VehicleInstances.Remove(702);
    Assert.That(sw.TriggerDockSequence(), Is.False);
    sw.DockRole = VehicleDockRole.Parent;
    Assert.That(sw.TriggerDockSequence(), Is.False);

    // 6. MechanismSwitchCustomConfig serialization, ZDO Load/Save, ApplyFrom/ApplyTo & legacy 2-int ZPackage
    var cfg = new MechanismSwitchCustomConfig
    {
      SelectedAction = MechanismAction.VehicleDock,
      TargetSwivelId = 42,
      DockRole = VehicleDockRole.Parent,
      TargetStationId = "st_saved"
    };
    Assert.That(cfg.Config, Is.SameAs(cfg));
    Assert.That(cfg.GetStableHashCode(), Is.Not.EqualTo(0));

    var pkg = new ZPackage();
    cfg.Serialize(pkg);
    var roundTripped = cfg.Deserialize(pkg);
    Assert.That(roundTripped.SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
    Assert.That(roundTripped.TargetSwivelId, Is.EqualTo(42));
    Assert.That(roundTripped.DockRole, Is.EqualTo(VehicleDockRole.Parent));
    Assert.That(roundTripped.TargetStationId, Is.EqualTo("st_saved"));

    // Legacy 2-int ZPackage (before DockRole & TargetStationId) defaults to Child + ""
    var legacyPkg = new ZPackage();
    legacyPkg.Write((int)MechanismAction.VehicleDock);
    legacyPkg.Write(7);
    var legacy = cfg.Deserialize(legacyPkg);
    Assert.That(legacy.DockRole, Is.EqualTo(VehicleDockRole.Child));
    Assert.That(legacy.TargetStationId, Is.Empty);

    // ApplyFrom / ApplyTo + IMechanismSwitchConfig interface properties
    var copy = new MechanismSwitchCustomConfig();
    IMechanismSwitchConfig iface = cfg;
    Assert.That(iface.SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
    Assert.That(iface.TargetSwivelId, Is.EqualTo(42));
    Assert.That(iface.TargetSwivel, Is.Null);
    iface.TargetSwivel = null;
    Assert.That(iface.DockRole, Is.EqualTo(VehicleDockRole.Parent));
    Assert.That(iface.TargetStationId, Is.EqualTo("st_saved"));
    copy.ApplyFrom(cfg);
    Assert.That(copy.DockRole, Is.EqualTo(VehicleDockRole.Parent));
    Assert.That(copy.TargetStationId, Is.EqualTo("st_saved"));
    var targetCfg = new MechanismSwitchCustomConfig();
    copy.ApplyTo(targetCfg);
    Assert.That(targetCfg.TargetStationId, Is.EqualTo("st_saved"));

    // ZDO Save & Load round-trip for MechanismSwitchCustomConfig (including invalid role & action fallbacks)
    var zdoHarmony = new HarmonyLib.Harmony($"com.valheimvehicles.tests.swzdo.{System.Guid.NewGuid():N}");
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(9991L, 42u);
    try
    {
      zdoHarmony.Patch(HarmonyLib.AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"),
        prefix: new HarmonyLib.HarmonyMethod(typeof(MechanismSwitchDockingTests), nameof(SkipZdoMethod)));

      cfg.TargetSwivelId = 42;
      cfg.Save(zdo, cfg, null);
      var loaded = cfg.Load(zdo, cfg, null);
      Assert.That(loaded.SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
      Assert.That(loaded.TargetSwivelId, Is.EqualTo(42));
      Assert.That(loaded.DockRole, Is.EqualTo(VehicleDockRole.Parent));
      Assert.That(loaded.TargetStationId, Is.EqualTo("st_saved"));

      // Invalid action & role fallback cleanly to None & Child
      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.ToggleSwitchAction, "NotAnAction");
      zdo.Set(global::ValheimVehicles.Shared.Constants.VehicleZdoVars.Mechanism_Dock_Role, 999);
      var fallbackLoaded = cfg.Load(zdo, cfg, null);
      Assert.That(fallbackLoaded.SelectedAction, Is.EqualTo(MechanismAction.None));
      Assert.That(fallbackLoaded.DockRole, Is.EqualTo(VehicleDockRole.Child));
    }
    finally
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { }
      zdoHarmony.UnpatchAll(zdoHarmony.Id);
    }
  }

  private static bool SkipZdoMethod() => false;

  [Test]
  public void SwivelUIPanel_ShowsNoneDisabledFirst_AndRendersDockRoleAndTargetStationSelector()
  {
    var stGo = new GameObject("StationForSwitchUi");
    stGo.transform.position = new Vector3(12f, 0f, 0f);
    var station = stGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_ui_1");
    StationNameField.SetValue(station, "Harbor Alpha");
    VehicleStationComponent.ActiveById["st_ui_1"] = station;

    var sw = CreateSwitch();
    var panelGo = new GameObject("SwitchPanelHost");
    var panel = panelGo.AddComponent<SwivelUIPanelComponentIntegration>();
    panel.IsGamepadActiveProvider = () => false;
    panel.BlockInputProvider = _ => { };
    panel.IsMechanismValidProvider = _ => true;
    panel.NearbySwivelsProvider = _ => new List<SwivelComponent>();
    MechanismSwitchCustomConfig? committed = null;
    panel.CommitConnectionProvider = (_, cfg) => committed = cfg;

    panel.BindUnified(sw, SwivelPanelTab.Connection, isToggle: false);
    Assert.That(panel.IsOpen, Is.True);

    var buttons = panel.CanvasRoot!.GetComponentsInChildren<Button>(true);
    Button? vehicleDockBtn = null;
    var firstActionLabel = string.Empty;
    foreach (var btn in buttons)
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (string.IsNullOrEmpty(firstActionLabel) && txt.Contains("Disabled"))
      {
        firstActionLabel = txt;
      }
      if (txt.Contains("Vehicle Dock"))
      {
        vehicleDockBtn = btn;
      }
    }

    Assert.That(firstActionLabel, Does.Contain("Disabled"));
    Assert.That(vehicleDockBtn, Is.Not.Null);

    // Select Vehicle Dock mode -> right column renders Dock Role & Station picker
    vehicleDockBtn!.onClick.Invoke();

    var dockButtons = panel.CanvasRoot.GetComponentsInChildren<Button>(true);
    Button? bindStationBtn = null;
    Button? saveBtn = null;
    foreach (var btn in dockButtons)
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (txt == "Bind Station") bindStationBtn = btn;
      if (btn.gameObject.name == "FooterSaveButton") saveBtn = btn;
    }

    Assert.That(bindStationBtn, Is.Not.Null);
    Assert.That(saveBtn, Is.Not.Null);

    bindStationBtn!.onClick.Invoke();
    saveBtn!.onClick.Invoke();

    Assert.That(committed, Is.Not.Null);
    Assert.That(committed!.SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
    Assert.That(committed.TargetStationId, Is.EqualTo("st_ui_1"));
    Assert.That(committed.DockRole, Is.EqualTo(VehicleDockRole.Child));

    // Also test clearing bound station via Auto (Nearest) & toggling DockRole -> Parent
    Button? autoNearestBtn = null;
    foreach (var btn in panel.CanvasRoot.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (txt.Contains("Auto (Nearest")) autoNearestBtn = btn;
    }

    Assert.That(autoNearestBtn, Is.Not.Null);
    autoNearestBtn!.onClick.Invoke();

    Button? parentRoleBtn = null;
    Button? saveBtn2 = null;
    foreach (var btn in panel.CanvasRoot.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (txt.Contains("Parent (Pull")) parentRoleBtn = btn;
      if (btn.gameObject.name == "FooterSaveButton") saveBtn2 = btn;
    }

    Assert.That(parentRoleBtn, Is.Not.Null);
    parentRoleBtn!.onClick.Invoke();
    saveBtn2!.onClick.Invoke();
    Assert.That(committed!.DockRole, Is.EqualTo(VehicleDockRole.Parent));
    Assert.That(committed.TargetStationId, Is.Empty);
  }

  [Test]
  public void SwivelUnifiedPanel_DockSettings_ListsNearbyVehicles_ShowsBindVehicleAndNeedsClamp_AndTriggersBoundVehicle()
  {
    var ownShip = CreateVehicle("OwnShip", 801, Vector3.zero);
    var clampedVehicle = CreateVehicle("ClampedLand", 802, new Vector3(6f, 0f, 0f));
    var unclampedVehicle = CreateVehicle("BareBoat", 803, new Vector3(4f, 0f, 0f));
    unclampedVehicle.Pieces.m_dockClamps.Clear();

    var sw = CreateSwitch(ownShip.Go.transform);
    sw.SelectedAction = MechanismAction.VehicleDock;
    sw.DockRole = VehicleDockRole.Child;

    var panelGo = new GameObject("MechanismPanelVehicles");
    var panel = panelGo.AddComponent<SwivelUIPanelComponentIntegration>();
    panel.IsMechanismValidProvider = _ => true;
    panel.NearbySwivelsProvider = _ => new List<SwivelComponent>();
    MechanismSwitchCustomConfig? committed = null;
    panel.CommitConnectionProvider = (_, cfg) => committed = cfg;

    panel.BindUnified(sw, SwivelPanelTab.Connection, isToggle: false);
    Assert.That(panel.IsOpen, Is.True);

    Button? bindVehicleBtn = null;
    Button? needsClampBtn = null;
    Button? saveBtn = null;
    foreach (var btn in panel.CanvasRoot!.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (txt == "Bind Vehicle") bindVehicleBtn = btn;
      if (txt == "Needs Clamp") needsClampBtn = btn;
      if (btn.gameObject.name == "FooterSaveButton") saveBtn = btn;
    }

    Assert.That(bindVehicleBtn, Is.Not.Null);
    Assert.That(bindVehicleBtn!.interactable, Is.True);
    Assert.That(needsClampBtn, Is.Not.Null);
    Assert.That(needsClampBtn!.interactable, Is.False);
    Assert.That(saveBtn, Is.Not.Null);

    // Binding a vehicle persists vehicle_<id> and keeps Parent role button enabled.
    bindVehicleBtn.onClick.Invoke();
    saveBtn = null;
    foreach (var btn in panel.CanvasRoot.GetComponentsInChildren<Button>(true))
    {
      if (btn.gameObject.name == "FooterSaveButton") saveBtn = btn;
    }
    Assert.That(saveBtn, Is.Not.Null);
    saveBtn!.onClick.Invoke();
    Assert.That(committed, Is.Not.Null);
    Assert.That(committed!.TargetStationId, Is.EqualTo($"vehicle_{clampedVehicle.Manager.PersistentZdoId}"));

    Button? parentRoleBtn = null;
    foreach (var btn in panel.CanvasRoot.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<Text>()?.text ?? string.Empty;
      if (txt.Contains("Parent (Pull")) parentRoleBtn = btn;
    }
    Assert.That(parentRoleBtn, Is.Not.Null);
    Assert.That(parentRoleBtn!.interactable, Is.True);

    // Triggering MechanismSwitch with a bound vehicle works for both Child and Parent roles.
    sw.TargetStationId = "vehicle_802";
    sw.DockRole = VehicleDockRole.Child;
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(ownShip.Dock.DockedParentVehicleId, Is.EqualTo(802));
    Assert.That(sw.TriggerDockSequence(), Is.True);
    ownShip.Dock.TickFixedUpdate(2f);

    sw.DockRole = VehicleDockRole.Parent;
    Assert.That(sw.TriggerDockSequence(), Is.True);
    Assert.That(clampedVehicle.Dock.DockedParentVehicleId, Is.EqualTo(801));
    Assert.That(clampedVehicle.Dock.BeginUndock(clearZdo: false, immediate: true), Is.True);

    // Missing bound vehicle returns false cleanly.
    sw.TargetStationId = "vehicle_9999";
    Assert.That(sw.TriggerDockSequence(), Is.False);
    Assert.That(unclampedVehicle.Manager, Is.Not.Null);
  }
}
