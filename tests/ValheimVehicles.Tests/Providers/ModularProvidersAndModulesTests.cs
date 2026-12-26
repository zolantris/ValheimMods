using System.Collections.Generic;
using Cannons.Integrations;
using NSubstitute;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Providers;
using VehicleLand.Integrations;
using VehicleLand.Providers;
using VehicleRails.Integrations;
using VehicleRails.Providers;
using VehicleTools.Integrations;
using VehicleUnderwater.Integrations;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Providers;

[TestFixture]
[NonParallelizable]
public class ModularProvidersAndModulesTests
{
  [SetUp]
  public void SetUp()
  {
    LocalizationHelper.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    LocalizationHelper.Reset();
  }

  [Test]
  public void MovementProviders_DispatchToHostCallbacks()
  {
    var host = Substitute.For<IVehicleMovementHost>();
    var ctx = new VehicleMovementContext(null, null, "test", 0.02f, true, host);

    var rail = new RailMovementProvider();
    Assert.That(rail.MovementModeId, Is.EqualTo(RailMovementProvider.ModeId));
    Assert.That(rail.CanMove(in ctx), Is.True);
    rail.CanMovePredicate = _ => false;
    Assert.That(rail.CanMove(in ctx), Is.False);
    var railCallbacks = 0;
    rail.OnFixedUpdatePhysics = _ => railCallbacks++;
    rail.OnUpdateControls = _ => railCallbacks++;
    rail.OnUpdateHud = _ => railCallbacks++;
    rail.OnVariantChangedCallback = _ => railCallbacks++;
    rail.FixedUpdatePhysics(in ctx);
    rail.UpdateControls(in ctx);
    rail.UpdateHud(in ctx);
    rail.OnVariantChanged(in ctx);
    Assert.That(railCallbacks, Is.EqualTo(4));
    Assert.That(rail.FixedUpdateCount, Is.EqualTo(1));
    Assert.That(rail.ControlUpdateCount, Is.EqualTo(1));
    Assert.That(rail.HudUpdateCount, Is.EqualTo(1));
    Assert.That(rail.VariantChangeCount, Is.EqualTo(1));
    host.Received(1).LockKinematicForRail();

    var land = new LandMovementProvider();
    land.FixedUpdatePhysics(in ctx);
    land.UpdateControls(in ctx);
    land.UpdateHud(in ctx);
    host.Received(1).ExecuteLandFixedUpdate();
    host.Received(1).ExecuteLandControlsUpdate();
    host.Received(1).ExecuteLandPowerHudUpdate();

    var sub = new SubmarineBallastProvider();
    Assert.That(sub.MovementModeId, Is.EqualTo(SubmarineBallastProvider.ModeId));
    Assert.That(sub.IsWaterZoneServiceActive, Is.False);
    Assert.That(sub.CanMove(in ctx), Is.True);
    sub.CanMovePredicate = _ => false;
    Assert.That(sub.CanMove(in ctx), Is.False);
    var subCallbacks = 0;
    sub.OnFixedUpdatePhysics = _ => subCallbacks++;
    sub.OnUpdateControls = _ => subCallbacks++;
    sub.OnUpdateHud = _ => subCallbacks++;
    sub.OnVariantChangedCallback = _ => subCallbacks++;
    sub.FixedUpdatePhysics(in ctx);
    sub.UpdateControls(in ctx);
    sub.UpdateHud(in ctx);
    sub.OnVariantChanged(in ctx);
    Assert.That(subCallbacks, Is.EqualTo(4));
    host.Received(1).ExecuteSubmarineBallastFixedUpdate();
    host.Received(1).ExecuteBallastControlsUpdate();

    var raft = new RaftMovementProvider();
    raft.FixedUpdatePhysics(in ctx);
    raft.UpdateControls(in ctx);
    host.Received(1).ExecuteWaterAndFloatationFixedUpdate();
    host.Received(1).ExecuteWaterControlsUpdate();
  }

  [Test]
  public void PieceModuleHost_CoversInitializeNotifyPieceAddedRemovedAndNullGuards()
  {
    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    var prevModules = VehiclePieceModuleRegistry.GetRegisteredModuleIds();
    VehiclePieceModuleRegistry.Register("test-host-mod", () => new LandPieceModule());
    try
    {
      var host = new VehiclePieceModuleHost();
      host.InitializeFromRegistry();
      Assert.That(host.Modules, Has.Count.GreaterThanOrEqualTo(1));

      var tools = new ToolsPieceModule();
      host.AddModule(null!);
      host.AddModule(tools);

      host.NotifyPieceAdded(null);
      host.NotifyPieceRemoved(null);

      var noPieceGo = new GameObject("NoPiece");
      var noPieceNv = (ZNetView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
      harness.Registry.RegisterComponent(noPieceGo, noPieceNv);
      host.NotifyPieceAdded(noPieceNv);
      host.NotifyPieceRemoved(noPieceNv);

      var ladderGo = new GameObject("MBRopeLadder");
      var ladderNv = (ZNetView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
      harness.Registry.RegisterComponent(ladderGo, ladderNv);
      var ladderPiece = (Piece)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Piece));
      harness.Registry.RegisterComponent(ladderGo, ladderPiece);
      ladderPiece.name = "MBRopeLadder";
      host.NotifyPieceAdded(ladderNv);
      Assert.That(tools.Ladders, Has.Count.EqualTo(1));

      host.NotifyPieceRemoved(ladderNv);
      Assert.That(tools.Ladders, Is.Empty);
    }
    finally
    {
      VehiclePieceModuleRegistry.Unregister("test-host-mod");
    }
  }

  [Test]
  public void PieceModuleHost_AndSatelliteModules_TrackAndQueryCorrectly()
  {
    using var harness = new UnityTestHarness();
    var host = new VehiclePieceModuleHost();
    var land = new LandPieceModule();
    var rails = new RailPieceModule();
    var tools = new ToolsPieceModule();
    var underwater = new UnderwaterPieceModule();

    host.AddModule(land);
    host.AddModule(rails);
    host.AddModule(tools);
    host.AddModule(underwater);

    Assert.That(host.TryGetModule("", out _), Is.False);
    Assert.That(host.TryGetModule("missing", out _), Is.False);
    Assert.That(host.TryGetModule(LandPieceModule.Id, out var resolvedLand), Is.True);
    Assert.That(resolvedLand, Is.SameAs(land));
    Assert.That(host.GetModule<RailPieceModule>(), Is.SameAs(rails));
    Assert.That(host.GetModule<RaftPieceModule>(), Is.Null);

    Bounds landBounds = default;
    Bounds railBounds = default;
    land.OnBoundsRecalculated = b => landBounds = b;
    rails.OnBoundsRecalculated = b => railBounds = b;
    var expectedBounds = new Bounds(Vector3.one, Vector3.one * 4f);
    host.NotifyBoundsRecalculated(expectedBounds);
    Assert.That(landBounds, Is.EqualTo(expectedBounds));
    Assert.That(railBounds, Is.EqualTo(expectedBounds));

    // ToolsPieceModule
    var ladderGo = new GameObject("MBRopeLadder");
    var ladder = ladderGo.AddComponent<Piece>();
    ladder.name = "MBRopeLadder";
    var dock1Go = new GameObject("ValheimVehicles_DockAttachpoint_1");
    var dock1 = dock1Go.AddComponent<Piece>();
    dock1.name = "ValheimVehicles_DockAttachpoint_1";
    var dock2Go = new GameObject("ValheimVehicles_DockAttachpoint_2");
    var dock2 = dock2Go.AddComponent<Piece>();
    dock2.name = "ValheimVehicles_DockAttachpoint_2";

    Assert.That(ToolsPieceModule.IsLadder(ladderGo), Is.True);
    Assert.That(ToolsPieceModule.IsLadder(dock1Go), Is.False);
    Assert.That(ToolsPieceModule.IsLadder(null), Is.False);

    tools.OnPieceAdded(ladder, null);
    tools.OnPieceAdded(dock1, null);
    tools.OnPieceAdded(dock2, null);
    Assert.That(tools.Ladders, Has.Count.EqualTo(1));
    Assert.That(tools.DockAnchors, Has.Count.EqualTo(2));
    Assert.That(tools.PrimaryDockAnchor, Is.SameAs(dock1));

    tools.OnPieceRemoved(dock1, null);
    Assert.That(tools.PrimaryDockAnchor, Is.SameAs(dock2));

    // UnderwaterPieceModule
    var maskNearGo = new GameObject("ValheimVehicles_CustomWaterMask");
    maskNearGo.transform.position = new Vector3(1f, 0f, 0f);
    var maskNear = maskNearGo.AddComponent<Piece>();
    maskNear.name = "ValheimVehicles_CustomWaterMask";
    var maskFarGo = new GameObject("ValheimVehicles_CustomWaterMaskCube2x2");
    maskFarGo.transform.position = new Vector3(100f, 0f, 0f);
    var maskFar = maskFarGo.AddComponent<Piece>();
    maskFar.name = "ValheimVehicles_CustomWaterMaskCube2x2";

    Assert.That(UnderwaterPieceModule.IsWaterMaskPrefab("ValheimVehicles_CustomWaterMask"), Is.True);
    Assert.That(UnderwaterPieceModule.IsWaterMaskPrefab("porthole"), Is.False);
    underwater.OnPieceAdded(maskNear, null);
    underwater.OnPieceAdded(maskFar, null);
    Assert.That(underwater.WaterMasks, Has.Count.EqualTo(2));

    var found = new List<Piece>();
    Assert.That(underwater.CollectWaterMasksInArea(Vector3.zero, 5f, found), Is.EqualTo(1));
    Assert.That(found[0], Is.SameAs(maskNear));
    Assert.That(underwater.CollectWaterMasksInArea(Vector3.zero, -1f, found), Is.EqualTo(0));

    underwater.OnPieceRemoved(maskNear, null);
    Assert.That(underwater.WaterMasks, Has.Count.EqualTo(1));

    // Lifecycle cleanup
    land.OnPieceAdded(ladder, null);
    land.OnPieceRemoved(ladder, null);
    rails.OnPieceAdded(ladder, null);
    rails.OnPieceRemoved(ladder, null);
    host.NotifyVehicleDestroyed();
    Assert.That(land.WasDestroyed, Is.True);
    Assert.That(rails.WasDestroyed, Is.True);
    Assert.That(tools.WasDestroyed, Is.True);
    Assert.That(underwater.WasDestroyed, Is.True);
    Assert.That(tools.PrimaryDockAnchor, Is.Null);
    Assert.That(underwater.WaterMasks, Is.Empty);
  }

  [Test]
  public void SatelliteTranslations_InitializeAndUpdateViaLocalizationHelper()
  {
    LandTranslations.Initialize("src/VehicleLand/Assets/Translations");
    CannonTranslations.Initialize("src/Cannons/Assets/Translations");
    RailTranslations.Initialize("src/VehicleRails/Assets/Translations");
    ToolsTranslations.Initialize("src/VehicleTools/Assets/Translations");
    UnderwaterTranslations.Initialize("src/VehicleUnderwater/Assets/Translations");

    Assert.Multiple(() =>
    {
      Assert.That(LandTranslations.LandVehicleSection, Is.Not.Empty);
      Assert.That(CannonTranslations.CannonControlTitle, Is.Not.Empty);
      Assert.That(RailTranslations.RailMapTitle, Is.Not.Empty);
      Assert.That(ToolsTranslations.HarnessName, Is.Not.Empty);
      Assert.That(UnderwaterTranslations.WaterZoneTitle, Is.Not.Empty);
      Assert.That(LocalizationHelper.GetModuleTranslationSources(), Has.Count.EqualTo(5));
    });
  }

  [Test]
  public void PieceModuleHost_CachesRaftAndToolsModules_AndHandlesExtendedNotifications()
  {
    using var harness = new UnityTestHarness();
    var host = new VehiclePieceModuleHost();
    var raft = new RaftPieceModule();
    var tools = new ToolsPieceModule();

    host.AddModule(raft);
    host.AddModule(tools);

    Assert.That(host.RaftModule, Is.SameAs(raft));
    Assert.That(host.ToolsModule, Is.SameAs(tools));

    // Null / empty guards must not throw
    Assert.DoesNotThrow(() => host.NotifyPieceComponentsAdded(null!, null!, null!));
    Assert.DoesNotThrow(() => host.NotifyPieceComponentsRemoved(null!, null!, null!));
    Assert.DoesNotThrow(() => host.NotifyPieceNetViewAdded(null!));
    Assert.DoesNotThrow(() => host.NotifyPieceNetViewRemoved(null!));

    var ramGo = new GameObject("ValheimVehicles_ram_blade_wood");
    var ramNv = (ZNetView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    harness.Registry.RegisterComponent(ramGo, ramNv);
    host.NotifyPieceNetViewAdded(ramNv);
    Assert.That(raft.RamPieces, Has.Count.EqualTo(1));
    host.NotifyPieceNetViewRemoved(ramNv);
    Assert.That(raft.RamPieces, Is.Empty);

    var hullGo = new GameObject("ValheimVehicles_hull_floor_2x2_wood");
    var hullNv = (ZNetView)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    harness.Registry.RegisterComponent(hullGo, hullNv);
    raft.HullPieces.Add(hullNv);
    host.NotifyPieceNetViewRemoved(hullNv);
    Assert.That(raft.HullPieces, Is.Empty);

    host.NotifyVehicleDestroyed();
    Assert.That(host.RaftModule, Is.Null);
    Assert.That(host.ToolsModule, Is.Null);
    Assert.That(raft.RamPieces, Is.Empty);
    Assert.That(raft.SailPieces, Is.Empty);
    Assert.That(raft.MastPieces, Is.Empty);
    Assert.That(raft.RudderPieces, Is.Empty);
    Assert.That(raft.BoardingRampComponents, Is.Empty);
    Assert.That(raft.AnchorMechanismComponents, Is.Empty);
    Assert.That(raft.AnchorPieces, Is.Empty);
    Assert.That(tools.DockAnchor, Is.Null);
    Assert.That(tools.LadderComponents, Is.Empty);
  }

  [Test]
  public void MovementProviders_WithRealController_LockKinematicForRailAndHandleLandCanMove()
  {
    using var harness = new UnityTestHarness();
    harness.UseModule(new global::ValheimVehicles.Tests.RailSystem.RigidbodyHarnessModule());
    var go = new GameObject("ProviderTestVehicle");
    var body = (Rigidbody)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    harness.Registry.RegisterComponent(go, body);
    body.isKinematic = false;

    var ctrl = (global::ValheimVehicles.Controllers.VehicleMovementController)
      System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::ValheimVehicles.Controllers.VehicleMovementController));
    harness.Registry.RegisterComponent(go, ctrl);
    ctrl.m_body = body;

    var rail = new RailMovementProvider();
    var railCtx = new VehicleMovementContext(ctrl, null, RailMovementProvider.ModeId, 0.02f, true);
    rail.OnVariantChanged(in railCtx);
    Assert.That(body.isKinematic, Is.True);

    body.isKinematic = false;
    rail.FixedUpdatePhysics(in railCtx);
    Assert.That(body.isKinematic, Is.True);

    var land = new LandMovementProvider();
    var landCtx = new VehicleMovementContext(ctrl, null, LandMovementProvider.ModeId, 0.02f, true);
    var prevPower = global::Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
    var prevCfgProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider;
    try
    {
      var mockPower = Substitute.For<global::Zolantris.ModUtils.Power.IPowerService>();
      mockPower.IsPowerSystemActive.Returns(true);
      global::Zolantris.ModUtils.Power.PowerServiceRegistry.Register(mockPower);
      Assert.That(land.CanMove(in landCtx), Is.True);
      land.CanMovePredicate = _ => false;
      Assert.That(land.CanMove(in landCtx), Is.False);
      land.CanMovePredicate = null;

      var mgr = (global::ValheimVehicles.Components.VehicleManager)
        System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::ValheimVehicles.Components.VehicleManager));
      harness.Registry.RegisterComponent(go, mgr);
      typeof(global::ValheimVehicles.Components.VehicleManager)
        .GetField("m_isLandVehicle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
        ?.SetValue(mgr, true);
      var mgrCtx = new VehicleMovementContext(ctrl, mgr, LandMovementProvider.ModeId, 0.02f, true);
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = () => new global::ValheimVehicles.SharedScripts.LandVehiclePowerConfig { RequirePower = false };
      Assert.That(land.CanMove(in mgrCtx), Is.True);
    }
    finally
    {
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = prevCfgProvider;
      global::Zolantris.ModUtils.Power.PowerServiceRegistry.Register(prevPower);
    }
  }
}
