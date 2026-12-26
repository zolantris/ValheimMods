// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Interfaces;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Tracks underwater / water-mask pieces behind the <see cref="IVehiclePieceModule"/> seam (Phase 0.3).
  /// </summary>
  public sealed class UnderwaterPieceModule : IVehiclePieceModule
  {
    public const string Id = "underwater";
    public string ModuleId => Id;

    public HashSet<Piece> TrackedPieces { get; } = new HashSet<Piece>();
    public HashSet<Piece> WaterMasks { get; } = new HashSet<Piece>();
    public Bounds LastLocalBounds { get; private set; }
    public bool WasDestroyed { get; private set; }
    public bool IsWaterZoneServiceActive => WaterZoneServiceRegistry.IsUnderwaterModuleActive;

    public static bool IsWaterMaskPrefab(string? prefabName)
    {
      if (string.IsNullOrEmpty(prefabName)) return false;
      return prefabName!.IndexOf("water_mask", StringComparison.OrdinalIgnoreCase) >= 0 ||
             prefabName.IndexOf("watermask", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsUnderwaterPieceName(string? pieceName)
    {
      if (string.IsNullOrEmpty(pieceName)) return false;
      return IsWaterMaskPrefab(pieceName) ||
             pieceName!.IndexOf("ballast", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("porthole", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public void OnPieceAdded(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      var name = !string.IsNullOrEmpty(piece.name)
        ? piece.name
        : (netView != null && netView.gameObject != null ? netView.gameObject.name : string.Empty);
      if (!IsUnderwaterPieceName(name)) return;

      TrackedPieces.Add(piece);
      if (IsWaterMaskPrefab(name))
      {
        WaterMasks.Add(piece);
      }
    }

    public void OnPieceRemoved(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      TrackedPieces.Remove(piece);
      WaterMasks.Remove(piece);
    }

    public int CollectWaterMasksInArea(Vector3 origin, float radius, List<Piece> results)
    {
      results.Clear();
      if (radius < 0f || WaterMasks.Count == 0) return 0;

      var radiusSq = radius * radius;
      foreach (var mask in WaterMasks)
      {
        if (mask == null || mask.transform == null) continue;
        if ((mask.transform.position - origin).sqrMagnitude <= radiusSq)
        {
          results.Add(mask);
        }
      }

      return results.Count;
    }

    public void OnVehicleBoundsRecalculated(Bounds localBounds)
    {
      LastLocalBounds = localBounds;
    }

    public void OnVehicleDestroyed()
    {
      TrackedPieces.Clear();
      WaterMasks.Clear();
      WasDestroyed = true;
    }
  }
}
