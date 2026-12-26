using UnityEngine;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Services;

/// <summary>
/// Production implementation of <see cref="IRailPowerHarnessSimulation"/> backed by
/// <see cref="PowerSourceComponent"/>, <see cref="PowerStorageComponent"/>, and
/// <see cref="PowerSystemSimulator.Simulate"/>.
/// </summary>
public sealed class PowerSystemHarnessSimulation : IRailPowerHarnessSimulation
{
  private PowerSourceComponent? _source;
  private PowerStorageComponent? _storage;
  private readonly PowerSimulationData _simulation = new();

  public bool HasStorage => _simulation.Storages.Count > 0;

  public float AvailableEnergy => _simulation.Storages.Count > 0
    ? Mathf.Max(0f, _simulation.Storages[0].EstimateAvailableEnergy())
    : 0f;

  public void BindSceneObjects(
    string networkId,
    float sourceOutputPerSecond,
    float storageCapacity,
    float storageEnergy)
  {
    _simulation.NetworkId = networkId;
    _simulation.Sources.Clear();
    _simulation.Storages.Clear();
    _source = null;
    _storage = null;

    var sourceObject = GameObject.Find("PowerSource_Plains");
    if (sourceObject != null)
    {
      _source = sourceObject.GetComponentInChildren<PowerSourceComponent>(true);
      if (_source != null)
      {
        _source.Data.IsValid = true;
        _source.Data.OutputRate = sourceOutputPerSecond;
        _source.Data.SetFuel(_source.Data.FuelCapacity);
        _source.Data.SetNetworkId(_simulation.NetworkId);
        _simulation.Sources.Add(_source.Data);
      }
    }

    var storageObject = GameObject.Find("PowerStorage_Mountain");
    if (storageObject != null)
    {
      _storage = storageObject.GetComponentInChildren<PowerStorageComponent>(true);
      if (_storage != null)
      {
        _storage.Data.EnergyCapacity = storageCapacity;
        _storage.Data.SetEnergy(storageEnergy);
        _storage.Data.SetNetworkId(_simulation.NetworkId);
        _simulation.Storages.Add(_storage.Data);
      }
    }
  }

  public float Step(float deltaTime, float sourceOutputPerSecond, float storageCapacity)
  {
    if (_source != null) _source.Data.OutputRate = sourceOutputPerSecond;
    if (_storage != null) _storage.Data.EnergyCapacity = storageCapacity;

    _simulation.DeltaTime = deltaTime;
    PowerSystemSimulator.Simulate(_simulation);

    return AvailableEnergy;
  }

  public float Consume(float amount)
  {
    if (!HasStorage || amount <= 0f) return 0f;
    var storage = _simulation.Storages[0];
    var consumed = Mathf.Min(storage.EstimateAvailableEnergy(), amount);
    storage.SetEnergy(storage.EstimateAvailableEnergy() - consumed);
    return consumed;
  }
}
