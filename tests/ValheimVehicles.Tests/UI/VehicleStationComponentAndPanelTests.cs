using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using BepInEx.Configuration;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleStationComponentAndPanelTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static ZNet? _prevZNetInstance;
  private ConfigEntry<bool>? _prevPanelsBlockGameInput;
  private ConfigEntry<bool>? _prevPanelsBlockGameInputForController;
  private static readonly Dictionary<ZDOID, long> ZdoOwners = new();

  [SetUp]
  public void SetUp()
  {
    _prevPanelsBlockGameInput = InputsConfig.PanelsBlockGameInput;
    _prevPanelsBlockGameInputForController = InputsConfig.PanelsBlockGameInputForController;
    InputsConfig.PanelsBlockGameInput = null;
    InputsConfig.PanelsBlockGameInputForController = null;
    ZdoOwners.Clear();
    VehicleStationComponent.ActiveById.Clear();
    VehicleStationComponent.StandaloneStationPanelOpener = null;
    RailServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();
    PowerServiceRegistry.Reset();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclestation.{Guid.NewGuid():N}");

    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(SkipMethod)));

    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(SkipMethod)));

    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.Instance));
    if (guiManagerGetInstance != null)
      _harmony.Patch(guiManagerGetInstance, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ReturnNullObject)));

    var dogEar = AccessTools.Method(typeof(PanelResizeHandle), "GetOrCreateDogEarSprite");
    if (dogEar != null)
      _harmony.Patch(dogEar, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ReturnNullObject)));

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
    PatchMethodIfExists(typeof(ScrollRect), "LateUpdate");
    PatchMethodIfExists(typeof(Selectable), "OnEnable");
    PatchMethodIfExists(typeof(Selectable), "OnDisable");
    PatchMethodIfExists(typeof(InputField), "OnEnable");
    PatchMethodIfExists(typeof(InputField), "OnDisable");
    PatchMethodIfExists(typeof(InputField), "UpdateLabel");
    PatchMethodIfExists(typeof(ZNetView), "Awake");
    PatchMethodIfExists(typeof(WearNTear), "Awake");
    PatchMethodIfExists(typeof(ZDO), "IncreaseDataRevision");
    PatchMethodIfExists(typeof(ZDO), "IncreaseOwnerRevision");

    var znetViewIsValid = AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid));
    if (znetViewIsValid != null)
      _harmony.Patch(znetViewIsValid, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ZNetViewIsValidPrefix)));

    var znetViewIsOwner = AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner));
    if (znetViewIsOwner != null)
      _harmony.Patch(znetViewIsOwner, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ZNetViewIsOwnerPrefix)));

    var zdoIsValid = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid));
    if (zdoIsValid != null)
      _harmony.Patch(zdoIsValid, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ReturnTrue)));

    var zdoIsOwner = AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner));
    if (zdoIsOwner != null)
      _harmony.Patch(zdoIsOwner, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ZdoIsOwnerPrefix)));

    var zdoSetOwner = AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner), new[] { typeof(long) });
    if (zdoSetOwner != null)
      _harmony.Patch(zdoSetOwner, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ZdoSetOwnerPrefix)));

    var getSessionId = AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID));
    if (getSessionId != null)
      _harmony.Patch(getSessionId, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ReturnSessionId)));

    var znetField = AccessTools.Field(typeof(ZNet), "m_instance");
    _prevZNetInstance = (ZNet?)znetField?.GetValue(null);
    znetField?.SetValue(null, null);
  }

  [TearDown]
  public void TearDown()
  {
    InputsConfig.PanelsBlockGameInput = _prevPanelsBlockGameInput;
    InputsConfig.PanelsBlockGameInputForController = _prevPanelsBlockGameInputForController;
    AccessTools.Field(typeof(ZNet), "m_instance")?.SetValue(null, _prevZNetInstance);
    VehicleStationUIPanel.ResetInstanceForTests();
    VehicleStationComponent.ActiveById.Clear();
    VehicleStationComponent.StandaloneStationPanelOpener = null;
    RailServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();
    PowerServiceRegistry.Reset();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchMethodIfExists(Type type, string methodName)
  {
    var m = AccessTools.Method(type, methodName);
    if (m != null)
      _harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(SkipMethod)));
  }

  private void PatchSetterIfExists(Type type, string propName)
  {
    var setter = AccessTools.PropertySetter(type, propName);
    if (setter != null)
      _harmony.Patch(setter, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(SkipMethod)));
  }

  private void PatchGetterBool(Type type, string propName, string prefixName)
  {
    var getter = AccessTools.PropertyGetter(type, propName);
    if (getter != null)
      _harmony.Patch(getter, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), prefixName));
  }

  private static bool SkipMethod() => false;
  private static bool ReturnNullObject(ref object? __result) { __result = null; return false; }
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnSessionId(ref long __result) { __result = 12345L; return false; }
  private static bool ZNetViewIsValidPrefix(ZNetView __instance, ref bool __result) { __result = __instance != null && __instance.GetZDO() != null; return false; }
  private static bool ZNetViewIsOwnerPrefix(ZNetView __instance, ref bool __result)
  {
    var zdo = __instance != null ? __instance.GetZDO() : null;
    __result = zdo != null && ZdoOwners.TryGetValue(zdo.m_uid, out var owner) && owner == 12345L;
    return false;
  }
  private static bool ZdoIsOwnerPrefix(ZDO __instance, ref bool __result)
  {
    __result = __instance != null && ZdoOwners.TryGetValue(__instance.m_uid, out var owner) && owner == 12345L;
    return false;
  }
  private static bool ZdoSetOwnerPrefix(ZDO __instance, long uid)
  {
    if (__instance != null) ZdoOwners[__instance.m_uid] = uid;
    return false;
  }

  private static ZDO CreateZdo(long userId = 42, uint id = 7, bool isOwner = true)
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(userId, id);
    ZdoOwners[zdo.m_uid] = isOwner ? 12345L : 99999L;
    return zdo;
  }

  private static void InvokePrivate(object target, string methodName)
  {
    var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    Assert.That(method, Is.Not.Null, $"Expected method {target.GetType().Name}.{methodName}");
    method!.Invoke(target, null);
  }

  private VehicleStationComponent CreateStartedStation(
    string? stationId = "station_test_1",
    string? stationName = "Harbor Dock",
    ZDO? zdo = null,
    bool withPylonTower = true,
    bool withWearNTear = true)
  {
    var go = new GameObject("VehicleStation");
    if (withPylonTower)
    {
      var pylon = new GameObject("pylon_tower");
      pylon.transform.SetParent(go.transform, false);
    }
    else
    {
      var pylon = new GameObject("StationPylonForwarder");
      pylon.transform.SetParent(go.transform, false);
    }

    var nview = go.AddComponent<ZNetView>();
    zdo ??= CreateZdo();
    if (!string.IsNullOrEmpty(stationId)) zdo.Set(RailZdoVars.RailStationId, stationId);
    if (!string.IsNullOrEmpty(stationName)) zdo.Set(RailZdoVars.RailStationName, stationName);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(nview, zdo);

    if (withWearNTear)
    {
      go.AddComponent<WearNTear>();
    }

    var comp = go.AddComponent<VehicleStationComponent>();
    InvokePrivate(comp, "Start");
    return comp;
  }

  private static VehicleStationUIPanel CreateConfiguredPanel(
    out List<bool> blockEvents,
    out int openVehiclePanelCalls)
  {
    var blocks = new List<bool>();
    var openCalls = 0;
    blockEvents = blocks;

    var panel = VehicleStationUIPanel.EnsureInstance();
    panel.IsGamepadActiveProvider = () => false;
    panel.GetJoyButtonDownProvider = _ => false;
    panel.IsConsoleVisibleProvider = () => false;
    panel.GetKeyDownProvider = _ => false;
    panel.BlockInputProvider = blocked => blocks.Add(blocked);
    panel.OpenVehiclePanelProvider = () => openCalls++;
    panel.UnscaledTimeProvider = () => 10f;

    // Expose mutable counter via closure capture in tests that check it
    openVehiclePanelCalls = openCalls;
    return panel;
  }

  private static Button FindButtonByLabel(GameObject root, string label)
  {
    var buttons = root.GetComponentsInChildren<Button>(true);
    foreach (var btn in buttons)
    {
      var txt = btn.GetComponentInChildren<Text>(true);
      if (txt != null && string.Equals(txt.text, label, StringComparison.Ordinal))
        return btn;
    }
    throw new AssertionException($"Could not find button with label '{label}'.");
  }

  private static InputField FindInputByName(GameObject root, string name)
  {
    var inputs = root.GetComponentsInChildren<InputField>(true);
    foreach (var input in inputs)
    {
      if (string.Equals(input.gameObject.name, name, StringComparison.Ordinal))
        return input;
    }
    throw new AssertionException($"Could not find InputField named '{name}'.");
  }

  [Test]
  public void RailUIEvents_InvokesSubscribers_Safely()
  {
    string? station = null;
    string? car = null;
    string? pole = null;

    // Safe when no subscribers
    RailUIEvents.RequestOpenStation("s0");
    RailUIEvents.RequestOpenCar("c0");
    RailUIEvents.RequestOpenPole("p0");

    Action<string> onStation = id => station = id;
    Action<string> onCar = id => car = id;
    Action<string> onPole = id => pole = id;
    RailUIEvents.OpenStationRequested += onStation;
    RailUIEvents.OpenCarRequested += onCar;
    RailUIEvents.OpenPoleRequested += onPole;
    try
    {
      RailUIEvents.RequestOpenStation("s1");
      RailUIEvents.RequestOpenCar("c1");
      RailUIEvents.RequestOpenPole("p1");
      Assert.That(station, Is.EqualTo("s1"));
      Assert.That(car, Is.EqualTo("c1"));
      Assert.That(pole, Is.EqualTo("p1"));
    }
    finally
    {
      RailUIEvents.OpenStationRequested -= onStation;
      RailUIEvents.OpenCarRequested -= onCar;
      RailUIEvents.OpenPoleRequested -= onPole;
    }
  }

  [Test]
  public void NormalizeYawDegrees_HandlesAllRangesAndNonFinite()
  {
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(0f), Is.EqualTo(0f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(-0.00001f), Is.EqualTo(0f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(270f), Is.EqualTo(-90f).Within(0.01f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(-270f), Is.EqualTo(90f).Within(0.01f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(-180f), Is.EqualTo(180f).Within(0.01f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(float.NaN), Is.EqualTo(0f));
    Assert.That(VehicleStationComponent.NormalizeYawDegrees(float.PositiveInfinity), Is.EqualTo(0f));
  }

  [Test]
  public void OnSwitchInteract_WithoutVehicleRails_OpensStandaloneVehicleStationUIPanel()
  {
    var station = CreateStartedStation("station_standalone_1", "Raft Pier");
    var panel = CreateConfiguredPanel(out var blocks, out _);

    // Regression: when only ValheimRAFT + VehicleCore + ModUtils are installed,
    // RailServiceRegistry.IsRailSystemActive is false and interacting must open VehicleStationUIPanel.
    Assert.That(RailServiceRegistry.IsRailSystemActive, Is.False);
    Assert.That(station.OnSwitchInteract(null!, hold: true, alt: false), Is.False);
    Assert.That(station.OnSwitchUseItem(null!, null!), Is.False);

    var handled = station.OnSwitchInteract(null!, hold: false, alt: false);
    Assert.That(handled, Is.True);
    Assert.That(panel.IsOpen, Is.True);
    Assert.That(panel.ActiveStationId, Is.EqualTo("station_standalone_1"));
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Overview));
    Assert.That(blocks, Is.EqualTo(new[] { true }));

    // Hover text without VehicleRails should prompt to open Vehicle Station, not Rail Network
    var hoverText = station.GetSwitchHoverText();
    Assert.That(hoverText, Does.Contain("Raft Pier"));
    Assert.That(hoverText, Does.Contain("Open Vehicle Station"));
    Assert.That(hoverText, Does.Not.Contain("Open Rail Network"));
    Assert.That(station.GetSwitchHoverName(), Is.EqualTo("Raft Pier"));
  }

  [Test]
  public void OnSwitchInteract_WithStandaloneOpenerHook_InvokesHook()
  {
    var station = CreateStartedStation("station_hook_1", "Hook Pier", withPylonTower: false);
    Assert.That(station.PylonForwarder, Is.Not.Null);

    string? openedId = null;
    VehicleStationComponent.StandaloneStationPanelOpener = id => openedId = id;

    Assert.That(station.OnSwitchInteract(null!, false, false), Is.True);
    Assert.That(openedId, Is.EqualTo("station_hook_1"));
  }

  [Test]
  public void OnSwitchInteract_WithVehicleRailsActive_DelegatesToRailService()
  {
    var railService = Substitute.For<IRailNetworkService>();
    railService.IsRailSystemActive.Returns(true);
    railService.DefaultStationDockOffset.Returns(new Vector3(0f, 0.5f, 8f));
    railService.TryGetStationName("station_rail_1", out Arg.Any<string>()).Returns(ci =>
    {
      ci[1] = "Central Rail Hub";
      return true;
    });
    railService.GetStationConnectedLineCount("station_rail_1").Returns(3);
    RailServiceRegistry.Register(railService);

    var station = CreateStartedStation("station_rail_1", "Fallback Name");
    Assert.That(station.OnSwitchInteract(null!, false, false), Is.True);
    railService.Received(1).RequestOpenStation("station_rail_1");
    Assert.That(VehicleStationUIPanel.Instance, Is.Null);

    var hoverText = station.GetSwitchHoverText();
    Assert.That(hoverText, Does.Contain("Central Rail Hub"));
    Assert.That(hoverText, Does.Contain("Connected Lines: 3"));
    Assert.That(hoverText, Does.Contain("Open Rail Network"));

    station.SpawnRailPlatformAtDock();
    railService.Received(1).SpawnRailPlatformAtDock(
      "station_rail_1",
      Arg.Any<Vector3>(),
      Arg.Any<float>(),
      Arg.Any<Vector3>());
  }

  [Test]
  public void StationComponent_Start_Persistence_Destroy_And_PowerLookup()
  {
    // Guard: Start with no ZNetView returns safely
    var bareGo = new GameObject("BareStation");
    var bare = bareGo.AddComponent<VehicleStationComponent>();
    InvokePrivate(bare, "Start");
    Assert.That(bare.StationId, Is.Empty);
    Assert.That(bare.OnSwitchInteract(null!, false, false), Is.False);

    // Start with empty stationId and stationName generates defaults and persists to ZDO
    var zdo = CreateZdo(userId: 10, id: 20, isOwner: true);
    var generated = CreateStartedStation(stationId: null, stationName: null, zdo: zdo);
    Assert.That(generated.StationId, Is.EqualTo("station_10_20"));
    Assert.That(zdo.GetString(RailZdoVars.RailStationId), Is.EqualTo("station_10_20"));
    Assert.That(generated.StationName, Does.Contain("Vehicle Station"));

    // ApplyStationName / ApplyDockOffset / ApplyDockYawOffset validation & persistence (even when not owner)
    var remoteZdo = CreateZdo(userId: 11, id: 22, isOwner: false);
    var station = CreateStartedStation("station_edit_1", "Old Name", zdo: remoteZdo);

    station.ApplyStationName("   ");
    Assert.That(station.StationName, Is.EqualTo("Old Name"));
    station.ApplyStationName("  New Harbor  ", persistToZdo: true);
    Assert.That(station.StationName, Is.EqualTo("New Harbor"));
    Assert.That(remoteZdo.GetString(RailZdoVars.RailStationName), Is.EqualTo("New Harbor"));

    station.ApplyDockOffset(new Vector3(float.NaN, 1f, 2f));
    station.ApplyDockOffset(new Vector3(1f, float.PositiveInfinity, 2f));
    station.ApplyDockOffset(new Vector3(1f, 2f, float.NegativeInfinity));
    station.ApplyDockOffset(new Vector3(1.5f, 0.5f, 9f), persistToZdo: true);
    Assert.That(station.DockOffset, Is.EqualTo(new Vector3(1.5f, 0.5f, 9f)));
    Assert.That(remoteZdo.GetVec3(RailZdoVars.RailDockOffset, Vector3.zero), Is.EqualTo(new Vector3(1.5f, 0.5f, 9f)));

    station.ApplyDockYawOffset(270f, persistToZdo: true);
    Assert.That(station.DockYawOffset, Is.EqualTo(-90f).Within(0.01f));
    Assert.That(remoteZdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f), Is.EqualTo(-90f).Within(0.01f));

    // Power network lookup
    var power = Substitute.For<IPowerService>();
    power.IsPowerSystemActive.Returns(true);
    power.TryFindNearestNetwork(Arg.Any<Vector3>(), 60f, out Arg.Any<string>()).Returns(ci =>
    {
      ci[2] = "power_net_99";
      return true;
    });
    PowerServiceRegistry.Register(power);
    Assert.That(station.FindNearbyPowerNetworkId(), Is.EqualTo("power_net_99"));

    // WearNTear destroy hook & OnDestroy cleanup
    var railService = Substitute.For<IRailNetworkService>();
    RailServiceRegistry.Register(railService);
    var wnt = station.GetComponent<WearNTear>();
    wnt.m_onDestroyed?.Invoke();
    railService.Received(1).RemoveStation("station_edit_1", false);

    InvokePrivate(station, "OnDestroy");
    Assert.That(VehicleStationComponent.ActiveById.ContainsKey("station_edit_1"), Is.False);
  }

  [Test]
  public void StationUIPanel_OverviewActions_ValidateAndPersistEdits()
  {
    var zdo = CreateZdo(userId: 5, id: 8, isOwner: true);
    var station = CreateStartedStation("station_ui_1", "Alpha Pier", zdo: zdo);

    var blocks = new List<bool>();
    var openVehiclePanelCalls = 0;
    var panel = VehicleStationUIPanel.EnsureInstance();
    panel.IsGamepadActiveProvider = () => false;
    panel.GetJoyButtonDownProvider = _ => false;
    panel.IsConsoleVisibleProvider = () => false;
    panel.GetKeyDownProvider = _ => false;
    panel.BlockInputProvider = b => blocks.Add(b);
    panel.OpenVehiclePanelProvider = () => openVehiclePanelCalls++;
    panel.UnscaledTimeProvider = () => 1f;
    panel.WoodpanelFactoryProvider = parent =>
    {
      var go = new GameObject("CustomWoodPanel", typeof(RectTransform), typeof(Image));
      go.transform.SetParent(parent, false);
      return go;
    };

    // Empty stationId is ignored
    panel.OpenForStation("  ");
    Assert.That(panel.IsOpen, Is.False);

    panel.OpenForStation("station_ui_1");
    Assert.That(panel.IsOpen, Is.True);
    Assert.That(panel.CanvasRoot, Is.Not.Null);
    Assert.That(panel.PanelRoot, Is.Not.Null);

    // Rename validation (empty -> error) and valid rename -> saved
    var nameInput = FindInputByName(panel.PanelRoot!, "StationNameInput");
    nameInput.onValueChanged.Invoke("   ");
    FindButtonByLabel(panel.PanelRoot!, "Rename").onClick.Invoke();
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));
    Assert.That(station.StationName, Is.EqualTo("Alpha Pier"));

    nameInput = FindInputByName(panel.PanelRoot!, "StationNameInput");
    nameInput.onValueChanged.Invoke("Beta Marina");
    FindButtonByLabel(panel.PanelRoot!, "Rename").onClick.Invoke();
    Assert.That(station.StationName, Is.EqualTo("Beta Marina"));
    Assert.That(panel.StatusMessage, Does.StartWith("Saved"));

    // Dock offset validation (invalid -> error) and valid apply -> saved
    FindInputByName(panel.PanelRoot!, "DockOffsetXInput").onValueChanged.Invoke("not_a_number");
    FindButtonByLabel(panel.PanelRoot!, "Apply").onClick.Invoke();
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));

    FindInputByName(panel.PanelRoot!, "DockOffsetXInput").onValueChanged.Invoke("2.5");
    FindInputByName(panel.PanelRoot!, "DockOffsetYInput").onValueChanged.Invoke("1");
    FindInputByName(panel.PanelRoot!, "DockOffsetZInput").onValueChanged.Invoke("10");
    FindButtonByLabel(panel.PanelRoot!, "Apply").onClick.Invoke();
    Assert.That(station.DockOffset, Is.EqualTo(new Vector3(2.5f, 1f, 10f)));
    Assert.That(panel.StatusMessage, Does.StartWith("Saved"));

    // Reset dock offset
    var resetButtons = panel.PanelRoot!.GetComponentsInChildren<Button>(true)
      .Where(b => b.GetComponentInChildren<Text>(true)?.text == "Reset")
      .ToList();
    Assert.That(resetButtons.Count, Is.EqualTo(2));
    resetButtons[0].onClick.Invoke();
    Assert.That(station.DockOffset, Is.EqualTo(RailServiceRegistry.Current.DefaultStationDockOffset));

    // Yaw rotation buttons
    FindButtonByLabel(panel.PanelRoot!, "+90°").onClick.Invoke();
    Assert.That(station.DockYawOffset, Is.EqualTo(90f).Within(0.01f));
    FindButtonByLabel(panel.PanelRoot!, "+15°").onClick.Invoke();
    Assert.That(station.DockYawOffset, Is.EqualTo(105f).Within(0.01f));
    FindButtonByLabel(panel.PanelRoot!, "-15°").onClick.Invoke();
    Assert.That(station.DockYawOffset, Is.EqualTo(90f).Within(0.01f));
    FindButtonByLabel(panel.PanelRoot!, "-90°").onClick.Invoke();
    Assert.That(station.DockYawOffset, Is.EqualTo(0f).Within(0.01f));

    // Open Vehicle Panel shortcut closes station panel and calls provider
    FindButtonByLabel(panel.PanelRoot!, "Open Vehicle Panel").onClick.Invoke();
    Assert.That(panel.IsOpen, Is.False);
    Assert.That(openVehiclePanelCalls, Is.EqualTo(1));
    Assert.That(blocks, Is.EqualTo(new[] { true, false }));
  }

  [Test]
  public void StationUIPanel_BuilderTab_DelegatesToFabricationService_And_HandlesRefresh()
  {
    var station = CreateStartedStation("station_builder_1", "Shipyard");
    var fab = Substitute.For<IFabricationService>();
    fab.IsFabricationActive.Returns(true);
    fab.ShouldRefreshBuilderTab("station_builder_1", true, Arg.Any<float>()).Returns(false, true);
    var buildCalls = 0;
    fab.When(f => f.BuildStationBuilderTab(Arg.Any<Transform>(), "station_builder_1", Arg.Any<Action>(), Arg.Any<Action<string>>()))
      .Do(ci =>
      {
        buildCalls++;
        ci.ArgAt<Action<string>>(3)("Builder ready");
      });
    FabricationServiceRegistry.Register(fab);

    var power = Substitute.For<IPowerService>();
    power.IsPowerSystemActive.Returns(true);
    power.TryFindNearestNetwork(Arg.Any<Vector3>(), 60f, out Arg.Any<string>()).Returns(false);
    PowerServiceRegistry.Register(power);

    var panel = CreateConfiguredPanel(out _, out _);
    panel.OpenForStation(station.StationId);

    // Builder tab button should be present
    var builderBtn = FindButtonByLabel(panel.PanelRoot!, "Builder");
    builderBtn.onClick.Invoke();
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Builder));
    Assert.That(buildCalls, Is.EqualTo(1));
    Assert.That(panel.StatusMessage, Is.EqualTo("Builder ready"));

    // Event notification ignored when ShouldRefreshBuilderTab returns false
    fab.OnStationStateChanged += Raise.Event<Action<string>>("station_builder_1");
    InvokePrivate(panel, "Update");
    Assert.That(buildCalls, Is.EqualTo(1));

    // Event notification triggers exactly one rebuild when ShouldRefreshBuilderTab returns true
    fab.OnStationStateChanged += Raise.Event<Action<string>>("station_builder_1");
    InvokePrivate(panel, "Update");
    Assert.That(buildCalls, Is.EqualTo(2));

    // Subsequent idle frames do NOT rebuild even though ShouldRefreshBuilderTab remains true
    InvokePrivate(panel, "Update");
    InvokePrivate(panel, "Update");
    Assert.That(buildCalls, Is.EqualTo(2));

    // Switching back to Overview clears scrap highlight
    FindButtonByLabel(panel.PanelRoot!, "Overview").onClick.Invoke();
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Overview));
    fab.Received(1).ClearScrapHighlight();

    // Closing clears scrap highlight and resets snapshot tracker
    panel.ClosePanel();
    fab.Received(1).ResetBuilderSnapshotTracker();
    InvokePrivate(panel, "OnDisable");
  }

  [Test]
  public void StationUIPanel_BuilderTab_DoesNotRebuildEveryFrame_WhenShouldRefreshAlwaysTrue_AndAllowsTabbingOut()
  {
    var station = CreateStartedStation("station_builder_freeze_1", "Drydock");
    var panel = CreateConfiguredPanel(out _, out _);

    // Register fabrication service AFTER panel creation/OnEnable to verify dynamic re-subscription
    var fab = Substitute.For<IFabricationService>();
    fab.IsFabricationActive.Returns(true);
    fab.ShouldRefreshBuilderTab(Arg.Any<string>(), true, Arg.Any<float>()).Returns(true);
    var buildCalls = 0;
    fab.When(f => f.BuildStationBuilderTab(Arg.Any<Transform>(), "station_builder_freeze_1", Arg.Any<Action>(), Arg.Any<Action<string>>()))
      .Do(_ => buildCalls++);
    FabricationServiceRegistry.Register(fab);

    panel.OpenForStation(station.StationId);
    FindButtonByLabel(panel.PanelRoot!, "Builder").onClick.Invoke();
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Builder));
    Assert.That(buildCalls, Is.EqualTo(1));

    var overviewBtn = FindButtonByLabel(panel.PanelRoot!, "Overview");
    for (var i = 0; i < 10; i++)
    {
      _unity.StepFrame();
    }

    // Must not rebuild per-frame or destroy the Overview tab button while idle on Builder tab
    Assert.That(buildCalls, Is.EqualTo(1));
    Assert.That(overviewBtn != null, Is.True);
    Assert.That(FindButtonByLabel(panel.PanelRoot!, "Overview"), Is.SameAs(overviewBtn));

    // Clicking Overview cleanly switches back out of Builder
    overviewBtn.onClick.Invoke();
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Overview));

    // Re-entering Builder and receiving a real state change event rebuilds once
    FindButtonByLabel(panel.PanelRoot!, "Builder").onClick.Invoke();
    Assert.That(buildCalls, Is.EqualTo(2));

    fab.OnStationStateChanged += Raise.Event<Action<string>>("station_builder_freeze_1");
    _unity.StepFrame();
    Assert.That(buildCalls, Is.EqualTo(3));

    _unity.StepFrame();
    Assert.That(buildCalls, Is.EqualTo(3));
  }

  [Test]
  public void StationUIPanel_InputHandling_MissingStation_And_StatusHelpers()
  {
    var panel = CreateConfiguredPanel(out _, out _);

    // Unregistered station renders error state cleanly
    panel.OpenForStation("missing_station_id");
    Assert.That(panel.IsOpen, Is.True);
    var texts = panel.PanelRoot!.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts, Has.Some.Contains("Station is no longer available"));

    // Null station guards on actions
    panel.ApplyRename(null!);
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));
    panel.ApplyDockOffset(null!);
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));
    panel.ResetDockOffset(null!);
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));
    panel.ApplyDockYaw(null!, 45f);
    Assert.That(panel.StatusMessage, Does.StartWith("Error:"));

    // SwitchTab to Builder without VehicleTools stays on Overview
    panel.SwitchTab(VehicleStationUIPanel.StationTab.Builder);
    Assert.That(panel.ActiveTab, Is.EqualTo(VehicleStationUIPanel.StationTab.Overview));

    // Status helpers
    panel.SetStatus(string.Empty);
    Assert.That(panel.StatusMessage, Is.Empty);
    panel.SetStatus("Error: boom");
    Assert.That(panel.StatusMessage, Is.EqualTo("Error: boom"));
    panel.SetStatus("All good");
    Assert.That(panel.StatusMessage, Is.EqualTo("All good"));
    panel.SetSaved(string.Empty);
    Assert.That(panel.StatusMessage, Does.StartWith("Saved"));
    panel.SetError("  ");
    Assert.That(panel.StatusMessage, Is.EqualTo("Error: Unknown error."));
    panel.SetError("Error: already prefixed");
    Assert.That(panel.StatusMessage, Is.EqualTo("Error: already prefixed"));

    // TryParseDockOffset edge cases
    Assert.That(VehicleStationUIPanel.TryParseDockOffset("", "0", "0", out _), Is.False);
    Assert.That(VehicleStationUIPanel.TryParseDockOffset("NaN", "0", "0", out _), Is.False);
    Assert.That(VehicleStationUIPanel.TryParseDockOffset("0", "Infinity", "0", out _), Is.False);
    Assert.That(VehicleStationUIPanel.TryParseDockOffset("1", "2", "3", out var parsed), Is.True);
    Assert.That(parsed, Is.EqualTo(new Vector3(1f, 2f, 3f)));

    // ESC closes only after opened frame and when console is hidden
    var escDown = true;
    var consoleVisible = true;
    panel.GetKeyDownProvider = k => k == KeyCode.Escape && escDown;
    panel.IsConsoleVisibleProvider = () => consoleVisible;

    _unity.StepFrame();
    Assert.That(panel.IsOpen, Is.True); // console visible blocks ESC

    consoleVisible = false;
    _unity.StepFrame();
    Assert.That(panel.IsOpen, Is.False); // closed by ESC

    // Gamepad JoyButtonB closes panel after the opening frame
    escDown = false;
    panel.IsGamepadActiveProvider = () => true;
    panel.GetJoyButtonDownProvider = b => b == "JoyButtonB";
    panel.OpenForStation("missing_station_id");
    _unity.StepFrame();
    Assert.That(panel.IsOpen, Is.True); // same frame as OpenForStation is ignored
    _unity.StepFrame();
    Assert.That(panel.IsOpen, Is.False);
  }

  [Test]
  public void StationComponent_WithClientZNet_LoadsRailName_RegistersScene_And_RequestsSyncOnInteract()
  {
    var fakeZNet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    AccessTools.Field(typeof(ZNet), "m_instance")?.SetValue(null, fakeZNet);
    var isServer = AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer));
    if (isServer != null)
      _harmony.Patch(isServer, prefix: new HarmonyMethod(typeof(VehicleStationComponentAndPanelTests), nameof(ReturnFalse)));

    var railService = Substitute.For<IRailNetworkService>();
    railService.IsRailSystemActive.Returns(true);
    railService.DefaultStationDockOffset.Returns(new Vector3(0f, 0.5f, 8f));
    railService.TryGetStationName("station_client_1", out Arg.Any<string>()).Returns(ci =>
    {
      ci[1] = "Synced Station";
      return true;
    });
    RailServiceRegistry.Register(railService);

    var zdo = CreateZdo(userId: 99, id: 1, isOwner: true);
    var station = CreateStartedStation(stationId: "station_client_1", stationName: null, zdo: zdo);
    Assert.That(station.StationName, Is.EqualTo("Synced Station"));
    railService.Received(1).RegisterStationFromScene(
      "station_client_1",
      "Synced Station",
      Arg.Any<Vector3>(),
      Arg.Any<float>(),
      Arg.Any<string>(),
      Arg.Any<Vector3>(),
      Arg.Any<float>(),
      false);

    Assert.That(station.OnSwitchInteract(null!, false, false), Is.True);
    railService.Received(1).RequestFullSyncIfClient();
    railService.Received(1).RequestOpenStation("station_client_1");
  }

  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
}
