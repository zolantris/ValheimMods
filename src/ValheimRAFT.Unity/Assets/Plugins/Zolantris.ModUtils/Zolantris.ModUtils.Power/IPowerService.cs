// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Cross-mod power network service contract.
  /// Implemented by the PowerSystem module and defaulted to <see cref="FreeEnergyPowerService"/>
  /// when PowerSystem is not installed.
  /// </summary>
  public interface IPowerService
  {
    /// <summary>
    /// True when a real PowerSystem implementation is active; false under the free-energy fallback.
    /// </summary>
    bool IsPowerSystemActive { get; }

    /// <summary>
    /// Configured pylon discovery/link range in meters.
    /// </summary>
    float PylonConnectionRange { get; }

    /// <summary>
    /// Configured simulation/sync distance threshold in meters.
    /// </summary>
    float SimulationDistanceThreshold { get; }

    /// <summary>
    /// True when swivels/mechanisms require power from a network.
    /// </summary>
    bool DoSwivelsRequirePower { get; }

    /// <summary>
    /// Returns available energy and total capacity across storages in the specified network.
    /// Under free-energy fallback returns <see cref="float.PositiveInfinity"/> for non-empty IDs.
    /// </summary>
    void GetNetworkEnergySummary(string networkId, out float available, out float capacity);

    /// <summary>
    /// Returns the localized/formatted required power indicator string for mechanism hover UI.
    /// </summary>
    string GetMechanismRequiredPowerStatus(bool hasPower);

    /// <summary>
    /// Returns a formatted status summary for the specified power network.
    /// </summary>
    string GetNetworkPowerStatusString(string networkId);

    /// <summary>
    /// Returns available energy in the specified network. Under free-energy fallback returns <see cref="float.PositiveInfinity"/>.
    /// </summary>
    float GetAvailableNetworkEnergy(string networkId);

    /// <summary>
    /// Consumes up to <paramref name="requestedAmount"/> energy from the specified network and returns the amount actually consumed.
    /// </summary>
    float ConsumeNetworkEnergy(string networkId, float requestedAmount);

    /// <summary>
    /// Attempts an all-or-nothing energy draw of <paramref name="requiredAmount"/> from the specified network.
    /// </summary>
    bool TryConsumeNetworkEnergy(string networkId, float requiredAmount);

    /// <summary>
    /// Attempts to reserve <paramref name="requiredAmount"/> energy from the specified network for a pending operation.
    /// Call <see cref="RefundReservation"/> if the operation fails or is cancelled.
    /// </summary>
    bool TryReserveNetworkEnergy(string networkId, float requiredAmount, out PowerEnergyReservation? reservation);

    /// <summary>
    /// Refunds a previously created reservation if it has not already been refunded.
    /// </summary>
    void RefundReservation(PowerEnergyReservation? reservation);

    /// <summary>
    /// Finds the nearest power network within <paramref name="maxRange"/> meters of <paramref name="worldPosition"/>.
    /// </summary>
    bool TryFindNearestNetwork(Vector3 worldPosition, float maxRange, out string networkId);

    /// <summary>
    /// Queries total stored energy and capacity across onboard power storages attached to a vehicle.
    /// </summary>
    void GetVehicleOnboardStorageTotals(int vehiclePersistentId, out float totalEnergy, out float totalCapacity);

    /// <summary>
    /// Consumes energy from onboard power storages attached to a vehicle and returns the amount actually consumed.
    /// </summary>
    float ConsumeVehicleOnboardStorageEnergy(int vehiclePersistentId, float amount);

    /// <summary>
    /// Transfers energy from onboard sources and drain conduits into a vehicle's internal buffer.
    /// Returns the amount transferred.
    /// </summary>
    float ChargeVehicleFromOnboardSources(
      int vehiclePersistentId,
      float deltaTime,
      float missingEnergy,
      float maxTransferPerSecond);

    /// <summary>
    /// Emits a PowerSystem transfer visual to a target node (such as a Recall Beacon).
    /// Resolves the transfer origin from the nearest in-range pylon, falling back to the nearest
    /// storage when no pylon is in range. When <paramref name="targetBottomPosition"/> differs from
    /// <paramref name="targetTopPosition"/>, also emits a direct downward bolt between them.
    /// No-op when PowerSystem is not installed.
    /// </summary>
    void EmitNodePowerTransferVisual(
      string networkId,
      int vehiclePersistentId,
      Vector3 targetTopPosition,
      Vector3 targetBottomPosition,
      float maxRange,
      float energyTransferred);

    /// <summary>
    /// Registers a prefab participant so PowerSystem includes its ZDOs in cluster discovery.
    /// </summary>
    void RegisterClusterParticipant(IPowerClusterParticipant participant);

    /// <summary>
    /// Unregisters a previously registered cluster participant by prefab hash.
    /// </summary>
    bool UnregisterClusterParticipant(int prefabHash);

    /// <summary>
    /// Looks up a registered cluster participant by prefab hash.
    /// </summary>
    bool TryGetClusterParticipant(int prefabHash, out IPowerClusterParticipant? participant);

    /// <summary>
    /// Returns all registered cluster participants.
    /// </summary>
    IReadOnlyCollection<IPowerClusterParticipant> GetClusterParticipants();
  }
}
