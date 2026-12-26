using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Services;
using ZdoWatcher.ZdoWatcher.Utils;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class RopeAnchorComponentTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private sealed class FakeLineRendererState
  {
    public bool Enabled;
    public float WidthMultiplier = 1f;
    public Material? Material;
    public LineTextureMode TextureMode;
    public bool UseWorldSpace = true;
    public readonly Dictionary<int, Vector3> Positions = new();
  }

  private sealed class FakeSpringJointState
  {
    public float MaxDistance;
    public float MinDistance;
    public float Spring;
    public Rigidbody? ConnectedBody;
    public bool AutoConfigureConnectedAnchor;
    public Vector3 Anchor;
    public Vector3 ConnectedAnchor;
  }

  private sealed class RefEq : IEqualityComparer<object>
  {
    public static readonly RefEq Instance = new();
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember);
  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AnyMember)
    ?? typeof(ZDOMan).GetField("m_instance", AnyMember);
  private static readonly FieldInfo? ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("m_instance", AnyMember)
    ?? typeof(ZNetScene).GetField("s_instance", AnyMember);
  private static readonly Type LocalizationType =
    Type.GetType("Localization, assembly_guiutils")
    ?? AccessTools.TypeByName("Localization")!;
  private static readonly FieldInfo? LocalizationInstanceField =
    LocalizationType.GetField("m_instance", AnyMember);
  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", AnyMember);
  private static readonly FieldInfo? HumanoidVisEquipmentField =
    typeof(Humanoid).GetField("m_visEquipment", AnyMember);
  private static readonly FieldInfo? ZdoViewZdoField =
    typeof(ZNetView).GetField("m_zdo", AnyMember);
  private static readonly FieldInfo? OnLanguageChangeField =
    LocalizationType.GetField("OnLanguageChange", AnyMember);
  private static readonly MethodInfo? ZdoIncreaseDataRevisionMethod =
    typeof(ZDO).GetMethod("IncreaseDataRevision", AnyMember);
  private static readonly PropertyInfo? ZdoDataRevisionProperty =
    typeof(ZDO).GetProperty("DataRevision", AnyMember);

  private static readonly MethodInfo SetupLocalizationMethod =
    typeof(RopeAnchorComponent).GetMethod("SetupLocalization", AnyMember)!;
  private static readonly MethodInfo GetParentZdoMethod =
    typeof(RopeAnchorComponent).GetMethod("GetParentZDO", AnyMember)!;
  private static readonly MethodInfo IsValidDockConnectionMethod =
    typeof(RopeAnchorComponent).GetMethod("IsValidDockConnection", AnyMember)!;
  private static readonly MethodInfo SetConnectedVehicleDockModeMethod =
    typeof(RopeAnchorComponent).GetMethod("SetConnectedVehicleDockMode", AnyMember)!;
  private static readonly MethodInfo RemoveRopeAtMethod =
    typeof(RopeAnchorComponent).GetMethod("RemoveRopeAt", AnyMember)!;
  private static readonly MethodInfo AttachRopeComponentMethod =
    typeof(RopeAnchorComponent).GetMethod(
      "AttachRope",
      AnyMember,
      null,
      new[] { typeof(RopeAnchorComponent), typeof(bool) },
      null)!;
  private static readonly MethodInfo CheckRopesMethod =
    typeof(RopeAnchorComponent).GetMethod("CheckRopes", AnyMember)!;
  private static readonly MethodInfo UpdateRopesFromZdoMethod =
    typeof(RopeAnchorComponent).GetMethod("UpdateRopesFromZDO", AnyMember)!;

  private static readonly FieldInfo RopesListField =
    typeof(RopeAnchorComponent).GetField("m_ropes", AnyMember)!;
  private static readonly FieldInfo UpdatingRopesListField =
    typeof(RopeAnchorComponent).GetField("m_updatingRopes", AnyMember)!;
  private static readonly FieldInfo ZdoDataRevisionField =
    typeof(RopeAnchorComponent).GetField("m_zdoDataRevision", AnyMember)!;
  private static readonly FieldInfo LastRopeCheckTimeField =
    typeof(RopeAnchorComponent).GetField("m_lastRopeCheckTime", AnyMember)!;

  private static readonly Dictionary<LineRenderer, FakeLineRendererState> LineStates = new(RefEq.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new(RefEq.Instance);
  private static readonly Dictionary<SpringJoint, FakeSpringJointState> SpringStates = new(RefEq.Instance);
  private static readonly Dictionary<ZDOID, ZNetView> InstancesByZdoId = new();
  private static readonly Dictionary<ZNetView, bool> ValidByView = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, bool> OwnerByView = new(RefEq.Instance);
  private static readonly List<(MessageHud.MessageType Type, string Text)> Messages = new();
  private static readonly List<ZDOID> CommittedDockZdoIds = new();
  private static readonly Dictionary<VehiclePiecesController, VehicleCustomConfig> ConfigByVehicle = new(RefEq.Instance);

  private static bool _fakeIsServer;
  private static uint _nextZdoId = 1000;
  private static int _zdoResetCount;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private readonly List<ZDO> _createdZdos = new();
  private Dictionary<ZDOID, ZDO> _zdoObjectsById = null!;

  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevZNetScene;
  private object? _prevLocalization;
  private object? _prevLocalPlayer;
  private ZdoWatchController? _prevZdoWatch;
  private ConfigEntry<float>? _prevDockHeight;
  private ConfigEntry<global::ValheimVehicles.Enums.VehiclePhysicsMode>? _prevDefaultPhysicsMode;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private string _tempCfgPath = string.Empty;
  private ZNetView _dummyNview = null!;
  private Player _player = null!;
  private GameObject _rightHandGo = null!;

  [SetUp]
  public void SetUp()
  {
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);

    LineStates.Clear();
    BoxSizes.Clear();
    SpringStates.Clear();
    InstancesByZdoId.Clear();
    ValidByView.Clear();
    OwnerByView.Clear();
    Messages.Clear();
    CommittedDockZdoIds.Clear();
    ConfigByVehicle.Clear();
    _createdZdos.Clear();
    _fakeIsServer = true;
    _nextZdoId = 1000;
    _zdoResetCount = 0;
    ResetStaticRopeAnchorState();

    _prevDockHeight = PrefabConfig.VehicleDockVerticalHeight;
    _prevDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;
    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_rope_anchor_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    PrefabConfig.VehicleDockVerticalHeight = cfg.Bind("Prefab", "VehicleDockVerticalHeight", 80f);
    PropulsionConfig.DefaultPhysicsMode = cfg.Bind("Propulsion", "DefaultPhysicsMode", global::ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);

    _harmony = new Harmony($"com.valheimvehicles.tests.ropeanchor.{Guid.NewGuid():N}");
    PatchMethod(AccessTools.Method(typeof(ZNet), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(IsServerPrefix));
    PatchMethod(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZDO), "SetSector"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.Reset)), nameof(ZdoResetPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetScene), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }), nameof(FindInstancePrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(IsValidPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(IsOwnerPrefix));
    PatchMethod(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Character), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Humanoid), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Humanoid), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Update"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "LateUpdate"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VisEquipment), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VisEquipment), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VisEquipment), "LateUpdate"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(WearNTear), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZNetView), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), "OnDestroy"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnDestroy"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.Awake)), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(LocalizePrefix));
    PatchMethod(AccessTools.Method(LocalizationType, "Initialize"), nameof(SkipPrefix));
    PatchAllMessageMethods(typeof(Character));
    PatchAllMessageMethods(typeof(Player));
    _harmony.Patch(
      AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) }),
      postfix: new HarmonyMethod(typeof(RopeAnchorComponentTests), nameof(EnsureSpringJointRigidbodyPostfix)));
    PatchMethod(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(NameToLayerPrefix));

    PatchMethod(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(LineEnabledGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(LineEnabledSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineWidthGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineWidthSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(LineMaterialGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(LineMaterialSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(LineTextureModeGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(LineTextureModeSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LineUseWorldSpaceGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LineUseWorldSpaceSetPrefix));
    PatchMethod(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }), nameof(LineSetPositionPrefix));

    PatchMethod(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxSizeGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxSizeSetPrefix));

    PatchMethod(AccessTools.PropertyGetter(typeof(SpringJoint), nameof(SpringJoint.maxDistance)), nameof(SpringMaxDistGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(SpringJoint), nameof(SpringJoint.maxDistance)), nameof(SpringMaxDistSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(SpringJoint), nameof(SpringJoint.minDistance)), nameof(SpringMinDistGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(SpringJoint), nameof(SpringJoint.minDistance)), nameof(SpringMinDistSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(SpringJoint), nameof(SpringJoint.spring)), nameof(SpringGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(SpringJoint), nameof(SpringJoint.spring)), nameof(SpringSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Joint), nameof(Joint.connectedBody)), nameof(SpringConnectedBodyGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Joint), nameof(Joint.connectedBody)), nameof(SpringConnectedBodySetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Joint), nameof(Joint.autoConfigureConnectedAnchor)), nameof(SpringAutoCfgGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Joint), nameof(Joint.autoConfigureConnectedAnchor)), nameof(SpringAutoCfgSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Joint), nameof(Joint.anchor)), nameof(SpringAnchorGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Joint), nameof(Joint.anchor)), nameof(SpringAnchorSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Joint), nameof(Joint.connectedAnchor)), nameof(SpringConnectedAnchorGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Joint), nameof(Joint.connectedAnchor)), nameof(SpringConnectedAnchorSetPrefix));

    PatchMethod(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.SetDockedMode), new[] { typeof(ZDOID) }), nameof(SetDockedModePrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.IsDocked)), nameof(IsDockedPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(VehicleManager), "Config"), nameof(ManagerConfigGetPrefix));

    _prevZNet = ZNetInstanceField?.GetValue(null);
    var fakeZNet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField?.SetValue(null, fakeZNet);

    _prevZdoMan = ZdoManInstanceField?.GetValue(null);
    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    _zdoObjectsById = new Dictionary<ZDOID, ZDO>();
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(fakeZdoMan, _zdoObjectsById);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(fakeZdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(fakeZdoMan, 100L);
    ZdoManInstanceField?.SetValue(null, fakeZdoMan);

    _prevZNetScene = ZNetSceneInstanceField?.GetValue(null);
    var fakeScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField?.SetValue(null, fakeScene);

    _prevLocalization = LocalizationInstanceField?.GetValue(null);
    var fakeLoc = RuntimeHelpers.GetUninitializedObject(LocalizationType);
    LocalizationInstanceField?.SetValue(null, fakeLoc);

    _prevZdoWatch = ZdoWatchController.Instance;
    var watchGo = new GameObject("ZdoWatchController");
    ZdoWatchController.Instance = watchGo.AddComponent<ZdoWatchController>();

    _prevLocalPlayer = PlayerLocalField?.GetValue(null);
    var playerGo = new GameObject("LocalPlayer");
    _player = playerGo.AddComponent<Player>();
    var vis = playerGo.AddComponent<VisEquipment>();
    _rightHandGo = new GameObject("RightHand");
    _rightHandGo.transform.position = new Vector3(1f, 2f, 3f);
    vis.m_rightHand = _rightHandGo.transform;
    HumanoidVisEquipmentField?.SetValue(_player, vis);
    PlayerLocalField?.SetValue(null, _player);

    var dummyGo = new GameObject("DummyNview");
    _dummyNview = dummyGo.AddComponent<ZNetView>();
  }

  [TearDown]
  public void TearDown()
  {
    ResetStaticRopeAnchorState();
    OnLanguageChangeField?.SetValue(null, null);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    ZdoWatchController.Instance = _prevZdoWatch!;
    PlayerLocalField?.SetValue(null, _prevLocalPlayer);
    LocalizationInstanceField?.SetValue(null, _prevLocalization);
    ZNetSceneInstanceField?.SetValue(null, _prevZNetScene);
    ZdoManInstanceField?.SetValue(null, _prevZdoMan);
    ZNetInstanceField?.SetValue(null, _prevZNet);

    PrefabConfig.VehicleDockVerticalHeight = _prevDockHeight!;
    PropulsionConfig.DefaultPhysicsMode = _prevDefaultPhysicsMode!;
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      try { File.Delete(_tempCfgPath); } catch { /* ignore */ }
    }

    LineStates.Clear();
    BoxSizes.Clear();
    SpringStates.Clear();
    InstancesByZdoId.Clear();
    ValidByView.Clear();
    OwnerByView.Clear();
    Messages.Clear();
    CommittedDockZdoIds.Clear();
    ConfigByVehicle.Clear();

    _harmony.UnpatchAll(_harmony.Id);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity.Dispose();
  }

  private void PatchMethod(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(RopeAnchorComponentTests), prefixName));
  }

  private void PatchAllMessageMethods(Type type)
  {
    foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
    {
      if (method.Name != "Message") continue;
      var parameters = method.GetParameters();
      if (parameters.Length >= 2 && parameters[0].ParameterType == typeof(MessageHud.MessageType) && parameters[1].ParameterType == typeof(string))
      {
        _harmony.Patch(method, prefix: new HarmonyMethod(typeof(RopeAnchorComponentTests), nameof(MessagePrefix)));
      }
    }
  }

  private static void ResetStaticRopeAnchorState()
  {
    RopeAnchorComponent.m_draggingRopeFrom = null;
    RopeAnchorComponent.m_draggingRopeTo = null;
    SetStaticString("AttachToText", "");
    SetStaticString("StartAttachText", "");
    SetStaticString("HaulingStartText", "");
    SetStaticString("UseKeyText", "");
    SetStaticString("HaulingStopText", "");
    var dockHover = typeof(RopeAnchorComponent).GetField("dockHoverItems", AnyMember)?.GetValue(null) as List<string>;
    dockHover?.Clear();
  }

  private static void SetStaticString(string fieldName, string value)
  {
    typeof(RopeAnchorComponent).GetField(fieldName, AnyMember)?.SetValue(null, value);
  }

  private static bool SkipPrefix() => false;
  private static bool IsServerPrefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool ZdoResetPrefix() { _zdoResetCount++; return false; }

  private static bool FindInstancePrefix(ZDO zdo, ref ZNetView? __result)
  {
    __result = zdo != null && InstancesByZdoId.TryGetValue(zdo.m_uid, out var nv) ? nv : null;
    return false;
  }

  private static bool IsValidPrefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidByView.TryGetValue(__instance, out var v) ? v : ZdoViewZdoField?.GetValue(__instance) != null;
    return false;
  }

  private static bool IsOwnerPrefix(ZNetView __instance, ref bool __result)
  {
    __result = OwnerByView.TryGetValue(__instance, out var o) ? o : true;
    return false;
  }

  private static bool LocalizePrefix(string text, ref string __result) { __result = text; return false; }

  private static bool MessagePrefix(MessageHud.MessageType type, string msg)
  {
    Messages.Add((type, msg));
    return false;
  }

  private static void EnsureSpringJointRigidbodyPostfix(GameObject __instance, Type componentType)
  {
    // Emulate Unity's [RequireComponent(typeof(Rigidbody))] on SpringJoint.
    if (componentType == typeof(SpringJoint) && __instance != null && __instance.GetComponent<Rigidbody>() == null)
    {
      __instance.AddComponent<Rigidbody>();
    }
  }

  private static bool NameToLayerPrefix(string layerName, ref int __result)
  {
    __result = layerName == "piece_nonsolid" ? 10 : 0;
    return false;
  }

  private static FakeLineRendererState GetLine(Renderer r)
  {
    var lr = (LineRenderer)r;
    if (!LineStates.TryGetValue(lr, out var state))
    {
      state = new FakeLineRendererState();
      LineStates[lr] = state;
    }
    return state;
  }

  private static bool LineEnabledGetPrefix(Renderer __instance, ref bool __result)
  {
    if (__instance is not LineRenderer) return true;
    __result = GetLine(__instance).Enabled;
    return false;
  }

  private static bool LineEnabledSetPrefix(Renderer __instance, bool value)
  {
    if (__instance is not LineRenderer) return true;
    GetLine(__instance).Enabled = value;
    return false;
  }

  private static bool LineWidthGetPrefix(LineRenderer __instance, ref float __result)
  {
    __result = GetLine(__instance).WidthMultiplier;
    return false;
  }

  private static bool LineWidthSetPrefix(LineRenderer __instance, float value)
  {
    GetLine(__instance).WidthMultiplier = value;
    return false;
  }

  private static bool LineMaterialGetPrefix(Renderer __instance, ref Material? __result)
  {
    if (__instance is not LineRenderer) return true;
    __result = GetLine(__instance).Material;
    return false;
  }

  private static bool LineMaterialSetPrefix(Renderer __instance, Material? value)
  {
    if (__instance is not LineRenderer) return true;
    GetLine(__instance).Material = value;
    return false;
  }

  private static bool LineTextureModeGetPrefix(LineRenderer __instance, ref LineTextureMode __result)
  {
    __result = GetLine(__instance).TextureMode;
    return false;
  }

  private static bool LineTextureModeSetPrefix(LineRenderer __instance, LineTextureMode value)
  {
    GetLine(__instance).TextureMode = value;
    return false;
  }

  private static bool LineUseWorldSpaceGetPrefix(LineRenderer __instance, ref bool __result)
  {
    __result = GetLine(__instance).UseWorldSpace;
    return false;
  }

  private static bool LineUseWorldSpaceSetPrefix(LineRenderer __instance, bool value)
  {
    GetLine(__instance).UseWorldSpace = value;
    return false;
  }

  private static bool LineSetPositionPrefix(LineRenderer __instance, int index, Vector3 position)
  {
    GetLine(__instance).Positions[index] = position;
    return false;
  }

  private static bool BoxSizeGetPrefix(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxSizes.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }

  private static bool BoxSizeSetPrefix(BoxCollider __instance, Vector3 value)
  {
    BoxSizes[__instance] = value;
    return false;
  }

  private static FakeSpringJointState GetSpring(Joint j)
  {
    var sj = (SpringJoint)j;
    if (!SpringStates.TryGetValue(sj, out var state))
    {
      state = new FakeSpringJointState();
      SpringStates[sj] = state;
    }
    return state;
  }

  private static bool SpringMaxDistGetPrefix(SpringJoint __instance, ref float __result) { __result = GetSpring(__instance).MaxDistance; return false; }
  private static bool SpringMaxDistSetPrefix(SpringJoint __instance, float value) { GetSpring(__instance).MaxDistance = value; return false; }
  private static bool SpringMinDistGetPrefix(SpringJoint __instance, ref float __result) { __result = GetSpring(__instance).MinDistance; return false; }
  private static bool SpringMinDistSetPrefix(SpringJoint __instance, float value) { GetSpring(__instance).MinDistance = value; return false; }
  private static bool SpringGetPrefix(SpringJoint __instance, ref float __result) { __result = GetSpring(__instance).Spring; return false; }
  private static bool SpringSetPrefix(SpringJoint __instance, float value) { GetSpring(__instance).Spring = value; return false; }
  private static bool SpringConnectedBodyGetPrefix(Joint __instance, ref Rigidbody? __result) { __result = __instance is SpringJoint ? GetSpring(__instance).ConnectedBody : null; return false; }
  private static bool SpringConnectedBodySetPrefix(Joint __instance, Rigidbody? value) { if (__instance is SpringJoint) GetSpring(__instance).ConnectedBody = value; return false; }
  private static bool SpringAutoCfgGetPrefix(Joint __instance, ref bool __result) { __result = __instance is SpringJoint && GetSpring(__instance).AutoConfigureConnectedAnchor; return false; }
  private static bool SpringAutoCfgSetPrefix(Joint __instance, bool value) { if (__instance is SpringJoint) GetSpring(__instance).AutoConfigureConnectedAnchor = value; return false; }
  private static bool SpringAnchorGetPrefix(Joint __instance, ref Vector3 __result) { __result = __instance is SpringJoint ? GetSpring(__instance).Anchor : Vector3.zero; return false; }
  private static bool SpringAnchorSetPrefix(Joint __instance, Vector3 value) { if (__instance is SpringJoint) GetSpring(__instance).Anchor = value; return false; }
  private static bool SpringConnectedAnchorGetPrefix(Joint __instance, ref Vector3 __result) { __result = __instance is SpringJoint ? GetSpring(__instance).ConnectedAnchor : Vector3.zero; return false; }
  private static bool SpringConnectedAnchorSetPrefix(Joint __instance, Vector3 value) { if (__instance is SpringJoint) GetSpring(__instance).ConnectedAnchor = value; return false; }

  private static readonly Dictionary<VehicleManager, VehicleCustomConfig> ConfigByManager = new(RefEq.Instance);
  private static readonly Dictionary<VehicleManager, bool> DockedByManager = new(RefEq.Instance);

  private static bool SetDockedModePrefix(VehicleManager __instance, ZDOID controllingZdoId)
  {
    CommittedDockZdoIds.Add(controllingZdoId);
    if (ConfigByManager.TryGetValue(__instance, out var cfg))
    {
      cfg.DockZdoId = controllingZdoId;
    }
    return false;
  }

  private static bool IsDockedPrefix(VehicleManager __instance, ref bool __result)
  {
    __result = DockedByManager.TryGetValue(__instance, out var docked) && docked;
    return false;
  }

  private static bool ManagerConfigGetPrefix(VehicleManager __instance, ref VehicleCustomConfig __result)
  {
    if (!ConfigByManager.TryGetValue(__instance, out var cfg))
    {
      cfg = (VehicleCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(VehicleCustomConfig));
      ConfigByManager[__instance] = cfg;
    }
    __result = cfg;
    return false;
  }

  private ZDO CreateZdo(uint? id = null)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(100L, id ?? _nextZdoId++);
    _zdoObjectsById[zdo.m_uid] = zdo;
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (RopeAnchorComponent Anchor, ZNetView Nview, ZDO Zdo, LineRenderer Line, Transform AttachPoint, WearNTear Wnt) CreateAnchor(
    string name = "RopeAnchor",
    bool isOwner = true,
    bool isValid = true,
    Transform? parent = null,
    Vector3? position = null,
    bool addWearNTear = true)
  {
    var go = new GameObject(name);
    if (parent != null) go.transform.SetParent(parent);
    if (position.HasValue) go.transform.position = position.Value;

    var attachGo = new GameObject("attachpoint");
    attachGo.transform.SetParent(go.transform);
    attachGo.transform.localPosition = Vector3.zero;

    var lr = go.AddComponent<LineRenderer>();
    var nv = go.AddComponent<ZNetView>();
    var zdo = CreateZdo();
    ZdoViewZdoField?.SetValue(nv, zdo);
    InstancesByZdoId[zdo.m_uid] = nv;
    ValidByView[nv] = isValid;
    OwnerByView[nv] = isOwner;

    WearNTear? wnt = null;
    if (addWearNTear)
    {
      wnt = go.AddComponent<WearNTear>();
    }

    var anchor = go.AddComponent<RopeAnchorComponent>();
    _unity.Lifecycle.FlushPendingStarts();
    return (anchor, nv, zdo, lr, attachGo.transform, wnt!);
  }

  private (GameObject VehicleGo, VehiclePiecesController Pieces, VehicleManager Manager, VehicleMovementController Movement) CreateVehicle(
    string name = "VehicleRoot",
    bool isDocked = false,
    bool withMovement = true,
    bool withRigidbody = false)
  {
    var go = new GameObject(name);
    if (withRigidbody) go.AddComponent<Rigidbody>();
    var pieces = go.AddComponent<VehiclePiecesController>();
    var manager = go.AddComponent<VehicleManager>();
    pieces.Manager = manager;
    var cfg = (VehicleCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(VehicleCustomConfig));
    ConfigByManager[manager] = cfg;
    ConfigByVehicle[pieces] = cfg;
    DockedByManager[manager] = isDocked;

    VehicleMovementController? movement = null;
    if (withMovement)
    {
      movement = go.AddComponent<VehicleMovementController>();
      pieces.MovementController = movement;
    }

    return (go, pieces, manager, movement!);
  }

  private static System.Collections.IList GetRopesList(RopeAnchorComponent anchor) =>
    (System.Collections.IList)RopesListField.GetValue(anchor)!;

  private static System.Collections.IList GetUpdatingRopesList(RopeAnchorComponent anchor) =>
    (System.Collections.IList)UpdatingRopesListField.GetValue(anchor)!;

  private static byte[] EncodeRopeConnectionsV2(params (int id, byte index)[] targets)
  {
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);
    writer.Write((byte)2);
    foreach (var (id, index) in targets)
    {
      writer.Write(id);
      writer.Write(index);
    }
    return ms.ToArray();
  }

  private static byte[] EncodeRopeConnectionsV1(params (ZDOID zdoid, byte index)[] targets)
  {
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);
    writer.Write((byte)1);
    foreach (var (zdoid, index) in targets)
    {
      writer.Write(zdoid.UserID);
      writer.Write(zdoid.ID);
      writer.Write(index);
    }
    return ms.ToArray();
  }

  private static void BumpDataRevision(ZDO zdo)
  {
    if (ZdoIncreaseDataRevisionMethod != null)
    {
      ZdoIncreaseDataRevisionMethod.Invoke(zdo, null);
      return;
    }
    var current = (uint)(ZdoDataRevisionProperty?.GetValue(zdo) ?? 0u);
    ZdoDataRevisionProperty?.SetValue(zdo, current + 1u);
  }

  [Test]
  public void Awake_WithoutWearNTear_ResetsZdoAndDestroysComponent()
  {
    var (anchor, _, _, _, _, _) = CreateAnchor(addWearNTear: false);

    Assert.That(_zdoResetCount, Is.EqualTo(1));
    Assert.That(anchor == null, Is.True);
  }

  [Test]
  public void Awake_WithWearNTear_WiresDestroyCallbackLoadsZdoAndLocalizes()
  {
    var existingGo = new GameObject("ExistingAnchor");
    var attach = new GameObject("attachpoint");
    attach.transform.SetParent(existingGo.transform);
    existingGo.AddComponent<LineRenderer>();
    var nv = existingGo.AddComponent<ZNetView>();
    var zdo = CreateZdo();
    zdo.Set(VehicleZdoVars.RopeConnections, EncodeRopeConnectionsV2((42, 1)));
    ZdoViewZdoField?.SetValue(nv, zdo);
    var wnt = existingGo.AddComponent<WearNTear>();

    var anchor = existingGo.AddComponent<RopeAnchorComponent>();
    _unity.Lifecycle.FlushPendingStarts();

    Assert.That(anchor.AnchorTransform, Is.SameAs(existingGo.transform));
    Assert.That(anchor.AttachPoint, Is.SameAs(attach.transform));
    Assert.That(GetRopesList(anchor).Count, Is.EqualTo(1));
    Assert.That(anchor.GetHoverName(), Is.EqualTo(""));
    Assert.That(anchor.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(anchor.UseItem(_player, null!), Is.False);
    Assert.That(anchor.GetHoverText(), Does.Contain("$mb_rope_anchor_attach"));
    Assert.That(anchor.GetHoverText(), Does.Contain("$valheim_vehicles_haul_vehicle_start"));

    // Invoking wnt.m_onDestroyed tears down all ropes
    wnt.m_onDestroyed();
    Assert.That(GetRopesList(anchor).Count, Is.EqualTo(0));

    // SetupLocalization when Localization.instance == null is a safe no-op
    LocalizationInstanceField?.SetValue(null, null);
    SetupLocalizationMethod.Invoke(null, null);
    LocalizationInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(LocalizationType));

    // Language change fires cleanly before destroy and unsubscribes on destroy
    var langDelegate = OnLanguageChangeField?.GetValue(null) as Action;
    Assert.That(langDelegate, Is.Not.Null);
    Assert.DoesNotThrow(() => langDelegate!.Invoke());

    UnityEngine.Object.Destroy(anchor);
    var afterDestroyDelegate = OnLanguageChangeField?.GetValue(null) as Action;
    Assert.That(afterDestroyDelegate, Is.Null);
  }

  [Test]
  public void Start_AndIsDockAnchor_ComputeDistanceForStandardAndDockAnchors()
  {
    var (std, _, _, _, _, _) = CreateAnchor("RegularAnchor");
    Assert.That(std.IsDockAnchor(), Is.False);
    Assert.That(std.m_maxRopeDistance, Is.EqualTo(RopeAnchorCore.DefaultMaxRopeDistance));

    var (dock, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    Assert.That(dock.IsDockAnchor(), Is.True);
    Assert.That(dock.m_maxRopeDistance, Is.EqualTo(80f));

    UnityEngine.Object.Destroy(dock.gameObject);
    Assert.That(dock.IsDockAnchor(), Is.False);
  }

  [Test]
  public void HoverText_CoversStandardHaulingAndDockStates()
  {
    var (anchor, _, _, line, _, _) = CreateAnchor("NormalAnchor");

    Assert.That(anchor.GetHoverText(), Does.Contain("$mb_rope_anchor_attach"));

    RopeAnchorComponent.m_draggingRopeTo = anchor.gameObject;
    Assert.That(anchor.GetHoverText(), Does.Contain("$mb_rope_anchor_attach_to"));
    RopeAnchorComponent.m_draggingRopeTo = null;

    anchor.isHauling = true;
    Assert.That(anchor.GetHoverText(), Does.Contain("$valheim_vehicles_haul_vehicle_stop"));
    anchor.isHauling = false;

    // Dock anchor on undocked vehicle -> empty action text, disconnected description
    var (vehGo, vehPieces, vehManager, _) = CreateVehicle(isDocked: false);
    var (vehDock, _, _, vehDockLine, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: vehGo.transform);
    Assert.That(vehDock.GetDockActionText(), Is.EqualTo(""));
    Assert.That(vehDock.GetCurrentStatusDescriptionText(), Is.EqualTo("$valheim_vehicles_status_dock_disconnected_desc"));
    Assert.That(vehDock.GetHoverText(), Is.EqualTo("$valheim_vehicles_status_dock_disconnected_desc"));

    // Dock anchor on docked vehicle -> disconnect action, connected description
    DockedByManager[vehManager] = true;
    Assert.That(vehDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_disconnect"));
    Assert.That(vehDock.GetCurrentStatusDescriptionText(), Is.EqualTo("$valheim_vehicles_status_dock_connected_desc"));
    Assert.That(vehDock.GetHoverText(), Does.Contain("$valheim_vehicles_action_next_action"));

    // Land dock anchor states
    var (landDock, _, _, landLine, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    Assert.That(landDock.GetCurrentStatusDescriptionText(), Is.EqualTo("$valheim_vehicles_status_dock_use_desc"));
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_cancel"));

    // Land dock with rope disabled and dragging to vehicle
    RopeAnchorComponent.m_draggingRopeTo = vehDock.gameObject;
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_connect"));

    // Land dock with rope enabled and dragging to vehicle
    LineStates[landLine].Enabled = true;
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_dock_attach_to"));
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_connect"));

    // Land dock with rope enabled and dragging from self
    RopeAnchorComponent.m_draggingRopeTo = null;
    RopeAnchorComponent.m_draggingRopeFrom = landDock;
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_cancel"));

    // Land dock with rope enabled and no drag target or source
    RopeAnchorComponent.m_draggingRopeFrom = null;
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_dock_attach_to"));

    // Land dock with attached rope shows disconnect (client mode so unregistered synthetic ID 77 is retained)
    _fakeIsServer = false;
    landDock.ApplySerializedRopes(new[] { new RopeAttachmentTarget(77, 0) });
    _fakeIsServer = true;
    Assert.That(landDock.GetDockActionText(), Does.Contain("$valheim_vehicles_action_disconnect"));
    Assert.That(landDock.WithYellowBoldStatusText("OK"), Is.EqualTo($"[{ModTranslations.WithBoldText("OK", "yellow")}]"));
  }

  [Test]
  public void ToggleHaulingVehicle_AndStopHauling_UpdateAnchorAndMovementController()
  {
    var (vehGo, vehPieces, _, movement) = CreateVehicle(withMovement: true);
    var (anchor, _, _, line, _, _) = CreateAnchor("HaulAnchor", parent: vehGo.transform);

    // Non-player user toggles hauling flag without touching movement controller
    var nonPlayerGo = new GameObject("Npc");
    var npc = nonPlayerGo.AddComponent<Humanoid>();
    anchor.ToggleHaulingVehicle(npc);
    Assert.That(anchor.isHauling, Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.SameAs(anchor));
    Assert.That(LineStates[line].Enabled, Is.True);
    Assert.That(movement.isPlayerHaulingVehicle, Is.False);

    // StopHauling resets state
    anchor.StopHauling();
    Assert.That(anchor.isHauling, Is.False);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);
    Assert.That(LineStates[line].Enabled, Is.False);

    // Player user toggles on & off with VehicleMovementController
    anchor.ToggleHaulingVehicle(_player);
    Assert.That(anchor.isHauling, Is.True);
    Assert.That(movement.isPlayerHaulingVehicle, Is.True);
    Assert.That(movement.HaulingPlayer, Is.SameAs(_player));
    Assert.That(movement.HaulingRopeComponent, Is.SameAs(anchor));

    anchor.ToggleHaulingVehicle(_player);
    Assert.That(anchor.isHauling, Is.False);
    Assert.That(movement.isPlayerHaulingVehicle, Is.False);
    Assert.That(movement.HaulingPlayer, Is.Null);
    Assert.That(movement.HaulingRopeComponent, Is.Null);

    // Anchor with no VehiclePiecesController returns cleanly
    var (freeAnchor, _, _, _, _, _) = CreateAnchor("FreeAnchor");
    freeAnchor.ToggleHaulingVehicle(_player);
    Assert.That(freeAnchor.isHauling, Is.True);

    // Anchor on vehicle with null MovementController returns cleanly
    var (vehNoMoveGo, _, _, _) = CreateVehicle(withMovement: false);
    var (noMoveAnchor, _, _, _, _, _) = CreateAnchor("NoMoveAnchor", parent: vehNoMoveGo.transform);
    noMoveAnchor.ToggleHaulingVehicle(_player);
    Assert.That(noMoveAnchor.isHauling, Is.True);
  }

  [Test]
  public void AddDockPoint_AndRemoveAllRopes_ValidateAndManageRopes()
  {
    var (dockA, _, zdoA, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    var (dockB, _, zdoB, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    var (normal, _, _, _, _, _) = CreateAnchor("NormalAnchor");

    // Null guard
    dockA.AddDockPoint(null!);
    Assert.That(GetRopesList(dockA).Count, Is.EqualTo(0));

    // Wrong type logs error and does not attach
    dockA.AddDockPoint(normal);
    Assert.That(GetRopesList(dockA).Count, Is.EqualTo(0));

    // Pre-existing rope is destroyed before attaching (use client mode so CheckRopes doesn't prune unregistered ZDO id 555)
    _fakeIsServer = false;
    dockA.ApplySerializedRopes(new[] { new RopeAttachmentTarget(555, 0) });
    Assert.That(GetRopesList(dockA).Count, Is.EqualTo(1));
    _fakeIsServer = true;
    dockA.AddDockPoint(dockB);
    Assert.That(GetRopesList(dockA).Count, Is.EqualTo(1));
    var idB = ZdoWatchController.Instance.GetOrCreatePersistentID(zdoB);
    Assert.That(dockA.GetRopeTargets()[0].Id, Is.EqualTo(idB));

    // RemoveAllRopes skips null entries safely
    GetRopesList(dockA).Add(null);
    dockA.RemoveAllRopes();
    Assert.That(GetRopesList(dockA).Count, Is.EqualTo(0));
  }

  [Test]
  public void HandleDisconnectOnOtherRope_HandlesInvalidAndValidZdos()
  {
    var (vehGo, vehPieces, vehManager, _) = CreateVehicle(isDocked: true);
    var (landDock, _, landZdo, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    landDock.ApplySerializedRopes(new[] { new RopeAttachmentTarget(88, 0) });

    // None ZDOID -> false
    ConfigByManager[vehManager].DockZdoId = ZDOID.None;
    Assert.That(landDock.HandleDisconnectOnOtherRope(vehPieces), Is.False);

    // Valid ZDOID -> removes ropes on other anchor and returns true
    ConfigByManager[vehManager].DockZdoId = landZdo.m_uid;
    Assert.That(landDock.HandleDisconnectOnOtherRope(vehPieces), Is.True);
    Assert.That(GetRopesList(landDock).Count, Is.EqualTo(0));
  }

  [Test]
  public void HandleDockAnchorInteract_CoversAllBranches()
  {
    var (vehGo, vehPieces, vehManager, _) = CreateVehicle(isDocked: false);
    var (vehDock, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: vehGo.transform);
    var (landDockA, _, landZdoA, landLineA, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    var (landDockB, _, landZdoB, landLineB, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");

    // Undocked vehicle dock -> false
    Assert.That(vehDock.Interact(_player, false, false), Is.False);

    // Docked vehicle dock with valid land dock disconnects and returns true
    DockedByManager[vehManager] = true;
    ConfigByManager[vehManager].DockZdoId = landZdoA.m_uid;
    Assert.That(vehDock.Interact(_player, false, false), Is.True);
    Assert.That(CommittedDockZdoIds, Contains.Item(ZDOID.None));

    // Docked vehicle dock where HandleDisconnectOnOtherRope clears DockZdoId to None returns early
    ConfigByManager[vehManager].DockZdoId = ZDOID.None;
    Assert.That(vehDock.Interact(_player, false, false), Is.True);

    // Alt on land dock -> true without changing drag
    Assert.That(landDockA.Interact(_player, false, true), Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);

    // Start dragging
    Assert.That(landDockA.Interact(_player, false, false), Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.SameAs(landDockA));
    Assert.That(LineStates[landLineA].Enabled, Is.True);

    // Hold cancels drag
    Assert.That(landDockA.Interact(_player, true, false), Is.False);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);
    Assert.That(LineStates[landLineA].Enabled, Is.False);

    // Drag from A to self with null draggingRopeTo cancels
    landDockA.Interact(_player, false, false);
    RopeAnchorComponent.m_draggingRopeTo = null;
    Assert.That(landDockA.Interact(_player, false, false), Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);

    // Drag from A to B (different dock) calls AttachRope
    landDockA.Interact(_player, false, false);
    Assert.That(landDockB.Interact(_player, false, false), Is.True);
    Assert.That(GetRopesList(landDockA).Count, Is.EqualTo(1));
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);
    Assert.That(LineStates[landLineA].Enabled, Is.False);
    Assert.That(LineStates[landLineB].Enabled, Is.False);

    // Interact when m_ropes.Count > 0 destroys all ropes
    Assert.That(landDockA.Interact(_player, false, false), Is.True);
    Assert.That(GetRopesList(landDockA).Count, Is.EqualTo(0));

    // Drag from A to target vehicle GameObject via m_draggingRopeTo
    var (veh2Go, veh2Pieces, veh2Manager, _) = CreateVehicle(isDocked: false);
    var veh2Nv = veh2Go.AddComponent<ZNetView>();
    var veh2Zdo = CreateZdo();
    ZdoViewZdoField?.SetValue(veh2Nv, veh2Zdo);
    ValidByView[veh2Nv] = true;
    landDockA.Interact(_player, false, false);
    RopeAnchorComponent.m_draggingRopeTo = veh2Go;
    Assert.That(landDockA.Interact(_player, false, false), Is.True);
    Assert.That(GetRopesList(landDockA).Count, Is.EqualTo(1));
    Assert.That(CommittedDockZdoIds, Contains.Item(landZdoA.m_uid));
  }

  [Test]
  public void Interact_StandardAnchor_CoversDragAttachHaulCancelAndSelfGuard()
  {
    var (a, _, zdoA, lineA, _, _) = CreateAnchor("AnchorA");
    var (b, _, zdoB, lineB, _, _) = CreateAnchor("AnchorB");

    // Start dragging from A
    Assert.That(a.Interact(_player, false, false), Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.SameAs(a));
    Assert.That(LineStates[lineA].Enabled, Is.True);

    // Hold cancels drag
    Assert.That(a.Interact(_player, true, false), Is.False);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);
    Assert.That(LineStates[lineA].Enabled, Is.False);

    // Alt toggles hauling on, then plain Interact toggles hauling off
    Assert.That(a.Interact(_player, false, true), Is.True);
    Assert.That(a.isHauling, Is.True);
    Assert.That(a.Interact(_player, false, false), Is.True);
    Assert.That(a.isHauling, Is.False);

    // Same object drag-from and drag-to cancels both
    a.Interact(_player, false, false);
    RopeAnchorComponent.m_draggingRopeTo = a.gameObject;
    Assert.That(a.Interact(_player, false, false), Is.True);
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);
    Assert.That(RopeAnchorComponent.m_draggingRopeTo, Is.Null);
    Assert.That(LineStates[lineA].Enabled, Is.False);

    // Drag from A and interact with B attaches rope from A to B
    a.Interact(_player, false, false);
    Assert.That(b.Interact(_player, false, false), Is.True);
    Assert.That(GetRopesList(a).Count, Is.EqualTo(1));
    Assert.That(RopeAnchorComponent.m_draggingRopeFrom, Is.Null);

    // Self-attach guard inside AttachRope(RopeAnchorComponent, bool)
    var countBefore = GetRopesList(a).Count;
    AttachRopeComponentMethod.Invoke(a, new object[] { a, true });
    Assert.That(GetRopesList(a).Count, Is.EqualTo(countBefore));

    // Toggle off existing rope by attaching to B again
    a.Interact(_player, false, false);
    b.Interact(_player, false, false);
    Assert.That(GetRopesList(a).Count, Is.EqualTo(0));

    // Drag from A to a Karve(Clone) with child attachment points picks closest index
    var karveGo = new GameObject("Karve(Clone)");
    var karveNv = karveGo.AddComponent<ZNetView>();
    var karveZdo = CreateZdo();
    ZdoViewZdoField?.SetValue(karveNv, karveZdo);
    ValidByView[karveNv] = true;
    var mastGo = new GameObject("mastrope");
    var ropesGo = new GameObject("ropes");
    var shipGo = new GameObject("ship");
    shipGo.transform.SetParent(karveGo.transform);
    ropesGo.transform.SetParent(shipGo.transform);
    mastGo.transform.SetParent(ropesGo.transform);
    mastGo.transform.position = _player.transform.position + new Vector3(0f, 0f, 1f);

    a.Interact(_player, false, false);
    RopeAnchorComponent.m_draggingRopeTo = karveGo;
    Assert.That(a.Interact(_player, false, false), Is.True);
    Assert.That(GetRopesList(a).Count, Is.EqualTo(1));
  }

  [Test]
  public void AttachRope_GuardsNullInvalidTwoVehiclesAndExistingDockRope()
  {
    var attachGameObjectMethod = typeof(RopeAnchorComponent).GetMethod(
      "AttachRope",
      AnyMember,
      null,
      new[] { typeof(GameObject), typeof(byte), typeof(bool) },
      null)!;

    var (veh1Go, _, _, _) = CreateVehicle();
    var (veh2Go, _, _, _) = CreateVehicle();
    var (dock1, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: veh1Go.transform);
    var (dock2, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: veh2Go.transform);

    // Null target
    attachGameObjectMethod.Invoke(dock1, new object?[] { null, (byte)0, true });
    Assert.That(GetRopesList(dock1).Count, Is.EqualTo(0));

    // Invalid ZNetView target
    var invalidGo = new GameObject("InvalidTarget");
    var invalidNv = invalidGo.AddComponent<ZNetView>();
    ValidByView[invalidNv] = false;
    attachGameObjectMethod.Invoke(dock1, new object[] { invalidGo, (byte)0, true });
    Assert.That(GetRopesList(dock1).Count, Is.EqualTo(0));

    // Two vehicles attempting to dock -> destroys existing dock rope first, shows message, and aborts
    _fakeIsServer = false;
    dock1.ApplySerializedRopes(new[] { new RopeAttachmentTarget(999, 0) });
    Assert.That(GetRopesList(dock1).Count, Is.EqualTo(1));
    _fakeIsServer = true;
    attachGameObjectMethod.Invoke(dock1, new object[] { dock2.gameObject, (byte)0, true });
    Assert.That(GetRopesList(dock1).Count, Is.EqualTo(0));
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Text, Does.Contain("Anchoring two vehicles"));
  }

  [Test]
  public void SerializedAndLoadedRopes_GetApplyAndFallbackToZdo()
  {
    var (anchor, _, zdo, _, _, _) = CreateAnchor("SerializeAnchor");
    zdo.Set(VehicleZdoVars.RopeConnections, EncodeRopeConnectionsV2((12, 2), (34, 1)));

    // Simulate unhydrated instance (clear runtime ropes) -> falls back to ZDO
    anchor.RemoveAllRopes();
    var fromZdo = anchor.GetSerializedRopeTargets();
    Assert.That(fromZdo, Has.Count.EqualTo(2));
    Assert.That(fromZdo[0], Is.EqualTo(new RopeAttachmentTarget(12, 2)));
    Assert.That(fromZdo[1], Is.EqualTo(new RopeAttachmentTarget(34, 1)));

    // ApplySerializedRopes replaces existing ropes (run as client so unregistered synthetic IDs are kept)
    _fakeIsServer = false;
    anchor.ApplySerializedRopes(new[] { new RopeAttachmentTarget(99, 3) });
    Assert.That(anchor.GetSerializedRopeTargets(), Is.EqualTo(new[] { new RopeAttachmentTarget(99, 3) }));

    // ApplySerializedRopes(null) clears ropes and persists empty array
    anchor.ApplySerializedRopes(null);
    Assert.That(GetRopesList(anchor).Count, Is.EqualTo(0));

    // ApplyLoadedRopes(null/empty) is a no-op
    anchor.ApplySerializedRopes(new[] { new RopeAttachmentTarget(50, 0) });
    anchor.ApplyLoadedRopes(null);
    Assert.That(GetRopesList(anchor).Count, Is.EqualTo(1));
    anchor.ApplyLoadedRopes(Array.Empty<RopeAttachmentTarget>());
    Assert.That(GetRopesList(anchor).Count, Is.EqualTo(1));

    // ApplyLoadedRopes(non-empty) replaces ropes
    anchor.ApplyLoadedRopes(new[] { new RopeAttachmentTarget(60, 1), new RopeAttachmentTarget(61, 2) });
    Assert.That(anchor.GetRopeTargets(), Has.Count.EqualTo(2));
  }

  [Test]
  public void LateUpdate_SyncsFromZdoUpdatesDraggedRopeChecksAndBreaksRopes()
  {
    // Null m_nview returns early
    var (noNvAnchor, _, _, _, _, _) = CreateAnchor("NoNvAnchor");
    noNvAnchor.m_nview = null!;
    Assert.DoesNotThrow(() => noNvAnchor.LateUpdate());

    // Non-owner syncs ropes from ZDO when DataRevision changes (v2 + v1 + malformed)
    var (clientAnchor, _, clientZdo, clientLine, _, _) = CreateAnchor("ClientAnchor", isOwner: false);
    clientAnchor.ApplySerializedRopes(new[] { new RopeAttachmentTarget(1, 0) });
    ZdoDataRevisionField.SetValue(clientAnchor, (uint)0);
    var v1TargetZdo = CreateZdo();
    var v1TargetPid = ZdoWatchController.Instance.GetOrCreatePersistentID(v1TargetZdo);
    clientZdo.Set(VehicleZdoVars.RopeConnections, EncodeRopeConnectionsV2((2, 0)));
    BumpDataRevision(clientZdo);
    clientAnchor.LateUpdate();
    Assert.That(clientAnchor.GetRopeTargets(), Is.EqualTo(new[] { new RopeAttachmentTarget(2, 0) }));

    // v1 ZDOID format via GetRopeTarget (existing and missing ZDO)
    clientZdo.Set(VehicleZdoVars.RopeConnections, EncodeRopeConnectionsV1((v1TargetZdo.m_uid, 0)));
    BumpDataRevision(clientZdo);
    clientAnchor.LateUpdate();
    Assert.That(clientAnchor.GetRopeTargets()[0].Id, Is.EqualTo(v1TargetPid));

    var missingId = new ZDOID(777L, 888U);
    Assert.That(RopeAnchorComponent.GetRopeTarget(missingId), Is.EqualTo(ZdoUtils.ZdoIdToId(missingId)));

    // Malformed bytes in ZDO are swallowed cleanly
    clientZdo.Set(VehicleZdoVars.RopeConnections, new byte[] { 2, 1, 2 });
    UpdateRopesFromZdoMethod.Invoke(clientAnchor, null);

    // Dragging line enabled with m_draggingRopeTo (known prefab and missing child)
    var targetGo = new GameObject("Karve(Clone)");
    targetGo.transform.position = new Vector3(10f, 0f, 0f);
    var targetNv = targetGo.AddComponent<ZNetView>();
    var targetZdo = CreateZdo();
    ZdoViewZdoField?.SetValue(targetNv, targetZdo);
    ValidByView[targetNv] = true;
    LineStates[clientLine].Enabled = true;
    RopeAnchorComponent.m_draggingRopeTo = targetGo;
    clientAnchor.isHauling = false;
    clientAnchor.LateUpdate();
    Assert.That(LineStates[clientLine].Positions[1], Is.EqualTo(targetGo.transform.position));

    // Dragging line while hauling uses player right hand
    clientAnchor.isHauling = true;
    clientAnchor.LateUpdate();
    Assert.That(LineStates[clientLine].Positions[1], Is.EqualTo(_rightHandGo.transform.position));
    LineStates[clientLine].Enabled = false;
    RopeAnchorComponent.m_draggingRopeTo = null;
    clientAnchor.isHauling = false;

    // Periodic CheckRopes trigger + server removing missing ZDO + SpringJoint setup + local space rope + updating rope break
    var (ownerAnchor, _, ownerZdo, _, _, _) = CreateAnchor("OwnerAnchor", isOwner: true, position: Vector3.zero);
    var (rbRootGo, _, _, _) = CreateVehicle(withRigidbody: true);
    rbRootGo.transform.position = new Vector3(5f, 0f, 0f);
    var (rbTarget, _, rbTargetZdo, _, _, _) = CreateAnchor("RbTarget", parent: rbRootGo.transform, position: new Vector3(5f, 0f, 0f));
    var rbTargetPid = ZdoWatchController.Instance.GetOrCreatePersistentID(rbTargetZdo);
    InstancesByZdoId[rbTargetZdo.m_uid] = rbTarget.m_nview;
    ZdoWatchController.Instance.HandleRegisterPersistentId(rbTargetZdo);

    // Also create a missing ZDO id on server -> removed by CheckRopes
    ownerAnchor.ApplySerializedRopes(new[]
    {
      new RopeAttachmentTarget(999999, 0),
      new RopeAttachmentTarget(rbTargetPid, 0)
    });

    // Time > 2s triggers CheckRopes inside LateUpdate
    LastRopeCheckTimeField.SetValue(ownerAnchor, -10f);
    ownerAnchor.LateUpdate();

    Assert.That(GetRopesList(ownerAnchor).Count, Is.EqualTo(1));
    Assert.That(GetUpdatingRopesList(ownerAnchor).Count, Is.EqualTo(1));

    // Check SpringJoint was configured
    Assert.That(SpringStates.Count, Is.GreaterThanOrEqualTo(1));
    foreach (var state in SpringStates.Values)
    {
      Assert.That(state.Spring, Is.EqualTo(10000f));
      Assert.That(state.MinDistance, Is.EqualTo(0f));
      Assert.That(state.MaxDistance, Is.EqualTo(RopeAnchorCore.ComputeSpringMaxDistance(5f)).Within(1e-3f));
    }

    // Within slack distance: LateUpdate updates positions
    ownerAnchor.LateUpdate();

    // Move target beyond break slack distance -> owner removes rope
    rbTarget.transform.position = new Vector3(50f, 0f, 0f);
    ownerAnchor.LateUpdate();
    Assert.That(GetUpdatingRopesList(ownerAnchor).Count, Is.EqualTo(0));
    Assert.That(GetRopesList(ownerAnchor).Count, Is.EqualTo(0));

    // Local space rope branch (same parent, no Rigidbody)
    var sharedParent = new GameObject("SharedParent");
    var (localA, _, _, _, _, _) = CreateAnchor("LocalA", parent: sharedParent.transform, position: Vector3.zero);
    var (localB, _, localBZdo, _, _, _) = CreateAnchor("LocalB", parent: sharedParent.transform, position: new Vector3(2f, 0f, 0f));
    var localBPid = ZdoWatchController.Instance.GetOrCreatePersistentID(localBZdo);
    InstancesByZdoId[localBZdo.m_uid] = localB.m_nview;
    ZdoWatchController.Instance.HandleRegisterPersistentId(localBZdo);
    localA.ApplySerializedRopes(new[] { new RopeAttachmentTarget(localBPid, 0) });
    CheckRopesMethod.Invoke(localA, null);
    Assert.That(GetUpdatingRopesList(localA).Count, Is.EqualTo(0));

    // Destroyed ropeTarget inside m_updatingRopes is pruned cleanly (use distinct parents so it enters m_updatingRopes)
    var pruneParentA = new GameObject("PruneParentA");
    var pruneParentB = new GameObject("PruneParentB");
    pruneParentB.AddComponent<Rigidbody>();
    var (pruneA, _, _, _, _, _) = CreateAnchor("PruneA", isOwner: false, parent: pruneParentA.transform, position: Vector3.zero);
    var (pruneB, _, pruneBZdo, _, _, _) = CreateAnchor("PruneB", parent: pruneParentB.transform, position: new Vector3(3f, 0f, 0f));
    var pruneBPid = ZdoWatchController.Instance.GetOrCreatePersistentID(pruneBZdo);
    InstancesByZdoId[pruneBZdo.m_uid] = pruneB.m_nview;
    ZdoWatchController.Instance.HandleRegisterPersistentId(pruneBZdo);
    pruneA.ApplySerializedRopes(new[] { new RopeAttachmentTarget(pruneBPid, 0) });
    // Ensure rope is tracked in m_updatingRopes (pruneA and pruneB have different parents and no Rigidbody)
    Assert.That(GetUpdatingRopesList(pruneA).Count, Is.EqualTo(1));
    UnityEngine.Object.Destroy(pruneB.gameObject);
    pruneA.LateUpdate();
    Assert.That(GetUpdatingRopesList(pruneA).Count, Is.EqualTo(0));

    // Client does not remove missing ZDO target on CheckRopes
    _fakeIsServer = false;
    var (clientKeep, _, _, _, _, _) = CreateAnchor("ClientKeep", isOwner: false);
    clientKeep.ApplySerializedRopes(new[] { new RopeAttachmentTarget(888888, 0) });
    CheckRopesMethod.Invoke(clientKeep, null);
    Assert.That(GetRopesList(clientKeep).Count, Is.EqualTo(1));
  }

  [Test]
  public void PrivateHelpers_GuardNullAndValidateDockConnections()
  {
    var (veh1Go, veh1Pieces, veh1Manager, _) = CreateVehicle();
    var (veh2Go, veh2Pieces, veh2Manager, _) = CreateVehicle();
    var (dockOnVeh1, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: veh1Go.transform);
    var (dockOnVeh2, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)", parent: veh2Go.transform);
    var (landDock, _, _, _, _, _) = CreateAnchor($"{PrefabNames.DockAttachpoint}(Clone)");
    var (normal, _, _, _, _, _) = CreateAnchor("Normal");

    // GetParentZDO returns null when m_nview is null
    normal.m_nview = null!;
    Assert.That(GetParentZdoMethod.Invoke(normal, null), Is.Null);

    // IsValidDockConnection branches
    Assert.That((bool)IsValidDockConnectionMethod.Invoke(dockOnVeh1, new object?[] { landDock, veh1Pieces, null })!, Is.True);
    Assert.That((bool)IsValidDockConnectionMethod.Invoke(dockOnVeh1, new object?[] { dockOnVeh2, veh1Pieces, veh2Pieces })!, Is.False);
    Assert.That(Messages.Count, Is.EqualTo(1));

    PlayerLocalField?.SetValue(null, null);
    Assert.That((bool)IsValidDockConnectionMethod.Invoke(dockOnVeh1, new object?[] { dockOnVeh2, veh1Pieces, veh2Pieces })!, Is.False);
    PlayerLocalField?.SetValue(null, _player);

    // SetConnectedVehicleDockMode with null target and distinct target vehicle
    CommittedDockZdoIds.Clear();
    SetConnectedVehicleDockModeMethod.Invoke(dockOnVeh1, new object?[] { null, false });
    Assert.That(CommittedDockZdoIds, Has.Count.EqualTo(1));

    CommittedDockZdoIds.Clear();
    SetConnectedVehicleDockModeMethod.Invoke(dockOnVeh1, new object?[] { dockOnVeh2.gameObject, true });
    Assert.That(CommittedDockZdoIds, Has.Count.EqualTo(2));

    // RemoveRopeAt out of bounds is a safe no-op
    Assert.DoesNotThrow(() => RemoveRopeAtMethod.Invoke(dockOnVeh1, new object[] { -1 }));
    Assert.DoesNotThrow(() => RemoveRopeAtMethod.Invoke(dockOnVeh1, new object[] { 99 }));
  }
}
