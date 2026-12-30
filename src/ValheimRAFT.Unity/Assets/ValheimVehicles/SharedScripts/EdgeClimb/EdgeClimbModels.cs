// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  public enum EdgeClimbState : byte
  {
    Idle = 0,
    Climbing = 1,
    Vaulting = 2
  }

  public enum EdgeClimbSurfaceMode : byte
  {
    ConvexHull = 0,
    PieceSurface = 1
  }

  public enum EdgeClimbJumpExitDirection : byte
  {
    BackwardOutward = 0,
    ForwardInward = 1
  }

  public struct EdgeClimbSurfaceSample
  {
    public bool IsValid;
    public Vector3 WorldPoint;
    public Vector3 WorldNormal;
    public Vector3 LocalPoint;
    public Vector3 LocalNormal;
    public float Distance;
    public int ColliderIndex;
  }

  public struct EdgeClimbConfigSnapshot
  {
    public bool Enabled;
    public float DetectDistance;
    public float VerticalSpeed;
    public float HorizontalSpeed;
    public float RunSpeedMultiplier;
    public bool CancelOnDamage;
    public float CancelDamageThreshold;
    public float MaxRelativeGrabSpeed;
    public bool UseCameraAlignedTraversal;
    public bool ShowHints;
    public bool EnablePieceSurfaceClimbMode;

    public float MinClimbableNormalUpDot;
    public float MaxClimbableNormalUpDot;
    public float PlayerHullStandOff;
    public float RegrabCooldownSeconds;
    public float CornerWrapInset;
    public float CornerWrapMinTravelRatio;
    public float FacingTurnSpeedDegPerSec;
    public float TopEdgeCrestMargin;
    public float PlayerChestOffset;
    public float VaultInwardOffset;
    public float VaultFallbackInwardOffset;
    public float VaultProbeHeight;
    public float VaultDurationSeconds;
    public float SubmergeReleaseDepth;
    public float BottomEdgeReleaseMargin;
    public float JumpOffHorizontalSpeed;
    public float JumpOffVerticalSpeed;
    public float JumpForwardHorizontalSpeed;
    public float JumpForwardVerticalSpeed;
    public float PieceSearchRadius;
    public float PieceEntranceProbeDepth;
    public float MaxHullRebuildJumpDistance;
    public float RemoteSyncTimeoutSeconds;
    public float IKStrideDistance;

    public static EdgeClimbConfigSnapshot CreateDefault()
    {
      return new EdgeClimbConfigSnapshot
      {
        Enabled = true,
        DetectDistance = 2.5f,
        VerticalSpeed = 2.2f,
        HorizontalSpeed = 2.0f,
        RunSpeedMultiplier = 1.5f,
        CancelOnDamage = true,
        CancelDamageThreshold = 5.0f,
        MaxRelativeGrabSpeed = 12.0f,
        UseCameraAlignedTraversal = true,
        ShowHints = true,
        EnablePieceSurfaceClimbMode = true,
        MinClimbableNormalUpDot = -0.45f,
        MaxClimbableNormalUpDot = 0.55f,
        PlayerHullStandOff = 0.38f,
        RegrabCooldownSeconds = 0.45f,
        CornerWrapInset = 0.35f,
        CornerWrapMinTravelRatio = 0.35f,
        FacingTurnSpeedDegPerSec = 540f,
        TopEdgeCrestMargin = 0.45f,
        PlayerChestOffset = 1.0f,
        VaultInwardOffset = 0.85f,
        VaultFallbackInwardOffset = 0.45f,
        VaultProbeHeight = 1.4f,
        VaultDurationSeconds = 0.30f,
        SubmergeReleaseDepth = 0.6f,
        BottomEdgeReleaseMargin = 0.15f,
        JumpOffHorizontalSpeed = 2.5f,
        JumpOffVerticalSpeed = 3.0f,
        JumpForwardHorizontalSpeed = 3.2f,
        JumpForwardVerticalSpeed = 5.5f,
        PieceSearchRadius = 1.35f,
        PieceEntranceProbeDepth = 1.25f,
        MaxHullRebuildJumpDistance = 3.0f,
        RemoteSyncTimeoutSeconds = 3.0f,
        IKStrideDistance = 0.45f
      };
    }
  }

  public struct EdgeClimbTangentFrame
  {
    public bool IsValid;
    public Vector3 Normal;
    public Vector3 UpTangent;
    public Vector3 RightTangent;
  }

  public struct EdgeClimbStepRequest
  {
    public Vector3 CurrentLocalPoint;
    public Vector3 CurrentLocalNormal;
    public Vector2 MoveInput;
    public Vector3 CameraRightLocal;
    public bool HasCameraRight;
    public bool IsSprinting;
    public float DeltaTime;
  }

  public struct EdgeClimbStepPlan
  {
    public bool HasMovement;
    public Vector3 CandidateLocalPoint;
    public Vector3 CornerWrapProbeLocalPoint;
    public Vector2 ResolvedInput;
    public float RequestedTravelDistance;
    public EdgeClimbTangentFrame Frame;
  }

  public struct EdgeClimbVaultDecision
  {
    public bool ShouldAttemptVault;
    public bool IsNormalCrest;
    public bool IsHeightCrest;
    public Vector3 InwardLocalDir;
  }

  public struct EdgeClimbSyncPayload
  {
    public EdgeClimbState State;
    public EdgeClimbSurfaceMode SurfaceMode;
    public int VehiclePersistentId;
    public Vector3 LocalPoint;
    public Vector3 LocalNormal;
    public Vector2 MoveInput;
    public bool IsSprinting;
  }

  public struct EdgeClimbIKState
  {
    public float TravelAccumulator;
    public Vector2 LastMoveDirection;
    public bool IsInitialized;
  }

  public struct EdgeClimbIKPose
  {
    public bool IsActive;
    public Vector3 LeftHandLocal;
    public Vector3 RightHandLocal;
    public Vector3 LeftFootLocal;
    public Vector3 RightFootLocal;
    public float HandWeight;
    public float FootWeight;
  }
}
