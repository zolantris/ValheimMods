using System.Diagnostics.CodeAnalysis;

namespace ValheimVehicles.Shared.Constants
{
  /// <summary>
  /// Canonical ZDO string keys for Vehicle Fabrication.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public static class FabricationZdoVars
  {
    public const string BuildZoneOffset = "ValheimVehicles_Fab_BuildZoneOffset";
    public const string BuildZoneYaw = "ValheimVehicles_Fab_BuildZoneYaw";
    public const string BuildZoneSet = "ValheimVehicles_Fab_BuildZoneSet";
    public const string PinnedBlueprint = "ValheimVehicles_Fab_PinnedBlueprint";
    public const string SpawnVehicleType = "ValheimVehicles_Fab_SpawnVehicleType";
    public const string FabricationProtected = "ValheimVehicles_FabricationProtected";
    public const string StationCoreCharge = "ValheimVehicles_Fab_StationCoreCharge";
  }
}
