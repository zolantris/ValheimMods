using System;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class PowerServiceRegistryTests
{
  [SetUp]
  public void SetUp()
  {
    PowerServiceRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    PowerServiceRegistry.Reset();
  }

  [Test]
  public void DefaultsToFreeEnergyPowerService()
  {
    Assert.That(PowerServiceRegistry.Current, Is.SameAs(FreeEnergyPowerService.Instance));
    Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.False);
    Assert.That(PowerServiceRegistry.Current.GetAvailableNetworkEnergy("any"), Is.EqualTo(float.PositiveInfinity));
    Assert.That(PowerServiceRegistry.Current.ConsumeNetworkEnergy("any", 42f), Is.EqualTo(42f));
    Assert.That(PowerServiceRegistry.Current.ConsumeNetworkEnergy("any", -5f), Is.EqualTo(0f));
    Assert.That(PowerServiceRegistry.Current.ConsumeNetworkEnergy("any", float.NaN), Is.EqualTo(0f));
    Assert.That(PowerServiceRegistry.Current.ConsumeNetworkEnergy("any", float.PositiveInfinity), Is.EqualTo(0f));
    Assert.That(PowerServiceRegistry.Current.TryConsumeNetworkEnergy("any", 100f), Is.True);
    Assert.That(PowerServiceRegistry.Current.TryConsumeNetworkEnergy("any", 0f), Is.True);
    Assert.That(PowerServiceRegistry.Current.TryConsumeNetworkEnergy("any", float.NaN), Is.False);
    Assert.That(PowerServiceRegistry.Current.TryConsumeNetworkEnergy("any", float.PositiveInfinity), Is.False);
    Assert.That(PowerServiceRegistry.Current.PylonConnectionRange, Is.EqualTo(60f));
    Assert.That(PowerServiceRegistry.Current.DoSwivelsRequirePower, Is.False);
    PowerServiceRegistry.Current.GetNetworkEnergySummary("", out var emptyAvail, out var emptyCap);
    Assert.That(emptyAvail, Is.EqualTo(0f));
    Assert.That(emptyCap, Is.EqualTo(0f));
    PowerServiceRegistry.Current.GetNetworkEnergySummary("any", out var anyAvail, out var anyCap);
    Assert.That(anyAvail, Is.EqualTo(float.PositiveInfinity));
    Assert.That(anyCap, Is.EqualTo(float.PositiveInfinity));
    Assert.That(PowerServiceRegistry.Current.GetMechanismRequiredPowerStatus(true), Is.EqualTo("\u221E"));
    Assert.That(PowerServiceRegistry.Current.GetMechanismRequiredPowerStatus(false), Is.EqualTo("\u221E"));
    Assert.That(PowerServiceRegistry.Current.GetNetworkPowerStatusString("any"), Is.Empty);
  }

  [Test]
  public void PowerConsumerHookRegistry_And_VehiclePowerConfigBridge_HandleNullAndProviders()
  {
    PowerConsumerHookRegistry.Reset();
    try
    {
      // Null / unregistered guards
      PowerConsumerHookRegistry.SetConsumerDemand(null, true);
      PowerConsumerHookRegistry.SetConsumerDemand("zdo", true);
      PowerConsumerHookRegistry.RegisterPowerData(null);
      PowerConsumerHookRegistry.RegisterPowerData("zdo");
      Assert.That(PowerConsumerHookRegistry.CreateConsumerHandle(null), Is.Null);
      Assert.That(PowerConsumerHookRegistry.CreateConsumerHandle("zdo"), Is.Null);

      object? seenZdo = null;
      object? seenRegisteredZdo = null;
      var seenDemand = false;
      var seenNotify = false;
      var fakeHandle = Substitute.For<IPowerConsumerHandle>();
      PowerConsumerHookRegistry.SetConsumerDemandHandler = (z, d, n) =>
      {
        seenZdo = z;
        seenDemand = d;
        seenNotify = n;
      };
      PowerConsumerHookRegistry.CreateConsumerHandleHandler = _ => fakeHandle;
      PowerConsumerHookRegistry.RegisterPowerDataHandler = z => seenRegisteredZdo = z;

      var token = new object();
      PowerConsumerHookRegistry.SetConsumerDemand(token, true, notifyNearby: true);
      PowerConsumerHookRegistry.RegisterPowerData(token);
      Assert.That(seenZdo, Is.SameAs(token));
      Assert.That(seenDemand, Is.True);
      Assert.That(seenNotify, Is.True);
      Assert.That(seenRegisteredZdo, Is.SameAs(token));
      Assert.That(PowerConsumerHookRegistry.SetConsumerDemandHandler, Is.Not.Null);
      Assert.That(PowerConsumerHookRegistry.CreateConsumerHandleHandler, Is.Not.Null);
      Assert.That(PowerConsumerHookRegistry.RegisterPowerDataHandler, Is.Not.Null);
      Assert.That(PowerConsumerHookRegistry.CreateConsumerHandle(token), Is.SameAs(fakeHandle));
    }
    finally
    {
      PowerConsumerHookRegistry.Reset();
    }

    var prevVehiclePowerConfigProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider;
    var prevDefaultActionProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider;
    var prevSwivelDrainProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelEnergyDrainProvider;
    var prevSwivelsRequireProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider;
    var prevWasSubscribed = global::ValheimVehicles.Integrations.SwivelPowerConfigSync.IsSubscribed;
    global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.Reset();
    try
    {
      var def = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.GetConfig();
      Assert.That(def.InternalEitrCapacity, Is.EqualTo(LandVehiclePowerConfig.Default.InternalEitrCapacity));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.RequirePower, Is.EqualTo(LandVehiclePowerConfig.Default.RequirePower));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.InternalEitrCapacity, Is.GreaterThanOrEqualTo(0f));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultAction, Is.EqualTo(global::ValheimVehicles.SharedScripts.MechanismAction.CommandsHud));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelEnergyDrain, Is.Null);
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePower, Is.Null);

      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = () => new LandVehiclePowerConfig
      {
        RequirePower = false,
        InternalEitrCapacity = -10f
      };
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider =
        () => global::ValheimVehicles.SharedScripts.MechanismAction.SwivelActivateMode;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelEnergyDrainProvider = () => 4.25f;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider = () => true;
      var consumerCalls = 0;
      var vehicleCalls = 0;
      bool? reqSeen = null;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.OnPowerConsumerConfigUpdated += () => consumerCalls++;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.OnVehiclePowerConfigUpdated += () => vehicleCalls++;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.OnSwivelPowerRequirementChanged += r => reqSeen = r;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.RaisePowerConsumerConfigUpdated();
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.RaiseVehiclePowerConfigUpdated();
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.RaiseSwivelPowerRequirementChanged(true);

      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.RequirePower, Is.False);
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.InternalEitrCapacity, Is.EqualTo(0f));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultAction, Is.EqualTo(global::ValheimVehicles.SharedScripts.MechanismAction.SwivelActivateMode));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelEnergyDrain, Is.EqualTo(4.25f));
      Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePower, Is.True);
      Assert.That(consumerCalls, Is.EqualTo(1));
      Assert.That(vehicleCalls, Is.EqualTo(1));
      Assert.That(reqSeen, Is.True);
    }
    finally
    {
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.Reset();
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = prevVehiclePowerConfigProvider;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider = prevDefaultActionProvider;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelEnergyDrainProvider = prevSwivelDrainProvider;
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider = prevSwivelsRequireProvider;
      if (prevWasSubscribed)
      {
        global::ValheimVehicles.Integrations.SwivelPowerConfigSync.EnsureSubscribed();
      }
    }
  }

  [Test]
  public void GameCacheValue_CachesFlushesAndSyncsInterval()
  {
    var calls = 0;
    var cache = new global::ValheimVehicles.Structs.GameCacheValue<int, int>("test_cache", 2.0f, p =>
    {
      calls++;
      return p * 10 + calls;
    });

    Assert.That(cache.Name, Is.EqualTo("test_cache"));
    Assert.That(cache.IntervalInSeconds, Is.EqualTo(2.0f));
    Assert.That(cache.IsCached, Is.False);

    // Initial uncached call computes value
    var first = cache.GetValue(3);
    Assert.That(first, Is.EqualTo(31));
    Assert.That(calls, Is.EqualTo(1));
    Assert.That(cache.IsCached, Is.True);
    Assert.That(cache.CachedValue, Is.EqualTo(31));

    // Subsequent call returns cached value
    Assert.That(cache.GetValue(99), Is.EqualTo(31));
    Assert.That(calls, Is.EqualTo(1));

    // Explicit flush recomputes immediately
    Assert.That(cache.GetValue(3, flushCache: true), Is.EqualTo(32));
    Assert.That(calls, Is.EqualTo(2));

    // Non-flush overload hits cache
    Assert.That(cache.GetValue(5, flushCache: false), Is.EqualTo(32));
    Assert.That(calls, Is.EqualTo(2));

    // SyncCache below interval keeps cache valid
    cache.SyncCache(1.0f);
    Assert.That(cache.IsCached, Is.True);

    // SyncCache at/above interval invalidates cache
    cache.SyncCache(1.5f);
    Assert.That(cache.IsCached, Is.False);
    Assert.That(cache.GetValue(4), Is.EqualTo(43));
    Assert.That(calls, Is.EqualTo(3));
  }

  [Test]
  public void FreeEnergyService_ReserveRefundAndVehicleQueries_BehaveDeterministically()
  {
    var service = FreeEnergyPowerService.Instance;

    Assert.That(service.TryReserveNetworkEnergy("net1", 25f, out var reservation), Is.True);
    Assert.That(reservation, Is.Not.Null);
    Assert.That(reservation!.IsFreeEnergy, Is.True);
    Assert.That(reservation.NetworkId, Is.EqualTo("net1"));
    Assert.That(reservation.RequestedAmount, Is.EqualTo(25f));
    Assert.That(reservation.ReservedAmount, Is.EqualTo(25f));
    Assert.That(reservation.IsRefunded, Is.False);

    service.RefundReservation(reservation);
    Assert.That(reservation.IsRefunded, Is.True);
    service.RefundReservation(null);

    Assert.That(service.TryReserveNetworkEnergy("net1", float.NaN, out var badRes), Is.False);
    Assert.That(badRes, Is.Null);
    Assert.That(service.TryReserveNetworkEnergy("net1", float.NegativeInfinity, out var infRes), Is.False);
    Assert.That(infRes, Is.Null);

    Assert.That(service.TryFindNearestNetwork(Vector3.zero, 50f, out var netId), Is.False);
    Assert.That(netId, Is.Empty);

    service.GetVehicleOnboardStorageTotals(123, out var energy, out var cap);
    Assert.That(energy, Is.EqualTo(0f));
    Assert.That(cap, Is.EqualTo(0f));
    Assert.That(service.ConsumeVehicleOnboardStorageEnergy(123, 10f), Is.EqualTo(0f));
    Assert.That(service.ChargeVehicleFromOnboardSources(123, 0.5f, 10f, 5f), Is.EqualTo(0f));
  }

  [Test]
  public void FreeEnergyService_ClusterParticipants_RegisterLookupAndRemove()
  {
    var service = FreeEnergyPowerService.Instance;
    Assert.Throws<ArgumentNullException>(() => service.RegisterClusterParticipant(null!));

    var descriptor = new PowerClusterParticipantDescriptor(101, "TestCrate", PowerClusterRole.PassiveConsumer, 12f);
    service.RegisterClusterParticipant(descriptor);

    Assert.That(service.TryGetClusterParticipant(101, out var found), Is.True);
    Assert.That(found, Is.SameAs(descriptor));
    Assert.That(service.GetClusterParticipants(), Has.Count.EqualTo(1));
    Assert.That(service.UnregisterClusterParticipant(101), Is.True);
    Assert.That(service.UnregisterClusterParticipant(101), Is.False);
  }

  [Test]
  public void Descriptor_ValidatesArgumentsAndClampsJoinRange()
  {
    Assert.Throws<ArgumentException>(() => new PowerClusterParticipantDescriptor(1, "", PowerClusterRole.Pylon));
    Assert.Throws<ArgumentException>(() => new PowerClusterParticipantDescriptor(1, "   ", PowerClusterRole.Pylon));

    var neg = new PowerClusterParticipantDescriptor(1, "A", PowerClusterRole.Pylon, -10f);
    var nan = new PowerClusterParticipantDescriptor(2, "B", PowerClusterRole.Pylon, float.NaN);
    var inf = new PowerClusterParticipantDescriptor(3, "C", PowerClusterRole.Pylon, float.PositiveInfinity);
    var ok = new PowerClusterParticipantDescriptor(4, "D", PowerClusterRole.Storage, 64f);

    Assert.That(neg.MinJoinRange, Is.EqualTo(0f));
    Assert.That(nan.MinJoinRange, Is.EqualTo(0f));
    Assert.That(inf.MinJoinRange, Is.EqualTo(0f));
    Assert.That(ok.MinJoinRange, Is.EqualTo(64f));
    Assert.That(ok.PrefabHash, Is.EqualTo(4));
    Assert.That(ok.PrefabName, Is.EqualTo("D"));
    Assert.That(ok.Role, Is.EqualTo(PowerClusterRole.Storage));
  }

  [Test]
  public void Reservation_RefundExecutesCallbackExactlyOnce()
  {
    var refundCount = 0;
    var res = new PowerEnergyReservation(null!, 10f, 10f, false, () => refundCount++);
    Assert.That(res.NetworkId, Is.Empty);

    Assert.That(res.Refund(), Is.True);
    Assert.That(res.Refund(), Is.False);
    Assert.That(refundCount, Is.EqualTo(1));

    var clamped = PowerEnergyReservation.CreateFreeEnergy("net", -5f);
    Assert.That(clamped.RequestedAmount, Is.EqualTo(0f));
    Assert.That(clamped.ReservedAmount, Is.EqualTo(0f));
  }

  [Test]
  public void Register_ReplaysPreRegisteredParticipantsAndRaisesEvent()
  {
    var participant = new PowerClusterParticipantDescriptor(777, "LogisticsCrate", PowerClusterRole.PassiveConsumer);
    PowerServiceRegistry.RegisterClusterParticipant(participant);
    Assert.That(PowerServiceRegistry.TryGetClusterParticipant(777, out var stored), Is.True);
    Assert.That(stored, Is.SameAs(participant));
    Assert.That(PowerServiceRegistry.GetRegisteredClusterParticipants(), Has.Count.EqualTo(1));

    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);

    IPowerService? observed = null;
    PowerServiceRegistry.OnServiceChanged += svc => observed = svc;

    PowerServiceRegistry.Register(mockService);

    Assert.That(PowerServiceRegistry.Current, Is.SameAs(mockService));
    Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.True);
    Assert.That(observed, Is.SameAs(mockService));
    mockService.Received(1).RegisterClusterParticipant(participant);

    // Unregistering a different service is a no-op
    var otherService = Substitute.For<IPowerService>();
    PowerServiceRegistry.Unregister(otherService);
    PowerServiceRegistry.Unregister(null!);
    Assert.That(PowerServiceRegistry.Current, Is.SameAs(mockService));

    // Unregistering participant forwards to active service
    Assert.That(PowerServiceRegistry.UnregisterClusterParticipant(777), Is.True);
    mockService.Received(1).UnregisterClusterParticipant(777);

    // Unregistering active service falls back to FreeEnergyPowerService
    PowerServiceRegistry.Unregister(mockService);
    Assert.That(PowerServiceRegistry.Current, Is.SameAs(FreeEnergyPowerService.Instance));
    Assert.That(observed, Is.SameAs(FreeEnergyPowerService.Instance));
  }

  [Test]
  public void Register_AndRegisterParticipant_ThrowOnNull()
  {
    Assert.Throws<ArgumentNullException>(() => PowerServiceRegistry.Register(null!));
    Assert.Throws<ArgumentNullException>(() => PowerServiceRegistry.RegisterClusterParticipant(null!));
  }

  [Test]
  public void PowerZdoVarsAndPowerPrefabNames_MatchVehicleConstantsForSaveCompatibility()
  {
    Assert.That(PowerZdoVars.MBParentIdHash, Is.EqualTo(VehicleZdoVars.MBParentId));
    Assert.That(PowerZdoVars.PowerSystem_IsActive, Is.EqualTo(VehicleZdoVars.PowerSystem_IsActive));
    Assert.That(PowerZdoVars.PowerSystem_NetworkId, Is.EqualTo(VehicleZdoVars.PowerSystem_NetworkId));
    Assert.That(PowerZdoVars.PowerSystem_Energy, Is.EqualTo(VehicleZdoVars.PowerSystem_Energy));
    Assert.That(PowerZdoVars.PowerSystem_Fuel, Is.EqualTo(VehicleZdoVars.PowerSystem_Fuel));
    Assert.That(PowerZdoVars.PowerSystem_FuelOutputRate, Is.EqualTo(VehicleZdoVars.PowerSystem_FuelOutputRate));
    Assert.That(PowerZdoVars.PowerSystem_FuelType, Is.EqualTo(VehicleZdoVars.PowerSystem_FuelType));
    Assert.That(PowerZdoVars.PowerSystem_EnergyCapacity, Is.EqualTo(VehicleZdoVars.PowerSystem_EnergyCapacity));
    Assert.That(PowerZdoVars.PowerSystem_StoredFuelCapacity, Is.EqualTo(VehicleZdoVars.PowerSystem_StoredFuelCapacity));
    Assert.That(PowerZdoVars.PowerSystem_IsForceDeactivated, Is.EqualTo(VehicleZdoVars.PowerSystem_IsForceDeactivated));
    Assert.That(PowerZdoVars.PowerSystem_IsRunning, Is.EqualTo(VehicleZdoVars.PowerSystem_IsRunning));
    Assert.That(PowerZdoVars.PowerSystem_IsDemanding, Is.EqualTo(VehicleZdoVars.PowerSystem_IsDemanding));
    Assert.That(PowerZdoVars.PowerSystem_BasePowerConsumption, Is.EqualTo(VehicleZdoVars.PowerSystem_BasePowerConsumption));
    Assert.That(PowerZdoVars.PowerSystem_Intensity_Level, Is.EqualTo(VehicleZdoVars.PowerSystem_Intensity_Level));
    Assert.That(PowerZdoVars.PowerSystem_SharingMode, Is.EqualTo(VehicleZdoVars.PowerSystem_SharingMode));
    Assert.That(PowerZdoVars.PowerSystem_Channel, Is.EqualTo(VehicleZdoVars.PowerSystem_Channel));
    Assert.That(PowerZdoVars.AllPowerZdoKeys, Has.Length.EqualTo(15));
    Assert.That(PowerZdoVars.IsPowerZdoKey(PowerZdoVars.PowerSystem_Energy), Is.True);
    Assert.That(PowerZdoVars.IsPowerZdoKey("NotAPowerKey"), Is.False);
    Assert.That(PowerZdoVars.IsPowerZdoKey(null), Is.False);

    Assert.That(PowerPrefabNames.Mechanism_Power_Pylon, Is.EqualTo(PrefabNames.Mechanism_Power_Pylon));
    Assert.That(PowerPrefabNames.Mechanism_Power_Source_Coal, Is.EqualTo(PrefabNames.Mechanism_Power_Source_Coal));
    Assert.That(PowerPrefabNames.Mechanism_Power_Source_Eitr, Is.EqualTo(PrefabNames.Mechanism_Power_Source_Eitr));
    Assert.That(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate, Is.EqualTo(PrefabNames.Mechanism_Power_Conduit_Charge_Plate));
    Assert.That(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate, Is.EqualTo(PrefabNames.Mechanism_Power_Conduit_Drain_Plate));
    Assert.That(PowerPrefabNames.Mechanism_Power_Storage_Eitr, Is.EqualTo(PrefabNames.Mechanism_Power_Storage_Eitr));
    Assert.That(PowerPrefabNames.AllCorePowerPrefabs, Has.Length.EqualTo(6));
  }
}
