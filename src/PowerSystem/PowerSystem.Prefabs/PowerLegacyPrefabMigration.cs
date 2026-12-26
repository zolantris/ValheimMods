using System;
using System.Collections.Generic;
using Zolantris.ModUtils;

namespace PowerSystem.Prefabs;

/// <summary>
/// Standalone legacy prefab alias migration for <c>PowerSystem</c> installations running
/// without <c>VehicleCore</c> (Section 5).
/// </summary>
public static class PowerLegacyPrefabMigration
{
  private static readonly object SyncRoot = new();
  private static readonly Dictionary<string, string> LegacyToTargetNames =
    new(StringComparer.Ordinal);
  private static readonly Dictionary<int, int> LegacyToTargetHashes = new();

  public static void RegisterAlias(string legacyPrefabName, string targetPrefabName)
  {
    if (string.IsNullOrWhiteSpace(legacyPrefabName) || string.IsNullOrWhiteSpace(targetPrefabName))
    {
      return;
    }

    var legacy = legacyPrefabName.Trim();
    var target = targetPrefabName.Trim();
    lock (SyncRoot)
    {
      LegacyToTargetNames[legacy] = target;
      var legacyHash = legacy.GetStableHashCode();
      var targetHash = target.GetStableHashCode();
      if (legacyHash != targetHash)
      {
        LegacyToTargetHashes[legacyHash] = targetHash;
      }
    }
  }

  public static bool HasAliases
  {
    get
    {
      lock (SyncRoot)
      {
        return LegacyToTargetNames.Count > 0;
      }
    }
  }

  public static int ApplyToScene(ZNetScene? scene)
  {
    if (scene == null || scene.m_namedPrefabs == null)
    {
      return 0;
    }

    KeyValuePair<string, string>[] snapshot;
    lock (SyncRoot)
    {
      if (LegacyToTargetNames.Count == 0)
      {
        return 0;
      }

      snapshot = new KeyValuePair<string, string>[LegacyToTargetNames.Count];
      var idx = 0;
      foreach (var kvp in LegacyToTargetNames)
      {
        snapshot[idx++] = kvp;
      }
    }

    var aliasesApplied = 0;
    for (var i = 0; i < snapshot.Length; i++)
    {
      var legacyHash = snapshot[i].Key.GetStableHashCode();
      var targetHash = snapshot[i].Value.GetStableHashCode();
      if (legacyHash == targetHash || scene.m_namedPrefabs.ContainsKey(legacyHash))
      {
        continue;
      }

      if (scene.m_namedPrefabs.TryGetValue(targetHash, out var targetPrefab) && targetPrefab != null)
      {
        scene.m_namedPrefabs[legacyHash] = targetPrefab;
        aliasesApplied++;
      }
    }

    if (aliasesApplied > 0)
    {
      LoggerProvider.LogInfo($"[PowerLegacyPrefabMigration] Applied {aliasesApplied} standalone alias(es).");
    }

    return aliasesApplied;
  }

  public static bool TryMigrateZdo(ZDO? zdo, Func<ZDO, bool> isOwner, Action<ZDO, int> setPrefabHash)
  {
    if (zdo == null || !zdo.IsValid() || zdo.m_uid == ZDOID.None || isOwner == null || setPrefabHash == null)
    {
      return false;
    }

    int targetHash;
    lock (SyncRoot)
    {
      if (LegacyToTargetHashes.Count == 0 ||
          !LegacyToTargetHashes.TryGetValue(zdo.GetPrefab(), out targetHash))
      {
        return false;
      }
    }

    if (!isOwner(zdo))
    {
      return false;
    }

    setPrefabHash(zdo, targetHash);
    return true;
  }

  public static void Reset()
  {
    lock (SyncRoot)
    {
      LegacyToTargetNames.Clear();
      LegacyToTargetHashes.Clear();
    }
  }
}
