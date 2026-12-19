using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Classifies vehicle pieces into build complexity tiers and sorts them for animated
  /// fabrication while preserving swivel parent-before-child topological dependencies.
  /// </summary>
  public static class FabricationPieceSorter
  {
    public static FabricationPieceTier ClassifyTier(FabricationPieceDescriptor piece)
    {
      if (piece.HasSwivel || piece.HasRope || piece.HasSail || piece.SwivelParentId != 0)
      {
        return FabricationPieceTier.Complex;
      }

      var name = piece.PrefabName ?? string.Empty;
      if (ContainsAny(name, "hull", "keel", "rib", "prow", "stern", "slab", "platform", "chassis"))
      {
        return FabricationPieceTier.Hull;
      }

      if (ContainsAny(name, "floor", "wall", "beam", "post", "pillar", "plank", "deck"))
      {
        return FabricationPieceTier.Structural;
      }

      if (ContainsAny(name, "roof", "stair", "ladder", "railing", "trim", "arch", "gate", "door", "window", "shutter"))
      {
        return FabricationPieceTier.TrimAndRoof;
      }

      if (ContainsAny(name, "swivel", "rope", "sail", "rudder", "wheel", "cannon", "anchor", "power", "pylon", "conduit", "engine", "mechanism", "mast", "ram"))
      {
        return FabricationPieceTier.Complex;
      }

      return FabricationPieceTier.Utility;
    }

    /// <summary>
    /// Returns pieces ordered by complexity tier (Hull -> Structural -> TrimAndRoof -> Utility -> Complex),
    /// with swivel parent-before-child dependency order guaranteed even if a child has a lower tier.
    /// Cycles or missing parents are handled gracefully without dropping pieces.
    /// </summary>
    public static List<FabricationPieceDescriptor> SortForFabrication(IReadOnlyList<FabricationPieceDescriptor> pieces)
    {
      if (pieces == null || pieces.Count == 0)
      {
        return new List<FabricationPieceDescriptor>();
      }

      // Map persistentId -> index in input list for dependency resolution.
      var idToIndex = new Dictionary<int, int>(pieces.Count);
      for (var i = 0; i < pieces.Count; i++)
      {
        var pid = pieces[i].PersistentId;
        if (pid != 0 && !idToIndex.ContainsKey(pid))
        {
          idToIndex[pid] = i;
        }
      }

      // Compute dependency depth for each piece (0 = no valid parent in list).
      var depths = new int[pieces.Count];
      var tiers = new FabricationPieceTier[pieces.Count];
      for (var i = 0; i < pieces.Count; i++)
      {
        tiers[i] = ClassifyTier(pieces[i]);
        depths[i] = ComputeDependencyDepth(i, pieces, idToIndex);
      }

      var indices = new List<int>(pieces.Count);
      for (var i = 0; i < pieces.Count; i++)
      {
        indices.Add(i);
      }

      indices.Sort((a, b) =>
      {
        // Parents must always come before children.
        var depthCmp = depths[a].CompareTo(depths[b]);
        if (depthCmp != 0)
        {
          return depthCmp;
        }

        // Within the same dependency depth, sort by complexity tier.
        var tierCmp = tiers[a].CompareTo(tiers[b]);
        if (tierCmp != 0)
        {
          return tierCmp;
        }

        // Deterministic tie-breaker by original index.
        return pieces[a].OriginalIndex.CompareTo(pieces[b].OriginalIndex);
      });

      var result = new List<FabricationPieceDescriptor>(pieces.Count);
      for (var i = 0; i < indices.Count; i++)
      {
        result.Add(pieces[indices[i]]);
      }

      return result;
    }

    private static int ComputeDependencyDepth(
      int index,
      IReadOnlyList<FabricationPieceDescriptor> pieces,
      Dictionary<int, int> idToIndex)
    {
      var depth = 0;
      var current = index;
      var visited = new HashSet<int> { current };

      while (true)
      {
        var parentId = pieces[current].SwivelParentId;
        if (parentId == 0 || !idToIndex.TryGetValue(parentId, out var parentIndex))
        {
          break;
        }

        if (!visited.Add(parentIndex))
        {
          // Cycle detected; break deterministically.
          break;
        }

        depth++;
        current = parentIndex;
      }

      return depth;
    }

    private static bool ContainsAny(string source, params string[] tokens)
    {
      for (var i = 0; i < tokens.Length; i++)
      {
        if (source.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
        {
          return true;
        }
      }

      return false;
    }
  }
}
