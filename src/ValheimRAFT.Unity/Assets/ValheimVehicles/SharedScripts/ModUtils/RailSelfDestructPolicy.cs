using System;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailSelfDestructCheckResult
  {
    Allowed,
    NotARailVehicle,
    AdminRequiredForManyPieces
  }

  /// <summary>
  /// Pure C# policy governing who may self-destruct a rail vehicle, when a
  /// many-pieces warning is required, and when the 0-piece Shift+E interaction
  /// is enabled on the empty rail chassis.
  /// </summary>
  public static class RailSelfDestructPolicy
  {
    public const int DefaultMaxPlayerPieces = 5;

    public static RailSelfDestructCheckResult Evaluate(
      bool isRailVehicle,
      int pieceCount,
      bool isAdmin,
      int maxPlayerPieces = DefaultMaxPlayerPieces)
    {
      if (!isRailVehicle)
      {
        return RailSelfDestructCheckResult.NotARailVehicle;
      }

      var threshold = Math.Max(0, maxPlayerPieces);
      var count = Math.Max(0, pieceCount);

      if (count <= threshold || isAdmin)
      {
        return RailSelfDestructCheckResult.Allowed;
      }

      return RailSelfDestructCheckResult.AdminRequiredForManyPieces;
    }

    public static bool CanZeroPieceShiftDelete(bool isRailVehicle, int pieceCount)
    {
      return isRailVehicle && pieceCount <= 0;
    }

    public static bool ShouldShowManyPiecesWarning(int pieceCount, int maxPlayerPieces = DefaultMaxPlayerPieces)
    {
      var threshold = Math.Max(0, maxPlayerPieces);
      return pieceCount > threshold;
    }

    public static string FormatWarningMessage(int pieceCount)
    {
      var count = Math.Max(0, pieceCount);
      return $"WARNING: You are about to destroy a Rail Vehicle with {count} pieces! " +
             "Click Self-Destruct again within 10 seconds to confirm.";
    }
  }
}
