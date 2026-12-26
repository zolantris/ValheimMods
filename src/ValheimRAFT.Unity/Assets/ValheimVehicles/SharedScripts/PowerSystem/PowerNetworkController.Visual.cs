using ValheimVehicles.BepInExConfig;
// PowerNetworkController.Visual
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using PowerSystem.Interfaces;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

#endregion

namespace PowerSystem.SharedScripts
{
  public partial class PowerNetworkController
  {

    public static bool CanShowNetworkData = true;
    public static Dictionary<string, PowerSystemSimulator.PowerSystemDisplayData> PowerNetworkDataInstances = new();
    [SerializeField] private bool enableVisualWires = true;
    private readonly List<LineRenderer> _activeLines = new();

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour visual animation hook." */)]
    public void Client_SimulateNetworkPowerAnimations()
    {

      // foreach (var powerNetworkDataInstance in PowerNetworkDataInstances)
      // {
      //   if (powerNetworkDataInstance.Value.NetworkConsumerPowerStatus == "Normal")
      //   {
      //     // run lightning burst for this network.
      //   }
      // }
      // 7. Lightning burst effect (visual only)
      // if (lightningBurstCoroutine != null && !isDemanding)
      // {
      //   StopCoroutine(lightningBurstCoroutine);
      //   lightningBurstCoroutine = null;
      // }

      // if (isDemanding)
      // {
      // if (lightningBurstCoroutine != null)
      // {
      //   StopCoroutine(lightningBurstCoroutine);
      //   lightningBurstCoroutine = null;
      // }
      // if (lightningBurstCoroutine != null) return;
      // lightningBurstCoroutine = StartCoroutine(ActivateLightningBursts());
      // }
    }

    public static bool IsNetworkStorageFull(string? networkId)
    {
      if (string.IsNullOrEmpty(networkId) || !TryNetworkPowerData(networkId, out var networkData))
      {
        return false;
      }

      return networkData.NetworkPowerCapacity > 0f &&
             networkData.NetworkPowerSupply >= networkData.NetworkPowerCapacity &&
             networkData.NetworkPowerDemand <= 0f;
    }

    public static string GetDrainMechanismActivationStatus(bool isActive, bool hasPlayersWithEitr, bool isNetworkStorageFull = false)
    {
      var text = "";
      var color = "red";
      if (!isActive)
      {
        text = PowerLocalization.Localize(PowerLocalization.Key_PowerState_Inactive, "Inactive");
      }
      else if (isNetworkStorageFull)
      {
        text = PowerLocalization.Localize(PowerLocalization.Key_PowerState_StorageFull, "Power Storage Full");
        color = "yellow";
      }
      else if (!hasPlayersWithEitr)
      {
        text = PowerLocalization.Localize(PowerLocalization.Key_PowerState_InactiveNoEitr, "No Eitr on player(s)");
      }
      else
      {
        text = PowerLocalization.Localize(PowerLocalization.Key_PowerState_Active, "Active");
        color = "yellow";
      }

      return PowerLocalization.WithBoldText(text, color);
    }

    /// <summary>
    /// For showing activator power items. Either active or inactive status.
    /// </summary>
    /// <param name="isActive"></param>
    /// <returns></returns>
    public static string GetMechanismActivationStatus(bool isActive)
    {
      var activationText = isActive
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerState_Active, "Active")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerState_Inactive, "Inactive");
      var activationColor = isActive ? "yellow" : "red";
      return PowerLocalization.WithBoldText(activationText, activationColor);
    }

    /// <summary>
    /// For showing "power" diction. Usually relates to devices that require power.
    /// </summary>
    /// <param name="isActive"></param>
    /// <returns></returns>
    public static string GetMechanismRequiredPowerStatus(bool isActive)
    {
      return GetMechanismRequiredPowerStatus(
        isActive,
        (VehiclePowerConfigBridge.SwivelsRequirePower ?? true) && PowerServiceRegistry.IsPowerSystemActive);
    }

    public static string GetMechanismRequiredPowerStatus(bool isActive, bool requiresPower)
    {
      // infinity text. aka "\u221E"
      if (!requiresPower) return PowerLocalization.WithBoldText("∞", "yellow");
      var activationText = isActive
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerState_HasPower, "Powered")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerState_NoPower, "Power Required");
      var activationColor = isActive ? "yellow" : "red";
      return PowerLocalization.WithBoldText(activationText, activationColor);
    }


    /// <summary>
    /// Consumers must be not demanding or demanding and active. To be healthy/powered.
    /// </summary>
    /// <returns></returns>
    public static string GetNetworkHealthStatus(List<IPowerConsumer> consumers)
    {
      if (consumers.Count == 0)
        return PowerLocalization.Localize(PowerLocalization.Key_NetworkFullPower, "Full Power");

      var poweredOrInactiveConsumers = 0;
      var inactiveDemandingConsumers = 0;

      foreach (var powerConsumer in consumers)
      {
        if (!powerConsumer.IsActive && powerConsumer.IsDemanding)
        {
          poweredOrInactiveConsumers++;
        }
        else
        {
          inactiveDemandingConsumers++;
        }
      }

      if (inactiveDemandingConsumers == 0)
        return PowerLocalization.Localize(PowerLocalization.Key_NetworkFullPower, "Full Power");
      if (inactiveDemandingConsumers > 0 && poweredOrInactiveConsumers > 0)
        return PowerLocalization.Localize(PowerLocalization.Key_NetworkPartialPower, "Partial Power");

      return PowerLocalization.Localize(PowerLocalization.Key_NetworkLowPower, "Low Power");
    }

    public static bool TryNetworkPowerData(string networkId, [NotNullWhen(true)] out PowerSystemSimulator.PowerSystemDisplayData? _data)
    {
      if (networkId == null)
      {
        LoggerProvider.LogInfoDebounced("NetworkId is null");
        _data = null;
        return false;
      }

      if (PowerNetworkDataInstances.TryGetValue(networkId, out _data))
      {
        return true;
      }

      _data = null;
      return false;
    }

    public static void UpdateNetworkPowerData(string networkId, PowerSystemSimulator.PowerSystemDisplayData data)
    {
      PowerNetworkDataInstances[networkId] = data;
    }
    /// <summary>
    /// Meant for inline integration within Hoverable interfaces.
    /// </summary>
    public static string GetNetworkPowerStatusString(string networkId)
    {
      if (!CanShowNetworkData) return string.Empty;
      return TryNetworkPowerData(networkId, out var networkData) ? networkData.Cached_NetworkDataString : string.Empty;
    }

    public static string GenerateNetworkDataString(string networkId, PowerSystemSimulator.PowerSystemDisplayData data)
    {
      var baseString = "";
      baseString += "\n";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkData, "Network Data"))}";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkStatus, "Status"), "yellow")}: {data.NetworkConsumerPowerStatus}";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkId, "Network ID"), "yellow")}: {networkId}";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkPower, "Power"), "yellow")}: {data.NetworkPowerSupply}/{data.NetworkPowerCapacity}";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkFuel, "Fuel"), "yellow")}: {data.NetworkFuelSupply}/{data.NetworkFuelCapacity}";
      baseString += $"\n{PowerLocalization.WithBoldText(PowerLocalization.Localize(PowerLocalization.Key_NetworkDemand, "Demand"), "yellow")}: {data.NetworkPowerDemand}";

      return baseString;
    }

    private static string GenerateNetworkDataString(string? networkId)
    {
      if (!CanShowNetworkData || networkId == null || !TryNetworkPowerData(networkId, out var networkData)) return string.Empty;
      return GenerateNetworkDataString(networkId, networkData);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity LineRenderer/GameObject cleanup wrapper." */)]
    protected void ClearVisualWires()
    {
      if (!enableVisualWires) return;
      foreach (var line in _activeLines)
      {
        if (line != null)
        {
          Destroy(line.gameObject);
        }
      }
      _activeLines.Clear();
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity LineRenderer/GameObject creation wrapper." */)]
    protected void AddChainLine(Vector3[] points)
    {
      if (!enableVisualWires) return;
      var obj = new GameObject("PylonVisualLine");
      obj.transform.SetParent(transform, false);
      var line = obj.AddComponent<LineRenderer>();

      line.material = WireMaterial;
      line.widthMultiplier = 0.02f;
      line.positionCount = points.Length;
      line.SetPositions(points);

      _activeLines.Add(line);
    }
  }
}