using System;
using System.Collections.Generic;

namespace ValheimVehicles.Services;

/// <summary>
/// Extensible registry of piece prefab-name predicates that cannot be placed on moving vehicles.
/// Satellite mods (such as VehicleRails) register rules on Awake so core placement patches stay decoupled.
/// </summary>
public static class VehiclePiecePlacementRules
{
  private static readonly object SyncRoot = new();
  private static readonly List<Func<string, bool>> DisallowedOnVehicleRules = new();

  public static void RegisterDisallowedOnVehicle(Func<string, bool> predicate)
  {
    if (predicate == null) return;
    lock (SyncRoot)
    {
      if (!DisallowedOnVehicleRules.Contains(predicate))
      {
        DisallowedOnVehicleRules.Add(predicate);
      }
    }
  }

  public static bool UnregisterDisallowedOnVehicle(Func<string, bool> predicate)
  {
    if (predicate == null) return false;
    lock (SyncRoot)
    {
      return DisallowedOnVehicleRules.Remove(predicate);
    }
  }

  public static bool IsDisallowedOnVehicle(string? prefabName)
  {
    if (string.IsNullOrEmpty(prefabName)) return false;
    lock (SyncRoot)
    {
      for (var i = 0; i < DisallowedOnVehicleRules.Count; i++)
      {
        if (DisallowedOnVehicleRules[i](prefabName!))
        {
          return true;
        }
      }
    }
    return false;
  }

  public static void Reset()
  {
    lock (SyncRoot)
    {
      DisallowedOnVehicleRules.Clear();
    }
  }
}
