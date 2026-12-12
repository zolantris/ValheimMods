using UnityEngine;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Thin host seam implemented by BasePiecesController (and mocked with NSubstitute in headless tests).
  /// Standalone Unity-safe: no Valheim or BepInEx dependencies.
  /// </summary>
  public interface IBasePiecesHost
  {
    int PieceCount { get; }
    float CurrentTime { get; }
    bool IsRebuilding { get; }
    bool ShiftAllTrackedPieces(Vector3 negativeLocalShift);
    void ScheduleBoundsRebuild(float delaySeconds);
    void OnOriginRecentered(Vector3 appliedShift);
  }

  /// <summary>
  /// Pure C# core orchestration for BasePiecesController (revision tracking, rebuild throttling,
  /// and bounds-based local origin recentering). Runs identically in Unity and headless dotnet test.
  /// </summary>
  public sealed class BasePiecesCore
  {
    public bool EnableOriginRecentering { get; set; } = true;
    public bool RecenterOnlyXZ { get; set; } = true;
    public float OriginShiftMinDistance { get; set; } = 0.5f;
    public float RebuildPieceMinDelay { get; set; } = 0.1f;
    public float RebuildPieceMaxDelay { get; set; } = 60f;
    public float RebuildBoundsDelayPerPiece { get; set; } = 0.02f;

    public int LastPieceRevision { get; private set; } = 1;
    public int LastRebuildPieceRevision { get; private set; } = -1;
    public int LastRebuildItemCount { get; private set; }
    public float LastRebuildTime { get; private set; }

    public void MarkPieceRevisionChanged()
    {
      LastPieceRevision++;
    }

    public bool TryScheduleBoundsRebuild(IBasePiecesHost host)
    {
      if (host.IsRebuilding) return false;

      var pieceCount = host.PieceCount;
      if (!PiecesRebuildMath.ShouldRebuildBounds(
            LastPieceRevision,
            LastRebuildPieceRevision,
            pieceCount,
            LastRebuildItemCount))
      {
        return false;
      }

      var delay = PiecesRebuildMath.ComputeRebuildDelay(
        pieceCount,
        RebuildBoundsDelayPerPiece,
        RebuildPieceMinDelay,
        RebuildPieceMaxDelay);

      LastRebuildPieceRevision = LastPieceRevision;
      LastRebuildItemCount = pieceCount;
      LastRebuildTime = host.CurrentTime;

      host.ScheduleBoundsRebuild(delay);
      return true;
    }

    public bool TryRecenterPiecesToBounds(IBasePiecesHost host, Bounds bounds)
    {
      if (host.PieceCount <= 0) return false;

      var desiredShift = PiecesRebuildMath.GetDesiredLocalOriginShift(bounds, RecenterOnlyXZ);
      if (!PiecesRebuildMath.ShouldApplyLocalOriginShift(
            desiredShift,
            EnableOriginRecentering,
            OriginShiftMinDistance))
      {
        return false;
      }

      if (!host.ShiftAllTrackedPieces(-desiredShift))
      {
        return false;
      }

      host.OnOriginRecentered(desiredShift);
      return true;
    }
  }
}
