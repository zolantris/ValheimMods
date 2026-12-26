using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using PowerSystem.Compute;
using PowerSystem.Enums;
using PowerSystem.Interfaces;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerSharedComponentsCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.powershared.{Guid.NewGuid():N}");
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool Skip() => false;
  private static bool FakeInstantiateSingle(UnityEngine.Object __0, Vector3 __1, Quaternion __2, ref UnityEngine.Object __result)
  {
    var clone = new GameObject(__0 != null ? __0.name : "Clone");
    clone.transform.position = __1;
    clone.transform.rotation = __2;
    __result = clone;
    return false;
  }

  private static MethodInfo? FindMethod(Type type, string name) =>
    type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

  private static GameObject CreateChild(GameObject parent, string name, Vector3 localPos = default)
  {
    var child = new GameObject(name);
    child.transform.SetParent(parent.transform, false);
    child.transform.localPosition = localPos;
    return child;
  }

  private static ZDO CreateZdoWithId(long id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(id, 1);
    return zdo;
  }

  // --- 1. PowerNetworkData ---
  [Test]
  public void PowerNetworkData_CoversCtorGuardsEqualsAndHashCode()
  {
    var zdo1 = CreateZdoWithId(101);
    var zdo2 = CreateZdoWithId(202);
    var data = new PowerConsumerData();

    Assert.Throws<ArgumentNullException>(() => new PowerNetworkData(zdo1, null!));

    var a = new PowerNetworkData(zdo1, data);
    var aCopy = new PowerNetworkData(zdo1, data);
    var b = new PowerNetworkData(zdo2, data);

    Assert.Multiple(() =>
    {
      Assert.That(a.Zdoid, Is.EqualTo(zdo1.m_uid));
      Assert.That(a.Data, Is.SameAs(data));
      Assert.That(a.Equals(aCopy), Is.True);
      Assert.That(a.Equals(b), Is.False);
      Assert.That(a.Equals(null!), Is.False);
      Assert.That(a.Equals((object)aCopy), Is.True);
      Assert.That(a.Equals((object)"not-network-data"), Is.False);
      Assert.That(a.GetHashCode(), Is.EqualTo(aCopy.GetHashCode()));
    });
  }

  // --- 2. PowerNetworkController.Lightning & .Sync ---
  private sealed class FakeNetworkedNode : IPowerNode, INetworkedComponent
  {
    public GameObject gameObject => null!;
    public string NetworkId { get; set; } = "net1";
    public Vector3 Position => Vector3.zero;
    public Vector3 ConnectorPoint => Vector3.zero;
    public bool IsActive => true;
    public int UpdateCalls;
    public int SyncCalls;
    public void SetNetworkId(string id) => NetworkId = id;
    public void UpdateNetworkedData() => UpdateCalls++;
    public void SyncNetworkedData() => SyncCalls++;
  }

  private sealed class PlainPowerNode : IPowerNode
  {
    public GameObject gameObject => null!;
    public string NetworkId { get; private set; } = "net1";
    public Vector3 Position => Vector3.zero;
    public Vector3 ConnectorPoint => Vector3.zero;
    public bool IsActive => true;
    public void SetNetworkId(string id) => NetworkId = id;
  }

  [Test]
  public void PowerNetworkController_LightningAndSync_CoverUpdateAndNodeSync()
  {
    var go = new GameObject("PncGo");
    go.SetActive(false);
    var controller = go.AddComponent<PowerNetworkController>();

    Assert.DoesNotThrow(() => FindMethod(typeof(PowerNetworkController), "Update")!.Invoke(controller, null));

    var netNode = new FakeNetworkedNode();
    var plainNode = new PlainPowerNode();
    var nodes = new List<IPowerNode> { netNode, plainNode };

    controller.SyncNetworkState(nodes);
    controller.SyncNetworkStateClient(nodes);

    Assert.Multiple(() =>
    {
      Assert.That(netNode.UpdateCalls, Is.EqualTo(1));
      Assert.That(netNode.SyncCalls, Is.EqualTo(1));
    });
  }

  // --- 3. PylonTestSpawner ---
  [Test]
  public void PylonTestSpawner_CoversNullPrefabAndSpawnCounts()
  {
    var go = new GameObject("Spawner");
    go.SetActive(false);
    var spawner = go.AddComponent<PylonTestSpawner>();

    // Null prefab logs error and returns without spawning
    spawner.PylonPrefab = null;
    Assert.DoesNotThrow(() => FindMethod(typeof(PylonTestSpawner), "Awake")!.Invoke(spawner, null));

    var prefab = new GameObject("PylonPrefab");
    prefab.SetActive(false);
    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingle", [typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion)]),
      prefix: new HarmonyMethod(typeof(PowerSharedComponentsCoverageTests), nameof(FakeInstantiateSingle)));
    spawner.PylonPrefab = prefab;
    spawner.spawnFive = true;
    spawner.spawnFifty = true;
    var beforeCount = _unity.Registry.GameObjects.Count;

    FindMethod(typeof(PylonTestSpawner), "Awake")!.Invoke(spawner, null);

    var spawned = 0;
    for (var i = beforeCount; i < _unity.Registry.GameObjects.Count; i++)
    {
      if (_unity.Registry.GameObjects[i].name.StartsWith("Pylon_")) spawned++;
    }
    Assert.That(spawned, Is.EqualTo(55));
  }

  // --- 4 & 5. PowerConsumerComponent & PowerNodeComponentBase ---
  [Test]
  public void PowerConsumerAndNodeBase_CoverConnectorDiscoveryAndResolveVisualPosition()
  {
    // Direct coil_connector/end
    var goDirect = new GameObject("DirectNode");
    goDirect.transform.position = new Vector3(10f, 0f, 0f);
    var coilDirect = CreateChild(goDirect, "coil_connector");
    var endDirect = CreateChild(coilDirect, "end", new Vector3(0f, 2f, 0f));
    var cDirect = goDirect.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cDirect, null);

    // Nested coil_connector WITH end
    var goNestedEnd = new GameObject("NestedEndNode");
    var nestedParent = CreateChild(goNestedEnd, "nested");
    var nestedCoil = CreateChild(nestedParent, "coil_connector");
    var nestedEnd = CreateChild(nestedCoil, "end", new Vector3(0f, 3f, 0f));
    var cNestedEnd = goNestedEnd.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cNestedEnd, null);

    // Nested coil_connector WITHOUT end
    var goNestedNoEnd = new GameObject("NestedNoEndNode");
    var nestedParent2 = CreateChild(goNestedNoEnd, "nested");
    var nestedCoil2 = CreateChild(nestedParent2, "coil_connector", new Vector3(0f, 1.5f, 0f));
    var cNestedNoEnd = goNestedNoEnd.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cNestedNoEnd, null);

    // power_connection_point fallback
    var goConnPoint = new GameObject("ConnPointNode");
    var connPoint = CreateChild(goConnPoint, "power_connection_point", new Vector3(0f, 1f, 0f));
    var cConnPoint = goConnPoint.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cConnPoint, null);

    // power_connector fallback
    var goConn = new GameObject("ConnNode");
    var conn = CreateChild(goConn, "power_connector", new Vector3(0f, 0.5f, 0f));
    var cConn = goConn.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cConn, null);

    // transform fallback
    var goFallback = new GameObject("FallbackNode");
    var cFallback = goFallback.AddComponent<PowerConsumerComponent>();
    FindMethod(typeof(PowerNodeComponentBase), "Awake")!.Invoke(cFallback, null);

    // Consumer data & base properties
    var data = new PowerConsumerData { IsDemanding = false, CanRunConsumerForDeltaTime = _ => true };
    data.SetActive(true);
    cDirect.SetData(data);
    cDirect.SetDemandState(true);
    cDirect.NetworkId = "alpha";
    cDirect.SetNetworkId("beta");

    Assert.Multiple(() =>
    {
      Assert.That(cDirect.connectorPointTransform, Is.SameAs(endDirect.transform));
      Assert.That(cNestedEnd.connectorPointTransform, Is.SameAs(nestedEnd.transform));
      Assert.That(cNestedNoEnd.connectorPointTransform, Is.SameAs(nestedCoil2.transform));
      Assert.That(cConnPoint.connectorPointTransform, Is.SameAs(connPoint.transform));
      Assert.That(cConn.connectorPointTransform, Is.SameAs(conn.transform));
      Assert.That(cFallback.connectorPointTransform, Is.SameAs(goFallback.transform));
      Assert.That(cDirect.Data, Is.SameAs(data));
      Assert.That(cDirect.IsDemanding, Is.True);
      Assert.That(cDirect.IsActive, Is.True);
      Assert.That(cDirect.IsPowerDenied, Is.False);
      Assert.That(cDirect.NetworkId, Is.EqualTo("beta"));
      Assert.That(cDirect.Position, Is.EqualTo(endDirect.transform.position));
    });

    // ResolveVisualPosition: match active, skip inactive, miss out of range, prune destroyed
    Assert.That(PowerNodeComponentBase.ResolveVisualPosition(new Vector3(10.2f, 0f, 0f), 1.5f), Is.EqualTo(endDirect.transform.position));
    Assert.That(PowerNodeComponentBase.ResolveVisualPosition(new Vector3(100f, 0f, 0f), 1.5f), Is.EqualTo(new Vector3(100f, 0f, 0f)));
    goDirect.SetActive(false);
    Assert.That(PowerNodeComponentBase.ResolveVisualPosition(new Vector3(10.2f, 0f, 0f), 1.5f), Is.EqualTo(new Vector3(10.2f, 0f, 0f)));
    UnityEngine.Object.DestroyImmediate(cNestedEnd);
    Assert.DoesNotThrow(() => PowerNodeComponentBase.ResolveVisualPosition(Vector3.zero, 0.5f));

    // Destroy remaining cleanly
    FindMethod(typeof(PowerNodeComponentBase), "OnDestroy")!.Invoke(cDirect, null);
    FindMethod(typeof(PowerNodeComponentBase), "OnDestroy")!.Invoke(cNestedNoEnd, null);
    FindMethod(typeof(PowerNodeComponentBase), "OnDestroy")!.Invoke(cConnPoint, null);
    FindMethod(typeof(PowerNodeComponentBase), "OnDestroy")!.Invoke(cConn, null);
    FindMethod(typeof(PowerNodeComponentBase), "OnDestroy")!.Invoke(cFallback, null);
  }

  // --- 6. PowerSourceComponent ---
  [Test]
  public void PowerSourceComponent_CoversAwakeAnimationsAndLifecycle()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(AnimatedMaterialController), nameof(AnimatedMaterialController.InitMainTex)),
      prefix: new HarmonyMethod(typeof(PowerSharedComponentsCoverageTests), nameof(Skip)));

    // Missing meshes/power_rotator throws
    var badGo = new GameObject("BadSource");
    badGo.SetActive(false);
    var badSource = badGo.AddComponent<PowerSourceComponent>();
    Assert.Throws<TargetInvocationException>(() => FindMethod(typeof(PowerSourceComponent), "Awake")!.Invoke(badSource, null));

    // Valid hierarchy
    var go = new GameObject("GoodSource");
    go.SetActive(false);
    var energyLevel = CreateChild(go, "energy_level");
    var meshes = CreateChild(go, "meshes");
    CreateChild(meshes, "power_rotator");
    var core = CreateChild(meshes, "power_core");
    var innerEnergy = CreateChild(core, "energy_core_inner");
    innerEnergy.SetActive(false);
    var animInner = CreateChild(core, "animated_inner_core");
    var animOuter = CreateChild(core, "animated_outer_core");

    var src = go.AddComponent<PowerSourceComponent>();
    FindMethod(typeof(PowerSourceComponent), "Awake")!.Invoke(src, null);
    Assert.Multiple(() =>
    {
      Assert.That(src.powerRotator, Is.Not.Null);
      Assert.That(src.powerRotator.HasRotation, Is.True);
      Assert.That(energyLevel.activeSelf, Is.False);
      Assert.That(animInner.activeSelf, Is.False);
      Assert.That(animOuter.activeSelf, Is.False);
      Assert.That(innerEnergy.activeSelf, Is.True);
    });

    var data = new PowerSourceData { Fuel = 50f, FuelCapacity = 100f, IsRunning = true, IsValid = true };
    src.SetData(data);
    Assert.Multiple(() =>
    {
      Assert.That(src.Fuel, Is.EqualTo(50f));
      Assert.That(src.FuelCapacity, Is.EqualTo(100f));
      Assert.That(src.fuelType, Is.EqualTo(data.fuelType));
      Assert.That(src.IsActive, Is.True);
      Assert.That(src.IsRunning, Is.True);
      Assert.That(src.isRunning, Is.True);
    });

    src.FixedUpdate();
    Assert.That(core.transform.localScale.x, Is.EqualTo(0.65f).Within(0.01f));
    Assert.That(src.powerRotator.RotationalVector, Is.EqualTo(src.powerRotatorDischargeDirection));

    // Toggle running off/on for rotator enable/disable
    data.IsRunning = false;
    src.UpdatePowerRotationAnimations();
    Assert.That(src.powerRotator.enabled, Is.False);
    data.IsRunning = true;
    src.UpdatePowerRotationAnimations();
    Assert.That(src.powerRotator.enabled, Is.True);

    // CreateAnimatedMaterialController (add + reuse) & UpdatePowerCoreAnimations
    var matCtrl1 = src.CreateAnimatedMaterialController(animInner.transform);
    var matCtrl2 = src.CreateAnimatedMaterialController(animInner.transform);
    Assert.That(matCtrl2, Is.SameAs(matCtrl1));
    data.FuelCapacity = 0f;
    src.UpdatePowerCoreAnimations(matCtrl1);
    Assert.That(matCtrl1.enabled, Is.False);
    data.FuelCapacity = 100f;
    src.UpdatePowerCoreAnimations(matCtrl1);
    Assert.That(matCtrl1.enabled, Is.True);

    // Invalid data early returns
    data.IsValid = false;
    src.FixedUpdate();
    src.UpdatePowerCoreSize();
    src.UpdatePowerCoreAnimations(matCtrl1);
    src.UpdatePowerRotationAnimations();

    FindMethod(typeof(PowerSourceComponent), "Start")!.Invoke(src, null);
    FindMethod(typeof(PowerSourceComponent), "OnDestroy")!.Invoke(src, null);
  }

  // --- 7. PowerStorageComponent ---
  [Test]
  public void PowerStorageComponent_CoversBugFixesLifecycleAndScale()
  {
    // Missing meshes/power_rotator throws
    var badGo = new GameObject("BadStorage");
    badGo.SetActive(false);
    var badStorage = badGo.AddComponent<PowerStorageComponent>();
    Assert.Throws<TargetInvocationException>(() => FindMethod(typeof(PowerStorageComponent), "Awake")!.Invoke(badStorage, null));

    var go = new GameObject("GoodStorage");
    go.SetActive(false);
    var energyLevel = CreateChild(go, "energy_level");
    var meshes = CreateChild(go, "meshes");
    CreateChild(meshes, "power_rotator");

    var stg = go.AddComponent<PowerStorageComponent>();
    FindMethod(typeof(PowerStorageComponent), "Awake")!.Invoke(stg, null);
    Assert.That(stg.powerRotator, Is.Not.Null);
    Assert.That(energyLevel.transform.localScale.y, Is.EqualTo(0f));

    var d1 = new PowerStorageData { EnergyCapacity = 200f, Energy = 100f, IsValid = true };
    d1.SetActive(true);
    var d2 = new PowerStorageData { EnergyCapacity = 100f, Energy = 50f, IsValid = true };
    d2.SetActive(true);

    // SetData attaches OnLoad; switching unsubscribes old
    stg.SetData(d1);
    stg.SetData(d2);
    Assert.Multiple(() =>
    {
      Assert.That(stg.Energy, Is.EqualTo(50f));
      Assert.That(stg.EnergyCapacity, Is.EqualTo(100f));
      Assert.That(stg.CapacityRemaining, Is.EqualTo(50f));
      Assert.That(stg.IsActive, Is.True);
    });

    // Regression: OnDisable -> OnEnable must properly re-subscribe OnLoad (not unsubscribe!)
    stg.OnDisable();
    stg.OnEnable();
    _unity.Registry.TimeSeconds = 10f;
    d2.Energy = 75f;
    d2.OnLoad?.Invoke();
    Assert.That(energyLevel.transform.localScale.y, Is.EqualTo(0.75f).Within(0.01f));
    Assert.That(stg.IsCharging, Is.True);
    Assert.That(stg.powerRotator.RotationalVector, Is.EqualTo(stg.powerRotatorChargeDirection));

    // Unchanged energy skips scale update cleanly
    stg.FixedUpdate();
    // Discharge past chargeCheckInterval
    _unity.Registry.TimeSeconds = 12f;
    stg.UpdatePowerVisualStates(80f, 40f);
    Assert.That(stg.IsCharging, Is.False);
    Assert.That(stg.powerRotator.RotationalVector, Is.EqualTo(stg.powerRotatorDischargeDirection));

    // <= 0.01f deactivates energyLevel; > 0.01f reactivates it
    d2.Energy = 0f;
    stg.Start();
    Assert.That(energyLevel.activeSelf, Is.False);
    d2.Energy = 25f;
    stg.FixedUpdate();
    Assert.That(energyLevel.activeSelf, Is.True);
    Assert.That(energyLevel.transform.localScale.y, Is.EqualTo(0.25f).Within(0.01f));

    // Inactive disables rotator
    d2.SetActive(false);
    stg.UpdatePowerRotationAnimations();
    Assert.That(stg.powerRotator.enabled, Is.False);
    d2.SetActive(true);
    stg.UpdatePowerRotationAnimations();
    Assert.That(stg.powerRotator.enabled, Is.True);

    // Invalid data early return in UpdateChargeScale
    d2.IsValid = false;
    stg.FixedUpdate();
    stg.OnDisable();
  }

  // --- 8. PowerPylon ---
  [Test]
  public void PowerPylon_CoversAwakeCoilsTurretsAndVisualResolution()
  {
    var p1Go = new GameObject("Pylon1");
    p1Go.transform.position = new Vector3(0f, 0f, 0f);
    var coil = CreateChild(p1Go, "coil");
    var coilStart = CreateChild(coil, "start", new Vector3(0f, 3f, 0f));
    CreateChild(coil, "end", new Vector3(0f, 1f, 0f));
    var wireConn = CreateChild(p1Go, "wire_connector", new Vector3(0f, 4f, 0f));
    var legacyFx = CreateChild(p1Go, "lightning_effects");
    var turret1 = CreateChild(p1Go, "turret_pivot", new Vector3(0f, 5f, 0f));
    CreateChild(p1Go, "coil_connection_upper_e", new Vector3(1f, 3f, 0f));
    CreateChild(p1Go, "coil_connection_upper_w", new Vector3(-1f, 3f, 0f));
    CreateChild(p1Go, "coil_connection_lower_e", new Vector3(1f, 1f, 0f));
    var p1 = p1Go.AddComponent<PowerPylon>();

    var p2Go = new GameObject("Pylon2");
    p2Go.transform.position = new Vector3(10f, 0f, 0f);
    var turret2 = CreateChild(p2Go, "turret_pivot", new Vector3(0f, 5f, 0f));
    CreateChild(p2Go, "coil_connection_upper_w", new Vector3(-1f, 3f, 0f));
    var p2 = p2Go.AddComponent<PowerPylon>();

    var pNoCoilGo = new GameObject("PylonNoCoil");
    pNoCoilGo.transform.position = new Vector3(50f, 0f, 0f);
    var pNoCoil = pNoCoilGo.AddComponent<PowerPylon>();

    FindMethod(typeof(PowerPylon), "Awake")!.Invoke(p1, null);
    FindMethod(typeof(PowerPylon), "OnEnable")!.Invoke(p1, null);
    FindMethod(typeof(PowerPylon), "Start")!.Invoke(p1, null);
    FindMethod(typeof(PowerPylon), "Awake")!.Invoke(p2, null);
    FindMethod(typeof(PowerPylon), "OnEnable")!.Invoke(p2, null);
    FindMethod(typeof(PowerPylon), "Awake")!.Invoke(pNoCoil, null);
    FindMethod(typeof(PowerPylon), "OnEnable")!.Invoke(pNoCoil, null);

    p1.SetNetworkId("netA");
    Assert.Multiple(() =>
    {
      Assert.That(legacyFx.activeSelf, Is.False);
      Assert.That(p1.HasRailTurret, Is.True);
      Assert.That(p1.TurretPoint, Is.EqualTo(turret1.transform.position));
      Assert.That(p1.MaxConnectionDistance, Is.EqualTo(50f));
      Assert.That(p1.NetworkId, Is.EqualTo("netA"));
      Assert.That(p1.Position, Is.EqualTo(p1Go.transform.position));
      Assert.That(p1.IsActive, Is.True);
      Assert.That(p1.ConnectorPoint, Is.EqualTo(wireConn.transform.position));
      // ConnectorPoint fallback to coilTop then position + 2 up
      p1.wireConnector = null;
      Assert.That(p1.ConnectorPoint, Is.EqualTo(coilStart.transform.position));
      p1.wireConnector = wireConn.transform;
      Assert.That(pNoCoil.ConnectorPoint, Is.EqualTo(pNoCoilGo.transform.position + Vector3.up * 2f));
      Assert.That(pNoCoil.TurretPoint, Is.EqualTo(pNoCoil.ConnectorPoint));
      Assert.That(pNoCoil.GetRandomCoilConnectionPosition(), Is.EqualTo(pNoCoil.ConnectorPoint));
      Assert.That(pNoCoil.GetCoilConnectionPositionToward(Vector3.right), Is.EqualTo(pNoCoil.ConnectorPoint));
    });

    // Coil selection (upper, lower, vertical-only target, random)
    Assert.That(p1.GetRandomCoilConnectionPosition().y, Is.GreaterThan(0f));
    Assert.That(p1.GetCoilConnectionPositionToward(new Vector3(10f, 3f, 0f), true).x, Is.GreaterThan(0f));
    Assert.That(p1.GetCoilConnectionPositionToward(new Vector3(10f, 1f, 0f), false).y, Is.EqualTo(1f).Within(0.01f));
    Assert.That(p1.GetCoilConnectionPositionToward(new Vector3(0f, 2f, 0f), true).y, Is.EqualTo(3f).Within(0.01f));

    // ResolveVisualPosition (1-arg and 2-arg)
    Assert.That(PowerPylon.ResolveVisualPosition(new Vector3(0.2f, 0f, 0f)), Is.Not.EqualTo(new Vector3(0.2f, 0f, 0f)));
    Assert.That(PowerPylon.ResolveVisualPosition(new Vector3(0.2f, 0f, 0f), new Vector3(10f, 0f, 0f)).x, Is.GreaterThan(0f));
    Assert.That(PowerPylon.ResolveVisualPosition(new Vector3(999f, 0f, 0f)), Is.EqualTo(new Vector3(999f, 0f, 0f)));

    // DisambiguateSharedPylonEndpoint (both branches)
    PowerPylon.DisambiguateSharedPylonEndpoint(Vector3.zero, Vector3.zero, new Vector3(1f, 0f, 0f), out var kf1, out var kt1);
    Assert.That(kf1 && !kt1, Is.True);
    PowerPylon.DisambiguateSharedPylonEndpoint(Vector3.zero, new Vector3(1f, 0f, 0f), Vector3.zero, out var kf2, out var kt2);
    Assert.That(!kf2 && kt2, Is.True);

    // ResolveVisualPair: turret <-> turret
    PowerPylon.ResolveVisualPair(p1Go.transform.position, p2Go.transform.position, out var rf1, out var rt1, out var fd1, out var td1);
    Assert.Multiple(() =>
    {
      Assert.That(rf1, Is.EqualTo(turret1.transform.position));
      Assert.That(rt1, Is.EqualTo(turret2.transform.position));
      Assert.That(fd1, Is.EqualTo(Vector3.up));
      Assert.That(td1, Is.EqualTo(Vector3.up));
    });

    // ResolveVisualPair: pylon <-> pylon (non-turret) via 5-arg overload + pylon <-> appliance + shared-pylon
    UnityEngine.Object.DestroyImmediate(turret1);
    FindMethod(typeof(PowerPylon), "Awake")!.Invoke(p1, null);
    PowerPylon.ResolveVisualPair(p1Go.transform.position, p2Go.transform.position, out var rf2, out var rt2);
    Assert.That(rf2.x, Is.GreaterThan(0f));
    Assert.That(rt2.x, Is.LessThan(10f));

    // Pylon <-> appliance (lower coil, downward direction)
    PowerPylon.ResolveVisualPair(p1Go.transform.position, new Vector3(3f, 0f, 0f), out var rf3, out var rt3, out var fd3, out var td3);
    Assert.That(fd3, Is.EqualTo(Vector3.down));
    Assert.That(td3, Is.EqualTo(Vector3.up));
    Assert.That(rt3, Is.EqualTo(new Vector3(3f, 0f, 0f)));

    // Appliance <-> pylon
    PowerPylon.ResolveVisualPair(new Vector3(3f, 0f, 0f), p1Go.transform.position, out _, out _, out var fd4, out var td4);
    Assert.That(fd4, Is.EqualTo(Vector3.up));
    Assert.That(td4, Is.EqualTo(Vector3.down));

    // Shared pylon disambiguation (both endpoints near p1)
    PowerPylon.ResolveVisualPair(new Vector3(0.1f, 0f, 0f), new Vector3(0.8f, 0f, 0f), out _, out var rt5);
    Assert.That(rt5, Is.EqualTo(new Vector3(0.8f, 0f, 0f)));
    PowerPylon.ResolveVisualPair(new Vector3(0.8f, 0f, 0f), new Vector3(0.1f, 0f, 0f), out var rf6, out _);
    Assert.That(rf6, Is.EqualTo(new Vector3(0.8f, 0f, 0f)));

    // Destroyed pylon pruning & OnDisable
    UnityEngine.Object.DestroyImmediate(pNoCoil);
    Assert.That(PowerPylon.ResolveVisualPosition(new Vector3(50f, 0f, 0f)), Is.EqualTo(new Vector3(50f, 0f, 0f)));
    FindMethod(typeof(PowerPylon), "OnDisable")!.Invoke(p1, null);
    FindMethod(typeof(PowerPylon), "OnDisable")!.Invoke(p2, null);
  }

  private static PowerConduitData CreateConduit(PowerConduitMode mode, string channel, Vector3 pos, float eitr, float capacity)
  {
    var c = new PowerConduitData { Mode = mode, Channel = channel, Position = pos, ConnectionRange = 10f };
    c.PlayerPeerToData[1L] = new PowerConduitData.PlayerEitrData(c)
    {
      PlayerId = 1L,
      Eitr = eitr,
      EitrCapacity = capacity
    };
    c.UpdateActiveStatus();
    return c;
  }

  private static PowerConsumerData CreateConsumer(string channel, Vector3 pos)
  {
    var consumer = new PowerConsumerData { Channel = channel, Position = pos, ConnectionRange = 10f, IsDemanding = true };
    consumer.UpdatePowerConsumptionValues(2f);
    return consumer;
  }

  // --- 9. PowerSystemSimulator uncovered visual fallback branches ---
  [Test]
  public void PowerSystemSimulator_CoversDisplayDataAndVisualFallbackBranches()
  {
    var display = new PowerSystemSimulator.PowerSystemDisplayData
    {
      Cached_NetworkDataString = "ok",
      NetworkConsumerPowerStatus = "full",
      NetworkFuelCapacity = 10f,
      NetworkFuelSupply = 5f,
      NetworkPowerCapacity = 20f,
      NetworkPowerDemand = 4f,
      NetworkPowerSupply = 15f
    };
    Assert.That(display.NetworkPowerCapacity, Is.EqualTo(20f));

    // 1. Drain conduit -> pylon-only fallback (no channel-A storage; channel-B storage creates demand)
    var events = new List<PowerTransferVisualEvent>();
    var drainPylonSim = new PowerSimulationData
    {
      DeltaTime = 1f,
      Storages = { new PowerStorageData { Channel = "B", EnergyCapacity = 100f, Energy = 0f, Position = new Vector3(50f, 0f, 0f), ConnectionRange = 10f } },
      Conduits = { CreateConduit(PowerConduitMode.Drain, "A", Vector3.zero, eitr: 50f, capacity: 100f) },
      Pylons = { new PowerPylonData { Channel = "A", Position = new Vector3(2f, 0f, 0f), ConnectionRange = 10f } }
    };
    PowerSystemSimulator.Simulate(drainPylonSim, events);
    Assert.That(events, Has.Count.GreaterThanOrEqualTo(1));

    // 2. Charge conduit -> pylon-only fallback (supply provided by drain conduit)
    events.Clear();
    var chargePylonSim = new PowerSimulationData
    {
      DeltaTime = 1f,
      Storages = { new PowerStorageData { Channel = "B", EnergyCapacity = 100f, Energy = 0f, Position = new Vector3(50f, 0f, 0f), ConnectionRange = 10f } },
      Conduits =
      {
        CreateConduit(PowerConduitMode.Charge, "A", Vector3.zero, eitr: 10f, capacity: 100f),
        CreateConduit(PowerConduitMode.Drain, "A", new Vector3(1f, 0f, 0f), eitr: 80f, capacity: 100f)
      },
      Pylons = { new PowerPylonData { Channel = "A", Position = new Vector3(2f, 0f, 0f), ConnectionRange = 10f } }
    };
    PowerSystemSimulator.Simulate(chargePylonSim, events);
    Assert.That(events, Has.Count.GreaterThanOrEqualTo(1));

    // 3. Drain conduit -> consumer fallback (no storage, no pylon)
    events.Clear();
    var drainConsumerSim = new PowerSimulationData
    {
      DeltaTime = 1f,
      Conduits = { CreateConduit(PowerConduitMode.Drain, "A", Vector3.zero, eitr: 50f, capacity: 100f) },
      Consumers = { CreateConsumer("A", new Vector3(3f, 0f, 0f)) }
    };
    PowerSystemSimulator.Simulate(drainConsumerSim, events);
    Assert.That(events, Has.Count.GreaterThanOrEqualTo(1));

    // 4. Charge conduit <- source fallback + source -> consumer fallback (storage on channel B)
    events.Clear();
    var sourceConsumerSim = new PowerSimulationData
    {
      DeltaTime = 1f,
      Storages = { new PowerStorageData { Channel = "B", EnergyCapacity = 100f, Energy = 0f, Position = new Vector3(50f, 0f, 0f), ConnectionRange = 10f } },
      Conduits =
      {
        CreateConduit(PowerConduitMode.Charge, "A", Vector3.zero, eitr: 10f, capacity: 100f),
        CreateConduit(PowerConduitMode.Drain, "A", new Vector3(1f, 0f, 0f), eitr: 80f, capacity: 100f)
      },
      Sources = { new PowerSourceData { Channel = "A", Fuel = 100f, FuelCapacity = 100f, Position = new Vector3(2f, 0f, 0f), ConnectionRange = 10f, IsRunning = true } },
      Consumers = { CreateConsumer("A", new Vector3(4f, 0f, 0f)) }
    };
    PowerSystemSimulator.Simulate(sourceConsumerSim, events);
    Assert.That(events, Has.Count.GreaterThanOrEqualTo(1));

    // 5. FindNearestChargeableStorage skips full & wrong-channel storages and picks closer chargeable storage
    events.Clear();
    var pickStorageSim = new PowerSimulationData
    {
      DeltaTime = 1f,
      Storages =
      {
        new PowerStorageData { Channel = "A", EnergyCapacity = 50f, Energy = 50f, Position = new Vector3(1f, 0f, 0f), ConnectionRange = 10f },
        new PowerStorageData { Channel = "B", EnergyCapacity = 50f, Energy = 0f, Position = new Vector3(1f, 0f, 0f), ConnectionRange = 10f },
        new PowerStorageData { Channel = "A", EnergyCapacity = 50f, Energy = 10f, Position = new Vector3(3f, 0f, 0f), ConnectionRange = 10f }
      },
      Sources = { new PowerSourceData { Channel = "A", Fuel = 100f, FuelCapacity = 100f, Position = Vector3.zero, ConnectionRange = 10f, IsRunning = true } }
    };
    PowerSystemSimulator.Simulate(pickStorageSim, events);
    Assert.That(events, Has.Count.GreaterThanOrEqualTo(1));
  }
}
