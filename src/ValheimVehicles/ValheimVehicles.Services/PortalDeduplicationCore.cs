using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

public readonly struct VehiclePortalCandidate<T>
{
  public readonly T PortalRef;
  public readonly int PrefabHash;
  public readonly Vector3 LocalPosition;
  public readonly string Tag;
  public readonly long StableId;

  public VehiclePortalCandidate(
    T portalRef,
    int prefabHash,
    Vector3 localPosition,
    string? tag,
    long stableId)
  {
    PortalRef = portalRef;
    PrefabHash = prefabHash;
    LocalPosition = localPosition;
    Tag = tag ?? string.Empty;
    StableId = stableId;
  }
}

/// <summary>
/// Pure C# deduplication helpers for vehicle-attached portals and ZDOMan portal sector maps.
/// </summary>
public static class PortalDeduplicationCore
{
  public const float DefaultPositionEpsilon = 0.25f;

  private readonly struct PortalBucketKey : IEquatable<PortalBucketKey>
  {
    public readonly int PrefabHash;
    public readonly int X;
    public readonly int Y;
    public readonly int Z;

    public PortalBucketKey(int prefabHash, int x, int y, int z)
    {
      PrefabHash = prefabHash;
      X = x;
      Y = y;
      Z = z;
    }

    public bool Equals(PortalBucketKey other) =>
      PrefabHash == other.PrefabHash && X == other.X && Y == other.Y && Z == other.Z;

    public override bool Equals(object? obj) => obj is PortalBucketKey other && Equals(other);

    public override int GetHashCode()
    {
      unchecked
      {
        var hash = PrefabHash;
        hash = (hash * 397) ^ X;
        hash = (hash * 397) ^ Y;
        hash = (hash * 397) ^ Z;
        return hash;
      }
    }
  }

  /// <summary>
  /// Identifies duplicate portals on a single vehicle that share the same prefab hash
  /// and occupy the same quantized local position cell.
  /// Keeps one canonical portal per cell (preferring a non-empty tag, then lowest StableId).
  /// </summary>
  public static List<T> SelectDuplicateVehiclePortals<T>(
    IReadOnlyList<VehiclePortalCandidate<T>>? candidates,
    float positionEpsilon = DefaultPositionEpsilon)
  {
    var duplicates = new List<T>();
    if (candidates == null || candidates.Count <= 1) return duplicates;

    var cellSize = float.IsNaN(positionEpsilon) || float.IsInfinity(positionEpsilon) || positionEpsilon <= 0f
      ? DefaultPositionEpsilon
      : positionEpsilon;

    var buckets = new Dictionary<PortalBucketKey, VehiclePortalCandidate<T>>();
    var seenStableIds = new HashSet<long>();

    for (var i = 0; i < candidates.Count; i++)
    {
      var candidate = candidates[i];
      if (!IsFinite(candidate.LocalPosition)) continue;
      // Ignore duplicate references to the exact same underlying entity so callers
      // never destroy the canonical portal ZDO due to duplicate list entries.
      if (!seenStableIds.Add(candidate.StableId)) continue;

      var key = new PortalBucketKey(
        candidate.PrefabHash,
        Mathf.RoundToInt(candidate.LocalPosition.x / cellSize),
        Mathf.RoundToInt(candidate.LocalPosition.y / cellSize),
        Mathf.RoundToInt(candidate.LocalPosition.z / cellSize));

      if (!buckets.TryGetValue(key, out var keeper))
      {
        buckets[key] = candidate;
        continue;
      }

      if (ShouldReplaceKeeper(keeper, candidate))
      {
        duplicates.Add(keeper.PortalRef);
        buckets[key] = candidate;
      }
      else
      {
        duplicates.Add(candidate.PortalRef);
      }
    }

    return duplicates;
  }

  private static bool ShouldReplaceKeeper<T>(
    VehiclePortalCandidate<T> currentKeeper,
    VehiclePortalCandidate<T> challenger)
  {
    var keeperHasTag = !string.IsNullOrWhiteSpace(currentKeeper.Tag);
    var challengerHasTag = !string.IsNullOrWhiteSpace(challenger.Tag);

    if (challengerHasTag != keeperHasTag)
      return challengerHasTag;

    return challenger.StableId < currentKeeper.StableId;
  }

  /// <summary>
  /// Deduplicates a ZDOMan-style sector-to-portal map in place:
  /// removes invalid portals, ensures each valid portal appears at most once across all sectors
  /// (placed in its expected sector), and prunes empty sector buckets.
  /// Returns true if the map was modified.
  /// </summary>
  public static bool DeduplicatePortalObjectsMap<TSector, TPortal>(
    IDictionary<TSector, List<TPortal>>? portalObjects,
    Func<TPortal, bool>? isValid,
    Func<TPortal, TSector>? getExpectedSector)
    where TSector : notnull
  {
    if (portalObjects == null || isValid == null || getExpectedSector == null || portalObjects.Count == 0)
      return false;

    var changed = false;
    var sectorComparer = EqualityComparer<TSector>.Default;
    var seen = new HashSet<TPortal>();
    List<TPortal>? misplacedPortals = null;
    List<TSector>? emptySectors = null;

    foreach (var kvp in portalObjects)
    {
      var list = kvp.Value;
      if (list == null)
      {
        (emptySectors ??= new List<TSector>()).Add(kvp.Key);
        changed = true;
        continue;
      }

      for (var i = list.Count - 1; i >= 0; i--)
      {
        var portal = list[i];
        if (portal == null || !isValid(portal))
        {
          list.RemoveAt(i);
          changed = true;
          continue;
        }

        var expectedSector = getExpectedSector(portal);
        var inExpectedSector = sectorComparer.Equals(kvp.Key, expectedSector);

        if (!inExpectedSector)
        {
          list.RemoveAt(i);
          if (seen.Add(portal))
          {
            (misplacedPortals ??= new List<TPortal>()).Add(portal);
          }
          changed = true;
          continue;
        }

        if (!seen.Add(portal))
        {
          list.RemoveAt(i);
          changed = true;
        }
      }

      if (list.Count == 0)
      {
        (emptySectors ??= new List<TSector>()).Add(kvp.Key);
      }
    }

    if (emptySectors != null)
    {
      foreach (var emptyKey in emptySectors)
      {
        if (portalObjects.Remove(emptyKey))
          changed = true;
      }
    }

    if (misplacedPortals != null)
    {
      foreach (var portal in misplacedPortals)
      {
        var expectedSector = getExpectedSector(portal);
        if (!portalObjects.TryGetValue(expectedSector, out var targetList) || targetList == null)
        {
          targetList = new List<TPortal>();
          portalObjects[expectedSector] = targetList;
        }

        targetList.Add(portal);
        changed = true;
      }
    }

    return changed;
  }

  private static bool IsFinite(Vector3 v)
  {
    return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
             float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
  }
}
