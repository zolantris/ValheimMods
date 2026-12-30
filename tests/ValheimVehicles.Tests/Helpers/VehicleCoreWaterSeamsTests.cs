using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Object = UnityEngine.Object;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class VehicleCoreWaterSeamsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private ConfigFile _configFile = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private Player? _origLocalPlayer;
  private ZoneSystem? _origZoneSystem;
  private bool _origForceDisableInit;
  private float _origWaterOffset;
  private Material? _origUnderwaterShellMat;
  private Material _origDoubleSidedMat = null!;
  private Material _origTransparentDepthMat = null!;
  private SpriteAtlas _origVehicleSprites = null!;
  private Piece _origWoodFloorPiece = null!;
  private Material? _origCachedBoundaryMat;
  private Material? _origCubeMaskMat;
  private Material? _origApiBubbleMat;
  private Material? _origApiDebugMat;
  private Color _origHullDebugColor;
  private bool _origHullDebugForceEnabled;
  private Vector3 _origHullPreviewOffset;
  private PrefabManager? _origPrefabManagerInstance;
  private PieceManager? _origPieceManagerInstance;
  private bool _origCreativeEditMode;
  private bool _origCreativeManualEditMode;
  private int _origPieceLayer;

  private static readonly FieldInfo LocalPlayerField =
    AccessTools.Field(typeof(Player), "m_localPlayer")!;
  private static readonly FieldInfo? ZoneSystemInstanceField =
    AccessTools.Field(typeof(ZoneSystem), "m_instance") ?? AccessTools.Field(typeof(ZoneSystem), "s_instance");
  private static readonly FieldInfo CreativeInstancesField =
    AccessTools.Field(typeof(CreativeModeColliderComponent), "Instances")!;
  private static readonly FieldInfo CubeMaskMaterialField =
    AccessTools.Field(typeof(CreativeModeColliderComponent), "_cubeMaskMaterial")!;
  private static readonly FieldInfo CachedBoundaryMaterialField =
    AccessTools.Field(typeof(CustomMeshPrefabs), "cachedBoundaryMaterial")!;
  private static readonly FieldInfo CurrentShipFloatationField =
    AccessTools.Field(typeof(VehicleMovementController), "_currentShipFloatation")!;
  private static readonly FieldInfo ZNetViewZdoField =
    AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo PrefabManagerInstanceField =
    AccessTools.Field(typeof(PrefabManager), "_instance")!;
  private static readonly FieldInfo PieceManagerInstanceField =
    AccessTools.Field(typeof(PieceManager), "_instance")!;

  // Fake state for Unity/Valheim boundary patches
  private static readonly Dictionary<Collision, ContactPoint[]> FakeCollisionContacts = new();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly Dictionary<int, Collider> ContactThisColliderByIdx = new();
  private static readonly Dictionary<int, Collider> ContactOtherColliderByIdx = new();
  private static readonly Dictionary<int, Transform> HitTransformByColliderId = new();
  private static readonly Dictionary<Vector3, RaycastHit[]> RaycastResultsByDirection = new();
  private static RaycastHit[]? DefaultRaycastHits;
  private static readonly HashSet<Character> AttachedCharacters = new();
  private static readonly HashSet<Character> SwimmingCharacters = new();
  private static readonly Dictionary<Character, ZDOID> CharacterZdoidMap = new();
  private static bool _fakeFloatingIsUnderwater;
  private static int _floatingIsUnderwaterCalls;

  private static readonly Dictionary<Material, Color> MaterialColors = new();
  private static readonly Dictionary<Material, int> MaterialRenderQueues = new();
  private static readonly Dictionary<Material, bool> MaterialInstancing = new();
  private static readonly Dictionary<Renderer, Material?> RendererSharedMaterials = new();
  private static readonly Dictionary<Renderer, Material> RendererMaterials = new();
  private static readonly Dictionary<Renderer, MaterialPropertyBlock?> RendererPropertyBlocks = new();
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, float>> BlockFloats = new();
  private static readonly Dictionary<MaterialPropertyBlock, List<(int Id, float Value)>> BlockFloatCalls = new();
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, Color>> BlockColors = new();
  private static readonly Dictionary<MaterialPropertyBlock, List<(int Id, Color Value)>> BlockColorCalls = new();
  private static readonly Dictionary<MeshRenderer, LightProbeUsage> RendererLightProbe = new();
  private static readonly Dictionary<MeshRenderer, bool> RendererReceiveShadows = new();
  private static readonly Dictionary<MeshRenderer, ShadowCastingMode> RendererShadowCasting = new();
  private static readonly Dictionary<MeshRenderer, RayTracingMode> RendererRayTracing = new();
  private static readonly Dictionary<MeshRenderer, ReflectionProbeUsage> RendererReflectionProbe = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderExcludeLayers = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new();
  private static readonly Dictionary<GameObject, int> GameObjectLayers = new();
  private static readonly Dictionary<GameObject, string> GameObjectTags = new();
  private static readonly Dictionary<string, int> ShaderPropIds = new(StringComparer.Ordinal);
  private static Shader? _fakeFoundShader;
  private static readonly List<GameObject> CreatedEmptyPrefabs = new();
  private static readonly List<CustomPiece> RegisteredCustomPieces = new();
  private static readonly List<GameObject> InstantiatedSnapPoints = new();
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;

  private sealed class TestCreativeModeCollider : CreativeModeColliderComponent
  {
    public int SetModeCallCount;
    public bool LastSetModeValue;
    public int ToggleCallCount;

    public override void SetMode(bool val)
    {
      SetModeCallCount++;
      LastSetModeValue = val;
      base.SetMode(val);
    }

    public override void OnToggleEditMode()
    {
      ToggleCallCount++;
      base.OnToggleEditMode();
    }

    public void InvokeAwake() => Awake();
    public void InvokeOnDestroy() => OnDestroy();
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_stage_d_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    if (PhysicsConfig.convexHullDebuggerColor == null || PhysicsConfig.removeCameraCollisionWithObjectsOnBoat == null)
    {
      if (PhysicsConfig.convexHullDebuggerColor == null)
      {
        new PhysicsConfig().OnBindConfig(_configFile);
      }
      else
      {
        PhysicsConfig.removeCameraCollisionWithObjectsOnBoat = _configFile.Bind(
          "Physics", "removeCameraCollisionWithObjectsOnBoat", true);
      }
    }
    if (PropulsionConfig.DefaultPhysicsMode == null)
    {
      new PropulsionConfig().OnBindConfig(_configFile);
    }
    if (PrefabConfig.VehicleLandMaxTreadWidth == null)
    {
      new PrefabConfig().OnBindConfig(_configFile);
    }
    if (CameraConfig.CameraZoomOverridesEnabled == null)
    {
      new CameraConfig().OnBindConfig(_configFile);
    }

    _origLocalPlayer = (Player?)LocalPlayerField.GetValue(null);
    _origZoneSystem = ZoneSystemInstanceField != null ? (ZoneSystem?)ZoneSystemInstanceField.GetValue(null) : null;
    _origForceDisableInit = ZNetView.m_forceDisableInit;
    _origWaterOffset = ConvexHullComponent.WaterOffset;
    _origUnderwaterShellMat = LoadValheimVehicleAssets.UnderwaterShellMaterial;
    _origDoubleSidedMat = LoadValheimVehicleAssets.DoubleSidedTransparentMat;
    _origTransparentDepthMat = LoadValheimVehicleAssets.TransparentDepthMaskMaterial;
    _origVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _origWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _origCachedBoundaryMat = (Material?)CachedBoundaryMaterialField.GetValue(null);
    _origCubeMaskMat = (Material?)CubeMaskMaterialField.GetValue(null);
    _origApiBubbleMat = ConvexHullAPI.BubbleMaterial;
    _origApiDebugMat = ConvexHullAPI.DebugMaterial;
    _origHullDebugColor = PhysicsConfig.convexHullDebuggerColor!.Value;
    _origHullDebugForceEnabled = PhysicsConfig.convexHullDebuggerForceEnabled!.Value;
    _origHullPreviewOffset = PhysicsConfig.convexHullPreviewOffset!.Value;
    _origPrefabManagerInstance = (PrefabManager?)PrefabManagerInstanceField.GetValue(null);
    _origPieceManagerInstance = (PieceManager?)PieceManagerInstanceField.GetValue(null);
    _origCreativeEditMode = CreativeModeColliderComponent.IsEditMode;
    _origCreativeManualEditMode = CreativeModeColliderComponent.IsManualEditMode;
    _origPieceLayer = PrefabRegistryHelpers.PieceLayer;

    ResetAllStaticAndFakeState();

    _harmony = new Harmony($"com.valheimvehicles.tests.stage_d.{Guid.NewGuid():N}");
    InstallPatches(_harmony);

    // Prepare reusable fake assets
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = CreateFakeMaterial(Color.white, 3000);
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = CreateFakeMaterial(Color.blue, 2899);
    LoadValheimVehicleAssets.UnderwaterShellMaterial = null;
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    var woodFloorGo = new GameObject("WoodFloor");
    LoadValheimAssets.woodFloorPiece = woodFloorGo.AddComponent<Piece>();

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    PrefabManagerInstanceField.SetValue(null, _fakePrefabManager);
    PieceManagerInstanceField.SetValue(null, _fakePieceManager);
    PrefabRegistryHelpers.PieceLayer = 10;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetAllStaticAndFakeState();

    LocalPlayerField.SetValue(null, _origLocalPlayer);
    ZoneSystemInstanceField?.SetValue(null, _origZoneSystem);
    ZNetView.m_forceDisableInit = _origForceDisableInit;
    ConvexHullComponent.WaterOffset = _origWaterOffset;
    LoadValheimVehicleAssets.UnderwaterShellMaterial = _origUnderwaterShellMat;
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = _origDoubleSidedMat;
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = _origTransparentDepthMat;
    LoadValheimVehicleAssets.VehicleSprites = _origVehicleSprites;
    LoadValheimAssets.woodFloorPiece = _origWoodFloorPiece;
    CachedBoundaryMaterialField.SetValue(null, _origCachedBoundaryMat);
    CubeMaskMaterialField.SetValue(null, _origCubeMaskMat);
    ConvexHullAPI.BubbleMaterial = _origApiBubbleMat!;
    ConvexHullAPI.DebugMaterial = _origApiDebugMat!;
    PhysicsConfig.convexHullDebuggerColor.Value = _origHullDebugColor;
    PhysicsConfig.convexHullDebuggerForceEnabled.Value = _origHullDebugForceEnabled;
    PhysicsConfig.convexHullPreviewOffset.Value = _origHullPreviewOffset;
    PrefabManagerInstanceField.SetValue(null, _origPrefabManagerInstance);
    PieceManagerInstanceField.SetValue(null, _origPieceManagerInstance);
    CreativeModeColliderComponent.IsEditMode = _origCreativeEditMode;
    CreativeModeColliderComponent.IsManualEditMode = _origCreativeManualEditMode;
    PrefabRegistryHelpers.PieceLayer = _origPieceLayer;

    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }

    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity.Dispose();
  }

  private static void ResetAllStaticAndFakeState()
  {
    WaterZoneServiceRegistry.Reset();
    WaterZoneUtils.CharacterExcludedContactPoints.Clear();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    VehicleOnboardController.DelayedExitSubscriptions.Clear();

    var creativeInstances = (List<CreativeModeColliderComponent>)CreativeInstancesField.GetValue(null)!;
    creativeInstances.Clear();
    CreativeModeColliderComponent.IsEditMode = false;
    CreativeModeColliderComponent.IsManualEditMode = false;
    CubeMaskMaterialField.SetValue(null, null);

    ConvexHullAPI.Instances.Clear();
    CachedBoundaryMaterialField.SetValue(null, null);

    LocalPlayerField.SetValue(null, null);
    ZoneSystemInstanceField.SetValue(null, null);
    ZNetView.m_forceDisableInit = false;

    FakeCollisionContacts.Clear();
    IgnoreCollisionCalls.Clear();
    ContactThisColliderByIdx.Clear();
    ContactOtherColliderByIdx.Clear();
    HitTransformByColliderId.Clear();
    RaycastResultsByDirection.Clear();
    DefaultRaycastHits = null;
    AttachedCharacters.Clear();
    SwimmingCharacters.Clear();
    CharacterZdoidMap.Clear();
    _fakeFloatingIsUnderwater = false;
    _floatingIsUnderwaterCalls = 0;

    MaterialColors.Clear();
    MaterialRenderQueues.Clear();
    MaterialInstancing.Clear();
    RendererSharedMaterials.Clear();
    RendererMaterials.Clear();
    RendererPropertyBlocks.Clear();
    BlockFloats.Clear();
    BlockFloatCalls.Clear();
    BlockColors.Clear();
    BlockColorCalls.Clear();
    RendererLightProbe.Clear();
    RendererReceiveShadows.Clear();
    RendererShadowCasting.Clear();
    RendererRayTracing.Clear();
    RendererReflectionProbe.Clear();
    ColliderExcludeLayers.Clear();
    ColliderIncludeLayers.Clear();
    GameObjectLayers.Clear();
    GameObjectTags.Clear();
    ShaderPropIds.Clear();
    _fakeFoundShader = null;
    CreatedEmptyPrefabs.Clear();
    RegisteredCustomPieces.Clear();
    InstantiatedSnapPoints.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleCoreWaterSeamsTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleCoreWaterSeamsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleCoreWaterSeamsTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(IEnumerable<CodeInstruction> _, MethodBase original, ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }

    yield return new CodeInstruction(OpCodes.Ret);
  }

  private void InstallPatches(Harmony harmony)
  {
    void SkipIfFound(Type t, string methodName)
    {
      var m = AccessTools.Method(t, methodName);
      if (m != null) harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleCoreWaterSeamsTests), nameof(SkipPrefix)));
    }

    SkipIfFound(typeof(Character), "Awake");
    SkipIfFound(typeof(Player), "Awake");
    SkipIfFound(typeof(Piece), "Awake");
    SkipIfFound(typeof(ZNetView), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "OnEnable");
    SkipIfFound(typeof(VehiclePiecesController), "OnDisable");
    SkipIfFound(typeof(VehicleOnboardController), "Awake");
    SkipIfFound(typeof(VehicleOnboardController), "OnEnable");
    SkipIfFound(typeof(VehicleOnboardController), "OnDisable");
    SkipIfFound(typeof(VehicleMovementController), "Awake");
    SkipIfFound(typeof(VehicleMovementController), "OnEnable");
    SkipIfFound(typeof(VehicleMovementController), "OnDisable");
    SkipIfFound(typeof(VehicleManager), "Awake");
    SkipIfFound(typeof(VehicleManager), "OnEnable");
    SkipIfFound(typeof(VehicleManager), "OnDisable");
    SkipIfFound(typeof(DelayedSelfDeletingComponent), "Awake");
    SkipIfFound(typeof(VehicleBuildModePreview), "Awake");
    SkipIfFound(typeof(ZoneSystem), "Awake");

    // Collision / physics
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(CollisionContactCountPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)), nameof(CollisionContactsPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.thisCollider)), nameof(ContactThisColliderPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.otherCollider)), nameof(ContactOtherColliderPrefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }), nameof(IgnoreCollisionPrefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc), new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }), nameof(RaycastNonAllocPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.transform)), nameof(RaycastHitTransformPrefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(GetMaskPrefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(NameToLayerPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(ColliderExcludeLayersSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(ColliderIncludeLayersSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(ColliderExcludeLayersGetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(ColliderIncludeLayersGetterPrefix));

    // Character / Floating / ZNetView
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsAttached)), nameof(IsAttachedPrefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsSwimming)), nameof(IsSwimmingPrefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)), nameof(GetZdoidPrefix));
    PatchPrefix(AccessTools.Method(typeof(Floating), nameof(Floating.IsUnderWater), new[] { typeof(Vector3), typeof(WaterVolume).MakeByRefType() }), nameof(FloatingIsUnderWaterPrefix));

    // GameObject layer / tag / Instantiate
    PatchPrefix(AccessTools.PropertySetter(typeof(GameObject), nameof(GameObject.layer)), nameof(GameObjectLayerSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.layer)), nameof(GameObjectLayerGetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(GameObject), nameof(GameObject.tag)), nameof(GameObjectTagSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.tag)), nameof(GameObjectTagGetterPrefix));
    PatchPrefix(AccessTools.Method(typeof(Object), nameof(Object.Instantiate), new[] { typeof(Object), typeof(Transform) }), nameof(InstantiateWithParentPrefix));
    PatchPrefix(AccessTools.Method(typeof(Object), "Internal_CloneSingleWithParent", new[] { typeof(Object), typeof(Transform), typeof(bool) }), nameof(InternalCloneSingleWithParentPrefix));

    // Shader / Material / MaterialPropertyBlock / Renderer / MeshRenderer
    PatchPrefix(AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }), nameof(ShaderFindPrefix));
    PatchPrefix(AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }), nameof(ShaderPropertyToIdPrefix));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithShader"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithMaterial"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(MaterialColorGetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(MaterialColorSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(MaterialRenderQueueGetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(MaterialRenderQueueSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.enableInstancing)), nameof(MaterialEnableInstancingSetterPrefix));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), "CreateImpl"), nameof(CreateImplReturnIntPtrPrefix));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), "DestroyImpl"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(BlockSetFloatPrefix));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(BlockSetColorPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(RendererSharedMaterialGetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(RendererSharedMaterialSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererMaterialGetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererMaterialSetterPrefix));
    PatchPrefix(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(RendererSetPropertyBlockPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(MeshRendererLightProbeSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(MeshRendererReceiveShadowsSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(MeshRendererShadowCastingSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.rayTracingMode)), nameof(MeshRendererRayTracingSetterPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(MeshRendererReflectionProbeSetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(MeshRendererLightProbeGetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(MeshRendererReceiveShadowsGetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(MeshRendererShadowCastingGetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.rayTracingMode)), nameof(MeshRendererRayTracingGetterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(MeshRendererReflectionProbeGetterPrefix));

    // Jotunn / PrefabRegistryController / SpriteAtlas for CustomMeshPrefabs
    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(ReturnNullPrefix));
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(SkipPrefix));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(SkipPrefix));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(SkipPrefix));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(SkipPrefix));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(SkipPrefix));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(PrefabManagerInstancePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }), nameof(CreateEmptyPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string) }), nameof(CreateEmptyPrefabSingleArgPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(AddCustomPiecePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName), new[] { typeof(string) }), nameof(SetCategoryNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.CreatePreviewConvexHullMeshes)), nameof(SkipPrefix));
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnNullPrefix(ref object? __result) { __result = null; return false; }
  private static bool CreateImplReturnIntPtrPrefix(ref IntPtr __result) { __result = new IntPtr(1); return false; }
  private static bool PrefabManagerInstancePrefix(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceTableNamePrefix(ref string __result) { __result = "ValheimVehicles_Hammer"; return false; }
  private static bool SetCategoryNamePrefix(string val, ref string __result) { __result = val; return false; }

  private static bool AddCustomPiecePrefix(CustomPiece customPiece, ref bool __result)
  {
    RegisteredCustomPieces.Add(customPiece);
    __result = true;
    return false;
  }

  private static bool CreateEmptyPrefabPrefix(string name, bool addZNetView, ref GameObject __result)
  {
    __result = CreateEmptyPrefabGameObject(name, addZNetView);
    return false;
  }

  private static bool CreateEmptyPrefabSingleArgPrefix(string name, ref GameObject __result)
  {
    __result = CreateEmptyPrefabGameObject(name, true);
    return false;
  }

  private static GameObject CreateEmptyPrefabGameObject(string name, bool addZNetView)
  {
    var go = new GameObject(name);
    go.AddComponent<MeshRenderer>();
    go.AddComponent<BoxCollider>();
    if (addZNetView)
    {
      go.AddComponent<ZNetView>();
    }
    CreatedEmptyPrefabs.Add(go);
    return go;
  }

  private static bool InstantiateWithParentPrefix(Object original, Transform parent, ref Object __result)
  {
    if (original is GameObject src)
    {
      var copy = new GameObject(src.name);
      if (GameObjectTags.TryGetValue(src, out var tag))
      {
        GameObjectTags[copy] = tag;
      }
      copy.transform.SetParent(parent);
      InstantiatedSnapPoints.Add(copy);
      __result = copy;
      return false;
    }

    __result = original;
    return false;
  }

  private static bool InternalCloneSingleWithParentPrefix(Object data, Transform parent, bool worldPositionStays, ref Object __result)
  {
    return InstantiateWithParentPrefix(data, parent, ref __result);
  }

  private static bool CollisionContactCountPrefix(Collision __instance, ref int __result)
  {
    __result = FakeCollisionContacts.TryGetValue(__instance, out var contacts) ? contacts.Length : 0;
    return false;
  }

  private static bool CollisionContactsPrefix(Collision __instance, ref ContactPoint[] __result)
  {
    __result = FakeCollisionContacts.TryGetValue(__instance, out var contacts) ? contacts : Array.Empty<ContactPoint>();
    return false;
  }

  private static int GetContactId(ref ContactPoint cp, string fieldName)
  {
    var field = typeof(ContactPoint).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
    return field != null ? (int)field.GetValue(cp)! : 0;
  }

  private static bool ContactThisColliderPrefix(ref ContactPoint __instance, ref Collider? __result)
  {
    ContactThisColliderByIdx.TryGetValue(GetContactId(ref __instance, "m_ThisColliderInstanceID"), out __result);
    return false;
  }

  private static bool ContactOtherColliderPrefix(ref ContactPoint __instance, ref Collider? __result)
  {
    ContactOtherColliderByIdx.TryGetValue(GetContactId(ref __instance, "m_OtherColliderInstanceID"), out __result);
    return false;
  }

  private static bool IgnoreCollisionPrefix(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool RaycastNonAllocPrefix(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, ref int __result)
  {
    RaycastHit[]? hits = null;
    foreach (var kvp in RaycastResultsByDirection)
    {
      if (Vector3.Dot(kvp.Key.normalized, direction.normalized) > 0.99f)
      {
        hits = kvp.Value;
        break;
      }
    }

    hits ??= DefaultRaycastHits;
    if (hits == null || hits.Length == 0)
    {
      __result = 0;
      return false;
    }

    var count = Math.Min(hits.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = hits[i];
    }
    __result = count;
    return false;
  }

  private static bool RaycastHitTransformPrefix(ref RaycastHit __instance, ref Transform? __result)
  {
    var id = (int)typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(__instance)!;
    HitTransformByColliderId.TryGetValue(id, out __result);
    return false;
  }

  private static bool GetMaskPrefix(string[] layerNames, ref int __result)
  {
    var mask = 0;
    if (layerNames != null)
    {
      foreach (var name in layerNames)
      {
        mask |= 1 << GetFakeLayer(name);
      }
    }
    __result = mask;
    return false;
  }

  private static bool NameToLayerPrefix(string layerName, ref int __result)
  {
    __result = GetFakeLayer(layerName);
    return false;
  }

  private static int GetFakeLayer(string? layerName) => layerName switch
  {
    "piece" => 10,
    "piece_nonsolid" => 16,
    _ => 0
  };

  private static bool ColliderExcludeLayersSetterPrefix(Collider __instance, LayerMask value) { ColliderExcludeLayers[__instance] = value; return false; }
  private static bool ColliderExcludeLayersGetterPrefix(Collider __instance, ref LayerMask __result) { __result = ColliderExcludeLayers.TryGetValue(__instance, out var m) ? m : default; return false; }
  private static bool ColliderIncludeLayersSetterPrefix(Collider __instance, LayerMask value) { ColliderIncludeLayers[__instance] = value; return false; }
  private static bool ColliderIncludeLayersGetterPrefix(Collider __instance, ref LayerMask __result) { __result = ColliderIncludeLayers.TryGetValue(__instance, out var m) ? m : default; return false; }

  private static bool IsAttachedPrefix(Character __instance, ref bool __result) { __result = AttachedCharacters.Contains(__instance); return false; }
  private static bool IsSwimmingPrefix(Character __instance, ref bool __result) { __result = SwimmingCharacters.Contains(__instance); return false; }
  private static bool GetZdoidPrefix(Character __instance, ref ZDOID __result) { __result = CharacterZdoidMap.TryGetValue(__instance, out var id) ? id : ZDOID.None; return false; }
  private static bool FloatingIsUnderWaterPrefix(ref bool __result) { _floatingIsUnderwaterCalls++; __result = _fakeFloatingIsUnderwater; return false; }

  private static bool GameObjectLayerSetterPrefix(GameObject __instance, int value) { GameObjectLayers[__instance] = value; return false; }
  private static bool GameObjectLayerGetterPrefix(GameObject __instance, ref int __result) { __result = GameObjectLayers.TryGetValue(__instance, out var l) ? l : 0; return false; }
  private static bool GameObjectTagSetterPrefix(GameObject __instance, string value) { GameObjectTags[__instance] = value; return false; }
  private static bool GameObjectTagGetterPrefix(GameObject __instance, ref string __result) { __result = GameObjectTags.TryGetValue(__instance, out var t) ? t : "Untagged"; return false; }

  private static bool ShaderFindPrefix(string name, ref Shader? __result) { __result = _fakeFoundShader; return false; }
  private static bool ShaderPropertyToIdPrefix(string name, ref int __result)
  {
    if (!ShaderPropIds.TryGetValue(name, out var id))
    {
      id = ShaderPropIds.Count + 1;
      ShaderPropIds[name] = id;
    }
    __result = id;
    return false;
  }

  private static bool MaterialColorGetterPrefix(Material __instance, ref Color __result) { __result = MaterialColors.TryGetValue(__instance, out var c) ? c : Color.clear; return false; }
  private static bool MaterialColorSetterPrefix(Material __instance, Color value) { MaterialColors[__instance] = value; return false; }
  private static bool MaterialRenderQueueGetterPrefix(Material __instance, ref int __result) { __result = MaterialRenderQueues.TryGetValue(__instance, out var q) ? q : 2000; return false; }
  private static bool MaterialRenderQueueSetterPrefix(Material __instance, int value) { MaterialRenderQueues[__instance] = value; return false; }
  private static bool MaterialEnableInstancingSetterPrefix(Material __instance, bool value) { MaterialInstancing[__instance] = value; return false; }

  private static bool BlockSetFloatPrefix(MaterialPropertyBlock __instance, int nameID, float value)
  {
    if (!BlockFloats.TryGetValue(__instance, out var dict))
    {
      dict = new Dictionary<int, float>();
      BlockFloats[__instance] = dict;
    }
    dict[nameID] = value;

    if (!BlockFloatCalls.TryGetValue(__instance, out var calls))
    {
      calls = new List<(int Id, float Value)>();
      BlockFloatCalls[__instance] = calls;
    }
    calls.Add((nameID, value));
    return false;
  }

  private static bool BlockSetColorPrefix(MaterialPropertyBlock __instance, int nameID, Color value)
  {
    if (!BlockColors.TryGetValue(__instance, out var dict))
    {
      dict = new Dictionary<int, Color>();
      BlockColors[__instance] = dict;
    }
    dict[nameID] = value;

    if (!BlockColorCalls.TryGetValue(__instance, out var calls))
    {
      calls = new List<(int Id, Color Value)>();
      BlockColorCalls[__instance] = calls;
    }
    calls.Add((nameID, value));
    return false;
  }

  private static bool RendererSharedMaterialGetterPrefix(Renderer __instance, ref Material? __result) { RendererSharedMaterials.TryGetValue(__instance, out __result); return false; }
  private static bool RendererSharedMaterialSetterPrefix(Renderer __instance, Material? value) { RendererSharedMaterials[__instance] = value; return false; }
  private static bool RendererMaterialGetterPrefix(Renderer __instance, ref Material __result)
  {
    if (!RendererMaterials.TryGetValue(__instance, out var mat))
    {
      mat = CreateFakeMaterial(Color.white, 2000);
      RendererMaterials[__instance] = mat;
    }
    __result = mat;
    return false;
  }
  private static bool RendererMaterialSetterPrefix(Renderer __instance, Material value) { RendererMaterials[__instance] = value; return false; }
  private static bool RendererSetPropertyBlockPrefix(Renderer __instance, MaterialPropertyBlock? properties) { RendererPropertyBlocks[__instance] = properties; return false; }

  private static bool MeshRendererLightProbeSetterPrefix(MeshRenderer __instance, LightProbeUsage value) { RendererLightProbe[__instance] = value; return false; }
  private static bool MeshRendererReceiveShadowsSetterPrefix(MeshRenderer __instance, bool value) { RendererReceiveShadows[__instance] = value; return false; }
  private static bool MeshRendererShadowCastingSetterPrefix(MeshRenderer __instance, ShadowCastingMode value) { RendererShadowCasting[__instance] = value; return false; }
  private static bool MeshRendererRayTracingSetterPrefix(MeshRenderer __instance, RayTracingMode value) { RendererRayTracing[__instance] = value; return false; }
  private static bool MeshRendererReflectionProbeSetterPrefix(MeshRenderer __instance, ReflectionProbeUsage value) { RendererReflectionProbe[__instance] = value; return false; }
  private static bool MeshRendererLightProbeGetterPrefix(MeshRenderer __instance, ref LightProbeUsage __result) { __result = RendererLightProbe.TryGetValue(__instance, out var v) ? v : LightProbeUsage.BlendProbes; return false; }
  private static bool MeshRendererReceiveShadowsGetterPrefix(MeshRenderer __instance, ref bool __result) { __result = RendererReceiveShadows.TryGetValue(__instance, out var v) ? v : true; return false; }
  private static bool MeshRendererShadowCastingGetterPrefix(MeshRenderer __instance, ref ShadowCastingMode __result) { __result = RendererShadowCasting.TryGetValue(__instance, out var v) ? v : ShadowCastingMode.On; return false; }
  private static bool MeshRendererRayTracingGetterPrefix(MeshRenderer __instance, ref RayTracingMode __result) { __result = RendererRayTracing.TryGetValue(__instance, out var v) ? v : RayTracingMode.DynamicGeometry; return false; }
  private static bool MeshRendererReflectionProbeGetterPrefix(MeshRenderer __instance, ref ReflectionProbeUsage __result) { __result = RendererReflectionProbe.TryGetValue(__instance, out var v) ? v : ReflectionProbeUsage.BlendProbes; return false; }

  private static Material CreateFakeMaterial(Color color, int renderQueue)
  {
    var mat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    MaterialColors[mat] = color;
    MaterialRenderQueues[mat] = renderQueue;
    return mat;
  }

  private static ContactPoint MakeContactPoint(int thisId, Collider? thisCol, int otherId, Collider? otherCol)
  {
    object boxed = default(ContactPoint);
    typeof(ContactPoint).GetField("m_ThisColliderInstanceID", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, thisId);
    typeof(ContactPoint).GetField("m_OtherColliderInstanceID", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, otherId);
    if (thisCol != null) ContactThisColliderByIdx[thisId] = thisCol;
    if (otherCol != null) ContactOtherColliderByIdx[otherId] = otherCol;
    return (ContactPoint)boxed;
  }

  private static Collision CreateCollision(params ContactPoint[] contacts)
  {
    var collision = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    FakeCollisionContacts[collision] = contacts;
    return collision;
  }

  private static RaycastHit MakeRaycastHit(int colliderId, Transform targetTransform)
  {
    object boxed = default(RaycastHit);
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, colliderId);
    HitTransformByColliderId[colliderId] = targetTransform;
    return (RaycastHit)boxed;
  }

  private static Character CreateCharacter(string name, ZDOID zdoid, bool isPlayer = false)
  {
    var go = new GameObject(name);
    Character c = isPlayer ? go.AddComponent<Player>() : go.AddComponent<Character>();
    CharacterZdoidMap[c] = zdoid;
    return c;
  }

  private static (GameObject Root, VehiclePiecesController Pieces, VehicleOnboardController Onboard, BoxCollider Collider) CreateVehicleHierarchy()
  {
    var root = new GameObject($"{PrefabNames.VehiclePiecesContainer}_Test");
    var pieces = root.AddComponent<VehiclePiecesController>();
    var onboardGo = new GameObject("OnboardTrigger");
    onboardGo.transform.SetParent(root.transform);
    var box = onboardGo.AddComponent<BoxCollider>();
    var onboard = onboardGo.AddComponent<VehicleOnboardController>();
    onboard.OnboardCollider = box;
    onboard.PiecesController = pieces;
    pieces.OnboardController = onboard;
    return (root, pieces, onboard, box);
  }

  // =========================================================================
  // 1. WaterZoneUtils
  // =========================================================================

  [Test]
  public void WaterZoneUtils_IgnoreAndRestoreCollisions_CoversAllBranches()
  {
    var (root, _, _, vehicleCol) = CreateVehicleHierarchy();
    var charGo = new GameObject("Hero");
    var character = charGo.AddComponent<Player>();
    var charCol = charGo.AddComponent<BoxCollider>();
    var cp1 = MakeContactPoint(1, charCol, 2, vehicleCol);
    var cp2 = MakeContactPoint(3, charCol, 4, vehicleCol);

    // No contacts
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision());
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Not attached
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Attached but root is not VehiclePiecesContainer
    AttachedCharacters.Add(character);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Attached and under VehiclePiecesContainer -> first and second contact
    charGo.transform.SetParent(root.transform);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp2));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints[character], Has.Count.EqualTo(2));
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(2));
    Assert.That(IgnoreCollisionCalls[0], Is.EqualTo((charCol, vehicleCol, true)));

    // Restore skips null colliders and restores valid ones
    WaterZoneUtils.CharacterExcludedContactPoints[character].Add(MakeContactPoint(5, null, 6, vehicleCol));
    WaterZoneUtils.CharacterExcludedContactPoints[character].Add(MakeContactPoint(7, charCol, 8, null));
    IgnoreCollisionCalls.Clear();

    WaterZoneUtils.RestoreColliderCollisionsAfterDetach(character);
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints.ContainsKey(character), Is.False);
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(2));
    Assert.That(IgnoreCollisionCalls[0].Ignore, Is.False);
    Assert.That(IgnoreCollisionCalls[1].Ignore, Is.False);

    // Restore when list itself is null removes key safely
    WaterZoneUtils.CharacterExcludedContactPoints[character] = null!;
    WaterZoneUtils.RestoreColliderCollisionsAfterDetach(character);
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints.ContainsKey(character), Is.False);

    // Restore when absent is a no-op
    WaterZoneUtils.RestoreColliderCollisionsAfterDetach(character);
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(2));
  }

  [Test]
  public void WaterZoneUtils_IsAllowedUnderwater_DelegatesToServiceRegistry()
  {
    var character = CreateCharacter("Hero", new ZDOID(1, 1), isPlayer: true);

    Assert.That(WaterZoneUtils.IsAllowedUnderwater(null!), Is.False);
    Assert.That(WaterZoneUtils.IsAllowedUnderwater(character), Is.False); // default NoOpWaterZoneService

    var svc = Substitute.For<IWaterZoneService>();
    svc.IsAllowedUnderwater(character).Returns(true);
    WaterZoneServiceRegistry.Register(svc);

    Assert.That(WaterZoneUtils.IsAllowedUnderwater(character), Is.True);
    svc.Received(1).IsAllowedUnderwater(character);

    svc.IsAllowedUnderwater(character).Returns(false);
    Assert.That(WaterZoneUtils.IsAllowedUnderwater(character), Is.False);
  }

  [Test]
  public void WaterZoneUtils_IsOnboard_HandlesNullDisallowedAndAllowedAutoAdd()
  {
    Assert.That(WaterZoneUtils.IsOnboard(null!, out var nullData), Is.False);
    Assert.That(nullData, Is.Null);

    var (root, _, onboard, _) = CreateVehicleHierarchy();
    var nonVehicleGo = new GameObject("Rock");
    var hitNonVehicle = MakeRaycastHit(10, nonVehicleGo.transform);
    var hitVehicle = MakeRaycastHit(11, root.transform);

    // Disallowed underwater -> falls back to IsInVehicleShipBounds
    var deer = CreateCharacter("Deer", new ZDOID(2, 1));
    Assert.That(WaterZoneUtils.IsOnboard(deer), Is.False);
    deer.transform.SetParent(root.transform);
    Assert.That(WaterZoneUtils.IsOnboard(deer), Is.True);

    // Allowed underwater via service
    var svc = Substitute.For<IWaterZoneService>();
    svc.IsAllowedUnderwater(Arg.Any<object?>()).Returns(true);
    WaterZoneServiceRegistry.Register(svc);

    // Player standing on vehicle, not yet onboard -> auto-adds player and character
    var player = (Player)CreateCharacter("Player(Clone)", new ZDOID(2, 2), isPlayer: true);
    DefaultRaycastHits = new[] { hitNonVehicle, hitVehicle };
    Assert.That(WaterZoneUtils.IsOnboard(player, out var dataBefore), Is.True);
    Assert.That(dataBefore, Is.Null);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(player), Is.True);
    Assert.That(onboard.m_localPlayers.Contains(player), Is.True);

    // Already onboard -> returns standing state and outputs existing data
    Assert.That(WaterZoneUtils.IsOnboard(player, out var dataAfter), Is.True);
    Assert.That(dataAfter, Is.Not.Null);

    // Non-player character allowed underwater standing on vehicle -> adds character only
    var ally = CreateCharacter("Wolf", new ZDOID(2, 3));
    Assert.That(WaterZoneUtils.IsOnboard(ally), Is.True);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(ally), Is.True);

    // Not standing on vehicle -> false
    DefaultRaycastHits = new[] { hitNonVehicle };
    Assert.That(WaterZoneUtils.IsOnboard(player, out var stillData), Is.False);
    Assert.That(stillData, Is.Not.Null);

    // Standing on vehicle with null OnboardController does not throw
    var rootNoOnboard = new GameObject($"{PrefabNames.VehiclePiecesContainer}_NoOnboard");
    rootNoOnboard.AddComponent<VehiclePiecesController>();
    var newPlayer = CreateCharacter("Player2", new ZDOID(2, 4), isPlayer: true);
    DefaultRaycastHits = new[] { MakeRaycastHit(12, rootNoOnboard.transform) };
    Assert.That(WaterZoneUtils.IsOnboard(newPlayer), Is.True);
  }

  [Test]
  public void WaterZoneUtils_HullDirectionAndLocalPlayerHelpers_CoverAllBranches()
  {
    var (root, pieces, _, _) = CreateVehicleHierarchy();
    var rock = new GameObject("Rock");
    var hitVehicle = MakeRaycastHit(20, root.transform);
    var hitRock = MakeRaycastHit(21, rock.transform);

    var p1 = CreateCharacter("P1", new ZDOID(3, 1), isPlayer: true);
    var p2 = CreateCharacter("P2", new ZDOID(3, 2), isPlayer: true);

    // Local player checks
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p1), Is.False);
    LocalPlayerField.SetValue(null, p1);
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p1), Is.True);
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p2), Is.False);

    // Direction raycasts
    Assert.That(WaterZoneUtils.HasShipInDirection(Vector3.zero, Vector3.down, out var noneCtrl), Is.False);
    Assert.That(noneCtrl, Is.Null);

    DefaultRaycastHits = new[] { hitRock };
    Assert.That(WaterZoneUtils.HasShipInDirection(Vector3.zero, Vector3.down, out var rockCtrl), Is.False);
    Assert.That(rockCtrl, Is.Null);

    DefaultRaycastHits = new[] { hitRock, hitVehicle };
    Assert.That(WaterZoneUtils.HasShipUnderneath(p1, out var foundCtrl), Is.True);
    Assert.That(foundCtrl, Is.SameAs(pieces));
    Assert.That(WaterZoneUtils.HasShipUnderneath(p1), Is.True);
    Assert.That(WaterZoneUtils.HasShipToLeft(p1), Is.True);
    Assert.That(WaterZoneUtils.HasShipToRight(p1), Is.True);
    Assert.That(WaterZoneUtils.IsWithinHull(p1), Is.True);

    DefaultRaycastHits = null;
    RaycastResultsByDirection[Vector3.down] = new[] { hitVehicle };
    RaycastResultsByDirection[Vector3.left] = new[] { hitVehicle };
    RaycastResultsByDirection[Vector3.right] = Array.Empty<RaycastHit>();
    Assert.That(WaterZoneUtils.IsWithinHull(p1), Is.False);

    RaycastResultsByDirection[Vector3.left] = Array.Empty<RaycastHit>();
    RaycastResultsByDirection[Vector3.right] = new[] { hitVehicle };
    Assert.That(WaterZoneUtils.IsWithinHull(p1), Is.False);

    RaycastResultsByDirection[Vector3.down] = Array.Empty<RaycastHit>();
    RaycastResultsByDirection[Vector3.left] = new[] { hitVehicle };
    Assert.That(WaterZoneUtils.IsWithinHull(p1), Is.False);
  }

  // =========================================================================
  // 2. CustomMeshPrefabs
  // =========================================================================

  [Test]
  public void CustomMeshPrefabs_OnRegister_RegistersAllNonWaterUtilityPrefabs()
  {
    var registry = new CustomMeshPrefabs();
    registry.OnRegister();

    Assert.That(CreatedEmptyPrefabs, Has.Count.EqualTo(8));
    Assert.That(RegisteredCustomPieces, Has.Count.EqualTo(8));

    var names = new HashSet<string>(StringComparer.Ordinal);
    foreach (var go in CreatedEmptyPrefabs)
    {
      names.Add(go.name);
      var mr = go.GetComponent<MeshRenderer>();
      Assert.That(mr != null, Is.True);
      Assert.That(mr!.lightProbeUsage, Is.EqualTo(LightProbeUsage.Off));
      Assert.That(mr.receiveShadows, Is.False);
      Assert.That(mr.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
      Assert.That(mr.rayTracingMode, Is.EqualTo(RayTracingMode.Off));
      Assert.That(mr.reflectionProbeUsage, Is.EqualTo(ReflectionProbeUsage.Off));
    }

    Assert.That(names, Does.Contain(PrefabNames.CustomWaterFloatation));
    Assert.That(names, Does.Contain(PrefabNames.BuildModeToggle));
    Assert.That(names, Does.Contain(PrefabNames.GetShipChunkBoundaryName(2)));
    Assert.That(names, Does.Contain(PrefabNames.GetShipChunkBoundaryName(4)));
    Assert.That(names, Does.Contain(PrefabNames.GetShipChunkBoundaryName(8)));
    Assert.That(names, Does.Contain(PrefabNames.GetShipChunkBoundaryName(16)));
    Assert.That(names, Does.Contain(PrefabNames.ShipChunkBoundaryEraser));
    Assert.That(names, Does.Contain(PrefabNames.ShipSailEraser));

    // Verify BuildModeToggle specific components and snappoints
    var modeToggle = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.BuildModeToggle)!;
    Assert.That(modeToggle.GetComponent<DelayedSelfDeletingComponent>() != null, Is.True);
    Assert.That(modeToggle.GetComponent<VehicleBuildModePreview>() != null, Is.True);
    Assert.That(modeToggle.GetComponent<ZNetView>() != null, Is.True);
    Assert.That(modeToggle.transform.localScale, Is.EqualTo(new Vector3(0.1f, 0.1f, 0.1f)));
    Assert.That(modeToggle.layer, Is.EqualTo(16));
    Assert.That(InstantiatedSnapPoints, Has.Count.EqualTo(3));

    // Verify CustomWaterFloatation
    var floatation = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.CustomWaterFloatation)!;
    Assert.That(floatation.GetComponent<DelayedSelfDeletingComponent>() != null, Is.True);
    Assert.That(floatation.GetComponent<ZNetView>() != null, Is.True);
    Assert.That(floatation.transform.localScale, Is.EqualTo(new Vector3(0.4f, 0.1f, 0.4f)));

    // Verify boundary scales and cached material reuse
    var b2 = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.GetShipChunkBoundaryName(2))!;
    var b16 = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.GetShipChunkBoundaryName(16))!;
    Assert.That(b2.transform.localScale, Is.EqualTo(Vector3.one * 2f));
    Assert.That(b16.transform.localScale, Is.EqualTo(Vector3.one * 16f));
    Assert.That(b2.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(b16.GetComponent<MeshRenderer>().sharedMaterial));
    Assert.That(b2.GetComponent<MeshRenderer>().material.renderQueue, Is.EqualTo(3000));
    Assert.That(b2.GetComponent<MeshRenderer>().material.color, Is.EqualTo(CustomMeshPrefabs.CachedBoundaryAdderColor));

    var eraser = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.ShipChunkBoundaryEraser)!;
    Assert.That(eraser.transform.localScale, Is.EqualTo(Vector3.one * 4f));
    Assert.That(eraser.GetComponent<MeshRenderer>().material.color, Is.EqualTo(CustomMeshPrefabs.CachedBoundaryEraserColor));

    var sailEraser = CreatedEmptyPrefabs.Find(g => g.name == PrefabNames.ShipSailEraser)!;
    Assert.That(sailEraser.transform.localScale, Is.EqualTo(Vector3.one * 4f));
    Assert.That(sailEraser.GetComponent<MeshRenderer>().material.color, Is.EqualTo(CustomMeshPrefabs.CachedBoundaryEraserColor));
  }

  [Test]
  public void CustomMeshPrefabs_ChunkPrefabSharedSetup_CoversSelfDeleteAndColorEqualityBranches()
  {
    var go1 = new GameObject("Boundary1");
    go1.AddComponent<MeshRenderer>();
    go1.AddComponent<BoxCollider>();
    var piece1 = go1.AddComponent<Piece>();

    // First call creates cachedBoundaryMaterial, adds DelayedSelfDeletingComponent, updates color
    CustomMeshPrefabs.ChunkPrefabSharedSetup(go1, piece1, new Vector3(2f, 2f, 2f), Color.red, addDefaultSelfDelete: true);
    Assert.That(go1.GetComponent<DelayedSelfDeletingComponent>() != null, Is.True);
    Assert.That(go1.GetComponent<ZNetView>() != null, Is.True);
    Assert.That(piece1.m_extraPlacementDistance, Is.EqualTo(10f));
    Assert.That(piece1.m_canRotate, Is.True);
    Assert.That(piece1.m_allowRotatedOverlap, Is.True);
    Assert.That(piece1.m_noClipping, Is.False);
    Assert.That(go1.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
    Assert.That(go1.GetComponent<MeshRenderer>().material.color, Is.EqualTo(Color.red));
    Assert.That(go1.GetComponent<MeshRenderer>().material.renderQueue, Is.EqualTo(3000));
    Assert.That(go1.GetComponent<BoxCollider>().includeLayers.value, Is.EqualTo(1 << 16));
    Assert.That(go1.transform.childCount, Is.GreaterThan(0));

    // Second call with addDefaultSelfDelete=false and matching color skips both
    var go2 = new GameObject("Boundary2");
    var mr2 = go2.AddComponent<MeshRenderer>();
    var mat2 = CreateFakeMaterial(Color.green, 2000);
    RendererMaterials[mr2] = mat2;
    go2.AddComponent<BoxCollider>();
    var piece2 = go2.AddComponent<Piece>();

    CustomMeshPrefabs.ChunkPrefabSharedSetup(go2, piece2, Vector3.one * 3f, Color.green, addDefaultSelfDelete: false);
    Assert.That(go2.GetComponent<DelayedSelfDeletingComponent>() == null, Is.True);
    Assert.That(mr2.material.color, Is.EqualTo(Color.green));
    Assert.That(mr2.material.renderQueue, Is.EqualTo(3000));
    Assert.That(mr2.sharedMaterial, Is.SameAs(go1.GetComponent<MeshRenderer>().sharedMaterial));
  }

  // =========================================================================
  // 3. ConvexHullComponent
  // =========================================================================

  [Test]
  public void ConvexHullComponent_Awake_ResolvesBubbleMaterialAcrossAllBranches()
  {
    // Branch 1: UnderwaterShellMaterial already loaded
    var existingShell = CreateFakeMaterial(Color.cyan, 3001);
    LoadValheimVehicleAssets.UnderwaterShellMaterial = existingShell;
    var go1 = new GameObject("Hull1");
    var hull1 = go1.AddComponent<ConvexHullComponent>();
    hull1.Awake();
    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(existingShell));
    Assert.That(hull1.IsAllowedAsHullOverride, Is.Not.Null);
    Assert.That(hull1.IsAllowedForConvexHullFn(PrefabNames.HullWall), Is.True);
    Assert.That(hull1.IsAllowedForConvexHullFn("wood_floor"), Is.False);

    // Branch 2: UnderwaterShellMaterial is null, Shader.Find returns shader
    LoadValheimVehicleAssets.UnderwaterShellMaterial = null;
    ConvexHullAPI.BubbleMaterial = null!;
    _fakeFoundShader = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    var go2 = new GameObject("Hull2");
    var hull2 = go2.AddComponent<ConvexHullComponent>();
    hull2.Awake();
    Assert.That(LoadValheimVehicleAssets.UnderwaterShellMaterial != null, Is.True);
    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(LoadValheimVehicleAssets.UnderwaterShellMaterial));
    Assert.That(MaterialInstancing[LoadValheimVehicleAssets.UnderwaterShellMaterial!], Is.True);

    // Branch 3: UnderwaterShellMaterial is null, Shader.Find returns null -> fallback DoubleSidedTransparentMat
    LoadValheimVehicleAssets.UnderwaterShellMaterial = null;
    ConvexHullAPI.BubbleMaterial = null!;
    _fakeFoundShader = null;
    var go3 = new GameObject("Hull3");
    var hull3 = go3.AddComponent<ConvexHullComponent>();
    hull3.Awake();
    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(LoadValheimVehicleAssets.DoubleSidedTransparentMat));
  }

  [Test]
  public void ConvexHullComponent_FixedUpdate_AppliesShellSettingsAndHandlesNullsAndZoneSystem()
  {
    var go = new GameObject("Hull");
    var hull = go.AddComponent<ConvexHullComponent>();
    hull.Awake();

    // Early return: MovementController is null
    hull.FixedUpdate();
    Assert.That(RendererPropertyBlocks, Is.Empty);

    var moveGo = new GameObject("Movement");
    var move = moveGo.AddComponent<VehicleMovementController>();
    CurrentShipFloatationField.SetValue(move, new ShipFloatation { LowestWaterHeight = 14f });
    hull.MovementController = move;

    // Early return: empty renderer list
    hull.FixedUpdate();
    Assert.That(RendererPropertyBlocks, Is.Empty);

    // Setup renderers: null entry, matching queue, mismatched queue, null sharedMaterial
    var mrMismatchGo = new GameObject("MR_Mismatch");
    var mrMismatch = mrMismatchGo.AddComponent<MeshRenderer>();
    var matMismatch = CreateFakeMaterial(Color.white, 2900);
    RendererSharedMaterials[mrMismatch] = matMismatch;

    var mrMatchGo = new GameObject("MR_Match");
    var mrMatch = mrMatchGo.AddComponent<MeshRenderer>();
    var matMatch = CreateFakeMaterial(Color.white, 3005);
    RendererSharedMaterials[mrMatch] = matMatch;

    var mrNoMatGo = new GameObject("MR_NoMat");
    var mrNoMat = mrNoMatGo.AddComponent<MeshRenderer>();
    RendererSharedMaterials[mrNoMat] = null;

    hull.convexHullPreviewMeshRendererItems.Add(null!);
    hull.convexHullPreviewMeshRendererItems.Add(mrMismatch);
    hull.convexHullPreviewMeshRendererItems.Add(mrMatch);
    hull.convexHullPreviewMeshRendererItems.Add(mrNoMat);

    var svc = Substitute.For<IWaterZoneService>();
    svc.GetUnderwaterShellSettings().Returns(new UnderwaterShellSettings(
      density: 0.12f,
      deepStartDistance: 25f,
      distortion: 0.004f,
      blur: 2.2f,
      motionSpeed: 0.8f,
      renderQueue: 3005,
      hasShallowColor: false,
      shallowColor: Color.red,
      hasDeepColor: false,
      deepColor: Color.green,
      hasFresnelColor: false,
      fresnelColor: Color.blue));
    WaterZoneServiceRegistry.Register(svc);

    // ZoneSystem.instance == null -> waterLevel uses LowestWaterHeight (14)
    ZoneSystemInstanceField.SetValue(null, null);
    hull.FixedUpdate();

    Assert.That(matMismatch.renderQueue, Is.EqualTo(3005));
    Assert.That(matMatch.renderQueue, Is.EqualTo(3005));
    Assert.That(RendererPropertyBlocks[mrMismatch], Is.Not.Null);
    Assert.That(RendererPropertyBlocks[mrMatch], Is.SameAs(RendererPropertyBlocks[mrMismatch]));
    Assert.That(RendererPropertyBlocks[mrNoMat], Is.SameAs(RendererPropertyBlocks[mrMismatch]));

    var block = RendererPropertyBlocks[mrMismatch]!;
    var waterLevelId = (int)AccessTools.Field(typeof(ConvexHullComponent), "WaterLevelPropId")!.GetValue(null)!;
    var densityId = (int)AccessTools.Field(typeof(ConvexHullComponent), "DensityPropId")!.GetValue(null)!;
    var deepDistId = (int)AccessTools.Field(typeof(ConvexHullComponent), "DeepStartDistancePropId")!.GetValue(null)!;
    var distortionId = (int)AccessTools.Field(typeof(ConvexHullComponent), "DistortionPropId")!.GetValue(null)!;
    var blurId = (int)AccessTools.Field(typeof(ConvexHullComponent), "BlurStrengthPropId")!.GetValue(null)!;
    var rippleId = (int)AccessTools.Field(typeof(ConvexHullComponent), "RippleSpeedPropId")!.GetValue(null)!;
    var selfDryId = (int)AccessTools.Field(typeof(ConvexHullComponent), "SelfDryZoneIndexPropId")!.GetValue(null)!;
    var shallowId = (int)AccessTools.Field(typeof(ConvexHullComponent), "ShallowColorPropId")!.GetValue(null)!;
    var deepId = (int)AccessTools.Field(typeof(ConvexHullComponent), "DeepColorPropId")!.GetValue(null)!;
    var fresnelId = (int)AccessTools.Field(typeof(ConvexHullComponent), "FresnelColorPropId")!.GetValue(null)!;

    var calls = BlockFloatCalls[block];
    Assert.That(calls, Does.Contain((ConvexHullAPI.MaxHeightShaderId, 14f - ConvexHullComponent.WaterOffset)));
    Assert.That(calls, Does.Contain((waterLevelId, 14f)));
    Assert.That(calls, Does.Contain((densityId, 0.12f)));
    Assert.That(calls, Does.Contain((deepDistId, 25f)));
    Assert.That(calls, Does.Contain((distortionId, 0.004f)));
    Assert.That(calls, Does.Contain((blurId, 2.2f)));
    Assert.That(calls, Does.Contain((rippleId, 0.8f)));
    Assert.That(calls, Does.Contain((selfDryId, -1f)));
    Assert.That(BlockColors.ContainsKey(block), Is.False);

    // ZoneSystem.instance != null and all 3 colors enabled
    var zoneGo = new GameObject("ZoneSystem");
    var zone = zoneGo.AddComponent<ZoneSystem>();
    zone.m_waterLevel = 30f;
    ZoneSystemInstanceField!.SetValue(null, zone);

    svc.GetUnderwaterShellSettings().Returns(new UnderwaterShellSettings(
      density: 0.2f,
      deepStartDistance: 10f,
      distortion: 0.01f,
      blur: 3f,
      motionSpeed: 1.5f,
      renderQueue: 3010,
      hasShallowColor: true,
      shallowColor: Color.cyan,
      hasDeepColor: true,
      deepColor: Color.blue,
      hasFresnelColor: true,
      fresnelColor: Color.white));

    calls.Clear();
    hull.FixedUpdate();

    Assert.That(calls, Does.Contain((waterLevelId, 30f)));
    Assert.That(matMismatch.renderQueue, Is.EqualTo(3010));
    var colorCalls = BlockColorCalls[block];
    Assert.That(colorCalls, Does.Contain((shallowId, Color.cyan)));
    Assert.That(colorCalls, Does.Contain((deepId, Color.blue)));
    Assert.That(colorCalls, Does.Contain((fresnelId, Color.white)));
  }

  [Test]
  public void ConvexHullComponent_ModeFlagsAndUpdatePropertiesForAllComponents_Work()
  {
    var svc = Substitute.For<IWaterZoneService>();
    svc.HasUnderwaterHullBubbleEffect.Returns(false);
    svc.UnderwaterBubbleEffectColor.Returns(Color.magenta);
    WaterZoneServiceRegistry.Register(svc);

    PhysicsConfig.convexHullDebuggerForceEnabled.Value = false;
    Assert.That(ConvexHullComponent.GetConvexHullModeFromFlags(), Is.EqualTo(ConvexHullAPI.PreviewModes.None));

    svc.HasUnderwaterHullBubbleEffect.Returns(true);
    Assert.That(ConvexHullComponent.GetConvexHullModeFromFlags(), Is.EqualTo(ConvexHullAPI.PreviewModes.Bubble));

    PhysicsConfig.convexHullDebuggerForceEnabled.Value = true;
    Assert.That(ConvexHullComponent.GetConvexHullModeFromFlags(), Is.EqualTo(ConvexHullAPI.PreviewModes.Debug));

    // UpdatePropertiesForAllComponents updates every registered instance
    PhysicsConfig.convexHullPreviewOffset.Value = new Vector3(1f, 2f, 3f);
    PhysicsConfig.convexHullDebuggerColor.Value = Color.yellow;
    var go = new GameObject("HullInstance");
    var hull = go.AddComponent<ConvexHullComponent>();
    ConvexHullAPI.Instances.Add(hull);

    ConvexHullComponent.UpdatePropertiesForAllComponents();

    Assert.That(hull.PreviewMode, Is.EqualTo(ConvexHullAPI.PreviewModes.Debug));
    Assert.That(ConvexHullAPI.DebugMaterialColor, Is.EqualTo(Color.yellow));
    Assert.That(ConvexHullAPI.BubbleMaterialColor, Is.EqualTo(Color.magenta));
    Assert.That(hull.transformPreviewOffset, Is.EqualTo(new Vector3(1f, 2f, 3f)));
  }

  // =========================================================================
  // 4. CreativeModeColliderComponent
  // =========================================================================

  [Test]
  public void CreativeModeColliderComponent_LifecycleMaterialAndEditMode_CoverAllBranches()
  {
    var instances = (List<CreativeModeColliderComponent>)CreativeInstancesField.GetValue(null)!;

    // Awake returns early when ZNetView.m_forceDisableInit is true (NUnity runs Awake on AddComponent)
    ZNetView.m_forceDisableInit = true;
    var goDisabled = new GameObject("CreativeDisabled");
    var compDisabled = goDisabled.AddComponent<TestCreativeModeCollider>();
    Assert.That(instances, Is.Empty);
    Assert.That(compDisabled.collider == null, Is.True);
    Assert.That(compDisabled.SetModeCallCount, Is.EqualTo(0));

    // CubeMaskMaterial caches TransparentDepthMaskMaterial
    var matFirst = compDisabled.CubeMaskMaterial;
    Assert.That(matFirst, Is.SameAs(LoadValheimVehicleAssets.TransparentDepthMaskMaterial));
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = CreateFakeMaterial(Color.red, 1000);
    Assert.That(compDisabled.GetCubeMaskMaterial(), Is.SameAs(matFirst));

    // Awake registers component, grabs MeshCollider, calls SetMode
    ZNetView.m_forceDisableInit = false;
    var goMesh = new GameObject("CreativeMesh");
    var meshCol = goMesh.AddComponent<MeshCollider>();
    var compMesh = goMesh.AddComponent<TestCreativeModeCollider>();
    Assert.That(instances, Has.Count.EqualTo(1));
    Assert.That(compMesh.collider, Is.SameAs(meshCol));
    Assert.That(compMesh.SetModeCallCount, Is.EqualTo(1));
    Assert.That(compMesh.LastSetModeValue, Is.False);
    Assert.That(meshCol.excludeLayers, Is.EqualTo(LayerHelpers.PhysicalLayerMask));

    // BoxCollider fallback
    var goBox = new GameObject("CreativeBox");
    var boxCol = goBox.AddComponent<BoxCollider>();
    var compBox = goBox.AddComponent<TestCreativeModeCollider>();
    Assert.That(compBox.collider, Is.SameAs(boxCol));
    Assert.That(boxCol.excludeLayers, Is.EqualTo(LayerHelpers.PhysicalLayerMask));

    // Component with no collider -> SetMode returns early safely
    var goNone = new GameObject("CreativeNone");
    var compNone = goNone.AddComponent<TestCreativeModeCollider>();
    Assert.That(compNone.collider == null, Is.True);
    Assert.That(compNone.SetModeCallCount, Is.EqualTo(1));

    // SetEditMode with same value is a no-op
    CreativeModeColliderComponent.SetEditMode(false);
    Assert.That(compMesh.ToggleCallCount, Is.EqualTo(0));

    // Inject a null entry and verify pruning during SetEditMode
    instances.Add(null!);
    CreativeModeColliderComponent.SetEditMode(true);
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.True);
    Assert.That(instances, Has.Count.EqualTo(3));
    Assert.That(compMesh.ToggleCallCount, Is.EqualTo(1));
    Assert.That(compMesh.LastSetModeValue, Is.True);
    Assert.That(compBox.ToggleCallCount, Is.EqualTo(1));
    Assert.That(compNone.ToggleCallCount, Is.EqualTo(1));

    // ToggleEditMode flips back to false
    CreativeModeColliderComponent.ToggleEditMode();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.False);
    Assert.That(compMesh.ToggleCallCount, Is.EqualTo(2));
    Assert.That(compMesh.LastSetModeValue, Is.False);

    // OnDestroy removes from Instances
    compMesh.InvokeOnDestroy();
    Assert.That(instances, Does.Not.Contain(compMesh));
    Assert.That(instances, Has.Count.EqualTo(2));
  }

  // =========================================================================
  // 5. WaterZoneCharacterData
  // =========================================================================

  [Test]
  public void WaterZoneCharacterData_ConstructorsPropertiesAndUnderwaterStatus_CoverAllBranches()
  {
    var character = CreateCharacter("Hero", new ZDOID(7, 42), isPlayer: true);

    // Component ctor with null character & null controller
    var emptyData = new WaterZoneCharacterData(null!, (Component?)null);
    Assert.That(emptyData.character == null, Is.True);
    Assert.That(emptyData.WaterZoneController == null, Is.True);
    Assert.That(emptyData.OnboardController == null, Is.True);
    Assert.That(emptyData.VehicleShip == null, Is.True);
    Assert.That(emptyData.zdoId, Is.EqualTo(ZDOID.None));
    Assert.That(emptyData.controllerZdoId, Is.EqualTo(ZDOID.None));
    emptyData.IsWithinWaterMask = true;
    emptyData.IsWithinShip = true;
    Assert.That(emptyData.IsWithinWaterMask, Is.True);
    Assert.That(emptyData.IsWithinShip, Is.True);

    // Component ctor with controller having NO ZNetView
    var ctrlNoViewGo = new GameObject("ZoneNoView");
    var ctrlNoView = ctrlNoViewGo.AddComponent<Transform>();
    var noViewData = new WaterZoneCharacterData(character, ctrlNoView);
    Assert.That(noViewData.WaterZoneController, Is.SameAs(ctrlNoView));
    Assert.That(noViewData.zdoId, Is.EqualTo(new ZDOID(7, 42)));
    Assert.That(noViewData.controllerZdoId, Is.EqualTo(ZDOID.None));

    // Component ctor with controller having ZNetView whose ZDO is null
    var ctrlNullZdoGo = new GameObject("ZoneNullZdo");
    var nviewNull = ctrlNullZdoGo.AddComponent<ZNetView>();
    ZNetViewZdoField.SetValue(nviewNull, null);
    var nullZdoData = new WaterZoneCharacterData(character, nviewNull);
    Assert.That(nullZdoData.controllerZdoId, Is.EqualTo(ZDOID.None));

    // Component ctor with controller having ZNetView and valid ZDO
    var ctrlValidGo = new GameObject("ZoneValid");
    var nviewValid = ctrlValidGo.AddComponent<ZNetView>();
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(99, 123);
    ZNetViewZdoField.SetValue(nviewValid, zdo);
    var validData = new WaterZoneCharacterData(character, nviewValid);
    Assert.That(validData.WaterZoneController, Is.SameAs(nviewValid));
    Assert.That(validData.controllerZdoId, Is.EqualTo(new ZDOID(99, 123)));

    // OnboardController ctor with null and non-null onboard controller
    var nullOnboardData = new WaterZoneCharacterData(null!, (VehicleOnboardController?)null);
    Assert.That(nullOnboardData.zdoId, Is.EqualTo(ZDOID.None));
    Assert.That(nullOnboardData.VehicleShip == null, Is.True);

    var mgrGo = new GameObject("VehicleManager");
    var manager = mgrGo.AddComponent<VehicleManager>();
    var onboardGo = new GameObject("Onboard");
    var onboard = onboardGo.AddComponent<VehicleOnboardController>();
    onboard.Manager = manager;
    var onboardData = new WaterZoneCharacterData(character, onboard);
    Assert.That(onboardData.zdoId, Is.EqualTo(new ZDOID(7, 42)));
    Assert.That(onboardData.OnboardController, Is.SameAs(onboard));
    Assert.That(onboardData.VehicleShip, Is.SameAs(manager));

    // UpdateUnderwaterStatus forced + Floating.IsUnderWater delegation + IsSwimming
    SwimmingCharacters.Add(character);
    onboardData.UpdateUnderwaterStatus(true);
    Assert.That(onboardData.IsUnderwater, Is.True);
    Assert.That(onboardData.IsSwimming, Is.False);

    onboardData.UpdateUnderwaterStatus(false);
    Assert.That(onboardData.IsUnderwater, Is.False);
    Assert.That(onboardData.IsSwimming, Is.True);

    SwimmingCharacters.Remove(character);
    Assert.That(onboardData.IsSwimming, Is.False);

    _fakeFloatingIsUnderwater = true;
    onboardData.UpdateUnderwaterStatus();
    Assert.That(_floatingIsUnderwaterCalls, Is.EqualTo(1));
    Assert.That(onboardData.IsUnderwater, Is.True);

    _fakeFloatingIsUnderwater = false;
    onboardData.UpdateUnderwaterStatus();
    Assert.That(_floatingIsUnderwaterCalls, Is.EqualTo(2));
    Assert.That(onboardData.IsUnderwater, Is.False);
  }

  // =========================================================================
  // 6. CustomMeshCreatorCore
  // =========================================================================

  [Test]
  public void CustomMeshCreatorCore_ReadinessBoundsAndRequiredCount_CoverAllBranches()
  {
    Assert.That(CustomMeshCreatorCore.WaterMaskCreatorRenderQueue, Is.EqualTo(2898));
    Assert.That(CustomMeshCreatorCore.WaterMaskCubeSizes, Is.EqualTo(new[] { 2, 4 }));

    Assert.That(CustomMeshCreatorCore.GetRequiredPointCount(MeshCreatorTypeEnum.WaterMask), Is.EqualTo(8));
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      CustomMeshCreatorCore.GetRequiredPointCount((MeshCreatorTypeEnum)999));

    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, true), Is.EqualTo(MeshCreationReadiness.ResetRequired));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(10, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(7, 8, false), Is.EqualTo(MeshCreationReadiness.Waiting));

    Assert.That(CustomMeshCreatorCore.ComputeLocalBounds(null!), Is.EqualTo(new Bounds(Vector3.zero, Vector3.zero)));
    Assert.That(CustomMeshCreatorCore.ComputeLocalBounds(Array.Empty<Vector3>()), Is.EqualTo(new Bounds(Vector3.zero, Vector3.zero)));
    var bounds = CustomMeshCreatorCore.ComputeLocalBounds(new[]
    {
      new Vector3(-1f, 0f, 2f),
      new Vector3(3f, 4f, -2f)
    });
    Assert.That(bounds.center, Is.EqualTo(new Vector3(1f, 2f, 0f)));
    Assert.That(bounds.size, Is.EqualTo(new Vector3(4f, 4f, 4f)));

    var worldPos = CustomMeshCreatorCore.ComputeMeshWorldPosition(
      new Vector3(10f, 20f, 30f),
      new Vector3(1f, 2f, 3f),
      new Vector3(4f, 5f, 6f));
    Assert.That(worldPos, Is.EqualTo(new Vector3(13f, 23f, 33f)));
  }

  [Test]
  public void CustomMeshCreatorCore_HullBuildSerializeAndPiecePredicates_CoverAllBranches()
  {
    var cube = new List<Vector3>
    {
      new(0f, 0f, 0f), new(2f, 0f, 0f), new(0f, 2f, 0f), new(2f, 2f, 0f),
      new(0f, 0f, 2f), new(2f, 0f, 2f), new(0f, 2f, 2f), new(2f, 2f, 2f)
    };
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(cube, 8, out var hull), Is.True);
    Assert.That(hull, Is.Not.Null);
    Assert.That(hull!.Vertices.Length, Is.GreaterThanOrEqualTo(4));
    Assert.That(hull.Triangles.Length, Is.GreaterThanOrEqualTo(12));
    Assert.That(hull.Normals, Is.Empty);
    Assert.That(hull.LocalCenter, Is.EqualTo(new Vector3(1f, 1f, 1f)));
    Assert.That(hull.LocalSize, Is.EqualTo(new Vector3(2f, 2f, 2f)));

    // Serialize & deserialize round-trip
    var bytes = CustomMeshCreatorCore.SerializeHullData(hull.Vertices, hull.Triangles);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(bytes, out var verts, out var tris), Is.True);
    Assert.That(verts, Is.EqualTo(hull.Vertices));
    Assert.That(tris, Is.EqualTo(hull.Triangles));

    // Reject invalid build inputs
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(null, 8, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(cube, 3, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(new[] { Vector3.zero }, 8, out _), Is.False);
    var infCube = new List<Vector3>(cube) { new(float.PositiveInfinity, 0f, 0f) };
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(infCube, 8, out _), Is.False);
    var coplanar = new List<Vector3>
    {
      new(0f, 0f, 0f), new(1f, 0f, 0f), new(2f, 0f, 0f), new(3f, 0f, 0f),
      new(0f, 0f, 1f), new(1f, 0f, 1f), new(2f, 0f, 1f), new(3f, 0f, 1f)
    };
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(coplanar, 8, out _), Is.False);

    // Serialize validation errors
    var validVerts = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward };
    var validTris = new[] { 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 3, 2 };
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(null!, validTris));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(new[] { Vector3.zero }, validTris));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(new Vector3[4097], validTris));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(validVerts, null!));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(validVerts, new[] { 0, 1, 2 }));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(validVerts, new int[13]));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(validVerts, new int[16386]));

    // Deserialize failure cases
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(null, out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(new byte[4], out _, out _), Is.False);

    byte[] BuildPayload(Action<BinaryWriter> write)
    {
      using var ms = new MemoryStream();
      using var bw = new BinaryWriter(ms);
      write(bw);
      bw.Flush();
      return ms.ToArray();
    }

    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w => { w.Write((byte)99); w.Write(4); w.Write(12); }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w => { w.Write((byte)1); w.Write(2); w.Write(12); }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w => { w.Write((byte)1); w.Write(5000); w.Write(12); }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      w.Write(float.NaN); w.Write(0f); w.Write(0f);
    }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      for (var i = 0; i < 4; i++) { w.Write(0f); w.Write(0f); w.Write(0f); }
      w.Write(9);
    }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      for (var i = 0; i < 4; i++) { w.Write(0f); w.Write(0f); w.Write(0f); }
      w.Write(13);
    }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      for (var i = 0; i < 4; i++) { w.Write(0f); w.Write(0f); w.Write(0f); }
      w.Write(12);
      for (var i = 0; i < 12; i++) w.Write(i == 0 ? 4 : 0);
    }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      for (var i = 0; i < 4; i++) { w.Write(0f); w.Write(0f); w.Write(0f); }
      w.Write(12);
      for (var i = 0; i < 12; i++) w.Write(0);
      w.Write((byte)0xFF); // trailing byte
    }), out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(BuildPayload(w =>
    {
      w.Write((byte)1);
      w.Write(4);
      w.Write(1f); // truncated before completing vertices
    }), out _, out _), Is.False);

    // Piece predicates and ShouldShowWaterMeshes
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece($"{PrefabNames.CustomWaterMaskCreator}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece("wood_floor"), Is.False);

    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece($"{PrefabNames.CustomWaterMaskCube2x2}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(PrefabNames.CustomWaterMaskCube4x4), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(PrefabNames.ShipWaterMaskEraser), Is.False);

    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.CustomWaterMaskCreator), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.CustomWaterMaskCube2x2), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.CustomWaterMaskCube4x4), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece($"{PrefabNames.ShipWaterMaskEraser}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece("wood_wall"), Is.False);

    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(false, true, PrefabNames.CustomWaterMaskCreator, false), Is.False);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, false, PrefabNames.CustomWaterMaskCreator, false), Is.False);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, "wood_wall", true), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, PrefabNames.CustomWaterMaskCube4x4, false), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, "wood_wall", false), Is.False);
  }
}
