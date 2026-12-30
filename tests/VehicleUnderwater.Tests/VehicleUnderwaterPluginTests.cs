using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using ServerSync;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using VehicleUnderwater;
using VehicleUnderwater.Helpers;
using VehicleUnderwater.Prefabs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleUnderwater.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleUnderwaterPluginTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;

  private static readonly Harmony StaticInitHarmony = new("test.vehicleunderwater.staticinits");
  private static bool _staticInitsPatched;
  private static ConfigSync? _fakeConfigSync;

  // Reflection handles for plugin/game statics
  private static readonly FieldInfo? PluginInstanceField =
    typeof(VehicleUnderwaterPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PluginHarmonyField =
    typeof(VehicleUnderwaterPlugin).GetField("<HarmonyInstance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? ModConfigSyncField =
    typeof(VehicleUnderwaterPlugin).GetField("_modConfigSync", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? QuittingField =
    typeof(VehicleUnderwaterPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? CachedCubePreviewMatField =
    typeof(UnderwaterPrefabs).GetField("_cachedWaterMaskCubePreviewMaterial", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? CachedBoundaryMatField =
    typeof(CustomMeshPrefabs).GetField("cachedBoundaryMaterial", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? CreatorInstancesField =
    typeof(CustomMeshCreatorComponent).GetField("Instances", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? LocalPlayerField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? GameCameraInstanceField =
    typeof(GameCamera).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static Type? ResolveType(string fullName, string assemblyName)
  {
    var t = AccessTools.TypeByName(fullName);
    if (t != null) return t;
    try
    {
      return Assembly.Load(assemblyName)?.GetType(fullName);
    }
    catch
    {
      return null;
    }
  }

  private static Type? LocalizationType => ResolveType("Localization", "assembly_guiutils");
  private static FieldInfo? LocalizationInstanceField =>
    LocalizationType?.GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static Type? ZInputType => ResolveType("ZInput", "assembly_utils");
  private static Type? InputType => ResolveType("UnityEngine.Input", "UnityEngine.InputLegacyModule");
  private static readonly FieldInfo? BoundKeysField =
    typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic);

  // Hook state
  private static bool _throwOnMigrate;
  private static string? _lastMigrateSection;
  private static int _migrateCalls;
  private static int _updateDepthTwoArgCalls;
  private static int _toggleEditModeCalls;
  private static bool _lastToggleEditModeArg;
  private static int _destroyAllCalls;
  private static int _tryAcceptCalls;
  private static WaterZoneController? _lastTryAcceptTarget;
  private static bool _hasRecordedTryAcceptTarget;
  private static int _deleteWaterMaskCalls;
  private static int _playerMessageCalls;
  private static string? _lastPlayerMessage;
  private static readonly Dictionary<string, bool> ButtonDownMap = new();
  private static readonly Dictionary<string, bool> ButtonMap = new();
  private static readonly Dictionary<KeyCode, bool> KeyMap = new();
  private static bool _fakeAllowedUnderwaterResult;
  private static int _isAllowedUnderwaterCalls;
  private static bool _fakeRaycastHit;
  private static Collider? _fakeRaycastCollider;
  private static object? _fakeLocalization;

  // Prefab hook state
  private static PrefabManager? _fakePrefabManager;
  private static readonly List<GameObject> CreatedEmptyPrefabs = new();
  private static readonly List<GameObject> AddedRawPrefabs = new();
  private static readonly List<CustomPiece> AddedCustomPieces = new();
  private static int _addTempNetViewCalls;
  private static int _addNetViewWithPersistenceCalls;
  private static int _addPieceForPrefabCalls;
  private static readonly Dictionary<Material, Color> MaterialColors = new();
  private static readonly Dictionary<Material, int> MaterialRenderQueues = new();
  private static readonly Dictionary<Renderer, Material> RendererMaterials = new();
  private static readonly Dictionary<Renderer, Material> RendererSharedMaterials = new();
  private static readonly Dictionary<Collider, bool> ColliderIsTrigger = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderExcludeLayers = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxCenters = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBounds = new();
  private static readonly Dictionary<UnityEngine.Object, int> InstanceIds = new();
  private static bool _fakeHideUnpatchSelf;
  private static bool _fakeProvideUnpatchSelf;
  private static int _fakeUnpatchSelfCalls;

  private static void FakeUnpatchSelf()
  {
    _fakeUnpatchSelfCalls++;
  }

  // Saved global state
  private bool _prevQuitting;
  private Player? _prevLocalPlayer;
  private GameCamera? _prevGameCamera;
  private object? _prevLocalization;
  private LayerMask _prevBlockingWaterMask;
  private Material? _prevDoubleSidedMat;
  private Material? _prevTransparentDepthMat;
  private Material? _prevCachedCubeMat;
  private Material? _prevCachedBoundaryMat;
  private SpriteAtlas? _prevVehicleSprites;
  private Piece? _prevWoodFloorPiece;
  private Transform? _prevWaterMask;
  private Dictionary<string, ConfigEntryBase?> _waterConfigSnapshot = new();
  private Dictionary<string, ConfigEntryBase?> _customMeshConfigSnapshot = new();
  private List<string> _prevBoundKeys = new();

  private static bool Skip() => false;
  private static bool ReturnTrue() => true;
  private static bool GetLocalizationInstancePrefix(ref object? __result)
  {
    __result = _fakeLocalization;
    return false;
  }

  private static bool BoundsIntersectRayPrefix(ref Bounds __instance, Ray ray, out float distance, ref bool __result)
  {
    distance = 0f;
    var min = __instance.min;
    var max = __instance.max;
    var tMin = 0f;
    var tMax = float.PositiveInfinity;

    for (var i = 0; i < 3; i++)
    {
      var origin = i == 0 ? ray.origin.x : (i == 1 ? ray.origin.y : ray.origin.z);
      var dir = i == 0 ? ray.direction.x : (i == 1 ? ray.direction.y : ray.direction.z);
      var bMin = i == 0 ? min.x : (i == 1 ? min.y : min.z);
      var bMax = i == 0 ? max.x : (i == 1 ? max.y : max.z);

      if (Mathf.Abs(dir) < 1e-6f)
      {
        if (origin < bMin || origin > bMax)
        {
          __result = false;
          return false;
        }
      }
      else
      {
        var invD = 1f / dir;
        var t1 = (bMin - origin) * invD;
        var t2 = (bMax - origin) * invD;
        if (t1 > t2) (t1, t2) = (t2, t1);
        tMin = Mathf.Max(tMin, t1);
        tMax = Mathf.Min(tMax, t2);
        if (tMin > tMax)
        {
          __result = false;
          return false;
        }
      }
    }

    distance = tMin;
    __result = true;
    return false;
  }

  private static bool GetTransformForwardPrefix(Transform __instance, ref Vector3 __result)
  {
    __result = __instance.rotation * Vector3.forward;
    return false;
  }

  private static bool GetTransformLossyScalePrefix(Transform __instance, ref Vector3 __result)
  {
    __result = __instance.localScale;
    return false;
  }

  private static bool ReturnZdoidNonePrefix(ref ZDOID __result)
  {
    __result = ZDOID.None;
    return false;
  }

  private static bool ReturnFalseBoolPrefix(ref bool __result)
  {
    __result = false;
    return false;
  }

  private static bool GetFakeConfigSync(ref ConfigSync __result)
  {
    __result = _fakeConfigSync ??= ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("VehicleUnderwater");
    return false;
  }

  private static bool MigratePrefix(string __0, IEnumerable<string>? __1, ref int __result)
  {
    _migrateCalls++;
    _lastMigrateSection = __1 == null ? null : string.Join(",", __1);
    if (_throwOnMigrate) throw new InvalidOperationException("Simulated migration failure");
    __result = 0;
    return false;
  }

  private static bool GetMethodHideUnpatchSelfPrefix(Type __instance, string __0, Type[] __1, ref MethodInfo? __result)
  {
    if (__instance == typeof(Harmony) && __0 == "UnpatchSelf")
    {
      if (_fakeHideUnpatchSelf)
      {
        __result = null;
        return false;
      }

      if (_fakeProvideUnpatchSelf)
      {
        __result = typeof(VehicleUnderwaterPluginTests).GetMethod(nameof(FakeUnpatchSelf), BindingFlags.Static | BindingFlags.NonPublic);
        return false;
      }
    }

    return true;
  }

  private static bool IsAllowedUnderwaterPrefix(Character __0, ref bool __result)
  {
    _isAllowedUnderwaterCalls++;
    __result = _fakeAllowedUnderwaterResult;
    return false;
  }

  private static bool UpdateDepthValuesTwoArgPrefix(Character __0, LiquidType __1, ref bool __result)
  {
    _updateDepthTwoArgCalls++;
    __result = false;
    return false;
  }

  private static bool ToggleEditModePrefix(bool __0)
  {
    _toggleEditModeCalls++;
    _lastToggleEditModeArg = __0;
    return false;
  }

  private static bool DestroyAllPrefix(MeshCreatorTypeEnum __0)
  {
    _destroyAllCalls++;
    return false;
  }

  private static bool TryAcceptWaterMeshPrefix(WaterZoneController? __0, ref bool __result)
  {
    _tryAcceptCalls++;
    _lastTryAcceptTarget = __0;
    _hasRecordedTryAcceptTarget = true;
    __result = true;
    return false;
  }

  private static bool DeleteWaterMaskPrefix(out string? error, ref bool __result)
  {
    error = null;
    _deleteWaterMaskCalls++;
    __result = true;
    return false;
  }

  private static bool PlayerMessagePrefix(MessageHud.MessageType __0, string __1)
  {
    _playerMessageCalls++;
    _lastPlayerMessage = __1;
    return false;
  }

  private static bool ZInputGetButtonDownPrefix(string __0, ref bool __result)
  {
    __result = ButtonDownMap.TryGetValue(__0, out var v) && v;
    return false;
  }

  private static bool ZInputGetButtonPrefix(string __0, ref bool __result)
  {
    __result = ButtonMap.TryGetValue(__0, out var v) && v;
    return false;
  }

  private static bool InputGetKeyPrefix(KeyCode __0, ref bool __result)
  {
    __result = KeyMap.TryGetValue(__0, out var v) && v;
    return false;
  }

  private static bool LocalizePrefix(string __0, ref string __result)
  {
    __result = "LOC:" + __0;
    return false;
  }

  private static bool PhysicsRaycastPrefix(
    Vector3 origin,
    Vector3 direction,
    out RaycastHit hitInfo,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref bool __result)
  {
    hitInfo = default;
    if (!_fakeRaycastHit)
    {
      __result = false;
      return false;
    }

    if (_fakeRaycastCollider != null)
    {
      object boxed = hitInfo;
      var colIdField = typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic);
      if (colIdField != null)
      {
        colIdField.SetValue(boxed, _fakeRaycastCollider.GetInstanceID());
      }
      hitInfo = (RaycastHit)boxed;
    }

    __result = true;
    return false;
  }

  private static bool RaycastHitGetColliderPrefix(ref RaycastHit __instance, ref Collider? __result)
  {
    __result = _fakeRaycastCollider;
    return false;
  }

  private static bool ObjectGetInstanceIdPrefix(UnityEngine.Object __instance, ref int __result)
  {
    if (InstanceIds.TryGetValue(__instance, out var id))
    {
      __result = id;
      return false;
    }

    return true;
  }

  private static bool GetColliderBoundsPrefix(Collider __instance, ref Bounds __result)
  {
    if (ColliderBounds.TryGetValue(__instance, out var bounds))
    {
      __result = bounds;
      return false;
    }

    return true;
  }

  private static bool GetPrefabManagerPrefix(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool CreateEmptyPrefabTwoArgPrefix(string __0, bool __1, ref GameObject __result)
  {
    __result = CreatePrefabGameObject(__0, __1);
    return false;
  }

  private static bool CreateEmptyPrefabOneArgPrefix(string __0, ref GameObject __result)
  {
    __result = CreatePrefabGameObject(__0, true);
    return false;
  }

  private static GameObject CreatePrefabGameObject(string name, bool withCollider)
  {
    var go = new GameObject(name);
    go.SetActive(true);
    go.AddComponent<MeshFilter>();
    go.AddComponent<MeshRenderer>();
    if (withCollider || !withCollider)
    {
      go.AddComponent<BoxCollider>();
    }
    CreatedEmptyPrefabs.Add(go);
    return go;
  }

  private static bool AddPrefabPrefix(GameObject __0)
  {
    AddedRawPrefabs.Add(__0);
    return false;
  }

  private static bool AddPiecePrefix(CustomPiece __0)
  {
    if (__0 != null) AddedCustomPieces.Add(__0);
    return false;
  }

  private static bool GetPieceTableNamePrefix(ref string __result)
  {
    __result = "_ValheimVehiclesPieceTable";
    return false;
  }

  private static bool SetCategoryNamePrefix(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool AddTempNetViewPrefix(GameObject __0, bool __1, ref ZNetView __result)
  {
    _addTempNetViewCalls++;
    var nv = __0.GetComponent<ZNetView>();
    if (nv == null) nv = __0.AddComponent<ZNetView>();
    nv.m_persistent = false;
    __result = nv;
    return false;
  }

  private static bool AddNetViewWithPersistencePrefix(GameObject __0, bool __1, ref ZNetView __result)
  {
    _addNetViewWithPersistenceCalls++;
    var nv = __0.GetComponent<ZNetView>();
    if (nv == null) nv = __0.AddComponent<ZNetView>();
    nv.m_persistent = true;
    __result = nv;
    return false;
  }

  private static bool AddPieceForPrefabPrefix(string __0, GameObject __1, ref Piece __result)
  {
    _addPieceForPrefabCalls++;
    var piece = __1.GetComponent<Piece>();
    if (piece == null) piece = __1.AddComponent<Piece>();
    piece.name = __0;
    __result = piece;
    return false;
  }

  private static bool NameToLayerPrefix(string __0, ref int __result)
  {
    __result = __0 switch
    {
      "piece_nonsolid" => LayerHelpers.PieceNonSolidLayer,
      "piece" => LayerHelpers.PieceLayer,
      _ => 0
    };
    return false;
  }

  private static bool GetMaskPrefix(string[] __0, ref int __result)
  {
    __result = 1 << LayerHelpers.PieceNonSolidLayer;
    return false;
  }

  private static bool MaterialSetColorPrefix(Material __instance, Color __0)
  {
    MaterialColors[__instance] = __0;
    return false;
  }

  private static bool MaterialGetColorPrefix(Material __instance, ref Color __result)
  {
    __result = MaterialColors.TryGetValue(__instance, out var c) ? c : Color.white;
    return false;
  }

  private static bool MaterialSetRenderQueuePrefix(Material __instance, int __0)
  {
    MaterialRenderQueues[__instance] = __0;
    return false;
  }

  private static bool MaterialGetRenderQueuePrefix(Material __instance, ref int __result)
  {
    __result = MaterialRenderQueues.TryGetValue(__instance, out var q) ? q : 3000;
    return false;
  }

  private static bool MaterialGetShaderPrefix(Material __instance, ref Shader __result)
  {
    __result = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    return false;
  }

  private static bool RendererSetMaterialPrefix(Renderer __instance, Material __0)
  {
    RendererMaterials[__instance] = __0;
    return false;
  }

  private static bool RendererGetMaterialPrefix(Renderer __instance, ref Material __result)
  {
    if (!RendererMaterials.TryGetValue(__instance, out var mat))
    {
      if (!RendererSharedMaterials.TryGetValue(__instance, out mat))
      {
        mat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
      }
      RendererMaterials[__instance] = mat;
    }
    __result = mat;
    return false;
  }

  private static bool RendererSetSharedMaterialPrefix(Renderer __instance, Material __0)
  {
    RendererSharedMaterials[__instance] = __0;
    return false;
  }

  private static bool RendererGetSharedMaterialPrefix(Renderer __instance, ref Material __result)
  {
    if (!RendererSharedMaterials.TryGetValue(__instance, out var mat))
    {
      mat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
      RendererSharedMaterials[__instance] = mat;
    }
    __result = mat;
    return false;
  }

  private static bool ColliderSetIsTriggerPrefix(Collider __instance, bool __0)
  {
    ColliderIsTrigger[__instance] = __0;
    return false;
  }

  private static bool ColliderSetExcludeLayersPrefix(Collider __instance, LayerMask __0)
  {
    ColliderExcludeLayers[__instance] = __0;
    return false;
  }

  private static bool ColliderSetIncludeLayersPrefix(Collider __instance, LayerMask __0)
  {
    ColliderIncludeLayers[__instance] = __0;
    return false;
  }

  private static bool BoxColliderGetCenterPrefix(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxCenters.TryGetValue(__instance, out var c) ? c : Vector3.zero;
    return false;
  }

  private static bool BoxColliderGetSizePrefix(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxSizes.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }

  private static bool SpriteAtlasGetSpritePrefix(string __0, ref Sprite? __result)
  {
    __result = null;
    return false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleUnderwaterPluginTests), prefixName));
  }

  private static Dictionary<string, ConfigEntryBase?> SnapshotConfigFields(Type configType)
  {
    var dict = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in configType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        dict[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }
    return dict;
  }

  private static void SetAllConfigFieldsNull(Type configType)
  {
    foreach (var field in configType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        field.SetValue(null, null);
      }
    }
  }

  private static void RestoreConfigFields(Type configType, Dictionary<string, ConfigEntryBase?> snapshot)
  {
    foreach (var kvp in snapshot)
    {
      configType.GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, kvp.Value);
    }
  }

  private ConfigFile CreateTempConfigFile()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vu_test_{Guid.NewGuid():N}.cfg");
    return new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
  }

  private void ClearBoundKeys()
  {
    if (BoundKeysField?.GetValue(null) is HashSet<string> set)
    {
      set.Clear();
    }
  }

  private void BindTempWaterAndMeshConfigs(out ConfigFile cfg)
  {
    ClearBoundKeys();
    cfg = CreateTempConfigFile();
    new CustomMeshConfig().OnBindConfig(cfg);
    new WaterConfig().OnBindConfig(cfg);
  }

  private static void ClearWaterMaskPoints()
  {
    if (CreatorInstancesField?.GetValue(null) is Dictionary<MeshCreatorTypeEnum, List<CustomMeshCreatorComponent>> dict)
    {
      dict.Clear();
    }
  }

  private CustomMeshCreatorComponent AddActiveWaterMaskPoint(string name)
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var comp = (CustomMeshCreatorComponent)RuntimeHelpers.GetUninitializedObject(typeof(CustomMeshCreatorComponent));
    _harness.Registry.RegisterComponent(go, comp);
    comp.selectedCreatorType = MeshCreatorTypeEnum.WaterMask;

    var dict = (Dictionary<MeshCreatorTypeEnum, List<CustomMeshCreatorComponent>>)CreatorInstancesField!.GetValue(null)!;
    if (!dict.TryGetValue(MeshCreatorTypeEnum.WaterMask, out var list))
    {
      list = new List<CustomMeshCreatorComponent>();
      dict[MeshCreatorTypeEnum.WaterMask] = list;
    }
    list.Add(comp);
    return comp;
  }

  private WaterZoneController CreateWaterZone(string name, Vector3 pos, Vector3 scale, bool withCollider, Bounds? colliderBounds = null)
  {
    var go = new GameObject(name);
    go.SetActive(true);
    go.transform.position = pos;
    go.transform.localScale = scale;

    BoxCollider? col = null;
    if (withCollider)
    {
      col = go.AddComponent<BoxCollider>();
      if (colliderBounds.HasValue)
      {
        ColliderBounds[col] = colliderBounds.Value;
      }
    }

    var zone = (WaterZoneController)RuntimeHelpers.GetUninitializedObject(typeof(WaterZoneController));
    _harness.Registry.RegisterComponent(go, zone);
    if (col != null)
    {
      typeof(CreativeModeColliderComponent).GetField("collider", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?.SetValue(zone, col);
      typeof(WaterZoneController).GetField("collider", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?.SetValue(zone, col);
    }
    return zone;
  }

  private GameCamera CreateGameCamera(Vector3 position, Vector3 forward, int blockCameraMask = 0)
  {
    var camGo = new GameObject("TestGameCamera");
    camGo.SetActive(false);
    camGo.transform.position = position;
    camGo.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    var cam = (GameCamera)RuntimeHelpers.GetUninitializedObject(typeof(GameCamera));
    _harness.Registry.RegisterComponent(camGo, cam);
    cam.m_blockCameraMask = blockCameraMask;
    GameCameraInstanceField?.SetValue(null, cam);
    return cam;
  }

  private Player CreatePlayer(string name)
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(go, player);
    return player;
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleUnderwaterPluginTests), nameof(Skip));
    if (typeof(PieceManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PieceManager).TypeInitializer, prefix: skip);
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
    var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
      StaticInitHarmony.Patch(vcType.TypeInitializer, prefix: skip);
    if (typeof(ConfigSync).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(ConfigSync).TypeInitializer, prefix: skip);
    var csCtor = typeof(ConfigSync).GetConstructor(new[] { typeof(string) });
    if (csCtor != null)
      StaticInitHarmony.Patch(csCtor, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harness.UseModule(new RigidbodyHarnessModule());
    _harmony = new Harmony($"test.vehicleunderwater.{Guid.NewGuid():N}");

    _prevQuitting = (bool)(QuittingField?.GetValue(null) ?? false);
    QuittingField?.SetValue(null, false);
    _prevLocalPlayer = LocalPlayerField?.GetValue(null) as Player;
    _prevGameCamera = GameCameraInstanceField?.GetValue(null) as GameCamera;
    _prevLocalization = LocalizationInstanceField?.GetValue(null);
    _prevBlockingWaterMask = GameCamera_WaterPatches.BlockingWaterMask;
    _prevDoubleSidedMat = LoadValheimVehicleAssets.DoubleSidedTransparentMat;
    _prevTransparentDepthMat = LoadValheimVehicleAssets.TransparentDepthMaskMaterial;
    _prevCachedCubeMat = CachedCubePreviewMatField?.GetValue(null) as Material;
    _prevCachedBoundaryMat = CachedBoundaryMatField?.GetValue(null) as Material;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevWaterMask = LoadValheimAssets.waterMask;

    _waterConfigSnapshot = SnapshotConfigFields(typeof(WaterConfig));
    _customMeshConfigSnapshot = SnapshotConfigFields(typeof(CustomMeshConfig));
    if (BoundKeysField?.GetValue(null) is HashSet<string> bk)
    {
      _prevBoundKeys = new List<string>(bk);
    }

    _throwOnMigrate = false;
    _lastMigrateSection = null;
    _migrateCalls = 0;
    _updateDepthTwoArgCalls = 0;
    _toggleEditModeCalls = 0;
    _lastToggleEditModeArg = false;
    _destroyAllCalls = 0;
    _tryAcceptCalls = 0;
    _lastTryAcceptTarget = null;
    _hasRecordedTryAcceptTarget = false;
    _deleteWaterMaskCalls = 0;
    _playerMessageCalls = 0;
    _lastPlayerMessage = null;
    _fakeAllowedUnderwaterResult = false;
    _isAllowedUnderwaterCalls = 0;
    _fakeRaycastHit = false;
    _fakeRaycastCollider = null;
    _fakeLocalization = null;
    _fakeHideUnpatchSelf = false;
    _fakeProvideUnpatchSelf = false;
    _fakeUnpatchSelfCalls = 0;

    ButtonDownMap.Clear();
    ButtonMap.Clear();
    KeyMap.Clear();
    CreatedEmptyPrefabs.Clear();
    AddedRawPrefabs.Clear();
    AddedCustomPieces.Clear();
    _addTempNetViewCalls = 0;
    _addNetViewWithPersistenceCalls = 0;
    _addPieceForPrefabCalls = 0;
    MaterialColors.Clear();
    MaterialRenderQueues.Clear();
    RendererMaterials.Clear();
    RendererSharedMaterials.Clear();
    ColliderIsTrigger.Clear();
    ColliderExcludeLayers.Clear();
    ColliderIncludeLayers.Clear();
    BoxCenters.Clear();
    BoxSizes.Clear();
    ColliderBounds.Clear();
    InstanceIds.Clear();

    WaterZoneServiceRegistry.Reset();
    VehicleMovementRegistry.Unregister(SubmarineBallastProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(UnderwaterPieceModule.Id);
    AssetBundleRegistry.Reset();
    WaterZoneController.Instances.Clear();
    WaterZoneController.WaterZoneCharacterData.Clear();
    ClearWaterMaskPoints();
    HarmonyHelper.PatchAllOverride = null;
    LocalPlayerField?.SetValue(null, null);
    GameCameraInstanceField?.SetValue(null, null);
    LocalizationInstanceField?.SetValue(null, null);
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    HarmonyHelper.PatchAllOverride = null;

    if (PluginHarmonyField?.GetValue(null) is Harmony pluginHarmony)
    {
      pluginHarmony.UnpatchAll(pluginHarmony.Id);
    }

    PluginInstanceField?.SetValue(null, null);
    PluginHarmonyField?.SetValue(null, null);
    QuittingField?.SetValue(null, _prevQuitting);
    LocalPlayerField?.SetValue(null, _prevLocalPlayer);
    GameCameraInstanceField?.SetValue(null, _prevGameCamera);
    LocalizationInstanceField?.SetValue(null, _prevLocalization);
    GameCamera_WaterPatches.BlockingWaterMask = _prevBlockingWaterMask;
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = _prevDoubleSidedMat!;
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = _prevTransparentDepthMat!;
    CachedCubePreviewMatField?.SetValue(null, _prevCachedCubeMat);
    CachedBoundaryMatField?.SetValue(null, _prevCachedBoundaryMat);
    LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
    LoadValheimAssets.waterMask = _prevWaterMask!;

    RestoreConfigFields(typeof(WaterConfig), _waterConfigSnapshot);
    RestoreConfigFields(typeof(CustomMeshConfig), _customMeshConfigSnapshot);
    if (BoundKeysField?.GetValue(null) is HashSet<string> bk)
    {
      bk.Clear();
      foreach (var k in _prevBoundKeys) bk.Add(k);
    }

    WaterZoneServiceRegistry.Reset();
    VehicleMovementRegistry.Unregister(SubmarineBallastProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(UnderwaterPieceModule.Id);
    AssetBundleRegistry.Reset();
    WaterZoneController.Instances.Clear();
    WaterZoneController.WaterZoneCharacterData.Clear();
    ClearWaterMaskPoints();

    _harness.Dispose();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
      _tempConfigPath = string.Empty;
    }
  }

  private VehicleUnderwaterPlugin CreatePluginHost(ConfigFile? config)
  {
    var go = new GameObject("VehicleUnderwaterPluginHost");
    go.SetActive(false);
    var plugin = (VehicleUnderwaterPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleUnderwaterPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("VehicleUnderwater.Test");

    typeof(BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    typeof(BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, config);
    return plugin;
  }

  #region VehicleUnderwaterPlugin Tests

  [Test]
  public void PluginMetadata_AndModConfigSync_AreConfiguredCorrectly()
  {
    Assert.Multiple(() =>
    {
      Assert.That(VehicleUnderwaterPlugin.Author, Is.EqualTo("zolantris"));
      Assert.That(VehicleUnderwaterPlugin.ModName, Is.EqualTo("VehicleUnderwater"));
      Assert.That(VehicleUnderwaterPlugin.ModGuid, Is.EqualTo("zolantris.VehicleUnderwater"));
      Assert.That(VehicleUnderwaterPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(VehicleUnderwaterPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });

    var prevSync = ModConfigSyncField!.GetValue(null);
    PatchPrefix(AccessTools.PropertySetter(typeof(ConfigSync), nameof(ConfigSync.IsLocked)), nameof(Skip));
    try
    {
      ModConfigSyncField.SetValue(null, null);
      var first = VehicleUnderwaterPlugin.ModConfigSync;
      var second = VehicleUnderwaterPlugin.ModConfigSync;
      Assert.Multiple(() =>
      {
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
        Assert.That(first.DisplayName, Is.EqualTo(VehicleUnderwaterPlugin.ModName));
        Assert.That(first.CurrentVersion, Is.EqualTo(VehicleUnderwaterPlugin.Version));
        Assert.That(first.ModRequired, Is.True);
      });
    }
    finally
    {
      ModConfigSyncField.SetValue(null, prevSync);
    }
  }

  [Test]
  public void PluginAwakeAndOnDestroy_RegistersAndUnregistersAllServicesModulesAndPatches()
  {
    var cfg = CreateTempConfigFile();
    ClearBoundKeys();
    var patchedTypes = new List<Type>();
    HarmonyHelper.PatchAllOverride = (_, type) => patchedTypes.Add(type);

    PatchPrefix(
      AccessTools.PropertyGetter(typeof(VehicleUnderwaterPlugin), nameof(VehicleUnderwaterPlugin.ModConfigSync)),
      nameof(GetFakeConfigSync));
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(MigratePrefix));

    var plugin = CreatePluginHost(cfg);
    var awake = typeof(VehicleUnderwaterPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleUnderwaterPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    awake.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(VehicleUnderwaterPlugin.Instance, Is.SameAs(plugin));
      Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Not.Null);
      Assert.That(_migrateCalls, Is.EqualTo(1));
      Assert.That(_lastMigrateSection, Is.EqualTo("Underwater,Underwater: Debug,CustomMesh"));
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(WaterZoneServiceImpl.Instance));
      Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.True);
      Assert.That(VehicleMovementRegistry.IsRegistered(SubmarineBallastProvider.ModeId), Is.True);
      Assert.That(VehiclePieceModuleRegistry.IsRegistered(UnderwaterPieceModule.Id), Is.True);
      Assert.That(VehicleMovementRegistry.TryCreate(SubmarineBallastProvider.ModeId, out var mov), Is.True);
      Assert.That(mov, Is.InstanceOf<SubmarineBallastProvider>());
      var createdModules = VehiclePieceModuleRegistry.CreateModulesForVehicle();
      Assert.That(createdModules.Exists(m => m is UnderwaterPieceModule), Is.True);
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules()[0].ModuleId, Is.EqualTo(UnderwaterPrefabs.Id));
      Assert.That(patchedTypes, Is.EqualTo(new[]
      {
        typeof(WaterVolume_WaterPatches),
        typeof(GameCamera_WaterPatches),
        typeof(Character_WaterPatches),
        typeof(Fireplace_WaterPatches)
      }));
      Assert.That(CustomMeshConfig.EnableCustomWaterMeshCreators, Is.Not.Null);
      Assert.That(WaterConfig.UnderwaterAccessMode, Is.Not.Null);
    });

    onDestroy.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(VehicleUnderwaterPlugin.Instance, Is.Null);
      Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Null);
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(NoOpWaterZoneService.Instance));
      Assert.That(VehicleMovementRegistry.IsRegistered(SubmarineBallastProvider.ModeId), Is.False);
      Assert.That(VehiclePieceModuleRegistry.IsRegistered(UnderwaterPieceModule.Id), Is.False);
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
    });
  }

  [Test]
  public void PluginAwake_CatchesLegacyMigrationFailure_AndOnDestroyHonorsQuittingGuard()
  {
    var cfg = CreateTempConfigFile();
    ClearBoundKeys();
    HarmonyHelper.PatchAllOverride = (_, _) => { };
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(VehicleUnderwaterPlugin), nameof(VehicleUnderwaterPlugin.ModConfigSync)),
      nameof(GetFakeConfigSync));
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(MigratePrefix));

    _throwOnMigrate = true;
    var plugin = CreatePluginHost(cfg);
    var awake = typeof(VehicleUnderwaterPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleUnderwaterPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuit = typeof(VehicleUnderwaterPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

    Assert.DoesNotThrow(() => awake.Invoke(plugin, null));
    Assert.That(VehicleUnderwaterPlugin.Instance, Is.SameAs(plugin));
    Assert.That(_migrateCalls, Is.EqualTo(1));

    // Quitting flag causes OnDestroy to exit early
    onQuit.Invoke(null, null);
    onDestroy.Invoke(plugin, null);
    Assert.That(VehicleUnderwaterPlugin.Instance, Is.SameAs(plugin));
    Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Not.Null);

    // Clearing quitting flag lets OnDestroy complete cleanup
    QuittingField?.SetValue(null, false);
    onDestroy.Invoke(plugin, null);
    Assert.That(VehicleUnderwaterPlugin.Instance, Is.Null);
    Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Null);
  }

  [Test]
  public void PluginAwake_WithNullConfig_SkipsMigrationAndBinding_AndOnDestroyHandlesNonCurrentInstance()
  {
    HarmonyHelper.PatchAllOverride = (_, _) => { };
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(MigratePrefix));

    SetAllConfigFieldsNull(typeof(WaterConfig));
    SetAllConfigFieldsNull(typeof(CustomMeshConfig));

    var plugin = CreatePluginHost(config: null);
    var awake = typeof(VehicleUnderwaterPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleUnderwaterPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    Assert.DoesNotThrow(() => awake.Invoke(plugin, null));
    Assert.Multiple(() =>
    {
      Assert.That(_migrateCalls, Is.EqualTo(0));
      Assert.That(WaterConfig.UnderwaterAccessMode, Is.Null);
      Assert.That(CustomMeshConfig.EnableCustomWaterMeshCreators, Is.Null);
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(WaterZoneServiceImpl.Instance));
    });

    // Replace Instance with another host so OnDestroy checks `Instance == this` false branch
    var other = CreatePluginHost(config: null);
    PluginInstanceField?.SetValue(null, other);
    onDestroy.Invoke(plugin, null);
    Assert.Multiple(() =>
    {
      Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Null);
      Assert.That(VehicleUnderwaterPlugin.Instance, Is.SameAs(other));
    });

    // Second OnDestroy with null HarmonyInstance safely clears Instance
    onDestroy.Invoke(other, null);
    Assert.That(VehicleUnderwaterPlugin.Instance, Is.Null);
  }

  [Test]
  public void PluginOnDestroy_FallsBackToUnpatchAll_WhenUnpatchSelfUnavailable()
  {
    var getMethodTarget = typeof(Type).GetMethod("GetMethod", new[] { typeof(string), typeof(Type[]) });
    var fallbackHarmony = new Harmony($"test.vehicleunderwater.fallback.{Guid.NewGuid():N}");
    var plugin = CreatePluginHost(config: null);
    PluginInstanceField?.SetValue(null, plugin);
    PluginHarmonyField?.SetValue(null, fallbackHarmony);

    var onDestroy = typeof(VehicleUnderwaterPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    if (getMethodTarget != null)
    {
      var patchHarmony = new Harmony($"test.vehicleunderwater.hideunpatch.{Guid.NewGuid():N}");
      try
      {
        _fakeHideUnpatchSelf = true;
        patchHarmony.Patch(getMethodTarget,
          prefix: new HarmonyMethod(typeof(VehicleUnderwaterPluginTests), nameof(GetMethodHideUnpatchSelfPrefix)));
        onDestroy.Invoke(plugin, null);

        // Also cover the UnpatchSelf != null branch (static target ignores instance safely)
        _fakeHideUnpatchSelf = false;
        _fakeProvideUnpatchSelf = true;
        PluginInstanceField?.SetValue(null, plugin);
        PluginHarmonyField?.SetValue(null, new Harmony($"test.vehicleunderwater.unpatchself.{Guid.NewGuid():N}"));
        onDestroy.Invoke(plugin, null);
      }
      finally
      {
        _fakeHideUnpatchSelf = false;
        _fakeProvideUnpatchSelf = false;
        patchHarmony.UnpatchAll(patchHarmony.Id);
      }
    }
    else
    {
      onDestroy.Invoke(plugin, null);
    }

    Assert.Multiple(() =>
    {
      Assert.That(VehicleUnderwaterPlugin.HarmonyInstance, Is.Null);
      Assert.That(VehicleUnderwaterPlugin.Instance, Is.Null);
      Assert.That(_fakeUnpatchSelfCalls, Is.EqualTo(1));
    });
  }

  #endregion

  #region IWaterZoneService / NoOpWaterZoneService / Registry Tests

  [Test]
  public void UnderwaterShellSettings_DefaultAndParameterizedCtor_ExposeAllFields()
  {
    var def = UnderwaterShellSettings.Default;
    Assert.Multiple(() =>
    {
      Assert.That(def.Density, Is.EqualTo(0.065f).Within(1e-5f));
      Assert.That(def.DeepStartDistance, Is.EqualTo(18f).Within(1e-5f));
      Assert.That(def.Distortion, Is.EqualTo(0.001f).Within(1e-5f));
      Assert.That(def.Blur, Is.EqualTo(1.5f).Within(1e-5f));
      Assert.That(def.MotionSpeed, Is.EqualTo(0.374f).Within(1e-5f));
      Assert.That(def.RenderQueue, Is.EqualTo(3001));
      Assert.That(def.HasShallowColor, Is.False);
      Assert.That(def.ShallowColor, Is.EqualTo(Color.clear));
      Assert.That(def.HasDeepColor, Is.False);
      Assert.That(def.DeepColor, Is.EqualTo(Color.clear));
      Assert.That(def.HasFresnelColor, Is.False);
      Assert.That(def.FresnelColor, Is.EqualTo(Color.clear));
    });

    var shallow = new Color(0.1f, 0.2f, 0.3f, 0.4f);
    var deep = new Color(0.5f, 0.6f, 0.7f, 0.8f);
    var fresnel = new Color(0.9f, 0.1f, 0.2f, 1.0f);
    var custom = new UnderwaterShellSettings(0.12f, 25f, 0.005f, 2.5f, 0.8f, 3010, true, shallow, true, deep, true, fresnel);
    Assert.Multiple(() =>
    {
      Assert.That(custom.Density, Is.EqualTo(0.12f).Within(1e-5f));
      Assert.That(custom.DeepStartDistance, Is.EqualTo(25f).Within(1e-5f));
      Assert.That(custom.Distortion, Is.EqualTo(0.005f).Within(1e-5f));
      Assert.That(custom.Blur, Is.EqualTo(2.5f).Within(1e-5f));
      Assert.That(custom.MotionSpeed, Is.EqualTo(0.8f).Within(1e-5f));
      Assert.That(custom.RenderQueue, Is.EqualTo(3010));
      Assert.That(custom.HasShallowColor, Is.True);
      Assert.That(custom.ShallowColor, Is.EqualTo(shallow));
      Assert.That(custom.HasDeepColor, Is.True);
      Assert.That(custom.DeepColor, Is.EqualTo(deep));
      Assert.That(custom.HasFresnelColor, Is.True);
      Assert.That(custom.FresnelColor, Is.EqualTo(fresnel));
    });
  }

  [Test]
  public void NoOpWaterZoneService_AndRegistry_CoverAllMembersAndGuards()
  {
    var noop = NoOpWaterZoneService.Instance;
    var root = new GameObject("Root").transform;
    Assert.Multiple(() =>
    {
      Assert.That(noop.IsUnderwaterModuleActive, Is.False);
      Assert.That(noop.IsUnderwaterAccessEnabled, Is.False);
      Assert.That(noop.IsBallastEnabled, Is.False);
      Assert.That(noop.AboveSurfaceBallastMaxShipSizeAboveWater, Is.EqualTo(0f));
      Assert.That(noop.AboveSurfaceBallastUsesShipMass, Is.False);
      Assert.That(noop.HasUnderwaterHullBubbleEffect, Is.False);
      Assert.That(noop.UnderwaterBubbleEffectColor, Is.EqualTo(Color.clear));
      Assert.That(noop.HasActiveWaterMaskPoints, Is.False);
      Assert.That(noop.GetUnderwaterShellSettings().Density, Is.EqualTo(UnderwaterShellSettings.Default.Density));
      Assert.That(noop.IsPositionInDryWaterZone(Vector3.zero), Is.False);
      Assert.That(noop.IsCharacterUnderwater(123), Is.False);
      Assert.That(noop.IsAllowedUnderwater(new object()), Is.False);
      Assert.That(noop.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, false), Is.True);
      Assert.That(noop.ShouldEnforceNoInWater(false, Vector3.zero, Vector3.zero, false), Is.False);
      Assert.That(noop.TryEraseWaterMasksInBounds(root, new Bounds(Vector3.zero, Vector3.one), _ => { }), Is.False);
      Assert.That(noop.GetWaterMaskReticleText(new object(), true, true, "p"), Is.Null);
    });
    Assert.DoesNotThrow(() =>
    {
      noop.OnCharacterEnterVehicle(new object());
      noop.OnCharacterExitVehicle(new object());
      noop.OnPlayerCameraOnboardChanged(new object(), true);
      noop.SetEditMode(true);
      noop.HandleWaterMaskHammerInput(new object(), true, "p", false, false);
    });

    Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(noop));
    Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.False);
    Assert.Throws<ArgumentNullException>(() => WaterZoneServiceRegistry.Register(null!));

    var observed = new List<IWaterZoneService>();
    WaterZoneServiceRegistry.OnServiceChanged += s => observed.Add(s);

    var mock = Substitute.For<IWaterZoneService>();
    mock.IsUnderwaterModuleActive.Returns(true);

    WaterZoneServiceRegistry.Unregister(null!);
    Assert.That(observed, Is.Empty);

    WaterZoneServiceRegistry.Register(mock);
    Assert.Multiple(() =>
    {
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(mock));
      Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.True);
      Assert.That(observed, Has.Count.EqualTo(1));
      Assert.That(observed[0], Is.SameAs(mock));
    });

    WaterZoneServiceRegistry.Unregister(noop);
    Assert.Multiple(() =>
    {
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(mock));
      Assert.That(observed, Has.Count.EqualTo(1));
    });

    WaterZoneServiceRegistry.Unregister(mock);
    Assert.Multiple(() =>
    {
      Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(noop));
      Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.False);
      Assert.That(observed, Has.Count.EqualTo(2));
      Assert.That(observed[1], Is.SameAs(noop));
    });

    WaterZoneServiceRegistry.Reset();
    WaterZoneServiceRegistry.Register(mock);
    Assert.That(observed, Has.Count.EqualTo(2)); // handler cleared by Reset
  }

  #endregion

  #region WaterZoneServiceImpl Tests

  [Test]
  public void WaterZoneServiceImpl_ConfigProperties_AndShellSettings_HandleNullAndPopulatedConfigs()
  {
    var service = WaterZoneServiceImpl.Instance;
    SetAllConfigFieldsNull(typeof(WaterConfig));

    Assert.Multiple(() =>
    {
      Assert.That(service.IsUnderwaterModuleActive, Is.True);
      Assert.That(service.IsUnderwaterAccessEnabled, Is.False);
      Assert.That(service.IsBallastEnabled, Is.False);
      Assert.That(service.AboveSurfaceBallastMaxShipSizeAboveWater, Is.EqualTo(0f));
      Assert.That(service.AboveSurfaceBallastUsesShipMass, Is.False);
      Assert.That(service.HasUnderwaterHullBubbleEffect, Is.False);
      Assert.That(service.UnderwaterBubbleEffectColor, Is.EqualTo(Color.clear));
      Assert.That(service.HasActiveWaterMaskPoints, Is.False);
    });

    var nullShell = service.GetUnderwaterShellSettings();
    Assert.Multiple(() =>
    {
      Assert.That(nullShell.Density, Is.EqualTo(0.065f).Within(1e-5f));
      Assert.That(nullShell.DeepStartDistance, Is.EqualTo(18f).Within(1e-5f));
      Assert.That(nullShell.Distortion, Is.EqualTo(0.001f).Within(1e-5f));
      Assert.That(nullShell.Blur, Is.EqualTo(1.5f).Within(1e-5f));
      Assert.That(nullShell.MotionSpeed, Is.EqualTo(0.374f).Within(1e-5f));
      Assert.That(nullShell.RenderQueue, Is.EqualTo(3001));
      Assert.That(nullShell.HasShallowColor, Is.False);
      Assert.That(nullShell.ShallowColor, Is.EqualTo(Color.clear));
      Assert.That(nullShell.HasDeepColor, Is.False);
      Assert.That(nullShell.DeepColor, Is.EqualTo(Color.clear));
      Assert.That(nullShell.HasFresnelColor, Is.False);
      Assert.That(nullShell.FresnelColor, Is.EqualTo(Color.clear));
    });

    BindTempWaterAndMeshConfigs(out _);
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(service.IsUnderwaterAccessEnabled, Is.False);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.WaterBallastEnabled.Value = true;
    WaterConfig.AboveSurfaceBallastMaxShipSizeAboveWater.Value = 0.85f;
    WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass.Value = true;
    WaterConfig.HasUnderwaterHullBubbleEffect.Value = true;
    WaterConfig.UnderwaterBubbleEffectColor.Value = new Color(0.1f, 0.9f, 0.4f, 0.7f);
    AddActiveWaterMaskPoint("Point1");

    Assert.Multiple(() =>
    {
      Assert.That(service.IsUnderwaterAccessEnabled, Is.True);
      Assert.That(service.IsBallastEnabled, Is.True);
      Assert.That(service.AboveSurfaceBallastMaxShipSizeAboveWater, Is.EqualTo(0.85f).Within(1e-5f));
      Assert.That(service.AboveSurfaceBallastUsesShipMass, Is.True);
      Assert.That(service.HasUnderwaterHullBubbleEffect, Is.True);
      Assert.That(service.UnderwaterBubbleEffectColor, Is.EqualTo(new Color(0.1f, 0.9f, 0.4f, 0.7f)));
      Assert.That(service.HasActiveWaterMaskPoints, Is.True);
    });

    WaterConfig.UnderwaterShellDensity.Value = 0.2f;
    WaterConfig.UnderwaterShellDeepStartDistance.Value = 40f;
    WaterConfig.UnderwaterShellDistortion.Value = 0.004f;
    WaterConfig.UnderwaterShellBlur.Value = 3f;
    WaterConfig.UnderwaterShellMotionEnabled.Value = true;
    WaterConfig.UnderwaterShellMotionSpeed.Value = 1.25f;
    WaterConfig.UnderwaterShellRenderQueue.Value = 3050;
    WaterConfig.UnderwaterShellShallowColor.Value = Color.cyan;
    WaterConfig.UnderwaterShellDeepColor.Value = Color.blue;
    WaterConfig.UnderwaterShellFresnelColor.Value = Color.white;

    var shellOn = service.GetUnderwaterShellSettings();
    Assert.Multiple(() =>
    {
      Assert.That(shellOn.Density, Is.EqualTo(0.2f).Within(1e-5f));
      Assert.That(shellOn.DeepStartDistance, Is.EqualTo(40f).Within(1e-5f));
      Assert.That(shellOn.Distortion, Is.EqualTo(0.004f).Within(1e-5f));
      Assert.That(shellOn.Blur, Is.EqualTo(3f).Within(1e-5f));
      Assert.That(shellOn.MotionSpeed, Is.EqualTo(1.25f).Within(1e-5f));
      Assert.That(shellOn.RenderQueue, Is.EqualTo(3050));
      Assert.That(shellOn.HasShallowColor, Is.True);
      Assert.That(shellOn.ShallowColor, Is.EqualTo(Color.cyan));
      Assert.That(shellOn.HasDeepColor, Is.True);
      Assert.That(shellOn.DeepColor, Is.EqualTo(Color.blue));
      Assert.That(shellOn.HasFresnelColor, Is.True);
      Assert.That(shellOn.FresnelColor, Is.EqualTo(Color.white));
    });

    WaterConfig.UnderwaterShellMotionEnabled.Value = false;
    var shellOff = service.GetUnderwaterShellSettings();
    Assert.That(shellOff.MotionSpeed, Is.EqualTo(0f));
  }

  [Test]
  public void WaterZoneServiceImpl_IsPositionInDryWaterZone_CoversInvalidCoordsOverridesAndInstances()
  {
    var service = WaterZoneServiceImpl.Instance;

    Assert.Multiple(() =>
    {
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(float.NaN, 0f, 0f)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, float.NaN, 0f)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, 0f, float.NaN)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(float.PositiveInfinity, 0f, 0f)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, float.NegativeInfinity, 0f)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, 0f, float.PositiveInfinity)), Is.False);
      Assert.That(service.IsPositionInDryWaterZone(Vector3.zero), Is.False); // empty Instances
    });

    var customTrue = new WaterZoneServiceImpl(pos => pos.x > 5f, null);
    Assert.Multiple(() =>
    {
      Assert.That(customTrue.IsPositionInDryWaterZone(new Vector3(6f, 0f, 0f)), Is.True);
      Assert.That(customTrue.IsPositionInDryWaterZone(new Vector3(2f, 0f, 0f)), Is.False);
      Assert.That(customTrue.IsPositionInDryWaterZone(new Vector3(float.NaN, 0f, 0f)), Is.False);
    });

    BindTempWaterAndMeshConfigs(out _);
    var zone = CreateWaterZone("DryZone", Vector3.zero, Vector3.one * 10f, withCollider: false);
    WaterZoneController.Instances[new ZDOID(1L, 1u)] = zone;

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(service.IsPositionInDryWaterZone(Vector3.zero), Is.True);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(service.IsPositionInDryWaterZone(Vector3.zero), Is.False);
  }

  [Test]
  public void WaterZoneServiceImpl_IsCharacterUnderwater_CoversZeroOverrideNullsAndMatches()
  {
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.GetInstanceID)),
      nameof(ObjectGetInstanceIdPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      nameof(ReturnZdoidNonePrefix));

    var service = WaterZoneServiceImpl.Instance;
    Assert.That(service.IsCharacterUnderwater(0), Is.False);

    var overridden = new WaterZoneServiceImpl(null, id => id == 42);
    Assert.Multiple(() =>
    {
      Assert.That(overridden.IsCharacterUnderwater(0), Is.False);
      Assert.That(overridden.IsCharacterUnderwater(42), Is.True);
      Assert.That(overridden.IsCharacterUnderwater(99), Is.False);
    });

    var char1 = CreatePlayer("Char1");
    var char2 = CreatePlayer("Char2");
    var id1 = char1.GetInstanceID();
    var id2 = char2.GetInstanceID();

    var data2 = new WaterZoneCharacterData(char2) { IsUnderwater = true };
    WaterZoneController.WaterZoneCharacterData[new ZDOID(1L, 1u)] = null!;
    WaterZoneController.WaterZoneCharacterData[new ZDOID(1L, 2u)] = new WaterZoneCharacterData(null!);
    WaterZoneController.WaterZoneCharacterData[new ZDOID(1L, 3u)] = new WaterZoneCharacterData(char1) { IsUnderwater = false };
    WaterZoneController.WaterZoneCharacterData[new ZDOID(1L, 4u)] = data2;

    Assert.Multiple(() =>
    {
      Assert.That(service.IsCharacterUnderwater(999), Is.False);
      Assert.That(service.IsCharacterUnderwater(id1), Is.False);
      Assert.That(service.IsCharacterUnderwater(id2), Is.True);
    });
  }

  [Test]
  public void WaterZoneServiceImpl_CharacterCallbacks_AndShouldEnforceNoInWater_WorkCorrectly()
  {
    PatchPrefix(
      AccessTools.Method(typeof(UnderwaterZoneUtils), nameof(UnderwaterZoneUtils.IsAllowedUnderwater), new[] { typeof(Character) }),
      nameof(IsAllowedUnderwaterPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(UnderwaterZoneUtils), nameof(UnderwaterZoneUtils.UpdateDepthValues), new[] { typeof(Character), typeof(LiquidType) }),
      nameof(UpdateDepthValuesTwoArgPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.OnToggleEditMode), new[] { typeof(bool) }),
      nameof(ToggleEditModePrefix));

    var service = WaterZoneServiceImpl.Instance;
    var player = CreatePlayer("TestPlayer");

    Assert.Multiple(() =>
    {
      Assert.That(service.IsAllowedUnderwater(null), Is.False);
      Assert.That(service.IsAllowedUnderwater("not a character"), Is.False);
    });
    _fakeAllowedUnderwaterResult = true;
    Assert.That(service.IsAllowedUnderwater(player), Is.True);
    Assert.That(_isAllowedUnderwaterCalls, Is.EqualTo(1));

    service.OnCharacterEnterVehicle("ignore");
    service.OnCharacterExitVehicle("ignore");
    Assert.That(_updateDepthTwoArgCalls, Is.EqualTo(0));

    service.OnCharacterEnterVehicle(player);
    service.OnCharacterExitVehicle(player);
    Assert.That(_updateDepthTwoArgCalls, Is.EqualTo(2));

    service.SetEditMode(true);
    Assert.Multiple(() =>
    {
      Assert.That(_toggleEditModeCalls, Is.EqualTo(1));
      Assert.That(_lastToggleEditModeArg, Is.True);
    });
    service.SetEditMode(false);
    Assert.Multiple(() =>
    {
      Assert.That(_toggleEditModeCalls, Is.EqualTo(2));
      Assert.That(_lastToggleEditModeArg, Is.False);
    });

    // OnPlayerCameraOnboardChanged guards and mask assignment
    var otherPlayer = CreatePlayer("OtherPlayer");
    GameCamera_WaterPatches.BlockingWaterMask = 0x123;
    var cam = CreateGameCamera(Vector3.zero, Vector3.forward, blockCameraMask: 0);
    LocalPlayerField?.SetValue(null, player);

    service.OnPlayerCameraOnboardChanged("not a player", false);
    service.OnPlayerCameraOnboardChanged(otherPlayer, false);
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0));

    service.OnPlayerCameraOnboardChanged(player, true);
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0));

    service.OnPlayerCameraOnboardChanged(player, false);
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0x123));

    cam.m_blockCameraMask = 0x999;
    service.OnPlayerCameraOnboardChanged(player, false);
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0x999));

    // ShouldEnforceNoInWater with null config (patch IsPointInWaterFreeZone only for null config guard check)
    SetAllConfigFieldsNull(typeof(WaterConfig));
    var zonePatchHarmony = new Harmony($"test.vu.zone.{Guid.NewGuid():N}");
    try
    {
      zonePatchHarmony.Patch(
        AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsPointInWaterFreeZone),
          new[] { typeof(Vector3), typeof(float) }),
        prefix: new HarmonyMethod(typeof(VehicleUnderwaterPluginTests), nameof(ReturnFalseBoolPrefix)));
      Assert.Multiple(() =>
      {
        Assert.That(service.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, false), Is.True);
        Assert.That(service.ShouldEnforceNoInWater(false, Vector3.zero, Vector3.zero, false), Is.False);
      });
    }
    finally
    {
      zonePatchHarmony.UnpatchAll(zonePatchHarmony.Id);
    }

    BindTempWaterAndMeshConfigs(out _);
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOnly;
    Assert.Multiple(() =>
    {
      Assert.That(service.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, true), Is.False);
      Assert.That(service.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, false), Is.True);
    });

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.Multiple(() =>
    {
      Assert.That(service.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, true), Is.False);
      Assert.That(service.ShouldEnforceNoInWater(true, Vector3.zero, Vector3.zero, false), Is.True);
    });
  }

  [Test]
  public void WaterZoneServiceImpl_TryEraseWaterMasksInBounds_HandlesGuardsAndColliderFallback()
  {
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      nameof(GetColliderBoundsPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));

    var service = WaterZoneServiceImpl.Instance;
    var root = new GameObject("VehicleRoot");
    root.SetActive(false);

    Assert.Multiple(() =>
    {
      Assert.That(service.TryEraseWaterMasksInBounds(null!, new Bounds(Vector3.zero, Vector3.one), _ => { }), Is.False);
      Assert.That(service.TryEraseWaterMasksInBounds(root.transform, new Bounds(Vector3.zero, Vector3.one), null!), Is.False);
      Assert.That(service.TryEraseWaterMasksInBounds(root.transform, new Bounds(Vector3.zero, Vector3.one), _ => { }), Is.False);
    });

    // Cube outside bounds
    var farGo = new GameObject("FarCube");
    farGo.SetActive(false);
    farGo.transform.SetParent(root.transform, false);
    farGo.transform.position = new Vector3(100f, 0f, 0f);
    farGo.transform.localScale = Vector3.one * 2f;
    farGo.AddComponent<ScalableDoubleSidedCube>();

    // Cube inside bounds without collider (lossyScale fallback)
    var insideNoColGo = new GameObject("InsideNoColCube");
    insideNoColGo.SetActive(false);
    insideNoColGo.transform.SetParent(root.transform, false);
    insideNoColGo.transform.position = new Vector3(0.5f, 0f, 0f);
    insideNoColGo.transform.localScale = Vector3.one * 2f;
    insideNoColGo.AddComponent<ScalableDoubleSidedCube>();

    // Cube whose transform is outside, but child collider bounds overlap eraser
    var insideColGo = new GameObject("InsideColCube");
    insideColGo.SetActive(false);
    insideColGo.transform.SetParent(root.transform, false);
    insideColGo.transform.position = new Vector3(20f, 0f, 0f);
    insideColGo.transform.localScale = Vector3.one;
    insideColGo.AddComponent<ScalableDoubleSidedCube>();
    var childColGo = new GameObject("ChildCol");
    childColGo.transform.SetParent(insideColGo.transform, false);
    var childCol = childColGo.AddComponent<BoxCollider>();
    ColliderBounds[childCol] = new Bounds(Vector3.zero, Vector3.one * 2f);

    var destroyed = new List<GameObject>();
    var removed = service.TryEraseWaterMasksInBounds(root.transform, new Bounds(Vector3.zero, Vector3.one * 2f), go => destroyed.Add(go));

    Assert.Multiple(() =>
    {
      Assert.That(removed, Is.True);
      Assert.That(destroyed, Has.Count.EqualTo(2));
      Assert.That(destroyed, Does.Contain(insideNoColGo));
      Assert.That(destroyed, Does.Contain(insideColGo));
      Assert.That(destroyed, Does.Not.Contain(farGo));
    });
  }

  [Test]
  public void WaterZoneServiceImpl_GetWaterMaskReticleText_CoversGuardsLocalizationAndRaycastPaths()
  {
    var locType = LocalizationType;
    Assert.That(locType, Is.Not.Null, "Localization type should resolve from assembly_guiutils");
    PatchPrefix(
      AccessTools.PropertyGetter(locType!, "instance"),
      nameof(GetLocalizationInstancePrefix));
    PatchPrefix(
      AccessTools.Method(locType!, "Localize", new[] { typeof(string) }),
      nameof(LocalizePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(PhysicsRaycastPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)),
      nameof(RaycastHitGetColliderPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      nameof(GetColliderBoundsPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.GetInstanceID)),
      nameof(ObjectGetInstanceIdPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      nameof(ReturnZdoidNonePrefix));

    var service = WaterZoneServiceImpl.Instance;
    var player = CreatePlayer("ReticlePlayer");

    Assert.Multiple(() =>
    {
      Assert.That(service.GetWaterMaskReticleText(player, false, true, PrefabNames.CustomWaterMaskCreator), Is.Null);
      Assert.That(service.GetWaterMaskReticleText("notPlayer", true, true, PrefabNames.CustomWaterMaskCreator), Is.Null);
      Assert.That(service.GetWaterMaskReticleText(player, true, false, PrefabNames.CustomWaterMaskCreator), Is.Null);
      Assert.That(service.GetWaterMaskReticleText(player, true, true, "wood_wall"), Is.Null);
    });

    // Creator selected, 0 points, Localization.instance == null -> fallback [E]
    var textFallback = service.GetWaterMaskReticleText(player, true, true, PrefabNames.CustomWaterMaskCreator);
    Assert.That(textFallback, Does.Contain("Water Mask Creator (0/"));

    // With Localization.instance set
    _fakeLocalization = RuntimeHelpers.GetUninitializedObject(LocalizationType!);
    var required = CustomMeshCreatorCore.GetRequiredPointCount(MeshCreatorTypeEnum.WaterMask);
    for (var i = 0; i < required; i++) AddActiveWaterMaskPoint($"Pt{i}");

    // GameCamera.instance == null -> not targeting existing mask
    var textCreate = service.GetWaterMaskReticleText(player, true, false, null);
    Assert.That(textCreate, Does.Contain("LOC:"));
    Assert.That(textCreate, Does.Contain("Create water mask"));

    // Raycast hits collider belonging to WaterZoneController
    CreateGameCamera(Vector3.zero, Vector3.forward);
    var hitZone = CreateWaterZone("HitZone", new Vector3(0f, 0f, 10f), Vector3.one * 2f, withCollider: true);
    var hitCol = hitZone.GetComponent<BoxCollider>();
    _fakeRaycastHit = true;
    _fakeRaycastCollider = hitCol;

    var textReplaceHit = service.GetWaterMaskReticleText(player, true, false, null);
    Assert.That(textReplaceHit, Does.Contain("Replace looked-at water mask"));

    // Raycast hits non-WaterZone collider -> falls through to bounds fallback (no Instances yet)
    var unrelatedGo = new GameObject("UnrelatedCollider");
    unrelatedGo.SetActive(true);
    var unrelatedCol = unrelatedGo.AddComponent<BoxCollider>();
    _fakeRaycastHit = true;
    _fakeRaycastCollider = unrelatedCol;
    var textUnrelatedHit = service.GetWaterMaskReticleText(player, true, false, null);
    Assert.That(textUnrelatedHit, Does.Contain("Create water mask"));

    // Raycast misses -> falls back to bounds intersection across Instances
    _fakeRaycastHit = false;
    _fakeRaycastCollider = null;
    WaterZoneController.Instances[new ZDOID(1L, 10u)] = null!;
    var farZone = CreateWaterZone("FarZone", new Vector3(0f, 0f, 30f), Vector3.one * 2f, withCollider: false);
    var closeZone = CreateWaterZone("CloseZone", new Vector3(0f, 0f, 8f), Vector3.one * 2f, withCollider: true,
      colliderBounds: new Bounds(new Vector3(0f, 0f, 8f), Vector3.one * 2f));
    WaterZoneController.Instances[new ZDOID(1L, 11u)] = farZone;
    WaterZoneController.Instances[new ZDOID(1L, 12u)] = closeZone;

    var textReplaceBounds = service.GetWaterMaskReticleText(player, true, false, null);
    Assert.That(textReplaceBounds, Does.Contain("Replace looked-at water mask"));

    // Move camera away so bounds fallback finds nothing
    CreateGameCamera(new Vector3(100f, 100f, 100f), Vector3.up);
    var textMissBounds = service.GetWaterMaskReticleText(player, true, false, null);
    Assert.That(textMissBounds, Does.Contain("Create water mask"));
  }

  [Test]
  public void WaterZoneServiceImpl_HandleWaterMaskHammerInput_CoversCreateDeleteAndEraserPaths()
  {
    if (ZInputType != null)
    {
      PatchPrefix(
        AccessTools.Method(ZInputType, "GetButtonDown", new[] { typeof(string) }),
        nameof(ZInputGetButtonDownPrefix));
      PatchPrefix(
        AccessTools.Method(ZInputType, "GetButton", new[] { typeof(string) }),
        nameof(ZInputGetButtonPrefix));
    }
    if (InputType != null)
    {
      PatchPrefix(
        AccessTools.Method(InputType, "GetKey", new[] { typeof(KeyCode) }),
        nameof(InputGetKeyPrefix));
    }
    PatchPrefix(
      AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.DestroyAll)),
      nameof(DestroyAllPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.TryAcceptWaterMesh)),
      nameof(TryAcceptWaterMeshPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.DeleteWaterMask)),
      nameof(DeleteWaterMaskPrefix));
    var patchedMsgMethods = new HashSet<MethodBase>();
    foreach (var msgMethod in typeof(Player).GetMethods(BindingFlags.Instance | BindingFlags.Public))
    {
      if (msgMethod.Name == nameof(Player.Message) && patchedMsgMethods.Add(msgMethod))
      {
        PatchPrefix(msgMethod, nameof(PlayerMessagePrefix));
      }
    }
    foreach (var msgMethod in typeof(Character).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
    {
      if (msgMethod.Name == nameof(Character.Message) && patchedMsgMethods.Add(msgMethod))
      {
        PatchPrefix(msgMethod, nameof(PlayerMessagePrefix));
      }
    }
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(PhysicsRaycastPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)),
      nameof(RaycastHitGetColliderPrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(GetTransformLossyScalePrefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
      nameof(GetTransformForwardPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(BoundsIntersectRayPrefix));

    var service = WaterZoneServiceImpl.Instance;
    var player = CreatePlayer("InputPlayer");

    // Non-player returns immediately
    ButtonDownMap["Use"] = true;
    service.HandleWaterMaskHammerInput("notPlayer", true, PrefabNames.CustomWaterMaskCreator, false, false);
    Assert.That(_tryAcceptCalls, Is.EqualTo(0));

    // UI blocking skips everything
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.CustomWaterMaskCreator, true, isUiBlocking: true);
    Assert.Multiple(() =>
    {
      Assert.That(_tryAcceptCalls, Is.EqualTo(0));
      Assert.That(_destroyAllCalls, Is.EqualTo(0));
      Assert.That(_deleteWaterMaskCalls, Is.EqualTo(0));
    });

    // Use + Run deletes all points and messages local player
    Player.m_localPlayer = player;
    ButtonMap["Run"] = true;
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.CustomWaterMaskCreator, false, false);
    Assert.Multiple(() =>
    {
      Assert.That(_destroyAllCalls, Is.EqualTo(1));
      Assert.That(_playerMessageCalls, Is.EqualTo(1));
      Assert.That(_lastPlayerMessage, Is.EqualTo("Deleted all water mask points"));
    });

    // JoyUse + LeftShift with m_localPlayer == null
    Player.m_localPlayer = null;
    ButtonDownMap.Clear();
    ButtonMap.Clear();
    ButtonDownMap["JoyUse"] = true;
    KeyMap[KeyCode.LeftShift] = true;
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.CustomWaterMaskCreator, false, false);
    Assert.That(_destroyAllCalls, Is.EqualTo(2));

    // Use without run calls TryAcceptWaterMesh with looked-at zone
    KeyMap.Clear();
    ButtonDownMap.Clear();
    ButtonDownMap["Use"] = true;
    CreateGameCamera(Vector3.zero, Vector3.forward);
    var targetZone = CreateWaterZone("TargetZone", new Vector3(0f, 0f, 5f), Vector3.one * 2f, withCollider: false);
    WaterZoneController.Instances[new ZDOID(2L, 1u)] = targetZone;
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.CustomWaterMaskCreator, false, false);
    Assert.Multiple(() =>
    {
      Assert.That(_tryAcceptCalls, Is.EqualTo(1));
      Assert.That(_hasRecordedTryAcceptTarget, Is.True);
      Assert.That(_lastTryAcceptTarget, Is.SameAs(targetZone));
    });

    // Eraser remove requested calls DeleteWaterMask on looked-at mask
    ButtonDownMap.Clear();
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.ShipWaterMaskEraser + "(Clone)", isRemoveRequested: true, isUiBlocking: false);
    Assert.That(_deleteWaterMaskCalls, Is.EqualTo(1));

    // Eraser remove when looking at nothing is safe
    WaterZoneController.Instances.Clear();
    service.HandleWaterMaskHammerInput(player, true, PrefabNames.ShipWaterMaskEraser, isRemoveRequested: true, isUiBlocking: false);
    Assert.That(_deleteWaterMaskCalls, Is.EqualTo(1));
  }

  #endregion

  #region UnderwaterPrefabs Tests

  private void SetupPrefabHarmonyStubs()
  {
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(Skip));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(Skip));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }), nameof(CreateEmptyPrefabTwoArgPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string) }), nameof(CreateEmptyPrefabOneArgPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.AddPrefab), new[] { typeof(GameObject) }), nameof(AddPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(AddPiecePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(SetCategoryNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddTempNetView)), nameof(AddTempNetViewPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(AddNetViewWithPersistencePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(AddPieceForPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(NameToLayerPrefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(GetMaskPrefix));
    PatchPrefix(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(SpriteAtlasGetSpritePrefix));

    // Material constructors and properties
    PatchPrefix(typeof(Material).GetConstructor(new[] { typeof(Material) }), nameof(Skip));
    PatchPrefix(typeof(Material).GetConstructor(new[] { typeof(Shader) }), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(MaterialSetColorPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(MaterialGetColorPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(MaterialSetRenderQueuePrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(MaterialGetRenderQueuePrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Material), nameof(Material.shader)), nameof(MaterialGetShaderPrefix));

    // Renderer properties
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererSetMaterialPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererGetMaterialPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(RendererSetSharedMaterialPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(RendererGetSharedMaterialPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.rayTracingMode)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(Skip));

    // Collider properties
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(ColliderSetIsTriggerPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(ColliderSetExcludeLayersPrefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(ColliderSetIncludeLayersPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(BoxColliderGetCenterPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxColliderGetSizePrefix));

    // Suppress component Awake callbacks on dummy inactive/registered prefabs
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(CustomMeshCreatorComponent), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneController), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WaterMaskEditModeToggleComponent), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WaterMaskEraserComponent), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(DelayedSelfDeletingComponent), "Awake"), nameof(Skip));

    // Asset stubs
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    CachedCubePreviewMatField?.SetValue(null, null);
    CachedBoundaryMatField?.SetValue(null, null);

    var woodFloorGo = new GameObject("WoodFloorSrc");
    woodFloorGo.SetActive(false);
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    woodFloorPiece.m_placeEffect = new EffectList();
    LoadValheimAssets.woodFloorPiece = woodFloorPiece;

    var waterMaskGo = new GameObject("WaterMaskAssetSrc");
    waterMaskGo.SetActive(false);
    var waterMaskRenderer = waterMaskGo.AddComponent<MeshRenderer>();
    RendererSharedMaterials[waterMaskRenderer] = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    LoadValheimAssets.waterMask = waterMaskGo.transform;
  }

  [Test]
  public void UnderwaterPrefabs_RegisterPrefabs_RegistersCoreAndOptionalTestPrefabs()
  {
    SetupPrefabHarmonyStubs();
    SetAllConfigFieldsNull(typeof(WaterConfig));
    SetAllConfigFieldsNull(typeof(CustomMeshConfig));

    var module = UnderwaterPrefabs.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(module.ModuleId, Is.EqualTo("VehicleUnderwater"));
      Assert.That(module.ModGuid, Is.EqualTo(VehicleUnderwaterPlugin.ModGuid));
      Assert.That(module.LoadOrder, Is.EqualTo(106));
    });

    // 1) Register with null configs (uses default render queues, skips test prefabs)
    module.RegisterPrefabs();

    Assert.Multiple(() =>
    {
      Assert.That(AddedCustomPieces, Has.Count.EqualTo(5)); // creator, cube2, cube4, editToggle, eraser
      Assert.That(AddedRawPrefabs, Has.Count.EqualTo(1)); // CustomWaterMask
      Assert.That(_addTempNetViewCalls, Is.EqualTo(1)); // edit toggle
      Assert.That(_addNetViewWithPersistenceCalls, Is.EqualTo(4)); // cube2, cube4, waterMask, eraser
      Assert.That(_addPieceForPrefabCalls, Is.EqualTo(4)); // creator, cube2, cube4, editToggle
    });

    var cube2 = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.GetCustomWaterMaskCubeName(2));
    var cube4 = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.GetCustomWaterMaskCubeName(4));
    var eraser = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.ShipWaterMaskEraser);
    var creator = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.CustomWaterMaskCreator);
    var toggle = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.WaterMaskEditModeToggle);
    var rawMask = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.CustomWaterMask);

    Assert.Multiple(() =>
    {
      Assert.That(creator, Is.Not.Null);
      Assert.That(creator!.GetComponent<CustomMeshCreatorComponent>(), Is.Not.Null);
      Assert.That(toggle, Is.Not.Null);
      Assert.That(toggle!.GetComponent<WaterMaskEditModeToggleComponent>(), Is.Not.Null);
      Assert.That(cube2, Is.Not.Null);
      Assert.That(cube2!.transform.childCount, Is.EqualTo(8));
      Assert.That(cube2.GetComponent<WaterZoneController>().defaultScale, Is.EqualTo(Vector3.one * 2f));
      Assert.That(cube4, Is.Not.Null);
      Assert.That(cube4!.transform.childCount, Is.EqualTo(8));
      Assert.That(cube4.GetComponent<WaterZoneController>().defaultScale, Is.EqualTo(Vector3.one * 4f));
      Assert.That(rawMask, Is.Not.Null);
      Assert.That(rawMask!.layer, Is.EqualTo(LayerHelpers.IgnoreRaycastLayer));
      Assert.That(eraser, Is.Not.Null);
      Assert.That(eraser!.GetComponent<WaterMaskEraserComponent>(), Is.Not.Null);
      Assert.That(ColliderIsTrigger[eraser.GetComponent<BoxCollider>()], Is.True);
    });

    var cachedMat = (Material)CachedCubePreviewMatField!.GetValue(null)!;
    Assert.That(MaterialRenderQueues[cachedMat], Is.EqualTo(CustomMeshCreatorCore.WaterMaskCreatorRenderQueue));

    // 2) Register again with bound configs, custom render queue, and test prefabs enabled
    BindTempWaterAndMeshConfigs(out _);
    WaterConfig.WaterMaskOverlayRenderQueue.Value = 2955;
    CustomMeshConfig.EnableCustomWaterMeshTestPrefabs.Value = true;
    CachedCubePreviewMatField.SetValue(null, null);
    AddedCustomPieces.Clear();
    AddedRawPrefabs.Clear();
    CreatedEmptyPrefabs.Clear();

    module.Register();

    Assert.Multiple(() =>
    {
      Assert.That(AddedCustomPieces, Has.Count.EqualTo(7)); // 5 core + 2 test prefabs
      Assert.That(AddedRawPrefabs, Has.Count.EqualTo(1));
      var newCachedMat = (Material)CachedCubePreviewMatField.GetValue(null)!;
      Assert.That(MaterialRenderQueues[newCachedMat], Is.EqualTo(2955));
      var eraser2 = CreatedEmptyPrefabs.Find(go => go.name == PrefabNames.ShipWaterMaskEraser)!;
      var eraserMat = RendererMaterials[eraser2.GetComponent<MeshRenderer>()];
      Assert.That(MaterialRenderQueues[eraserMat], Is.EqualTo(2955));
    });

    // 3) AddTestPrefab with shouldAddCubeComponent: true and false
    var testMat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    module.AddTestPrefab("WithCube", testMat, shouldAddCubeComponent: true);
    module.AddTestPrefab("WithoutCube", testMat, shouldAddCubeComponent: false);

    var withCube = CreatedEmptyPrefabs.Find(go => go.name == $"{PrefabNames.CustomWaterMask}_WithCube")!;
    var withoutCube = CreatedEmptyPrefabs.Find(go => go.name == $"{PrefabNames.CustomWaterMask}_WithoutCube")!;
    Assert.Multiple(() =>
    {
      Assert.That(withCube.GetComponent<ScalableDoubleSidedCube>(), Is.Not.Null);
      Assert.That(withoutCube.GetComponent<ScalableDoubleSidedCube>(), Is.Null);
    });
  }

  #endregion
}
