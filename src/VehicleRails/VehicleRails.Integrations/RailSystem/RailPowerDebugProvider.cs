// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Text;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Integrations.RailSystem
{
  /// <summary>
  /// Appends rail station &amp; charging rail car diagnostics to PowerStorage hover text
  /// through <see cref="PowerNetworkDebugRegistry"/> so PowerSystem holds zero reference to RailSystem.
  /// </summary>
  public static class RailPowerDebugProvider
  {
    public const string ProviderId = "rail-system";

    public static void Register()
    {
      PowerNetworkDebugRegistry.RegisterProvider(
        ProviderId,
        networkId => FormatRailNetworkDebug(networkId, RailNetworkController.Instance?.Simulation));
    }

    public static bool Unregister()
    {
      return PowerNetworkDebugRegistry.UnregisterProvider(ProviderId);
    }

    public static string? FormatRailNetworkDebug(string networkId, RailNetworkSimulationCore? simulation)
    {
      if (string.IsNullOrEmpty(networkId) || simulation == null)
      {
        return null;
      }

      var linkedStations = 0;
      var chargingCars = 0;
      StringBuilder? sb = null;

      foreach (var st in simulation.Graph.Stations.Values)
      {
        if (st == null || !string.Equals(st.PowerNetworkId, networkId, StringComparison.Ordinal))
        {
          continue;
        }

        linkedStations++;
        foreach (var car in simulation.Cars.Values)
        {
          if (car == null || car.Status != RailCarStatus.Docked) continue;
          if (!string.Equals(car.CurrentStationId, st.StationId, StringComparison.Ordinal)) continue;
          if (car.OnboardEitr + 0.01f < car.OnboardEitrCapacity)
          {
            chargingCars++;
            sb ??= new StringBuilder();
            sb.AppendLine($"<color=#FFA500>  -> Charging Rail Car '{car.Name}' at {st.Name}: {car.OnboardEitr:F1}/{car.OnboardEitrCapacity:F0}</color>");
          }
        }
      }

      if (linkedStations > 0 && chargingCars == 0)
      {
        return $"Rail Stations Linked: {linkedStations} (0 cars charging)";
      }

      return sb != null ? sb.ToString().TrimEnd() : null;
    }
  }
}
