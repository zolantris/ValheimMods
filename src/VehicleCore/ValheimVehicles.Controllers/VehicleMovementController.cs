#region

  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Linq;
  using UnityEngine;
  using UnityEngine.Serialization;
  using ValheimVehicles.Components;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.ConsoleCommands;
  using ValheimVehicles.Constants;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Interfaces;
  using ValheimVehicles.Patches;
  using ValheimVehicles.Prefabs.Registry;
  using ValheimVehicles.Propulsion.Rudder;
  using ValheimVehicles.Shared.Constants;
  using ValheimVehicles.SharedScripts;
  using ValheimVehicles.Structs;
  using ValheimVehicles.Controllers;
  using ValheimVehicles.Services;
  using Zolantris.ModUtils;
  using Zolantris.ModUtils.Power;
  using Logger = Jotunn.Logger;

#endregion

  namespace ValheimVehicles.Controllers;

  public class VehicleMovementController : ValheimBaseGameShip, IVehicleMovement, IVehicleSharedProperties,
    IValheimShip,
    IMonoUpdater,
    global::ValheimVehicles.Interfaces.IVehicleMovementHost
  {
    public enum DirectionChange
    {
      Forward,
      Backward,
      Stop
    }

    public enum PhysicsTarget
    {
      VehicleShip,
      VehiclePieces
    }

    public enum VehiclePhysicsState
    {
      Land,
      Air,
      Sea,
      Submerged
    }

    private const float InitialTargetHeight = 0f;

    public const string m_attachAnimation = "Standing Torch Idle right";

    public const float m_balanceForce = 0.03f;

    public const float m_liftForce = 20f;

    // combo of Z and X enum
    public const RigidbodyConstraints FreezeBothXZ = (RigidbodyConstraints)80;

    public const string vehicleKeyPrefix = "valheim_vehicle";

    private const float MaxFlightOffset = 10000f;

    private const string InUseMessage = "$msg_inuse";

    public static PhysicsTarget PhysicsSyncTarget = PhysicsTarget.VehicleShip;

    public static bool CanRunSidewaysWaterForceUpdate = true;
    public static bool CanRunBackWaterForce = true;
    public static bool CanRunForwardWaterForce = true;
    public static bool CanRunRightWaterForce = true;
    public static bool CanRunLeftWaterForce = true;

    public static float maxFlyingHeight = 5000f;

    private static float buoyancyThreshold = -1f;

    public bool isAnchored;

    public SteeringWheelComponent lastUsedWheelComponent;
    public Vector3 detachOffset = new(0f, 0.5f, 0f);
    public float m_rudderSpeed = 0.5f;
    public VehicleZSyncTransform zsyncTransform;

    public bool isBeached;

    [FormerlySerializedAs("TargetHeightObj")]
    public GameObject DebugTargetHeightObj;

    public Vector3 lastPosition = Vector3.zero;
    public float lastPositionUpdate;

    public string vehicleMapKey = "";

    public float floatSizeOverride;

    public float groundHeightPaddingOffset = 2f;

    public Vector3 currentUpwardsForce = Vector3.zero;
    public Vector3 currentUpwardsForceVelocity = Vector3.zero;

    public bool CanApplyWaterEdgeForce = true;
    public bool CanAnchor;

    public float lastFlyingDt;
    public bool cachedFlyingValue;

    public float cachedMaxDepthOffset;

    public float directionalForceUnanchored = 0.15f;
    public float directionalForceSubmarine = 0.05f;
    public float directionalForceAnchored = 0.075f;
    public float maxForce = 0.5f;

    public Vector3 vehicleAutomaticCenterOfMassPoint = Vector3.zero;
    public Transform DamageColliders = null!;
    public VehicleRamAoe? vehicleRam;

    public bool isHoldingBreak;

    public bool shouldUpdateLandInputs = true;

    public float localCenterOfMassOffset;

    public RigidbodyConstraints FreezeXZRotation =
      RigidbodyConstraints.FreezeRotationZ | RigidbodyConstraints.FreezeRotationX;

    public bool isPlayerHaulingVehicle;
    public Player? HaulingPlayer;
    public Zolantris.ModUtils.Interfaces.IVehicleHaulAnchor? HaulingRopeComponent;

    public float centerOfMassForceOffsetDifferenceMultiplier = 1f;

    public static float haulMoveSpeed = 1.5f;
    public static float haulRotationSpeed = 1f;

    private ShipFloatation? _currentShipFloatation;

    private Coroutine? _debouncedForceTakeoverControlsInstance;
    private CoroutineHandle _teleportWatchdogCoroutine;

    // todo remove if unused or make this a getter. Might not be safe from null references though.
    // private GameObject _piecesContainer;
    private GameObject _ghostContainer;
    private bool _hasRegister;
    private ImpactEffect _impactEffect;

    // flying mechanics
    private bool _isAscending;
    private bool _isDescending;
    private bool _isAscendToggled = false;
    private bool _isDescendToggled = false;

    // prevents updating repeatedly firing while the key is down
    private bool _isHoldingAnchor;
    private float _lastHighestGroundPoint;

    private bool _prevGravity = true;

    private float _previousTargetHeight;

    private VehiclePhysicsState _previousVehiclePhysicsState;

    // The rudder force multiplier applied to the ship speed
    private float _rudderForce = 1f;

    private AnchorState _vehicleAnchorState = AnchorState.Idle;
    private readonly AnchorHelmInputQueue _anchorHelmInputQueue = new();

    private GameObject _vehiclePiecesContainerInstance;

    private Vector3 anchorSmoothVelocity = Vector3.zero;

    private bool HasPendingAnchor;

    private float lastForceUpdateTimer;

    private float lastSyncTargetHeight;
    private float lastUpdateWindControlStatus;

    internal bool m_backwardPressed;

    private bool m_cachedWindControlStatus;

    internal bool m_forwardPressed;

    internal float m_rudder;
    internal float m_rudderValue;
    public float RudderValue => m_rudderValue;

    internal float m_sendRudderTime;

    private float maxYLinearVelocity = 10f;
    private GUIStyle myButtonStyle;
    private float prevBackUpwardsForce;
    private float prevCenterUpwardsForce;

    private float prevFrontUpwardForce;
    private float prevLeftUpwardsForce;
    private float prevRightUpwardsForce;
    private Ship.Speed vehicleSpeed;

    private float vehicleStatSyncTimer;

    // hauling config values
    public static float minHaulFollowDistance = 2f;
    public static float maxHaulFollowDistance = 50f;
    public static float HaulingOffsetLowestPointBuffer = 1f;
    public float distanceMovedSinceHaulTick = 0f;

  #region controls handoff vars

    private Coroutine? _controlHandoffPhysicsRoutine;

    private bool _isControlHandoffInProgress;

    private bool _controlHandoffWasKinematic;

    private const int ControlHandoffSettleFixedFrames = 3;

  #endregion

    public AnchorState vehicleAnchorState
    {
      get => _vehicleAnchorState;
      set
      {
        _vehicleAnchorState = value;
        isAnchored = IsAnchorDropped(_vehicleAnchorState);
      }
    }

    public BoxCollider? OnboardCollider =>
      Manager != null ? Manager.OnboardCollider : null;

    public Rigidbody rigidbody => m_body;
    public Transform AttachPoint { get; set; }
    public bool HasOceanSwayDisabled { get; set; }

    public GameObject RudderObject { get; set; }

    public bool isCreative => Manager != null && Manager.isCreative;

    private Ship.Speed VehicleSpeed => GetSpeedSetting();

    public Transform ShipDirection { get; set; } = null!;

    public static List<VehicleMovementController> Instances { get; } = [];

    public static List<IMonoUpdater> MonoUpdaterInstances { get; } = [];

    public static float staminaHaulCost = 5;
    public static bool ShouldHaulingLineSnapOnZeroStamina = false;

    public BoxCollider? FloatCollider =>
      Manager != null ? Manager.FloatCollider : null;

    public Transform ControlGuiPosition
    {
      get => m_controlGuiPos;
      set => m_controlGuiPos = value;
    }

    private bool IsNotFlying =>
      !IsFlying();

    public static bool HasPieceSyncTarget =>
      PhysicsSyncTarget == PhysicsTarget.VehiclePieces;

    public ShipFloatation ShipFloatationObj
    {
      get
      {
        if (_currentShipFloatation != null) return _currentShipFloatation.Value;
        _currentShipFloatation = GetShipFloatationObj();
        return _currentShipFloatation.Value;
      }
    }

    public static bool IsBallastAndFlightDisabled =>
      !PropulsionConfig.AllowFlight.Value &&
      !Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled;


    // todo getButtonDef and listen for press state directly
    public bool GetAscendKeyPress =>
      ZInput.GetButton("Jump") || ZInput.GetButton("JoyJump");

    // todo getButtonDef and listen for press state directly
    public bool GetDescendKeyPress =>
      ZInput.GetButton("Crouch") || ZInput.GetButton("JoyCrouch");

    public bool CanDescend =>
      (Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled && IsNotFlying) || IsFlying();

    public FrozenRigidbodySync? m_frozenSync;

    internal override void Awake()
    {
      AwakeSetupShipComponents();
      _parentSyncRoutine = new CoroutineHandle(this);
      _teleportWatchdogCoroutine = new CoroutineHandle(this);
      _rotationFixRoutine = new CoroutineHandle(this);
      DamageColliders = VehicleManager.GetVehicleMovementDamageColliders(transform);
      m_nview = GetComponent<ZNetView>();

      var excludedLayers = LayerMask.GetMask("piece", "piece_nonsolid");
      m_body.excludeLayers = excludedLayers;

      if (IsDedicatedServer() && m_body != null)
      {
        m_body.isKinematic = true;
        m_body.useGravity = false;
      }

      if (!m_nview) m_nview = GetComponent<ZNetView>();

      if (PropulsionConfig.AllowFlight.Value) OnFlightChangePolling();

      base.Awake();
    }

    public bool isWaitingForParentVehicleToBeReady = false;
    public bool HasInitializedParentVehicle => !isWaitingForParentVehicleToBeReady && Manager.VehicleParent != null;

    public void Start()
    {
      Setup();
      UpdateLandVehicleHeightIfBelowGround();

      this.WaitForZNetView(nv =>
      {
        var parentZdoId = nv.GetZDO().GetInt(VehicleZdoVars.MBParentId);
        isWaitingForParentVehicleToBeReady = parentZdoId != 0;

        if (isWaitingForParentVehicleToBeReady) parentPositionTimerCheck = Stopwatch.StartNew();
      });
    }

    public void SetHaulingVehicle(Player? player, Zolantris.ModUtils.Interfaces.IVehicleHaulAnchor? ropeComponent, bool isHauling)
    {
      distanceMovedSinceHaulTick = 0f;

      isPlayerHaulingVehicle = isHauling;
      HaulingPlayer = isHauling ? player : null;
      HaulingRopeComponent = isHauling ? ropeComponent : null;
    }

    public void UpdateAnchorCapabilities()
    {
      if (Manager == null || PiecesController == null) return;
      var nextAnchorState = Manager.IsLandVehicle || IsFlying();
      if (!nextAnchorState) nextAnchorState = PiecesController.m_anchorPieces.Count > 0;
      CanAnchor = nextAnchorState;
    }

    private void Update()
    {
      if (Manager == null) return;
      if (Manager.IsLandVehicle)
      {
        var hasControllingPlayer = HaveControllingPlayer();

        // Edge case but the player could be detached. This guard allows the next anchor click if returning to the controls.
        if (!hasControllingPlayer)
        {
          if (_isHoldingAnchor) _isHoldingAnchor = false;
          return;
        }

        OnAnchorKeyPress();
        // UpdateBreakingControls();
        return;
      }

      OnControllingWithHotKeyPress();

      // only should be run on Ships for now.
      // todo split updates between land and ships.
      AutoVerticalFlightUpdate();
    }

    private void OnEnable()
    {
      Instances.Add(this);
      MonoUpdaterInstances.Add(this);
      _rotationFixRoutine.Start(ShipFixRoutine());
    }

    private void OnDisable()
    {
      _rotationFixRoutine.Stop();
      if (_hasRegister) UnregisterRPCListeners();
      Instances.Remove(this);
      MonoUpdaterInstances.Remove(this);
    }

    private global::ValheimVehicles.Providers.VehicleMovementDispatcher? _movementDispatcher;
    public global::ValheimVehicles.Providers.VehicleMovementDispatcher MovementDispatcher => _movementDispatcher ??= new();

    private void OnDestroy()
    {
      _movementDispatcher?.Clear();
      RemovePlayersBeforeDestroyingBoat();
    }

    /// <summary>
    /// Heavy collider iterations but very accurate should happen 1 time per LandVehicle-WaterVehicle collision. Allows nesting vehicles.
    /// </summary>
    /// <param name="collision"></param>
    /// <returns></returns>
    public bool TryAddVehicleWithinBoat(Collision collision)
    {
      if (collision.transform.name.Contains("animated")) return false;

      var handled = false;

      var isVehicleCollider = PrefabNames.IsVehicleCollider(collision.transform.name);

      if (isVehicleCollider || PrefabNames.IsVehiclePiecesContainer(collision.transform.name))
        foreach (var c in collision.contacts)
        {
          if (c.thisCollider.GetComponentInParent<Character>() ||
              c.thisCollider.GetComponentInParent<Character>()) continue;
          if (PrefabNames.IsVehicleCollider(c.thisCollider.name) || PrefabNames.IsVehicleCollider(c.otherCollider.name))
          {
            Physics.IgnoreCollision(c.otherCollider, c.thisCollider, true);
            handled = true;
          }
        }

      if (!Manager.IsLandVehicle && collision.transform.name.Contains(PrefabNames.LandVehicle))
      {
        var otherManager = collision.collider.GetComponentInParent<VehicleManager>();
        var colliders = otherManager.transform.GetComponentsInChildren<Collider>();
        var disabledColliders = new List<Collider>();

        foreach (var collider in colliders)
        {
          if (!collider.enabled) continue;
          collider.enabled = false;
          disabledColliders.Add(collider);
        }

        handled = true;

        if (otherManager == null || otherManager.PiecesController == null || otherManager.MovementController == null ||
            Manager.PiecesController == null || PiecesController == null) return false;
        otherManager.MovementController.isWaitingForParentVehicleToBeReady = true;
        if (!otherManager.MovementController.m_body.isKinematic)
        {
          otherManager.MovementController.m_body.linearVelocity = Vector3.zero;
          otherManager.MovementController.m_body.angularVelocity = Vector3.zero;
          otherManager.MovementController.m_body.isKinematic = true;
        }
        if (!m_body.isKinematic)
        {
          m_body.linearVelocity = Vector3.zero;
          m_body.angularVelocity = Vector3.zero;
        }
        // nest the vehicle. This will not parent it, but it will bind the piece to the parent position, ensuring things are accurately synced.
        // Manager.PiecesController.AddNewPiece(otherManager.Manager.m_nview);

        VehicleManager.AddVehicleParent(Manager, otherManager.Manager, Manager.Config.ForceDocked);

        var otherPieceDataItems = otherManager.PiecesController.m_prefabPieceDataItems.Values;
        var thisPiecesDataItems = PiecesController.m_prefabPieceDataItems.Values;
        foreach (var thisPieceData in thisPiecesDataItems)
        foreach (var otherPieceData in otherPieceDataItems)
        foreach (var thisPieceCollider in thisPieceData.AllColliders)
        {
          if (thisPieceCollider == null) continue;
          foreach (var otherPieceCollider in otherPieceData.AllColliders)
          {
            if (!thisPieceCollider || !otherPieceCollider) continue;
            if (otherPieceCollider.GetComponentInParent<Character>() ||
                thisPieceCollider.GetComponentInParent<Character>()) continue;
            Physics.IgnoreCollision(thisPieceCollider, otherPieceCollider, true);
          }
        }

        m_body.linearVelocity = Vector3.zero;
        m_body.angularVelocity = Vector3.zero;
        foreach (var disabledCollider in disabledColliders)
        {
          if (disabledCollider.enabled) continue;
          disabledCollider.enabled = true;
        }

        otherManager.MovementController.OnParentReady(Manager);
      }

      return handled;
    }

    public bool TryBailOnCollisionOfDifferentVehicleType(Collision collision)
    {
      if (PrefabNames.IsVehiclePiecesContainer(collision.collider.name))
      {
        var otherVPC = collision.collider.GetComponentInParent<VehiclePiecesController>();
        if (!otherVPC) return true;
        if (otherVPC.Manager == Manager) return true;

        // do not allow different ship types to collide.
        if (otherVPC.Manager.IsLandVehicle != Manager.IsLandVehicle) return true;
      }

      return false;
    }

    private void OnCollisionEnter(Collision collision)
    {
      if (PiecesController == null || vehicleRam == null || !vehicleRam.enabled) return;
      if (collision.collider.gameObject.layer == LayerHelpers.TerrainLayer) return;

      if (TryAddVehicleWithinBoat(collision)) return;
      if (IsSwivelCollision(collision)) return;
      if (TryBailOnCollisionOfDifferentVehicleType(collision)) return;

      if (LayerHelpers.IsContainedWithinLayerMask(collision.collider.gameObject.layer, LayerHelpers.PhysicalLayerMask))
        vehicleRam.OnCollisionEnterHandler(collision);
    }

    public bool IsSwivelCollision(Collision collision)
    {
      return collision.rigidbody && collision.rigidbody.name.StartsWith("animated") &&
             collision.rigidbody.transform.parent.name.StartsWith(PrefabNames.SwivelPrefabName);
    }

    private void OnCollisionStay(Collision other)
    {
      var otherCollider = other.collider;
      var currentCollider = other.contactCount;

      foreach (var contactPoint in other.contacts)
      {
        LoggerProvider.LogDebugDebounced(contactPoint.thisCollider.name);
        LoggerProvider.LogDebugDebounced(contactPoint.otherCollider.name);
      }

      if (m_body != null && !m_body.isKinematic)
      {
        ClampVehicleAcceleration();
      }
    }

    //     private void OnCollisionStay(Collision collision)
//     {
//       if (PiecesController == null) return;
//       if (IsSwivelCollision(collision))
//       {
//         return;
//       }
//       if (collision.transform.root == transform || collision.transform.root == PiecesController.transform)
//       {
//         return;
//       }
//
// #if DEBUG
//       // allows landvehicles within the vehicle, requires a PiecesController reparent likely.
//       // if (collision.relativeVelocity.magnitude < 2 && collision.transform.root.name.StartsWith(PrefabNames.LandVehicle) && collision.contactCount > 0)
//       // {
//       // should only ignore for convexHull collider (not the damage trigger variant)
//       // var thisCollider = collision.contacts[0].thisCollider;
//       //   if (this.Collider.name.StartsWith("ValheimVehicles_ConvexHull") || thisCollider.name.StartsWith("convex_tread_collider"))
//       //   {
//       //     Physics.IgnoreCollision(collision.collider, thisCollider, true);
//       //   }
//       //   if (transform.root.name.StartsWith(PrefabNames.LandVehicle))
//       //   {
//       //     PiecesController.AddTemporaryPiece(transform.root.GetComponent<ZNetView>());
//       //   }
//       // }
// #endif
//
//       if (vehicleRam != null && LayerHelpers.IsContainedWithinLayerMask(collision.collider.gameObject.layer, LayerHelpers.PhysicalLayerMask))
//       {
//         vehicleRam.OnCollisionEnterHandler(collision);
//       }
//     }

    private void OnTriggerEnter(Collider collider)
    {
      if (vehicleRam == null) return;
      if (collider.gameObject.layer == LayerHelpers.TerrainLayer) return;
      vehicleRam.OnTriggerEnterHandler(collider);
    }

    private string ResolveActiveMovementModeId()
    {
      if (Manager == null) return "raft";
      return global::ValheimVehicles.Providers.VehicleMovementProviderBootstrap.ResolveModeId(
        Manager.vehicleVariant,
        Manager.IsRailVehicle,
        IsSubmerged());
    }

    private global::ValheimVehicles.Interfaces.VehicleMovementContext CreateMovementContext(string modeId)
    {
      return new global::ValheimVehicles.Interfaces.VehicleMovementContext(
        this,
        Manager,
        modeId,
        Time.fixedDeltaTime,
        m_nview != null && m_nview.IsValid() && m_nview.IsOwner(),
        this);
    }

    bool global::ValheimVehicles.Interfaces.IVehicleMovementHost.IsRailVehicle => Manager != null && Manager.IsRailVehicle;
    bool global::ValheimVehicles.Interfaces.IVehicleMovementHost.IsLandVehicle => Manager != null && Manager.IsLandVehicle;
    bool global::ValheimVehicles.Interfaces.IVehicleMovementHost.IsSubmerged => IsSubmerged();
    bool global::ValheimVehicles.Interfaces.IVehicleMovementHost.IsFlying => IsFlying();
    bool global::ValheimVehicles.Interfaces.IVehicleMovementHost.IsAnchored => isAnchored;

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.LockKinematicForRail()
    {
      if (m_body != null && !m_body.isKinematic) m_body.isKinematic = true;
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteLandFixedUpdate()
    {
      UpdateVehicleLandSpeed();
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteLandControlsUpdate()
    {
      if (LandMovementController != null)
      {
        LandMovementController.SetTurnInput(m_rudderValue);
        UpdateLandVehicleStatsIfNecessary();
      }
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteLandPowerHudUpdate()
    {
      // Land power HUD state and throttling now live in LandMovementProvider.
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteWaterAndFloatationFixedUpdate()
    {
      ExecuteOwnerWaterOrFlightFixedUpdate();
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteSubmarineBallastFixedUpdate()
    {
      ExecuteOwnerWaterOrFlightFixedUpdate();
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteBallastControlsUpdate()
    {
    }

    void global::ValheimVehicles.Interfaces.IVehicleMovementHost.ExecuteWaterControlsUpdate()
    {
    }

    private void ExecuteOwnerWaterOrFlightFixedUpdate()
    {
      UpdateColliderPositions();

      var isFlying = IsFlying();

      if (!ShipFloatationObj.IsAboveBuoyantLevel || !isFlying)
        if (m_body.constraints != RigidbodyConstraints.None)
          m_body.constraints = RigidbodyConstraints.None;

      if (!ShipFloatationObj.IsAboveBuoyantLevel && !isFlying)
        UpdateShipFloatation(ShipFloatationObj);
      else if (isFlying)
        UpdateFlyingVehicle();
      else if (PrefabConfig.EnableLandVehicles.Value && Manager.IsLandVehicle)
        UpdateVehicleLandSpeed();

      if (isAnchored) ApplyAnchorAngularBrake();
      ApplyRudderRotationForce();
      ApplyTurnStability();
      ApplyRudderLinearForce();
      ClampVehicleAcceleration();
    }

    private bool CanRunPoweredVehicle()
    {
      if (Manager == null || !Manager.IsLandVehicle) return true;
      var ctx = CreateMovementContext(ResolveActiveMovementModeId());
      return MovementDispatcher.CanMove(ctx.MovementModeId, in ctx);
    }

    private CoroutineHandle _parentSyncRoutine;
    private CoroutineHandle _rotationFixRoutine;

    public void OnParentReady(VehicleManager vehicleParent)
    {
      if (parentPositionTimerCheck != null && parentPositionTimerCheck.IsRunning) parentPositionTimerCheck.Reset();
      if (_parentSyncRoutine.IsRunning) return;
      _parentSyncRoutine.Start(SyncToParentPosition(vehicleParent));
    }

    public static float ParentSyncMinimumDelayInMs = 5;

    /// <summary>
    /// - raycast or check if still within a boundary of the parent. Maybe just by doing a manual box collider check.
    /// - additionally we need to confirm that the vehicle is not just left and returned.
    /// - WIP: We likely need a box collider dedicated to this.
    /// </summary>
    /// <returns></returns>
    public IEnumerator CheckIfVehicleIsOnParent()
    {
      if (Manager.VehicleParent == null) yield break;
    }

    public static float maxDockDistance = 300f;

    public bool IsVehicleParentWithinDockDistance()
    {
      if (Manager == null || Manager.VehicleParent == null || Manager.OnboardCollider == null ||
          Manager.VehicleParent.OnboardCollider == null) return false;

      var parentClosestPoint = Manager.VehicleParent.OnboardCollider.ClosestPoint(Manager.transform.position);
      var currentClosesPoint = Manager.OnboardCollider.ClosestPoint(Manager.VehicleParent.transform.position);

      var deltaDistance = Vector3.Distance(currentClosesPoint, parentClosestPoint);

      return deltaDistance <= PrefabConfig.VehicleDockVerticalHeight.Value;
    }

    public bool TrySyncVehicleToParent(ZNetView netView)
    {
      if (!netView) return false;
      try
      {
        if (Manager.VehicleParent == null)
        {
          VehicleManager.RemoveVehicleParent(Manager);
          return false;
        }

        var isWithinDockDistance = IsVehicleParentWithinDockDistance();
        if (!isWithinDockDistance)
        {
          parentPositionTimerCheck?.Reset();
          VehicleManager.RemoveVehicleParent(Manager);
          return false;
        }

        return true;
      }
      catch (Exception e)
      {
        LoggerProvider.LogError($"Error while syncing parent {e}");
        return false;
      }
    }

    public IEnumerator SyncToParentPosition(VehicleManager vehicleParent)
    {
      if (LandMovementController == null)
        yield break;

      if (vehicleParent == null)
      {
        LoggerProvider.LogMessage(
          "The parent is null. This is likely a bug or the vehicle is detached. Skipping sync to prevent bad state.");

        VehicleManager.RemoveVehicleParent(Manager);

        yield break;
      }

      isWaitingForParentVehicleToBeReady = true;
      m_body.isKinematic = true;
      Manager.VehicleParent = vehicleParent;

      TryAddOrRemoveFrozenSync();
      // do not immediately run. This lets unity run an update loop
      yield return new WaitForFixedUpdate();

      ZNetView? netView = null;
      yield return this.WaitForZNetViewCoroutine(nv => netView = nv);
      if (netView == null) yield break;

      // this is relative to parent. But our rigidbody is not within the parent, just synced in same world + local position.
      if (!TrySyncVehicleToParent(netView)) yield break;

      if (!TrySyncVehicleToParent(netView)) yield break;

      var timer = Stopwatch.StartNew();

      // coroutine evaluation local methods

      bool IsExpired()
      {
        return timer.ElapsedMilliseconds > ParentSyncMinimumDelayInMs;
      }

      bool IsActivatedThis()
      {
        return PiecesController != null && ((BasePiecesController)PiecesController).IsInitialPieceActivationComplete &&
               PiecesController.m_convexHullAPI.convexHullMeshColliders.Count > 0;
      }

      bool IsActivatedOther()
      {
        return Manager.VehicleParent != null && Manager.VehicleParent.PiecesController != null &&
               ((BasePiecesController)Manager.VehicleParent.PiecesController).IsInitialPieceActivationComplete &&
               Manager.VehicleParent.PiecesController.m_convexHullAPI.convexHullMeshColliders.Count > 0;
      }

      while (!IsExpired())
      {
        if (!TrySyncVehicleToParent(netView)) yield break;
        yield return new WaitForFixedUpdate();
      }

      if (!IsActivatedThis() || !IsActivatedOther())
      {
        isWaitingForParentVehicleToBeReady = false;
        Manager.VehicleParent = null;
        VehiclePiecesController.RemoveVehicleDataFromZdo(netView.GetZDO());
        TryAddOrRemoveFrozenSync();
        yield break;
      }

      if (!TrySyncVehicleToParent(netView)) yield break;
      yield return new WaitForFixedUpdate();

      isWaitingForParentVehicleToBeReady = false;

      parentPositionTimerCheck?.Reset();

      // additional call in case add dockpoint was not ready before.
      if (Manager.PiecesController == null || Manager.VehicleParent == null ||
          Manager.VehicleParent.Manager.PiecesController == null) yield break;


      // TODO re-evaluate this logic. This is calling to add a vehicle positional point during a sync but it's likely not needed. 
      // if (Manager.PiecesController.m_dockAnchor != null && Manager.VehicleParent.Manager.PiecesController.m_dockAnchor != null)
      // {
      //   Manager.PiecesController.m_dockAnchor.AddDockPoint(Manager.VehicleParent.Manager.PiecesController.m_dockAnchor);
      // }
    }

    public static float velocityFreezeTarget = 2f;

    public static float ForceDockRotationSpeed = 2.5f;

    // public static float ForceDockPositionSpeed = 2.5f;
    public static float ForceDockOffsetMultiplier = 1.0f;

    public static float minSpeed = 0.5f;
    public static float maxSpeed = 10f;
    public static float maxStepPerFrame = 1.5f;

    public static float dockUpdateDelta = 0.2f;

    public bool TryUpdateVehicleDockPosition()
    {
      if (Manager.VehicleParent == null) return false;
      var parentPieceController = Manager.VehicleParent.PiecesController;
      if (parentPieceController == null || parentPieceController.m_dockAnchor == null) return false;
      if (PiecesController == null || PiecesController.m_dockAnchor == null) return false;

      if (m_body == null || !m_body.isKinematic)
      {
        LoggerProvider.LogWarning("Docking a vehicle requires a kinematic Rigidbody.");
        return false;
      }

      if (!Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.TryGetDockAttachPoint(PiecesController.m_dockAnchor, out var ourAnchorTransform) || ourAnchorTransform == null)
        return false;
      if (!Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.TryGetDockAttachPoint(parentPieceController.m_dockAnchor, out var targetAnchorTransform) || targetAnchorTransform == null)
        return false;

      // --- Rotation: we want our anchor to face into the target anchor (opposite direction)
      var targetAnchorFacing =
        QuaternionExtensions.LookRotationSafe(-targetAnchorTransform.forward, targetAnchorTransform.up);
      var localAnchorRotation = ourAnchorTransform.rotation;
      var rotationDelta = targetAnchorFacing * Quaternion.Inverse(localAnchorRotation);

      var desiredWorldRotation = rotationDelta * m_body.rotation;

      // --- Position: offset from m_body origin to our anchor (in world space, not local!)
      var position = m_body.position;
      var anchorWorldOffset = ourAnchorTransform.position - position;

      // Apply desired rotation to the world offset
      var rotatedAnchorOffset = rotationDelta * anchorWorldOffset;

      var offsetFromTarget = targetAnchorTransform.forward * ForceDockOffsetMultiplier;
      var targetWorldAnchorPos = targetAnchorTransform.position + offsetFromTarget;

      var desiredWorldPosition = targetWorldAnchorPos - rotatedAnchorOffset;

      var deltaDistance = Vector3.Distance(position, desiredWorldPosition);

      // frozen sync will handle this instead.
      if (deltaDistance < dockUpdateDelta) return false;

      var maxLerpFactor = 1f; // full movement
      var minLerpFactor = 0.01f; // minimum lerp per frame
      var distanceFalloff = 2.5f; // how quickly we slow near the target

      var lerpT = Mathf.Clamp01(Time.fixedDeltaTime * distanceFalloff / deltaDistance /
                                PrefabConfig.VehicleDockPositionChangeSpeed.Value);
      lerpT = Mathf.Clamp(lerpT, minLerpFactor, maxLerpFactor);


      var newPosition = Vector3.Lerp(m_body.position, desiredWorldPosition, lerpT);

      var newRotation =
        Quaternion.Slerp(m_body.rotation, desiredWorldRotation, Time.fixedDeltaTime * ForceDockRotationSpeed);

      m_body.Move(newPosition, newRotation);

      return true;
    }

    public static float frozenDistanceThreshold = 0.001f;

    public bool TryUpdateFrozenSyncFromVelocity()
    {
      if (m_frozenSync == null) return false;
      if (!m_frozenSync.m_targetBody)
      {
        m_frozenSync = null;
        return false;
      }

      // docked vehicles are always frozen
      // freeze automatically if going fast.
      var isAboveKinematicThreshold = m_frozenSync.m_targetBody.linearVelocity.magnitude > velocityFreezeTarget;
      var shouldFreeze = Manager.ForceDocked;

      if (!m_frozenSync.isFrozen && shouldFreeze)
      {
        m_body.isKinematic = true;
        m_frozenSync.SetFrozenState(true);
        return true;
      }

      if (m_frozenSync.isFrozen && !shouldFreeze)
      {
        m_body.isKinematic = false;
        m_frozenSync.SetFrozenState(false);
        return false;
      }

      if (m_frozenSync.isFrozen)
      {
        // run fixedUpdate if we are nearby the frozen point already. Otherwise, run the dock update until it's synced.
        if (isAboveKinematicThreshold)
          m_frozenSync?.FixedUpdate();
        else if (Manager.ForceDocked && TryUpdateVehicleDockPosition())
          m_frozenSync.SyncFrozenPosition();
        else
          m_frozenSync?.FixedUpdate();
      }

      return false;
    }

    private Stopwatch? parentPositionTimerCheck;

    public void ParentDistanceCheck()
    {
      if (parentPositionTimerCheck == null) parentPositionTimerCheck = Stopwatch.StartNew();
      if (parentPositionTimerCheck.ElapsedMilliseconds < 5000) return;
      if (!isActiveAndEnabled) return;
      if (!this.IsNetViewValid()) return;

      var isWithinRange = IsVehicleParentWithinDockDistance();
      if (!isWithinRange) VehicleManager.RemoveVehicleParent(Manager);
    }

    private static bool IsDedicatedServer()
    {
      return VehicleServerOwnershipCore.IsDedicatedServer(
        ZNet.instance != null,
        ZNet.instance != null && ZNet.instance.IsDedicated());
    }

    public void GuardedFixedUpdate(float deltaTime)
    {
      if (IsDedicatedServer())
      {
        if (m_body != null)
        {
          if (!m_body.isKinematic) m_body.isKinematic = true;
          if (m_body.useGravity) m_body.useGravity = false;
        }

        return;
      }

      if (VehicleGuiMenuConfig.AutoShowVehicleColliders.Value &&
          DebugTargetHeightObj != null)
      {
        DebugTargetHeightObj.transform.position =
          VectorUtils.MergeVectors(transform.position,
            Vector3.up * TargetHeight);
        DebugTargetHeightObj.transform.localScale = FloatCollider!.size;
      }

      TryUpdateFrozenSyncFromVelocity();

      if (Manager.IsDocked())
      {
        if (!m_body.isKinematic) m_body.isKinematic = true;

        // todo for gizmo this could be forced to rotate to Quaternion.identity.

        return;
      }


      if (PiecesController == null || PiecesController.m_pieces.Count < 1) return;

      if (_isControlHandoffInProgress)
      {
        if (!m_body.isKinematic) m_body.isKinematic = true;

        return;
      }

      // invalid wheel controller should always reset physics to kinematic and skip current run.
      if (LandMovementController != null && !LandMovementController.IsVehicleReady)
      {
        m_body.isKinematic = true;
        InitLandVehicleWheels();
        return;
      }

      // if the vehicle has not initialized pieces, physics should never be run.
      if (!Manager!
            .PiecesController!.IsInitialPieceActivationComplete)
      {
        m_body.isKinematic = true;
        return;
      }

      // if the vehicle has not generated a convex hull collider. We do not want to use physics.
      if (Manager!.PiecesController!.convexHullComponent.convexHullMeshes.Count < 1 ||
          Manager!.PiecesController!.convexHullComponent.convexHullMeshColliders.Count < 1)
      {
        m_body.isKinematic = true;
        return;
      }


      // prevents catastrophic physics update if owner is rebuilding physics
      if (Manager.PiecesController.isRebuildingVehicle)
      {
        m_body.isKinematic = true;
        return;
      }

      GuardClientOwnershipAndVehiclePhysics(false);

      // nested vehicles always must wait for parent.
      if (isWaitingForParentVehicleToBeReady)
      {
        ParentDistanceCheck();
        m_body.isKinematic = true;
        return;
      }

      if (m_frozenSync != null && m_frozenSync.isFrozen) return;

      if (PropulsionConfig.AllowFlight.Value ||
          Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled)
        SyncTargetHeight();

      UpdateShipWheelTurningSpeed();

      /*
       * creative mode should not allow movement, and applying force on an object will cause errors, when the object is kinematic
       */
      if (isCreative)
      {
        SyncVehicleCreativeDependentItems();
        return;
      }

      // Rail vehicles are driven deterministically by time-based spline interpolation
      // (RailCarMovementDriver) and bypass all vehicle buoyancy/wheel/wind physics.
      if (Manager.IsRailVehicle)
      {
        var railCtx = CreateMovementContext(ResolveActiveMovementModeId());
        if (MovementDispatcher.EnsureProvider(railCtx.MovementModeId, in railCtx) != null)
        {
          MovementDispatcher.FixedUpdatePhysics(railCtx.MovementModeId, in railCtx);
        }
        else if (m_body != null && !m_body.isKinematic)
        {
          m_body.isKinematic = true;
        }
        return;
      }

      // Block all physics while a far-zone teleport is in progress.
      // The ZDO value is synced to all clients via RPC_SetIsTeleporting so
      // every client sees the same frozen state. Without this guard the
      // non-kinematic path below immediately re-enables physics and the
      // vehicle sinks before the destination zone has finished loading.
      if (IsTeleporting)
      {
        if (!m_body.isKinematic)
        {
          m_body.linearVelocity = Vector3.zero;
          m_body.angularVelocity = Vector3.zero;
          m_body.isKinematic = true;
        }

        // Start the stuck-watchdog the first time we see IsTeleporting == true
        // so it only runs while a teleport is actually in progress.
        if (!_teleportWatchdogCoroutine.IsRunning)
          _teleportWatchdogCoroutine.Start(TeleportStuckWatchdog());

        return;
      }

      var syncAllClientsPhysics = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
                                  VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
      var keepKinematicForNonOwner = m_nview != null && m_nview.IsValid() &&
                                     VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
                                       IsDedicatedServer(),
                                       Manager.IsRailVehicle,
                                       m_nview.HasOwner(),
                                       m_nview.IsOwner(),
                                       syncAllClientsPhysics);

      if (keepKinematicForNonOwner)
      {
        if (!m_body.isKinematic)
        {
          m_body.linearVelocity = Vector3.zero;
          m_body.angularVelocity = Vector3.zero;
          m_body.isKinematic = true;
        }
        m_body.useGravity = false;
      }
      else if ((!isPlayerHaulingVehicle && m_body.isKinematic) || (isPlayerHaulingVehicle && HaulingPlayer != null &&
                                                                   HaulingPlayer.transform.root ==
                                                                   PiecesController!.transform.root))
      {
        m_body.isKinematic = false;
      }

      VehicleMovementUpdatesOwnerOnly();
      VehiclePhysicsFixedUpdateAllClients();
    }

    public void GuardClientOwnershipAndVehiclePhysics(bool wasError)
    {
      if (IsDedicatedServer())
      {
        if (m_body != null)
        {
          m_body.isKinematic = true;
          m_body.useGravity = false;
        }

        if (zsyncTransform != null)
        {
          zsyncTransform.SetKinematic(true);
          zsyncTransform.SetGravity(false);
        }

        return;
      }

      if (m_nview == null) return;
      if (!m_nview.HasOwner())
      {
        m_nview.ClaimOwnership();

        // secondary check.
        if (!m_nview.HasOwner())
        {
          if (m_body) m_body.isKinematic = true;
          // if there is still no owner / the is something major happening, force disable zsyncTransform kinematic to prevent errors. This prevents all clients from attempting to run physics on the ship that is bugged out.
          if (zsyncTransform && m_body) zsyncTransform.SetKinematic(true);
        }
      }
      else
      {
        if (wasError)
          if (m_body)
            m_body.isKinematic = true;
      }
    }

    public void CustomFixedUpdate(float deltaTime)
    {
      if (IsInvalid())
      {
        GuardClientOwnershipAndVehiclePhysics(true);
        return;
      }

      try
      {
        GuardedFixedUpdate(deltaTime);
      }
      catch (Exception e)
      {
        OnValidationFailure(e);
      }
    }

    /// <summary>
    ///   Unused, but required for IMonoUpdaters which Valheim uses to sync client and
    ///   server lifecycle updates
    /// </summary>
    /// <param name="deltaTime"></param>
    /// <param name="time"></param>
    public void CustomUpdate(float deltaTime, float time)
    {
      // if (PiecesController == null) return;
      // // PiecesController.Sync();
    }

    public void CustomLateUpdate(float deltaTime)
    {
      SyncShip();
    }

    public Transform m_controlGuiPos { get; set; }

    public void UpdateRudder(float dt, bool haveControllingPlayer)
    {
      if (!m_rudderObject) return;

      var b = Quaternion.Euler(0f,
        m_rudderRotationMax * (0f - m_rudderValue), 0f);
      if (haveControllingPlayer)
      {
        if (VehicleSpeed == Ship.Speed.Slow)
        {
          m_rudderPaddleTimer += dt;
          b *= Quaternion.Euler(0f, Mathf.Sin(m_rudderPaddleTimer * 6f) * 20f,
            0f);
        }
        else if (VehicleSpeed == Ship.Speed.Back)
        {
          m_rudderPaddleTimer += dt;
          b *= Quaternion.Euler(0f, Mathf.Sin(m_rudderPaddleTimer * -3f) * 40f,
            0f);
        }
      }

      m_rudderObject.transform.localRotation =
        Quaternion.Slerp(m_rudderObject.transform.localRotation, b, 0.5f);
    }

    public new float GetShipYawAngle()
    {
      var mainCamera = Utils.GetMainCamera();
      if (mainCamera == null) return 0f;

      return 0f -
             Utils.YawFromDirection(
               mainCamera.transform.InverseTransformDirection(ShipDirection
                 .forward));
    }

    public bool IsPlayerInBoat(Player player)
    {
      var currentPlayerOnBoat =
        OnboardController.m_localPlayers.Contains(player);
      if (currentPlayerOnBoat) return true;

      if (player.transform.root != null &&
          player.transform.root.name.Contains(PrefabNames
            .VehiclePiecesContainer))
        return true;

      return WaterZoneUtils.IsOnboard(player);
    }

    public bool IsPlayerInBoat(long playerId)
    {
      var playerFromId = Player.GetPlayer(playerId);
      return playerFromId != null && IsPlayerInBoat(playerFromId);
    }

    public bool IsPlayerInBoat(ZDOID zdoid)
    {
      foreach (var player in OnboardController.m_localPlayers)
        if (player.GetZDOID() == zdoid)
          return true;

      return false;
    }

    /// <summary>
    /// Utils must be reference global::Utils if there is a Utils namespace brought in.
    /// </summary>
    /// <returns></returns>
    public float GetWindAngle()
    {
      // moder power support
      var isWindPowerActive = IsWindControllActive();

      var windDir = isWindPowerActive
        ? ShipDirection.forward
        : EnvMan.instance.GetWindDir();
      return 0f -
             Utils.YawFromDirection(
               ShipDirection.InverseTransformDirection(windDir));
    }

    float IValheimShip.GetWindAngleFactor()
    {
      return GetWindAngleFactor();
    }

    public void Forward()
    {
      SendSpeedChange(DirectionChange.Forward);
    }

    public void Backward()
    {
      SendSpeedChange(DirectionChange.Backward);
    }

    public void Stop()
    {
      SendSpeedChange(DirectionChange.Stop);
    }

    public void UpdateControlls(float dt)
    {
      UpdateControls(dt);
    }

    public Ship.Speed GetSpeedSetting()
    {
      return vehicleSpeed;
    }

    public float GetRudderValue()
    {
      return m_rudderValue;
    }

    public float GetRudder()
    {
      return m_rudder;
    }

    /// <summary>
    ///   Handles updating direction controls, update Controls is called within the
    ///   FixedUpdate of VehicleShip
    /// </summary>
    /// <param name="dt"></param>
    public void UpdateControls(float dt)
    {
      if (IsDedicatedServer()) return;
      if (m_nview == null) return;
      // Do not claim ownership or write ZDO while a teleport is in progress —
      // the teleporting owner must not be interrupted by another client.
      if (IsTeleporting) return;

      var wasOwner = m_nview.IsOwner();
      if (!m_nview.HasOwner()) m_nview.ClaimOwnership();

      if (m_nview.IsOwner())
      {
        m_nview.GetZDO().Set(ZDOVars.s_forward, (int)vehicleSpeed);
        m_nview.GetZDO().Set(ZDOVars.s_rudder, m_rudderValue);
      }

      // do not run other non-owner tasks in fixed update if we were the owner.
      if (wasOwner) return;

      // non owner tasks.

      if (OnboardController && vehicleRam && (vehicleRam.m_owner == null ||
                                              vehicleRam.m_owner.m_nview.GetZDO().GetOwner() !=
                                              m_nview.GetZDO().GetOwner()))
        foreach (var onboardControllerMLocalPlayer in OnboardController.m_localPlayers)
          vehicleRam.m_owner = onboardControllerMLocalPlayer;

      if (Time.time - m_sendRudderTime > 1f)
      {
        if (HasPendingAnchor) return;
        vehicleSpeed = (Ship.Speed)m_nview.GetZDO().GetInt(ZDOVars.s_forward);
        m_rudderValue = m_nview.GetZDO().GetFloat(ZDOVars.s_rudder);
      }

      if (LandMovementController != null)
      {
        var controlCtx = CreateMovementContext(ResolveActiveMovementModeId());
        if (MovementDispatcher.EnsureProvider(controlCtx.MovementModeId, in controlCtx) != null)
        {
          MovementDispatcher.UpdateControls(controlCtx.MovementModeId, in controlCtx);
        }
        else
        {
          LandMovementController.SetTurnInput(m_rudderValue);
          UpdateLandVehicleStatsIfNecessary();
        }
      }
    }

    public void ApplyControlls(Vector3 dir)
    {
      ApplyControls(dir);
    }

    /// <summary>
    ///   Updates based on the controls provided
    /// </summary>
    /// <param name="dir"></param>
    public void ApplyControls(Vector3 dir)
    {
      var isForward = dir.z > 0.5;
      var isBackward = dir.z < -0.5;

      if (isForward && !m_forwardPressed)
        SendSpeedChange(DirectionChange.Forward);

      if (isBackward && !m_backwardPressed)
        SendSpeedChange(DirectionChange.Backward);

      var fixedDeltaTime = Time.fixedDeltaTime;
      var num = Mathf.Lerp(0.5f, 1f, Mathf.Abs(m_rudderValue));
      m_rudder = dir.x * num;
      m_rudderValue += m_rudder * m_rudderSpeed * fixedDeltaTime;
      m_rudderValue = Mathf.Clamp(m_rudderValue, -1f, 1f);

      if (Time.time - m_sendRudderTime > 0.2f)
      {
        // deadzone logic to allow rudder to be centered.
        // allows updating rudder but zeros it out quickly in a deadzone.
        if (IsWithinWheelDeadZone()) m_rudderValue = 0.0f;

        m_sendRudderTime = Time.time;
        SyncRudder(m_rudderValue);
      }

      m_forwardPressed = isForward;
      m_backwardPressed = isBackward;
    }

    public float TargetHeight { get; private set; }


    public void Descend()
    {
      UpdateAnchorOnVertical();

      if (!PropulsionConfig.AllowFlight.Value &&
          !Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled)
      {
        UpdateTargetHeight(0f);
      }
      else
      {
        if (!FloatCollider) return;

        var maxVerticalOffset = GetMaxVerticalOffset();
        UpdateTargetHeight(TargetHeight - maxVerticalOffset);
      }
    }

    public void Ascend()
    {
      UpdateAnchorOnVertical();

      if (IsBallastAndFlightDisabled)
      {
        UpdateTargetHeight(0f);
      }
      else
      {
        if (!FloatCollider) return;

        var maxVerticalOffset = GetMaxVerticalOffset();

        UpdateTargetHeight(TargetHeight + maxVerticalOffset);
      }
    }

    public void SendSetAnchor(AnchorState state)
    {
      if (_isHoldingAnchor)
      {
        Logger.LogDebug(
          $"skipped due to IsUpdatingAnchorState: {_isHoldingAnchor}");
        return;
      }

      if (m_nview.GetZDO().GetInt(VehicleZdoVars.VehicleAnchorState) ==
          (int)state)
        return;

      if (HasPendingAnchor)
      {
        // Might need to rethink this if it's heavy performance hit. Maybe a coroutine if calling cancel invoke is constant.
        CancelInvoke(nameof(DelayedAnchor));
        HasPendingAnchor = false;
      }

      SetAnchor(state);
      if (state == AnchorState.Anchored) SendSpeedChange(DirectionChange.Stop);

      m_nview.InvokeRPC(nameof(RPC_SetAnchor), (int)state);
    }

    public VehiclePhysicsState GetCachedVehiclePhysicsState()
    {
      return _previousVehiclePhysicsState;
    }

    public void StartPlayerCollisionAfterTeleport(Collider collider, Character character)
    {
      StartCoroutine(EnableCollisionAfterTeleport(PiecesController.m_convexHullAPI.convexHullMeshColliders, collider,
        character));
    }

    public IEnumerator EnableCollisionAfterTeleport(List<MeshCollider> IgnoredColliders, Collider collisionCollider,
      Character? character)

    {
      foreach (var collider in IgnoredColliders) Physics.IgnoreCollision(collider, collisionCollider, true);
      var isTeleporting = true;
      while (isTeleporting)
      {
        isTeleporting = character.IsTeleporting();
        if (!isTeleporting) break;
        yield return new WaitForFixedUpdate();
      }

      var isCharacterOnboard = !WaterZoneUtils.IsOnboard(character);
      if (isCharacterOnboard)
        foreach (var collider in IgnoredColliders)
          Physics.IgnoreCollision(collider, collisionCollider, false);
    }

    public static bool GetIsAnchoredSafe(IVehicleControllers? controller)
    {
      if (controller == null) return false;
      return controller.MovementController != null && controller.MovementController.isAnchored;
    }

    public static bool IsAnchorDropped(AnchorState val)
    {
      return VehicleMovementPhysicsMath.IsAnchorDropped(val);
    }

    public ShipFloatation? GetShipFloatation()
    {
      return _currentShipFloatation;
    }

    /// <summary>
    ///   Reels the anchor on vertical commands.
    /// </summary>
    public void UpdateAnchorOnVertical()
    {
      if (isAnchored && vehicleAnchorState != AnchorState.Reeling)
        SendSetAnchor(AnchorState.Reeling);
    }

    // unfortunately, the current approach does not allow increasing this beyond 1f otherwise it causes massive jitters when changing altitude.
    private float GetMaxVerticalOffset()
    {
      return VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
        PropulsionConfig.AllowFlight.Value,
        IsFlying(),
        OnboardCollider.bounds.max.y,
        ZoneSystem.instance.m_waterLevel,
        TargetHeight,
        GetSurfaceOffsetWaterVehicleOnly(),
        PropulsionConfig.FlightClimbingOffset.Value,
        PropulsionConfig.BallastClimbingOffset.Value);
    }

    public Rigidbody GetRigidbody()
    {
      if (m_body) return m_body;
      if (!m_body) m_body = GetComponent<Rigidbody>();

      return m_body;
    }

    /// <summary>
    ///   Removes player from boat if not null, disconnects can make the player null
    /// </summary>
    private void RemovePlayersBeforeDestroyingBoat()
    {
      if (OnboardController == null) return;
      foreach (var mPlayer in OnboardController.m_localPlayers.ToList())
      {
        if (mPlayer == null) continue;
        mPlayer.transform.SetParent(null);
      }

      OnboardController.m_localPlayers.Clear();
    }

    /// <summary>
    ///   Sets the rudderForce and returns it's value
    /// </summary>
    /// noting that rudderforce must be negative when speed is Backwards
    /// <returns></returns>
    private float GetRudderForcePerSpeed()
    {
      switch (VehicleSpeed)
      {
        case Ship.Speed.Stop:
          _rudderForce = 0f;
          break;
        case Ship.Speed.Back:
          _rudderForce =
            Mathf.Clamp(PropulsionConfig.VehicleRudderSpeedBack.Value,
              0,
              PhysicsConfig.MaxLinearVelocity.Value);
          break;
        case Ship.Speed.Slow:
          _rudderForce = Mathf.Clamp(
            PropulsionConfig.VehicleRudderSpeedSlow.Value, 0,
            PhysicsConfig.MaxLinearVelocity.Value);
          break;
        case Ship.Speed.Half:
          _rudderForce = Mathf.Clamp(
            PropulsionConfig.VehicleRudderSpeedHalf.Value, 0,
            PhysicsConfig.MaxLinearVelocity.Value);
          break;
        case Ship.Speed.Full:
          _rudderForce = Mathf.Clamp(
            PropulsionConfig.VehicleRudderSpeedFull.Value, 0,
            PhysicsConfig.MaxLinearVelocity.Value);
          break;
        default:
          Logger.LogError(
            $"Speed value could not handle this variant, {VehicleSpeed}");
          _rudderForce = 1f;
          break;
      }

      return _rudderForce;
    }

    /**
     * adds guard for when ship controls do not exist on the ship.
     * - previous ship would assume m_shipControlls was connected because it was part of the base prefab
     */
    public bool HaveControllingPlayer()
    {
      if (OnboardController == null || PiecesController == null) return false;

      return PiecesController._steeringWheelPiece != null;
    }

    /// <summary>
    ///   caps the vehicle speeds to these values
    /// </summary>
    public void UpdateVehicleSpeedThrottle()
    {
      if (!Manager || m_body == null) return;
      maxYLinearVelocity = PhysicsConfig.MaxLinearYVelocity.Value;
      m_body.maxLinearVelocity = PhysicsConfig.MaxLinearVelocity.Value;
      m_body.maxAngularVelocity = Mathf.Clamp(PhysicsConfig.MaxAngularVelocity.Value, 0.3f, 2f);
      m_body.maxDepenetrationVelocity = 2f;
    }

    /// <summary>
    /// Meant to be called for the owner's physics so the velocity never exceeds a specific value.
    /// Clamps total 3D linear velocity (including while flying) and Y velocity when not flying.
    /// </summary>
    public void ClampVehicleAcceleration()
    {
      if (m_body == null) return;
      var currentVelocity = m_body.linearVelocity;
      var clampedVelocity = VehicleMovementPhysicsMath.ClampLinearVelocity(
        currentVelocity,
        PhysicsConfig.MaxLinearVelocity.Value,
        maxYLinearVelocity,
        IsFlying(),
        isAnchored);

      if (clampedVelocity != currentVelocity)
      {
        m_body.linearVelocity = clampedVelocity;
      }
    }

    /// <summary>
    /// TODO move all colliders into pieces controller. And only keep onboard collider. Other colliders are not needed now with generated meshes 
    /// </summary>
    public void InitColliders()
    {
      if (PiecesController == null) return;
      var vehicleMovementObj = VehicleManager.GetVehicleMovementTransform(transform);
      ShipDirection =
        vehicleMovementObj.transform.Find(PrefabNames
          .VehicleShipMovementOrientation);
    }

    public void SetupImpactEffect()
    {
      _impactEffect = GetComponent<ImpactEffect>();

      // fallback assignment
      if (!_impactEffect)
      {
        _impactEffect = gameObject.AddComponent<ImpactEffect>();
        _impactEffect.m_triggerMask = LayerHelpers.PhysicalLayerMask;
        _impactEffect.m_toolTier = 1000;
      }

      _impactEffect.m_nview = m_nview;
      _impactEffect.m_body = m_body;
      _impactEffect.m_hitType = HitData.HitType.Boat;
      _impactEffect.m_interval = 0.5f;
      _impactEffect.m_minVelocity = 0.1f;
    }

    /**
     * A performant way to guard against ship problems
     */
    private IEnumerator ShipFixRoutine()
    {
      while (isActiveAndEnabled)
      {
        yield return FixShipRotation();
        // FixShipPosition();
        yield return new WaitForSeconds(5f);
      }
    }

    public void SetupPhysicsSync()
    {
      if (!zsyncTransform)
        zsyncTransform =
          GetComponent<VehicleZSyncTransform>();

      if (zsyncTransform) zsyncTransform.m_body = GetRigidbody();
    }

    /// <summary>
    ///   Meant to change physics targets when config is updated
    /// </summary>
    /// <param name="val"></param>
    public static void SetPhysicsSyncTarget(VehiclePhysicsMode val)
    {
      // PhysicsSyncTarget = val == VehiclePhysicsMode.DesyncedJointRigidbodyBody
      //   ? PhysicsTarget.VehiclePieces
      // : PhysicsTarget.VehicleShip;
      PhysicsSyncTarget = PhysicsTarget.VehicleShip;
      foreach (var vehicleMovementController in Instances)
        vehicleMovementController.SetupPhysicsSync();
    }

    public void SetupZsyncTransform()
    {
      zsyncTransform = GetComponent<VehicleZSyncTransform>();
      if (zsyncTransform == null) return;
      zsyncTransform.m_syncPosition = true;
      zsyncTransform.m_syncBodyVelocity = true;
      zsyncTransform.m_syncRotation = true;
    }

    public void AwakeSetupShipComponents()
    {
      Manager = GetComponent<VehicleManager>();
      ShipDirection = transform.Find(
        $"vehicle_movement/{PrefabNames.VehicleShipMovementOrientation}");

      GetRigidbody();
      SetupZsyncTransform();
      SetupPhysicsSync();
      // SetupImpactEffect();
      InitColliders();
      UpdateVehicleSpeedThrottle();

      if (!(bool)m_mastObject)
        m_mastObject = new GameObject
        {
          name = PrefabNames.VehicleSailMast,
          transform = { parent = transform }
        };

      if (!(bool)m_sailObject)
        m_sailObject = new GameObject
        {
          name = PrefabNames.VehicleSail,
          transform = { parent = transform }
        };
    }

    public void ForceUpdateVehicleRotation(float transformedX, float eulerY, float transformedZ)
    {
      List<Player> onboardPlayers = [];
      List<Player> modifiedKinematicPlayers = [];
      if (OnboardController != null)
      {
        onboardPlayers = OnboardController.m_localPlayers.ToList();
        foreach (var onboardPlayer in onboardPlayers)
          if (!onboardPlayer.IsAttached())
          {
            onboardPlayer.m_body.isKinematic = true;
            modifiedKinematicPlayers.Add(onboardPlayer);
          }
      }

      transform.rotation =
        Quaternion.Euler(transformedX, eulerY, transformedZ);
      m_body.linearVelocity = Vector3.zero;
      m_body.angularVelocity = Vector3.zero;


      Physics.SyncTransforms();
      m_body.linearVelocity = Vector3.zero;
      m_body.angularVelocity = Vector3.zero;

      foreach (var modifiedKinematicPlayer in modifiedKinematicPlayers)
        if (modifiedKinematicPlayer.m_body.isKinematic)
        {
          modifiedKinematicPlayer.m_body.isKinematic = false;
          modifiedKinematicPlayer.m_body.linearVelocity = Vector3.zero;
        }

      onboardPlayers.Clear();
      modifiedKinematicPlayers.Clear();
    }

    /// <summary>
    /// Flips the ship, and also protects the players from being launched into space by the flip.
    /// </summary>
    /// <returns></returns>
    public IEnumerator FixShipRotation()
    {
      if (IsInvalid()) yield break;
      if (!IsOwner()) yield break;
      if (Manager == null) yield break;
      var eulerAngles = transform.rotation.eulerAngles;
      var eulerX = eulerAngles.x;
      var eulerY = eulerAngles.y;
      var eulerZ = eulerAngles.z;

      var transformedX = eulerX;
      var transformedZ = eulerZ;
      var shouldUpdate = false;

      if (Manager.IsLandVehicle)
      {
        if (Mathf.Abs(eulerX) is > 90 and < 270)
        {
          transformedX = 0;
          shouldUpdate = true;
        }

        if (Mathf.Abs(eulerZ) is > 90 and < 270)
        {
          transformedZ = 0;
          shouldUpdate = true;
        }
      }
      else
      {
        if (Mathf.Abs(eulerX) is > 65 and < 295)
        {
          transformedX = 0;
          shouldUpdate = true;
        }

        if (Mathf.Abs(eulerZ) is > 65 and < 295)
        {
          transformedZ = 0;
          shouldUpdate = true;
        }
      }

      if (shouldUpdate && OnboardController != null)
        yield return VehicleCommands.SafeMovePlayer(OnboardController, false, () =>
        {
          ForceUpdateVehicleRotation(transformedX, eulerZ, transformedZ);
          return Vector3.zero;
        }, null);

      yield return null;
    }


    /// <summary>
    /// This is required for preventing the vehicle from colliding with any piece
    /// </summary>
    private void UpdateRemovePieceCollisionExclusions()
    {
      if (PiecesController == null || PiecesController.IsInvalid())
      {
        Invoke(nameof(UpdateRemovePieceCollisionExclusions), 5f);
        return;
      }

      var excludedLayers = LayerMask.GetMask("piece_nonsolid");

      if (!m_body) GetRigidbody();

      if (m_body)
      {
        m_body.includeLayers = LayerHelpers.PhysicalLayerMask;
        m_body.excludeLayers = excludedLayers;
      }
    }

    public void TryAddOrRemoveFrozenSync()
    {
      if (Manager.VehicleParent != null && Manager.VehicleParent.MovementController != null &&
          Manager.VehicleParent.MovementController.m_body)
      {
        if (m_frozenSync == null) m_frozenSync = new FrozenRigidbodySync();
        m_frozenSync.Init(m_body, Manager.VehicleParent.MovementController.m_body);
      }
      else
      {
        m_frozenSync = null;
      }
    }

    public void Setup()
    {
      // this delay is added to prevent added items from causing collisions in the brief moment they are not ignoring collisions.
      Invoke(nameof(UpdateRemovePieceCollisionExclusions), 5f);

      if (!m_nview) m_nview = GetComponent<ZNetView>();

      if (!m_body) m_body = GetComponent<Rigidbody>();

      TryAddOrRemoveFrozenSync();

      var zdoAnchorState =
        (AnchorState)m_nview.GetZDO()
          .GetInt(VehicleZdoVars.VehicleAnchorState);
      vehicleAnchorState = zdoAnchorState;

      StartCoroutine(ShipFixRoutine());

      RegisterRPCListeners();
      SyncShip();
    }

    public string GetVehicleMapKey()
    {
      return $"{vehicleKeyPrefix}_{m_nview.GetZDO().GetOwner()}";
    }

    public void UpdateVehicleLocation(float deltaTime)
    {
      if (lastPositionUpdate < 3)
        lastPositionUpdate += deltaTime;
      else
        lastPositionUpdate = deltaTime;

      if (Vector3.Distance(lastPosition, transform.position) < 3f) return;

      var mode = Minimap.instance.m_mode;
      if (vehicleMapKey != "")
        ZoneSystem.instance.RemoveGlobalKey(vehicleMapKey);

      vehicleMapKey = GetVehicleMapKey();

      if (vehicleMapKey != "")
      {
        ZoneSystem.instance.SetGlobalKey(vehicleMapKey);
        Minimap.instance.SetMapMode(mode);
      }
    }

    /// <summary>
    /// Must call Physics Sync Transforms
    /// </summary>
    /// <param name="steeringWheelRotation"></param>
    public void UpdateShipDirection(Quaternion steeringWheelRotation)
    {
      var rotation = Quaternion.Euler(0, steeringWheelRotation.eulerAngles.y, 0);
      if (ShipDirection == null)
      {
        ShipDirection = transform;
        return;
      }

      if (ShipDirection.localRotation.Equals(rotation)) return;
      // for some reason we have to rotate these parent colliders by half and the child again by half.
      ShipDirection.localRotation = rotation;
    }

    private Vector3 CalculateAnchorStopVelocity(Vector3 currentVelocity, float smoothTime = 2f)
    {
      return Vector3.SmoothDamp(currentVelocity, Vector3.zero,
        ref anchorSmoothVelocity, smoothTime);
    }

    public void AddForceAtPosition(Vector3 force, Vector3 position,
      ForceMode forceMode)
    {
      m_body.AddForceAtPosition(force, position, forceMode);
    }

    /// <summary>
    /// Very inaccurate. Needs to be updated to use a multiplication for forward position.
    /// </summary>
    /// <param name="direction"></param>
    /// <returns></returns>
    public float GetFloatSizeFromDirection(Vector3 direction)
    {
#if DEBUG
      if (floatSizeOverride != 0f) return floatSizeOverride;
#endif
      if (PiecesController == null) return 0f;

      var bounds = PiecesController.convexHullComponent.GetConvexHullBounds(true);

      // var isRotated90Degrees = Mathf.Approximately(Mathf.Abs(ShipDirection.localRotation.eulerAngles.y), 90f) || Mathf.Approximately(Mathf.Abs(ShipDirection.localRotation.eulerAngles.y), 270f);

      if (direction == Vector3.right)
        // if (isRotated90Degrees)
        // {
        //   return bounds.extents.z;
        // }
        return bounds.extents.x;

      // if (isRotated90Degrees)
      // {
      //   return bounds.extents.x;
      // }
      return bounds.extents.z;
    }

    private float GetHighestGroundPoint(ShipFloatation shipFloatation)
    {
      // Create an array of ground levels
      float[] groundLevels =
      [
        shipFloatation.GroundLevelCenter,
        shipFloatation.GroundLevelBack,
        shipFloatation.GroundLevelForward,
        shipFloatation.GroundLevelLeft,
        shipFloatation.GroundLevelRight
      ];
      _lastHighestGroundPoint = groundLevels.Max();
      // Use LINQ to find the maximum value
      return _lastHighestGroundPoint;
    }

    public static void UpdateYPosition(Transform targetTransform,
      float newYPosition)
    {
      var localPosition = targetTransform.localPosition;
      targetTransform.localPosition =
        new Vector3(localPosition.x, newYPosition, localPosition.z);
    }

    /// <summary>
    ///   This functionality adds guards for target height. If it detects the vehicle
    ///   in a stuck state or nearing the bottom where it could collide it will push
    ///   the vehicle upwards.
    /// </summary>
    public void UpdateColliderPositions()
    {
      if (PiecesController == null) return;
      var convexHullRelativeBounds =
        PiecesController.convexHullComponent.GetConvexHullBounds(true);

      // var expectedLowestBlockingColliderPoint =
      //   BlockingCollider.transform.position.y - BlockingCollider.bounds.extents.y;
      var expectedLowestBlockingColliderPoint =
        PiecesController.transform.position.y +
        convexHullRelativeBounds.min.y;

      if (IsFlying() || !Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled) return;

      // ForceUpdates TargetPosition in case the blocking collider is below the ground. This would cause issues, as the vehicle would then not be able to ascend properly.
      if (_lastHighestGroundPoint > expectedLowestBlockingColliderPoint)
      {
        // will be a positive number.
        var heightDifference = _lastHighestGroundPoint -
                               expectedLowestBlockingColliderPoint;
        // we force update it.
        UpdateTargetHeight(TargetHeight + heightDifference);
      }

      // ForceUpdateIfBelowGround, this can happen if driving the vehicle forwards into the ground.
      // Prevents the ship from exceeding the lowest height above the water
      // if (_lastHighestGroundPoint > OnboardCollider.bounds.min.y)
      // {
      //   // will be a positive number.
      //   var heightDifference = _lastHighestGroundPoint -
      //                          OnboardCollider.bounds.min.y;
      //   // we force update it.
      //   UpdateTargetHeight(TargetHeight + heightDifference);
      // }

      // super stuck. do a direct update. But protect the players from being launched. Yikes.
      if (_lastHighestGroundPoint > PiecesController.transform.position.y +
          convexHullRelativeBounds.center.y)
      {
        // force updates the vehicle to this position.
        var position = transform.position;
        position = new Vector3(position.x,
          position.y + (_lastHighestGroundPoint -
                        convexHullRelativeBounds.center.y),
          position.z);
        transform.position = position;
        UpdateTargetHeight(0);
      }
    }

    /// <summary>
    ///   Abstraction in case this needs padding to prevent conflict with ballast
    ///   height.
    ///   - Adds waterlevel offset to target height as increasing this height should be
    ///   the target height + waterheight
    /// </summary>
    /// <returns></returns>
    public float GetFlyingTargetHeight()
    {
      return TargetHeight;
      // if (TargetHeight > 30f)
      // {
      //   return TargetHeight;
      // }
      //
      // return BlockingCollider.transform.position.y;
    }

    public float frontUpForceVel, backUpForceVel, leftUpForceVel, rightUpForceVel, centerUpForceVel;
    private float _rudderSmoothed;

    // ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
    public void Flying_UpdateShipBalancingForce()
    {
      var targetH = GetFlyingTargetHeight();
      var pos = ShipDirection.position;
      var v = m_body.linearVelocity;
      v.y = VehicleMovementCore.ComputeFlyingVerticalVelocity(
        pos.y,
        targetH,
        v.y,
        Time.fixedDeltaTime);
      m_body.linearVelocity = v;
    }


    /// <summary>
    ///   Forward velocity relative to the ShipDirection instead of the rigidbody
    /// </summary>
    /// <returns></returns>
    public float GetForwardVelocity()
    {
      var velocity = m_body.linearVelocity;

      // Convert the velocity from world space to the local space of ShipDirection
      var localVelocity = ShipDirection.InverseTransformDirection(velocity);

      // Get the forward velocity relative to ShipDirection
      var forwardVelocity = Vector3.Dot(localVelocity, Vector3.forward);
      return forwardVelocity;
    }

    public void UpdateAndFreezeRotation()
    {
      var isApproxZeroX = Mathf.Approximately(m_body.rotation.eulerAngles.x, 0);
      var isApproxZeroZ = Mathf.Approximately(m_body.rotation.eulerAngles.z, 0);

      if (!isApproxZeroX || !isApproxZeroZ)
      {
        m_body.constraints = RigidbodyConstraints.None;
        var newRotation = Quaternion.Euler(0, m_body.rotation.eulerAngles.y, 0);
        m_body.MoveRotation(newRotation);
      }

      if (m_body.constraints != FreezeBothXZ) m_body.constraints = FreezeBothXZ;
    }

    public static bool FLIGHT_SkipBalancingForce = false;

    public void UpdateFlyingVehicle()
    {
      UpdateVehicleStats(VehiclePhysicsState.Air);
      UpdateAndFreezeRotation();
      // early exit if anchored.
      if (UpdateAnchorVelocity()) return;

      m_body.WakeUp();

      if (!FLIGHT_SkipBalancingForce) Flying_UpdateShipBalancingForce();

      if (!PropulsionConfig.FlightHasRudderOnly.Value)
        ApplySailForce(this, true);
    }

    public float GetLandVehicleSpeedInput()
    {
      if (isAnchored) return 0;

      const int reverseDirectionSpeed = -1;

      return vehicleSpeed switch
      {
        Ship.Speed.Stop => 0,
        Ship.Speed.Back => PropulsionConfig.VehicleLandSpeedBack.Value * reverseDirectionSpeed,
        Ship.Speed.Slow => PropulsionConfig.VehicleLandSpeedSlow.Value,
        Ship.Speed.Half => PropulsionConfig.VehicleLandSpeedHalf.Value,
        Ship.Speed.Full => PropulsionConfig.VehicleLandSpeedFull.Value,
        _ => throw new ArgumentOutOfRangeException()
      };
    }

    public int GetLandVehicleSpeed()
    {
      if (isAnchored) return 0;

      return vehicleSpeed switch
      {
        Ship.Speed.Stop => 0,
        Ship.Speed.Back => 1,
        Ship.Speed.Slow => 1,
        Ship.Speed.Half => 2,
        Ship.Speed.Full => 3,
        _ => throw new ArgumentOutOfRangeException()
      };
    }

    public void InitLandVehicleWheels()
    {
      if (LandMovementController == null || PiecesController == null) return;
      if (!LandMovementController.HasMovingTreads)
      {
        m_body.Sleep();
        m_body.isKinematic = true;
        var bounds = PiecesController.convexHullComponent.GetConvexHullBounds(true);

        LandMovementController.Initialize(bounds);
      }
    }

    public void UpdateCenterOfMass()
    {
      if (PiecesController == null) return;
      // resets the mass to center. But then we will offset it if there is an offset provided.
      m_body.automaticCenterOfMass = true;
      m_body.ResetCenterOfMass();
      vehicleAutomaticCenterOfMassPoint = m_body.centerOfMass;

      if (Mathf.Approximately(PhysicsConfig.VehicleCenterOfMassOffset.Value, 0f)) return;

      var centerOfMass = m_body.centerOfMass;
      var convexHullBounds = PiecesController.convexHullComponent.GetConvexHullBounds(true);

      var offset = PhysicsConfig.VehicleCenterOfMassOffset.Value * convexHullBounds.size.y;

      // adds a fake offset until bounds are larger to stabilize a new vehicle
      if (convexHullBounds.size.y < 4f) offset = 4f;

      localCenterOfMassOffset = offset;

      if (!(offset > 0.1f)) return;
      centerOfMass.y -= offset;
      m_body.centerOfMass = centerOfMass;
      m_body.automaticCenterOfMass = false;
    }

    public void UpdateLandVehicleStats()
    {
      m_body.angularDrag = PhysicsConfig.landAngularDrag.Value;
      m_body.drag = PhysicsConfig.landDrag.Value;

      // heavily throttle turning to prevent infinite spin issues especially uphill.
      m_body.maxAngularVelocity = Mathf.Clamp(PhysicsConfig.MaxAngularVelocity.Value, 0.3f, 2f);
      m_body.maxLinearVelocity = Mathf.Clamp(PhysicsConfig.MaxLinearVelocity.Value, 0.3f, 1000f);
    }

    /// <summary>
    /// TODO this logic is meant to protect vehicles from going underground. But it was triggering a bit too much.
    ///
    /// TODO might need to move this to treads as these treads should be above the land.
    /// </summary>
    public void UpdateLandVehicleHeightIfBelowGround()
    {
      if (OnboardCollider.bounds.min.y + 2f < ShipFloatationObj.AverageGroundLevel)
      {
        var position = transform.position;

        // var lerpedMovement = Mathf.Lerp(OnboardCollider.bounds.min.y, ShipFloatationObj.AverageGroundLevel, Time.fixedDeltaTime);
        m_body.MovePosition(new Vector3(position.x, ShipFloatationObj.AverageGroundLevel + 3f, position.z));
        m_body.linearVelocity = Vector3.zero;
        m_body.angularVelocity = Vector3.zero;
      }
    }

    public void UpdateVehicleLandSpeed()
    {
      var ctx = CreateMovementContext("land");
      MovementDispatcher.FixedUpdatePhysics("land", in ctx);
    }

    public void UpdateLandVehicleStatsIfNecessary()
    {
      if (LandMovementController == null) return;
      var landSpeed = GetLandVehicleSpeed();
      var isForward = VehicleSpeed != Ship.Speed.Back;
      var landInputMovementMultiplier = GetLandVehicleSpeedInput();
      LandMovementController!.InputMovement = landInputMovementMultiplier;
      if (landSpeed != LandMovementController!.AccelerationTier)
      {
        LandMovementController.ForwardDirection = ShipDirection;
        LandMovementController.UpdateAccelerationValues(landSpeed, isForward);
      }
    }

    private void UpdateFlightStats()
    {
      m_angularDamping = PhysicsConfig.flightSteerForce.Value;
      m_damping = PhysicsConfig.flightDamping.Value;
      m_dampingSideway = PhysicsConfig.flightSidewaysDamping.Value;
      m_sailForceFactor = PhysicsConfig.flightSailForceFactor.Value;
      m_stearForce = PhysicsConfig.flightSteerForce.Value;

      var drag = PhysicsConfig.flightDrag.Value;
      var angularDrag = PhysicsConfig.flightAngularDrag.Value;

      PiecesController?.SyncRigidbodyStats(drag, angularDrag,
        true);
    }

    public void UpdateSubmergedStats()
    {
      m_angularDamping =
        PhysicsConfig.submersibleAngularDamping.Value;
      m_damping = PhysicsConfig.submersibleDamping.Value;
      m_dampingSideway = PhysicsConfig.submersibleSidewaysDamping.Value;
      m_sailForceFactor = PhysicsConfig.submersibleSailForceFactor.Value;
      m_stearForce = PhysicsConfig.submersibleSteerForce.Value;

      var drag = PhysicsConfig.submersibleDrag.Value;
      var angularDrag = PhysicsConfig.submersibleAngularDrag.Value;

      PiecesController?.SyncRigidbodyStats(drag, angularDrag,
        false);
    }

    public void UpdateWaterStats()
    {
      m_angularDamping = PhysicsConfig.waterAngularDamping.Value;
      m_damping = PhysicsConfig.waterDamping.Value;
      m_dampingSideway = PhysicsConfig.waterSidewaysDamping.Value;
      m_sailForceFactor = PhysicsConfig.waterSailForceFactor.Value;
      m_stearForce = PhysicsConfig.waterSteerForce.Value;

      var drag = PhysicsConfig.waterDrag.Value;
      var angularDrag = PhysicsConfig.waterAngularDrag.Value;

      PiecesController?.SyncRigidbodyStats(drag, angularDrag,
        false);
    }

    /// <summary>
    ///   Updates all physics stats. Calls alot but should not do much
    /// </summary>
    /// Todo debounce this when values do not change
    /// <param name="flight"></param>
    /// <param name="submerged"></param>
    /// <param name="forceUpdate">
    ///   Used to force update physics when values for physics
    ///   properties change
    /// </param>
    public void UpdateVehicleStats(VehiclePhysicsState currentPhysicsState,
      bool forceUpdate = false)
    {
      if (!forceUpdate)
      {
        if (vehicleStatSyncTimer is > 0f and < 30f &&
            _previousVehiclePhysicsState == currentPhysicsState)
        {
          vehicleStatSyncTimer += Time.fixedDeltaTime;
          return;
        }

        // only reset timer if forceupdate not provided
        vehicleStatSyncTimer = Time.fixedDeltaTime;
      }

      UpdateCenterOfMass();

      _previousVehiclePhysicsState = currentPhysicsState;

      switch (currentPhysicsState)
      {
        case VehiclePhysicsState.Land:
          UpdateLandVehicleStats();
          break;
        case VehiclePhysicsState.Air:
          UpdateFlightStats();
          break;
        case VehiclePhysicsState.Sea:
          UpdateWaterStats();
          break;
        case VehiclePhysicsState.Submerged:
          UpdateSubmergedStats();
          break;
        default:
          throw new ArgumentOutOfRangeException(nameof(currentPhysicsState), currentPhysicsState, null);
      }

      // todo determine if we change this what happens.
      m_force = PhysicsConfig.force.Value;
      // todo determine if we change this what happens.
      m_forceDistance = PhysicsConfig.forceDistance.Value;

      m_stearVelForceFactor = 1.3f;
      m_backwardForce = PhysicsConfig.backwardForce.Value;
      directionalForceUnanchored = PhysicsConfig.waterRockForceUnanchored.Value;
      directionalForceAnchored = PhysicsConfig.waterRockForceAnchored.Value;
      directionalForceSubmarine = PhysicsConfig.waterRockForceSubmarine.Value;
    }

    /// <summary>
    ///   If the vehicle is anchored there is less sway
    /// </summary>
    /// TODO add config for this.
    /// <returns></returns>
    public float GetDirectionalForce()
    {
      if (isBeached) return 0;

      if (IsSubmerged()) return directionalForceSubmarine;

      if (!isAnchored) return directionalForceUnanchored;

      return directionalForceAnchored;
    }

    public static float VehicleExponentialRocking = 2f;

    public void UpdateWaterForce(ShipFloatation shipFloatation)
    {
      var shipLeft = shipFloatation.ShipLeft;
      var shipForward = shipFloatation.ShipForward;
      var shipBack = shipFloatation.ShipBack;
      var shipRight = shipFloatation.ShipRight;
      var waterLevelLeft = shipFloatation.WaterLevelLeft;
      var waterLevelRight = shipFloatation.WaterLevelRight;
      var waterLevelForward = shipFloatation.WaterLevelForward;
      var waterLevelBack = shipFloatation.WaterLevelBack;
      var currentDepth = shipFloatation.CurrentDepth;
      var worldCenterOfMass = m_body.worldCenterOfMass;

      if (shipFloatation.IsAboveBuoyantLevel) return;

      // m_body.WakeUp();

      // TODO swap with damage from environment such as ashlands
      // if (m_waterImpactDamage > 0f)
      //   UpdateWaterImpactForce(currentDepth, Time.fixedDeltaTime);

      // Calculate the forces for left, right, forward, and backward directions
      var leftForce = new Vector3(shipLeft.x, waterLevelLeft, shipLeft.z);
      var rightForce = new Vector3(shipRight.x, waterLevelRight, shipRight.z);
      var forwardForce =
        new Vector3(shipForward.x, waterLevelForward, shipForward.z);
      var backwardForce = new Vector3(shipBack.x, waterLevelBack, shipBack.z);

      // Get fixedDeltaTime and the delta force multiplier
      var deltaForceMultiplier =
        Time.fixedDeltaTime * PhysicsConfig.waterDeltaForceMultiplier.Value;

      // Calculate the current depth force multiplier
      var currentDepthForceMultiplier =
        Mathf.Clamp01(currentDepth /
                      PhysicsConfig.forceDistance.Value);

      // Calculate the target upwards force based on the current depth
      var upwardForceVector = Vector3.up * PhysicsConfig.force.Value *
                              currentDepthForceMultiplier;

      // Apply the smoothed upwards force
      AddForceAtPosition(upwardForceVector, worldCenterOfMass,
        PhysicsConfig.floatationVelocityMode.Value);

      // sideways force

      if (!CanRunSidewaysWaterForceUpdate) return;


      var forwardUpwardForce = Mathf.Clamp(
        (forwardForce.y - shipForward.y) * GetDirectionalForce(), 0f - maxForce,
        maxForce);
      var backwardsUpwardForce = Mathf.Clamp(
        (backwardForce.y - shipBack.y) * GetDirectionalForce(), 0f - maxForce,
        maxForce);
      var leftUpwardForce =
        Mathf.Clamp((leftForce.y - shipLeft.y) * GetDirectionalForce(),
          0f - maxForce, maxForce);
      var rightUpwardForce = Mathf.Clamp(
        (rightForce.y - shipRight.y) * GetDirectionalForce(),
        0f - maxForce, maxForce);

      forwardUpwardForce = Mathf.Sign(forwardUpwardForce) *
                           Mathf.Abs(Mathf.Pow(forwardUpwardForce, VehicleExponentialRocking));
      backwardsUpwardForce = Mathf.Sign(backwardsUpwardForce) *
                             Mathf.Abs(Mathf.Pow(backwardsUpwardForce, VehicleExponentialRocking));
      leftUpwardForce = Mathf.Sign(leftUpwardForce) *
                        Mathf.Abs(Mathf.Pow(leftUpwardForce, VehicleExponentialRocking));
      rightUpwardForce = Mathf.Sign(rightUpwardForce) *
                         Mathf.Abs(Mathf.Pow(rightUpwardForce, VehicleExponentialRocking));

      var centerOffMassDifference = Vector3.up * (localCenterOfMassOffset * centerOfMassForceOffsetDifferenceMultiplier);

      if (CanRunForwardWaterForce)
        AddForceAtPosition(Vector3.up * forwardUpwardForce * deltaForceMultiplier,
          shipForward - centerOffMassDifference,
          ForceMode.Acceleration);

      if (CanRunBackWaterForce)
        AddForceAtPosition(
          Vector3.up * backwardsUpwardForce * deltaForceMultiplier, shipBack - centerOffMassDifference,
          ForceMode.Acceleration);

      if (CanRunLeftWaterForce)
        AddForceAtPosition(Vector3.up * leftUpwardForce * deltaForceMultiplier,
          shipLeft - centerOffMassDifference,
          ForceMode.Acceleration);
      if (CanRunRightWaterForce)
        AddForceAtPosition(Vector3.up * rightUpwardForce * deltaForceMultiplier,
          shipRight - centerOffMassDifference,
          ForceMode.Acceleration);

      if (CanApplyRightingForce) ApplyRightingForce();
    }

    public static bool CanApplyRightingForce = true;
    public static float rightingStrength = 0.2f;

    /// <summary>
    /// For righting the ship when it tilts too far or while anchored.
    /// </summary>
    public void ApplyRightingForce()
    {
      var currentRot = m_body.rotation;
      var targetRot = Quaternion.Euler(0f, currentRot.eulerAngles.y, 0f);
      var angleDiff = Quaternion.Angle(currentRot, targetRot);

      var snappingThreshold = 0.5f;

      var deltaRot = targetRot * Quaternion.Inverse(currentRot);
      deltaRot.ToAngleAxis(out var angle, out var axis);
      if (angle > 180f) angle -= 360f;
      var tiltThreshold = 15f;
      var computedRightingStrength = rightingStrength;
      if (Mathf.Abs(angle) > tiltThreshold)
        computedRightingStrength *= 2f;
      var torque = axis * angle * computedRightingStrength;
      torque.y = 0f;
      m_body.AddTorque(torque, ForceMode.Acceleration);
    }


    public void UpdateShipFloatation(ShipFloatation shipFloatation)
    {
      var vehicleState = IsSubmerged() ? VehiclePhysicsState.Submerged : VehiclePhysicsState.Sea;
      UpdateVehicleStats(vehicleState);

      UpdateWaterForce(shipFloatation);

      if (HasOceanSwayDisabled)
      {
        UpdateAndFreezeRotation();
      }
      else
      {
        if (m_body.constraints == FreezeBothXZ)
          m_body.constraints = RigidbodyConstraints.None;
      }

      if (UpdateAnchorVelocity()) return;

      ApplySailForce(this);
    }

    /// <summary>
    ///   Used to stop the ship and prevent further velocity calcs if anchored.
    /// </summary>
    /// <returns></returns>
    public bool UpdateAnchorVelocity()
    {
      if (OnboardController.m_localPlayers.Count != 0 &&
          !isAnchored) return false;

      var anchoredVelocity = CalculateAnchorStopVelocity(m_body.linearVelocity);
      var anchoredAngularVelocity =
        CalculateAnchorStopVelocity(m_body.angularVelocity);

      m_body.linearVelocity = anchoredVelocity;
      m_body.angularVelocity = anchoredAngularVelocity;
      return true;
    }

    /// <summary>
    ///   TODO this is for getting the points from the ship hull mesh
    /// </summary>
    /// <param name="mesh"></param>
    /// <param name="shipForward"></param>
    /// <param name="meshTransform"></param>
    /// <returns></returns>
    public static Dictionary<string, Vector3> GetExtremePointsRelativeToDirection(
      Mesh mesh, Vector3 shipForward, Transform meshTransform)
    {
      // Dictionary to store the results
      var extremePoints = new Dictionary<string, Vector3>
      {
        { "ForwardLeft", Vector3.zero },
        { "ForwardRight", Vector3.zero },
        { "BackwardLeft", Vector3.zero },
        { "BackwardRight", Vector3.zero }
      };

      // Extreme distances for each point
      var extremeDistances = new Dictionary<string, float>
      {
        { "ForwardLeft", float.MinValue },
        { "ForwardRight", float.MinValue },
        { "BackwardLeft", float.MinValue },
        { "BackwardRight", float.MinValue }
      };

      // Normalize the forward direction
      shipForward = shipForward.normalized;

      // Create a rotation that aligns the shipForward with Vector3.forward
      var rotationToShipSpace =
        Quaternion.FromToRotation(shipForward, Vector3.forward);

      // Get the vertices in world space
      var vertices = mesh.vertices.Select(v => meshTransform.TransformPoint(v));

      // Transform vertices into ship space
      foreach (var vertex in vertices)
      {
        // Rotate the vertex into the ship's local space
        var localPoint = rotationToShipSpace * vertex;

        // Classify the vertex into a quadrant
        if (localPoint.z >= 0 && localPoint.x <= 0) // Forward-Left
        {
          var distance = localPoint.magnitude;
          if (distance > extremeDistances["ForwardLeft"])
          {
            extremeDistances["ForwardLeft"] = distance;
            extremePoints["ForwardLeft"] = vertex;
          }
        }
        else if (localPoint.z >= 0 && localPoint.x > 0) // Forward-Right
        {
          var distance = localPoint.magnitude;
          if (distance > extremeDistances["ForwardRight"])
          {
            extremeDistances["ForwardRight"] = distance;
            extremePoints["ForwardRight"] = vertex;
          }
        }
        else if (localPoint.z < 0 && localPoint.x <= 0) // Backward-Left
        {
          var distance = localPoint.magnitude;
          if (distance > extremeDistances["BackwardLeft"])
          {
            extremeDistances["BackwardLeft"] = distance;
            extremePoints["BackwardLeft"] = vertex;
          }
        }
        else if (localPoint.z < 0 && localPoint.x > 0) // Backward-Right
        {
          var distance = localPoint.magnitude;
          if (distance > extremeDistances["BackwardRight"])
          {
            extremeDistances["BackwardRight"] = distance;
            extremePoints["BackwardRight"] = vertex;
          }
        }
      }

      return extremePoints;
    }

//   public (Vector3, Vector3, Vector3, Vector3) GetShipForcePoints()
//   {
//     if (OnboardCollider == null || ShipDirection == null)
//       return (Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero);
//
//     // Get world-space bounds of the collider
//     var worldBounds = GetWorldBounds(OnboardCollider);
//
//     // Extract min/max extents dynamically
//     var minX = worldBounds.min.x;
//     var maxX = worldBounds.max.x;
//     var minZ = worldBounds.min.z;
//     var maxZ = worldBounds.max.z;
//     var centerX = (minX + maxX) / 2;
//     var centerY = worldBounds.center.y; // Midpoint for consistent Y-level
//
//     // Define force application points in world space
//     var forwardPoint = new Vector3(centerX, centerY, maxZ); // Center of the forward face
//     var backPoint = new Vector3(centerX, centerY, minZ); // Center of the back face
//     var rightPoint = new Vector3(maxX, centerY, (minZ + maxZ) / 2); // Center of the right face
//     var leftPoint = new Vector3(minX, centerY, (minZ + maxZ) / 2); // Center of the left face
//
//     return (forwardPoint, backPoint, rightPoint, leftPoint);
//   }
//
// // Helper function to get the world-space bounds of a BoxCollider
//   private Bounds GetWorldBounds(BoxCollider collider)
//   {
//     var t = collider.transform;
//     var center = t.TransformPoint(collider.center);
//     var size = Vector3.Scale(collider.size, t.lossyScale);
//
//     return new Bounds(center, size);
//   }


// Helper function to get the world-space bounds of a BoxCollider
    // private Bounds GetWorldBounds(BoxCollider collider)
    // {
    //   var t = collider.transform;
    //   var center = t.TransformPoint(collider.center);
    //   var size = Vector3.Scale(collider.size, t.lossyScale);
    //
    //   return new Bounds(center, size);
    // }
    //
    /// <summary>
    /// Overly Complicated way to transform a rotated ShipDirection and get points from a box collider that does not rotate in world space.
    /// </summary>
    /// Do not change this logic without testing rotating VehicleWheel in all 90 degree increments.
    /// - Noting that 90 degree increments can get off even with this logic during reloads of the game. There is likely more to this rotation logic.
    /// todo it would be simpler to get the position of the box collider corners. But not sure what needs to be done. This code works.
    /// <returns></returns>
    public (Vector3, Vector3, Vector3, Vector3) GetShipForcePoints()
    {
      if (FloatCollider == null || ShipDirection == null)
        return (Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero);

      Physics.SyncTransforms();

      // Get the root object (the Rigidbody holder) dynamically
      var rootRigidbody = FloatCollider.GetComponentInParent<Rigidbody>();
      var rootTransform = rootRigidbody ? rootRigidbody.transform : FloatCollider.transform.root;

      // Get local position relative to the root (not directly ShipDirection)
      var localPosition = rootTransform.InverseTransformPoint(FloatCollider.transform.position);

      // Get the half-size of the collider
      var size = FloatCollider.size;
      var halfSize = size * 0.5f;

      // var forward = ShipDirection.forward;
      // var isXZSwapped = Mathf.Abs(Vector3.Dot(forward, Vector3.right)) > Mathf.Abs(Vector3.Dot(forward, Vector3.forward));

      // Use ShipDirection's rotation directly (since it's responsible for movement)
      var shipRotation = ShipDirection.rotation;

      // todo might need this for some edge cases.
      // Define local offset points (these will be rotated)
      // var localOffsets = isXZSwapped
      //   ? new Vector3[]
      //   {
      //     new(0, 0, halfSize.x), // Forward
      //     new(0, 0, -halfSize.x), // Back
      //     new(halfSize.z, 0, 0), // Right
      //     new(-halfSize.z, 0, 0) // Left
      //   }
      //   : new Vector3[]
      //   {
      //     new(0, 0, halfSize.z), // Forward
      //     new(0, 0, -halfSize.z), // Back
      //     new(halfSize.x, 0, 0), // Right
      //     new(-halfSize.x, 0, 0) // Left
      //   };
      var localOffsets = new Vector3[]
      {
        new(0, 0, halfSize.z), // Forward
        new(0, 0, -halfSize.z), // Back
        new(halfSize.x, 0, 0), // Right
        new(-halfSize.x, 0, 0) // Left
      };

      // Convert all points using world-space rotation from ShipDirection
      var worldCenter = rootTransform.TransformPoint(localPosition);
      var worldPoints = new Vector3[localOffsets.Length];

      for (var i = 0; i < localOffsets.Length; i++) worldPoints[i] = worldCenter + shipRotation * localOffsets[i];

      return (worldPoints[0], worldPoints[1], worldPoints[2], worldPoints[3]);
    }

    /// <summary>
    /// This does to account for rotation so is less accurate than GetShipForcePoints
    /// </summary>
    /// <returns></returns>
    public (Vector3, Vector3, Vector3, Vector3) GetShipForcePointsFromClosestOnBounds()
    {
      if (FloatCollider == null || ShipDirection == null)
        return (Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero);

      Physics.SyncTransforms();

      var size = FloatCollider.size;
      var largestXZ = Mathf.Max(size.x, size.z);

      var colliderWorldCenter = FloatCollider.bounds.center;
      // var shipRotation = ShipDirection.rotation;
      var forward = ShipDirection.forward;
      var right = ShipDirection.right;

      var shipForward = FloatCollider.ClosestPointOnBounds(colliderWorldCenter + forward * largestXZ);
      var shipBackward = FloatCollider.ClosestPointOnBounds(colliderWorldCenter - forward * largestXZ);
      var shipRight = FloatCollider.ClosestPointOnBounds(colliderWorldCenter + right * largestXZ);
      var shipLeft = FloatCollider.ClosestPointOnBounds(colliderWorldCenter - right * largestXZ);

      return (shipForward, shipBackward, shipRight, shipLeft);
    }

    public ShipFloatation GetShipFloatationObj()
    {
      if (ShipDirection == null || PiecesController == null || FloatCollider == null || OnboardCollider == null)
        return new ShipFloatation();
      var worldCenterOfMass = m_body.worldCenterOfMass;
      worldCenterOfMass.y = FloatCollider.bounds.center.y;
      var (shipForward, shipBackward, shipRight, shipLeft) = GetShipForcePoints();

      // min does not matter but max does as the ship when attempting to reach flight mode will start bouncing badly.
      var clampedTargetHeight = Mathf.Clamp(TargetHeight, cachedMaxDepthOffset,
        GetSurfaceOffsetWaterVehicleOnly());

      var waterLevelCenter =
        Floating.GetWaterLevel(worldCenterOfMass, ref m_previousCenter) +
        clampedTargetHeight;
      var waterLevelLeft =
        Floating.GetWaterLevel(shipLeft, ref m_previousLeft) +
        clampedTargetHeight;
      var waterLevelRight =
        Floating.GetWaterLevel(shipRight, ref m_previousRight) +
        clampedTargetHeight;
      var waterLevelForward =
        Floating.GetWaterLevel(shipForward,
          ref m_previousForward) +
        clampedTargetHeight;
      var waterLevelBack =
        Floating.GetWaterLevel(shipBackward,
          ref m_previousBack) +
        clampedTargetHeight;
      var averageWaterHeight =
        (waterLevelCenter + waterLevelLeft + waterLevelRight + waterLevelForward +
         waterLevelBack) /
        5f;
      var lowestWaterHeight =
        Mathf.Min(waterLevelCenter, waterLevelLeft, waterLevelRight, waterLevelForward, waterLevelBack);
      var maxWaterHeight = Mathf.Max(waterLevelCenter, waterLevelLeft, waterLevelRight, waterLevelForward, waterLevelBack,
        30f);

      var groundLevelCenter =
        ZoneSystem.instance.GetGroundHeight(worldCenterOfMass);
      var groundLevelLeft =
        ZoneSystem.instance.GetGroundHeight(shipLeft);
      var groundLevelRight =
        ZoneSystem.instance.GetGroundHeight(shipRight);
      var groundLevelForward =
        ZoneSystem.instance.GetGroundHeight(shipForward);
      var groundLevelBack =
        ZoneSystem.instance.GetGroundHeight(shipBackward);

      var averageGroundLevel =
        (groundLevelCenter + groundLevelLeft + groundLevelRight + groundLevelForward + groundLevelBack) / 5f;
      var maxGroundLevel = Mathf.Max(groundLevelCenter, groundLevelLeft, groundLevelRight, groundLevelForward,
        groundLevelBack);
      // floatation point, does not need to be collider, could just be a value in MovementController 
      // todo possibly add target height so it will not apply upward force if the target height is already considered in the normal zone
      // a negative will have no upward force. A positive will have upward force.
      // negatives will be when the averagewaterheight is below the vehicle. IE gravity should be doing it's job.
      var currentDepth =
        averageWaterHeight - FloatCollider.bounds.min.y;

      // for adding a speed cost when nearing 0 rapidly decreases speed, but allows movement up to double the No-float height allow for energy to still push the vehicle to overcome being stuck.
      var buoyancySpeedMultiplier = Mathf.Lerp(0f, 1f, Mathf.Clamp01(currentDepth - buoyancyThreshold * 2));

      var isInvalid = false;
      if (averageWaterHeight <= -10000 ||
          averageWaterHeight < m_disableLevel)
      {
        currentDepth = 30 + clampedTargetHeight;
        isInvalid = true;
      }

      // var isAboveBuoyantLevel = currentDepth > m_disableLevel || isInvalid;
      var isAboveBuoyantLevel = currentDepth < buoyancyThreshold || isInvalid;

      if (isInvalid) buoyancySpeedMultiplier = 0f;

      return new ShipFloatation
      {
        AverageWaterHeight = averageWaterHeight,
        AverageGroundLevel = averageGroundLevel,
        MaxGroundLevel = maxGroundLevel,
        MaxWaterHeight = maxWaterHeight,
        LowestWaterHeight = lowestWaterHeight,
        CurrentDepth = currentDepth,
        IsAboveBuoyantLevel = isAboveBuoyantLevel,
        BuoyancySpeedMultiplier = buoyancySpeedMultiplier,
        IsInvalid = isInvalid,
        ShipLeft = shipLeft,
        ShipForward = shipForward,
        ShipBack = shipBackward,
        ShipRight = shipRight,
        WaterLevelLeft = waterLevelLeft,
        WaterLevelRight = waterLevelRight,
        WaterLevelForward = waterLevelForward,
        WaterLevelBack = waterLevelBack,
        GroundLevelLeft = groundLevelLeft,
        GroundLevelRight = groundLevelRight,
        GroundLevelForward = groundLevelForward,
        GroundLevelBack = groundLevelBack,
        GroundLevelCenter = groundLevelCenter
      };
    }

// Updates gravity and target height (which is used to compute gravity)
    public void UpdateGravity()
    {
      if (IsDedicatedServer())
      {
        _prevGravity = false;
        if (m_body != null) m_body.useGravity = false;
        if (zsyncTransform != null) zsyncTransform.m_useGravity = false;
        return;
      }

      var isGravityEnabled = !IsFlying();
      if (_prevGravity == isGravityEnabled && m_body.useGravity == _prevGravity &&
          zsyncTransform.m_useGravity == _prevGravity) return;
      _prevGravity = isGravityEnabled;

      // The client cannot have this enabled as it adds additional velocity that is then faught against when zsynctransform is run.
      m_body.useGravity = IsOwner() && isGravityEnabled;
      zsyncTransform.m_useGravity = isGravityEnabled;
    }

    public void UpdateShipCreativeModeRotation()
    {
      if (!isCreative) return;
      var rotationY = m_body.rotation.eulerAngles.y;

      if (PatchConfig.HasGizmoModEnabled)
      {
        if (PatchConfig.ComfyGizmoPatchCreativeHasNoRotation.Value)
          rotationY = 0;
        else
          rotationY =
            ComfyGizmo_Patch.GetNearestSnapRotation(m_body.rotation.eulerAngles
              .y);
      }

      var rotationWithoutTilt = Quaternion.Euler(0, rotationY, 0);
      m_body.rotation = rotationWithoutTilt;
    }

    // invalid component booleans to avoid checking component existence per frame.
    private bool _isInvalid = true;
    private bool _isLandMovementControllerInvalid = true;

    public bool IsInvalid()
    {
      if (!_isInvalid) return false;

      _isInvalid = !isActiveAndEnabled || m_body == null || m_floatcollider == null ||
                   FloatCollider == null || !Manager || !Manager.IsInitialized || !PiecesController ||
                   !OnboardController || m_nview == null ||
                   m_nview.m_zdo == null ||
                   !ShipDirection;
      return _isInvalid;
    }

    public void UpdateValidComponentChecks()
    {
      if (_isLandMovementControllerInvalid) _isLandMovementControllerInvalid = LandMovementController == null;
    }

    public void OnValidationFailure(Exception e)
    {
#if DEBUG
      LoggerProvider.LogDebugDebounced(
        $"Error occurred after isInvalid return false. This means validation will need to be re-run. \nErrorMessage:\n{e}");
#endif
      _isInvalid = true;
      _isLandMovementControllerInvalid = true;
    }

    /// <summary>
    ///   Only Updates for the controlling player. Only players are synced
    /// </summary>
    public void VehiclePhysicsFixedUpdateAllClients()
    {
      if (IsInvalid()) return;
      try
      {
        var deltaTime = Time.fixedDeltaTime;
        UpdateValidComponentChecks();
        UpdateGravity();

        var hasControllingPlayer = HaveControllingPlayer();

        // Sets values based on m_speed
        UpdateShipWheelTurningSpeed();
        UpdateShipSpeed(hasControllingPlayer);

        //base ship direction controls
        UpdateControls(deltaTime);
        UpdateSail(deltaTime);

        // rudder direction
        UpdateRudder(deltaTime, hasControllingPlayer);

        // raft pieces transforms
        SyncVehicleRotationDependentItems();

        if (!_isLandMovementControllerInvalid) LandMovementController!.VehicleMovementFixedUpdateAllClients();
      }
      catch (Exception e)
      {
        OnValidationFailure(e);
      }
    }

    public void ForceStopHauling(bool shouldCallComponent = false)
    {
      if (shouldCallComponent && HaulingRopeComponent != null) HaulingRopeComponent.StopHauling();

      HaulingRopeComponent = null;
      HaulingPlayer = null;
      isPlayerHaulingVehicle = false;
      distanceMovedSinceHaulTick = 0f;

      if (m_body.isKinematic) m_body.isKinematic = false;
    }

    private static float HaulingBreakPushForce = 30f;

    public void UpdateVehicleFromHaulPosition()
    {
      if (!isPlayerHaulingVehicle) return;
      if (HaulingPlayer == null || HaulingRopeComponent == null)
      {
        ForceStopHauling(true);
        return;
      }

      var shouldSkipSnappingLeash =
        HaulingPlayer.InGhostMode() || HaulingPlayer.InGodMode() || HaulingPlayer.IsDebugFlying();

#if DEBUG
      shouldSkipSnappingLeash = false;
#endif

      // costs stamina of you move the vehicle beyond 1meter distance every FixedUpdate tick.
      if (distanceMovedSinceHaulTick > 1 && HaulingPlayer.m_stamina > staminaHaulCost)
      {
        HaulingPlayer.UseStamina(staminaHaulCost);
        distanceMovedSinceHaulTick = 0f;
      }

      if (!shouldSkipSnappingLeash && HaulingPlayer.IsEncumbered())
      {
        Logger.LogDebug("Hauling player is encumbered, you cannot pull a vehicle while encumbered");
        ForceStopHauling(true);
        return;
      }

      m_body.isKinematic = true;

      // Calculate direction based on pivot’s forward
      var position = m_body.position;
      var rotation = m_body.rotation;
      var haulingPlayerPosition = HaulingPlayer.transform.position;

      var playerClosestPointToVehicle = OnboardCollider!.ClosestPointOnBounds(haulingPlayerPosition);
      var distanceToPlayerVehicleCollider = Vector3.Distance(playerClosestPointToVehicle, haulingPlayerPosition);
      if (distanceToPlayerVehicleCollider < minHaulFollowDistance) return;

      var direction = (new Vector3(haulingPlayerPosition.x, m_body.position.y, haulingPlayerPosition.z) - position)
        .normalized;
      var directionFromPlayerToAnchor = (HaulingRopeComponent.AnchorTransform.position - haulingPlayerPosition).normalized;

      // Force drops the vehicle if you run out of stamina.
      if (!shouldSkipSnappingLeash && HaulingPlayer.m_stamina < staminaHaulCost)
      {
        var nextDamage = staminaHaulCost * distanceMovedSinceHaulTick;
        if (nextDamage + 5f > HaulingPlayer.GetHealth())
        {
          ForceStopHauling(true);
          return;
        }

        if (nextDamage > 1)
        {
          // makes the player lose health as they continue to haul.
          var hit = new HitData
          {
            m_hitType = HitData.HitType.PlayerHit,
            m_backstabBonus = 1,
            m_point = haulingPlayerPosition,
            m_attacker = HaulingPlayer.GetZDOID(),
            m_ignorePVP = true,
            m_damage =
            {
              m_slash = nextDamage * 0.5f,
              m_pierce = nextDamage * 0.5f
            },
            m_ranged = false,
            m_hitCollider = HaulingPlayer.m_collider,
            m_toolTier = 100,
            m_dodgeable = false,
            m_blockable = false,
            m_pushForce = HaulingBreakPushForce,
            m_dir = directionFromPlayerToAnchor
          };
          hit.SetAttacker(HaulingPlayer);

          HaulingPlayer.Damage(hit);
          distanceMovedSinceHaulTick = 0f;
        }

        if (ShouldHaulingLineSnapOnZeroStamina && HaulingPlayer.m_stamina < 1) ForceStopHauling(true);
      }

      // Move the rigidbody in that direction
      var newPosition = position + direction * haulMoveSpeed * Time.fixedDeltaTime;

      var bodyOffsetBetweenLowestPoint = OnboardCollider.bounds.min.y - position.y;

      // we need to know if we are near the ground. If not we add an offset positive or negative so the vehicle hits near the ground while dragged
      float deltaLowestPoint;

      if (ShipFloatationObj.MaxWaterHeight > ShipFloatationObj.MaxGroundLevel)
        deltaLowestPoint = ShipFloatationObj.MaxWaterHeight - FloatCollider!.bounds.min.y;
      else
        deltaLowestPoint = ShipFloatationObj.MaxGroundLevel - OnboardCollider.bounds.min.y;
      // directly updates this to prevent accidents.
      newPosition.y += bodyOffsetBetweenLowestPoint + deltaLowestPoint + HaulingOffsetLowestPointBuffer;

      var haulingRopePosition = HaulingRopeComponent.AnchorTransform.position;
      var deltaDistanceFromAnchorPoint = Vector3.Distance(haulingPlayerPosition, haulingRopePosition);

      if (deltaDistanceFromAnchorPoint < minHaulFollowDistance)
        // do nothing. We do not allow hauling vehicle within this distance.
        return;

      if (deltaDistanceFromAnchorPoint > maxHaulFollowDistance)
      {
        ForceStopHauling(true);
        return;
      }

      m_body.MovePosition(newPosition);

      // increment distance so we can make it cost stamina per 1 meter used.
      distanceMovedSinceHaulTick += Vector3.Distance(position, newPosition);

      // Calculate desired rotation
      var targetRotation = QuaternionExtensions.LookRotationSafe(direction, Vector3.up);

      // Adjust rotation to align with the pivot’s forward
      var adjustedRotation = Quaternion.Euler(0, targetRotation.eulerAngles.y - ShipDirection.rotation.eulerAngles.y, 0);

      // Apply rotation smoothly
      m_body.MoveRotation(Quaternion.Slerp(rotation, adjustedRotation, haulRotationSpeed * Time.fixedDeltaTime));
    }

    /// <summary>
    ///   The owner of the vehicle netview will only be able to fire these updates
    /// </summary>
    /// Physics syncs on 1 client are better otherwise the ships will desync across clients and both will stutter
    public void VehicleMovementUpdatesOwnerOnly()
    {
      if (IsInvalid()) return;

      var hasOwner = m_nview.HasOwner();
      var owner = m_nview.IsOwner();
      if ((!VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value && !owner && hasOwner) ||
          isBeached) return;

      _currentShipFloatation = GetShipFloatationObj();

      UpdateAnchorCapabilities();

      if (isPlayerHaulingVehicle && HaulingPlayer != null &&
          HaulingPlayer.transform.root != PiecesController.transform.root)
      {
        UpdateVehicleFromHaulPosition();
        return;
      }

      // for land-vehicle prefab only.
      var modeId = ResolveActiveMovementModeId();
      var moveCtx = CreateMovementContext(modeId);
      if (Manager.IsLandVehicle)
      {
        if (MovementDispatcher.EnsureProvider(modeId, in moveCtx) != null)
        {
          MovementDispatcher.FixedUpdatePhysics(modeId, in moveCtx);
        }
        else
        {
          UpdateVehicleLandSpeed();
        }
        return;
      }

      if (MovementDispatcher.EnsureProvider(modeId, in moveCtx) != null)
      {
        MovementDispatcher.FixedUpdatePhysics(modeId, in moveCtx);
        return;
      }

      ExecuteOwnerWaterOrFlightFixedUpdate();
    }

    // Call this once per FixedUpdate when anchored (before any AddForce/AddTorque)
    public void ApplyAnchorAngularBrake()
    {
      // hardcoded, simple
      const float brake = 25f; // how fast we kill pitch/roll spin (rad/s^2)
      const float brakeYaw = 10f; // how fast we kill yaw spin (rad/s^2)

      var w = m_body.angularVelocity;

      // Critically damp pitch & roll quickly; yaw more gently (so the boat can settle)
      w.x = Mathf.MoveTowards(w.x, 0f, brake * Time.fixedDeltaTime);
      w.z = Mathf.MoveTowards(w.z, 0f, brake * Time.fixedDeltaTime);
      w.y = Mathf.MoveTowards(w.y, 0f, brakeYaw * Time.fixedDeltaTime);

      m_body.angularVelocity = w;
    }

    public bool IsSailUp()
    {
      if (VehicleSpeed != Ship.Speed.Half) return VehicleSpeed == Ship.Speed.Full;

      return true;
    }

    // Match the initial full-size custom-sail proxy, including creative vehicles
    // which synchronize their pieces without calling UpdateSailSize.
    private float _vanillaSailPosition = 1f;

    public void UpdateSailSize(float dt)
    {
      var num = 0f;
      var speed = VehicleSpeed;
      var vanillaTarget = speed == Ship.Speed.Full
        ? 1f
        : speed == Ship.Speed.Half
          ? 0.5f
          : 0f;
      _vanillaSailPosition = Mathf.MoveTowards(_vanillaSailPosition, vanillaTarget, dt);

      switch (speed)
      {
        case Ship.Speed.Back:
          num = 0.1f;
          break;
        case Ship.Speed.Half:
          num = 0.5f;
          break;
        case Ship.Speed.Full:
          num = 1f;
          break;
        case Ship.Speed.Slow:
          num = 0.1f;
          break;
        case Ship.Speed.Stop:
          num = 0.1f;
          break;
      }

      var localScale = m_sailObject.transform.localScale;
      var flag = Mathf.Abs(localScale.y - num) < 0.01f;
      if (!flag)
      {
        localScale.y = Mathf.MoveTowards(localScale.y, num, dt);
        m_sailObject.transform.localScale = localScale;
      }

      // if ((bool)m_sailCloth)
      // {
      //   if (speed == Ship.Speed.Stop || speed == Ship.Speed.Slow || speed == Ship.Speed.Back)
      //   {
      //     if (flag && m_sailCloth.enabled)
      //     {
      //       m_sailCloth.enabled = false;
      //     }
      //   }
      //   else if (flag)
      //   {
      //     if (!m_sailWasInPosition)
      //     {
      //       Utils.RecreateComponent(ref m_sailCloth);
      //     }
      //   }
      //   else
      //   {
      //     m_sailCloth.enabled = true;
      //   }
      // }

      m_sailWasInPosition = flag;
    }

    /// <summary>
    ///   CrossWind dir
    /// </summary>
    /// <param name="movementController"></param>
    /// <returns></returns>
    public static Vector3 GetCrossWindDirForShip(
      VehicleMovementController movementController)
    {
      var isWindPowerActive = movementController.IsWindControllActive();
      var windDir = isWindPowerActive
        ? movementController.ShipDirection.forward
        : EnvMan.instance.GetWindDir();
      return VehicleMovementPhysicsMath.ComputeCrossWindDirection(
        windDir,
        movementController.ShipDirection.forward,
        movementController.ShipDirection.up,
        isWindPowerActive);
    }

    public static float GetWindSailTurnTime(Vector3 windDir,
      VehicleMovementController movementController)
    {
      return VehicleMovementPhysicsMath.ComputeWindSailTurnTime(
        movementController.ShipDirection.forward,
        windDir);
    }

    public void UpdateSail(float deltaTime)
    {
      UpdateSailSize(deltaTime);
      var windDir = GetCrossWindDirForShip(this);
      var t = GetWindSailTurnTime(windDir, this);

      switch (VehicleSpeed)
      {
        case Ship.Speed.Full:
        case Ship.Speed.Half:
        {
          var to = QuaternionExtensions.LookRotationSafe(
            -Vector3.Lerp(windDir,
              Vector3.Normalize(windDir - ShipDirection.forward), t),
            ShipDirection.up);
          m_mastObject.transform.rotation =
            Quaternion.RotateTowards(m_mastObject.transform.rotation, to,
              30f * deltaTime);
          break;
        }
        case Ship.Speed.Back:
        case Ship.Speed.Slow:
        case Ship.Speed.Stop:
        {
          m_mastObject.transform.localRotation = Quaternion.Lerp(m_mastObject.transform.localRotation,
            Quaternion.identity, Time.fixedDeltaTime);
          // var from =
          //   QuaternionExtensions.LookRotationSafe(-ShipDirection.forward, ShipDirection.up);
          // var to2 = QuaternionExtensions.LookRotationSafe(-windDir, ShipDirection.up);
          // to2 = Quaternion.RotateTowards(from, to2, 80f);
          // m_mastObject.transform.rotation =
          //   Quaternion.RotateTowards(m_mastObject.transform.rotation, to2,
          //     30f * deltaTime);
          break;
        }
      }
    }

    private void SyncVehicleCreativeDependentItems()
    {
      if (!isCreative) return;
      if (m_mastObject)
        m_mastObject.transform.localRotation = Quaternion.Lerp(m_mastObject.transform.localRotation, Quaternion.identity,
          Time.fixedDeltaTime);

      SyncVehicleRotationDependentItems();
    }


    /**
     * In theory, we can just make the sailComponent and mastComponent parents of the masts/sails of the ship. This will make any mutations to those parents in sync with the sail changes
     */
    private void SyncVehicleRotationDependentItems()
    {
      if (!isActiveAndEnabled) return;

      if (PiecesController == null) return;
      var raftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
      var allowBaseGameSailRotation = PropulsionConfig.AllowBaseGameSailRotation.Value;
      var isWindSync = vehicleSpeed == Ship.Speed.Full || vehicleSpeed == Ship.Speed.Half;
      var windRotation = m_mastObject.transform.localRotation;
      var sailScale = m_sailObject ? m_sailObject.transform.localScale : Vector3.one;

      foreach (var mast in PiecesController.m_mastPieces.ToList())
      {
        if (!(bool)mast)
        {
          PiecesController.m_mastPieces.Remove(mast);
          continue;
        }

        raftService.UpdateMastVisual(
          mast,
          allowBaseGameSailRotation,
          isWindSync,
          windRotation,
          Time.fixedDeltaTime,
          _vanillaSailPosition,
          sailScale);
      }

      var targetRudderYaw = m_rudderRotationMax * (0f - GetRudderValue()) * 2;
      foreach (var rudder in PiecesController.m_rudderPieces.ToList())
      {
        if (!(bool)rudder)
        {
          PiecesController.m_rudderPieces.Remove(rudder);
          continue;
        }

        raftService.UpdateRudderPivot(rudder, targetRudderYaw);
      }

      if (!PiecesController) return;
      var wheel = PiecesController._steeringWheelPiece;
      if (wheel == null) return;
      if (wheel.wheelTransform != null)
        wheel.wheelTransform.localRotation = Quaternion.Slerp(
          wheel.wheelTransform.localRotation,
          Quaternion.Euler(
            m_rudderRotationMax * (0f - m_rudderValue) *
            wheel.m_wheelRotationFactor, 0f, 0f), 0.5f);
    }

    private float GetInterpolatedWindAngleFactor()
    {
      var windIntensity = IsWindControllActive()
        ? 1f
        : EnvMan.instance.GetWindIntensity();
      var interpolatedWindIntensity = Mathf.Lerp(0.25f, 1f, windIntensity);

      var windAngleFactor = GetWindAngleFactor();
      windAngleFactor *= interpolatedWindIntensity;
      return windAngleFactor;
    }

    private float GetSailForceEnergy(float sailSize, float windAngleFactor)
    {
      return VehicleMovementPhysicsMath.ComputeSailForceEnergy(
        sailSize,
        windAngleFactor,
        m_sailForceFactor);
    }

    /// <summary>
    ///   Considered flying when below the negative waterLevel target height. The
    ///   FloatCollider/Blocking will not update below these values.
    /// </summary>
    /// We cache this to avoid flying state infinitely when near the boarder of flying/not flight
    /// <returns></returns>
    public bool IsFlying()
    {
      if (!PropulsionConfig.AllowFlight.Value) return false;

      // this allows for the check to run the first time.
      if (lastFlyingDt is > 0f and < 2f)
      {
        lastFlyingDt += Time.fixedDeltaTime;
        return cachedFlyingValue;
      }

      if (!ZoneSystem.instance) return false;

      lastFlyingDt = Time.fixedDeltaTime;

      // The vehicle is out of the water.
      // var pieceOffset =
      //   TargetHeight + OnboardCollider.bounds.min.y;
      cachedFlyingValue = TargetHeight > ZoneSystem.instance.m_waterLevel +
        GetSurfaceOffsetWaterVehicleOnly();

      return cachedFlyingValue;
    }

    /// <summary>
    ///   Checks that the vehicle is fully below water and ballast is enabled.
    ///   Todo may need to add more settings, but this getter should be for switching
    ///   to submerged physics
    ///   - Assert that the top of the vehicle is underwater.
    ///   - Assert that not flying
    /// </summary>
    /// <returns></returns>
    public bool IsSubmerged()
    {
      return IsNotFlying && Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled &&
             OnboardCollider.bounds.max.y < ZoneSystem.instance.m_waterLevel;
    }

    private Vector3 GetSailForce(float sailSize, float dt, bool isFlying)
    {
      var windDir = IsWindControllActive()
        ? Vector3.zero
        : EnvMan.instance.GetWindDir();
      var windAngleFactorInterpolated = GetInterpolatedWindAngleFactor();

      var target = Vector3.Normalize(ShipDirection.forward) *
                   (windAngleFactorInterpolated * m_sailForceFactor * sailSize);

      // TODO determine if we ever want to use this winddirection force again.
      // Vector3 target;

      // if (isFlying)
      //   target = Vector3.Normalize(ShipDirection.forward) *
      //            (windAngleFactorInterpolated * m_sailForceFactor * sailSize);
      // else
      //   target = Vector3.Normalize(windDir + ShipDirection.forward) *
      //            GetSailForceEnergy(sailSize, windAngleFactorInterpolated);

      m_sailForce = Vector3.SmoothDamp(m_sailForce, target,
        ref m_windChangeVelocity, 1f, 99f);

      // add a buoyancy force multiplier for when near stuck to slow down velocity.
      if (!isFlying) m_sailForce *= ShipFloatationObj.BuoyancySpeedMultiplier;

      return Vector3.ClampMagnitude(m_sailForce, 20f);
    }

    private new float GetWindAngleFactor()
    {
      if (IsWindControllActive()) return 1f;
      var num =
        Vector3.Dot(EnvMan.instance.GetWindDir(), -ShipDirection!.forward);
      var num2 = Mathf.Lerp(0.7f, 1f, 1f - Mathf.Abs(num));
      var num3 = 1f - Utils.LerpStep(0.75f, 0.8f, num);
      return num2 * num3;
    }

    private Vector3 GetAdditiveSteerForce(float directionMultiplier)
    {
      if (_rudderForce == 0 || VehicleSpeed == Ship.Speed.Stop || isAnchored)
        return Vector3.zero;

      var shipAdditiveSteerForce = ShipDirection.right *
                                   (m_stearForce * (0f - m_rudderValue) *
                                    directionMultiplier);

      // additional speeded to the vehicle.
      shipAdditiveSteerForce *= Mathf.Clamp(_rudderForce, 1f, 10f);

      // Adds additional speeds to turning
      if (PiecesController?.m_rudderPieces.Count > 0)
        shipAdditiveSteerForce *= PropulsionConfig.TurnPowerWithRudder.Value;
      else
        shipAdditiveSteerForce *= PropulsionConfig.TurnPowerNoRudder.Value;

      return shipAdditiveSteerForce;
    }

    /// <summary>
    /// For adding a single AOE component in the top level collider component for meshcolliders.
    /// TODO determine if this is best place for this function.
    ///
    /// This does not need to be tracked as a Ram piece as every gameobject added to this PiecesController ignores the meshColliders provided
    /// </summary>
    public void TryAddRamAoeToVehicle()
    {
      if (Manager == null) return;

      var isLandVehicle = Manager.IsLandVehicle;

      if (isLandVehicle && !RamConfig.LandVehiclesAreRams.Value) return;
      if (!isLandVehicle && !RamConfig.WaterVehiclesAreRams.Value) return;

      vehicleRam = DamageColliders.gameObject.GetComponent<VehicleRamAoe>();

      if (vehicleRam == null)
        vehicleRam = DamageColliders.gameObject
          .AddComponent<VehicleRamAoe>();
      // negative check, should never hit this...
      if (vehicleRam == null) return;
      if (vehicleRam.m_nview == null) vehicleRam.m_nview = m_nview;

      vehicleRam.m_RamType =
        isLandVehicle ? RamPrefabRegistry.RamType.LandVehicle : RamPrefabRegistry.RamType.WaterVehicle;
      vehicleRam.m_vehicle = Manager;
    }

    public Vector3 GetRudderPosition()
    {
      // var forwardPos = ShipDirection.forward;
      if (PiecesController == null) return ShipDirection.position;
      var hasRudderPrefab = PiecesController.m_rudderPieces.Count > 0;
      if (!hasRudderPrefab) return ShipDirection.position;
      return PiecesController.m_rudderPieces[0].transform.position;
    }

    private bool IsFloatColliderAboveWater()
    {
      if (_currentShipFloatation == null) return false;
      return m_floatcollider.bounds.min.y >
             _currentShipFloatation.Value.AverageWaterHeight;
    }


    public float YawTorqueStrength = 20000f; // default, try 5k .. 200k depending on mass/scale

    private float GetEffectiveYawInertia()
    {
      // Approximate inertia around world up using the diagonal tensor
      // and Rigidbody.inertiaTensorRotation (handles non-uniform colliders)
      var q = Quaternion.Inverse(m_body.inertiaTensorRotation) * Quaternion.Inverse(m_body.transform.rotation);
      var upInInertiaSpace = q * Vector3.up;
      var I = m_body.inertiaTensor; // principal moments
      // I_eff = u^T * diag(I) * u
      return upInInertiaSpace.x * upInInertiaSpace.x * I.x
             + upInInertiaSpace.y * upInInertiaSpace.y * I.y
             + upInInertiaSpace.z * upInInertiaSpace.z * I.z;
    }

    public float YawAccelPerError = 3.0f; // rad/s^2 per rad/s error (same meaning as above)

    public void ApplyRudderRotationForce()
    {
      if (VehicleSpeed == Ship.Speed.Stop || isAnchored)
        return;

      var flying = IsFlying();

      var fwd = ShipDirection.forward;
      var vFwd = Vector3.Dot(m_body.linearVelocity, fwd); // signed forward m/s

      // Smooth rudder input to prevent jitter
      const float rudderSlew = 5f; // units per sec
      _rudderSmoothed = Mathf.MoveTowards(_rudderSmoothed, m_rudderValue * 0.95f, rudderSlew * Time.fixedDeltaTime);

      // Desired yaw rate (rad/s). Flip when going backwards.
      const float maxYawRate = 2.0f; // target spin rate cap
      var speedFactor = 0.2f + 0.8f * Mathf.Clamp01(Mathf.Abs(vFwd) / 5f);
      var dir = vFwd >= 0f ? 1f : -1f;
      var desiredYaw = _rudderSmoothed * maxYawRate * speedFactor * dir;

      // Current yaw rate
      var yawNow = Vector3.Dot(m_body.angularVelocity, Vector3.up);

      // Error term
      var yawError = desiredYaw - yawNow;

      // Apply proportional torque based on error * your strength variable
      var torque = Vector3.up * (YawTorqueStrength * yawError);

      var Ieff = Mathf.Max(1f, GetEffectiveYawInertia());
      var yawAccelCmd = YawAccelPerError * (desiredYaw - yawNow);
      var torqueNeeded = Ieff * yawAccelCmd; // τ = I * α
      m_body.AddTorque(Vector3.up * torqueNeeded, ForceMode.Force);
    }

    public float SideSlipDamping = 6f; // m/s^2 toward zero lateral speed
    public float VelocityAlignRate = 4f; // rad/s that we rotate velocity toward heading at |rudder|=1

    public void ApplyTurnStability()
    {
      var up = Vector3.up;
      var fwd = ShipDirection.forward;
      var right = ShipDirection.right;

      // horizontal velocity only
      var v = m_body.linearVelocity;
      var vh = Vector3.ProjectOnPlane(v, up);

      if (vh.sqrMagnitude < 1e-6f) return;

      var steerMag = Mathf.Abs(m_rudderValue); // 0..1

      // 1) Bleed lateral (side-slip) proportional to steering
      var vSide = Vector3.Dot(vh, right);
      var bleedPerSec = SideSlipDamping * steerMag; // m/s per second
      var vSideNew = Mathf.MoveTowards(vSide, 0f, bleedPerSec * Time.fixedDeltaTime);
      vh += right * (vSideNew - vSide);

      // 2) Gently rotate the velocity vector toward the hull forward (centripetal "bite")
      var fwdH = Vector3.ProjectOnPlane(fwd, up).normalized;
      if (fwdH.sqrMagnitude > 1e-6f && vh.sqrMagnitude > 1e-6f)
      {
        // signed angle between current horizontal velocity and forward around up
        var angle = Vector3.SignedAngle(vh, fwdH, up) * Mathf.Deg2Rad;
        var maxStep = VelocityAlignRate * steerMag * Time.fixedDeltaTime; // rad this frame
        var step = Mathf.Clamp(angle, -maxStep, maxStep);

        var q = Quaternion.AngleAxis(step * Mathf.Rad2Deg, up);
        vh = q * vh;
      }

      // write back (keep original vertical component)
      v.x = vh.x;
      v.z = vh.z;
      m_body.linearVelocity = v;
    }

    // Speed push along forward.No rotation writes.Apply at CoM.No dt multiply.
    public void ApplyRudderLinearForce()
    {
      if (VehicleSpeed == Ship.Speed.Stop || isAnchored)
        return;

      var flying = IsFlying();

      // Stop steering when above the water. Applying force is bad...
      if (!flying && !IsSubmerged() && ShipFloatationObj.IsAboveBuoyantLevel)
        return;

      var forward = ShipDirection.forward;
      var rudderForce = GetRudderForcePerSpeed();

      // Always >= 1 or nothing happens when rudder defaults to 0 speed
      var steerSpeed = Mathf.Max(rudderForce, 1f);

      // Base forward push scales down as rudder deflects
      var steerForce = forward * (m_backwardForce * steerSpeed * (1f - Mathf.Abs(m_rudderValue)));

      // Reverse flips sign
      var directionMultiplier = VehicleSpeed != Ship.Speed.Back ? 1 : -1;
      steerForce *= directionMultiplier;

      // Additional speed added to the vehicle (your helper)
      steerForce += GetAdditiveSteerForce(directionMultiplier);

      // Water-only damping from buoyancy system
      if (!flying && _currentShipFloatation != null)
        steerForce *= _currentShipFloatation.Value.BuoyancySpeedMultiplier;

      // --- CRUCIAL CHANGES ---
      // 1) Do NOT set transform.rotation here (that caused stutter).
      // 2) Apply at CoM to avoid unintended torque.
      // 3) Use Acceleration and DO NOT multiply by fixedDeltaTime.
      AddForceAtPosition(
        steerForce,
        m_body.worldCenterOfMass,
        ForceMode.Acceleration // or PhysicsConfig.turningVelocityMode.Value, but ensure it's Acceleration/Force without dt
      );
    }

    private static void ApplySailForce(VehicleMovementController instance,
      bool isFlying = false)
    {
      if (instance == null || instance.isAnchored || instance.m_body == null || instance.ShipDirection == null) return;

      var sailArea = 0f;

      if (instance.PiecesController != null)
        sailArea =
          instance.PiecesController.GetSailingForce();

      // intellij seems to think 1370 does not have enough guards if this check is at the top of the function.
      if (instance == null) return;

      switch (instance.VehicleSpeed)
      {
        case Ship.Speed.Full:
          sailArea *= 1f;
          break;
        case Ship.Speed.Half:
          sailArea *= 0.5f;
          break;
        case Ship.Speed.Slow:
          sailArea = 0;
          break;
        case Ship.Speed.Stop:
        case Ship.Speed.Back:
        default:
          sailArea = 0f;
          break;
      }

      var sailForce =
        instance.GetSailForce(sailArea, Time.fixedDeltaTime, isFlying);

      var position = instance.m_body.worldCenterOfMass;

      instance.AddForceAtPosition(
        sailForce,
        position,
        PhysicsConfig.sailingVelocityMode.Value);
    }

    public void OnFlightChangePolling()
    {
      CancelInvoke(nameof(SyncTargetHeight));
      if (!IsBallastAndFlightDisabled)
      {
        InvokeRepeating(nameof(SyncTargetHeight), 2f, 2f);
      }
      else
      {
        TargetHeight = 0f;
        SetTargetHeight(TargetHeight);
      }
    }

    /// <summary>
    ///   Updates the rudder turning speed based on the shipShip.Speed. Higher speeds
    ///   will make turning the rudder harder
    /// </summary>
    /// m_rudder = rotation speed of rudder icon
    /// m_rudderValue = position of rudder
    /// m_rudderSpeed = the force speed applied when moving the ship
    public void UpdateShipWheelTurningSpeed()
    {
      switch (GetSpeedSetting())
      {
        case Ship.Speed.Stop:
        case Ship.Speed.Back:
        case Ship.Speed.Slow:
          m_rudderSpeed = 2f;
          break;
        case Ship.Speed.Half:
          m_rudderSpeed = 1.5f;
          break;
        case Ship.Speed.Full:
          m_rudderSpeed = 1f;
          break;
        default:
          Logger.LogError(
            $"Speed value could not handle this variant, {vehicleSpeed}");
          m_rudderSpeed = 1f;
          break;
      }
    }

    /// <summary>
    ///   Meant for realism and testing but will allow the ship to continue for a bit
    ///   even when the player is logged out on server.
    ///   Will not anchor if the vehicle suddenly has a player aboard
    /// </summary>
    public void DelayedAnchor()
    {
      if (OnboardController.m_localPlayers.Count > 0) return;
      HasPendingAnchor = false;
      SendSetAnchor(AnchorState.Anchored);
    }

    /// <summary>
    ///   Will always send true for anchor state. Not meant to remove anchor on delay
    /// </summary>
    public void SendDelayedAnchor()
    {
      if (VehicleGuiMenuConfig.HasAutoAnchorDelay.Value)
      {
        var autoDelayInMS = VehicleGuiMenuConfig.AutoAnchorDelayTime.Value * 1000f;
        Invoke(nameof(DelayedAnchor),
          autoDelayInMS);
        HasPendingAnchor = true;
        return;
      }

      SendSetAnchor(AnchorState.Anchored);
    }


    public void UpdateShipSpeed(bool hasControllingPlayer)
    {
      if (isAnchored && vehicleSpeed != Ship.Speed.Stop)
      {
        vehicleSpeed = Ship.Speed.Stop;
        // force resets rudder to 0 degree position
        m_rudderValue = 0f;
      }

      var isUncontrolledRowing = !hasControllingPlayer &&
                                 vehicleSpeed is Ship.Speed.Slow
                                   or Ship.Speed.Back &&
                                 !PropulsionConfig.SlowAndReverseWithoutControls
                                   .Value;
      if (isUncontrolledRowing) SendSpeedChange(DirectionChange.Stop);

      if (vehicleRam != null)
      {
        if (!RamConfig.AllowVehicleCollisionBelowFullSpeed.Value)
          vehicleRam.CanDamage = vehicleSpeed == Ship.Speed.Full;
        else
          vehicleRam.CanDamage = true;
      }
    }

    private void SetTargetHeight(float val)
    {
      switch (PropulsionConfig.AllowFlight.Value)
      {
        case false:
          m_nview?.m_zdo.Set(VehicleZdoVars.VehicleTargetHeight, 0f);
          break;
        case true:
          m_nview?.m_zdo.Set(VehicleZdoVars.VehicleTargetHeight, val);
          break;
      }
    }

    private void SyncTargetHeight()
    {
      if (!m_nview) return;
      if (m_nview == null) return;

      var zdoTargetHeight = m_nview.m_zdo.GetFloat(
        VehicleZdoVars.VehicleTargetHeight,
        TargetHeight);
      TargetHeight = zdoTargetHeight;
    }

    internal void RPC_TargetHeight(long sender, float value)
    {
      TargetHeight = value;
    }

    // duplicate of VehicleConfigSync
    private const int MAX_DELAYS = 50;
    private int rpcRegisterDelayCount = 0;

    private void UnregisterRPCListeners()
    {
      CancelInvoke(nameof(SyncTargetHeight));
      if (!_hasRegister || m_nview == null)
      {
        _hasRegister = false;
        return;
      }

      // vehicle target height (for flying and other mechanics)
      m_nview.Unregister(nameof(RPC_TargetHeight));

      // ship speed
      m_nview.Unregister(nameof(RPC_SpeedChange));

      // anchor logic
      m_nview.Unregister(nameof(RPC_SetAnchor));

      // rudder direction
      m_nview.Unregister(nameof(RPC_Rudder));

      // boat sway
      m_nview.Unregister(nameof(RPC_SetOceanSway));

      // teleport state
      m_nview.Unregister(nameof(RPC_SetIsTeleporting));

      // steering
      m_nview.Unregister(nameof(RPC_RequestControl));
      m_nview.Unregister(nameof(RPC_RequestResponse));
      m_nview.Unregister(nameof(RPC_ReleaseControl));

      _hasRegister = false;
    }

    private void RegisterRPCListeners()
    {
      // logic is a duplicate of VehicleConfigSync
      if (m_nview == null)
      {
        if (rpcRegisterDelayCount > MAX_DELAYS) return;
        Invoke(nameof(RegisterRPCListeners), 1f);
        rpcRegisterDelayCount++;
        return;
      }

      rpcRegisterDelayCount = 0;
      if (_hasRegister) return;

      // ship target height
      m_nview.Register<float>(nameof(RPC_TargetHeight), RPC_TargetHeight);

      // ship speed
      m_nview.Register<int>(nameof(RPC_SpeedChange), RPC_SpeedChange);

      // anchor logic
      m_nview.Register<int>(nameof(RPC_SetAnchor), RPC_SetAnchor);

      // rudder direction
      m_nview.Register<float>(nameof(RPC_Rudder), RPC_Rudder);

      // todo consider moving boat sway to VehicleConfigSync
      // boat sway
      m_nview.Register<bool>(nameof(RPC_SetOceanSway), RPC_SetOceanSway);

      // teleport state — blocks physics and ownership claims during far-zone moves
      m_nview.Register<bool>(nameof(RPC_SetIsTeleporting), RPC_SetIsTeleporting);

      // steering
      m_nview.Register<long>(nameof(RPC_RequestControl), RPC_RequestControl);
      m_nview.Register<bool, long, long>(nameof(RPC_RequestResponse),
        RPC_RequestResponse);
      m_nview.Register<long>(nameof(RPC_ReleaseControl),
        RPC_ReleaseControl);

      _hasRegister = true;
    }


    /**
     * Will not be supported in v3.x.x
     */
    public void DEPRECATED_InitializeRudderWithShip(
      SteeringWheelComponent steeringWheel, Ship ship)
    {
      m_nview = ship.m_nview;
      ship.m_controlGuiPos = steeringWheel.transform;
      var rudderAttachPoint = steeringWheel.transform.Find("attachpoint");
      if (rudderAttachPoint != null) AttachPoint = rudderAttachPoint;

      RegisterRPCListeners();
    }

    public void AssignShipControls(Player player)
    {
      if (PiecesController != null &&
          PiecesController._steeringWheelPiece != null)
        player.m_doodadController = PiecesController._steeringWheelPiece;
    }

    /// <summary>
    ///   Generic nuke for all controllers if the wheel is removed.
    /// </summary>
    /// <param name="vehicleMovementController"></param>
    public static void RemoveAllShipControls(
      VehicleMovementController? vehicleMovementController)
    {
      if (vehicleMovementController == null || vehicleMovementController.OnboardController == null) return;
      var players = vehicleMovementController.OnboardController.GetLocalPlayersSafe();

      foreach (var mPlayer in players)
      {
        mPlayer.m_doodadController = null;
        VehicleOnboardController.AddOrRemovePlayerBlockingCameraWhileControlling(mPlayer, false);
      }
    }

    public void InitializeWheelWithShip(
      SteeringWheelComponent steeringWheel)
    {
      Manager.m_controlGuiPos = transform;

      var rudderAttachPoint = steeringWheel.transform.Find("attachpoint");
      if (rudderAttachPoint != null) AttachPoint = rudderAttachPoint.transform;
    }

    internal void ForceTakeoverControls(long playerId)
    {
#if DEBUG
      LoggerProvider.LogDebug("ForceTakeoverControls was called for the player.");
#endif
      var prevOwnerId = GetUser();
      var prevPlayerOwner = Player.GetPlayer(prevOwnerId);
      OnControlsHandOff(Player.GetPlayer(playerId), prevPlayerOwner);
    }

    /// <summary>
    ///   Force sets the owner after RPC fails to be sent.
    /// </summary>
    public IEnumerator DebouncedForceTakeoverControls(long playerId)
    {
      if (Manager.m_nview == null) yield break;
      var waitTime = Math.Clamp(VehicleGlobalConfig.ForceVehicleOwnerShipTakeoverTime.Value, 0.01f, 5f);
      yield return new WaitForSeconds(waitTime);
      ForceTakeoverControls(playerId);
    }

    /// <summary>
    ///   Cancels the invocation which forces the owner to be the new player.
    /// </summary>
    public void CancelDebounceTakeoverControls()
    {
      if (_debouncedForceTakeoverControlsInstance != null)
      {
        StopCoroutine(_debouncedForceTakeoverControlsInstance);
        _debouncedForceTakeoverControlsInstance = null;
      }
    }

    public void SendRequestControl(long nextPlayerOwnerId)
    {
      if (m_nview == null || !m_nview.IsValid()) return;
      CancelDebounceTakeoverControls();
      // Start the fallback takeover coroutine BEFORE InvokeRPC:
      // when the local client is already the ZDO owner (e.g. single-player),
      // InvokeRPC executes RPC_RequestControl and RPC_RequestResponse synchronously,
      // so starting the coroutine first ensures CancelDebounceTakeoverControls() stops it.
      _debouncedForceTakeoverControlsInstance =
        StartCoroutine(DebouncedForceTakeoverControls(nextPlayerOwnerId));
      m_nview.InvokeRPC(m_nview.m_zdo.GetOwner(), nameof(RPC_RequestControl),
        nextPlayerOwnerId);
    }

    /// <summary>
    ///   We have to sync the new user id across all clients but only the owner of the
    ///   zdo can set the new user id.
    ///   - This will fall back to a force owner takeover from the invoker if the owner
    ///   is somehow un-responsive.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="targetPlayerId"></param>
    private void RPC_RequestControl(long sender, long targetPlayerId)
    {
      if (m_nview == null || ZNet.instance == null) return;
      CancelDebounceTakeoverControls();

      if (!m_nview.IsOwner())
      {
        if (ModEnvironment.IsDebug) Logger.LogDebug("Not zdo owner, skipping...");
        return;
      }

      var previousUserId = GetUser();

      // The current physics owner is not to be trusted for tracking players.
      // server = untrusted as it does not track unity components
      // owners that are not on the vehicle should not be trusted either
      var isDedicatedServer = IsDedicatedServer() && ZNet.instance.IsServer();
      var targetPlayer = Player.GetPlayer(targetPlayerId);
      if (isDedicatedServer || !WaterZoneUtils.IsOnboard(targetPlayer))
      {
        if (isDedicatedServer)
        {
          var zdo = m_nview.GetZDO();
          var targetPlayerOwnerUid = targetPlayer != null ? targetPlayer.GetOwner() : 0L;
          var resolvedOwnerUid = VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(
            targetPlayerOwnerUid,
            sender,
            ZDOMan.GetSessionID(),
            true);

          if (zdo != null)
          {
            zdo.Set(ZDOVars.s_user, targetPlayerId);
            if (resolvedOwnerUid != 0L)
            {
              if (PiecesController != null)
                PiecesController.ClaimOwnershipAllPieces(resolvedOwnerUid);
              else
                zdo.SetOwner(resolvedOwnerUid);
            }
          }
        }

        // needs to be sent to everyone so 0L
        m_nview.InvokeRPC(0L, nameof(RPC_RequestResponse),
          true, targetPlayerId, previousUserId);
        return;
      }

      var isInBoat = WaterZoneUtils.IsOnboard(targetPlayer);

      if (ModEnvironment.IsDebug)
        if (!isInBoat)
          LoggerProvider.LogDebug(
            "RPC_RequestControl requested the owner to give control but they are not within the boat.");

      // all players should know that the player is changing ownership
      m_nview.InvokeRPC(0L, nameof(RPC_RequestResponse),
        isInBoat, targetPlayerId, previousUserId);
    }

    private void RPC_ReleaseControl(long sender, long playerId)
    {
      CancelDebounceTakeoverControls();
      if (m_nview == null) return;

      var previousUser = GetUser();
      var previousPlayer = Player.GetPlayer(previousUser);
      EjectPreviousPlayerFromControls(previousPlayer);

      if (m_nview.IsOwner()) m_nview.GetZDO().Set(ZDOVars.s_user, 0L);
    }

    /// <summary>
    ///   Simple surface offset.
    ///   - This should always return a positive value. This value will be the
    ///   converted to negative in the offset for TargetHeight
    /// </summary>
    /// <returns></returns>
    public float GetMaxAboveSurfaceFromOnboardExtents()
    {
      return OnboardCollider.bounds.extents.y *
             Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.AboveSurfaceBallastMaxShipSizeAboveWater;
    }

    /// <summary>
    ///   More complex surface offset including mass calculation
    ///   This should always return a positive value. This value will be the converted
    ///   to negative in the offset for TargetHeight
    /// </summary>
    /// <returns></returns>
    public float GetMaxAboveSurfaceFromShipWeight()
    {
      if (PiecesController == null) return 1000f;

      var TotalMass = PiecesController.TotalMass;

      // prevents divison of zero
      if (TotalMass <= 0f) TotalMass = 1000f;

      var convexHullBounds = PiecesController.convexHullComponent.GetConvexHullBounds(true);
      // prevent zero value
      var volumeOfShip = Mathf.Max(convexHullBounds.size.x *
                                   convexHullBounds.size.y *
                                   convexHullBounds.size.z, 1f);

      // we assume the ship actually only occupies a smaller volume
      volumeOfShip *= 0.5f;

      // as the total mass to Volume number approaches zero it will allow almost 100% of the ship above the surface
      // if the ship is extremely heavy it will sink up to it's full height.
      var totalMassToVolume = Mathf.Clamp(TotalMass / volumeOfShip, 0f, 2f);

      // gives us a negative number if the mass is larger than the volume.
      var multiplier = 1 - totalMassToVolume;
      return GetMaxAboveSurfaceFromOnboardExtents() * multiplier;
    }

    public float GetSurfaceOffsetWaterVehicleOnly()
    {
      if (IsBallastAndFlightDisabled) return 0f;

      if (Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.AboveSurfaceBallastUsesShipMass)
      {
        var aboveSurfaceVal = GetMaxAboveSurfaceFromShipWeight();
        return aboveSurfaceVal;
      }

      if (Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.IsBallastEnabled)
      {
        var aboveSurfaceVal = GetMaxAboveSurfaceFromOnboardExtents();
        return aboveSurfaceVal;
      }

      return 0f;
    }

    /// <summary>
    ///   A negative offset pushing collider lower, forcing ship higher
    ///   todo This will need to be leverage for calculating ship high in flight too
    /// </summary>
    /// <returns></returns>
    public float GetSurfaceOffset()
    {
      if (PropulsionConfig.AllowFlight.Value)
        // fly up to 2000f in the sky.
        return MaxFlightOffset;

      return GetSurfaceOffsetWaterVehicleOnly();
    }

    /// <summary>
    ///   Max depth the vehicle can go underwater or on ground.
    ///   A (in water) positive offset that pushes the collider upwards, dropping the
    ///   vehicle lower
    /// </summary>
    public float GetMaxDepthOffset()
    {
      var highestGroundPoint = GetHighestGroundPoint(ShipFloatationObj);
      cachedMaxDepthOffset =
        highestGroundPoint - ZoneSystem.instance.m_waterLevel;
      return cachedMaxDepthOffset;
    }

    /// <summary>
    ///   Supports force updates in case we need to update the target based on an
    ///   emergency.
    /// </summary>
    /// <param name="rawValue">
    ///   Negative makes the ship go upwards, positive makes the
    ///   ship go downwards
    /// </param>
    /// <param name="forceUpdate"></param>
    public void UpdateTargetHeight(float rawValue, bool forceUpdate = false)
    {
      if (Manager == null || m_nview == null) return;

      _previousTargetHeight = TargetHeight;
      var maxSurfaceLevelOffset = GetSurfaceOffset();
      var maxDepthOffset = GetMaxDepthOffset();

      var clampedValue = Mathf.Clamp(
        rawValue,
        maxDepthOffset, maxSurfaceLevelOffset);

      var canForceUpdate = lastForceUpdateTimer == 0f && forceUpdate;
      var timeMult = canForceUpdate
        ? 0.5f
        : Time.fixedDeltaTime * PropulsionConfig.VerticalSmoothingSpeed.Value * 10;

      TargetHeight = Mathf.Lerp(_previousTargetHeight, clampedValue, timeMult);

      if (Mathf.Approximately(_previousTargetHeight, TargetHeight)) return;


      m_nview.GetZDO().Set(VehicleZdoVars.VehicleTargetHeight, TargetHeight);

      Manager.UpdateShipEffects();

      if (lastSyncTargetHeight > 2f)
      {
        m_nview.InvokeRPC(0, nameof(RPC_TargetHeight), TargetHeight);
        lastSyncTargetHeight = 0f;
      }
      else
      {
        lastSyncTargetHeight += Time.fixedDeltaTime;
      }

      if (forceUpdate && lastForceUpdateTimer is >= 0f and < 0.2f)
        lastForceUpdateTimer += Time.fixedDeltaTime;
      else if (lastForceUpdateTimer > 0f) lastForceUpdateTimer = 0f;
    }

    public void AutoAscendUpdate()
    {
      if (!_isAscending || _isAscendToggled || _isDescendToggled) return;
      Ascend();
    }

    public void AutoDescendUpdate()
    {
      if (!_isDescending || _isDescendToggled || _isAscendToggled) return;
      Descend();
    }

    public void AutoVerticalFlightUpdate()
    {
      if (!PropulsionConfig.AllowFlight.Value ||
          !PropulsionConfig.FlightVerticalToggle.Value ||
          isAnchored) return;

      if (Mathf.Approximately(TargetHeight, 200f) ||
          Mathf.Approximately(TargetHeight, ZoneSystem.instance.m_waterLevel))
      {
        ClearAutoClimbState();
        return;
      }

      AutoAscendUpdate();
      AutoDescendUpdate();
    }


    private void ToggleAutoDescend()
    {
      if (IsNotFlying)
      {
        ClearAutoClimbState();
        return;
      }

      if (!PropulsionConfig.FlightVerticalToggle.Value) return;

      if (!_isDescendToggled && _isDescending)
      {
        ClearAutoClimbState();
        return;
      }

      _isAscending = false;
      _isDescending = true;
    }

    public static bool ShouldHandleControls()
    {
      Character character = Player.m_localPlayer;
      if (!character) return false;

      var isAttachedToShip = character.IsAttachedToShip();
      var isAttached = character.IsAttached();

      return isAttached && isAttachedToShip;
    }

    public void ClearAutoClimbState()
    {
      _isAscending = false;
      _isDescending = false;
    }

    public void OnFlightControls()
    {
      if (isCreative || isPlayerHaulingVehicle || IsBallastAndFlightDisabled || isAnchored) return;

      var isAscendKeyPressed = GetAscendKeyPress;
      var isDescendKeyPressed = GetDescendKeyPress;

      if (isAscendKeyPressed && isDescendKeyPressed)
      {
        _isAscendToggled = false;
        _isDescendToggled = false;
        _isDescending = false;
        _isAscending = false;
        return;
      }

      if (PropulsionConfig.FlightVerticalToggle.Value)
      {
        if (isAscendKeyPressed)
        {
          _isAscendToggled = !isDescendKeyPressed && isAscendKeyPressed;
          _isDescendToggled = false;
        }

        if (isDescendKeyPressed)
        {
          _isDescendToggled = !isAscendKeyPressed && isDescendKeyPressed;
          _isAscendToggled = false;
        }
      }

      if (isAscendKeyPressed)
      {
        Ascend();
        ToggleAutoAscend();
        return;
      }

      if (!CanDescend && isDescendKeyPressed && TargetHeight != 0f)
      {
        UpdateTargetHeight(0f);
        return;
      }

      if (CanDescend && isDescendKeyPressed)
      {
        Descend();
        ToggleAutoDescend();
      }
    }

    public static bool GetAnchorKeyUp()
    {
      var isPressingRun =
        ZInput.GetButtonUp("Run") || ZInput.GetButtonUp("JoyRun");
      var isPressingJoyRun = ZInput.GetButtonUp("JoyRun");

      return isPressingRun || isPressingJoyRun;
    }

#if DEBUG
    /// <summary>
    /// Works only for keyboards so this is not the default method for vehicle controls
    ///
    /// TODO this should be cached
    /// </summary>
    /// <returns></returns>
    public static bool GetCustomAnchorKeyDown()
    {
      if (InputsConfig.AnchorKeyboardShortcut.Value.ToString() !=
          "False" &&
          InputsConfig.AnchorKeyboardShortcut.Value.ToString() !=
          "Not set")
      {
        var mainKeyString = InputsConfig.AnchorKeyboardShortcut
          .Value.MainKey
          .ToString();
        var buttonDownDynamic =
          ZInput.GetButtonDown(mainKeyString);

        if (buttonDownDynamic)
          Logger.LogDebug($"Dynamic Anchor Button down: {mainKeyString}");

        return buttonDownDynamic ||
               InputsConfig.AnchorKeyboardShortcut.Value.IsDown();
      }

      return false;
    }
#endif

    public static bool GetAnchorKeyDown()
    {
      var isPressingRun =
        ZInput.GetButtonDown("Run") || ZInput.GetButtonDown("JoyRun");
      var isPressingJoyRun = ZInput.GetButtonDown("JoyRun");

      return isPressingRun || isPressingJoyRun;
    }

    private void OnAnchorKeyPress()
    {
      if (!CanAnchor) return;
      if (GetAnchorKeyUp())
      {
        _isHoldingAnchor = false;
        return;
      }

      var isAnchorKeyDown = GetAnchorKeyDown();
      if (!isAnchorKeyDown)
      {
        if (_isHoldingAnchor) _isHoldingAnchor = false;

        return;
      }

      if (_isHoldingAnchor)
      {
        Logger.LogDebug(
          "Anchor key skipped due to update already fired currently pending");
        return;
      }

      Logger.LogDebug("Anchor Keydown is pressed");
      var flag = HaveControllingPlayer();
      if (flag && Player.m_localPlayer != null &&
          Player.m_localPlayer.IsAttached() &&
          Player.m_localPlayer.m_attachPoint &&
          Player.m_localPlayer.m_doodadController != null)
      {
        Logger.LogDebug("toggling vehicleShip anchor");
        ToggleAnchor();
        _isHoldingAnchor = true;
      }
      else
      {
        Logger.LogDebug("Player not controlling ship, skipping");
      }
    }

    private void OnControllingWithHotKeyPress()
    {
      var hasControllingPlayer = HaveControllingPlayer();
      var isLocalPlayerAttachedToHelm =
        Player.m_localPlayer != null &&
        Player.m_localPlayer.IsAttached() &&
        Player.m_localPlayer.m_attachPoint != null &&
        Player.m_localPlayer.m_doodadController != null;

      // Edge case but the player could be detached. This guard allows the next anchor click if returning to the controls.
      if (!hasControllingPlayer)
      {
        if (_isHoldingAnchor) _isHoldingAnchor = false;

        if (CanAnchor && isLocalPlayerAttachedToHelm && GetAnchorKeyDown())
          _anchorHelmInputQueue.Queue(Time.unscaledTime);
        else if (!isLocalPlayerAttachedToHelm || !CanAnchor) _anchorHelmInputQueue.Clear();

        return;
      }

      if (_anchorHelmInputQueue.TryConsume(
            Time.unscaledTime,
            CanAnchor,
            isLocalPlayerAttachedToHelm,
            true))
      {
        ToggleAnchor();
        _isHoldingAnchor = true;
      }

      OnAnchorKeyPress();
      OnFlightControls();
    }


/*
 * Toggle the ship anchor and emit the event to other players so their client can update
 */
    public void ToggleAnchor()
    {
      if (Manager == null) return;
      // Flying does not animate anchor.
      if (IsFlying() || Manager.IsLandVehicle)
      {
        SendSetAnchor(!isAnchored ? AnchorState.Anchored : AnchorState.Recovered);
        if (LandMovementController != null) LandMovementController.SetBrake(isAnchored);
        return;
      }

      var newState = isAnchored
        ? AnchorState.Reeling
        : AnchorState.Lowering;

      SendSetAnchor(newState);
    }


    private void ToggleAutoAscend()
    {
      if (IsNotFlying)
      {
        ClearAutoClimbState();
        return;
      }

      if (!PropulsionConfig.FlightVerticalToggle.Value) return;

      if (!_isAscendToggled && _isAscending)
      {
        ClearAutoClimbState();
        return;
      }

      _isAscending = true;
      _isDescending = false;
    }

    public void SyncRudder(float rudder)
    {
      m_nview.InvokeRPC(0L, nameof(RPC_Rudder), rudder);
    }


    internal void RPC_Rudder(long sender, float value)
    {
      m_rudderValue = value;
      if (LandMovementController != null) LandMovementController.SetTurnInput(Mathf.Clamp(m_rudderValue, -1, 1));
    }

    /// <summary>
    ///   Setter method for anchor, directly calling this before invoking ZDO call will
    ///   cause de-syncs so this should only be used in the RPC
    /// </summary>
    /// <param name="anchorState"></param>
    /// <returns></returns>
    private AnchorState HandleSetAnchor(AnchorState anchorState)
    {
      var isAnchorDropped = IsAnchorDropped(anchorState);
      if (isAnchorDropped)
      {
        ClearAutoClimbState();
        // only stops speed if the anchor is dropped.
        vehicleSpeed = Ship.Speed.Stop;
      }

      return anchorState;
    }

    public void SendToggleOceanSway()
    {
      m_nview.InvokeRPC(0, nameof(RPC_SetOceanSway), !HasOceanSwayDisabled);
    }

    public void RPC_SetOceanSway(long sender, bool state)
    {
      if (!m_nview) return;
      var isOwner = m_nview.IsOwner();
      if (isOwner)
      {
        var zdo = m_nview.GetZDO();
        zdo.Set(VehicleZdoVars.VehicleOceanSway, state);
      }

      SyncShip();
    }

    /// <summary>
    ///   SyncZDOs if they are out of alignment
    /// </summary>
    private void SyncShip()
    {
      if (ZNetView.m_forceDisableInit || zsyncTransform == null ||
          PiecesController == null) return;
      SyncAnchor();
      SyncOceanSway();
    }

    private void SyncOceanSway()
    {
      if (ZNetView.m_forceDisableInit) return;
      if (!m_nview) return;

      var zdo = m_nview.GetZDO();
      if (zdo == null) return;

      var isEnabled = zdo.GetBool(VehicleZdoVars.VehicleOceanSway);
      HasOceanSwayDisabled = isEnabled;
    }

    /// <summary>
    /// True while a far-zone teleport is in progress.
    /// Read from ZDO so all clients agree on the state.
    /// </summary>
    public bool IsTeleporting =>
      m_nview != null && (m_nview.GetZDO()?.GetBool(VehicleZdoVars.VehicleIsTeleporting) ?? false);

    /// <summary>
    /// Broadcast teleport state to all clients via ZDO + RPC so every client
    /// freezes physics and refuses to claim ownership during the move.
    /// Only the current ZDO owner should call this.
    /// </summary>
    public void SetIsTeleporting(bool isTeleporting)
    {
      if (m_nview == null) return;
      if (!m_nview.IsOwner()) m_nview.ClaimOwnership();
      m_nview.GetZDO()?.Set(VehicleZdoVars.VehicleIsTeleporting, isTeleporting);
      m_nview.InvokeRPC(0L, nameof(RPC_SetIsTeleporting), isTeleporting);
    }

    internal void RPC_SetIsTeleporting(long sender, bool isTeleporting)
    {
      // The ZDO value is the authoritative source; the RPC is a fast
      // wake-up for clients that haven't polled the ZDO yet this frame.
      if (m_nview == null) return;
      if (m_body == null) return;

      if (IsDedicatedServer())
      {
        m_body.isKinematic = true;
        m_body.useGravity = false;
        if (!isTeleporting) _teleportWatchdogCoroutine.Stop();
        return;
      }

      if (isTeleporting)
      {
        if (!m_body.isKinematic)
        {
          m_body.linearVelocity = Vector3.zero;
          m_body.angularVelocity = Vector3.zero;
          m_body.isKinematic = true;
        }
      }
      else
      {
        var syncAllClientsPhysics = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
                                    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
        var keepKinematicForNonOwner = m_nview != null && m_nview.IsValid() &&
                                       VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
                                         IsDedicatedServer(),
                                         Manager != null && Manager.IsRailVehicle,
                                         m_nview.HasOwner(),
                                         m_nview.IsOwner(),
                                         syncAllClientsPhysics);
        m_body.isKinematic = keepKinematicForNonOwner;

        // Teleport finished normally — stop the watchdog so it doesn't fire
        // late and null the ref so GuardedFixedUpdate can start a fresh one
        // for the next teleport.
        _teleportWatchdogCoroutine.Stop();
      }
    }

    /// <summary>
    /// Maximum time (seconds) a teleport is allowed to remain in-progress
    /// before we treat it as stuck. 15s zone generation + 5s zone load = 20s.
    /// </summary>
    private const float TeleportStuckTimeoutSeconds = 20f;

    /// <summary>
    /// One-shot watchdog started by <see cref="GuardedFixedUpdate"/> the first
    /// time it sees <see cref="IsTeleporting"/> == true. Counts up to
    /// <see cref="TeleportStuckTimeoutSeconds"/> then force-clears the flag and
    /// exits. Stopped early by <see cref="RPC_SetIsTeleporting"/> when the
    /// teleport completes normally.
    ///
    /// Recovery strategy when the timeout fires:
    ///   • Owner still alive  → call SetIsTeleporting(false), broadcast to all.
    ///   • Owner disconnected → claim ownership first, then broadcast.
    ///   • Non-owner, owner still connected → unfreeze body locally only; the
    ///     owner's watchdog will broadcast the authoritative ZDO clear.
    /// </summary>
    private IEnumerator TeleportStuckWatchdog()
    {
      var elapsed = 0f;

      while (elapsed < TeleportStuckTimeoutSeconds)
      {
        yield return new WaitForSeconds(1f);
        elapsed += 1f;

        // Teleport cleared normally before timeout — nothing to do.
        if (!IsTeleporting) yield break;
      }

      // --- Timeout reached — flag is stuck ---

      if (m_nview == null || !m_nview.IsValid()) yield break;

      if (IsDedicatedServer())
      {
        if (m_body != null)
        {
          m_body.isKinematic = true;
          m_body.useGravity = false;
        }

        yield break;
      }

      var isOwner = m_nview.IsOwner();
      var ownerPeerId = m_nview.GetZDO().GetOwner();
      var ownerIsConnected = ownerPeerId == ZNet.GetUID() ||
                             ZNet.instance.GetPeer(ownerPeerId) != null;

      if (!isOwner && ownerIsConnected)
      {
        // Owner is alive — just unfreeze locally and let the owner clear the ZDO.
        LoggerProvider.LogWarning(
          $"[TeleportStuckWatchdog] VehicleId={Manager?.PersistentZdoId}: " +
          "stuck but owner still connected — unfreezing body locally only.");

        if (m_body != null && m_body.isKinematic)
        {
          var syncAllClientsPhysics = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
                                      VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
          var keepKinematicForNonOwner = VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
            IsDedicatedServer(),
            Manager != null && Manager.IsRailVehicle,
            m_nview.HasOwner(),
            isOwner,
            syncAllClientsPhysics);
          if (!keepKinematicForNonOwner)
          {
            m_body.isKinematic = false;
            m_body.linearVelocity = Vector3.zero;
            m_body.angularVelocity = Vector3.zero;
          }
        }
      }
      else
      {
        if (!isOwner)
        {
          LoggerProvider.LogWarning(
            $"[TeleportStuckWatchdog] VehicleId={Manager?.PersistentZdoId}: " +
            "original teleport owner disconnected — claiming ownership to clear stuck flag.");
          m_nview.ClaimOwnership();
        }
        else
        {
          LoggerProvider.LogWarning(
            $"[TeleportStuckWatchdog] VehicleId={Manager?.PersistentZdoId}: " +
            $"stuck for {TeleportStuckTimeoutSeconds}s as owner — forcing clear.");
        }

        SetIsTeleporting(false);
      }
    }

    private void SyncAnchor()
    {
      if (ZNetView.m_forceDisableInit) return;
      if (!isActiveAndEnabled) return;
      // exit if we do not have anchor prefab or m_nview
      if (!CanAnchor || m_nview == null)
      {
        var isInitComplete = PiecesController == null ||
                             PiecesController.BaseVehicleInitState != InitializationState.Pending;
        if (!AnchorStateHelper.ShouldSuppressAnchorWriteDuringInit(isInitComplete)) vehicleAnchorState = AnchorState.Idle;
        return;
      }

      if (m_nview.isActiveAndEnabled != true) return;

      var isNotAnchoredWithNobodyOnboard =
        OnboardController.m_localPlayers.Count == 0 && !isAnchored;

      if (isNotAnchoredWithNobodyOnboard)
      {
        if (VehicleGuiMenuConfig.HasAutoAnchorDelay.Value) return;
        SendSetAnchor(AnchorState.Anchored);
        return;
      }

      var zdoAnchorState =
        (AnchorState)global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.GetSafeAnchorState(
          m_nview.GetZDO().GetInt(VehicleZdoVars.VehicleAnchorState, (int)vehicleAnchorState));

      if (vehicleAnchorState != zdoAnchorState)
      {
        Logger.LogDebug(
          $"anchorState {vehicleAnchorState} zdoAnchorState {zdoAnchorState}");
        vehicleAnchorState = zdoAnchorState;
      }

      if (PiecesController != null)
        PiecesController.UpdateAnchorState(vehicleAnchorState);
    }

    /// <summary>
    ///   Method to be called only from a direct setter (as a fallback) or
    ///   RPC_SetAnchor
    /// </summary>
    /// <param name="state"></param>
    /// <param name="hasOverride"></param>
    public void SetAnchor(AnchorState state, bool hasOverride = false)
    {
      var newFlags = HandleSetAnchor(state);
      Logger.LogDebug(
        $"Setting anchor to: {state} the new movementFlag should be {newFlags}");

      if (m_nview.IsOwner() || hasOverride)
      {
        var zdo = m_nview.GetZDO();
        zdo.Set(VehicleZdoVars.VehicleAnchorState, (int)state);
      }

      vehicleAnchorState = state;
    }

    public void RPC_SetAnchor(long sender, int state)
    {
      var safeAnchorState = (AnchorState)global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.GetSafeAnchorState(state);
      if (PiecesController != null)
        PiecesController.UpdateAnchorState(safeAnchorState);
      SetAnchor(safeAnchorState);
    }

    /// <summary>
    ///   Generate syncing fixes to fix "accidents" were the player is not detected in
    ///   other clients and not put within the ship.
    /// </summary>
    /// <param name="player"></param>
    public void FixPlayerParent(Player player)
    {
      if (PiecesController == null || player.transform.root == null) return;
      if (player.transform.root != PiecesController.transform)
        player.transform.SetParent(PiecesController.transform);
    }

    public void UpdatePlayerOnShip(Player player)
    {
      if (OnboardController == null) return;
      OnboardController.TryAddPlayerIfMissing(player);
      FixPlayerParent(player);
    }

    public void UpdateVehicleRamOwner(Player owner, long ownerPeerUid)
    {
      // must set the ram owner otherwise it will not be able to damage enemies.
      if (vehicleRam && vehicleRam.m_owner != owner)
      {
        vehicleRam.m_owner = owner;
        if (ownerPeerUid != 0L && vehicleRam.m_nview != null)
        {
          var ramZdo = vehicleRam.m_nview.GetZDO();
          if (ramZdo != null) ramZdo.SetOwner(ownerPeerUid);
        }
      }
    }

    public void OnControlsHandOff(Player? targetPlayer, Player? previousPlayer)
    {
      if (targetPlayer == null ||
          !Manager ||
          PiecesController == null ||
          m_nview == null ||
          m_nview.m_zdo == null)
        return;

      var targetPlayerId = targetPlayer.GetPlayerID();
      var previousUserId = previousPlayer != null ? previousPlayer.GetPlayerID() : 0L;
      var playerOwner = targetPlayer.GetOwner();
      var isDedicated = IsDedicatedServer();
      var resolvedOwnerUid = VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(
        playerOwner,
        0L,
        ZDOMan.GetSessionID(),
        isDedicated);

      if (!VehicleServerOwnershipCore.ShouldRunClientControlHandoff(
            ZNet.instance != null,
            isDedicated))
      {
        if (m_body != null)
        {
          m_body.isKinematic = true;
          m_body.useGravity = false;
        }

        if (m_nview.IsOwner() && (previousUserId != targetPlayerId || previousUserId == 0L))
          m_nview.GetZDO().Set(ZDOVars.s_user, targetPlayerId);

        if (resolvedOwnerUid != 0L)
        {
          PiecesController.ClaimOwnershipAllPieces(resolvedOwnerUid);
          UpdateVehicleRamOwner(targetPlayer, resolvedOwnerUid);
        }

        return;
      }

      if (previousPlayer != targetPlayer) EjectPreviousPlayerFromControls(previousPlayer);

      // Freeze BEFORE changing ownership.
      BeginControlHandoffPhysics();

      // ------------------------------------------------------------------
      // Ownership critical update
      // ------------------------------------------------------------------

      var isLocalPlayer = targetPlayer == Player.m_localPlayer;

      PiecesController.UpdateOwnerSwitchTime();
      if (resolvedOwnerUid != 0L) PiecesController.ClaimOwnershipAllPieces(resolvedOwnerUid);

      if (previousUserId != targetPlayerId || previousUserId == 0L) m_nview.GetZDO().Set(ZDOVars.s_user, targetPlayerId);

      if (isLocalPlayer) PiecesController.ForceRebuildBounds();

      // ------------------------------------------------------------------
      // End ownership critical update
      // ------------------------------------------------------------------

      UpdatePlayerOnShip(targetPlayer);
      UpdateVehicleSpeedThrottle();

      VehicleOnboardController
        .AddOrRemovePlayerBlockingCameraWhileControlling(targetPlayer, true);

      if (PiecesController)
      {
        VehiclePiecesController.SyncAllPrefabsToVehiclePosition(
          Manager.PersistentZdoId);

        global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current.OnDetectionModeChanged(PiecesController.gameObject);
      }

      UpdateVehicleRamOwner(targetPlayer, resolvedOwnerUid);

      LoggerProvider.LogDebug(
        "Changing ship owner to " + playerOwner +
        $", name: {targetPlayer.GetPlayerName()}");

      if (VehicleConfigSync != null) VehicleConfigSync.SyncVehicleBounds();

      /*
       * Start the physics settle period here rather than at the end of the method.
       *
       * We must still release physics if there is no wheel/attach point below.
       */
      StartControlHandoffPhysicsRelease();

      // TODO swap away from lastUsedWheelComponent and use VehiclePiecesController to get the wheel component of the vehicle. Otherwise this might be inaccurate if there was a race-condition with multiple vehicles.
      if (lastUsedWheelComponent == null) lastUsedWheelComponent = PiecesController._steeringWheelPiece;

      if (lastUsedWheelComponent == null)
      {
        LoggerProvider.LogError("lastUsedWheelComponent was null on VehicleMovementController. This should not happen");
        return;
      }

      var attachTransform = lastUsedWheelComponent.AttachPoint;

      if (attachTransform == null) return;

      if (isLocalPlayer) targetPlayer.StartDoodadControl(lastUsedWheelComponent);

      targetPlayer.AttachStart(
        attachTransform,
        lastUsedWheelComponent.gameObject,
        true,
        false,
        true,
        m_attachAnimation,
        detachOffset);

      if (OnboardController) OnboardController.SetControlling(targetPlayerId, true);

      if (Manager != null &&
          lastUsedWheelComponent.wheelTransform != null)
        Manager.m_controlGuiPos =
          lastUsedWheelComponent.wheelTransform;
    }

    private void EjectPreviousPlayerFromControls(Player? player)
    {
      if (player == null) return;
      VehicleOnboardController.AddOrRemovePlayerBlockingCameraWhileControlling(player, false);

      player.m_doodadController = null;
      player.AttachStop();
    }

    private void RPC_RequestResponse(long sender, bool granted,
      long targetPlayerId, long previousPlayerId)
    {
      CancelDebounceTakeoverControls();

      if (!Manager) return;

      if (granted)
        OnControlsHandOff(Player.GetPlayer(targetPlayerId),
          Player.GetPlayer(previousPlayerId));

      var localPlayer = Player.m_localPlayer;
      var hasLocalPlayer = localPlayer != null;
      var localPlayerId = hasLocalPlayer ? localPlayer.GetPlayerID() : 0L;
      var notification = VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted,
        hasLocalPlayer,
        localPlayerId,
        targetPlayerId,
        previousPlayerId);

      if (notification == ControlRequestNotification.EjectedFromWheel)
        localPlayer!.Message(MessageHud.MessageType.Center,
          "$valheim_vehicles_wheel_ejected");
      else if (notification == ControlRequestNotification.WheelInUse)
        localPlayer!.Message(MessageHud.MessageType.Center, InUseMessage);
    }


    public bool IsWithinWheelDeadZone()
    {
      return m_rudderValue >= -PropulsionConfig.WheelDeadZone.Value &&
             m_rudderValue <=
             PropulsionConfig.WheelDeadZone.Value;
    }

    public bool IsPlayerOnboardLocalShip(Player player)
    {
      return OnboardController.m_localPlayers.Contains(player);
    }

    public void SendSpeedChange(DirectionChange directionChange)
    {
      if (isAnchored) return;

      switch (directionChange)
      {
        case DirectionChange.Forward:
          SetForward();
          break;
        case DirectionChange.Backward:
          SetBackward();
          break;
        case DirectionChange.Stop:
        default:
          vehicleSpeed = Ship.Speed.Stop;
          break;
      }

      m_nview.InvokeRPC(0, nameof(RPC_SpeedChange), (int)vehicleSpeed);
    }

    internal void RPC_SpeedChange(long sender, int speed)
    {
      if (AnchorStateHelper.ShouldLiftAnchorOnSpeedChange(
            isAnchored,
            PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value,
            speed,
            (int)Ship.Speed.Stop))
      {
        SetAnchor(AnchorState.Reeling);
        if (PiecesController != null) PiecesController.UpdateAnchorState(AnchorState.Reeling);
      }

      vehicleSpeed = (Ship.Speed)speed;

      UpdateLandVehicleStatsIfNecessary();
    }


    private void SetForward()
    {
      if (isAnchored && !PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value)
      {
        vehicleSpeed = Ship.Speed.Stop;
        return;
      }

      switch (vehicleSpeed)
      {
        case Ship.Speed.Stop:
          vehicleSpeed = Ship.Speed.Slow;
          break;
        case Ship.Speed.Slow:
          vehicleSpeed = Ship.Speed.Half;
          break;
        case Ship.Speed.Half:
          vehicleSpeed = Ship.Speed.Full;
          break;
        case Ship.Speed.Back:
          vehicleSpeed = Ship.Speed.Stop;
          break;
        case Ship.Speed.Full:
          break;
        default:
          Logger.LogWarning($"Recieved a unknown Ship.Speed, {vehicleSpeed}");
          break;
      }

      if (vehicleRam) vehicleRam.CanDamage = vehicleSpeed == Ship.Speed.Full;
    }

    private void SetBackward()
    {
      if (isAnchored && !PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value)
      {
        vehicleSpeed = Ship.Speed.Stop;
        return;
      }

      switch (vehicleSpeed)
      {
        case Ship.Speed.Stop:
          vehicleSpeed = Ship.Speed.Back;
          break;
        case Ship.Speed.Slow:
          vehicleSpeed = Ship.Speed.Stop;
          break;
        case Ship.Speed.Half:
          vehicleSpeed = Ship.Speed.Slow;
          break;
        case Ship.Speed.Full:
          vehicleSpeed = Ship.Speed.Half;
          break;
        case Ship.Speed.Back:
          break;
      }
    }

    public void SendReleaseControl(Player player)
    {
      CancelDebounceTakeoverControls();
      if (m_nview == null) return;
      if (!m_nview.IsValid()) return;
      m_nview.InvokeRPC(0L, nameof(RPC_ReleaseControl),
        player.GetPlayerID());
    }

    public bool HaveValidUser()
    {
      var user = GetUser();
      if (Manager == null) return false;
      return user != 0L && IsPlayerInBoat(user);
    }


  #region controllshandoff

    private void BeginControlHandoffPhysics()
    {
      if (!m_body) return;

      if (_controlHandoffPhysicsRoutine != null)
      {
        StopCoroutine(_controlHandoffPhysicsRoutine);
        _controlHandoffPhysicsRoutine = null;
      }

      var syncPhysicsAll = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
                           VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
      var wasKinematicDueToNonOwnerSync =
        (zsyncTransform != null && zsyncTransform.IsManagingNonOwnerPiecesSync) ||
        (m_nview != null && m_nview.IsValid() &&
         VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
           IsDedicatedServer(),
           Manager != null && Manager.IsRailVehicle,
           m_nview.HasOwner(),
           m_nview.IsOwner(),
           syncPhysicsAll));

      if (!_isControlHandoffInProgress)
        _controlHandoffWasKinematic = m_body.isKinematic && !wasKinematicDueToNonOwnerSync;

      _isControlHandoffInProgress = true;

      /*
       * IMPORTANT:
       *
       * Do not capture velocity here.
       *
       * On the incoming owner this Rigidbody was previously a non-authoritative
       * network replica. Its linear/angular velocity cannot be trusted as the
       * vehicle's actual physical velocity.
       */
      if (!m_body.isKinematic)
      {
        m_body.linearVelocity = Vector3.zero;
        m_body.angularVelocity = Vector3.zero;
        m_body.isKinematic = true;
      }
    }

    private void StartControlHandoffPhysicsRelease()
    {
      if (!isActiveAndEnabled)
      {
        _isControlHandoffInProgress = false;
        return;
      }

      if (_controlHandoffPhysicsRoutine != null) StopCoroutine(_controlHandoffPhysicsRoutine);

      _controlHandoffPhysicsRoutine =
        StartCoroutine(ControlHandoffPhysicsReleaseRoutine());
    }

    private IEnumerator ControlHandoffPhysicsReleaseRoutine()
    {
      /*
       * Give:
       *
       * - ZDO ownership
       * - ZSyncTransform
       * - water sampling
       * - collider transforms
       *
       * a few FixedUpdates to settle before allowing physics integration again.
       *
       * The vehicle stays exactly where it currently is because the Rigidbody is
       * kinematic during this period.
       */
      for (var i = 0; i < ControlHandoffSettleFixedFrames; i++)
      {
        if (!m_body)
        {
          _isControlHandoffInProgress = false;
          _controlHandoffPhysicsRoutine = null;
          yield break;
        }

        Physics.SyncTransforms();

        /*
         * Warm the floatation samples on the new owner while physics is frozen.
         *
         * This is important because Floating.GetWaterLevel uses the previous water
         * samples by ref. A client that was previously not simulating the vehicle
         * can otherwise become owner and immediately calculate buoyancy using a
         * different sampling history.
         */
        if (m_nview != null &&
            m_nview.IsOwner() &&
            !Manager.IsLandVehicle &&
            FloatCollider != null &&
            OnboardCollider != null)
          _currentShipFloatation = GetShipFloatationObj();

        yield return new WaitForFixedUpdate();
      }

      _controlHandoffPhysicsRoutine = null;
      _isControlHandoffInProgress = false;

      if (!m_body) yield break;

      if (IsDedicatedServer())
      {
        m_body.isKinematic = true;
        m_body.useGravity = false;
        yield break;
      }

      /*
       * Do not override a Rigidbody that was already kinematic before the handoff.
       *
       * This protects docking/nesting/etc. from a control transfer accidentally
       * making the body dynamic.
       */
      if (_controlHandoffWasKinematic)
      {
        m_body.isKinematic = true;
        yield break;
      }

      /*
       * These states independently require the vehicle to stay frozen.
       * Their normal FixedUpdate paths will determine when it is safe to release.
       */
      if (IsTeleporting ||
          isWaitingForParentVehicleToBeReady ||
          m_frozenSync is { isFrozen: true })
      {
        m_body.isKinematic = true;
        yield break;
      }

      var syncPhysicsAll = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
                           VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
      if (m_nview != null && m_nview.IsValid() &&
          VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
            IsDedicatedServer(),
            Manager != null && Manager.IsRailVehicle,
            m_nview.HasOwner(),
            m_nview.IsOwner(),
            syncPhysicsAll))
      {
        m_body.isKinematic = true;
        m_body.useGravity = false;
        yield break;
      }

      m_body.isKinematic = false;

      /*
       * Ownership affects useGravity, so explicitly reevaluate it after the body
       * becomes dynamic instead of waiting for some unrelated state change.
       *
       * Force UpdateGravity to re-evaluate rather than allowing its cached state
       * to early-out.
       */
      _prevGravity = !m_body.useGravity;
      UpdateGravity();
    }

  #endregion

    /// <summary>
    /// If moder power is enabled
    /// </summary>
    /// <returns></returns>
    public bool IsWindControllActive()
    {
      if (OnboardController == null) return false;
      if (lastUpdateWindControlStatus < 2f)
      {
        lastUpdateWindControlStatus += Time.fixedDeltaTime;
        return m_cachedWindControlStatus;
      }

      foreach (var player in OnboardController.m_localPlayers)
        if (player.GetSEMan()
            .HaveStatusAttribute(StatusEffect.StatusAttribute.SailingPower))
        {
          m_cachedWindControlStatus = true;
          return m_cachedWindControlStatus;
        }

      m_cachedWindControlStatus = false;
      return m_cachedWindControlStatus;
    }

    /// <summary>
    ///   Todo may need to cache this as this can be called a lot of times.
    /// </summary>
    /// <returns></returns>
    private long GetUser()
    {
      if (!m_nview) return 0L;
      return !m_nview.IsValid()
        ? 0L
        : m_nview.GetZDO().GetLong(ZDOVars.s_user);
    }

  #region IVehicleSharedProperties

    public VehiclePiecesController? PiecesController { get; set; }
    public VehicleMovementController? MovementController { get; set; }
    public VehicleConfigSyncComponent? VehicleConfigSync { get; set; }
    public VehicleOnboardController? OnboardController { get; set; }
    public global::Zolantris.ModUtils.Interfaces.ILandVehicleController? LandMovementController { get; set; }
    public VehicleManager Manager { get; set; }

    public ZNetView? m_nview { get; set; }
    public ZDO? m_zdo { get; set; }
    public bool IsControllerValid => Manager.IsControllerValid;

    public bool IsInitialized => Manager.IsInitialized;

    public bool IsDestroying => Manager.IsDestroying;

  #endregion
  }