using UnityEngine;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Standalone Unity integration adapter for the production power simulation.
  /// Resolves the simulation through <see cref="PowerRuntimeHost.RailPowerHarnessFactory"/>
  /// so RailSystem demos run without a compile-time dependency on <c>PowerSystem</c>.
  /// </summary>
  [DefaultExecutionOrder(-200)]
  public class RailTestPowerHarness : MonoBehaviour
  {
    [Min(0f)] public float SourceOutputPerSecond = 25f;
    [Min(0f)] public float StorageCapacity = 1000f;
    [Min(0f)] public float StorageEnergy = 500f;
    public bool PowerEnabled = true;
    public bool SimulatePowerOutage;

    private IRailPowerHarnessSimulation? _simulation;

    public bool HasActivePower =>
      PowerEnabled && !SimulatePowerOutage && _simulation != null && _simulation.HasStorage;

    public float AvailableEnergy => HasActivePower
      ? Mathf.Max(0f, _simulation!.AvailableEnergy)
      : 0f;

    private void Start()
    {
      _simulation = PowerRuntimeHost.RailPowerHarnessFactory?.Invoke();
      _simulation?.BindSceneObjects("scene_power", SourceOutputPerSecond, StorageCapacity, StorageEnergy);
    }

    private void Update()
    {
      if (!PowerEnabled || SimulatePowerOutage || _simulation == null) return;
      StorageEnergy = _simulation.Step(Time.deltaTime, SourceOutputPerSecond, StorageCapacity);
    }

    public float Consume(string networkId, float amount)
    {
      if (!HasActivePower || amount <= 0f || _simulation == null) return 0f;
      var consumed = _simulation.Consume(amount);
      StorageEnergy = _simulation.AvailableEnergy;
      return consumed;
    }

    public float GetAvailable(string networkId)
    {
      return AvailableEnergy;
    }
  }
}
