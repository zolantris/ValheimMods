using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.Docking;

/// <summary>
/// Shared NUnity + Harmony + Game/ZNetScene test scope for Docking tests.
/// </summary>
internal sealed class DockingTestScope : IDisposable
{
  private static readonly FieldInfo? GameInstanceField =
    typeof(Game).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(Game).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(Game).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ModMessageStoreField =
    typeof(ModMessagePrompt).GetField("_store", BindingFlags.Static | BindingFlags.NonPublic);

  public UnityTestHarness Harness { get; }
  public RigidbodyHarnessModule? RigidbodyModule { get; }
  private readonly Harmony? _uiHarmony;
  private readonly object? _prevGameInstance;
  private readonly object? _prevZNetSceneInstance;
  private readonly object? _prevModMessageStore;
  private readonly string? _tempModMessageStorePath;
  private readonly bool _seededGameGlobals;

  public DockingTestScope(bool enableRigidbody = false, bool enableUi = false, bool seedGameGlobals = false)
  {
    VehicleDockController.ClearSessionNoDamageVehiclePairs();
    Harness = new UnityTestHarness();
    Harness.UseModule(new UnityMathAndHierarchyModule());
    Harness.UseModule(new UnityRenderingHarnessModule());

    if (enableRigidbody)
    {
      RigidbodyModule = new RigidbodyHarnessModule();
      Harness.UseModule(RigidbodyModule);
    }

    if (enableUi)
    {
      Harness.UseModule(new UnityUiHarnessModule());
      Harness.RegisterProperty<TextMesh, string>("text", string.Empty);
      Harness.RegisterProperty<TextMesh, Color>("color", Color.white);
      Harness.RegisterProperty<TextMesh, int>("fontSize", 13);
      Harness.RegisterProperty<TextMesh, float>("characterSize", 1f);
      Harness.RegisterProperty<TextMesh, TextAnchor>("anchor", TextAnchor.UpperLeft);
      Harness.RegisterProperty<TextMesh, TextAlignment>("alignment", TextAlignment.Left);
      Harness.RegisterProperty<TextMesh, FontStyle>("fontStyle", FontStyle.Normal);
      _uiHarmony = new Harmony($"com.valheimvehicles.tests.docking.ui.{Guid.NewGuid():N}");
      InstallUiPatches(_uiHarmony);

      _prevModMessageStore = ModMessageStoreField?.GetValue(null);
      _tempModMessageStorePath = Path.Combine(Path.GetTempPath(), $"vv_dock_clientstate_{Guid.NewGuid():N}.json");
      ModMessageStoreField?.SetValue(null, new ModMessageSeenStore(new FileClientStateStore(_tempModMessageStorePath)));
    }

    if (seedGameGlobals)
    {
      _seededGameGlobals = true;
      _prevGameInstance = GameInstanceField?.GetValue(null);
      _prevZNetSceneInstance = ZNetSceneInstanceField?.GetValue(null);

      var gameGo = new GameObject("MockGame");
      var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
      Harness.Registry.RegisterComponent(gameGo, game);
      GameInstanceField?.SetValue(null, game);

      var sceneGo = new GameObject("MockZNetScene");
      var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
      Harness.Registry.RegisterComponent(sceneGo, scene);
      ZNetSceneInstanceField?.SetValue(null, scene);
    }
  }

  public static void EnsureDockingConfigBoundAndReset()
  {
    if (DockingConfig.EnableStationDocking == null)
    {
      var tempPath = Path.Combine(Path.GetTempPath(), $"vv_dock_shared_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(tempPath, false);
      new DockingConfig().OnBindConfig(cfg);
    }

    DockingConfig.EnableStationDocking!.Value = true;
    DockingConfig.DisableDamageWhileStationDocked!.Value = true;
    DockingConfig.RequireDockClampOnVehicle!.Value = true;
    DockingConfig.StationDockWorldYawSnapDegrees!.Value = StationDockConstants.DefaultWorldYawSnapDegrees;
    DockingConfig.StationDockRangeMeters!.Value = StationDockConstants.DefaultDockRangeMeters;
    DockingConfig.StationClampLinkRadiusMeters!.Value = StationDockConstants.DefaultStationClampLinkRadiusMeters;
    DockingConfig.DockClampClearanceMeters!.Value = StationDockConstants.DefaultClampClearanceMeters;
    DockingConfig.StationDockYawTurnSpeedDegPerSec!.Value = StationDockConstants.DefaultYawTurnSpeedDegPerSec;
    DockingConfig.StationDockApproachSpeed!.Value = StationDockConstants.DefaultApproachSpeedMetersPerSec;
    DockingConfig.StationDockSnapDistanceMeters!.Value = StationDockConstants.DefaultSnapDistanceMeters;
    DockingConfig.StationDockApproachTimeoutSeconds!.Value = StationDockConstants.DefaultApproachTimeoutSeconds;
    DockingConfig.MaxWaterDockVerticalDelta!.Value = StationDockConstants.DefaultMaxWaterDockVerticalDelta;
    DockingConfig.AllowDockHotkeyWhileOnboardNotPiloting!.Value = false;
    DockingConfig.ShowStationDockHudPrompt!.Value = true;
  }

  private static void InstallUiPatches(Harmony harmony)
  {
    var skip = new HarmonyMethod(typeof(DockingTestScope), nameof(SkipMethod));
    var returnNull = new HarmonyMethod(typeof(DockingTestScope), nameof(ReturnNullObject));
    var returnTrue = new HarmonyMethod(typeof(DockingTestScope), nameof(ReturnTrue));

    PatchSetterIfExists(harmony, typeof(RectTransform), "sendChildDimensionsChange", skip);

    var crossFade = AccessTools.Method(typeof(Graphic), nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null) harmony.Patch(crossFade, prefix: skip);

    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(Jotunn.Managers.GUIManager), nameof(Jotunn.Managers.GUIManager.Instance));
    if (guiManagerGetInstance != null) harmony.Patch(guiManagerGetInstance, prefix: returnNull);

    var dogEar = AccessTools.Method(typeof(PanelResizeHandle), "GetOrCreateDogEarSprite");
    if (dogEar != null) harmony.Patch(dogEar, prefix: returnNull);

    PatchSetterIfExists(harmony, typeof(Canvas), nameof(Canvas.renderMode), skip);
    PatchSetterIfExists(harmony, typeof(Canvas), nameof(Canvas.sortingOrder), skip);
    PatchSetterIfExists(harmony, typeof(Canvas), nameof(Canvas.overrideSorting), skip);
    PatchSetterIfExists(harmony, typeof(Canvas), nameof(Canvas.scaleFactor), skip);
    PatchSetterIfExists(harmony, typeof(Canvas), nameof(Canvas.referencePixelsPerUnit), skip);
    PatchGetterIfExists(harmony, typeof(Canvas), nameof(Canvas.isRootCanvas), returnTrue);

    PatchMethodIfExists(harmony, typeof(CanvasScaler), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(CanvasScaler), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(CanvasScaler), "Handle", skip);
    PatchMethodIfExists(harmony, typeof(RectMask2D), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(RectMask2D), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(UnityEngine.EventSystems.BaseRaycaster), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(UnityEngine.EventSystems.BaseRaycaster), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(Slider), "UpdateVisuals", skip);
    PatchSetterIfExists(harmony, typeof(CanvasRenderer), nameof(CanvasRenderer.cullTransparentMesh), skip);
    PatchMethodIfExists(harmony, typeof(CanvasRenderer), nameof(CanvasRenderer.Clear), skip);
    PatchMethodIfExists(harmony, typeof(CanvasRenderer), nameof(CanvasRenderer.SetColor), skip);
    PatchMethodIfExists(harmony, typeof(CanvasRenderer), nameof(CanvasRenderer.SetAlpha), skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "SetAllDirty", skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "SetLayoutDirty", skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "SetVerticesDirty", skip);
    PatchMethodIfExists(harmony, typeof(Graphic), "SetMaterialDirty", skip);
    PatchMethodIfExists(harmony, typeof(MaskableGraphic), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(MaskableGraphic), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(Image), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(Image), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(Text), "OnEnable", skip);

    // LineRenderer & Renderer native property stubs for headless VehicleDockPointVisualizer tests
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.useWorldSpace), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.loop), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.startWidth), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.endWidth), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.startColor), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.endColor), skip);
    PatchSetterIfExists(harmony, typeof(LineRenderer), nameof(LineRenderer.positionCount), skip);
    var setPositions = AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) });
    if (setPositions != null) harmony.Patch(setPositions, prefix: skip);
    PatchSetterIfExists(harmony, typeof(Renderer), nameof(Renderer.shadowCastingMode), skip);
    PatchSetterIfExists(harmony, typeof(Renderer), nameof(Renderer.receiveShadows), skip);
    PatchSetterIfExists(harmony, typeof(Renderer), nameof(Renderer.sharedMaterial), skip);
    PatchGetterIfExists(harmony, typeof(Camera), nameof(Camera.main), returnNull);
    PatchMethodIfExists(harmony, typeof(Shader), nameof(Shader.Find), returnNull);
    PatchMethodIfExists(harmony, typeof(Text), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(LayoutGroup), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(LayoutGroup), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(LayoutGroup), "SetDirty", skip);
    PatchMethodIfExists(harmony, typeof(LayoutElement), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(LayoutElement), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(LayoutElement), "SetDirty", skip);
    PatchMethodIfExists(harmony, typeof(ContentSizeFitter), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(ContentSizeFitter), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(ContentSizeFitter), "SetDirty", skip);
    PatchMethodIfExists(harmony, typeof(InputField), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(InputField), "OnDisable", skip);
    PatchMethodIfExists(harmony, typeof(ScrollRect), "OnEnable", skip);
    PatchMethodIfExists(harmony, typeof(ScrollRect), "OnDisable", skip);
  }

  private static void PatchSetterIfExists(Harmony harmony, Type type, string prop, HarmonyMethod prefix)
  {
    var m = AccessTools.PropertySetter(type, prop);
    if (m != null) harmony.Patch(m, prefix: prefix);
  }

  private static void PatchGetterIfExists(Harmony harmony, Type type, string prop, HarmonyMethod prefix)
  {
    var m = AccessTools.PropertyGetter(type, prop);
    if (m != null) harmony.Patch(m, prefix: prefix);
  }

  private static void PatchMethodIfExists(Harmony harmony, Type type, string method, HarmonyMethod prefix)
  {
    var m = AccessTools.Method(type, method);
    if (m != null) harmony.Patch(m, prefix: prefix);
  }

  private static bool SkipMethod() => false;

  private static bool ReturnNullObject(ref object? __result)
  {
    __result = null;
    return false;
  }

  private static bool ReturnTrue(ref bool __result)
  {
    __result = true;
    return false;
  }

  public void Dispose()
  {
    if (_seededGameGlobals)
    {
      GameInstanceField?.SetValue(null, _prevGameInstance);
      ZNetSceneInstanceField?.SetValue(null, _prevZNetSceneInstance);
    }

    if (_tempModMessageStorePath != null)
    {
      ModMessageStoreField?.SetValue(null, _prevModMessageStore);
      if (File.Exists(_tempModMessageStorePath)) File.Delete(_tempModMessageStorePath);
    }

    _uiHarmony?.UnpatchAll(_uiHarmony.Id);
    VehicleDockController.ClearSessionNoDamageVehiclePairs();
    Harness.Dispose();
  }
}
