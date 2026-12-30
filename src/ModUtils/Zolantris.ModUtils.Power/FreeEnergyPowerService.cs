// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Default <see cref="IPowerService"/> implementation used when the standalone PowerSystem mod
  /// is not installed. Energy checks succeed freely without requiring generators or Eitr networks.
  /// </summary>
  public sealed class FreeEnergyPowerService : IPowerService
  {
    public static FreeEnergyPowerService Instance { get; } = new FreeEnergyPowerService();

    private readonly Dictionary<int, IPowerClusterParticipant> _participants = new Dictionary<int, IPowerClusterParticipant>();

    public bool IsPowerSystemActive => false;

    public float PylonConnectionRange => 60f;

    public float SimulationDistanceThreshold => 50f;

    public bool DoSwivelsRequirePower => false;

    public void GetNetworkEnergySummary(string networkId, out float available, out float capacity)
    {
      if (string.IsNullOrEmpty(networkId))
      {
        available = 0f;
        capacity = 0f;
        return;
      }

      available = float.PositiveInfinity;
      capacity = float.PositiveInfinity;
    }

    public string GetMechanismRequiredPowerStatus(bool hasPower)
    {
      return "\u221E";
    }

    public string GetNetworkPowerStatusString(string networkId)
    {
      return string.Empty;
    }

    public float GetAvailableNetworkEnergy(string networkId)
    {
      return float.PositiveInfinity;
    }

    public float ConsumeNetworkEnergy(string networkId, float requestedAmount)
    {
      if (float.IsNaN(requestedAmount) || float.IsInfinity(requestedAmount) || requestedAmount <= 0f)
      {
        return 0f;
      }

      return requestedAmount;
    }

    public bool TryConsumeNetworkEnergy(string networkId, float requiredAmount)
    {
      if (float.IsNaN(requiredAmount) || float.IsInfinity(requiredAmount))
      {
        return false;
      }

      return true;
    }

    public bool TryReserveNetworkEnergy(
      string networkId,
      float requiredAmount,
      out PowerEnergyReservation? reservation)
    {
      if (float.IsNaN(requiredAmount) || float.IsInfinity(requiredAmount))
      {
        reservation = null;
        return false;
      }

      reservation = PowerEnergyReservation.CreateFreeEnergy(networkId, requiredAmount);
      return true;
    }

    public void RefundReservation(PowerEnergyReservation? reservation)
    {
      reservation?.Refund();
    }

    public bool TryFindNearestNetwork(Vector3 worldPosition, float maxRange, out string networkId)
    {
      networkId = string.Empty;
      return false;
    }

    public void GetVehicleOnboardStorageTotals(int vehiclePersistentId, out float totalEnergy, out float totalCapacity)
    {
      totalEnergy = 0f;
      totalCapacity = 0f;
    }

    public float ConsumeVehicleOnboardStorageEnergy(int vehiclePersistentId, float amount)
    {
      return 0f;
    }

    public float ChargeVehicleFromOnboardSources(
      int vehiclePersistentId,
      float deltaTime,
      float missingEnergy,
      float maxTransferPerSecond)
    {
      return 0f;
    }

    public void EmitNodePowerTransferVisual(
      string networkId,
      int vehiclePersistentId,
      Vector3 targetTopPosition,
      Vector3 targetBottomPosition,
      float maxRange,
      float energyTransferred)
    {
    }

    public void RegisterClusterParticipant(IPowerClusterParticipant participant)
    {
      if (participant == null) throw new ArgumentNullException(nameof(participant));
      _participants[participant.PrefabHash] = participant;
    }

    public bool UnregisterClusterParticipant(int prefabHash)
    {
      return _participants.Remove(prefabHash);
    }

    public bool TryGetClusterParticipant(int prefabHash, out IPowerClusterParticipant? participant)
    {
      return _participants.TryGetValue(prefabHash, out participant);
    }

    public IReadOnlyCollection<IPowerClusterParticipant> GetClusterParticipants()
    {
      return _participants.Values;
    }

    internal void ClearParticipants()
    {
      _participants.Clear();
    }
  }
}
