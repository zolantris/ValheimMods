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
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Providers;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.ValheimVehicles.Components;
using ValheimVehicles.ValheimVehicles.Patches;
using ValheimVehicles.ValheimVehicles.Structs;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public partial class VehiclePiecesControllerCoverageTests
{
  protected const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static FieldInfo? ZNetInstanceField;
  private static FieldInfo? ZNetIsServerField;
  private static FieldInfo? ZdoManInstanceField;
  private static FieldInfo? ZdoManObjectsByIdField;
  private static FieldInfo? ZdoManPortalObjectsField;
  private static FieldInfo? ZNetSceneInstanceField;
  private static FieldInfo? ZNetSceneInstancesField;
  private static FieldInfo? GameInstanceField;
  private static FieldInfo? ZoneSystemInstanceField;
  private static FieldInfo? ZdoPositionField;
  private static FieldInfo? ZdoRotationField;
  private static FieldInfo? ZdoPersistentField;
  private static FieldInfo? PlayerLocalField;
  private static FieldInfo? PlayerAllPlayersField;
  private static bool _reflectionInitialized;

  private static void EnsureReflectionFields()
  {
    if (_reflectionInitialized) return;
    _reflectionInitialized = true;
    ZNetInstanceField = typeof(ZNet).GetField("m_instance", AnyMember) ?? typeof(ZNet).GetField("s_instance", AnyMember);
    ZNetIsServerField = typeof(ZNet).GetField("m_isServer", AnyMember);
    ZdoManInstanceField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember);
    ZdoManObjectsByIdField = typeof(ZDOMan).GetField("m_objectsByID", AnyMember);
    ZdoManPortalObjectsField = typeof(ZDOMan).GetField("m_portalObjects", AnyMember);
    ZNetSceneInstanceField = typeof(ZNetScene).GetField("s_instance", AnyMember) ?? typeof(ZNetScene).GetField("m_instance", AnyMember);
    ZNetSceneInstancesField = typeof(ZNetScene).GetField("m_instances", AnyMember);
    GameInstanceField = typeof(Game).GetField("s_instance", AnyMember)
                        ?? typeof(Game).GetField("m_instance", AnyMember)
                        ?? typeof(Game).GetField("<instance>k__BackingField", AnyMember)
                        ?? typeof(Game).GetField("instance", AnyMember);
    ZoneSystemInstanceField = typeof(ZoneSystem).GetField("m_instance", AnyMember) ?? typeof(ZoneSystem).GetField("s_instance", AnyMember);
    ZdoPositionField = typeof(ZDO).GetField("m_position", AnyMember);
    ZdoRotationField = typeof(ZDO).GetField("m_rotation", AnyMember);
    ZdoPersistentField = typeof(ZDO).GetField("m_persistent", AnyMember);
    PlayerLocalField = typeof(Player).GetField("m_localPlayer", AnyMember);
    PlayerAllPlayersField = typeof(Player).GetField("s_players", AnyMember) ?? typeof(Player).GetField("m_players", AnyMember);
  }

  protected UnityTestHarness _unity = null!;
  protected RigidbodyHarnessModule _rbModule = null!;
  protected UnityMathAndHierarchyModule _mathModule = null!;
  protected UnityUiHarnessModule _uiModule = null!;
  protected Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  protected ConfigFile _configFile = null!;

  // Saved global/static state
  private object? _savedZNet;
  private object? _savedZdoMan;
  private object? _savedZNetScene;
  private object? _savedGame;
  private object? _savedZoneSystem;
  private object? _savedLocalPlayer;
  private ZdoWatchController? _savedWatchController;
  private bool _savedForceDisableInit;
  private bool _savedHasSetupMeshCluster;
  private bool _savedCanUseActualPiecePos;
  private bool _savedCanBedsUseActualWorldPos;
  private bool _savedAllowActivatePending;
  private float _savedForcedClientInterval;
  private bool _savedConvexHullInitialized;
  private GameObject? _savedJobHandlerObj;
  private Piece? _savedLastRayPiece;
  private int _savedPhysicalLayerMask;
  private bool _savedSinglePlayer;

  private readonly List<ZDO> _createdZdos = new();

  // Stub flags / counters
  protected static bool _stubIsDedicated;
  protected static bool _stubIsSinglePlayer;
  protected static bool _stubCanDeleteEmptyVehicleResult;
  protected static int _stubRequestDestroyEmptyVehicleCalls;
  protected static int _stubClaimAndDestroyNetViewCalls;
  protected static int _stubForceSendZdoCalls;
  protected static int _stubDestroyZdoCalls;
  protected static int _stubZNetSceneDestroyCalls;
  protected static int _stubZdoSectorInvalidatedCalls;
  protected static int _stubSetDirtyPortalsCalls;
  protected static int _stubSendSyncBoundsCalls;
  protected static int _stubRequestSyncFloatationCalls;
  protected static int _stubRequestSyncBuildModeCalls;
  protected static int _stubIgnoreCollisionCalls;
  protected static int _stubSyncTransformsCalls;
  protected static int _stubGenerateMeshCalls;
  protected static int _stubPostGenerateCalls;
  protected static int _stubGenerateCombinedMeshesCalls;
  protected static int _stubScheduleRebuildCombinedCalls;
  protected static int _stubShieldInitCalls;
  protected static int _stubOnBoundsRebuildCalls;
  protected static int _stubRegisterRamCollidersCalls;
  protected static int _stubUpdateRamCacheCalls;
  protected static int _stubOnBoundsRebuildStartCalls;
  protected static int _stubTryAddRamAoeCalls;
  protected static int _stubLandInitCalls;
  protected static bool _stubThrowLandInit;
  protected static bool _stubThrowCombinedMeshes;
  protected static bool _stubThrowGenerateMesh;
  protected static bool _stubThrowSerializeHull;
  protected static bool _stubThrowDeserializeHull;
  protected static byte[] _stubSerializedHullBytes = Array.Empty<byte>();
  protected static List<ConvexHullDataSerializer.ColliderData> _stubDeserializedHullData = null!;
  protected static Bounds _stubHullBounds;
  protected static List<Vector3> _stubGlobalPoints = null!;
  protected static float _stubWindAngle = 90f;
  protected static float _stubForwardVelocity = 5f;
  protected static bool _stubIsFlying;
  protected static int _stubUpdateShipDirectionCalls;
  protected static int _stubSendSetAnchorCalls;
  protected static int _stubUpdateAnchorCapabilitiesCalls;
  protected static int _stubRemoveAllShipControlsCalls;
  protected static List<string> _stubPlayerMessages = null!;
  protected static Vector3 _stubLastReferencePos;
  protected static Dictionary<int, ZDO> _stubWatchZdos = null!;
  protected static int _stubNextPersistentId = 9000;
  protected static bool _stubIsVehicleFabricating;
  protected static VehicleFloatationMode _stubFloatationMode = VehicleFloatationMode.Center;
  protected static float _stubCustomFloatationHeight = 1.5f;
  protected static bool _stubCanPlacePiece = true;
  protected static bool _stubCanExpandBounds = true;
  protected static bool _stubIsConvexHullInitialized;
  protected static bool _stubCanPieceOverlapResolve;
  protected static Camera? _stubMainCamera;
  protected static bool _stubZSyncNowCalls;
  protected static Dictionary<Collider, Bounds> _stubColliderBounds = null!;
  protected static Dictionary<Renderer, Bounds> _stubRendererBounds = null!;
  protected static Dictionary<BoxCollider, Vector3> _stubBoxColliderSize = null!;
  protected static Dictionary<Rigidbody, float> _stubLinearDamping = null!;
  protected static Dictionary<Rigidbody, float> _stubAngularDamping = null!;
  protected static Dictionary<ZDO, ZNetView> _stubSceneInstances = null!;
  protected static Dictionary<ZDOID, ZDO> _stubZdosById = null!;
  protected static Dictionary<ZoneSystem.SectorIndex, List<ZDO>> _stubPortalObjects = null!;
  protected static List<int> _stubPortalHashes = null!;
  protected static bool _stubIsGameHealthy = true;

  [SetUp]
  public void SetUp()
  {
    // Initialize NUnity harness FIRST so Unity ICalls (e.g. Animator.StringToHash in Player..cctor) are patched
    // before any Valheim static fields are read.
    _unity = new UnityTestHarness();
    _mathModule = new UnityMathAndHierarchyModule();
    _rbModule = new RigidbodyHarnessModule();
    _uiModule = new UnityUiHarnessModule();
    _unity.UseModule(_mathModule);
    _unity.UseModule(_rbModule);
    _unity.UseModule(_uiModule);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _unity.Registry.TimeSeconds = 100f;
    _unity.Registry.FixedTimeSeconds = 100f;
    _unity.Registry.RealtimeSinceStartup = 100f;
    _unity.Registry.FrameCount = 1;

    _harmony = new Harmony($"com.valheimvehicles.tests.piecescov.{Guid.NewGuid():N}");
    var animatorType = AccessTools.TypeByName("UnityEngine.Animator");
    if (animatorType != null)
    {
      PatchStrip(AccessTools.Method(animatorType, "StringToHash", new[] { typeof(string) }), nameof(Animator_StringToHash));
    }

    EnsureReflectionFields();
    SaveStaticState();
    ResetStaticCollections();
    ResetStubState();

    SetupConfigs();
    SetupValheimSingletons();
    SetupHarmonyPatches();
    VehiclePieceModuleRegistry.Register(RaftPieceModule.Id, () => new RaftPieceModule());
    VehiclePieceModuleRegistry.Register(ToolsPieceModule.Id, () => new ToolsPieceModule());
  }

  [TearDown]
  public void TearDown()
  {
    VehiclePieceModuleRegistry.Unregister(RaftPieceModule.Id);
    VehiclePieceModuleRegistry.Unregister(ToolsPieceModule.Id);
    _harmony?.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    ResetStaticCollections();
    RestoreStaticState();
    ResetStubState();

    _rbModule?.Reset();
    _unity?.Dispose();

    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* ignore */ }
    }
  }

  private void SaveStaticState()
  {
    _savedZNet = ZNetInstanceField?.GetValue(null);
    _savedZdoMan = ZdoManInstanceField?.GetValue(null);
    _savedZNetScene = ZNetSceneInstanceField?.GetValue(null);
    _savedGame = GameInstanceField?.GetValue(null) ?? Game.instance;
    _savedZoneSystem = ZoneSystemInstanceField?.GetValue(null);
    _savedLocalPlayer = PlayerLocalField?.GetValue(null);
    _savedWatchController = ZdoWatchController.Instance;
    _savedForceDisableInit = ZNetView.m_forceDisableInit;
    _savedHasSetupMeshCluster = VehiclePiecesController.HasSetupMeshClusterController;
    _savedCanUseActualPiecePos = VehiclePiecesController.CanUseActualPiecePosition;
    _savedCanBedsUseActualWorldPos = VehiclePiecesController.CanBedsUseActualWorldPosition;
    _savedAllowActivatePending = VehiclePiecesController.DEBUGAllowActivatePendingPieces;
    _savedForcedClientInterval = VehiclePiecesController.forcedClientUpdateIntervalSeconds;
    _savedConvexHullInitialized = ConvexHullAPI.HasInitialized;
    _savedJobHandlerObj = BasePiecesController.m_convexHullJobHandlerObj;
    _savedLastRayPiece = PatchSharedData.PlayerLastRayPiece;
    _savedPhysicalLayerMask = LayerHelpers.PhysicalLayerMask;
    _savedSinglePlayer = (bool)(typeof(ZNet).GetField("m_isServer", AnyMember)?.GetValue(null) ?? false);
  }

  private void RestoreStaticState()
  {
    ZNetInstanceField?.SetValue(null, _savedZNet);
    ZdoManInstanceField?.SetValue(null, _savedZdoMan);
    ZNetSceneInstanceField?.SetValue(null, _savedZNetScene);
    GameInstanceField?.SetValue(null, _savedGame);
    ZoneSystemInstanceField?.SetValue(null, _savedZoneSystem);
    PlayerLocalField?.SetValue(null, _savedLocalPlayer);
    ZdoWatchController.Instance = _savedWatchController!;
    ZNetView.m_forceDisableInit = _savedForceDisableInit;
    VehiclePiecesController.HasSetupMeshClusterController = _savedHasSetupMeshCluster;
    VehiclePiecesController.CanUseActualPiecePosition = _savedCanUseActualPiecePos;
    VehiclePiecesController.CanBedsUseActualWorldPosition = _savedCanBedsUseActualWorldPos;
    VehiclePiecesController.DEBUGAllowActivatePendingPieces = _savedAllowActivatePending;
    VehiclePiecesController.forcedClientUpdateIntervalSeconds = _savedForcedClientInterval;
    ConvexHullAPI.HasInitialized = _savedConvexHullInitialized;
    BasePiecesController.m_convexHullJobHandlerObj = _savedJobHandlerObj!;
    PatchSharedData.PlayerLastRayPiece = _savedLastRayPiece;
    LayerHelpers.PhysicalLayerMask = _savedPhysicalLayerMask;
  }

  private static void ResetStaticCollections()
  {
    VehiclePiecesController.ActiveInstances.Clear();
    VehiclePiecesController.m_pendingPieces.Clear();
    VehiclePiecesController.m_pendingTempPieces.Clear();
    VehiclePiecesController.VehicleParentIdCache.Clear();
    VehiclePiecesController.m_prefabPieceColliderToIdMap.Clear();
    VehiclePiecesController.m_allPieces.Clear();
    VehiclePiecesController.m_dynamicObjects.Clear();
    VehiclePiecesController.MonoUpdaterInstances.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleRamAoe.ColliderVehicleIdMap.Clear();

    var dirtyField = typeof(VehiclePiecesController).GetField("_dirtyPieceManifestVehicleIds", AnyMember);
    (dirtyField?.GetValue(null) as HashSet<int>)?.Clear();
    var flushField = typeof(VehiclePiecesController).GetField("_dirtyPieceManifestFlushBuffer", AnyMember);
    (flushField?.GetValue(null) as List<int>)?.Clear();
    var nextDedupeField = typeof(VehiclePiecesController).GetField("_nextAutoPortalDedupeTime", AnyMember);
    nextDedupeField?.SetValue(null, 0f);
  }

  private static void ResetStubState()
  {
    _stubIsDedicated = false;
    _stubIsSinglePlayer = false;
    _stubCanDeleteEmptyVehicleResult = true;
    _stubRequestDestroyEmptyVehicleCalls = 0;
    _stubClaimAndDestroyNetViewCalls = 0;
    _stubForceSendZdoCalls = 0;
    _stubDestroyZdoCalls = 0;
    _stubZNetSceneDestroyCalls = 0;
    _stubZdoSectorInvalidatedCalls = 0;
    _stubSetDirtyPortalsCalls = 0;
    _stubSendSyncBoundsCalls = 0;
    _stubRequestSyncFloatationCalls = 0;
    _stubRequestSyncBuildModeCalls = 0;
    _stubIgnoreCollisionCalls = 0;
    _stubSyncTransformsCalls = 0;
    _stubGenerateMeshCalls = 0;
    _stubPostGenerateCalls = 0;
    _stubGenerateCombinedMeshesCalls = 0;
    _stubScheduleRebuildCombinedCalls = 0;
    _stubShieldInitCalls = 0;
    _stubOnBoundsRebuildCalls = 0;
    _stubRegisterRamCollidersCalls = 0;
    _stubUpdateRamCacheCalls = 0;
    _stubOnBoundsRebuildStartCalls = 0;
    _stubTryAddRamAoeCalls = 0;
    _stubLandInitCalls = 0;
    _stubThrowLandInit = false;
    _stubThrowCombinedMeshes = false;
    _stubThrowGenerateMesh = false;
    _stubThrowSerializeHull = false;
    _stubThrowDeserializeHull = false;
    _stubSerializedHullBytes = new byte[] { 1, 2, 3, 4 };
    _stubDeserializedHullData = new List<ConvexHullDataSerializer.ColliderData>();
    _stubHullBounds = new Bounds(Vector3.zero, Vector3.one * 4f);
    _stubGlobalPoints = new List<Vector3>();
    _stubWindAngle = 90f;
    _stubForwardVelocity = 5f;
    _stubIsFlying = false;
    _stubUpdateShipDirectionCalls = 0;
    _stubSendSetAnchorCalls = 0;
    _stubUpdateAnchorCapabilitiesCalls = 0;
    _stubRemoveAllShipControlsCalls = 0;
    _stubPlayerMessages ??= new List<string>();
    _stubPlayerMessages.Clear();
    _stubLastReferencePos = Vector3.zero;
    _stubWatchZdos ??= new Dictionary<int, ZDO>();
    _stubWatchZdos.Clear();
    _stubNextPersistentId = 9000;
    _stubIsVehicleFabricating = false;
    _stubFloatationMode = VehicleFloatationMode.Center;
    _stubCustomFloatationHeight = 1.5f;
    _stubCanPlacePiece = true;
    _stubCanExpandBounds = true;
    _stubIsConvexHullInitialized = false;
    _stubCanPieceOverlapResolve = false;
    _stubMainCamera = null;
    _stubZSyncNowCalls = false;
    _stubColliderBounds ??= new Dictionary<Collider, Bounds>();
    _stubColliderBounds.Clear();
    _stubRendererBounds ??= new Dictionary<Renderer, Bounds>();
    _stubRendererBounds.Clear();
    _stubBoxColliderSize ??= new Dictionary<BoxCollider, Vector3>();
    _stubBoxColliderSize.Clear();
    _stubLinearDamping ??= new Dictionary<Rigidbody, float>();
    _stubLinearDamping.Clear();
    _stubAngularDamping ??= new Dictionary<Rigidbody, float>();
    _stubAngularDamping.Clear();
    _stubSceneInstances ??= new Dictionary<ZDO, ZNetView>();
    _stubSceneInstances.Clear();
    _stubZdosById ??= new Dictionary<ZDOID, ZDO>();
    _stubZdosById.Clear();
    _stubPortalObjects ??= new Dictionary<ZoneSystem.SectorIndex, List<ZDO>>();
    _stubPortalObjects.Clear();
    _stubPortalHashes ??= new List<int>();
    _stubPortalHashes.Clear();
    _stubIsGameHealthy = true;
  }

  private void SetupConfigs()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_pieces_cov_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);
    _configFile.SaveOnConfigSet = false;

    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.DefaultPhysicsMode), VehiclePhysicsMode.ForceSyncedRigidbody);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.AllowFlight), true);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection), false);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirectionMaxAngle), 15f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailTier1Area), 5f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailTier2Area), 10f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailTier3Area), 15f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailTier4Area), 20f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailCustomAreaTier1Multiplier), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailingMassPercentageFactor), 0.5f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SpeedCapMultiplier), 1f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.MaxSailSpeed), 25f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailForceSaturationConstant), 10f);
    SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.SailForceRealismCap), 20f);

    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.EnableVehicleClusterMeshRendering), false);
    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.ClusterRenderingPieceThreshold), 50);
    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.UNSTABLE_VehiclePositionSync_AllowVehiclePiecesToUseWorldPosition), false);
    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.VehiclePositionSync_AllowBedsToSyncToWorldPosition), true);

    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasDebugPieces), false);

    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.convexHullDebuggerColor), Color.green);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.convexHullPreviewOffset), Vector3.zero);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.convexHullDebuggerForceEnabled), false);
    SetConfig(typeof(PhysicsConfig), nameof(PhysicsConfig.MaxLinearVelocity), 30f);

    SetConfig(typeof(WaterConfig), nameof(WaterConfig.UnderwaterBubbleEffectColor), Color.cyan);
    SetConfig(typeof(WaterConfig), nameof(WaterConfig.HasUnderwaterHullBubbleEffect), false);
    SetConfig(typeof(PrefabConfig), nameof(PrefabConfig.MakeAllPiecesWaterProof), true);
    SetConfig(typeof(VehicleGlobalConfig), nameof(VehicleGlobalConfig.ServerRaftUpdateZoneInterval), 0.5f);
    SetConfig(typeof(VehicleGlobalConfig), nameof(VehicleGlobalConfig.ForceShipOwnerUpdatePerFrame), false);
    SetConfig(typeof(Mod_PieceOverlapConfig), nameof(Mod_PieceOverlapConfig.PieceOverlap_Enabled), false);

    VehiclePiecesController.CanUseActualPiecePosition = false;
    VehiclePiecesController.CanBedsUseActualWorldPosition = true;
    VehiclePiecesController.HasSetupMeshClusterController = false;
    VehiclePiecesController.DEBUGAllowActivatePendingPieces = true;
    ZNetView.m_forceDisableInit = false;
    LayerHelpers.PhysicalLayerMask = 1 << 0;
  }

  protected ConfigEntry<T> SetConfig<T>(Type configType, string memberName, T defaultValue)
  {
    var entry = _configFile.Bind(configType.Name, memberName, defaultValue);
    entry.Value = defaultValue;
    var prop = configType.GetProperty(memberName, AnyMember);
    if (prop != null && prop.CanWrite)
    {
      prop.SetValue(null, entry);
      return entry;
    }

    var field = configType.GetField(memberName, AnyMember);
    if (field != null)
    {
      field.SetValue(null, entry);
      return entry;
    }

    var backing = configType.GetField($"<{memberName}>k__BackingField", AnyMember);
    backing?.SetValue(null, entry);
    return entry;
  }

  protected ZNet _znet = null!;
  protected ZDOMan _zdoMan = null!;
  protected ZNetScene _znetScene = null!;
  protected Game _game = null!;
  protected ZoneSystem _zoneSystem = null!;
  protected ZdoWatchController _watchController = null!;

  private void SetupValheimSingletons()
  {
    _znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    SetZNetIsServer(true);
    typeof(ZNet).GetField("m_peers", AnyMember)?.SetValue(_znet, new List<ZNetPeer>());
    ZNetInstanceField?.SetValue(null, _znet);

    _zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(_zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(_zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_destroySendList", AnyMember)?.SetValue(_zdoMan, new List<ZDOID>());
    ZdoManObjectsByIdField?.SetValue(_zdoMan, _stubZdosById);
    ZdoManPortalObjectsField?.SetValue(_zdoMan, _stubPortalObjects);
    ZdoManInstanceField?.SetValue(null, _zdoMan);

    var sceneGo = new GameObject("ZNetScene");
    _znetScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    _unity.Registry.RegisterComponent(sceneGo, _znetScene);
    ZNetSceneInstancesField?.SetValue(_znetScene, _stubSceneInstances);
    ZNetSceneInstanceField?.SetValue(null, _znetScene);
    BasePiecesController.m_convexHullJobHandlerObj = sceneGo;

    _game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
    typeof(Game).GetField("m_portalPrefabs", AnyMember)?.SetValue(_game, new List<GameObject>());
    typeof(Game).GetProperty("PortalPrefabHash", AnyMember)?.SetValue(_game, _stubPortalHashes);
    var portalHashField = typeof(Game).GetField("<PortalPrefabHash>k__BackingField", AnyMember)
                          ?? typeof(Game).GetField("m_portalPrefabHash", AnyMember);
    portalHashField?.SetValue(_game, _stubPortalHashes);
    GameInstanceField?.SetValue(null, _game);

    _zoneSystem = (ZoneSystem)RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem));
    ZoneSystemInstanceField?.SetValue(null, _zoneSystem);

    var watchGo = new GameObject("ZdoWatchController");
    _watchController = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    _unity.Registry.RegisterComponent(watchGo, _watchController);
    ZdoWatchController.Instance = _watchController;

    PlayerLocalField?.SetValue(null, null);
    if (PlayerAllPlayersField?.GetValue(null) is List<Player> players)
    {
      players.Clear();
    }
  }

  protected void SetZNetIsServer(bool isServer)
  {
    if (ZNetIsServerField != null)
      ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : _znet, isServer);
  }

  private void SetupHarmonyPatches()
  {
    // ZDOMan / ZDO / ZNet / ZNetScene / Game / Player boundaries
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZDO), "SetSector"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.ForceSendZDO), new[] { typeof(ZDOID) }), nameof(ZdoMan_ForceSendZdo));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO)), nameof(ZdoMan_DestroyZdo));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.ZDOSectorInvalidated)), nameof(ZdoMan_SectorInvalidated));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.SetDirtyPortals)), nameof(ZdoMan_SetDirtyPortals));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetPortals)), nameof(ZdoMan_GetPortals));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(ZNet_IsDedicated));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ZNet), nameof(ZNet.IsSinglePlayer)), nameof(ZNet_IsSinglePlayer));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.SetReferencePosition)), nameof(ZNet_SetReferencePosition));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy)), nameof(ZNetScene_Destroy));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Game), nameof(Game.PortalPrefabHash)), nameof(Game_PortalPrefabHash));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdo)), nameof(Watch_GetZdo));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID)), nameof(Watch_GetOrCreatePersistentId));
    PatchPrefix(AccessTools.Method(typeof(ValheimExtensions), nameof(ValheimExtensions.IsCurrentGameHealthy)), nameof(ValheimExt_IsHealthy));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.Message)), nameof(Player_Message));
    PatchPrefix(AccessTools.Method(typeof(ZSyncTransform), nameof(ZSyncTransform.SyncNow)), nameof(ZSync_SyncNow));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), nameof(WearNTear.Destroy), Type.EmptyTypes), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), nameof(WearNTear.Destroy), new[] { typeof(HitData), typeof(bool) }), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.GetPieceNameFromPrefab)), nameof(PrefabRegistry_GetPieceName));

    // Physics / Unity native calls
    PatchStrip(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(string), typeof(object) }),
      nameof(MonoBehaviour_StartCoroutineByName));
    PatchStrip(
      AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)),
      nameof(BoxCollider_SetSize));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)),
      nameof(BoxCollider_GetSize));
    PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)),
      nameof(Rigidbody_SetLinearDamping));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)),
      nameof(Rigidbody_GetLinearDamping));
    PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)),
      nameof(Rigidbody_SetAngularDamping));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)),
      nameof(Rigidbody_GetAngularDamping));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)),
      nameof(Rigidbody_GetWorldCenterOfMass));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.SyncTransforms)),
      nameof(Physics_SyncTransforms));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)),
      nameof(Camera_GetMain));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)),
      nameof(Transform_GetLossyScale));
    PatchStrip(
      AccessTools.Method(typeof(Transform), nameof(Transform.IsChildOf), new[] { typeof(Transform) }),
      nameof(Transform_IsChildOf));
    PatchStrip(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.Contains), new[] { typeof(Vector3) }),
      nameof(Bounds_Contains));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      nameof(Collider_GetBounds));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.bounds)),
      nameof(Renderer_GetBounds));

    // ValheimVehicles collaborator boundaries
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GenerateMeshFromConvexOutput)), nameof(HullApi_GenerateMesh));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.PostGenerateConvexMeshes)), nameof(HullApi_PostGenerate));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GetConvexHullBounds), new[] { typeof(bool) }), nameof(HullApi_GetBounds1));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GetConvexHullBounds), new[] { typeof(bool), typeof(Vector3) }), nameof(HullApi_GetBounds2));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GetColliderPointsGlobal)), nameof(HullApi_GetColliderPointsGlobal));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.InitializeConvexMeshGeneratorApi)), nameof(HullApi_Init));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullComponent), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullDataSerializer), nameof(ConvexHullDataSerializer.Serialize)), nameof(Serializer_Serialize));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullDataSerializer), nameof(ConvexHullDataSerializer.Deserialize)), nameof(Serializer_Deserialize));
    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), nameof(MeshClusterController.ScheduleRebuildCombinedMeshes)), nameof(MeshCluster_ScheduleRebuild));
    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), nameof(MeshClusterController.GenerateCombinedMeshes)), nameof(MeshCluster_GenerateCombined));
    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullJobHandler), nameof(ConvexHullJobHandler.ScheduleConvexHullJob)), nameof(JobHandler_Schedule));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), nameof(VehicleLandMovementController.Initialize)), nameof(LandController_Initialize));
    PatchPrefix(AccessTools.Method(typeof(VehicleDeletionRPC), nameof(VehicleDeletionRPC.RequestDestroyEmptyVehicle)), nameof(DeletionRpc_RequestDestroyEmpty));
    PatchPrefix(AccessTools.Method(typeof(VehicleDeletionRPC), nameof(VehicleDeletionRPC.ClaimAndDestroyNetView)), nameof(DeletionRpc_ClaimAndDestroy));
    PatchPrefix(AccessTools.Method(typeof(VehicleFabricationController), nameof(VehicleFabricationController.IsVehicleFabricating)), nameof(Fabrication_IsFabricating));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.CreateHoverFadeText)), nameof(HoverFadeText_Create));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Show)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.ResetHoverTimer)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PieceActivatorHelpers), nameof(PieceActivatorHelpers.FixPieceMeshes)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ShieldGenerator_Patches), nameof(ShieldGenerator_Patches.InitializeShieldWithConvexHull)), nameof(Shield_Init));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.GetWindAngle)), nameof(Movement_GetWindAngle));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.GetForwardVelocity)), nameof(Movement_GetForwardVelocity));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.IsFlying)), nameof(Movement_IsFlying));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateShipDirection)), nameof(Movement_UpdateShipDirection));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateAnchorCapabilities)), nameof(Movement_UpdateAnchorCapabilities));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendSetAnchor)), nameof(Movement_SendSetAnchor));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.RemoveAllShipControls)), nameof(Movement_RemoveAllShipControls));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.TryAddRamAoeToVehicle)), nameof(Movement_TryAddRamAoe));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.OnParentReady)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.OnBoundsRebuild)), nameof(Onboard_OnBoundsRebuild));
    PatchPrefix(AccessTools.Method(typeof(VehicleRamAoe), nameof(VehicleRamAoe.RegisterVehicleColliders)), nameof(Ram_RegisterVehicleColliders));
    PatchPrefix(AccessTools.Method(typeof(VehicleRamAoe), nameof(VehicleRamAoe.UpdateColliderCache)), nameof(Ram_UpdateColliderCache));
    PatchPrefix(AccessTools.Method(typeof(VehicleRamAoe), nameof(VehicleRamAoe.OnBoundsRebuildStart)), nameof(Ram_OnBoundsRebuildStart));
    PatchPrefix(AccessTools.Method(typeof(VehicleConfigSyncComponent), nameof(VehicleConfigSyncComponent.SendSyncBounds)), nameof(ConfigSync_SendSyncBounds));
    PatchPrefix(AccessTools.Method(typeof(VehicleConfigSyncComponent), nameof(VehicleConfigSyncComponent.Request_SyncFloatationMode)), nameof(ConfigSync_RequestSyncFloatation));
    PatchPrefix(AccessTools.Method(typeof(VehicleConfigSyncComponent), nameof(VehicleConfigSyncComponent.Request_SyncBuildMode)), nameof(ConfigSync_RequestSyncBuildMode));
    PatchPrefix(AccessTools.Method(typeof(VehicleConfigSyncComponent), nameof(VehicleConfigSyncComponent.GetWaterFloatationHeightMode)), nameof(ConfigSync_GetFloatationMode));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.HideGhostContainer)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.IsConvexHullInitialized)), nameof(Manager_IsConvexHullInitialized));
    PatchPrefix(AccessTools.Method(typeof(PieceOverlapUtils), nameof(PieceOverlapUtils.TryResolveCoplanarityOnPlacement)), nameof(PieceOverlap_TryResolve));
    PatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), nameof(SwivelComponentBridge.StartActivatePendingSwivelPieces)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.UpdateMaterial)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(BoardingRampComponent), nameof(BoardingRampComponent.ForceRampUpdate)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleAnchorMechanismController), nameof(VehicleAnchorMechanismController.UpdateAnchorState)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleAnchorMechanismController), nameof(VehicleAnchorMechanismController.TryGuardAgainstAnchorSyncIssues)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(SteeringWheelComponent), nameof(SteeringWheelComponent.InitializeControls)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(SteeringWheelComponent), nameof(SteeringWheelComponent.UpdateSteeringHoverMessage), new[] { typeof(AnchorState), typeof(string) }), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.AddCannon)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.RemoveCannon)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.RecalculateCannonGroups)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.AddIgnoredTransforms)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.UpdateSailParent)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.GetSailArea)), nameof(Sail_GetArea));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target is MethodInfo mi && mi.DeclaringType != null && mi.DeclaringType != mi.ReflectedType)
    {
      target = AccessTools.DeclaredMethod(
        mi.DeclaringType,
        mi.Name,
        mi.GetParameters().Select(p => p.ParameterType).ToArray());
      if (target == null) return;
    }
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehiclePiecesControllerCoverageTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehiclePiecesControllerCoverageTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehiclePiecesControllerCoverageTests), nameof(StripOriginalBody)));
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

  // ---- Harmony Stubs ----
  private static bool Animator_StringToHash(string __0, ref int __result)
  {
    __result = __0?.GetHashCode() ?? 0;
    return false;
  }
  private static bool SkipMethod() => false;
  private static bool ZdoMan_ForceSendZdo() { _stubForceSendZdoCalls++; return false; }
  private static bool ZdoMan_DestroyZdo(ZDO __0)
  {
    _stubDestroyZdoCalls++;
    if (__0 != null) _stubZdosById.Remove(__0.m_uid);
    return false;
  }
  private static bool ZdoMan_SectorInvalidated() { _stubZdoSectorInvalidatedCalls++; return false; }
  private static bool ZdoMan_SetDirtyPortals() { _stubSetDirtyPortalsCalls++; return false; }
  private static bool ZdoMan_GetPortals(ref Dictionary<ZoneSystem.SectorIndex, List<ZDO>> __result)
  {
    __result = _stubPortalObjects;
    return false;
  }
  private static bool ZNet_IsDedicated(ref bool __result) { __result = _stubIsDedicated; return false; }
  private static bool ZNet_IsSinglePlayer(ref bool __result) { __result = _stubIsSinglePlayer; return false; }
  private static bool ZNet_SetReferencePosition(Vector3 __0) { _stubLastReferencePos = __0; return false; }
  private static bool ZNetScene_Destroy(GameObject __0)
  {
    _stubZNetSceneDestroyCalls++;
    if (__0 != null) UnityEngine.Object.Destroy(__0);
    return false;
  }
  private static bool Game_PortalPrefabHash(ref List<int> __result) { __result = _stubPortalHashes; return false; }
  private static bool Watch_GetZdo(int __0, ref ZDO? __result) { _stubWatchZdos.TryGetValue(__0, out __result); return false; }
  private static bool Watch_GetOrCreatePersistentId(ZDO? __0, ref int __result)
  {
    __result = ++_stubNextPersistentId;
    if (__0 != null) _stubWatchZdos[__result] = __0;
    return false;
  }
  private static bool ValheimExt_IsHealthy(ref bool __result) { __result = _stubIsGameHealthy; return false; }
  private static bool Player_Message(string __1)
  {
    _stubPlayerMessages.Add(__1);
    return false;
  }
  private static bool PrefabRegistry_GetPieceName(string __0, ref string __result) { __result = __0; return false; }
  private static bool MonoBehaviour_StartCoroutineByName(ref Coroutine? __result) { __result = null; return false; }
  private static bool BoxCollider_SetSize(BoxCollider __instance, Vector3 __0) { _stubBoxColliderSize[__instance] = __0; return false; }
  private static bool BoxCollider_GetSize(BoxCollider __instance, ref Vector3 __result)
  {
    __result = _stubBoxColliderSize.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }
  private static bool Rigidbody_SetLinearDamping(Rigidbody __instance, float __0) { _stubLinearDamping[__instance] = __0; return false; }
  private static bool Rigidbody_GetLinearDamping(Rigidbody __instance, ref float __result)
  {
    __result = _stubLinearDamping.TryGetValue(__instance, out var v) ? v : 0f;
    return false;
  }
  private static bool Rigidbody_SetAngularDamping(Rigidbody __instance, float __0) { _stubAngularDamping[__instance] = __0; return false; }
  private static bool Rigidbody_GetAngularDamping(Rigidbody __instance, ref float __result)
  {
    __result = _stubAngularDamping.TryGetValue(__instance, out var v) ? v : 0f;
    return false;
  }
  private static bool Rigidbody_GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = __instance != null ? __instance.position : Vector3.zero;
    return false;
  }
  private static bool ZSync_SyncNow() { _stubZSyncNowCalls = true; return false; }
  private static bool Physics_IgnoreCollision() { _stubIgnoreCollisionCalls++; return false; }
  private static bool Physics_SyncTransforms() { _stubSyncTransformsCalls++; return false; }
  private static bool Camera_GetMain(ref Camera? __result) { __result = _stubMainCamera; return false; }
  private static bool Transform_GetLossyScale(Transform __instance, ref Vector3 __result)
  {
    __result = __instance != null ? __instance.localScale : Vector3.one;
    return false;
  }
  private static bool Transform_IsChildOf(Transform __instance, Transform __0, ref bool __result)
  {
    if (__instance == null || __0 == null)
    {
      __result = false;
      return false;
    }
    var cur = __instance;
    var guard = 0;
    while (cur != null && guard++ < 64)
    {
      if (cur == __0)
      {
        __result = true;
        return false;
      }
      cur = cur.parent;
    }
    __result = false;
    return false;
  }
  private static bool Bounds_Contains(Bounds __instance, Vector3 __0, ref bool __result)
  {
    var min = __instance.min;
    var max = __instance.max;
    __result = __0.x >= min.x && __0.x <= max.x &&
               __0.y >= min.y && __0.y <= max.y &&
               __0.z >= min.z && __0.z <= max.z;
    return false;
  }
  private static bool Collider_GetBounds(Collider __instance, ref Bounds __result)
  {
    if (_stubColliderBounds.TryGetValue(__instance, out var b))
    {
      __result = b;
      return false;
    }
    var pos = __instance != null && __instance.transform != null ? __instance.transform.position : Vector3.zero;
    __result = new Bounds(pos, Vector3.one * 2f);
    return false;
  }
  private static bool Renderer_GetBounds(Renderer __instance, ref Bounds __result)
  {
    if (_stubRendererBounds.TryGetValue(__instance, out var b))
    {
      __result = b;
      return false;
    }
    var pos = __instance != null && __instance.transform != null ? __instance.transform.position : Vector3.zero;
    __result = new Bounds(pos, Vector3.one * 2f);
    return false;
  }
  private static bool HullApi_GenerateMesh()
  {
    if (_stubThrowGenerateMesh) throw new InvalidDataException("simulated mesh gen failure");
    _stubGenerateMeshCalls++;
    return false;
  }
  private static bool HullApi_PostGenerate() { _stubPostGenerateCalls++; return false; }
  private static bool HullApi_GetBounds1(ref Bounds __result) { __result = _stubHullBounds; return false; }
  private static bool HullApi_GetBounds2(ref Bounds __result) { __result = _stubHullBounds; return false; }
  private static bool HullApi_GetColliderPointsGlobal(ref List<Vector3> __result)
  {
    __result = new List<Vector3>(_stubGlobalPoints);
    return false;
  }
  private static bool HullApi_Init() { ConvexHullAPI.HasInitialized = true; return false; }
  private static bool Serializer_Serialize(ref byte[] __result)
  {
    if (_stubThrowSerializeHull) throw new InvalidDataException("simulated serialize error");
    __result = _stubSerializedHullBytes;
    return false;
  }
  private static bool Serializer_Deserialize(ref List<ConvexHullDataSerializer.ColliderData> __result)
  {
    if (_stubThrowDeserializeHull) throw new InvalidDataException("simulated deserialize error");
    __result = new List<ConvexHullDataSerializer.ColliderData>(_stubDeserializedHullData);
    return false;
  }
  private static bool MeshCluster_ScheduleRebuild() { _stubScheduleRebuildCombinedCalls++; return false; }
  private static bool MeshCluster_GenerateCombined()
  {
    if (_stubThrowCombinedMeshes) throw new InvalidOperationException("simulated combined mesh failure");
    _stubGenerateCombinedMeshesCalls++;
    return false;
  }
  private static bool JobHandler_Schedule(Action __2) { __2?.Invoke(); return false; }
  private static bool LandController_Initialize()
  {
    if (_stubThrowLandInit) throw new InvalidOperationException("simulated land init failure");
    _stubLandInitCalls++;
    return false;
  }
  private static bool DeletionRpc_RequestDestroyEmpty(ref bool __result)
  {
    _stubRequestDestroyEmptyVehicleCalls++;
    __result = _stubCanDeleteEmptyVehicleResult;
    return false;
  }
  private static bool DeletionRpc_ClaimAndDestroy() { _stubClaimAndDestroyNetViewCalls++; return false; }
  private static bool Fabrication_IsFabricating(ref bool __result) { __result = _stubIsVehicleFabricating; return false; }
  private static bool HoverFadeText_Create(Transform __0, ref HoverFadeText __result)
  {
    var go = new GameObject("HoverFadeText");
    go.transform.SetParent(__0, false);
    var comp = (HoverFadeText)RuntimeHelpers.GetUninitializedObject(typeof(HoverFadeText));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, comp);
    __result = comp;
    return false;
  }
  private static bool Shield_Init() { _stubShieldInitCalls++; return false; }
  private static bool Movement_GetWindAngle(ref float __result) { __result = _stubWindAngle; return false; }
  private static bool Movement_GetForwardVelocity(ref float __result) { __result = _stubForwardVelocity; return false; }
  private static bool Movement_IsFlying(ref bool __result) { __result = _stubIsFlying; return false; }
  private static bool Movement_UpdateShipDirection() { _stubUpdateShipDirectionCalls++; return false; }
  private static bool Movement_UpdateAnchorCapabilities() { _stubUpdateAnchorCapabilitiesCalls++; return false; }
  private static bool Movement_SendSetAnchor() { _stubSendSetAnchorCalls++; return false; }
  private static bool Movement_RemoveAllShipControls() { _stubRemoveAllShipControlsCalls++; return false; }
  private static bool Movement_TryAddRamAoe() { _stubTryAddRamAoeCalls++; return false; }
  private static bool Onboard_OnBoundsRebuild() { _stubOnBoundsRebuildCalls++; return false; }
  private static bool Ram_RegisterVehicleColliders() { _stubRegisterRamCollidersCalls++; return false; }
  private static bool Ram_UpdateColliderCache() { _stubUpdateRamCacheCalls++; return false; }
  private static bool Ram_OnBoundsRebuildStart() { _stubOnBoundsRebuildStartCalls++; return false; }
  private static bool ConfigSync_SendSyncBounds() { _stubSendSyncBoundsCalls++; return false; }
  private static bool ConfigSync_RequestSyncFloatation() { _stubRequestSyncFloatationCalls++; return false; }
  private static bool ConfigSync_RequestSyncBuildMode() { _stubRequestSyncBuildModeCalls++; return false; }
  private static bool ConfigSync_GetFloatationMode(ref VehicleFloatationMode __result) { __result = _stubFloatationMode; return false; }
  private static bool Manager_IsConvexHullInitialized(ref bool __result) { __result = _stubIsConvexHullInitialized; return false; }
  private static bool PieceOverlap_TryResolve(
    GameObject __0,
    Func<GameObject, GameObject> __1,
    Action<GameObject, Vector3> __5,
    ref bool __result)
  {
    if (!_stubCanPieceOverlapResolve)
    {
      __result = false;
      return false;
    }
    var resolved = __1(__0);
    __5(resolved, resolved.transform.position + Vector3.up * 0.1f);
    __result = true;
    return false;
  }
  private static bool Sail_GetArea(ref float __result) { __result = 12.5f; return false; }

  // ---- Shared Test Rig Builders ----

  protected static void SetField(object target, string fieldName, object? value)
  {
    var type = target.GetType();
    while (type != null)
    {
      var fi = type.GetField(fieldName, AnyMember);
      if (fi != null)
      {
        fi.SetValue(target, value);
        return;
      }
      type = type.BaseType;
    }
    Assert.Fail($"Field '{fieldName}' not found on {target.GetType().Name}");
  }

  protected static void SetPropOrField(object target, string name, object? value)
  {
    var type = target.GetType();
    while (type != null)
    {
      var pi = type.GetProperty(name, AnyMember);
      if (pi != null && pi.CanWrite)
      {
        pi.SetValue(target, value);
        return;
      }
      var fi = type.GetField($"<{name}>k__BackingField", AnyMember) ?? type.GetField(name, AnyMember);
      if (fi != null)
      {
        fi.SetValue(target, value);
        return;
      }
      type = type.BaseType;
    }
    Assert.Fail($"Property or field '{name}' not found on {target.GetType().Name}");
  }

  protected ZDO CreateZdo(ZDOID uid, Vector3 position = default, long owner = 100L, int prefabHash = 0, bool persistent = true, bool registerInZdoMan = true)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    SetField(zdo, "m_prefab", prefabHash);
    ZdoPositionField?.SetValue(zdo, position);
    ZdoRotationField?.SetValue(zdo, Vector3.zero);
    zdo.Persistent = persistent;
    if (owner != 0L)
    {
      zdo.SetOwner(owner);
    }
    if (registerInZdoMan && uid != ZDOID.None)
    {
      _stubZdosById[uid] = zdo;
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  protected ZNetView AttachZNetView(GameObject go, ZDO? zdo, bool persistent = true, bool registerInScene = true)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    SetField(nv, "m_zdo", zdo);
    nv.m_persistent = persistent;
    _unity.Registry.RegisterComponent(go, nv);
    if (registerInScene && zdo != null && zdo.m_uid != ZDOID.None)
    {
      _stubSceneInstances[zdo] = nv;
    }
    return nv;
  }

  protected sealed class VehicleTestRig
  {
    public GameObject RootGo = null!;
    public GameObject PiecesGo = null!;
    public VehicleManager Manager = null!;
    public VehiclePiecesController Pieces = null!;
    public VehicleMovementController Movement = null!;
    public VehicleConfigSyncComponent ConfigSync = null!;
    public VehicleOnboardController Onboard = null!;
    public ZNetView NetView = null!;
    public ZDO Zdo = null!;
    public Rigidbody SyncBody = null!;
    public Rigidbody LocalBody = null!;
    public BoxCollider FloatCollider = null!;
    public BoxCollider OnboardCollider = null!;
    public ConvexHullComponent ConvexHull = null!;
    public int PersistentId;
  }

  protected VehicleTestRig CreateVehicleRig(int persistentId = 500, long ownerId = 100L, bool runAwake = true, bool isLand = false, bool isRail = false)
  {
    var rootGo = new GameObject("ValheimVehicles_Ship");
    var syncBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(rootGo, syncBody);
    syncBody.position = Vector3.zero;
    syncBody.rotation = Quaternion.identity;

    var piecesGo = new GameObject(PrefabNames.VehiclePiecesContainer);
    piecesGo.transform.SetParent(rootGo.transform, false);
    var localBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(piecesGo, localBody);

    var collidersGo = new GameObject("colliders");
    collidersGo.transform.SetParent(piecesGo.transform, false);

    var floatColGo = new GameObject(PrefabNames.WaterVehicleFloatCollider);
    floatColGo.transform.SetParent(collidersGo.transform, false);
    var floatCol = floatColGo.AddComponent<BoxCollider>();

    var onboardColGo = new GameObject(PrefabNames.WaterVehicleOnboardCollider);
    onboardColGo.transform.SetParent(collidersGo.transform, false);
    var onboardCol = onboardColGo.AddComponent<BoxCollider>();

    var zdo = CreateZdo(new ZDOID(ownerId == 0 ? 1L : ownerId, (uint)persistentId), Vector3.zero, ownerId);
    var nv = AttachZNetView(rootGo, zdo);
    SetField(nv, "m_body", syncBody);
    _stubWatchZdos[persistentId] = zdo;

    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    manager.m_nview = nv;
    manager.m_zdo = zdo;
    SetField(manager, "_persistentZdoId", persistentId);
    SetPropOrField(manager, "IsInitialized", true);
    SetPropOrField(manager, "IsDestroying", false);
    manager.isCreative = false;
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(manager, isLand);
    typeof(VehicleManager).GetField("m_isRailVehicle", AnyMember)?.SetValue(manager, isRail);
    manager.BuildMode = VehicleBuildMode.Expandable;

    var movement = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(rootGo, movement);
    movement.m_body = syncBody;
    movement.Manager = manager;

    var configSync = (VehicleConfigSyncComponent)RuntimeHelpers.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    _unity.Registry.RegisterComponent(rootGo, configSync);
    var customCfg = (VehicleCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(VehicleCustomConfig));
    customCfg.CustomFloatationHeight = _stubCustomFloatationHeight;
    SetField(configSync, "_customConfig", customCfg);
    SetField(configSync, "_prefabSyncRoutine", RuntimeHelpers.GetUninitializedObject(typeof(Coroutine)));

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(rootGo, onboard);
    onboard.m_localPlayers = new HashSet<Player>();

    VehiclePiecesController pieces;
    if (runAwake)
    {
      pieces = piecesGo.AddComponent<VehiclePiecesController>();
    }
    else
    {
      piecesGo.SetActive(false);
      pieces = piecesGo.AddComponent<VehiclePiecesController>();
      piecesGo.SetActive(true);
    }

    pieces.Manager = manager;
    pieces.MovementController = movement;
    pieces.VehicleConfigSync = configSync;
    pieces.OnboardController = onboard;
    pieces.m_nview = nv;
    pieces.m_zdo = zdo;
    pieces.m_syncRigidbody = syncBody;
    pieces.m_localRigidbody = localBody;
    pieces.FloatCollider = floatCol;
    pieces.OnboardCollider = onboardCol;

    if (pieces.convexHullComponent == null)
    {
      var hull = (ConvexHullComponent)RuntimeHelpers.GetUninitializedObject(typeof(ConvexHullComponent));
      _unity.Registry.RegisterComponent(piecesGo, hull);
      hull.convexHullMeshColliders = new List<MeshCollider>();
      pieces.convexHullComponent = hull;
      pieces.m_convexHullAPI = hull;
    }

    manager.PiecesController = pieces;
    manager.MovementController = movement;
    manager.VehicleConfigSync = configSync;
    manager.OnboardController = onboard;
    VehicleManager.VehicleInstances[persistentId] = manager;

    return new VehicleTestRig
    {
      RootGo = rootGo,
      PiecesGo = piecesGo,
      Manager = manager,
      Pieces = pieces,
      Movement = movement,
      ConfigSync = configSync,
      Onboard = onboard,
      NetView = nv,
      Zdo = zdo,
      SyncBody = syncBody,
      LocalBody = localBody,
      FloatCollider = floatCol,
      OnboardCollider = onboardCol,
      ConvexHull = pieces.convexHullComponent,
      PersistentId = persistentId
    };
  }

  protected static T AttachUninitialized<T>(GameObject go) where T : Component
  {
    var comp = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, comp);
    return comp;
  }

  protected static object? InvokePrivate(object target, string methodName, params object?[] args)
  {
    var mi = target.GetType().GetMethod(methodName, AnyMember);
    Assert.That(mi, Is.Not.Null, $"Method '{methodName}' not found on {target.GetType().Name}");
    return mi!.Invoke(target, args);
  }

  protected static object? InvokeStaticPrivate(string methodName, params object?[] args)
  {
    var mi = typeof(VehiclePiecesController).GetMethod(methodName, AnyMember);
    Assert.That(mi, Is.Not.Null, $"Static method '{methodName}' not found");
    return mi!.Invoke(null, args);
  }

  protected static void DrainCoroutine(IEnumerator routine, int maxSteps = 50)
  {
    var stack = new Stack<IEnumerator>();
    stack.Push(routine);
    var steps = 0;
    while (steps < maxSteps && stack.Count > 0)
    {
      var current = stack.Peek();
      if (current.MoveNext())
      {
        steps++;
        if (current.Current is IEnumerator nested)
        {
          stack.Push(nested);
        }
      }
      else
      {
        stack.Pop();
      }
    }
  }
}
