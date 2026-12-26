using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleGuiCoverageTests
{
  private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

  private string _tempConfigPath = null!;
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;

  private GameObject? _customGuiFront;
  private GUIManager? _stubGuiManager;
  private ZNet? _prevZNet;
  private Player? _prevLocalPlayer;
  private PlayerSpawnController? _prevSpawnController;

  // Harmony hook state
  private static GUIManager? _hookGuiManager;
  private static GameObject? _hookCustomGuiFront;
  private static VehicleManager? _hookNearestVehicle;
  private static VehicleDebugHelpers? _hookDebugHelper;
  private static List<VehicleStorageController.StoredVehicleData> _hookStoredVehicles = new();
  private static bool _hookIsServer;
  private static bool _hookIsAdmin;
  private static bool _hookZNetIsServer;
  private static bool _hookGuiButtonClickAll;
  private static HashSet<string> _hookClickedButtons = new(StringComparer.Ordinal);
  private static GameObject[] _hookFindGameObjects = Array.Empty<GameObject>();
  private static ZNetView[] _hookFindZNetViews = Array.Empty<ZNetView>();

  // Captured side effects
  private static int _saveCalls;
  private static int _rebuildBoundsCalls;
  private static int _updateLandPropsCalls;
  private static int _railSyncNameCalls;
  private static int _createPreviewMeshesCalls;
  private static int _renderCollidersCalls;
  private static int _flipShipCalls;
  private static int _toggleCreativeCalls;
  private static int _toggleOceanSwayCalls;
  private static int _activatePendingCalls;
  private static int _forceDestroyCalls;
  private static int _claimDestroyCalls;
  private static int _syncLogoutCalls;
  private static List<LocationVariation> _debugMoveCalls = new();
  private Dictionary<FieldInfo, object?>? _savedVehicleGuiMenuConfigFields;
  private HashSet<string>? _savedVehicleGuiMenuBoundKeys;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_gui_cov_cfg_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    if (PrefabConfig.VehicleLandMaxTreadWidth == null)
    {
      new PrefabConfig().OnBindConfig(cfg);
    }
    if (PhysicsConfig.VehicleCenterOfMassOffset == null)
    {
      new PhysicsConfig().OnBindConfig(cfg);
    }
    if (VehicleGuiMenuConfig.VehicleDebugMenuEnabled == null)
    {
      _savedVehicleGuiMenuConfigFields = SnapshotStaticFields(typeof(VehicleGuiMenuConfig));
      var boundKeys = (HashSet<string>?)typeof(Zolantris.ModUtils.BepInExConfigUtils)
        .GetField("BoundKeys", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
      if (boundKeys != null) _savedVehicleGuiMenuBoundKeys = new HashSet<string>(boundKeys, StringComparer.Ordinal);
      new VehicleGuiMenuConfig().OnBindConfig(cfg);
    }
    if (GuiConfig.VehicleCommandsPanelLocation == null)
    {
      new GuiConfig().OnBindConfig(cfg);
    }
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (_savedVehicleGuiMenuConfigFields != null)
    {
      foreach (var kv in _savedVehicleGuiMenuConfigFields)
        kv.Key.SetValue(null, kv.Value);
      _savedVehicleGuiMenuConfigFields = null;
    }
    if (_savedVehicleGuiMenuBoundKeys != null)
    {
      var boundKeys = (HashSet<string>?)typeof(Zolantris.ModUtils.BepInExConfigUtils)
        .GetField("BoundKeys", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
      if (boundKeys != null)
      {
        boundKeys.Clear();
        foreach (var key in _savedVehicleGuiMenuBoundKeys)
          boundKeys.Add(key);
      }
      _savedVehicleGuiMenuBoundKeys = null;
    }
    try
    {
      if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    }
    catch
    {
      // Best-effort cleanup
    }
  }

  private static Dictionary<FieldInfo, object?> SnapshotStaticFields(Type type)
  {
    var dict = new Dictionary<FieldInfo, object?>();
    foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (field.IsLiteral || field.IsInitOnly) continue;
      dict[field] = field.GetValue(null);
    }
    return dict;
  }

  [SetUp]
  public void SetUp()
  {
    ResetStaticState();
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());

    _customGuiFront = new GameObject("CustomGUIFront", typeof(RectTransform));
    _stubGuiManager = (GUIManager)RuntimeHelpers.GetUninitializedObject(typeof(GUIManager));
    _hookGuiManager = _stubGuiManager;
    _hookCustomGuiFront = _customGuiFront;

    _prevZNet = GetZNetInstance();
    _prevLocalPlayer = Player.m_localPlayer;
    _prevSpawnController = PlayerSpawnController.Instance;

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclegui.{Guid.NewGuid():N}");
    PatchHeadlessEnvironment(_harmony);
  }

  [TearDown]
  public void TearDown()
  {
    SetZNetInstance(_prevZNet);
    Player.m_localPlayer = _prevLocalPlayer;
    PlayerSpawnController.Instance = _prevSpawnController;

    ResetStaticState();
    _harmony.UnpatchAll(_harmony.Id);
    _rbModule.Reset();
    _unity.Dispose();
  }

  private static void ResetStaticState()
  {
    typeof(Zolantris.ModUtils.SingletonBehaviour<VehicleGui>)
      .GetProperty("Instance", AnyMember)!
      .SetValue(null, null);
    VehicleGui.Gui = null;
    VehicleGui.GuiObj = null;
    VehicleGui.VehicleSelectDropdown = null;
    VehicleGui.hasCommandsWindowOpened = false;
    VehicleGui.hasConfigPanelOpened = false;
    VehicleGui.isCommandsToggleButtonVisible = false;
    VehicleGui.isConfigPanelToggleButtonVisible = false;
    VehicleGui.ConfigScrollView = null;
    VehicleGui.LandVehicleTreadDistance_Slider = null;
    VehicleGui.LandVehicleTreadScale_Slider = null;
    VehicleGui.LandVehicleTreadDistance_Input = null;
    VehicleGui.LandVehicleTreadScale_Input = null;
    VehicleGui.VehicleName_Input = null;
    VehicleGui.WaterFloatation_Slider = null;
    VehicleGui.WaterFloatation_Toggle = null;
    VehicleGui.WaterFloatationSliderRow = null;
    VehicleGui.WaterFloatation_Input = null;
    VehicleGui.CurrentSelectedVehicle = null;
    VehicleGui.IsEditing = false;
    VehicleGui._tempVehicleConfig = new VehicleCustomConfig();
    VehicleStorageController.SelectedVehicle = "";

    _hookGuiManager = null;
    _hookCustomGuiFront = null;
    _hookNearestVehicle = null;
    _hookDebugHelper = null;
    _hookStoredVehicles = new List<VehicleStorageController.StoredVehicleData>();
    _hookIsServer = false;
    _hookIsAdmin = false;
    _hookZNetIsServer = false;
    _hookGuiButtonClickAll = false;
    _hookClickedButtons.Clear();
    _hookFindGameObjects = Array.Empty<GameObject>();
    _hookFindZNetViews = Array.Empty<ZNetView>();

    _saveCalls = 0;
    _rebuildBoundsCalls = 0;
    _updateLandPropsCalls = 0;
    _railSyncNameCalls = 0;
    _createPreviewMeshesCalls = 0;
    _renderCollidersCalls = 0;
    _flipShipCalls = 0;
    _toggleCreativeCalls = 0;
    _toggleOceanSwayCalls = 0;
    _activatePendingCalls = 0;
    _forceDestroyCalls = 0;
    _claimDestroyCalls = 0;
    _syncLogoutCalls = 0;
    _debugMoveCalls.Clear();
    Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
  }

  private static ZNet? GetZNetInstance()
  {
    return (ZNet?)typeof(ZNet).GetField("m_instance", AnyMember)?.GetValue(null);
  }

  private static void SetZNetInstance(ZNet? znet)
  {
    typeof(ZNet).GetField("m_instance", AnyMember)?.SetValue(null, znet);
  }

  private ZNet EnableZNet(bool isServer = true)
  {
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    SetZNetInstance(znet);
    _hookZNetIsServer = isServer;
    return znet;
  }

  private static void PatchHeadlessEnvironment(Harmony harmony)
  {
    void SkipMethod(Type type, string methodName, Type[]? paramTypes = null)
    {
      var method = paramTypes != null
        ? AccessTools.Method(type, methodName, paramTypes)
        : AccessTools.DeclaredMethod(type, methodName);
      if (method != null)
      {
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(SkipPrefix)));
      }
    }

    void SkipSetter(Type type, string propName)
    {
      var setter = AccessTools.PropertySetter(type, propName);
      if (setter != null)
      {
        harmony.Patch(setter, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(SkipPrefix)));
      }
    }

    void PatchGetter(Type type, string propName, string prefixName)
    {
      var getter = AccessTools.PropertyGetter(type, propName);
      if (getter != null)
      {
        harmony.Patch(getter, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), prefixName));
      }
    }

    // Unity UI & TMP headless guards
    SkipSetter(typeof(RectTransform), "sendChildDimensionsChange");
    SkipMethod(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    PatchGetter(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset), nameof(ReturnNullFontAsset));
    PatchGetter(typeof(Canvas), nameof(Canvas.isRootCanvas), nameof(ReturnTrue));

    SkipSetter(typeof(Canvas), nameof(Canvas.renderMode));
    SkipSetter(typeof(Canvas), nameof(Canvas.sortingOrder));
    SkipSetter(typeof(Canvas), nameof(Canvas.overrideSorting));
    SkipSetter(typeof(Canvas), nameof(Canvas.scaleFactor));
    SkipSetter(typeof(Canvas), nameof(Canvas.referencePixelsPerUnit));
    SkipMethod(typeof(CanvasScaler), "OnEnable");
    SkipMethod(typeof(CanvasScaler), "OnDisable");
    SkipMethod(typeof(CanvasScaler), "Handle");
    SkipMethod(typeof(RectMask2D), "OnEnable");
    SkipMethod(typeof(RectMask2D), "OnDisable");
    SkipMethod(typeof(Mask), "OnEnable");
    SkipMethod(typeof(Mask), "OnDisable");
    SkipMethod(typeof(UnityEngine.EventSystems.BaseRaycaster), "OnEnable");
    SkipMethod(typeof(UnityEngine.EventSystems.BaseRaycaster), "OnDisable");
    SkipMethod(typeof(Slider), "UpdateVisuals");
    SkipMethod(typeof(Slider), "OnEnable");
    SkipMethod(typeof(Slider), "OnDisable");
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
    SkipMethod(typeof(InputField), "OnEnable");
    SkipMethod(typeof(InputField), "OnDisable");
    SkipMethod(typeof(InputField), "UpdateLabel");
    SkipMethod(typeof(TextMeshProUGUI), "Awake");
    SkipMethod(typeof(TextMeshProUGUI), "OnEnable");
    SkipMethod(typeof(TextMeshProUGUI), "OnDisable");
    SkipMethod(typeof(TextMeshProUGUI), "SetAllDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetLayoutDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetVerticesDirty");
    SkipMethod(typeof(TextMeshProUGUI), "SetMaterialDirty");
    SkipMethod(typeof(TextMeshProUGUI), "Rebuild");
    SkipSetter(typeof(TMP_Text), nameof(TMP_Text.outlineColor));
    SkipSetter(typeof(TMP_Text), nameof(TMP_Text.outlineWidth));
    SkipMethod(typeof(TMP_Dropdown), "Awake");
    SkipMethod(typeof(TMP_Dropdown), "OnEnable");
    SkipMethod(typeof(TMP_Dropdown), "OnDisable");
    SkipMethod(typeof(TMP_Dropdown), nameof(TMP_Dropdown.RefreshShownValue));
    SkipMethod(typeof(TMP_InputField), "Awake");
    SkipMethod(typeof(TMP_InputField), "OnEnable");
    SkipMethod(typeof(TMP_InputField), "OnDisable");
    SkipMethod(typeof(TMP_InputField), "UpdateLabel");

    // Jotunn GUIManager stubs
    PatchGetter(typeof(GUIManager), nameof(GUIManager.Instance), nameof(GetGuiManagerInstance));
    PatchGetter(typeof(GUIManager), nameof(GUIManager.CustomGUIFront), nameof(GetCustomGuiFront));
    PatchGetter(typeof(GUIManager), nameof(GUIManager.ValheimOrange), nameof(GetValheimOrange));
    PatchGetter(typeof(GUIManager), nameof(GUIManager.ValheimToggleColorBlock), nameof(GetToggleColorBlock));

    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateWoodpanel)))
      harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubCreateWoodpanel)));
    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateScrollView)))
      harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubCreateScrollView)));
    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateButton)))
      harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubCreateButton)));
    foreach (var m in typeof(GUIManager).GetMethods(AnyMember).Where(m => m.Name == nameof(GUIManager.CreateInputField)))
      harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubCreateInputField)));

    // Valheim & mod boundary stubs
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubZNetIsServer)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleAdminGate), nameof(VehicleAdminGate.Evaluate)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubAdminGateEvaluate)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManager)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubGetNearestVehicle)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleStorageController), nameof(VehicleStorageController.GetAllVehicles)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubGetAllVehicles)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleStorageController), nameof(VehicleStorageController.RefreshVehicleSelectionGui)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleDebugHelpers), nameof(VehicleDebugHelpers.GetOnboardVehicleDebugHelper)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubGetDebugHelper)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleDebugHelpers), nameof(VehicleDebugHelpers.StartRenderAllCollidersLoop)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubRenderColliders)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleDebugHelpers), nameof(VehicleDebugHelpers.FlipShip)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubFlipShip)));
    var baseSyncType = typeof(VehicleConfigSyncComponent).BaseType!;
    var saveMethod = AccessTools.DeclaredMethod(baseSyncType, nameof(VehicleConfigSyncComponent.Save), new[] { typeof(ZDO), typeof(string[]) });
    if (saveMethod != null)
    {
      harmony.Patch(saveMethod, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubConfigSave)));
    }
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ForceRebuildBounds)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubRebuildBounds)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartActivatePendingPieces)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubActivatePending)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.UpdateLandMovementControllerProperties)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubUpdateLandProps)));
    Zolantris.ModUtils.Interfaces.RailServiceRegistry.Register(VehicleRails.Services.RailNetworkService.Instance);
    harmony.Patch(
      AccessTools.Method(typeof(RailCarMovementDriver), nameof(RailCarMovementDriver.SyncVehicleNameToRailNetwork)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubRailSyncName)));
    harmony.Patch(
      AccessTools.DeclaredMethod(typeof(ConvexHullAPI), nameof(ConvexHullAPI.CreatePreviewConvexHullMeshes)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubCreatePreviewMeshes)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.ToggleCreativeMode)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubToggleCreative)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.VehicleToggleOceanSway)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubToggleOceanSway)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleDeletionRPC), nameof(VehicleDeletionRPC.RequestForceDestroyVehicle)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubForceDestroy)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleDeletionRPC), nameof(VehicleDeletionRPC.ClaimAndDestroyNetView)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubClaimDestroy)));
    harmony.Patch(
      AccessTools.Method(typeof(PlayerSpawnController), nameof(PlayerSpawnController.SyncLogoutPoint)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubSyncLogout)));
    harmony.Patch(
      AccessTools.Method(typeof(PlayerSpawnController), nameof(PlayerSpawnController.DEBUG_MoveTo)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubDebugMoveTo)));

    // IMGUI stubs for DrawVehicleDebugCommandsMenu & DrawDeveloperDebugCommandsWindow
    var guiLayoutType = AccessTools.TypeByName("UnityEngine.GUILayout");
    var guiStyleType = AccessTools.TypeByName("UnityEngine.GUIStyle");
    var guiLayoutOptionArrayType = AccessTools.TypeByName("UnityEngine.GUILayoutOption")?.MakeArrayType();
    if (guiLayoutType != null && guiStyleType != null)
    {
      var beginArea = AccessTools.Method(guiLayoutType, "BeginArea", new[] { typeof(Rect), guiStyleType });
      if (beginArea != null) harmony.Patch(beginArea, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(SkipPrefix)));
      var endArea = AccessTools.Method(guiLayoutType, "EndArea", Type.EmptyTypes);
      if (endArea != null) harmony.Patch(endArea, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(SkipPrefix)));
      if (guiLayoutOptionArrayType != null)
      {
        var guiButton = AccessTools.Method(guiLayoutType, "Button", new[] { typeof(string), guiLayoutOptionArrayType });
        if (guiButton != null) harmony.Patch(guiButton, prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubGuiLayoutButton)));
      }
    }

    // Resources.FindObjectsOfTypeAll<T> stubs
    var findAllGeneric = typeof(Resources)
      .GetMethods(BindingFlags.Public | BindingFlags.Static)
      .First(m => m.Name == nameof(Resources.FindObjectsOfTypeAll) && m.IsGenericMethodDefinition);
    harmony.Patch(
      findAllGeneric.MakeGenericMethod(typeof(GameObject)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubFindAllGameObjects)));
    harmony.Patch(
      findAllGeneric.MakeGenericMethod(typeof(ZNetView)),
      prefix: new HarmonyMethod(typeof(VehicleGuiCoverageTests), nameof(StubFindAllZNetViews)));
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnNullFontAsset(ref TMP_FontAsset? __result) { __result = null; return false; }
  private static bool ReturnScreenWidth(ref int __result) { __result = 1920; return false; }
  private static bool ReturnScreenHeight(ref int __result) { __result = 1080; return false; }
  private static bool GetGuiManagerInstance(ref GUIManager? __result) { __result = _hookGuiManager; return false; }
  private static bool GetCustomGuiFront(ref GameObject? __result) { __result = _hookCustomGuiFront; return false; }
  private static bool GetValheimOrange(ref Color __result) { __result = new Color(1f, 0.5f, 0f, 1f); return false; }
  private static bool GetToggleColorBlock(ref ColorBlock __result) { __result = ColorBlock.defaultColorBlock; return false; }
  private static bool StubZNetIsServer(ref bool __result) { __result = _hookZNetIsServer; return false; }
  private static bool StubAdminGateEvaluate(ref AdminGateBadge __result)
  {
    __result = new AdminGateBadge(_hookIsAdmin, _hookIsAdmin, _hookIsAdmin ? VehicleAdminGate.AdminBadgeText : VehicleAdminGate.AdminOnlyBadgeText);
    return false;
  }
  private static bool StubGetNearestVehicle(ref VehicleManager? __result) { __result = _hookNearestVehicle; return false; }
  private static bool StubGetAllVehicles(ref List<VehicleStorageController.StoredVehicleData> __result) { __result = _hookStoredVehicles; return false; }
  private static bool StubGetDebugHelper(ref VehicleDebugHelpers? __result) { __result = _hookDebugHelper; return false; }
  private static bool StubRenderColliders() { _renderCollidersCalls++; return false; }
  private static bool StubFlipShip() { _flipShipCalls++; return false; }
  private static bool StubConfigSave() { _saveCalls++; return false; }
  private static bool StubRebuildBounds() { _rebuildBoundsCalls++; return false; }
  private static bool StubActivatePending() { _activatePendingCalls++; return false; }
  private static bool StubUpdateLandProps() { _updateLandPropsCalls++; return false; }
  private static bool StubRailSyncName() { _railSyncNameCalls++; return false; }
  private static bool StubCreatePreviewMeshes() { _createPreviewMeshesCalls++; return false; }
  private static bool StubToggleCreative() { _toggleCreativeCalls++; return false; }
  private static bool StubToggleOceanSway() { _toggleOceanSwayCalls++; return false; }
  private static bool StubForceDestroy() { _forceDestroyCalls++; return false; }
  private static bool StubClaimDestroy() { _claimDestroyCalls++; return false; }
  private static bool StubSyncLogout() { _syncLogoutCalls++; return false; }
  private static bool StubDebugMoveTo(LocationVariation locationVariationType) { _debugMoveCalls.Add(locationVariationType); return false; }
  private static bool StubGuiLayoutButton(string text, ref bool __result)
  {
    __result = _hookGuiButtonClickAll || _hookClickedButtons.Contains(text);
    return false;
  }
  private static bool StubFindAllGameObjects(ref GameObject[] __result) { __result = _hookFindGameObjects; return false; }
  private static bool StubFindAllZNetViews(ref ZNetView[] __result) { __result = _hookFindZNetViews; return false; }

  private static bool StubCreateWoodpanel(Transform parent, ref GameObject __result)
  {
    var panel = new GameObject("Woodpanel", typeof(RectTransform), typeof(Image));
    panel.transform.SetParent(parent, false);
    __result = panel;
    return false;
  }

  private static bool StubCreateScrollView(Transform parent, ref GameObject __result)
  {
    var root = new GameObject("ScrollViewRoot", typeof(RectTransform));
    root.transform.SetParent(parent, false);
    var scrollView = new GameObject("Scroll View", typeof(RectTransform));
    scrollView.transform.SetParent(root.transform, false);
    var viewport = new GameObject("Viewport", typeof(RectTransform));
    viewport.transform.SetParent(scrollView.transform, false);
    var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup));
    content.transform.SetParent(viewport.transform, false);
    __result = root;
    return false;
  }

  private static bool StubCreateButton(string text, Transform parent, ref GameObject __result)
  {
    var btnGo = new GameObject($"Btn_{text}", typeof(RectTransform), typeof(Button), typeof(Text));
    btnGo.transform.SetParent(parent, false);
    btnGo.GetComponent<Text>().text = text;
    __result = btnGo;
    return false;
  }

  private static bool StubCreateInputField(Transform parent, ref GameObject __result)
  {
    var inputGo = new GameObject("InputField", typeof(RectTransform), typeof(InputField));
    inputGo.transform.SetParent(parent, false);
    __result = inputGo;
    return false;
  }

  private VehicleManager CreateMockVehicleManager(bool isLandVehicle, bool withRailDriver = false, bool withMovementBody = false)
  {
    var go = new GameObject(isLandVehicle ? "LandVehicleMgr" : "WaterVehicleMgr");
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(go, manager);

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    typeof(ZNetView).GetField("m_zdo", AnyMember)?.SetValue(nview, zdo);
    manager.m_nview = nview;

    var configSync = (VehicleConfigSyncComponent)RuntimeHelpers.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    _unity.Registry.RegisterComponent(go, configSync);
    typeof(VehicleConfigSyncComponent).BaseType!
      .GetField("_customConfig", AnyMember)
      ?.SetValue(configSync, new VehicleCustomConfig
      {
        VehicleName = isLandVehicle ? "LandRover" : "SeaDrakkar",
        TreadDistance = 3f,
        TreadScaleX = 1.5f,
        HasCustomFloatationHeight = true,
        CustomFloatationHeight = 2.5f
      });
    manager.VehicleConfigSync = configSync;
    typeof(VehicleManager).GetField("_hasInitPrefabSync", AnyMember)?.SetValue(manager, true);
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(manager, isLandVehicle);

    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(go, pieces);
    pieces.m_nview = nview;
    var hull = (ConvexHullComponent)RuntimeHelpers.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(go, hull);
    hull.PreviewMode = ConvexHullAPI.PreviewModes.None;
    pieces.convexHullComponent = hull;
    manager.PiecesController = pieces;

    if (isLandVehicle)
    {
      var landCtrl = (VehicleLandMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleLandMovementController));
      _unity.Registry.RegisterComponent(go, landCtrl);
      manager.LandMovementController = landCtrl;
    }

    if (withRailDriver)
    {
      var railDriver = (RailCarMovementDriver)RuntimeHelpers.GetUninitializedObject(typeof(RailCarMovementDriver));
      _unity.Registry.RegisterComponent(go, railDriver);
    }

    if (withMovementBody)
    {
      var moveCtrl = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
      _unity.Registry.RegisterComponent(go, moveCtrl);
      var rb = go.AddComponent<Rigidbody>();
      moveCtrl.m_body = rb;
      manager.MovementController = moveCtrl;
    }

    return manager;
  }

  private static Button FindTmpButtonByText(Transform root, string label)
  {
    foreach (var btn in root.GetComponentsInChildren<Button>(true))
    {
      var txt = btn.GetComponentInChildren<TextMeshProUGUI>(true);
      if (txt != null && string.Equals(txt.text, label, StringComparison.Ordinal))
      {
        return btn;
      }
    }
    throw new AssertionException($"TMP Button '{label}' not found under '{root.name}'.");
  }

  // =========================================================================
  // Tests
  // =========================================================================

  [Test]
  public void AddRemoveVehicleGui_Lifecycle_ToggleAndVisibilityPaths()
  {
    // Without ZNet.instance, AddRemoveVehicleGui is a safe no-op.
    SetZNetInstance(null);
    VehicleGui.AddRemoveVehicleGui();
    Assert.That(VehicleGui.Gui, Is.Null);
    Assert.That(VehicleGui.GuiObj, Is.Null);

    // HideOrShowCommandPanel / HideOrShowVehicleConfigPanel when Instance == null delegate to AddRemoveVehicleGui.
    VehicleGui.HideOrShowCommandPanel(true, true);
    VehicleGui.HideOrShowVehicleConfigPanel(true, true);
    Assert.That(VehicleGui.Gui, Is.Null);

    // Enable ZNet and create VehicleGui.
    EnableZNet(isServer: true);
    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = false;
    VehicleGui.AddRemoveVehicleGui();

    Assert.That(VehicleGui.Gui, Is.Not.Null);
    Assert.That(VehicleGui.GuiObj, Is.Not.Null);
    Assert.That(VehicleGui.Instance, Is.SameAs(VehicleGui.Gui));

    // Toggle and Set states for Commands and Config panels.
    VehicleGui.SetConfigPanelState(true);
    Assert.That(VehicleGui.hasConfigPanelOpened, Is.True);
    VehicleGui.ToggleConfigPanelState(false);
    Assert.That(VehicleGui.hasConfigPanelOpened, Is.False);

    VehicleGui.ToggleCommandsPanelState(false);
    Assert.That(VehicleGui.hasCommandsWindowOpened, Is.True);
    VehicleGui.ToggleCommandsPanelState(true);
    Assert.That(VehicleGui.hasCommandsWindowOpened, Is.False);

    VehicleGui.SetCommandsPanelState(true);
    Assert.That(VehicleGui.hasCommandsWindowOpened, Is.True);

    // Invoke toggle button click handlers (OnWindowCommandsPanelToggle & OnConfigCommandsPanelToggle).
    var cmdToggleWin = (GameObject)typeof(VehicleGui).GetField("commandsToggleButtonWindow", AnyMember)!.GetValue(VehicleGui.Gui)!;
    var cfgToggleWin = (GameObject)typeof(VehicleGui).GetField("configToggleButtonWindow", AnyMember)!.GetValue(VehicleGui.Gui)!;
    cmdToggleWin.GetComponentInChildren<Button>(true).onClick.Invoke();
    cmdToggleWin.GetComponentInChildren<Button>(true).onClick.Invoke();
    cfgToggleWin.GetComponentInChildren<Button>(true).onClick.Invoke();

    // Exercise Start / OnEnable / InitPanel guard when GUIManager is null.
    typeof(VehicleGui).GetMethod("Start", AnyMember)!.Invoke(VehicleGui.Gui, null);
    typeof(VehicleGui).GetMethod("OnEnable", AnyMember)!.Invoke(VehicleGui.Gui, null);

    var prevMgr = _hookGuiManager;
    _hookGuiManager = null;
    VehicleGui.Gui!.InitPanel();
    _hookGuiManager = prevMgr;

    // Exercise HideOrShowPanel with null entry in toggleObjects and null Instance.
    var list = (List<GameObject>)typeof(VehicleGui).GetField("commandsPanelToggleObjects", AnyMember)!.GetValue(VehicleGui.Gui)!;
    list.Add(null!);
    VehicleGui.HideOrShowCommandPanel(true, true);

    // Calling AddRemoveVehicleGui again cleanly destroys previous Gui & GuiObj and recreates.
    var oldGui = VehicleGui.Gui;
    VehicleGui.AddRemoveVehicleGui();
    Assert.That(VehicleGui.Gui, Is.Not.Null);
    Assert.That(VehicleGui.Gui, Is.Not.SameAs(oldGui));

    // OnDisable calls RemoveGui.
    typeof(VehicleGui).GetMethod("OnDisable", AnyMember)!.Invoke(VehicleGui.Gui, null);
    Assert.That(typeof(VehicleGui).GetField("commandsWindow", AnyMember)!.GetValue(VehicleGui.Gui), Is.Null);
  }

  [Test]
  public void VehicleSelectOnDropdownChanged_And_InputButtonDropdownFactories()
  {
    EnableZNet(isServer: false);
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = false;
    VehicleGui.AddRemoveVehicleGui();
    var gui = VehicleGui.Gui!;

    // VehicleSelectOnDropdownChanged: index 0, valid index, out-of-range index.
    _hookStoredVehicles = new List<VehicleStorageController.StoredVehicleData>
    {
      new() { VehicleName = "DrakkarOne" },
      new() { VehicleName = "LandTankTwo" }
    };

    VehicleGui.VehicleSelectOnDropdownChanged(1);
    Assert.That(VehicleStorageController.SelectedVehicle, Is.EqualTo("DrakkarOne"));

    VehicleGui.VehicleSelectOnDropdownChanged(0);
    Assert.That(VehicleStorageController.SelectedVehicle, Is.EqualTo(""));

    VehicleGui.VehicleSelectOnDropdownChanged(99);
    Assert.That(VehicleStorageController.SelectedVehicle, Is.EqualTo(""));

    // AddDropdownWithAction: with all callbacks AND with null OnDropdownChanged.
    var parent = new GameObject("DropdownParent", typeof(RectTransform)).transform;
    var dropdownChangedVal = -1;
    var createdDropdown = false;
    var hoverCalled = false;
    var ddGo = VehicleGui.AddDropdownWithAction(new GenericInputAction
    {
      title = "TestDD",
      inputType = InputType.Dropdown,
      OnDropdownChanged = v => dropdownChangedVal = v,
      OnPointerEnterAction = _ => hoverCalled = true,
      OnCreateDropdown = _ => createdDropdown = true
    }, 0, 100f, parent);
    Assert.That(createdDropdown, Is.True);
    var ddComp = ddGo.GetComponent<TMP_Dropdown>();
    ddComp.onValueChanged.Invoke(2);
    Assert.That(dropdownChangedVal, Is.EqualTo(2));
    ddGo.GetComponent<DropdownRefreshOnHover>().OnPointerEnterAction?.Invoke(ddComp);
    Assert.That(hoverCalled, Is.True);

    // Null OnDropdownChanged logs error cleanly without throwing.
    var ddNullGo = VehicleGui.AddDropdownWithAction(new GenericInputAction { title = "NoCallback" }, 1, 100f, parent);
    Assert.That(ddNullGo, Is.Not.Null);

    // AddInputWithAction: valid float and invalid string submission.
    var inputGo = gui.AddInputWithAction(new GenericInputAction { title = "NumInput", inputType = InputType.Input }, 0, 50f, parent);
    var inputField = inputGo.GetComponent<InputField>();
    Assert.DoesNotThrow(() => inputField.onSubmit.Invoke("12.5"));
    Assert.DoesNotThrow(() => inputField.onSubmit.Invoke("not_a_float"));

    // AddButtonWithAction: click invokes OnButtonPress and sets fontSize.
    var clicked = false;
    var btnGo = gui.AddButtonWithAction(new GenericInputAction { title = "ClickMe", OnButtonPress = () => clicked = true }, 0, 50f, parent);
    btnGo.GetComponent<Button>().onClick.Invoke();
    Assert.That(clicked, Is.True);

    // CreateCommandsShortcutPanel with InputType.Input and invalid InputType.
    VehicleGUIItems.commandButtonActions.Add(new GenericInputAction { title = "TempInput", inputType = InputType.Input });
    try
    {
      typeof(VehicleGui).GetField("commandsToggleButtonWindow", AnyMember)!.SetValue(gui, null);
      VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = true;
      typeof(VehicleGui).GetMethod("CreateCommandsShortcutPanel", AnyMember)!.Invoke(gui, null);
    }
    finally
    {
      VehicleGUIItems.commandButtonActions.RemoveAt(VehicleGUIItems.commandButtonActions.Count - 1);
    }

    // Invalid InputType throws ArgumentOutOfRangeException.
    VehicleGUIItems.commandButtonActions.Add(new GenericInputAction { title = "Invalid", inputType = (InputType)999 });
    try
    {
      typeof(VehicleGui).GetField("commandsToggleButtonWindow", AnyMember)!.SetValue(gui, null);
      var ex = Assert.Throws<TargetInvocationException>(() =>
        typeof(VehicleGui).GetMethod("CreateCommandsShortcutPanel", AnyMember)!.Invoke(gui, null));
      Assert.That(ex!.InnerException, Is.TypeOf<ArgumentOutOfRangeException>());
    }
    finally
    {
      VehicleGUIItems.commandButtonActions.RemoveAt(VehicleGUIItems.commandButtonActions.Count - 1);
    }
  }

  [Test]
  public void ConfigPanel_WaterAndLandVehicles_SlidersTogglesSaveAndReset()
  {
    EnableZNet(isServer: true);

    // 1. Water vehicle config panel: name input, floatation toggle, floatation slider, Save, Reset.
    var waterVehicle = CreateMockVehicleManager(isLandVehicle: false, withRailDriver: true);
    _hookNearestVehicle = waterVehicle;

    VehicleGui.AddRemoveVehicleGui();
    var gui = VehicleGui.Gui!;
    var configWindow = (GameObject)typeof(VehicleGui).GetField("configWindow", AnyMember)!.GetValue(gui)!;

    Assert.That(VehicleGui.VehicleName_Input, Is.Not.Null);
    Assert.That(VehicleGui.WaterFloatation_Toggle, Is.Not.Null);
    Assert.That(VehicleGui.WaterFloatation_Slider, Is.Not.Null);

    // Attach a WaterFloatation_Input so SyncConfigInputValue non-null path is also exercised.
    var waterInputGo = new GameObject("WaterInput", typeof(RectTransform), typeof(TMP_InputField));
    VehicleGui.WaterFloatation_Input = waterInputGo.GetComponent<TMP_InputField>();

    VehicleGui.VehicleName_Input!.onValueChanged.Invoke("Stormbreaker");
    VehicleGui.VehicleName_Input.onEndEdit.Invoke("Stormbreaker");
    Assert.That(VehicleGui._tempVehicleConfig.VehicleName, Is.EqualTo("Stormbreaker"));
    Assert.That(VehicleGui.IsEditing, Is.True);

    VehicleGui.WaterFloatation_Toggle!.onValueChanged.Invoke(false);
    Assert.That(VehicleGui._tempVehicleConfig.HasCustomFloatationHeight, Is.False);
    Assert.That(VehicleGui.WaterFloatationSliderRow!.activeSelf, Is.False);

    VehicleGui.WaterFloatation_Toggle.onValueChanged.Invoke(true);
    Assert.That(VehicleGui.WaterFloatationSliderRow.activeSelf, Is.True);

    VehicleGui.WaterFloatation_Slider!.onValueChanged.Invoke(6.5f);
    Assert.That(VehicleGui._tempVehicleConfig.CustomFloatationHeight, Is.EqualTo(6.5f));
    Assert.That(VehicleGui._tempVehicleConfig.HasCustomFloatationHeight, Is.True);

    // Click Save button -> calls OnConfigSave(false) and SetSavedState().
    FindTmpButtonByText(configWindow.transform, SwivelUIPanelStrings.Save).onClick.Invoke();
    Assert.Multiple(() =>
    {
      Assert.That(VehicleGui.IsEditing, Is.False);
      Assert.That(_saveCalls, Is.EqualTo(1));
      Assert.That(_railSyncNameCalls, Is.EqualTo(1));
      Assert.That(_rebuildBoundsCalls, Is.EqualTo(1));
      Assert.That(waterVehicle.VehicleConfigSync.Config.VehicleName, Is.EqualTo("Stormbreaker"));
    });

    // Click Reset button -> resets _tempVehicleConfig and sets IsEditing = true.
    FindTmpButtonByText(configWindow.transform, ModTranslations.SharedKeys_Reset).onClick.Invoke();
    Assert.That(VehicleGui.IsEditing, Is.True);

    // 2. Land vehicle config panel: tread distance, tread scale, Save, Reset, and OnConfigSave(isReset: true).
    var landVehicle = CreateMockVehicleManager(isLandVehicle: true);
    _hookNearestVehicle = landVehicle;
    VehicleGui.CurrentSelectedVehicle = null;

    var landDistInputGo = new GameObject("LandDistInput", typeof(RectTransform), typeof(TMP_InputField));
    var landScaleInputGo = new GameObject("LandScaleInput", typeof(RectTransform), typeof(TMP_InputField));
    VehicleGui.LandVehicleTreadDistance_Input = landDistInputGo.GetComponent<TMP_InputField>();
    VehicleGui.LandVehicleTreadScale_Input = landScaleInputGo.GetComponent<TMP_InputField>();

    typeof(VehicleGui).GetMethod("CreateVehicleConfigShortcutPanel", AnyMember)!.Invoke(gui, null);
    configWindow = (GameObject)typeof(VehicleGui).GetField("configWindow", AnyMember)!.GetValue(gui)!;

    Assert.That(VehicleGui.LandVehicleTreadDistance_Slider, Is.Not.Null);
    Assert.That(VehicleGui.LandVehicleTreadScale_Slider, Is.Not.Null);

    VehicleGui.LandVehicleTreadDistance_Slider!.onValueChanged.Invoke(8.5f);
    VehicleGui.LandVehicleTreadScale_Slider!.onValueChanged.Invoke(2.5f);
    Assert.That(VehicleGui._tempVehicleConfig.TreadDistance, Is.EqualTo(8.5f));
    Assert.That(VehicleGui._tempVehicleConfig.TreadScaleX, Is.EqualTo(2.5f));

    // Reset button updates land vehicle sliders and inputs.
    FindTmpButtonByText(configWindow.transform, ModTranslations.SharedKeys_Reset).onClick.Invoke();
    Assert.That(VehicleGui.IsEditing, Is.True);

    // OnConfigSave(isReset: true) resets temp config and updates land movement controller properties.
    VehicleGui.OnConfigSave(isReset: true);
    Assert.That(_updateLandPropsCalls, Is.EqualTo(1));

    // OnConfigSave when no nearest vehicle returns cleanly.
    _hookNearestVehicle = null;
    VehicleGui.CurrentSelectedVehicle = null;
    var prevSaves = _saveCalls;
    VehicleGui.OnConfigSave(isReset: false);
    Assert.That(_saveCalls, Is.EqualTo(prevSaves));
  }

  [Test]
  public void Debuggers_Helpers_And_DebugCommandMenus_InvokeExpectedProductionActions()
  {
    EnableZNet(isServer: true);
    VehicleGui.AddRemoveVehicleGui();
    var gui = VehicleGui.Gui!;

    // Helper methods: TryParseConfigFloat, GetShipMovementOffset, _getCurrentVehicleGenericInputAction.
    var tryParse = typeof(VehicleGui).GetMethod("TryParseConfigFloat", AnyMember)!;
    var argsValid = new object[] { "3.25", 0f };
    Assert.That((bool)tryParse.Invoke(null, argsValid)!, Is.True);
    Assert.That((float)argsValid[1], Is.EqualTo(3.25f).Within(0.001f));
    var argsInvalid = new object[] { "invalid", 0f };
    Assert.That((bool)tryParse.Invoke(null, argsInvalid)!, Is.False);

    var getOffset = typeof(VehicleGui).GetMethod("GetShipMovementOffset", AnyMember)!;
    typeof(VehicleGui).GetField("ShipMovementOffsetText", AnyMember)!.SetValue(gui, "1,2,3");
    Assert.That((Vector3)getOffset.Invoke(gui, null)!, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    typeof(VehicleGui).GetField("ShipMovementOffsetText", AnyMember)!.SetValue(gui, "bad");
    Assert.That((Vector3)getOffset.Invoke(gui, null)!, Is.EqualTo(Vector3.zero));

    var getCurrentAction = (GenericInputAction)typeof(VehicleGui).GetField("_getCurrentVehicleGenericInputAction", AnyMember)!.GetValue(gui)!;
    _hookNearestVehicle = null;
    getCurrentAction.OnButtonPress();
    Assert.That(gui.targetInstance, Is.Null);

    var vehicle = CreateMockVehicleManager(isLandVehicle: false, withMovementBody: true);
    _hookNearestVehicle = vehicle;
    getCurrentAction.OnButtonPress();
    Assert.That(gui.targetInstance, Is.SameAs(vehicle));

    // ToggleConvexHullDebugger: None -> Bubble -> Debug -> Bubble, plus null vehicle.
    _hookNearestVehicle = null;
    VehicleGui.ToggleConvexHullDebugger();
    Assert.That(_createPreviewMeshesCalls, Is.EqualTo(0));

    _hookNearestVehicle = vehicle;
    VehicleGui.ToggleConvexHullDebugger();
    Assert.That(vehicle.PiecesController!.convexHullComponent.PreviewMode, Is.EqualTo(ConvexHullAPI.PreviewModes.Bubble));
    VehicleGui.ToggleConvexHullDebugger();
    Assert.That(vehicle.PiecesController.convexHullComponent.PreviewMode, Is.EqualTo(ConvexHullAPI.PreviewModes.Debug));
    VehicleGui.ToggleConvexHullDebugger();
    Assert.That(vehicle.PiecesController.convexHullComponent.PreviewMode, Is.EqualTo(ConvexHullAPI.PreviewModes.Bubble));
    Assert.That(_createPreviewMeshesCalls, Is.EqualTo(3));

    // ToggleColliderDebugger: null vehicle, null debug helper, valid debug helper.
    _hookNearestVehicle = null;
    VehicleGui.ToggleColliderDebugger();
    Assert.That(_renderCollidersCalls, Is.EqualTo(0));

    _hookNearestVehicle = vehicle;
    _hookDebugHelper = null;
    VehicleGui.ToggleColliderDebugger();
    Assert.That(vehicle.Instance.HasVehicleDebugger, Is.True);
    Assert.That(_renderCollidersCalls, Is.EqualTo(0));

    var debugHelperGo = new GameObject("DebugHelper");
    _hookDebugHelper = (VehicleDebugHelpers)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDebugHelpers));
    _unity.Registry.RegisterComponent(debugHelperGo, _hookDebugHelper);
    VehicleGui.ToggleColliderDebugger();
    Assert.That(vehicle.Instance.HasVehicleDebugger, Is.False);
    Assert.That(_renderCollidersCalls, Is.EqualTo(1));

    // DrawVehicleDebugCommandsMenu: verify all 6 buttons invoke their production handlers.
    _hookGuiButtonClickAll = true;
    typeof(VehicleGui).GetMethod("DrawVehicleDebugCommandsMenu", AnyMember)!.Invoke(gui, null);
    Assert.Multiple(() =>
    {
      Assert.That(_toggleCreativeCalls, Is.EqualTo(1));
      Assert.That(_activatePendingCalls, Is.EqualTo(1));
      Assert.That(_flipShipCalls, Is.EqualTo(1));
      Assert.That(_toggleOceanSwayCalls, Is.EqualTo(1));
    });

    // DrawDeveloperDebugCommandsWindow (DEBUG): verify all developer buttons.
    var playerGo = new GameObject("LocalPlayer");
    playerGo.transform.SetParent(vehicle.transform, false);
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    Player.m_localPlayer = player;

    var spawnGo = new GameObject($"{PrefabNames.PlayerSpawnControllerObj}(Clone)");
    var spawnCtrl = (PlayerSpawnController)RuntimeHelpers.GetUninitializedObject(typeof(PlayerSpawnController));
    _unity.Registry.RegisterComponent(spawnGo, spawnCtrl);
    PlayerSpawnController.Instance = spawnCtrl;

    // Prepare Resources.FindObjectsOfTypeAll arrays for Delete All Vehicles (one with VehicleManager, one orphan ZNetView).
    var orphanGo = new GameObject($"{PrefabNames.WaterVehicleShip}(Clone)");
    var orphanNv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(orphanGo, orphanNv);

    var managedGo = new GameObject($"{PrefabNames.LandVehicle}(Clone)");
    var managedNv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(managedGo, managedNv);
    var managedMgr = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(managedGo, managedMgr);

    _hookFindGameObjects = new[] { spawnGo };
    _hookFindZNetViews = new[] { managedNv, orphanNv };

    var initialPos = vehicle.MovementController!.m_body.position;
    typeof(VehicleGui).GetMethod("DrawDeveloperDebugCommandsWindow", AnyMember)!.Invoke(gui, null);
    _rbModule.SimulateStep();

#if DEBUG
    Assert.Multiple(() =>
    {
      Assert.That(_forceDestroyCalls, Is.EqualTo(2)); // Delete ShipZDO + Delete All Vehicles (managed)
      Assert.That(_claimDestroyCalls, Is.EqualTo(1)); // Delete All Vehicles (orphan)
      Assert.That(_syncLogoutCalls, Is.EqualTo(1));
      Assert.That(_debugMoveCalls, Is.EqualTo(new[] { LocationVariation.Spawn, LocationVariation.Logout }));
      Assert.That(vehicle.MovementController.m_body.position, Is.EqualTo(initialPos + Vector3.forward));
    });
#endif
  }
}
