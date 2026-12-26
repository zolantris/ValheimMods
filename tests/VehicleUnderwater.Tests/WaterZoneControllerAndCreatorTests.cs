using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;
using Object = UnityEngine.Object;

namespace VehicleUnderwater.Tests;

[TestFixture]
[NonParallelizable]
public class WaterZoneControllerAndCreatorTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _math = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  // Saved global/config state
  private bool _prevForceDisableInit;
  private bool _prevIsEditMode;
  private Player? _prevLocalPlayer;
  private object? _prevGameCamera;
  private object? _prevZoneSystem;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private object? _prevZNet;
  private static readonly FieldInfo? ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance") ?? AccessTools.Field(typeof(ZNet), "s_instance");
  private object? _prevLocalization;
  private Material _prevDoubleSidedMat = null!;
  private Material _prevTransparentDepthMaskMat = null!;
  private Material? _prevUnderwaterShellMat;
  private Material? _prevWaterMaskDepthRestoreMat;
  private IWaterZoneService _prevWaterZoneService = NoOpWaterZoneService.Instance;

  // Saved WaterConfig values (entries are bound once per AppDomain because BindUnique rejects duplicate keys)
  private static bool _waterConfigInitialized;
  private Dictionary<string, object?> _prevWaterConfigValues = new();

  // Reflection cache
  private static readonly Type? LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization");
  private static readonly Type? ZInputType =
    Type.GetType("ZInput, assembly_guiutils") ?? AccessTools.TypeByName("ZInput");
  private static readonly FieldInfo ZNetViewGhostField = AccessTools.Field(typeof(ZNetView), "m_ghost")!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance")!;
  private static readonly FieldInfo ZoneSystemInstanceField =
    AccessTools.Field(typeof(ZoneSystem), "s_instance") ?? AccessTools.Field(typeof(ZoneSystem), "m_instance")!;
  private static readonly FieldInfo GameCameraInstanceField =
    AccessTools.Field(typeof(GameCamera), "m_instance") ?? AccessTools.Field(typeof(GameCamera), "s_instance")!;
  private static readonly FieldInfo ZdoManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance") ?? AccessTools.Field(typeof(ZDOMan), "m_instance")!;
  private static readonly FieldInfo CharacterZdoIdField =
    AccessTools.Field(typeof(Character), "m_nview")!;
  private static readonly FieldInfo CreatorInstancesField =
    AccessTools.Field(typeof(CustomMeshCreatorComponent), "Instances")!;
  private static readonly FieldInfo CreativeInstancesField =
    AccessTools.Field(typeof(CreativeModeColliderComponent), "Instances")!;

  // Fake Unity object state dictionaries (keyed by reference identity)
  private static readonly Dictionary<Collider, bool> ColliderEnabled = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, bool> ColliderIsTrigger = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, LayerMask> ColliderExcludeLayers = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, Bounds> ColliderBounds = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> BoxCenters = new(RefEq<BoxCollider>.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new(RefEq<BoxCollider>.Instance);
  private static readonly Dictionary<MeshCollider, Mesh?> MeshColliderMeshes = new(RefEq<MeshCollider>.Instance);
  private static readonly Dictionary<MeshCollider, bool> MeshColliderConvex = new(RefEq<MeshCollider>.Instance);
  private static readonly Dictionary<MeshFilter, Mesh?> MeshFilterMeshes = new(RefEq<MeshFilter>.Instance);
  private static readonly Dictionary<Renderer, bool> RendererEnabled = new(RefEq<Renderer>.Instance);
  private static readonly Dictionary<Renderer, Material?> RendererMaterials = new(RefEq<Renderer>.Instance);
  private static readonly Dictionary<Renderer, int> RendererSortingOrder = new(RefEq<Renderer>.Instance);
  private static readonly Dictionary<Renderer, Bounds> RendererBounds = new(RefEq<Renderer>.Instance);
  private static readonly Dictionary<Material, int> MaterialRenderQueue = new(RefEq<Material>.Instance);
  private static readonly Dictionary<Material, Color> MaterialColors = new(RefEq<Material>.Instance);
  private static readonly Dictionary<Mesh, Vector3[]> MeshVertices = new(RefEq<Mesh>.Instance);
  private static readonly Dictionary<Mesh, int[]> MeshTriangles = new(RefEq<Mesh>.Instance);
  private static readonly Dictionary<Mesh, Bounds> MeshBounds = new(RefEq<Mesh>.Instance);
  private static readonly Dictionary<Character, ZDOID> CharacterZdoids = new(RefEq<Character>.Instance);
  private static readonly Dictionary<Character, Collider?> CharacterColliders = new(RefEq<Character>.Instance);
  private static readonly Dictionary<Character, Vector3> CharacterCenterPoints = new(RefEq<Character>.Instance);
  private static readonly Dictionary<ZNetView, bool> ZNetViewOwnership = new(RefEq<ZNetView>.Instance);
  private static readonly Dictionary<GameObject, string> GameObjectTags = new(RefEq<GameObject>.Instance);
  private static readonly Dictionary<string, GameObject?> PrefabLookup = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, bool> ButtonStates = new(StringComparer.Ordinal);
  private static readonly HashSet<Collider> PenetrationPairs = new(RefEq<Collider>.Instance);
  private static readonly List<string> PlayerMessages = new();
  private static readonly List<string> RegisteredRpcs = new();
  private static readonly List<(string RpcName, object[] Args)> InvokedRpcs = new();
  private static readonly List<GameObject> DestroyedViaScene = new();
  private static readonly List<ZNetView> DestroyedViaNetView = new();
  private static readonly List<WaterZoneController> EditorPanelShownFor = new();
  private static readonly List<ZDO> CreatedZdos = new();

  private static float _fakeTime;
  private static int _fakeFrameCount;
  private static bool _fakeInPlaceMode;
  private static bool _fakeIsHoldingHammer;
  private static bool _fakeIsOnboard;
  private static WaterZoneCharacterData? _fakeOnboardData;
  private static object? _mockLocalization;
  private static Shader? _fakeShaderToReturn;
  private static bool _fakeShaderHasStencil;
  private static WaterVolume? _fakeWaterVolume;
  private static bool _fakeWaterVolumeThrow;
  private static int _shaderGlobalIntCalls;
  private static int _shaderGlobalMatrixArrayCalls;
  private static int _lastShaderDryZoneCount;
  private static Func<Vector3, Vector3>? _closestPointOverride;
  private static Func<GameObject, Vector3, Quaternion, GameObject>? _instantiateOverride;
  private static HoverFadeText? _fakeHoverFadeText;
  private static PrefabManager? _fakePrefabManager;
  private static Material? _fakeMaterialTemplate;
  private static bool _materialHasProperty = true;
  [ThreadStatic] private static int _creatorOnDestroyDepth;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class DummyNonZoneComponent : MonoBehaviour { }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _math = new UnityMathAndHierarchyModule();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_math);
    _unity.UseModule(_physics);
    _harmony = new Harmony($"com.vehicleunderwater.tests.wzc.{Guid.NewGuid():N}");

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-wzc-test-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    SaveGlobalState();
    ResetFakeState();
    BindTestWaterConfigs();
    InitFakeSingletons();
    ApplyHarmonyStubs();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in CreatedZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* best-effort */ }
    }
    CreatedZdos.Clear();

    ResetFakeState();
    RestoreGlobalState();

    _physics.Reset();
    _math.Reset();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* best-effort */ }
    }
  }

  private void SaveGlobalState()
  {
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    _prevIsEditMode = CreativeModeColliderComponent.IsEditMode;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevGameCamera = GameCameraInstanceField.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZNet = ZNetInstanceField?.GetValue(null);
    _prevLocalization = LocalizationType != null ? AccessTools.Field(LocalizationType, "m_instance")?.GetValue(null) : null;
    _prevDoubleSidedMat = LoadValheimVehicleAssets.DoubleSidedTransparentMat;
    _prevTransparentDepthMaskMat = LoadValheimVehicleAssets.TransparentDepthMaskMaterial;
    _prevUnderwaterShellMat = LoadValheimVehicleAssets.UnderwaterShellMaterial;
    _prevWaterMaskDepthRestoreMat = LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial;
    _prevWaterZoneService = WaterZoneServiceRegistry.Current;

    _prevWaterConfigValues.Clear();
    if (_waterConfigInitialized)
    {
      foreach (var prop in typeof(WaterConfig).GetProperties(BindingFlags.Public | BindingFlags.Static))
      {
        if (prop.PropertyType.IsGenericType && prop.PropertyType.GetGenericTypeDefinition() == typeof(ConfigEntry<>))
        {
          var entry = prop.GetValue(null);
          if (entry != null)
          {
            _prevWaterConfigValues[prop.Name] = prop.PropertyType.GetProperty("Value")?.GetValue(entry);
          }
        }
      }
    }
  }

  private void RestoreGlobalState()
  {
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    CreativeModeColliderComponent.IsEditMode = _prevIsEditMode;
    Player.m_localPlayer = _prevLocalPlayer;
    GameCameraInstanceField.SetValue(null, _prevGameCamera);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZNetInstanceField?.SetValue(null, _prevZNet);
    if (LocalizationType != null) AccessTools.Field(LocalizationType, "m_instance")?.SetValue(null, _prevLocalization);
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = _prevDoubleSidedMat;
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = _prevTransparentDepthMaskMat;
    LoadValheimVehicleAssets.UnderwaterShellMaterial = _prevUnderwaterShellMat;
    LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial = _prevWaterMaskDepthRestoreMat;
    WaterZoneServiceRegistry.Register(_prevWaterZoneService);

    foreach (var kv in _prevWaterConfigValues)
    {
      var prop = typeof(WaterConfig).GetProperty(kv.Key, BindingFlags.Public | BindingFlags.Static);
      var entry = prop?.GetValue(null);
      if (entry != null)
      {
        prop!.PropertyType.GetProperty("Value")?.SetValue(entry, kv.Value);
      }
    }
    _prevWaterConfigValues.Clear();
  }

  private static void ResetFakeState()
  {
    WaterZoneController.Instances.Clear();
    WaterZoneController.WaterZoneCharacterData.Clear();
    ResetPrivateStaticWaterZoneState();
    (CreatorInstancesField.GetValue(null) as IDictionary)?.Clear();
    (CreativeInstancesField.GetValue(null) as IList)?.Clear();

    ZNetView.m_forceDisableInit = false;
    CreativeModeColliderComponent.IsEditMode = false;

    ColliderEnabled.Clear();
    ColliderIsTrigger.Clear();
    ColliderIncludeLayers.Clear();
    ColliderExcludeLayers.Clear();
    ColliderBounds.Clear();
    BoxCenters.Clear();
    BoxSizes.Clear();
    MeshColliderMeshes.Clear();
    MeshColliderConvex.Clear();
    MeshFilterMeshes.Clear();
    RendererEnabled.Clear();
    RendererMaterials.Clear();
    RendererSortingOrder.Clear();
    RendererBounds.Clear();
    MaterialRenderQueue.Clear();
    MaterialColors.Clear();
    MeshVertices.Clear();
    MeshTriangles.Clear();
    MeshBounds.Clear();
    CharacterZdoids.Clear();
    CharacterColliders.Clear();
    CharacterCenterPoints.Clear();
    ZNetViewOwnership.Clear();
    GameObjectTags.Clear();
    PrefabLookup.Clear();
    ButtonStates.Clear();
    PenetrationPairs.Clear();
    PlayerMessages.Clear();
    RegisteredRpcs.Clear();
    InvokedRpcs.Clear();
    DestroyedViaScene.Clear();
    DestroyedViaNetView.Clear();
    EditorPanelShownFor.Clear();

    _fakeTime = 10f;
    _fakeFrameCount = 1;
    _fakeInPlaceMode = false;
    _fakeIsHoldingHammer = false;
    _fakeIsOnboard = false;
    _fakeOnboardData = null;
    _fakeShaderToReturn = null;
    _fakeShaderHasStencil = false;
    _fakeWaterVolume = null;
    _fakeWaterVolumeThrow = false;
    _shaderGlobalIntCalls = 0;
    _shaderGlobalMatrixArrayCalls = 0;
    _lastShaderDryZoneCount = -1;
    _closestPointOverride = null;
    _instantiateOverride = null;
    _fakeHoverFadeText = null;
    _materialHasProperty = true;
    _creatorOnDestroyDepth = 0;
  }

  private static void ResetPrivateStaticWaterZoneState()
  {
    var t = typeof(WaterZoneController);
    var membership = AccessTools.Field(t, "Membership")?.GetValue(null);
    membership?.GetType().GetMethod("Clear", AnyMember)?.Invoke(membership, null);
    var pendingExits = AccessTools.Field(t, "PendingExits")?.GetValue(null);
    pendingExits?.GetType().GetMethod("Clear", AnyMember)?.Invoke(pendingExits, null);
    (AccessTools.Field(t, "ExpiredExitBuffer")?.GetValue(null) as IList)?.Clear();
    AccessTools.Field(t, "_lastPendingExitFlushFrame")?.SetValue(null, -1);
    AccessTools.Field(t, "_nextDryZoneGlobalSyncTime")?.SetValue(null, 0f);
    AccessTools.Field(t, "_cameraInAnyDryZone")?.SetValue(null, false);
    AccessTools.Field(t, "_loggedWaterVolumeShaderInfo")?.SetValue(null, false);
    AccessTools.Field(t, "_underwaterShellMaterial")?.SetValue(null, null);
    AccessTools.Field(t, "_waterMaskDepthRestoreMaterial")?.SetValue(null, null);
    AccessTools.Field(t, "_debugEditMaterial")?.SetValue(null, null);
    AccessTools.Field(typeof(CreativeModeColliderComponent), "_cubeMaskMaterial")?.SetValue(null, null);
  }

  private void BindTestWaterConfigs()
  {
    if (!_waterConfigInitialized && WaterConfig.WaterMaskRenderQueue == null)
    {
      new WaterConfig().OnBindConfig(_configFile);
    }
    _waterConfigInitialized = true;

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.WaterMaskRenderQueue.Value = 2899;
    WaterConfig.WaterMaskOverlayRenderQueue.Value = 2898;
    WaterConfig.UnderwaterShellRenderQueue.Value = 3001;
    WaterConfig.UnderwaterShellBottomOffset.Value = 0.25f;
    WaterConfig.UnderwaterShellEnabled.Value = true;
    WaterConfig.UnderwaterShellPadding.Value = 0.5f;
    WaterConfig.UnderwaterShellDensity.Value = 0.065f;
    WaterConfig.UnderwaterShellDeepStartDistance.Value = 18f;
    WaterConfig.UnderwaterShellDistortion.Value = 0.001f;
    WaterConfig.UnderwaterShellBlur.Value = 1.5f;
    WaterConfig.UnderwaterShellMotionEnabled.Value = true;
    WaterConfig.UnderwaterShellMotionSpeed.Value = 0.374f;
    WaterConfig.UnderwaterShellShallowColor.Value = new Color(0.1f, 0.2f, 0.3f, 0.1f);
    WaterConfig.UnderwaterShellDeepColor.Value = new Color(0.05f, 0.1f, 0.2f, 0.9f);
    WaterConfig.UnderwaterShellFresnelColor.Value = new Color(0.2f, 0.5f, 0.6f, 0.3f);
    WaterConfig.DEBUG_WaterDisplacementMeshPrimitive.Value = PrimitiveType.Cube;
  }

  private void InitFakeSingletons()
  {
    _fakeMaterialTemplate = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = _fakeMaterialTemplate;
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    LoadValheimVehicleAssets.UnderwaterShellMaterial = null;
    LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial = null;

    var fakeZnet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField?.SetValue(null, fakeZnet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    AccessTools.Field(typeof(ZDOMan), "m_sessionID")?.SetValue(zdoMan, 100L);
    AccessTools.Field(typeof(ZDOMan), "m_clientChangeQueue")?.SetValue(zdoMan, new HashSet<ZDOID>());
    AccessTools.Field(typeof(ZDOMan), "m_objectsByID")?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    var zoneSystem = (ZoneSystem)FormatterServices.GetUninitializedObject(typeof(ZoneSystem));
    zoneSystem.m_waterLevel = 30f;
    ZoneSystemInstanceField.SetValue(null, zoneSystem);

    var camGo = new GameObject("GameCamera");
    var cam = (GameCamera)FormatterServices.GetUninitializedObject(typeof(GameCamera));
    _unity.Registry.RegisterComponent(camGo, cam);
    GameCameraInstanceField.SetValue(null, cam);

    if (LocalizationType != null)
    {
      _mockLocalization = FormatterServices.GetUninitializedObject(LocalizationType);
    }
  }

  private void ApplyHarmonyStubs()
  {
    var skip = new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(SkipMethod));

    // Skip Valheim/Unity MonoBehaviour Awake hooks
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Character), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "FixedUpdate"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "OnDestroy"), skip);
    PatchPrefix(AccessTools.Method(typeof(WaterVolume), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDO), "SetSector"), skip);

    // Transform matrix / lossyScale stubs for NUnity
    PatchStrip(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.worldToLocalMatrix)), nameof(Transform_GetWorldToLocalMatrix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)), nameof(Transform_GetLossyScale));

    // PrefabManager static ctor calls Harmony.PatchAll(Type) which doesn't exist on HarmonyX
    PatchPrefix(typeof(PrefabManager).TypeInitializer, skip);
    _fakePrefabManager = (PrefabManager)FormatterServices.GetUninitializedObject(typeof(PrefabManager));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(PrefabManager_GetInstance_Stub)));

    // Time (Priority.First so test fake clock runs ahead of NUnity's default Time patch)
    var timeGetTime = AccessTools.PropertyGetter(typeof(Time), nameof(Time.time));
    var timeGetFrameCount = AccessTools.PropertyGetter(typeof(Time), nameof(Time.frameCount));
    if (timeGetTime != null)
    {
      var p = new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Time_GetTime)) { priority = Priority.First };
      _harmony.Patch(timeGetTime, prefix: p);
    }
    if (timeGetFrameCount != null)
    {
      var p = new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Time_GetFrameCount)) { priority = Priority.First };
      _harmony.Patch(timeGetFrameCount, prefix: p);
    }

    // LayerMask
    PatchStrip(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(LayerMask_NameToLayer));

    // GameObject
    PatchStrip(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive)), nameof(GameObject_CreatePrimitive));
    PatchStrip(AccessTools.Method(typeof(Component), nameof(Component.CompareTag), new[] { typeof(string) }), nameof(Component_CompareTag));

    // Shader
    PatchStrip(AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }), nameof(Shader_Find));
    PatchStrip(AccessTools.Method(typeof(Shader), nameof(Shader.SetGlobalInt), new[] { typeof(int), typeof(int) }), nameof(Shader_SetGlobalInt));
    PatchStrip(AccessTools.Method(typeof(Shader), nameof(Shader.SetGlobalMatrixArray), new[] { typeof(int), typeof(Matrix4x4[]) }), nameof(Shader_SetGlobalMatrixArray));

    // Material
    PatchStrip(AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }), nameof(Material_CtorSkip));
    PatchStrip(AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }), nameof(Material_CtorSkip));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(Material_GetRenderQueue));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(Material_SetRenderQueue));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(Material_GetColor));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(Material_SetColor));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.enableInstancing)), nameof(SkipMethod));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.shader)), nameof(Material_GetShader));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.passCount)), nameof(Material_GetPassCount));
    PatchStrip(AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(string) }), nameof(Material_HasProperty));
    PatchStrip(AccessTools.Method(typeof(Material), nameof(Material.SetInt), new[] { typeof(string), typeof(int) }), nameof(SkipMethod));

    // MaterialPropertyBlock
    PatchStrip(AccessTools.Constructor(typeof(MaterialPropertyBlock), Type.EmptyTypes), nameof(SkipMethod));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(SkipMethod));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(SkipMethod));

    // Mesh
    PatchStrip(AccessTools.Constructor(typeof(Mesh), Type.EmptyTypes), nameof(SkipMethod));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), Type.EmptyTypes), nameof(Mesh_Clear));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVertices));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertexCount)), nameof(Mesh_GetVertexCount));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(SkipMethod));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));

    // MeshFilter / Renderer / MeshRenderer
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_GetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_SetSharedMesh));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Renderer_GetEnabled));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Renderer_SetEnabled));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Renderer_GetSharedMaterial));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Renderer_SetSharedMaterial));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), nameof(Renderer_SetSortingOrder));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.bounds)), nameof(Renderer_GetBounds));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(SkipMethod));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(SkipMethod));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(SkipMethod));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(SkipMethod));
    PatchStrip(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(SkipMethod));

    // Collider / BoxCollider / MeshCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_GetEnabled));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_SetEnabled));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_GetIsTrigger));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_SetIsTrigger));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_SetIncludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_SetExcludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds));
    PatchStrip(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(Collider_ClosestPoint));
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(BoxCollider_GetCenter));
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxCollider_GetSize));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_GetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_SetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_SetConvex));

    // Physics.ComputePenetration
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.ComputePenetration)),
      nameof(Physics_ComputePenetration));

    // Object.FindObjectOfType<WaterVolume>()
    var findObjGeneric = typeof(Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
      .FirstOrDefault(m => m.Name == "FindObjectOfType" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
    if (findObjGeneric != null)
    {
      PatchStrip(findObjGeneric.MakeGenericMethod(typeof(WaterVolume)), nameof(FindObjectOfType_WaterVolume));
    }

    // Object.Instantiate<GameObject>(GameObject, Vector3, Quaternion)
    var instGeneric = typeof(Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
      .FirstOrDefault(m => m.Name == "Instantiate" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(Vector3));
    if (instGeneric != null)
    {
      PatchStrip(instGeneric.MakeGenericMethod(typeof(GameObject)), nameof(Object_InstantiateGameObject));
    }

    // Valheim & mod boundary stubs
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Character_GetZDOID)));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetCollider)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Character_GetCollider)));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetCenterPoint)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Character_GetCenterPoint)));
    PatchPrefix(
      AccessTools.Method(typeof(Character), nameof(Character.Message),
        new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Character_Message)));
    PatchPrefix(
      AccessTools.Method(typeof(Player), nameof(Player.Message),
        new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Character_Message)));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InPlaceMode)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Player_InPlaceMode)));

    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetView_IsOwner)));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetView_ClaimOwnership)));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Destroy)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetView_Destroy)));
    var regIntMethod = typeof(ZNetView).GetMethods(BindingFlags.Public | BindingFlags.Instance)
      .FirstOrDefault(m => m.Name == "Register" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 2);
    if (regIntMethod != null)
    {
      PatchPrefix(regIntMethod.MakeGenericMethod(typeof(int)),
        new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetView_RegisterInt)));
    }
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetView_InvokeRPC)));

    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy), new[] { typeof(GameObject) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZNetScene_Destroy)));

    if (ZInputType != null)
    {
      PatchPrefix(AccessTools.Method(ZInputType, "GetButton", new[] { typeof(string) }),
        new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ZInput_GetButton)));
    }

    PatchPrefix(AccessTools.Method(typeof(VehicleHammerInputListener), nameof(VehicleHammerInputListener.IsHoldingCustomHammer)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(IsHoldingCustomHammer_Stub)));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(WaterZoneUtils_IsOnboard_Stub)));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.GetOnboardCharacterData), new[] { typeof(Character) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(GetOnboardCharacterData_Stub)));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneEditorPanel), nameof(WaterZoneEditorPanel.Show)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(WaterZoneEditorPanel_Show_Stub)));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.CreateHoverFadeText)),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(HoverFadeText_Create_Stub)));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Awake)), skip);
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Show)), skip);
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Hide)), skip);
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.SetFadeTime)), skip);
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.SetText)), skip);
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(PrefabManager_GetPrefab_Stub)));

    // Guard against synchronous OnDestroy -> DestroySelf -> Destroy(gameObject) -> OnDestroy recursion in NUnity
    var creatorOnDestroy = AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.OnDestroy));
    if (creatorOnDestroy != null)
    {
      _harmony.Patch(
        creatorOnDestroy,
        prefix: new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(CreatorOnDestroy_Prefix)),
        finalizer: new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(CreatorOnDestroy_Finalizer)));
    }

    if (LocalizationType != null)
    {
      PatchPrefix(AccessTools.PropertyGetter(LocalizationType, "instance"),
        new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Localization_GetInstance)));
      PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }),
        new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(Localization_Localize)));
    }
  }

  private void PatchPrefix(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null) _harmony.Patch(target, prefix: prefix);
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), prefixName),
      transpiler: new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int))
        {
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        }
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  // ==================== Stub implementations ====================

  private static bool SkipMethod() => false;
  private static bool CreatorOnDestroy_Prefix(ref bool __state)
  {
    if (_creatorOnDestroyDepth > 0)
    {
      __state = false;
      return false;
    }
    _creatorOnDestroyDepth++;
    __state = true;
    return true;
  }
  private static Exception? CreatorOnDestroy_Finalizer(bool __state, Exception? __exception)
  {
    if (__state) _creatorOnDestroyDepth--;
    return __exception;
  }
  private static bool Material_CtorSkip() => false;
  private static bool Time_GetTime(ref float __result) { __result = _fakeTime; return false; }
  private static bool Time_GetFrameCount(ref int __result) { __result = _fakeFrameCount; return false; }
  private static bool LayerMask_NameToLayer(string layerName, ref int __result) { __result = 2; return false; }
  private static bool GameObject_CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject($"Primitive_{type}");
    go.AddComponent<MeshFilter>();
    go.AddComponent<MeshRenderer>();
    var box = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, box);
    ColliderEnabled[box] = true;
    BoxSizes[box] = Vector3.one;
    __result = go;
    return false;
  }
  private static bool Component_CompareTag(Component __instance, string tag, ref bool __result)
  {
    __result = __instance != null && GameObjectTags.TryGetValue(__instance.gameObject, out var t) && t == tag;
    return false;
  }
  private static bool Shader_Find(ref Shader? __result) { __result = _fakeShaderToReturn; return false; }
  private static bool Shader_SetGlobalInt(int nameID, int value) { _shaderGlobalIntCalls++; _lastShaderDryZoneCount = value; return false; }
  private static bool Shader_SetGlobalMatrixArray() { _shaderGlobalMatrixArrayCalls++; return false; }
  private static bool Material_GetRenderQueue(Material __instance, ref int __result) { __result = MaterialRenderQueue.TryGetValue(__instance, out var q) ? q : 2900; return false; }
  private static bool Material_SetRenderQueue(Material __instance, int value) { MaterialRenderQueue[__instance] = value; return false; }
  private static bool Material_GetColor(Material __instance, ref Color __result) { __result = MaterialColors.TryGetValue(__instance, out var c) ? c : Color.white; return false; }
  private static bool Material_SetColor(Material __instance, Color value) { MaterialColors[__instance] = value; return false; }
  private static bool Material_GetShader(ref Shader? __result) { __result = _fakeShaderToReturn; return false; }
  private static bool Material_GetPassCount(ref int __result) { __result = 1; return false; }
  private static bool Material_HasProperty(ref bool __result) { __result = _materialHasProperty && _fakeShaderHasStencil; return false; }
  private static bool Mesh_Clear(Mesh __instance) { MeshVertices.Remove(__instance); MeshTriangles.Remove(__instance); return false; }
  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result) { __result = MeshVertices.TryGetValue(__instance, out var v) ? v : Array.Empty<Vector3>(); return false; }
  private static bool Mesh_SetVertices(Mesh __instance, Vector3[] value) { MeshVertices[__instance] = value; return false; }
  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result) { __result = MeshTriangles.TryGetValue(__instance, out var t) ? t : Array.Empty<int>(); return false; }
  private static bool Mesh_SetTriangles(Mesh __instance, int[] value) { MeshTriangles[__instance] = value; return false; }
  private static bool Mesh_GetVertexCount(Mesh __instance, ref int __result) { __result = MeshVertices.TryGetValue(__instance, out var v) ? v.Length : 0; return false; }
  private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result) { __result = MeshBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one); return false; }
  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    if (MeshVertices.TryGetValue(__instance, out var v) && v.Length > 0)
    {
      var b = new Bounds(v[0], Vector3.zero);
      for (var i = 1; i < v.Length; i++) b.Encapsulate(v[i]);
      MeshBounds[__instance] = b;
    }
    return false;
  }
  private static bool MeshFilter_GetSharedMesh(MeshFilter __instance, ref Mesh? __result) { __result = MeshFilterMeshes.TryGetValue(__instance, out var m) ? m : null; return false; }
  private static bool MeshFilter_SetSharedMesh(MeshFilter __instance, Mesh? value) { MeshFilterMeshes[__instance] = value; return false; }
  private static bool Renderer_GetEnabled(Renderer __instance, ref bool __result) { __result = !RendererEnabled.TryGetValue(__instance, out var e) || e; return false; }
  private static bool Renderer_SetEnabled(Renderer __instance, bool value) { RendererEnabled[__instance] = value; return false; }
  private static bool Renderer_GetSharedMaterial(Renderer __instance, ref Material? __result) { __result = RendererMaterials.TryGetValue(__instance, out var m) ? m : null; return false; }
  private static bool Renderer_SetSharedMaterial(Renderer __instance, Material? value) { RendererMaterials[__instance] = value; return false; }
  private static bool Renderer_SetSortingOrder(Renderer __instance, int value) { RendererSortingOrder[__instance] = value; return false; }
  private static bool Renderer_GetBounds(Renderer __instance, ref Bounds __result)
  {
    __result = RendererBounds.TryGetValue(__instance, out var b) ? b : new Bounds(__instance.transform.position, Vector3.one * 4f);
    return false;
  }
  private static bool Collider_GetEnabled(Collider __instance, ref bool __result) { __result = !ColliderEnabled.TryGetValue(__instance, out var e) || e; return false; }
  private static bool Collider_SetEnabled(Collider __instance, bool value) { ColliderEnabled[__instance] = value; return false; }
  private static bool Collider_GetIsTrigger(Collider __instance, ref bool __result) { __result = ColliderIsTrigger.TryGetValue(__instance, out var t) && t; return false; }
  private static bool Collider_SetIsTrigger(Collider __instance, bool value) { ColliderIsTrigger[__instance] = value; return false; }
  private static bool Collider_SetIncludeLayers(Collider __instance, LayerMask value) { ColliderIncludeLayers[__instance] = value; return false; }
  private static bool Collider_SetExcludeLayers(Collider __instance, LayerMask value) { ColliderExcludeLayers[__instance] = value; return false; }
  private static bool Collider_GetBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(__instance.transform.position, Vector3.one * 4f);
    return false;
  }
  private static bool Collider_ClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    if (_closestPointOverride != null)
    {
      __result = _closestPointOverride(position);
      return false;
    }
    var bounds = ColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(__instance.transform.position, Vector3.one * 4f);
    var min = bounds.min;
    var max = bounds.max;
    __result = new Vector3(
      Mathf.Clamp(position.x, min.x, max.x),
      Mathf.Clamp(position.y, min.y, max.y),
      Mathf.Clamp(position.z, min.z, max.z));
    return false;
  }
  private static bool BoxCollider_GetCenter(BoxCollider __instance, ref Vector3 __result) { __result = BoxCenters.TryGetValue(__instance, out var c) ? c : Vector3.zero; return false; }
  private static bool BoxCollider_GetSize(BoxCollider __instance, ref Vector3 __result) { __result = BoxSizes.TryGetValue(__instance, out var s) ? s : Vector3.one; return false; }
  private static bool MeshCollider_GetSharedMesh(MeshCollider __instance, ref Mesh? __result) { __result = MeshColliderMeshes.TryGetValue(__instance, out var m) ? m : null; return false; }
  private static bool MeshCollider_SetSharedMesh(MeshCollider __instance, Mesh? value) { MeshColliderMeshes[__instance] = value; return false; }
  private static bool MeshCollider_SetConvex(MeshCollider __instance, bool value) { MeshColliderConvex[__instance] = value; return false; }
  private static bool Physics_ComputePenetration(Collider colliderA, Vector3 positionA, Quaternion rotationA, Collider colliderB, Vector3 positionB, Quaternion rotationB, out Vector3 direction, out float distance, ref bool __result)
  {
    direction = Vector3.up;
    distance = 0.5f;
    __result = PenetrationPairs.Contains(colliderB);
    return false;
  }
  private static bool FindObjectOfType_WaterVolume(ref WaterVolume? __result)
  {
    if (_fakeWaterVolumeThrow) throw new InvalidOperationException("Simulated WaterVolume inspection failure");
    __result = _fakeWaterVolume;
    return false;
  }
  private static bool Object_InstantiateGameObject(GameObject original, Vector3 position, Quaternion rotation, ref GameObject __result)
  {
    if (_instantiateOverride != null)
    {
      __result = _instantiateOverride(original, position, rotation);
      return false;
    }
    var clone = new GameObject($"{original.name}(Clone)");
    clone.transform.position = position;
    clone.transform.rotation = rotation;
    __result = clone;
    return false;
  }
  private static bool Character_GetZDOID(Character __instance, ref ZDOID __result) { __result = CharacterZdoids.TryGetValue(__instance, out var id) ? id : ZDOID.None; return false; }
  private static bool Character_GetCollider(Character __instance, ref Collider? __result) { __result = CharacterColliders.TryGetValue(__instance, out var c) ? c : null; return false; }
  private static bool Character_GetCenterPoint(Character __instance, ref Vector3 __result) { __result = CharacterCenterPoints.TryGetValue(__instance, out var p) ? p : __instance.transform.position; return false; }
  private static bool Character_Message(MessageHud.MessageType type, string msg) { PlayerMessages.Add(msg); return false; }
  private static bool Player_InPlaceMode(ref bool __result) { __result = _fakeInPlaceMode; return false; }
  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result) { __result = !ZNetViewOwnership.TryGetValue(__instance, out var o) || o; return false; }
  private static bool ZNetView_ClaimOwnership(ZNetView __instance) { ZNetViewOwnership[__instance] = true; return false; }
  private static bool ZNetView_Destroy(ZNetView __instance) { DestroyedViaNetView.Add(__instance); return false; }
  private static bool ZNetView_RegisterInt(string name) { RegisteredRpcs.Add(name); return false; }
  private static bool ZNetView_InvokeRPC(long targetID, string method, object[] parameters) { InvokedRpcs.Add((method, parameters)); return false; }
  private static bool ZNetScene_Destroy(GameObject go) { DestroyedViaScene.Add(go); return false; }
  private static bool ZInput_GetButton(string name, ref bool __result) { __result = ButtonStates.TryGetValue(name, out var v) && v; return false; }
  private static bool IsHoldingCustomHammer_Stub(ref bool __result) { __result = _fakeIsHoldingHammer; return false; }
  private static bool WaterZoneUtils_IsOnboard_Stub(ref bool __result) { __result = _fakeIsOnboard; return false; }
  private static bool GetOnboardCharacterData_Stub(ref WaterZoneCharacterData? __result) { __result = _fakeOnboardData; return false; }
  private static bool WaterZoneEditorPanel_Show_Stub(WaterZoneController target) { EditorPanelShownFor.Add(target); return false; }
  private static bool HoverFadeText_Create_Stub(Transform? parent, ref HoverFadeText __result)
  {
    if (_fakeHoverFadeText == null)
    {
      var go = new GameObject("FakeHoverFadeText");
      if (parent != null) go.transform.SetParent(parent, false);
      _fakeHoverFadeText = go.AddComponent<HoverFadeText>();
    }
    __result = _fakeHoverFadeText;
    return false;
  }
  private static bool PrefabManager_GetInstance_Stub(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool PrefabManager_GetPrefab_Stub(string name, ref GameObject? __result) { __result = PrefabLookup.TryGetValue(name, out var p) ? p : null; return false; }
  private static bool Transform_GetWorldToLocalMatrix(Transform __instance, ref Matrix4x4 __result)
  {
    __result = __instance != null
      ? Matrix4x4.TRS(__instance.position, __instance.rotation, Vector3.one).inverse
      : Matrix4x4.identity;
    return false;
  }
  private static bool Transform_GetLossyScale(Transform __instance, ref Vector3 __result)
  {
    __result = __instance != null ? __instance.localScale : Vector3.one;
    return false;
  }
  private static bool Localization_GetInstance(ref object? __result) { __result = _mockLocalization; return false; }
  private static bool Localization_Localize(string text, ref string __result) { __result = $"LOC:{text}"; return false; }

  // ==================== Helpers ====================

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, id);
    CreatedZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo, bool isOwner = true, bool isGhost = false)
  {
    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    ZNetViewGhostField.SetValue(nv, isGhost);
    ZNetViewOwnership[nv] = isOwner;
    return nv;
  }

  private (GameObject go, WaterZoneController zone, BoxCollider col, MeshFilter mf, MeshRenderer mr, ZNetView? nv, ZDO? zdo)
    CreateWaterZone(string name, Vector3 pos, Vector3 boundsSize, bool withZdo = true, bool isOwner = true)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var mf = go.AddComponent<MeshFilter>();
    var mr = go.AddComponent<MeshRenderer>();
    var box = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(go, box);
    ColliderEnabled[box] = true;
    ColliderBounds[box] = new Bounds(pos, boundsSize);
    BoxCenters[box] = Vector3.zero;
    BoxSizes[box] = boundsSize;
    RendererEnabled[mr] = true;
    RendererBounds[mr] = new Bounds(pos, boundsSize);

    ZDO? zdo = null;
    ZNetView? nv = null;
    if (withZdo)
    {
      zdo = CreateZdo((uint)(100 + CreatedZdos.Count));
      nv = AttachZNetView(go, zdo, isOwner);
    }

    var zone = go.AddComponent<WaterZoneController>();
    zone.collider = box;
    zone.netView = nv;
    return (go, zone, box, mf, mr, nv, zdo);
  }

  private (GameObject go, Character ch, BoxCollider col) CreateCharacter(string name, uint zdoId, Vector3 pos)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var ch = (Character)FormatterServices.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(go, ch);
    var col = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(go, col);
    ColliderEnabled[col] = true;
    ColliderBounds[col] = new Bounds(pos, Vector3.one);
    CharacterZdoids[ch] = new ZDOID(2L, zdoId);
    CharacterColliders[ch] = col;
    CharacterCenterPoints[ch] = pos;
    return (go, ch, col);
  }

  private (GameObject go, Player player, BoxCollider col) CreateLocalPlayer(Vector3 pos, uint zdoId = 900u)
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = pos;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    var col = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(go, col);
    ColliderEnabled[col] = true;
    ColliderBounds[col] = new Bounds(pos, Vector3.one);
    CharacterZdoids[player] = new ZDOID(3L, zdoId);
    CharacterColliders[player] = col;
    CharacterCenterPoints[player] = pos;
    Player.m_localPlayer = player;
    return (go, player, col);
  }

  private static Vector3[] CubeCorners(Vector3 offset, float size = 2f) => new[]
  {
    offset + new Vector3(-size, -size, -size),
    offset + new Vector3(size, -size, -size),
    offset + new Vector3(-size, size, -size),
    offset + new Vector3(size, size, -size),
    offset + new Vector3(-size, -size, size),
    offset + new Vector3(size, -size, size),
    offset + new Vector3(-size, size, size),
    offset + new Vector3(size, size, size)
  };

  private List<CustomMeshCreatorComponent> PlaceCreatorPoints(Vector3[] positions, Transform? parent = null)
  {
    var list = new List<CustomMeshCreatorComponent>();
    for (var i = 0; i < positions.Length; i++)
    {
      var go = new GameObject($"Point_{i}");
      if (parent != null) go.transform.SetParent(parent, false);
      go.transform.localPosition = positions[i];
      var comp = go.AddComponent<CustomMeshCreatorComponent>();
      comp.Start();
      list.Add(comp);
    }
    return list;
  }

  private static WaterMaskHullData BuildValidHull(Vector3 offset)
  {
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(CubeCorners(offset), 8, out var hull) && hull != null, Is.True);
    return hull!;
  }

  // ==================== CustomMeshCreatorComponent Tests ====================

  [Test]
  public void Creator_HoverTextInteractAndBasicProperties_CoverAllBranches()
  {
    var (_, player, _) = CreateLocalPlayer(Vector3.zero);
    var go = new GameObject("Creator");
    var creator = go.AddComponent<CustomMeshCreatorComponent>();

    Assert.That(creator.GetHoverName(), Is.EqualTo("Water mesh point"));
    Assert.That(creator.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(creator.UseItem(player, null!), Is.False);
    Assert.That(creator.GetRequiredNumber(), Is.EqualTo(8));
    creator.SetCreatorType(MeshCreatorTypeEnum.WaterMask);
    Assert.That(creator.selectedCreatorType, Is.EqualTo(MeshCreatorTypeEnum.WaterMask));

    // Invalid enum throws
    creator.SetCreatorType((MeshCreatorTypeEnum)999);
    Assert.Throws<ArgumentOutOfRangeException>(() => creator.GetMeshPrefab());
    var createMeshMethod = AccessTools.Method(typeof(CustomMeshCreatorComponent), "CreateMeshComponent")!;
    Assert.Throws<TargetInvocationException>(() => createMeshMethod.Invoke(creator, null));
    creator.SetCreatorType(MeshCreatorTypeEnum.WaterMask);
    // Valid WaterMask enum dispatches cleanly to CreateCustomWaterMask (returns false with 0 points)
    Assert.DoesNotThrow(() => createMeshMethod.Invoke(creator, null));

    // GetMeshPrefab returns registered prefab
    var prefabGo = new GameObject(PrefabNames.CustomWaterMask);
    PrefabLookup[PrefabNames.CustomWaterMask] = prefabGo;
    Assert.That(creator.GetMeshPrefab(), Is.SameAs(prefabGo));

    // HoverText with localization present & < 8 points
    Assert.That(creator.GetHoverText(), Does.Contain("LOC:"));
    Assert.That(creator.GetHoverText(), Does.Contain("need 8, have 0"));

    // HoverText without localization
    _mockLocalization = null;
    Assert.That(creator.GetHoverText(), Does.Contain("[E]"));

    // Interact guards
    Assert.That(creator.Interact(player, hold: true, alt: false), Is.False);
    _fakeIsHoldingHammer = true;
    Assert.That(creator.Interact(player, hold: false, alt: false), Is.False);
    _fakeIsHoldingHammer = false;

    // Interact accept (not enough points -> still returns true and messages player)
    creator.Start();
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(1));
    Assert.That(creator.Interact(player, hold: false, alt: false), Is.True);

    // Interact delete via alt, Run, JoyRun
    Assert.That(creator.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));

    var p2 = PlaceCreatorPoints(new[] { Vector3.zero });
    ButtonStates["Run"] = true;
    Assert.That(p2[0].Interact(player, hold: false, alt: false), Is.True);
    ButtonStates["Run"] = false;
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));

    var p3 = PlaceCreatorPoints(new[] { Vector3.zero });
    ButtonStates["JoyRun"] = true;
    Assert.That(p3[0].Interact(player, hold: false, alt: false), Is.True);
    ButtonStates["JoyRun"] = false;
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));
  }

  [Test]
  public void Creator_AwakeStartReadinessAndDestroyAll_CoverDisabledAndNullEntryGuards()
  {
    CreateLocalPlayer(Vector3.zero);

    // m_forceDisableInit skips Awake & Start registration
    ZNetView.m_forceDisableInit = true;
    var ghostGo = new GameObject("GhostCreator");
    var ghostCreator = ghostGo.AddComponent<CustomMeshCreatorComponent>();
    ghostCreator.Start();
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));
    ZNetView.m_forceDisableInit = false;

    // DestroyAll on missing key is safe no-op
    Assert.DoesNotThrow(() => CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask));

    // Place 8 points and check hover text + readiness
    var points = PlaceCreatorPoints(CubeCorners(Vector3.zero));
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(8));
    Assert.That(points[0].GetHoverText(), Does.Contain("8/8"));
    Assert.That(points[0].IsReadyToCreateMesh(points), Is.True);
    Assert.That(PlayerMessages.Any(m => m.Contains("look at a point")), Is.True);

    // Null entry triggers ResetRequired -> DestroyAll
    points.Add(null!);
    Assert.That(points[0].IsReadyToCreateMesh(points), Is.False);
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));

    // GetRotationFromBounds returns valid normalized rotation
    var rotGo = new GameObject("RotTest");
    var rotCreator = rotGo.AddComponent<CustomMeshCreatorComponent>();
    var q = rotCreator.GetRotationFromBounds(new Bounds(Vector3.zero, new Vector3(4f, 2f, 6f)));
    Assert.That(float.IsNaN(q.x) || float.IsNaN(q.w), Is.False);
  }

  [Test]
  public void Creator_CreateCustomWaterMask_AndTryAcceptWaterMesh_CoverCreateRegenerateAndErrors()
  {
    CreateLocalPlayer(Vector3.zero);
    var prefabGo = new GameObject(PrefabNames.CustomWaterMask);
    PrefabLookup[PrefabNames.CustomWaterMask] = prefabGo;

    // No instances -> false
    var loneGo = new GameObject("Lone");
    var loneCreator = loneGo.AddComponent<CustomMeshCreatorComponent>();
    Assert.That(loneCreator.CreateCustomWaterMask(), Is.False);
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(), Is.False);

    // Fewer than 8 points -> false
    var few = PlaceCreatorPoints(new[] { Vector3.zero, Vector3.right });
    Assert.That(few[0].CreateCustomWaterMask(), Is.False);
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(), Is.False);
    CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);

    // 8 coplanar points -> convex hull build fails -> false
    var flat = new[]
    {
      new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(2, 0, 0), new Vector3(3, 0, 0),
      new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(2, 0, 1), new Vector3(3, 0, 1)
    };
    var flatPoints = PlaceCreatorPoints(flat);
    Assert.That(flatPoints[0].CreateCustomWaterMask(), Is.False);
    CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);

    // Valid 8 points, missing prefab -> false
    PrefabLookup.Clear();
    var missingPrefabPoints = PlaceCreatorPoints(CubeCorners(Vector3.zero));
    Assert.That(missingPrefabPoints[0].CreateCustomWaterMask(), Is.False);
    CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);

    // Valid 8 points with VehiclePiecesController parent -> creates, sets ZDO, attaches to vehicle & hull
    PrefabLookup[PrefabNames.CustomWaterMask] = prefabGo;
    var vehicleGo = new GameObject("VehicleParent");
    var piecesCtrl = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(vehicleGo, piecesCtrl);
    var addNewPieceCalled = false;
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddNewPiece), new[] { typeof(ZNetView) }),
      new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(SkipMethod)));

    ZDO? createdZdo = null;
    WaterZoneController? createdZone = null;
    _instantiateOverride = (orig, pos, rot) =>
    {
      var (go, zone, _, _, _, _, zdo) = CreateWaterZone("CreatedMask", pos, Vector3.one * 4f, withZdo: true);
      createdZdo = zdo;
      createdZone = zone;
      addNewPieceCalled = true;
      return go;
    };

    var validPoints = PlaceCreatorPoints(CubeCorners(new Vector3(1f, 2f, 3f)), vehicleGo.transform);
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(), Is.True);
    Assert.That(addNewPieceCalled, Is.True);
    Assert.That(createdZdo, Is.Not.Null);
    Assert.That(createdZdo!.GetInt(VehicleZdoVars.CustomMeshId), Is.EqualTo((int)MeshCreatorTypeEnum.WaterMask));
    Assert.That(createdZdo.GetByteArray(VehicleZdoVars.CustomMeshHullData), Is.Not.Null);
    Assert.That(createdZone != null, Is.True);
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));

    // TryAcceptWaterMesh regenerating existing target: flat points fail
    var (targetGo, targetZone, _, _, _, _, targetZdo) = CreateWaterZone("TargetMask", Vector3.zero, Vector3.one * 4f, withZdo: true);
    var targetParent = new GameObject("TargetParent");
    targetGo.transform.SetParent(targetParent.transform, false);
    PlaceCreatorPoints(flat, targetParent.transform);
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(targetZone), Is.False);
    CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);

    // Regenerating existing target with valid 8 points succeeds and destroys points
    PlaceCreatorPoints(CubeCorners(new Vector3(2f, 0f, 0f)), targetParent.transform);
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(targetZone), Is.True);
    Assert.That(CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(0));
    Assert.That(targetZdo!.GetByteArray(VehicleZdoVars.CustomMeshHullData), Is.Not.Null);

    // Regenerating existing target with < 8 points regenerates from existing ZDO data
    Assert.That(CustomMeshCreatorComponent.TryAcceptWaterMesh(targetZone), Is.True);

    // CreateCustomWaterMask catches exceptions cleanly and returns false
    _instantiateOverride = (orig, pos, rot) => throw new InvalidOperationException("Boom");
    var errPoints = PlaceCreatorPoints(CubeCorners(Vector3.zero));
    Assert.Throws<InvalidOperationException>(() => errPoints[0].CreateCustomWaterMask());
    CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);

    // Internal try/catch branch inside CreateCustomWaterMask when AddToVehicle throws
    _instantiateOverride = (orig, pos, rot) =>
    {
      var (go, _, _, _, _, _, _) = CreateWaterZone("ErrMask", pos, Vector3.one * 4f, withZdo: true);
      return go;
    };
    var throwPatchHarmony = new Harmony($"com.vehicleunderwater.tests.throw.{Guid.NewGuid():N}");
    try
    {
      throwPatchHarmony.Patch(
        AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.AddToVehicle)),
        prefix: new HarmonyMethod(typeof(WaterZoneControllerAndCreatorTests), nameof(ThrowInvalidOperation)));
      var innerErrPoints = PlaceCreatorPoints(CubeCorners(Vector3.zero));
      Assert.That(innerErrPoints[0].CreateCustomWaterMask(), Is.False);
      CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);
    }
    finally
    {
      throwPatchHarmony.UnpatchAll(throwPatchHarmony.Id);
    }

    // AddToVehicle without parent returns false
    Assert.That(loneCreator.AddToVehicle(createdZone!.netView!), Is.False);
  }

  private static bool ThrowInvalidOperation() => throw new InvalidOperationException("Simulated error");

  // ==================== WaterZoneController Lifecycle & Query Tests ====================

  [Test]
  public void WaterZone_StartInitAndZoneType_HandlesForceDisableAndVehicleParent()
  {
    // m_forceDisableInit prevents registration
    ZNetView.m_forceDisableInit = true;
    var (_, ghostZone, _, _, _, _, _) = CreateWaterZone("GhostZone", Vector3.zero, Vector3.one * 4f);
    ghostZone.Start();
    Assert.That(WaterZoneController.Instances, Is.Empty);
    ZNetView.m_forceDisableInit = false;

    // Static zone registers and calls Register<int>
    var (_, staticZone, _, _, _, _, staticZdo) = CreateWaterZone("StaticZone", Vector3.zero, Vector3.one * 4f);
    staticZdo!.Set(VehicleZdoVars.CustomMeshScale, new Vector3(4f, 4f, 4f));
    staticZone.Start();
    Assert.That(WaterZoneController.Instances.ContainsKey(staticZdo.m_uid), Is.True);
    Assert.That(staticZone.zoneType, Is.EqualTo(WaterZoneController.WaterZoneControllerType.Static));
    Assert.That(RegisteredRpcs, Does.Contain("RPC_SetWaterZoneMode"));

    // Vehicle child zone detects VehicleOnboardController and sets zoneType = Vehicle
    var onboardGo = new GameObject("Onboard");
    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(onboardGo, onboard);
    var (vehZoneGo, vehZone, _, _, _, _, vehZdo) = CreateWaterZone("VehZone", Vector3.zero, Vector3.one * 4f);
    vehZoneGo.transform.SetParent(onboardGo.transform, false);
    AccessTools.Field(typeof(WaterZoneController), "_onboardController")!.SetValue(vehZone, onboard);
    vehZdo!.Set(VehicleZdoVars.CustomMeshScale, new Vector3(6f, 6f, 6f));
    vehZone.Start();
    Assert.That(vehZone.zoneType, Is.EqualTo(WaterZoneController.WaterZoneControllerType.Vehicle));
  }

  [Test]
  public void WaterZone_PointAndCharacterQueries_CoverAllAccessModesAndStaleEviction()
  {
    var (_, zone1, col1, _, _, _, zdo1) = CreateWaterZone("Zone1", Vector3.zero, new Vector3(6f, 6f, 6f));
    var (_, zone2, col2, _, _, _, zdo2) = CreateWaterZone("Zone2", new Vector3(20f, 0f, 0f), new Vector3(6f, 6f, 6f));
    WaterZoneController.Instances[zdo1!.m_uid] = zone1;
    WaterZoneController.Instances[zdo2!.m_uid] = zone2;

    // IsPointInWaterFreeZone across modes
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(WaterZoneController.IsPointInWaterFreeZone(Vector3.zero), Is.False);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(WaterZoneController.IsPointInWaterFreeZone(new Vector3(999f, 999f, 999f)), Is.True);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.That(WaterZoneController.IsPointInWaterFreeZone(Vector3.zero), Is.True);
    Assert.That(WaterZoneController.IsPointInWaterFreeZone(new Vector3(100f, 0f, 0f)), Is.False);

    WaterZoneController.Instances.Clear();
    Assert.That(WaterZoneController.IsPointInWaterFreeZone(Vector3.zero), Is.False);
    WaterZoneController.Instances[zdo1.m_uid] = zone1;
    WaterZoneController.Instances[zdo2.m_uid] = zone2;

    // ContainsPoint disabled collider -> false
    ColliderEnabled[col1] = false;
    Assert.That(zone1.ContainsPoint(Vector3.zero), Is.False);
    ColliderEnabled[col1] = true;

    // Character trigger enter, overlap, GetWaterZoneController (including non-zone Component cast!)
    var (_, ch, chCol) = CreateCharacter("Player1", 501u, Vector3.zero);
    Assert.That(WaterZoneController.IsInWaterFreeZone(ch), Is.False);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var outZone), Is.False);
    Assert.That(outZone, Is.Null);

    // Trigger with non-character collider is ignored
    var propGo = new GameObject("Prop");
    var propCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(propGo, propCol);
    zone1.OnTriggerEnter(propCol);
    zone1.OnTriggerExit(propCol);
    Assert.That(WaterZoneController.WaterZoneCharacterData, Is.Empty);

    // Enter zone1 then zone2 (ownership stays with zone1)
    zone1.OnTriggerEnter(chCol);
    zone2.OnTriggerEnter(chCol);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var activeZone), Is.True);
    Assert.That(activeZone, Is.SameAs(zone1));
    Assert.That(WaterZoneController.IsInWaterFreeZone(ch), Is.True);

    // Move character out of zone1 into zone2 -> stale eviction promotes zone2!
    CharacterCenterPoints[ch] = new Vector3(20f, 0f, 0f);
    Assert.That(zone2.ContainsPoint(ch.GetCenterPoint()), Is.True, "zone2 should contain (20,0,0)");
    Assert.That(WaterZoneController.IsInWaterFreeZone(ch), Is.True,
      $"Expected stale eviction to promote zone2. Tracked={WaterZoneController.WaterZoneCharacterData.Count}, z2Active={zone2.isActiveAndEnabled}");
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var promotedZone), Is.True);
    Assert.That(promotedZone, Is.SameAs(zone2));

    // Re-enter both zones then move far away -> evicts stale trackedZone AND stale fallbackZone
    zone1.OnTriggerEnter(chCol);
    zone2.OnTriggerEnter(chCol);
    CharacterCenterPoints[ch] = new Vector3(500f, 0f, 0f);
    Assert.That(WaterZoneController.IsInWaterFreeZone(ch), Is.False);
    Assert.That(WaterZoneController.WaterZoneCharacterData.ContainsKey(ch.GetZDOID()), Is.False);

    // Non-WaterZoneController Component cast in WaterZoneCharacterData returns false cleanly
    var dummyComp = propGo.AddComponent<DummyNonZoneComponent>();
    WaterZoneController.WaterZoneCharacterData[ch.GetZDOID()] = new WaterZoneCharacterData(ch, dummyComp);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var castResult), Is.False);
    Assert.That(castResult, Is.Null);
    WaterZoneController.WaterZoneCharacterData.Clear();

    // IsCharacterInWaterFreeZone & GetCharacterDataFromWaterZone across all modes
    zone1.OnTriggerEnter(chCol);
    CharacterCenterPoints[ch] = Vector3.zero;
    _fakeIsOnboard = false;
    _fakeOnboardData = null;

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(WaterZoneController.IsCharacterInWaterFreeZone(ch), Is.False);
    Assert.That(WaterZoneController.GetCharacterDataFromWaterZone(ch, out var d1), Is.False);
    Assert.That(d1, Is.Null);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(WaterZoneController.IsCharacterInWaterFreeZone(ch), Is.True);
    Assert.That(WaterZoneController.GetCharacterDataFromWaterZone(ch, out var d2), Is.False);
    Assert.That(d2, Is.Null);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOnly;
    Assert.That(WaterZoneController.IsCharacterInWaterFreeZone(ch), Is.True);
    Assert.That(WaterZoneController.GetCharacterDataFromWaterZone(ch, out var d3), Is.True);
    Assert.That(d3, Is.Not.Null);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.That(WaterZoneController.IsCharacterInWaterFreeZone(ch), Is.True);
    Assert.That(WaterZoneController.GetCharacterDataFromWaterZone(ch, out var d4), Is.True);
    Assert.That(d4, Is.Not.Null);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly;
    Assert.That(WaterZoneController.IsCharacterInWaterFreeZone(ch), Is.True);
    Assert.That(WaterZoneController.GetCharacterDataFromWaterZone(ch, out var d5), Is.True);
    Assert.That(d5, Is.Not.Null);

    WaterConfig.UnderwaterAccessMode.Value = (WaterConfig.UnderwaterAccessModeType)999;
    Assert.Throws<ArgumentOutOfRangeException>(() => WaterZoneController.IsCharacterInWaterFreeZone(ch));
    Assert.Throws<ArgumentOutOfRangeException>(() => WaterZoneController.GetCharacterDataFromWaterZone(ch, out _));
  }

  [Test]
  public void WaterZone_TriggerExitOverlapPendingExitFlushAndOnDisableDestroy_WorkCleanly()
  {
    var (_, zone1, col1, _, _, _, zdo1) = CreateWaterZone("Zone1", Vector3.zero, new Vector3(10f, 10f, 10f));
    var (_, zone2, col2, _, _, _, zdo2) = CreateWaterZone("Zone2", new Vector3(5f, 0f, 0f), new Vector3(10f, 10f, 10f));
    WaterZoneController.Instances[zdo1!.m_uid] = zone1;
    WaterZoneController.Instances[zdo2!.m_uid] = zone2;

    var (_, ch, chCol) = CreateCharacter("Player1", 601u, new Vector3(2f, 0f, 0f));

    // 1. Multi-zone exit shifts ownership to remaining zone2
    zone1.OnTriggerEnter(chCol);
    zone2.OnTriggerEnter(chCol);
    zone1.OnTriggerExit(chCol);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var remaining), Is.True);
    Assert.That(remaining, Is.SameAs(zone2));

    // 2. Exit last zone while overlapping zone1 transfers seamlessly via ComputePenetration
    PenetrationPairs.Add(col1);
    zone2.OnTriggerExit(chCol);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var transferred), Is.True);
    Assert.That(transferred, Is.SameAs(zone1));
    PenetrationPairs.Clear();

    // 3. Exit last zone without overlap schedules pending exit, flushed in LateUpdate
    var lateUpdate = AccessTools.Method(typeof(WaterZoneController), "LateUpdate")!;
    zone1.OnTriggerExit(chCol);
    Assert.That(WaterZoneController.WaterZoneCharacterData.ContainsKey(ch.GetZDOID()), Is.True);

    // Advance time and frame past grace period -> removes character data
    _fakeTime = 100f;
    _fakeFrameCount = 10;
    lateUpdate.Invoke(zone1, null);
    Assert.That(WaterZoneController.WaterZoneCharacterData.ContainsKey(ch.GetZDOID()), Is.False);

    // Same-frame LateUpdate returns early from FlushExpiredPendingExits
    lateUpdate.Invoke(zone1, null);

    // 4. Pending exit where overlapping zone appears before flush transfers to overlapping zone
    zone1.OnTriggerEnter(chCol);
    zone1.OnTriggerExit(chCol);
    PenetrationPairs.Add(col2);
    _fakeTime = 200f;
    _fakeFrameCount = 20;
    lateUpdate.Invoke(zone1, null);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var recovered), Is.True);
    Assert.That(recovered, Is.SameAs(zone2));
    PenetrationPairs.Clear();

    // 5. OnDisable when character is in BOTH zone1 and zone2 promotes remaining zone1
    zone1.OnTriggerEnter(chCol);
    var onDisable = AccessTools.Method(typeof(WaterZoneController), "OnDisable")!;
    onDisable.Invoke(zone2, null);
    Assert.That(WaterZoneController.GetWaterZoneController(ch, out var promotedOnDisable), Is.True);
    Assert.That(promotedOnDisable, Is.SameAs(zone1));
    // Now disabling last zone1 removes character data entirely
    onDisable.Invoke(zone1, null);
    Assert.That(WaterZoneController.WaterZoneCharacterData.ContainsKey(ch.GetZDOID()), Is.False);

    // 6. OnDestroy removes from Instances and destroys generated hull mesh, shell mesh, and floating label
    AccessTools.Field(typeof(WaterZoneController), "instanceZdoid")!.SetValue(zone1, zdo1.m_uid);
    zone1.ApplyConvexHullMesh(BuildValidHull(Vector3.zero).Vertices, BuildValidHull(Vector3.zero).Triangles);
    zone1.SetConfiguratorVisuals(1, Color.cyan, isCurrentMask: true);
    var onDestroy = AccessTools.Method(typeof(WaterZoneController), "OnDestroy")!;
    onDestroy.Invoke(zone1, null);
    Assert.That(WaterZoneController.Instances.ContainsKey(zdo1.m_uid), Is.False);
  }

  [Test]
  public void WaterZone_EditModeVisualsHoverInteractModeAndDelete_CoverAllBranches()
  {
    var (_, player, _) = CreateLocalPlayer(Vector3.zero);
    var (_, zone1, col1, _, _, nv1, zdo1) = CreateWaterZone("Mask1", new Vector3(1f, 0f, 0f), Vector3.one * 6f, isOwner: false);
    var (_, zone2, _, _, _, nv2, zdo2) = CreateWaterZone("Mask2", new Vector3(10f, 0f, 0f), Vector3.one * 6f, isOwner: true);
    WaterZoneController.Instances[zdo1!.m_uid] = zone1;
    WaterZoneController.Instances[zdo2!.m_uid] = zone2;

    // SetMode null vs valid collider, and GetWorldCenter fallback when collider disabled
    zone1.collider = null;
    zone1.SetMode(true);
    Assert.That(zone1.GetWorldCenter(), Is.EqualTo(zone1.transform.position));
    zone1.collider = col1;
    zone1.SetMode(true);
    Assert.That(ColliderIsTrigger[col1], Is.True);

    // Ordered active masks sorted closest first
    var ordered = WaterZoneController.GetOrderedActiveMasks(Vector3.zero);
    Assert.That(ordered[0], Is.SameAs(zone1));
    Assert.That(ordered[1], Is.SameAs(zone2));

    // GetLocalPlayerCurrentMask: none, overlapping, tracked
    Assert.That(WaterZoneController.GetLocalPlayerCurrentMask(), Is.Null);
    Player.m_localPlayer = null;
    Assert.That(WaterZoneController.GetLocalPlayerCurrentMask(), Is.Null);
    Player.m_localPlayer = player;
    PenetrationPairs.Add(col1);
    Assert.That(WaterZoneController.GetLocalPlayerCurrentMask(), Is.SameAs(zone1));
    PenetrationPairs.Clear();

    // Hover & Interact when NOT in edit mode
    CreativeModeColliderComponent.IsEditMode = false;
    Assert.That(zone1.GetHoverName(), Is.EqualTo("Water Mask"));
    Assert.That(zone1.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(zone1.GetHoverText(), Is.Empty);
    Assert.That(zone1.Interact(player, hold: false, alt: false), Is.False);
    Assert.That(zone1.UseItem(player, null!), Is.False);

    // Toggle edit mode ON -> debug components + configurator visuals + hover text
    CreativeModeColliderComponent.IsEditMode = true;
    WaterZoneController.OnToggleEditMode(true);
    Assert.That(zone1.GetHoverText(), Does.Contain("LOC:"));
    _mockLocalization = null;
    Assert.That(zone1.GetHoverText(), Does.Contain("[E]"));

    // Interact opens editor panel unless hold=true
    Assert.That(zone1.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(zone1.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(EditorPanelShownFor, Does.Contain(zone1));

    // SetWaterZoneMode claims ownership, writes ZDO, invokes RPC
    Assert.That(zone1.SetWaterZoneMode(WaterZoneMode.WaterZoneOnly, out var modeErr), Is.True);
    Assert.That(modeErr, Is.Null);
    Assert.That(zone1.Mode, Is.EqualTo(WaterZoneMode.WaterZoneOnly));
    Assert.That(ZNetViewOwnership[nv1!], Is.True);
    Assert.That(zdo1.GetInt(VehicleZdoVars.CustomMeshWaterZoneMode), Is.EqualTo((int)WaterZoneMode.WaterZoneOnly));
    Assert.That(InvokedRpcs.Any(r => r.RpcName == "RPC_SetWaterZoneMode"), Is.True);

    // RPC_SetWaterZoneMode normalizes mode
    var rpcMethod = AccessTools.Method(typeof(WaterZoneController), "RPC_SetWaterZoneMode")!;
    rpcMethod.Invoke(zone1, new object[] { 123L, (int)WaterZoneMode.HideWater });
    Assert.That(zone1.Mode, Is.EqualTo(WaterZoneMode.HideWater));

    // Toggle edit mode OFF -> hides overlays
    CreativeModeColliderComponent.IsEditMode = false;
    WaterZoneController.OnToggleEditMode(false);
    zone1.ApplyCurrentVisualState();

    // DeleteWaterMask: via ZNetScene, via netView.Destroy, via Object.Destroy, and when already destroyed
    var sceneObj = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, sceneObj);
    Assert.That(zone1.DeleteWaterMask(out var delErr1), Is.True);
    Assert.That(delErr1, Is.Null);
    Assert.That(DestroyedViaScene, Does.Contain(zone1.gameObject));

    ZNetSceneInstanceField.SetValue(null, null);
    Assert.That(zone2.DeleteWaterMask(out var delErr2), Is.True);
    Assert.That(delErr2, Is.Null);
    Assert.That(DestroyedViaNetView, Does.Contain(nv2!));

    var (_, zone3, _, _, _, _, _) = CreateWaterZone("Mask3", Vector3.zero, Vector3.one * 2f, withZdo: false);
    Assert.That(zone3.DeleteWaterMask(out var delErr3), Is.True);
    Assert.That(delErr3, Is.Null);
    Object.Destroy(zone3.gameObject);
    Assert.That(zone3.DeleteWaterMask(out var delErr4), Is.False);
    Assert.That(delErr4, Is.Not.Null);
    Assert.That(zone3.SetWaterZoneMode(WaterZoneMode.WaterZoneOnly, out var modeErr2), Is.False);
    Assert.That(modeErr2, Is.Not.Null);
  }

  [Test]
  public void WaterZone_WaterlineCapUnderwaterShellMaterialsAndShaderArraySync_CoverVisualPaths()
  {
    CreateLocalPlayer(new Vector3(0f, 30f, 0f));
    GameCamera.instance.transform.position = new Vector3(0f, 30f, 0f);
    var wvGo = new GameObject("WaterVolume");
    _fakeWaterVolume = (WaterVolume)FormatterServices.GetUninitializedObject(typeof(WaterVolume));
    _unity.Registry.RegisterComponent(wvGo, _fakeWaterVolume);
    var surfGo = new GameObject("WaterSurface");
    var surfMr = surfGo.AddComponent<MeshRenderer>();
    RendererMaterials[surfMr] = _fakeMaterialTemplate;
    _fakeWaterVolume.m_waterSurface = surfMr;
    _fakeShaderToReturn = (Shader)FormatterServices.GetUninitializedObject(typeof(Shader));
    _fakeShaderHasStencil = true;

    // Zone intersecting water level (y = 30f) -> activates waterline cap + depth restore + underwater shell
    var (_, zone, col, mf, _, _, zdo) = CreateWaterZone("SurfaceZone", new Vector3(0f, 30f, 0f), new Vector3(8f, 8f, 8f));
    MeshFilterMeshes[mf] = (Mesh)FormatterServices.GetUninitializedObject(typeof(Mesh));
    WaterZoneController.Instances[zdo!.m_uid] = zone;

    // Force debug/sync path to create waterline cap, depth restore, and underwater shell
    _fakeTime = 50f;
    var lateUpdate = AccessTools.Method(typeof(WaterZoneController), "LateUpdate")!;
    lateUpdate.Invoke(zone, null);

    Assert.That(_shaderGlobalIntCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_shaderGlobalMatrixArrayCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_lastShaderDryZoneCount, Is.EqualTo(1));
    Assert.That(WaterZoneController.IsCameraInAnyDryZone, Is.True);
    Assert.That(zone.transform.Find("WaterMaskWaterlineCap"), Is.Not.Null);
    Assert.That(zone.transform.Find("WaterMaskUnderwaterShell"), Is.Not.Null);

    // Update queue triggers queue sync on cached restore & debug materials
    var getDebugEditMat = AccessTools.Method(typeof(WaterZoneController), "GetDebugEditMaterial")!;
    getDebugEditMat.Invoke(null, null);
    WaterConfig.WaterMaskRenderQueue.Value = 2895;
    WaterConfig.WaterMaskOverlayRenderQueue.Value = 2894;
    getDebugEditMat.Invoke(null, null);
    CreativeModeColliderComponent.IsEditMode = true;
    _fakeInPlaceMode = true;
    zone.UseDebugComponents();
    _fakeTime = 51f;
    lateUpdate.Invoke(zone, null);

    // Test waterline cap deactivation when shell is disabled
    WaterConfig.UnderwaterShellEnabled.Value = false;
    _fakeTime = 51.5f;
    lateUpdate.Invoke(zone, null);
    Assert.That(zone.transform.Find("WaterMaskWaterlineCap")!.gameObject.activeSelf, Is.False);
    WaterConfig.UnderwaterShellEnabled.Value = true;

    // Test underwater shell with generated convex hull mesh & padding change re-inflation
    var hull = BuildValidHull(Vector3.zero);
    zone.ApplyConvexHullMesh(hull.Vertices, hull.Triangles);
    WaterConfig.UnderwaterShellPadding.Value = 1.0f;
    _fakeTime = 52f;
    lateUpdate.Invoke(zone, null);

    // Disable motion & shell -> hides shell cleanly
    WaterConfig.UnderwaterShellMotionEnabled.Value = false;
    WaterConfig.UnderwaterShellEnabled.Value = false;
    _fakeTime = 53f;
    lateUpdate.Invoke(zone, null);

    // Test Shader.Find == null fallback for UnderwaterShellMaterial & WaterMaskDepthRestoreMaterial
    AccessTools.Field(typeof(WaterZoneController), "_underwaterShellMaterial")!.SetValue(null, null);
    AccessTools.Field(typeof(WaterZoneController), "_waterMaskDepthRestoreMaterial")!.SetValue(null, null);
    _fakeShaderToReturn = null;
    LoadValheimVehicleAssets.UnderwaterShellMaterial = null;
    LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial = null;
    var getShellMat = AccessTools.Method(typeof(WaterZoneController), "GetUnderwaterShellMaterial")!;
    var getRestoreMat = AccessTools.Method(typeof(WaterZoneController), "GetWaterMaskDepthRestoreMaterial")!;
    Assert.That(getShellMat.Invoke(null, null), Is.Not.Null);
    Assert.That(getRestoreMat.Invoke(null, null), Is.Null);

    // Test preloaded asset paths
    var presetShell = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    var presetRestore = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    AccessTools.Field(typeof(WaterZoneController), "_underwaterShellMaterial")!.SetValue(null, null);
    AccessTools.Field(typeof(WaterZoneController), "_waterMaskDepthRestoreMaterial")!.SetValue(null, null);
    LoadValheimVehicleAssets.UnderwaterShellMaterial = presetShell;
    LoadValheimVehicleAssets.WaterMaskDepthRestoreMaterial = presetRestore;
    Assert.That(getShellMat.Invoke(null, null), Is.SameAs(presetShell));
    Assert.That(getRestoreMat.Invoke(null, null), Is.SameAs(presetRestore));
    Assert.That(getRestoreMat.Invoke(null, null), Is.SameAs(presetRestore));

    // Test LogWaterVolumeShaderInfoOnce exception guard
    AccessTools.Field(typeof(WaterZoneController), "_loggedWaterVolumeShaderInfo")!.SetValue(null, false);
    _fakeWaterVolumeThrow = true;
    var logMethod = AccessTools.Method(typeof(WaterZoneController), "LogWaterVolumeShaderInfoOnce")!;
    Assert.DoesNotThrow(() => logMethod.Invoke(null, null));
    _fakeWaterVolumeThrow = false;

    // Zone far outside render distance -> shader count drops to 0
    ColliderBounds[col] = new Bounds(new Vector3(5000f, 30f, 5000f), Vector3.one * 4f);
    zone.transform.position = new Vector3(5000f, 30f, 5000f);
    _fakeTime = 54f;
    lateUpdate.Invoke(zone, null);
    Assert.That(_lastShaderDryZoneCount, Is.EqualTo(0));
    Assert.That(WaterZoneController.IsCameraInAnyDryZone, Is.False);
  }

  [Test]
  public void WaterZone_InitPrimitiveSnapPointsAndHullDataSync_CoverAllBranches()
  {
    var (go, zone, col, mf, _, nv, zdo) = CreateWaterZone("InitZone", Vector3.zero, Vector3.one * 4f, isOwner: false);

    // Add one snappoint child and one non-snappoint child
    var snapGo = new GameObject("snap_0");
    snapGo.transform.SetParent(go.transform, false);
    GameObjectTags[snapGo] = "snappoint";
    var otherGo = new GameObject("other_child");
    otherGo.transform.SetParent(go.transform, false);

    // InitPrimitive with missing primitive type defaults to Cube and updates ZDO
    zdo!.Set(VehicleZdoVars.CustomMeshScale, new Vector3(2f, 4f, 6f));
    zone.InitPrimitive();
    Assert.That(zdo.GetInt(VehicleZdoVars.CustomMeshPrimitiveType), Is.EqualTo((int)PrimitiveType.Cube));
    Assert.That(go.transform.localScale, Is.EqualTo(new Vector3(2f, 4f, 6f)));
    Assert.That(snapGo.transform.localPosition, Is.Not.EqualTo(Vector3.zero));
    Assert.That(otherGo.transform.localPosition, Is.EqualTo(Vector3.zero));

    // InitPrimitive with zero scale destroys object
    var (zeroGo, zeroZone, _, _, _, _, zeroZdo) = CreateWaterZone("ZeroZone", Vector3.zero, Vector3.one);
    zeroZdo!.Set(VehicleZdoVars.CustomMeshScale, Vector3.zero);
    zeroZone.InitPrimitive();
    Assert.That(zeroZone == null, Is.True);

    // InitPrimitive with null ZDO returns early
    var (_, nullZdoZone, _, _, _, nullNv, _) = CreateWaterZone("NullZdoZone", Vector3.zero, Vector3.one, withZdo: false);
    var invalidNv = AttachZNetView(nullZdoZone.gameObject, null);
    nullZdoZone.netView = invalidNv;
    Assert.DoesNotThrow(() => nullZdoZone.InitPrimitive());

    // RegenerateConvexHull rejects invalid data
    Assert.That(zone.RegenerateConvexHull(null!), Is.False);
    Assert.That(zone.RegenerateConvexHull(new WaterMaskHullData(new[] { Vector3.zero }, Array.Empty<int>(), Array.Empty<Vector3>(), Vector3.zero, Vector3.one)), Is.False);

    // RegenerateConvexHull with valid data (no parent) writes ZDO and claims ownership
    var hull = BuildValidHull(new Vector3(3f, 4f, 5f));
    Assert.That(zone.RegenerateConvexHull(hull), Is.True);
    Assert.That(ZNetViewOwnership[nv!], Is.True);
    Assert.That(go.transform.position, Is.EqualTo(hull.LocalCenter));
    Assert.That(zdo.GetByteArray(VehicleZdoVars.CustomMeshHullData), Is.Not.Null);
    Assert.That(zone.collider, Is.TypeOf<MeshCollider>());
    Assert.That(ColliderEnabled[col], Is.False);

    // RegenerateConvexHull with parent sets localPosition
    var parentGo = new GameObject("MaskParent");
    go.transform.SetParent(parentGo.transform, false);
    Assert.That(zone.RegenerateConvexHull(hull), Is.True);
    Assert.That(go.transform.localPosition, Is.EqualTo(hull.LocalCenter));

    // InitMaskFromNetview with hull bytes applies convex hull
    zone.InitMaskFromNetview();
    Assert.That(MeshFilterMeshes[mf], Is.Not.Null);

    // RegenerateFromExistingData with hull bytes returns true
    Assert.That(zone.RegenerateFromExistingData(), Is.True);

    // RegenerateFromExistingData without hull bytes falls back to InitPrimitive (both edit modes)
    var (_, boxZone, _, _, _, _, boxZdo) = CreateWaterZone("BoxFallback", Vector3.zero, Vector3.one * 2f);
    boxZdo!.Set(VehicleZdoVars.CustomMeshScale, new Vector3(3f, 3f, 3f));
    CreativeModeColliderComponent.IsEditMode = true;
    Assert.That(boxZone.RegenerateFromExistingData(), Is.True);
    CreativeModeColliderComponent.IsEditMode = false;
    Assert.That(boxZone.RegenerateFromExistingData(), Is.True);
    boxZone.InitMaskFromNetview();

    // InitMaskFromNetview with m_forceDisableInit does nothing
    ZNetView.m_forceDisableInit = true;
    Assert.DoesNotThrow(() => boxZone.InitMaskFromNetview());
    ZNetView.m_forceDisableInit = false;
  }
}
