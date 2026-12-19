using System.Diagnostics.CodeAnalysis;

namespace ValheimVehicles.Shared.Constants
{
  /// <summary>
  /// Canonical ZDO string keys for the Eitr Logistics Storage Network.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public static class LogisticsZdoVars
  {
    public const string CrateId = "ValheimVehicles_LogisticsCrateId";
    public const string Role = "ValheimVehicles_LogisticsRole";
    public const string SettingsJson = "ValheimVehicles_LogisticsSettingsJson";
    public const string LoopFlagged = "ValheimVehicles_LogisticsLoopFlagged";
    public const string LoopReason = "ValheimVehicles_LogisticsLoopReason";
    public const string LoopItem = "ValheimVehicles_LogisticsLoopItem";
    public const string InsufficientPower = "ValheimVehicles_LogisticsInsufficientPower";
  }
}
