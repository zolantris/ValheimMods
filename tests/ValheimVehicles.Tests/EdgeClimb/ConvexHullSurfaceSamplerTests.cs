using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
[NonParallelizable]
public class ConvexHullSurfaceSamplerTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo CachedHullBoundsField =
    typeof(ConvexHullAPI).GetField("_cachedConvexHullBounds", AnyMember)!;
  private static readonly FieldInfo PersistentZdoIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", AnyMember)!;
  private static readonly PropertyInfo IsDestroyingProp =
    typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsDestroying), AnyMember)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance")!;
  private static readonly FieldInfo GameInstanceField =
    AccessTools.Field(typeof(Game), "<instance>k__BackingField") ?? AccessTools.Field(typeof(Game), "m_instance")!;

  private UnityTestHarness _unity = null!;
  private EdgeClimbPhysicsAndAnimHarnessModule _phys = null!;
  private RigidbodyHarnessModule _rb = null!;
  private object? _prevZNetScene;
  private object? _prevGame;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _phys = new EdgeClimbPhysicsAndAnimHarnessModule();
    _rb = new RigidbodyHarnessModule();
    _unity.UseModule(_phys);
    _unity.UseModule(_rb);

    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevGame = GameInstanceField.GetValue(null);
    ZNetSceneInstanceField.SetValue(null, FormatterServices.GetUninitializedObject(typeof(ZNetScene)));
    GameInstanceField.SetValue(null, FormatterServices.GetUninitializedObject(typeof(Game)));

    VehicleManager.VehicleInstances.Clear();
    FabricationServiceRegistry.Reset();
    EdgeClimbTestConfigHelper.EnsureBoundAndReset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleManager.VehicleInstances.Clear();
    FabricationServiceRegistry.Reset();
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    GameInstanceField.SetValue(null, _prevGame);
    EdgeClimbTestConfigHelper.EnsureBoundAndReset();
    _unity.Dispose();
  }

  private (VehicleManager Vehicle, Transform HullParent, ConvexHullComponent HullComp, Rigidbody Body) CreateVehicleWithHull(
    int persistentId,
    Vector3 worldPos,
    params Bounds[] hullBoxes)
  {
    var rootGo = new GameObject($"Vehicle_{persistentId}");
    rootGo.transform.position = worldPos;

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    PersistentZdoIdField.SetValue(manager, persistentId);

    var movementGo = new GameObject($"Movement_{persistentId}");
    movementGo.transform.SetParent(rootGo.transform, false);
    var body = movementGo.AddComponent<Rigidbody>();
    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(movementGo, movement);
    movement.m_body = body;
    manager.MovementController = movement;

    var piecesGo = new GameObject($"Pieces_{persistentId}");
    piecesGo.transform.SetParent(rootGo.transform, false);
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    manager.PiecesController = pieces;

    var hullComp = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(piecesGo, hullComp);
    hullComp.parentTransform = movementGo.transform;
    hullComp.convexHullMeshColliders = new List<MeshCollider>();
    hullComp.MovementController = movement;
    pieces.convexHullComponent = hullComp;

    var combined = hullBoxes.Length > 0 ? hullBoxes[0] : new Bounds(Vector3.zero, Vector3.one * 4f);
    for (var i = 0; i < hullBoxes.Length; i++)
    {
      var boxGo = new GameObject($"HullCluster_{i}");
      boxGo.transform.SetParent(movementGo.transform, false);
      boxGo.layer = LayerHelpers.CustomRaftLayer;
      var mc = boxGo.AddComponent<MeshCollider>();
      _phys.ConfigureMeshCollider(mc, hullBoxes[i], enabled: true, withMesh: true);
      hullComp.convexHullMeshColliders.Add(mc);
      combined.Encapsulate(hullBoxes[i]);
    }

    CachedHullBoundsField.SetValue(hullComp, combined);
    VehicleManager.VehicleInstances[persistentId] = manager;
    return (manager, movementGo.transform, hullComp, body);
  }

  [Test]
  public void EdgeClimbConfig_OnBindConfigAndCreateSnapshot_BindsAllEntriesAndReadsValues()
  {
    EdgeClimbTestConfigHelper.EnsureBoundAndReset();

    var defaultSnap = EdgeClimbConfig.CreateSnapshot();
    Assert.That(defaultSnap.Enabled, Is.True);
    Assert.That(defaultSnap.DetectDistance, Is.EqualTo(2.5f).Within(1e-4f));
    Assert.That(defaultSnap.VerticalSpeed, Is.EqualTo(2.2f).Within(1e-4f));
    Assert.That(defaultSnap.HorizontalSpeed, Is.EqualTo(2.0f).Within(1e-4f));
    Assert.That(defaultSnap.RunSpeedMultiplier, Is.EqualTo(1.5f).Within(1e-4f));
    Assert.That(defaultSnap.CancelOnDamage, Is.True);
    Assert.That(defaultSnap.MaxRelativeGrabSpeed, Is.EqualTo(12.0f).Within(1e-4f));
    Assert.That(defaultSnap.UseCameraAlignedTraversal, Is.True);
    Assert.That(defaultSnap.ShowHints, Is.True);
    Assert.That(defaultSnap.EnablePieceSurfaceClimbMode, Is.True);
    Assert.That(defaultSnap.JumpForwardHorizontalSpeed, Is.EqualTo(3.2f).Within(1e-4f));
    Assert.That(defaultSnap.JumpForwardVerticalSpeed, Is.EqualTo(5.5f).Within(1e-4f));

    EdgeClimbConfig.EnableVehicleEdgeClimb.Value = false;
    EdgeClimbConfig.EdgeGrabDetectDistance.Value = 4.0f;
    EdgeClimbConfig.ClimbVerticalSpeed.Value = 3.5f;
    EdgeClimbConfig.ClimbHorizontalSpeed.Value = 3.0f;
    EdgeClimbConfig.ClimbRunSpeedMultiplier.Value = 2.0f;
    EdgeClimbConfig.CancelClimbOnDamage.Value = false;
    EdgeClimbConfig.MaxRelativeGrabSpeed.Value = 0f;
    EdgeClimbConfig.UseCameraAlignedTraversal.Value = false;
    EdgeClimbConfig.ShowEdgeClimbHints.Value = false;
    EdgeClimbConfig.EnablePieceSurfaceClimbMode.Value = false;
    EdgeClimbConfig.JumpForwardHorizontalSpeed.Value = 4.5f;
    EdgeClimbConfig.JumpForwardVerticalSpeed.Value = 6.5f;

    var updated = EdgeClimbConfig.CreateSnapshot();
    Assert.That(updated.Enabled, Is.False);
    Assert.That(updated.DetectDistance, Is.EqualTo(4.0f).Within(1e-4f));
    Assert.That(updated.VerticalSpeed, Is.EqualTo(3.5f).Within(1e-4f));
    Assert.That(updated.HorizontalSpeed, Is.EqualTo(3.0f).Within(1e-4f));
    Assert.That(updated.RunSpeedMultiplier, Is.EqualTo(2.0f).Within(1e-4f));
    Assert.That(updated.CancelOnDamage, Is.False);
    Assert.That(updated.MaxRelativeGrabSpeed, Is.EqualTo(0f).Within(1e-4f));
    Assert.That(updated.UseCameraAlignedTraversal, Is.False);
    Assert.That(updated.ShowHints, Is.False);
    Assert.That(updated.EnablePieceSurfaceClimbMode, Is.False);
    Assert.That(updated.JumpForwardHorizontalSpeed, Is.EqualTo(4.5f).Within(1e-4f));
    Assert.That(updated.JumpForwardVerticalSpeed, Is.EqualTo(6.5f).Within(1e-4f));
  }

  [Test]
  public void CollectHullColliders_FiltersDisabledNullNoMeshAndIncludesLandTreads()
  {
    var (vehicle, parent, hullComp, _) = CreateVehicleWithHull(
      101,
      Vector3.zero,
      new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));

    // Add disabled collider and no-mesh collider -> should be skipped
    var disabledGo = new GameObject("DisabledHull");
    disabledGo.transform.SetParent(parent, false);
    var disabledCol = disabledGo.AddComponent<MeshCollider>();
    _phys.ConfigureMeshCollider(disabledCol, new Bounds(Vector3.zero, Vector3.one), enabled: false, withMesh: true);
    hullComp.convexHullMeshColliders.Add(disabledCol);

    var noMeshGo = new GameObject("NoMeshHull");
    noMeshGo.transform.SetParent(parent, false);
    var noMeshCol = noMeshGo.AddComponent<MeshCollider>();
    _phys.ConfigureMeshCollider(noMeshCol, new Bounds(Vector3.zero, Vector3.one), enabled: true, withMesh: false);
    hullComp.convexHullMeshColliders.Add(noMeshCol);
    hullComp.convexHullMeshColliders.Add(null!);

    // Add land vehicle tread collider (plus duplicate of first hull collider)
    var treadGo = new GameObject("TreadHull");
    treadGo.transform.SetParent(parent, false);
    var treadCol = treadGo.AddComponent<MeshCollider>();
    _phys.ConfigureMeshCollider(treadCol, new Bounds(new Vector3(3f, 0f, 0f), new Vector3(1f, 2f, 6f)), enabled: true, withMesh: true);

    var landCtrl = Substitute.For<ILandVehicleController>();
    landCtrl.When(x => x.CollectTreadConvexHullColliders(Arg.Any<List<MeshCollider>>()))
      .Do(ci =>
      {
        var list = ci.Arg<List<MeshCollider>>();
        list.Add(hullComp.convexHullMeshColliders[0]); // duplicate
        list.Add(treadCol);
      });
    vehicle.LandMovementController = landCtrl;

    var sampler = new ConvexHullSurfaceSampler();
    var collected = new List<MeshCollider>();
    var count = sampler.CollectHullColliders(vehicle, collected);

    Assert.That(count, Is.EqualTo(2));
    Assert.That(collected, Contains.Item(hullComp.convexHullMeshColliders[0]));
    Assert.That(collected, Contains.Item(treadCol));
  }

  [Test]
  public void SampleNearestSurface_PicksClosestClusterAndResolvesOutwardNormalOutsideAndInside()
  {
    var (vehicle, _, _, _) = CreateVehicleWithHull(
      102,
      new Vector3(10f, 0f, 0f),
      new Bounds(new Vector3(0f, 0f, -4f), new Vector3(4f, 4f, 4f)),
      new Bounds(new Vector3(0f, 0f, 4f), new Vector3(4f, 4f, 4f)));

    var sampler = new ConvexHullSurfaceSampler();

    // Outside second hull cluster (+Z face at z=6, world x=10)
    var okOutside = sampler.SampleNearestSurface(vehicle, new Vector3(10f, 0f, 7.5f), out var outsideSample);
    Assert.That(okOutside, Is.True);
    Assert.That(outsideSample.ColliderIndex, Is.EqualTo(1));
    Assert.That(outsideSample.Distance, Is.EqualTo(1.5f).Within(1e-3f));
    Assert.That(outsideSample.LocalPoint.z, Is.EqualTo(6f).Within(1e-3f));
    Assert.That(outsideSample.LocalNormal.z, Is.EqualTo(1f).Within(1e-3f));

    // Slightly inside / touching the +X face of cluster 1 (local x=2, z=4 -> world x=12, z=4)
    var okInside = sampler.SampleNearestSurface(vehicle, new Vector3(12f, 0f, 4f), out var insideSample, Vector3.right);
    Assert.That(okInside, Is.True);
    Assert.That(insideSample.Distance, Is.EqualTo(0f).Within(1e-3f));
    Assert.That(insideSample.LocalNormal.x, Is.EqualTo(1f).Within(1e-3f));

    // NaN query -> false
    Assert.That(sampler.SampleNearestSurface(vehicle, new Vector3(float.NaN, 0f, 0f), out _), Is.False);
  }

  [Test]
  public void TryFindNearestVehicleSurface_RespectsEligibilityFabricationBoundsAndRelativeSpeed()
  {
    var (vClose, _, _, bodyClose) = CreateVehicleWithHull(201, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    var (vFar, _, _, _) = CreateVehicleWithHull(202, new Vector3(50f, 0f, 0f), new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));

    var sampler = new ConvexHullSurfaceSampler();
    Assert.That(
      sampler.TryFindNearestVehicleSurface(new Vector3(0f, 0f, 5.5f), Vector3.zero, 2.5f, 12f, out var found, out var sample),
      Is.True);
    Assert.That(found, Is.SameAs(vClose));
    Assert.That(sample.Distance, Is.EqualTo(1.5f).Within(1e-3f));

    // Exceed relative speed cap -> rejected
    bodyClose.linearVelocity = new Vector3(20f, 0f, 0f);
    Assert.That(
      sampler.TryFindNearestVehicleSurface(new Vector3(0f, 0f, 5.5f), Vector3.zero, 2.5f, 12f, out _, out _),
      Is.False);

    // Unlimited speed cap (<= 0) -> accepted
    Assert.That(
      sampler.TryFindNearestVehicleSurface(new Vector3(0f, 0f, 5.5f), Vector3.zero, 2.5f, 0f, out found, out _),
      Is.True);
    Assert.That(found, Is.SameAs(vClose));

    // Fabricating vehicle -> ineligible
    var fab = Substitute.For<IFabricationService>();
    fab.IsVehicleFabricating(201).Returns(true);
    FabricationServiceRegistry.Register(fab);
    Assert.That(ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vClose), Is.False);
    Assert.That(ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vFar), Is.True);

    // Destroying vehicle -> ineligible
    FabricationServiceRegistry.Reset();
    IsDestroyingProp.SetValue(vClose, true);
    Assert.That(ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vClose), Is.False);
  }

  [Test]
  public void TryRaycastVehicleHull_AndSafeDeckLanding_RespectPrimaryFallbackAndClearance()
  {
    var (vehicle, _, _, _) = CreateVehicleWithHull(301, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    var sampler = new ConvexHullSurfaceSampler();

    // Direct raycast into +Z face (z = 4)
    Assert.That(
      sampler.TryRaycastVehicleHull(new Vector3(0f, 0f, 6f), Vector3.back, 5f, out var hitVeh, out var hitSample),
      Is.True);
    Assert.That(hitVeh, Is.SameAs(vehicle));
    Assert.That(hitSample.LocalPoint.z, Is.EqualTo(4f).Within(1e-3f));
    Assert.That(hitSample.LocalNormal.z, Is.EqualTo(1f).Within(1e-3f));

    // Ray missing hull -> false
    Assert.That(sampler.TryRaycastVehicleHull(new Vector3(0f, 0f, 6f), Vector3.forward, 5f, out _, out _), Is.False);

    // Deck landing probe: primary offset (0.85 inward -> z = 3.15) blocked headroom, fallback offset (0.45 inward -> z = 3.55) clear!
    var deckGo = new GameObject("DeckFloor") { layer = LayerHelpers.PieceLayer };
    var deckCol = deckGo.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, dir, results, maxDist, mask, qti) =>
    {
      results[0] = _phys.CreateRaycastHit(deckCol, new Vector3(origin.x, 2.0f, origin.z), Vector3.up, 1.0f);
      return 1;
    };
    _phys.CheckCapsuleOverride = (p0, p1, radius, mask, qti) =>
    {
      // Block at primary offset z < 3.3, allow at fallback rim offset z >= 3.3
      return p0.z < 3.3f;
    };

    Assert.That(
      sampler.TryFindSafeDeckLanding(vehicle, new Vector3(0f, 2f, 4f), Vector3.back, 0.85f, 0.45f, 1.4f, null, out var deckLocal),
      Is.True);
    Assert.That(deckLocal.z, Is.EqualTo(3.55f).Within(1e-3f));
    Assert.That(deckLocal.y, Is.EqualTo(2.0f).Within(1e-3f));

    // Both offsets blocked -> returns false
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => true;
    Assert.That(
      sampler.TryFindSafeDeckLanding(vehicle, new Vector3(0f, 2f, 4f), Vector3.back, 0.85f, 0.45f, 1.4f, null, out _),
      Is.False);

    // No deck hit at all -> returns false
    _phys.CheckCapsuleOverride = null;
    _phys.RaycastNonAllocOverride = (_, _, _, _, _, _) => 0;
    Assert.That(
      sampler.TryFindSafeDeckLanding(vehicle, new Vector3(0f, 2f, 4f), Vector3.back, 0.85f, 0.45f, 1.4f, null, out _),
      Is.False);
  }

  [Test]
  public void SamplerEdgeCases_NullGuardsParentFallbackAndInsideNoHint()
  {
    var sampler = new ConvexHullSurfaceSampler();

    Assert.That(ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(null), Is.False);
    Assert.That(ConvexHullSurfaceSampler.GetHullParentTransform(null), Is.Null);
    Assert.That(ConvexHullSurfaceSampler.GetVehicleVelocity(null), Is.EqualTo(Vector3.zero));
    Assert.That(ConvexHullSurfaceSampler.HasCapsuleClearance(new Vector3(float.NaN, 0f, 0f), Vector3.up, 0.35f, 1.75f, 0), Is.False);
    Assert.That(ConvexHullSurfaceSampler.HasCapsuleClearance(Vector3.zero, Vector3.zero, 0.35f, 1.75f, 0), Is.False);
    Assert.That(sampler.TryFindNearestVehicleSurface(new Vector3(float.NaN, 0f, 0f), Vector3.zero, 2.5f, 12f, out _, out _), Is.False);
    Assert.That(sampler.TryRaycastVehicleHull(Vector3.zero, Vector3.zero, 5f, out _, out _), Is.False);
    Assert.That(sampler.TryFindSafeDeckLanding(null, Vector3.zero, Vector3.forward, 0.85f, 0.45f, 1.4f, null, out _), Is.False);

    var (vehicle, _, hullComp, _) = CreateVehicleWithHull(302, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    // parentTransform null -> falls back to hullComp.transform
    hullComp.parentTransform = null!;
    Assert.That(ConvexHullSurfaceSampler.GetHullParentTransform(vehicle), Is.SameAs(hullComp.transform));

    // Inside hull with no fallback hint -> resolves normal from center
    Assert.That(sampler.SampleNearestSurface(vehicle, new Vector3(2f, 0f, 0f), out var insideNoHint), Is.True);
    Assert.That(insideNoHint.LocalNormal.x, Is.EqualTo(1f).Within(1e-3f));

    // Null MovementController -> velocity is Vector3.zero
    vehicle.MovementController = null!;
    Assert.That(ConvexHullSurfaceSampler.GetVehicleVelocity(vehicle), Is.EqualTo(Vector3.zero));

    // Null convexHullComponent -> ineligible, null parent, 0 colliders
    vehicle.PiecesController.convexHullComponent = null!;
    Assert.That(ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(vehicle), Is.False);
    Assert.That(ConvexHullSurfaceSampler.GetHullParentTransform(vehicle), Is.Null);
    var emptyList = new List<MeshCollider>();
    Assert.That(sampler.CollectHullColliders(vehicle, emptyList), Is.EqualTo(0));
    Assert.That(sampler.SampleNearestSurface(vehicle, Vector3.zero, out _), Is.False);

    // Ineligible vehicle in VehicleInstances skipped by TryFindNearestVehicleSurface and TryRaycastVehicleHull
    Assert.That(sampler.TryFindNearestVehicleSurface(Vector3.zero, Vector3.zero, 5f, 12f, out _, out _), Is.False);
    Assert.That(sampler.TryRaycastVehicleHull(new Vector3(0f, 0f, 5f), Vector3.back, 10f, out _, out _), Is.False);

    // Deck landing ignores player collider and CustomRaftLayer collider
    var (vDeck, _, _, _) = CreateVehicleWithHull(303, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    var playerCol = new GameObject("PlayerCol").AddComponent<BoxCollider>();
    var raftCol = new GameObject("RaftHullCol") { layer = LayerHelpers.CustomRaftLayer }.AddComponent<BoxCollider>();
    var realDeckCol = new GameObject("RealDeck") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, dir, results, maxDist, mask, qti) =>
    {
      results[0] = _phys.CreateRaycastHit(playerCol, new Vector3(origin.x, 2.5f, origin.z), Vector3.up, 0.2f);
      results[1] = _phys.CreateRaycastHit(raftCol, new Vector3(origin.x, 2.2f, origin.z), Vector3.up, 0.5f);
      results[2] = _phys.CreateRaycastHit(realDeckCol, new Vector3(origin.x, 2.0f, origin.z), Vector3.up, 1.0f);
      return 3;
    };
    Assert.That(
      sampler.TryFindSafeDeckLanding(vDeck, new Vector3(0f, 2f, 4f), Vector3.back, 0.85f, 0.45f, 1.4f, playerCol, out var resolvedDeck),
      Is.True);
    Assert.That(resolvedDeck.y, Is.EqualTo(2.0f).Within(1e-3f));

    // TryFindSafeDeckLanding with fallback disabled (fallback == primary) and blocked primary returns false
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => true;
    Assert.That(
      sampler.TryFindSafeDeckLanding(vDeck, new Vector3(0f, 2f, 4f), Vector3.back, 0.85f, 0.85f, 1.4f, playerCol, out _),
      Is.False);
    _phys.CheckCapsuleOverride = null;

    // Eligible vehicle with empty hull list skipped in TryFindNearestVehicleSurface
    vDeck.PiecesController.convexHullComponent.convexHullMeshColliders.Clear();
    Assert.That(sampler.TryFindNearestVehicleSurface(Vector3.zero, Vector3.zero, 5f, 12f, out _, out _), Is.False);
  }

  [Test]
  public void SampleNearestPieceSurface_AndPieceEntranceLanding_RespectOwnershipConcaveSafetyAndDoorwayClearance()
  {
    var (vehicle, _, _, _) = CreateVehicleWithHull(304, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    var sampler = new ConvexHullSurfaceSampler();

    var playerCol = new GameObject("PlayerCol").AddComponent<BoxCollider>();
    var unrelatedWorldCol = new GameObject("WorldRock") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(unrelatedWorldCol).LocalBounds = new Bounds(new Vector3(0f, 0f, 4.1f), Vector3.one);

    var hullLayerCol = new GameObject("HullLayerChild") { layer = LayerHelpers.CustomRaftLayer }.AddComponent<BoxCollider>();
    hullLayerCol.transform.SetParent(vehicle.PiecesController.transform, false);

    var disabledPieceCol = new GameObject("DisabledPiece") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    disabledPieceCol.transform.SetParent(vehicle.PiecesController.transform, false);
    _phys.GetOrCreateColliderState(disabledPieceCol).Enabled = false;

    var concavePieceGo = new GameObject("ConcavePiece") { layer = LayerHelpers.PieceLayer };
    concavePieceGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var concaveCol = concavePieceGo.AddComponent<MeshCollider>();
    var concaveState = _phys.ConfigureMeshCollider(concaveCol, new Bounds(new Vector3(0f, 0f, 3.0f), new Vector3(2f, 2f, 0.5f)), enabled: true, withMesh: true);
    concaveState.Convex = false;

    var validPieceGo = new GameObject("WallPiece") { layer = LayerHelpers.PieceLayer };
    validPieceGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var validPieceCol = validPieceGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(validPieceCol).LocalBounds = new Bounds(new Vector3(0f, 0f, 3.8f), new Vector3(2f, 2f, 0.4f));

    _phys.OverlapSphereNonAllocOverride = (pos, radius, results, mask, qti) =>
    {
      results[0] = playerCol;
      results[1] = unrelatedWorldCol;
      results[2] = hullLayerCol;
      results[3] = disabledPieceCol;
      results[4] = concaveCol;
      results[5] = validPieceCol;
      return 6;
    };

    // Picks closest valid vehicle piece (z = 4.0) while ignoring unrelated world rock, player, hull layer, and disabled piece
    Assert.That(
      sampler.SampleNearestPieceSurface(vehicle, new Vector3(0f, 0f, 4.5f), 1.5f, playerCol, out var pieceSample),
      Is.True);
    Assert.That(pieceSample.LocalPoint.z, Is.EqualTo(4.0f).Within(1e-3f));
    Assert.That(pieceSample.LocalNormal.z, Is.EqualTo(1f).Within(1e-3f));

    // Guard invalid inputs & empty overlap
    Assert.That(sampler.SampleNearestPieceSurface(null, Vector3.zero, 1.5f, null, out _), Is.False);
    Assert.That(sampler.SampleNearestPieceSurface(vehicle, Vector3.zero, 0f, null, out _), Is.False);
    _phys.OverlapSphereNonAllocOverride = (_, _, _, _, _) => 0;
    Assert.That(sampler.SampleNearestPieceSurface(vehicle, Vector3.zero, 1.5f, null, out _), Is.False);

    // Piece entrance probe: open doorway + interior floor + clear headroom -> succeeds!
    var interiorFloorCol = new GameObject("InteriorFloor") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, dir, results, maxDist, mask, qti) =>
    {
      results[0] = _phys.CreateRaycastHit(interiorFloorCol, new Vector3(origin.x, 0.5f, origin.z), Vector3.up, 1.0f);
      return 1;
    };
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => false;

    Assert.That(
      sampler.TryFindPieceEntranceLanding(vehicle, new Vector3(0f, 0.5f, 4f), Vector3.forward, 1.25f, 1.2f, playerCol, out var entranceDeck),
      Is.True);
    Assert.That(entranceDeck.z, Is.EqualTo(2.75f).Within(1e-3f));
    Assert.That(entranceDeck.y, Is.EqualTo(0.5f).Within(1e-3f));

    // Doorway blocked by solid wall -> returns false
    _phys.CheckCapsuleOverride = (p0, _, _, _, _) => p0.z > 3.0f;
    Assert.That(
      sampler.TryFindPieceEntranceLanding(vehicle, new Vector3(0f, 0.5f, 4f), Vector3.forward, 1.25f, 1.2f, playerCol, out _),
      Is.False);

    // Interior standing headroom blocked -> returns false
    _phys.CheckCapsuleOverride = (p0, _, _, _, _) => p0.z <= 3.0f;
    Assert.That(
      sampler.TryFindPieceEntranceLanding(vehicle, new Vector3(0f, 0.5f, 4f), Vector3.forward, 1.25f, 1.2f, playerCol, out _),
      Is.False);

    // No interior floor hit -> returns false
    _phys.CheckCapsuleOverride = null;
    _phys.RaycastNonAllocOverride = (_, _, _, _, _, _) => 0;
    Assert.That(
      sampler.TryFindPieceEntranceLanding(vehicle, new Vector3(0f, 0.5f, 4f), Vector3.forward, 1.25f, 1.2f, playerCol, out _),
      Is.False);

    Assert.That(sampler.TryFindPieceEntranceLanding(null, Vector3.zero, Vector3.forward, 1.25f, 1.2f, null, out _), Is.False);
  }

  [Test]
  public void SampleNearestPieceSurface_PrefersClimbableSideFaceOverCloserFlatLip_AndFallsBackToFlatWhenOnlyOption()
  {
    var (vehicle, _, _, _) = CreateVehicleWithHull(305, Vector3.zero, new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f)));
    var sampler = new ConvexHullSurfaceSampler();

    // Flat floor piece directly below query (normal = Vector3.up, closer)
    var flatGo = new GameObject("FlatLip") { layer = 0 }; // Default layer piece collider
    flatGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var flatCol = flatGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(flatCol).LocalBounds = new Bounds(new Vector3(0f, 0.0f, 4.0f), new Vector3(2f, 0.4f, 2f));

    // Vertical wall piece slightly farther (normal = Vector3.forward, climbable)
    var wallGo = new GameObject("UpperWall") { layer = 0 };
    wallGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var wallCol = wallGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(wallCol).LocalBounds = new Bounds(new Vector3(0f, 1.0f, 3.6f), new Vector3(2f, 2f, 0.4f));

    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = flatCol;
      results[1] = wallCol;
      return 2;
    };

    // Query right above flat lip (0, 0.4, 4.2): flat lip is closer (0.2m) with up-normal, wall is 0.4m with +Z normal -> picks wall!
    Assert.That(
      sampler.SampleNearestPieceSurface(vehicle, new Vector3(0f, 0.4f, 4.2f), 2.0f, null, out var preferredSample),
      Is.True);
    Assert.That(preferredSample.LocalNormal.z, Is.GreaterThan(0.8f));

    // When only the flat piece exists -> falls back to returning the flat piece sample
    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = flatCol;
      return 1;
    };
    Assert.That(
      sampler.SampleNearestPieceSurface(vehicle, new Vector3(0f, 0.6f, 4.0f), 2.0f, null, out var flatOnlySample),
      Is.True);
    Assert.That(flatOnlySample.LocalNormal.y, Is.GreaterThan(0.8f));
  }
}
