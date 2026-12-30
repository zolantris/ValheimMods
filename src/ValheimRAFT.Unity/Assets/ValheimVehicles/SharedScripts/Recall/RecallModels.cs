// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Shared constants for the Vehicle Recall Teleporter feature.
  /// All keys use the canonical ValheimVehicles_ prefix.
  /// </summary>
  public static class RecallConstants
  {
    public const string CustomDataVehicleId = "ValheimVehicles_RecallVehicleId";
    public const string CustomDataEpoch = "ValheimVehicles_RecallEpoch";
    public const string CustomDataVehicleName = "ValheimVehicles_RecallVehicleName";
    public const string CustomDataVehicleVariant = "ValheimVehicles_RecallVehicleVariant";
    public const string CustomDataCharge = "ValheimVehicles_RecallCharge";
    public const string CustomDataBindingWorldKey = "ValheimVehicles_RecallWorldKey";
    public const string ItemDiscoveredVehiclesKey = "ValheimVehicles_DiscoveredVehicles";
    // TODO: Remove legacy Player.m_customData migration key once players have migrated their recall data to items.
    public const string PlayerDiscoveredVehiclesKey = "ValheimVehicles_DiscoveredVehicles";
    public const string ZdoVehicleNameKey = "ValheimVehicles_VehicleName";

    public const int DefaultRecallEpoch = 1;
    public const int MaxDiscoveryPayloadBytes = 16384;
    public const int MaxAnchorNameLength = 40;
    public const float EquippedEmptyDurabilityFloor = 0.01f;
    public const float DefaultMaxUpgradeEnergyDiscount = 0.75f;
    public const float MinimumEnergyCostFloor = 1f;
    public const float DefaultVfxBroadcastRadius = 60f;
    public const float DefaultSkyTeleportBeamDurationSeconds = 2.8f;
  }

  public enum RecallFailureReason
  {
    None = 0,
    Unbound = 1,
    VehicleNotFound = 2,
    BindingReset = 3,
    NoBeaconOnVehicle = 4,
    OutOfRange = 5,
    InsufficientCharge = 6,
    CooldownActive = 7,
    PortalRestricted = 8,
    VehicleFabricatingOrScrapping = 9,
    PowerSystemMissing = 10,
    NoNetworkInRange = 11,
    PermissionDenied = 12,
    InvalidRequest = 13,
    CancelledByDamage = 14,
    CancelledByMovement = 15,
    CancelledByPlayer = 16
  }

  public enum RecallEligibilityStatus
  {
    Eligible = 0,
    NoBeacon = 1,
    Reset = 2,
    Destroyed = 3
  }

  public enum RecallVfxKind
  {
    PlayerToBeacon = 0,
    BeaconToPlayer = 1,
    SkyTeleportBeam = 2
  }

  /// <summary>
  /// Selectable animation set for Vehicle Recall teleport channeling VFX.
  /// </summary>
  public enum RecallTeleportAnimationSet
  {
    RisingRings = 0,
    HelixSpiral = 1,
    LightningPillar = 2,
    OrbitalSwirl = 3,
    None = 4
  }

  public sealed class RecallBindingState
  {
    public int VehiclePersistentId { get; set; }
    public int RecallEpoch { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public string VehicleVariant { get; set; } = string.Empty;
    public string WorldKey { get; set; } = string.Empty;
    public float StoredCharge { get; set; }

    public bool IsBound => VehiclePersistentId != 0 && RecallEpoch > 0;
  }

  public sealed class DiscoveredVehicleRecord
  {
    public int VehiclePersistentId { get; set; }
    public int DiscoveredEpoch { get; set; }
    public string LastKnownName { get; set; } = string.Empty;
    public string VehicleVariant { get; set; } = string.Empty;
    public long LastDiscoveredUtcTicks { get; set; }
  }

  public sealed class RecallVehicleStatus
  {
    public int VehiclePersistentId { get; set; }
    public bool Exists { get; set; }
    public bool HasActiveBeacon { get; set; }
    public int CurrentEpoch { get; set; }
    public string LiveName { get; set; } = string.Empty;
    public string LiveVariant { get; set; } = string.Empty;
    public Vector3 WorldPosition { get; set; }
    public bool IsLockedByFabricationOrScrap { get; set; }
  }

  public sealed class RecallVehicleListEntry
  {
    public int VehiclePersistentId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Variant { get; set; } = string.Empty;
    public float DistanceMeters { get; set; }
    public float EstimatedEnergyCost { get; set; }
    public bool IsSelected { get; set; }
    public bool IsOutOfRange { get; set; }
    public bool IsLockedByFabricationOrScrap { get; set; }
    public RecallEligibilityStatus Eligibility { get; set; }
    public Vector3 WorldPosition { get; set; }
    public bool HasWorldPosition { get; set; }
  }

  public sealed class RecallChargeResult
  {
    public bool Success { get; set; }
    public RecallFailureReason Reason { get; set; }
    public float GrantedCharge { get; set; }
    public float NewTotalCharge { get; set; }
    public float ConsumedNetworkEnergy { get; set; }
    public string Message { get; set; } = string.Empty;
  }

  public sealed class RecallTeleportResult
  {
    public bool Success { get; set; }
    public RecallFailureReason Reason { get; set; }
    public float EnergyCost { get; set; }
    public float RemainingCharge { get; set; }
    public float DistanceMeters { get; set; }
    public float MaxAllowedDistanceMeters { get; set; }
    public Vector3 TargetPosition { get; set; }
    public Quaternion TargetRotation { get; set; } = Quaternion.identity;
    public string Message { get; set; } = string.Empty;
  }
}
