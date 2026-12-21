using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsRPCTests
{
  [Test]
  public void LogisticsTransferVisualEvent_AssignsFieldsAndCoalescesNullPrefabName()
  {
    var evt = new LogisticsTransferVisualEvent(
      new Vector3(1f, 2f, 3f),
      new Vector3(4f, 5f, 6f),
      "Wood",
      25,
      LogisticsCrateRole.Supply,
      LogisticsCrateRole.Demand);

    Assert.That(evt.FromPos, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(evt.ToPos, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(evt.ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(evt.Count, Is.EqualTo(25));
    Assert.That(evt.SourceRole, Is.EqualTo(LogisticsCrateRole.Supply));
    Assert.That(evt.DestRole, Is.EqualTo(LogisticsCrateRole.Demand));

    var nullNameEvt = new LogisticsTransferVisualEvent(
      Vector3.zero,
      Vector3.one,
      null!,
      1,
      LogisticsCrateRole.Buffer,
      LogisticsCrateRole.Demand);
    Assert.That(nullNameEvt.ItemPrefabName, Is.EqualTo(string.Empty));
  }

  [Test]
  public void RegisterAll_RegistersAllLogisticsRpcsIncludingSyncCrateState()
  {
    LogisticsRPC.RegisterAll();

    var expectedNames = new[]
    {
      "RPC_Logistics_RequestUpdateCrateConfig",
      "RPC_Logistics_RequestClearLoopFlag",
      "RPC_Logistics_SyncServerPresets",
      "RPC_Logistics_RequestFullPresetSync",
      "RPC_Logistics_RequestUpsertPreset",
      "RPC_Logistics_RequestDeletePreset",
      "RPC_Logistics_TryTakeItems",
      "RPC_Logistics_TakeItemsAck",
      "RPC_Logistics_TryAddItems",
      "RPC_Logistics_AddItemsAck",
      "RPC_Logistics_BroadcastTransferVisuals",
      "RPC_Logistics_SyncCrateState"
    };

    foreach (var rpcName in expectedNames)
    {
      var fullName = RPCEntity.GetRPCName(rpcName);
      Assert.That(RPCManager.rpcEntities.ContainsKey(fullName), Is.True, $"Expected RPC '{rpcName}' to be registered.");
    }
  }
}
