// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Text;

namespace ValheimVehicles.SharedScripts.PowerSystem.Compute
{
  /// <summary>
  /// Pure formatter for the "Power Flow Debugger" hover text. Shared by storage and source (generator) hovers.
  /// </summary>
  public static class PowerFlowDebugFormatter
  {
    /// <summary>
    /// One-line status: Eitr/s generation capacity vs demand (consumers + conduits + storage refill per second).
    /// </summary>
    public static string FormatRateStatus(PowerSimulationData simData)
    {
      if (simData == null) return "";
      GetRates(simData, out var generation, out var demand);
      var state = generation <= 0f ? "<color=#FF4040>No fuel</color>" : demand <= 0f ? "<color=#AAAAAA>Idle</color>" : generation >= demand ? "<color=#00FF00>Meeting demand</color>" : "<color=#FFA500>Under-supplied</color>";
      return $"Eitr/s: +{generation:F1} gen / -{demand:F1} demand ({state})";
    }

    public static void GetRates(PowerSimulationData simData, out float generationPerSecond, out float demandPerSecond)
    {
      generationPerSecond = 0f;
      for (var i = 0; i < simData.Sources.Count; i++)
      {
        generationPerSecond += simData.Sources[i].GetMaxOutputPerSecond();
      }

      var dt = simData.DeltaTime > 0f ? simData.DeltaTime : 1f;
      demandPerSecond = 0f;
      for (var i = 0; i < simData.Consumers.Count; i++)
      {
        demandPerSecond += simData.Consumers[i].GetRequestedEnergy(1f);
      }
      for (var i = 0; i < simData.Conduits.Count; i++)
      {
        var c = simData.Conduits[i];
        if (c.Mode == PowerConduitMode.Charge) demandPerSecond += c.EstimateTotalDemand(dt) / dt;
      }
    }

    public static string Format(string networkId, PowerSimulationData simData)
    {
      var sb = new StringBuilder();
      var hasNetId = !string.IsNullOrEmpty(networkId);
      sb.AppendLine($"<color=#00FFFF>--- Power Flow Debug (Net: {(hasNetId ? networkId : "None")}) ---</color>");

      if (simData == null)
      {
        sb.AppendLine("Network simulation data unavailable.");
        return sb.ToString().TrimEnd();
      }

      var totalStorage = 0f;
      var totalCap = 0f;
      for (var i = 0; i < simData.Storages.Count; i++)
      {
        totalStorage += simData.Storages[i].Energy;
        totalCap += simData.Storages[i].EnergyCapacity;
      }
      sb.AppendLine($"Storages: {simData.Storages.Count} ({totalStorage:F1}/{totalCap:F0} Eitr)");

      var activeSources = 0;
      var totalFuel = 0f;
      for (var i = 0; i < simData.Sources.Count; i++)
      {
        var s = simData.Sources[i];
        if (s.Fuel > 0f) activeSources++;
        totalFuel += s.Fuel;
      }
      sb.AppendLine($"Sources: {simData.Sources.Count} (Active: {activeSources}, Fuel: {totalFuel:F1})");
      for (var i = 0; i < simData.Sources.Count; i++)
      {
        var s = simData.Sources[i];
        var energyPerFuel = s.FuelEnergyYield * s.FuelEfficiency;
        sb.AppendLine($"  [{i}] Fuel {s.Fuel:F2}/{s.FuelCapacity:F0} (+{s.PendingFuel:F2} pending) Running: {s.IsRunning} Eitr/fuel: {energyPerFuel:F1} Burn: {s.FuelConsumptionRate:F2}/s");
      }

      var drainConduits = 0;
      var chargeConduits = 0;
      var activePlayers = 0;
      for (var i = 0; i < simData.Conduits.Count; i++)
      {
        var c = simData.Conduits[i];
        if (c.Mode == PowerConduitMode.Drain) drainConduits++;
        else chargeConduits++;
        activePlayers += c.PlayerPeerToData.Count;
      }
      sb.AppendLine($"Conduits: {drainConduits} Drain / {chargeConduits} Charge (Players: {activePlayers})");

      var activeConsumers = 0;
      var consumerDemand = 0f;
      for (var i = 0; i < simData.Consumers.Count; i++)
      {
        var req = simData.Consumers[i].GetRequestedEnergy(1f);
        if (req > 0f) activeConsumers++;
        consumerDemand += req;
      }
      sb.AppendLine($"Consumers: {simData.Consumers.Count} (Active: {activeConsumers}, ~{consumerDemand:F1}/s)");

      return sb.ToString().TrimEnd();
    }
  }
}
