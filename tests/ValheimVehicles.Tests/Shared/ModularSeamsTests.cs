using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class ModularSeamsTests
{
  [SetUp]
  public void SetUp()
  {
    VehicleMovementRegistry.Reset();
    VehiclePieceModuleRegistry.Reset();
    AssetBundleRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    WaterZoneServiceRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleMovementRegistry.Reset();
    VehiclePieceModuleRegistry.Reset();
    AssetBundleRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    WaterZoneServiceRegistry.Reset();
  }

  [Test]
  public void VehicleMovementRegistry_RegistersCreatesUnregistersAndValidates()
  {
    Assert.Throws<ArgumentException>(() => VehicleMovementRegistry.Register("", () => Substitute.For<IVehicleMovementProvider>()));
    Assert.Throws<ArgumentNullException>(() => VehicleMovementRegistry.Register("raft", null!));
    Assert.That(VehicleMovementRegistry.IsRegistered(""), Is.False);
    Assert.That(VehicleMovementRegistry.Unregister(""), Is.False);
    Assert.That(VehicleMovementRegistry.TryCreate("", out _), Is.False);
    Assert.That(VehicleMovementRegistry.TryCreate("missing", out _), Is.False);

    var provider = Substitute.For<IVehicleMovementProvider>();
    provider.MovementModeId.Returns("raft");
    VehicleMovementRegistry.Register(" raft ", () => provider);

    Assert.That(VehicleMovementRegistry.IsRegistered("RAFT"), Is.True);
    Assert.That(VehicleMovementRegistry.GetRegisteredModeIds(), Has.Count.EqualTo(1));
    Assert.That(VehicleMovementRegistry.TryCreate("raft", out var created), Is.True);
    Assert.That(created, Is.SameAs(provider));

    var ctx = new VehicleMovementContext(null, null, "raft", 0.02f, true);
    Assert.That(ctx.Controller, Is.Null);
    Assert.That(ctx.Manager, Is.Null);
    Assert.That(ctx.MovementModeId, Is.EqualTo("raft"));
    Assert.That(ctx.DeltaTime, Is.EqualTo(0.02f));
    Assert.That(ctx.IsOwner, Is.True);

    var nullModeCtx = new VehicleMovementContext(null, null, null!, 0f, false);
    Assert.That(nullModeCtx.MovementModeId, Is.Empty);

    Assert.That(VehicleMovementRegistry.Unregister("raft"), Is.True);
    Assert.That(VehicleMovementRegistry.IsRegistered("raft"), Is.False);
  }

  [Test]
  public void VehiclePieceModuleRegistry_RegistersInstantiatesAndUnregisters()
  {
    Assert.Throws<ArgumentException>(() => VehiclePieceModuleRegistry.Register("  ", () => Substitute.For<IVehiclePieceModule>()));
    Assert.Throws<ArgumentNullException>(() => VehiclePieceModuleRegistry.Register("raft", null!));
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(""), Is.False);
    Assert.That(VehiclePieceModuleRegistry.Unregister(""), Is.False);

    var mod1 = Substitute.For<IVehiclePieceModule>();
    mod1.ModuleId.Returns("raft");
    VehiclePieceModuleRegistry.Register("raft", () => mod1);
    VehiclePieceModuleRegistry.Register("null_mod", () => null!);

    Assert.That(VehiclePieceModuleRegistry.IsRegistered("RAFT"), Is.True);
    Assert.That(VehiclePieceModuleRegistry.GetRegisteredModuleIds(), Has.Count.EqualTo(2));

    var instances = VehiclePieceModuleRegistry.CreateModulesForVehicle();
    Assert.That(instances, Has.Count.EqualTo(1));
    Assert.That(instances[0], Is.SameAs(mod1));

    Assert.That(VehiclePieceModuleRegistry.Unregister("raft"), Is.True);
    Assert.That(VehiclePieceModuleRegistry.IsRegistered("raft"), Is.False);
  }

  [Test]
  public void AssetBundleRegistry_ManagesBundlesAndOrderedPrefabModules()
  {
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    typeof(UnityEngine.Object)
      .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)?
      .SetValue(fakeBundle, new IntPtr(1));
    Assert.Throws<ArgumentException>(() => AssetBundleRegistry.RegisterBundle("", fakeBundle));
    Assert.Throws<ArgumentNullException>(() => AssetBundleRegistry.RegisterBundle("core", null!));
    Assert.That(AssetBundleRegistry.TryGetBundle("", out _), Is.False);
    Assert.That(AssetBundleRegistry.UnregisterBundle(""), Is.False);

    AssetBundleRegistry.RegisterBundle("valheim-vehicles-core", fakeBundle);
    Assert.That(AssetBundleRegistry.TryGetBundle("VALHEIM-VEHICLES-CORE", out var retrieved), Is.True);
    Assert.That(retrieved, Is.SameAs(fakeBundle));
    Assert.That(AssetBundleRegistry.GetRegisteredBundleNames(), Has.Count.EqualTo(1));
    Assert.That(AssetBundleRegistry.UnregisterBundle("valheim-vehicles-core"), Is.True);

    Assert.Throws<ArgumentNullException>(() => AssetBundleRegistry.RegisterPrefabModule(null!));
    var badMod = Substitute.For<IPrefabModule>();
    badMod.ModuleId.Returns("");
    Assert.Throws<ArgumentException>(() => AssetBundleRegistry.RegisterPrefabModule(badMod));
    Assert.That(AssetBundleRegistry.UnregisterPrefabModule(""), Is.False);

    var modB = Substitute.For<IPrefabModule>();
    modB.ModuleId.Returns("raft");
    modB.LoadOrder.Returns(20);
    var modA = Substitute.For<IPrefabModule>();
    modA.ModuleId.Returns("core");
    modA.LoadOrder.Returns(10);
    var modC = Substitute.For<IPrefabModule>();
    modC.ModuleId.Returns("land");
    modC.LoadOrder.Returns(20);

    AssetBundleRegistry.RegisterPrefabModule(modB);
    AssetBundleRegistry.RegisterPrefabModule(modA);
    AssetBundleRegistry.RegisterPrefabModule(modC);

    var ordered = AssetBundleRegistry.GetOrderedPrefabModules();
    Assert.That(ordered, Has.Count.EqualTo(3));
    Assert.That(ordered[0].ModuleId, Is.EqualTo("core"));
    Assert.That(ordered[1].ModuleId, Is.EqualTo("land"));
    Assert.That(ordered[2].ModuleId, Is.EqualTo("raft"));

    Assert.That(AssetBundleRegistry.UnregisterPrefabModule("land"), Is.True);
    Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(2));

    // PrefabRegistryController.RegisterModule & ExecuteRegisteredModules delegate cleanly
    AssetBundleRegistry.Reset();
    var executed = new System.Collections.Generic.List<string>();
    var m1 = Substitute.For<IPrefabModule>();
    m1.ModuleId.Returns("first");
    m1.LoadOrder.Returns(1);
    m1.When(x => x.RegisterPrefabs()).Do(_ => executed.Add("first"));

    var m2 = Substitute.For<IPrefabModule>();
    m2.ModuleId.Returns("second");
    m2.LoadOrder.Returns(2);
    m2.When(x => x.RegisterPrefabs()).Do(_ => executed.Add("second"));

    PrefabRegistryController.RegisterModule(m2);
    PrefabRegistryController.RegisterModule(m1);
    Assert.That(PrefabRegistryController.ExecuteRegisteredModules(), Is.EqualTo(2));
    Assert.That(executed, Is.EqualTo(new[] { "first", "second" }));
  }

  [Test]
  public void LogisticsBridgeRegistry_DefaultsToNoOpAndSupportsRegisterUnregister()
  {
    Assert.That(LogisticsBridgeRegistry.Current, Is.SameAs(NoOpLogisticsBridge.Instance));
    Assert.That(LogisticsBridgeRegistry.IsLogisticsActive, Is.False);
    Assert.That(NoOpLogisticsBridge.Instance.HasNearbyLogisticsNetwork(Vector3.zero, 20f), Is.False);
    Assert.That(NoOpLogisticsBridge.Instance.CountAvailableItems(Vector3.zero, 20f, "Wood"), Is.EqualTo(0));
    Assert.That(NoOpLogisticsBridge.Instance.TryRequestItemTransfer(Vector3.zero, Vector3.one, "Wood", 5), Is.False);
    Assert.That(NoOpLogisticsBridge.Instance.DefaultTransferRadiusMeters, Is.EqualTo(12f));
    Assert.That(NoOpLogisticsBridge.Instance.EitrTransferBeamWidthScale, Is.EqualTo(1.0f));
    Assert.That(NoOpLogisticsBridge.Instance.IsLogisticsCrate(null), Is.False);
    Assert.That(NoOpLogisticsBridge.Instance.QueryStationSupply(Vector3.zero, "default", "Wood", 30f).AvailableCount, Is.EqualTo(0));
    Assert.That(NoOpLogisticsBridge.Instance.QueryStationDemand(Vector3.zero, "default", "Wood", 30f).UnmetDemandCount, Is.EqualTo(0));
    Assert.That(NoOpLogisticsBridge.Instance.QueryVehicleCargo(42, "default", "Wood").TotalCapacity, Is.EqualTo(0));

    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(0), Is.False);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(99), Is.False);
    Func<int, bool> dockedProvider = id => id == 99;
    LogisticsBridgeRegistry.RegisterDockedVehicleProvider(null!);
    LogisticsBridgeRegistry.RegisterDockedVehicleProvider(dockedProvider);
    LogisticsBridgeRegistry.RegisterDockedVehicleProvider(dockedProvider);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(99), Is.True);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(100), Is.False);
    LogisticsBridgeRegistry.UnregisterDockedVehicleProvider(null!);
    LogisticsBridgeRegistry.UnregisterDockedVehicleProvider(dockedProvider);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(99), Is.False);

    Assert.Throws<ArgumentNullException>(() => LogisticsBridgeRegistry.Register(null!));
    LogisticsBridgeRegistry.Unregister(null!);

    var mock = Substitute.For<ILogisticsBridge>();
    mock.IsLogisticsActive.Returns(true);
    ILogisticsBridge? observed = null;
    LogisticsBridgeRegistry.OnBridgeChanged += b => observed = b;

    LogisticsBridgeRegistry.Register(mock);
    Assert.That(LogisticsBridgeRegistry.IsLogisticsActive, Is.True);
    Assert.That(observed, Is.SameAs(mock));

    LogisticsBridgeRegistry.Unregister(Substitute.For<ILogisticsBridge>());
    Assert.That(LogisticsBridgeRegistry.Current, Is.SameAs(mock));

    LogisticsBridgeRegistry.Unregister(mock);
    Assert.That(LogisticsBridgeRegistry.Current, Is.SameAs(NoOpLogisticsBridge.Instance));
    Assert.That(observed, Is.SameAs(NoOpLogisticsBridge.Instance));
  }

  [Test]
  public void WaterZoneServiceRegistry_DefaultsToNoOpAndSupportsRegisterUnregister()
  {
    Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(NoOpWaterZoneService.Instance));
    Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.False);
    Assert.That(NoOpWaterZoneService.Instance.IsPositionInDryWaterZone(Vector3.zero), Is.False);
    Assert.That(NoOpWaterZoneService.Instance.IsCharacterUnderwater(42), Is.False);

    Assert.Throws<ArgumentNullException>(() => WaterZoneServiceRegistry.Register(null!));
    WaterZoneServiceRegistry.Unregister(null!);

    var mock = Substitute.For<IWaterZoneService>();
    mock.IsUnderwaterModuleActive.Returns(true);
    IWaterZoneService? observed = null;
    WaterZoneServiceRegistry.OnServiceChanged += s => observed = s;

    WaterZoneServiceRegistry.Register(mock);
    Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.True);
    Assert.That(observed, Is.SameAs(mock));

    WaterZoneServiceRegistry.Unregister(Substitute.For<IWaterZoneService>());
    Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(mock));

    WaterZoneServiceRegistry.Unregister(mock);
    Assert.That(WaterZoneServiceRegistry.Current, Is.SameAs(NoOpWaterZoneService.Instance));
    Assert.That(observed, Is.SameAs(NoOpWaterZoneService.Instance));
  }
}
