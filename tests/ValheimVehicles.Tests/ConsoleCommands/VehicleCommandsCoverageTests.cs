using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.ConsoleCommands;

[TestFixture]
[NonParallelizable]
public class VehicleCommandsCoverageTests
{
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo ZNetViewZdoField = typeof(ZNetView).GetField("m_zdo", AnyInstance)!;
  private static readonly FieldInfo ZNetViewBodyField = typeof(ZNetView).GetField("m_body", AnyInstance)!;
  private static readonly FieldInfo ZdoPositionField = typeof(ZDO).GetField("m_position", AnyInstance)!;
  private static readonly FieldInfo CharBodyField = typeof(Character).GetField("m_body", AnyInstance)!;
  private static readonly FieldInfo CharNviewField = typeof(Character).GetField("m_nview", AnyInstance)!;
  private static readonly FieldInfo CharFallTimerField = typeof(Character).GetField("m_fallTimer", AnyInstance)!;
  private static readonly FieldInfo CharMaxAirField = typeof(Character).GetField("m_maxAirAltitude", AnyInstance)!;

  private static ZDO? GetNvZdo(ZNetView? nv) => nv != null ? (ZDO?)ZNetViewZdoField.GetValue(nv) : null;
  private static void SetNvZdo(ZNetView nv, ZDO? zdo) => ZNetViewZdoField.SetValue(nv, zdo);
  private static Rigidbody? GetNvBody(ZNetView nv) => (Rigidbody?)ZNetViewBodyField.GetValue(nv);
  private static void SetNvBody(ZNetView nv, Rigidbody rb) => ZNetViewBodyField.SetValue(nv, rb);
  private static void SetZdoPos(ZDO zdo, Vector3 pos) => ZdoPositionField.SetValue(zdo, pos);
  private static Rigidbody GetCharBody(Character c) => (Rigidbody)CharBodyField.GetValue(c)!;
  private static void SetCharBody(Character c, Rigidbody rb) => CharBodyField.SetValue(c, rb);
  private static ZNetView GetCharNview(Character c) => (ZNetView)CharNviewField.GetValue(c)!;
  private static void SetCharNview(Character c, ZNetView nv) => CharNviewField.SetValue(c, nv);
  private static float GetCharFallTimer(Character c) => (float)CharFallTimerField.GetValue(c)!;
  private static void SetCharFallTimer(Character c, float val) => CharFallTimerField.SetValue(c, val);
  private static float GetCharMaxAir(Character c) => (float)CharMaxAirField.GetValue(c)!;
  private static void SetCharMaxAir(Character c, float val) => CharMaxAirField.SetValue(c, val);

  private string _tempConfigPath = null!;
  private UnityTestHarness _unity = null!;
  private Harmony? _harmony;

  private sealed class FakeRbState
  {
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;
    public Vector3 CenterOfMass;
    public bool IsKinematic;
    public Vector3 LinearVelocity;
    public Vector3 AngularVelocity;
    public int MoveCount;
    public int MoveRotationCount;
  }

  private static readonly Dictionary<Rigidbody, FakeRbState> RbStates = new();
  private static FakeRbState GetRb(Rigidbody rb)
  {
    if (!RbStates.TryGetValue(rb, out var s)) { s = new FakeRbState(); RbStates[rb] = s; }
    return s;
  }

  private Player? _origLocalPlayer;
  private ZNet? _origZNet;
  private Game? _origGame;
  private GameCamera? _origGameCamera;
  private ZoneSystem? _origZoneSystem;
  private ZNetScene? _origZNetScene;
  private Console? _origConsole;
  private bool _origIsEditMode;
  private bool _origIsManualEditMode;
  private float _origPositionLerp;
  private float _origRotationLerp;
  private VehicleUIPanel? _origUiPanelInstance;
  private ZdoWatchController? _origZdoWatchInstance;

  // Hook state
  private static bool _hookIsLocalPlayerAdmin;
  private static bool _hookZNetIsServer;
  private static bool _hookThrowOnAdminCheck;
  private static readonly List<Vector3> HookReferencePositions = new();
  private static readonly List<string> HookPlayerMessages = new();
  private static readonly List<string> HookConsoleMessages = new();
  private static readonly List<IEnumerator> HookStartedCoroutines = new();
  private static readonly List<string> HookStoppedCoroutines = new();
  private static bool _hookRunStartedCoroutinesImmediately;
  private static bool _hookReturnNonNullCoroutineHandle = true;

  // Physics / Raycast hooks
  private static readonly Dictionary<int, Collider> RaycastHitColliders = new();
  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", AnyInstance)!;
  private static int _nextHitHandle = 1;
  private static Collider? _hookRaycastSingleHit;
  private static Collider[] _hookRaycastNonAllocHits = Array.Empty<Collider>();
  private static Collider[] _hookBoxCastNonAllocHits = Array.Empty<Collider>();
  private static Collider[] _hookOverlapSphereHits = Array.Empty<Collider>();
  private static readonly List<(Collider A, Collider B, bool Ignore)> HookIgnoreCollisionCalls = new();

  // Command side-effect trackers
  private static int _hookForceTakeoverCalls;
  private static long _hookForceTakeoverPlayerId;
  private static bool _hookIsCharacterOnboard;
  private static int _hookRecoverRaftCalls;
  private static int _hookSendToggleOceanSwayCalls;
  private static int _hookFixShipRotationCalls;
  private static int _hookClearBoundaryChunkCalls;
  private static int _hookStartJitterCalls;
  private static int _hookStopJitterCalls;
  private static int _hookDeduplicatePortalsCalls;
  private static int _hookManualRecenterCalls;
  private static bool _hookRequestForceDestroyResult = true;
  private static int _hookRequestForceDestroyCalls;
  private static int _hookStartSelfDestructCalls;
  private static int _hookWaterZoneToggleEditModeCalls;
  private static int _hookAddOrRemoveDebuggerCalls;
  private static int _hookSyncAllPrefabsCalls;
  private static int _hookSyncNowCalls;
  private static int _hookSyncVelocityCalls;
  private static int _hookOpenPanelCalls;
  private static VehicleGuiTab? _hookLastOpenedTab;
  private static int _hookClosePanelCalls;
  private static readonly List<bool> HookSetIsTeleportingCalls = new();
  private static readonly List<(Player Player, Vector3 Pos)> HookRemoteTeleportCalls = new();
  private static bool _hookStampThrows;
  private static Dictionary<ZNetView, Vector3> _hookStampResult = new();
  private static bool _hookPokeLocalZone = true;
  private static bool _hookSpawnZone = true;
  private static int _hookCreateLocalZonesCalls;
  private static bool _hookIsZoneGenerated = true;
  private static bool _hookIsZoneLoaded = true;
  private static float _hookGroundHeight = 10f;
  private static World? _hookHostedWorld;
  private static bool _hookThrowOnSaveSystem;
  private static readonly Dictionary<int, ZDO> HookWatchedZdos = new();
  private static readonly Dictionary<ZDO, ZNetView?> HookSceneInstances = new();
  private static readonly HashSet<Character> HookTeleportingCharacters = new();
  private static readonly HashSet<Character> HookDebugFlyingCharacters = new();
  private static bool _hookForceIsOwner = true;
  private static bool _hookOverrideStopwatchElapsed;
  private static Queue<long> _hookStopwatchQueue = new();
  private static int _hookClaimOwnershipCalls;
  private static int _hookPieceCount;
  private Dictionary<FieldInfo, object?>? _savedVehicleGuiMenuConfigFields;
  private HashSet<string>? _savedVehicleGuiMenuBoundKeys;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_vc_cov_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    if (VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins == null)
    {
      _savedVehicleGuiMenuConfigFields = SnapshotStaticFields(typeof(VehicleGuiMenuConfig));
      var boundKeys = (HashSet<string>?)typeof(Zolantris.ModUtils.BepInExConfigUtils)
        .GetField("BoundKeys", AnyStatic)?.GetValue(null);
      if (boundKeys != null) _savedVehicleGuiMenuBoundKeys = new HashSet<string>(boundKeys, StringComparer.Ordinal);
      new VehicleGuiMenuConfig().OnBindConfig(cfg);
    }
    if (RailConfig.RailSelfDestructMaxPiecesForPlayers == null)
      new RailConfig().OnBindConfig(cfg);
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
        .GetField("BoundKeys", AnyStatic)?.GetValue(null);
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
    foreach (var field in type.GetFields(AnyStatic))
    {
      if (field.IsLiteral || field.IsInitOnly) continue;
      dict[field] = field.GetValue(null);
    }
    return dict;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    RbStates.Clear();

    _origLocalPlayer = Player.m_localPlayer;
    _origZNet = GetStaticField<ZNet?>(typeof(ZNet), "m_instance");
    _origGame = Game.instance;
    _origGameCamera = GameCamera.instance;
    _origZoneSystem = ZoneSystem.instance;
    _origZNetScene = ZNetScene.instance;
    _origConsole = Console.instance;
    _origIsEditMode = CreativeModeColliderComponent.IsEditMode;
    _origIsManualEditMode = CreativeModeColliderComponent.IsManualEditMode;
    _origPositionLerp = VehicleCommands.positionLerp;
    _origRotationLerp = VehicleCommands.rotationLerp;
    _origUiPanelInstance = GetStaticField<VehicleUIPanel?>(typeof(VehicleUIPanel), "_instance");
    _origZdoWatchInstance = ZdoWatchController.Instance;

    ResetState();

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclecommands.{Guid.NewGuid():N}");
    InstallPatches();
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
  }

  [TearDown]
  public void TearDown()
  {
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    _harmony?.UnpatchAll(_harmony.Id);

    ResetState();
    RbStates.Clear();

    Player.m_localPlayer = _origLocalPlayer;
    SetSingletonField(typeof(ZNet), _origZNet);
    SetSingletonField(typeof(Game), _origGame);
    SetSingletonField(typeof(GameCamera), _origGameCamera);
    SetSingletonField(typeof(ZoneSystem), _origZoneSystem);
    SetSingletonField(typeof(ZNetScene), _origZNetScene);
    SetSingletonField(typeof(Console), _origConsole);
    CreativeModeColliderComponent.IsEditMode = _origIsEditMode;
    CreativeModeColliderComponent.IsManualEditMode = _origIsManualEditMode;
    VehicleCommands.positionLerp = _origPositionLerp;
    VehicleCommands.rotationLerp = _origRotationLerp;
    SetSingletonField(typeof(VehicleUIPanel), _origUiPanelInstance);
    SetSingletonField(typeof(ZdoWatchController), _origZdoWatchInstance);

    _unity.Dispose();
  }

  private static void ResetState()
  {
    LocalAdminPermission.SetFakeAdmin(null);
    VehicleCommands._creativeModeCoroutineInstance = null;
    VehicleCommands._creativeModeTimer.Reset();
    VehicleCommands.positionLerp = 1f;
    VehicleCommands.rotationLerp = 1f;
    typeof(VehicleCommands).GetField("_pendingSelfDestructVehicleId", AnyStatic)!.SetValue(null, 0);
    typeof(VehicleCommands).GetField("_pendingSelfDestructExpiresAt", AnyStatic)!.SetValue(null, 0f);
    VehiclePiecesController.m_allPieces.Clear();
    VehiclePiecesController.ActiveInstances.Clear();
    CreativeModeColliderComponent.IsEditMode = false;
    CreativeModeColliderComponent.IsManualEditMode = false;

    _hookIsLocalPlayerAdmin = false;
    _hookZNetIsServer = false;
    _hookThrowOnAdminCheck = false;
    HookReferencePositions.Clear();
    HookPlayerMessages.Clear();
    HookConsoleMessages.Clear();
    HookStartedCoroutines.Clear();
    HookStoppedCoroutines.Clear();
    _hookRunStartedCoroutinesImmediately = false;
    _hookReturnNonNullCoroutineHandle = true;

    RaycastHitColliders.Clear();
    _nextHitHandle = 1;
    _hookRaycastSingleHit = null;
    _hookRaycastNonAllocHits = Array.Empty<Collider>();
    _hookBoxCastNonAllocHits = Array.Empty<Collider>();
    _hookOverlapSphereHits = Array.Empty<Collider>();
    HookIgnoreCollisionCalls.Clear();

    _hookForceTakeoverCalls = 0;
    _hookForceTakeoverPlayerId = 0L;
    _hookIsCharacterOnboard = false;
    _hookRecoverRaftCalls = 0;
    _hookSendToggleOceanSwayCalls = 0;
    _hookFixShipRotationCalls = 0;
    _hookClearBoundaryChunkCalls = 0;
    _hookStartJitterCalls = 0;
    _hookStopJitterCalls = 0;
    _hookDeduplicatePortalsCalls = 0;
    _hookManualRecenterCalls = 0;
    _hookRequestForceDestroyResult = true;
    _hookRequestForceDestroyCalls = 0;
    _hookStartSelfDestructCalls = 0;
    _hookWaterZoneToggleEditModeCalls = 0;
    _hookAddOrRemoveDebuggerCalls = 0;
    _hookSyncAllPrefabsCalls = 0;
    _hookSyncNowCalls = 0;
    _hookSyncVelocityCalls = 0;
    _hookOpenPanelCalls = 0;
    _hookLastOpenedTab = null;
    _hookClosePanelCalls = 0;
    HookSetIsTeleportingCalls.Clear();
    HookRemoteTeleportCalls.Clear();
    _hookStampThrows = false;
    _hookStampResult = new Dictionary<ZNetView, Vector3>();
    _hookPokeLocalZone = true;
    _hookSpawnZone = true;
    _hookCreateLocalZonesCalls = 0;
    _hookIsZoneGenerated = true;
    _hookIsZoneLoaded = true;
    _hookGroundHeight = 10f;
    _hookHostedWorld = null;
    _hookThrowOnSaveSystem = false;
    HookWatchedZdos.Clear();
    HookSceneInstances.Clear();
    HookTeleportingCharacters.Clear();
    HookDebugFlyingCharacters.Clear();
    _hookForceIsOwner = true;
    _hookOverrideStopwatchElapsed = false;
    _hookStopwatchQueue = new Queue<long>();
    _hookClaimOwnershipCalls = 0;
    _hookPieceCount = 0;
  }

  private static T GetStaticField<T>(Type type, string name)
  {
    var f = type.GetField(name, AnyStatic);
    return f != null ? (T)f.GetValue(null)! : default!;
  }

  private static void SetSingletonField(Type type, object? value)
  {
    var f = type.GetField("m_instance", AnyStatic)
            ?? type.GetField("s_instance", AnyStatic)
            ?? type.GetField("_instance", AnyStatic)
            ?? type.GetField("Instance", AnyStatic)
            ?? type.GetField("<instance>k__BackingField", AnyStatic)
            ?? type.GetField("<Instance>k__BackingField", AnyStatic);
    if (f != null)
    {
      f.SetValue(null, value);
      return;
    }

    var p = type.GetProperty("instance", AnyStatic) ?? type.GetProperty("Instance", AnyStatic);
    p?.SetValue(null, value);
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

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found");
    var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
    var prefix = new HarmonyMethod(typeof(VehicleCommandsCoverageTests), prefixName) { priority = Priority.First };
    if (isUnity)
    {
      _harmony!.Patch(
        target,
        prefix: prefix,
        transpiler: new HarmonyMethod(typeof(VehicleCommandsCoverageTests), nameof(StripOriginalBody)));
    }
    else
    {
      _harmony!.Patch(target, prefix: prefix);
    }
  }

  private void InstallPatches()
  {
    // Unity Rigidbody ECall seams
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_get_position));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_set_position));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(Rb_get_rotation));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(Rb_set_rotation));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.centerOfMass)), nameof(Rb_get_centerOfMass));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_get_isKinematic));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_set_isKinematic));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_get_linearVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_set_linearVelocity));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_get_angularVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_set_angularVelocity));
    PatchPrefix(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.Move), new[] { typeof(Vector3), typeof(Quaternion) }), nameof(Rb_Move));
    PatchPrefix(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MoveRotation), new[] { typeof(Quaternion) }), nameof(Rb_MoveRotation));

    // Unity Physics / Quaternion / Application / MonoBehaviour coroutines
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      nameof(Physics_Raycast_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }),
      nameof(Physics_RaycastNonAlloc_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.BoxCastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(Quaternion), typeof(float), typeof(int) }),
      nameof(Physics_BoxCastNonAlloc_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere),
        new[] { typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_OverlapSphere_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision),
        new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision_Prefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)),
      nameof(RaycastHit_get_collider_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Lerp),
        new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }),
      nameof(Quaternion_Lerp_Prefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Application), nameof(Application.consoleLogPath)),
      nameof(Application_consoleLogPath_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }),
      nameof(MonoBehaviour_StartCoroutine_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(string) }),
      nameof(MonoBehaviour_StopCoroutine_Prefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Stopwatch), nameof(Stopwatch.ElapsedMilliseconds)),
      nameof(Stopwatch_ElapsedMilliseconds_Prefix));

    // Admin / ZNet / ZoneSystem / SaveSystem / ZNetScene / ZDO / ZNetView
    PatchPrefix(
      AccessTools.Method(typeof(SynchronizationManagerAdminProvider), nameof(SynchronizationManagerAdminProvider.IsLocalPlayerAdmin)),
      nameof(AdminProvider_IsLocalPlayerAdmin_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ZNet_IsServer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.SetReferencePosition)), nameof(ZNet_SetReferencePosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetWorldIfIsHost)), nameof(ZNet_GetWorldIfIsHost_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.GetCharacterFolderPath)), nameof(SaveSystem_GetCharacterFolderPath_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.GetWorldsSaveRootPath)), nameof(SaveSystem_GetWorldsSaveRootPath_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), "PokeLocalZone"), nameof(ZoneSystem_PokeLocalZone_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), "SpawnZone"), nameof(ZoneSystem_SpawnZone_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), "CreateLocalZones"), nameof(ZoneSystem_CreateLocalZones_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), "IsZoneGenerated"), nameof(ZoneSystem_IsZoneGenerated_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.IsZoneLoaded), new[] { typeof(Vector3) }), nameof(ZoneSystem_IsZoneLoaded_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3) }), nameof(ZoneSystem_GetGroundHeight_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }), nameof(ZNetScene_FindInstance_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdo)), nameof(ZdoWatchController_GetZdo_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(ZDO_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }), nameof(ZDO_SetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), new[] { typeof(Quaternion) }), nameof(SkipPrefix));

    PatchPrefix(AccessTools.Method(typeof(Game), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Game), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), nameof(SkipPrefix));
    // Player / Character / Console
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.Message)), nameof(Player_Message_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), nameof(Player_GetPlayerID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)), nameof(Player_GetPlayerName_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.TeleportTo)), nameof(Player_TeleportTo_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)), nameof(Character_IsTeleporting_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsDebugFlying)), nameof(Character_IsDebugFlying_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), "SyncVelocity"), nameof(Character_SyncVelocity_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Terminal), nameof(Terminal.AddString), new[] { typeof(string) }), nameof(Console_AddString_Prefix));

    PatchPrefix(
      AccessTools.Method(typeof(Jotunn.Logger), "Log",
        new[] { typeof(BepInEx.Logging.LogLevel), typeof(BepInEx.BepInPlugin), typeof(object) }),
      nameof(SkipPrefix));

    // Jotunn CustomEntity ctor seam so `new VehicleCommands()` works headlessly without BepInEx Chainloader
    PatchPrefix(
      AccessTools.Method("Jotunn.Utils.BepInExUtils:GetSourceModMetadata"),
      nameof(SkipPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PersistentIdHelper), nameof(PersistentIdHelper.GetPersistentIdFrom)),
      nameof(PersistentIdHelper_GetPersistentIdFrom_Prefix));

    // ValheimVehicles controllers & commands seams
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.AddOrRemoveVehicleDebugger)), nameof(Manager_AddOrRemoveDebugger_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ForceTakeoverControls)), nameof(Movement_ForceTakeover_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendToggleOceanSway)), nameof(Movement_SendToggleOceanSway_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.FixShipRotation)), nameof(Movement_FixShipRotation_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SetIsTeleporting)), nameof(Movement_SetIsTeleporting_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateShipCreativeModeRotation)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), nameof(VehicleZSyncTransform.SyncNow)), nameof(ZSyncTransform_SyncNow_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.IsCharacterOnboard)), nameof(Onboard_IsCharacterOnboard_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StampAllVehicleZdosToPosition)), nameof(Pieces_StampAll_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ClearAllBoundaryChunkData)), nameof(Pieces_ClearBoundary_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ManualRecenterVehicleOrigin)), nameof(Pieces_ManualRecenter_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.SyncAllPrefabsToVehiclePosition),
        new[] { typeof(ZNetView), typeof(int), typeof(HashSet<ZDOID>) }),
      nameof(Pieces_SyncAllPrefabs_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetPieceCount)), nameof(Pieces_GetPieceCount_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.DeduplicateAllPortalZdos)), nameof(Pieces_DeduplicatePortals_Prefix));
#if DEBUG
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartVehicleJitterRecording)), nameof(Pieces_StartJitter_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StopVehicleJitterRecording)), nameof(Pieces_StopJitter_Prefix));
#endif
    PatchPrefix(AccessTools.Method(typeof(RecoverRaftConsoleCommand), nameof(RecoverRaftConsoleCommand.RecoverRaftWithoutDryRun)), nameof(RecoverRaft_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleDeletionRPC), nameof(VehicleDeletionRPC.RequestForceDestroyVehicle)), nameof(DeletionRpc_RequestForceDestroy_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleSelfDestructController), nameof(VehicleSelfDestructController.StartSelfDestruct)), nameof(SelfDestruct_Start_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.OnToggleEditMode), new[] { typeof(bool) }),
      nameof(WaterZone_OnToggleEditMode_Prefix));
    PatchPrefix(AccessTools.Method(typeof(CreativeModeColliderComponent), nameof(CreativeModeColliderComponent.SetEditMode)), nameof(CreativeCollider_SetEditMode_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleUIPanel), nameof(VehicleUIPanel.OpenPanel)), nameof(UiPanel_OpenPanel_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleUIPanel), nameof(VehicleUIPanel.ClosePanel)), nameof(UiPanel_ClosePanel_Prefix));
  }

  // --- Patch Prefixes ---

  private static bool SkipPrefix() => false;

  private static bool PersistentIdHelper_GetPersistentIdFrom_Prefix(ref int cache, ref int __result)
  {
    __result = cache;
    return false;
  }

  private static bool Rb_get_position(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).Position; return false; }
  private static bool Rb_set_position(Rigidbody __instance, Vector3 value) { GetRb(__instance).Position = value; return false; }
  private static bool Rb_get_rotation(Rigidbody __instance, ref Quaternion __result) { __result = GetRb(__instance).Rotation; return false; }
  private static bool Rb_set_rotation(Rigidbody __instance, Quaternion value) { GetRb(__instance).Rotation = value; return false; }
  private static bool Rb_get_centerOfMass(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).CenterOfMass; return false; }
  private static bool Rb_get_isKinematic(Rigidbody __instance, ref bool __result) { __result = GetRb(__instance).IsKinematic; return false; }
  private static bool Rb_set_isKinematic(Rigidbody __instance, bool value) { GetRb(__instance).IsKinematic = value; return false; }
  private static bool Rb_get_linearVelocity(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).LinearVelocity; return false; }
  private static bool Rb_set_linearVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).LinearVelocity = value; return false; }
  private static bool Rb_get_angularVelocity(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).AngularVelocity; return false; }
  private static bool Rb_set_angularVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).AngularVelocity = value; return false; }
  private static bool Rb_Move(Rigidbody __instance, Vector3 position, Quaternion rotation)
  {
    var s = GetRb(__instance);
    s.Position = position;
    s.Rotation = rotation;
    s.MoveCount++;
    return false;
  }
  private static bool Rb_MoveRotation(Rigidbody __instance, Quaternion rot)
  {
    var s = GetRb(__instance);
    s.Rotation = rot;
    s.MoveRotationCount++;
    return false;
  }

  private static RaycastHit MakeHit(Collider col)
  {
    var handle = _nextHitHandle++;
    RaycastHitColliders[handle] = col;
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, handle);
    return (RaycastHit)boxed;
  }

  private static bool Physics_Raycast_Prefix(ref RaycastHit hitInfo, ref bool __result)
  {
    if (_hookRaycastSingleHit != null)
    {
      hitInfo = MakeHit(_hookRaycastSingleHit);
      __result = true;
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }

  private static bool Physics_RaycastNonAlloc_Prefix(RaycastHit[] results, ref int __result)
  {
    var count = Math.Min(_hookRaycastNonAllocHits.Length, results.Length);
    for (var i = 0; i < count; i++)
      results[i] = MakeHit(_hookRaycastNonAllocHits[i]);
    __result = count;
    return false;
  }

  private static bool Physics_BoxCastNonAlloc_Prefix(RaycastHit[] results, ref int __result)
  {
    var count = Math.Min(_hookBoxCastNonAllocHits.Length, results.Length);
    for (var i = 0; i < count; i++)
      results[i] = MakeHit(_hookBoxCastNonAllocHits[i]);
    __result = count;
    return false;
  }

  private static bool Physics_OverlapSphere_Prefix(ref Collider[] __result)
  {
    __result = _hookOverlapSphereHits;
    return false;
  }

  private static bool Physics_IgnoreCollision_Prefix(Collider collider1, Collider collider2, bool ignore)
  {
    HookIgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool RaycastHit_get_collider_Prefix(ref RaycastHit __instance, ref Collider? __result)
  {
    var handle = (int)RaycastHitColliderField.GetValue(__instance)!;
    RaycastHitColliders.TryGetValue(handle, out __result);
    return false;
  }

  private static bool Quaternion_Lerp_Prefix(Quaternion a, Quaternion b, float t, ref Quaternion __result)
  {
    __result = t >= 0.5f ? b : a;
    return false;
  }

  private static bool Application_consoleLogPath_Prefix(ref string __result)
  {
    __result = "C:/Logs/Player.log";
    return false;
  }

  private static bool MonoBehaviour_StartCoroutine_Prefix(IEnumerator routine, ref Coroutine? __result)
  {
    HookStartedCoroutines.Add(routine);
    if (_hookRunStartedCoroutinesImmediately)
    {
      DrainEnumerator(routine);
    }
    __result = _hookReturnNonNullCoroutineHandle
      ? (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine))
      : null;
    return false;
  }

  private static bool MonoBehaviour_StopCoroutine_Prefix(string methodName)
  {
    HookStoppedCoroutines.Add(methodName);
    return false;
  }

  private static bool Stopwatch_ElapsedMilliseconds_Prefix(ref long __result)
  {
    if (!_hookOverrideStopwatchElapsed)
    {
      __result = 10L;
      return false;
    }
    __result = _hookStopwatchQueue.Count > 0 ? _hookStopwatchQueue.Dequeue() : 6000L;
    return false;
  }

  private static bool AdminProvider_IsLocalPlayerAdmin_Prefix(ref bool __result)
  {
    if (_hookThrowOnAdminCheck) throw new InvalidOperationException("Simulated admin check error");
    __result = _hookIsLocalPlayerAdmin;
    return false;
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result)
  {
    __result = _hookZNetIsServer;
    return false;
  }

  private static bool ZNet_SetReferencePosition_Prefix(Vector3 pos)
  {
    HookReferencePositions.Add(pos);
    return false;
  }

  private static bool ZNet_GetWorldIfIsHost_Prefix(ref World? __result)
  {
    __result = _hookHostedWorld;
    return false;
  }

  private static bool SaveSystem_GetCharacterFolderPath_Prefix(ref string __result)
  {
    if (_hookThrowOnSaveSystem) throw new InvalidOperationException("Simulated save path error");
    __result = "C:/Saves/characters";
    return false;
  }

  private static bool SaveSystem_GetWorldsSaveRootPath_Prefix(ref string __result)
  {
    __result = "C:/Saves/worlds";
    return false;
  }

  private static bool ZoneSystem_PokeLocalZone_Prefix(ref bool __result)
  {
    __result = _hookPokeLocalZone;
    return false;
  }

  private static bool ZoneSystem_SpawnZone_Prefix(ref bool __result)
  {
    __result = _hookSpawnZone;
    return false;
  }

  private static bool ZoneSystem_CreateLocalZones_Prefix(ref bool __result)
  {
    _hookCreateLocalZonesCalls++;
    __result = true;
    return false;
  }

  private static bool ZoneSystem_IsZoneGenerated_Prefix(ref bool __result)
  {
    __result = _hookIsZoneGenerated;
    return false;
  }

  private static bool ZoneSystem_IsZoneLoaded_Prefix(ref bool __result)
  {
    __result = _hookIsZoneLoaded;
    return false;
  }

  private static bool ZoneSystem_GetGroundHeight_Prefix(ref float __result)
  {
    __result = _hookGroundHeight;
    return false;
  }

  private static bool ZNetScene_FindInstance_Prefix(ZDO zdo, ref ZNetView? __result)
  {
    if (zdo != null && HookSceneInstances.TryGetValue(zdo, out var nv))
      __result = nv;
    else
      __result = null;
    return false;
  }

  private static bool ZdoWatchController_GetZdo_Prefix(int id, ref ZDO? __result)
  {
    HookWatchedZdos.TryGetValue(id, out __result);
    return false;
  }

  private static bool ZNetView_IsValid_Prefix(ZNetView __instance, ref bool __result)
  {
    var zdo = GetNvZdo(__instance);
    __result = __instance != null && zdo != null && zdo.m_uid != ZDOID.None;
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ZNetView __instance, ref bool __result)
  {
    __result = _hookForceIsOwner && __instance != null && GetNvZdo(__instance) != null;
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = GetNvZdo(__instance);
    return false;
  }

  private static bool ZNetView_ClaimOwnership_Prefix()
  {
    _hookClaimOwnershipCalls++;
    return false;
  }

  private static bool ZDO_IsValid_Prefix(ZDO __instance, ref bool __result)
  {
    __result = __instance != null && __instance.m_uid != ZDOID.None;
    return false;
  }

  private static bool ZDO_SetPosition_Prefix(ZDO __instance, Vector3 __0)
  {
    SetZdoPos(__instance, __0);
    return false;
  }

  private static bool Player_Message_Prefix(string msg)
  {
    HookPlayerMessages.Add(msg);
    return false;
  }

  private static bool Player_GetPlayerID_Prefix(ref long __result)
  {
    __result = 9001L;
    return false;
  }

  private static bool Player_GetPlayerName_Prefix(Player __instance, ref string __result)
  {
    __result = __instance.name;
    return false;
  }

  private static bool Player_TeleportTo_Prefix(Player __instance, Vector3 pos, ref bool __result)
  {
    HookRemoteTeleportCalls.Add((__instance, pos));
    __result = true;
    return false;
  }

  private static bool Character_IsTeleporting_Prefix(Character __instance, ref bool __result)
  {
    __result = HookTeleportingCharacters.Contains(__instance);
    return false;
  }

  private static bool Character_IsDebugFlying_Prefix(Character __instance, ref bool __result)
  {
    __result = HookDebugFlyingCharacters.Contains(__instance);
    return false;
  }

  private static bool Character_SyncVelocity_Prefix()
  {
    _hookSyncVelocityCalls++;
    return false;
  }

  private static bool Console_AddString_Prefix(string text)
  {
    HookConsoleMessages.Add(text);
    return false;
  }

  private static bool Manager_AddOrRemoveDebugger_Prefix()
  {
    _hookAddOrRemoveDebuggerCalls++;
    return false;
  }

  private static bool Movement_ForceTakeover_Prefix(long playerId)
  {
    _hookForceTakeoverCalls++;
    _hookForceTakeoverPlayerId = playerId;
    return false;
  }

  private static bool Movement_SendToggleOceanSway_Prefix()
  {
    _hookSendToggleOceanSwayCalls++;
    return false;
  }

  private static bool Movement_FixShipRotation_Prefix(ref IEnumerator __result)
  {
    _hookFixShipRotationCalls++;
    __result = EmptyCoroutine();
    return false;
  }

  private static IEnumerator EmptyCoroutine()
  {
    yield break;
  }

  private static bool Movement_SetIsTeleporting_Prefix(bool isTeleporting)
  {
    HookSetIsTeleportingCalls.Add(isTeleporting);
    return false;
  }

  private static bool ZSyncTransform_SyncNow_Prefix()
  {
    _hookSyncNowCalls++;
    return false;
  }

  private static bool Onboard_IsCharacterOnboard_Prefix(ref bool __result)
  {
    __result = _hookIsCharacterOnboard;
    return false;
  }

  private static bool Pieces_StampAll_Prefix(ref Dictionary<ZNetView, Vector3> __result)
  {
    if (_hookStampThrows) throw new InvalidOperationException("Simulated stamp error");
    __result = _hookStampResult;
    return false;
  }

  private static bool Pieces_ClearBoundary_Prefix()
  {
    _hookClearBoundaryChunkCalls++;
    return false;
  }

  private static bool Pieces_ManualRecenter_Prefix()
  {
    _hookManualRecenterCalls++;
    return false;
  }

  private static bool Pieces_SyncAllPrefabs_Prefix()
  {
    _hookSyncAllPrefabsCalls++;
    return false;
  }

  private static bool Pieces_GetPieceCount_Prefix(ref int __result)
  {
    __result = _hookPieceCount;
    return false;
  }

  private static bool Pieces_DeduplicatePortals_Prefix(ref (int, bool) __result)
  {
    _hookDeduplicatePortalsCalls++;
    __result = (2, true);
    return false;
  }

  private static bool Pieces_StartJitter_Prefix()
  {
    _hookStartJitterCalls++;
    return false;
  }

  private static bool Pieces_StopJitter_Prefix()
  {
    _hookStopJitterCalls++;
    return false;
  }

  private static bool RecoverRaft_Prefix()
  {
    _hookRecoverRaftCalls++;
    return false;
  }

  private static bool DeletionRpc_RequestForceDestroy_Prefix(ref bool __result)
  {
    _hookRequestForceDestroyCalls++;
    __result = _hookRequestForceDestroyResult;
    return false;
  }

  private static bool SelfDestruct_Start_Prefix(ref bool __result)
  {
    _hookStartSelfDestructCalls++;
    __result = true;
    return false;
  }

  private static bool WaterZone_OnToggleEditMode_Prefix()
  {
    _hookWaterZoneToggleEditModeCalls++;
    return false;
  }

  private static bool CreativeCollider_SetEditMode_Prefix(bool __0)
  {
    CreativeModeColliderComponent.IsEditMode = __0;
    return false;
  }

  private static bool UiPanel_OpenPanel_Prefix(VehicleUIPanel __instance, VehicleGuiTab? __0)
  {
    _hookOpenPanelCalls++;
    _hookLastOpenedTab = __0;
    typeof(VehicleGuiState).GetProperty(nameof(VehicleGuiState.IsOpen), AnyInstance)!.SetValue(__instance.State, true);
    if (__0.HasValue)
      typeof(VehicleGuiState).GetProperty(nameof(VehicleGuiState.ActiveTab), AnyInstance)!.SetValue(__instance.State, __0.Value);
    return false;
  }

  private static bool UiPanel_ClosePanel_Prefix(VehicleUIPanel __instance)
  {
    _hookClosePanelCalls++;
    typeof(VehicleGuiState).GetProperty(nameof(VehicleGuiState.IsOpen), AnyInstance)!.SetValue(__instance.State, false);
    return false;
  }

  // --- Test Fixture Helpers ---

  private static void DrainEnumerator(IEnumerator? e, int maxSteps = 200)
  {
    if (e == null) return;
    var steps = 0;
    while (steps++ < maxSteps && e.MoveNext())
    {
      if (e.Current is IEnumerator nested)
      {
        DrainEnumerator(nested, maxSteps);
      }
      else if (e.Current is WaitUntil waitUntil)
      {
        var predField = typeof(WaitUntil).GetField("m_Predicate", AnyInstance);
        if (predField?.GetValue(waitUntil) is Func<bool> pred)
        {
          pred();
        }
      }
    }
  }

  private static ZDO CreateTestZdo(uint id, Vector3? pos = null)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(42L, id);
    if (pos.HasValue) SetZdoPos(zdo, pos.Value);
    return zdo;
  }

  private Player CreateTestPlayer(string name = "LocalPlayer", uint zdoUid = 10u)
  {
    var go = new GameObject(name);
    var player = go.AddComponent<Player>();
    var rb = go.AddComponent<Rigidbody>();
    var nv = go.AddComponent<ZNetView>();
    SetNvZdo(nv, CreateTestZdo(zdoUid));
    SetCharBody(player, rb);
    SetCharNview(player, nv);
    go.AddComponent<BoxCollider>();
    return player;
  }

  private Character CreateTestNpc(string name = "TestNpc", uint zdoUid = 20u)
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var character = go.AddComponent<Character>();
    var rb = go.AddComponent<Rigidbody>();
    var nv = go.AddComponent<ZNetView>();
    SetNvZdo(nv, CreateTestZdo(zdoUid));
    SetCharBody(character, rb);
    SetCharNview(character, nv);
    go.AddComponent<BoxCollider>();
    return character;
  }

  private void SetupWorldSingletons(bool isAdmin = true, bool isServer = true)
  {
    _hookIsLocalPlayerAdmin = isAdmin;
    _hookZNetIsServer = isServer;

    var player = CreateTestPlayer();
    Player.m_localPlayer = player;

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    SetSingletonField(typeof(ZNet), znet);

    var gameGo = new GameObject("GameSingleton");
    var game = gameGo.AddComponent<Game>();
    typeof(Game).GetField("m_playerProfile", AnyInstance)!
      .SetValue(game, RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile)));
    SetSingletonField(typeof(Game), game);

    var camGo = new GameObject("GameCameraSingleton");
    camGo.SetActive(false);
    var gameCam = camGo.AddComponent<GameCamera>();
    typeof(GameCamera).GetField("m_camera", AnyInstance)!
      .SetValue(gameCam, camGo.AddComponent<Camera>());
    SetSingletonField(typeof(GameCamera), gameCam);

    var zs = (ZoneSystem)RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem));
    zs.m_waterLevel = 30f;
    SetSingletonField(typeof(ZoneSystem), zs);

    SetSingletonField(typeof(ZNetScene), RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));

    var consoleGo = new GameObject("ConsoleSingleton");
    consoleGo.SetActive(false);
    SetSingletonField(typeof(Console), consoleGo.AddComponent<Console>());

    var uiPanel = (VehicleUIPanel)RuntimeHelpers.GetUninitializedObject(typeof(VehicleUIPanel));
    var stateField = typeof(VehicleUIPanel).GetFields(AnyInstance).First(f => f.FieldType == typeof(VehicleGuiState));
    stateField.SetValue(uiPanel, new VehicleGuiState());
    SetSingletonField(typeof(VehicleUIPanel), uiPanel);

    SetSingletonField(typeof(ZdoWatchController), RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController)));
  }

  private (VehicleManager Manager, BoxCollider HitCollider) CreateFullVehicle(
    string name = "ValheimVehicles_CmdShip",
    int persistentId = 7001,
    uint zdoUid = 701u,
    VehicleVariant variant = VehicleVariant.Water)
  {
    var go = new GameObject(name);

    var nv = go.AddComponent<ZNetView>();
    var zdo = CreateTestZdo(zdoUid, Vector3.zero);
    SetNvZdo(nv, zdo);
    var rb = go.AddComponent<Rigidbody>();
    SetNvBody(nv, rb);

    var vm = go.AddComponent<VehicleManager>();
    vm.m_nview = nv;
    vm.m_zdo = zdo;
    vm.SetVehicleVariant(variant);
    typeof(VehicleManager).GetField("_persistentZdoId", AnyInstance)!.SetValue(vm, persistentId);

    var movement = go.AddComponent<VehicleMovementController>();
    movement.m_body = rb;
    movement.zsyncTransform = go.AddComponent<VehicleZSyncTransform>();
    vm.MovementController = movement;

    var piecesGo = new GameObject("Pieces");
    piecesGo.transform.SetParent(go.transform, false);
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = vm;
    pieces.m_nview = nv;
    pieces.m_pieces = new List<ZNetView>();
    pieces.m_tempPieces = new List<ZNetView>();
    pieces.vehicleCollidersToIgnore = new List<Collider>();
    vm.PiecesController = pieces;

    var onboard = go.AddComponent<VehicleOnboardController>();
    onboard.Manager = vm;
    onboard.PiecesController = pieces;
    onboard.MovementController = movement;
    vm.OnboardController = onboard;

    var hitCollider = piecesGo.AddComponent<BoxCollider>();
    return (vm, hitCollider);
  }

  // ==================== TESTS ====================

  [Test]
  public void CommandDefinitions_Help_FilterSort_AndGuiDescriptionFormatting()
  {
    var cmd = new VehicleCommands();
    Assert.That(cmd.Name, Is.EqualTo("vehicle"));
#if DEBUG
    var dbgCmd = new VehicleDebugCommands();
    Assert.That(dbgCmd.Name, Is.EqualTo("v"));
#endif

    var help = cmd.Help;
    Assert.That(help, Does.Contain("Runs vehicle commands"));
    Assert.That(help, Does.Contain("[Admin-only]:"));
    Assert.That(help, Does.Contain("<help>"));

    var nonDebug = VehicleCommands.GetCommandDefinitions(includeDebugOnly: false);
    var all = VehicleCommands.GetCommandDefinitions(includeDebugOnly: true);
    Assert.That(nonDebug.All(c => !c.IsDebugOnly), Is.True);
    Assert.That(all.Count, Is.GreaterThanOrEqualTo(nonDebug.Count));

    var options = cmd.CommandOptionList();
    Assert.That(options, Does.Contain("help"));
    Assert.That(options, Does.Contain("move"));

    // FilterAndSortCommandDefinitions
    var asc = VehicleCommands.FilterAndSortCommandDefinitions(null, ascending: true);
    var desc = VehicleCommands.FilterAndSortCommandDefinitions("", ascending: false);
    Assert.That(asc.Count, Is.EqualTo(desc.Count));
    Assert.That(asc.First().CommandName, Is.EqualTo(desc.Last().CommandName));

    var filtered = VehicleCommands.FilterAndSortCommandDefinitions("deduplicate", ascending: true);
    Assert.That(filtered.Count, Is.EqualTo(1));
    Assert.That(filtered[0].CommandName, Is.EqualTo("deduplicatePortals"));

    var noMatch = VehicleCommands.FilterAndSortCommandDefinitions("zzzz_nonexistent_zzz", ascending: true);
    Assert.That(noMatch, Is.Empty);

    // FormatGuiCommandDescription & GuiCommandDescriptionNeedsExpansion
    Assert.That(VehicleCommands.FormatGuiCommandDescription(null!, false), Is.EqualTo(string.Empty));
    Assert.That(VehicleCommands.FormatGuiCommandDescription("short", false, 150), Is.EqualTo("short"));
    Assert.That(VehicleCommands.FormatGuiCommandDescription("line1\nline2", true, 5), Is.EqualTo("line1\nline2"));
    Assert.That(VehicleCommands.FormatGuiCommandDescription("abcdefghij", false, 5), Is.EqualTo("abcde..."));
    Assert.That(VehicleCommands.GuiCommandDescriptionNeedsExpansion("", 10), Is.False);
    Assert.That(VehicleCommands.GuiCommandDescriptionNeedsExpansion("short", 10), Is.False);
    Assert.That(VehicleCommands.GuiCommandDescriptionNeedsExpansion("line1\nline2", 50), Is.True);
    Assert.That(VehicleCommands.GuiCommandDescriptionNeedsExpansion("01234567890", 5), Is.True);
  }

  [Test]
  public void TryRunFromGui_AndSetFakeAdmin_CoverAllBranches()
  {
    SetupWorldSingletons(isAdmin: false, isServer: false);
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = false;

    Assert.That(VehicleCommands.TryRunFromGui(null!).Success, Is.False);
    Assert.That(VehicleCommands.TryRunFromGui(Array.Empty<string>()).Success, Is.False);
    Assert.That(VehicleCommands.TryRunFromGui(new[] { "unknownCmd" }).Success, Is.False);
    Assert.That(VehicleCommands.TryRunFromGui(new[] { "destroy" }).Success, Is.False);

    var ok = VehicleCommands.TryRunFromGui(new[] { "help" });
    Assert.That(ok.Success, Is.True);
    Assert.That(ok.Message, Is.EqualTo("Ran vehicle help"));

    // SetFakeAdmin branches
    VehicleCommands.SetFakeAdmin(Array.Empty<string>());
    VehicleCommands.SetFakeAdmin(new[] { "notabool" });
    Assert.That(LocalAdminPermission.FakeAdminOverride, Is.Null);

    VehicleCommands.SetFakeAdmin(new[] { "true" });
    Assert.That(LocalAdminPermission.FakeAdminOverride, Is.True);

    VehicleCommands.SetFakeAdmin(new[] { "false" });
    Assert.That(LocalAdminPermission.FakeAdminOverride, Is.False);

    VehicleCommands.SetFakeAdmin(new[] { "reset" });
    Assert.That(LocalAdminPermission.FakeAdminOverride, Is.Null);
  }

  [Test]
  public void CanRunCheatCommand_CanRunEditCommand_AndClampFromPermissions()
  {
    SetupWorldSingletons(isAdmin: false, isServer: false);
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = false;
    VehicleGuiMenuConfig.AllowEditCommandsForNonAdmins.Value = false;

    Assert.That(VehicleCommands.CanRunCheatCommand(), Is.False);
    Assert.That(VehicleCommands.CanRunEditCommand(), Is.False);

    // Without localPlayer/ZNet -> false without logging
    Player.m_localPlayer = null;
    Assert.That(VehicleCommands.CanRunCheatCommand(), Is.False);
    Assert.That(VehicleCommands.CanRunEditCommand(), Is.False);

    // Exception inside CanRunCheatCommand -> returns false
    _hookThrowOnAdminCheck = true;
    Assert.That(VehicleCommands.CanRunCheatCommand(), Is.False);
    _hookThrowOnAdminCheck = false;

    // Allowed when admin
    SetupWorldSingletons(isAdmin: true, isServer: true);
    Assert.That(VehicleCommands.CanRunCheatCommand(), Is.True);
    Assert.That(VehicleCommands.CanRunEditCommand(), Is.True);

    // ClampFromPermissions
    var cmd = new VehicleCommands();
    _hookIsLocalPlayerAdmin = false;
    Assert.That(cmd.ClampFromPermissions(new Vector3(200f, -200f, 10f)), Is.EqualTo(new Vector3(50f, -50f, 10f)));
    _hookIsLocalPlayerAdmin = true;
    Assert.That(cmd.ClampFromPermissions(new Vector3(9000f, -9000f, 100f)), Is.EqualTo(new Vector3(5000f, -5000f, 100f)));
  }

  [Test]
  public void Run_DispatchesAllSubcommandsAndHandlesInvalidArgs()
  {
    SetupWorldSingletons(isAdmin: true, isServer: true);
    var (_, col) = CreateFullVehicle();
    _hookRaycastSingleHit = col;
    _hookIsCharacterOnboard = true;

    var cmd = new VehicleCommands();

    // Guard cases
    cmd.Run(Array.Empty<string>());
    cmd.Run(new string[] { null! });
    cmd.Run(new[] { "nonexistent" });

    // Non-admin blocked on admin command
    _hookIsLocalPlayerAdmin = false;
    _hookZNetIsServer = false;
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = false;
    cmd.Run(new[] { "destroy" });
    Assert.That(_hookRequestForceDestroyCalls, Is.EqualTo(0));

    // Re-enable admin
    _hookIsLocalPlayerAdmin = true;
    _hookZNetIsServer = true;

    cmd.Run(new[] { "help" });
    cmd.Run(new[] { "setFakeAdmin", "true" });
    Assert.That(LocalAdminPermission.FakeAdminOverride, Is.True);
    cmd.Run(new[] { "setFakeAdmin", "reset" });

    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    try
    {
      cmd.Run(new[] { "recover" });
      Assert.That(_hookRecoverRaftCalls, Is.EqualTo(1));
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
    }

    cmd.Run(new[] { "toggleOceanSway" });
    Assert.That(_hookSendToggleOceanSwayCalls, Is.EqualTo(1));

    cmd.Run(new[] { "rotate" });
    Assert.That(_hookFixShipRotationCalls, Is.EqualTo(1));
    cmd.Run(new[] { "rotate", "0", "45", "10" });

    cmd.Run(new[] { "move", "1", "2", "3" });
    cmd.Run(new[] { "move", "bad" });

    cmd.Run(new[] { "moveUp", "15" });
    cmd.Run(new[] { "moveUp", "notfloat" });
    cmd.Run(new[] { "moveUp" });

    cmd.Run(new[] { "creative" });
    VehicleCommands._creativeModeCoroutineInstance = null;

    cmd.Run(new[] { "debug" });
#if DEBUG
    cmd.Run(new[] { "d" });
    cmd.Run(new[] { "debug-jitter", "start" });
    Assert.That(_hookStartJitterCalls, Is.EqualTo(1));
    cmd.Run(new[] { "debug-jitter", "stop" });
    Assert.That(_hookStopJitterCalls, Is.EqualTo(1));
#endif
    cmd.Run(new[] { "config" });
    cmd.Run(new[] { "config" }); // closes LocalSettings when already open

    cmd.Run(new[] { "report-info" });
    cmd.Run(new[] { "colliderEditMode" });
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.True);
    Assert.That(_hookWaterZoneToggleEditModeCalls, Is.EqualTo(1));

    cmd.Run(new[] { "resetLocalOwnership" });
    Assert.That(_hookForceTakeoverCalls, Is.EqualTo(1));
    Assert.That(_hookForceTakeoverPlayerId, Is.EqualTo(9001L));

    cmd.Run(new[] { "clearBoundaryChunkData" });
    Assert.That(_hookClearBoundaryChunkCalls, Is.EqualTo(1));

    cmd.Run(new[] { "recenter" });
#if DEBUG
    Assert.That(_hookManualRecenterCalls, Is.EqualTo(1));
#endif

    cmd.Run(new[] { "deduplicatePortals" });
    Assert.That(_hookDeduplicatePortalsCalls, Is.EqualTo(1));

    cmd.Run(new[] { "fixAllVehiclePositions" });
    cmd.Run(new[] { "fixNearbyVehiclePositions" });

    cmd.Run(new[] { "destroy" });
    Assert.That(_hookRequestForceDestroyCalls, Is.EqualTo(1));

    // No-vehicle-nearby guard paths for owner reset, move, moveUp, toggleOceanSway, rotate
    _hookRaycastSingleHit = null;
    _hookRaycastNonAllocHits = Array.Empty<Collider>();
    cmd.VehicleOwnerReset();
    cmd.VehicleMove(new[] { "1", "2", "3" });
    VehicleCommands.VehicleMoveVertically(new[] { "5" });
    VehicleCommands.VehicleToggleOceanSway();
    cmd.Run(new[] { "rotate", "0", "10", "0" });

    // Owner reset when vehicle exists but local player is NOT onboard
    _hookRaycastSingleHit = col;
    _hookIsCharacterOnboard = false;
    var prevTakeovers = _hookForceTakeoverCalls;
    cmd.VehicleOwnerReset();
    Assert.That(_hookForceTakeoverCalls, Is.EqualTo(prevTakeovers));
  }

  [Test]
  public void NearestVehicleDetection_Ray_Box_Sphere_AndCameraPaths()
  {
    SetupWorldSingletons();
    var (vm1, col1) = CreateFullVehicle("Ship1", 7101, 711u);
    var (vm2, col2) = CreateFullVehicle("Ship2", 7102, 712u);
    var unrelatedGo = new GameObject("Unrelated");
    var unrelatedCol = unrelatedGo.AddComponent<BoxCollider>();
    var directVmCol = vm2.gameObject.AddComponent<BoxCollider>();

    // TryGetVehicleManager: unrelated, PiecesController child, VehicleManager direct
    Assert.That(VehicleCommands.TryGetVehicleManager(unrelatedCol, out var found), Is.False);
    Assert.That(found, Is.Null);
    Assert.That(VehicleCommands.TryGetVehicleManager(col1, out found), Is.True);
    Assert.That(found, Is.SameAs(vm1));
    Assert.That(VehicleCommands.TryGetVehicleManager(directVmCol, out found), Is.True);
    Assert.That(found, Is.SameAs(vm2));

    // GetNearestVehicleManagerInRay: 0 hits, excluded hit, valid hit
    _hookRaycastNonAllocHits = Array.Empty<Collider>();
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRay(Vector3.zero, 10f, null), Is.Null);
    _hookRaycastNonAllocHits = new Collider[] { col1, col2 };
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRay(Vector3.zero, 10f, vm1), Is.SameAs(vm2));

    // GetNearestVehicleManagerInBox: 0 hits, excluded hit, valid hit
    _hookBoxCastNonAllocHits = Array.Empty<Collider>();
    Assert.That(VehicleCommands.GetNearestVehicleManagerInBox(Vector3.zero, 10f, new Bounds(Vector3.zero, Vector3.one), null), Is.Null);
    _hookBoxCastNonAllocHits = new Collider[] { col1, col2 };
    Assert.That(VehicleCommands.GetNearestVehicleManagerInBox(Vector3.zero, 10f, new Bounds(Vector3.zero, Vector3.one), vm1), Is.SameAs(vm2));

    // GetNearestVehicleManagerInSphere: 0 hits, excluded by root/manager, valid hit
    _hookOverlapSphereHits = Array.Empty<Collider>();
    Assert.That(VehicleCommands.GetNearestVehicleManagerInSphere(Vector3.zero, 10f, null), Is.Null);
    _hookOverlapSphereHits = new Collider[] { col1, directVmCol };
    Assert.That(VehicleCommands.GetNearestVehicleManagerInSphere(Vector3.zero, 10f, vm1), Is.SameAs(vm2));

    // GetNearestVehicleManagerInRayOrSphere: ray hit, sphere fallback, none -> notifies
    _hookRaycastNonAllocHits = new Collider[] { col1 };
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRayOrSphere(Vector3.zero, Vector3.zero, 10f, 10f, null), Is.SameAs(vm1));
    _hookRaycastNonAllocHits = Array.Empty<Collider>();
    _hookOverlapSphereHits = new Collider[] { col2 };
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRayOrSphere(Vector3.zero, Vector3.zero, 10f, 10f, null), Is.SameAs(vm2));
    _hookOverlapSphereHits = Array.Empty<Collider>();
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRayOrSphere(Vector3.zero, Vector3.zero, 10f, 10f, null), Is.Null);
    Assert.That(HookPlayerMessages.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(HookConsoleMessages.Count, Is.GreaterThanOrEqualTo(1));

    // GetNearestVehicleManager: RaycastNonAlloc fallback with 0 hits, non-matching hits, and matching hit
    _hookRaycastSingleHit = null;
    _hookRaycastNonAllocHits = Array.Empty<Collider>();
    Assert.That(VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: false), Is.Null);
    Assert.That(VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: true), Is.Null);
    _hookRaycastNonAllocHits = new Collider[] { unrelatedCol };
    Assert.That(VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: true), Is.Null);
    _hookRaycastNonAllocHits = new Collider[] { unrelatedCol, col2 };
    Assert.That(VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: true), Is.SameAs(vm2));

    // Null player / camera guards
    Player.m_localPlayer = null;
    Assert.That(VehicleCommands.GetNearestVehicleManager(), Is.Null);
    Assert.That(VehicleCommands.GetNearestVehicleManagerInSphere(Vector3.zero, 5f, null), Is.Null);
    Assert.That(VehicleCommands.GetNearestVehicleManagerInRayOrSphere(Vector3.zero, Vector3.zero, 5f, 5f, null), Is.Null);
    VehicleCommands.VehicleNotDetectedMessage();
  }

  [Test]
  public void SafeMovePlayer_TeleportImmediately_AndResetPlayerVelocities()
  {
    SetupWorldSingletons();
    var (vm, _) = CreateFullVehicle();

    // Null guards on SafeMovePlayerBefore
    Assert.That(VehicleCommands.SafeMovePlayerBefore(null), Is.Null);
    var onboardNoPieces = new GameObject("NoPiecesOnboard").AddComponent<VehicleOnboardController>();
    Assert.That(VehicleCommands.SafeMovePlayerBefore(onboardNoPieces), Is.Null);

    // Local player parented + remote player + NPC
    var localPlayer = Player.m_localPlayer!;
    localPlayer.transform.SetParent(vm.PiecesController!.transform, false);
    localPlayer.transform.position = new Vector3(1f, 2f, 3f);
    GetCharBody(localPlayer).isKinematic = true;

    var remotePlayer = CreateTestPlayer("RemotePlayer", 11u);
    remotePlayer.transform.position = new Vector3(2f, 2f, 2f);

    var npc = CreateTestNpc("VikingNpc", 12u);
    npc.transform.position = new Vector3(3f, 2f, 1f);

    vm.OnboardController!.m_localPlayers.Add(remotePlayer);
    var safeData = VehicleCommands.SafeMovePlayerBefore(vm.OnboardController, shouldMoveLocalPlayer: true);
    Assert.That(safeData.HasValue, Is.True);
    Assert.That(localPlayer.transform.parent, Is.Null);
    Assert.That(safeData!.Value.charactersOnShip.Any(c => c.character == localPlayer), Is.True);

    // SafeMovePlayerBefore unparents onboard characters and skips characters >200f away from centerOfMass
    var farNpc = CreateTestNpc("FarNpc", 14u);
    farNpc.transform.SetParent(vm.PiecesController.transform, false);
    farNpc.transform.position = new Vector3(500f, 0f, 0f);
    var onboardCharsField = typeof(VehicleOnboardController).GetFields(AnyInstance)
      .FirstOrDefault(f => f.FieldType == typeof(Dictionary<int, Character>));
    if (onboardCharsField != null)
    {
      var dict = (Dictionary<int, Character>?)onboardCharsField.GetValue(vm.OnboardController);
      if (dict == null)
      {
        dict = new Dictionary<int, Character>();
        onboardCharsField.SetValue(vm.OnboardController, dict);
      }
      dict[farNpc.GetInstanceID()] = farNpc;
    }
    localPlayer.transform.position = new Vector3(500f, 0f, 0f);
    localPlayer.transform.SetParent(vm.PiecesController.transform, false);
    var farSafeData = VehicleCommands.SafeMovePlayerBefore(vm.OnboardController, shouldMoveLocalPlayer: true);
    Assert.That(farSafeData.HasValue, Is.True);
    Assert.That(farSafeData!.Value.charactersOnShip.Any(c => c.character == localPlayer), Is.False);
    localPlayer.transform.position = new Vector3(1f, 2f, 3f);

    // TeleportImmediately: NPC, local player (kinematic -> non-kinematic), remote player
    VehicleCommands.TeleportImmediately(npc, new Vector3(10f, 20f, 30f));
    Assert.That(GetCharBody(npc).position, Is.EqualTo(new Vector3(10f, 20f, 30f)));
    Assert.That(GetNvZdo(GetCharNview(npc))!.GetPosition(), Is.EqualTo(new Vector3(10f, 20f, 30f)));

    VehicleCommands.TeleportImmediately(localPlayer, new Vector3(40f, 50f, 60f));
    Assert.That(GetCharBody(localPlayer).isKinematic, Is.False);
    Assert.That(localPlayer.transform.position, Is.EqualTo(new Vector3(40f, 50f, 60f)));
    Assert.That(GetNvZdo(GetCharNview(localPlayer))!.GetPosition(), Is.EqualTo(new Vector3(40f, 50f, 60f)));
    Assert.That(HookReferencePositions, Does.Contain(new Vector3(40f, 50f, 60f)));

    VehicleCommands.TeleportImmediately(remotePlayer, new Vector3(70f, 80f, 90f));
    Assert.That(HookRemoteTeleportCalls.Count, Is.EqualTo(1));
    Assert.That(HookRemoteTeleportCalls[0].Pos, Is.EqualTo(new Vector3(70f, 80f, 90f)));

    // ResetPlayerVelocities
    GetCharBody(localPlayer).isKinematic = true;
    SetCharFallTimer(localPlayer, 3f);
    SetCharMaxAir(localPlayer, 100f);
    VehicleCommands.ResetPlayerVelocities(localPlayer);
    Assert.That(GetCharBody(localPlayer).isKinematic, Is.False);
    Assert.That(GetCharFallTimer(localPlayer), Is.EqualTo(0f));
    Assert.That(GetCharMaxAir(localPlayer), Is.EqualTo(-10000f));

    // SafeMoveCharacterAfter: null data, empty characters, normal with debugFlying false & true, and fall damage protection loop
    DrainEnumerator(VehicleCommands.SafeMoveCharacterAfter(null, Vector3.zero, false));
    var emptyData = new VehicleCommands.SafeMoveData
    {
      charactersOnShip = new List<VehicleCommands.SafeMoveCharacterData>(),
      OnboardController = vm.OnboardController
    };
    DrainEnumerator(VehicleCommands.SafeMoveCharacterAfter(emptyData, Vector3.zero, false));

    // Run SafeMovePlayer with inner coroutine and fall damage protection (fast-forwarded stopwatch)
    _hookOverrideStopwatchElapsed = true;
    _hookStopwatchQueue = new Queue<long>(new long[] { 10L, 10L, 6000L });
    var innerRan = false;
    IEnumerator InnerRoutine()
    {
      innerRan = true;
      yield return null;
    }

    DrainEnumerator(VehicleCommands.SafeMovePlayer(
      vm.OnboardController,
      shouldMoveLocalPlayerOffship: true,
      () => new Vector3(100f, 10f, 100f),
      InnerRoutine(),
      shouldProtectAgainstFallDamage: true));
    Assert.That(innerRan, Is.True);

    // Debug-flying character + >50f delta + incomplete teleport timeout branch
    HookDebugFlyingCharacters.Add(remotePlayer);
    HookTeleportingCharacters.Add(npc);
    _hookStopwatchQueue = new Queue<long>(new long[] { 10L, 6000L, 6000L });
    var mixedData = new VehicleCommands.SafeMoveData
    {
      OnboardController = vm.OnboardController,
      charactersOnShip = new List<VehicleCommands.SafeMoveCharacterData>
      {
        new() { character = remotePlayer, isDebugFlying = true, lastLocalOffset = Vector3.up },
        new() { character = npc, isDebugFlying = false, lastLocalOffset = Vector3.zero }
      }
    };
    remotePlayer.transform.position = new Vector3(999f, 0f, 0f); // triggers >50f delta branch
    DrainEnumerator(VehicleCommands.SafeMoveCharacterAfter(mixedData, new Vector3(10f, 0f, 10f), false));

    // Destroyed piecesController branch
    UnityEngine.Object.Destroy(vm.PiecesController.gameObject);
    HookTeleportingCharacters.Clear();
    _hookStopwatchQueue = new Queue<long>(new long[] { 10L, 6000L });
    DrainEnumerator(VehicleCommands.SafeMoveCharacterAfter(mixedData, new Vector3(10f, 0f, 10f), false));
  }

  [Test]
  public void MoveVehicle_AndMoveVehicleIntoFarZone_CoverNormalExceptionAndZoneFallbacks()
  {
    SetupWorldSingletons();
    var (vm, _) = CreateFullVehicle();
    var localPlayer = Player.m_localPlayer!;
    var npc = CreateTestNpc();

    // 1. Normal MoveVehicle -> MoveVehicleIntoFarZone with onboard localPlayer + NPC
    _hookStampResult = new Dictionary<ZNetView, Vector3>
    {
      { GetCharNview(localPlayer), new Vector3(51f, 10f, 50f) },
      { GetCharNview(npc), new Vector3(52f, 10f, 50f) }
    };
    _hookPokeLocalZone = false;
    _hookSpawnZone = false; // forces CreateLocalZones fallback

    var moveMethod = typeof(VehicleCommands).GetMethod("MoveVehicle", AnyStatic)!;
    DrainEnumerator((IEnumerator)moveMethod.Invoke(null, new object?[] { vm, new Vector3(50f, 10f, 50f) })!);

    Assert.That(_hookCreateLocalZonesCalls, Is.EqualTo(1));
    Assert.That(HookSetIsTeleportingCalls, Is.EqualTo(new[] { true, false }));
    Assert.That(GetNvZdo(vm.m_nview)!.GetPosition(), Is.EqualTo(new Vector3(50f, 10f, 50f)));
    Assert.That(localPlayer.transform.position, Is.EqualTo(new Vector3(51f, 10f, 50f)));
    Assert.That(npc.transform.position, Is.EqualTo(new Vector3(52f, 10f, 50f)));
    Assert.That(vm.isCreative, Is.False);

    // 2. Null vehicle guard in MoveVehicle
    DrainEnumerator((IEnumerator)moveMethod.Invoke(null, new object?[] { null, Vector3.up })!);

    // 3. Exception during StampAllVehicleZdosToPosition aborts and clears teleporting
    HookSetIsTeleportingCalls.Clear();
    _hookStampThrows = true;
    var farZoneMethod = typeof(VehicleCommands).GetMethod("MoveVehicleIntoFarZone", AnyStatic)!;
    DrainEnumerator((IEnumerator)farZoneMethod.Invoke(null, new object?[] { vm, Vector3.up, (Action<Vector3>)(_ => { }) })!);
    Assert.That(HookSetIsTeleportingCalls, Is.EqualTo(new[] { true, false }));
    _hookStampThrows = false;

    // 4. Null vehicle guard in MoveVehicleIntoFarZone
    DrainEnumerator((IEnumerator)farZoneMethod.Invoke(null, new object?[] { null, Vector3.up, (Action<Vector3>)(_ => { }) })!);

    // 5. Vehicle m_nview becomes null after zone wait -> clears teleporting & unfreezes characters
    HookSetIsTeleportingCalls.Clear();
    GetCharBody(npc).isKinematic = true;
    var enumerator = (IEnumerator)farZoneMethod.Invoke(null, new object?[] { vm, Vector3.up, (Action<Vector3>)(_ => { }) })!;
    Assert.That(enumerator.MoveNext(), Is.True); // yields WaitUntil IsZoneGenerated
    vm.m_nview = null!;
    DrainEnumerator(enumerator);
    Assert.That(HookSetIsTeleportingCalls, Is.EqualTo(new[] { true, false }));
    Assert.That(GetCharBody(npc).isKinematic, Is.False);
  }

  [Test]
  public void CreativeModeCoroutine_AndMoveVehicleToCreativeTarget_CoverAllBranches()
  {
    SetupWorldSingletons(isAdmin: true, isServer: true);
    var (vm, col) = CreateFullVehicle();
    _hookRaycastSingleHit = col;
    vm.PiecesController!.vehicleCollidersToIgnore.Add(col);
    VehicleGuiMenuConfig.VehicleCreativeHeight.Value = 5;

    // ToggleCreativeMode when Game.instance is null
    var savedGame = Game.instance;
    SetSingletonField(typeof(Game), null);
    VehicleCommands.ToggleCreativeMode();
    Assert.That(VehicleCommands._creativeModeCoroutineInstance, Is.Null);
    SetSingletonField(typeof(Game), savedGame);

    // ToggleCreativeMode starts coroutine; calling again within 5000ms is throttled
    HookStartedCoroutines.Clear();
    HookStoppedCoroutines.Clear();
    VehicleCommands.ToggleCreativeMode();
    Assert.That(HookStartedCoroutines.Count, Is.EqualTo(1));
    Assert.That(VehicleCommands._creativeModeCoroutineInstance, Is.Not.Null, $"Timer={VehicleCommands._creativeModeTimer.ElapsedMilliseconds}");
    VehicleCommands.ToggleCreativeMode();
    Assert.That(HookStartedCoroutines.Count, Is.EqualTo(1));

    // Calling again after >= 5000ms stops old coroutine and starts new one
    _hookOverrideStopwatchElapsed = true;
    _hookStopwatchQueue = new Queue<long>(new long[] { 6000L });
    var elapsedField = typeof(Stopwatch).GetField("_elapsed", BindingFlags.Instance | BindingFlags.NonPublic);
    elapsedField?.SetValue(VehicleCommands._creativeModeTimer, Stopwatch.Frequency * 6L);
    try
    {
      VehicleCommands.ToggleCreativeMode();
    }
    finally
    {
      _hookOverrideStopwatchElapsed = false;
      elapsedField?.SetValue(VehicleCommands._creativeModeTimer, 0L);
    }
    Assert.That(HookStoppedCoroutines, Does.Contain("CreativeModeCoroutine"));
    Assert.That(HookStartedCoroutines.Count, Is.EqualTo(2));

    // Run CreativeModeCoroutine: turning ON creative mode -> lerps and syncs player (including kinematic player branch)
    var creativeMethod = typeof(VehicleCommands).GetMethod("CreativeModeCoroutine", AnyStatic)!;
    GetCharBody(Player.m_localPlayer!).isKinematic = true;
    vm.isCreative = false;
    vm.MovementController!.m_body.position = Vector3.zero;
    vm.MovementController.m_body.rotation = Quaternion.Euler(0f, 30f, 0f);
    DrainEnumerator((IEnumerator)creativeMethod.Invoke(null, null)!);
    Assert.That(vm.isCreative, Is.True);
    Assert.That(vm.MovementController.m_body.isKinematic, Is.True);
    Assert.That(_hookSyncNowCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_hookSyncVelocityCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(HookIgnoreCollisionCalls.Count, Is.GreaterThanOrEqualTo(1));

    // Run CreativeModeCoroutine: turning OFF creative mode -> exits early
    DrainEnumerator((IEnumerator)creativeMethod.Invoke(null, null)!);
    Assert.That(vm.isCreative, Is.False);
    Assert.That(vm.MovementController.m_body.isKinematic, Is.False);

    // No vehicle found branch
    _hookRaycastSingleHit = null;
    DrainEnumerator((IEnumerator)creativeMethod.Invoke(null, null)!);

    // No player branch
    Player.m_localPlayer = null;
    DrainEnumerator((IEnumerator)creativeMethod.Invoke(null, null)!);

    // IsQuaternionNear & GetCreativeModeTargetPosition guards
    Assert.That(VehicleCommands.IsQuaternionNear(Quaternion.identity, Quaternion.identity, 1f), Is.True);
    Assert.That(VehicleCommands.IsQuaternionNear(Quaternion.identity, Quaternion.Euler(0f, 45f, 0f), 1f), Is.False);
    var targetPosMethod = typeof(VehicleCommands).GetMethod("GetCreativeModeTargetPosition", AnyStatic)!;
    Assert.That((Vector3)targetPosMethod.Invoke(null, new object?[] { null })!, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void SelfDestruct_Destroy_Recenter_ReportInfo_AndGetPlayerPathInfo_CoverAllBranches()
  {
    SetupWorldSingletons(isAdmin: false, isServer: false);
    RailConfig.RailSelfDestructMaxPiecesForPlayers.Value = 10;

    var (waterVm, waterCol) = CreateFullVehicle("WaterShip", 7201, 721u, VehicleVariant.Water);
    var (_, railCol) = CreateFullVehicle("RailShip", 7202, 722u, VehicleVariant.Rail);

    // SelfDestruct: no vehicle
    _hookRaycastSingleHit = null;
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(HookPlayerMessages.Last(), Does.Contain("No nearby Rail Vehicle"));

    // SelfDestruct: not a rail vehicle
    _hookRaycastSingleHit = waterCol;
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(HookPlayerMessages.Last(), Does.Contain("only available for Rail Vehicles"));

    // SelfDestruct: rail vehicle with too many pieces as non-admin
    _hookRaycastSingleHit = railCol;
    _hookPieceCount = 25;
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(HookPlayerMessages.Last(), Does.Contain("Admin required"));
    Assert.That(_hookStartSelfDestructCalls, Is.EqualTo(0));

    // SelfDestruct: admin with many pieces -> 1st click warns, 2nd click confirms
    _hookIsLocalPlayerAdmin = true;
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(_hookStartSelfDestructCalls, Is.EqualTo(0));
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(_hookStartSelfDestructCalls, Is.EqualTo(1));

    // SelfDestruct: small rail vehicle starts immediately
    _hookPieceCount = 5;
    VehicleCommands.SelfDestructCurrentVehicle();
    Assert.That(_hookStartSelfDestructCalls, Is.EqualTo(2));

    // DestroyVehicle: failure from RPC returns false; null vehicle returns false
    _hookRequestForceDestroyResult = false;
    Assert.That(VehicleCommands.DestroyVehicle(waterVm), Is.False);
    _hookRequestForceDestroyResult = true;
    Assert.That(VehicleCommands.DestroyVehicle(waterVm), Is.True);
    _hookRaycastSingleHit = null;
    Assert.That(VehicleCommands.DestroyVehicle(null), Is.False);

    // VehicleRecenter: no vehicle, invalid nview, not owner, valid owner
    VehicleCommands.VehicleRecenter();
    _hookRaycastSingleHit = waterCol;
    _hookForceIsOwner = false;
    VehicleCommands.VehicleRecenter();
    Assert.That(_hookManualRecenterCalls, Is.EqualTo(0));
    _hookForceIsOwner = true;
    VehicleCommands.VehicleRecenter();
    Assert.That(_hookManualRecenterCalls, Is.EqualTo(1));
    var savedZdo = GetNvZdo(waterVm.PiecesController!.m_nview);
    SetNvZdo(waterVm.PiecesController.m_nview, null);
    VehicleCommands.VehicleRecenter();
    SetNvZdo(waterVm.PiecesController.m_nview, savedZdo);

    // VehicleRecenter when Player.m_localPlayer is null
    var savedPlayer = Player.m_localPlayer;
    Player.m_localPlayer = null;
    VehicleCommands.VehicleRecenter();
    Player.m_localPlayer = savedPlayer;

    // OnReportInfo with pieces, localPlayers (including null), and GetPlayerPathInfo (hosted, remote, exception)
    waterVm.PiecesController.m_pieces.Add(waterVm.m_nview);
    waterVm.OnboardController!.m_localPlayers.Add(Player.m_localPlayer!);
    waterVm.OnboardController.m_localPlayers.Add(null!);
    _hookHostedWorld = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    Assert.That(VehicleCommands.GetPlayerPathInfo(), Does.Contain("C:/Saves/worlds"));
    _hookHostedWorld = null;
    Assert.That(VehicleCommands.GetPlayerPathInfo(), Does.Contain("N/A (remote world)"));
    _hookThrowOnSaveSystem = true;
    Assert.That(VehicleCommands.GetPlayerPathInfo(), Is.EqualTo(string.Empty));
    _hookThrowOnSaveSystem = false;

    var reportMethod = typeof(VehicleCommands).GetMethod("OnReportInfo", AnyStatic)!;
    reportMethod.Invoke(null, null);
    _hookRaycastSingleHit = null;
    reportMethod.Invoke(null, null);
  }

  [Test]
  public void ClampVehicleZdoToSafeHeight_FixVehiclePosition_RepairAll_AndFixNearby()
  {
    SetupWorldSingletons(isAdmin: true, isServer: true);
    var (vm, _) = CreateFullVehicle("FixShip", 7301, 731u);
    var zdo = GetNvZdo(vm.m_nview)!;
    SetZdoPos(zdo, new Vector3(10f, -50f, 10f));
    HookWatchedZdos[7301] = zdo;
    HookSceneInstances[zdo] = vm.m_nview;
    VehiclePiecesController.m_allPieces[7301] = new HashSet<ZDOID> { zdo.m_uid };

    // ClampVehicleZdoToSafeHeight: invalid ZDO -> false
    var invalidZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    invalidZdo.m_uid = ZDOID.None;
    Assert.That(VehicleCommands.ClampVehicleZdoToSafeHeight(invalidZdo, null, 0f, 100f), Is.False);

    // Clamp up from -50 to max(ground=10, water=30, min=20) = 30
    Assert.That(VehicleCommands.ClampVehicleZdoToSafeHeight(zdo, vm.m_nview, 20f, 500f), Is.True);
    Assert.That(zdo.GetPosition().y, Is.EqualTo(30f));
    Assert.That(vm.m_nview.transform.position.y, Is.EqualTo(30f));
    Assert.That(GetNvBody(vm.m_nview)!.position.y, Is.EqualTo(30f));
    Assert.That(_hookClaimOwnershipCalls, Is.EqualTo(1));

    // Already within range -> false
    Assert.That(VehicleCommands.ClampVehicleZdoToSafeHeight(zdo, vm.m_nview, 20f, 500f), Is.False);

    // FixVehiclePosition syncs pieces
    SetZdoPos(zdo, new Vector3(10f, 5000f, 10f));
    Assert.That(VehicleCommands.FixVehiclePosition(7301, 30f, 500f), Is.True);
    Assert.That(zdo.GetPosition().y, Is.EqualTo(500f));
    Assert.That(_hookSyncAllPrefabsCalls, Is.EqualTo(1));

    // RepairAllVehiclePositions: non-admin guard, parsed heights, unparseable args, empty m_allPieces
    _hookIsLocalPlayerAdmin = false;
    VehicleCommands.RepairAllVehiclePositions(null);
    _hookIsLocalPlayerAdmin = true;

    SetZdoPos(zdo, new Vector3(10f, -100f, 10f));
    VehicleCommands.RepairAllVehiclePositions(new[] { "40", "400" });
    Assert.That(zdo.GetPosition().y, Is.EqualTo(40f));

    VehicleCommands.RepairAllVehiclePositions(new[] { "bad", "args" });

    // FixNearbyVehiclePositions: inside radius vs outside radius, with args, null player, empty m_allPieces
    Player.m_localPlayer!.transform.position = new Vector3(10f, 0f, 10f);
    SetZdoPos(zdo, new Vector3(20f, -20f, 20f));
    VehicleCommands.FixNearbyVehiclePositions(new[] { "100", "100", "50", "300" });
    Assert.That(zdo.GetPosition().y, Is.EqualTo(50f));

    // Outside radius -> 0 fixed
    Player.m_localPlayer.transform.position = new Vector3(9000f, 0f, 9000f);
    VehicleCommands.FixNearbyVehiclePositions(new[] { "50", "50" });

    // Empty m_allPieces
    VehiclePiecesController.m_allPieces.Clear();
    VehicleCommands.RepairAllVehiclePositions(null);
    VehicleCommands.FixNearbyVehiclePositions(null);

    // No player
    Player.m_localPlayer = null;
    VehicleCommands.FixNearbyVehiclePositions(null);
  }
}
