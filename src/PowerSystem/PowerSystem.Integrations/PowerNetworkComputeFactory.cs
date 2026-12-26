// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using PowerSystem.Compute;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Integrations
{
  public static class PowerComputeFactory
  {
    private static readonly int PylonHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Pylon);
    private static readonly int SourceCoalHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Coal);
    private static readonly int SourceEitrHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Eitr);
    private static readonly int StorageEitrHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Storage_Eitr);
    private static readonly int ConduitChargeHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate);
    private static readonly int ConduitDrainHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
    public static bool TryCreateSource(ZDO zdo, out PowerSourceData result)
    {
      result = CreateSource(zdo);
      return true;
    }

    public static bool TryCreateStorage(ZDO zdo, out PowerStorageData result)
    {
      result = CreateStorage(zdo);
      return true;
    }

    public static bool TryCreateConduit(ZDO zdo, out PowerConduitData result)
    {
      result = CreateConduit(zdo);
      return true;
    }

    public static bool TryCreateConsumer(ZDO zdo, out PowerConsumerData result)
    {
      result = CreateConsumer(zdo);
      return true;
    }

    public static bool TryCreatePylon(ZDO zdo, int prefab, out PowerPylonData result)
    {
      result = CreatePylon(zdo);
      return true;
    }

    public static bool TryCreateComputeModel(ZDO zdo, out object computeModel)
    {
      computeModel = null;
      var hash = zdo.m_prefab;

      if (hash == PylonHash)
      {
        computeModel = CreatePylon(zdo);
        return true;
      }

      if (hash == SourceCoalHash ||
          hash == SourceEitrHash)
      {
        computeModel = CreateSource(zdo);
        return true;
      }

      if (hash == StorageEitrHash)
      {
        computeModel = CreateStorage(zdo);
        return true;
      }

      if (hash == ConduitChargeHash ||
          hash == ConduitDrainHash)
      {
        computeModel = CreateConduit(zdo);
        return true;
      }

      return false;
    }


    private static PowerPylonData CreatePylon(ZDO zdo)
    {
      return new PowerPylonData(zdo);
    }

    private static PowerConsumerData CreateConsumer(ZDO zdo)
    {
      return new PowerConsumerData(zdo);
    }

    private static PowerSourceData CreateSource(ZDO zdo)
    {
      return new PowerSourceData(zdo);
    }

    private static PowerStorageData CreateStorage(ZDO zdo)
    {
      return new PowerStorageData(zdo);
    }

    private static PowerConduitData CreateConduit(ZDO zdo)
    {
      return new PowerConduitData(zdo);
    }
  }
}