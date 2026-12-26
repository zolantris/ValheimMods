#region

  using System;
  using UnityEngine;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.Constants;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Shared.Constants;
  using ValheimVehicles.SharedScripts;
using ValheimRAFT.Integrations;

#endregion

  namespace ValheimVehicles.Controllers;

  /// <summary>
  /// An integration level component, meant to work with Valheim specific content / apis
  /// </summary>
  public class VehicleAnchorMechanismController : AnchorMechanismController
  {
    public const float maxAnchorDistance = 40f;

    private ZNetView? _nview;
    private Rigidbody? _anchorRb;
    private bool _hasSyncedAnchoredPosition;
    private Vector3 _lastSyncedHolderWorldPosition;
    private Quaternion _lastSyncedHolderWorldRotation = Quaternion.identity;
    private Vector3 _lastTargetAnchoredLocalPosition;

    public static void SyncHudAnchorValues()
    {
      HideAnchorTimer = HudConfig.HudAnchorMessageTimer.Value;
      HasAnchorTextHud = HudConfig.HudAnchorTextAboveAnchors.Value;
      foreach (var anchorMechanismController in Instances)
        anchorMechanismController.anchorTextSize =
          HudConfig.HudAnchorTextSize.Value;
    }

    public override void Awake()
    {
      base.Awake();
      CanUseHotkeys = false;
      _nview = GetComponent<ZNetView>();
      if (anchorTransform != null)
      {
        _anchorRb = anchorTransform.GetComponent<Rigidbody>();
      }
    }

    public VehicleMovementController? MovementController;

    public override void FixedUpdate()
    {
      if (currentState == AnchorState.Anchored)
      {
        SyncAnchoredPositionToGround();
      }
      else if (currentState == AnchorState.Lowering)
      {
        UpdateDistanceToGround();
      }

      base.FixedUpdate();
    }

    private void SetAnchorLocalPose(Vector3 localPosition, Quaternion localRotation)
    {
      if (anchorTransform == null) return;

      anchorTransform.localPosition = localPosition;
      anchorTransform.localRotation = localRotation;

      if (_anchorRb != null)
      {
        _anchorRb.position = anchorTransform.position;
        _anchorRb.rotation = anchorTransform.rotation;
      }
    }

    public Vector3 GetHolderWorldPosition()
    {
      var hasVehiclePose = transform.parent == null &&
                           MovementController != null &&
                           _nview != null &&
                           _nview.IsValid();
      if (hasVehiclePose)
      {
        var zdo = _nview!.GetZDO();
        if (zdo != null)
        {
          var mbLocalPosition = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
          return AnchorPositionHelper.ResolveHolderWorldPosition(
            transform.position,
            true,
            MovementController!.transform.position,
            MovementController.transform.rotation,
            mbLocalPosition);
        }
      }

      return AnchorPositionHelper.ResolveHolderWorldPosition(
        transform.position,
        false,
        Vector3.zero,
        Quaternion.identity,
        Vector3.zero);
    }

    public float GetDistanceToGround()
    {
      if (ZoneSystem.instance == null) return 0f;

      var anchorStartWorldPos = AnchorPositionHelper.ComputeAnchorStartWorldPosition(
        GetHolderWorldPosition(),
        transform.rotation,
        GetAnchorStartLocalPosition());
      return anchorStartWorldPos.y - ZoneSystem.instance.GetGroundHeight(anchorStartWorldPos);
    }

    public void UpdateDistanceToGround()
    {
      if (ZoneSystem.instance == null) return;

      var anchorStartWorldPos = AnchorPositionHelper.ComputeAnchorStartWorldPosition(
        GetHolderWorldPosition(),
        transform.rotation,
        GetAnchorStartLocalPosition());
      var groundHeight = ZoneSystem.instance.GetGroundHeight(anchorStartWorldPos);
      anchorDropDistance = AnchorPositionHelper.ComputeClampedDropDistance(
        anchorStartWorldPos.y,
        groundHeight,
        1f,
        maxAnchorDistance);
    }

    private void AlignAnchorBelowHolder()
    {
      if (anchorTransform == null) return;

      var aligned = AnchorPositionHelper.AlignLocalPositionBelowHolder(
        anchorTransform.localPosition,
        GetAnchorStartLocalPosition(),
        transform.rotation,
        maxAnchorDistance);
      if (AnchorPositionHelper.HasAnchorDrifted(anchorTransform.localPosition, aligned))
      {
        anchorTransform.localPosition = aligned;
        anchorTransform.localRotation = Quaternion.identity;
      }
    }

    /// <summary>
    /// Syncs the anchor rigidbody/transform directly below the anchor holder at
    /// ground depth whenever the holder shifts or rotates, or the anchor drifts.
    /// </summary>
    public void SyncAnchoredPositionToGround(bool force = false)
    {
      if (anchorTransform == null) return;

      var holderWorldPos = GetHolderWorldPosition();
      var holderWorldRot = transform.rotation;
      if (force || AnchorPositionHelper.HasHolderShifted(
            _hasSyncedAnchoredPosition,
            holderWorldPos,
            _lastSyncedHolderWorldPosition,
            holderWorldRot,
            _lastSyncedHolderWorldRotation))
      {
        var anchorStartLocalPos = GetAnchorStartLocalPosition();
        if (ZoneSystem.instance != null)
        {
          var anchorStartWorldPos = AnchorPositionHelper.ComputeAnchorStartWorldPosition(
            holderWorldPos,
            holderWorldRot,
            anchorStartLocalPos);
          var groundHeight = ZoneSystem.instance.GetGroundHeight(anchorStartWorldPos);
          _lastTargetAnchoredLocalPosition = AnchorPositionHelper.ComputeAnchoredLocalPosition(
            anchorStartLocalPos,
            holderWorldRot,
            anchorStartWorldPos.y,
            groundHeight,
            maxAnchorDistance);
        }
        else
        {
          _lastTargetAnchoredLocalPosition = AnchorPositionHelper.AlignLocalPositionBelowHolder(
            anchorTransform.localPosition,
            anchorStartLocalPos,
            holderWorldRot,
            maxAnchorDistance);
        }

        _lastSyncedHolderWorldPosition = holderWorldPos;
        _lastSyncedHolderWorldRotation = holderWorldRot;
        _hasSyncedAnchoredPosition = true;
      }

      if (force || AnchorPositionHelper.HasAnchorDrifted(
            anchorTransform.localPosition,
            _lastTargetAnchoredLocalPosition))
      {
        SetAnchorLocalPose(_lastTargetAnchoredLocalPosition, Quaternion.identity);
      }
    }

    public static string GetCurrentStateTextStatic(AnchorState anchorState, bool isLandVehicle)
    {
      if (isLandVehicle)
      {
        return anchorState == AnchorState.Anchored ? RaftTranslations.AnchorPrefab_breakingText : RaftTranslations.AnchorPrefab_idleText;
      }

      return anchorState switch
      {
        AnchorState.Idle => "Idle",
        AnchorState.Lowering => RaftTranslations.AnchorPrefab_loweringText,
        AnchorState.Anchored => ModTranslations.AnchorPrefab_anchoredText,
        AnchorState.Reeling => RaftTranslations.AnchorPrefab_reelingText,
        AnchorState.Recovered => RaftTranslations.AnchorPrefab_RecoveredAnchorText,
        _ => throw new ArgumentOutOfRangeException()
      };
    }

    public bool IsLandVehicle()
    {
      return MovementController != null && MovementController.Manager != null && MovementController.Manager.IsLandVehicle;
    }

    public override string GetCurrentStateText()
    {
      return GetCurrentStateTextStatic(currentState, IsLandVehicle());
    }

    /// <summary>
    /// Catch all if the anchor is not near the ground when it becomes anchored, move it down to the ground. This always happens on initial spawn.
    /// </summary>
    public void UpdateAnchorPositionIfNotNearGround()
    {
      SyncAnchoredPositionToGround(true);
    }

    public override void OnAnchorStateChange(AnchorState newState)
    {
      if (newState != AnchorState.Anchored)
      {
        _hasSyncedAnchoredPosition = false;
      }

      // Ensure hover text reflects the new state (base StopDropping/StopReeling
      // pass GetCurrentStateText() before currentState is updated).
      UpdateHoverText(GetCurrentStateText());

      // No callbacks for anchor when flying
      if (MovementController != null && MovementController.IsFlying())
      {
        return;
      }

      switch (newState)
      {
        case AnchorState.Idle:
          break;
        case AnchorState.Lowering:
          break;
        case AnchorState.Anchored:
          UpdateAnchorPositionIfNotNearGround();
          break;
        case AnchorState.Reeling:
          break;
        case AnchorState.Recovered:
          break;
        default:
          throw new ArgumentOutOfRangeException(nameof(newState), newState, null);
      }

      if (MovementController != null &&
          MovementController.m_nview != null &&
          MovementController.m_nview.IsOwner())
      {
        var isInitComplete = MovementController.PiecesController == null ||
                             MovementController.PiecesController.BaseVehicleInitState !=
                             InitializationState.Pending;
        if (!AnchorStateHelper.ShouldSuppressAnchorWriteDuringInit(isInitComplete))
        {
          if (newState == AnchorState.Recovered && MovementController.PiecesController != null)
          {
            var anyOtherReeling = false;
            var anchors = MovementController.PiecesController.m_anchorMechanismComponents;
            for (var i = 0; i < anchors.Count; i++)
            {
              var other = anchors[i] as VehicleAnchorMechanismController;
              if (other != null && other != this && other.currentState == AnchorState.Reeling)
              {
                anyOtherReeling = true;
                break;
              }
            }

            if (!AnchorStateHelper.ShouldBroadcastRecoveredToVehicle(anyOtherReeling))
            {
              return;
            }
          }

          MovementController.SendSetAnchor(newState);
        }
      }
    }
  }