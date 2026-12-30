using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.EdgeClimb;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Components;

/// <summary>
/// Per-player vehicle convex-hull edge grab and 360-degree perimeter climbing controller.
/// Handles local climbing, smooth top-edge deck mantling, procedural 4-limb IK via
/// <see cref="IAnimatorHandler"/>, <see cref="ZSyncAnimation"/> motion parameters,
/// and throttled/delta-compressed <c>RPC_EdgeClimb_SyncState</c> multiplayer animation sync.
/// </summary>
public class VehicleEdgeClimbComponent : MonoBehaviour, IAnimatorHandler
{
  public const string RpcSyncStateName = "RPC_EdgeClimb_SyncState";
  public const string AttachPointObjectName = "ValheimVehicles_EdgeClimbAttachPoint";
  public const string HoverTargetObjectName = "ValheimVehicles_EdgeClimbHoverTarget";

  private const string AnimInWaterParam = "inWater";
  private const string AnimOnGroundParam = "onGround";
  private const string AnimForwardSpeedParam = "forward_speed";
  private const string AnimSidewaySpeedParam = "sideway_speed";

  private readonly List<MeshCollider> _hullCheckBuffer = new(8);

  private Player? _player;
  private bool _rpcRegistered;

  // Dynamic attach point parented to target vehicle hull transform
  private GameObject? _attachPointObj;
  private Transform? _attachPointTransform;

  // Reusable per-player fallback hover target for FindHoverObject
  private GameObject? _hoverTargetObj;
  private VehicleEdgeGrabHoverTarget? _hoverTarget;

  // Local climb state
  private VehicleManager? _activeVehicle;
  private Vector3 _localPoint;
  private Vector3 _localNormal = Vector3.forward;
  private Vector2 _currentMoveInput;
  private bool _isSprinting;
  private int _trackedHullColliderCount;
  private float _lastDetachTime = -100f;

  // Saved Rigidbody state for jitter-free kinematic sync during climbing & vaulting
  private bool _hasSavedBodyState;
  private bool _savedOriginalIsKinematic;
  private bool _savedOriginalUseGravity;
  private RigidbodyInterpolation _savedOriginalInterpolation;

  // Vault interpolation state
  private Vector3 _vaultStartLocal;
  private Vector3 _vaultTargetDeckLocal;
  private float _vaultElapsed;
  private float _vaultDuration = 0.30f;

  // IK state
  private EdgeClimbIKState _ikState;
  private float _pendingIkTravelDelta;

  // Multiplayer RPC send state
  private EdgeClimbSyncPayload _lastSentPayload;
  private bool _hasSentSyncPayload;
  private float _timeSinceLastSyncSend;

  // Multiplayer remote simulation state
  private bool _isRemoteSimulating;
  private VehicleManager? _remoteVehicle;
  private EdgeClimbSyncPayload _remotePayload;
  private float _remoteTimeSinceLastPacket;
  private float _remoteVaultElapsed;

  public ConvexHullSurfaceSampler Sampler { get; } = new();
  public EdgeClimbState CurrentState { get; private set; } = EdgeClimbState.Idle;
  public EdgeClimbSurfaceMode CurrentSurfaceMode { get; private set; } = EdgeClimbSurfaceMode.ConvexHull;
  public VehicleManager? ActiveVehicle => _activeVehicle;
  public Transform? AttachPoint => _attachPointTransform;
  public bool IsLocalClimbing => CurrentState != EdgeClimbState.Idle;
  public bool IsRemoteSimulating => _isRemoteSimulating;
  public float LastDetachTime => _lastDetachTime;

  private void Awake()
  {
    _player = GetComponent<Player>();
    EnsureRpcRegistered();
  }

  private void Start()
  {
    if (_player == null)
    {
      _player = GetComponent<Player>();
    }

    EnsureRpcRegistered();
  }

  private void OnDisable()
  {
    if (CurrentState != EdgeClimbState.Idle)
    {
      StopClimb(callAttachStop: false);
    }

    if (_isRemoteSimulating)
    {
      StopRemoteSimulation();
    }
  }

  private void OnDestroy()
  {
    if (CurrentState != EdgeClimbState.Idle)
    {
      StopClimb(callAttachStop: false);
    }

    if (_isRemoteSimulating)
    {
      StopRemoteSimulation();
    }

    if (_attachPointObj != null)
    {
      Destroy(_attachPointObj);
      _attachPointObj = null;
      _attachPointTransform = null;
    }

    if (_hoverTargetObj != null)
    {
      Destroy(_hoverTargetObj);
      _hoverTargetObj = null;
      _hoverTarget = null;
    }
  }

  private void FixedUpdate()
  {
    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return;
    }

    if (!_rpcRegistered && _player != null)
    {
      EnsureRpcRegistered();
    }

    var dt = Time.fixedDeltaTime;
    if (CurrentState == EdgeClimbState.Vaulting)
    {
      UpdateVault(dt);
      SyncLocalKinematicBodyFixedUpdate();
    }
    else if (CurrentState == EdgeClimbState.Climbing)
    {
      SyncLocalKinematicBodyFixedUpdate();
      TrySendSyncState(dt, forceImmediate: false);
    }
    else if (_isRemoteSimulating)
    {
      UpdateRemoteSimulation(dt);
    }
  }

  private void LateUpdate()
  {
    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return;
    }

    if (CurrentState != EdgeClimbState.Idle)
    {
      PinLocalPlayerRenderTransformLateUpdate();
    }
    else if (_isRemoteSimulating)
    {
      PinRemotePlayerRenderTransformLateUpdate();
    }
  }

  public static VehicleEdgeClimbComponent? GetForPlayer(Player? player)
  {
    return player != null ? player.GetComponent<VehicleEdgeClimbComponent>() : null;
  }

  public static bool IsPlayerClimbing(Player? player)
  {
    var comp = GetForPlayer(player);
    return comp != null && comp.CurrentState != EdgeClimbState.Idle;
  }

  public static bool TryGetActivePiecesController(Player? player, out VehiclePiecesController? piecesController)
  {
    piecesController = null;
    var comp = GetForPlayer(player);
    if (comp == null || !comp.IsLocalClimbing || comp.ActiveVehicle == null)
    {
      return false;
    }

    piecesController = comp.ActiveVehicle.PiecesController;
    return piecesController != null;
  }

  public bool IsOwnedAttachPoint(Transform? attachPoint)
  {
    return attachPoint != null && _attachPointTransform != null && attachPoint == _attachPointTransform;
  }

  public VehicleEdgeGrabHoverTarget GetOrCreateHoverTarget()
  {
    if (_hoverTarget != null && _hoverTargetObj != null)
    {
      return _hoverTarget;
    }

    _hoverTargetObj = new GameObject(HoverTargetObjectName);
    _hoverTarget = _hoverTargetObj.AddComponent<VehicleEdgeGrabHoverTarget>();
    return _hoverTarget;
  }

  public bool CanEvaluateHoverForPlayer(Player? player, out EdgeClimbConfigSnapshot config)
  {
    config = EdgeClimbConfig.CreateSnapshot();
    if (player == null || !config.Enabled || CurrentState != EdgeClimbState.Idle)
    {
      return false;
    }

    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return false;
    }

    if (!player.IsSwimming() || player.IsDead() || player.IsAttached() ||
        player.IsSitting() || player.InDodge() || IsUiBlockingInput())
    {
      return false;
    }

    return Time.time - _lastDetachTime >= config.RegrabCooldownSeconds;
  }

  public bool TryStartClimbFromInteract(
    Player player,
    VehicleManager vehicle,
    EdgeClimbSurfaceSample fallbackSample)
  {
    if (player == null || vehicle == null || CurrentState != EdgeClimbState.Idle)
    {
      return false;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    var chestWorldPos = player.transform.position + Vector3.up * config.PlayerChestOffset;
    EdgeClimbSurfaceSample sample;
    if (!Sampler.SampleNearestSurface(vehicle, chestWorldPos, out sample))
    {
      if (!fallbackSample.IsValid)
      {
        return false;
      }

      sample = fallbackSample;
    }
    else if (!EdgeClimbSurfaceCore.IsClimbableNormal(
               sample.LocalNormal,
               config.MinClimbableNormalUpDot,
               config.MaxClimbableNormalUpDot))
    {
      var playerCollider = player.GetComponent<Collider>();
      if (Sampler.SampleNearestPieceSurface(
            vehicle,
            chestWorldPos,
            config.DetectDistance,
            playerCollider,
            out var pieceSample) &&
          EdgeClimbSurfaceCore.IsClimbableNormal(
            pieceSample.LocalNormal,
            config.MinClimbableNormalUpDot,
            config.MaxClimbableNormalUpDot))
      {
        sample = pieceSample;
      }
      else if (fallbackSample.IsValid)
      {
        sample = fallbackSample;
      }
    }

    var relSpeed = (ConvexHullSurfaceSampler.GetVehicleVelocity(vehicle) - GetPlayerVelocity(player)).magnitude;
    var canGrab = EdgeClimbSurfaceCore.CanInitiateGrab(
      config.Enabled,
      player.IsSwimming(),
      hasCompetingInteractionHandler: false,
      player.IsDead(),
      player.IsAttached(),
      player.IsSitting(),
      player.InDodge(),
      IsUiBlockingInput(),
      Time.time - _lastDetachTime,
      config.RegrabCooldownSeconds,
      sample.Distance,
      config.DetectDistance,
      sample.LocalNormal,
      config.MinClimbableNormalUpDot,
      config.MaxClimbableNormalUpDot,
      relSpeed,
      config.MaxRelativeGrabSpeed);

    if (!canGrab)
    {
      return false;
    }

    return TryStartClimb(player, vehicle, sample, config);
  }

  public bool TryStartClimb(
    Player player,
    VehicleManager vehicle,
    EdgeClimbSurfaceSample sample,
    EdgeClimbConfigSnapshot config)
  {
    if (player == null || !sample.IsValid || !ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vehicle))
    {
      return false;
    }

    var hullParent = ConvexHullSurfaceSampler.GetHullParentTransform(vehicle);
    if (hullParent == null)
    {
      return false;
    }

    _player = player;
    EnsureRpcRegistered();
    EnsureAttachPointObject();

    _attachPointTransform!.SetParent(hullParent, false);
    _localPoint = sample.LocalPoint;
    _localNormal = EdgeClimbSurfaceCore.TryNormalize(sample.LocalNormal, out var norm)
      ? norm
      : Vector3.forward;
    _attachPointTransform.localPosition = EdgeClimbSurfaceCore.ComputeStandOffPosition(
      _localPoint,
      _localNormal,
      config.PlayerHullStandOff);
    _attachPointTransform.localRotation = EdgeClimbSurfaceCore.ComputeFacingRotation(_localNormal);

    _activeVehicle = vehicle;
    _trackedHullColliderCount = Sampler.CollectHullColliders(vehicle, _hullCheckBuffer);
    _currentMoveInput = Vector2.zero;
    _isSprinting = false;
    CurrentSurfaceMode = EdgeClimbSurfaceMode.ConvexHull;
    _pendingIkTravelDelta = 0f;
    EdgeClimbIKCore.Reset(ref _ikState);

    CurrentState = EdgeClimbState.Climbing;
    player.AttachStart(_attachPointTransform, null, true, false, false, "Movement", Vector3.zero);
    ApplyKinematicClimbBodyState(player);
    PinLocalPlayerRenderTransformLateUpdate();
    RegisterAnimatorHandler(player);
    UpdateZSyncAnimation(player, Vector2.zero, isClimbing: true);

    TrySendSyncState(0f, forceImmediate: true);
    return true;
  }

  public bool HandleClimbControls(
    Vector3 movedir,
    bool block,
    bool jump,
    bool crouch,
    bool run,
    float deltaTime)
  {
    if (CurrentState == EdgeClimbState.Idle)
    {
      return false;
    }

    if (CurrentState == EdgeClimbState.Vaulting)
    {
      return true;
    }

    if (_player == null || _activeVehicle == null ||
        !ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(_activeVehicle))
    {
      StopClimb(callAttachStop: true);
      return true;
    }

    var hullParent = ConvexHullSurfaceSampler.GetHullParentTransform(_activeVehicle);
    if (hullParent == null)
    {
      StopClimb(callAttachStop: true);
      return true;
    }

    var config = EdgeClimbConfig.CreateSnapshot();

    // Verify convex hull integrity if pieces were added/removed mid-climb.
    if (!EnsureHullValidMidClimb(hullParent, config))
    {
      StopClimb(callAttachStop: true);
      return true;
    }

    // Intentional drop / release
    if (crouch || block)
    {
      StopClimb(callAttachStop: true);
      return true;
    }

    var localHullBounds = _activeVehicle.PiecesController.convexHullComponent.GetConvexHullBounds(true);
    var playerCollider = _player.GetComponent<Collider>();
    var previousSurfaceMode = CurrentSurfaceMode;
    CurrentSurfaceMode = EdgeClimbMovementCore.ResolveSurfaceMode(config.EnablePieceSurfaceClimbMode, run);
    var isPieceMode = CurrentSurfaceMode == EdgeClimbSurfaceMode.PieceSurface;
    var isSprinting = !isPieceMode && run;

    // Immediately snap onto the new surface when toggling Shift between Hull Edge and Piece Climb
    if (CurrentSurfaceMode != previousSurfaceMode)
    {
      var currentWorld = hullParent.TransformPoint(_localPoint);
      var outwardHintWorld = hullParent.TransformDirection(_localNormal);
      var transitionRadius = Mathf.Max(config.PieceSearchRadius, 2.0f);
      // When returning to ConvexHull mode from a recessed piece inside the hull, query from
      // outside along the outward normal so MeshCollider.ClosestPoint hits the outer hull shell.
      var transitionQueryWorld = isPieceMode
        ? currentWorld
        : currentWorld + outwardHintWorld * transitionRadius;
      if (SampleTargetSurfaceWithRadius(
            isPieceMode,
            transitionQueryWorld,
            transitionRadius,
            playerCollider,
            outwardHintWorld,
            out var modeSnapSample) &&
          EdgeClimbSurfaceCore.IsClimbableNormal(
            modeSnapSample.LocalNormal,
            config.MinClimbableNormalUpDot,
            config.MaxClimbableNormalUpDot))
      {
        _localPoint = modeSnapSample.LocalPoint;
        _localNormal = modeSnapSample.LocalNormal;
      }
    }

    // Jump: entrance vault (piece mode) -> top-edge vault -> directional jump exit (Forward+Jump hops inward, Back+Jump kicks off into sea)
    if (jump)
    {
      if (isPieceMode &&
          Sampler.TryFindPieceEntranceLanding(
            _activeVehicle,
            _localPoint,
            _localNormal,
            config.PieceEntranceProbeDepth,
            config.VaultProbeHeight,
            playerCollider,
            out var jumpEntranceDeckLocal))
      {
        BeginVaultToDeck(jumpEntranceDeckLocal, config);
        return true;
      }

      if (movedir.z >= -0.1f)
      {
        var jumpVaultDecision = EdgeClimbVaultCore.EvaluateTopEdge(
          _localPoint,
          _localNormal,
          _localNormal,
          localHullBounds,
          movedir.z,
          jumpPressed: true,
          verticalProgressRatio: 0f,
          in config);

        if (jumpVaultDecision.ShouldAttemptVault &&
            TryBeginVault(hullParent, jumpVaultDecision, config))
        {
          return true;
        }
      }

      var worldNormal = hullParent.TransformDirection(_localNormal);
      var hasCamForJump = GameCamera.instance != null;
      var camForwardWorld = hasCamForJump ? GameCamera.instance.transform.forward : Vector3.zero;
      var exitJumpVel = EdgeClimbMovementCore.ResolveJumpExitVelocity(
        movedir.z,
        worldNormal,
        camForwardWorld,
        hasCamForJump,
        in config,
        out _) + ConvexHullSurfaceSampler.GetVehicleVelocity(_activeVehicle);
      StopClimb(callAttachStop: true, exitWorldVelocity: exitJumpVel);
      return true;
    }

    var rawInput = new Vector2(movedir.x, movedir.z);
    var hasCamera = GameCamera.instance != null;
    var cameraRightLocal = hasCamera
      ? hullParent.InverseTransformDirection(GameCamera.instance.transform.right)
      : Vector3.zero;

    var stepRequest = new EdgeClimbStepRequest
    {
      CurrentLocalPoint = _localPoint,
      CurrentLocalNormal = _localNormal,
      MoveInput = rawInput,
      CameraRightLocal = cameraRightLocal,
      HasCameraRight = hasCamera,
      IsSprinting = isSprinting,
      DeltaTime = deltaTime
    };

    var plan = EdgeClimbMovementCore.ComputeStepPlan(in stepRequest, in config);
    _currentMoveInput = plan.ResolvedInput;
    _isSprinting = isSprinting;

    if (plan.HasMovement)
    {
      // In piece-surface mode, climbing forward/up into an open doorway or entrance vaults smoothly inside!
      if (EdgeClimbVaultCore.ShouldProbePieceEntrance(CurrentSurfaceMode, plan.ResolvedInput.y, jumpPressed: false) &&
          Sampler.TryFindPieceEntranceLanding(
            _activeVehicle,
            _localPoint,
            _localNormal,
            config.PieceEntranceProbeDepth,
            config.VaultProbeHeight,
            playerCollider,
            out var entranceDeckLocal))
      {
        BeginVaultToDeck(entranceDeckLocal, config);
        return true;
      }

      var candidateWorld = hullParent.TransformPoint(plan.CandidateLocalPoint);
      var outwardHintWorld = hullParent.TransformDirection(_localNormal);

      if (SampleTargetSurface(isPieceMode, candidateWorld, config, playerCollider, outwardHintWorld, out var nextSample))
      {
        var projectedTravel = (nextSample.LocalPoint - _localPoint).magnitude;

        // Corner-wrap inset probe so 90-degree corners (both hull corners and piece faces) wrap seamlessly
        if (EdgeClimbMovementCore.ShouldTriggerCornerWrap(
              plan.RequestedTravelDistance,
              projectedTravel,
              plan.ResolvedInput.x,
              config.CornerWrapMinTravelRatio))
        {
          var wrapProbeWorld = hullParent.TransformPoint(plan.CornerWrapProbeLocalPoint);
          if (SampleTargetSurface(isPieceMode, wrapProbeWorld, config, playerCollider, outwardHintWorld, out var wrapSample))
          {
            var wrapTravel = (wrapSample.LocalPoint - _localPoint).magnitude;
            var normalChanged = Vector3.Dot(wrapSample.LocalNormal, _localNormal) < 0.96f;
            if (wrapTravel > projectedTravel || normalChanged)
            {
              nextSample = wrapSample;
              projectedTravel = wrapTravel;
            }
          }
        }

        // Upward seam-wrap / step-up probe: if climbing upward stalls at a horizontal seam or
        // hits a flat piece lip, probe slightly higher & outward to transition onto the piece above.
        var verticalGain = nextSample.LocalPoint.y - _localPoint.y;
        var expectedVertical = Mathf.Max(0.0001f, plan.ResolvedInput.y * config.VerticalSpeed * (isSprinting ? config.RunSpeedMultiplier : 1f) * deltaTime);
        var verticalProgressRatio = plan.ResolvedInput.y > 0.1f ? verticalGain / expectedVertical : 1f;

        if (plan.ResolvedInput.y > 0.1f &&
            (EdgeClimbSurfaceCore.IsTopDeckNormal(nextSample.LocalNormal, config.MaxClimbableNormalUpDot) ||
             verticalProgressRatio < 0.35f))
        {
          var stepUpProbeLocal =
            plan.CandidateLocalPoint +
            plan.Frame.UpTangent * 0.35f +
            plan.Frame.Normal * 0.15f;
          var stepUpProbeWorld = hullParent.TransformPoint(stepUpProbeLocal);
          if (SampleTargetSurface(isPieceMode, stepUpProbeWorld, config, playerCollider, outwardHintWorld, out var upperSample) &&
              upperSample.LocalPoint.y > Mathf.Max(_localPoint.y, nextSample.LocalPoint.y) + 0.05f &&
              EdgeClimbSurfaceCore.IsClimbableNormal(
                upperSample.LocalNormal,
                config.MinClimbableNormalUpDot,
                config.MaxClimbableNormalUpDot))
          {
            nextSample = upperSample;
            verticalGain = nextSample.LocalPoint.y - _localPoint.y;
            verticalProgressRatio = verticalGain / expectedVertical;
          }
        }

        // Top-edge vault evaluation

        var vaultDecision = EdgeClimbVaultCore.EvaluateTopEdge(
          nextSample.LocalPoint,
          nextSample.LocalNormal,
          _localNormal,
          localHullBounds,
          plan.ResolvedInput.y,
          jumpPressed: false,
          verticalProgressRatio: verticalProgressRatio,
          in config);

        if (vaultDecision.ShouldAttemptVault)
        {
          if (TryBeginVault(hullParent, vaultDecision, config))
          {
            return true;
          }

          // Blocked headroom on top crest: keep player clamped at the edge so they can shimmy sideways
          if (vaultDecision.IsNormalCrest)
          {
            nextSample.LocalPoint.y = _localPoint.y;
            nextSample.LocalNormal = _localNormal;
          }
        }

        // Climbing downward onto the underside/keel face releases the player cleanly into water/ground
        var isUnderside = EdgeClimbSurfaceCore.IsUndersideNormal(nextSample.LocalNormal, config.MinClimbableNormalUpDot);
        if (isUnderside && plan.ResolvedInput.y < -0.1f)
        {
          StopClimb(callAttachStop: true);
          return true;
        }

        // Prevent climbing underneath the keel; allow climbable normals
        if (!isUnderside &&
            !EdgeClimbSurfaceCore.IsTopDeckNormal(nextSample.LocalNormal, config.MaxClimbableNormalUpDot))
        {
          var standOffLocal = EdgeClimbSurfaceCore.ComputeStandOffPosition(
            nextSample.LocalPoint,
            nextSample.LocalNormal,
            config.PlayerHullStandOff);
          var standOffWorld = hullParent.TransformPoint(standOffLocal);
          var nextWorldNormal = hullParent.TransformDirection(nextSample.LocalNormal);
          var targetClear = HasClimbStepClearance(standOffWorld, nextWorldNormal, hullParent.up);

          // Anti-stuck guard: if the player's current position is already clipped (e.g. near shallow
          // seabed or wall trim), allow stepping away instead of freezing movement in all directions.
          var canStep = targetClear;
          if (!canStep)
          {
            var currentStandOffLocal = EdgeClimbSurfaceCore.ComputeStandOffPosition(
              _localPoint,
              _localNormal,
              config.PlayerHullStandOff);
            var currentStandOffWorld = hullParent.TransformPoint(currentStandOffLocal);
            var currentWorldNormal = hullParent.TransformDirection(_localNormal);
            canStep = !HasClimbStepClearance(currentStandOffWorld, currentWorldNormal, hullParent.up);
          }

          if (canStep)
          {
            var actualDelta = (nextSample.LocalPoint - _localPoint).magnitude;
            _localPoint = nextSample.LocalPoint;
            _localNormal = nextSample.LocalNormal;
            _pendingIkTravelDelta += actualDelta;
          }
        }
      }

      // Check bottom edge / water submersion release when climbing downward
      var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
      var playerWorldY = _player.transform.position.y;
      var isUnderwaterEnabled = WaterZoneServiceRegistry.Current.IsUnderwaterAccessEnabled;
      if (EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(
            _localPoint.y,
            localHullBounds,
            playerWorldY,
            waterLevel,
            isUnderwaterEnabled,
            plan.ResolvedInput.y,
            in config))
      {
        StopClimb(callAttachStop: true);
        return true;
      }
    }

    if (_attachPointTransform != null)
    {
      _attachPointTransform.localPosition = EdgeClimbSurfaceCore.ComputeStandOffPosition(
        _localPoint,
        _localNormal,
        config.PlayerHullStandOff);
      _attachPointTransform.localRotation = EdgeClimbSurfaceCore.SmoothFacingRotation(
        _attachPointTransform.localRotation,
        _localNormal,
        config.FacingTurnSpeedDegPerSec,
        deltaTime);
    }

    UpdateZSyncAnimation(_player, _currentMoveInput, isClimbing: true);
    TrySendSyncState(deltaTime, forceImmediate: false);
    return true;
  }

  public void UpdateVault(float deltaTime)
  {
    if (CurrentState != EdgeClimbState.Vaulting)
    {
      return;
    }

    if (_player == null || _activeVehicle == null || _attachPointTransform == null)
    {
      StopClimb(callAttachStop: true);
      return;
    }

    _vaultElapsed += Mathf.Max(0f, deltaTime);
    var normalizedTime = _vaultDuration > 0.001f ? Mathf.Clamp01(_vaultElapsed / _vaultDuration) : 1f;
    _attachPointTransform.localPosition = EdgeClimbVaultCore.EvaluateVaultArc(
      _vaultStartLocal,
      _vaultTargetDeckLocal,
      normalizedTime);

    TrySendSyncState(deltaTime, forceImmediate: false);

    if (normalizedTime >= 1f)
    {
      CompleteVault();
    }
  }

  public void HandleIncomingDamage(float totalDamage)
  {
    if (CurrentState == EdgeClimbState.Idle)
    {
      return;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    if (EdgeClimbVaultCore.ShouldCancelFromDamage(
          config.CancelOnDamage,
          totalDamage,
          config.CancelDamageThreshold))
    {
      StopClimb(callAttachStop: true);
    }
  }

  public void StopClimb(bool callAttachStop, Vector3? exitWorldVelocity = null)
  {
    var wasActive = CurrentState != EdgeClimbState.Idle;
    var player = _player;
    CurrentState = EdgeClimbState.Idle;
    CurrentSurfaceMode = EdgeClimbSurfaceMode.ConvexHull;
    _activeVehicle = null;
    _currentMoveInput = Vector2.zero;
    _isSprinting = false;
    _pendingIkTravelDelta = 0f;
    EdgeClimbIKCore.Reset(ref _ikState);

    if (wasActive)
    {
      _lastDetachTime = Time.time;
    }

    if (player != null)
    {
      UnregisterAndZeroAnimatorIK(player);
      UpdateZSyncAnimation(player, Vector2.zero, isClimbing: false);

      if (wasActive)
      {
        TrySendSyncState(0f, forceImmediate: true);
      }

      if (callAttachStop && player.IsAttached())
      {
        player.AttachStop();
      }

      RestoreBodyStateAfterClimb(player, exitWorldVelocity);
    }

    if (_attachPointTransform != null)
    {
      _attachPointTransform.SetParent(null, false);
    }
  }

  public void OnPlayerAttachStop()
  {
    if (CurrentState != EdgeClimbState.Idle)
    {
      StopClimb(callAttachStop: false);
    }
  }

  public void UpdateIK(Animator animator)
  {
    if (animator == null)
    {
      return;
    }

    VehicleManager? targetVehicle;
    EdgeClimbState state;
    Vector3 localPoint;
    Vector3 localNormal;
    Vector2 moveInput;
    float travelDelta;
    float vaultNormTime;

    if (CurrentState != EdgeClimbState.Idle)
    {
      targetVehicle = _activeVehicle;
      state = CurrentState;
      localPoint = _localPoint;
      localNormal = _localNormal;
      moveInput = _currentMoveInput;
      travelDelta = _pendingIkTravelDelta;
      _pendingIkTravelDelta = 0f;
      vaultNormTime = _vaultDuration > 0.001f ? Mathf.Clamp01(_vaultElapsed / _vaultDuration) : 0f;
    }
    else if (_isRemoteSimulating)
    {
      targetVehicle = _remoteVehicle;
      state = _remotePayload.State;
      localPoint = _remotePayload.LocalPoint;
      localNormal = _remotePayload.LocalNormal;
      moveInput = _remotePayload.MoveInput;
      travelDelta = _pendingIkTravelDelta;
      _pendingIkTravelDelta = 0f;
      vaultNormTime = _vaultDuration > 0.001f ? Mathf.Clamp01(_remoteVaultElapsed / _vaultDuration) : 0f;
    }
    else
    {
      ZeroAnimatorIK(animator);
      return;
    }

    var hullParent = ConvexHullSurfaceSampler.GetHullParentTransform(targetVehicle);
    if (hullParent == null)
    {
      ZeroAnimatorIK(animator);
      return;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    var pose = EdgeClimbIKCore.AdvanceAndComputePose(
      ref _ikState,
      state,
      localPoint,
      localNormal,
      moveInput,
      travelDelta,
      vaultNormTime,
      config.IKStrideDistance);

    if (!pose.IsActive)
    {
      ZeroAnimatorIK(animator);
      return;
    }

    animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, pose.HandWeight);
    animator.SetIKPosition(AvatarIKGoal.LeftHand, hullParent.TransformPoint(pose.LeftHandLocal));
    animator.SetIKPositionWeight(AvatarIKGoal.RightHand, pose.HandWeight);
    animator.SetIKPosition(AvatarIKGoal.RightHand, hullParent.TransformPoint(pose.RightHandLocal));
    animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, pose.FootWeight);
    animator.SetIKPosition(AvatarIKGoal.LeftFoot, hullParent.TransformPoint(pose.LeftFootLocal));
    animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, pose.FootWeight);
    animator.SetIKPosition(AvatarIKGoal.RightFoot, hullParent.TransformPoint(pose.RightFootLocal));
  }

  public void RPC_EdgeClimb_SyncState(long sender, ZPackage? pkg)
  {
    if (pkg == null)
    {
      return;
    }

    if (_player == null)
    {
      _player = GetComponent<Player>();
    }

    if (_player == null)
    {
      return;
    }

    if (_player.m_nview != null && _player.m_nview.IsValid() && _player.m_nview.IsOwner())
    {
      return;
    }

    var bytes = pkg.ReadByteArray();
    if (!EdgeClimbSyncCore.TryDeserializePayload(bytes, out var payload))
    {
      return;
    }

    ApplyRemoteSyncPayload(payload);
  }

  internal void ApplyRemoteSyncPayload(EdgeClimbSyncPayload payload)
  {
    if (payload.State == EdgeClimbState.Idle)
    {
      StopRemoteSimulation();
      return;
    }

    var vehicle = VehicleManager.GetVehicle(payload.VehiclePersistentId);
    if (vehicle == null || !ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vehicle))
    {
      StopRemoteSimulation();
      return;
    }

    var wasVaulting = _isRemoteSimulating && _remotePayload.State == EdgeClimbState.Vaulting;
    _isRemoteSimulating = true;
    _remoteVehicle = vehicle;
    _remotePayload = payload;
    _remoteTimeSinceLastPacket = 0f;
    if (payload.State == EdgeClimbState.Vaulting && !wasVaulting)
    {
      _remoteVaultElapsed = 0f;
    }

    if (_player != null)
    {
      RegisterAnimatorHandler(_player);
      UpdateRemoteAnimator(_player, payload.MoveInput, isClimbing: true);
    }
  }

  internal void UpdateRemoteSimulation(float deltaTime)
  {
    if (!_isRemoteSimulating)
    {
      return;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    _remoteTimeSinceLastPacket += Mathf.Max(0f, deltaTime);

    if (_remoteVehicle == null ||
        !ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(_remoteVehicle) ||
        EdgeClimbSyncCore.IsRemoteSyncTimedOut(
          _remoteTimeSinceLastPacket,
          config.RemoteSyncTimeoutSeconds,
          _remotePayload.State))
    {
      StopRemoteSimulation();
      return;
    }

    if (_remotePayload.State == EdgeClimbState.Vaulting)
    {
      _remoteVaultElapsed += Mathf.Max(0f, deltaTime);
      return;
    }

    var travel = EdgeClimbSyncCore.StepRemoteSimulation(ref _remotePayload, in config, deltaTime);
    _pendingIkTravelDelta += travel;
    if (_player != null)
    {
      UpdateRemoteAnimator(_player, _remotePayload.MoveInput, isClimbing: true);
    }
  }

  internal void StopRemoteSimulation()
  {
    _isRemoteSimulating = false;
    _remoteVehicle = null;
    _remotePayload = default;
    _remoteTimeSinceLastPacket = 0f;
    _remoteVaultElapsed = 0f;
    _pendingIkTravelDelta = 0f;
    EdgeClimbIKCore.Reset(ref _ikState);

    if (_player != null)
    {
      UnregisterAndZeroAnimatorIK(_player);
      UpdateRemoteAnimator(_player, Vector2.zero, isClimbing: false);
    }
  }

  private bool TryBeginVault(
    Transform hullParent,
    EdgeClimbVaultDecision decision,
    EdgeClimbConfigSnapshot config)
  {
    var playerCollider = _player != null ? _player.GetComponent<Collider>() : null;
    if (!Sampler.TryFindSafeDeckLanding(
          _activeVehicle,
          _localPoint,
          decision.InwardLocalDir,
          config.VaultInwardOffset,
          config.VaultFallbackInwardOffset,
          config.VaultProbeHeight,
          playerCollider,
          out var deckLocalPoint))
    {
      return false;
    }

    BeginVaultToDeck(deckLocalPoint, config);
    return true;
  }

  private void BeginVaultToDeck(Vector3 deckLocalPoint, EdgeClimbConfigSnapshot config)
  {
    _vaultStartLocal = _attachPointTransform != null
      ? _attachPointTransform.localPosition
      : EdgeClimbSurfaceCore.ComputeStandOffPosition(_localPoint, _localNormal, config.PlayerHullStandOff);
    _vaultTargetDeckLocal = deckLocalPoint;
    _vaultElapsed = 0f;
    _vaultDuration = Mathf.Max(0.05f, config.VaultDurationSeconds);
    _currentMoveInput = Vector2.up;
    CurrentState = EdgeClimbState.Vaulting;

    TrySendSyncState(0f, forceImmediate: true);
  }

  private bool SampleTargetSurface(
    bool isPieceMode,
    Vector3 queryWorldPos,
    EdgeClimbConfigSnapshot config,
    Collider? ignorePlayerCollider,
    Vector3 outwardHintWorld,
    out EdgeClimbSurfaceSample sample)
  {
    return SampleTargetSurfaceWithRadius(
      isPieceMode,
      queryWorldPos,
      config.PieceSearchRadius,
      ignorePlayerCollider,
      outwardHintWorld,
      out sample);
  }

  private bool SampleTargetSurfaceWithRadius(
    bool isPieceMode,
    Vector3 queryWorldPos,
    float pieceSearchRadius,
    Collider? ignorePlayerCollider,
    Vector3 outwardHintWorld,
    out EdgeClimbSurfaceSample sample)
  {
    if (isPieceMode &&
        Sampler.SampleNearestPieceSurface(
          _activeVehicle,
          queryWorldPos,
          pieceSearchRadius,
          ignorePlayerCollider,
          out sample,
          outwardHintWorld))
    {
      return true;
    }

    return Sampler.SampleNearestSurface(_activeVehicle, queryWorldPos, out sample, outwardHintWorld);
  }

  private static bool HasClimbStepClearance(Vector3 standOffWorld, Vector3 outwardWorldNormal, Vector3 vehicleUp)
  {
    var probePos = standOffWorld + outwardWorldNormal * 0.08f + vehicleUp * 0.20f;
    return ConvexHullSurfaceSampler.HasCapsuleClearance(
      probePos,
      vehicleUp,
      0.22f,
      1.45f,
      LayerHelpers.GroundLayers);
  }

  private void ApplyKinematicClimbBodyState(Player player)
  {
    var body = player.m_body;
    if (body == null)
    {
      return;
    }

    if (!_hasSavedBodyState)
    {
      _savedOriginalIsKinematic = body.isKinematic;
      _savedOriginalUseGravity = body.useGravity;
      _savedOriginalInterpolation = body.interpolation;
      _hasSavedBodyState = true;
    }

    if (!body.isKinematic)
    {
      body.linearVelocity = Vector3.zero;
      body.angularVelocity = Vector3.zero;
    }

    body.useGravity = false;
    body.isKinematic = true;
    body.interpolation = RigidbodyInterpolation.None;
  }

  private void RestoreBodyStateAfterClimb(Player player, Vector3? exitWorldVelocity)
  {
    var body = player.m_body;
    if (body == null)
    {
      _hasSavedBodyState = false;
      return;
    }

    if (_hasSavedBodyState)
    {
      body.isKinematic = _savedOriginalIsKinematic;
      body.useGravity = _savedOriginalUseGravity;
      body.interpolation = _savedOriginalInterpolation;
      _hasSavedBodyState = false;
    }

    if (exitWorldVelocity.HasValue && !body.isKinematic)
    {
      body.linearVelocity = exitWorldVelocity.Value;
    }
  }

  internal void SyncLocalKinematicBodyFixedUpdate()
  {
    if (CurrentState == EdgeClimbState.Idle || _player == null || _attachPointTransform == null)
    {
      return;
    }

    var body = _player.m_body;
    if (body == null)
    {
      return;
    }

    body.useGravity = false;
    body.isKinematic = true;
    body.interpolation = RigidbodyInterpolation.None;
    body.Move(_attachPointTransform.position, _attachPointTransform.rotation);
  }

  internal void PinLocalPlayerRenderTransformLateUpdate()
  {
    if (CurrentState == EdgeClimbState.Idle || _player == null || _attachPointTransform == null)
    {
      return;
    }

    _player.transform.SetPositionAndRotation(_attachPointTransform.position, _attachPointTransform.rotation);
  }

  internal void PinRemotePlayerRenderTransformLateUpdate()
  {
    if (!_isRemoteSimulating || _player == null || _remoteVehicle == null)
    {
      return;
    }

    var hullParent = ConvexHullSurfaceSampler.GetHullParentTransform(_remoteVehicle);
    if (hullParent == null)
    {
      return;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    var standOffLocal = EdgeClimbSurfaceCore.ComputeStandOffPosition(
      _remotePayload.LocalPoint,
      _remotePayload.LocalNormal,
      config.PlayerHullStandOff);
    var localRot = EdgeClimbSurfaceCore.ComputeFacingRotation(_remotePayload.LocalNormal);
    var worldPos = hullParent.TransformPoint(standOffLocal);
    var worldRot = hullParent.rotation * localRot;

    _player.transform.SetPositionAndRotation(worldPos, worldRot);
    UpdateRemoteAnimator(_player, _remotePayload.MoveInput, isClimbing: true);
  }

  private void CompleteVault()
  {
    var player = _player;
    var vehicle = _activeVehicle;
    var hullParent = ConvexHullSurfaceSampler.GetHullParentTransform(vehicle);
    var deckWorldPos = hullParent != null
      ? hullParent.TransformPoint(_vaultTargetDeckLocal)
      : (player != null ? player.transform.position : Vector3.zero);
    var vehicleVelocity = ConvexHullSurfaceSampler.GetVehicleVelocity(vehicle);

    StopClimb(callAttachStop: true, exitWorldVelocity: vehicleVelocity);

    if (player != null)
    {
      player.transform.position = deckWorldPos;
      if (vehicle != null && vehicle.PiecesController != null &&
          vehicle.PiecesController.OnboardController != null)
      {
        vehicle.PiecesController.OnboardController.AddPlayerToLocalShip(player);
      }
    }
  }

  private bool EnsureHullValidMidClimb(Transform hullParent, EdgeClimbConfigSnapshot config)
  {
    var currentCount = Sampler.CollectHullColliders(_activeVehicle, _hullCheckBuffer);
    if (currentCount == 0)
    {
      return false;
    }

    if (currentCount == _trackedHullColliderCount)
    {
      return true;
    }

    _trackedHullColliderCount = currentCount;
    var currentWorld = hullParent.TransformPoint(_localPoint);
    var hintWorld = hullParent.TransformDirection(_localNormal);
    if (!Sampler.SampleNearestSurface(_activeVehicle, currentWorld, out var resampled, hintWorld))
    {
      return false;
    }

    if (!EdgeClimbVaultCore.IsHullRebuildRecoveryValid(
          _localPoint,
          resampled.LocalPoint,
          config.MaxHullRebuildJumpDistance))
    {
      return false;
    }

    _localPoint = resampled.LocalPoint;
    _localNormal = resampled.LocalNormal;
    return true;
  }

  private void EnsureAttachPointObject()
  {
    if (_attachPointObj != null && _attachPointTransform != null)
    {
      return;
    }

    _attachPointObj = new GameObject(AttachPointObjectName);
    _attachPointTransform = _attachPointObj.transform;
  }

  private void EnsureRpcRegistered()
  {
    if (_rpcRegistered || _player == null)
    {
      return;
    }

    var nview = _player.m_nview;
    if (nview == null || !nview.IsValid())
    {
      return;
    }

    try
    {
      nview.Register<ZPackage>(RpcSyncStateName, RPC_EdgeClimb_SyncState);
      _rpcRegistered = true;
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"[EdgeClimb] Failed to register {RpcSyncStateName}: {e.Message}");
    }
  }

  private void TrySendSyncState(float deltaTime, bool forceImmediate)
  {
    if (_player == null)
    {
      return;
    }

    var nview = _player.m_nview;
    if (nview == null || !nview.IsValid() || !nview.IsOwner())
    {
      return;
    }

    EnsureRpcRegistered();
    _timeSinceLastSyncSend += Mathf.Max(0f, deltaTime);

    var payload = new EdgeClimbSyncPayload
    {
      State = CurrentState,
      SurfaceMode = CurrentSurfaceMode,
      VehiclePersistentId = _activeVehicle != null ? _activeVehicle.PersistentZdoId : 0,
      LocalPoint = _localPoint,
      LocalNormal = _localNormal,
      MoveInput = _currentMoveInput,
      IsSprinting = _isSprinting
    };

    if (!forceImmediate && !EdgeClimbSyncCore.ShouldSendUpdate(
          in _lastSentPayload,
          in payload,
          _hasSentSyncPayload,
          _timeSinceLastSyncSend))
    {
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(EdgeClimbSyncCore.SerializePayload(in payload));
    nview.InvokeRPC(ZNetView.Everybody, RpcSyncStateName, pkg);

    _lastSentPayload = payload;
    _hasSentSyncPayload = true;
    _timeSinceLastSyncSend = 0f;
  }

  private void RegisterAnimatorHandler(Player player)
  {
    var animator = ((Character)player).m_animator;
    if (animator != null)
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids[animator] = this;
    }
  }

  private void UnregisterAndZeroAnimatorIK(Player player)
  {
    var animator = ((Character)player).m_animator;
    if (animator == null)
    {
      return;
    }

    if (CharacterAnimEvent_Patch.m_animatedHumanoids.TryGetValue(animator, out var handler) &&
        ReferenceEquals(handler, this))
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(animator);
    }

    ZeroAnimatorIK(animator);
  }

  public static void ZeroAnimatorIK(Animator? animator)
  {
    if (animator == null)
    {
      return;
    }

    animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
    animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
    animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, 0f);
    animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, 0f);
    animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
    animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
    animator.SetIKRotationWeight(AvatarIKGoal.LeftFoot, 0f);
    animator.SetIKRotationWeight(AvatarIKGoal.RightFoot, 0f);
  }

  private static void UpdateZSyncAnimation(Player player, Vector2 moveInput, bool isClimbing)
  {
    var zanim = ((Character)player).m_zanim;
    if (zanim == null)
    {
      return;
    }

    if (isClimbing)
    {
      zanim.SetBool(AnimInWaterParam, false);
      zanim.SetBool(AnimOnGroundParam, true);
      zanim.SetFloat(AnimForwardSpeedParam, moveInput.y);
      zanim.SetFloat(AnimSidewaySpeedParam, moveInput.x);
    }
    else
    {
      zanim.SetFloat(AnimForwardSpeedParam, 0f);
      zanim.SetFloat(AnimSidewaySpeedParam, 0f);
    }
  }

  private static void UpdateRemoteAnimator(Player player, Vector2 moveInput, bool isClimbing)
  {
    var animator = ((Character)player).m_animator;
    if (animator == null)
    {
      return;
    }

    if (isClimbing)
    {
      animator.SetBool(AnimInWaterParam, false);
      animator.SetBool(AnimOnGroundParam, true);
      animator.SetFloat(AnimForwardSpeedParam, moveInput.y);
      animator.SetFloat(AnimSidewaySpeedParam, moveInput.x);
    }
    else
    {
      animator.SetFloat(AnimForwardSpeedParam, 0f);
      animator.SetFloat(AnimSidewaySpeedParam, 0f);
    }
  }

  private static Vector3 GetPlayerVelocity(Player player)
  {
    return player.m_body != null ? player.m_body.linearVelocity : Vector3.zero;
  }

  internal static bool IsUiBlockingInput()
  {
    if (Console.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible())
    {
      return true;
    }

    if (Chat.instance != null && Chat.instance.HasFocus())
    {
      return true;
    }

    return false;
  }
}
