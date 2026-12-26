using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class LegacyPrefabCatalogTests
{
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    LegacyPrefabCatalog.Reset();
    LegacyPrefabRuntimeCoordinator.Reset();
    LegacyMovedPrefabStubComponent.ResetSessionTracking();
  }

  [TearDown]
  public void TearDown()
  {
    LegacyPrefabCatalog.Reset();
    LegacyPrefabRuntimeCoordinator.Reset();
    LegacyMovedPrefabStubComponent.ResetSessionTracking();
  }

  [Test]
  public void LegacyPrefabEntry_ValidatesArgumentsAndComputesHashes()
  {
    Assert.Throws<ArgumentException>(() => new LegacyPrefabEntry("", "Target", "guid", "pkg"));
    Assert.Throws<ArgumentException>(() => new LegacyPrefabEntry("Legacy", "", "guid", "pkg"));
    Assert.Throws<ArgumentException>(() => new LegacyPrefabEntry("Legacy", "Target", "", "pkg"));
    Assert.Throws<ArgumentException>(() => new LegacyPrefabEntry("Legacy", "Target", "guid", ""));

    var same = new LegacyPrefabEntry("ValheimVehicles_PowerPylon", "ValheimVehicles_PowerPylon", "zolantris.PowerSystem", "zolantris-PowerSystem");
    Assert.That(same.IsRenamed, Is.False);
    Assert.That(same.LegacyPrefabHash, Is.EqualTo(same.TargetPrefabHash));

    var renamed = new LegacyPrefabEntry("ValheimVehicles_PowerPylon", "PowerSystem_Pylon", "zolantris.PowerSystem", "zolantris-PowerSystem");
    Assert.That(renamed.IsRenamed, Is.True);
    Assert.That(renamed.LegacyPrefabHash, Is.Not.EqualTo(renamed.TargetPrefabHash));
    Assert.That(renamed.TargetModGuid, Is.EqualTo("zolantris.PowerSystem"));
    Assert.That(renamed.TargetPackageName, Is.EqualTo("zolantris-PowerSystem"));
  }

  [Test]
  public void Catalog_ResolveAgainstScene_ClassifiesAlreadyRegisteredAliasAndStub()
  {
    Assert.Throws<ArgumentException>(() => LegacyPrefabCatalog.Register(default));
    Assert.Throws<ArgumentNullException>(() => LegacyPrefabCatalog.RegisterRange(null!));
    Assert.Throws<ArgumentNullException>(() => LegacyPrefabCatalog.ResolveAgainstScene(null!));
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("", out _), Is.False);

    var sameInstalled = new LegacyPrefabEntry("VV_Rail", "VV_Rail", "zolantris.VehicleRails", "zolantris-VehicleRails");
    var renamedInstalled = new LegacyPrefabEntry("VV_OldPylon", "PS_Pylon", "zolantris.PowerSystem", "zolantris-PowerSystem");
    var legacyOnlyInstalled = new LegacyPrefabEntry("VV_LegacyPresent", "VV_NewMissing", "zolantris.PowerSystem", "zolantris-PowerSystem");
    var missing = new LegacyPrefabEntry("VV_Cannon", "VV_Cannon", "zolantris.Cannons", "zolantris-Cannons");

    LegacyPrefabCatalog.RegisterRange(new[] { sameInstalled, renamedInstalled, legacyOnlyInstalled, missing });

    Assert.That(LegacyPrefabCatalog.GetAllEntries(), Has.Count.EqualTo(4));
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("VV_OldPylon", out var byName), Is.True);
    Assert.That(byName.TargetPrefabName, Is.EqualTo("PS_Pylon"));
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyHash(renamedInstalled.LegacyPrefabHash, out var byHash), Is.True);
    Assert.That(byHash.LegacyPrefabName, Is.EqualTo("VV_OldPylon"));

    var scenePrefabs = new HashSet<string>(StringComparer.Ordinal)
    {
      "VV_Rail",
      "PS_Pylon",
      "VV_LegacyPresent"
    };

    var resolutions = LegacyPrefabCatalog.ResolveAgainstScene(scenePrefabs.Contains);
    Assert.That(resolutions, Has.Count.EqualTo(4));

    var map = LegacyPrefabCatalog.BuildHashMigrationMap(resolutions);
    Assert.That(map, Has.Count.EqualTo(1));
    Assert.That(map[renamedInstalled.LegacyPrefabHash], Is.EqualTo(renamedInstalled.TargetPrefabHash));
    Assert.That(LegacyPrefabCatalog.BuildHashMigrationMap(null!), Is.Empty);

    var byLegacy = new Dictionary<string, LegacyPrefabResolutionKind>();
    foreach (var r in resolutions) byLegacy[r.Entry.LegacyPrefabName] = r.Action;

    Assert.That(byLegacy["VV_Rail"], Is.EqualTo(LegacyPrefabResolutionKind.AlreadyRegistered));
    Assert.That(byLegacy["VV_OldPylon"], Is.EqualTo(LegacyPrefabResolutionKind.RegisterAlias));
    Assert.That(byLegacy["VV_LegacyPresent"], Is.EqualTo(LegacyPrefabResolutionKind.AlreadyRegistered));
    Assert.That(byLegacy["VV_Cannon"], Is.EqualTo(LegacyPrefabResolutionKind.RegisterPreservationStub));
  }

  [Test]
  public void Catalog_MigrateZdos_RewritesOnlyOwnedMatchingValidZdos()
  {
    Assert.Throws<ArgumentNullException>(() => LegacyPrefabCatalog.MigrateZdos(Array.Empty<ZDO>(), new Dictionary<int, int>(), null!, (_, _) => { }));
    Assert.Throws<ArgumentNullException>(() => LegacyPrefabCatalog.MigrateZdos(Array.Empty<ZDO>(), new Dictionary<int, int>(), _ => true, null!));

    // Empty-map fast-path
    Assert.That(LegacyPrefabCatalog.MigrateZdos(null, new Dictionary<int, int> { [1] = 2 }, _ => true, (_, _) => { }), Is.EqualTo(0));
    Assert.That(LegacyPrefabCatalog.MigrateZdos(Array.Empty<ZDO>(), new Dictionary<int, int>(), _ => true, (_, _) => { }), Is.EqualTo(0));

    var ownedMatch = CreateZdo(100, new ZDOID(1, 1));
    var unownedMatch = CreateZdo(100, new ZDOID(1, 2));
    var otherPrefab = CreateZdo(200, new ZDOID(1, 3));
    var invalidZdo = CreateZdo(100, ZDOID.None);

    var rewritten = new Dictionary<ZDO, int>();
    var map = new Dictionary<int, int> { [100] = 999 };

    var count = LegacyPrefabCatalog.MigrateZdos(
      new ZDO?[] { null, ownedMatch, unownedMatch, otherPrefab, invalidZdo }!,
      map,
      z => ReferenceEquals(z, ownedMatch),
      (z, newHash) => rewritten[z] = newHash);

    Assert.That(count, Is.EqualTo(1));
    Assert.That(rewritten.ContainsKey(ownedMatch), Is.True);
    Assert.That(rewritten[ownedMatch], Is.EqualTo(999));
  }

  [Test]
  public void LegacyMovedPrefabStubComponent_LifecycleHoverAndThrottledSessionWarning()
  {
    using var harness = new UnityTestHarness();
    var go = new GameObject("StubPiece");
    var stub = go.AddComponent<LegacyMovedPrefabStubComponent>();
    stub.Configure("ValheimVehicles_Cannon", "ValheimVehicles_Cannon", "zolantris.Cannons", "zolantris-Cannons");

    // Re-invoke Awake after Configure to exercise Awake's recording path
    typeof(LegacyMovedPrefabStubComponent)
      .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(stub, null);
    LegacyMovedPrefabStubComponent.RecordPreservedPiece("zolantris-Cannons");
    LegacyMovedPrefabStubComponent.RecordPreservedPiece("");

    Assert.That(stub.GetHoverName(), Is.EqualTo("ValheimVehicles_Cannon"));
    Assert.That(stub.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(stub.GetHoverText(), Is.EqualTo("[Missing Mod: zolantris-Cannons] Piece preserved — install to restore"));

    var counts = LegacyMovedPrefabStubComponent.GetPreservedCountsByPackage();
    Assert.That(counts["zolantris-Cannons"], Is.EqualTo(2));

    // Awake() already emitted and consumed the one-time session warning for zolantris-Cannons
    Assert.That(LegacyMovedPrefabStubComponent.TryConsumeSessionWarning("zolantris-Cannons", out _), Is.False);

    // Reset session tracking to verify formatted count message and throttling directly
    LegacyMovedPrefabStubComponent.ResetSessionTracking();
    LegacyMovedPrefabStubComponent.RecordPreservedPiece("zolantris-Cannons");
    LegacyMovedPrefabStubComponent.RecordPreservedPiece("zolantris-Cannons");
    Assert.That(LegacyMovedPrefabStubComponent.TryConsumeSessionWarning("zolantris-Cannons", out var msg), Is.True);
    Assert.That(msg, Does.Contain("Preserved 2 saved piece(s)"));
    Assert.That(msg, Does.Contain("zolantris-Cannons"));

    // Throttled: second call returns false
    Assert.That(LegacyMovedPrefabStubComponent.TryConsumeSessionWarning("zolantris-Cannons", out _), Is.False);
    Assert.That(LegacyMovedPrefabStubComponent.TryConsumeSessionWarning("", out _), Is.False);
    Assert.That(LegacyMovedPrefabStubComponent.TryConsumeSessionWarning("never-seen", out _), Is.False);

    // Fallback hover labels when fields are empty
    stub.Configure(null!, null!, "zolantris.Cannons", "");
    Assert.That(stub.GetHoverName(), Is.EqualTo("Preserved Piece"));
    Assert.That(stub.GetHoverText(), Is.EqualTo("[Missing Mod: zolantris.Cannons] Piece preserved — install to restore"));

    stub.Configure("", "", "", "");
    Assert.That(stub.GetHoverText(), Is.EqualTo("[Missing Mod: Unknown Module] Piece preserved — install to restore"));
  }

  [Test]
  public void RuntimeCoordinator_ApplyToScene_RegistersAliasesAndPreservationStubs()
  {
    using var harness = new UnityTestHarness();
    harness.RegisterProperty<Collider, bool>(nameof(Collider.isTrigger), false);
    harness.RegisterProperty<BoxCollider, Vector3>(nameof(BoxCollider.size), Vector3.one);
    var namedPrefabsField = typeof(ZNetScene).GetField("m_namedPrefabs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    var namedPrefabs = new Dictionary<int, GameObject>();
    namedPrefabsField.SetValue(scene, namedPrefabs);
    scene.m_prefabs = new List<GameObject>();

    // Null scene and empty catalog fast paths
    Assert.That(LegacyPrefabRuntimeCoordinator.ApplyToScene(null).StubsRegistered, Is.EqualTo(0));
    Assert.That(LegacyPrefabRuntimeCoordinator.ApplyToScene(scene).AliasesRegistered, Is.EqualTo(0));

    var existingEntry = new LegacyPrefabEntry("VV_ExistingRail", "VV_ExistingRail", "zolantris.VehicleRails", "zolantris-VehicleRails");
    var renamedEntry = new LegacyPrefabEntry("VV_OldPylonName", "PS_PylonNew", "zolantris.PowerSystem", "zolantris-PowerSystem");
    var missingEntry = new LegacyPrefabEntry("VV_MissingCannon", "VV_MissingCannon", "zolantris.Cannons", "zolantris-Cannons");

    var installedExisting = new GameObject("VV_ExistingRail");
    var installedRenamed = new GameObject("PS_PylonNew");
    namedPrefabs[existingEntry.TargetPrefabHash] = installedExisting;
    namedPrefabs[renamedEntry.TargetPrefabHash] = installedRenamed;

    LegacyPrefabCatalog.RegisterRange(new[] { existingEntry, renamedEntry, missingEntry });

    var summary = LegacyPrefabRuntimeCoordinator.ApplyToScene(scene);

    Assert.That(summary.AlreadyRegistered, Is.EqualTo(1));
    Assert.That(summary.AliasesRegistered, Is.EqualTo(1));
    Assert.That(summary.StubsRegistered, Is.EqualTo(1));

    // Case A: renamed prefab registered alias, no stub created
    Assert.That(
      PrefabRegistryController.ResolveAliasedHash(renamedEntry.LegacyPrefabHash),
      Is.EqualTo(renamedEntry.TargetPrefabHash));
    Assert.That(namedPrefabs.ContainsKey(renamedEntry.LegacyPrefabHash), Is.False);

    // Case B: missing prefab received a persistent preservation stub
    Assert.That(namedPrefabs.TryGetValue(missingEntry.LegacyPrefabHash, out var stubGo), Is.True);
    Assert.That(stubGo, Is.Not.Null);
    Assert.That(scene.m_prefabs, Does.Contain(stubGo));
    Assert.That(LegacyPrefabRuntimeCoordinator.GetCreatedStubPrefabs(), Does.Contain(stubGo));

    var nview = stubGo.GetComponent<ZNetView>();
    Assert.That(nview, Is.Not.Null);
    Assert.That(nview.m_persistent, Is.True);

    var stubComp = stubGo.GetComponent<LegacyMovedPrefabStubComponent>();
    Assert.That(stubComp, Is.Not.Null);
    Assert.That(stubComp.GetHoverText(), Does.Contain("zolantris-Cannons"));

    // Idempotent second call does not create duplicate stubs
    var secondSummary = LegacyPrefabRuntimeCoordinator.ApplyToScene(scene);
    Assert.That(secondSummary.StubsRegistered, Is.EqualTo(0));
  }

  [Test]
  public void RegisterV6MovedPrefabs_CoversSatelliteAndRaftPrefabs_AndExcludesCoalPowerSource()
  {
    var count = LegacyPrefabCatalogDefaults.RegisterV6MovedPrefabs();
    Assert.That(count, Is.GreaterThanOrEqualTo(120));

    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_Power_Source_Coal", out _), Is.False,
      "Power_Source_Coal is not registered by PowerSystemPrefabs and must not emit a spurious stub.");
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_Power_Pylon", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_RailController", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("MBRopeAnchor", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("MBRopeLadder", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_DockAttachpoint", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_CustomWaterMask", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_Cannon_Control_Center", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_Cannonball_Solid", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(global::ValheimVehicles.SharedScripts.PrefabNames.ShipAnchorWood, out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_hull_floor_2x2_wood", out _), Is.True);
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName("ValheimVehicles_hull_rib_wood_inverse", out _), Is.True);
  }

  [Test]
  public void PreservationStub_HasTriggerCollider_AndAttachesToParentVehicle()
  {
    using var harness = new UnityTestHarness();
    harness.RegisterProperty<Collider, bool>(nameof(Collider.isTrigger), false);
    harness.RegisterProperty<BoxCollider, Vector3>(nameof(BoxCollider.size), Vector3.one);
    var entry = new LegacyPrefabEntry("VV_TestStub", "VV_TestStub", "zolantris.Cannons", "zolantris-Cannons");
    var stubGo = LegacyPrefabRuntimeCoordinator.CreatePreservationStubPrefab(entry);
    Assert.That(stubGo.activeSelf, Is.True, "Stub prefab must keep activeSelf=true so ZNetScene clones run ZNetView.Awake().");
    Assert.That(stubGo.activeInHierarchy, Is.False, "Stub prefab must stay inactive in hierarchy via its container.");
    Assert.That(stubGo.transform.parent, Is.Not.Null);
    var containerGo = stubGo.transform.parent!.gameObject;
    Assert.That(containerGo.activeSelf, Is.False);
    Assert.That(harness.Registry.DontDestroyOnLoadObjects, Does.Contain(containerGo));

    var stubGo2 = LegacyPrefabRuntimeCoordinator.CreatePreservationStubPrefab(
      new LegacyPrefabEntry("VV_TestStub2", "VV_TestStub2", "zolantris.Cannons", "zolantris-Cannons"));
    Assert.That(stubGo2.transform.parent, Is.SameAs(containerGo.transform));

    LegacyPrefabRuntimeCoordinator.Reset();
    var stubGo3 = LegacyPrefabRuntimeCoordinator.CreatePreservationStubPrefab(
      new LegacyPrefabEntry("VV_TestStub3", "VV_TestStub3", "zolantris.Cannons", "zolantris-Cannons"));
    Assert.That(stubGo3.transform.parent, Is.Not.SameAs(containerGo.transform));

    var collider = stubGo.GetComponent<BoxCollider>();
    Assert.That(collider, Is.Not.Null);
    Assert.That(collider.isTrigger, Is.True);

    var stub = stubGo.GetComponent<LegacyMovedPrefabStubComponent>();
    Assert.That(stub.TryAttachToParentVehicle(), Is.False); // invalid ZNetView

    var parentGo = new GameObject("ParentVehicle");
    LegacyMovedPrefabStubComponent.ParentVehicleTransformResolver = id => id == 42 ? parentGo.transform : null;

    var nview = stubGo.GetComponent<ZNetView>();
    var zdo = CreateZdo(entry.LegacyPrefabHash, new ZDOID(2, 5));
    var zdoField = typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    zdoField.SetValue(nview, zdo);
    var zdoDictField = typeof(ZDO).GetField("m_ints", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (zdoDictField != null)
    {
      zdoDictField.SetValue(zdo, new Dictionary<int, int>
      {
        [global::ValheimVehicles.Shared.Constants.VehicleZdoVars.MBParentId] = 42
      });
    }
    else
    {
      // Fallback: exercise no-parent guard cleanly
      Assert.That(stub.TryAttachToParentVehicle(), Is.False);
      return;
    }

    var attached = stub.TryAttachToParentVehicle();
    Assert.That(attached, Is.True);
    Assert.That(stubGo.transform.parent, Is.SameAs(parentGo.transform));
  }

  private static ZDO CreateZdo(int prefabHash, ZDOID uid)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPrefabField.SetValue(zdo, prefabHash);
    return zdo;
  }
}
