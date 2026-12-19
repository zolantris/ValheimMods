using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using BepInEx.Bootstrap;

namespace ValheimVehicles.Serialization.Snapshots;

public interface IInstalledModProvider
{
  bool IsModInstalled(string modGuid);
}

public sealed class MissingModDependency
{
  public string Guid { get; }
  public string Name { get; }
  public int AffectedPieceCount { get; set; }

  public MissingModDependency(string guid, string name, int affectedPieceCount = 0)
  {
    Guid = guid;
    Name = string.IsNullOrWhiteSpace(name) ? guid : name;
    AffectedPieceCount = affectedPieceCount;
  }
}

public static class VehicleModDependencyChecker
{
  public static List<MissingModDependency> FindMissingMods(
    VehicleSnapshotDocument? document,
    IInstalledModProvider? installedModProvider)
  {
    var missingByGuid = new Dictionary<string, MissingModDependency>(StringComparer.OrdinalIgnoreCase);
    if (document == null || installedModProvider == null)
    {
      return new List<MissingModDependency>();
    }

    if (document.RequiredMods != null)
    {
      foreach (var dep in document.RequiredMods)
      {
        if (dep == null || string.IsNullOrWhiteSpace(dep.Guid)) continue;
        if (installedModProvider.IsModInstalled(dep.Guid)) continue;

        if (!missingByGuid.ContainsKey(dep.Guid))
        {
          missingByGuid[dep.Guid] = new MissingModDependency(dep.Guid, dep.Name);
        }
      }
    }

    if (document.Pieces != null)
    {
      foreach (var piece in document.Pieces)
      {
        if (piece == null || string.IsNullOrWhiteSpace(piece.RequiredModGuid)) continue;
        if (installedModProvider.IsModInstalled(piece.RequiredModGuid)) continue;

        if (!missingByGuid.TryGetValue(piece.RequiredModGuid, out var entry))
        {
          entry = new MissingModDependency(piece.RequiredModGuid, piece.RequiredModName ?? piece.RequiredModGuid);
          missingByGuid[piece.RequiredModGuid] = entry;
        }

        entry.AffectedPieceCount++;
      }
    }

    return new List<MissingModDependency>(missingByGuid.Values);
  }
}

[ExcludeFromCodeCoverage]
public sealed class BepInExInstalledModProvider : IInstalledModProvider
{
  public static readonly BepInExInstalledModProvider Instance = new();

  public bool IsModInstalled(string modGuid)
  {
    if (string.IsNullOrWhiteSpace(modGuid)) return true;
    return Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(modGuid);
  }
}
