using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class DockClampMigrationTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", AnyMember);
  private static readonly FieldInfo? HumanoidVisEquipmentField =
    typeof(Humanoid).GetField("m_visEquipment", AnyMember);

  private object? _prevLocalPlayer;

  [SetUp]
  public void SetUp()
  {
    _prevLocalPlayer = PlayerLocalField?.GetValue(null);
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    LegacyPrefabCatalog.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    PlayerLocalField?.SetValue(null, _prevLocalPlayer);
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    LegacyPrefabCatalog.Reset();
  }

  private static void AddWrapPoints(GameObject root, Vector3 origin)
  {
    AddChild(root.transform, DockTieOffRopeCore.WrapPointLeftName, origin + new Vector3(-0.17f, 0.21f, 0f));
    AddChild(root.transform, DockTieOffRopeCore.WrapPointRightName, origin + new Vector3(0.17f, 0.21f, 0f));
    AddChild(root.transform, DockTieOffRopeCore.WrapPointFrontName, origin + new Vector3(0f, 0.21f, 0.146f));
    AddChild(root.transform, DockTieOffRopeCore.WrapPointBackName, origin + new Vector3(0f, 0.21f, -0.146f));
  }

  private static GameObject AddChild(Transform parent, string name, Vector3 localPos)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    go.transform.localPosition = localPos;
    return go;
  }

  private static Player CreatePlayerWithRightHand(UnityTestHarness harness, Vector3 rightHandPos)
  {
    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    harness.Registry.RegisterComponent(playerGo, player);

    var rightHandGo = new GameObject("RightHand");
    rightHandGo.transform.position = rightHandPos;
    var visEquip = (VisEquipment)RuntimeHelpers.GetUninitializedObject(typeof(VisEquipment));
    visEquip.m_rightHand = rightHandGo.transform;
    HumanoidVisEquipmentField?.SetValue(player, visEquip);
    return player;
  }

  private static (VehicleManager Manager, VehiclePiecesController Vpc, VehicleMovementController Vmc, VehicleDockController DockCtrl)
    CreateVehicleRig(UnityTestHarness harness)
  {
    var vehicleGo = new GameObject("VehicleRoot");
    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    var vmc = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    typeof(VehiclePiecesController).GetField("m_dockClamps", AnyMember)!
      .SetValue(vpc, new List<VehicleDockClampComponent>());
    harness.Registry.RegisterComponent(vehicleGo, vm);
    harness.Registry.RegisterComponent(vehicleGo, vpc);
    harness.Registry.RegisterComponent(vehicleGo, vmc);

    var dockCtrl = vehicleGo.AddComponent<VehicleDockController>();
    dockCtrl.Manager = vm;

    vm.PiecesController = vpc;
    vm.MovementController = vmc;
    vpc.Manager = vm;
    vpc.MovementController = vmc;
    vmc.Manager = vm;
    vmc.PiecesController = vpc;

    var body = vehicleGo.AddComponent<Rigidbody>();
    vmc.m_body = body;

    return (vm, vpc, vmc, dockCtrl);
  }

  [Test]
  public void VehicleDockClampComponent_ResolvesAttachPoint_TracksStationRegistryAndMultiClampVehicle()
  {
    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    harness.UseModule(new UnityRenderingHarnessModule());
    harness.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic));

    // 1. Standalone station-side dock clamp with legacy attachpoint child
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
    typeof(VehiclePiecesController).GetField("m_dockClamps", AnyMember)!
      .SetValue(vpc, new List<VehicleDockClampComponent>());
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
    typeof(VehicleDockClampComponent).GetField("_cachedAttachPoint", AnyMember)!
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
  public void VehicleDockClampComponent_UnifiedHaulAndDockControls_EnforceDockedAndAnchoredGuards_AndWrapRope()
  {
    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    harness.UseModule(new UnityRenderingHarnessModule());
    harness.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic));

    var (vm, vpc, vmc, dockCtrl) = CreateVehicleRig(harness);
    var clampGo = new GameObject(PrefabNames.DockAttachpoint);
    clampGo.transform.SetParent(vm.transform, false);
    AddWrapPoints(clampGo, Vector3.zero);
    var lr = clampGo.AddComponent<LineRenderer>();
    var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
    harness.Registry.RegisterComponent(clampGo, wnt);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    clamp.m_haulRope = lr;
    clamp.BindToVehicle(vpc);

    var messages = new List<string>();
    clamp.PlayerMessageHandler = m => messages.Add(m);
    var gamepadActive = false;
    var controllerRunHeld = false;
    clamp.GamepadActiveProvider = () => gamepadActive;
    clamp.RunModifierProvider = () => controllerRunHeld;

    var player = CreatePlayerWithRightHand(harness, new Vector3(0f, 1.2f, 5f));
    PlayerLocalField?.SetValue(null, player);

    // Wrap points resolved: AttachPoint defaults to wrap_point_front, ResolveConnectionPoint selects facing side
    Assert.That(clamp.AttachPoint.name, Is.EqualTo(DockTieOffRopeCore.WrapPointFrontName));
    Assert.That(clamp.TryGetWrapPoints(out var wrap), Is.True);
    Assert.That(clamp.ResolveConnectionPoint(new Vector3(0f, 0f, 5f)), Is.EqualTo(wrap.Front));
    Assert.That(clamp.ResolveConnectionPoint(new Vector3(0f, 0f, -5f)), Is.EqualTo(wrap.Back));
    Assert.That(clamp.AnchorTransform, Is.SameAs(clampGo.transform));
    Assert.That(clamp.UseItem(player, null!), Is.False);

    // Keyboard hover text shows dock & haul prompts when undocked + unanchored
    var kbHover = clamp.GetHoverText();
    Assert.That(kbHover, Does.Contain("Dock"));
    Assert.That(kbHover, Does.Contain("Haul"));

    // Controller hover text shows USE and Run + USE
    gamepadActive = true;
    var padHover = clamp.GetHoverText();
    Assert.That(padHover, Does.Contain("USE"));
    Assert.That(padHover, Does.Contain("Run + USE"));
    gamepadActive = false;

    // Hold returns false
    Assert.That(clamp.Interact(player, hold: true, alt: true), Is.False);

    // Shift + E (alt = true) enters hauling mode
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(clamp.IsHauling, Is.True);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.True);
    Assert.That(vmc.HaulingRopeComponent, Is.SameAs(clamp));
    Assert.That(clamp.GetHoverText(), Does.Contain("Stop"));

    // LateUpdate populates 6-vertex wrapped haul rope exiting through wrap_point_front
    clamp.LateUpdate();
    Assert.That(lr.positionCount, Is.EqualTo(DockTieOffRopeCore.HaulWrapVertexCount));
    Assert.That(lr.GetPosition(0), Is.EqualTo(wrap.Front));
    Assert.That(lr.GetPosition(1), Is.EqualTo(wrap.Left));
    Assert.That(lr.GetPosition(2), Is.EqualTo(wrap.Back));
    Assert.That(lr.GetPosition(3), Is.EqualTo(wrap.Right));
    Assert.That(lr.GetPosition(4), Is.EqualTo(wrap.Front));
    Assert.That(lr.GetPosition(5), Is.EqualTo(new Vector3(0f, 1.2f, 5f)));

    // Hover redirect allows releasing hauling without aiming directly at the cleat:
    // 1. Aiming at any other world object redirects hover to the active hauling clamp (RopeAnchor parity)
    var groundObj = new GameObject("Ground");
    GameObject? hoveredObj = groundObj;
    Assert.That(VehicleDockClampComponent.TryRedirectActiveHaulHover(
      new Vector3(0f, 2f, 5f), Vector3.down, 5f, ref hoveredObj), Is.True);
    Assert.That(hoveredObj, Is.SameAs(clampGo));

    // 2. Aiming directly at the hauling rope with no world object behind it redirects hover to the clamp
    GameObject? emptyHover = null;
    Assert.That(VehicleDockClampComponent.TryRedirectActiveHaulHover(
      new Vector3(2f, 0.7f, 2.5f), new Vector3(-1f, 0f, 0f), 5f, ref emptyHover), Is.True);
    Assert.That(emptyHover, Is.SameAs(clampGo));

    // 3. Aiming away from the rope with no world object hovered leaves hover null
    GameObject? skyHover = null;
    Assert.That(VehicleDockClampComponent.TryRedirectActiveHaulHover(
      new Vector3(2f, 2f, 2.5f), Vector3.up, 5f, ref skyHover), Is.False);
    Assert.That(skyHover, Is.Null);

    // Pressing E while hauling stops hauling cleanly and clears hover redirection
    Assert.That(clamp.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(clamp.IsHauling, Is.False);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);
    GameObject? afterStopHover = groundObj;
    Assert.That(VehicleDockClampComponent.TryRedirectActiveHaulHover(
      new Vector3(0f, 2f, 5f), Vector3.down, 5f, ref afterStopHover), Is.False);
    Assert.That(afterStopHover, Is.SameAs(groundObj));

    // Controller Run + USE starts hauling when alt == false
    controllerRunHeld = true;
    Assert.That(clamp.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(clamp.IsHauling, Is.True);
    controllerRunHeld = false;

    // Dropping anchor mid-haul automatically stops hauling
    vmc.vehicleAnchorState = AnchorState.Anchored;
    Assert.That(vmc.isAnchored, Is.True);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);
    Assert.That(clamp.IsHauling, Is.False);

    // Anchored state blocks starting haul and shows unavailable hint in hover text
    Assert.That(clamp.GetHoverText(), Does.Contain("Anchored"));
    messages.Clear();
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.False);
    Assert.That(clamp.IsHauling, Is.False);
    Assert.That(messages.Any(m => m.Contains("anchored", StringComparison.OrdinalIgnoreCase)), Is.True);

    // SetHaulingVehicle on MovementController also enforces anchor guard directly
    vmc.SetHaulingVehicle(player, clamp, true);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);

    // Recover anchor, then simulate Docked state
    vmc.vehicleAnchorState = AnchorState.Recovered;
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, StationDockPhase.Docked);

    // Docked state blocks starting haul and hides haul prompt
    Assert.That(clamp.GetHoverText(), Does.Contain("Release"));
    Assert.That(clamp.GetHoverText(), Does.Not.Contain("Haul Vehicle"));
    messages.Clear();
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.False);
    Assert.That(clamp.IsHauling, Is.False);
    Assert.That(messages.Any(m => m.Contains("docked", StringComparison.OrdinalIgnoreCase)), Is.True);

    // MovementController also rejects hauling while docked
    vmc.SetHaulingVehicle(player, clamp, true);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);

    // Passing a destroyed UnityEngine.Object haul anchor while blocked must not invoke StopHauling or throw
    var destroyedClampGo = new GameObject("DestroyedClamp");
    var destroyedClamp = destroyedClampGo.AddComponent<VehicleDockClampComponent>();
    UnityEngine.Object.DestroyImmediate(destroyedClampGo);
    Assert.DoesNotThrow(() => vmc.SetHaulingVehicle(player, destroyedClamp, true));
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);

    // Undock, start hauling again, then verify WearNTear destruction cleans up
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, StationDockPhase.Undocked);
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(clamp.IsHauling, Is.True);
    wnt.m_onDestroyed?.Invoke();
    Assert.That(clamp.IsHauling, Is.False);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.False);

    // LateUpdate auto-stops hauling if vehicle becomes anchored mid-haul
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.True);
    vmc.isAnchored = true;
    clamp.LateUpdate();
    Assert.That(clamp.IsHauling, Is.False);
    vmc.isAnchored = false;

    // LateUpdate gracefully exits when local player or visEquipment is missing
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.True);
    PlayerLocalField?.SetValue(null, null);
    Assert.DoesNotThrow(() => clamp.LateUpdate());
    var barePlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var bareGo = new GameObject("BarePlayer");
    harness.Registry.RegisterComponent(bareGo, barePlayer);
    PlayerLocalField?.SetValue(null, barePlayer);
    Assert.DoesNotThrow(() => clamp.LateUpdate());
    PlayerLocalField?.SetValue(null, player);
    clamp.ToggleHaulingVehicle(player, forceStop: true);

    // ToggleHaulingVehicle returns false for null user or when already docked
    Assert.That(clamp.ToggleHaulingVehicle(null, forceStop: false), Is.False);
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, StationDockPhase.Docked);
    Assert.That(clamp.ToggleHaulingVehicle(player, forceStop: false), Is.False);
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, StationDockPhase.Undocked);

    // Lazy AttachPoint resolution with wrap_point_front when _cachedAttachPoint is reset
    typeof(VehicleDockClampComponent).GetField("_cachedAttachPoint", AnyMember)!.SetValue(clamp, null);
    Assert.That(clamp.AttachPoint.name, Is.EqualTo(DockTieOffRopeCore.WrapPointFrontName));
  }

  [Test]
  public void VehicleMovementController_AutoAnchor_DoesNotAnchorWhileHaulingOffboard()
  {
    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    harness.UseModule(new UnityRenderingHarnessModule());
    harness.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic));

    var (vm, vpc, vmc, _) = CreateVehicleRig(harness);
    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    harness.Registry.RegisterComponent(vm.gameObject, onboard);
    vm.OnboardController = onboard;
    vmc.OnboardController = onboard;
    typeof(VehicleOnboardController).GetField("m_localPlayers", AnyMember)!
      .SetValue(onboard, new HashSet<Player>());

    var clampGo = new GameObject(PrefabNames.DockAttachpoint);
    clampGo.transform.SetParent(vm.transform, false);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    clamp.BindToVehicle(vpc);

    var player = CreatePlayerWithRightHand(harness, new Vector3(0f, 1f, 5f));

    // Pending delayed anchor is cleared when hauling begins
    var hasPendingAnchorField = typeof(VehicleMovementController).GetField("HasPendingAnchor", AnyMember)!;
    hasPendingAnchorField.SetValue(vmc, true);
    Assert.That(clamp.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.True);
    Assert.That((bool)hasPendingAnchorField.GetValue(vmc)!, Is.False);

    // DelayedAnchor and SendDelayedAnchor do not anchor while hauling with 0 players onboard
    vmc.DelayedAnchor();
    vmc.SendDelayedAnchor();
    Assert.That(vmc.isAnchored, Is.False);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.True);
    Assert.That(clamp.IsHauling, Is.True);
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

    // Unified Dock Tie-Off default recipe: 8 Core Wood (RoundLog)
    var clampReqs = PrefabRecipeConfig.DefaultRequirements[PrefabNames.DockAttachpoint];
    Assert.That(clampReqs.Length, Is.EqualTo(1));
    Assert.That(clampReqs.Any(r => r.Item == "RoundLog" && r.Amount == 8 && r.Recover), Is.True);

    // LegacyPrefabCatalogDefaults assigns DockAttachpoint to VehicleCore and aliases VehicleHaulHandle -> DockAttachpoint
    LegacyPrefabCatalogDefaults.RegisterV6MovedPrefabs();
    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(PrefabNames.DockAttachpoint, out var entry), Is.True);
    Assert.That(entry.TargetModGuid, Is.EqualTo(LegacyPrefabCatalogDefaults.VehicleCoreGuid));

    Assert.That(LegacyPrefabCatalog.TryGetByLegacyName(PrefabNames.VehicleHaulHandle, out var haulAlias), Is.True);
    Assert.That(haulAlias.TargetPrefabName, Is.EqualTo(PrefabNames.DockAttachpoint));
    Assert.That(haulAlias.TargetModGuid, Is.EqualTo(LegacyPrefabCatalogDefaults.VehicleCoreGuid));

    Assert.That(DockClampPrefabs.IsDockClampEnabled(), Is.True);
  }
}
