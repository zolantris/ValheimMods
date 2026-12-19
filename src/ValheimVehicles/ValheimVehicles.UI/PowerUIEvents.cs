// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace ValheimVehicles.UI
{
  /// <summary>
  /// Lightweight event bridge for opening the Power Settings &amp; Debugger UI panel from any power piece.
  /// </summary>
  public static class PowerUIEvents
  {
    public static event Action<ZDO, string>? OpenPowerPieceRequested;

    public static void RequestOpenPowerPiece(ZDO? zdo, string pieceLabel)
    {
      if (zdo == null || !zdo.IsValid()) return;
      PowerSettingsUIPanel.EnsureInstance();
      OpenPowerPieceRequested?.Invoke(zdo, pieceLabel);
    }
  }
}
