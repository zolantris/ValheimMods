using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
[NonParallelizable]
public class VehicleCoreMiscConfigsTests
{
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo BoundKeysField =
    typeof(BepInExConfigUtils).GetField("BoundKeys", AnyStatic)!;
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyStatic)!;
  private static readonly FieldInfo ScreenSizeChangedEventField =
    typeof(ScreenSizeWatcher).GetField(nameof(ScreenSizeWatcher.OnScreenSizeChanged), AnyStatic)!;
  private static readonly FieldInfo VehicleGuiInstanceBacking =
    typeof(SingletonBehaviour<VehicleGui>).GetProperty("Instance", AnyStatic)!
      .DeclaringType!.GetField("<Instance>k__BackingField", AnyStatic)!;

  private static readonly string[] TestBoundKeyPrefixes =
  {
    "Camera Optimizations.",
    "Camera Zoom.",
    "Gui.",
    "Vehicle Debugging.",
    "Vehicle Pieces.",
    "Debug."
  };

  private UnityTestHarness _unity = null!;
  private UnityUiHarnessModule _uiModule = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private ConfigFile _config = null!;

  private static bool _interceptVehicleGui;
  private static Harmony? _vehicleGuiGuard;
  private static Camera? _hookMainCamera;
  private static int _addRemoveCullingCalls;
  private static int _addRemoveGuiCalls;
  private static readonly List<bool> SetCommandsPanelStateCalls = new();

  private HashSet<string> _savedBoundKeys = null!;
  private object? _prevZNet;
  private Delegate? _prevScreenSizeChanged;
  private bool _prevRuntimeDebugLineEnabled;
  private bool _prevBatchedLoggingEnabled;
  private float _prevBatchedInterval;
  private bool _prevConvexPointDumping;
  private float _prevRebuildBoundsDelay;
  private VehicleGui? _prevVehicleGuiInstance;
  private ConfigFile? _prevVehicleGuiConfig;

  private Dictionary<FieldInfo, object?> _savedStaticFields = null!;

  [SetUp]
  public void SetUp()
  {
    EnsureVehicleGuiGuard();
    _interceptVehicleGui = true;
    _unity = new UnityTestHarness();
    _uiModule = new UnityUiHarnessModule();
    _unity.UseModule(_uiModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.miscconfigs.{Guid.NewGuid():N}");
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_misc_cfg_{Guid.NewGuid():N}.cfg");
    _config = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _hookMainCamera = null;
    _addRemoveCullingCalls = 0;
    _addRemoveGuiCalls = 0;
    SetCommandsPanelStateCalls.Clear();

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    _savedBoundKeys = new HashSet<string>(boundKeys, StringComparer.Ordinal);
    boundKeys.RemoveWhere(k =>
    {
      for (var i = 0; i < TestBoundKeyPrefixes.Length; i++)
      {
        if (k.StartsWith(TestBoundKeyPrefixes[i], StringComparison.Ordinal))
          return true;
      }
      return false;
    });

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevScreenSizeChanged = (Delegate?)ScreenSizeChangedEventField.GetValue(null);
    ScreenSizeChangedEventField.SetValue(null, null);

    _prevRuntimeDebugLineEnabled = RuntimeDebugLineDrawer.IsEnabled;
    _prevBatchedLoggingEnabled = BatchedLogger.IsLoggingEnabled;
    _prevBatchedInterval = BatchedLogger.BatchIntervalFrequencyInSeconds;
    _prevConvexPointDumping = ConvexHullCalculator.hasPointDumpingEnabled;
    _prevRebuildBoundsDelay = BasePiecesController.RebuildBoundsDelayPerPiece;
    _prevVehicleGuiInstance = (VehicleGui?)VehicleGuiInstanceBacking.GetValue(null);
    _prevVehicleGuiConfig = VehicleGuiMenuConfig.Config;

    _savedStaticFields = SnapshotStaticFields(typeof(CameraConfig));
    foreach (var kv in SnapshotStaticFields(typeof(GuiConfig)))
      _savedStaticFields[kv.Key] = kv.Value;
    foreach (var kv in SnapshotStaticFields(typeof(VehicleGuiMenuConfig)))
      _savedStaticFields[kv.Key] = kv.Value;

    var mainCamGetter = AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main));
    if (mainCamGetter != null)
    {
      _harmony.Patch(mainCamGetter, prefix: new HarmonyMethod(typeof(VehicleCoreMiscConfigsTests), nameof(GetHookMainCamera)));
    }
    _harmony.Patch(
      AccessTools.Method(typeof(GameCamera), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleCoreMiscConfigsTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleCameraCullingComponent), nameof(VehicleCameraCullingComponent.AddOrRemoveCameraCulling)),
      prefix: new HarmonyMethod(typeof(VehicleCoreMiscConfigsTests), nameof(OnAddRemoveCulling)));
  }

  private static void EnsureVehicleGuiGuard()
  {
    if (_vehicleGuiGuard != null) return;
    _vehicleGuiGuard = new Harmony("com.valheimvehicles.tests.miscconfigs.vehiclegui.guard");
    _vehicleGuiGuard.Patch(
      AccessTools.Method(typeof(VehicleGui), nameof(VehicleGui.AddRemoveVehicleGui)),
      prefix: new HarmonyMethod(typeof(VehicleCoreMiscConfigsTests), nameof(OnAddRemoveGui)));
    _vehicleGuiGuard.Patch(
      AccessTools.Method(typeof(VehicleGui), nameof(VehicleGui.SetCommandsPanelState)),
      prefix: new HarmonyMethod(typeof(VehicleCoreMiscConfigsTests), nameof(OnSetCommandsPanelState)));
  }

  [TearDown]
  public void TearDown()
  {
    _interceptVehicleGui = false;
    _harmony.UnpatchAll(_harmony.Id);

    foreach (var kv in _savedStaticFields)
      kv.Key.SetValue(null, kv.Value);

    ZNetInstanceField.SetValue(null, _prevZNet);
    ScreenSizeChangedEventField.SetValue(null, _prevScreenSizeChanged);
    RuntimeDebugLineDrawer.IsEnabled = _prevRuntimeDebugLineEnabled;
    BatchedLogger.IsLoggingEnabled = _prevBatchedLoggingEnabled;
    BatchedLogger.BatchIntervalFrequencyInSeconds = _prevBatchedInterval;
    ConvexHullCalculator.hasPointDumpingEnabled = _prevConvexPointDumping;
    BasePiecesController.RebuildBoundsDelayPerPiece = _prevRebuildBoundsDelay;
    VehicleGuiInstanceBacking.SetValue(null, _prevVehicleGuiInstance);
    typeof(VehicleGuiMenuConfig).GetProperty(nameof(VehicleGuiMenuConfig.Config), AnyStatic)!
      .GetSetMethod(true)!.Invoke(null, new object?[] { _prevVehicleGuiConfig });

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    boundKeys.Clear();
    foreach (var key in _savedBoundKeys)
      boundKeys.Add(key);

    _hookMainCamera = null;
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
      File.Delete(_tempConfigPath);
  }

  private static Dictionary<FieldInfo, object?> SnapshotStaticFields(Type type)
  {
    var dict = new Dictionary<FieldInfo, object?>();
    foreach (var field in type.GetFields(AnyStatic))
    {
      if (field.IsLiteral || field.IsInitOnly) continue;
      dict[field] = field.GetValue(null);
    }
    return dict;
  }

  private static bool SkipPrefix() => false;

  private static bool GetHookMainCamera(ref Camera? __result)
  {
    __result = _hookMainCamera;
    return false;
  }

  private static bool OnAddRemoveCulling()
  {
    _addRemoveCullingCalls++;
    return false;
  }

  private static bool OnAddRemoveGui()
  {
    if (!_interceptVehicleGui) return true;
    _addRemoveGuiCalls++;
    return false;
  }

  private static bool OnSetCommandsPanelState(bool val)
  {
    if (!_interceptVehicleGui) return true;
    SetCommandsPanelStateCalls.Add(val);
    return false;
  }

  private void RaiseScreenSizeChanged(Vector2Int newSize)
  {
    var handler = (Action<Vector2Int>?)ScreenSizeChangedEventField.GetValue(null);
    handler?.Invoke(newSize);
  }

  private void SetFakeZNet(bool present)
  {
    ZNetInstanceField.SetValue(
      null,
      present ? System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNet)) : null);
  }

  // -------------------- TEMPLATE_Config --------------------

  [Test]
  public void TemplateConfig_OnBindConfig_LeavesConfigUnchangedAndIsEnabledNull()
  {
    var template = new TEMPLATE_Config();

    template.OnBindConfig(_config);

    Assert.That(TEMPLATE_Config.IsEnabled, Is.Null);
    Assert.That(_config.Count, Is.EqualTo(0));
  }

  // -------------------- CameraConfig --------------------

  [Test]
  public void CameraConfig_OnBindConfig_BindsDefaultsAndWiresOcclusionSettingChanged()
  {
    new CameraConfig().OnBindConfig(_config);

    Assert.That(CameraConfig.CameraOcclusionInterval.Value, Is.EqualTo(0.1f).Within(1e-5f));
    Assert.That(CameraConfig.CameraOcclusionEnabled.Value, Is.False);
    Assert.That(CameraConfig.DistanceToKeepObjects.Value, Is.EqualTo(5f).Within(1e-5f));
    Assert.That(CameraConfig.CameraZoomOverridesEnabled.Value, Is.False);
    Assert.That(CameraConfig.VehicleCameraZoomMaxDistance.Value, Is.EqualTo(0.5f).Within(1e-5f));

    Assert.That(_addRemoveCullingCalls, Is.EqualTo(0));
    CameraConfig.CameraOcclusionInterval.Value = 0.25f;
    Assert.That(_addRemoveCullingCalls, Is.EqualTo(1));
    CameraConfig.CameraOcclusionEnabled.Value = true;
    Assert.That(_addRemoveCullingCalls, Is.EqualTo(2));
  }

  [Test]
  public void CameraConfig_OnCameraZoomChange_GuardsDisabledZeroAndMissingCamera()
  {
    new CameraConfig().OnBindConfig(_config);

    var camGo = new GameObject("MainCamera");
    var cam = camGo.AddComponent<Camera>();
    var gameCam = camGo.AddComponent<GameCamera>();
    gameCam.m_maxDistance = 12f;
    _hookMainCamera = cam;

    // Disabled override leaves maxDistance untouched
    CameraConfig.CameraZoomOverridesEnabled.Value = false;
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0.75f;
    CameraConfig.OnCameraZoomChange();
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(12f).Within(1e-5f));

    // Enabled override with zero zoom distance leaves maxDistance untouched
    CameraConfig.CameraZoomOverridesEnabled.Value = true;
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0f;
    CameraConfig.OnCameraZoomChange();
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(12f).Within(1e-5f));

    // Null Camera.main returns cleanly
    _hookMainCamera = null;
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0.5f;
    Assert.DoesNotThrow(CameraConfig.OnCameraZoomChange);

    // Camera.main without GameCamera returns cleanly
    var plainCamGo = new GameObject("PlainCamera");
    _hookMainCamera = plainCamGo.AddComponent<Camera>();
    Assert.DoesNotThrow(CameraConfig.OnCameraZoomChange);
  }

  [Test]
  public void CameraConfig_OnCameraZoomChange_SetsGameCameraMaxDistanceInDebug()
  {
    new CameraConfig().OnBindConfig(_config);

    var camGo = new GameObject("MainCamera");
    _hookMainCamera = camGo.AddComponent<Camera>();
    var gameCam = camGo.AddComponent<GameCamera>();
    gameCam.m_maxDistance = 15f;

    CameraConfig.CameraZoomOverridesEnabled.Value = true;
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0.25f;
#if DEBUG
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(22f).Within(1e-4f));

    // Lerp(8, 64, 0.5) = 36
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0.5f;
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(36f).Within(1e-4f));

    CameraConfig.VehicleCameraZoomMaxDistance.Value = 1f;
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(64f).Within(1e-4f));
#else
    Assert.That(gameCam.m_maxDistance, Is.EqualTo(15f).Within(1e-4f));
#endif
  }

  // -------------------- GuiConfig --------------------

  [Test]
  public void GuiConfig_EnsurePanelInScreenBounds_SkipsWhenZNetMissing()
  {
    SetFakeZNet(false);
    var entry = _config.Bind(GuiConfig.SectionKey, "TestPanelNoZNet", new Vector2(-50f, 9999f));
    var changed = false;
    entry.SettingChanged += (_, _) => changed = true;

    GuiConfig.EnsurePanelInScreenBounds(entry.Value, entry);

    Assert.That(entry.Value, Is.EqualTo(new Vector2(-50f, 9999f)));
    Assert.That(changed, Is.False);
  }

  [Test]
  public void GuiConfig_EnsurePanelInScreenBounds_ClampsOnlyWhenOutOfBounds()
  {
    SetFakeZNet(true);
    _uiModule.ScreenWidth = 1920;
    _uiModule.ScreenHeight = 1080;
    // maxX = 1420, maxY = 580

    var entry = _config.Bind(GuiConfig.SectionKey, "TestPanelClamp", new Vector2(200f, 300f));
    var changeCount = 0;
    entry.SettingChanged += (_, _) => changeCount++;

    // Inside bounds: must not mutate or fire SettingChanged
    GuiConfig.EnsurePanelInScreenBounds(new Vector2(200f, 300f), entry);
    Assert.That(changeCount, Is.EqualTo(0));
    Assert.That(entry.Value, Is.EqualTo(new Vector2(200f, 300f)));

    // Below minimum on both axes
    GuiConfig.EnsurePanelInScreenBounds(new Vector2(-10f, 5f), entry);
    Assert.That(entry.Value, Is.EqualTo(new Vector2(10f, 10f)));
    Assert.That(changeCount, Is.EqualTo(1));

    // Above maximum on both axes
    GuiConfig.EnsurePanelInScreenBounds(new Vector2(1600f, 900f), entry);
    Assert.That(entry.Value, Is.EqualTo(new Vector2(1420f, 580f)));
    Assert.That(changeCount, Is.EqualTo(2));

    // Screen smaller than DefaultPanelWidth/Height clamps max to 10f
    _uiModule.ScreenWidth = 300;
    _uiModule.ScreenHeight = 400;
    GuiConfig.EnsurePanelInScreenBounds(new Vector2(250f, 350f), entry);
    Assert.That(entry.Value, Is.EqualTo(new Vector2(10f, 10f)));
  }

  [Test]
  public void GuiConfig_OnBindConfig_ClampsOnBindSettingChangedAndScreenResize()
  {
    SetFakeZNet(true);
    _uiModule.ScreenWidth = 1200;
    _uiModule.ScreenHeight = 900;

    GuiConfig.ShouldSkipSyncOnBind = false;
    new GuiConfig().OnBindConfig(_config);

    Assert.That(GuiConfig.ShouldSkipSyncOnBind, Is.True);
    // Default (0.5, 0.5) is clamped immediately on bind when ZNet.instance != null
    Assert.That(GuiConfig.SwivelPanelLocation.Value, Is.EqualTo(new Vector2(10f, 10f)));
    Assert.That(GuiConfig.VehicleCommandsPanelLocation.Value, Is.EqualTo(new Vector2(10f, 10f)));

    // Out-of-bounds write triggers SettingChanged clamp (maxX = 700, maxY = 400)
    GuiConfig.SwivelPanelLocation.Value = new Vector2(999f, 888f);
    Assert.That(GuiConfig.SwivelPanelLocation.Value, Is.EqualTo(new Vector2(700f, 400f)));

    // Screen shrink triggers ScreenSizeWatcher.OnScreenSizeChanged clamp (maxX = 300, maxY = 200)
    _uiModule.ScreenWidth = 800;
    _uiModule.ScreenHeight = 700;
    RaiseScreenSizeChanged(new Vector2Int(800, 700));
    Assert.That(GuiConfig.SwivelPanelLocation.Value, Is.EqualTo(new Vector2(300f, 200f)));
  }

  // -------------------- VehicleGuiMenuConfig --------------------

  [Test]
  public void VehicleGuiMenuConfig_OnBindConfig_BindsDefaultsAndSyncsInitialState()
  {
    RuntimeDebugLineDrawer.IsEnabled = false;
    BasePiecesController.RebuildBoundsDelayPerPiece = 0.99f;

    new VehicleGuiMenuConfig().OnBindConfig(_config);

    Assert.That(VehicleGuiMenuConfig.Config, Is.SameAs(_config));
    Assert.That(VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value, Is.True);
    Assert.That(VehicleGuiMenuConfig.HasDebugCannonTargets.Value, Is.True);
    Assert.That(RuntimeDebugLineDrawer.IsEnabled, Is.True);
    Assert.That(VehicleGuiMenuConfig.AllowEditCommandsForNonAdmins.Value, Is.True);
    Assert.That(VehicleGuiMenuConfig.VehicleCreativeHeight.Value, Is.EqualTo(0));
    Assert.That(VehicleGuiMenuConfig.DebugMetricsEnabled.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.DebugMetricsTimer.Value, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(VehicleGuiMenuConfig.HasAutoAnchorDelay.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.AutoAnchorDelayTime.Value, Is.EqualTo(10f).Within(1e-5f));
    Assert.That(VehicleGuiMenuConfig.AutoShowVehicleColliders.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.VehicleBoundsRebuildDelayPerPiece.Value, Is.EqualTo(0.02f).Within(1e-5f));
    Assert.That(BasePiecesController.RebuildBoundsDelayPerPiece, Is.EqualTo(0.02f).Within(1e-5f));
    Assert.That(VehicleGuiMenuConfig.HasDebugSails.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.HasDebugPieces.Value, Is.False);
    Assert.That(VehicleGuiMenuConfig.CommandsWindowPosX.Value, Is.EqualTo(0f));
    Assert.That(VehicleGuiMenuConfig.CommandsWindowPosY.Value, Is.EqualTo(0f));
    Assert.That(VehicleGuiMenuConfig.VehicleConfigWindowPosX.Value, Is.EqualTo(0f));
    Assert.That(VehicleGuiMenuConfig.VehicleConfigWindowPosY.Value, Is.EqualTo(0f));
    Assert.That(VehicleGuiMenuConfig.ButtonFontSize.Value, Is.EqualTo(18));
    Assert.That(VehicleGuiMenuConfig.TitleFontSize.Value, Is.EqualTo(22));
  }

  [Test]
  public void VehicleGuiMenuConfig_SettingChangedHandlers_PropagateToRuntimeSystems()
  {
    new VehicleGuiMenuConfig().OnBindConfig(_config);

    // HasDebugCannonTargets -> RuntimeDebugLineDrawer.IsEnabled
    VehicleGuiMenuConfig.HasDebugCannonTargets.Value = false;
    Assert.That(RuntimeDebugLineDrawer.IsEnabled, Is.False);
    VehicleGuiMenuConfig.HasDebugCannonTargets.Value = true;
    Assert.That(RuntimeDebugLineDrawer.IsEnabled, Is.True);

    // VehicleBoundsRebuildDelayPerPiece -> BasePiecesController.RebuildBoundsDelayPerPiece
    VehicleGuiMenuConfig.VehicleBoundsRebuildDelayPerPiece.Value = 0.05f;
    Assert.That(BasePiecesController.RebuildBoundsDelayPerPiece, Is.EqualTo(0.05f).Within(1e-5f));

    // AutoShowVehicleColliders -> VehicleGui.AddRemoveVehicleGui
    VehicleGuiMenuConfig.AutoShowVehicleColliders.Value = true;
    Assert.That(_addRemoveGuiCalls, Is.EqualTo(1));

    // Metrics disabled: timer update must NOT overwrite batch interval
    BatchedLogger.BatchIntervalFrequencyInSeconds = 7.5f;
    VehicleGuiMenuConfig.DebugMetricsTimer.Value = 3.25f;
    Assert.That(BatchedLogger.IsLoggingEnabled, Is.False);
    Assert.That(ConvexHullCalculator.hasPointDumpingEnabled, Is.False);
    Assert.That(BatchedLogger.BatchIntervalFrequencyInSeconds, Is.EqualTo(7.5f).Within(1e-5f));

    // Metrics enabled: updates logging, convex hull dumping, and batch interval
    VehicleGuiMenuConfig.DebugMetricsEnabled.Value = true;
    Assert.That(BatchedLogger.IsLoggingEnabled, Is.True);
    Assert.That(ConvexHullCalculator.hasPointDumpingEnabled, Is.True);
    Assert.That(BatchedLogger.BatchIntervalFrequencyInSeconds, Is.EqualTo(3.25f).Within(1e-5f));

    // Updating timer while enabled updates interval immediately
    VehicleGuiMenuConfig.DebugMetricsTimer.Value = 2.0f;
    Assert.That(BatchedLogger.BatchIntervalFrequencyInSeconds, Is.EqualTo(2.0f).Within(1e-5f));

    // Disabling metrics disables both flags
    VehicleGuiMenuConfig.DebugMetricsEnabled.Value = false;
    Assert.That(BatchedLogger.IsLoggingEnabled, Is.False);
    Assert.That(ConvexHullCalculator.hasPointDumpingEnabled, Is.False);

    // VehicleDebugMenuEnabled with null VehicleGui.Instance does nothing
    VehicleGuiInstanceBacking.SetValue(null, null);
    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = true;
    Assert.That(SetCommandsPanelStateCalls, Is.Empty);

    // VehicleDebugMenuEnabled with active VehicleGui.Instance invokes InitPanel (no-op without GUIManager) + SetCommandsPanelState
    var guiGo = new GameObject("VehicleGui");
    var gui = guiGo.AddComponent<VehicleGui>();
    VehicleGuiInstanceBacking.SetValue(null, gui);
    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = false;
    Assert.That(SetCommandsPanelStateCalls, Is.EqualTo(new[] { false }));

    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = true;
    Assert.That(SetCommandsPanelStateCalls, Is.EqualTo(new[] { false, true }));
  }
}
