using System;
using System.Collections.Generic;
using Jotunn.Configs;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Enums;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;

namespace ValheimVehicles.Services;

/// <summary>
/// Immutable specification describing which starter piece prefab(s) and local positions
/// a newly placed vehicle spawns upon initialization.
/// </summary>
public sealed class VehicleStarterPieceSpec
{
  public string PrefabName { get; }
  public string? HullMaterialName { get; }
  public PrefabNames.PrefabSizeVariant SizeVariant { get; }
  public IReadOnlyList<Vector3> LocalPositions { get; }
  public int Count => LocalPositions.Count;
  public bool IsHullVariant => !string.IsNullOrEmpty(HullMaterialName);

  public VehicleStarterPieceSpec(
    string prefabName,
    string? hullMaterialName,
    PrefabNames.PrefabSizeVariant sizeVariant,
    IReadOnlyList<Vector3> localPositions)
  {
    PrefabName = prefabName ?? throw new ArgumentNullException(nameof(prefabName));
    HullMaterialName = hullMaterialName;
    SizeVariant = sizeVariant;
    LocalPositions = localPositions ?? throw new ArgumentNullException(nameof(localPositions));
  }
}

/// <summary>
/// Pure C# starter-piece resolution, spawn-pose calculation, ownership/init-state gating,
/// and dynamic vehicle recipe scaling shared across Water, Land, and Rail vehicles.
/// </summary>
public static class VehicleStarterPieceCore
{
  public const string FallbackStarterPrefabName = "wood_floor";

  /// <summary>
  /// Local positions for two v4 4x4 hull floor prefabs centered at the vehicle origin.
  /// v4 hull_floor_4x4_* prefabs have their pivot at the bottom-right corner (+X, -Z),
  /// so (2, 0, -4) spans X:[-2, +2], Z:[-4, 0] and (2, 0, 0) spans X:[-2, +2], Z:[0, +4],
  /// yielding a centered 4m x 8m deck.
  /// </summary>
  public static readonly IReadOnlyList<Vector3> TwoFourByFourHullLocalPositions = new[]
  {
    new Vector3(2f, 0f, -4f),
    new Vector3(2f, 0f, 0f)
  };

  /// <summary>
  /// Local position for a single v4 2x2 hull floor prefab centered at the vehicle origin.
  /// </summary>
  public static readonly IReadOnlyList<Vector3> SingleTwoByTwoHullLocalPositions = new[]
  {
    new Vector3(1f, 0f, -1f)
  };

  /// <summary>
  /// Local position for a single origin-pivoted piece (vanilla wood_floor or Nautilus).
  /// </summary>
  public static readonly IReadOnlyList<Vector3> SingleOriginLocalPositions = new[]
  {
    Vector3.zero
  };

  /// <summary>
  /// Non-hull chassis requirements for LandVehicle (treads and drive hardware).
  /// Hull cost is added dynamically from the configured starter piece.
  /// </summary>
  public static readonly IReadOnlyList<RequirementConfig> LandVehicleChassisRequirements = new[]
  {
    new RequirementConfig { Item = "BlackMetal", Amount = 12, Recover = false },
    new RequirementConfig { Item = "Tar", Amount = 12, Recover = false }
  };

  public static PrefabConfig.VehicleShipInitPiece ResolveConfiguredOption(
    VehicleVariant variant,
    PrefabConfig.VehicleShipInitPiece? waterOption,
    PrefabConfig.VehicleShipInitPiece? landOption,
    PrefabConfig.VehicleShipInitPiece? railOption)
  {
    return variant switch
    {
      VehicleVariant.Rail => railOption ?? PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron,
      VehicleVariant.Land => landOption ?? PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood,
      _ => waterOption ?? PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood
    };
  }

  public static VehicleStarterPieceSpec ResolveSpec(PrefabConfig.VehicleShipInitPiece option)
  {
    return option switch
    {
      PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron => new VehicleStarterPieceSpec(
        PrefabNames.HullFloor4X4Iron,
        HullMaterial.Iron,
        PrefabNames.PrefabSizeVariant.FourByFour,
        TwoFourByFourHullLocalPositions),
      PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood => new VehicleStarterPieceSpec(
        PrefabNames.HullFloor2X2Wood,
        HullMaterial.Wood,
        PrefabNames.PrefabSizeVariant.TwoByTwo,
        SingleTwoByTwoHullLocalPositions),
      PrefabConfig.VehicleShipInitPiece.HullFloor2X2Iron => new VehicleStarterPieceSpec(
        PrefabNames.HullFloor2X2Iron,
        HullMaterial.Iron,
        PrefabNames.PrefabSizeVariant.TwoByTwo,
        SingleTwoByTwoHullLocalPositions),
      PrefabConfig.VehicleShipInitPiece.WoodFloor2X2 => new VehicleStarterPieceSpec(
        FallbackStarterPrefabName,
        null,
        PrefabNames.PrefabSizeVariant.TwoByTwo,
        SingleOriginLocalPositions),
      PrefabConfig.VehicleShipInitPiece.Nautilus => new VehicleStarterPieceSpec(
        PrefabNames.Nautilus,
        null,
        PrefabNames.PrefabSizeVariant.FourByEight,
        SingleOriginLocalPositions),
      _ => new VehicleStarterPieceSpec(
        PrefabNames.HullFloor4X4Wood,
        HullMaterial.Wood,
        PrefabNames.PrefabSizeVariant.FourByFour,
        TwoFourByFourHullLocalPositions)
    };
  }

  public static VehicleStarterPieceSpec ResolveSpec(
    VehicleVariant variant,
    PrefabConfig.VehicleShipInitPiece? waterOption,
    PrefabConfig.VehicleShipInitPiece? landOption,
    PrefabConfig.VehicleShipInitPiece? railOption)
  {
    var option = ResolveConfiguredOption(variant, waterOption, landOption, railOption);
    return ResolveSpec(option);
  }

  /// <summary>
  /// Returns true only when the current peer is authoritative and the vehicle is in its
  /// initial unpopulated Created state eligible to spawn starter pieces.
  /// Applies identically to Water, Land, and Rail vehicles.
  /// </summary>
  public static bool ShouldInitStarterPieces(
    bool canInitHullPiece,
    bool hasValidNetView,
    bool isOwner,
    bool isGhost,
    int pieceCount,
    InitializationState initState)
  {
    return canInitHullPiece &&
           hasValidNetView &&
           isOwner &&
           !isGhost &&
           pieceCount == 0 &&
           initState == InitializationState.Created;
  }

  /// <summary>
  /// Returns true when starter-piece spawning was intentionally bypassed (fabrication,
  /// storage restore, recovery) and this peer owns the ZDO so it may stamp init complete.
  /// </summary>
  public static bool ShouldMarkInitCompleteWithoutStarterPiece(
    bool canInitHullPiece,
    bool hasValidNetView,
    bool isOwner)
  {
    return !canInitHullPiece && hasValidNetView && isOwner;
  }

  public static Vector3 ComputeWorldSpawnPosition(
    Vector3 vehiclePosition,
    Quaternion vehicleRotation,
    Vector3 localOffset)
  {
    return vehiclePosition + vehicleRotation * localOffset;
  }

  /// <summary>
  /// Computes the build requirements contributed by the starter piece(s) spawned on placement.
  /// For v4 hull variants, multiplies the single-piece hull recipe by <see cref="VehicleStarterPieceSpec.Count"/>
  /// (e.g., 2x for the two 4x4 hull floors).
  /// </summary>
  public static RequirementConfig[] BuildStarterPieceRequirements(
    VehicleStarterPieceSpec spec,
    Func<string, int, RequirementConfig[]> hullRecipeProvider,
    bool recover = false)
  {
    if (spec == null) throw new ArgumentNullException(nameof(spec));
    if (hullRecipeProvider == null) throw new ArgumentNullException(nameof(hullRecipeProvider));

    if (spec.IsHullVariant)
    {
      var area = PrefabNames.GetPrefabSizeArea(spec.SizeVariant);
      var singlePieceReqs = hullRecipeProvider(spec.HullMaterialName!, area);
      if (singlePieceReqs == null || singlePieceReqs.Length == 0)
      {
        return Array.Empty<RequirementConfig>();
      }

      var scaled = new List<RequirementConfig>(singlePieceReqs.Length);
      for (var i = 0; i < singlePieceReqs.Length; i++)
      {
        var req = singlePieceReqs[i];
        if (req == null || string.IsNullOrWhiteSpace(req.Item)) continue;
        var totalAmount = req.Amount * spec.Count;
        if (totalAmount <= 0) continue;

        scaled.Add(new RequirementConfig
        {
          Item = req.Item,
          Amount = totalAmount,
          Recover = recover,
          AmountPerLevel = req.AmountPerLevel
        });
      }

      return scaled.ToArray();
    }

    if (string.Equals(spec.PrefabName, FallbackStarterPrefabName, StringComparison.Ordinal))
    {
      return new[]
      {
        new RequirementConfig
        {
          Item = "Wood",
          Amount = 2 * Math.Max(1, spec.Count),
          Recover = recover
        }
      };
    }

    if (string.Equals(spec.PrefabName, PrefabNames.Nautilus, StringComparison.Ordinal))
    {
      return new[]
      {
        new RequirementConfig { Item = "Iron", Amount = 80, Recover = recover },
        new RequirementConfig { Item = "Bronze", Amount = 40, Recover = recover },
        new RequirementConfig { Item = "YggdrasilWood", Amount = 80, Recover = recover }
      };
    }

    return Array.Empty<RequirementConfig>();
  }

  /// <summary>
  /// Merges vehicle-specific non-hull requirements with starter-piece requirements,
  /// summing duplicate item IDs in deterministic insertion order.
  /// Any item merged with a non-recoverable starter requirement becomes non-recoverable
  /// on the vehicle root so dismantling spawned pieces cannot duplicate materials.
  /// </summary>
  public static RequirementConfig[] MergeRequirements(
    IReadOnlyList<RequirementConfig>? baseRequirements,
    IReadOnlyList<RequirementConfig>? starterRequirements)
  {
    var ordered = new List<RequirementConfig>();
    var indexByItem = new Dictionary<string, int>(StringComparer.Ordinal);

    AppendRequirements(ordered, indexByItem, baseRequirements);
    AppendRequirements(ordered, indexByItem, starterRequirements);

    return ordered.ToArray();
  }

  public static RequirementConfig[] BuildVehicleRequirements(
    VehicleVariant variant,
    PrefabConfig.VehicleShipInitPiece option,
    Func<string, int, RequirementConfig[]> hullRecipeProvider,
    IReadOnlyList<RequirementConfig>? railBaseRequirements = null)
  {
    var spec = ResolveSpec(option);
    var starterReqs = BuildStarterPieceRequirements(spec, hullRecipeProvider, recover: false);

    IReadOnlyList<RequirementConfig>? baseReqs = variant switch
    {
      VehicleVariant.Land => LandVehicleChassisRequirements,
      VehicleVariant.Rail => railBaseRequirements,
      _ => null
    };

    return MergeRequirements(baseReqs, starterReqs);
  }

  private static void AppendRequirements(
    List<RequirementConfig> ordered,
    Dictionary<string, int> indexByItem,
    IReadOnlyList<RequirementConfig>? source)
  {
    if (source == null) return;

    for (var i = 0; i < source.Count; i++)
    {
      var req = source[i];
      if (req == null || string.IsNullOrWhiteSpace(req.Item) || req.Amount <= 0) continue;

      if (indexByItem.TryGetValue(req.Item, out var existingIndex))
      {
        var existing = ordered[existingIndex];
        existing.Amount += req.Amount;
        existing.Recover = existing.Recover && req.Recover;
        existing.AmountPerLevel += req.AmountPerLevel;
      }
      else
      {
        indexByItem[req.Item] = ordered.Count;
        ordered.Add(new RequirementConfig
        {
          Item = req.Item,
          Amount = req.Amount,
          Recover = req.Recover,
          AmountPerLevel = req.AmountPerLevel
        });
      }
    }
  }
}
