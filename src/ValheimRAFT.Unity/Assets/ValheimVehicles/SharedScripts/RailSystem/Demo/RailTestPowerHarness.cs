using UnityEngine;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Standalone Unity integration adapter for the production power simulation.
  /// Unity object lookup/data binding is the only scene-specific boundary.
  /// </summary>
  [DefaultExecutionOrder(-200)]
  public class RailTestPowerHarness : MonoBehaviour
  {
    [Min(0f)] public float SourceOutputPerSecond = 25f;
    [Min(0f)] public float StorageCapacity = 1000f;
    [Min(0f)] public float StorageEnergy = 500f;
    public bool PowerEnabled = true;
    public bool SimulatePowerOutage;

    public bool HasActivePower => PowerEnabled && !SimulatePowerOutage && _simulation.Storages.Count > 0;
    public float AvailableEnergy => HasActivePower
      ? Mathf.Max(0f, _simulation.Storages[0].EstimateAvailableEnergy())
      : 0f;

    private PowerSourceComponent? _source;
    private PowerStorageComponent? _storage;
    private readonly PowerSimulationData _simulation = new();

    private void Awake()
    {
      _simulation.NetworkId = "scene_power";
    }

    private void Start()
    {
      _simulation.Sources.Clear();
      _simulation.Storages.Clear();

      var sourceObject = GameObject.Find("PowerSource_Plains");
      if (sourceObject != null)
      {
        _source = sourceObject.GetComponentInChildren<PowerSourceComponent>(true);
        if (_source != null)
        {
          _source.Data.IsValid = true;
          _source.Data.OutputRate = SourceOutputPerSecond;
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
          _storage.Data.EnergyCapacity = StorageCapacity;
          _storage.Data.SetEnergy(StorageEnergy);
          _storage.Data.SetNetworkId(_simulation.NetworkId);
          _simulation.Storages.Add(_storage.Data);
        }
      }
    }

    private void Update()
    {
      if (!PowerEnabled || SimulatePowerOutage) return;
      if (_source != null) _source.Data.OutputRate = SourceOutputPerSecond;
      if (_storage != null) _storage.Data.EnergyCapacity = StorageCapacity;

      _simulation.DeltaTime = Time.deltaTime;
      PowerSystemSimulator.Simulate(_simulation);

      if (_simulation.Storages.Count > 0)
      {
        StorageEnergy = _simulation.Storages[0].EstimateAvailableEnergy();
      }
    }

    public float Consume(string networkId, float amount)
    {
      if (!HasActivePower || amount <= 0f || _simulation.Storages.Count == 0) return 0f;
      var storage = _simulation.Storages[0];
      var consumed = Mathf.Min(storage.EstimateAvailableEnergy(), amount);
      storage.SetEnergy(storage.EstimateAvailableEnergy() - consumed);
      StorageEnergy = storage.EstimateAvailableEnergy();
      return consumed;
    }

    public float GetAvailable(string networkId)
    {
      return AvailableEnergy;
    }
  }
}
