using UnityEngine;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Standalone Unity-safe math and scheduling helpers for BasePiecesController
  /// and VehiclePiecesController (no Valheim or BepInEx dependencies).
  /// </summary>
  public static class PiecesRebuildMath
  {
    public static Vector3 GetDesiredLocalOriginShift(Bounds bounds, bool recenterOnlyXZ)
    {
      return recenterOnlyXZ
        ? new Vector3(bounds.center.x, 0f, bounds.center.z)
        : bounds.center;
    }

    public static bool ShouldApplyLocalOriginShift(
      Vector3 localShift,
      bool enableOriginRecentering,
      float originShiftMinDistance)
    {
      if (!enableOriginRecentering) return false;
      var minDist = Mathf.Max(0f, originShiftMinDistance);
      return localShift.sqrMagnitude >= minDist * minDist;
    }

    public static float ComputeRebuildDelay(
      int pieceCount,
      float delayPerPiece,
      float minDelay,
      float maxDelay)
    {
      var count = Mathf.Max(0, pieceCount);
      var raw = count * Mathf.Max(0f, delayPerPiece);
      return Mathf.Clamp(raw, minDelay, Mathf.Max(minDelay, maxDelay));
    }

    public static bool ShouldRebuildBounds(
      int currentRevision,
      int lastRebuiltRevision,
      int currentPieceCount,
      int lastRebuiltPieceCount)
    {
      return currentRevision != lastRebuiltRevision ||
             currentPieceCount != lastRebuiltPieceCount;
    }
  }
}
