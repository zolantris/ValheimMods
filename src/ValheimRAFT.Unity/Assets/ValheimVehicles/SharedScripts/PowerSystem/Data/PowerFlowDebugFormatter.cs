using PowerSystem.Enums;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Text;

namespace PowerSystem.Compute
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

    /// <summary>
    /// Formats detailed debugger output for the Power Settings UI Debugger tab across all power piece types.
    /// </summary>
    public static string FormatDebuggerPanel(
      string pieceLabel,
      PowerSystemComputeData? nodeData,
      PowerSimulationData? simData)
    {
      var sb = new StringBuilder();
      sb.AppendLine($"Piece: {(string.IsNullOrWhiteSpace(pieceLabel) ? "Power Piece" : pieceLabel)}");

      if (nodeData != null)
      {
        var scopeLabel = nodeData.VehicleId != 0 ? $"Vehicle #{nodeData.VehicleId}" : "Base (World)";
        var channelLabel = string.IsNullOrEmpty(nodeData.Channel) ? "(default)" : nodeData.Channel;
        var ignoreVehiclesLabel = nodeData.IgnoreVehicles ? "Yes" : "No";
        sb.AppendLine($"Scope: {scopeLabel} | Channel: {channelLabel} | Sharing: {nodeData.SharingMode} | Ignore Vehicles: {ignoreVehiclesLabel}");
        sb.AppendLine($"Active: {nodeData.IsActive} | Range: {nodeData.ConnectionRange:F1}m");
      }

      if (simData != null)
      {
        sb.AppendLine(FormatRateStatus(simData));
        sb.AppendLine($"Pylons: {simData.Pylons.Count}");
        sb.AppendLine(Format(nodeData != null ? nodeData.NetworkId : simData.NetworkId, simData));
      }
      else
      {
        sb.AppendLine(Format(nodeData != null ? nodeData.NetworkId : string.Empty, null!));
      }

      return sb.ToString().TrimEnd();
    }

    public static string FormatRelativeAge(float ageSeconds)
    {
      if (float.IsNaN(ageSeconds) || float.IsInfinity(ageSeconds) || ageSeconds <= 0f)
      {
        return "0s";
      }

      var totalSeconds = (int)ageSeconds;
      if (totalSeconds < 60)
      {
        return $"-{totalSeconds}s";
      }

      var mins = totalSeconds / 60;
      var secs = totalSeconds % 60;
      return $"-{mins}m {secs:D2}s";
    }

    public static string FormatDemandEventKind(PowerDemandEventKind kind)
    {
      switch (kind)
      {
        case PowerDemandEventKind.ConsumerDemand:
          return "Consumer";
        case PowerDemandEventKind.ConduitCharge:
          return "Charge Plate";
        case PowerDemandEventKind.ConduitDrain:
          return "Drain Plate";
        case PowerDemandEventKind.VehicleCharge:
          return "Vehicle Charge";
        case PowerDemandEventKind.VehicleExport:
          return "Vehicle Export";
        case PowerDemandEventKind.StorageRefill:
          return "Storage Refill";
        default:
          return kind.ToString();
      }
    }

    public static (string TimeCol, string EventCol, string DemandCol, string SupplyCol, string StatusCol) FormatDemandHistoryRow(
      PowerDemandHistoryEntry entry,
      float nowSeconds)
    {
      var age = nowSeconds - entry.TimestampSeconds;
      var timeCol = FormatRelativeAge(age);
      var eventCol = FormatDemandEventKind(entry.Kind);
      var demandCol = entry.DemandAmount > 0f ? $"-{entry.DemandAmount:F1}" : "0.0";
      var supplyCol = $"+{entry.SupplyAmount:F1}";
      var statusCol = entry.Fulfilled ? "Met" : "Low";
      return (timeCol, eventCol, demandCol, supplyCol, statusCol);
    }
  }
}
