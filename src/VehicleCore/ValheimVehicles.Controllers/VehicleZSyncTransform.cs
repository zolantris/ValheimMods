using System;
using System.Diagnostics;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Object = UnityEngine.Object;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Network transform synchronizer for WaterVehicles and LandVehicles.
/// <para>
/// The authoritative owner runs dynamic physics (<c>isKinematic = false</c>) and stamps
/// timestamped pose + velocity snapshots into the ZDO. Non-owner clients run strictly
/// kinematically (<c>isKinematic = true</c>, <c>RigidbodyInterpolation.Interpolate</c>) via
/// <see cref="VehicleClientSyncCore"/> (buffered Cubic Hermite interpolation) and move both
/// root and pieces Rigidbodies atomically via <c>Rigidbody.Move</c> with zero direct position
/// setters and zero <c>Physics.SyncTransforms()</c> flushes.
/// </para>
/// </summary>
public class VehicleZSyncTransform : MonoBehaviour, IMonoUpdater
{
  public bool m_syncPosition = true;
  public bool m_syncRotation = true;
  public bool m_syncScale;
  public bool m_syncBodyVelocity;
  public bool m_isKinematicBody;
  public bool m_useGravity = true;
  public float m_targetPosTimer;
  public uint m_posRevision = uint.MaxValue;
  private ushort _lastOwnerRevision = ushort.MaxValue;
  public int m_lastUpdateFrame = -1;
  public bool m_wasOwner;
  public ZNetView m_nview;
  public Rigidbody m_body;
  public Projectile m_projectile;
  public Vector3 m_positionCached = Vector3.zero;
  public Vector3 m_velocityCached = Vector3.zero;
  private bool _isReady = false;
  private float _lastDedicatedHandoffAttemptTime = -1f;
  private VehicleManager? _vehicleManager;
  private bool _railZsyncFallbackLogged;
  private readonly VehicleClientSyncCore _clientSyncCore = new();

  /// <summary>
  /// True while this <see cref="VehicleZSyncTransform"/> is atomically moving both the root
  /// <c>m_syncRigidbody</c> and <c>VehiclePiecesController.m_localRigidbody</c> on a non-owner
  /// peer, so <c>VehiclePiecesController.KinematicSync()</c> does not overwrite pieces with a
  /// stale previous-tick root pose.
  /// </summary>
  public bool IsManagingNonOwnerPiecesSync { get; private set; }

  internal VehicleClientSyncCore ClientSyncCore => _clientSyncCore;

  /// <summary>
  /// Optional monotonic tick provider (100ns ticks) for deterministic tests.
  /// Defaults to hardware-monotonic <see cref="Stopwatch"/> ticks so owner snapshot
  /// timestamps are 100% immune to Valheim's 2.0s <c>ZNet.RPC_NetTime</c> jumps.
  /// </summary>
  internal Func<long>? OwnerClockTicksProvider;

  private long GetMonotonicOwnerTicks()
  {
    if (OwnerClockTicksProvider != null)
    {
      return OwnerClockTicksProvider();
    }

    return (long)(Stopwatch.GetTimestamp() * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
  }

  private static bool IsDedicatedServer()
  {
    return VehicleServerOwnershipCore.IsDedicatedServer(
      ZNet.instance != null,
      ZNet.instance != null && ZNet.instance.IsDedicated());
  }

  private static bool ShouldSyncPhysicsOnAllClients()
  {
    return VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients != null &&
           VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value;
  }

  public void Awake()
  {
    TryInit();
  }

  public bool TryInit()
  {
    if (_isReady) return true;
    try
    {
      m_nview = GetComponentInParent<ZNetView>();
      m_body = GetComponentInParent<Rigidbody>();
      m_projectile = GetComponent<Projectile>();
      _vehicleManager = GetComponentInParent<VehicleManager>();
      if (m_nview == null || m_nview.GetZDO() == null || !m_nview.IsValid() || m_body == null)
      {
        _isReady = false;
        return false;
      }

      var zdo = m_nview.GetZDO();
      var isOwner = zdo.IsOwner();
      var shouldBeKinematic = VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
        IsDedicatedServer(),
        IsRailVehicle(),
        zdo.HasOwner(),
        isOwner,
        ShouldSyncPhysicsOnAllClients());

      if (shouldBeKinematic)
      {
        MakeBodyKinematicSafe(m_body, RigidbodyInterpolation.Interpolate);
        m_isKinematicBody = true;
        m_useGravity = false;
      }
      else
      {
        m_isKinematicBody = m_body.isKinematic;
        m_useGravity = m_body.useGravity;
      }

      m_wasOwner = isOwner;
      _isReady = true;

      return _isReady;
    }
    catch (Exception e)
    {
      LoggerProvider.LogDebugDebounced($"Exception in TryInit \n{e}");
      return false;
    }
  }

  public void OnEnable()
  {
    this.WaitForZNetView(() =>
    {
      TryInit();
    });
    ZSyncTransform.Instances.Add(this);
  }

  public void OnDisable()
  {
    _isReady = false;
    IsManagingNonOwnerPiecesSync = false;
    m_posRevision = uint.MaxValue;
    _lastOwnerRevision = ushort.MaxValue;
    _clientSyncCore.Reset();
    ZSyncTransform.Instances.Remove(this);
  }

  public Vector3 GetVelocity()
  {
    if (m_body != null)
      return m_body.linearVelocity;
    return m_projectile != null ? m_projectile.GetVelocity() : Vector3.zero;
  }

  public Vector3 GetPosition()
  {
    return !(bool)(Object)m_body ? transform.position : m_body.position;
  }

  private bool IsRailVehicle()
  {
    if (_vehicleManager != null && _vehicleManager.IsRailVehicle)
      return true;

    if (m_nview == null || !m_nview.IsValid())
      return false;

    var zdo = m_nview.GetZDO();
    if (zdo == null)
      return false;

    return VehicleServerOwnershipCore.IsRailVehiclePrefabHash(
      zdo.GetPrefab(),
      PrefabNames.RailVehicle.GetStableHashCode());
  }

  private void LogRailZsyncFallback()
  {
    if (_railZsyncFallbackLogged) return;
    _railZsyncFallbackLogged = true;
    LoggerProvider.LogWarning(
      "[RailJitter] VehicleZSyncTransform sync bypassed for RailVehicle prefab; rail simulation owns transform position.");
  }

  private static void MakeBodyKinematicSafe(Rigidbody body, RigidbodyInterpolation interpolation)
  {
    if (!body.isKinematic)
    {
      body.linearVelocity = Vector3.zero;
      body.angularVelocity = Vector3.zero;
      body.isKinematic = true;
    }

    if (body.useGravity)
    {
      body.useGravity = false;
    }

    if (body.interpolation != interpolation)
    {
      body.interpolation = interpolation;
    }
  }

  public void OwnerSync()
  {
    if (!_isReady) return;

    var zdo = m_nview.GetZDO();
    if (zdo == null) return;

    if (!VehicleServerOwnershipCore.ShouldAllowZSyncTransformSync(IsRailVehicle()))
    {
      LogRailZsyncFallback();
      IsManagingNonOwnerPiecesSync = false;
      if (m_body != null)
      {
        MakeBodyKinematicSafe(m_body, m_body.interpolation);
      }
      m_isKinematicBody = true;
      m_useGravity = false;
      return;
    }

    if (IsDedicatedServer())
    {
      IsManagingNonOwnerPiecesSync = false;
      HandleDedicatedServerOwnerSync(zdo);
      return;
    }

    var isOwner = zdo.IsOwner();
    if (!isOwner)
    {
      m_wasOwner = false;
      return;
    }

    IsManagingNonOwnerPiecesSync = false;
    ApplyOwnershipHandoffIfNeeded(zdo);
    m_isKinematicBody = m_body.isKinematic;

    if (transform.position.y < -5000.0)
    {
      if (!m_body.isKinematic && (bool)(Object)m_body)
        m_body.linearVelocity = Vector3.zero;
      LoggerProvider.LogInfo("Object fell out of world:" + gameObject.name);
      var groundHeight = ZoneSystem.instance.GetGroundHeight(transform.position);
      var recoveredPos = transform.position with { y = groundHeight + 1f };
      if ((bool)(Object)m_body)
      {
        m_body.Move(recoveredPos, m_body.rotation);
      }
      else
      {
        transform.position = recoveredPos;
      }
      return;
    }

    var wrotePoseOrVelocity = false;
    var dockPos = Vector3.zero;
    var dockRot = Quaternion.identity;
    var hasAuthoritativeDockPose =
      _vehicleManager != null &&
      _vehicleManager.DockController != null &&
      _vehicleManager.DockController.TryGetAuthoritativeStationDockPose(out dockPos, out dockRot);

    if (hasAuthoritativeDockPose)
    {
      if (m_syncPosition)
      {
        if (!m_positionCached.Equals(dockPos) || Vector3.SqrMagnitude(zdo.GetPosition() - dockPos) > 0.000025f)
        {
          zdo.SetPosition(dockPos);
          wrotePoseOrVelocity = true;
        }
        if (!m_velocityCached.Equals(Vector3.zero))
        {
          zdo.Set(ZDOVars.s_velHash, Vector3.zero);
          wrotePoseOrVelocity = true;
        }
        m_positionCached = dockPos;
        m_velocityCached = Vector3.zero;
      }

      if (m_syncRotation && (transform.hasChanged || Quaternion.Angle(zdo.GetRotation(), dockRot) > 0.01f))
      {
        zdo.SetRotation(dockRot);
        wrotePoseOrVelocity = true;
      }
    }
    else
    {
      if (m_syncPosition)
      {
        var position = GetPosition();
        if (!m_positionCached.Equals(position))
        {
          zdo.SetPosition(position);
          wrotePoseOrVelocity = true;
        }
        var velocity = GetVelocity();
        if (!m_velocityCached.Equals(velocity))
        {
          zdo.Set(ZDOVars.s_velHash, velocity);
          wrotePoseOrVelocity = true;
        }
        m_positionCached = position;
        m_velocityCached = velocity;
      }

      if (m_syncRotation && transform.hasChanged)
      {
        var rot = (bool)(Object)m_body ? m_body.rotation : transform.rotation;
        zdo.SetRotation(rot);
        wrotePoseOrVelocity = true;
      }
    }

    if (m_syncScale && transform.hasChanged)
    {
      if (Mathf.Approximately(transform.localScale.x, transform.localScale.y) &&
          Mathf.Approximately(transform.localScale.x, transform.localScale.z))
      {
        zdo.RemoveVec3(ZDOVars.s_scaleHash);
        zdo.Set(ZDOVars.s_scaleScalarHash, transform.localScale.x);
      }
      else
      {
        zdo.RemoveFloat(ZDOVars.s_scaleScalarHash);
        zdo.Set(ZDOVars.s_scaleHash, transform.localScale);
      }
    }

    if ((bool)(Object)m_body)
    {
      if (m_syncBodyVelocity)
      {
        zdo.Set(ZDOVars.s_bodyVelHash, m_body.linearVelocity);
        zdo.Set(ZDOVars.s_bodyAVelHash, m_body.angularVelocity);
        if (m_body.linearVelocity.sqrMagnitude > 0.0001f || m_body.angularVelocity.sqrMagnitude > 0.0001f)
        {
          wrotePoseOrVelocity = true;
        }
      }
      if (!m_body.isKinematic)
      {
        m_body.useGravity = m_useGravity;
      }
    }

    if (wrotePoseOrVelocity)
    {
      zdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, GetMonotonicOwnerTicks());
    }

    transform.hasChanged = false;
  }

  public bool GetRelativePosition(
    ZDO zdo,
    out ZDOID parent,
    out string attachJoint,
    out Vector3 relativePos,
    out Quaternion relativeRot,
    out Vector3 relativeVel)
  {
    if ((bool)(Object)transform.parent)
    {
      var component = transform.parent.GetComponent<ZNetView>();
      if ((bool)(Object)component && component.IsValid())
      {
        parent = component.GetZDO().m_uid;
        attachJoint = "";
        relativePos = transform.localPosition;
        relativeRot = transform.localRotation;
        relativeVel = Vector3.zero;
        return true;
      }
    }
    parent = ZDOID.None;
    attachJoint = "";
    relativePos = Vector3.zero;
    relativeRot = Quaternion.identity;
    relativeVel = Vector3.zero;
    return false;
  }

  public void SyncPosition(ZDO zdo, float dt, out bool usedLocalRotation)
  {
    usedLocalRotation = false;
    var position = zdo.GetPosition();
    if (zdo.DataRevision != m_posRevision)
    {
      m_posRevision = zdo.DataRevision;
      m_targetPosTimer = 0.0f;
    }
    if (zdo.HasOwner())
    {
      m_targetPosTimer += dt;
      m_targetPosTimer = Mathf.Min(m_targetPosTimer, (float)VehicleClientSyncCore.DefaultMaxExtrapolationSeconds);
      var vec3 = zdo.GetVec3(ZDOVars.s_velHash, Vector3.zero);
      position += vec3 * m_targetPosTimer;
    }
    var num = Vector3.Distance(transform.position, position);
    if (num <= 1.0f / 1000.0f)
      return;
    var alpha = 1f - Mathf.Exp(-12f * Mathf.Max(0f, dt));
    var nextPos = num < VehicleClientSyncCore.DefaultTeleportSnapDistance
      ? Vector3.Lerp(transform.position, position, alpha)
      : position;
    if ((bool)(Object)m_body)
    {
      m_body.MovePosition(nextPos);
    }
    else
    {
      transform.position = nextPos;
    }
  }

  public static float smoothTime = 12f;

  private void ApplyOwnershipHandoffIfNeeded(ZDO zdo)
  {
    if (m_wasOwner) return;
    m_wasOwner = true;

    var handoffLinVel = _clientSyncCore.SnapshotCount > 0
      ? _clientSyncCore.CurrentLinearVelocity
      : zdo.GetVec3(ZDOVars.s_bodyVelHash, Vector3.zero);
    var handoffAngVel = _clientSyncCore.SnapshotCount > 0
      ? _clientSyncCore.CurrentAngularVelocity
      : zdo.GetVec3(ZDOVars.s_bodyAVelHash, Vector3.zero);
    _clientSyncCore.Reset();

    var zdoPos = zdo.GetPosition();
    var zdoRot = zdo.GetRotation();
    var needsFarResync = m_syncPosition && Vector3.Distance(GetPosition(), zdoPos) > 5.0f;

    if (needsFarResync && (bool)(Object)m_body)
    {
      m_body.Move(zdoPos, m_syncRotation ? zdoRot : m_body.rotation);
    }

    if ((bool)(Object)m_body && !m_body.isKinematic && m_syncBodyVelocity)
    {
      m_body.linearVelocity = handoffLinVel;
      m_body.angularVelocity = handoffAngVel;
    }
  }

  public void KinematicClientSync(ZDO zdo, float dt)
  {
    if (zdo.DataRevision != m_posRevision ||
        zdo.OwnerRevision != _lastOwnerRevision ||
        _clientSyncCore.SnapshotCount == 0)
    {
      m_posRevision = zdo.DataRevision;
      _lastOwnerRevision = zdo.OwnerRevision;
      var ownerTicks = zdo.GetLong(VehicleZdoVars.VehicleSyncTimeTicks, 0L);
      var zdoPos = zdo.GetPosition();
      var zdoRot = zdo.GetRotation();
      var zdoLinVel = zdo.GetVec3(ZDOVars.s_bodyVelHash, zdo.GetVec3(ZDOVars.s_velHash, Vector3.zero));
      var zdoAngVel = zdo.GetVec3(ZDOVars.s_bodyAVelHash, Vector3.zero);
      _clientSyncCore.IngestSnapshot(ownerTicks, zdoPos, zdoRot, zdoLinVel, zdoAngVel);
    }

    if (!_clientSyncCore.Step(
          dt,
          m_body.position,
          m_body.rotation,
          out var nextPos,
          out var nextRot,
          out _))
    {
      return;
    }

    var targetPos = m_syncPosition ? nextPos : m_body.position;
    var targetRot = m_syncRotation ? nextRot : m_body.rotation;

    m_body.Move(targetPos, targetRot);

    // Atomically move VehiclePiecesController.m_localRigidbody to the exact same target pose
    // so pieces and onboard passengers never trail 1 FixedUpdate tick behind root.
    if (_vehicleManager != null && _vehicleManager.PiecesController != null)
    {
      var piecesBody = _vehicleManager.PiecesController.m_localRigidbody;
      if (piecesBody != null && piecesBody != m_body)
      {
        MakeBodyKinematicSafe(piecesBody, RigidbodyInterpolation.Interpolate);
        piecesBody.Move(targetPos, targetRot);
      }
    }

    if (m_syncScale)
    {
      SyncScaleFromZdo(zdo);
    }
  }

  public void NonKinematicSync(ZDO zdo, float dt)
  {
    if (m_isKinematicBody || (m_body != null && m_body.isKinematic))
    {
      LoggerProvider.LogDebugDebounced("Somehow called nonkinematic sync when rigidbody is kinematic. Bailing...");
      return;
    }

    var usedLocalRotation = false;
    if (m_syncPosition)
      SyncPosition(zdo, dt, out usedLocalRotation);
    if (m_syncRotation && !usedLocalRotation)
    {
      var rotation = zdo.GetRotation();
      if (Quaternion.Angle(transform.rotation, rotation) > 1.0f / 1000.0f)
      {
        var rotAlpha = 1f - Mathf.Exp(-Mathf.Max(0.1f, smoothTime) * Mathf.Max(0f, dt));
        var nextRot = CharacterVehicleSyncCore.SlerpQuaternion(transform.rotation, rotation, rotAlpha);
        if ((bool)(Object)m_body)
        {
          m_body.MoveRotation(nextRot);
        }
        else
        {
          transform.rotation = nextRot;
        }
      }
    }
    if ((bool)(Object)m_body && !m_body.isKinematic)
    {
      m_body.useGravity = false;
      if (m_syncBodyVelocity && m_nview.HasOwner())
      {
        var vec3_1 = zdo.GetVec3(ZDOVars.s_bodyVelHash, Vector3.zero);
        var vec3_2 = zdo.GetVec3(ZDOVars.s_bodyAVelHash, Vector3.zero);
        if (vec3_1.magnitude > 0.01f || vec3_2.magnitude > 0.01f)
        {
          m_body.linearVelocity = vec3_1;
          m_body.angularVelocity = vec3_2;
        }
        else
          m_body.Sleep();
      }
      else if (!m_body.IsSleeping())
      {
        m_body.linearVelocity = Vector3.zero;
        m_body.angularVelocity = Vector3.zero;
        m_body.Sleep();
      }
    }
    if (m_syncScale)
    {
      SyncScaleFromZdo(zdo);
    }
  }

  private void SyncScaleFromZdo(ZDO zdo)
  {
    var vec3 = zdo.GetVec3(ZDOVars.s_scaleHash, Vector3.zero);
    if (vec3 != Vector3.zero)
    {
      transform.localScale = vec3;
    }
    else
    {
      var num = zdo.GetFloat(ZDOVars.s_scaleScalarHash, transform.localScale.x);
      if (!transform.localScale.x.Equals(num))
      {
        transform.localScale = new Vector3(num, num, num);
      }
    }
  }

  private void HandleDedicatedServerOwnerSync(ZDO zdo)
  {
    if (m_body != null)
    {
      MakeBodyKinematicSafe(m_body, m_body.interpolation);
    }

    m_isKinematicBody = true;
    m_useGravity = false;

    var isOwner = zdo.IsOwner();
    m_wasOwner = isOwner;
    if (!isOwner)
    {
      return;
    }

    // Keep the server's transform aligned with the ZDO without running gravity
    // or writing un-simulated physics positions back to the ZDO.
    var syncedTransform = false;
    if (m_syncPosition)
    {
      var zdoPos = zdo.GetPosition();
      if (transform.position != zdoPos)
      {
        transform.position = zdoPos;
        syncedTransform = true;
      }
    }
    if (m_syncRotation)
    {
      var zdoRot = zdo.GetRotation();
      if (transform.rotation != zdoRot)
      {
        transform.rotation = zdoRot;
        syncedTransform = true;
      }
    }
    if (syncedTransform && m_body != null)
    {
      Physics.SyncTransforms();
    }

    if (!VehicleServerOwnershipCore.ShouldHandOffDedicatedOwnershipForVehicle(
          IsRailVehicle(),
          true,
          true,
          Time.unscaledTime,
          _lastDedicatedHandoffAttemptTime))
    {
      return;
    }

    _lastDedicatedHandoffAttemptTime = Time.unscaledTime;
    TryHandOffDedicatedServerOwnership(zdo);
  }

  private void TryHandOffDedicatedServerOwnership(ZDO zdo)
  {
    if (ZNet.instance == null) return;
    var peers = ZNet.instance.GetPeers();
    if (peers == null || peers.Count == 0) return;

    var serverSessionUid = ZDOMan.GetSessionID();
    var vehiclePosition = zdo.GetPosition();
    var maxRangeSqr = VehicleServerOwnershipCore.DefaultClientHandoffRange *
                      VehicleServerOwnershipCore.DefaultClientHandoffRange;

    var preferredPeerUid = 0L;
    var controllingUserId = zdo.GetLong(ZDOVars.s_user);
    if (controllingUserId != 0L)
    {
      var controllingPlayer = Player.GetPlayer(controllingUserId);
      if (controllingPlayer != null)
      {
        preferredPeerUid = controllingPlayer.GetOwner();
      }
    }

    var selectedPeerUid = 0L;
    var bestDistSqr = float.PositiveInfinity;

    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null) continue;

      if (preferredPeerUid != 0L &&
          peer.m_uid == preferredPeerUid &&
          peer.IsReady() &&
          peer.m_uid != serverSessionUid)
      {
        selectedPeerUid = peer.m_uid;
        break;
      }

      if (VehicleServerOwnershipCore.IsEligibleClientPeer(
            peer.m_uid,
            serverSessionUid,
            peer.IsReady(),
            vehiclePosition,
            peer.m_refPos,
            maxRangeSqr,
            out var distSqr) &&
          distSqr < bestDistSqr)
      {
        bestDistSqr = distSqr;
        selectedPeerUid = peer.m_uid;
      }
    }

    if (selectedPeerUid == 0L) return;

    zdo.SetOwner(selectedPeerUid);
    if (_vehicleManager != null && _vehicleManager.PiecesController != null)
    {
      _vehicleManager.PiecesController.ClaimOwnershipAllPieces(selectedPeerUid);
    }

    m_wasOwner = false;
  }

  public void SetKinematic(bool val, bool shouldSetDirectly = true)
  {
    if (m_body == null) return;
    var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : null;
    var hasOwner = zdo != null && zdo.HasOwner();
    var isOwner = zdo != null && zdo.IsOwner();

    if (VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
          IsDedicatedServer(),
          IsRailVehicle(),
          hasOwner,
          isOwner,
          ShouldSyncPhysicsOnAllClients()))
    {
      MakeBodyKinematicSafe(m_body, RigidbodyInterpolation.Interpolate);
      m_isKinematicBody = true;
      return;
    }

    m_isKinematicBody = val;

    if (isOwner)
    {
      if (val)
      {
        MakeBodyKinematicSafe(m_body, m_body.interpolation);
      }
      else
      {
        m_body.isKinematic = false;
      }
    }
    else
    {
      m_body.isKinematic = false;
    }
  }

  public void SetGravity(bool val, bool shouldSetDirectly = true)
  {
    if (m_body == null) return;
    if (IsDedicatedServer())
    {
      m_useGravity = false;
      m_body.useGravity = false;
      return;
    }

    m_useGravity = val;
    if (m_nview != null && m_nview.IsOwner() && !m_body.isKinematic)
    {
      m_body.useGravity = val;
    }
    else
    {
      m_body.useGravity = false;
    }
  }

  public void ClientSync(float dt)
  {
    if (!_isReady) return;
    if (!VehicleServerOwnershipCore.ShouldAllowZSyncTransformSync(IsRailVehicle()))
    {
      LogRailZsyncFallback();
      IsManagingNonOwnerPiecesSync = false;
      if (m_body != null)
      {
        MakeBodyKinematicSafe(m_body, m_body.interpolation);
      }
      return;
    }
    var zdo = m_nview.GetZDO();
    if (zdo == null)
    {
      IsManagingNonOwnerPiecesSync = false;
      return;
    }

    if (zdo.IsOwner())
    {
      IsManagingNonOwnerPiecesSync = false;
      if (!IsDedicatedServer())
      {
        ApplyOwnershipHandoffIfNeeded(zdo);
      }
      return;
    }

    m_wasOwner = false;
    m_lastUpdateFrame = Time.frameCount;

    if (_vehicleManager != null &&
        _vehicleManager.DockController != null &&
        _vehicleManager.DockController.TryGetAuthoritativeStationDockPose(out var dockPos, out var dockRot))
    {
      MakeBodyKinematicSafe(m_body, RigidbodyInterpolation.Interpolate);
      m_isKinematicBody = true;
      m_useGravity = false;
      IsManagingNonOwnerPiecesSync = true;
      if (_clientSyncCore.SnapshotCount > 0)
      {
        _clientSyncCore.Reset();
      }
      _vehicleManager.DockController.HoldNonOwnerStationDockPose(m_body, dockPos, dockRot);
      return;
    }

    var shouldBeKinematic = VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(
      IsDedicatedServer(),
      IsRailVehicle(),
      zdo.HasOwner(),
      isOwner: false,
      ShouldSyncPhysicsOnAllClients());

    if (shouldBeKinematic)
    {
      MakeBodyKinematicSafe(m_body, RigidbodyInterpolation.Interpolate);
      m_isKinematicBody = true;
      m_useGravity = false;
      IsManagingNonOwnerPiecesSync = true;
      KinematicClientSync(zdo, dt);
      return;
    }

    m_isKinematicBody = m_body.isKinematic;

    if (m_isKinematicBody)
    {
      IsManagingNonOwnerPiecesSync = true;
      KinematicClientSync(zdo, dt);
      return;
    }

    IsManagingNonOwnerPiecesSync = false;
    NonKinematicSync(zdo, dt);
  }

  public void CustomFixedUpdate(float fixedDeltaTime)
  {
    if (!TryInit()) return;
    if (!m_nview.IsValid())
      return;
    ClientSync(fixedDeltaTime);
  }

  public void CustomUpdate(float deltaTime, float time)
  {
  }

  public void CustomLateUpdate(float deltaTime)
  {
    if (!TryInit()) return;
    if (!m_nview.IsValid())
      return;
    OwnerSync();
  }

  public void SyncNow()
  {
    if (!m_nview.IsValid())
      return;
    OwnerSync();
  }
}
