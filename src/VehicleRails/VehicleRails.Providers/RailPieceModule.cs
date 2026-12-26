// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.Interfaces;

namespace VehicleRails.Providers
{
  /// <summary>
  /// Piece-module seam for <c>VehicleRails</c> (Phase 0.3).
  /// Tracks chassis bounds changes for rail platforms.
  /// </summary>
  public sealed class RailPieceModule : IVehiclePieceModule
  {
    public const string Id = "rails";
    public string ModuleId => Id;

    public Bounds LastLocalBounds { get; private set; }
    public bool WasDestroyed { get; private set; }
    public Action<Bounds>? OnBoundsRecalculated { get; set; }

    public void OnPieceAdded(Piece piece, ZNetView? netView)
    {
    }

    public void OnPieceRemoved(Piece piece, ZNetView? netView)
    {
    }

    public void OnVehicleBoundsRecalculated(Bounds localBounds)
    {
      LastLocalBounds = localBounds;
      OnBoundsRecalculated?.Invoke(localBounds);
    }

    public void OnVehicleDestroyed()
    {
      WasDestroyed = true;
    }
  }
}
