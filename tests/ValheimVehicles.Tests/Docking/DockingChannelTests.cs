using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class DockingChannelTests
{
  private DockingTestScope _scope = null!;
  private UnityTestHarness _harness => _scope.Harness;

  private static readonly FieldInfo ZdoUidField =
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo NvZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNviewField =
    typeof(VehicleStationComponent).GetField("_nview", BindingFlags.Instance | BindingFlags.NonPublic)!;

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
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleStationDockRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    VehicleDockRPC.ResetForTests();
    VehicleStationUIPanel.ResetInstanceForTests();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleStationDockRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    VehicleDockRPC.ResetForTests();
    VehicleStationUIPanel.ResetInstanceForTests();
    _scope.Dispose();
  }

  // -------------------------------------------------------------------------
  // Pure C# 9.0 DockingChannelCore unit tests
  // -------------------------------------------------------------------------

  [Test]
  public void ParseChannels_NullOrEmptyOrSeparatorsOnly_FallsBackToDefault()
  {
    Assert.That(DockingChannelCore.ParseChannels(null), Is.EqualTo(new[] { "default" }));
    Assert.That(DockingChannelCore.ParseChannels(""), Is.EqualTo(new[] { "default" }));
    Assert.That(DockingChannelCore.ParseChannels("   , ; | \n "), Is.EqualTo(new[] { "default" }));
    Assert.That(DockingChannelCore.NormalizeChannelsString("  "), Is.EqualTo("default"));
  }

  [Test]
  public void ParseChannels_MultipleSeparatorsAndDuplicates_DeduplicatesCaseInsensitively()
  {
    var parsed = DockingChannelCore.ParseChannels("ClanA, trade-hub; clana | DEFAULT\nPort1");
    Assert.That(parsed, Is.EqualTo(new[] { "ClanA", "trade-hub", "default", "Port1" }));
    Assert.That(
      DockingChannelCore.NormalizeChannelsString("ClanA, trade-hub; clana | DEFAULT"),
      Is.EqualTo("ClanA, trade-hub, default"));
  }

  [Test]
  public void NormalizeChannelName_StripsSeparatorsAndEnforcesMaxLength()
  {
    var longName = new string('a', StationDockConstants.MaxDockChannelLength + 10);
    var normalized = DockingChannelCore.NormalizeChannelName($"  {longName}  ");
    Assert.That(normalized.Length, Is.EqualTo(StationDockConstants.MaxDockChannelLength));
    Assert.That(DockingChannelCore.NormalizeChannelName("foo,bar;baz|qux\r\n"), Is.EqualTo("foobarbazqux"));
    Assert.That(DockingChannelCore.NormalizeChannelName("  , ; | "), Is.EqualTo(string.Empty));
    Assert.That(DockingChannelCore.NormalizeChannelName("DeFaUlT"), Is.EqualTo("default"));
  }

  [Test]
  public void ParseChannels_AndFormatChannels_RespectMaxDockChannelsCap()
  {
    var many = new List<string>();
    for (var i = 0; i < StationDockConstants.MaxDockChannels + 5; i++)
    {
      many.Add($"ch{i}");
    }

    var parsed = DockingChannelCore.ParseChannels(string.Join(",", many));
    Assert.That(parsed.Count, Is.EqualTo(StationDockConstants.MaxDockChannels));

    var formatted = DockingChannelCore.FormatChannels(many);
    Assert.That(formatted.Split(',').Length, Is.EqualTo(StationDockConstants.MaxDockChannels));
    Assert.That(DockingChannelCore.FormatChannels(null), Is.EqualTo("default"));
    Assert.That(DockingChannelCore.FormatChannels(new[] { "", "  " }), Is.EqualTo("default"));
  }

  [Test]
  public void HasSharedChannel_EvaluatesOverlapCaseInsensitivelyAndRejectsDisjoint()
  {
    Assert.That(DockingChannelCore.HasSharedChannel((string?)null, (string?)null), Is.True);
    Assert.That(DockingChannelCore.HasSharedChannel("default", ""), Is.True);
    Assert.That(DockingChannelCore.HasSharedChannel("clan-alpha", "default"), Is.False);
    Assert.That(DockingChannelCore.HasSharedChannel("clan-alpha, trade", "TRADE, harbor"), Is.True);
    Assert.That(DockingChannelCore.HasSharedChannel("alpha, beta", "gamma, delta"), Is.False);
    Assert.That(
      DockingChannelCore.HasSharedChannel(new[] { "alpha", "beta" }, new[] { "BETA" }),
      Is.True);
    Assert.That(
      DockingChannelCore.HasSharedChannel((IReadOnlyList<string>?)null, new[] { "default" }),
      Is.True);
  }

  [Test]
  public void AddAndRemoveChannel_PreservesOrderDeduplicatesAndFallsBackToDefault()
  {
    var added = DockingChannelCore.AddChannel("clan-alpha", "trade-hub");
    Assert.That(added, Is.EqualTo("clan-alpha, trade-hub"));

    var dup = DockingChannelCore.AddChannel(added, "CLAN-ALPHA");
    Assert.That(dup, Is.EqualTo("clan-alpha, trade-hub"));

    var emptyAdd = DockingChannelCore.AddChannel(added, "  ");
    Assert.That(emptyAdd, Is.EqualTo("clan-alpha, trade-hub"));

    var removedOne = DockingChannelCore.RemoveChannel(added, "clan-alpha");
    Assert.That(removedOne, Is.EqualTo("trade-hub"));

    var removedEmpty = DockingChannelCore.RemoveChannel(removedOne, " ");
    Assert.That(removedEmpty, Is.EqualTo("trade-hub"));

    var removedLast = DockingChannelCore.RemoveChannel(removedOne, "TRADE-HUB");
    Assert.That(removedLast, Is.EqualTo("default"));
  }

  // -------------------------------------------------------------------------
  // Query & List Core channel tests
  // -------------------------------------------------------------------------

  [Test]
  public void StationDockQueryCore_ChannelMismatch_BlocksHotkeyAndPrefersCompatibleDock()
  {
    var mismatched = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Station,
      TargetId = "st_hostile",
      DisplayName = "Hostile Dock",
      DistanceMeters = 5f,
      IsInRange = true,
      DockChannels = "hostile-only",
      IsChannelCompatible = false
    };

    var onlyMismatch = StationDockQueryCore.EvaluateHudAvailability(
      isDockingEnabled: true,
      isOnValidVehicle: true,
      isRailVehicle: false,
      currentPhase: StationDockPhase.Undocked,
      dockedTargetName: null,
      hasParentDockedChildren: false,
      dockedChildCount: 0,
      requireDockClampOnVehicle: false,
      vehicleHasDockClamp: true,
      candidates: new[] { mismatched });

    Assert.That(onlyMismatch.Availability, Is.EqualTo(StationDockAvailability.ChannelMismatch));
    Assert.That(onlyMismatch.CanTriggerHotkey, Is.False);
    Assert.That(
      StationDockQueryCore.FormatHudPromptText(onlyMismatch, "Space"),
      Is.EqualTo("Hostile Dock — Docking Channel Mismatch"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(
        isDockedHere: false,
        currentPhase: StationDockPhase.Undocked,
        isDockedElsewhere: false,
        requireDockClampOnVehicle: false,
        hasDockClamp: true,
        isFabricating: false,
        isOccupied: false,
        isInRange: true,
        isChannelCompatible: false),
      Is.EqualTo("Channel Mismatch"));

    var mismatchedVehicleCandidate = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_99",
      IsInRange = true,
      HasDockClamp = true,
      IsChannelCompatible = false
    };
    Assert.That(StationDockQueryCore.CanStationDockCandidate(mismatchedVehicleCandidate, true), Is.False);

    var compatible = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Station,
      TargetId = "st_friendly",
      DisplayName = "Friendly Dock",
      DistanceMeters = 12f,
      IsInRange = true,
      DockChannels = "clan-alpha",
      IsChannelCompatible = true
    };

    var withCompatible = StationDockQueryCore.EvaluateHudAvailability(
      isDockingEnabled: true,
      isOnValidVehicle: true,
      isRailVehicle: false,
      currentPhase: StationDockPhase.Undocked,
      dockedTargetName: null,
      hasParentDockedChildren: false,
      dockedChildCount: 0,
      requireDockClampOnVehicle: false,
      vehicleHasDockClamp: true,
      candidates: new[] { mismatched, compatible });

    Assert.That(withCompatible.Availability, Is.EqualTo(StationDockAvailability.Available));
    Assert.That(withCompatible.NearestCandidate?.TargetId, Is.EqualTo("st_friendly"));
    Assert.That(withCompatible.CanTriggerHotkey, Is.True);
  }

  [Test]
  public void StationDockListCore_SearchMatchesChannelName()
  {
    var candidates = new[]
    {
      new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Station,
        TargetId = "st_1",
        DisplayName = "Harbor North",
        DistanceMeters = 10f,
        DockChannels = "default"
      },
      new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Station,
        TargetId = "st_2",
        DisplayName = "Secret Base",
        DistanceMeters = 15f,
        DockChannels = "vikings-vip, trade"
      }
    };

    var state = new GuiListState(sortAscending: true);
    state.SetSearchQuery("vikings-vip");
    var filtered = StationDockListCore.FilterAndSort(candidates, state);
    Assert.That(filtered.Count, Is.EqualTo(1));
    Assert.That(filtered[0].TargetId, Is.EqualTo("st_2"));
  }

  // -------------------------------------------------------------------------
  // VehicleDockController & VehicleStationComponent NUnity integration tests
  // -------------------------------------------------------------------------

  [Test]
  public void BeginStationDock_BlocksMismatchedChannelAndAllowsSharedMultiChannel()
  {
    var station = CreateStation("st_port", "Port Station", Vector3.zero);
    var (_, _, dock) = CreateVehicleRig("Longship", 401, new Vector3(0f, 0f, 10f));

    // Default channel is "default" on both -> allowed.
    Assert.That(station.DockChannels, Is.EqualTo("default"));
    Assert.That(dock.DockChannels, Is.EqualTo("default"));

    // Restrict station to private channel -> hostile vehicle on "default" is rejected.
    station.ApplyDockChannels("clan-alpha", persistToZdo: false);
    Assert.That(station.GetDockChannels(), Is.EqualTo(new[] { "clan-alpha" }));

    var denied = dock.BeginStationDock(station, -1, 90, out var reason);
    Assert.That(denied, Is.False);
    Assert.That(reason, Is.EqualTo(StationDockFailureReason.ChannelMismatch));
    Assert.That(dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.ChannelMismatch));
    Assert.That(
      VehicleDockController.FormatFailureReason(StationDockFailureReason.ChannelMismatch),
      Does.Contain("channel mismatch").IgnoreCase);

    // Station UI candidate builder also flags mismatch and blocks TryDockVehicleAtStation.
    var stationCandidates = VehicleDockController.BuildStationVehicleCandidates(station, 30f);
    Assert.That(stationCandidates.Count, Is.EqualTo(1));
    Assert.That(stationCandidates[0].IsChannelCompatible, Is.False);
    Assert.That(stationCandidates[0].StatusBadge, Is.EqualTo("Channel Mismatch"));
    Assert.That(VehicleDockController.TryDockVehicleAtStation(401, "st_port", out var err), Is.False);
    Assert.That(err, Does.Contain("channel mismatch").IgnoreCase);

    // Multi-channel overlap (case-insensitive) -> allowed!
    station.ApplyDockChannels("clan-alpha, trade-hub", persistToZdo: false);
    dock.ApplyDockChannels("private-boat, TRADE-HUB", persistToZdo: false);
    Assert.That(dock.GetDockChannels(), Is.EqualTo(new[] { "private-boat", "TRADE-HUB" }));

    var allowed = dock.BeginStationDock(station, -1, 90, out var okReason);
    Assert.That(allowed, Is.True);
    Assert.That(okReason, Is.EqualTo(StationDockFailureReason.None));
  }

  [Test]
  public void BeginVehicleTether_BlocksHijackOnMismatchedChannelAndAllowsSharedChannel()
  {
    var (_, parentVm, parentDock) = CreateVehicleRig("HostileShip", 501, Vector3.zero);
    var (_, _, childDock) = CreateVehicleRig("ProtectedBoat", 502, new Vector3(0f, 0f, 6f));

    parentDock.ApplyDockChannels("hostile", persistToZdo: false);
    childDock.ApplyDockChannels("guild-vault", persistToZdo: false);

    // Hostile ship cannot tether or pull protected boat.
    var blocked = childDock.BeginVehicleTether(parentVm, -1, out var reason);
    Assert.That(blocked, Is.False);
    Assert.That(reason, Is.EqualTo(StationDockFailureReason.ChannelMismatch));

    var candidates = parentDock.BuildDockCandidates(25f);
    Assert.That(candidates.Count, Is.EqualTo(1));
    Assert.That(candidates[0].IsChannelCompatible, Is.False);
    Assert.That(candidates[0].StatusBadge, Is.EqualTo("Channel Mismatch"));

    // Adding a shared channel allows tethering.
    childDock.ApplyDockChannels("guild-vault, fleet-1", persistToZdo: false);
    parentDock.ApplyDockChannels("hostile, FLEET-1", persistToZdo: false);

    var allowed = childDock.BeginVehicleTether(parentVm, -1, out var okReason);
    Assert.That(allowed, Is.True);
    Assert.That(okReason, Is.EqualTo(StationDockFailureReason.None));
  }

  [Test]
  public void DockChannels_PersistAndRestoreThroughZdoForVehicleAndStation()
  {
    var harmony = new Harmony($"com.valheimvehicles.tests.dockchannels.zdo.{Guid.NewGuid():N}");
    try
    {
      var getSessionId = AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID));
      if (getSessionId != null)
        harmony.Patch(getSessionId, prefix: new HarmonyMethod(typeof(DockingChannelTests), nameof(ReturnMockSessionId)));
      var zdoIsOwner = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner));
      if (zdoIsOwner != null)
        harmony.Patch(zdoIsOwner, prefix: new HarmonyMethod(typeof(DockingChannelTests), nameof(ReturnTrue)));
      var zdoIsValid = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid));
      if (zdoIsValid != null)
        harmony.Patch(zdoIsValid, prefix: new HarmonyMethod(typeof(DockingChannelTests), nameof(ReturnTrue)));
      var incDataRev = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
      if (incDataRev != null)
        harmony.Patch(incDataRev, prefix: new HarmonyMethod(typeof(DockingChannelTests), nameof(SkipMethod)));
      var incOwnerRev = AccessTools.Method(typeof(ZDO), "IncreaseOwnerRevision");
      if (incOwnerRev != null)
        harmony.Patch(incOwnerRev, prefix: new HarmonyMethod(typeof(DockingChannelTests), nameof(SkipMethod)));

      var (_, vm, dock) = CreateVehicleRig("ZdoBoat", 601, Vector3.zero);
      var vehicleZdo = AttachMockZdo(vm.gameObject, 601u, out var vehicleNview);
      vm.m_nview = vehicleNview;

      dock.ApplyDockChannels("clan-a, trade-b", persistToZdo: true);
      Assert.That(vehicleZdo.GetString(VehicleZdoVars.VehicleDockChannels, ""), Is.EqualTo("clan-a, trade-b"));

      // Simulate reload into fresh controller reading from the same ZDO.
      dock.ApplyDockChannels("default", persistToZdo: false);
      vehicleZdo.Set(VehicleZdoVars.VehicleDockChannels, "clan-a, trade-b");
      dock.RestoreFromZdo();
      Assert.That(dock.DockChannels, Is.EqualTo("clan-a, trade-b"));

      var station = CreateStation("st_zdo", "ZDO Station", new Vector3(10f, 0f, 0f));
      var stationZdo = AttachMockZdo(station.gameObject, 602u, out var stationNview);
      StationNviewField.SetValue(station, stationNview);

      station.ApplyDockChannels("harbor-1, guild-2", persistToZdo: true);
      Assert.That(stationZdo.GetString(RailZdoVars.StationDockChannels, ""), Is.EqualTo("harbor-1, guild-2"));
      Assert.That(station.DockChannels, Is.EqualTo("harbor-1, guild-2"));
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
    }
  }

  private static bool ReturnMockSessionId(ref long __result)
  {
    __result = 42L;
    return false;
  }

  private static bool ReturnTrue(ref bool __result)
  {
    __result = true;
    return false;
  }

  private static bool SkipMethod() => false;

  // -------------------------------------------------------------------------
  // UI & HUD channel tests
  // -------------------------------------------------------------------------

  [Test]
  public void VehicleUIPanelDockingTab_EditsChannelsAndBlocksMismatchedStationDockButton()
  {
    var station = CreateStation("st_ui", "Guild Pier", new Vector3(0f, 0f, 8f));
    station.ApplyDockChannels("guild-only", persistToZdo: false);
    var (_, vm, dock) = CreateVehicleRig("PlayerBoat", 701, Vector3.zero);

    var panelGo = new GameObject("TestVehicleUIPanel");
    var panel = panelGo.AddComponent<VehicleUIPanel>();
    panel.TargetVehicleResolverProvider = () => new VehicleTargetResolution<VehicleManager>(true, false, vm, string.Empty);
    panel.OpenPanel(VehicleGuiTab.Docking);

    var panelRootField = typeof(VehicleUIPanel).GetField("_panelRoot", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var panelRoot = (GameObject)panelRootField.GetValue(panel)!;

    // Mismatched station's Dock button should be disabled initially.
    var stationRow = FindNamedComponent<Transform>(panelRoot.transform, "DockTargetRow_st_ui");
    Assert.That(stationRow, Is.Not.Null);
    var dockBtn = stationRow!.GetComponentInChildren<Button>(true);
    Assert.That(dockBtn, Is.Not.Null);
    Assert.That(dockBtn!.interactable, Is.False);

    // Enter matching channel in DockChannelsInput and click Save.
    var input = FindNamedComponent<InputField>(panelRoot.transform, "DockChannelsInput");
    var saveBtn = FindNamedComponent<Button>(panelRoot.transform, "DockChannelsSaveButton");
    var resetBtn = FindNamedComponent<Button>(panelRoot.transform, "DockChannelsResetButton");
    Assert.That(input, Is.Not.Null);
    Assert.That(saveBtn, Is.Not.Null);
    Assert.That(resetBtn, Is.Not.Null);

    input!.onValueChanged.Invoke("default, guild-only");
    saveBtn!.onClick.Invoke();
    Assert.That(dock.DockChannels, Is.EqualTo("default, guild-only"));

    // After rebuild, the station Dock button is now enabled!
    var updatedRow = FindNamedComponent<Transform>(panelRoot.transform, "DockTargetRow_st_ui");
    var updatedDockBtn = updatedRow!.GetComponentInChildren<Button>(true);
    Assert.That(updatedDockBtn!.interactable, Is.True);

    // Clicking Reset restores "default".
    var resetBtnAfter = FindNamedComponent<Button>(panelRoot.transform, "DockChannelsResetButton");
    resetBtnAfter!.onClick.Invoke();
    Assert.That(dock.DockChannels, Is.EqualTo("default"));
  }

  [Test]
  public void VehicleStationUIPanel_AppliesAndResetsStationDockChannels()
  {
    var station = CreateStation("st_panel", "Harbor Station", Vector3.zero);
    var panel = VehicleStationUIPanel.EnsureInstance();
    panel.BlockInputProvider = _ => { };
    panel.OpenForStation("st_panel");

    var input = FindNamedComponent<InputField>(panel.PanelRoot!.transform, "StationDockChannelsInput");
    Assert.That(input, Is.Not.Null);
    input!.onValueChanged.Invoke("clan-1, alliance-2");

    panel.ApplyDockChannels(station);
    Assert.That(station.DockChannels, Is.EqualTo("clan-1, alliance-2"));

    panel.ResetDockChannels(station);
    Assert.That(station.DockChannels, Is.EqualTo("default"));
  }

  [Test]
  public void VehicleDockHudPrompt_ShowsChannelMismatchAndBlocksHotkey()
  {
    var station = CreateStation("st_hud", "Private Dock", new Vector3(0f, 0f, 8f));
    station.ApplyDockChannels("vip-only", persistToZdo: false);
    var (_, vm, _) = CreateVehicleRig("VisitorBoat", 801, Vector3.zero);

    var promptGo = new GameObject("TestHudPrompt");
    var prompt = promptGo.AddComponent<VehicleDockHudPrompt>();
    prompt.LocalPlayerVehicleProvider = () => vm;
    prompt.IsPilotingProvider = () => true;
    prompt.IsUiBlockingProvider = () => false;
    prompt.IsGamepadActiveProvider = () => false;
    prompt.KeyDownProvider = key => key == KeyCode.Space;
    prompt.KeyHeldProvider = _ => false;
    prompt.ButtonDownProvider = _ => false;
    prompt.ButtonHeldProvider = _ => false;
    prompt.TimeProvider = () => 1f;

    prompt.Tick(forcePoll: true);
    Assert.That(prompt.IsPromptVisible, Is.True);
    Assert.That(prompt.DisplayedText, Does.Contain("Private Dock"));
    Assert.That(prompt.DisplayedText, Does.Contain("Channel Mismatch"));
    Assert.That(prompt.TryProcessHotkey(vm), Is.False);
  }

  // -------------------------------------------------------------------------
  // Helpers
  // -------------------------------------------------------------------------

  private VehicleStationComponent CreateStation(string id, string name, Vector3 pos)
  {
    var go = new GameObject($"Station_{id}");
    go.transform.position = pos;
    var station = go.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, id);
    StationNameField.SetValue(station, name);
    VehicleStationComponent.ActiveById[id] = station;
    return station;
  }

  private (GameObject Go, VehicleManager Manager, VehicleDockController Dock) CreateVehicleRig(
    string name,
    int persistentId,
    Vector3 position)
  {
    var go = new GameObject(name);
    go.transform.position = position;

    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(go, body);
    body.position = position;
    body.rotation = Quaternion.identity;
    body.isKinematic = false;
    body.useGravity = true;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(go, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _harness.Registry.RegisterComponent(go, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, persistentId);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _harness.Registry.RegisterComponent(go, vm);
    mv.Manager = vm;
    vpc.Manager = vm;
    VehicleManager.VehicleInstances[persistentId] = vm;

    var clampGo = new GameObject($"{name}_Clamp");
    clampGo.transform.SetParent(go.transform, false);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    vpc.m_dockClamps.Add(clamp);

    var dock = go.AddComponent<VehicleDockController>();
    dock.Manager = vm;
    dock.WaterLevelProvider = _ => 0f;
    dock.GroundHeightProvider = _ => 0f;
    return (go, vm, dock);
  }

  private ZDO AttachMockZdo(GameObject go, uint zdoId, out ZNetView nview)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoUidField.SetValue(zdo, new ZDOID(1L, zdoId));

    nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    NvZdoField.SetValue(nview, zdo);
    _harness.Registry.RegisterComponent(go, nview);
    return zdo;
  }

  private static T? FindNamedComponent<T>(Transform root, string objectName) where T : Component
  {
    var all = root.GetComponentsInChildren<T>(true);
    for (var i = 0; i < all.Length; i++)
    {
      if (all[i] != null && string.Equals(all[i].gameObject.name, objectName, StringComparison.Ordinal))
      {
        return all[i];
      }
    }

    return null;
  }
}
