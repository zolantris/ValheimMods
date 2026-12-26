using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using Valheim.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils.Interfaces;
using Object = UnityEngine.Object;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class PlayerPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _math = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  // Saved global state
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevGameCamera;
  private object? _prevHud;
  private object? _prevLocalization;
  private Player? _prevLocalPlayer;
  private Piece? _prevLastRayPiece;
  private IToolsService _prevToolsService = NoOpToolsService.Instance;
  private ConfigEntry<WaterConfig.UnderwaterAccessModeType>? _prevUnderwaterMode;
  private ConfigEntry<bool>? _prevPieceOverlapEnabled;
#if DEBUG
  private ConfigEntry<bool>? _prevExperimentalSnappointPatch;
  private float _prevRaycastDistance;
#endif

  // Reflection cache
  private static readonly Type? LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization");
  private static readonly FieldInfo ZNetInstanceField = AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo ZdoManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance") ?? AccessTools.Field(typeof(ZDOMan), "m_instance")!;
  private static readonly FieldInfo GameCameraInstanceField =
    AccessTools.Field(typeof(GameCamera), "m_instance") ?? AccessTools.Field(typeof(GameCamera), "s_instance")!;
  private static readonly FieldInfo HudInstanceField =
    AccessTools.Field(typeof(Hud), "m_instance") ?? AccessTools.Field(typeof(Hud), "s_instance")!;
  private static readonly FieldInfo CharacterNViewField = AccessTools.Field(typeof(Character), "m_nview")!;
  private static readonly FieldInfo CharacterAnimatorField = AccessTools.Field(typeof(Character), "m_animator")!;
  private static readonly Type AnimatorType = CharacterAnimatorField.FieldType;
  private static readonly MethodInfo AnimatorSetIkPositionWeightMethod =
    AnimatorType.GetMethod("SetIKPositionWeight", new[] { AnimatorType.Assembly.GetType("UnityEngine.AvatarIKGoal")!, typeof(float) })!;
  private static readonly MethodInfo AnimatorSetIkRotationWeightMethod =
    AnimatorType.GetMethod("SetIKRotationWeight", new[] { AnimatorType.Assembly.GetType("UnityEngine.AvatarIKGoal")!, typeof(float) })!;
  private static readonly Type AvatarIkGoalType = AnimatorSetIkPositionWeightMethod.GetParameters()[0].ParameterType;
  private static readonly object LeftHandGoal = Enum.Parse(AvatarIkGoalType, "LeftHand");
  private static readonly object RightHandGoal = Enum.Parse(AvatarIkGoalType, "RightHand");
  private static readonly FieldInfo PlayerAttachedField = AccessTools.Field(typeof(Player), "m_attached")!;
  private static readonly FieldInfo PlayerAttachPointField = AccessTools.Field(typeof(Player), "m_attachPoint")!;
  private static readonly FieldInfo PlayerDoodadControllerField = AccessTools.Field(typeof(Player), "m_doodadController")!;
  private static readonly FieldInfo PlayerPlacementGhostField = AccessTools.Field(typeof(Player), "m_placementGhost")!;
  private static readonly FieldInfo PlayerPlacementStatusField = AccessTools.Field(typeof(Player), "m_placementStatus")!;
  private static readonly FieldInfo PlayerHoveringPieceField = AccessTools.Field(typeof(Player), "m_hoveringPiece")!;
  private static readonly FieldInfo PlayerBuildPiecesField = AccessTools.Field(typeof(Player), "m_buildPieces")!;
  private static readonly FieldInfo PlayerLastGroundColliderField = AccessTools.Field(typeof(Player), "m_lastGroundCollider")!;
  private static readonly FieldInfo PlayerLastGroundTouchField = AccessTools.Field(typeof(Player), "m_lastGroundTouch")!;
  private static readonly FieldInfo PlayerManualSnapPointField = AccessTools.Field(typeof(Player), "m_manualSnapPoint")!;
  private static readonly FieldInfo PlayerTempSnapPoints1Field = AccessTools.Field(typeof(Player), "m_tempSnapPoints1")!;
  private static readonly FieldInfo PlayerPlaceRotationField = AccessTools.Field(typeof(Player), "m_placeRotation")!;
  private static readonly FieldInfo PieceNViewField = AccessTools.Field(typeof(Piece), "m_nview")!;
  private static readonly FieldInfo PlayerPlaceRotationDegreesField = AccessTools.Field(typeof(Player), "m_placeRotationDegrees")!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo VehicleConfigSyncField =
    AccessTools.Field(typeof(VehicleManager), "_vehicleConfigSync")!;
  private static readonly FieldInfo VehicleHasInitPrefabSyncField =
    AccessTools.Field(typeof(VehicleManager), "_hasInitPrefabSync")!;
  private static readonly FieldInfo VehicleConfigField =
    typeof(PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>).GetField("_customConfig", AnyMember)!;
  private static readonly FieldInfo RaycastHitColliderField =
    AccessTools.Field(typeof(RaycastHit), "m_Collider")!;
  private static readonly FieldInfo RaycastHitPointField =
    AccessTools.Field(typeof(RaycastHit), "m_Point")!;
  private static readonly FieldInfo RaycastHitNormalField =
    AccessTools.Field(typeof(RaycastHit), "m_Normal")!;
  private static readonly FieldInfo RaycastHitDistanceField =
    AccessTools.Field(typeof(RaycastHit), "m_Distance")!;

  // Stub state
  private static readonly Dictionary<ZDOID, ZDO> ZdoById = new();
  private readonly List<ZDO> _createdZdos = new();
  private static bool _isDedicated;
  private static bool _inPlaceMode;
  private static Piece? _selectedPiece;
  private static string? _hoverPromptOverride;
  private static bool _isAttached;
  private static long _playerIdReturn = 42L;
  private static object? _mockLocalization;
  private static readonly List<(MessageHud.MessageType Type, string Message, int Amount, Sprite? Icon, bool Flash)> Messages = new();
  private static readonly List<(Player Player, bool Valid)> SetPlacementGhostValidCalls = new();
  private static readonly List<(object Goal, float Weight)> IkPositionCalls = new();
  private static readonly List<(object Goal, float Weight)> IkRotationCalls = new();
  private static int _addTempParentCalls;
  private static int _cultivatableAddChildCalls;
  private static int _sendReleaseControlCalls;
  private static int _setDoodadControllsCalls;
  private static int _attachStopCalls;
  private static bool _anchorKeyDown;
  private static bool _isWithinVehicle;
  private static bool _isPlayerOnboard;
  private static int _isPointInWaterFreeZoneCalls;
  private static Func<Vector3, bool>? _isPointInWaterFreeZoneFunc;
  private static int _overlapBoxNonAllocCount;
  private static readonly Dictionary<Collider, Rigidbody?> ColliderAttachedBodies = new(ReferenceEqualityComparer.Instance);
  private static Func<Vector3, Vector3, float, int, (bool Hit, RaycastHit HitInfo)>? _raycastHandler;
  private static RaycastHit[] _raycastAllResults = Array.Empty<RaycastHit>();
  private static readonly Dictionary<int, int> HitColliderIdToIndex = new();
  private static readonly List<Collider> HitColliders = new();
  private static GameObject? _instantiateReturnOverride;
  private static int _instantiateCalls;
  private static int _restoreColliderCollisionsCalls;

  private sealed class ReferenceEqualityComparer : IEqualityComparer<Collider>
  {
    public static readonly ReferenceEqualityComparer Instance = new();
    public bool Equals(Collider? x, Collider? y) => ReferenceEquals(x, y);
    public int GetHashCode(Collider obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class TestHoverable : MonoBehaviour, Hoverable
  {
    public string GetHoverText() => "Test";
    public string GetHoverName() => "Test";
    public float GetHoverOffset() => 0f;
  }

  private sealed class TestHoverableObj : MonoBehaviour, IHoverableObj
  {
    public string GetHoverText() => "Lever";
    public string GetHoverName() => "Lever";
    public float GetHoverOffset() => 0f;
  }

  private sealed class TestPieceControllerBehaviour : MonoBehaviour, IPieceController
  {
    public IPieceController Inner = Substitute.For<IPieceController>();
    public string ComponentName => Inner.ComponentName;
    public int GetPieceCount() => Inner.GetPieceCount();
    public bool CanRaycastHitPiece() => Inner.CanRaycastHitPiece();
    public bool CanDestroy() => Inner.CanDestroy();
    public void AddPiece(ZNetView nv, bool isNew = false) => Inner.AddPiece(nv, isNew);
    public void AddNewPiece(ZNetView nv) => Inner.AddNewPiece(nv);
    public void AddTempUtilityPiece(ZNetView nv, bool isNew = false) => Inner.AddTempUtilityPiece(nv, isNew);
    public void AddTempUtilityPiece(GameObject prefab, bool isNew = false) => Inner.AddTempUtilityPiece(prefab, isNew);
    public void DestroyPiece(WearNTear wnt) => Inner.DestroyPiece(wnt);
    public void RemovePiece(ZNetView nv) => Inner.RemovePiece(nv);
    public void TrySetPieceToParent(ZNetView netView) => Inner.TrySetPieceToParent(netView);
    public void TrySetPieceToParent(GameObject netView, bool isForced = false) => Inner.TrySetPieceToParent(netView, isForced);
    public bool CanPlacePiece(ZNetView? nv) => Inner.CanPlacePiece(nv);
  }

  private sealed class TestRaycastActivatorBehaviour : MonoBehaviour, IRaycastPieceActivator
  {
    public bool IsActive => true;
    public void Activate() { }
    public void Deactivate() { }
  }

  private sealed class TestPieceActivatorHostBehaviour : MonoBehaviour, IPieceActivatorHost
  {
    public int GetPersistentId() => 1;
    public ZNetView? GetNetView() => null;
    public Transform GetPieceContainer() => transform;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _math = new UnityMathAndHierarchyModule();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_math);
    _unity.UseModule(_physics);
    _harmony = new Harmony($"com.valheimvehicles.tests.playerpatch.{Guid.NewGuid():N}");

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-player-patch-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevGameCamera = GameCameraInstanceField.GetValue(null);
    _prevHud = HudInstanceField.GetValue(null);
    _prevLocalization = LocalizationType != null ? GetStaticField(LocalizationType, "m_instance") : null;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevLastRayPiece = PatchSharedData.PlayerLastRayPiece;
    _prevToolsService = ToolsServiceRegistry.Current;
    _prevUnderwaterMode = WaterConfig.UnderwaterAccessMode;
    _prevPieceOverlapEnabled = Mod_PieceOverlapConfig.PieceOverlap_Enabled;
#if DEBUG
    _prevExperimentalSnappointPatch = PatchConfig.Experimental_SnappointRotationalPatch;
    _prevRaycastDistance = Player_Patch.RaycastDistance;
#endif

    ResetStubState();

    WaterConfig.UnderwaterAccessMode = _configFile.Bind(
      "Water", "UnderwaterAccessMode", WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask);
    Mod_PieceOverlapConfig.PieceOverlap_Enabled = _configFile.Bind(
      "PieceOverlap", "Enabled", false);
#if DEBUG
    PatchConfig.Experimental_SnappointRotationalPatch = _configFile.Bind(
      "Patches", "Experimental_SnappointRotationalPatch", false);
#endif

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    AccessTools.Field(typeof(ZDOMan), "m_sessionID")?.SetValue(zdoMan, 100L);
    AccessTools.Field(typeof(ZDOMan), "m_clientChangeQueue")?.SetValue(zdoMan, new HashSet<ZDOID>());
    AccessTools.Field(typeof(ZDOMan), "m_objectsByID")?.SetValue(zdoMan, ZdoById);
    ZdoManInstanceField.SetValue(null, zdoMan);

    var camGo = new GameObject("GameCamera");
    var cam = (GameCamera)FormatterServices.GetUninitializedObject(typeof(GameCamera));
    _unity.Registry.RegisterComponent(camGo, cam);
    GameCameraInstanceField.SetValue(null, cam);

    if (LocalizationType != null)
    {
      _mockLocalization = FormatterServices.GetUninitializedObject(LocalizationType);
    }

    ApplyStubPatches();
    WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
  }

  [TearDown]
  public void TearDown()
  {
    WaterZoneServiceRegistry.Reset();
    _harmony.UnpatchAll(_harmony.Id);
    ResetStubState();

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    GameCameraInstanceField.SetValue(null, _prevGameCamera);
    HudInstanceField.SetValue(null, _prevHud);
    if (LocalizationType != null) SetStaticField(LocalizationType, "m_instance", _prevLocalization);
    Player.m_localPlayer = _prevLocalPlayer;
    PatchSharedData.PlayerLastRayPiece = _prevLastRayPiece;
    ToolsServiceRegistry.Register(_prevToolsService);
    WaterConfig.UnderwaterAccessMode = _prevUnderwaterMode!;
    Mod_PieceOverlapConfig.PieceOverlap_Enabled = _prevPieceOverlapEnabled!;
#if DEBUG
    PatchConfig.Experimental_SnappointRotationalPatch = _prevExperimentalSnappointPatch!;
    Player_Patch.RaycastDistance = _prevRaycastDistance;
#endif

    _physics.Reset();
    _math.Reset();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* best-effort */ }
    }
  }

  private static void ResetStubState()
  {
    ZdoById.Clear();
    _isDedicated = false;
    _inPlaceMode = false;
    _selectedPiece = null;
    _hoverPromptOverride = null;
    _isAttached = false;
    _playerIdReturn = 42L;
    Messages.Clear();
    SetPlacementGhostValidCalls.Clear();
    IkPositionCalls.Clear();
    IkRotationCalls.Clear();
    _addTempParentCalls = 0;
    _cultivatableAddChildCalls = 0;
    _sendReleaseControlCalls = 0;
    _setDoodadControllsCalls = 0;
    _attachStopCalls = 0;
    _anchorKeyDown = false;
    _isWithinVehicle = false;
    _isPlayerOnboard = false;
    _isPointInWaterFreeZoneCalls = 0;
    _isPointInWaterFreeZoneFunc = null;
    _overlapBoxNonAllocCount = 0;
    ColliderAttachedBodies.Clear();
    _raycastHandler = null;
    _raycastAllResults = Array.Empty<RaycastHit>();
    HitColliderIdToIndex.Clear();
    HitColliders.Clear();
    _instantiateReturnOverride = null;
    _instantiateCalls = 0;
    _restoreColliderCollisionsCalls = 0;
    PatchSharedData.PlayerLastRayPiece = null;
    WaterZoneController.Instances.Clear();
    WaterZoneUtils.CharacterExcludedContactPoints.Clear();
    ToolsServiceRegistry.Register(NoOpToolsService.Instance);
  }

  private void ApplyStubPatches()
  {
    var skip = new HarmonyMethod(typeof(PlayerPatchTests), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Player), "Start"), skip);
    PatchPrefix(AccessTools.Method(typeof(Player), "Update"), skip);
    PatchPrefix(AccessTools.Method(typeof(Player), "FixedUpdate"), skip);
    PatchPrefix(AccessTools.Method(typeof(Player), "LateUpdate"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZNet), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Hud), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(SteeringWheelComponent), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleHammerInputListener), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Container), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "OnDisable"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "SetAllDirty"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "SetLayoutDirty"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "SetVerticesDirty"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "SetMaterialDirty"), skip);
    PatchPrefix(AccessTools.Method(typeof(TextMeshProUGUI), "Rebuild"), skip);

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(ZNet_IsDedicated)));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InPlaceMode)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_InPlaceMode)));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsAttached)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_IsAttached)));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_GetPlayerID)));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AttachStop)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_AttachStop)));
    PatchPrefix(AccessTools.Method(typeof(Player), "SetPlacementGhostValid"),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_SetPlacementGhostValid)));
    PatchPrefix(AccessTools.Method(typeof(Player), "SetDoodadControlls"),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Player_SetDoodadControlls)));
    PatchPrefix(
      AccessTools.Method(typeof(Character), nameof(Character.Message),
        new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Character_Message)));
    PatchPrefix(
      AccessTools.Method(typeof(Player), nameof(Player.Message),
        new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Character_Message)));
    PatchPrefix(
      AccessTools.Method(typeof(PieceTable), nameof(PieceTable.GetSelectedPiece)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(PieceTable_GetSelectedPiece)));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleHammerInputListener), nameof(VehicleHammerInputListener.GetWaterMeshReticleHoverText)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(GetWaterMeshReticleHoverText_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddTempParent)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(AddTempParent_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.AddNewChild), new[] { typeof(ZNetView) }),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(Cultivatable_AddNewChild_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendReleaseControl)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(SendReleaseControl_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.GetAnchorKeyDown)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(GetAnchorKeyDown_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsPointInWaterFreeZone)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(IsPointInWaterFreeZone_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.IsWithin)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(VehiclePiecesController_IsWithin_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(WaterZoneUtils_IsOnboard_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.RestoreColliderCollisionsAfterDetach)),
      new HarmonyMethod(typeof(PlayerPatchTests), nameof(RestoreColliderCollisions_Stub)));

    if (LocalizationType != null)
    {
      PatchPrefix(AccessTools.PropertyGetter(LocalizationType, "instance"),
        new HarmonyMethod(typeof(PlayerPatchTests), nameof(Localization_GetInstance)));
      PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }),
        new HarmonyMethod(typeof(PlayerPatchTests), nameof(Localization_Localize)));
    }

    // Native Unity stubs
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      nameof(Physics_Raycast5));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastAll),
        new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_RaycastAll4));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapBoxNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Collider[]), typeof(Quaternion), typeof(int) }),
      nameof(Physics_OverlapBoxNonAlloc));
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Collider_GetAttachedRigidbody));
    PatchStrip(AnimatorSetIkPositionWeightMethod, nameof(Animator_SetIKPositionWeight));
    PatchStrip(AnimatorSetIkRotationWeightMethod, nameof(Animator_SetIKRotationWeight));
    PatchStrip(
      AccessTools.Method(typeof(Object), nameof(Object.Instantiate), new[] { typeof(Object), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_Instantiate3));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.bounds)), nameof(Renderer_GetBounds));
    PatchStrip(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(LayerMask_NameToLayer));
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
      prefix: new HarmonyMethod(typeof(PlayerPatchTests), prefixName),
      transpiler: new HarmonyMethod(typeof(PlayerPatchTests), nameof(StripOriginalBody)));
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

  private static bool SkipMethod() => false;
  private static bool ZNet_IsDedicated(ref bool __result) { __result = _isDedicated; return false; }
  private static bool Player_InPlaceMode(ref bool __result) { __result = _inPlaceMode; return false; }
  private static bool Player_IsAttached(ref bool __result) { __result = _isAttached; return false; }
  private static bool Player_GetPlayerID(ref long __result) { __result = _playerIdReturn; return false; }
  private static bool Player_AttachStop() { _attachStopCalls++; return false; }
  private static bool Player_SetPlacementGhostValid(Player __instance, bool valid)
  {
    SetPlacementGhostValidCalls.Add((__instance, valid));
    return false;
  }
  private static bool Player_SetDoodadControlls()
  {
    _setDoodadControllsCalls++;
    return false;
  }
  private static bool Character_Message(MessageHud.MessageType type, string msg, int amount, Sprite? icon, bool log)
  {
    Messages.Add((type, msg, amount, icon, log));
    return false;
  }
  private static bool PieceTable_GetSelectedPiece(ref Piece? __result) { __result = _selectedPiece; return false; }
  private static bool GetWaterMeshReticleHoverText_Stub(ref string? __result) { __result = _hoverPromptOverride; return false; }
  private static bool AddTempParent_Stub(ref bool __result) { _addTempParentCalls++; __result = true; return false; }
  private static bool Cultivatable_AddNewChild_Stub() { _cultivatableAddChildCalls++; return false; }
  private static bool SendReleaseControl_Stub() { _sendReleaseControlCalls++; return false; }
  private static bool GetAnchorKeyDown_Stub(ref bool __result) { __result = _anchorKeyDown; return false; }
  private static bool IsPointInWaterFreeZone_Stub(Vector3 worldPoint, ref bool __result)
  {
    _isPointInWaterFreeZoneCalls++;
    __result = _isPointInWaterFreeZoneFunc != null && _isPointInWaterFreeZoneFunc(worldPoint);
    return false;
  }
  private static bool VehiclePiecesController_IsWithin_Stub(out VehiclePiecesController? controller, ref bool __result)
  {
    controller = null;
    __result = _isWithinVehicle;
    return false;
  }
  private static bool WaterZoneUtils_IsOnboard_Stub(ref bool __result) { __result = _isPlayerOnboard; return false; }
  private static bool RestoreColliderCollisions_Stub() { _restoreColliderCollisionsCalls++; return false; }
  private static bool Localization_GetInstance(ref object? __result) { __result = _mockLocalization; return false; }
  private static bool Localization_Localize(string text, ref string __result) { __result = $"LOC:{text}"; return false; }
  private static bool Physics_Raycast5(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    if (_raycastHandler != null)
    {
      var (hit, info) = _raycastHandler(origin, direction, maxDistance, layerMask);
      hitInfo = info;
      __result = hit;
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }
  private static bool Physics_RaycastAll4(ref RaycastHit[] __result) { __result = _raycastAllResults; return false; }
  private static bool Physics_OverlapBoxNonAlloc(ref int __result) { __result = _overlapBoxNonAllocCount; return false; }
  private static bool RaycastHit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    var id = (int)RaycastHitColliderField.GetValue(__instance)!;
    if (HitColliderIdToIndex.TryGetValue(id, out var idx) && idx >= 0 && idx < HitColliders.Count)
    {
      __result = HitColliders[idx];
      return false;
    }
    __result = null;
    return false;
  }
  private static bool Collider_GetAttachedRigidbody(Collider __instance, ref Rigidbody? __result)
  {
    if (__instance != null && ColliderAttachedBodies.TryGetValue(__instance, out var body))
    {
      __result = body;
      return false;
    }
    __result = null;
    return false;
  }
  private static bool Animator_SetIKPositionWeight(object[] __args)
  {
    IkPositionCalls.Add((__args[0], (float)__args[1]));
    return false;
  }
  private static bool Animator_SetIKRotationWeight(object[] __args)
  {
    IkRotationCalls.Add((__args[0], (float)__args[1]));
    return false;
  }
  private static bool Object_Instantiate3(Object original, Vector3 position, Quaternion rotation, ref Object? __result)
  {
    _instantiateCalls++;
    __result = _instantiateReturnOverride != null ? _instantiateReturnOverride : original;
    return false;
  }
  private static bool Renderer_GetBounds(ref Bounds __result)
  {
    __result = new Bounds(Vector3.zero, Vector3.one);
    return false;
  }
  private static bool LayerMask_NameToLayer(string layerName, ref int __result)
  {
    __result = string.Equals(layerName, "Water", StringComparison.Ordinal) ? 4 : 0;
    return false;
  }

  private static object? GetStaticField(Type type, string name) =>
    AccessTools.Field(type, name)?.GetValue(null);

  private static void SetStaticField(Type type, string name, object? value) =>
    AccessTools.Field(type, name)?.SetValue(null, value);

  private RaycastHit MakeHit(Collider collider, Vector3 point, Vector3 normal, float distance)
  {
    var idx = HitColliders.Count;
    HitColliders.Add(collider);
    var fakeId = 1000 + idx;
    HitColliderIdToIndex[fakeId] = idx;
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, fakeId);
    RaycastHitPointField.SetValue(boxed, point);
    RaycastHitNormalField.SetValue(boxed, normal);
    RaycastHitDistanceField.SetValue(boxed, distance);
    return (RaycastHit)boxed;
  }

  private ZDO CreateZdo(uint id, long ownerId = 100L)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, id);
    if (ownerId != 0L) zdo.SetOwner(ownerId);
    ZdoById[zdo.m_uid] = zdo;
    _createdZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo)
  {
    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    return nv;
  }

  private (GameObject go, Player player, Component animator, ZNetView nview, ZDO zdo) CreatePlayer(
    string name = "Player",
    bool withNView = true,
    bool withAnimator = true)
  {
    var go = new GameObject(name);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);

    Component? animator = null;
    if (withAnimator)
    {
      animator = (Component)FormatterServices.GetUninitializedObject(AnimatorType);
      _unity.Registry.RegisterComponent(go, animator);
      CharacterAnimatorField.SetValue(player, animator);
    }

    var eyeGo = new GameObject("Eye");
    eyeGo.transform.SetParent(go.transform, false);
    player.m_eye = eyeGo.transform;
    player.m_maxInteractDistance = 5f;
    player.m_maxPlaceDistance = 8f;
    PlayerPlaceRotationDegreesField.SetValue(player, 22.5f);
    PlayerTempSnapPoints1Field.SetValue(player, new List<Transform>());

    ZDO? zdo = null;
    ZNetView? nv = null;
    if (withNView)
    {
      zdo = CreateZdo((uint)(500 + _createdZdos.Count));
      nv = AttachZNetView(go, zdo);
      CharacterNViewField.SetValue(player, nv);
    }

    return (go, player, animator!, nv!, zdo!);
  }

  private (GameObject rootGo, VehicleManager manager, VehiclePiecesController pieces, VehicleOnboardController onboard, VehicleMovementController movement)
    CreateVehicleHierarchy(VehicleBuildMode buildMode)
  {
    var rootGo = new GameObject($"{PrefabNames.MBRaft}(Clone)");
    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);

    var sync = (VehicleConfigSyncComponent)FormatterServices.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    _unity.Registry.RegisterComponent(rootGo, sync);
    var cfg = (VehicleCustomConfig)FormatterServices.GetUninitializedObject(typeof(VehicleCustomConfig));
    cfg.BuildMode = buildMode;
    VehicleConfigField.SetValue(sync, cfg);
    VehicleConfigSyncField.SetValue(manager, sync);
    VehicleHasInitPrefabSyncField.SetValue(manager, true);

    var piecesGo = new GameObject("PiecesContainer");
    piecesGo.transform.SetParent(rootGo.transform, false);
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;

    var onboardGo = new GameObject("OnboardController");
    onboardGo.transform.SetParent(piecesGo.transform, false);
    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(onboardGo, onboard);
    onboard.Manager = manager;
    onboard.PiecesController = pieces;

    var moveGo = new GameObject("MovementController");
    moveGo.transform.SetParent(rootGo.transform, false);
    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(moveGo, movement);
    movement.Manager = manager;

    pieces.OnboardController = onboard;
    pieces.MovementController = movement;
    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    manager.MovementController = movement;

    return (rootGo, manager, pieces, onboard, movement);
  }

  private Piece AttachPiece(GameObject go, bool noInWater = false, int extraDist = 0, ZNetView? nv = null)
  {
    var piece = (Piece)FormatterServices.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(go, piece);
    piece.m_noInWater = noInWater;
    piece.m_extraPlacementDistance = extraDist;
    PieceNViewField.SetValue(piece, nv);
    return piece;
  }

  private BoxCollider AttachCollider(GameObject go, Rigidbody? attachedBody = null)
  {
    var col = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(go, col);
    if (attachedBody != null)
    {
      ColliderAttachedBodies[col] = attachedBody;
    }
    return col;
  }

  private static MethodInfo GetPrivateStatic(string name)
  {
    var m = typeof(Player_Patch).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    Assert.That(m, Is.Not.Null, $"Expected method {name} on Player_Patch");
    return m!;
  }

  // ==================== Transpilers ====================

  [Test]
  public void PlacePieceTranspiler_ReplacesInstantiateGameObjectCall_AndLeavesOthers()
  {
    var instantiateGeneric = typeof(Object)
      .GetMethods()
      .First(m => m.Name == "Instantiate" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3)
      .MakeGenericMethod(typeof(GameObject));
    var otherMethod = AccessTools.Method(typeof(Mathf), nameof(Mathf.Abs), new[] { typeof(float) })!;

    var input = new List<CodeInstruction>
    {
      new(OpCodes.Nop),
      new(OpCodes.Call, otherMethod),
      new(OpCodes.Callvirt, instantiateGeneric),
      new(OpCodes.Call, instantiateGeneric),
      new(OpCodes.Ret)
    };

    var transpiler = GetPrivateStatic("PlacePieceTranspiler");
    var result = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { input })!).ToList();

    var wrapMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.WrapInstantiateWithPlacedPiece));
    Assert.That(result, Has.Count.EqualTo(5));
    Assert.That(result[1].operand, Is.EqualTo(otherMethod));
    Assert.That(result[2].opcode, Is.EqualTo(OpCodes.Callvirt));
    Assert.That(result[3].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[3].operand, Is.EqualTo(wrapMethod));
  }

  [Test]
  public void PlacePieceTranspiler_MatchesRealPlayerPlacePieceInstructions()
  {
    var target = AccessTools.Method(typeof(Player), nameof(Player.PlacePiece));
    Assert.That(target, Is.Not.Null);
    var realInstructions = PatchProcessor.GetCurrentInstructions(target!);
    var transpiler = GetPrivateStatic("PlacePieceTranspiler");

    var result = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { realInstructions })!).ToList();
    var wrapMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.WrapInstantiateWithPlacedPiece));

    Assert.That(result.Any(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, wrapMethod)), Is.True);
  }

  [Test]
  public void TryPlacePieceTranspiler_ReplacesFiveParamCharacterMessageCalls()
  {
    var msgMethod = AccessTools.Method(
      typeof(Character),
      nameof(Character.Message),
      new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) });
    Assert.That(msgMethod, Is.Not.Null);

    var input = new List<CodeInstruction>
    {
      new(OpCodes.Nop),
      new(OpCodes.Callvirt, msgMethod),
      new(OpCodes.Call, msgMethod),
      new(OpCodes.Ret)
    };

    var result = Player_Patch.TryPlacePieceTranspiler(input).ToList();
    var interceptMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.InterceptPlacementErrorMessage));

    Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[1].operand, Is.EqualTo(interceptMethod));
    Assert.That(result[2].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[2].operand, Is.EqualTo(interceptMethod));
  }

  [Test]
  public void TryPlacePieceTranspiler_MatchesRealPlayerTryPlacePieceInstructions()
  {
    var target = AccessTools.Method(typeof(Player), nameof(Player.TryPlacePiece));
    Assert.That(target, Is.Not.Null);
    var realInstructions = PatchProcessor.GetCurrentInstructions(target!);

    var result = Player_Patch.TryPlacePieceTranspiler(realInstructions).ToList();
    var interceptMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.InterceptPlacementErrorMessage));

    Assert.That(result.Any(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, interceptMethod)), Is.True);
  }

  [Test]
  public void UpdatePlacementGhostTranspiler_InsertsRelativeRotation_AndReplacesNoInWaterLoad()
  {
    var eulerMethod = AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(float), typeof(float), typeof(float) });
    var noInWaterField = AccessTools.Field(typeof(Piece), nameof(Piece.m_noInWater));
    var applyMethod = AccessTools.Method(typeof(VehicleRotationHelpers), nameof(VehicleRotationHelpers.ApplyVehicleRelativeRotation));
    var waterMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.ShouldBlockPlacementInWater));

    var input = new List<CodeInstruction>
    {
      // Non-matching pair (next instruction is Nop, not Stloc_S)
      new(OpCodes.Call, eulerMethod),
      new(OpCodes.Nop),
      // Matching pair
      new(OpCodes.Call, eulerMethod),
      new(OpCodes.Stloc_S, (byte)5),
      // NoInWater field load
      new(OpCodes.Ldfld, noInWaterField),
      new(OpCodes.Ret)
    };

    var result = Player_Patch.UpdatePlacementGhost(input).ToList();

    Assert.That(result, Has.Count.EqualTo(9));
    Assert.That(result[4].opcode, Is.EqualTo(OpCodes.Ldloc_S));
    Assert.That(result[4].operand, Is.EqualTo((byte)5));
    Assert.That(result[5].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[5].operand, Is.EqualTo(applyMethod));
    Assert.That(result[6].opcode, Is.EqualTo(OpCodes.Stloc_S));
    Assert.That(result[6].operand, Is.EqualTo((byte)5));
    Assert.That(result[7].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[7].operand, Is.EqualTo(waterMethod));
  }

  [Test]
  public void UpdatePlacementGhostTranspiler_MatchesRealPlayerInstructions()
  {
    var target = AccessTools.Method(typeof(Player), "UpdatePlacementGhost");
    Assert.That(target, Is.Not.Null);
    var realInstructions = PatchProcessor.GetCurrentInstructions(target!);
    var applyMethod = AccessTools.Method(typeof(VehicleRotationHelpers), nameof(VehicleRotationHelpers.ApplyVehicleRelativeRotation));
    var waterMethod = AccessTools.Method(typeof(Player_Patch), nameof(Player_Patch.ShouldBlockPlacementInWater));

    var result = Player_Patch.UpdatePlacementGhost(realInstructions).ToList();

    Assert.That(result.Any(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, applyMethod)), Is.True);
    Assert.That(result.Any(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, waterMethod)), Is.True);
  }

  [Test]
  public void TestGhostClippingTranspiler_ReplacesOverlapSphereWithIgnoreTriggersOverload()
  {
    var overlap3 = AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere),
      new[] { typeof(Vector3), typeof(float), typeof(int) });
    var overlap4 = AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere),
      new[] { typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) });

    var input = new List<CodeInstruction>
    {
      new(OpCodes.Nop),
      new(OpCodes.Call, overlap3),
      new(OpCodes.Call, overlap3),
      new(OpCodes.Ret)
    };

    var result = Player_Patch.TestGhostClipping_IgnoreTriggers(input).ToList();

    Assert.That(result, Has.Count.EqualTo(5));
    Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Ldc_I4_1));
    Assert.That(result[2].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(result[2].operand, Is.EqualTo(overlap4));
    // Only first match is replaced
    Assert.That(result[3].operand, Is.EqualTo(overlap3));
  }

  [Test]
  public void TestGhostClippingTranspiler_MatchesRealPlayerInstructions()
  {
    var target = AccessTools.Method(typeof(Player), "TestGhostClipping");
    Assert.That(target, Is.Not.Null);
    var realInstructions = PatchProcessor.GetCurrentInstructions(target!);
    var overlap4 = AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere),
      new[] { typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) });

    var result = Player_Patch.TestGhostClipping_IgnoreTriggers(realInstructions).ToList();

    Assert.That(result.Any(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, overlap4)), Is.True);
  }

  // ==================== WrapInstantiateWithPlacedPiece ====================

  [Test]
  public void WrapInstantiateWithPlacedPiece_WorksOnClientAndDedicated()
  {
    var orig = new GameObject("wood_floor");
    _instantiateReturnOverride = orig;

    _isDedicated = false;
    var clientResult = Player_Patch.WrapInstantiateWithPlacedPiece(orig, Vector3.zero, Quaternion.identity);
    Assert.That(clientResult, Is.SameAs(orig));
    Assert.That(_instantiateCalls, Is.EqualTo(1));

    _isDedicated = true;
    var serverResult = Player_Patch.WrapInstantiateWithPlacedPiece(orig, Vector3.one, Quaternion.identity);
    Assert.That(serverResult, Is.SameAs(orig));
    Assert.That(_instantiateCalls, Is.EqualTo(2));
  }

  // ==================== Player_Awake_AttachHammerListener ====================

  [Test]
  public void Player_Awake_AttachHammerListener_GuardsNullAndAddsOnce()
  {
    Assert.DoesNotThrow(() => Player_Patch.Player_Awake_AttachHammerListener(null!));

    var (go, player, _, _, _) = CreatePlayer();
    Assert.That(go.GetComponent<VehicleHammerInputListener>(), Is.Null);

    Player_Patch.Player_Awake_AttachHammerListener(player);
    var first = go.GetComponent<VehicleHammerInputListener>();
    Assert.That(first, Is.Not.Null);

    Player_Patch.Player_Awake_AttachHammerListener(player);
    Assert.That(go.GetComponents<VehicleHammerInputListener>(), Has.Length.EqualTo(1));
  }

  // ==================== Hud_UpdateCrosshair_WaterMeshPrompt ====================

  [Test]
  public void Hud_UpdateCrosshair_WaterMeshPrompt_GuardsNullsAndFormatsPrompt()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var hudGo = new GameObject("Hud");
    var hud = (Hud)FormatterServices.GetUninitializedObject(typeof(Hud));
    _unity.Registry.RegisterComponent(hudGo, hud);

    Assert.DoesNotThrow(() => Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(null!, player));
    Assert.DoesNotThrow(() => Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(hud, player));

    var textGo = new GameObject("HoverText");
    var hoverText = (TextMeshProUGUI)FormatterServices.GetUninitializedObject(typeof(TextMeshProUGUI));
    _unity.Registry.RegisterComponent(textGo, hoverText);
    hoverText.text = "Existing";
    hud.m_hoverName = hoverText;

    Assert.DoesNotThrow(() => Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(hud, null!));
    Assert.That(hoverText.text, Is.EqualTo("Existing"));

    _hoverPromptOverride = "";
    Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(hud, player);
    Assert.That(hoverText.text, Is.EqualTo("Existing"));

    _hoverPromptOverride = "Water Prompt";
    Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(hud, player);
    Assert.That(hoverText.text, Is.EqualTo("Existing\nWater Prompt"));

    hoverText.text = "";
    Player_Patch.Hud_UpdateCrosshair_WaterMeshPrompt(hud, player);
    Assert.That(hoverText.text, Is.EqualTo("Water Prompt"));
  }

  // ==================== InterceptPlacementErrorMessage ====================

  [Test]
  public void InterceptPlacementErrorMessage_ForwardsOriginalWhenNotBlockedOnVehicle()
  {
    // Non-player character
    var npcGo = new GameObject("Npc");
    var npc = (Character)FormatterServices.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(npcGo, npc);
    Player_Patch.InterceptPlacementErrorMessage(npc, MessageHud.MessageType.Center, "orig", 1, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("orig"));

    // Player without ghost / ray piece
    var (_, player, _, _, _) = CreatePlayer();
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.TopLeft, "no_ghost", 2, null!, true);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("no_ghost"));

    // Non-vehicle ray piece
    var nonVehGo = new GameObject("ground_piece");
    PatchSharedData.PlayerLastRayPiece = AttachPiece(nonVehGo);
    var ghostGo = new GameObject("wood_wall");
    PlayerPlacementGhostField.SetValue(player, ghostGo);
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.Center, "ground_err", 0, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("ground_err"));

    // Vehicle ray piece with ghost lacking Piece component
    var (_, _, pieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Disabled);
    var vehPieceGo = new GameObject("hull_piece");
    vehPieceGo.transform.SetParent(pieces.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(vehPieceGo);
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.Center, "no_piece", 0, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("no_piece"));
  }

  [Test]
  public void InterceptPlacementErrorMessage_BlocksDisallowedAndDisabledBuildMode_AllowsBypassAndEnabled()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var (_, _, pieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Disabled);
    var vehPieceGo = new GameObject("hull_piece");
    vehPieceGo.transform.SetParent(pieces.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(vehPieceGo);

    // 1. Disallowed rail prefab on vehicle
    var stationGhost = new GameObject(RailPrefabNames.VehicleStation);
    PlayerPlacementGhostField.SetValue(player, stationGhost);
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.TopLeft, "orig", 3, null!, true);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Type, Is.EqualTo(MessageHud.MessageType.Center));
    Assert.That(Messages[0].Message, Is.EqualTo("LOC:$valheim_vehicles_unable_to_place_on_vehicle_message"));
    Assert.That(Messages[0].Amount, Is.EqualTo(3));
    Assert.That(Messages[0].Flash, Is.True);

    // 2. Disabled build mode with normal piece (with container)
    var chestGhost = new GameObject("piece_chest");
    AttachPiece(chestGhost);
    var container = (Container)FormatterServices.GetUninitializedObject(typeof(Container));
    _unity.Registry.RegisterComponent(chestGhost, container);
    PlayerPlacementGhostField.SetValue(player, chestGhost);
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.TopLeft, "orig", 4, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Type, Is.EqualTo(MessageHud.MessageType.Center));
    Assert.That(Messages[0].Message, Is.EqualTo("LOC:$valheim_vehicles_buildmode_unable_to_place_piece_message"));

    // 3. Disabled build mode with bypass utility toggle
    var toggleGhost = new GameObject(PrefabNames.BuildModeToggle);
    AttachPiece(toggleGhost);
    PlayerPlacementGhostField.SetValue(player, toggleGhost);
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.TopLeft, "bypass_orig", 0, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("bypass_orig"));

    // 4. Enabled build mode allows placement message through
    var (_, _, enabledPieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    var enabledVehPieceGo = new GameObject("hull_piece_enabled");
    enabledVehPieceGo.transform.SetParent(enabledPieces.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(enabledVehPieceGo);
    PlayerPlacementGhostField.SetValue(player, chestGhost);
    Messages.Clear();
    Player_Patch.InterceptPlacementErrorMessage(player, MessageHud.MessageType.TopLeft, "enabled_orig", 0, null!, false);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("enabled_orig"));
  }

  // ==================== UpdatePlacementGhost_BlockBuildMode ====================

  [Test]
  public void UpdatePlacementGhost_BlockBuildMode_HandlesAllBranches()
  {
    var (_, player, _, _, _) = CreatePlayer();
    PlayerPlacementStatusField.SetValue(player, Player.PlacementStatus.Valid);

    // Null ghost / ray piece
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That(SetPlacementGhostValidCalls, Is.Empty);

    var (_, _, pieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Disabled);
    var vehPieceGo = new GameObject("hull_piece");
    vehPieceGo.transform.SetParent(pieces.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(vehPieceGo);

    // Bypass prefab
    var bypassGhost = new GameObject(PrefabNames.CustomWaterFloatation);
    PlayerPlacementGhostField.SetValue(player, bypassGhost);
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That(SetPlacementGhostValidCalls, Is.Empty);

    // Non-vehicle ray piece
    var groundGo = new GameObject("ground_piece");
    var groundPiece = AttachPiece(groundGo);
    var normalGhost = new GameObject("wood_floor");
    AttachPiece(normalGhost);
    PlayerPlacementGhostField.SetValue(player, normalGhost);
    var prevRay = PatchSharedData.PlayerLastRayPiece;
    PatchSharedData.PlayerLastRayPiece = groundPiece;
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That(SetPlacementGhostValidCalls, Is.Empty);
    PatchSharedData.PlayerLastRayPiece = prevRay;

    // Disallowed rail prefab
    var disallowedGhost = new GameObject(RailPrefabNames.RailRelaySpire);
    PlayerPlacementGhostField.SetValue(player, disallowedGhost);
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That((Player.PlacementStatus)PlayerPlacementStatusField.GetValue(player)!, Is.EqualTo(Player.PlacementStatus.Invalid));
    Assert.That(SetPlacementGhostValidCalls, Has.Count.EqualTo(1));
    Assert.That(SetPlacementGhostValidCalls[0].Valid, Is.False);

    // Ghost without Piece
    PlayerPlacementStatusField.SetValue(player, Player.PlacementStatus.Valid);
    SetPlacementGhostValidCalls.Clear();
    PlayerPlacementGhostField.SetValue(player, new GameObject("no_piece_ghost"));
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That(SetPlacementGhostValidCalls, Is.Empty);

    // Build mode disabled with Piece
    PlayerPlacementGhostField.SetValue(player, normalGhost);
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That((Player.PlacementStatus)PlayerPlacementStatusField.GetValue(player)!, Is.EqualTo(Player.PlacementStatus.Invalid));
    Assert.That(SetPlacementGhostValidCalls, Has.Count.EqualTo(1));
    Assert.That(SetPlacementGhostValidCalls[0].Valid, Is.False);

    // Build mode enabled allows placement
    var (_, _, enabledPieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    var enabledHull = new GameObject("enabled_hull");
    enabledHull.transform.SetParent(enabledPieces.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(enabledHull);
    PlayerPlacementStatusField.SetValue(player, Player.PlacementStatus.Valid);
    SetPlacementGhostValidCalls.Clear();
    Player_Patch.UpdatePlacementGhost_BlockBuildMode(player);
    Assert.That((Player.PlacementStatus)PlayerPlacementStatusField.GetValue(player)!, Is.EqualTo(Player.PlacementStatus.Valid));
    Assert.That(SetPlacementGhostValidCalls, Is.Empty);
  }

  // ==================== RemovePiece_BlockBuildMode ====================

  [Test]
  public void RemovePiece_BlockBuildMode_HandlesFallbackBypassAndBlockedCases()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var result = true;

    // Neither hovering nor last ray piece
    Assert.That(Player_Patch.RemovePiece_BlockBuildMode(player, ref result), Is.True);

    var (_, _, pieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Disabled);
    var vehPieceGo = new GameObject("wood_beam");
    vehPieceGo.transform.SetParent(pieces.transform, false);
    var vehPiece = AttachPiece(vehPieceGo);

    // Fallback to PlayerLastRayPiece when m_hoveringPiece is null
    PlayerHoveringPieceField.SetValue(player, null);
    PatchSharedData.PlayerLastRayPiece = vehPiece;
    result = true;
    Assert.That(Player_Patch.RemovePiece_BlockBuildMode(player, ref result), Is.False);
    Assert.That(result, Is.False);
    Assert.That(Messages, Has.Count.EqualTo(1));
    Assert.That(Messages[0].Message, Is.EqualTo("LOC:$valheim_vehicles_buildmode_unable_to_remove_piece_message"));

    // Bypass toggle allowed to be removed even when disabled
    var toggleGo = new GameObject(PrefabNames.WaterMaskEditModeToggle);
    toggleGo.transform.SetParent(pieces.transform, false);
    PlayerHoveringPieceField.SetValue(player, AttachPiece(toggleGo));
    Messages.Clear();
    Assert.That(Player_Patch.RemovePiece_BlockBuildMode(player, ref result), Is.True);
    Assert.That(Messages, Is.Empty);

    // Non-vehicle piece allowed
    var rockGo = new GameObject("stone_wall");
    PlayerHoveringPieceField.SetValue(player, AttachPiece(rockGo));
    Assert.That(Player_Patch.RemovePiece_BlockBuildMode(player, ref result), Is.True);

    // Enabled build mode allowed
    var (_, _, enabledPieces, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Fixed);
    var fixedGo = new GameObject("fixed_wall");
    fixedGo.transform.SetParent(enabledPieces.transform, false);
    PlayerHoveringPieceField.SetValue(player, AttachPiece(fixedGo));
    Assert.That(Player_Patch.RemovePiece_BlockBuildMode(player, ref result), Is.True);
  }

  // ==================== Player_InRepairMode & HammerItemElement_IsHammer ====================

  [Test]
  public void Player_InRepairMode_EvaluatesPlaceModeAndPieceFlags()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var table = (PieceTable)FormatterServices.GetUninitializedObject(typeof(PieceTable));
    PlayerBuildPiecesField.SetValue(player, table);

    var result = true;
    _inPlaceMode = false;
    Player_Patch.Player_InRepairMode(player, ref result);
    Assert.That(result, Is.False);

    _inPlaceMode = true;
    _selectedPiece = null;
    result = true;
    Player_Patch.Player_InRepairMode(player, ref result);
    Assert.That(result, Is.False);

    var repairPiece = AttachPiece(new GameObject("repair"));
    repairPiece.m_repairPiece = true;
    repairPiece.m_removePiece = false;
    _selectedPiece = repairPiece;
    Player_Patch.Player_InRepairMode(player, ref result);
    Assert.That(result, Is.True);

    repairPiece.m_repairPiece = false;
    repairPiece.m_removePiece = true;
    result = false;
    Player_Patch.Player_InRepairMode(player, ref result);
    Assert.That(result, Is.True);

    repairPiece.m_removePiece = false;
    result = true;
    Player_Patch.Player_InRepairMode(player, ref result);
    Assert.That(result, Is.False);
  }

  [Test]
  public void HammerItemElement_IsHammer_ExecutesForVehicleHammerAndOtherItems()
  {
    var element = (HammerItemElement)FormatterServices.GetUninitializedObject(typeof(HammerItemElement));
    var hammerItem = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = PrefabNames.VehicleHammer }
    };
    var otherItem = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "Wood" }
    };

    // Note: Player_Patch.HammerItemElement_IsHammer takes `bool __result` by value (missing `ref`).
    Assert.DoesNotThrow(() => Player_Patch.HammerItemElement_IsHammer(element, hammerItem, false));
    Assert.DoesNotThrow(() => Player_Patch.HammerItemElement_IsHammer(element, otherItem, false));
  }

  // ==================== HidePreviewComponent ====================

  [Test]
  public void HidePreviewComponent_DisablesGhostContainerOnlyForVehicles()
  {
    // Non-vehicle name
    var rockGo = new GameObject("rock");
    var rockNv = AttachZNetView(rockGo, CreateZdo(10u));
    Assert.DoesNotThrow(() => Player_Patch.HidePreviewComponent(rockNv));

    // Vehicle name without VehicleManager
    var emptyVehGo = new GameObject(PrefabNames.WaterVehicleShip);
    var emptyVehNv = AttachZNetView(emptyVehGo, CreateZdo(11u));
    Assert.DoesNotThrow(() => Player_Patch.HidePreviewComponent(emptyVehNv));

    // Vehicle with no GhostContainer child
    var (vehGo, manager, _, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    vehGo.name = $"{PrefabNames.WaterVehicleShip}(Clone)";
    var vehNv = AttachZNetView(vehGo, CreateZdo(12u));
    Assert.DoesNotThrow(() => Player_Patch.HidePreviewComponent(vehNv));

    // Vehicle with active GhostContainer child
    var ghostContainer = new GameObject(PrefabNames.GhostContainer);
    ghostContainer.transform.SetParent(vehGo.transform, false);
    ghostContainer.SetActive(true);
    Player_Patch.HidePreviewComponent(vehNv);
    Assert.That(ghostContainer.activeSelf, Is.False);
  }

  // ==================== PlacedPiece ====================

  [Test]
  public void PlacedPiece_HandlesNonPieceVehicleAndDynamicRigidbody()
  {
    // No Piece component
    var plainGo = new GameObject("plain");
    Assert.That(Player_Patch.PlacedPiece(plainGo), Is.SameAs(plainGo));

    // Vehicle prefab returns immediately
    var vehGo = new GameObject(PrefabNames.WaterVehicleShip);
    AttachPiece(vehGo);
    Assert.That(Player_Patch.PlacedPiece(vehGo), Is.SameAs(vehGo));

    // Non-kinematic rigidbody returns early after HidePreviewComponent
    var dynGo = new GameObject("cart");
    var dynNv = AttachZNetView(dynGo, CreateZdo(20u));
    AttachPiece(dynGo, nv: dynNv);
    var rb = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(dynGo, rb);
    rb.isKinematic = false;
    Assert.That(Player_Patch.PlacedPiece(dynGo), Is.SameAs(dynGo));

    // Kinematic rigidbody continues and runs TryFixPieceOverlap when PlayerLastRayPiece is null
    rb.isKinematic = true;
    Mod_PieceOverlapConfig.PieceOverlap_Enabled.Value = false;
    Assert.That(Player_Patch.PlacedPiece(dynGo), Is.SameAs(dynGo));
  }

  [Test]
  public void PlacedPiece_RoutesCultivatableUtilityPiecesAndPieceControllerPaths()
  {
    var rayGo = new GameObject("ray_surface");
    var cul = (CultivatableComponent)FormatterServices.GetUninitializedObject(typeof(CultivatableComponent));
    _unity.Registry.RegisterComponent(rayGo, cul);
    var rayPiece = AttachPiece(rayGo);
    PatchSharedData.PlayerLastRayPiece = rayPiece;

    // Without IPieceController, still calls CultivatableComponent.AddNewChild and TryFixPieceOverlap
    var plantGo = new GameObject("plant_carrot");
    var plantNv = AttachZNetView(plantGo, CreateZdo(30u));
    AttachPiece(plantGo, nv: plantNv);
    Player_Patch.PlacedPiece(plantGo);
    Assert.That(_cultivatableAddChildCalls, Is.EqualTo(1));

    // Attach IPieceController parent
    var ctrlGo = new GameObject("VehicleCtrl");
    var ctrl = ctrlGo.AddComponent<TestPieceControllerBehaviour>();
    rayGo.transform.SetParent(ctrlGo.transform, false);

    // WaterMaskEditModeToggle returns without adding
    var maskToggle = new GameObject(PrefabNames.WaterMaskEditModeToggle);
    AttachPiece(maskToggle);
    Player_Patch.PlacedPiece(maskToggle);
    ctrl.Inner.DidNotReceiveWithAnyArgs().AddTempUtilityPiece(default(GameObject)!);
    ctrl.Inner.DidNotReceiveWithAnyArgs().AddNewPiece(default!);

    // CustomWaterFloatation and BuildModeToggle add temp utility piece
    var floatGo = new GameObject(PrefabNames.CustomWaterFloatation);
    AttachPiece(floatGo);
    Player_Patch.PlacedPiece(floatGo);
    ctrl.Inner.Received(1).AddTempUtilityPiece(floatGo, false);

    var buildToggle = new GameObject(PrefabNames.BuildModeToggle);
    AttachPiece(buildToggle);
    Player_Patch.PlacedPiece(buildToggle);
    ctrl.Inner.Received(1).AddTempUtilityPiece(buildToggle, false);

    // CanPlacePiece == false -> does not call AddNewPiece or TrySetPieceToParent
    ctrl.Inner.CanPlacePiece(Arg.Any<ZNetView?>()).Returns(false);
    var wallGo = new GameObject("wood_wall");
    var wallNv = AttachZNetView(wallGo, CreateZdo(31u));
    var wallPiece = AttachPiece(wallGo, nv: wallNv);
    Player_Patch.PlacedPiece(wallGo);
    ctrl.Inner.DidNotReceiveWithAnyArgs().AddNewPiece(default!);
    ctrl.Inner.DidNotReceiveWithAnyArgs().TrySetPieceToParent(default(GameObject)!, default);

    // CanPlacePiece == true with m_nview -> calls AddNewPiece
    ctrl.Inner.CanPlacePiece(Arg.Any<ZNetView?>()).Returns(true);
    Player_Patch.PlacedPiece(wallGo);
    ctrl.Inner.Received(1).AddNewPiece(wallNv);

    // CanPlacePiece == true without m_nview -> calls TrySetPieceToParent and TryFixPieceOverlap
    PieceNViewField.SetValue(wallPiece, null);
    Player_Patch.PlacedPiece(wallGo);
    ctrl.Inner.Received(1).TrySetPieceToParent(wallGo, false);
  }

  [Test]
  public void PlacedPiece_PlantOrPickable_OnlyParentsWhenPlacedOnActiveCultivatableComponent()
  {
    var ctrlGo = new GameObject("VehicleCtrlForPlants");
    var ctrl = ctrlGo.AddComponent<TestPieceControllerBehaviour>();
    ctrl.Inner.CanPlacePiece(Arg.Any<ZNetView?>()).Returns(true);

    // 1. Active DirtFloor (isCultivatable = true) -> allows Plant and Pickable parenting
    var dirtGo = new GameObject("MBDirtFloor_2x2");
    dirtGo.transform.SetParent(ctrlGo.transform, false);
    var dirtCul = (CultivatableComponent)FormatterServices.GetUninitializedObject(typeof(CultivatableComponent));
    AccessTools.Field(typeof(CultivatableComponent), "<isCultivatable>k__BackingField")!.SetValue(dirtCul, true);
    _unity.Registry.RegisterComponent(dirtGo, dirtCul);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(dirtGo);

    var plantOnDirtGo = new GameObject("sapling_carrot");
    var plantOnDirtNv = AttachZNetView(plantOnDirtGo, CreateZdo(60u));
    AttachPiece(plantOnDirtGo, nv: plantOnDirtNv);
    _unity.Registry.RegisterComponent(plantOnDirtGo, (Plant)FormatterServices.GetUninitializedObject(typeof(Plant)));

    Player_Patch.PlacedPiece(plantOnDirtGo);
    Assert.That(_cultivatableAddChildCalls, Is.EqualTo(1));
    ctrl.Inner.Received(1).AddNewPiece(plantOnDirtNv);

    var pickableOnDirtGo = new GameObject("Pickable_Carrot");
    var pickableOnDirtNv = AttachZNetView(pickableOnDirtGo, CreateZdo(61u));
    AttachPiece(pickableOnDirtGo, nv: pickableOnDirtNv);
    _unity.Registry.RegisterComponent(pickableOnDirtGo, (Pickable)FormatterServices.GetUninitializedObject(typeof(Pickable)));

    Player_Patch.PlacedPiece(pickableOnDirtGo);
    Assert.That(_cultivatableAddChildCalls, Is.EqualTo(2));
    ctrl.Inner.Received(1).AddNewPiece(pickableOnDirtNv);

    // 2. Non-dirtfloor vehicle piece -> MUST NOT parent Plant or Pickable
    var floorGo = new GameObject("wood_floor");
    floorGo.transform.SetParent(ctrlGo.transform, false);
    PatchSharedData.PlayerLastRayPiece = AttachPiece(floorGo);

    var plantOnFloorGo = new GameObject("sapling_carrot_bad");
    var plantOnFloorNv = AttachZNetView(plantOnFloorGo, CreateZdo(62u));
    AttachPiece(plantOnFloorGo, nv: plantOnFloorNv);
    _unity.Registry.RegisterComponent(plantOnFloorGo, (Plant)FormatterServices.GetUninitializedObject(typeof(Plant)));

    Player_Patch.PlacedPiece(plantOnFloorGo);
    ctrl.Inner.DidNotReceive().AddNewPiece(plantOnFloorNv);
    ctrl.Inner.DidNotReceiveWithAnyArgs().TrySetPieceToParent(default(GameObject)!, default);

    var pickableOnFloorGo = new GameObject("Pickable_Stone_bad");
    var pickableOnFloorNv = AttachZNetView(pickableOnFloorGo, CreateZdo(63u));
    AttachPiece(pickableOnFloorGo, nv: pickableOnFloorNv);
    _unity.Registry.RegisterComponent(pickableOnFloorGo, (Pickable)FormatterServices.GetUninitializedObject(typeof(Pickable)));

    Player_Patch.PlacedPiece(pickableOnFloorGo);
    ctrl.Inner.DidNotReceive().AddNewPiece(pickableOnFloorNv);
    ctrl.Inner.DidNotReceiveWithAnyArgs().TrySetPieceToParent(default(GameObject)!, default);

    // 3. Inactive CultivatableComponent (isCultivatable = false) -> MUST NOT parent Plant or Pickable
    AccessTools.Field(typeof(CultivatableComponent), "<isCultivatable>k__BackingField")!.SetValue(dirtCul, false);
    PatchSharedData.PlayerLastRayPiece = dirtGo.GetComponent<Piece>();

    Player_Patch.PlacedPiece(plantOnFloorGo);
    Player_Patch.PlacedPiece(pickableOnFloorGo);
    ctrl.Inner.DidNotReceive().AddNewPiece(plantOnFloorNv);
    ctrl.Inner.DidNotReceive().AddNewPiece(pickableOnFloorNv);
    ctrl.Inner.DidNotReceiveWithAnyArgs().TrySetPieceToParent(default(GameObject)!, default);
  }

  // ==================== UpdatePlacementGhost_InjectRotation (DEBUG) ====================

#if DEBUG
  [Test]
  public void UpdatePlacementGhost_InjectRotation_AppliesLocalSnappointRotationWhenEnabled()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var ghost = new GameObject($"{PrefabNames.ValheimVehiclesPrefix}Cannon");
    ghost.transform.rotation = Quaternion.identity;
    PlayerPlacementGhostField.SetValue(player, ghost);

    var snap0 = new GameObject("snap0").transform;
    var snap1 = new GameObject("snap1").transform;
    snap1.localRotation = Quaternion.Euler(45f, 0f, 0f);
    var snaps = new List<Transform> { snap0, snap1 };
    PlayerTempSnapPoints1Field.SetValue(player, snaps);
    PlayerManualSnapPointField.SetValue(player, 1);
    PlayerPlaceRotationField.SetValue(player, 2); // 2 * 22.5 = 45 yaw

    // Config disabled -> no change
    PatchConfig.Experimental_SnappointRotationalPatch.Value = false;
    Player_Patch.UpdatePlacementGhost_InjectRotation(player);
    Assert.That(Quaternion.Angle(ghost.transform.rotation, Quaternion.identity), Is.LessThan(0.01f));

    // Config enabled -> applies rotation
    PatchConfig.Experimental_SnappointRotationalPatch.Value = true;
    Player_Patch.UpdatePlacementGhost_InjectRotation(player);
    var expected = Quaternion.Euler(0f, 45f, 0f) * snap1.localRotation;
    Assert.That(Quaternion.Angle(ghost.transform.rotation, expected), Is.LessThan(0.01f),
      $"actual={ghost.transform.rotation} expected={expected} snap={snap1.localRotation} rotDeg={PlayerPlaceRotationDegreesField.GetValue(player)} rot={PlayerPlaceRotationField.GetValue(player)}");

    // Non-VV ghost name -> no change
    ghost.name = "vanilla_wood";
    ghost.transform.rotation = Quaternion.identity;
    Player_Patch.UpdatePlacementGhost_InjectRotation(player);
    Assert.That(Quaternion.Angle(ghost.transform.rotation, Quaternion.identity), Is.LessThan(0.01f));

    // Out of range manual snap index -> no change
    ghost.name = $"{PrefabNames.ValheimVehiclesPrefix}Cannon";
    PlayerManualSnapPointField.SetValue(player, 0);
    Player_Patch.UpdatePlacementGhost_InjectRotation(player);
    Assert.That(Quaternion.Angle(ghost.transform.rotation, Quaternion.identity), Is.LessThan(0.01f));

    // Null ghost -> no throw
    PlayerPlacementGhostField.SetValue(player, null);
    Assert.DoesNotThrow(() => Player_Patch.UpdatePlacementGhost_InjectRotation(player));
  }
#endif

  // ==================== TryFixPieceOverlap ====================

  [Test]
  public void TryFixPieceOverlap_RespectsConfigAndRunsOverlapUtility()
  {
    var go = new GameObject("wood_floor");
    var mf = (MeshFilter)FormatterServices.GetUninitializedObject(typeof(MeshFilter));
    _unity.Registry.RegisterComponent(go, mf);
    var mr = (MeshRenderer)FormatterServices.GetUninitializedObject(typeof(MeshRenderer));
    _unity.Registry.RegisterComponent(go, mr);

    Mod_PieceOverlapConfig.PieceOverlap_Enabled.Value = false;
    Assert.DoesNotThrow(() => Player_Patch.TryFixPieceOverlap(go));

    // Enabled without Piece component -> falls back to root transform callback safely
    Mod_PieceOverlapConfig.PieceOverlap_Enabled.Value = true;
    _overlapBoxNonAllocCount = 0;
    Assert.DoesNotThrow(() => Player_Patch.TryFixPieceOverlap(go));

    // Enabled with Piece component and ZNetView -> runs move callback safely
    var zdo = CreateZdo(40u);
    var nv = AttachZNetView(go, zdo);
    AttachPiece(go, nv: nv);
    Assert.DoesNotThrow(() => Player_Patch.TryFixPieceOverlap(go));
  }

  // ==================== CanHitPiece ====================

  [Test]
  public void CanHitPiece_ReturnsTrueOnlyWhenParentControllerAllowsRaycast()
  {
    var plainGo = new GameObject("plain");
    var plainCol = AttachCollider(plainGo);
    Assert.That(Player_Patch.CanHitPiece(plainCol), Is.False);

    var ctrlGo = new GameObject("ctrl");
    var ctrl = ctrlGo.AddComponent<TestPieceControllerBehaviour>();
    ctrl.Inner.ComponentName.Returns(PrefabNames.SwivelPrefabName);
    ctrl.Inner.CanRaycastHitPiece().Returns(false);

    var childGo = new GameObject("child");
    childGo.transform.SetParent(ctrlGo.transform, false);
    var childCol = AttachCollider(childGo);
    Assert.That(Player_Patch.CanHitPiece(childCol), Is.False);

    ctrl.Inner.CanRaycastHitPiece().Returns(true);
    Assert.That(Player_Patch.CanHitPiece(childCol), Is.True);
  }

  // ==================== HandleGameObjectRayCast & PieceRayTest ====================

  [Test]
  public void HandleGameObjectRayCast_HandlesMissDisallowedAndValidHitWithAndWithoutVehicleTransform()
  {
    var (_, player, _, _, _) = CreatePlayer();
    player.transform.position = new Vector3(1f, 2f, 3f);

    var ctrlGo = new GameObject("ctrl");
    var ctrl = ctrlGo.AddComponent<TestPieceControllerBehaviour>();
    var pieceGo = new GameObject("deck_piece");
    pieceGo.transform.SetParent(ctrlGo.transform, false);
    var expectedPiece = AttachPiece(pieceGo);
    var hitCol = AttachCollider(pieceGo);

    var point = Vector3.zero;
    var normal = Vector3.zero;
    Piece? piece = null;
    Heightmap? heightmap = null;
    Collider? waterSurface = null;
    var result = false;

    // Miss
    _raycastHandler = (_, _, _, _) => (false, default);
    Player_Patch.HandleGameObjectRayCast(
      null, ~0, player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false, out var shouldRunOrig);
    Assert.That(shouldRunOrig, Is.True);

    // Hit but CanHitPiece == false
    ctrl.Inner.CanRaycastHitPiece().Returns(false);
    var fakeHit = MakeHit(hitCol, new Vector3(4f, 5f, 6f), Vector3.up, 2f);
    _raycastHandler = (_, _, _, _) => (true, fakeHit);
    Player_Patch.HandleGameObjectRayCast(
      null, ~0, player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false, out shouldRunOrig);
    Assert.That(shouldRunOrig, Is.True);

    // Valid hit with vehicle transform
    ctrl.Inner.CanRaycastHitPiece().Returns(true);
    var vehTransform = new GameObject("Vehicle").transform;
    vehTransform.rotation = Quaternion.Euler(0f, 90f, 0f);
    Player_Patch.HandleGameObjectRayCast(
      vehTransform, ~0, player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false, out shouldRunOrig);
    Assert.That(shouldRunOrig, Is.False);
    Assert.That(result, Is.True);
    Assert.That(piece, Is.SameAs(expectedPiece));
    Assert.That(point, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(normal, Is.EqualTo(Vector3.up));
    Assert.That(heightmap, Is.Null);
    Assert.That(waterSurface, Is.Null);
  }

  [Test]
  public void PieceRayTestPrefixAndPostfix_DelegatesAndUpdatesLastRayPiece()
  {
    var activatorGo = new GameObject("Activator");
    activatorGo.AddComponent<TestRaycastActivatorBehaviour>();
    var (playerGo, player, _, _, _) = CreatePlayer();
    playerGo.transform.SetParent(activatorGo.transform, false);

    var point = Vector3.zero;
    var normal = Vector3.zero;
    Piece? piece = null;
    Heightmap? heightmap = null;
    Collider? waterSurface = null;
    var result = false;

    _raycastHandler = (_, _, _, _) => (false, default);
    var shouldRun = Player_Patch.PieceRayTest(
      player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false);
    Assert.That(shouldRun, Is.True);

    var lastPiece = AttachPiece(new GameObject("last_piece"));
    piece = lastPiece;
    Player_Patch.PieceRayTestPostfix(
      player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false);
    Assert.That(PatchSharedData.PlayerLastRayPiece, Is.SameAs(lastPiece));

#if DEBUG
    // Postfix recheck when piece == null -> still null
    piece = null;
    result = false;
    _raycastHandler = (_, _, _, _) => (false, default);
    Player_Patch.PieceRayTestPostfix(
      player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, false);
    Assert.That(PatchSharedData.PlayerLastRayPiece, Is.Null);

    // Postfix recheck when piece == null -> finds valid hit
    var foundGo = new GameObject("found_piece");
    var foundPiece = AttachPiece(foundGo);
    var foundCol = AttachCollider(foundGo);
    var foundHit = MakeHit(foundCol, player.m_eye.position + Vector3.forward, Vector3.up, 1f);
    _raycastHandler = (_, _, _, _) => (true, foundHit);
    Player_Patch.PieceRayTestPostfix(
      player, ref result, ref point, ref normal, ref piece, ref heightmap, ref waterSurface, true);
    Assert.That(result, Is.True);
    Assert.That(piece, Is.SameAs(foundPiece));
    Assert.That(PatchSharedData.PlayerLastRayPiece, Is.SameAs(foundPiece));
#endif
  }

#if DEBUG
  [Test]
  public void PieceRayTestDebugHelper_HandlesWaterLayerDistanceAndRigidbodyChecks()
  {
    var (_, player, _, _, _) = CreatePlayer();
    player.m_maxPlaceDistance = 5f;
    var ghost = new GameObject("ghost");
    AttachPiece(ghost, extraDist: 3);
    PlayerPlacementGhostField.SetValue(player, ghost);

    var hitGo = new GameObject("target");
    var hitPiece = AttachPiece(hitGo);
    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(hitGo, body);
    var bodyCol = AttachCollider(hitGo, body);

    // Hit with attachedRigidbody fails
    _raycastHandler = (_, _, _, _) => (true, MakeHit(bodyCol, Vector3.forward, Vector3.up, 1f));
    Assert.That(Player_Patch.PieceRayTest(player, out _, out _, out _, out _, out _, false), Is.False);

    // Hit beyond maxPlaceDistance + extraPlacementDistance fails
    var plainCol = AttachCollider(new GameObject("plain_target"));
    _raycastHandler = (_, _, _, _) => (true, MakeHit(plainCol, new Vector3(0f, 0f, 20f), Vector3.up, 20f));
    Assert.That(Player_Patch.PieceRayTest(player, out _, out _, out _, out _, out _, false), Is.False);

    // Valid hit within extended distance
    var validGo = new GameObject("valid_target");
    var validPiece = AttachPiece(validGo);
    var validCol = AttachCollider(validGo);
    _raycastHandler = (_, _, _, _) => (true, MakeHit(validCol, new Vector3(0f, 0f, 6f), Vector3.up, 6f));
    Assert.That(Player_Patch.PieceRayTest(player, out var p, out var n, out var pc, out _, out var ws, false), Is.True);
    Assert.That(pc, Is.SameAs(validPiece));
    Assert.That(ws, Is.Null);
    Assert.That(p, Is.EqualTo(new Vector3(0f, 0f, 6f)));
    Assert.That(n, Is.EqualTo(Vector3.up));
    Assert.That(hitPiece, Is.Not.Null);

    // Valid hit on Water layer returns waterSurface collider
    var waterGo = new GameObject("water_surface") { layer = 4 };
    var waterCol = AttachCollider(waterGo);
    _raycastHandler = (_, _, _, _) => (true, MakeHit(waterCol, new Vector3(0f, 0f, 4f), Vector3.up, 4f));
    Assert.That(Player_Patch.PieceRayTest(player, out _, out _, out _, out _, out var waterSurf, true), Is.True);
    Assert.That(waterSurf, Is.SameAs(waterCol));
  }
#endif

  // ==================== Player_Save ====================

  [Test]
  public void Player_Save_AddsTempParentOnlyWhenRecentlyGrounded()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var groundCol = AttachCollider(new GameObject("deck"));

    PlayerLastGroundColliderField.SetValue(player, null);
    PlayerLastGroundTouchField.SetValue(player, 0.1f);
    Player_Patch.Player_Save(player, new ZPackage());
    Assert.That(_addTempParentCalls, Is.EqualTo(0));

    PlayerLastGroundColliderField.SetValue(player, groundCol);
    PlayerLastGroundTouchField.SetValue(player, 0.5f);
    Player_Patch.Player_Save(player, new ZPackage());
    Assert.That(_addTempParentCalls, Is.EqualTo(0));

    PlayerLastGroundTouchField.SetValue(player, 0.1f);
    Player_Patch.Player_Save(player, new ZPackage());
    Assert.That(_addTempParentCalls, Is.EqualTo(1));
  }

  // ==================== FindHoverObject ====================

  [Test]
  public void FindHoverObject_CoversSortingCreatureLeverRigidbodyHostAndRopeRedirect()
  {
    var (playerGo, player, _, _, _) = CreatePlayer();
    var findHover = GetPrivateStatic("FindHoverObject");

    // 1. Empty hits still call TryRedirectDraggedRopeHover
    var tools = Substitute.For<IToolsService>();
    var redirectedGo = new GameObject("DraggedRope");
    tools.TryRedirectDraggedRopeHover(ref Arg.Any<GameObject?>()).Returns(ci =>
    {
      ci[0] = redirectedGo;
      return true;
    });
    ToolsServiceRegistry.Register(tools);
    _raycastAllResults = Array.Empty<RaycastHit>();

    var args = new object?[] { player, null, null };
    var runOrig = (bool)findHover.Invoke(null, args)!;
    Assert.That(runOrig, Is.False);
    Assert.That(args[1], Is.SameAs(redirectedGo));
    Assert.That(args[2], Is.Null);

    // 2. Skip self rigidbody, pick hoverCreature, pick closer Hoverable
    ToolsServiceRegistry.Register(NoOpToolsService.Instance);
    var selfBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(playerGo, selfBody);
    var selfCol = AttachCollider(playerGo, selfBody);

    var npcGo = new GameObject("Greyling");
    var npc = (Character)FormatterServices.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(npcGo, npc);
    var npcCol = AttachCollider(npcGo);

    var hoverGo = new GameObject("Chest");
    hoverGo.AddComponent<TestHoverable>();
    var hoverCol = AttachCollider(hoverGo);

    _raycastAllResults = new[]
    {
      MakeHit(selfCol, Vector3.zero, Vector3.up, 0.5f),
      MakeHit(hoverCol, Vector3.forward * 2f, Vector3.up, 3f),
      MakeHit(npcCol, Vector3.forward * 1f, Vector3.up, 1f)
    };
    args = new object?[] { player, null, null };
    findHover.Invoke(null, args);
    Assert.That(args[2], Is.SameAs(npc));
    Assert.That(args[1], Is.SameAs(npcGo));

    // 3. Lever with IHoverableObj parent redirects hover to parent
    var leverRoot = new GameObject("LeverRoot");
    leverRoot.AddComponent<TestHoverableObj>();
    var leverChild = new GameObject("lever_handle");
    leverChild.transform.SetParent(leverRoot.transform, false);
    var leverCol = AttachCollider(leverChild);
    _raycastAllResults = new[] { MakeHit(leverCol, Vector3.forward, Vector3.up, 1f) };
    args = new object?[] { player, null, null };
    findHover.Invoke(null, args);
    Assert.That(args[1], Is.SameAs(leverRoot));

    // 4. Attached rigidbody without IPieceActivatorHost -> returns body.gameObject
    var crateGo = new GameObject("Crate");
    var crateBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(crateGo, crateBody);
    var crateCol = AttachCollider(new GameObject("CrateChild"), crateBody);
    _raycastAllResults = new[] { MakeHit(crateCol, Vector3.forward, Vector3.up, 1f) };
    args = new object?[] { player, null, null };
    findHover.Invoke(null, args);
    Assert.That(args[1], Is.SameAs(crateGo));

    // 5. Attached rigidbody under IPieceActivatorHost -> returns collider.gameObject
    var hostGo = new GameObject("Host");
    hostGo.AddComponent<TestPieceActivatorHostBehaviour>();
    var shipBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(hostGo, shipBody);
    var deckPieceGo = new GameObject("DeckPiece");
    deckPieceGo.transform.SetParent(hostGo.transform, false);
    var deckCol = AttachCollider(deckPieceGo, shipBody);
    _raycastAllResults = new[] { MakeHit(deckCol, Vector3.forward, Vector3.up, 1f) };
    args = new object?[] { player, null, null };
    findHover.Invoke(null, args);
    Assert.That(args[1], Is.SameAs(deckPieceGo));

    // 6. Hit beyond maxInteractDistance leaves hover null while capturing hoverCreature
    var farNpcGo = new GameObject("FarGreyling");
    var farNpc = (Character)FormatterServices.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(farNpcGo, farNpc);
    var farNpcCol = AttachCollider(farNpcGo);
    _raycastAllResults = new[] { MakeHit(farNpcCol, Vector3.forward * 20f, Vector3.up, 20f) };
    args = new object?[] { player, null, null };
    findHover.Invoke(null, args);
    Assert.That(args[1], Is.Null);
    Assert.That(args[2], Is.SameAs(farNpc));
  }

  // ==================== AttachStop ====================

  [Test]
  public void AttachStop_ClearsControllingAndResetsIkWeightsOnlyWhenSteppingOffLadder()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var (_, _, pieces, onboard, _) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    var attachParent = new GameObject("LadderRoot");
    attachParent.transform.SetParent(pieces.transform, false);
    var attachPoint = new GameObject("AttachPoint");
    attachPoint.transform.SetParent(attachParent.transform, false);

    // Not attached -> still restores collisions
    _isAttached = false;
    Assert.That(Player_Patch.AttachStop(player), Is.True);
    Assert.That(_restoreColliderCollisionsCalls, Is.EqualTo(1));

    // Attached, TryStepOffLadder == false -> clears controlling player, does NOT reset IK
    _isAttached = true;
    onboard.playerControllingVehicle = _playerIdReturn;
    PlayerAttachPointField.SetValue(player, attachPoint.transform);
    var tools = Substitute.For<IToolsService>();
    tools.TryStepOffLadder(attachParent.transform, player).Returns(false);
    ToolsServiceRegistry.Register(tools);

    Assert.That(Player_Patch.AttachStop(player), Is.True);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
    Assert.That(IkPositionCalls, Is.Empty);
    Assert.That(IkRotationCalls, Is.Empty);
    Assert.That(_restoreColliderCollisionsCalls, Is.EqualTo(2));

    // Attached, TryStepOffLadder == true -> resets all 4 hand IK weights to 0
    onboard.playerControllingVehicle = _playerIdReturn;
    tools.TryStepOffLadder(attachParent.transform, player).Returns(true);
    Assert.That(Player_Patch.AttachStop(player), Is.True);
    Assert.That(IkPositionCalls, Has.Count.EqualTo(2));
    Assert.That(IkRotationCalls, Has.Count.EqualTo(2));
    Assert.That(IkPositionCalls.Select(c => c.Goal), Is.EquivalentTo(new[] { LeftHandGoal, RightHandGoal }));
    Assert.That(IkRotationCalls.Select(c => c.Goal), Is.EquivalentTo(new[] { LeftHandGoal, RightHandGoal }));
    Assert.That(IkPositionCalls.All(c => c.Weight == 0f), Is.True);
    Assert.That(IkRotationCalls.All(c => c.Weight == 0f), Is.True);
  }

  // ==================== GetAnchorKey & SetControls ====================

  [Test]
  public void GetAnchorKey_DelegatesToVehicleMovementController()
  {
    var method = GetPrivateStatic("GetAnchorKey");
    _anchorKeyDown = false;
    Assert.That((bool)method.Invoke(null, null)!, Is.False);
    _anchorKeyDown = true;
    Assert.That((bool)method.Invoke(null, null)!, Is.True);
  }

  [Test]
  public void SetControls_HandlesLadderAndSteeringWheelBranches()
  {
    var (_, player, _, _, _) = CreatePlayer();
    var attachParent = new GameObject("AttachParent");
    var attachPoint = new GameObject("AttachPoint");
    attachPoint.transform.SetParent(attachParent.transform, false);
    PlayerAttachPointField.SetValue(player, attachPoint.transform);

    // Not attached -> returns true
    _isAttached = false;
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, false, false, false, false), Is.True);

    // Attached, ladder handles input -> returns false
    _isAttached = true;
    var tools = Substitute.For<IToolsService>();
    tools.TryMoveOnLadder(attachParent.transform, player, 1f).Returns(true);
    ToolsServiceRegistry.Register(tools);
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, false, false, false, false), Is.False);

    // Attached, ladder declines and no wheel -> returns true
    tools.TryMoveOnLadder(attachParent.transform, player, 1f).Returns(false);
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, false, false, false, false), Is.True);

    // Attached, jump skips ladder check -> no wheel -> returns true
    tools.ClearReceivedCalls();
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, true, false, false, false), Is.True);
    tools.DidNotReceiveWithAnyArgs().TryMoveOnLadder(default, default, default);

    // Attached to steering wheel without doodadController -> returns true
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(attachParent, wheel);
    PlayerDoodadControllerField.SetValue(player, null);
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, true, false, false, false), Is.True);

    // Attached to steering wheel with doodadController -> calls SetDoodadControlls and returns false
    PlayerDoodadControllerField.SetValue(player, Substitute.For<IDoodadController>());
    Assert.That(Player_Patch.SetControls(player, Vector3.forward, false, false, false, false, false, true, false, false, false), Is.False);
    Assert.That(_setDoodadControllsCalls, Is.EqualTo(1));
  }

  // ==================== ShouldBlockPlacementInWater ====================

  [Test]
  public void ShouldBlockPlacementInWater_EvaluatesAllModesAndZones()
  {
    var (_, player, _, _, _) = CreatePlayer();
    Player.m_localPlayer = player;
    var pieceGo = new GameObject("hearth");
    var piece = AttachPiece(pieceGo, noInWater: true);

    // Null piece -> false
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(null), Is.False);

    // Null config entry falls back to Disabled -> blocks when m_noInWater is true
    var savedEntry = WaterConfig.UnderwaterAccessMode;
    WaterConfig.UnderwaterAccessMode = null!;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.True);
    WaterConfig.UnderwaterAccessMode = savedEntry;

    // m_noInWater == false -> never blocked
    piece.m_noInWater = false;
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.False);

    // Everywhere -> never blocked
    piece.m_noInWater = true;
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.False);

    // OnboardOrWaterMask outside zone & not onboard -> blocked
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    _isPointInWaterFreeZoneFunc = _ => false;
    _isWithinVehicle = false;
    _isPlayerOnboard = false;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.True);

    // Piece within vehicle in OnboardOnly mode -> allowed
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOnly;
    _isWithinVehicle = true;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.False);

    // Player onboard -> allowed
    _isWithinVehicle = false;
    _isPlayerOnboard = true;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.False);

    // Inside water-free zone -> allowed
    _isPlayerOnboard = false;
    _isPointInWaterFreeZoneFunc = _ => true;
    Assert.That(Player_Patch.ShouldBlockPlacementInWater(piece), Is.False);
    Assert.That(_isPointInWaterFreeZoneCalls, Is.GreaterThan(0));
  }

  // ==================== GetControlledShip / HandleGetControlledShip ====================

  [Test]
  public void HandleGetControlledShip_AndPrefix_HandleNullMbRaftValidAndInvalidControllers()
  {
    var (_, player, _, _, _) = CreatePlayer();
    Player.m_localPlayer = player;

    // No doodadController -> null, prefix returns true
    PlayerDoodadControllerField.SetValue(player, null);
    Assert.That(Player_Patch.HandleGetControlledShip(), Is.Null);
    Assert.That(Player_Patch.GetControlledShip(player, null), Is.True);

    // MBRaft controlled component -> returned even if IsValid() is false
    var raftGo = new GameObject(PrefabNames.MBRaft);
    var raftComp = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(raftGo, raftComp);
    var doodad = Substitute.For<IDoodadController>();
    doodad.GetControlledComponent().Returns(raftComp);
    doodad.IsValid().Returns(false);
    PlayerDoodadControllerField.SetValue(player, doodad);
    Assert.That(Player_Patch.HandleGetControlledShip(player), Is.SameAs(raftComp));
    // Note: Player_Patch.GetControlledShip takes `object? __result` by value (missing `ref`).
    Assert.That(Player_Patch.GetControlledShip(player, null), Is.False);

    // Non-MBRaft implementing IVehicleBaseProperties -> returned only when valid
    var otherGo = new GameObject("CustomVehicle");
    var otherComp = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(otherGo, otherComp);
    doodad.GetControlledComponent().Returns(otherComp);
    doodad.IsValid().Returns(false);
    Assert.That(Player_Patch.HandleGetControlledShip(player), Is.Null);

    doodad.IsValid().Returns(true);
    Assert.That(Player_Patch.HandleGetControlledShip(player), Is.SameAs(otherComp));
    Assert.That(Player_Patch.GetControlledShip(player, null), Is.False);

    // Valid non-IVehicleBaseProperties component -> null
    var plainComp = new GameObject("PlainChair").AddComponent<TestHoverable>();
    doodad.GetControlledComponent().Returns(plainComp);
    Assert.That(Player_Patch.HandleGetControlledShip(player), Is.Null);
  }

  // ==================== ReleasePlayerVehicleControl & ContinueLogout ====================

  [Test]
  public void Game_ContinueLogout_ReleaseVehicleControl_GuardsNullAndDelegates()
  {
    var method = GetPrivateStatic("Game_ContinueLogout_ReleaseVehicleControl");
    Player.m_localPlayer = null;
    Assert.DoesNotThrow(() => method.Invoke(null, null));

    var (playerGo, player, _, _, _) = CreatePlayer();
    var (_, manager, _, _, _) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    playerGo.transform.SetParent(manager.transform, false);
    PlayerDoodadControllerField.SetValue(player, Substitute.For<IDoodadController>());
    _isAttached = true;
    Player.m_localPlayer = player;

    method.Invoke(null, null);

    Assert.That(_attachStopCalls, Is.EqualTo(1));
    Assert.That(PlayerDoodadControllerField.GetValue(player), Is.Null);
    Assert.That(playerGo.transform.parent, Is.Null);
  }

  [Test]
  public void ReleasePlayerVehicleControl_HandlesWheelZdoUserAndUnparentingOptions()
  {
    Assert.DoesNotThrow(() => Player_Patch.ReleasePlayerVehicleControl(null, true, true));

    // 1. Wheel resolved from attachPoint.parent + ControllersInstance
    var (playerGo, player, _, _, _) = CreatePlayer();
    var (rootGo, manager, pieces, onboard, movement) = CreateVehicleHierarchy(VehicleBuildMode.Expandable);
    var controllers = Substitute.For<IVehicleControllers>();
    controllers.PiecesController.Returns(pieces);
    controllers.MovementController.Returns(movement);

    var wheelGo = new GameObject("SteeringWheel");
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    wheel.ControllersInstance = controllers;

    var attachPoint = new GameObject("AttachPoint");
    attachPoint.transform.SetParent(wheelGo.transform, false);

    PlayerAttachPointField.SetValue(player, attachPoint.transform);
    PlayerDoodadControllerField.SetValue(player, wheel);
    playerGo.transform.SetParent(pieces.transform, false);
    onboard.playerControllingVehicle = _playerIdReturn;
    _isAttached = true;

    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: true, callAttachStop: true);

    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
    Assert.That(_sendReleaseControlCalls, Is.EqualTo(1));
    Assert.That(_attachStopCalls, Is.EqualTo(1));
    Assert.That(PlayerDoodadControllerField.GetValue(player), Is.Null);
    Assert.That(playerGo.transform.parent, Is.Null);

    // 2. No wheel, movement ZDO s_user matches playerId -> still sends release control
    var moveZdo = CreateZdo(90u);
    moveZdo.Set(ZDOVars.s_user, _playerIdReturn);
    movement.m_nview = AttachZNetView(movement.gameObject, moveZdo);
    PlayerAttachPointField.SetValue(player, null);
    playerGo.transform.SetParent(pieces.transform, false);
    _sendReleaseControlCalls = 0;

    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: false, callAttachStop: false);
    Assert.That(_sendReleaseControlCalls, Is.EqualTo(1));
    Assert.That(playerGo.transform.parent, Is.SameAs(pieces.transform));

    // 3. No wheel, movement ZDO s_user belongs to someone else -> does NOT send release control
    moveZdo.Set(ZDOVars.s_user, 9999L);
    _sendReleaseControlCalls = 0;
    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: true, callAttachStop: false);
    Assert.That(_sendReleaseControlCalls, Is.EqualTo(0));
    Assert.That(playerGo.transform.parent, Is.Null);

    // 4. Unrelated parent is preserved when unparentFromVehicle == true
    var house = new GameObject("RegularHouse").transform;
    playerGo.transform.SetParent(house, false);
    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: true, callAttachStop: false);
    Assert.That(playerGo.transform.parent, Is.SameAs(house));

    // 5. Wheel resolved solely from attachPoint.parent when m_doodadController is null
    PlayerAttachPointField.SetValue(player, attachPoint.transform);
    PlayerDoodadControllerField.SetValue(player, null);
    _sendReleaseControlCalls = 0;
    onboard.playerControllingVehicle = _playerIdReturn;
    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: false, callAttachStop: false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
    Assert.That(_sendReleaseControlCalls, Is.EqualTo(1));
    Assert.That(rootGo, Is.Not.Null);
    Assert.That(manager, Is.Not.Null);
  }
}
