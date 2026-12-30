using System.Linq;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class DockClampMigrationTests
{
  [SetUp]
  public void SetUp()
  {
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    LegacyPrefabCatalog.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    LegacyPrefabCatalog.Reset();
  }

  [Test]
  public void VehicleDockClampComponent_ResolvesAttachPoint_TracksStationRegistryAndMultiClampVehicle()
  {
    using var harness = new UnityTestHarness();

    // 1. Standalone station-side dock clamp with child attachpoint
    var stationClampGo = new GameObject(PrefabNames.DockAttachpoint);
    stationClampGo.transform.position = new Vector3(10f, 2f, 0f);
    var attachGo = new GameObject("attachpoint");
    attachGo.transform.SetParent(stationClampGo.transform, false);
    attachGo.transform.localPosition = new Vector3(0f, 0f, 1.5f);

    var stationClamp = stationClampGo.AddComponent<VehicleDockClampComponent>();
    Assert.That(stationClamp.AttachPoint, Is.SameAs(attachGo.transform));
    Assert.That(stationClamp.IsAttachedToVehicle, Is.False);
    Assert.That(VehicleDockClampComponent.ActiveStationClamps, Does.Contain(stationClamp));
    Assert.That(stationClamp.GetHoverName(), Is.Not.Empty);
    Assert.That(stationClamp.GetHoverText(), Does.Contain("Station"));
    Assert.That(stationClamp.GetHoverOffset(), Is.EqualTo(0f));

    // FindNearestStationClamp finds clamp within radius and ignores beyond radius
    var found = VehicleDockClampComponent.FindNearestStationClamp(new Vector3(12f, 2f, 0f), 10f);
    Assert.That(found, Is.SameAs(stationClamp));
    Assert.That(VehicleDockClampComponent.FindNearestStationClamp(new Vector3(50f, 2f, 0f), 5f), Is.Null);

    // 2. Multi-clamp vehicle registration without VehicleTools loaded
    var vehicleGo = new GameObject("Vehicle");
    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    typeof(VehiclePiecesController).GetField("m_dockClamps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!
      .SetValue(vpc, new System.Collections.Generic.List<VehicleDockClampComponent>());
    harness.Registry.RegisterComponent(vehicleGo, vpc);

    var portGo = new GameObject("PortClamp");
    var starboardGo = new GameObject("StarboardClamp");
    var portClamp = portGo.AddComponent<VehicleDockClampComponent>();
    var starboardClamp = starboardGo.AddComponent<VehicleDockClampComponent>();

    portClamp.BindToVehicle(vpc);
    starboardClamp.BindToVehicle(vpc);

    Assert.That(vpc.m_dockClamps, Has.Count.EqualTo(2));
    Assert.That(vpc.PrimaryDockClamp, Is.SameAs(portClamp));
    Assert.That(portClamp.IsAttachedToVehicle, Is.True);
    Assert.That(portClamp.GetHoverText(), Does.Contain("Vehicle"));
    Assert.That(VehicleDockClampComponent.ActiveStationClamps, Does.Not.Contain(portClamp));
    Assert.That(vpc.GetDockClampPoses(), Has.Count.EqualTo(2));

    // Unbind returns clamp to station registry if still active
    portClamp.UnbindFromVehicle(vpc);
    vpc.UnregisterDockClamp(portClamp);
    Assert.That(vpc.m_dockClamps, Has.Count.EqualTo(1));
    Assert.That(vpc.PrimaryDockClamp, Is.SameAs(starboardClamp));
    Assert.That(starboardClamp.ParentPiecesController, Is.SameAs(vpc));
    Assert.That(starboardClamp.LocalOffsetFromVehicleRoot, Is.EqualTo(Vector3.zero));

    // Attach Manager so LocalOffsetFromVehicleRoot computes inverse-transformed offset
    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    harness.Registry.RegisterComponent(vehicleGo, vm);
    vpc.Manager = vm;
    starboardGo.transform.position = new Vector3(3f, 1f, -2f);
    Assert.That(starboardClamp.LocalOffsetFromVehicleRoot.x, Is.EqualTo(3f).Within(0.01f));

    // ParentStation property getter/setter & OnDestroy while attached to vehicle unregisters clamp
    var stGo = new GameObject("DummyStation");
    var stComp = stGo.AddComponent<global::ValheimVehicles.Integrations.RailSystem.VehicleStationComponent>();
    stationClamp.ParentStation = stComp;
    Assert.That(stationClamp.ParentStation, Is.SameAs(stComp));

    // Lazy AttachPoint resolution without Awake (cached field reset)
    typeof(VehicleDockClampComponent).GetField("_cachedAttachPoint", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
      .SetValue(starboardClamp, null);
    Assert.That(starboardClamp.AttachPoint, Is.SameAs(starboardGo.transform));

    // Destroying vehicle-attached clamp auto-unregisters from VehiclePiecesController
    UnityEngine.Object.DestroyImmediate(starboardGo);
    Assert.That(vpc.m_dockClamps, Is.Empty);

    // Destroying station clamp cleans static registry
    UnityEngine.Object.DestroyImmediate(stationClampGo);
    Assert.That(VehicleDockClampComponent.ActiveStationClamps, Does.Not.Contain(stationClamp));
    Assert.That(VehicleDockClampComponent.FindNearestStationClamp(new Vector3(float.NaN, 0f, 0f), 10f), Is.Null);
  }

  [Test]
  public void VehicleStation_AndDockClamp_DefaultRecipes_AndCatalogOwnership_MatchSpec()
  {
    // Vehicle Station is Plains tier: Copper x3, BlackMetal x6, SurtlingCore x1 (no Eitr)
    var stationReqs = PrefabRecipeConfig.DefaultRequirements[PrefabNames.VehicleStation];
    Assert.That(stationReqs.Length, Is.EqualTo(3));
    Assert.That(stationReqs.Any(r => r.Item == "Copper" && r.Amount == 3 && r.Recover), Is.True);
    Assert.That(stationReqs.Any(r => r.Item == "BlackMetal" && r.Amount == 6 && r.Recover), Is.True);
    Assert.That(stationReqs.Any(r => r.Item == "SurtlingCore" && r.Amount == 1 && r.Recover), Is.True);
    Assert.That(stationReqs.Any(r => r.Item == "Eitr"), Is.False);

    // Dock Clamp default recipe: Iron x2, IronNails x4
    var clampReqs = PrefabRecipeConfig.DefaultRequirements[PrefabNames.DockAttachpoint];
    Assert.That(clampReqs.Length, Is.EqualTo(2));
    Assert.That(clampReqs.Any(r => r.Item == "Iron" && r.Amount == 2 && r.Recover), Is.True);
    Assert.That(clampReqs.Any(r => r.Item == "IronNails" && r.Amount == 4 && r.Recover), Is.True);

    // LegacyPrefabCatalogDefaults assigns DockAttachpoint to VehicleCore
    LegacyPrefabCatalogDefaults.RegisterV6MovedPrefabs();
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(PrefabNames.DockAttachpoint, out var entry), Is.True);
    Assert.That(entry.TargetModGuid, Is.EqualTo(LegacyPrefabCatalogDefaults.VehicleCoreGuid));
    Assert.That(DockClampPrefabs.IsDockClampEnabled(), Is.True);
  }
}
