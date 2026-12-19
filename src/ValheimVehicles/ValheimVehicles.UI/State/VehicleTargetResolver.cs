using System.Collections.Generic;

namespace ValheimVehicles.UI.State;

public readonly struct VehicleTargetResolution<T> where T : class
{
  public bool Success { get; }
  public bool IsAmbiguous { get; }
  public T? Target { get; }
  public string ErrorMessage { get; }

  public VehicleTargetResolution(bool success, bool isAmbiguous, T? target, string errorMessage)
  {
    Success = success;
    IsAmbiguous = isAmbiguous;
    Target = target;
    ErrorMessage = errorMessage;
  }
}

/// <summary>
/// Resolves a single target vehicle from looked-at and onboard candidates.
/// Errors out if zero or multiple distinct vehicles are matched.
/// </summary>
public static class VehicleTargetResolver
{
  public static VehicleTargetResolution<T> Resolve<T>(
    IReadOnlyList<T>? lookedAtCandidates,
    T? onboardVehicle,
    IEqualityComparer<T>? comparer = null) where T : class
  {
    var eq = comparer ?? EqualityComparer<T>.Default;
    var distinct = new List<T>();

    if (lookedAtCandidates != null)
    {
      for (var i = 0; i < lookedAtCandidates.Count; i++)
      {
        var candidate = lookedAtCandidates[i];
        if (candidate == null) continue;
        if (!Contains(distinct, candidate, eq))
        {
          distinct.Add(candidate);
        }
      }
    }

    if (onboardVehicle != null && !Contains(distinct, onboardVehicle, eq))
    {
      distinct.Add(onboardVehicle);
    }

    if (distinct.Count == 0)
    {
      return new VehicleTargetResolution<T>(
        false, false, null,
        "Error: No target vehicle found. Stand on a vehicle or look directly at one.");
    }

    if (distinct.Count > 1)
    {
      return new VehicleTargetResolution<T>(
        false, true, null,
        $"Error: Multiple vehicles detected ({distinct.Count}). Stand on or look directly at a single vehicle.");
    }

    return new VehicleTargetResolution<T>(true, false, distinct[0], string.Empty);
  }

  private static bool Contains<T>(List<T> list, T item, IEqualityComparer<T> eq) where T : class
  {
    for (var i = 0; i < list.Count; i++)
    {
      if (eq.Equals(list[i], item)) return true;
    }

    return false;
  }
}
