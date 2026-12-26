using PowerSystem.Config;
using PowerSystem.Integrations;
using PowerSystem.RPC;
using PowerSystem.Components;
using PowerSystem.UI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.ModSupport;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using PowerSystem.Enums;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerHoverAndPanelTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelInstanceField =
    typeof(PowerSettingsUIPanel).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelRootField =
    typeof(PowerSettingsUIPanel).GetField("_panelRoot", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelActiveZdoField =
    typeof(PowerSettingsUIPanel).GetField("_activeZdo", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelDraftChannelField =
    typeof(PowerSettingsUIPanel).GetField("_draftChannel", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelNeedsRebuildField =
    typeof(PowerSettingsUIPanel).GetField("_needsRebuild", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PanelActiveTabField =
    typeof(PowerSettingsUIPanel).GetField("_activeTab", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static bool _fakeIsPlayer = true;
  private static int _playerEitrCount;
  private static int _playerMessages;
  private static bool _fakeZdoValid = true;
  private static int _requestUpdateNodeCalls;
  private static bool _throwOnRequestUpdate;
  private static int _blockInputCalls;
  private static Collider[] _overlapColliders = Array.Empty<Collider>();
  private static bool _fakeEscapePressed;
  private static float _fakeUnscaledDeltaTime = 0.016f;
  private static float _fakeFixedTime = 100f;
  private static bool _fakeReturnSimData;

  private object? _prevPlayer;
  private ConfigEntry<bool>? _prevAllowNearby;
  private Func<bool>? _prevBlockInput;
  private PowerSettingsUIPanel? _prevPanel;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.powerhoverpanel.{Guid.NewGuid():N}");

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_php_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    _prevAllowNearby = PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr;
    PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr = cfg.Bind("PowerSystem", "PowerSource_AllowNearbyFuelingWithEitr", false);
    _prevBlockInput = PowerSettingsUIPanel.ShouldBlockGameInputProvider;
    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevPanel = (PowerSettingsUIPanel?)PanelInstanceField.GetValue(null);

    _fakeIsPlayer = true;
    _playerEitrCount = 0;
    _playerMessages = 0;
    _fakeZdoValid = true;
    _requestUpdateNodeCalls = 0;
    _throwOnRequestUpdate = false;
    _blockInputCalls = 0;
    _overlapColliders = Array.Empty<Collider>();
    _fakeEscapePressed = false;
    _fakeUnscaledDeltaTime = 0.016f;
    _fakeFixedTime = 100f;
    _fakeReturnSimData = false;
    PowerHoverComponent.PendingFuelPromises.Clear();
    PowerHoverComponent.PendingFuelPromisesResolutions.Clear();
    PowerLocalization.Reset();
    PanelInstanceField.SetValue(null, null);

    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsPlayer)), nameof(GetIsPlayer));
    PatchPrefix(typeof(Player).GetMethod(nameof(Player.IsPlayer), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly), nameof(GetIsPlayer));
    PatchPrefix(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.GetInventory)), nameof(GetInventory));
    PatchAllOverloads(typeof(Inventory), nameof(Inventory.CountItems), nameof(CountItems));
    PatchAllOverloads(typeof(Inventory), "CountItemsByName", nameof(CountItems));
    PatchPrefix(AccessTools.Method(typeof(PowerHoverComponent), "RemoveItemsByName"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.Message)), nameof(AddMessage));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemRPC), nameof(PowerSystemRPC.Request_AddFuelToSource)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemRPC), nameof(PowerSystemRPC.Request_UpdatePowerNodeSettings)), nameof(RequestUpdateNode));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(GetZdoValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(GetZdoValid));
    PatchPrefix(AccessTools.Method(typeof(PowerSettingsUIPanel), "EnsurePanelCreated"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PowerSettingsUIPanel), "RebuildContent"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.BlockInput)), nameof(BlockInput));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.GetNodeSharingMode)), nameof(GetSharingMode));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.GetNodeChannel)), nameof(GetChannel));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.TryBuildPowerNetworkSimData)), nameof(TryBuildSimData_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float), typeof(int) }), nameof(OverlapSphere_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedTime)), nameof(GetFixedTime));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Time), nameof(Time.unscaledDeltaTime)), nameof(GetUnscaledDt));
    PatchPrefix(AccessTools.Method(typeof(Container), nameof(Container.GetInventory)), nameof(GetInventory));
    var inputType = AccessTools.TypeByName("UnityEngine.Input");
    if (inputType != null)
    {
      PatchPrefix(AccessTools.Method(inputType, "GetKeyDown", new[] { typeof(KeyCode) }), nameof(GetKeyDown_Prefix));
    }
  }

  [TearDown]
  public void TearDown()
  {
    PowerHoverComponent.PendingFuelPromises.Clear();
    PowerHoverComponent.PendingFuelPromisesResolutions.Clear();
    PowerLocalization.Reset();
    PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr = _prevAllowNearby!;
    PowerSettingsUIPanel.ShouldBlockGameInputProvider = _prevBlockInput;
    PlayerLocalField.SetValue(null, _prevPlayer);
    PanelInstanceField.SetValue(null, _prevPanel);
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath)) File.Delete(_tempCfgPath);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowerHoverAndPanelTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string name, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == name) PatchPrefix(m, prefixName);
    }
  }

  private static bool Skip() => false;
  private static bool GetIsPlayer(ref bool __result) { __result = _fakeIsPlayer; return false; }
  private static bool GetZdoValid(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool GetInventory(ref Inventory __result) { __result = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory)); return false; }
  private static bool CountItems(ref int __result) { __result = _playerEitrCount; return false; }
  private static bool AddMessage() { _playerMessages++; return false; }
  private static bool BlockInput() { _blockInputCalls++; return false; }
  private static bool GetSharingMode(ref PowerSharingMode __result) { __result = PowerSharingMode.Shared; return false; }
  private static bool GetChannel(ref string __result) { __result = "default"; return false; }
  private static bool TryBuildSimData_Prefix(string networkId, out PowerSimulationData? simData, ref bool __result)
  {
    if (_fakeReturnSimData && !string.IsNullOrEmpty(networkId))
    {
      simData = new PowerSimulationData();
      __result = true;
      return false;
    }
    simData = null;
    __result = false;
    return false;
  }
  private static bool OverlapSphere_Prefix(ref Collider[] __result) { __result = _overlapColliders; return false; }
  private static bool GetFixedTime(ref float __result) { __result = _fakeFixedTime; return false; }
  private static bool GetUnscaledDt(ref float __result) { __result = _fakeUnscaledDeltaTime; return false; }
  private static bool GetKeyDown_Prefix(KeyCode __0, ref bool __result) { __result = _fakeEscapePressed && __0 == KeyCode.Escape; return false; }
  private static bool RequestUpdateNode()
  {
    if (_throwOnRequestUpdate) throw new InvalidOperationException("boom");
    _requestUpdateNodeCalls++;
    return false;
  }

  [Test]
  public void PowerLocalization_NewKeysArePopulatedAndResolveFallback()
  {
    Assert.That(PowerLocalization.Key_PowerSourceAddOne, Does.Contain("$valheim_vehicles_mechanism_interact_add_one"));
    Assert.That(PowerLocalization.Key_PowerUI_Title, Is.EqualTo("$valheim_vehicles_power_ui_title"));
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_Close, "Close"), Is.EqualTo("Close"));
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_SaveSettings, "Save Settings"), Is.EqualTo("Save Settings"));
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_NetworkFuel, "Fuel"), Is.EqualTo("Fuel"));
  }

  [Test]
  public void PowerHoverComponent_ClearPendingRegression_FuelCommit_Interact_And_Hover()
  {
    var go = new GameObject("PowerPiece");
    go.SetActive(false);
    var meshes = new GameObject("meshes");
    meshes.transform.SetParent(go.transform, false);
    new GameObject("power_rotator").transform.SetParent(meshes.transform, false);
    var core = new GameObject("power_core");
    core.transform.SetParent(meshes.transform, false);
    new GameObject("energy_core_inner").transform.SetParent(core.transform, false);
    new GameObject("animated_inner_core").transform.SetParent(core.transform, false);
    new GameObject("animated_outer_core").transform.SetParent(core.transform, false);
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, 1u);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);

    var srcBridge = go.AddComponent<PowerSourceBridge>();
    srcBridge.Data = new PowerSourceData(zdo) { Fuel = 12f, FuelCapacity = 100f };
    var stgBridge = go.AddComponent<PowerStorageBridge>();
    stgBridge.Data = new PowerStorageData(zdo) { Energy = 40f, EnergyCapacity = 200f };
    var hover = go.AddComponent<PowerHoverComponent>();
    go.SetActive(true);
    hover.Start();

    // Regression: ClearPendingFuelPromises MUST remove from BOTH dictionaries
    PowerHoverComponent.PendingFuelPromises["p1"] = null!;
    PowerHoverComponent.PendingFuelPromisesResolutions["p1"] = true;
    hover.ClearPendingFuelPromises("p1");
    Assert.That(PowerHoverComponent.PendingFuelPromises.ContainsKey("p1"), Is.False);
    Assert.That(PowerHoverComponent.PendingFuelPromisesResolutions.ContainsKey("p1"), Is.False);

    // WaitForFuelToCommit commits & sends message when player exists
    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    PlayerLocalField.SetValue(null, player);
    PowerHoverComponent.PendingFuelPromisesResolutions["p2"] = false;
    var r = hover.WaitForFuelToCommit(
      new List<PowerHoverComponent.FuelToCommit> { new() { player = player, pendingPlayerAmount = 1 } },
      "p2",
      "added",
      srcBridge.Data);
    while (r.MoveNext()) { }
    Assert.That(_playerMessages, Is.EqualTo(1));

    // Message formatting
    Assert.That(hover.GetMessageAboutFuel(2, 3), Does.Contain("Eitr"));

    // Nearby containers search + GetFuelFromContainers (enough & insufficient)
    var chestGo = new GameObject("Chest");
    var chestCol = chestGo.AddComponent<BoxCollider>();
    var chest = (Container)RuntimeHelpers.GetUninitializedObject(typeof(Container));
    _unity.Registry.RegisterComponent(chestGo, chest);
    _overlapColliders = new Collider[] { chestCol };
    PowerSystemConfig.PowerSource_AllowNearbyFuelingWithEitr!.Value = true;
    hover.UpdateNearbyChests();
    Assert.That(hover._NearByContainers.Count, Is.EqualTo(1));

    var remaining = 4;
    _playerEitrCount = 2;
    Assert.That(hover.GetFuelFromContainers(1, ref remaining, out var commits), Is.False);
    Assert.That(commits, Is.Empty);
    remaining = 2;
    _playerEitrCount = 3;
    Assert.That(hover.GetFuelFromContainers(1, ref remaining, out commits), Is.True);
    Assert.That(commits.Count, Is.EqualTo(1));

    // TryAddFuel guards & happy path (including nearby chest refresh via Time.fixedTime)
    typeof(PowerHoverComponent).GetField("_lastSearchTime", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, -100f);
    Assert.That(hover.TryAddFuel(null!, 1), Is.False);
    _fakeIsPlayer = false;
    Assert.That(hover.TryAddFuel(player, 1), Is.False);
    _fakeIsPlayer = true;
    _playerEitrCount = 0;
    Assert.That(hover.TryAddFuel(player, 1), Is.False);
    _playerEitrCount = 10;
    Assert.That(hover.TryAddFuel(player, 1), Is.True);
    Assert.That(PowerHoverComponent.PendingFuelPromises.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(hover.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(hover.Interact(player, hold: false, alt: true), Is.True);
    var holdPanel = PowerSettingsUIPanel.EnsureInstance();
    var holdPanelRoot = new GameObject("HoldPanelRoot");
    holdPanelRoot.SetActive(false);
    PanelRootField.SetValue(holdPanel, holdPanelRoot);
    typeof(PowerHoverComponent).GetField("_lastDebugToggleTime", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, -10f);
    Assert.That(hover.Interact(player, hold: true, alt: false), Is.True);
    Assert.That(holdPanelRoot.activeSelf, Is.True);
    // Debounce repeat hold returns true without reopening
    Assert.That(hover.Interact(player, hold: true, alt: false), Is.True);
    UnityEngine.Object.DestroyImmediate(holdPanel.gameObject);
    UnityEngine.Object.DestroyImmediate(holdPanelRoot);
    Assert.That(hover.UseItem(player, null!), Is.False);
    hover.GetHoldText();

    // Also cover PowerSourceInteract and Interact when HasPowerSource is false
    typeof(PowerHoverComponent).GetField("HasPowerSource", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, false);
    Assert.That(hover.PowerSourceInteract(player, false, false), Is.False);
    Assert.That(hover.Interact(player, hold: false, alt: false), Is.False);
    typeof(PowerHoverComponent).GetField("HasPowerSource", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, true);

    // Hover texts (both storage+source, source-only, and with simData)
    srcBridge.Data.Fuel = 12f;
    srcBridge.Data.FuelCapacity = 100f;
    stgBridge.Data.Energy = 40f;
    stgBridge.Data.EnergyCapacity = 200f;
    srcBridge.Data.NetworkId = "net_1";
    stgBridge.Data.NetworkId = "net_1";
    _fakeReturnSimData = true;
    Assert.That(hover.GetHoverName(), Is.EqualTo("Power Source"));
    Assert.That(hover.GetHoverOffset(), Is.EqualTo(0f));
    var text = hover.GetHoverText();
    Assert.That(text, Does.Contain("12/100"));
    Assert.That(text, Does.Contain("40/200"));
    typeof(PowerHoverComponent).GetField("HasPowerStorage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, false);
    var srcOnlyText = hover.GetHoverText();
    Assert.That(srcOnlyText, Does.Contain("Network Data"));
    typeof(PowerHoverComponent).GetField("HasPowerStorage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hover, true);
    _fakeReturnSimData = false;
    var chargeText = PowerHoverComponent.GetPowerConduitHoverText(new PowerConduitData(zdo) { Mode = PowerConduitMode.Charge });
    var drainText = PowerHoverComponent.GetPowerConduitHoverText(new PowerConduitData(zdo) { Mode = PowerConduitMode.Drain });
    Assert.That(chargeText, Does.Contain("Charge"));
    Assert.That(drainText, Does.Contain("Drain"));
  }

  [Test]
  public void PowerSettingsUIPanel_LifecycleOpenCloseSaveAndGuards()
  {
    var panel = PowerSettingsUIPanel.EnsureInstance();
    Assert.That(PowerSettingsUIPanel.EnsureInstance(), Is.SameAs(panel));

    var panelRoot = new GameObject("PanelRoot");
    panelRoot.SetActive(false);
    PanelRootField.SetValue(panel, panelRoot);
    var titleGo = new GameObject("Title");
    var titleText = (Text)RuntimeHelpers.GetUninitializedObject(typeof(Text));
    _unity.Registry.RegisterComponent(titleGo, titleText);
    var statusGo = new GameObject("Status");
    var statusText = (Text)RuntimeHelpers.GetUninitializedObject(typeof(Text));
    _unity.Registry.RegisterComponent(statusGo, statusText);
    typeof(PowerSettingsUIPanel).GetField("_titleText", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, titleText);
    typeof(PowerSettingsUIPanel).GetField("_statusText", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, statusText);
    PatchPrefix(AccessTools.PropertySetter(typeof(Text), nameof(Text.text)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Graphic), nameof(Graphic.color)), nameof(Skip));

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(5L, 6u);

    // Invalid ZDO ignored
    _fakeZdoValid = false;
    panel.OpenForZdo(zdo, "Test");
    Assert.That(panelRoot.activeSelf, Is.False);

    // Valid ZDO opens & blocks input according to provider
    _fakeZdoValid = true;
    PowerSettingsUIPanel.ShouldBlockGameInputProvider = () => true;
    Assert.That(PowerSettingsUIPanel.ResolveShouldBlockGameInput(), Is.True);
    panel.OpenForZdo(zdo, "");
    Assert.That(panelRoot.activeSelf, Is.True);
    Assert.That(_blockInputCalls, Is.GreaterThanOrEqualTo(1));

    // OnSaveClicked branches: invalid ZDO, channel too long, success, exception
    var saveMethod = typeof(PowerSettingsUIPanel).GetMethod("OnSaveClicked", BindingFlags.Instance | BindingFlags.NonPublic)!;
    _fakeZdoValid = false;
    saveMethod.Invoke(panel, null);
    Assert.That(_requestUpdateNodeCalls, Is.EqualTo(0));

    _fakeZdoValid = true;
    PanelDraftChannelField.SetValue(panel, new string('a', 60));
    saveMethod.Invoke(panel, null);
    Assert.That(_requestUpdateNodeCalls, Is.EqualTo(0));

    PanelDraftChannelField.SetValue(panel, "valid_ch");
    saveMethod.Invoke(panel, null);
    Assert.That(_requestUpdateNodeCalls, Is.EqualTo(1));

    _throwOnRequestUpdate = true;
    saveMethod.Invoke(panel, null);
    _throwOnRequestUpdate = false;

    // LateUpdate consumes _needsRebuild flag
    PanelNeedsRebuildField.SetValue(panel, true);
    typeof(PowerSettingsUIPanel).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
    Assert.That((bool)PanelNeedsRebuildField.GetValue(panel)!, Is.False);

    // Update runs cleanly when closed/open, debugger refresh timer & Escape close
    typeof(PowerSettingsUIPanel).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
    PanelActiveTabField.SetValue(panel, Enum.ToObject(PanelActiveTabField.FieldType, 1));
    typeof(PowerSettingsUIPanel).GetField("_debugRefreshTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, 2f);
    typeof(PowerSettingsUIPanel).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
    Assert.That((bool)PanelNeedsRebuildField.GetValue(panel)!, Is.True);
    _fakeEscapePressed = true;
    typeof(PowerSettingsUIPanel).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null);
    _fakeEscapePressed = false;
    Assert.That(panelRoot.activeSelf, Is.False);

    // Close & OnDestroy
    panel.Close();
    Assert.That(panelRoot.activeSelf, Is.False);
    Assert.That(PanelActiveZdoField.GetValue(panel), Is.Null);
    panelRoot.SetActive(true);
    UnityEngine.Object.DestroyImmediate(panel.gameObject);
    Assert.That(PowerSettingsUIPanel.Instance, Is.Null);
  }
}
