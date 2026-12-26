// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;

namespace ValheimVehicles.Prefabs
{
  /// <summary>
  /// Declarative entry describing a v6 prefab that moved into a standalone modular package.
  /// Lives in VehicleCore so ValheimRAFT is never required just to preserve legacy pointers.
  /// </summary>
  public readonly struct LegacyPrefabEntry
  {
    public string LegacyPrefabName { get; }
    public string TargetPrefabName { get; }
    public string TargetModGuid { get; }
    public string TargetPackageName { get; }
    public int LegacyPrefabHash { get; }
    public int TargetPrefabHash { get; }
    public bool IsRenamed => !string.Equals(LegacyPrefabName, TargetPrefabName, StringComparison.Ordinal);

    public LegacyPrefabEntry(
      string legacyPrefabName,
      string targetPrefabName,
      string targetModGuid,
      string targetPackageName)
    {
      if (string.IsNullOrWhiteSpace(legacyPrefabName))
      {
        throw new ArgumentException("LegacyPrefabName must not be null or whitespace.", nameof(legacyPrefabName));
      }

      if (string.IsNullOrWhiteSpace(targetPrefabName))
      {
        throw new ArgumentException("TargetPrefabName must not be null or whitespace.", nameof(targetPrefabName));
      }

      if (string.IsNullOrWhiteSpace(targetModGuid))
      {
        throw new ArgumentException("TargetModGuid must not be null or whitespace.", nameof(targetModGuid));
      }

      if (string.IsNullOrWhiteSpace(targetPackageName))
      {
        throw new ArgumentException("TargetPackageName must not be null or whitespace.", nameof(targetPackageName));
      }

      LegacyPrefabName = legacyPrefabName.Trim();
      TargetPrefabName = targetPrefabName.Trim();
      TargetModGuid = targetModGuid.Trim();
      TargetPackageName = targetPackageName.Trim();
      LegacyPrefabHash = LegacyPrefabName.GetStableHashCode();
      TargetPrefabHash = TargetPrefabName.GetStableHashCode();
    }
  }

  public enum LegacyPrefabResolutionKind
  {
    AlreadyRegistered = 0,
    RegisterAlias = 1,
    RegisterPreservationStub = 2
  }

  public readonly struct LegacyPrefabResolution
  {
    public LegacyPrefabEntry Entry { get; }
    public LegacyPrefabResolutionKind Action { get; }

    public LegacyPrefabResolution(LegacyPrefabEntry entry, LegacyPrefabResolutionKind action)
    {
      Entry = entry;
      Action = action;
    }
  }

  /// <summary>
  /// Two-layer migration & preservation catalog (Section 5 of modular-lib-migration).
  /// Resolves every moved prefab after all installed mods register with ZNetScene:
  /// Case A (target installed): registers rename alias if hashes differ and auto-migrates ZDOs.
  /// Case B (target missing): requests a non-destructive preservation stub so saved pieces keep all ZDO state.
  /// </summary>
  public static class LegacyPrefabCatalog
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, LegacyPrefabEntry> EntriesByName =
      new Dictionary<string, LegacyPrefabEntry>(StringComparer.Ordinal);
    private static readonly Dictionary<int, LegacyPrefabEntry> EntriesByHash =
      new Dictionary<int, LegacyPrefabEntry>();

    public static void Register(LegacyPrefabEntry entry)
    {
      if (string.IsNullOrWhiteSpace(entry.LegacyPrefabName))
      {
        throw new ArgumentException("Entry must have a valid LegacyPrefabName.", nameof(entry));
      }

      lock (SyncRoot)
      {
        EntriesByName[entry.LegacyPrefabName] = entry;
        EntriesByHash[entry.LegacyPrefabHash] = entry;
      }
    }

    public static void RegisterRange(IEnumerable<LegacyPrefabEntry> entries)
    {
      if (entries == null) throw new ArgumentNullException(nameof(entries));

      foreach (var entry in entries)
      {
        Register(entry);
      }
    }

    public static bool TryGetByLegacyName(string legacyPrefabName, out LegacyPrefabEntry entry)
    {
      entry = default;
      if (string.IsNullOrWhiteSpace(legacyPrefabName)) return false;

      lock (SyncRoot)
      {
        return EntriesByName.TryGetValue(legacyPrefabName.Trim(), out entry);
      }
    }

    public static bool TryGetByLegacyHash(int legacyPrefabHash, out LegacyPrefabEntry entry)
    {
      lock (SyncRoot)
      {
        return EntriesByHash.TryGetValue(legacyPrefabHash, out entry);
      }
    }

    public static IReadOnlyCollection<LegacyPrefabEntry> GetAllEntries()
    {
      lock (SyncRoot)
      {
        return new List<LegacyPrefabEntry>(EntriesByName.Values);
      }
    }

    /// <summary>
    /// Evaluates every registered legacy entry against the active scene prefabs.
    /// </summary>
    public static List<LegacyPrefabResolution> ResolveAgainstScene(Func<string, bool> hasPrefabInScene)
    {
      if (hasPrefabInScene == null) throw new ArgumentNullException(nameof(hasPrefabInScene));

      List<LegacyPrefabEntry> snapshot;
      lock (SyncRoot)
      {
        snapshot = new List<LegacyPrefabEntry>(EntriesByName.Values);
      }

      var resolutions = new List<LegacyPrefabResolution>(snapshot.Count);
      for (var i = 0; i < snapshot.Count; i++)
      {
        var entry = snapshot[i];
        var hasTarget = hasPrefabInScene(entry.TargetPrefabName);
        if (hasTarget)
        {
          var action = entry.IsRenamed
            ? LegacyPrefabResolutionKind.RegisterAlias
            : LegacyPrefabResolutionKind.AlreadyRegistered;
          resolutions.Add(new LegacyPrefabResolution(entry, action));
          continue;
        }

        if (hasPrefabInScene(entry.LegacyPrefabName))
        {
          resolutions.Add(new LegacyPrefabResolution(entry, LegacyPrefabResolutionKind.AlreadyRegistered));
          continue;
        }

        resolutions.Add(new LegacyPrefabResolution(entry, LegacyPrefabResolutionKind.RegisterPreservationStub));
      }

      return resolutions;
    }

    /// <summary>
    /// Builds a legacy-hash -> target-hash rewrite map for all <see cref="LegacyPrefabResolutionKind.RegisterAlias"/> resolutions.
    /// </summary>
    public static Dictionary<int, int> BuildHashMigrationMap(IEnumerable<LegacyPrefabResolution> resolutions)
    {
      var map = new Dictionary<int, int>();
      if (resolutions == null) return map;

      foreach (var resolution in resolutions)
      {
        if (resolution.Action == LegacyPrefabResolutionKind.RegisterAlias &&
            resolution.Entry.LegacyPrefabHash != resolution.Entry.TargetPrefabHash)
        {
          map[resolution.Entry.LegacyPrefabHash] = resolution.Entry.TargetPrefabHash;
        }
      }

      return map;
    }

    /// <summary>
    /// One-pass ZDO prefab-hash migration sweep with empty-map fast-path and ownership guard.
    /// </summary>
    public static int MigrateZdos(
      IEnumerable<ZDO>? zdos,
      IReadOnlyDictionary<int, int>? legacyToTargetHashMap,
      Func<ZDO, bool> isOwner,
      Action<ZDO, int> setPrefabHash)
    {
      if (isOwner == null) throw new ArgumentNullException(nameof(isOwner));
      if (setPrefabHash == null) throw new ArgumentNullException(nameof(setPrefabHash));

      if (zdos == null || legacyToTargetHashMap == null || legacyToTargetHashMap.Count == 0)
      {
        return 0;
      }

      var migrated = 0;
      foreach (var zdo in zdos)
      {
        if (zdo == null || !zdo.IsValid()) continue;
        if (!legacyToTargetHashMap.TryGetValue(zdo.GetPrefab(), out var targetHash)) continue;
        if (!isOwner(zdo)) continue;

        setPrefabHash(zdo, targetHash);
        migrated++;
      }

      return migrated;
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        EntriesByName.Clear();
        EntriesByHash.Clear();
      }
    }
  }
}
