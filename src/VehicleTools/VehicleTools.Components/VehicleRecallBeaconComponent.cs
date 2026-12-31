using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Patches;
using VehicleTools.Prefabs;
using VehicleTools.RPC;
using ZdoWatcher;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Components;

/// <summary>
/// Buildable Vehicle Recall Beacon that acts as:
/// 1. The physical binding anchor &amp; Priority 1 landing pad for a vehicle.
/// 2. An internal Eitr energy storage buffer (manual Refined Eitr / Surtling Core fueling OR automatic PowerSystem top-up).
/// 3. A proximity &amp; interact charger for carried Recall Tools with swirling-circle VFX and handheld slot-in animation.
/// </summary>
public class VehicleRecallBeaconComponent : MonoBehaviour, Hoverable, Interactable, IAnimatorHandler
{
  private static readonly HashSet<VehicleRecallBeaconComponent> ActiveBeacons = new();

  private ZNetView? _nview;
  private Transform? _teleportPoint;
  private Transform? _handheldPoint;
  private Transform? _handheldVisual;
  private Transform? _eitrPowerPointTop;
  private Transform? _eitrPowerPointBottom;
  private Renderer[]? _handheldRenderers;
  private MaterialPropertyBlock? _glowPropertyBlock;
  private int _emissionColorId;
  private bool _hasEmissionColorId;
  private Light? _chargeLight;
  private Vector3 _handheldBaseLocalPos;
  private Quaternion _handheldBaseLocalRot = Quaternion.identity;
  private Vector3 _handheldBaseLocalScale = Vector3.one;

  private bool _isSlotAnimActive;
  private float _slotAnimElapsed;
  private float _activeChargingDuration = RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds;
  private float _activeTransferRate;
  private float _plannedSlotTransfer;
  private bool _isGrabOnlyActive;
  private float _grabOnlyElapsed;
  private float _handIkWeight;
  private float _lookAtWeight;
  private float _glowIntensity;
  private Animator? _activeGrabAnimator;
  private Player? _slottedPlayer;
  private ItemDrop.ItemData? _slottedToolItem;
  private bool _wasToolEquippedBeforeSlotting;
  private bool _finalizedSlotTransfer;
  private float _transferredDuringSlot;
  private float _slotVfxTimer;

  private float _proximityTickTimer;
  private float _powerPullTimer;
  private float _teleportPulseElapsed;
  private float _teleportPulseDuration;
  private bool _isTeleportPulseActive;
  private Color? _teleportPulseColor;
  private const float TickIntervalSeconds = 0.5f;
  private const string EitrItemName = "$item_eitr";
  private const string SurtlingCoreItemName = "$item_surtlingcore";
  private static readonly Color ChargeGlowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);

  public Transform? TeleportPoint => _teleportPoint;
  public Transform? HandheldPoint => _handheldPoint;
  public Transform? HandheldVisual => _handheldVisual;
  public Transform? EitrPowerPointTop => _eitrPowerPointTop;
  public Transform? EitrPowerPointBottom => _eitrPowerPointBottom;
  public bool IsSlotAnimationActive => _isSlotAnimActive;
  public bool IsTeleportPulseActive => _isTeleportPulseActive;
  public float CurrentHandIkWeight => _handIkWeight;
  public float CurrentLookAtWeight => _lookAtWeight;
  public float CurrentGlowIntensity => _glowIntensity;
  public float ActiveChargingDuration => _activeChargingDuration;

  internal static void ClearActiveBeacons()
  {
    ActiveBeacons.Clear();
  }

  public static void CollectActiveStandaloneBeacons(List<VehicleRecallBeaconComponent> destination)
  {
    if (destination == null) return;
    destination.Clear();
    foreach (var beacon in ActiveBeacons)
    {
      if (beacon == null) continue;
      if (beacon.ParentVehicleId != 0) continue;
      destination.Add(beacon);
    }
  }

  internal int GetRecallEpoch()
  {
    if (_nview == null || !_nview.IsValid()) return RecallConstants.DefaultRecallEpoch;
    var zdo = _nview.GetZDO();
    return VehicleRecallRPC.GetVehicleRecallEpoch(zdo);
  }

  internal string GetBeaconCustomName()
  {
    if (_nview == null || !_nview.IsValid()) return string.Empty;
    var zdo = _nview.GetZDO();
    return zdo != null && zdo.IsValid()
      ? zdo.GetString(RecallConstants.ZdoVehicleNameKey, string.Empty)
      : string.Empty;
  }

  public bool SetBeaconCustomName(string? newName)
  {
    if (_nview == null || !_nview.IsValid()) return false;
    var zdo = _nview.GetZDO();
    if (zdo == null || !zdo.IsValid()) return false;
    if (!_nview.IsOwner())
    {
      _nview.ClaimOwnership();
    }

    var sanitized = RecallVehicleListCore.SanitizeAnchorName(newName);
    zdo.Set(RecallConstants.ZdoVehicleNameKey, sanitized);
    return true;
  }

  public static Transform? FindNearestBeaconTransform(Vector3 worldPos, float maxDist)
  {
    var bestSqr = maxDist * maxDist;
    Transform? best = null;
    foreach (var beacon in ActiveBeacons)
    {
      if (beacon == null) continue;
      var t = beacon.transform;
      if (t == null) continue;
      var sqr = (t.position - worldPos).sqrMagnitude;
      if (sqr <= bestSqr)
      {
        bestSqr = sqr;
        best = t;
      }
    }

    return best;
  }

  /// <summary>
  /// Finds the live rendered beacon Transform for a recall anchor persistent ID:
  /// matches mounted beacons by <see cref="ParentVehicleId"/> and standalone beacons
  /// by resolving their persistent ID via <see cref="ZdoWatchController"/> and <see cref="ZNetScene"/>.
  /// Returns null when the beacon is not currently loaded/active.
  /// </summary>
  public static Transform? FindBeaconTransformByAnchorId(int anchorPersistentId)
  {
    if (anchorPersistentId == 0) return null;

    foreach (var beacon in ActiveBeacons)
    {
      if (beacon == null) continue;
      if (beacon.ParentVehicleId == anchorPersistentId)
      {
        var t = beacon.transform;
        if (t != null) return t;
      }
    }

    if (ZdoWatchController.Instance != null && ZNetScene.instance != null)
    {
      var zdo = ZdoWatchController.Instance.GetZdo(anchorPersistentId);
      if (zdo != null && zdo.IsValid())
      {
        var nv = ZNetScene.instance.FindInstance(zdo);
        if (nv != null)
        {
          var beaconComp = nv.GetComponent<VehicleRecallBeaconComponent>();
          if (beaconComp != null && beaconComp.transform != null)
          {
            return beaconComp.transform;
          }
        }
      }
    }

    return null;
  }

  public float StoredEnergy
  {
    get
    {
      if (_nview == null || !_nview.IsValid()) return 0f;
      var zdo = _nview.GetZDO();
      if (zdo == null) return 0f;
      return RecallBeaconStorageCore.ClampEnergy(
        zdo.GetFloat(VehicleZdoVars.RecallBeaconEnergy, 0f),
        EnergyCapacity);
    }
    internal set
    {
      if (_nview == null || !_nview.IsValid()) return;
      var zdo = _nview.GetZDO();
      if (zdo == null) return;
      if (!_nview.IsOwner())
      {
        _nview.ClaimOwnership();
      }

      zdo.Set(VehicleZdoVars.RecallBeaconEnergy, RecallBeaconStorageCore.ClampEnergy(value, EnergyCapacity));
    }
  }

  public float EnergyCapacity => RecallConfig.BeaconMaxEnergyCapacity != null
    ? RecallConfig.BeaconMaxEnergyCapacity.Value
    : 300f;

  public int ParentVehicleId
  {
    get
    {
      if (_nview == null || !_nview.IsValid()) return 0;
      var zdo = _nview.GetZDO();
      return zdo != null ? zdo.GetInt(VehicleZdoVars.MBParentId, 0) : 0;
    }
  }

  /// <summary>
  /// Resolves the recall anchor persistent ID for this beacon:
  /// returns the parent vehicle's persistent ID when mounted on a vehicle,
  /// or creates/returns this beacon's own persistent ID when placed standalone in the world.
  /// </summary>
  public int EnsureAnchorPersistentId()
  {
    var parentVehicleId = ParentVehicleId;
    if (parentVehicleId != 0)
    {
      return parentVehicleId;
    }

    if (_nview == null || !_nview.IsValid() || ZdoWatchController.Instance == null)
    {
      return 0;
    }

    var zdo = _nview.GetZDO();
    if (zdo == null)
    {
      return 0;
    }

    if (!_nview.IsOwner())
    {
      _nview.ClaimOwnership();
    }

    return ZdoWatchController.Instance.GetOrCreatePersistentID(zdo);
  }

  private void Awake()
  {
    _nview = GetComponent<ZNetView>();
    CacheHierarchyPoints();
  }

  private void OnEnable()
  {
    ActiveBeacons.Add(this);
  }

  private void OnDisable()
  {
    ResetActiveSlotState();
  }

  private void OnDestroy()
  {
    ResetActiveSlotState();
  }

  private void ResetActiveSlotState()
  {
    ActiveBeacons.Remove(this);
    _isSlotAnimActive = false;
    _slotAnimElapsed = 0f;
    _isTeleportPulseActive = false;
    _teleportPulseElapsed = 0f;
    _teleportPulseDuration = 0f;
    _teleportPulseColor = null;
    ApplyChargingGlow(0f);
    RecallTransferVfxPool.StopSwirlsForTarget(_handheldPoint, transform);
    if (_handheldVisual != null)
    {
      _handheldVisual.gameObject.SetActive(false);
    }

    ReleaseSlottedTool(restoreEquip: true);
    ClearActiveGrabAnimator();
  }

  internal void CacheHierarchyPoints()
  {
    _teleportPoint = transform.Find(VehicleRecallBeaconPrefab.TeleportPointChildName) ??
                     FindChildRecursive(transform, VehicleRecallBeaconPrefab.TeleportPointChildName);
    _eitrPowerPointTop = transform.Find(VehicleRecallBeaconPrefab.EitrPowerPointTopChildName) ??
                         FindChildRecursive(transform, VehicleRecallBeaconPrefab.EitrPowerPointTopChildName);
    _eitrPowerPointBottom = transform.Find(VehicleRecallBeaconPrefab.EitrPowerPointBottomChildName) ??
                            FindChildRecursive(transform, VehicleRecallBeaconPrefab.EitrPowerPointBottomChildName);
    _handheldPoint = transform.Find(VehicleRecallBeaconPrefab.HandheldPointChildName) ??
                     FindChildRecursive(transform, VehicleRecallBeaconPrefab.HandheldPointChildName);
    _handheldVisual = null;
    if (_handheldPoint != null)
    {
      _handheldVisual = _handheldPoint.Find(VehicleRecallBeaconPrefab.HandheldVisualChildName);
      if (_handheldVisual == null)
      {
        for (var i = 0; i < _handheldPoint.childCount; i++)
        {
          var child = _handheldPoint.GetChild(i);
          if (child != null && child.name.StartsWith(VehicleRecallBeaconPrefab.HandheldVisualChildName))
          {
            _handheldVisual = child;
            break;
          }
        }
      }

      if (_handheldVisual == null && _handheldPoint.childCount > 0)
      {
        _handheldVisual = _handheldPoint.GetChild(0);
      }

      _chargeLight = _handheldPoint.GetComponentInChildren<Light>(true);
      if (_chargeLight != null)
      {
        _chargeLight.enabled = false;
      }
    }

    if (_handheldVisual != null)
    {
      _handheldRenderers = _handheldVisual.GetComponentsInChildren<Renderer>(true);
      _handheldBaseLocalPos = _handheldVisual.localPosition;
      _handheldBaseLocalRot = _handheldVisual.localRotation;
      _handheldBaseLocalScale = _handheldVisual.localScale;
      _handheldVisual.gameObject.SetActive(false);
    }
    else
    {
      _handheldRenderers = null;
    }
  }

  private static Transform? FindChildRecursive(Transform root, string targetName)
  {
    for (var i = 0; i < root.childCount; i++)
    {
      var child = root.GetChild(i);
      if (child == null) continue;
      if (child.name == targetName || child.name.StartsWith(targetName))
      {
        return child;
      }

      var nested = FindChildRecursive(child, targetName);
      if (nested != null)
      {
        return nested;
      }
    }

    return null;
  }

  public void UpdateIK(Animator animator)
  {
    if (animator == null) return;

    if ((_handIkWeight <= 0.001f && _lookAtWeight <= 0.001f) || _handheldPoint == null)
    {
      animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
      animator.SetLookAtWeight(0f);
      if (!_isSlotAnimActive && !_isGrabOnlyActive)
      {
        CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(animator);
        if (_activeGrabAnimator == animator)
        {
          _activeGrabAnimator = null;
        }
      }

      return;
    }

    var handTarget = _isSlotAnimActive && _handheldVisual != null && _handheldVisual.gameObject.activeSelf
      ? _handheldVisual.position
      : _handheldPoint.position;

    if (_handIkWeight > 0.001f)
    {
      animator.SetIKPosition(AvatarIKGoal.RightHand, handTarget);
      animator.SetIKPositionWeight(AvatarIKGoal.RightHand, _handIkWeight);
    }
    else
    {
      animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
    }

    if (_lookAtWeight > 0.001f)
    {
      animator.SetLookAtPosition(_handheldPoint.position);
      animator.SetLookAtWeight(_lookAtWeight, 0.25f, 0.85f);
    }
    else
    {
      animator.SetLookAtWeight(0f);
    }
  }

  internal ZDOID GetBeaconZdoId()
  {
    if (_nview == null || !_nview.IsValid()) return ZDOID.None;
    var zdo = _nview.GetZDO();
    return zdo != null ? zdo.m_uid : ZDOID.None;
  }

  /// <summary>
  /// Plays the handheld slot-in or grab-only animation on remote peers without transferring energy.
  /// </summary>
  internal void StartRemoteHandheldSlotAnimation(Humanoid? user, bool slotHandheldVisual, float chargingDuration)
  {
    if (_isSlotAnimActive)
    {
      return;
    }

    if (slotHandheldVisual)
    {
      _activeChargingDuration = chargingDuration > 0.1f
        ? chargingDuration
        : RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds;
    }

    StartHandheldSlotAnimation(user, slotHandheldVisual);
  }

  internal void StartHandheldSlotAnimation(Humanoid? user, bool slotHandheldVisual)
  {
    if (user != null)
    {
      RegisterGrabAnimator(user.m_animator);
    }

    if (slotHandheldVisual)
    {
      _isSlotAnimActive = true;
      _slotAnimElapsed = 0f;
      _isGrabOnlyActive = false;
      _grabOnlyElapsed = 0f;
      ApplySlotAnimationFrame(RecallBeaconChargeAnimationCore.EvaluateSlotAnimationWithDuration(
        0f,
        RecallBeaconChargeAnimationCore.DefaultSlideOutLocalOffset,
        _activeChargingDuration));
      return;
    }

    if (!_isSlotAnimActive)
    {
      _isGrabOnlyActive = true;
      _grabOnlyElapsed = 0f;
      _handIkWeight = 0f;
      _lookAtWeight = 0f;
    }
  }

  /// <summary>
  /// Activates a glowing arrival/departure pulse on the beacon while a recall teleport
  /// sky beam connects to it.
  /// </summary>
  public void TriggerTeleportPulse(
    float durationSeconds = RecallConstants.DefaultSkyTeleportBeamDurationSeconds,
    Color? colorOverride = null)
  {
    _teleportPulseDuration = durationSeconds > 0.1f ? durationSeconds : RecallConstants.DefaultSkyTeleportBeamDurationSeconds;
    _teleportPulseElapsed = 0f;
    _isTeleportPulseActive = true;
    _teleportPulseColor = colorOverride;
    if (!_isSlotAnimActive)
    {
      ApplyChargingGlow(0.85f);
    }
  }

  internal void StepHandheldAnimation(float deltaTime)
  {
    if (_isSlotAnimActive)
    {
      if (_slottedPlayer != null)
      {
        var abortDist = RecallBeaconChargeAnimationCore.DefaultSlotAbortDistanceMeters;
        if (_slottedPlayer.IsDead() ||
            Vector3.SqrMagnitude(_slottedPlayer.transform.position - transform.position) > abortDist * abortDist)
        {
          AbortSlotAnimation();
          return;
        }
      }

      _slotAnimElapsed += deltaTime;
      var frame = RecallBeaconChargeAnimationCore.EvaluateSlotAnimationWithDuration(
        _slotAnimElapsed,
        RecallBeaconChargeAnimationCore.DefaultSlideOutLocalOffset,
        _activeChargingDuration);
      ApplySlotAnimationFrame(frame);

      if (frame.Phase == RecallBeaconSlotAnimPhase.Charging &&
          _slottedPlayer != null &&
          _slottedToolItem != null &&
          deltaTime > 0f)
      {
        _slotVfxTimer += deltaTime;
        var emitVfx = _slotVfxTimer >= TickIntervalSeconds;
        if (emitVfx) _slotVfxTimer = 0f;
        var gained = TransferEnergyToTool(
          _slottedPlayer,
          _slottedToolItem,
          deltaTime,
          emitVfx,
          rateOverride: _activeTransferRate);
        _transferredDuringSlot += gained;
      }
      else if ((frame.Phase == RecallBeaconSlotAnimPhase.SlottingOut ||
                frame.Phase == RecallBeaconSlotAnimPhase.Idle) &&
               !_finalizedSlotTransfer &&
               _slottedPlayer != null &&
               _slottedToolItem != null)
      {
        _finalizedSlotTransfer = true;
        var remaining = _plannedSlotTransfer - _transferredDuringSlot;
        if (remaining > 0.001f && _activeTransferRate > 0.001f)
        {
          var gained = TransferEnergyToTool(
            _slottedPlayer,
            _slottedToolItem,
            remaining / _activeTransferRate,
            broadcastVfx: false,
            rateOverride: _activeTransferRate);
          _transferredDuringSlot += gained;
        }
      }

      if (frame.Phase == RecallBeaconSlotAnimPhase.Idle)
      {
        _isSlotAnimActive = false;
        _slotAnimElapsed = 0f;
        RecallTransferVfxPool.StopSwirlsForTarget(_handheldPoint, transform);
        var completedPlayer = _slottedPlayer;
        var gainedTotal = _transferredDuringSlot;
        if (gainedTotal > 0.001f && completedPlayer != null)
        {
          VehicleRecallController.ShowRecallMessage(completedPlayer, ToolsTranslations.Recall_StatusCharged);
        }

        ReleaseSlottedTool(restoreEquip: true);
        ClearActiveGrabAnimator();
      }

      return;
    }

    if (_isGrabOnlyActive)
    {
      _grabOnlyElapsed += deltaTime;
      _handIkWeight = RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(_grabOnlyElapsed);
      _lookAtWeight = _handIkWeight * 0.5f;
      if (_grabOnlyElapsed >= RecallBeaconChargeAnimationCore.DefaultGrabOnlyDurationSeconds)
      {
        _isGrabOnlyActive = false;
        _grabOnlyElapsed = 0f;
        _handIkWeight = 0f;
        _lookAtWeight = 0f;
        ClearActiveGrabAnimator();
      }
    }

    if (_isTeleportPulseActive)
    {
      _teleportPulseElapsed += deltaTime > 0f ? deltaTime : 0f;
      if (_teleportPulseElapsed >= _teleportPulseDuration)
      {
        _isTeleportPulseActive = false;
        _teleportPulseElapsed = 0f;
        _teleportPulseDuration = 0f;
        _teleportPulseColor = null;
        if (!_isSlotAnimActive)
        {
          ApplyChargingGlow(0f);
        }
      }
      else if (!_isSlotAnimActive)
      {
        var fade = RecallSwirlVfxCore.ComputeFadeAlpha(
          _teleportPulseElapsed,
          _teleportPulseDuration,
          fadeInSeconds: 0.15f,
          fadeOutSeconds: 0.65f);
        var ripple = 0.72f + 0.28f * Mathf.Sin(_teleportPulseElapsed * 8.5f);
        ApplyChargingGlow(fade * ripple);
      }
    }
  }

  private void AbortSlotAnimation()
  {
    _isSlotAnimActive = false;
    _slotAnimElapsed = 0f;
    RecallTransferVfxPool.StopSwirlsForTarget(_handheldPoint, transform);
    ApplySlotAnimationFrame(new RecallBeaconSlotAnimFrame
    {
      IsVisible = false,
      LocalPositionOffset = Vector3.zero,
      LocalZRotationDegrees = 0f,
      HandIkWeight = 0f,
      LookAtWeight = 0f,
      GlowIntensity = 0f,
      Phase = RecallBeaconSlotAnimPhase.Idle
    });
    ReleaseSlottedTool(restoreEquip: true);
    ClearActiveGrabAnimator();
  }

  private void ApplySlotAnimationFrame(RecallBeaconSlotAnimFrame frame)
  {
    _handIkWeight = frame.HandIkWeight;
    _lookAtWeight = frame.LookAtWeight;
    _glowIntensity = frame.GlowIntensity;

    if (_handheldVisual != null)
    {
      _handheldVisual.gameObject.SetActive(frame.IsVisible);
      _handheldVisual.localScale = _handheldBaseLocalScale;
      if (frame.IsVisible)
      {
        if (_handheldRenderers != null)
        {
          for (var i = 0; i < _handheldRenderers.Length; i++)
          {
            var r = _handheldRenderers[i];
            if (r != null) r.enabled = true;
          }
        }

        _handheldVisual.localPosition = _handheldBaseLocalPos + frame.LocalPositionOffset;
        var halfRad = frame.LocalZRotationDegrees * 0.5f * Mathf.Deg2Rad;
        var zTwist = new Quaternion(0f, 0f, Mathf.Sin(halfRad), Mathf.Cos(halfRad));
        _handheldVisual.localRotation = _handheldBaseLocalRot * zTwist;
      }
      else
      {
        _handheldVisual.localPosition = _handheldBaseLocalPos;
        _handheldVisual.localRotation = _handheldBaseLocalRot;
      }
    }

    ApplyChargingGlow(frame.IsVisible ? frame.GlowIntensity : 0f);
  }

  private void ApplyChargingGlow(float glowIntensity)
  {
    var clamped = Mathf.Clamp01(glowIntensity);
    _glowIntensity = clamped;

    var activeGlowColor = (_isTeleportPulseActive && !_isSlotAnimActive && _teleportPulseColor.HasValue)
      ? _teleportPulseColor.Value
      : ChargeGlowColor;

    if (_handheldRenderers != null && _handheldRenderers.Length > 0)
    {
      if (!_hasEmissionColorId)
      {
        _emissionColorId = Shader.PropertyToID("_EmissionColor");
        _hasEmissionColorId = true;
      }

      if (_glowPropertyBlock == null)
      {
        _glowPropertyBlock = new MaterialPropertyBlock();
      }

      var emission = activeGlowColor * (clamped * 2.5f);
      for (var i = 0; i < _handheldRenderers.Length; i++)
      {
        var r = _handheldRenderers[i];
        if (r == null) continue;
        r.GetPropertyBlock(_glowPropertyBlock);
        _glowPropertyBlock.SetColor(_emissionColorId, emission);
        r.SetPropertyBlock(_glowPropertyBlock);
      }
    }

    if (clamped > 0.001f)
    {
      if (_chargeLight == null && _handheldPoint != null)
      {
        var lightGo = new GameObject("RecallChargeLight");
        lightGo.transform.SetParent(_handheldPoint, false);
        lightGo.transform.localPosition = Vector3.zero;
        _chargeLight = lightGo.AddComponent<Light>();
        _chargeLight.type = LightType.Point;
        _chargeLight.color = activeGlowColor;
        _chargeLight.range = 3.2f;
      }

      if (_chargeLight != null)
      {
        _chargeLight.color = activeGlowColor;
        _chargeLight.enabled = true;
        _chargeLight.intensity = clamped * 2.2f;
      }
    }
    else if (_chargeLight != null)
    {
      _chargeLight.intensity = 0f;
      _chargeLight.enabled = false;
    }
  }

  private void ReleaseSlottedTool(bool restoreEquip)
  {
    if (restoreEquip && _wasToolEquippedBeforeSlotting && _slottedPlayer != null && _slottedToolItem != null)
    {
      try
      {
        _slottedPlayer.EquipItem(_slottedToolItem, triggerEquipEffects: false);
      }
      catch
      {
        // Ignore if player inventory/state changed during slotting.
      }
    }

    _slottedPlayer = null;
    _slottedToolItem = null;
    _wasToolEquippedBeforeSlotting = false;
    _finalizedSlotTransfer = false;
    _plannedSlotTransfer = 0f;
    _transferredDuringSlot = 0f;
    _slotVfxTimer = 0f;
  }

  private void RegisterGrabAnimator(Animator? animator)
  {
    if (animator == null) return;
    if (_activeGrabAnimator != null && _activeGrabAnimator != animator)
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(_activeGrabAnimator);
    }

    _activeGrabAnimator = animator;
    CharacterAnimEvent_Patch.m_animatedHumanoids[animator] = this;
  }

  private void ClearActiveGrabAnimator()
  {
    _handIkWeight = 0f;
    _lookAtWeight = 0f;
    if (_activeGrabAnimator != null)
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(_activeGrabAnimator);
      _activeGrabAnimator = null;
    }
  }

  public string GetHoverName()
  {
    var customName = GetBeaconCustomName();
    return !string.IsNullOrEmpty(customName) ? customName : ToolsTranslations.RecallBeacon_Name;
  }

  public float GetHoverOffset()
  {
    return 0.5f;
  }

  public string GetHoverText()
  {
    var power = PowerServiceRegistry.Current;
    var hasPowerNetwork = false;
    if (power.IsPowerSystemActive)
    {
      var linkRange = RecallConfig.BeaconPowerLinkRange != null ? RecallConfig.BeaconPowerLinkRange.Value : 16f;
      hasPowerNetwork = power.TryFindNearestNetwork(transform.position, linkRange, out var networkId) &&
                        !string.IsNullOrEmpty(networkId);
    }

    var powerStatus = hasPowerNetwork
      ? ToolsTranslations.RecallBeacon_PowerNetworkMode
      : ToolsTranslations.RecallBeacon_ManualEitrMode;
    return string.Format(
      ToolsTranslations.RecallBeacon_HoverFormat,
      GetHoverName(),
      StoredEnergy,
      EnergyCapacity,
      powerStatus);
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold) return false;

    var player = user as Player;
    if (player == null) return false;

    if (alt)
    {
      var configTool = VehicleRecallController.FindRecallToolInInventory(player);
      if (configTool == null)
      {
        VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_ErrorNoTool);
        return false;
      }

      VehicleRecallController.OnOpenConfiguratorRequested?.Invoke(configTool);
      return true;
    }

    var recallTool = VehicleRecallController.FindChargeableRecallToolInInventory(
      player,
      out var totalToolCount,
      out var allToolsCharged);
    if (recallTool == null)
    {
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_ErrorNoTool);
      return false;
    }

    BindAndChargeTool(player, recallTool, allToolsCharged && totalToolCount > 1);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    var player = user as Player;
    if (player == null || item == null) return false;

    if (RecallRepairBlock_Patches.IsRecallToolItem(item))
    {
      BindAndChargeTool(player, item);
      return true;
    }

    if (item.m_shared != null &&
        (item.m_shared.m_name == EitrItemName || item.m_shared.m_name == SurtlingCoreItemName))
    {
      return TryFeedFuelFromInventory(player, item.m_shared.m_name);
    }

    return false;
  }

  internal bool BindAndChargeTool(Player player, ItemDrop.ItemData toolItem, bool allToolsCharged = false)
  {
    if (player == null || toolItem == null) return false;
    if (_isSlotAnimActive)
    {
      return true;
    }

    var isOnVehicle = ParentVehicleId != 0;
    var anchorId = EnsureAnchorPersistentId();
    var boundAnchor = anchorId != 0;
    if (boundAnchor)
    {
      var status = VehicleRecallRPC.BuildVehicleStatus(anchorId);
      var epoch = status.Exists ? status.CurrentEpoch : RecallConstants.DefaultRecallEpoch;
      var displayName = status.Exists && !string.IsNullOrEmpty(status.LiveName)
        ? status.LiveName
        : (isOnVehicle ? string.Empty : $"{ToolsTranslations.RecallBeacon_Name} #{anchorId}");
      var variant = status.Exists && !string.IsNullOrEmpty(status.LiveVariant)
        ? status.LiveVariant
        : (isOnVehicle ? string.Empty : "Beacon");
      VehicleRecallController.BindToolToVehicle(
        toolItem,
        anchorId,
        epoch,
        displayName,
        variant,
        player);
      VehicleRecallController.ShowRecallMessage(
        player,
        isOnVehicle ? ToolsTranslations.Recall_StatusBound : ToolsTranslations.Recall_StatusBoundBeacon);
    }

    var state = RecallItemDataCodec.Read(toolItem.m_customData);
    var toolMax = VehicleRecallController.GetEffectiveMaxChargeCapacity(toolItem.m_quality);
    var missing = Mathf.Max(0f, toolMax - RecallItemDataCodec.ClampCharge(state.StoredCharge, toolMax));
    var needsCharge = missing > 0.001f;

    if (needsCharge && StoredEnergy > 0.001f)
    {
      var configuredRate = RecallConfig.BeaconToolTransferRatePerSecond != null
        ? RecallConfig.BeaconToolTransferRatePerSecond.Value
        : 50f;
      _activeChargingDuration = RecallBeaconChargeAnimationCore.ComputeChargingDuration(
        missing,
        StoredEnergy,
        configuredRate);
      _activeTransferRate = RecallBeaconChargeAnimationCore.ComputeEffectiveTransferRate(
        missing,
        StoredEnergy,
        configuredRate,
        _activeChargingDuration);

      ReleaseSlottedTool(restoreEquip: true);
      _slottedPlayer = player;
      _slottedToolItem = toolItem;
      _plannedSlotTransfer = Mathf.Min(missing, StoredEnergy);
      _slotVfxTimer = TickIntervalSeconds;
      _finalizedSlotTransfer = false;
      _transferredDuringSlot = 0f;
      if (toolItem.m_equipped)
      {
        _wasToolEquippedBeforeSlotting = true;
        try
        {
          player.UnequipItem(toolItem, triggerEquipEffects: false);
        }
        catch
        {
          _wasToolEquippedBeforeSlotting = false;
        }
      }

      StartHandheldSlotAnimation(player, slotHandheldVisual: true);
      VehicleRecallRPC.BroadcastBeaconSlotAnimation(
        GetBeaconZdoId(),
        transform.position,
        VehicleRecallRPC.GetPlayerZdoId(player),
        slotHandheldVisual: true,
        _activeChargingDuration);
    }
    else
    {
      if (needsCharge && StoredEnergy <= 0.01f)
      {
        VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_ErrorNoEnergy);
      }
      else if (allToolsCharged)
      {
        VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_StatusAllToolsCharged);
      }
      else if (!needsCharge && !boundAnchor)
      {
        VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.Recall_StatusAlreadyFull);
      }

      StartHandheldSlotAnimation(player, slotHandheldVisual: false);
      VehicleRecallRPC.BroadcastBeaconSlotAnimation(
        GetBeaconZdoId(),
        transform.position,
        VehicleRecallRPC.GetPlayerZdoId(player),
        slotHandheldVisual: false,
        0f);
    }

    return true;
  }

  internal bool TryFeedEitrFromInventory(Player player)
  {
    return TryFeedFuelFromInventory(player, preferredItemName: null);
  }

  internal bool TryFeedFuelFromInventory(Player player, string? preferredItemName = null)
  {
    var inv = player != null ? player.GetInventory() : null;
    if (inv == null) return false;

    string? selectedItemName = null;
    float perItem = 0f;

    if (preferredItemName == SurtlingCoreItemName)
    {
      if (inv.CountItems(SurtlingCoreItemName) > 0)
      {
        selectedItemName = SurtlingCoreItemName;
        perItem = RecallConfig.BeaconEnergyPerSurtlingCore != null ? RecallConfig.BeaconEnergyPerSurtlingCore.Value : 25f;
      }
    }
    else if (preferredItemName == EitrItemName)
    {
      if (inv.CountItems(EitrItemName) > 0)
      {
        selectedItemName = EitrItemName;
        perItem = RecallConfig.BeaconEnergyPerEitrItem != null ? RecallConfig.BeaconEnergyPerEitrItem.Value : 50f;
      }
    }
    else
    {
      if (inv.CountItems(EitrItemName) > 0)
      {
        selectedItemName = EitrItemName;
        perItem = RecallConfig.BeaconEnergyPerEitrItem != null ? RecallConfig.BeaconEnergyPerEitrItem.Value : 50f;
      }
      else if (inv.CountItems(SurtlingCoreItemName) > 0)
      {
        selectedItemName = SurtlingCoreItemName;
        perItem = RecallConfig.BeaconEnergyPerSurtlingCore != null ? RecallConfig.BeaconEnergyPerSurtlingCore.Value : 25f;
      }
    }

    if (string.IsNullOrEmpty(selectedItemName))
    {
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_ErrorNoEitr);
      return false;
    }

    var added = RecallBeaconStorageCore.ApplyManualEitrFuel(
      StoredEnergy,
      EnergyCapacity,
      1,
      perItem,
      out var newEnergy,
      out var consumed);

    if (added <= 0f || consumed <= 0)
    {
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.RecallBeacon_StatusFull);
      return false;
    }

    inv.RemoveItem(selectedItemName, consumed);
    StoredEnergy = newEnergy;
    VehicleRecallRPC.BroadcastVfxToNearbyPeers(
      RecallVfxKind.PlayerToBeacon,
      transform.position,
      player!.transform.position,
      VehicleRecallRPC.GetPlayerZdoId(player));
    return true;
  }

  internal float TransferEnergyToTool(
    Player player,
    ItemDrop.ItemData toolItem,
    float deltaTime,
    bool broadcastVfx = true,
    float rateOverride = -1f)
  {
    if (player == null || toolItem == null || toolItem.m_customData == null) return 0f;
    var state = RecallItemDataCodec.Read(toolItem.m_customData);
    var toolMax = VehicleRecallController.GetEffectiveMaxChargeCapacity(toolItem.m_quality);
    var configuredRate = RecallConfig.BeaconToolTransferRatePerSecond != null
      ? RecallConfig.BeaconToolTransferRatePerSecond.Value
      : 50f;
    var rate = rateOverride > 0f ? rateOverride : configuredRate;

    var transferred = RecallBeaconStorageCore.TransferToTool(
      StoredEnergy,
      EnergyCapacity,
      state.StoredCharge,
      toolMax,
      rate,
      deltaTime,
      out var newBeaconEnergy,
      out var newToolCharge);

    if (transferred <= 0.001f) return 0f;

    StoredEnergy = newBeaconEnergy;
    RecallItemDataCodec.WriteChargeOnly(toolItem.m_customData, newToolCharge, toolMax);
    VehicleRecallController.SyncItemDurability(toolItem);
    if (broadcastVfx)
    {
      VehicleRecallRPC.BroadcastVfxToNearbyPeers(
        RecallVfxKind.BeaconToPlayer,
        transform.position,
        player.transform.position,
        VehicleRecallRPC.GetPlayerZdoId(player));
    }

    return transferred;
  }

  internal void StepAutoPullFromPowerSystem(float deltaTime)
  {
    var power = PowerServiceRegistry.Current;
    if (!power.IsPowerSystemActive) return;

    var rate = RecallConfig.BeaconAutoChargeRatePerSecond != null
      ? RecallConfig.BeaconAutoChargeRatePerSecond.Value
      : 25f;
    var request = RecallBeaconStorageCore.ComputeAutoPullRequest(StoredEnergy, EnergyCapacity, rate, deltaTime);
    if (request <= 0.001f) return;

    var pulled = 0f;
    var linkRange = RecallConfig.BeaconPowerLinkRange != null ? RecallConfig.BeaconPowerLinkRange.Value : 16f;
    var networkId = string.Empty;
    if (ParentVehicleId != 0)
    {
      pulled = power.ConsumeVehicleOnboardStorageEnergy(ParentVehicleId, request);
    }

    if (pulled < request)
    {
      if (power.TryFindNearestNetwork(transform.position, linkRange, out var foundNetworkId) &&
          !string.IsNullOrEmpty(foundNetworkId))
      {
        networkId = foundNetworkId;
        pulled += power.ConsumeNetworkEnergy(networkId, request - pulled);
      }
    }

    if (pulled > 0f)
    {
      StoredEnergy = RecallBeaconStorageCore.ClampEnergy(StoredEnergy + pulled, EnergyCapacity);
      var topPos = _eitrPowerPointTop != null ? _eitrPowerPointTop.position : transform.position;
      var bottomPos = _eitrPowerPointBottom != null ? _eitrPowerPointBottom.position : transform.position;
      power.EmitNodePowerTransferVisual(networkId, ParentVehicleId, topPos, bottomPos, linkRange, pulled);
    }
  }

  private void Update()
  {
    var dt = Time.deltaTime;
    StepHandheldAnimation(dt);

    _powerPullTimer += dt;
    if (_powerPullTimer >= TickIntervalSeconds)
    {
      StepAutoPullFromPowerSystem(_powerPullTimer);
      _powerPullTimer = 0f;
    }

    _proximityTickTimer += dt;
    if (_proximityTickTimer >= TickIntervalSeconds)
    {
      var allowProximity = !_isSlotAnimActive &&
                           RecallConfig.AllowBeaconProximityCharge != null &&
                           RecallConfig.AllowBeaconProximityCharge.Value;
      if (allowProximity)
      {
        var localPlayer = Player.m_localPlayer;
        var radius = RecallConfig.BeaconToolChargeRadius != null ? RecallConfig.BeaconToolChargeRadius.Value : 5f;
        if (localPlayer != null && StoredEnergy > 0.01f &&
            Vector3.SqrMagnitude(localPlayer.transform.position - transform.position) <= radius * radius)
        {
          var tool = VehicleRecallController.FindChargeableRecallToolInInventory(localPlayer, out _, out var allCharged);
          if (tool != null && !allCharged)
          {
            TransferEnergyToTool(localPlayer, tool, _proximityTickTimer);
          }
        }
      }

      _proximityTickTimer = 0f;
    }
  }
}
