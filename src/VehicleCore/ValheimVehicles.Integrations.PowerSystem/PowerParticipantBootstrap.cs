// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Services
{
  /// <summary>
  /// Transitional bootstrap registering non-PowerSystem cluster participants
  /// (Swivel, LandVehicle, Rail Relay Spire, Vehicle Station) through
  /// <see cref="PowerServiceRegistry.RegisterClusterParticipant"/> so
  /// <see cref="PowerSystemClusterManager"/> carries zero hard dependencies on those modules.
  /// During Phases 2–6 each participant moves to its owning plugin's <c>Awake()</c>.
  /// </summary>
  public static class PowerParticipantBootstrap
  {
    public const float RelaySpireMinJoinRange = 64f;

    public static int RegisterBuiltInParticipants()
    {
      var count = 0;

      PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
        PrefabNames.SwivelPrefabName.GetStableHashCode(),
        PrefabNames.SwivelPrefabName,
        PowerClusterRole.Consumer));
      count++;

      PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
        PrefabNames.LandVehicle.GetStableHashCode(),
        PrefabNames.LandVehicle,
        PowerClusterRole.None));
      count++;

      PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
        PrefabNames.VehicleStation.GetStableHashCode(),
        PrefabNames.VehicleStation,
        PowerClusterRole.Storage,
        RelaySpireMinJoinRange));
      count++;

      return count;
    }
  }
}
