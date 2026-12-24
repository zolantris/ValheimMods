#region

  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Diagnostics.CodeAnalysis;
  using System.IO;
  using System.Linq;
  using System.Text.RegularExpressions;
  using HarmonyLib;
  using Jotunn;
  using UnityEngine;
  using UnityEngine.Serialization;
  using ValheimVehicles.Components;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.Compat;
  using ValheimVehicles.Constants;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Integrations;
  using ValheimVehicles.Interfaces;
  using ValheimVehicles.Patches;
  using ValheimVehicles.Prefabs;
  using ValheimVehicles.Prefabs.Registry;
  using ValheimVehicles.Propulsion.Rudder;
  using ValheimVehicles.RPC;
  using ValheimVehicles.Services;
  using ValheimVehicles.Shared.Constants;
  using ValheimVehicles.SharedScripts;
  using ValheimVehicles.SharedScripts.Enums;
  using ValheimVehicles.SharedScripts.Helpers;
  using ValheimVehicles.SharedScripts.RailSystem;
  using ValheimVehicles.Serialization;
  using ValheimVehicles.Structs;
  using ValheimVehicles.ValheimVehicles.Components;
  using ValheimVehicles.Controllers;
  using ValheimVehicles.ValheimVehicles.Patches;
  using ValheimVehicles.ValheimVehicles.Structs;
  using ZdoWatcher;
  using ZdoWatcher.ZdoWatcher.Utils;
  using Zolantris.Shared;
  using static ValheimVehicles.Propulsion.Sail.SailAreaForce;
  using Component = UnityEngine.Component;
  using Logger = Jotunn.Logger;

#endregion

  namespace ValheimVehicles.Controllers;

  /// <summary>controller used for all vehicles</summary>
  /// <description> This is a controller used for all vehicles, Currently it must be initialized within a vehicle view IE VehicleShip or upcoming VehicleWheeled, and VehicleFlying instances.</description>
  public sealed class VehiclePiecesController : BasePiecesController, IMonoUpdater, IVehicleSharedProperties, IPieceActivatorHost, IPieceController, IRaycastPieceActivator
  {

    // pushes the collider down a bit to have the boat spawn above water.
    private const float HullFloatationColliderAlignmentOffset = -1.5f;
    private const float originalFloatColliderSize = 0.5f;
    /*
     * Get all the instances statically
     */
    public static Dictionary<int, VehiclePiecesController>
      ActiveInstances = new();

    /// <summary>
    /// pieceDictionary with a key (vehicleId) and value as a list of netviews 
    /// </summary>
    public static Dictionary<int, List<ZNetView>> m_pendingPieces = new();
    public static Dictionary<int, List<ActivationPieceData>> m_pendingTempPieces = new();

    /// <summary>
    /// ZDO to PersistentId cache to avoid having to call GetPersistentId() on netviews which is a heavy call. This also allows use to retain zdos in ZNetScene by referencing this.
    /// </summary>
    public static Dictionary<ZDO, int> VehicleParentIdCache = new();
    public static readonly Dictionary<Collider, int> m_prefabPieceColliderToIdMap = new();


    public static Dictionary<int, HashSet<ZDOID>> m_allPieces = new();

    /// <summary>
    /// These are materials or players that will not be persisted via ZDOs but are "on" the ship and will be added as a child of the ship
    /// </summary>
    public static Dictionary<int, List<ZDOID>>
      m_dynamicObjects = new();

    // public static Dictionary<ZDOID, ZNetView> temporaryMaterials = new();

    public static List<IMonoUpdater> MonoUpdaterInstances = [];
    private static readonly RailJitterRecorderCore VehicleJitterRecorder = new(1200);
    private static RailJitterDetection _latestVehicleJitterDetection;
    private static int _recordingVehiclePersistentId;
    private static string _ComponentName => PrefabNames.VehiclePiecesContainer;
    public string ComponentName => _ComponentName;

    private static bool _allowPendingPiecesToActivate = true;

    private static readonly string[] IgnoredPrefabNames =
    [
      PrefabNames.CustomWaterMask,
      PrefabNames.CustomWaterMaskCube2x2,
      PrefabNames.CustomWaterMaskCube4x4,
      PrefabNames.CustomWaterMaskCreator
    ];

    private static readonly Regex IgnoredAveragePointRegexp = new(
      $"^({string.Join("|", IgnoredPrefabNames.Select(Regex.Escape))})",
      RegexOptions.Compiled);

    public static bool UseManualSync = true;
    private static bool itemsRemovedDuringWait;


    public static bool HasSetupMeshClusterController;

    // for adding additional multiplier within lower ranges so angle gets to expected value quicker.
    public static float rotationLeanMultiplier = 1.5f;

    public static bool CanUseActualPiecePosition = RenderingConfig.UNSTABLE_VehiclePositionSync_AllowVehiclePiecesToUseWorldPosition?.Value ?? false;
    public static bool CanBedsUseActualWorldPosition = RenderingConfig.VehiclePositionSync_AllowBedsToSyncToWorldPosition?.Value ?? true;

    public static float floatColliderSizeMultiplier = 1.5f;
    public static float minColliderSize = 1f;

    public bool HasRunCleanup;

    // public ZNetView? LowestPiece = null;

    // public Vector3? GetLowestPiecePoint()
    // {
    //   if (!isActiveAndEnabled) return null;
    //   return transform.position;
    //   // if (LowestPiece == null) return null;
    //   // if (!LowestPiece.isActiveAndEnabled) return null;
    // }
    //
    // /// <summary>
    // /// May need to make this nullable and just exit.
    // /// </summary>
    // public Vector3 LowestPiecePoint =>
    //   LowestPiece?.transform?.position ?? transform?.position ?? Vector3.zero;

    /// <summary>
    /// Persists the collider after it has been set to prevent auto-ballast feature from losing the origin point.
    /// todo might be optional.
    /// </summary>
    public Vector3 BlockingColliderDefaultPosition = Vector3.zero;

    public Vector3 FloatColliderDefaultPosition = Vector3.zero;


    public bool useWorldColliderPosition;

    // abstraction from convexHullAPI overridess it.
    public ConvexHullComponent convexHullComponent = null!;

    public List<ZNetView> m_pieces = [];
    public List<ZNetView> m_tempPieces = [];

    public float ShipMass;

    /*
     * sail calcs
     */
    public int numberOfTier1Sails;
    public int numberOfTier2Sails;
    public int numberOfTier3Sails;
    public int numberOfTier4Sails;
    public float customSailsArea;

    public float cachedTotalSailArea;
    public float cachedSailForce;

    public bool m_statsOverride;

    public GameObject vehicleCenter;

    public HoverFadeText m_hoverFadeText;

    public VehiclePhysicsMode localVehiclePhysicsMode =
      VehiclePhysicsMode.ForceSyncedRigidbody;

    public float sailLeanAngle;
    public float sailDirectionDamping = 0.05f;

    public bool _isInvalid = true;

    public List<Collider> tempVehicleColliders = new();
    public List<Collider> tempPieceColliders = new();

    private readonly List<ZNetView> _newPendingPiecesQueue = [];

    /// <summary>
    /// ZDOID of the fire component per netview. Since these are nested it's much heavier to find it.
    /// </summary>
    /// Premise: 1 Unique EffectArea per NetView. (this could be wrong in future updates)
    public readonly Dictionary<ZDOID, EffectArea>
      m_vehicleBurningEffectAreas = new();

    public readonly List<SwivelComponentBridge>
      m_swivelComponentBridgePieces = new();


    private Coroutine? _bedUpdateCoroutine;

    private GameObject _movingPiecesContainerObj;
    private Transform? _movingPiecesContainerTransform;
    private Bounds _pendingHullBounds;


    private Coroutine? _pendingPiecesCoroutine;
    private bool _pendingPiecesDirty;

    // only one recentering operation may be in-flight at a time
    private Coroutine? _recenterCoroutineInstance;

    // private Bounds BaseControllerHullBounds;
    private Bounds _pendingVehicleBounds;

    private VehiclePieceActivator _pieceActivator;

    private Transform? _piecesContainerTransform;
    private static CoroutineHandle? _serverUpdatePiecesCoroutine;
    private static CoroutineHandle? _serverUpdatePortalsCoroutine;
    private static readonly List<ZDO> _portalSyncBuffer = new();
    private static readonly HashSet<int> _dirtyPieceManifestVehicleIds = new();
    private static readonly List<int> _dirtyPieceManifestFlushBuffer = new();
    private const float ServerPortalSyncIntervalSeconds = 0.5f;
    private static CoroutineHandle? _pendingPieceResyncCoroutine;
    private const float PendingPieceResyncIntervalSeconds = 2f;

    // only one is allowed
    internal SteeringWheelComponent? _steeringWheelPiece;

    // only one is allowed
    internal RopeAnchorComponent? m_dockAnchor;

    private Bounds BaseControllerHullBounds;

    internal Bounds BaseControllerPieceBounds;
    private Transform floatColliderTransform;

    public ConvexHullBoundaryConstraint HullBoundaryConstraint = new();

    internal Stopwatch InitializationTimer = new();

    private bool IsPhysicsForceSynced =
      PropulsionConfig.DefaultPhysicsMode.Value ==
      VehiclePhysicsMode.ForceSyncedRigidbody;


    private AnchorState lastAnchorState = AnchorState.Idle;

    internal List<VehicleAnchorMechanismController> m_anchorMechanismComponents =
      [];
    internal List<ZNetView> m_anchorPieces = [];


    // todo make a patch to fix coordinates on death to send player to the correct zdo location.
    // bed component
    internal List<Bed> m_bedPieces = [];

    internal List<BoardingRampComponent> m_boardingRamps = [];

    internal List<ZNetView> m_hullPieces = [];

    internal List<RopeLadderComponent> m_ladders = [];
    internal Vector3 m_localShipBack = Vector3.back;
    internal Vector3 m_localShipForward = Vector3.forward;

    internal Vector3 m_localShipLeft = Vector3.left;
    internal Vector3 m_localShipRight = Vector3.right;

    internal List<MastComponent> m_mastPieces = [];

    internal List<ZNetView> m_portals = [];
    internal List<ZNetView> m_ramPieces = [];
    internal List<ShieldGenerator> m_shieldGenerators = [];


    // ship rudders
    internal List<RudderComponent> m_rudderPieces = [];

    internal List<SailComponent> m_sailPieces = [];

/* end sail calcs  */
    private Vector2s m_sector;
    private Vector2s m_serverSector;

    private Transform onboardColliderTransform;
    internal Stopwatch PendingPiecesTimer = new();

    private Transform piecesCollidersTransform;

    public int m_lastConvexHullDataVersionHash = 0;

    public InitializationState BaseVehicleInitState
    {
      get;
      private set;
    } = InitializationState.Pending;

    public bool IsActivationComplete =>
      PendingPiecesState is not PendingPieceStateEnum.Failure
        and not PendingPieceStateEnum.Running;

    public static bool DEBUGAllowActivatePendingPieces
    {
      get => _allowPendingPiecesToActivate;
      set
      {
        if (value) ActivateAllPendingPieces();

        _allowPendingPiecesToActivate = value;
      }
    }

    public static bool TryInitPieceFromNetView(ZNetView netView)
    {
      if (netView == null) return false;

      // Fetch fresh ZDO reference from netView
      var zdo = netView.GetZDO();
      if (zdo == null || !zdo.IsValid()) return false;

      // Check MBParentId on the piece
      var parentVehicleId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
      if (parentVehicleId == 0) return false;

      // Find live vehicle manager matching parentVehicleId
      var vehicleManager = VehicleManager.GetVehicle(parentVehicleId);
      if (vehicleManager != null && vehicleManager.PiecesController != null)
      {
        vehicleManager.PiecesController.ActivatePiece(netView);
        return true;
      }

      return false;
    }

    /// <summary>
    /// For usage in debugging
    /// </summary>
    /// <returns></returns>
    public PendingPieceStateEnum PendingPiecesState
    {
      get;
      private set;
    } = PendingPieceStateEnum.Idle;

    public static bool hasDebug => VehicleGuiMenuConfig.HasDebugPieces.Value;

    public float TotalMass => ShipMass;

    public int PersistentZdoId => Manager?.PersistentZdoId ?? 0;

    public BoxCollider? FloatCollider { get; set; }

    public BoxCollider? OnboardCollider { get; set; }

    private bool IsNotFlying =>
      !MovementController?.IsFlying() ?? false ||
      PropulsionConfig.AllowFlight.Value == false;

    public bool CanActivatePendingPieces => _pendingPiecesCoroutine == null;

    public TargetController targetController;

    public override void Awake()
    {
      SetupMeshClusterController();
      if (ZNetView.m_forceDisableInit) return;

      _initializedAtTime = Time.time;

      // must be called before base.awake()
      SetupJobHandlerOnZNetScene();

      base.Awake();

      AddTargetController();

      if (vehicleCenter == null)
      {
        CreatePieceCenter();
      }

      m_hoverFadeText = HoverFadeText.CreateHoverFadeText(transform);

      if (piecesCollidersTransform == null)
        piecesCollidersTransform = transform.Find("colliders");

      // todo might not need float collider soon too.
      if (floatColliderTransform == null)
        floatColliderTransform =
          piecesCollidersTransform.Find(PrefabNames.WaterVehicleFloatCollider);

      if (onboardColliderTransform == null)
        onboardColliderTransform =
          piecesCollidersTransform.Find(PrefabNames.WaterVehicleOnboardCollider);


      IgnoreAllVehicleColliders();

      if (FloatCollider == null)
        FloatCollider = floatColliderTransform.GetComponent<BoxCollider>();

      if (OnboardCollider == null)
        OnboardCollider = onboardColliderTransform.GetComponent<BoxCollider>();

      // mBaseControllerCollisionManager.AddObjectToVehicle(FloatCollider.gameObject);
      // mBaseControllerCollisionManager.AddObjectToVehicle(OnboardCollider.gameObject);
      InitConvexHullGenerator();
      _piecesContainerTransform = GetPiecesContainer();
      _movingPiecesContainerTransform = CreateMovingPiecesContainer();
      m_localRigidbody = _piecesContainerTransform.GetComponent<Rigidbody>();
      InitializationTimer.Start();

      // Look for any existing data for the vehicle.
      UpdateChunkBoundsData(false);

      HasClusterMeshesEnabled = RenderingConfig.EnableVehicleClusterMeshRendering.Value;
      MinClusterThreshold = RenderingConfig.ClusterRenderingPieceThreshold.Value;
    }

    public void AddTargetController()
    {
      targetController = gameObject.AddComponent<TargetController>();
      targetController.targetingMode = TargetController.TargetingMode.DefendPlayer;
      targetController.autoFire = true;
    }

    public static float VehicleActiveAreaSyncRadius = 250f;

    public int GetHullRevision()
    {
      if (m_zdo == null) return 0;
      var val = m_zdo.GetInt(VehicleZdoVars.VehicleConvexHullDataVersionHash, 0);
      if (val == int.MaxValue)
      {
        return 0;
      }

      return val;
    }

    /// <summary>
    /// Saves a single convex hull collider ZDO data.
    ///
    /// This does not handle changing modes from build to moving
    /// 
    /// </summary>
    /// 
    public void SaveConvexHullColliderZdoData()
    {
      if (VehicleConfigSync == null) return;
      if (m_zdo == null || !m_zdo.IsValid())
        return;

      if (!m_zdo.IsOwner())
        m_zdo.TryClaimOwnership();

      if (!m_zdo.IsOwner())
      {
        LoggerProvider.LogDebug(
          "Unable to claim ZDO ownership while saving convex hull data.");
        return;
      }

      try
      {
        var payload = ConvexHullDataSerializer.Serialize(
          transform, // use pieces transform not movementcontroller transform
          convexHullComponent.convexHullMeshColliders);

        var hullRevision = GetHullRevision();
        hullRevision += 1;

        m_zdo.Set(VehicleZdoVars.VehicleConvexHullData, payload);
        m_zdo.Set(VehicleZdoVars.VehicleConvexHullDataVersionHash, hullRevision);

        m_lastConvexHullDataVersionHash = hullRevision;
        Manager.vehicleConvexHullDataVersionHash = hullRevision;

        LoggerProvider.LogDebug(
          $"Saved convex hull geometry: {payload.Length} bytes.");

        VehicleConfigSync.SendSyncBounds(hullRevision, payload);
      }
      catch (InvalidDataException ex)
      {
        LoggerProvider.LogError(
          $"Failed to serialize vehicle convex hull geometry: {ex.Message}");
      }
    }

    /// <summary>
    /// This should not update hashes as this is a direct rebuild from a RPC event. 
    /// </summary>
    public void RebuildHullFromData(int hashId, List<ConvexHullDataSerializer.ColliderData> data)
    {
      // no need to rebuild if the hashId is the same.
      if (hashId == m_lastConvexHullDataVersionHash)
      {
        return;
      }

      try
      {
        RebuildBoundsFromData(data, true);
        m_lastConvexHullDataVersionHash = hashId;
      }
      catch (InvalidDataException ex)
      {
        LoggerProvider.LogError(
          $"Failed to restore convex hull geometry: {ex.Message}");
      }
    }

    public byte[]? GetHullData()
    {
      if (m_zdo == null || !m_zdo.IsValid()) return null;
      var payload = m_zdo.GetByteArray(
        VehicleZdoVars.VehicleConvexHullData);

      return payload;
    }

    /// <summary>
    /// Reads the vehicle zdo convexhull data. Updates the hash if it succeeds otherwise does nothing.
    /// </summary>
    ///
    /// This intentionally does not handle post convexhull generation. Methods must still call OnConvexHullGenerated to update other critical colliders and transforms.
    /// 
    public void TryRebuildHullFromZdoData()
    {
      if (m_zdo == null || !m_zdo.IsValid())
        return;

      var vehicleConvexHashId = m_zdo.GetInt(
        VehicleZdoVars.VehicleConvexHullDataVersionHash);

      // same hash bail
      if (m_lastConvexHullDataVersionHash == vehicleConvexHashId) return;


      var payload = GetHullData();

      if (payload == null || payload.Length == 0)
        return;

      try
      {
        var hulls = ConvexHullDataSerializer.Deserialize(payload);

        RebuildBoundsFromData(hulls, true);

        Manager.vehicleConvexHullDataVersionHash = vehicleConvexHashId;
        m_lastConvexHullDataVersionHash = vehicleConvexHashId;
      }
      catch (InvalidDataException ex)
      {
        LoggerProvider.LogError(
          $"Failed to restore convex hull geometry: {ex.Message}");
      }
    }

    /// <summary>
    /// To be run when TryRebuildHullFromZdoData() completes
    /// </summary>
    public void OnConvexHullColliderZdoDataChange()
    {
      m_convexHullAPI.PostGenerateConvexMeshes();
      BaseControllerPieceBounds = convexHullComponent.GetConvexHullBounds(true);

      // todo confirm if IgnoreAllVehicleColliders() does this.
      // IgnoreAllCollisionsFromConvexColliders();

      // this might still be required
      // todo confirm if IgnoreAllCollisionsFromConvexColliders handles this.
      IgnoreAllVehicleColliders();


      OnBoundsChangeUpdateShipColliders();
    }

    public void InitLandVehicleController()
    {
      try
      {
        if (LandMovementController != null)
        {
          LandMovementController.Initialize(BaseControllerPieceBounds);
        }
      }
      catch (Exception e)
      {
        LoggerProvider.LogError($"{e}");
      }

      if (Manager != null && Manager.IsRailVehicle)
      {
        var chassis = Manager.GetComponent<Integrations.RailSystem.RailVehicleChassisController>();
        if (chassis != null)
        {
          chassis.RebuildChassis(GetPieceCount() > 0 ? BaseControllerPieceBounds : null);
        }
      }
    }

    /// <summary>
    /// This is a full sync of all vehicles on a map. It is used for both servers and client commands to ensure vehicles sync across all peers.
    /// </summary>
    ///
    /// This does not update vehicle position. This should be handled by the owner of the vehicle.
    /// 
    private static float _nextAutoPortalDedupeTime = 0f;

    public static IEnumerator Server_SyncAllVehiclePiecesToVehiclePosition()
    {
      if (Time.realtimeSinceStartup >= _nextAutoPortalDedupeTime)
      {
        _nextAutoPortalDedupeTime = Time.realtimeSinceStartup + 30f;
        // Only clean stale/duplicate map references automatically; never auto-destroy
        // live portal ZDOs by position during background ticks.
        DeduplicatePortalObjectsInZdoMan();
      }

      FlushDirtyPieceManifests();

      var stopWatchRuntime = Stopwatch.StartNew();
      var totalTime = Stopwatch.StartNew();

      // Snapshot persistent ids + ZDOIDs: the registry can change while this coroutine yields, and ZDOs can be
      // destroyed/recycled. Only ZDOIDs are held across yields; ZDO objects are re-resolved after every yield.
      var snapshot = new List<KeyValuePair<int, ZDOID[]>>(m_allPieces.Count);
      foreach (var kvp in m_allPieces)
      {
        var ids = new ZDOID[kvp.Value.Count];
        kvp.Value.CopyTo(ids);
        snapshot.Add(new KeyValuePair<int, ZDOID[]>(kvp.Key, ids));
      }

      foreach (var entry in snapshot)
      {
        // ensure we never run for too long in one frame to avoid holding FPS. This can happen if there are a lot of pieces to update and the position updates are heavy.
        if (stopWatchRuntime.ElapsedMilliseconds > 10)
        {
          yield return null;
          stopWatchRuntime.Restart();
        }

        if (!ZdoWatchController.Instance)
        {
          LoggerProvider.LogError("ZdoWatchController instance not found, cannot sync vehicle pieces to position");
          yield break;
        }

        yield return SyncAllPrefabsToVehiclePosition_Routine(entry.Key, entry.Value, stopWatchRuntime);
        yield return null;
      }

      totalTime.Stop();
      LoggerProvider.LogDebugDebounced($"<sync_all_pieces_runtime> Total runtime for syncing all pieces: {totalTime.ElapsedMilliseconds}ms");

      var sweepDelay = ServerPieceSyncHelper.GetSweepDelaySeconds(totalTime.ElapsedMilliseconds, VehicleGlobalConfig.ServerRaftUpdateZoneInterval.Value);
      if (sweepDelay > 0f)
      {
        yield return new WaitForSeconds(sweepDelay);
      }

      yield return null;
    }

    /// <summary>
    /// Syncs active znetviews for all vehicles. Meant to be run on a LAN server or dedicated server.
    /// </summary>
    /// TODO when run on dedicated server the ZNetView component might not be valid unless it's in the zone the server resides (0,0)
    /// - Need to determine if this is still needed for dedicated
    /// 
    /// <param name="vehicleNetView"></param>
    /// <param name="vehiclePersistentId"></param>
    /// <param name="zdoPieces"></param>
    /// <param name="stopWatchRuntime"></param>
    /// <returns></returns>
    public static IEnumerator SyncAllPrefabsToVehiclePosition_Routine(int vehiclePersistentId, ZDOID[] zdoPieceIds, Stopwatch stopWatchRuntime)
    {
      if (ZDOMan.instance == null) yield break;
      List<ZDOID>? foreignZdoIds = null;
      var needsPosition = true;
      var vehiclePosition = Vector3.zero;
      var vehicleRotation = Quaternion.identity;
      var isVehicleOwnedByServer = false;
      var isRailVehicle = false;
      foreach (var zdoId in zdoPieceIds)
      {
        // ensure we never run for too long in one frame to avoid holding FPS. This can happen if there are a lot of pieces to update and the position updates are heavy.
        if (stopWatchRuntime.ElapsedMilliseconds > 10)
        {
          yield return null;
          stopWatchRuntime.Restart();
          needsPosition = true;
        }

        if (ZDOMan.instance == null) yield break;

        // Re-resolve the vehicle by persistent id after every yield (never cache the ZDO object).
        // Do not gate on nearby players: pieces must follow the vehicle even when the area is unloaded.
        if (needsPosition)
        {
          if (!ZdoWatchController.Instance) yield break;
          var vehicleZdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
          if (vehicleZdo == null || !vehicleZdo.IsValid()) yield break;
          isRailVehicle = VehicleDeletionCore.IsRailVehiclePrefabHash(vehicleZdo.GetPrefab());
          HydratePieceManifestFromVehicleZdo(vehiclePersistentId, vehicleZdo);
          // Vehicle prefab may be unloaded on the server, so fall back to the vehicle ZDO position.
          Vector3? livePosition = null;
          var vehicleNetView = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(vehicleZdo) : null;
          if (vehicleNetView != null && vehicleNetView.IsValid() && vehicleNetView.m_body != null)
          {
            livePosition = vehicleNetView.m_body.position;
            vehicleRotation = vehicleNetView.m_body.rotation;
          }
          else
          {
            vehicleRotation = vehicleZdo.GetRotation();
          }
          vehiclePosition = ServerPieceSyncHelper.ResolveVehiclePosition(livePosition, vehicleZdo.GetPosition());
          isVehicleOwnedByServer = vehicleZdo.IsOwner();
          needsPosition = false;
        }

        // Resolve by ZDOID after the yield; IsPieceOfVehicle below guards against a recycled/foreign ZDO.
        var zdo = ZDOMan.instance.GetZDO(zdoId);
        if (zdo == null) continue;
        if (!zdo.IsValid()) continue;
        if (!IsPieceOfVehicle(zdo, vehiclePersistentId))
        {
          (foreignZdoIds ??= new List<ZDOID>()).Add(zdoId);
          continue;
        }

        if (Game.instance != null && Game.instance.PortalPrefabHash.Contains(zdo.GetPrefab()))
        {
          // Portals are synced authoritatively by Server_SyncAllPortalObjectsToVehicles();
          // skipping them here prevents fighting between vehiclePosition and world portal offset
          // when CanUseActualPiecePosition is false (default).
          continue;
        }

        var currentPiecePos = zdo.GetPosition();
        var mbLocalPos = CanUseActualPiecePosition
          ? zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero)
          : Vector3.zero;
        var targetPos = ServerPieceSyncHelper.ResolvePieceTargetPosition(vehiclePosition, vehicleRotation, mbLocalPos, CanUseActualPiecePosition);
        var sectorChanged = ZoneSystem.GetZone(currentPiecePos) != ZoneSystem.GetZone(targetPos);

        var decision = ServerPieceSyncHelper.EvaluatePieceSync(
          currentPiecePos,
          targetPos,
          sectorChanged,
          zdo.IsOwner(),
          zdo.HasOwner(),
          isVehicleOwnedByServer,
          ZNet.IsSinglePlayer,
          isRailVehicle);

        if (!decision.ShouldUpdatePosition) continue;

        if (decision.ShouldClaimOwner)
        {
          zdo.SetOwner(ZDOMan.GetSessionID());
        }

        zdo.SetPosition(targetPos);

        if (decision.ShouldForceSend)
        {
          ZDOMan.instance.ForceSendZDO(zdo.m_uid);
        }
      }

      if (foreignZdoIds != null && m_allPieces.TryGetValue(vehiclePersistentId, out var currentPieces))
      {
        RemoveForeignZdoIds(vehiclePersistentId, currentPieces, foreignZdoIds);
      }
    }

    /// <summary>
    /// Meant for both client and server commands to sync vehicles. This is single threaded so there can be frame drops. Not meant for continuous runs.
    /// </summary>
    /// <param name="vehicleNetView"></param>
    /// <param name="vehiclePersistentId"></param>
    /// <param name="zdoPieces"></param>
    public static void SyncAllPrefabsToVehiclePosition(ZNetView vehicleNetView, int vehiclePersistentId, HashSet<ZDOID> zdoPieces)
    {
      if (ZDOMan.instance == null) return;
      var vehiclePosition = GetVehiclePosition(vehicleNetView);
      if (!vehiclePosition.HasValue) return;
      List<ZDOID>? foreignZdoIds = null;
      foreach (var zdoId in zdoPieces)
      {
        var zdo = ZDOMan.instance.GetZDO(zdoId);
        if (zdo == null) continue;
        if (!zdo.IsValid()) continue;
        if (!IsPieceOfVehicle(zdo, vehiclePersistentId))
        {
          (foreignZdoIds ??= new List<ZDOID>()).Add(zdoId);
          continue;
        }
        SetPrefabWorldPosition(zdo, vehiclePosition.Value);
      }

      RemoveForeignZdoIds(vehiclePersistentId, zdoPieces, foreignZdoIds);
    }


    /// <summary>
    /// Drops registry entries whose ZDO no longer belongs to the vehicle. Must be called after iteration completes.
    /// </summary>
    private static void RemoveForeignZdoIds(int vehiclePersistentId, HashSet<ZDOID> zdoPieces, List<ZDOID>? foreignZdoIds)
    {
      if (foreignZdoIds == null || foreignZdoIds.Count == 0) return;
      foreach (var zdoId in foreignZdoIds)
      {
        zdoPieces.Remove(zdoId);
      }
      LoggerProvider.LogWarning($"Removed {foreignZdoIds.Count} stale ZDOID(s) from vehicle {vehiclePersistentId} piece registry that did not belong to the vehicle.");
    }

    public static void SyncAllPrefabsToVehiclePosition(int vehiclePersistentId)
    {
      var vehicleZdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
      if (vehicleZdo == null) return;

      var vehicleNetView = ZNetScene.instance.FindInstance(vehicleZdo);
      if (vehicleNetView == null) return;

      if (m_allPieces.TryGetValue(vehiclePersistentId, out var zdoPieces))
      {
        SyncAllPrefabsToVehiclePosition(vehicleNetView, vehiclePersistentId, zdoPieces);
      }
    }

    public void Start()
    {
      ValidateInitialization();
      if (!(bool)ZNet.instance) return;
      if (hasDebug)
      {
        LoggerProvider.LogInfo($"pieces {m_pieces.Count}");
        LoggerProvider.LogInfo($"pendingPieces {m_pendingPieces.Count}");
        LoggerProvider.LogInfo($"allPieces {m_allPieces.Count}");
      }

      InitializeBasePiecesControllerOverrides();

      if (Manager != null &&
          !ActiveInstances.ContainsKey(Manager.PersistentZdoId))
        ActiveInstances.Add(Manager.PersistentZdoId, this);

      StartClientServerUpdaters();
    }

    public override void OnEnable()
    {
      base.OnEnable();

      OnLocalOriginShiftApplied += OnVehicleCenterShift;

      HasRunCleanup = false;
      MonoUpdaterInstances.Add(this);
      InitializationTimer.Restart();

      if (vehicleCenter == null)
      {
        CreatePieceCenter();
      }

      StartClientServerUpdaters();
    }

    /// <summary>
    /// Handles vehicle shift persistence.
    /// </summary>
    /// TODO determine if this can just be set by host eg if zdos can be trusted.
    /// 
    /// <param name="offset"></param>
    public void OnVehicleCenterShift(Vector3 offset)
    {
      if (offset == Vector3.zero || ZDOMan.instance == null) return;
      if (!m_allPieces.TryGetValue(Manager.PersistentZdoId, out var zdoPieces)) return;
      foreach (var zdoId in zdoPieces)
      {
        var zdo = ZDOMan.instance.GetZDO(zdoId);
        if (!IsPieceOfVehicle(zdo, Manager.PersistentZdoId)) continue;
        var previousHash = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        zdo.Set(VehicleZdoVars.MBPositionHash, previousHash - offset);
      }
    }

    public override void OnDisable()
    {
      OnLocalOriginShiftApplied -= OnVehicleCenterShift;

      // hopefully it can be run otherwise it needs to be patched so it can run just before objects are being cleaned up in a zone.
      ForceUpdateAllPiecePositions();

      base.OnDisable();

      if (m_zdo != null)
      {
        VehicleParentIdCache.Remove(m_zdo);
      }

      _isInvalid = true;

      if (MonoUpdaterInstances.Contains(this)) MonoUpdaterInstances.Remove(this);

      if (Manager != null &&
          ActiveInstances.GetValueSafe(Manager.PersistentZdoId))
        ActiveInstances.Remove(Manager.PersistentZdoId);

      InitializationTimer.Stop();

      CleanUp();
    }

    /// <summary>
    /// Doing nothing here might actually improve performance as calling a network object with many updates per update is pretty heavy.
    /// </summary>
    /// <param name="deltaTime"></param>
    /// <param name="time"></param>
    public void CustomUpdate(float deltaTime, float time)
    {
      if (!CanSync()) return;
      try
      {
        AllClientsSync();
      }
      catch (Exception ex)
      {
        _canSyncCached = false;
      }
    }

    private bool _canSyncCached = false;

    private bool CanSync()
    {
      if (_canSyncCached) return true;
      try
      {
        if (m_zdo == null || !m_nview || !m_syncRigidbody || !m_localRigidbody) return false;
        if (IsInvalid()) return false;
        if (ZNet.instance == null) return false;
        if (ZNet.instance.IsDedicated()) return false;

        _canSyncCached = true;
        return true;
      }
      catch (Exception ex)
      {
        _canSyncCached = false;
        return _canSyncCached;
      }
    }

    public void ClaimOwnershipAllPieces(long playerOwnerId)
    {
      if (m_nview == null || playerOwnerId == 0L) return;
      var rootZdo = m_nview.GetZDO();
      if (rootZdo == null) return;
      rootZdo.SetOwner(playerOwnerId);

      foreach (var zNetView in m_pieces)
      {
        if (zNetView == null) continue;
        if (!zNetView.IsValid()) continue;
        if (zNetView.m_zdo == null || !zNetView.m_zdo.IsValid()) continue;
        zNetView.m_zdo.SetOwner(playerOwnerId);
      }
    }

    /// <summary>
    /// Critical for ensuring that a owner switch does not cause a massive physics issue when boundaries can be expanded.
    /// </summary>
    public void UpdateOwnerSwitchTime()
    {
      m_lastOwnerSwitch = Time.fixedTime;
    }

    public void FixedUpdate(){
      if (!CanSync()) return;

      // ensures that the last owner time is matching fixed time.
      if (m_lastOwnerSwitch == 0f)
      {
        m_lastOwnerSwitch = Time.fixedTime;
      }

      try
      {
        Sync();
        AllClientsSync();
      }
      catch (Exception ex)
      {
        _canSyncCached = false;
      }
    }

    public override void CustomFixedUpdate(float deltaTime)
    {
      // valheim's aggregation of these might be fighting us.
      // if (!CanSync()) return;

      // // ensures that the last owner time is matching fixed time.
      // if (m_lastOwnerSwitch == 0f)
      // {
      //   m_lastOwnerSwitch = Time.fixedTime;
      // }

      // try
      // {
      //   Sync();
      //   AllClientsSync();
      // }
      // catch (Exception ex)
      // {
      //   _canSyncCached = false;
      // }
    }

    /// <summary>
    /// Doing nothing here might actually improve performance as calling a network object with many updates per update is pretty heavy.
    /// </summary>
    public void CustomLateUpdate(float deltaTime)
    {
    }

    public ZNetView? GetNetView()
    {
      return m_nview;
    }

    public Transform GetPieceContainer()
    {
      return _piecesContainerTransform != null ? _piecesContainerTransform : transform;
    }

    public int GetPersistentId()
    {
      return PersistentZdoId;
    }

    public void RemoveEffectAreaFromVehicle(ZNetView? netView)
    {
      if (netView == null || netView.m_zdo == null) return;
      m_vehicleBurningEffectAreas.Remove(netView.m_zdo.m_uid);
    }

    public void InitSwivelController(SwivelComponentBridge swivelComponentBridge)
    {
      m_swivelComponentBridgePieces.Add(swivelComponentBridge);
      swivelComponentBridge.m_vehiclePiecesController = this;
      swivelComponentBridge.StartActivatePendingSwivelPieces();
    }

    public void RemoveSwivelController(SwivelComponentBridge swivelComponentBridge)
    {
      m_swivelComponentBridgePieces.Remove(swivelComponentBridge);
    }

    public void RemovePiece(ZNetView netView)
    {
      if (PrefabNames.IsVehicle(netView.name)) return;
      if (!m_pieces.Remove(netView)) return;

      IncrementPieceRevision();
      UpdateMass(netView, true);

      if (m_prefabPieceDataItems.TryGetValue(netView.gameObject, out var pieceData))
      {
        foreach (var pieceDataAllCollider in pieceData.AllColliders)
        {
          m_prefabPieceColliderToIdMap.Remove(pieceDataAllCollider);
        }
      }

      m_prefabPieceColliderToIdMap.RemoveNullKeys();
      VehicleRamAoe.ColliderVehicleIdMap.RemoveNullKeys();

      OnPieceRemoved(netView.gameObject);

      if (PrefabNames.IsHull(netView.gameObject.name)) m_hullPieces.Remove(netView);

      var isRam = RamPrefabRegistry.IsRam(netView.name);
      if (isRam) m_ramPieces.Remove(netView);
    }

    public void OnPieceNetViewDestroyed(ZNetView netView)
    {
      if (netView == null || PrefabNames.IsVehicle(netView.name)) return;

      var wasTracked = m_pieces.Contains(netView);
      var pieceZdoId = netView.m_zdo != null ? netView.m_zdo.m_uid : ZDOID.None;

      RemovePiece(netView);

      if (!wasTracked || IsInvalid() || Manager == null || Manager.IsDestroying || HasRunCleanup)
      {
        return;
      }

      UpdatePieceCount();
      cachedTotalSailArea = 0f;

      var livePendingPieces = CountLivePendingPieces(Manager.PersistentZdoId);
      var isFabricating = Manager.PersistentZdoId != 0 &&
                          VehicleFabricationController.IsVehicleFabricating(Manager.PersistentZdoId);

      if (!global::ValheimVehicles.Services.VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(
            wasTracked,
            m_pieces.Count,
            livePendingPieces,
            Manager.IsDestroying,
            HasRunCleanup,
            isFabricating))
      {
        return;
      }

      VehicleDeletionRPC.RequestDestroyEmptyVehicle(
        Manager,
        pieceZdoId,
        verifyWorldZdosWhenLocal: true);
    }

    public static CannonballVariant AmmoVariantDefault = CannonballVariant.Solid;


    public void AddPieceDataForComponents(ZNetView netView)
    {
      var components = netView.GetComponents<Component>();
      if (components == null) return;
      if (components.Length == 0) return;
      foreach (var component in components)
      {
        if (component == null) continue;
        switch (component)
        {
          case VehicleManager vehicleManager:
            LoggerProvider.LogDev("Detected VehicleManager, setting parent to PiecesController.Manager");
            vehicleManager.MovementController.OnParentReady(PiecesController.Manager);
            break;
          case ShieldGenerator shieldGenerator:
            m_shieldGenerators.Add(shieldGenerator);
            ShieldGenerator_Patches.InitializeShieldWithConvexHull(shieldGenerator);
            break;
          case TargetControlsInteractive prefabTargetControls:
            prefabTargetControls.targetController = targetController;
            break;
          case TargetController prefabTargetController:
            Destroy(prefabTargetController);
            break;
          case CannonController cannonController:
            targetController.AddCannon(cannonController);
            cannonController.AddIgnoredTransforms([transform, Manager!.transform]);
            break;
          case SwivelComponentBridge swivelController:
            InitSwivelController(swivelController);
            break;
          case WearNTear wnt when PrefabConfig.MakeAllPiecesWaterProof.Value:
            wnt.m_noRoofWear = false;
            break;
          case Fireplace fireplace:
            AddFireEffectAreaComponent(netView);
            break;
          case CultivatableComponent cultivatable:
            cultivatable.UpdateMaterial();
            break;
          case MastComponent mast:
            m_mastPieces.Add(mast);
            break;
          case SailComponent sail:
            m_sailPieces.Add(sail);
            break;
          case Bed bed:
            m_bedPieces.Add(bed);
            break;
          case BoardingRampComponent ramp:
            ramp.ForceRampUpdate();
            m_boardingRamps.Add(ramp);
            break;
          case VehicleAnchorMechanismController anchorMechanismController:
          {
            m_anchorMechanismComponents.Add(anchorMechanismController);
            InitAnchorComponent(anchorMechanismController);
            m_anchorPieces.Add(netView);
            if (MovementController != null)
            {
              MovementController.UpdateAnchorCapabilities();
              anchorMechanismController.UpdateAnchorState(MovementController
                .vehicleAnchorState, VehicleAnchorMechanismController.GetCurrentStateTextStatic(MovementController.vehicleAnchorState, Manager != null && Manager.IsLandVehicle));
            }
            break;
          }
          case RudderComponent rudder:
            m_rudderPieces.Add(rudder);
            SetShipWakeBounds();
            break;
          case RopeAnchorComponent ropeAnchor:
            if (ropeAnchor.IsDockAnchor())
            {
              if (m_dockAnchor != ropeAnchor)
                OnAddUniquePieceDestroyPrevious(m_dockAnchor);
              m_dockAnchor = ropeAnchor;
            }
            break;
          case SteeringWheelComponent wheel:
            if (_steeringWheelPiece != wheel)
              OnAddUniquePieceDestroyPrevious(_steeringWheelPiece);
            _steeringWheelPiece = wheel;
            RotateVehicleForwardPosition();

            wheel.InitializeControls(netView, Manager);
            break;
          case TeleportWorld portal:
            if (!m_portals.Contains(netView))
              m_portals.Add(netView);
            break;
          case RopeLadderComponent ladder:
            m_ladders.Add(ladder);
            ladder.vehiclePiecesController = this;
            break;
        }
      }
    }

    public void RemovePieceDataForComponents(ZNetView netView)
    {
      // Avoid invalid memory access
      if (!netView || !netView.gameObject || !netView.gameObject.activeInHierarchy)
      {
        return;
      }

      var components = netView.GetComponents<Component>();

      if (components == null) return;
      foreach (var component in components)
      {
        if (component == null) continue;
        switch (component)
        {
          case SwivelComponentBridge swivelComponentBridge:
            RemoveSwivelController(swivelComponentBridge);
            break;
          case SailComponent sail:
            m_sailPieces.Remove(sail);
            break;
          case Fireplace fireplace:
            RemoveEffectAreaFromVehicle(netView);
            break;
          case ShieldGenerator shieldGenerator:
            m_shieldGenerators.Remove(shieldGenerator);
            break;
          case CannonController cannonController:
            targetController.RemoveCannon(cannonController);
            break;
          case MastComponent mast:
            m_mastPieces.Remove(mast);
            break;
          case RudderComponent rudder:
          {
            m_rudderPieces.Remove(rudder);
            if (Manager && m_rudderPieces.Count > 0)
              SetShipWakeBounds();
            break;
          }
          case RopeAnchorComponent ropeAnchor:
            if (ropeAnchor.IsDockAnchor())
            {
              m_dockAnchor = null;
            }
            break;
          case SteeringWheelComponent wheel:
            _steeringWheelPiece = null;
            if (Manager)
            {
              VehicleMovementController.RemoveAllShipControls(Manager.MovementController);
            }
            break;
          case Bed bed:
            m_bedPieces.Remove(bed);
            break;
          case VehicleAnchorMechanismController anchorMechanismController:
          {
            m_anchorMechanismComponents.Remove(anchorMechanismController);
            m_anchorPieces.Remove(netView);

            if (MovementController != null)
            {
              MovementController.UpdateAnchorCapabilities();
              var removedZdo = netView.GetZDO();
              var isRemovedZdoDestroyed =
                removedZdo == null ||
                !removedZdo.IsValid() ||
                (ZDOMan.instance != null && ZDOMan.instance.GetZDO(removedZdo.m_uid) == null);
              var shouldRelease = AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(
                BaseVehicleInitState != InitializationState.Pending,
                ZNetView.m_forceDisableInit,
                isRemovedZdoDestroyed,
                MovementController.isAnchored,
                m_anchorMechanismComponents.Count,
                m_pendingPieces.Count);
              if (shouldRelease)
              {
                MovementController.SendSetAnchor(AnchorState.Recovered);
              }
            }
            break;
          }
          case BoardingRampComponent ramp:
            m_boardingRamps.Remove(ramp);
            break;
          case TeleportWorld portal:
            m_portals.Remove(netView);
            break;
          case RopeLadderComponent ladder:
            m_ladders.Remove(ladder);
            ladder.vehiclePiecesController = null;
            break;
        }
      }
    }


    /**
     * prevent ship destruction on m_nview null
     * - if null it would prevent getting the ZDO information for the ship pieces
     */
    public void DestroyPiece(WearNTear wnt)
    {
      if (IsInvalid()) return;
      var lastDestroyedPieceZdoId = ZDOID.None;
      if ((bool)wnt)
      {
        if (PrefabNames.IsVehicle(wnt.name))
          // prevents a loop of DestroyPiece being called from WearNTear_Patch
          return;

        var netview = wnt.GetComponent<ZNetView>();
        if (netview != null && netview.IsValid())
        {
          var pieceZdo = netview.GetZDO();
          if (pieceZdo != null)
          {
            lastDestroyedPieceZdoId = pieceZdo.m_uid;
          }
        }

        RemovePiece(netview);
        UpdatePieceCount();
        cachedTotalSailArea = 0f;
      }

      if (m_nview == null || Manager == null) return;

      var livePendingPieces = CountLivePendingPieces(Manager.PersistentZdoId);
      var isFabricating = Manager.PersistentZdoId != 0 &&
                          VehicleFabricationController.IsVehicleFabricating(Manager.PersistentZdoId);

      if (!global::ValheimVehicles.Services.VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(
            wasTrackedPiece: true,
            remainingLoadedPieces: m_pieces.Count,
            livePendingPieces: livePendingPieces,
            isVehicleDestroying: Manager.IsDestroying,
            hasRunCleanup: HasRunCleanup,
            isFabricating: isFabricating))
      {
        return;
      }

      VehicleDeletionRPC.RequestDestroyEmptyVehicle(Manager, lastDestroyedPieceZdoId);
    }

    public static bool CanRemoveRigidbodyFromChild(string name)
    {
      return global::ValheimVehicles.Services.VehiclePiecesCore.CanRemoveRigidbodyFromChild(name);
    }

    private void WarnAboutDynamicRigidbodies(ZNetView netView)
    {
      var rigidbodies = netView.GetComponentsInChildren<Rigidbody>(true);

      foreach (var rb in rigidbodies)
      {
        if (rb == m_localRigidbody || rb == m_syncRigidbody)
          continue;

        if (rb.isKinematic)
          continue;

        LoggerProvider.LogWarning(
          $"Piece <{netView.name}> contains dynamic Rigidbody <{rb.name}>. " +
          $"Leaving Rigidbody intact to avoid destructive hierarchy mutation.");
      }
    }

    public void AddPiece(ZNetView netView, bool isNew = false)
    {
      if (IsInvalid()) return;
      if (!(bool)netView)
      {
        LoggerProvider.LogError("netView does not exist but somehow called AddPiece()");
        return;
      }

      // A piece can be encountered again while pending network objects are activated.
      if (m_pieces.Contains(netView)) return;

      // incrementRevision
      IncrementPieceRevision();
      PieceActivatorHelpers.FixPieceMeshes(netView);
      ResetSailCachedValues();
      OnPieceAdded(netView.gameObject);

      // todo onPieceAdded SHOULD DO this.
      OnAddPieceIgnoreColliders(netView);

      m_pieces.Add(netView);
      UpdatePieceCount();

      AddPieceDataForComponents(netView);


      if (RamPrefabRegistry.IsRam(netView.name))
      {
        m_ramPieces.Add(netView);
        var vehicleRamAoe = netView.GetComponentInChildren<VehicleRamAoe>();
        if (vehicleRamAoe != null)
          vehicleRamAoe.m_vehicle = Manager;
      }

      // warn only about rigidbodies
      WarnAboutDynamicRigidbodies(netView);

      UpdateMass(netView);

      // Handle bounds rebuilding
      RequestBoundsRebuild();

      if (hasDebug)
        LoggerProvider.LogDebug(
          $"After Adding Piece: {netView.name}, Ship Size calc is: m_bounds {BaseControllerPieceBounds} bounds size {BaseControllerPieceBounds.size}");
    }

    public List<Bed> GetBedPieces()
    {
      return m_bedPieces;
    }

    public Bounds GetVehicleBounds()
    {
      return BaseControllerPieceBounds;
    }

    public List<ZNetView>? GetCurrentPendingPieces()
    {
      var persistentId = GetPersistentId();
      m_pendingPieces.TryGetValue(persistentId,
        out var pendingPiecesList);
      return pendingPiecesList ?? null;
    }

    /**
     * Side Effect to be used when initialization state changes. This allows for starting the ActivatePendingPiecesCoroutine
     */
    private void OnBaseVehicleInitializationStateChange(InitializationState state)
    {
      if (state != InitializationState.Complete) return;

      StartActivatePendingPieces();
    }

    public static bool GetIsActivationComplete(
      VehiclePiecesController? piecesController)
    {
      return piecesController != null && piecesController.IsActivationComplete;
    }

    public void LoadInitState()
    {
      if (m_zdo == null || !Manager ||
          !MovementController)
      {
        LoggerProvider.LogDebug(
          $"Vehicle setting state to Pending as it is not ready, must have netview: {Manager.m_nview}, VehicleInstance {Manager}, MovementController {MovementController}");
        BaseVehicleInitState = InitializationState.Pending;
        return;
      }

      var initialized = m_zdo?
        .GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState) ?? false;

      // ensures that all pieces are requested to be brought into the current area
      var vehicleZdo = ZdoWatchController.Instance.GetZdo(Manager.PersistentZdoId);

      if (vehicleZdo != null && Manager.m_nview.IsValid() && m_allPieces.TryGetValue(Manager.PersistentZdoId, out var zdoPieces))
      {
        SyncAllPrefabsToVehiclePosition(Manager.m_nview, Manager.PersistentZdoId, zdoPieces);
      }

      UpdateChunkBoundsData(false);

      BaseVehicleInitState = initialized
        ? InitializationState.Complete
        : InitializationState.Created;
    }

    public void SetInitComplete()
    {
      m_zdo?
        .Set(VehicleZdoVars.ZdoKeyBaseVehicleInitState, true);
      BaseVehicleInitState = InitializationState.Complete;
      IgnoreAllVehicleColliders();
      OnBaseVehicleInitializationStateChange(BaseVehicleInitState);
    }


    public void FireErrorOnNull(Collider obj, string name)
    {
      if (obj == null)
        LoggerProvider.LogError(
          $"BaseVehicleError: collider not initialized for <{name}>");
    }

    public void ValidateInitialization()
    {
      // colliders that must be valid
      FireErrorOnNull(FloatCollider, PrefabNames.WaterVehicleFloatCollider);
      FireErrorOnNull(OnboardCollider, PrefabNames.WaterVehicleOnboardCollider);
    }

    /// <summary>
    /// Coroutine to init vehicle just in case things get delayed or desync. This allows for it to wait until things are ready without skipping critical initialization
    /// </summary>
    /// TODO this might need to be removed or more guards need to be added.
    /// <param name="vehicleShip"></param>
    /// <returns></returns>
    private IEnumerator InitVehicle(VehicleManager vehicleShip)
    {
      while (!(m_nview || !MovementController) &&
             InitializationTimer.ElapsedMilliseconds < 5000)
      {
        if (!m_nview || !MovementController)
        {
          yield return ZdoReadyStart();
        }

        if (!ActiveInstances.GetValueSafe(vehicleShip.PersistentZdoId))
          ActiveInstances.Add(vehicleShip.PersistentZdoId, this);

        yield return new WaitForFixedUpdate();
      }
    }

    /// <summary>
    /// Method to be called from the Parent Component that adds this VehiclePiecesController
    /// </summary>
    public void InitFromShip()
    {
      if (Manager == null)
      {
        LoggerProvider.LogError("InitFromShip should have a valid BaseController");
        return;
      }

      var hasInitializedSuccessfully = InitializeBaseVehicleValuesWhenReady(Manager);

      // wait more time if the vehicle is somehow taking forever to init
      if (!hasInitializedSuccessfully)
        StartCoroutine(InitVehicle(Manager));
    }

    private IEnumerator ZdoReadyStart()
    {
      if (Manager != null)
      {
        InitializeBaseVehicleValuesWhenReady(Manager);
      }

      if (Manager == null)
        LoggerProvider.LogError(
          "No ShipInstance detected");

      yield return null;
    }

    /// <summary>
    /// Gets the RaycastPieceActivator which is used for Swivels and VehiclePiecesController components. These components are responsible for activation and parenting of vehicle pieces and will always exist above the current piece in transform hierarchy.
    /// </summary>
    public static VehiclePiecesController? GetVehiclePiecesController(
      GameObject obj)
    {
      var controller = obj.GetComponentInParent<VehiclePiecesController>();
      return controller;
    }

    /// <summary>
    /// Currently only exist within the top level transform but this may change so there is a getter
    /// </summary>
    /// <returns></returns>
    public Transform GetPiecesContainer()
    {
      return transform;
    }

    private Transform CreateMovingPiecesContainer()
    {
      if (_movingPiecesContainerTransform) return _movingPiecesContainerObj.transform;

      var mpc = new GameObject
      {
        name = $"{PrefabNames.VehicleMovingPiecesContainer}",
        transform =
          { position = transform.position, rotation = transform.rotation }
      };
      _movingPiecesContainerObj = mpc;

      return mpc.transform;
    }

    // private ZNetView tempZNetView;

    /// <summary>
    /// Todo add to prefab. Even test this in the VehiclePieceMovement controller would be worth it.
    /// </summary>
    public void CreatePieceCenter()
    {
      var controllerTransform = transform;
      vehicleCenter = new GameObject
      {
        name = "VehiclePiece_Center",
        transform = { position = controllerTransform.position, rotation = controllerTransform.rotation, parent = controllerTransform }
      };
    }

    /// <summary>
    /// ZNetScene must have the jobhandler so that when the scene is destroyed it can unload
    /// </summary>
    public void SetupJobHandlerOnZNetScene()
    {
      if (!m_convexHullJobHandlerObj)
      {
        m_convexHullJobHandlerObj = ZNetScene.instance.gameObject;
      }
    }

    /// <summary>
    /// A setup function related to adding PrefabNames which is outside the sharedscripts scope in Unity. We need this for valheim game only.
    ///
    /// Must be called only 1 time.
    /// </summary>
    public void SetupMeshClusterController()
    {
      if (HasSetupMeshClusterController) return;

      MeshClusterController.PrefabExcludeNames.AddRange([
        PrefabNames.MBRopeLadder,
        PrefabNames.MBRopeAnchor,
        PrefabNames.ShipSteeringWheel
      ]);
      clusterThreshold = RenderingConfig.ClusterRenderingPieceThreshold.Value;
      HasSetupMeshClusterController = true;
    }

    private void InitConvexHullGenerator()
    {
      if (convexHullComponent == null)
        convexHullComponent = GetComponent<ConvexHullComponent>();

      if (convexHullComponent == null)
        convexHullComponent =
          gameObject.AddComponent<ConvexHullComponent>();

      convexHullComponent.MovementController = MovementController;
      // safety check, this will run after game-world loads especially if settings have changed.
      m_convexHullAPI = convexHullComponent;
      if (!ConvexHullAPI.HasInitialized)
      {
        // static
        convexHullComponent.InitializeConvexMeshGeneratorApi(
          ConvexHullComponent.GetConvexHullModeFromFlags(),
          LoadValheimVehicleAssets.DoubleSidedTransparentMat,
          LoadValheimVehicleAssets.WaterHeightMaterial,
          PhysicsConfig.convexHullDebuggerColor.Value,
          WaterConfig.UnderwaterBubbleEffectColor.Value, PrefabNames.ConvexHull,
          (m) => LoggerProvider.LogDebug(m));

        // instance
        convexHullComponent.PreviewParent = transform;
        convexHullComponent.transformPreviewOffset =
          PhysicsConfig.convexHullPreviewOffset.Value;
      }
    }


    public void UpdateBedSpawn()
    {
      foreach (var mBedPiece in m_bedPieces)
      {
        if (mBedPiece.m_nview == null) continue;
        if (mBedPiece.m_nview.m_zdo == null) continue;
        var zdoPosition = mBedPiece.m_nview.m_zdo.GetPosition();
        if (zdoPosition == mBedPiece.m_spawnPoint.position) continue;
        mBedPiece.m_spawnPoint.position = zdoPosition;
      }
    }

    private IEnumerable UpdateBedSpawnWorker()
    {
      yield return new WaitForSeconds(3);
    }

    /*
     * Possible alternatives to this approach:
     * - Add a setter that triggers initializeBaseVehicleValues when the zdo is falsy -> truthy
     */
    private bool InitializeBaseVehicleValuesWhenReady(VehicleManager vehicle)
    {
      if (ZNetView.m_forceDisableInit) return false;
      // vehicleInstance is the persistent ID, the pieceContainer only has a netView for syncing ship position
      if (vehicle.m_nview == null)
      {
        LoggerProvider.LogWarning(
          "Warning netview not detected on vehicle, this means any netview attached events will not bind correctly");
        return false;
      }

      if (vehicle.vehicleMovementCollidersTransform)
      {
        // must set parent to be the vehicle colliders
        convexHullComponent.parentTransform = vehicle.vehicleMovementCollidersTransform;
      }

      LoadInitState();

      if (Manager != null)
      {
        Manager.HideGhostContainer();
      }
      return true;
    }

    public void InitializeBasePiecesControllerOverrides()
    {
      if (m_meshClusterComponent != null)
      {
        m_meshClusterComponent.IgnoreAllVehicleCollidersCallback = IgnoreAllVehicleColliders;
      }
    }

    /// <summary>
    /// Whenever server start this will be started. Eg singleplayer, user client opens local server, or dedicated server starts.
    /// </summary>
    public static void StartServerUpdaters()
    {
      if (ZNet.instance == null || ZNetScene.instance == null) return;
      if (!IsServerInstance()) return;

      _serverUpdatePiecesCoroutine?.Stop();
      _serverUpdatePiecesCoroutine = new CoroutineHandle(ZNetScene.instance);
      _serverUpdatePiecesCoroutine.Start(UpdatePiecesInEachSectorWorker());

      _serverUpdatePortalsCoroutine?.Stop();
      _serverUpdatePortalsCoroutine = new CoroutineHandle(ZNetScene.instance);
      _serverUpdatePortalsCoroutine.Start(UpdatePortalsInEachSectorWorker());
    }

    /// <summary>
    /// Starts a lightweight watcher on all peers (clients and servers) that evaluates loaded unparented
    /// vehicle pieces in <see cref="m_pendingPieces"/> and relocates any stranded piece ZDO back to its
    /// parent vehicle's ZDO position when the parent is not loaded here and the delta is large.
    /// </summary>
    public static void StartPendingPieceResyncWatcher()
    {
      if (ZNet.instance == null || ZNetScene.instance == null) return;

      _pendingPieceResyncCoroutine?.Stop();
      _pendingPieceResyncCoroutine = new CoroutineHandle(ZNetScene.instance);
      _pendingPieceResyncCoroutine.Start(PendingPieceResyncWatcherWorker());
    }

    /// <summary>
    /// Evaluates a loaded, unparented vehicle piece ZNetView and relocates its ZDO to the parent vehicle's
    /// ZDO position if the parent vehicle is not loaded here and the piece has a large position/sector delta.
    /// Returns true if the piece ZDO was relocated.
    /// </summary>
    public static bool TryResyncStrandedLoadedPiece(int vehiclePersistentId, ZNetView? netView, ZDO? zdo, ZDO? parentZdoOverride = null)
    {
      if (vehiclePersistentId == 0 || netView == null || zdo == null || !zdo.IsValid()) return false;
      if (ZDOMan.instance == null || ZdoWatchController.Instance == null) return false;
      if (!IsPieceOfVehicle(zdo, vehiclePersistentId)) return false;

      var isParentLoaded = ActiveInstances.TryGetValue(vehiclePersistentId, out var active) &&
                           active != null &&
                           active.isActiveAndEnabled &&
                           !active.IsInvalid();
      if (isParentLoaded) return false;

      var parentZdo = parentZdoOverride ?? ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
      if (parentZdo == null || !parentZdo.IsValid()) return false;

      var currentPiecePos = zdo.GetPosition();
      var mbLocalPos = CanUseActualPiecePosition
        ? zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero)
        : Vector3.zero;
      var targetPos = ServerPieceSyncHelper.ResolvePieceTargetPosition(parentZdo.GetPosition(), mbLocalPos, CanUseActualPiecePosition);
      var sectorChanged = ZoneSystem.GetZone(currentPiecePos) != ZoneSystem.GetZone(targetPos);
      var isMultiplayerServer = ZNet.instance != null && ZNet.instance.IsServer() && !ZNet.IsSinglePlayer;

      var decision = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
        currentPiecePos,
        targetPos,
        sectorChanged,
        isParentLoaded: false,
        isPieceOwnedByLocal: zdo.IsOwner(),
        isAuthoritativeMultiplayerServer: isMultiplayerServer);

      if (!decision.ShouldUpdatePosition) return false;

      if (decision.ShouldClaimOwner)
      {
        zdo.SetOwner(ZDOMan.GetSessionID());
      }

      if (Game.instance != null && Game.instance.PortalPrefabHash.Contains(zdo.GetPrefab()))
      {
        MigratePortalSectorInZdoMan(zdo, targetPos);
      }
      else
      {
        zdo.SetPosition(targetPos);
      }

      if (netView.transform.parent == null)
      {
        netView.transform.position = targetPos;
      }

      if (decision.ShouldForceSend)
      {
        ZDOMan.instance.ForceSendZDO(zdo.m_uid);
      }

      return true;
    }

    private static IEnumerator PendingPieceResyncWatcherWorker()
    {
      var wait = new WaitForSeconds(PendingPieceResyncIntervalSeconds);
      var vehicleIds = new List<int>();
      var stopWatch = new Stopwatch();

      while (ZNet.instance != null && ZNetScene.instance != null)
      {
        yield return wait;

        if (m_pendingPieces.Count == 0 || ZDOMan.instance == null || ZdoWatchController.Instance == null)
          continue;

        vehicleIds.Clear();
        foreach (var vehicleId in m_pendingPieces.Keys)
        {
          vehicleIds.Add(vehicleId);
        }

        stopWatch.Restart();
        for (var v = 0; v < vehicleIds.Count; v++)
        {
          var vehicleId = vehicleIds[v];
          if (!m_pendingPieces.TryGetValue(vehicleId, out var pendingList) || pendingList == null)
            continue;

          if (ActiveInstances.TryGetValue(vehicleId, out var active) &&
              active != null &&
              active.isActiveAndEnabled &&
              !active.IsInvalid())
            continue;

          // Prune destroyed ZNetViews from the pending list.
          for (var i = pendingList.Count - 1; i >= 0; i--)
          {
            var nv = pendingList[i];
            if (nv == null || !nv.IsValid())
            {
              pendingList.RemoveAt(i);
            }
          }

          if (pendingList.Count == 0)
          {
            m_pendingPieces.Remove(vehicleId);
            continue;
          }

          var parentZdo = ZdoWatchController.Instance.GetZdo(vehicleId);
          if (parentZdo == null || !parentZdo.IsValid())
            continue;

          for (var i = pendingList.Count - 1; i >= 0; i--)
          {
            if (stopWatch.ElapsedMilliseconds > 5)
            {
              yield return null;
              stopWatch.Restart();
              if (ZDOMan.instance == null || ZdoWatchController.Instance == null)
                yield break;
              parentZdo = ZdoWatchController.Instance.GetZdo(vehicleId);
              if (parentZdo == null || !parentZdo.IsValid())
                break;
              if (!m_pendingPieces.TryGetValue(vehicleId, out pendingList) || pendingList == null)
                break;
              if (i >= pendingList.Count)
                i = pendingList.Count - 1;
              if (i < 0)
                break;
            }

            var nv = pendingList[i];
            if (nv == null || !nv.IsValid())
            {
              pendingList.RemoveAt(i);
              continue;
            }

            var zdo = nv.GetZDO();
            TryResyncStrandedLoadedPiece(vehicleId, nv, zdo, parentZdo);
          }
        }
      }
    }

    private void StartClientServerUpdaters()
    {
      if (!(bool)ZNet.instance) return;
      StartActivatePendingPieces();
    }

    public void CleanUp()
    {
      if (HasRunCleanup) return;
      HasRunCleanup = true;
      RemovePlayersFromBoat();

      if (vehicleCenter)
      {
        Destroy(vehicleCenter);
      }

      if (_pendingPiecesCoroutine != null)
      {
        StopCoroutine(_pendingPiecesCoroutine);
        OnActivatePendingPiecesComplete(PendingPieceStateEnum.ForceReset);
      }

      if (Manager == null)
        LoggerProvider.LogError("Cleanup called but there is no valid VehicleInstance");

      if (!ZNetScene.instance || PersistentZdoId == null ||
          PersistentZdoId == 0) return;


      for (var index = 0; index < m_pieces.Count; index++)
      {
        if (!m_pieces.TryGetValidElement(ref index, ["m_zdo"], out var piece))
        {
          continue;
        }

        piece.transform.SetParent(null);
        AddInactivePiece(Manager!.PersistentZdoId, piece, null, true);
      }

      // todo might need to do some freezing of positions if these pieces are rigidbodies/physics related such as animals and npcs.
      for (var index = 0; index < m_tempPieces.Count; index++)
      {
        if (!m_tempPieces.TryGetValidElement(ref index, ["m_zdo"], out var tempPiece))
        {
          continue;
        }
        // we must update the position as these pieces/characters can move while on Vehicles.
        // todo we may wan to not update any values for temp pieces as this removeall process could be inaccurate and set a location way outside expected range.
        // tempPiece.m_zdo.Set(VehicleZdoVars.MBPositionHash, tempPiece.transform.localPosition);
        tempPiece.transform.SetParent(null);
      }
    }

    public void SyncRigidbodyStats(float linearDamping, float angularDamping,
      bool flight)
    {
      if (!isActiveAndEnabled) return;
      if (!m_syncRigidbody || !m_localRigidbody || m_statsOverride)
        return;

      if (VehiclePhysicsMode.ForceSyncedRigidbody !=
          localVehiclePhysicsMode)
        SetVehiclePhysicsType(VehiclePhysicsMode.ForceSyncedRigidbody);

      m_localRigidbody.angularDamping = angularDamping;
      m_syncRigidbody.angularDamping = angularDamping;

      m_localRigidbody.linearDamping = linearDamping;
      m_syncRigidbody.linearDamping = linearDamping;
    }

    public void SetVehiclePhysicsType(
      VehiclePhysicsMode physicsMode)
    {
      localVehiclePhysicsMode = physicsMode;
    }

    /// <summary>
    /// Adds a leaning effect similar to sailing when wind is starboard/port pushing upwards/downwards. Cosmetic only to the ship. SailPower controls lean effect. Zero sails will not influence it.
    /// </summary>
    /// <returns></returns>
    public Quaternion GetRotationWithLean()
    {
      if (MovementController == null || m_nview == null)
        return Quaternion.identity;

      var baseRotation = MovementController.m_body.rotation;
      if (!PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection.Value)
        return baseRotation;

      // no leaning when no sails.
      if (m_sailPieces.Count == 0) return baseRotation;

      // Normalize wind direction to [0, 360]
      var windDirection = Mathf.Repeat(MovementController.GetWindAngle(), 360f);

      var toValue = 0f;
      // Determine lean direction: port (-1) or starboard (1)
      float leanDirection;
      if (windDirection > 180f) // Port side (aft to left)
        leanDirection = -1f;
      else // Starboard side (aft to right)
        leanDirection = 1f;

      // Check if wind direction falls within the specified ranges
      var isWithinRange =
        windDirection is >= 60f and <= 120f || // Starboard range
        windDirection is >= 240f and <= 310f; // Port range

      if (isWithinRange)
      {
        var forwardVelocity = MovementController.GetForwardVelocity();
        if (forwardVelocity < 0.5f)
          toValue = 0f;
        else
          // Wind affects sail force in this range
          toValue = forwardVelocity *
                    rotationLeanMultiplier;
      }

      // Smoothly interpolate sail lean angle based on wind and direction
      sailLeanAngle = Mathf.Lerp(sailLeanAngle,
        toValue * leanDirection,
        Time.fixedDeltaTime * sailDirectionDamping);

      // Clamp lean angle to configured maximum values
      sailLeanAngle = Mathf.Clamp(sailLeanAngle,
        -PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirectionMaxAngle.Value,
        PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirectionMaxAngle.Value);

      // Apply the rotation based on the computed sail lean angle
      return baseRotation *
             Quaternion.Euler(0f, 0f, sailLeanAngle);
    }

    public void KinematicSync()
    {
      if (IsInvalid()) return;
      var isNonOwnerManagedByZSync = MovementController != null &&
                                     MovementController.zsyncTransform != null &&
                                     MovementController.zsyncTransform.IsManagingNonOwnerPiecesSync;
      if (Manager != null && !VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(Manager.IsRailVehicle, isNonOwnerManagedByZSync))
      {
        return;
      }

      var rotation = GetRotationWithLean();
      m_localRigidbody.Move(
        m_syncRigidbody.position,
        rotation
      );

#if DEBUG
      RecordVehicleJitterSnapshot();
#endif
    }

#if DEBUG
    [ExcludeFromCodeCoverage(Justification = "Unity Rigidbody and fixed-update debug instrumentation adapter.")]
    public static void StartVehicleJitterRecording(int persistentVehicleId)
    {
      _recordingVehiclePersistentId = persistentVehicleId;
      _latestVehicleJitterDetection = RailJitterDetection.None;
      VehicleJitterRecorder.Start();
      LoggerProvider.LogWarning(
        $"[VehicleJitterRecorder] Recording started for vehicle persistentId={persistentVehicleId}.");
    }

    [ExcludeFromCodeCoverage(Justification = "Unity Rigidbody and fixed-update debug instrumentation adapter.")]
    public static void StopVehicleJitterRecording()
    {
      VehicleJitterRecorder.Stop();
      LoggerProvider.LogWarning(VehicleJitterRecorder.BuildReport(_latestVehicleJitterDetection));
    }

    [ExcludeFromCodeCoverage(Justification = "Unity Rigidbody and fixed-update debug instrumentation adapter.")]
    private void RecordVehicleJitterSnapshot()
    {
      if (!VehicleJitterRecorder.IsRecording || Manager == null) return;
      if (_recordingVehiclePersistentId != 0 &&
          Manager.PersistentZdoId != _recordingVehiclePersistentId)
        return;

      var zdoPos = m_syncRigidbody.position;
      var zdoRot = m_syncRigidbody.rotation;
      if (m_zdo != null)
      {
        zdoPos = m_zdo.GetPosition();
        zdoRot = m_zdo.GetRotation();
      }

      var snapshot = new RailJitterSnapshot(
        Time.frameCount,
        Time.unscaledTime,
        m_syncRigidbody.position,
        m_localRigidbody.position,
        m_syncRigidbody.position,
        zdoPos,
        m_syncRigidbody.rotation,
        m_localRigidbody.rotation,
        m_syncRigidbody.rotation);

      var detection = VehicleJitterRecorder.Record(snapshot);
      if (detection.IsDetected)
      {
        _latestVehicleJitterDetection = detection;
        LoggerProvider.LogWarning(
          $"[VehicleJitter] {detection.Reason}; frame={Time.frameCount}; " +
          $"movementReversal={detection.MovementReversalDistance:F3}; " +
          $"piecesReversal={detection.PiecesReversalDistance:F3}; " +
          $"rbDivergence={detection.RigidbodyDivergence:F3}; " +
          $"movementTarget={detection.MovementTargetDivergence:F3}; " +
          $"piecesTarget={detection.PiecesTargetDivergence:F3}; " +
          $"movement={m_syncRigidbody.position:F3}; " +
          $"pieces={m_localRigidbody.position:F3}; zdo={zdoPos:F3}");
      }
    }
#endif

    public void NonOwnerSync()
    {
      if (m_zdo == null || !Manager.OnboardController || IsPlayerOwner(m_zdo)) return;

      // sync self
      if (Player.m_localPlayer && Player.m_localPlayer.m_nview && Player.m_localPlayer.m_nview.m_body && Manager.OnboardController.m_localPlayers.Contains(Player.m_localPlayer))
      {
        if (Player.m_localPlayer.IsTeleporting()) return;
        var zdo = Player.m_localPlayer.m_nview.GetZDO();
        var playerPos = Player.m_localPlayer.m_nview.m_body.position;
        var vehiclePos = m_zdo.GetPosition();
        var relativePosition = playerPos - vehiclePos;
        zdo.Set(VehicleZdoVars.MBPositionHash, relativePosition);
        zdo.SetPosition(playerPos);

        // Advance the streaming reference to the destination so the server does
        // not cull the local player's ZDO before the teleport fires.
        ZNet.instance.SetReferencePosition(playerPos);
      }
    }

    /// <summary>
    /// All clients must run this or their zdos get stale (even though other peers are also setting these values the positional values never get synced properly).
    /// </summary>
    public void AllClientsSync()
    {
      // dedicated does not need to run this as it has a coroutine.
      if (IsDedicatedServerInstance()) return;
      Client_UpdateAllPieces();
      UpdateBedPieces();

      // always sync vehicle portals to exact position
      if (m_syncRigidbody != null)
      {
        SyncVehiclePortals(m_syncRigidbody.position);
      }

      TryAutoCleanupEmptyVehicle();
    }

    private float _lastZeroPieceCleanupAttemptTime = -1f;

    private void TryAutoCleanupEmptyVehicle()
    {
      if (m_pieces.Count > 0 || Manager == null || Manager.IsDestroying || HasRunCleanup)
      {
        return;
      }

      var livePendingPieces = CountLivePendingPieces(Manager.PersistentZdoId);
      var isFabricating = Manager.PersistentZdoId != 0 &&
                          VehicleFabricationController.IsVehicleFabricating(Manager.PersistentZdoId);
      var elapsedSinceInit = _initializedAtTime >= 0f ? Time.time - _initializedAtTime : -1f;

      if (!global::ValheimVehicles.Services.VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
            BaseVehicleInitState == InitializationState.Complete,
            IsActivationComplete,
            m_pieces.Count,
            livePendingPieces,
            Manager.IsDestroying,
            HasRunCleanup,
            isFabricating,
            elapsedSinceInit,
            Time.unscaledTime,
            _lastZeroPieceCleanupAttemptTime))
      {
        return;
      }

      _lastZeroPieceCleanupAttemptTime = Time.unscaledTime;
      VehicleDeletionRPC.RequestDestroyEmptyVehicle(
        Manager,
        ZDOID.None,
        verifyWorldZdosWhenLocal: true);
    }

    /// <summary>
    /// Client should use the Synced rigidbody by default.
    ///
    /// If pieceSync is enabled it runs only that logic
    ///
    /// Physics.SyncRigidbody is a performant way to sync the position of the pieces with the parent container that is applying physics
    /// Cons
    /// - The client(s) that do not own the boat physics suffer from mild-extreme shaking based on boat speed and turning velocity
    ///
    /// PhysicsMode.DesyncedJointRigidbodyBody -> A high quality way to do physics syncing by using a joint for the pieces container. Downsides are no concav meshes are allowed for physics. Will not work with nautilus (until there are custom colliders created).
    /// Cons
    /// - Clients all using their own calcs can have the pieces container desync from the parent boat sync they do not own the physics.
    ///
    /// HasPieceSyncTarget
    /// - Client will use synced rigibody only if they are owner PhysicsMode.SyncedRigidbody
    /// - Clients who are not the owner use the PhysicsMode.DesyncedJointRigidbodyBody
    /// </summary>
    public void Sync()
    {
      KinematicSync();
    }

    public void ForceEnableGPUInstancing(GameObject prefab)
    {
      var renderer = prefab.GetComponent<MeshRenderer>();
      if (renderer)
      {
        renderer.sharedMaterial.enableInstancing = true;
      }

      var meshRenderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
      if (meshRenderers == null) return;
      foreach (var meshRenderer in meshRenderers)
      {
        meshRenderer.sharedMaterial.enableInstancing = true;
      }
    }

    /// <summary>
    /// Todo add a Coroutine to evalutate this. If there is an error in FixedUpdate set this flag to false. Then do a full evaluation similar to MovementController
    /// </summary>
    /// <returns></returns>
    public bool IsInvalid()
    {
      var isInvalid = !isActiveAndEnabled || m_localRigidbody == null ||
                      Manager == null ||
                      Manager.m_nview == null ||
                      MovementController == null ||
                      MovementController.rigidbody == null || !this.IsNetViewValid();
      _isInvalid = isInvalid;

      return _isInvalid;
    }

    private void UpdateBedPiece(Bed mBedPiece)
    {
      var bedNetView = mBedPiece.m_nview;
      if (!bedNetView) return;
      bedNetView.GetZDO()?.SetPosition(mBedPiece.m_nview.transform.position);
    }

    /// <summary>
    /// BedPieces are not kept in the raft ball, so that a bed is always placed in the correct area if a player must spawn in it.
    /// </summary>
    public void UpdateBedPieces()
    {
      if (!CanBedsUseActualWorldPosition) return;
      foreach (var mBedPiece in m_bedPieces) UpdateBedPiece(mBedPiece);
    }

    /// <summary>
    /// Get the vehicle's networked position instead of the current client's position which could be inaccurate
    /// </summary>
    /// 
    private static Vector3? GetVehiclePosition(ZNetView? nvInstance)
    {
      // if netview is not healthy or unavailable bail immediately.
      if (nvInstance == null || !nvInstance.IsValid())
      {
        return null;
      }

      // This should always use the current vehicle physics position not the stale/synced zdo position to avoid problems.
      return nvInstance.m_body.position;
    }

    /// <summary>
    /// For local updates use position of current transform.
    /// </summary>
    public void ForceUpdateAllPiecePositions()
    {
      if (!m_nview) return;
      var position = GetVehiclePosition(m_nview);
      if (!position.HasValue) return;
      ForceUpdateAllPiecePositions(position.Value);
    }

    public static void SetPrefabWorldPosition(ZDO? zdo, Vector3 vehiclePosition)
    {
      if (zdo == null || !zdo.IsValid() || zdo.m_uid == ZDOID.None) return;
      if (CanUseActualPiecePosition)
      {
        var zdoRelativePosition = vehiclePosition +
                                  zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        zdo.SetPosition(zdoRelativePosition);
      }
      else
      {
        zdo.SetPosition(vehiclePosition);
      }
    }

    /// <summary>
    /// This should only be called directly in cases of force moving the vehicle with a command
    /// </summary>
    public void ForceUpdateAllPiecePositions(Vector3 vehiclePosition)
    {
      if (!Manager.IsInitialized) return;
      if (Manager.isCreative) return;
      if (m_zdo == null || !isActiveAndEnabled) return;
      if (ZDOMan.instance == null) return;

      var isServer = ZNet.instance != null && ZNet.instance.IsServer();
      if (!VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(
            Manager.IsRailVehicle,
            isServer,
            m_zdo.IsOwner(),
            m_zdo.HasOwner()))
      {
        return;
      }

      if (VehicleServerOwnershipCore.ShouldSyncPhysicsBeforePieceUpdate(Manager.IsRailVehicle))
      {
        Physics.SyncTransforms();
      }

      // use center of rigidbody to set position.
      m_zdo.SetPosition(vehiclePosition);
      HydratePieceManifestFromVehicleZdo(Manager.PersistentZdoId, m_zdo);

      if (!m_allPieces.TryGetValue(Manager.PersistentZdoId, out var pieceToUpdateList))
      {
        pieceToUpdateList = m_pieces.Select(x => x.GetZDO().m_uid).ToHashSet();
      }

      var itemsToRemove = new List<ZDO>();
      List<ZDOID>? foreignZdoIds = null;


      // if (m_pieces.Count != pieceToUpdateList.Count)
      // {
      //   LoggerProvider.LogDevDebounced("Piece count mismatch during force update");
      //   foreach (var pieceNv in m_pieces)
      //   {
      //     if (pieceNv == null) continue;
      //     var zdo = pieceNv.GetZDO();
      //     if (zdo == null || !zdo.IsValid())
      //     {
      //       if (zdo != null)
      //       {
      //         itemsToRemove.Add(zdo);
      //       }
      //       continue;
      //     }
      //
      //     if (pieceNv && m_prefabPieceDataItems.TryGetValue(pieceNv.gameObject, out var prefabPieceData))
      //     {
      //       if (prefabPieceData.IsBed)
      //       {
      //         UpdatePieceZdoPosition(zdo, vehiclePosition, prefabPieceData.IsBed);
      //         continue;
      //       }
      //       if (prefabPieceData.IsSwivelChild && TrySetSwivelPiecePosition(pieceNv))
      //       {
      //         continue;
      //       }
      //     }
      //
      //     SetPrefabWorldPosition(zdo, vehiclePosition);
      //   }
      // }


      foreach (var zdoId in pieceToUpdateList)
      {
        var zdo = ZDOMan.instance.GetZDO(zdoId);
        if (zdo == null || !zdo.IsValid())
        {
          if (zdo != null)
          {
            itemsToRemove.Add(zdo);
          }
          continue;
        }

        if (!IsPieceOfVehicle(zdo, Manager.PersistentZdoId))
        {
          (foreignZdoIds ??= new List<ZDOID>()).Add(zdoId);
          continue;
        }

        // NOTE: this might be a heavy task (alternatively we could use local dictionary)
        var nv = ZNetScene.instance.FindInstance(zdo);
        if (nv)
        {


          if (m_prefabPieceDataItems.TryGetValue(nv.gameObject, out var prefabPieceData))
          {
            if (prefabPieceData.IsBed)
            {
              UpdatePieceZdoPosition(zdo, vehiclePosition, prefabPieceData.IsBed);
              continue;
            }
            if (prefabPieceData.IsPortal)
            {
              var portalPos = nv.transform.position;
              MigratePortalSectorInZdoMan(zdo, portalPos);
              if (!m_portals.Contains(nv))
              {
                m_portals.Add(nv);
              }
              continue;
            }
            if (prefabPieceData.IsSwivelChild && TrySetSwivelPiecePosition(nv))
            {
              continue;
            }
          }
        }
        else
        {
          // nv is null (GameObject is currently unloaded!)
          // Check if this is a bed (has owner or spawn data):
          var pieceOffset = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
          var pieceWorldPos = vehiclePosition + transform.TransformDirection(pieceOffset);
          var isBed = zdo.GetLong(ZDOVars.s_owner) != 0 || zdo.GetString(ZDOVars.s_ownerName) != "";
          if (isBed && CanBedsUseActualWorldPosition)
          {
            zdo.SetPosition(pieceWorldPos);
            continue;
          }
        }

        SetPrefabWorldPosition(zdo, vehiclePosition);
      }

      RemoveForeignZdoIds(Manager.PersistentZdoId, pieceToUpdateList, foreignZdoIds);

      foreach (var swivelComponentBridge in m_swivelComponentBridgePieces)
      foreach (var swivelItemNetView in swivelComponentBridge.m_pieces)
      {
        var zdo = swivelItemNetView.GetZDO();
        if (zdo == null || !zdo.IsValid())
        {
          continue;
        }
        // NOTE: this might be a heavy task (alternatively we could use local dictionary)
        var nv = ZNetScene.instance.FindInstance(zdo);
        if (nv)
        {
          if (m_prefabPieceDataItems.TryGetValue(nv.gameObject, out var prefabPieceData))
          {
            if (prefabPieceData.IsBed)
            {
              UpdatePieceZdoPosition(zdo, vehiclePosition, prefabPieceData.IsBed);
              continue;
            }
            if (prefabPieceData.IsSwivelChild && TrySetSwivelPiecePosition(nv))
            {
              continue;
            }
          }
          else
          {
            LoggerProvider.LogDevDebounced($"SwivelComponent piece not in vehicle pieces {nv.name}");
          }
        }

        SetPrefabWorldPosition(zdo, vehiclePosition);
      }

      if (ZNetScene.instance)
      {
        foreach (var zdo in itemsToRemove)
        {
          var netViewToRemove = ZNetScene.instance.FindInstance(zdo);
          if (netViewToRemove)
          {
            LoggerProvider.LogDebugDebounced(
              $"invalid zdo found during ForceUpdateAllPiecePositions for piece {netViewToRemove.name}");
            m_pieces.Remove(netViewToRemove);
          }
        }
      }
    }

    public int DeduplicateVehiclePortals()
    {
      if (m_portals == null || m_portals.Count <= 1) return 0;

      var candidates = new List<VehiclePortalCandidate<ZNetView>>(m_portals.Count);
      for (var i = m_portals.Count - 1; i >= 0; i--)
      {
        var portalNv = m_portals[i];
        if (portalNv == null || !portalNv.IsValid())
        {
          m_portals.RemoveAt(i);
          continue;
        }

        var zdo = portalNv.GetZDO();
        if (zdo == null || !zdo.IsValid())
        {
          m_portals.RemoveAt(i);
          continue;
        }

        var localPos = zdo.GetVec3(VehicleZdoVars.MBPositionHash, portalNv.transform.localPosition);
        var tag = zdo.GetString(ZDOVars.s_tag);
        var stableId = ((long)zdo.m_uid.UserID << 32) | zdo.m_uid.ID;
        candidates.Add(new VehiclePortalCandidate<ZNetView>(
          portalNv,
          zdo.GetPrefab(),
          localPos,
          tag,
          stableId));
      }

      var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates);
      if (duplicates.Count == 0) return 0;

      var canDestroyZdo = ZNet.instance == null || ZNet.instance.IsServer();
      foreach (var dup in duplicates)
      {
        if (dup == null) continue;
        var zdo = dup.IsValid() ? dup.GetZDO() : null;
        m_portals.Remove(dup);
        m_pieces.Remove(dup);
        m_prefabPieceDataItems.Remove(dup.gameObject);

        if (zdo != null && zdo.IsValid())
        {
          if (ZDOMan.instance != null && ZDOMan.instance.m_portalObjects != null)
          {
            var sector = zdo.GetSectorIndex();
            if (ZDOMan.instance.m_portalObjects.TryGetValue(sector, out var list) && list != null)
            {
              list.Remove(zdo);
              if (list.Count == 0) ZDOMan.instance.m_portalObjects.Remove(sector);
            }
          }

          if (canDestroyZdo || zdo.IsOwner())
          {
            ZDOMan.instance?.DestroyZDO(zdo);
          }
        }

        if (ZNetScene.instance != null)
          ZNetScene.instance.Destroy(dup.gameObject);
        else
          Destroy(dup.gameObject);
      }

      if (ZDOMan.instance != null && ZDOMan.instance.m_portalObjects != null)
      {
        DeduplicatePortalObjectsInZdoMan();
      }

      LoggerProvider.LogWarning($"[VehiclePiecesController] Deduplicated {duplicates.Count} duplicate portal(s) on vehicle {PersistentZdoId}.");
      return duplicates.Count;
    }

    public static bool DeduplicatePortalObjectsInZdoMan()
    {
      if (ZDOMan.instance == null || ZDOMan.instance.m_portalObjects == null) return false;
      var changed = PortalDeduplicationCore.DeduplicatePortalObjectsMap(
        ZDOMan.instance.m_portalObjects,
        zdo => zdo != null && zdo.IsValid(),
        zdo => zdo.GetSectorIndex());
      if (changed)
      {
        ZDOMan.instance.SetDirtyPortals();
      }
      return changed;
    }

    public static (int removedPortals, bool cleanedPortalMap) DeduplicateAllPortalZdos()
    {
      var removedCount = 0;
      if (ZDOMan.instance != null && Game.instance != null)
      {
        var canDestroyAny = ZNet.instance == null || ZNet.instance.IsServer();
        var portalHashes = Game.instance.PortalPrefabHash;

        foreach (var kvp in m_allPieces)
        {
          if (kvp.Value == null || kvp.Value.Count <= 1) continue;

          var candidates = new List<VehiclePortalCandidate<ZDO>>();
          foreach (var zdoid in kvp.Value)
          {
            var zdo = ZDOMan.instance.GetZDO(zdoid);
            if (zdo == null || !zdo.IsValid()) continue;
            if (!portalHashes.Contains(zdo.GetPrefab())) continue;
            // Skip portals without an explicit local offset so newly placed portals
            // do not collapse into (0, 0, 0) and get mistakenly treated as duplicates.
            if (!zdo.GetVec3(VehicleZdoVars.MBPositionHash, out var localPos)) continue;
            var tag = zdo.GetString(ZDOVars.s_tag);
            var stableId = ((long)zdo.m_uid.UserID << 32) | zdo.m_uid.ID;
            candidates.Add(new VehiclePortalCandidate<ZDO>(
              zdo,
              zdo.GetPrefab(),
              localPos,
              tag,
              stableId));
          }

          if (candidates.Count <= 1) continue;

          var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates);
          foreach (var dupZdo in duplicates)
          {
            if (dupZdo == null || !dupZdo.IsValid()) continue;

            var nv = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(dupZdo) : null;
            if (nv != null)
            {
              if (ActiveInstances.TryGetValue(kvp.Key, out var controller) && controller != null)
              {
                controller.m_portals.Remove(nv);
                controller.m_pieces.Remove(nv);
                controller.m_prefabPieceDataItems.Remove(nv.gameObject);
              }
              if (ZNetScene.instance != null)
                ZNetScene.instance.Destroy(nv.gameObject);
              else
                Destroy(nv.gameObject);
            }

            if (canDestroyAny || dupZdo.IsOwner())
            {
              ZDOMan.instance.DestroyZDO(dupZdo);
            }

            kvp.Value.Remove(dupZdo.m_uid);
            removedCount++;
          }
        }

        // Remove duplicate list entries for the exact same ZDO in ZDOMan.m_portalObjects
        // without destroying distinct live portals that happen to share a world position cell.
        if (ZDOMan.instance.m_portalObjects != null)
        {
          var seenInSector = new HashSet<ZDOID>();
          foreach (var kvp in ZDOMan.instance.m_portalObjects)
          {
            var list = kvp.Value;
            if (list == null || list.Count <= 1) continue;
            seenInSector.Clear();

            for (var i = list.Count - 1; i >= 0; i--)
            {
              var zdo = list[i];
              if (zdo == null || !zdo.IsValid()) continue;
              if (!seenInSector.Add(zdo.m_uid))
              {
                list.RemoveAt(i);
                removedCount++;
              }
            }
          }
        }
      }

      var cleanedMap = DeduplicatePortalObjectsInZdoMan();
      return (removedCount, cleanedMap);
    }

    public void SyncVehiclePortals(Vector3 vehiclePosition)
    {
      if (m_portals == null || m_portals.Count == 0 || ZDOMan.instance == null) return;
      var portalObjects = ZDOMan.instance.GetPortals();
      if (portalObjects == null) return;

      var rootZdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : null;
      var isServer = ZNet.instance != null && ZNet.instance.IsServer();

      for (var i = m_portals.Count - 1; i >= 0; i--)
      {
        var portalNv = m_portals[i];
        if (portalNv == null || !portalNv.IsValid()) continue;
        var zdo = portalNv.GetZDO();
        if (zdo == null || !zdo.IsValid()) continue;
        if (!zdo.IsOwner() && !isServer) continue;

        var portalWorldPos = portalNv.transform.position;
        var portalWorldRot = portalNv.transform.rotation;
        var moved = (zdo.GetPosition() - portalWorldPos).sqrMagnitude >= 0.01f;

        // Migrate sector via MigratePortalSectorInZdoMan so oldSector != newSector
        // is detected and ZDOMan.m_portalObjects stays deduplicated across sectors.
        MigratePortalSectorInZdoMan(zdo, portalWorldPos);
        zdo.SetRotation(portalWorldRot);

        // Actively push portal and vehicle root to all peers if server when moved
        if (moved && isServer)
        {
          ZDOMan.instance.ForceSendZDO(zdo.m_uid);
          if (rootZdo != null)
          {
            ZDOMan.instance.ForceSendZDO(rootZdo.m_uid);
          }
        }
      }
    }

    public static void MigratePortalSectorInZdoMan(ZDO? zdo, Vector3 targetPos)
    {
      if (zdo == null || !zdo.IsValid() || ZDOMan.instance == null) return;
      var oldSector = zdo.GetSectorIndex();
      var newSector = ZoneSystem.GetSectorIndex(targetPos);
      // Valheim 1.0 updates sector membership inside ZDO.SetPosition; do not call
      // RemoveFromSector/AddToSector again afterwards or the ZDO can be double-inserted.
      zdo.SetPosition(targetPos);
      if (oldSector != newSector)
      {
        var isPortal = Game.instance != null && Game.instance.PortalPrefabHash.Contains(zdo.GetPrefab());
        if (isPortal && ZDOMan.instance.m_portalObjects != null)
        {
          if (ServerPieceSyncHelper.MigratePortalSectorEntry(ZDOMan.instance.m_portalObjects, zdo, newSector))
          {
            ZDOMan.instance.SetDirtyPortals();
          }
        }

        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          ZDOMan.instance.ZDOSectorInvalidated(zdo);
        }
      }
    }

    public void SyncAllTempPiecePositions(Vector3 vehiclePosition)
    {

      var convexHullBounds = convexHullComponent.GetConvexHullBounds(false);
      for (var index = 0; index < m_tempPieces.Count; index++)
      {
        var nv = m_tempPieces[index];
        if (!nv)
        {
          m_tempPieces.FastRemoveAt(ref index);
          continue;
        }
        var nvZdo = nv.GetZDO();

        if (nvZdo == null || !nvZdo.IsValid())
        {
          m_tempPieces.FastRemoveAt(ref index);
          continue;
        }

        var character = nv.GetComponent<Character>();
        var isPlayer = character != null && character.IsPlayer();

        // Players must never be evicted from m_tempPieces due to a transient bounds
        // mismatch during a force-move: their corrected ZDO position (below) will
        // land them outside the current hull bounds by design.
        if (!isPlayer)
        {
          var combinedBounds = GetCombinedColliderBoundsInPiece(nv.gameObject);

          // todo handle edge cases like if the temp piece is very close the vehicle.
          if (!convexHullBounds.Intersects(combinedBounds))
          {
            // do not remove the piece otherwise it mutates the current list.
            RemoveTempPiece(nv, false);
            m_tempPieces.FastRemoveAt(ref index);
            continue;
          }
        }

        if (character != null && (character.IsTeleporting() || character.IsDead()))
        {
          continue;
        }

        var position = nv.m_body != null ? nv.m_body.transform.position : nv.transform.position;

        if (character != null && isPlayer)
        {
          position = nvZdo.GetPosition();
          var zsync = nv.GetComponent<ZSyncTransform>();
          if (nv.m_body)
          {
            nv.m_body.position = position;
          }
          else
          {
            nv.transform.position = position;
          }

          if (zsync)
          {
            zsync.SyncNow();
          }
        }
        // Refresh the relative offset so it reflects where the piece actually is
        // on the ship right now, not just where it was when it first boarded.
        // freshOffset = current world pos - vehicle centre of mass.
        var freshOffset = position - vehiclePosition;
        nvZdo.Set(VehicleZdoVars.MBPositionHash, freshOffset);

        // Project the piece to its correct destination sector:
        // vehiclePosition is the new world position the vehicle ZDO was just stamped
        // to, so vehiclePosition + freshOffset is where this piece should be.
        var correctedWorldPos = vehiclePosition + freshOffset;

        if (Player.m_localPlayer != null && Player.m_localPlayer.m_nview == nv)
        {
          // Advance the streaming reference to the destination so the server does
          // not cull the local player's ZDO before the teleport fires.
          ZNet.instance.SetReferencePosition(correctedWorldPos);
        }

        // Write the destination sector into the ZDO instead of the stale current
        // world position, preventing the server from seeing this piece in a dead sector.
        nvZdo.SetPosition(correctedWorldPos);
      }
    }

    public bool TrySetSwivelPiecePosition(ZNetView nv)
    {
      var swivel = nv.GetComponentInParent<SwivelComponentBridge>();
      if (swivel != null)
      {
        var zdo = nv.GetZDO();
        if (zdo != null)
        {

          UpdatePieceZdoPosition(zdo, swivel.transform.position);
        }
        return true;
      }
      return false;
    }

    private double _nextForcedResyncUpdate = -1f;
    public static float forcedClientUpdateIntervalSeconds = 10f;

    /**
     * @warning this must only be called on the client
     */
    private void Client_UpdateAllPieces()
    {
      var isZdoOwner = IsPlayerOwner(m_zdo);
      if (Manager != null && !VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(Manager.IsRailVehicle, isZdoOwner))
      {
        return;
      }

      var zdoPosition = m_zdo!.GetPosition();
      var zdoSector = ZoneSystem.GetZone(zdoPosition);

      var currentSector = ZoneSystem.GetZone(m_syncRigidbody.position);
      m_sector = currentSector;

      var shouldUpdate = VehicleGlobalConfig.ForceShipOwnerUpdatePerFrame.Value || zdoSector != m_sector || Time.time >= _nextForcedResyncUpdate;
      if (shouldUpdate)
      {
        // Time.time is in seconds.
        _nextForcedResyncUpdate = Time.time + forcedClientUpdateIntervalSeconds;
        ForceUpdateAllPiecePositions();
      }
    }

    /// <summary>
    /// Abstract for this getter, coherces to false
    /// </summary>
    /// <returns></returns>
    private static bool IsPlayerOwner(ZDO? zdo)
    {
      return zdo != null && zdo.IsOwner();
    }

    /// <summary>
    /// Sets position based on a few flags.
    /// - CanUseActualPiecePosition is experimental will likely cause problems, but it aligns with other piece setting values. Allows for compatibility with mods like Planbuild https://github.com/sirskunkalot/PlanBuild
    /// </summary>
    /// <param name="zdo"></param>
    /// <param name="vehiclePosition"></param>
    private void UpdatePieceZdoPosition(ZDO zdo, Vector3 vehiclePosition, bool isBed = false)
    {
      if (zdo == null) return;
      if (!zdo.IsValid()) return;
      // Skip non-persistent and detached objects
      if (!zdo.Persistent) return;

      var go = ZNetScene.instance?.FindInstance(zdo);
      if (!go) return;
      if (!go.transform || !go.transform.IsChildOf(GetPiecesContainer()))
        return;

      if (zdo.m_prefab == PrefabNameHashes.LandVehicle)
      {
        // do not set position for vehicle. Instead keep in sync the relative position of it's parent.
        var newOffset = vehiclePosition - zdo.GetPosition();
        zdo.Set(VehicleZdoVars.MBPositionHash, newOffset);
      }
      else if (isBed && CanBedsUseActualWorldPosition || CanUseActualPiecePosition)
      {
        var pieceOffset = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        var rotatedOffset = transform.rotation * pieceOffset;
        zdo.SetPosition(vehiclePosition + rotatedOffset);
      }
      else
      {
        zdo.SetPosition(vehiclePosition);
      }
    }

    public static bool IsServerInstance()
    {
      return ServerPieceSyncHelper.ShouldRunServerPieceSync(ZNet.instance != null, ZNet.instance != null && ZNet.instance.IsServer());
    }

    public static bool IsDedicatedServerInstance()
    {
      if (ZNet.IsSinglePlayer) return false;
      return ZNet.instance != null && ZNet.instance.IsServer() && ZNet.instance.IsDedicated();
    }

    /*
     * This method IS important, but it also seems heavily related to causing the raft to disappear if it fails.
     *
     * - Apparently to get this working this method must also fire on the client & on server.
     *
     * - This method must fire when a zone loads, otherwise the items will be in a box position until they are renders.
     * - For larger ships, this can take up to 20 seconds. Yikes.
     *
     * Outside of this problem, this script repeatedly calls (but stays on a separate thread) which may be related to fps drop.
     */
    public static IEnumerator UpdatePiecesInEachSectorWorker()
    {
      LoggerProvider.LogDebug("UpdatePiecesInEachSectorWorker started");
      while (!IsServerInstance())
      {
        yield return new WaitForSeconds(1f);
      }

      while (IsServerInstance())
      {
        // m_allPieces is also indirectly updated/synced via MapPinSync which requests all vehicle zdos from the server
        if (m_allPieces.Keys.Count == 0)
        {
          yield return new WaitForSeconds(Math.Max(
            ModEnvironment.IsDebug ? 0.05f : 0.1f,
            VehicleGlobalConfig.ServerRaftUpdateZoneInterval
              .Value));
          continue;
        }
        yield return Server_SyncAllVehiclePiecesToVehiclePosition();
      }

      _dirtyPieceManifestVehicleIds.Clear();
      _dirtyPieceManifestFlushBuffer.Clear();
      LoggerProvider.LogDebug("UpdatePiecesInEachSectorWorker finished");
    }

    public static void SavePieceManifestToVehicleZdo(int vehiclePersistentId, ZDO? vehicleZdo)
    {
      if (vehiclePersistentId == 0 || vehicleZdo == null || !vehicleZdo.IsValid()) return;
      if (!vehicleZdo.IsOwner() && !IsServerInstance()) return;

      if (!m_allPieces.TryGetValue(vehiclePersistentId, out var pieces) || pieces == null)
      {
        vehicleZdo.Set(VehicleZdoVars.VehiclePieceZdoIds, VehiclePieceZdoManifestCore.Serialize(null));
        return;
      }

      var payload = VehiclePieceZdoManifestCore.Serialize(pieces);
      vehicleZdo.Set(VehicleZdoVars.VehiclePieceZdoIds, payload);
    }

    public static int HydratePieceManifestFromVehicleZdo(int vehiclePersistentId, ZDO? vehicleZdo)
    {
      if (vehiclePersistentId == 0 || vehicleZdo == null || !vehicleZdo.IsValid()) return 0;
      var payload = vehicleZdo.GetByteArray(VehicleZdoVars.VehiclePieceZdoIds);
      if (payload == null || payload.Length < VehiclePieceZdoManifestCore.HeaderBytes) return 0;

      if (!m_allPieces.TryGetValue(vehiclePersistentId, out var pieces) || pieces == null)
      {
        pieces = [];
        m_allPieces[vehiclePersistentId] = pieces;
      }

      return VehiclePieceZdoManifestCore.MergeInto(payload, pieces);
    }

    public static void FlushDirtyPieceManifests()
    {
      if (_dirtyPieceManifestVehicleIds.Count == 0 || ZdoWatchController.Instance == null) return;
      _dirtyPieceManifestFlushBuffer.Clear();
      foreach (var vehicleId in _dirtyPieceManifestVehicleIds)
      {
        _dirtyPieceManifestFlushBuffer.Add(vehicleId);
      }

      for (var i = 0; i < _dirtyPieceManifestFlushBuffer.Count; i++)
      {
        var vehicleId = _dirtyPieceManifestFlushBuffer[i];
        var vehicleZdo = ZdoWatchController.Instance.GetZdo(vehicleId);
        if (vehicleZdo == null || !vehicleZdo.IsValid()) continue;
        if (!vehicleZdo.IsOwner() && !IsServerInstance()) continue;
        SavePieceManifestToVehicleZdo(vehicleId, vehicleZdo);
        _dirtyPieceManifestVehicleIds.Remove(vehicleId);
      }

      _dirtyPieceManifestFlushBuffer.Clear();
    }

    /// <summary>
    /// Fast, O(portals) server-side sync that keeps every vehicle-attached portal ZDO in
    /// <see cref="ZDOMan.m_portalObjects"/> locked to its parent vehicle ZDO even when the
    /// vehicle is unloaded on the server or missing from <see cref="m_allPieces"/>.
    /// </summary>
    public static int Server_SyncAllPortalObjectsToVehicles()
    {
      if (ZDOMan.instance == null || ZDOMan.instance.m_portalObjects == null || ZdoWatchController.Instance == null)
        return 0;

      var portalObjects = ZDOMan.instance.m_portalObjects;
      if (portalObjects.Count == 0) return 0;

      // Snapshot before migrating so MigratePortalSectorInZdoMan can mutate m_portalObjects safely.
      _portalSyncBuffer.Clear();
      foreach (var kvp in portalObjects)
      {
        var list = kvp.Value;
        if (list == null) continue;
        for (var i = 0; i < list.Count; i++)
        {
          var zdo = list[i];
          if (zdo != null && zdo.IsValid())
          {
            _portalSyncBuffer.Add(zdo);
          }
        }
      }

      var updatedCount = 0;
      for (var i = 0; i < _portalSyncBuffer.Count; i++)
      {
        var portalZdo = _portalSyncBuffer[i];
        if (portalZdo == null || !portalZdo.IsValid()) continue;

        var parentId = portalZdo.GetInt(VehicleZdoVars.MBParentId, 0);
        if (!TeleportTargetTrackingCore.ShouldTrackVehiclePortal(parentId)) continue;

        var vehicleZdo = ZdoWatchController.Instance.GetZdo(parentId);
        if (vehicleZdo == null || !vehicleZdo.IsValid()) continue;

        Vector3? liveVehiclePos = null;
        var vehicleRotation = vehicleZdo.GetRotation();
        if (ZNetScene.instance != null)
        {
          var vehicleNv = ZNetScene.instance.FindInstance(vehicleZdo);
          if (vehicleNv != null && vehicleNv.IsValid())
          {
            if (vehicleNv.m_body != null)
            {
              liveVehiclePos = vehicleNv.m_body.position;
              vehicleRotation = vehicleNv.m_body.rotation;
            }
            else
            {
              liveVehiclePos = vehicleNv.transform.position;
              vehicleRotation = vehicleNv.transform.rotation;
            }
          }
        }

        var vehiclePos = ServerPieceSyncHelper.ResolveVehiclePosition(liveVehiclePos, vehicleZdo.GetPosition());
        var localPos = portalZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        var localRot = portalZdo.GetQuaternion(VehicleZdoVars.MBRotationHash, Quaternion.identity);
        var targetPos = ServerPieceSyncHelper.ResolvePieceTargetPosition(vehiclePos, vehicleRotation, localPos, useActualPiecePosition: true);
        var targetRot = vehicleRotation * localRot;

        var currentPos = portalZdo.GetPosition();
        var sectorChanged = ZoneSystem.GetZone(currentPos) != ZoneSystem.GetZone(targetPos);
        var decision = ServerPieceSyncHelper.EvaluatePieceSync(
          currentPos,
          targetPos,
          sectorChanged,
          portalZdo.IsOwner(),
          portalZdo.HasOwner(),
          vehicleZdo.IsOwner(),
          ZNet.IsSinglePlayer);

        if (!decision.ShouldUpdatePosition) continue;

        if (decision.ShouldClaimOwner)
        {
          portalZdo.SetOwner(ZDOMan.GetSessionID());
        }

        MigratePortalSectorInZdoMan(portalZdo, targetPos);
        portalZdo.SetRotation(targetRot);

        if (decision.ShouldForceSend)
        {
          ZDOMan.instance.ForceSendZDO(portalZdo.m_uid);
          ZDOMan.instance.ForceSendZDO(vehicleZdo.m_uid);
        }

        updatedCount++;
      }

      _portalSyncBuffer.Clear();
      return updatedCount;
    }

    public static IEnumerator UpdatePortalsInEachSectorWorker()
    {
      LoggerProvider.LogDebug("UpdatePortalsInEachSectorWorker started");
      while (!IsServerInstance())
      {
        yield return new WaitForSeconds(1f);
      }

      var wait = new WaitForSeconds(ServerPortalSyncIntervalSeconds);
      while (IsServerInstance())
      {
        Server_SyncAllPortalObjectsToVehicles();
        yield return wait;
      }

      LoggerProvider.LogDebug("UpdatePortalsInEachSectorWorker finished");
    }

    /// <summary>
    /// Should be called during physics update
    /// </summary>
    /// <returns></returns>
    internal float GetColliderBottom()
    {
      return OnboardCollider.bounds.min.y;
    }

    // freeze only if instance dne
    public static void AddInactiveTempPiece(ActivationPieceData activationPieceData)
    {
      if (ActiveInstances.TryGetValue(activationPieceData.vehicleId, out var activeInstance))
      {
        if (activeInstance && !activeInstance.IsInvalid())
        {
          activeInstance.AddTemporaryPiece(activationPieceData);
        }
        return;
      }

      AddPendingTempPiece(activationPieceData);
    }

    public static void AddInactivePiece(int id, ZNetView netView,
      VehiclePiecesController? instance, bool skipActivation = false)
    {
      if (!ValheimExtensions.IsCurrentGameHealthy())
      {
        return;
      }

      if (hasDebug)
        LoggerProvider.LogDebug($"addInactivePiece called with {id} for {netView.name}");

      if (instance != null)
      {
        instance.CancelInvoke(nameof(StartActivatePendingPieces));
      }

      if (instance != null && instance.isActiveAndEnabled)
      {
        if (ActiveInstances.TryGetValue(id, out var activeInstance) && activeInstance != null && activeInstance.isActiveAndEnabled && !activeInstance.IsInvalid())
        {
          activeInstance.ActivatePiece(netView);
          return;
        }
      }

      AddPendingPiece(id, netView, skipActivation);

      var wnt = netView.GetComponent<WearNTear>();
      if ((bool)wnt) wnt.enabled = false;

      if (!skipActivation && instance != null && ZNet.instance != null && !instance.IsInvalid())
        // This will queue up a re-run of ActivatePendingPieces if there are any
        instance.Invoke(nameof(StartActivatePendingPieces), 0.1f);
    }

/*
 * deltaMass can be positive or negative number
 */
    public void UpdateMass(ZNetView netView, bool isRemoving = false)
    {
      if (!netView)
      {
        if (hasDebug) LoggerProvider.LogDebug("NetView is invalid skipping mass update");
        return;
      }

      var piece = netView.GetComponent<Piece>();
      if (!piece)
      {
        if (hasDebug)
          LoggerProvider.LogDebug(
            "unable to fetch piece data from netViewPiece this could be a raft piece erroring.");
        return;
      }

      var pieceWeight = ComputePieceWeight(piece, isRemoving);

      if (isRemoving)
        ShipMass -= pieceWeight;
      else
        ShipMass += pieceWeight;
    }

    /// <summary>
    /// Small override for addition guards when rebuilding bounds
    /// </summary>
    public override void RequestBoundsRebuild()
    {
      if (!isActiveAndEnabled || ZNetView.m_forceDisableInit || !IsInitialPieceActivationComplete) return;

      base.RequestBoundsRebuild();
    }

#if DEBUG
    // todo experiment to send the generated mesh collider across the network bridge so all clients do not have to compute this.
    public void RPC_GenerateMeshCollider()
    {

    }
#endif

/*
 * this function must be used on additional and removal of items to avoid retaining item weight
 */
    private float ComputePieceWeight(Piece piece, bool isRemoving)
    {
      if (!(bool)piece) return 0f;

      var pieceName = piece.name;

      var baseMultiplier = 1f;
      /*
       * locally scaled pieces should have a mass multiplier.
       *
       * For now assuming everything is a rectangular prism L*W*H
       */
      if (piece.transform.localScale != new Vector3(1, 1, 1))
      {
        baseMultiplier = piece.transform.localScale.x *
                         piece.transform.localScale.y *
                         piece.transform.localScale.z;
        if (hasDebug)
          LoggerProvider.LogDebug(
            $"ValheimRAFT ComputeShipItemWeight() found piece that does not have a 1,1,1 local scale piece: {pieceName} scale: {piece.transform.localScale}, the 3d localScale will be multiplied by the area of this vector instead of 1x1x1");
      }

      // todo figure out hull weight like 20 wood per hull. Also calculate buoyancy from hull wood
      if (pieceName ==
          PrefabRegistryHelpers.GetPieceNameFromPrefab(PrefabNames
            .ShipHullCenterWoodPrefabName))
        return 20f;

      if (pieceName ==
          PrefabRegistryHelpers.GetPieceNameFromPrefab(PrefabNames
            .ShipHullCenterIronPrefabName))
        return 80f;

      if (pieceName.StartsWith(PrefabNames.HullRib_BaseName))
      {
        if (pieceName.Contains(HullMaterial.Iron)) return 720f;

        return 180f;
      }

      if (pieceName == "wood_floor_1x1") return 1f * baseMultiplier;

      /*
       * wood_log/wood_core may be split out to a lower ratio
       */
      if (pieceName.Contains("wood")) return MaterialWeight.Wood * baseMultiplier;

      if (pieceName.Contains("stone_"))
        return MaterialWeight.Stone * baseMultiplier;

      if (pieceName.Contains("blackmarble"))
        return MaterialWeight.BlackMarble * baseMultiplier;

      if (pieceName.Contains("blastfurnace") ||
          pieceName.Contains("charcoal_kiln") ||
          pieceName.Contains("forge") || pieceName.Contains("smelter"))
        return 20f * baseMultiplier;

      // default return is the weight of wood 1x1
      return 2f * baseMultiplier;
    }

    public void RemovePlayersFromBoat()
    {
      try
      {
        var players = Player.GetAllPlayers();
        foreach (var t in players.Where(t =>
                   (bool)t && t.transform.parent == transform))
          t.transform.SetParent(null);
      }
      catch (Exception e)
      {
        LoggerProvider.LogError("Error while removing player from boat.");
      }
    }

    public void DestroyVehicle()
    {
      RemovePlayersFromBoat();

      if (!CanDestroyVehicle(m_nview)) return;

      if (Manager != null && VehicleDeletionRPC.RequestDestroyEmptyVehicle(Manager, ZDOID.None))
      {
        return;
      }

      if (m_nview != null && m_nview.IsValid())
      {
        VehicleDeletionRPC.ClaimAndDestroyNetView(m_nview);
      }
      else if (gameObject)
      {
        Destroy(gameObject);
      }
    }

    public void AddPendingPieceToActiveVehicle(int vehicleId, ZNetView piece,
      bool skipActivation = false)
    {
      PendingPiecesState = PendingPieceStateEnum.Scheduled;
      if (_pendingPiecesCoroutine != null)
      {
        _newPendingPiecesQueue.Add(piece);
        _pendingPiecesDirty = true;
        return;
      }

      if (!m_pendingPieces.TryGetValue(vehicleId, out var list))
      {
        list = [];
        m_pendingPieces.Add(vehicleId, list);
      }

      list.Add(piece);
      _pendingPiecesDirty = true;


      if (!skipActivation && isActiveAndEnabled && piece != null &&
          piece.isActiveAndEnabled)
        // delegates to coroutine activation logic
        StartActivatePendingPieces();
    }

    private static void AddPendingTempPiece(ActivationPieceData activationPieceData)
    {
      ActiveInstances.TryGetValue(activationPieceData.vehicleId, out var activeVehicleInstance);

      if (!m_pendingTempPieces.ContainsKey(activationPieceData.vehicleId))
        m_pendingTempPieces.Add(activationPieceData.vehicleId, []);

      if (activeVehicleInstance == null)
      {
        m_pendingTempPieces[activationPieceData.vehicleId].Add(activationPieceData);
        return;
      }

      activeVehicleInstance.AddTemporaryPiece(activationPieceData);
    }

    private static void AddPendingPiece(int vehicleId, ZNetView piece, bool skipActivation = false)
    {
      ActiveInstances.TryGetValue(vehicleId, out var vehicleInstance);

      if (!m_pendingPieces.ContainsKey(vehicleId))
        m_pendingPieces.Add(vehicleId, []);

      if (vehicleInstance == null)
      {
        m_pendingPieces[vehicleId].Add(piece);
        return;
      }

      vehicleInstance.AddPendingPieceToActiveVehicle(vehicleId, piece, skipActivation);
    }

    public static void ActivateAllPendingPieces()
    {
      foreach (var pieceController in ActiveInstances)
        pieceController.Value.StartActivatePendingPieces();
    }

    internal static List<ZNetView>? GetShipActiveInstances(int? persistentId)
    {
      if (persistentId == null) return null;
      var hasSucceeded =
        m_pendingPieces.TryGetValue(persistentId.Value, out var list);

      return !hasSucceeded ? null : list;
    }

    /// <summary>
    /// Main method for starting the pending piece activation.
    /// - It will only allow 1 instance of itself to run
    /// - It will only run on Initialization state complete
    /// - It will only run if there are valid pieces to activate
    /// </summary>
    public void StartActivatePendingPieces()
    {
      // For debugging activation of raft
#if DEBUG
      if (!DEBUGAllowActivatePendingPieces) return;
#endif
      if (hasDebug)
        LoggerProvider.LogDebug(
          $"ActivatePendingPiecesCoroutine(): pendingPieces count: {m_pendingPieces.Count}");
      if (!CanActivatePendingPieces) return;

      if (Manager == null) return;

      // do not run if in a Pending or Created state or if no pending pieces
      if (BaseVehicleInitState != InitializationState.Complete &&
          GetCurrentPendingPieces()?.Count == 0) return;

      if (_pendingPiecesCoroutine == null)
      {
        _pendingPiecesCoroutine =
          StartCoroutine(nameof(ActivatePendingPiecesCoroutine));
      }
    }

    public void OnActivatePendingPiecesComplete(
      PendingPieceStateEnum pieceStateEnum,
      string message = "")
    {
      _pendingPiecesCoroutine = null;
      PendingPiecesState = pieceStateEnum;
      PendingPiecesTimer.Reset();

      if (pieceStateEnum == PendingPieceStateEnum.Complete)
      {
        SavePieceManifestToVehicleZdo(PersistentZdoId, m_zdo);
        if (!IsInitialPieceActivationComplete)
        {
          IsInitialPieceActivationComplete = true;
          // as a safety measure calling this will prevent collisions if any piece was delayed in activation.
          ForceRebuildBounds();
        }
        else
        {
          // Should be called after activation completes provided there is no reset
          RequestBoundsRebuild();
        }
      }

      if (pieceStateEnum == PendingPieceStateEnum.ForceReset)
        InitializationTimer.Reset();
      else
        InitializationTimer.Stop();


      if (pieceStateEnum == PendingPieceStateEnum.Failure)
        LoggerProvider.LogWarning(
          $"ActivatePendingPieces did not complete correctly. Reason: {message}");
    }

    public void OnStartActivatePendingPieces()
    {
      PendingPiecesState = PendingPieceStateEnum.Running;
      PendingPiecesTimer.Restart();
    }

    public IEnumerator ActivatePendingPiecesCoroutine()
    {
      if (BaseVehicleInitState !=
          InitializationState.Complete)
      {
        _pendingPiecesCoroutine = null;
        yield break;
      }

      OnStartActivatePendingPieces();

      var persistentZdoId = PersistentZdoId;
      if (persistentZdoId == 0)
      {
        OnActivatePendingPiecesComplete(PendingPieceStateEnum.Failure,
          "No persistentID found on Vehicle instance");
        yield break;
      }

      var currentPieces = GetShipActiveInstances(persistentZdoId);

      if (currentPieces == null || currentPieces.Count == 0)
      {
        OnActivatePendingPiecesComplete(PendingPieceStateEnum.Complete);
        yield break;
      }

      // Does not care about conditionals are first run
      do
      {
        yield return null;

        if (Manager?.m_nview == null)
        {
          // NetView somehow unmounted;
          OnActivatePendingPiecesComplete(PendingPieceStateEnum.ForceReset);
          _pendingPiecesCoroutine = null;
          yield break;
        }

        _pendingPiecesDirty = false;

        if (currentPieces == null && _newPendingPiecesQueue.Count == 0) continue;
        // Process each pending piece, yielding periodically to avoid frame spikes
        foreach (var piece in currentPieces.ToList())
          // Activate each piece (e.g., instantiate or enable)
          ActivatePiece(piece);

        // Clear processed items and add any newly queued items
        currentPieces?.Clear();
        if (_newPendingPiecesQueue.Count <= 0) continue;
        currentPieces ??= [];
        currentPieces.AddRange(_newPendingPiecesQueue);
        _newPendingPiecesQueue.Clear();
        _pendingPiecesDirty = true; // Mark dirty to re-run coroutine
      } while
        (_pendingPiecesDirty); // Loop if new items were added during this run

      ActivateTempPieces();
      DeduplicateVehiclePortals();

      OnActivatePendingPiecesComplete(PendingPieceStateEnum.Complete);
    }

    /// <summary>
    /// A bit heavy for iteration, likely better than raycast logic, allows for accurately detecting if in vehicle area. But it could be inaccurate since the point is not technically a part of the pieces list.
    /// </summary>
    /// - Used for fires and other Effects Area logic which requires movement support for static struct of bounds.
    public static bool IsPointWithin(Vector3 p,
      out VehiclePiecesController? controller)
    {
      controller = null;
      foreach (var instance in ActiveInstances.Values)
        if (instance != null && instance.OnboardCollider != null && instance.OnboardCollider.bounds.Contains(p))
        {
          controller = instance;
          return true;
        }

      return false;
    }

    public static bool IsPointWithinEffectsArea(Vector3 p, out EffectArea? effectArea)
    {
      effectArea = null;
      if (!IsPointWithin(p, out var piecesController))
      {
        return false;
      }

      if (piecesController == null) return false;

      var matchingInstance =
        piecesController.m_vehicleBurningEffectAreas.Values.FirstOrDefault(
          x =>
          {
            if (x != null && x.m_collider != null && x.m_collider.bounds.Contains(p)) return true;
            return false;
          });

      if (matchingInstance != null)
      {
        effectArea = matchingInstance;
        return true;
      }

      return false;
    }

    /// <summary>
    /// Way to check if within PieceController
    /// </summary>
    /// <summary>May be cleaner than an out var approach. This is experimental syntax. Does not match other patterns yet. </summary>
    /// <param name="objTransform"></param>
    /// <param name="controller"></param>
    /// <returns></returns>
    public static bool
      IsWithin(Transform objTransform, out VehiclePiecesController controller)
    {
      controller = objTransform.transform.root
        .GetComponent<VehiclePiecesController>();
      return controller != null;
    }

    /// <summary>
    /// Makes the player no longer attached to the vehicleship
    /// </summary>
    /// <param name="source"></param>
    /// <param name="bvc"></param>
    public static void RemoveDynamicParentForVehicle(ZNetView source)
    {
      if (!source.isActiveAndEnabled)
      {
        LoggerProvider.LogDebug("Player source Not active");
        return;
      }

      // todo confirm calling this will do nothing if they do not exist.
      source.m_zdo.RemoveInt(VehicleZdoVars.TempPieceParentId);
      source.m_zdo.RemoveVec3(VehicleZdoVars.MBPositionHash);
    }

    /// <summary>
    /// Makes the Character/Player/Vehicle/Cart associated with the parent vehicle ship, if they spawn near the active vehicle they are move there during initial activation spot.
    /// </summary>
    /// <param name="netView"></param>
    /// <param name="vehiclePiecesController"></param>
    /// <returns></returns>
    public static bool AddTempPieceProperties(ZNetView netView,
      VehiclePiecesController vehiclePiecesController)
    {
      if (netView == null) return false;
      if (!netView.isActiveAndEnabled)
      {
        LoggerProvider.LogDebug("Player source Not active");
        return false;
      }

      if (vehiclePiecesController == null || vehiclePiecesController.m_localRigidbody == null) return false;

      netView.m_zdo.Set(VehicleZdoVars.TempPieceParentId, vehiclePiecesController.PersistentZdoId);
      netView.m_zdo.Set(VehicleZdoVars.MBPositionHash,
        netView.transform.position - vehiclePiecesController.m_localRigidbody.worldCenterOfMass);
      return true;
    }

    public static bool AddTempParent(ZNetView netView, GameObject target)
    {
      var bvc = target.GetComponentInParent<VehiclePiecesController>();
      if (bvc == null) return false;
      return AddTempPieceProperties(netView, bvc);
    }

    public static int GetParentVehicleId(ZNetView netView)
    {
      if (!netView) return 0;

      return netView.GetZDO()?.GetInt(VehicleZdoVars.TempPieceParentId) ??
             0;
    }

    public static Vector3 GetDynamicParentOffset(ZNetView netView)
    {
      if (!netView) return Vector3.zero;

      return netView.m_zdo?.GetVec3(VehicleZdoVars.MBPositionHash,
               Vector3.zero) ??
             Vector3.zero;
    }

    public void InitAnchorComponent(
      VehicleAnchorMechanismController anchorComponent)
    {
      if (anchorComponent.MovementController == null &&
          MovementController != null)
        anchorComponent.MovementController = MovementController;

      anchorComponent.TryGuardAgainstAnchorSyncIssues();
    }
    /// <summary>
    /// Binds the Movement to the anchor components and allows for the anchor hotkeys to toggle all anchors on the ship
    /// </summary>
    /// <param name="anchorState"></param>
    public void UpdateAnchorState(AnchorState anchorState)
    {
      if (lastAnchorState == anchorState)
      {
        return;
      }

      var isLandVehicle = MovementController != null && MovementController.Manager is
      {
        IsLandVehicle: true
      };


      var currentWheelStateText = VehicleAnchorMechanismController.GetCurrentStateTextStatic(anchorState, isLandVehicle);
      foreach (var anchorComponent in m_anchorMechanismComponents)
      {
        if (anchorComponent == null) continue;
        if (!AnchorStateHelper.ShouldApplyVehicleAnchorStateToComponent(
              anchorState == AnchorState.Recovered,
              anchorComponent.currentState == AnchorState.Reeling))
        {
          continue;
        }

        if (anchorState != anchorComponent.currentState)
          anchorComponent.UpdateAnchorState(anchorState, currentWheelStateText);
      }

      if (_steeringWheelPiece)
      {
        _steeringWheelPiece.UpdateSteeringHoverMessage(anchorState, currentWheelStateText);
      }

      lastAnchorState = anchorState;
    }

    /// <summary>
    /// Removes all boundary chunk data from the vehicle. Allowing default behavior
    /// </summary>
    public void ClearAllBoundaryChunkData()
    {
      if (!Player.m_localPlayer) return;
      if (!m_nview || !VehicleConfigSync)
      {
        Player.m_localPlayer.Message(MessageHud.MessageType.Center,
          "$valheim_vehicles_shared_clear_failure");
        return;
      }

      var currentChunkData = ReadChunkBoundsData(m_nview.GetZDO());
      var chunkCount = currentChunkData.Count;
      if (chunkCount == 0)
      {
        Player.m_localPlayer.Message(MessageHud.MessageType.Center,
          "$valheim_vehicles_shared_clear_failure");
        return;
      }

      TryWriteChunkBoundsData([]);
      UpdateChunkBoundsData(true);

      var hullRevision = GetHullRevision();
      var hullData = GetHullData();
      if (hullData == null) return;

      VehicleConfigSync.SendSyncBounds(hullRevision, hullData);
      Player.m_localPlayer.Message(MessageHud.MessageType.Center,
        $"$valheim_vehicles_shared_clear_success chunks:<{chunkCount}>");
    }

    public void TryWriteChunkBoundsData(HashSet<VehicleChunkSizeData>? currentData)
    {
      if (m_nview == null) return;
      if (!m_nview.HasOwner())
      {
        m_nview.ClaimOwnership();
      }
      if (!m_nview.IsOwner()) return;
      var zdo = m_nview.GetZDO();
      if (zdo == null) return;

      // always ensure we do not lose data
      currentData ??= ReadChunkBoundsData(zdo);

      var stream = new MemoryStream();
      var writer = new BinaryWriter(stream);

      writer.Write(VersionedConfigUtil.GetDynamicMinorVersionKey());

      // size must be read first to determine number of iterations
      var size = currentData.Count;
      writer.Write(size);

      foreach (var vehicleChunkSizeData in currentData)
      {
        // this auto writes 3 values when in vector3 format
        writer.Write(vehicleChunkSizeData.position.ToVector3());
        writer.Write(vehicleChunkSizeData.chunkSize);
      }

      zdo.Set(VehicleZdoVars.VehicleChunkBounds, stream.ToArray());

      if (!VehicleConfigSync) return;

      var hullRevision = GetHullRevision();
      var hullData = GetHullData();
      if (hullData == null) return;
      VehicleConfigSync.SendSyncBounds(hullRevision, hullData);
    }

    /// <summary>
    /// Reader and writter must always have same order for readingbytes and any changes to structure will cause a breaking change to how things are parsed.
    /// </summary>
    /// <param name="zdo"></param>
    /// <returns></returns>
    public static HashSet<VehicleChunkSizeData> ReadChunkBoundsData(ZDO zdo)
    {
      var byteArray = zdo.GetByteArray(VehicleZdoVars.VehicleChunkBounds);
      if (byteArray == null || byteArray.Length == 0)
      {
        LoggerProvider.LogDebug($"ReadChunkBoundsData as no byte or empty array. <{byteArray}>");
        return [];
      }
      var stream = new MemoryStream(byteArray);
      if (!stream.CanRead)
      {
        LoggerProvider.LogDebug("ReadChunkBoundsData stream cannot be read");
        return [];
      }
      var reader = new BinaryReader(stream);
      var version = reader.ReadString();

#if DEBUG
      LoggerProvider.LogDebug($"ReadChunkBoundsData version: {version}");
#endif

      var size = reader.ReadInt32();
      if (size == 0) return [];

      var output = new HashSet<VehicleChunkSizeData>();

      for (var i = 0; i < size; i++)
      {
        var position = new SerializableVector3(reader.ReadVector3());
        var chunkSize = reader.ReadInt32();
        var chunkData = new VehicleChunkSizeData
        {
          position = position,
          chunkSize = chunkSize
        };
        output.Add(chunkData);
      }

      return output;
    }

    /// <summary>
    /// Must be owner
    /// </summary>
    /// <param name="pendingChunkData"></param>
    public void RemoveChunkBoundsData(VehicleChunkSizeData? pendingChunkData)
    {
      if (m_nview == null) return;
      if (!m_nview.HasOwner())
      {
        m_nview.ClaimOwnership();
      }
      if (!m_nview.IsOwner()) return;

      var zdo = m_nview.GetZDO();
      if (zdo == null) return;
      var currentData = ReadChunkBoundsData(zdo);
      if (pendingChunkData.HasValue) currentData.RemoveWhere(x => x.position.Equals(pendingChunkData.Value.position));
      TryWriteChunkBoundsData(currentData);
    }

    public void AddChunkBoundsData(VehicleChunkSizeData data)
    {
      if (m_nview == null) return;
      if (!m_nview.HasOwner())
      {
        m_nview.ClaimOwnership();
      }
      if (!m_nview.IsOwner()) return;
      var zdo = m_nview.GetZDO();
      if (zdo == null) return;

      var currentData = ReadChunkBoundsData(zdo);
      currentData.Add(data);
      TryWriteChunkBoundsData(currentData);
    }

    public void UpdateChunkBoundsData(bool canRebuildBounds)
    {
      if (m_nview == null) return;
      var zdo = m_nview.GetZDO();
      if (zdo == null) return;

      // Regenerate boundary constraint mesh if pieces were added/removed
      HullBoundaryConstraint.Clear();
      HullBoundaryConstraint.SetChunkSizeDataItems(ReadChunkBoundsData(zdo));
      HullBoundaryConstraint.UpdateAllBoundaryPoints();

      // Generate boundary constrain mesh now.
      TryGenerateBoundaryConstraintMesh();

      if (canRebuildBounds)
      {
        ForceRebuildBounds();
      }
    }

    /**
     * A cached getter for sail size. Cache invalidates when a piece is added or removed
     *
     * This method calls so frequently outside of the scope of ValheimRaftPlugin.Instance so the Config values cannot be fetched for some reason.
     */
    public float GetTotalSailArea(bool forceUpdate = false)
    {
      if (!forceUpdate)
      {
        if (cachedTotalSailArea > -1 ||
            m_mastPieces.Count == 0 && m_sailPieces.Count == 0)
          return cachedTotalSailArea;
      }

      cachedTotalSailArea = 0;
      customSailsArea = 0;
      numberOfTier1Sails = 0;
      numberOfTier2Sails = 0;
      numberOfTier3Sails = 0;
      numberOfTier4Sails = 0;

      foreach (var mMastPiece in m_mastPieces.ToList())
      {
        // prevent NRE from occuring if destroying the mastPiece but it still exists
        if (!mMastPiece)
        {
          m_mastPieces.Remove(mMastPiece);
          continue;
        }

        if (mMastPiece.name.StartsWith(PrefabNames.Tier1RaftMastName))
        {
          ++numberOfTier1Sails;
          var multiplier = PropulsionConfig.SailTier1Area.Value;
          cachedTotalSailArea += multiplier;
        }
        else if (mMastPiece.name.StartsWith(PrefabNames.Tier2RaftMastName))
        {
          ++numberOfTier2Sails;
          var multiplier = PropulsionConfig.SailTier2Area.Value;
          cachedTotalSailArea += multiplier;
        }
        else if (mMastPiece.name.StartsWith(PrefabNames.Tier3RaftMastName))
        {
          ++numberOfTier3Sails;
          var multiplier = PropulsionConfig.SailTier3Area.Value;
          cachedTotalSailArea += multiplier;
        }
        else if (mMastPiece.name.StartsWith(PrefabNames.Tier4RaftMastName))
        {
          ++numberOfTier4Sails;
          var multiplier = PropulsionConfig.SailTier4Area.Value;
          cachedTotalSailArea += multiplier;
        }
      }

      var sailComponents = GetComponentsInChildren<SailComponent>();
      if (sailComponents.Length != 0)
      {
        foreach (var sailComponent in sailComponents)
          if ((bool)sailComponent)
            customSailsArea += sailComponent.GetSailArea();

        if (hasDebug) LoggerProvider.LogDebug($"CustomSailsArea {customSailsArea}");
        var multiplier = PropulsionConfig.SailCustomAreaTier1Multiplier.Value;
        cachedTotalSailArea +=
          customSailsArea * Mathf.Max(0.1f,
            multiplier);
      }

      return cachedTotalSailArea;
    }

    public float GetSailingForce()
    {
      if (cachedSailForce >= 0f)
      {
        return cachedSailForce;
      }

      var area = Mathf.Max(GetTotalSailArea(), 0f);
      var mpFactor = Mathf.Clamp01(PropulsionConfig.SailingMassPercentageFactor.Value);
      var speedCapMultiplier =
        PropulsionConfig.SpeedCapMultiplier.Value;
      var surfaceArea = speedCapMultiplier * area;
      var maxSpeed = Mathf.Min(PhysicsConfig.MaxLinearVelocity.Value, PropulsionConfig.MaxSailSpeed.Value);
      var massToPush = Mathf.Max(1f, TotalMass * mpFactor);

      // EXPERIMENTAL: surfaceArea/massToPush alone saturates to Clamp01=1 (maxSpeed) with very
      // few sails, because sail area and ship mass tend to scale together as ships grow, so the
      // ratio barely changes between a small ship and a much larger one - it never produces real
      // diminishing returns, just a near-linear ramp straight to the MaxSailSpeed failsafe. This
      // drives the curve off raw area instead (massToPush is a softer sqrt dampener here) and
      // saturates asymptotically toward the separate, tunable SailForceRealismCap.
      var effectiveArea = surfaceArea / Mathf.Sqrt(massToPush);
      var saturationConstant = Mathf.Max(0.01f, PropulsionConfig.SailForceSaturationConstant.Value);
      var t = effectiveArea / (effectiveArea + saturationConstant);
      var realismCap = PropulsionConfig.SailForceRealismCap.Value;
      var lerpedSailForce = Mathf.Min(maxSpeed, Mathf.Lerp(0f, realismCap, t));
      return lerpedSailForce;
    }

    public static void InitZdo(ZDO? zdo)
    {
      if (zdo == null || !zdo.IsValid() || zdo.m_uid == ZDOID.None) return;

      if (zdo.m_prefab ==
          PrefabNames.WaterVehicleShip.GetStableHashCode()) return;

      var id = GetParentID(zdo);
      if (id != 0)
      {
        if (!m_allPieces.TryGetValue(id, out var list))
        {
          list = [];
          m_allPieces.Add(id, list);
        }

        if (list.Add(zdo.m_uid))
        {
          _dirtyPieceManifestVehicleIds.Add(id);
        }
      }

      var cid = zdo.GetInt(VehicleZdoVars.TempPieceParentId);
      if (cid != 0)
      {
        if (!m_dynamicObjects.TryGetValue(cid, out var objectList))
        {
          objectList = new List<ZDOID>();
          m_dynamicObjects.Add(cid, objectList);
        }

        objectList.Add(zdo.m_uid);
      }
    }

    public static void RemoveZDO(ZDO zdo)
    {
      if (zdo.m_prefab ==
          PrefabNames.WaterVehicleShip.GetStableHashCode() || zdo.m_prefab == PrefabNames.LandVehicle.GetStableHashCode()) return;

      var id = GetParentID(zdo);

      if (id != 0 && m_allPieces.TryGetValue(id, out var hashSet))
      {
        if (hashSet.Remove(zdo.m_uid))
        {
          _dirtyPieceManifestVehicleIds.Add(id);
        }
        itemsRemovedDuringWait = true;
      }

      var cid = zdo.GetInt(VehicleZdoVars.TempPieceParentId);
      if (cid != 0)
      {
        if (!m_dynamicObjects.TryGetValue(cid, out var objectList))
        {
          m_dynamicObjects.Remove(cid);
        }
        else
        {
          objectList.Remove(zdo.m_uid);
        }

        itemsRemovedDuringWait = true;
      }
    }

    public static int GetParentID(ZDO zdo)
    {
      var id = zdo.GetInt(VehicleZdoVars.MBParentId);
      if (id == 0)
      {
        var zdoid = zdo.GetZDOID(VehicleZdoVars.MBParentHash);
        if (zdoid != ZDOID.None)
        {
          // This is likely not hit anymore as MBParentHash is not used.
          LoggerProvider.LogDebug($"ZDO ID Hash hit for zdoid {zdo.m_uid.ToString()}");
          var zdoparent = ZDOMan.instance.GetZDO(zdoid);
          id = zdoparent == null
            ? ZdoUtils.ZdoIdToId(zdoid)
            : ZdoWatchController.Instance.GetOrCreatePersistentID(zdoparent);
          zdo.Set(VehicleZdoVars.MBParentId, id);
        }
      }

      return id;
    }

    /// <summary>
    /// Guards registry iteration against stale ZDOIDs. A ZDOID that outlives its object can resolve to an unrelated ZDO (tree, LocationProxy, etc.) which must never be moved to the vehicle.
    /// </summary>
    public static bool IsPieceOfVehicle(ZDO? zdo, int vehiclePersistentId)
    {
      if (zdo == null || !zdo.IsValid() || vehiclePersistentId == 0) return false;
      return zdo.GetInt(VehicleZdoVars.MBParentId, 0) == vehiclePersistentId;
    }

    /// <summary>
    /// Same guard as <see cref="IsPieceOfVehicle"/> but for dynamic objects which use TempPieceParentId.
    /// </summary>
    public static bool IsTempPieceOfVehicle(ZDO? zdo, int vehiclePersistentId)
    {
      if (zdo == null || !zdo.IsValid() || vehiclePersistentId == 0) return false;
      return zdo.GetInt(VehicleZdoVars.TempPieceParentId, 0) == vehiclePersistentId;
    }

    public static bool TryInitTempPiece(ZNetView netView)
    {
      if (netView == null) return false;
      var zdo = netView.GetZDO();
      if (zdo == null) return false;

      var tempPieceParentId = zdo.GetInt(VehicleZdoVars.TempPieceParentId);
      if (tempPieceParentId == 0)
      {
        return false;
      }
      var tempPieceLocalPosition = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
      if (tempPieceLocalPosition == Vector3.zero)
      {
        LoggerProvider.LogDebug($"Possible issue with temp piece {netView.name} It has no local position. Meaning it likely was not saved correctly.");
      }

      var tempPiece = new ActivationPieceData(netView, tempPieceParentId, tempPieceLocalPosition);
      AddInactiveTempPiece(tempPiece);

      return true;
    }

    /// <summary>
    /// A Method meant to be called in ActivatePendingPieceCoroutine. This must always be run after all pending ship pieces are activated to allow the vehicle to align properly.
    /// </summary>
    public void ActivateTempPieces()
    {
      if (Manager == null) return;
      if (!m_pendingTempPieces.TryGetValue(Manager.PersistentZdoId, out var pendingTempPiecesList))
      {
        LoggerProvider.LogDebug($"No temp pieces found for vehicle {Manager.PersistentZdoId}");
        return;
      }

      foreach (var activationPieceData in pendingTempPiecesList)
      {
        if (activationPieceData.netView == null) continue;
        if (activationPieceData.vehicleId != Manager.PersistentZdoId)
        {
          LoggerProvider.LogError($"VehicleId of temp piece {activationPieceData.gameObject.name} vehicleId: {activationPieceData.vehicleId} is not equal to currently activating vehicle {Manager.PersistentZdoId}");
          continue;
        }
        if (hasDebug)
        {
          LoggerProvider.LogDebug($"VehicleId of temp piece {activationPieceData.gameObject.name} activated");
        }
        AddTemporaryPiece(activationPieceData);
      }

      pendingTempPiecesList.Clear();
    }

    public static void RemoveVehicleDataFromZdo(ZDO zdo)
    {
      // main parenting logic.
      zdo.RemoveInt(VehicleZdoVars.MBParentId);

      // this is likely not being used
      zdo.RemoveQuaternion(VehicleZdoVars.MBRotationHash);

      // important for relative position.
      zdo.RemoveVec3(VehicleZdoVars.MBPositionHash);
      zdo.RemoveVec3(VehicleZdoVars.MBRotationVecHash);
    }

    /// <summary>
    /// Moves ALL ZDOs that belong to a vehicle to a new world position purely via ZDO
    /// calls — no live transforms required. Safe to call even if the vehicle GameObject
    /// has been unloaded/GC'd during an async zone-load wait.
    ///
    /// Also freezes every onboard character (kinematic + zero velocity) and returns a
    /// dictionary mapping each character's ZNetView to the world position they should be
    /// moved to after the zone finishes loading.  The caller is responsible for actually
    /// moving those bodies and unfreezing them once the zone is ready.
    ///
    /// OFFSET CONVENTIONS:
    ///   Persistent pieces  — MBPositionHash is localPosition relative to vehicle origin.
    ///                        destPos = newVehiclePos + localOffset.
    ///   Dynamic objects    — MBPositionHash is (worldPos - worldCenterOfMass), set by
    ///                        AddTempPieceProperties and refreshed in ForceUpdateAllPiecePositions.
    ///                        We re-compute from the live transform here for accuracy, falling
    ///                        back to the stored value if the netview is no longer alive.
    ///   Players            — NOT in m_dynamicObjects (AddTemporaryPiece skips properties for
    ///                        players). They are only in the instance m_tempPieces list, which
    ///                        is passed in directly.
    /// </summary>
    /// <param name="persistentId">Vehicle persistent ZDO id.</param>
    /// <param name="newVehiclePos">New world position for the vehicle origin.</param>
    /// <param name="vehicleBodyPos">Current world position of the vehicle rigidbody (before move).</param>
    /// <param name="liveTempPieces">Instance m_tempPieces list — covers players and any objects
    ///   that were added without going through InitZdo (e.g. local player).</param>
    /// <returns>Map of ZNetView → destination world position for every onboard character,
    ///   to be applied to physics bodies after the zone loads.</returns>
    /// <summary>
    /// Updates all piece ZDOs and character positions when teleporting a vehicle.
    /// Calculates relative offsets and applies them to the new vehicle position.
    /// </summary>
    /// <param name="persistentId">The vehicle's persistent ZDO ID</param>
    /// <param name="newVehiclePos">The destination position for the vehicle</param>
    /// <param name="vehicleCurrentPos">Current ZDO position of the vehicle (authoritative source of truth)</param>
    /// <param name="liveTempPieces">List of live temporary pieces (players, etc.)</param>
    /// <returns>Dictionary mapping ZNetViews to their destination positions</returns>
    public static Dictionary<ZNetView, Vector3> StampAllVehicleZdosToPosition(
      int persistentId,
      Vector3 newVehiclePos,
      Vector3 vehicleCurrentPos,
      List<ZNetView>? liveTempPieces)
    {
      var characterDestinations = new Dictionary<ZNetView, Vector3>();
      if (ZDOMan.instance == null) return characterDestinations;

      // -----------------------------------------------------------------------
      // 1. Persistent pieces (hull, furniture, etc.)
      //    MBPositionHash = localPosition relative to vehicle origin.
      // -----------------------------------------------------------------------
      if (m_allPieces.TryGetValue(persistentId, out var pieceZdoIds))
      {
        var zdoIdsToRemove = new List<ZDOID>();

        foreach (var zdoId in pieceZdoIds)
        {
          var zdo = ZDOMan.instance.GetZDO(zdoId);
          if (zdo == null || !zdo.IsValid())
          {
            continue;
          }

          if (!IsPieceOfVehicle(zdo, persistentId))
          {
            zdoIdsToRemove.Add(zdoId);
            continue;
          }

          var localOffset = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
          // Valheim 1.0 updates the sector from each ZDO's position in SetPosition.
          zdo.SetPosition(newVehiclePos + localOffset);
        }


        foreach (var zdoId in zdoIdsToRemove)
        {
          pieceZdoIds.Remove(zdoId);
        }
      }

      // -----------------------------------------------------------------------
      // 2. Dynamic objects registered via InitZdo (animals, carts, non-player
      //    temp pieces). MBPositionHash = worldPos - worldCenterOfMass.
      //    We re-derive from the live netview when available for accuracy.
      // -----------------------------------------------------------------------
      if (m_dynamicObjects.TryGetValue(persistentId, out var dynamicZdoIds))
      {
        for (var i = dynamicZdoIds.Count - 1; i >= 0; i--)
        {
          var zdoid = dynamicZdoIds[i];
          var zdo = ZDOMan.instance?.GetZDO(zdoid);
          if (!IsTempPieceOfVehicle(zdo, persistentId))
          {
            dynamicZdoIds.RemoveAt(i);
            continue;
          }

          // Prefer live transform for an accurate current offset.
          Vector3 relativeOffset;
          var nv = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
          if (nv != null)
          {
            relativeOffset = nv.transform.position - vehicleCurrentPos;
          }
          else
          {
            relativeOffset = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
          }

          var destPos = newVehiclePos + relativeOffset;
          zdo.Set(VehicleZdoVars.MBPositionHash, relativeOffset);
          zdo.SetPosition(destPos);

          // Freeze character bodies and record their destination.
          if (nv != null)
          {
            var character = nv.GetComponent<Character>();
            if (character != null && character.m_body != null)
            {
              if (!character.m_body.isKinematic)
              {
                character.m_body.linearVelocity = Vector3.zero;
                character.m_body.angularVelocity = Vector3.zero;
                character.m_body.isKinematic = true;
              }
              characterDestinations[nv] = destPos;
            }
          }
        }
      }

      // -----------------------------------------------------------------------
      // 3. Live temp pieces — covers players (who skip AddTempPieceProperties)
      //    and any other objects that never went through InitZdo.
      //    Offset = worldPos - vehicleCurrentPos (consistent with dynamic objects).
      // -----------------------------------------------------------------------
      if (liveTempPieces != null)
      {
        foreach (var nv in liveTempPieces)
        {
          if (!nv) continue;
          var zdo = nv.GetZDO();
          if (zdo == null) continue;

          // Skip if already handled via m_dynamicObjects above.
          if (characterDestinations.ContainsKey(nv)) continue;

          var relativeOffset = nv.transform.position - vehicleCurrentPos;
          var destPos = newVehiclePos + relativeOffset;

          zdo.Set(VehicleZdoVars.MBPositionHash, relativeOffset);
          zdo.SetPosition(destPos);

          // Advance streaming reference for local player.
          var character = nv.GetComponent<Character>();
          if (character != null && character.m_body != null)
          {
            if (!character.m_body.isKinematic)
            {
              character.m_body.linearVelocity = Vector3.zero;
              character.m_body.angularVelocity = Vector3.zero;
              character.m_body.isKinematic = true;
            }
            characterDestinations[nv] = destPos;
          }

          if (Player.m_localPlayer != null && Player.m_localPlayer.m_nview == nv)
            ZNet.instance.SetReferencePosition(destPos);
        }
      }

      return characterDestinations;
    }

    public void ActivatePiece(ZNetView netView)
    {
      if (netView == null) return;
      var zdo = netView.GetZDO();
      if (zdo == null) return;

      if (TryBailOnSameObject(netView.gameObject))
      {
        RemoveVehicleDataFromZdo(netView.m_zdo);
        return;
      }

      TrySetPieceToParent(netView);

      netView.transform.localPosition =
        netView.m_zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
      netView.transform.localRotation =
        Quaternion.Euler(netView.m_zdo.GetVec3(VehicleZdoVars.MBRotationVecHash,
          Vector3.zero));

      var wnt = netView.GetComponent<WearNTear>();
      if ((bool)wnt) wnt.enabled = true;

      AddPiece(netView);
    }


    /// <summary>
    /// Overload of AddTemporaryPiece(NetView, bool)
    /// </summary>
    public void AddTemporaryPiece(ActivationPieceData activationPieceData, bool shouldSkipIgnoreColliders = false)
    {
      AddTemporaryPiece(activationPieceData.netView, shouldSkipIgnoreColliders);
    }

    public bool TryBailOnSameObject(GameObject obj)
    {
      if (obj == gameObject || (Manager != null && obj == Manager.gameObject)) return true;
      return false;
    }

    /// <summary>
    /// For Carts and other rigidbody moveable objects.
    /// </summary>
    public void AddTemporaryPiece(ZNetView netView, bool shouldSkipIgnoreColliders = false)
    {
      if (netView == null) return;
      if (TryBailOnSameObject(netView.gameObject)) return;
      // do not allow adding a piece to itself
      if (netView.transform == transform || (Manager != null && netView.transform == Manager.transform)) return;

      var zdo = netView.GetZDO();
      if (zdo == null) return;

      var isSwivelParent = SwivelComponentBridge.IsSwivelParent(zdo);

      var character = netView.GetComponent<Character>();
      var shouldSkipAddingProperties = !isSwivelParent && character != null && character.IsPlayer();

      // Guard for cases where we should not add a tempPiece parent or properties but want to run the rest of the logic.
      if (!shouldSkipAddingProperties)
      {
        AddTempPieceProperties(netView, this);
        TrySetPieceToParent(netView);
      }

      if (!shouldSkipIgnoreColliders)
      {
        OnAddPieceIgnoreColliders(netView);
      }

      // in case of spam or other in progress apis add a guard to prevent duplication.
      if (!m_tempPieces.Contains(netView))
      {
        m_tempPieces.Add(netView);
      }
    }

    public void RemoveTempPiece(ZNetView netView, bool shouldRemoveFromList = true)
    {
      if (!netView) return; // Null check to prevent crashes

      RemoveDynamicParentForVehicle(netView);
      netView.transform.SetParent(null);

      if (shouldRemoveFromList)
      {
        m_tempPieces.Remove(netView);
      }

      // Remove from m_dynamicObjects so it is not teleported with the vehicle
      // on future far-zone moves. Without this cleanup the ZDOID lingers and
      var zdo = netView.GetZDO();
      if (zdo != null && m_dynamicObjects.TryGetValue(PersistentZdoId, out var dynamicList))
      {
        dynamicList.Remove(zdo.m_uid);
      }

      if (m_prefabPieceDataItems.ContainsKey(netView.gameObject))
      {
        var errorMessage =
          $"RemoveTempPiece: temp piece '{netView.name}' was found in m_prefabPieceDataItems. " +
          "Temp pieces must never be added to the convex hull — this is a bug. Removing now to prevent hull inflation.";
        LoggerProvider.LogError(errorMessage);
        OnPieceRemoved(netView.gameObject);
#if DEBUG
        throw new Exception(errorMessage);
#endif
      }
    }

    public void TrySetPieceToParent(ZNetView? nv)
    {
      // validate current parent
      if (IsInvalid()) return;
      // validate provided netview.
      if (!ValheimExtensions.Internal_IsNetViewValid(nv, out var netView)) return;
      var netViewName = netView.name;
      if (PrefabNames.IsVehicle(netViewName) && netViewName.Contains(PrefabNames.LandVehicle)) return;
      // no overriding parent if sail already has a custom parent EG a mast.
      if (netViewName.StartsWith(PrefabNames.Tier1CustomSailName) && netView.GetZDO().GetInt(SailComponent.SailParentIdHash) != 0)
      {
        if (netView.transform.parent == null)
        {
          var sailComponent = netView.GetComponent<SailComponent>();
          if (!sailComponent) return;
          sailComponent.UpdateSailParent();
        }
        return;
      }
      TrySetPieceToParent(netView.gameObject);
    }

    /// <summary>
    /// Allows directly adding pieces but is by default guarded so only valheim vehicles prefixes are allowed. This is provided the piece has no valid netview otherwise TrySetPieceToParent can be used with a netview and Zdo.
    /// </summary>
    /// <param name="prefab"></param>
    public void TrySetPieceToParent(GameObject prefab, bool isForced = false)
    {
      if (prefab.name.Contains(PrefabNames.ValheimVehiclesPrefix) || isForced)
      {
        prefab.transform.SetParent(_piecesContainerTransform);
      }

      if (prefab.name.StartsWith(PrefabNames.SailCreator) && PatchSharedData.PlayerLastRayPiece != null && PatchSharedData.PlayerLastRayPiece.name.StartsWith(PrefabNames.CustomMast))
      {
        var parentMaskComponent = PatchSharedData.PlayerLastRayPiece.GetComponent<MastComponent>();
        if (!parentMaskComponent || !parentMaskComponent.m_rotationTransform) return;
        prefab.transform.SetParent(parentMaskComponent.m_rotationTransform);

        return;
      }

      if (RamPrefabRegistry.IsRam(prefab.name))
      {
        if (Manager != null && Manager != null)
        {
          prefab.transform.SetParent(Manager.transform);
        }
        return;
      }
      prefab.transform.SetParent(_piecesContainerTransform);
    }
    public bool CanPlacePiece(ZNetView? nv)
    {
      var isContainer = false;

      if (nv != null)
      {
        if (global::ValheimVehicles.SharedScripts.RailSystem.RailPrefabNames.IsDisallowedOnVehicle(nv.gameObject.name))
        {
          return false;
        }

        isContainer = nv.GetComponentInChildren<Container>() != null;
      }

      if (Manager && Manager.BuildMode.CanPlacePiece(isContainer)) return true;

      return false;
    }

    public static int CountLivePendingPieces(int persistentId)
    {
      if (persistentId == 0 || !m_pendingPieces.TryGetValue(persistentId, out var pendingPieces) || pendingPieces == null)
      {
        return 0;
      }

      for (var i = pendingPieces.Count - 1; i >= 0; i--)
      {
        if (pendingPieces[i] == null)
        {
          pendingPieces.RemoveAt(i);
        }
      }

      return pendingPieces.Count;
    }

    /**
     * True let's WearNTear destroy this vehicle
     *
     * this could also be used to force a re-render if the user attempts to destroy a raft with pending pieces, might as well run activate pending pieces.
     */
    public static bool CanDestroyVehicle(ZNetView? netView)
    {
      try
      {
        if (netView == null) return false;
        var vehicleController = netView.GetComponent<VehicleManager>();
        if (vehicleController == null || vehicleController.PiecesController == null || vehicleController.PiecesController.IsInvalid())
        {
          LoggerProvider.LogDebug("Bailing vehicle deletion attempt: Valheim Attempted to delete a vehicle that matched the ValheimVehicle prefab instance but there was no VehicleBaseController or VehiclePiecesController found. This could mean there is a mod breaking the vehicle registration of ValheimRAFT.");
          return false;
        }

        var piecesController = vehicleController.PiecesController;
        var livePendingPieces = CountLivePendingPieces(vehicleController.PersistentZdoId);
        return global::ValheimVehicles.Services.VehicleDeletionCore.CanDestroyVehicle(
          hasValidController: true,
          loadedPieceCount: piecesController.m_pieces.Count,
          livePendingPieceCount: livePendingPieces,
          reportedZdoPieceCount: piecesController.GetPieceCount(),
          isActivationComplete: piecesController.IsActivationComplete);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning("A error was thrown in CanDestroyVehicle. This likely means the vehicle is corrupt. This check will protect the vehicle from being deleted.");
        return false;
      }
    }

    public void AddTempUtilityPiece(GameObject prefab, bool isNew = false)
    {
      if (prefab.name.StartsWith(PrefabNames.CustomWaterFloatation))
      {
        AddFloatationPrefab(prefab);
        return;
      }

      if (prefab.name.StartsWith(PrefabNames.BuildModeToggle))
      {
        AddBuildModeTogglePrefab(prefab);
        return;
      }
    }

    public void AddTempUtilityPiece(ZNetView prefab, bool isNew = false)
    {
      AddTempUtilityPiece(prefab.gameObject, isNew);
    }

    /// <summary>
    /// For custom config cubes that are deleted near instantly.
    /// </summary>
    /// <param name="prefab"></param>
    private void AddFloatationPrefab(GameObject prefab)
    {
      if (IsInvalid()) return;
      if (!prefab.name.StartsWith(PrefabNames.CustomWaterFloatation)) return;
      prefab.transform.SetParent(_piecesContainerTransform);

      var isVehicleUsingCustomFloatation = Manager.VehicleConfigSync.GetWaterFloatationHeightMode() == VehicleFloatationMode.Custom;
      var nextState = !isVehicleUsingCustomFloatation;

      Manager.VehicleConfigSync.Request_SyncFloatationMode(nextState, prefab.transform.localPosition.y);

      var stateText = nextState ? ModTranslations.EnabledText : ModTranslations.DisabledText;

      m_hoverFadeText.currentText = $"{ModTranslations.VehicleConfig_CustomFloatationHeight} ({stateText})";
      m_hoverFadeText.transform.position = prefab.transform.position;
      m_hoverFadeText.ResetHoverTimer();
      m_hoverFadeText.Show();
      IgnoreAllVehicleCollidersForGameObjectChildren(prefab);

      // destroy the prefab. It has no use after this call.
      Destroy(prefab);
    }

    /// <summary>
    /// For custom config cubes that are deleted near instantly.
    /// </summary>
    /// <param name="prefab"></param>
    private void AddBuildModeTogglePrefab(GameObject prefab)
    {
      if (IsInvalid()) return;
      if (!prefab.name.StartsWith(PrefabNames.BuildModeToggle)) return;
      prefab.transform.SetParent(_piecesContainerTransform);

      var buildMode = Manager.BuildMode;
      var nextState = buildMode.GetNextMode();

      Manager.VehicleConfigSync.Request_SyncBuildMode(nextState);

      IgnoreAllVehicleCollidersForGameObjectChildren(prefab);

      // destroy the prefab. It has no use after this call.
      Destroy(prefab);
    }

    public void AddNewPiece(Piece piece)
    {
      if (IsInvalid()) return;
      if (!(bool)piece)
      {
        LoggerProvider.LogError("piece does not exist");
        return;
      }
      if (TryBailOnSameObject(piece.gameObject)) return;
      if (!(bool)piece.m_nview)
      {
        LoggerProvider.LogError("m_nview does not exist on piece");
        return;
      }

      if (hasDebug) LoggerProvider.LogDebug("Added new piece is valid");
      AddNewPiece(piece.m_nview);
    }

    public void AddNewPiece(GameObject obj)
    {
      if (TryBailOnSameObject(obj)) return;
      var nv = obj.GetComponent<ZNetView>();
      if (nv == null) return;
      AddNewPiece(nv);
    }

    private bool IsEraserCubeOverlappingChunk(Bounds chunkBounds, Bounds eraserCubeBounds)
    {
      return global::ValheimVehicles.Services.VehiclePiecesCore.IsEraserCubeOverlappingChunk(chunkBounds, eraserCubeBounds);
    }

    private static Bounds? TryGetWorldBounds(GameObject target)
    {
      if (target == null) return null;
      var collider = target.GetComponentInChildren<Collider>();
      if (collider != null) return collider.bounds;
      var renderer = target.GetComponentInChildren<Renderer>();
      if (renderer != null) return renderer.bounds;
      return null;
    }

    private static void ClaimAndDestroyPieceObject(GameObject target)
    {
      if (target == null) return;
      var targetNv = target.GetComponent<ZNetView>();
      if (targetNv != null && targetNv.IsValid())
      {
        targetNv.ClaimOwnership();
      }
      if (ZNetScene.instance != null)
      {
        ZNetScene.instance.Destroy(target);
      }
      else
      {
        Destroy(target);
      }
    }

    private void EraseSailsInArea(Vector3 eraserWorldPosition, Vector3 eraserLocalScale)
    {
      var eraserSize = global::ValheimVehicles.Services.VehiclePiecesCore.GetEraserAreaSize(eraserLocalScale);
      var eraserBounds = new Bounds(eraserWorldPosition, eraserSize);
      var removedAny = false;

      var sailSnapshot = m_sailPieces.ToArray();
      foreach (var sail in sailSnapshot)
      {
        if (sail == null) continue;
        var targetBounds = TryGetWorldBounds(sail.gameObject);
        if (!global::ValheimVehicles.Services.VehiclePiecesCore.IsTargetOverlappingEraserArea(
              eraserBounds, sail.transform.position, targetBounds))
        {
          continue;
        }

        LoggerProvider.LogDebug($"Removed sail {sail.name} overlapping sail eraser at {eraserWorldPosition}.");
        m_sailPieces.Remove(sail);
        ClaimAndDestroyPieceObject(sail.gameObject);
        removedAny = true;
      }

      var mastSnapshot = m_mastPieces.ToArray();
      foreach (var mast in mastSnapshot)
      {
        if (mast == null) continue;
        var targetBounds = TryGetWorldBounds(mast.gameObject);
        if (!global::ValheimVehicles.Services.VehiclePiecesCore.IsTargetOverlappingEraserArea(
              eraserBounds, mast.transform.position, targetBounds))
        {
          continue;
        }

        LoggerProvider.LogDebug($"Removed mast {mast.name} overlapping sail eraser at {eraserWorldPosition}.");
        m_mastPieces.Remove(mast);
        ClaimAndDestroyPieceObject(mast.gameObject);
        removedAny = true;
      }

      if (removedAny)
      {
        UpdatePieceCount();
      }
    }

    private void EraseWaterMasksInArea(Vector3 eraserWorldPosition, Vector3 eraserLocalScale)
    {
      var eraserSize = global::ValheimVehicles.Services.VehiclePiecesCore.GetEraserAreaSize(eraserLocalScale);
      var eraserBounds = new Bounds(eraserWorldPosition, eraserSize);
      var waterMaskCubes = GetComponentsInChildren<ScalableDoubleSidedCube>(true);
      var removedAny = false;

      foreach (var cube in waterMaskCubes)
      {
        if (cube == null) continue;
        var targetBounds = TryGetWorldBounds(cube.gameObject) ??
                           new Bounds(cube.transform.position, cube.transform.lossyScale);
        if (!global::ValheimVehicles.Services.VehiclePiecesCore.IsTargetOverlappingEraserArea(
              eraserBounds, cube.transform.position, targetBounds))
        {
          continue;
        }

        LoggerProvider.LogDebug($"Removed water mask {cube.name} overlapping water mask eraser at {eraserWorldPosition}.");
        ClaimAndDestroyPieceObject(cube.gameObject);
        removedAny = true;
      }

      if (removedAny)
      {
        UpdatePieceCount();
      }
    }

    public void AddNewPiece(ZNetView netView)
    {
      if (netView == null)
      {
        LoggerProvider.LogError("netView does not exist");
        return;
      }
      if (TryBailOnSameObject(netView.gameObject)) return;
      var zdo = netView.GetZDO();
      var prefabName = netView.name;

      if (zdo == null)
      {
        LoggerProvider.LogError($"NetView <{prefabName}> has no valid ZDO returning");
        return;
      }


      if (VehicleChunkController.IsShipChunkBoundaryEraser(prefabName))
      {
        if (m_nview.IsOwner())
        {
          netView.ClaimOwnership();
        }
        else
        {
          return;
        }

        var hasRemovedData = false;

        foreach (var cachedChunkSizeDataItem in HullBoundaryConstraint.cachedChunkSizeDataItems)
        {
          // Get chunk bounds (assuming you have a method to get bounds from chunk data)
          var chunkBounds = ConvexHullBoundaryConstraint.GetChunkBounds(cachedChunkSizeDataItem.position.ToVector3(), cachedChunkSizeDataItem.chunkSize * Vector3.one);

          // Get eraser cube bounds (assuming eraser cube is at netView.transform.position and has known size)
          var eraserCubeBounds = new Bounds(
            transform.InverseTransformPoint(netView.transform.position),
            VehicleChunkController.eraserCubeSize * 1.1f // Vector3 size of the eraser cube (plus a bit more to allow for collisions
          );

          var isOverlapping = IsEraserCubeOverlappingChunk(chunkBounds, eraserCubeBounds);
          var intersects = isOverlapping || chunkBounds.Intersects(eraserCubeBounds);

          if (isOverlapping || intersects)
          {
            LoggerProvider.LogDebug($"Removed ship chunkPiece boundary netView {prefabName} at localPosition: {cachedChunkSizeDataItem.position}.");
            RemoveChunkBoundsData(cachedChunkSizeDataItem);
            // Optionally, do not break to remove all intersecting chunks
            hasRemovedData = true;
          }
        }
        if (hasRemovedData)
        {
          UpdateChunkBoundsData(true);
        }

        // destroy the now unused piece.
        ZNetScene.instance.Destroy(netView.gameObject);
        return;
      }

      if (VehicleChunkController.IsShipSailEraser(prefabName))
      {
        if (m_nview != null && m_nview.IsOwner())
        {
          netView.ClaimOwnership();
        }
        else
        {
          return;
        }

        EraseSailsInArea(netView.transform.position, netView.transform.localScale);
        ZNetScene.instance.Destroy(netView.gameObject);
        return;
      }

      if (VehicleChunkController.IsShipWaterMaskEraser(prefabName))
      {
        if (m_nview != null && m_nview.IsOwner())
        {
          netView.ClaimOwnership();
        }
        else
        {
          return;
        }

        EraseWaterMasksInArea(netView.transform.position, netView.transform.localScale);
        ZNetScene.instance.Destroy(netView.gameObject);
        return;
      }

      // Check if this is a ship chunk boundary piece
      if (VehicleChunkController.IsShipChunkBoundaryPiece(prefabName))
      {

        var localPosition = transform.InverseTransformPoint(netView.transform.position);
        var chunkData = VehicleChunkController.ToChunkSizeData(prefabName, localPosition);

        LoggerProvider.LogDebug($"Added ship chunkPiece boundary netView {prefabName} at localPosition: {localPosition}.");

        // try to update data if applicable
        AddChunkBoundsData(chunkData);

        // always optimistically update.
        UpdateChunkBoundsData(true);

        // for clarity (we must be vehicle owner and then destroy the piece after the vehicle owner detects the new piece added)
        var vehicleNv = m_nview;
        if (vehicleNv && vehicleNv.IsOwner())
        {
          netView.ClaimOwnership();
          // destroy the now unused piece.
          ZNetScene.instance.Destroy(netView.gameObject);
        }
        return;
      }

      if (zdo.m_prefab == PrefabNameHashes.WaterVehicleShip)
      {
        LoggerProvider.LogWarning($"Attempted to add a piece to a water vehicle. This is not allowed. NetView <{prefabName}>");
        return;
      }

      if (zdo.m_prefab == PrefabNameHashes.LandVehicle)
      {
        if (PiecesController.Manager.IsLandVehicle)
        {
          LoggerProvider.LogWarning($"Attempted to add a nested landvehicle to another land vehicle. This is not allowed. NetView <{netView.name}>");
          return;
        }
#if DEBUG
        LoggerProvider.LogDev("Detected a nested landvehicle within a WaterVehicle. This is supported but could be unstable.");
#endif
      }

      var previousCount = GetPieceCount();

      if (m_pieces.Contains(netView))
      {
        LoggerProvider.LogDev($"NetView already is added. name: {prefabName}");
      }
      else
      {
        TrySetPieceToParent(netView);
      }

      if (netView.m_zdo != null && netView.m_persistent)
      {
        if (PersistentZdoId != null)
          netView.m_zdo.Set(VehicleZdoVars.MBParentId,
            Manager.PersistentZdoId);
        else
          // We should not reach this, but this would be a critical issue and should be tracked.
          LoggerProvider.LogError(
            "Potential update error detected: Ship parent ZDO is invalid but added a Piece to the ship");

        netView.m_zdo.Set(VehicleZdoVars.MBRotationVecHash,
          netView.transform.localRotation.eulerAngles);
        netView.m_zdo.Set(VehicleZdoVars.MBPositionHash,
          transform.InverseTransformPoint(netView.transform.position));
      }

      if (Mod_PieceOverlapConfig.PieceOverlap_Enabled.Value)
      {
        PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
          netView.gameObject,
          go =>
          {
            var goPiece = go.GetComponentInParent<Piece>();
            if (goPiece) return goPiece.gameObject;
            var rootGo = go.transform.root.gameObject;
            LoggerProvider.LogWarning($"Could not find root piece for go {go.name} using root transform {rootGo.name}");
            return rootGo;
          },
          0.001f,
          16,
          LayerHelpers.PieceLayerMask,
          (prefabRoot, pos) =>
          {
            if (!prefabRoot || !prefabRoot.GetZDO(out var zdo)) return;
            zdo.SetPosition(pos);

            // the assumption is this will be true. Fire an error when it's not.
            var hasMBParent = zdo.GetInt(VehicleZdoVars.MBParentId, 0) != 0;
            if (hasMBParent)
            {
              var positionOffset = transform.InverseTransformPoint(pos);
              zdo.Set(VehicleZdoVars.MBPositionHash, positionOffset);
            }
            else
            {
              LoggerProvider.LogError($"Could not find parent ZDOID when fixing overlap of piece {prefabRoot.name}");
            }
          }
        );
      }

      InitZdo(zdo);
      AddPiece(netView, true);

      if (previousCount == 0 && GetPieceCount() == 1) SetInitComplete();
    }

    public void OnAddUniquePieceDestroyPrevious(MonoBehaviour? component)
    {
      if (component == null) return;
      var netView = component.GetComponent<ZNetView>();
      if (netView == null || !netView.IsValid() || !netView.IsOwner()) return;

      var wnt = netView.GetComponent<WearNTear>();
      if (wnt != null && wnt.m_nview != null)
      {
        wnt.Destroy();
      }
    }

    /// <summary>
    /// Override to apply boundary constraints to convex hull points.
    /// This ensures that piece collider points stay within the ship chunk boundaries.
    /// </summary>
    protected override List<Vector3> ApplyBoundaryConstraints(List<Vector3> points)
    {
      // If no boundary pieces are placed, skip constraint application
      if (!HullBoundaryConstraint.IsInitialized && HullBoundaryConstraint.cachedChunkSizeDataItems.Count > 0)
      {
        return points;
      }

      // Apply constraints to all points
      for (var i = 0; i < points.Count; i++)
      {
        points[i] = HullBoundaryConstraint.ConstrainPoint(points[i]);
      }

      return points;
    }

    /// <summary>
    /// We can actually assume all "fireplace" components will have the EffectArea nested in them. So doing a query on them is actually pretty efficient. Name checks are more prone to breaks or mod incompatibility, so skipping this.
    /// </summary>
    /// <param name="netView"></param>
    public void AddFireEffectAreaComponent(ZNetView netView)
    {
      var zdo = netView.GetZDO();
      if (zdo == null) return;

      var effectAreaItems = netView.GetComponentsInChildren<EffectArea>();
      foreach (var effectAreaItem in effectAreaItems)
      {
        // player base burning type is for all fireplace fires. At least in >=0.219
        if (effectAreaItem.m_type != EffectArea.Type.PlayerBase) continue;
        m_vehicleBurningEffectAreas[zdo.m_uid] = effectAreaItem;
        break;
      }
    }

    /// <summary>
    /// The main event for adding collider ignores when pieces are added.
    /// </summary>
    public void OnAddPieceIgnoreColliders(ZNetView netView)
    {
      IgnoreAllVehicleCollidersForGameObjectChildren(netView.gameObject);

#if DEBUG
      // OnPieceAddedIgnoreAllColliders(netView.gameObject);


      // todo the code below is inefficient. Need to abstract this all to another component that is meant for hashing gameobjects with colliders and iterating through their slices in batches.

      // var nvName = netView.name;
      // var nvColliders = netView.GetComponentsInChildren<Collider>(true).ToList();
      // convexHullTriggerColliders = MovementController.DamageColliders
      //   .GetComponents<Collider>().ToList();
      //
      // if (nvColliders.Count == 0) return;


      // main ship colliders like the generated meshes and onboard collider
      // IgnoreShipColliders(nvColliders);
      // IgnoreWheelColliders(nvColliders);

      // all pieces
      // if (RamPrefabs.IsRam(nvName) || nvName.Contains(PrefabNames.ShipAnchorWood))
      //   IgnoreCollidersForList(nvColliders, m_nviewPieces);

      // rams must always have new pieces added to their list ignored. So that the new piece does not hit the ram.
      // IgnoreCollidersForRamPieces(netView);
      // IgnoreCollidersForAnchorPieces(netView);
#endif
    }

    public void IncrementPieceRevision()
    {
      _lastPieceRevision += 1;
    }


    private void UpdatePieceCount()
    {
      if (IsInvalid()) return;
      if (m_nview != null &&
          m_nview.m_zdo != null)
        m_nview.m_zdo.Set(VehicleZdoVars.MBPieceCount,
          m_pieces.Count);
    }


// for increasing ship wake size.
    private void SetShipWakeBounds()
    {
      if (Manager?.ShipEffectsObj == null) return;

      var firstRudder = m_rudderPieces.First();
      if (firstRudder == null)
      {
        var bounds = FloatCollider.bounds;
        Manager.ShipEffectsObj.transform.localPosition =
          new Vector3(FloatCollider.transform.localPosition.x,
            bounds.center.y,
            bounds.min.z);
        return;
      }

      var localPosition = firstRudder.transform.localPosition;
      Manager.ShipEffectsObj.transform.localPosition =
        new Vector3(
          localPosition.x,
          FloatCollider.bounds.center.y,
          localPosition.z);
    }

    private float GetVehicleFloatHeight()
    {
      if (Manager == null) return 0f;
      _pendingHullBounds = new Bounds();

      var totalHeight = 0f;

      Manager.VehicleConfigSync.Load([VehicleCustomConfig.Key_CustomFloatationHeight, VehicleCustomConfig.Key_HasCustomFloatationHeight]);
      var hullFloatationMode = Manager.VehicleConfigSync.GetWaterFloatationHeightMode();

      var isAverageOfPieces = hullFloatationMode ==
                              VehicleFloatationMode.AverageOfHullPieces;
      var items = isAverageOfPieces ? m_hullPieces : m_pieces;

      foreach (var piece in items)
      {
        if (piece == null)
        {
          LoggerProvider.LogDev("Piece is null during GetVehicleFloatHeight calc.");
          continue;
        }
        var newBounds = EncapsulateColliders(BaseControllerHullBounds.center,
          BaseControllerHullBounds.size,
          piece.gameObject);
        totalHeight += piece.transform.localPosition.y;
        if (newBounds == null) continue;
        _pendingHullBounds = newBounds.Value;
      }

      BaseControllerHullBounds = _pendingHullBounds;

      switch (hullFloatationMode)
      {
        case VehicleFloatationMode.AverageOfHullPieces:
        case VehicleFloatationMode.Average:
          var hullPieceCount =
            isAverageOfPieces
              ? m_hullPieces.Count
              : m_pieces.Count;

          if (Mathf.Approximately(totalHeight, 0f) ||
              Mathf.Approximately(hullPieceCount, 0f))
            return BaseControllerHullBounds.center.y;

          return totalHeight / hullPieceCount;
        case VehicleFloatationMode.Fixed:
          return HullFloatationColliderAlignmentOffset;
        case VehicleFloatationMode.Custom:
          return Manager.VehicleConfigSync.Config.CustomFloatationHeight;
        case VehicleFloatationMode.Center:
        default:
          return BaseControllerHullBounds.center.y;
      }
    }

    /**
     * Must fire RebuildBounds after doing this otherwise colliders will not have the correct x z axis when rotating the y
     */
    private void RotateVehicleForwardPosition()
    {
      if (MovementController == null) return;

      if (_steeringWheelPiece == null || !_steeringWheelPiece.enabled) return;

      // forces wheel to always be direction of landvehicle.
      if (Manager.IsLandVehicle)
      {
        _steeringWheelPiece.transform.localRotation = Quaternion.identity;
        var nv = _steeringWheelPiece.GetComponent<ZNetView>();
        if (!nv || nv.GetZDO() == null) return;
        _steeringWheelPiece.GetComponent<ZNetView>().GetZDO().SetRotation(Quaternion.identity);
        return;
      }

      MovementController.UpdateShipDirection(
        _steeringWheelPiece.transform
          .localRotation);

      if (targetController)
      {
        targetController.RecalculateCannonGroups();
      }
    }

    /// <summary>
    /// For items that cannot be included within bounds without causing problems. E.G movable items that still need to be within the PiecesController
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public bool IsExcludedBoundsItem(string name)
    {
      return global::ValheimVehicles.Services.VehiclePiecesCore.IsExcludedBoundsItem(name);
    }

    // meant for calculating vehicle's positiona and water height.
    // public Vector3 shipLeft => transform.position + m_localShipLeft;
    // public Vector3 shipRight => transform.position + m_localShipRight;
    // public Vector3 shipForward => transform.position + m_localShipForward;
    // public Vector3 shipBack => transform.position + m_localShipBack;

    public void CalculateFurthestPointsOnMeshes()
    {
      // if (convexHullMeshColliders.Count == 0 ||
      //     MovementController == null || FloatCollider == null) return;
      //
      // var furthestLeft = Vector3.left;
      // var furthestRight = Vector3.right;
      // var furthestFront = Vector3.forward;
      // var furthestBack = Vector3.back;
      //
      // var position = MovementController.transform.position;
      // var forward = MovementController.ShipDirection.forward;
      // var right = MovementController.ShipDirection.right;
      //
      //
      // var shipForward = position +
      //                   forward *
      //                   MovementController.GetFloatSizeFromDirection(
      //                     Vector3.forward);
      // var shipBack = position -
      //                forward *
      //                MovementController.GetFloatSizeFromDirection(
      //                  Vector3.forward);
      // var shipLeft = position -
      //                right *
      //                MovementController
      //                  .GetFloatSizeFromDirection(Vector3.right);
      // var shipRight = position +
      //                 right *
      //                 MovementController.GetFloatSizeFromDirection(
      //                   Vector3.right);
      //
      // foreach (var meshCollider in convexHullMeshColliders)
      // {
      //   // Loop through all vertices of the mesh
      //   // foreach (var vertex in mesh.vertices)
      //   // {
      //   //   // Convert the vertex from local space to world space
      //   //   var worldVertex = meshCollider.transform.TransformPoint(vertex);
      //   //
      //   //   // todo might  have to get offset of meshCollider.position and transform.position and use meshCollider.Inverse instead
      //   //   var relativeVertex = transform.InverseTransformPoint(worldVertex);
      //
      //   var nearestForward =
      //     meshCollider.ClosestPoint(shipForward) - position;
      //   var nearestBack =
      //     meshCollider.ClosestPoint(shipBack) - position;
      //   var nearestLeft =
      //     meshCollider.ClosestPoint(shipLeft) - position;
      //   var nearestRight =
      //     meshCollider.ClosestPoint(shipRight) - position;
      //
      //   if (nearestForward.z > furthestFront.z)
      //     furthestFront = new Vector3(nearestForward.x, FloatCollider.center.y,
      //       nearestForward.z);
      //
      //   if (nearestBack.z < furthestBack.z)
      //     furthestBack = new Vector3(nearestBack.x, FloatCollider.center.y,
      //       nearestBack.z);
      //
      //   if (nearestLeft.x < furthestLeft.x)
      //     furthestLeft = new Vector3(nearestLeft.x, FloatCollider.center.y,
      //       nearestLeft.z);
      //
      //   if (nearestRight.x > furthestRight.x)
      //     furthestRight = new Vector3(nearestRight.x, FloatCollider.center.y,
      //       nearestRight.z);
      // }
      //
      // m_localShipLeft = furthestLeft;
      // m_localShipRight = furthestRight;
      // m_localShipForward = furthestFront;
      // m_localShipBack = furthestBack;
    }


    public void DebouncedIgnoreAllVehicleColliders()
    {
      CancelInvoke(nameof(IgnoreAllVehicleColliders));
      Invoke(nameof(IgnoreAllVehicleColliders), 0.01f);
    }

    /**
     * Ignores absolutely all vehicle colliders.
     * This is optimized to prevent duplicate colliders and unnecessary allocations.
     */
    public void IgnoreAllVehicleColliders()
    {
      if (Manager == null || MovementController == null) return;

      var vehicleColliders = Manager.GetComponentsInChildren<Collider>(true);
      if (vehicleColliders == null) return;

      foreach (var prefabPieceDataItem in m_prefabPieceDataItems.Values)
      {
        // a removed reference means we should skip this as the colliders will be shortly removed.
        if (prefabPieceDataItem.Prefab == null) continue;
        foreach (var allCollider in prefabPieceDataItem.AllColliders)
        {
          foreach (var vehicleCollider in vehicleColliders)
          {
            if (allCollider == null || vehicleCollider == null) continue;
            Physics.IgnoreCollision(allCollider, vehicleCollider);
          }
        }
      }

      foreach (var vehicleCollider in vehicleColliders)
      {
        if (vehicleCollider == null) continue;
        // must ignore all vehicle colliders
        foreach (var vehicleCollider2 in vehicleColliders)
        {
          if (vehicleCollider2 == null) continue;
          if (vehicleCollider == vehicleCollider2) continue;
          Physics.IgnoreCollision(vehicleCollider, vehicleCollider2, true);
        }
      }
    }
    public List<Collider> allVehicleColliders = new();

    // For when pieces are added
    // extremely unoptimized and allocates. But should work without complex logic managing removals.
    public void IgnoreAllVehicleCollidersForGameObjectChildren(GameObject gameObject)
    {
      var colliders = gameObject.GetComponentsInChildren<Collider>(true);

      // characters should not skip hitting treads. If this happens we would have to track them so they do not fall on the treads and go through them when exiting vehicle after first time on vehicle.
      var character = gameObject.GetComponentInParent<Character>();
      var isCharacter = character != null;
      if (!colliders.Any()) return;
      if (Manager == null) return;

      Manager.GetComponentsInChildren<Collider>(true, allVehicleColliders);
      foreach (var collider in colliders)
      {
        m_prefabPieceColliderToIdMap[collider] = PersistentZdoId;
        foreach (var allVehicleCollider in allVehicleColliders)
        {
          if (collider.name.StartsWith("tread") && isCharacter)
          {
            // skip character collider ignore.
            continue;
          }
          Physics.IgnoreCollision(collider, allVehicleCollider, true);
        }
      }

      allVehicleColliders.Clear();
    }

    public void TryAddRamToVehicle()
    {
      if (MovementController == null) return;
      MovementController.TryAddRamAoeToVehicle();
    }

    public void ForceRebuildBounds()
    {
      if (_rebuildBoundsRoutineInstance != null)
      {
        StopCoroutine(_rebuildBoundsRoutineInstance);
      }

      RebuildBounds(true);
    }

    public void ResetSailCachedValues()
    {
      cachedSailForce = -1;
      cachedTotalSailArea = -1;
    }

    private void PruneStalePieces()
    {
      // Remove destroyed or detached entries so they can't affect bounds or ZDO sync
      m_pieces.RemoveAll(nv =>
        !nv || !nv.gameObject || !nv.gameObject.activeInHierarchy ||
        !nv.transform || !nv.transform.IsChildOf(GetPiecesContainer()));

      // Remove temp pieces AND clean up m_dynamicObjects entries
      // Cannot use RemoveAll directly - must call RemoveTempPiece to scrub m_dynamicObjects
      for (var i = m_tempPieces.Count - 1; i >= 0; i--)
      {
        var nv = m_tempPieces[i];
        if (!nv || !nv.gameObject || !nv.gameObject.activeInHierarchy ||
            !nv.transform || !nv.transform.IsChildOf(GetPiecesContainer()))
        {
          // Only call RemoveTempPiece if nv exists (to clean up m_dynamicObjects)
          if (nv)
          {
            RemoveTempPiece(nv, false);
          }
          m_tempPieces.RemoveAt(i);
        }
      }

      // This is a safety check to ensure we do not have stale prefab entries. This may need to be run on generation of convex hull as well.
      m_prefabPieceDataItems.RemoveNullKeys();
    }

    /// <summary>
    /// An override of RebuildBounds scoped towards valheim integration instead of unity-only.
    /// - Must be wrapped in a delay/coroutine to prevent spamming on unmounting bounds
    /// - cannot be de-encapsulated by default so regenerating it seems prudent on piece removal
    /// </summary>
    ///
    /// <param name="isForced"></param>
    public override void RebuildBounds(bool isForced = false)
    {
      if (!isActiveAndEnabled || ZNetView.m_forceDisableInit || !IsInitialPieceActivationComplete) return;
      if (FloatCollider == null || OnboardCollider == null)
        return;

      PruneStalePieces();

      // methods related to VehiclePiecesController
      // todo Physics sync might not be required, but it ensures accuracy.
      Physics.SyncTransforms();

      ResetSailCachedValues();

      TryAddRamToVehicle();
      TempDisableRamsDuringRebuild();

      RotateVehicleForwardPosition();

      if (!convexHullComponent.TriggerParent && MovementController != null)
      {
        convexHullComponent.TriggerParent = MovementController.DamageColliders;
      }

      try
      {
        // ensures that if this is already generated it runs immediately. Otherwise, it will not run immediately and just request.
        var isOwner = IsPlayerOwner(m_zdo);

        var shouldReadStoredZdoConvexHullData = !IsGeometryStable() || !isOwner || !Manager.BuildMode.CanExpandBounds();

        // convex hull must be available to safely do a read-only.
        if (Manager.IsConvexHullInitialized() && shouldReadStoredZdoConvexHullData)
        {
          TryRebuildHullFromZdoData();
        }
        else
        {
          base.RebuildBounds(true);
        }
      }
      catch (Exception e)
      {
        LoggerProvider.LogError($"{e}");
      }

      if (Manager != null && Manager.IsRailVehicle)
      {
        var chassis = Manager.GetComponent<Integrations.RailSystem.RailVehicleChassisController>();
        if (chassis != null)
        {
          chassis.RebuildChassis(GetPieceCount() > 0 ? BaseControllerPieceBounds : null);
        }
      }
    }

    private float _initializedAtTime = -1f;
    public float m_lastOwnerSwitch = 0f;

    public bool IsGeometryStable()
    {
      return global::ValheimVehicles.Services.VehiclePiecesCore.IsReadyForBoundsExpansion(
        Time.time,
        _initializedAtTime,
        m_lastOwnerSwitch,
        m_pieces.Count,
        GetPieceCount());
    }


    public void UpdateTrackedColliders()
    {
      // Update tracked VehicleColliders to ignore.
      Manager.GetComponentsInChildren(vehicleCollidersToIgnore);
    }

    /// <summary>
    /// Recenters the vehicle's ZDO origin to the geometric hull center after every
    /// convex hull rebuild.
    ///
    /// WHY: MBPositionHash offsets are stored as localPosition relative to the
    /// VehiclePiecesController transform origin. Asymmetric building drifts that
    /// origin far from the actual piece layout. ForceUpdateAllPiecePositions then
    /// stamps piece ZDOs to vehiclePosition (= drifted origin), placing them in
    /// the wrong zone sector where the server culls them.
    ///
    /// WHY NOT touch rigidbody/kinematic state:
    /// This fires from OnConvexHullGenerated which can happen while sailing (player
    /// adds a piece mid-voyage). Making the body kinematic or zeroing velocity would
    /// violently interrupt movement. Only ZDO records are updated — the transform
    /// hierarchy is never touched.
    ///
    /// HOW: Pieces are children of the rigidbody transform so their localPosition
    /// is always accurate relative to the body origin. We subtract the XZ geometric
    /// center offset from each localPosition to get the new MBPositionHash relative
    /// to the new center, then shift the root ZDO world position by the same amount.
    /// Y excluded — intentional (buoyancy / terrain).
    /// </summary>
    private IEnumerator RecenterVehicleOriginCoroutine()
    {
      // Wait one fixed-update so we are between physics steps, not mid-integration.
      yield return new WaitForFixedUpdate();

      try
      {
        if (!Manager || !Manager.IsInitialized) yield break;
        if (!m_nview || m_nview.GetZDO() == null) yield break;
        if (!m_nview.IsOwner()) yield break;
        if (MovementController == null || MovementController.m_body == null) yield break;

        // Geometric center of all hull pieces in VehiclePiecesController local space.
        var localCenter = convexHullComponent.GetConvexHullBounds(true).center;

        // Only correct X/Z — Y is intentional (buoyancy / terrain height).
        var xzShift = new Vector3(localCenter.x, 0f, localCenter.z);

        const float recenterThreshold = 2f; // metres
        if (xzShift.magnitude < recenterThreshold) yield break;

        LoggerProvider.LogDebug(
          $"RecenterVehicleOrigin: XZ drift {xzShift.magnitude:F1} m — recentering ZDO offsets (vehicle keeps moving).");

        // Re-snapshot each piece's localPosition minus the XZ drift into MBPositionHash.
        // localPosition is always accurate since pieces are parented to the body.
        // The offset is now relative to the new geometric center.
        foreach (var nv in m_pieces)
        {
          if (!nv) continue;
          var zdo = nv.GetZDO();
          if (zdo == null) continue;
          zdo.Set(VehicleZdoVars.MBPositionHash, nv.transform.localPosition - xzShift);
        }

        // Shift the root ZDO's recorded world position to the new logical center.
        // The body is NOT moved — only the ZDO's stored position changes.
        // Next time ForceUpdateAllPiecePositions runs it will use this corrected origin.
        var worldShift = transform.TransformDirection(xzShift);
        var newWorldOrigin = MovementController.m_body.position + worldShift;
        var rootZdo = m_nview.GetZDO();
        rootZdo.SetPosition(newWorldOrigin);

        LoggerProvider.LogDebug(
          $"RecenterVehicleOrigin: done. New ZDO world origin: {newWorldOrigin}");
      }
      finally
      {
        _recenterCoroutineInstance = null;
      }
    }

    private void RequestRecenterVehicleOrigin()
    {
      // Debounce: only one recentering operation may be in-flight at a time.
      if (_recenterCoroutineInstance != null) return;
      _recenterCoroutineInstance = StartCoroutine(RecenterVehicleOriginCoroutine());
    }

    /// <summary>
    /// Public method to manually trigger vehicle recentering via console command.
    /// Players can use "vehicle recenter" to manually recenter the vehicle origin.
    /// This is safer than automatic recentering which could regress user ships.
    /// </summary>
    public void ManualRecenterVehicleOrigin()
    {
      if (_recenterCoroutineInstance != null)
      {
        LoggerProvider.LogWarning("A recenter operation is already in progress.");
        return;
      }

      if (!m_nview || !m_nview.IsValid())
      {
        LoggerProvider.LogError("Cannot recenter: vehicle network view is invalid.");
        return;
      }

      if (!m_nview.IsOwner())
      {
        LoggerProvider.LogError("Cannot recenter: you must be the owner of the vehicle.");
        return;
      }

      LoggerProvider.LogInfo("Manual vehicle recenter requested by player.");
      RequestRecenterVehicleOrigin();
    }

    /// <summary>
    /// A complete override of OnConvexHullGenerated.
    /// </summary>
    public override void OnConvexHullGenerated(bool hasSucceeded)
    {
      if (!hasSucceeded)
      {
        RequestBoundsRebuild();
        return;
      }


      m_convexHullAPI.PostGenerateConvexMeshes();
      IgnoreAllCollisionsFromConvexColliders();

      if (IsPlayerOwner(m_zdo))
      {
        SaveConvexHullColliderZdoData();
      }

      HasClusterMeshesEnabled = RenderingConfig.EnableVehicleClusterMeshRendering.Value;
      MinClusterThreshold = RenderingConfig.ClusterRenderingPieceThreshold.Value;

      UpdateTrackedColliders();

      FinalizeBoundsGenerationAfterShift();

      InitLandVehicleController();

      // Critical for vehicle stability otherwise it will blast off in a random direction to due colliders internally colliding.
      IgnoreAllVehicleColliders();

      // to accurately place player onboard after rebuild of bounds.
      if (OnboardController != null)
      {
        OnboardController.OnBoundsRebuild();
      }

      OnBoundsChangeUpdateShipColliders();

      // ensures the ram colliders have up to data collision maps.
      if (MovementController != null && MovementController.vehicleRam != null)
      {
        VehicleRamAoe.RegisterVehicleColliders(Manager);
        MovementController.vehicleRam.UpdateColliderCache();
      }

      // allows vehicle to move after rebuild
      CompleteSuccessfulBoundsRebuild();
    }

    protected override void FinalizeBoundsGenerationAfterShift()
    {
      BaseControllerPieceBounds = convexHullComponent.GetConvexHullBounds(true);

      if (Manager != null && Manager.IsRailVehicle)
      {
        var chassis = Manager.GetComponent<Integrations.RailSystem.RailVehicleChassisController>();
        if (chassis != null)
        {
          chassis.RebuildChassis(GetPieceCount() > 0 ? BaseControllerPieceBounds : null);
        }
      }

      if (HasClusterMeshesEnabled && m_pieces.Count >= MinClusterThreshold)
      {
        try
        {
          var objects = m_pieces.Where(x => x != null).Select(x => x.gameObject).ToArray();
          m_meshClusterComponent.GenerateCombinedMeshes(objects);
        }
        catch (Exception e)
        {
          LoggerProvider.LogError($"{e}");
        }
      }
    }

    /// <summary>
    /// Prevents accidents like the ram hitting when the vehicle is rebuilding bounds
    /// </summary>
    public void TempDisableRamsDuringRebuild()
    {
      if (MovementController == null) return;
      var vehicleRamAoeComponents = MovementController.GetComponentsInChildren<VehicleRamAoe>();

      foreach (var vehicleRamAoeComponent in vehicleRamAoeComponents)
      {
        vehicleRamAoeComponent.OnBoundsRebuildStart();
      }
    }

    /// <summary>
    /// Generates the boundary constraint mesh from placed ship chunk boundary pieces.
    /// Should be called during RebuildBounds before convex hull generation.
    /// </summary>
    private void TryGenerateBoundaryConstraintMesh()
    {
      // Generate the mesh collider for efficient constraint checking
      if (HullBoundaryConstraint.GenerateBoundaryMesh(transform))
      {
        LoggerProvider.LogInfo($"✅ Ship boundary constraint mesh generated with vertices: {HullBoundaryConstraint.GetVerticesCount} and boundary objects: {HullBoundaryConstraint.GetObjectsCount}");
      }
    }

// todo move this logic to a file that can be tested
// todo compute the float colliderY transform so it aligns with bounds if player builds underneath boat
    public void OnBoundsChangeUpdateShipColliders()
    {
      if (FloatCollider == null || OnboardCollider == null)
      {
        LoggerProvider.LogWarning(
          "Ship colliders updated but the ship was unable to access colliders on ship object. Likely cause is ZoneSystem destroying the ship");
        return;
      }
      var convexHullBounds = convexHullComponent.GetConvexHullBounds(false, transform.position);

      if (convexHullBounds == null)
      {
        LoggerProvider.LogWarning(
          "Cached convexHullBounds is null this is like a problem with collider setup. Make sure to use custom colliders if other settings are not working");
        return;
      }

      /*
       * @description float collider logic
       * - should match all ship colliders at surface level
       * - surface level eventually will change based on weight of ship and if it is sinking
       */
      var vehicleFloatHeight = GetVehicleFloatHeight();
      var floatColliderCenterOffset =
        new Vector3(BaseControllerPieceBounds.center.x, vehicleFloatHeight,
          BaseControllerPieceBounds.center.z);

      var floatColliderSize = new Vector3(
        Mathf.Max(minColliderSize,
          convexHullBounds.size.x),
        originalFloatColliderSize,
        Mathf.Max(minColliderSize,
          convexHullBounds.size.z));

      var onboardColliderCenter =
        new Vector3(BaseControllerPieceBounds.center.x,
          BaseControllerPieceBounds.center.y,
          BaseControllerPieceBounds.center.z);
      const float additionalHeight = 3f;
      onboardColliderCenter.y += additionalHeight / 2f;

      var onboardColliderSize = new Vector3(
        Mathf.Max(minColliderSize, BaseControllerPieceBounds.size.x),
        Mathf.Max(minColliderSize, BaseControllerPieceBounds.size.y),
        Mathf.Max(minColliderSize, BaseControllerPieceBounds.size.z));
      onboardColliderSize.y += additionalHeight;

      FloatCollider.size = floatColliderSize;
      FloatCollider.transform.localPosition =
        floatColliderCenterOffset;

      OnboardCollider.size =
        onboardColliderSize;
      OnboardCollider.transform.localPosition = onboardColliderCenter;
      Physics.SyncTransforms();
    }

    public void IgnoreNetViewCollidersForList(ZNetView netView,
      List<ZNetView> list)
    {
      IgnoreCollidersForList(
        netView.GetComponentsInChildren<Collider>(true).ToList(), list);
    }

    public void IgnoreCollidersForList(List<Collider> colliders,
      List<ZNetView> list)
    {
      if (list.Count <= 0) return;
      foreach (var listItem in list.ToList())
      {
        if (listItem == null)
        {
          list.Remove(listItem);
          continue;
        }

        var listItemColliders = listItem.GetComponentsInChildren<Collider>();

        foreach (var collider in colliders)
        foreach (var pieceCollider in listItemColliders)
          Physics.IgnoreCollision(collider, pieceCollider, true);
      }
    }

    public void IgnoreCollidersForAnchorPieces(ZNetView netView)
    {
      IgnoreNetViewCollidersForList(netView, m_anchorPieces);
    }

    public void IgnoreCollidersForRamPieces(ZNetView netView)
    {
      IgnoreNetViewCollidersForList(netView, m_ramPieces);
    }

    public void IgnoreCameraCollision(List<Collider> colliders)
    {
      if (Camera.main == null) return;
      var cameraCollider = Camera.main.GetComponent<Collider>();
      foreach (var t in colliders)
      {
        if (t == null) continue;
        Physics.IgnoreCollision(t, cameraCollider, true);
      }
    }

    public static Bounds TransformColliderGlobalBoundsToLocal(Collider collider)
    {
      if (collider == null)
        throw new ArgumentNullException(nameof(collider));

      // Transform global center into local space of the root transform
      var rootTransform = collider.transform.root;
      var localCenter =
        rootTransform.InverseTransformPoint(collider.bounds.center);

      // Adjust the size for scaling (bounds.size is always in world space)
      var localSize = Vector3.Scale(collider.bounds.size,
        Reciprocal(rootTransform.lossyScale));

      // Return the calculated local bounds
      return new Bounds(localCenter, localSize);
    }

    // Helper extension method to get reciprocal scale
    public static Vector3 Reciprocal(Vector3 v)
    {
      return new Vector3(
        v.x != 0 ? 1f / v.x : 0f,
        v.y != 0 ? 1f / v.y : 0f,
        v.z != 0 ? 1f / v.z : 0f
      );
    }

    /// <summary>
    /// todo this would need to rotate a point if the collider is rotated. Or rotate based on ship direction if the collider is not rotated.
    /// </summary>
    /// <param name="boundsCenter"></param>
    /// <param name="boundsSize"></param>
    /// <param name="netView"></param>
    /// <returns></returns>
    private Bounds? EncapsulateColliders(Vector3 boundsCenter,
      Vector3 boundsSize,
      GameObject netView)
    {
      if (netView.gameObject.name.StartsWith(PrefabNames.KeelColliderPrefix))
        return null;

      var outputBounds = new Bounds(boundsCenter, boundsSize);
      var colliders = netView.GetComponentsInChildren<Collider>(false);

      // filters only physical layers
      var filteredColliders =
        ConvexHullAPI.FilterColliders(colliders.ToList());

      foreach (var collider in filteredColliders)
      {
        var rendererGlobalBounds = TransformColliderGlobalBoundsToLocal(collider);
        outputBounds.Encapsulate(rendererGlobalBounds);
      }

      return outputBounds;
    }

    /// <summary>
    /// Gets all colliders even inactive ones, so they can ignore the vehicles colliders that should not interact with pieces aboard a vehicle
    /// </summary>
    /// If only including active colliders, this would cause a problem if a WearNTear Piece updated its object and the collider began interacting with the vehicle
    /// <param name="netView"></param>
    /// <returns></returns>
    public static List<Collider> GetCollidersInPiece(GameObject netView,
      bool includeInactive = true)
    {
      return [.. netView.GetComponentsInChildren<Collider>(includeInactive)];
    }

    /// <summary>
    /// Allows getting combined bounds of all colliders within a piece. If InactiveIsIncluded this can be extremelyh inaccurate if the colliders have not synced nearby to the object's position.
    /// </summary>
    /// <param name="netView"></param>
    /// <param name="includeInactive"></param>
    /// <returns></returns>
    public Bounds GetCombinedColliderBoundsInPiece(GameObject netView,
      bool includeInactive = false)
    {
      if (m_prefabPieceDataItems.TryGetValue(netView.gameObject, out var data) && data.ColliderPointData.HasValue)
      {
        return data.ColliderPointData.Value.LocalBounds;
      }
      var colliders = GetCollidersInPiece(netView, includeInactive);
      var bounds = new Bounds(Vector3.zero, Vector3.zero);

      foreach (var collider in colliders)
      {
        if (collider == null) continue;
        if (bounds.size == Vector3.zero)
        {
          bounds = collider.bounds;
        }
        bounds.Encapsulate(collider.bounds);
      }

      return bounds;
    }

/*
 * Functional that updates targetBounds, useful for updating with new items or running off large lists and updating the newBounds value without mutating rigidbody values
 * As a safety measure it will never update the vehicle bounds directly.
 */
    public Bounds EncapsulateBounds(GameObject go, Bounds tempBounds)
    {
      var door = go.GetComponentInChildren<Door>();
      var ladder = go.GetComponent<RopeLadderComponent>();
      var isRope = go.name.Equals(PrefabNames.MBRopeLadder);

      if (!door && !ladder && !isRope && !SailPrefabs.IsSail(go.name)
          && !RamPrefabRegistry.IsRam(go.name))
      {
        var newBounds =
          EncapsulateColliders(tempBounds.center, tempBounds.size,
            go);
        if (newBounds != null)
          return new Bounds(newBounds.Value.center, newBounds.Value.size);
      }

      return new Bounds(tempBounds.center, tempBounds.size);
    }

  #region IPieceController

    public override int GetPieceCount()
    {
      if (m_zdo == null)
        return base.GetPieceCount();

      var count =
        m_zdo.GetInt(VehicleZdoVars.MBPieceCount,
          m_pieces.Count);
      return count;
    }

    public bool CanRaycastHitPiece()
    {
      return true;
    }

    public bool CanDestroy()
    {
      return GetPieceCount() == 0;
    }

  #endregion

  #region IVehicleSharedProperties

    public VehiclePiecesController? PiecesController
    {
      get => this;
      set
      {
        // do nothing.
      }
    }

    public VehicleMovementController? MovementController
    {
      get;
      set;
    }
    public VehicleConfigSyncComponent? VehicleConfigSync
    {
      get;
      set;
    }
    public VehicleOnboardController? OnboardController
    {
      get;
      set;
    }
    public VehicleManager Manager
    {
      get;
      set;
    } = null!;
    public ZNetView? m_nview
    {
      get;
      set;
    }
    public ZDO? m_zdo
    {
      get;
      set;
    }

    public bool IsControllerValid => Manager.IsControllerValid;
    public bool IsInitialized => Manager.IsInitialized;
    public bool IsDestroying => Manager.IsDestroying;

  #endregion

  }