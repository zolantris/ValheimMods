using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  public enum FabricationState
  {
    Idle = 0,
    Pinned = 1,
    Fabricating = 2,
    Scrapping = 3,
    Completed = 4
  }

  public enum FabricationPieceTier
  {
    Hull = 0,
    Structural = 1,
    TrimAndRoof = 2,
    Utility = 3,
    Complex = 4
  }

  public enum FabricationHologramMode
  {
    Off = 0,
    StationPreview = 1,
    DockProjection = 2
  }

  public struct FabricationRecipeRequirement
  {
    public string ResourceId;
    public int Amount;
    public bool RecoverOnDestroy;

    public FabricationRecipeRequirement(string resourceId, int amount, bool recoverOnDestroy = true)
    {
      ResourceId = resourceId ?? string.Empty;
      Amount = amount;
      RecoverOnDestroy = recoverOnDestroy;
    }
  }

  public struct FabricationPieceDescriptor
  {
    public int OriginalIndex;
    public string PrefabName;
    public int PersistentId;
    public int SwivelParentId;
    public bool HasSwivel;
    public bool HasRope;
    public bool HasSail;
  }

  public enum StationPowerSource
  {
    None = 0,
    FreePower = 1,
    PowerNetworkEitr = 2,
    StationCoreCharge = 3
  }

  public enum StationChargeRejectionReason
  {
    None = 0,
    Disabled = 1,
    InvalidItem = 2,
    StationFull = 3,
    InvalidAmount = 4
  }

  public struct StationPowerEvaluation
  {
    public bool HasSufficientPower;
    public StationPowerSource SelectedSource;
    public float RequiredEnergy;
    public float AvailableNetworkEitr;
    public float AvailableStationCharge;
    public float MaxStationCharge;
    public int CoresNeededToMeetRequirement;
  }

  public struct StationChargeResult
  {
    public bool Accepted;
    public StationChargeRejectionReason RejectionReason;
    public int CoresConsumed;
    public float ChargeAdded;
    public float NewStationCharge;
    public float MaxStationCharge;
  }

  public struct FabricationPowerConfig
  {
    public const float DefaultChargePerSurtlingCore = 50f;
    public const float DefaultMaxStationCharge = 100f;
    public const string DefaultChargeItemPrefabName = "SurtlingCore";

    public float BaseEitrCost;
    public float EitrPerPiece;
    public float EitrPerComplexPiece;
    public float CoalPerEitrUnit;
    public bool AllowCoalFallback;
    public bool EnableSurtlingCorePower;
    public bool RequirePowerWithoutPowerSystem;
    public float ChargePerSurtlingCore;
    public float MaxStationCharge;
    public bool RequirePowerForScrap;
    public float ScrapPowerMultiplier;
    public float MinScrapPowerCost;
    public string ChargeItemPrefabName;
    public bool RefundUnspentCoresOnDestroy;

    public static FabricationPowerConfig Default => new()
    {
      BaseEitrCost = 25f,
      EitrPerPiece = 1.5f,
      EitrPerComplexPiece = 5f,
      CoalPerEitrUnit = 0f,
      AllowCoalFallback = false,
      EnableSurtlingCorePower = true,
      RequirePowerWithoutPowerSystem = true,
      ChargePerSurtlingCore = DefaultChargePerSurtlingCore,
      MaxStationCharge = DefaultMaxStationCharge,
      RequirePowerForScrap = true,
      ScrapPowerMultiplier = 0.5f,
      MinScrapPowerCost = 15f,
      ChargeItemPrefabName = DefaultChargeItemPrefabName,
      RefundUnspentCoresOnDestroy = true
    };
  }

  public sealed class FabricationPlanSummary
  {
    public string BlueprintHash { get; set; } = string.Empty;
    public string VehicleName { get; set; } = string.Empty;
    public string VehicleVariant { get; set; } = string.Empty;
    public int TotalPieceCount { get; set; }
    public Dictionary<string, int> ResourceCosts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> PrefabCounts { get; set; } = new(StringComparer.Ordinal);
    public float RequiredPowerEitr { get; set; }
    public int RequiredCoalFallback { get; set; }
  }

  public struct ScrapItemStack
  {
    public string PrefabName;
    public int StackSize;
    public int MaxStackSize;
    public bool IsUniqueMetadata;

    public ScrapItemStack(string prefabName, int stackSize, int maxStackSize, bool isUniqueMetadata = false)
    {
      PrefabName = prefabName ?? string.Empty;
      StackSize = stackSize;
      MaxStackSize = maxStackSize < 1 ? 1 : maxStackSize;
      IsUniqueMetadata = isUniqueMetadata;
    }
  }

  public sealed class ScrapManifest
  {
    public int VehiclePersistentId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public int PieceCount { get; set; }
    public Dictionary<string, int> RefundResources { get; set; } = new(StringComparer.Ordinal);
    public List<ScrapItemStack> OnboardContainerItems { get; set; } = new();
    public int RequiredSlots { get; set; }
    public int AvailableSlots { get; set; }
    public int MissingSlots { get; set; }
    public float RequiredPowerEitr { get; set; }
    public bool CanSafelyScrap => MissingSlots <= 0;
  }

  public sealed class StationFabricationSnapshot
  {
    public string StationId { get; set; } = string.Empty;
    public FabricationState State { get; set; } = FabricationState.Idle;
    public SpawnVehicleTypeOverride SpawnVehicleType { get; set; } = SpawnVehicleTypeOverride.Inherit;
    public FabricationPlanSummary PinnedPlan { get; set; }
    public int BuiltPieceCount { get; set; }
    public int TotalPieceCount { get; set; }
    public int ActiveScrapVehicleId { get; set; }
    public int ScrappedPieceCount { get; set; }
    public int TotalScrapPieceCount { get; set; }
    public float BuildZoneOffsetX { get; set; }
    public float BuildZoneOffsetY { get; set; } = 2f;
    public float BuildZoneOffsetZ { get; set; } = 12f;
    public float BuildZoneYaw { get; set; }
    public float StationCoreCharge { get; set; }
    public float MaxStationCoreCharge { get; set; } = FabricationPowerConfig.DefaultMaxStationCharge;
    public float AvailableNetworkEitr { get; set; }
    public bool IsPowerSystemActive { get; set; }
    public bool IsSurtlingCorePowerEnabled { get; set; } = true;
    public bool RequirePowerWithoutPowerSystem { get; set; } = true;
    public float ChargePerSurtlingCore { get; set; } = FabricationPowerConfig.DefaultChargePerSurtlingCore;
    public string StatusMessage { get; set; } = string.Empty;
  }
}
