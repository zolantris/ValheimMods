using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.EdgeClimb;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
[NonParallelizable]
public class EdgeClimbPatchesTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo CachedHullBoundsField =
    typeof(ConvexHullAPI).GetField("_cachedConvexHullBounds", AnyMember)!;
  private static readonly FieldInfo PersistentZdoIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", AnyMember)!;
  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo CharacterBodyField = AccessTools.Field(typeof(Character), "m_body")!;
  private static readonly FieldInfo CharacterAnimatorField = AccessTools.Field(typeof(Character), "m_animator")!;
  private static readonly FieldInfo CharacterNViewField = AccessTools.Field(typeof(Character), "m_nview")!;
  private static readonly FieldInfo PlayerAttachPointField = AccessTools.Field(typeof(Player), "m_attachPoint")!;
  private static readonly FieldInfo PlayerAttachedField = AccessTools.Field(typeof(Player), "m_attached")!;

  private sealed class DummyInteractable : MonoBehaviour, Interactable
  {
    public bool Interact(Humanoid user, bool hold, bool alt) => true;
    public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
  }

  private sealed class DummyHoverable : MonoBehaviour, Hoverable
  {
    public string GetHoverText() => "Ladder";
    public string GetHoverName() => "Rope Ladder";
    public float GetHoverOffset() => 0f;
  }

  private UnityTestHarness _unity = null!;
  private EdgeClimbPhysicsAndAnimHarnessModule _phys = null!;
  private RigidbodyHarnessModule _rb = null!;
  private Harmony? _harmony;
  private object? _prevZNet;

  private static bool _isDedicated;
  private static bool _isSwimming;
  private static bool _isDead;
  private static bool _isSitting;
  private static bool _inDodge;
  private static bool _isAttached;
  private static readonly Dictionary<TMP_Text, string> TmpTextStore = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _phys = new EdgeClimbPhysicsAndAnimHarnessModule();
    _rb = new RigidbodyHarnessModule();
    _unity.UseModule(_phys);
    _unity.UseModule(_rb);

    _prevZNet = ZNetInstanceField.GetValue(null);
    VehicleManager.VehicleInstances.Clear();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();

    _isDedicated = false;
    _isSwimming = true;
    _isDead = false;
    _isSitting = false;
    _inDodge = false;
    _isAttached = false;
    TmpTextStore.Clear();

    EdgeClimbTestConfigHelper.EnsureBoundAndReset();

    _harmony = new Harmony($"com.valheimvehicles.tests.edgeclimbpatches.{Guid.NewGuid():N}");
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(StubIsDedicated));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsSwimming)), nameof(StubIsSwimming));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), nameof(StubIsDead));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsSitting)), nameof(StubIsSitting));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InDodge)), nameof(StubInDodge));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsAttached)), nameof(StubIsAttached));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AttachStart)), nameof(StubAttachStart));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AttachStop)), nameof(StubAttachStop));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(Console), nameof(Console.IsVisible)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.PropertyGetter(typeof(TMP_Text), nameof(TMP_Text.text)), nameof(StubTmpGetText));
    PatchPrefix(AccessTools.PropertySetter(typeof(TMP_Text), nameof(TMP_Text.text)), nameof(StubTmpSetText));

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);
  }

  [TearDown]
  public void TearDown()
  {
    if (_harmony != null)
    {
      _harmony.UnpatchAll(_harmony.Id);
    }

    VehicleManager.VehicleInstances.Clear();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();
    ZNetInstanceField.SetValue(null, _prevZNet);
    EdgeClimbTestConfigHelper.EnsureBoundAndReset();
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null || _harmony == null) return;
    if (target is MethodInfo mi && mi.DeclaringType != null && mi.DeclaringType != mi.ReflectedType)
    {
      var paramTypes = Array.ConvertAll(mi.GetParameters(), static p => p.ParameterType);
      target = AccessTools.DeclaredMethod(mi.DeclaringType, mi.Name, paramTypes) ?? target;
    }

    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(EdgeClimbPatchesTests), prefixName));
  }

  private static bool StubIsDedicated(ref bool __result) { __result = _isDedicated; return false; }
  private static bool StubIsSwimming(ref bool __result) { __result = _isSwimming; return false; }
  private static bool StubIsDead(ref bool __result) { __result = _isDead; return false; }
  private static bool StubIsSitting(ref bool __result) { __result = _isSitting; return false; }
  private static bool StubInDodge(ref bool __result) { __result = _inDodge; return false; }
  private static bool StubIsAttached(ref bool __result) { __result = _isAttached; return false; }
  private static bool StubReturnFalse(ref bool __result) { __result = false; return false; }

  private static bool StubAttachStart(Player __instance, Transform attachPoint)
  {
    _isAttached = true;
    PlayerAttachedField.SetValue(__instance, true);
    PlayerAttachPointField.SetValue(__instance, attachPoint);
    return false;
  }

  private static bool StubAttachStop(Player __instance)
  {
    _isAttached = false;
    PlayerAttachedField.SetValue(__instance, false);
    PlayerAttachPointField.SetValue(__instance, null);
    return false;
  }

  private static bool StubTmpGetText(TMP_Text __instance, ref string __result)
  {
    __result = TmpTextStore.TryGetValue(__instance, out var val) ? val : string.Empty;
    return false;
  }

  private static bool StubTmpSetText(TMP_Text __instance, string value)
  {
    TmpTextStore[__instance] = value;
    return false;
  }

  private Player CreatePlayer(Vector3 worldPos, bool attachComponent = true)
  {
    var go = new GameObject("Player");
    go.transform.position = worldPos;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    player.m_maxInteractDistance = 5f;

    var eyeGo = new GameObject("Eye");
    eyeGo.transform.SetParent(go.transform, false);
    eyeGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
    player.m_eye = eyeGo.transform;

    var body = go.AddComponent<Rigidbody>();
    CharacterBodyField.SetValue(player, body);
    var anim = (Animator)FormatterServices.GetUninitializedObject(typeof(Animator));
    _unity.Registry.RegisterComponent(go, anim);
    CharacterAnimatorField.SetValue(player, anim);
    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    CharacterNViewField.SetValue(player, nview);

    if (attachComponent)
    {
      EdgeClimb_Patches.Player_Awake_AttachEdgeClimb(player);
    }

    return player;
  }

  private (VehicleManager Vehicle, GameObject HullPieceGo) CreateVehicle(int persistentId, Vector3 pos)
  {
    var rootGo = new GameObject($"Vehicle_{persistentId}");
    rootGo.transform.position = pos;
    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    PersistentZdoIdField.SetValue(manager, persistentId);

    var moveGo = new GameObject("Movement");
    moveGo.transform.SetParent(rootGo.transform, false);
    var body = moveGo.AddComponent<Rigidbody>();
    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(moveGo, movement);
    movement.m_body = body;
    manager.MovementController = movement;

    var piecesGo = new GameObject("Pieces");
    piecesGo.transform.SetParent(rootGo.transform, false);
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    manager.PiecesController = pieces;

    var hullComp = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(piecesGo, hullComp);
    hullComp.parentTransform = moveGo.transform;
    hullComp.convexHullMeshColliders = new List<MeshCollider>();
    hullComp.MovementController = movement;
    pieces.convexHullComponent = hullComp;

    var hullGo = new GameObject("HullBox") { layer = LayerHelpers.CustomRaftLayer };
    hullGo.transform.SetParent(moveGo.transform, false);
    var mc = hullGo.AddComponent<MeshCollider>();
    var bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 8f));
    _phys.ConfigureMeshCollider(mc, bounds, enabled: true, withMesh: true);
    hullComp.convexHullMeshColliders.Add(mc);
    CachedHullBoundsField.SetValue(hullComp, bounds);

    var hullPieceGo = new GameObject("HullWallPiece");
    hullPieceGo.transform.SetParent(piecesGo.transform, false);
    hullPieceGo.AddComponent<BoxCollider>();

    VehicleManager.VehicleInstances[persistentId] = manager;
    return (manager, hullPieceGo);
  }

  [Test]
  public void PatchController_RegistersEdgeClimbPatches_AndAwakeSkipsDedicatedServer()
  {
    Assert.That(PatchController.CorePatchTypes, Does.Contain(typeof(EdgeClimb_Patches)));

    _isDedicated = true;
    var serverPlayer = CreatePlayer(Vector3.zero, attachComponent: false);
    EdgeClimb_Patches.Player_Awake_AttachEdgeClimb(serverPlayer);
    Assert.That(serverPlayer.GetComponent<VehicleEdgeClimbComponent>(), Is.Null);

    _isDedicated = false;
    EdgeClimb_Patches.Player_Awake_AttachEdgeClimb(serverPlayer);
    Assert.That(serverPlayer.GetComponent<VehicleEdgeClimbComponent>(), Is.Not.Null);

    // Verify edge-climb localization updater populates all 5 translation keys cleanly without throwing
    ModTranslations.UpdateEdgeClimbTranslations();
    Assert.That(ModTranslations.EdgeClimb_HoverName, Is.Not.Null.And.Not.Empty);
    Assert.That(ModTranslations.EdgeClimb_PromptGrab, Is.Not.Null.And.Not.Empty);
    Assert.That(ModTranslations.EdgeClimb_PromptControls, Is.Not.Null.And.Not.Empty);
    Assert.That(ModTranslations.EdgeClimb_ModeHull, Is.Not.Null.And.Not.Empty);
    Assert.That(ModTranslations.EdgeClimb_ModePiece, Is.Not.Null.And.Not.Empty);
  }

  [Test]
  public void TryResolveSwimmingEdgeGrabHover_ActivatesOnlyWhenSwimmingAndNoCompetingHandler()
  {
    var (_, hullWall) = CreateVehicle(601, Vector3.zero);
    var player = CreatePlayer(new Vector3(0f, 0f, 5.2f));
    var eyePos = player.m_eye.position;

    // 1. Swimming + looking at non-interactable hull wall -> binds VehicleEdgeGrabHoverTarget!
    GameObject? hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), eyePos, Vector3.back, ref hover, null);
    Assert.That(hover, Is.Not.Null);
    var target = hover!.GetComponent<VehicleEdgeGrabHoverTarget>();
    Assert.That(target, Is.Not.Null);
    Assert.That(target!.GetHoverName(), Is.EqualTo(ModTranslations.EdgeClimb_HoverName));
    Assert.That(target.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(target.GetHoverText(), Does.Contain(ModTranslations.EdgeClimb_PromptGrab));
    Assert.That(target.UseItem(player, null!), Is.False);
    Assert.That(target.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(target.Interact(player, hold: false, alt: true), Is.False);

    // 2. Direct hull raycast when hover is null -> also binds VehicleEdgeGrabHoverTarget!
    hover = null;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), new Vector3(0f, 0f, 5.5f), Vector3.back, ref hover, null);
    Assert.That(hover?.GetComponent<VehicleEdgeGrabHoverTarget>(), Is.Not.Null);

    // 3. Not swimming -> does NOT override hover
    _isSwimming = false;
    hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), eyePos, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(hullWall));

    // 4. Swimming + competing Hoverable (e.g., RopeLadder) -> competing handler wins!
    _isSwimming = true;
    var ladderGo = new GameObject("RopeLadder");
    ladderGo.transform.SetParent(hullWall.transform.parent, false);
    ladderGo.AddComponent<DummyHoverable>();
    hover = ladderGo;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), eyePos, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(ladderGo));

    // 5. Swimming + competing Interactable (e.g., SteeringWheel / Door / Container) -> competing handler wins!
    var wheelGo = new GameObject("SteeringWheel");
    wheelGo.transform.SetParent(hullWall.transform.parent, false);
    wheelGo.AddComponent<DummyInteractable>();
    var wheelCol = wheelGo.AddComponent<BoxCollider>();
    hover = wheelGo;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), eyePos, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(wheelGo));

    // 6. Competing Interactable hit inside raycastHits array within interact range -> suppresses fallback
    hover = hullWall;
    var hitsWithWheel = new[] { _phys.CreateRaycastHit(wheelCol, new Vector3(0f, 1.5f, 4.2f), Vector3.forward, 1.0f) };
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, hitsWithWheel, eyePos, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(hullWall));

    // 7. Pressing Use on the resolved VehicleEdgeGrabHoverTarget starts climbing!
    hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), eyePos, Vector3.back, ref hover, null);
    var resolvedTarget = hover!.GetComponent<VehicleEdgeGrabHoverTarget>()!;
    Assert.That(resolvedTarget.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(VehicleEdgeClimbComponent.IsPlayerClimbing(player), Is.True);
  }

  [Test]
  public void SetControls_AttachStop_Damage_AndHudHints_PatchesBehaveCorrectly()
  {
    var (vehicle, _) = CreateVehicle(602, Vector3.zero);
    var player = CreatePlayer(new Vector3(0f, 0f, 5.2f));
    var comp = VehicleEdgeClimbComponent.GetForPlayer(player)!;

    // Idle: SetControls passes through (returns true), HUD shows no hint
    Assert.That(
      EdgeClimb_Patches.Player_SetControls_EdgeClimb(player, Vector3.forward, false, false, false, false, false, false, false, false, false),
      Is.True);
    Assert.That(EdgeClimb_Patches.GetActiveClimbHintText(player), Is.Null);

    // Start climbing
    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);

    // Climbing: SetControls intercepts (returns false)
    Assert.That(
      EdgeClimb_Patches.Player_SetControls_EdgeClimb(player, Vector3.forward, false, false, false, false, false, false, false, false, false),
      Is.False);

    // HUD hint renders when enabled, suppressed when ShowEdgeClimbHints == false
    var hudGo = new GameObject("Hud");
    var hud = (Hud)FormatterServices.GetUninitializedObject(typeof(Hud));
    _unity.Registry.RegisterComponent(hudGo, hud);
    var textComp = (TextMeshProUGUI)FormatterServices.GetUninitializedObject(typeof(TextMeshProUGUI));
    _unity.Registry.RegisterComponent(hudGo, textComp);
    hud.m_hoverName = textComp;
    hud.m_hoverName.text = string.Empty;

    EdgeClimb_Patches.Hud_UpdateCrosshair_EdgeClimbHints(hud, player);
    var expectedHullHint = $"[{ModTranslations.EdgeClimb_ModeHull}] {ModTranslations.EdgeClimb_PromptControls}";
    Assert.That(hud.m_hoverName.text, Is.EqualTo(expectedHullHint));

    // Holding Shift switches HUD mode tag to Piece Climb
    EdgeClimb_Patches.Player_SetControls_EdgeClimb(player, Vector3.zero, false, false, false, false, false, false, false, run: true, false);
    var expectedPieceHint = $"[{ModTranslations.EdgeClimb_ModePiece}] {ModTranslations.EdgeClimb_PromptControls}";
    Assert.That(EdgeClimb_Patches.GetActiveClimbHintText(player), Is.EqualTo(expectedPieceHint));

    // Releasing Shift returns HUD mode tag to Hull Edge
    EdgeClimb_Patches.Player_SetControls_EdgeClimb(player, Vector3.zero, false, false, false, false, false, false, false, run: false, false);
    hud.m_hoverName.text = "Existing";
    EdgeClimb_Patches.Hud_UpdateCrosshair_EdgeClimbHints(hud, player);
    Assert.That(hud.m_hoverName.text, Is.EqualTo($"Existing\n{expectedHullHint}"));

    EdgeClimbConfig.ShowEdgeClimbHints.Value = false;
    Assert.That(EdgeClimb_Patches.GetActiveClimbHintText(player), Is.Null);
    EdgeClimbConfig.ShowEdgeClimbHints.Value = true;

    // Damage postfix cancels climb when damage exceeds threshold
    var hit = new HitData();
    hit.m_damage.m_blunt = 25f;
    EdgeClimb_Patches.Character_Damage_EdgeClimb(player, hit);
    Assert.That(comp.IsLocalClimbing, Is.False);

    // Restart climb and verify AttachStop prefix tears down cleanly
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 0f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 0f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 1f
    }, EdgeClimbConfig.CreateSnapshot()), Is.True);
    Assert.That(EdgeClimb_Patches.Player_AttachStop_EdgeClimb(player), Is.True);
    Assert.That(comp.IsLocalClimbing, Is.False);

    // StopEdgeClimbForPlayer helper works cleanly on active climb
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 0f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 0f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 1f
    }, EdgeClimbConfig.CreateSnapshot()), Is.True);
    EdgeClimb_Patches.StopEdgeClimbForPlayer(player);
    Assert.That(comp.IsLocalClimbing, Is.False);
  }

  [Test]
  public void VehicleEdgeClimbGuide_ParsesCleanlyWithMarkdownDocumentParser()
  {
    var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ValheimMods.sln")))
    {
      dir = dir.Parent;
    }

    Assert.That(dir, Is.Not.Null);
    var guidePath = Path.Combine(dir!.FullName, "src", "ValheimRAFT", "docs", "vehicle-edge-climb.md");
    Assert.That(File.Exists(guidePath), Is.True);
    var blocks = global::ValheimVehicles.Services.MarkdownDocumentParser.Parse(File.ReadAllText(guidePath));
    Assert.That(blocks, Is.Not.Empty);
  }

  [Test]
  public void PatchNullAndDedicatedServerGuards_AndVehicleResolutionPaths()
  {
    var (vehicle, hullWall) = CreateVehicle(603, Vector3.zero);
    var player = CreatePlayer(new Vector3(0f, 0f, 5.2f));
    var comp = VehicleEdgeClimbComponent.GetForPlayer(player)!;

    // ResolveVehicleFromGameObject via VehiclePiecesController, VehicleManager, and ConvexHullComponent
    Assert.That(EdgeClimb_Patches.ResolveVehicleFromGameObject(null), Is.Null);
    Assert.That(EdgeClimb_Patches.ResolveVehicleFromGameObject(hullWall), Is.SameAs(vehicle));
    Assert.That(EdgeClimb_Patches.ResolveVehicleFromGameObject(vehicle.gameObject), Is.SameAs(vehicle));
    var loneHullGo = new GameObject("LoneHull");
    var loneHull = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(loneHullGo, loneHull);
    loneHull.MovementController = vehicle.MovementController;
    vehicle.MovementController.Manager = vehicle;
    Assert.That(EdgeClimb_Patches.ResolveVehicleFromGameObject(loneHullGo), Is.SameAs(vehicle));

    // HasCompetingInteractionHandler returns false for null and VehicleEdgeGrabHoverTarget
    Assert.That(EdgeClimb_Patches.HasCompetingInteractionHandler(null), Is.False);
    var hoverTarget = comp.GetOrCreateHoverTarget();
    Assert.That(EdgeClimb_Patches.HasCompetingInteractionHandler(hoverTarget.gameObject), Is.False);

    // Null / dedicated server guards across all patches
    EdgeClimb_Patches.Player_Awake_AttachEdgeClimb(null!);
    Assert.That(EdgeClimb_Patches.Player_SetControls_EdgeClimb(null!, Vector3.zero, false, false, false, false, false, false, false, false, false), Is.True);
    Assert.That(EdgeClimb_Patches.Player_AttachStop_EdgeClimb(null!), Is.True);
    EdgeClimb_Patches.Character_Damage_EdgeClimb(player, null);
    EdgeClimb_Patches.Hud_UpdateCrosshair_EdgeClimbHints(null!, player);
    EdgeClimb_Patches.StopEdgeClimbForPlayer(null);

    _isDedicated = true;
    GameObject? hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), Vector3.zero, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(hullWall));
    Assert.That(EdgeClimb_Patches.Player_SetControls_EdgeClimb(player, Vector3.zero, false, false, false, false, false, false, false, false, false), Is.True);
    _isDedicated = false;

    // HoverCreature with Hoverable suppresses fallback
    var creatureGo = new GameObject("TameWolf");
    var creature = (Character)FormatterServices.GetUninitializedObject(typeof(Character));
    _unity.Registry.RegisterComponent(creatureGo, creature);
    creatureGo.AddComponent<DummyHoverable>();
    hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), player.m_eye.position, Vector3.back, ref hover, creature);
    Assert.That(hover, Is.SameAs(hullWall));

    // VehicleEdgeGrabHoverTarget.ClearTarget + Interact with cleared target returns false
    hoverTarget.ClearTarget();
    Assert.That(hoverTarget.TargetVehicle, Is.Null);
    Assert.That(hoverTarget.Interact(player, hold: false, alt: false), Is.False);

    // TryResolveSwimmingEdgeGrabHover: null player, ray missing all vehicles, out-of-range player, and ResolveVehicleFromHits
    GameObject? nullHover = null;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(null, Array.Empty<RaycastHit>(), Vector3.zero, Vector3.back, ref nullHover, null);
    Assert.That(nullHover, Is.Null);

    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), new Vector3(0f, 0f, 5.2f), Vector3.forward, ref nullHover, null);
    Assert.That(nullHover, Is.Null);

    // ResolveVehicleFromHits with mixed hits (self collider, far hit, and valid vehicle piece hit)
    var playerSelfCol = player.gameObject.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(playerSelfCol).AttachedRigidbody = (Rigidbody)CharacterBodyField.GetValue(player)!;
    var farGo = new GameObject("FarPiece");
    var farCol = farGo.AddComponent<BoxCollider>();
    var hullWallCol = hullWall.GetComponent<BoxCollider>();
    var mixedHits = new[]
    {
      default(RaycastHit),
      _phys.CreateRaycastHit(playerSelfCol, player.m_eye.position, Vector3.forward, 0.1f),
      _phys.CreateRaycastHit(farCol, new Vector3(0f, 0f, 50f), Vector3.forward, 45f),
      _phys.CreateRaycastHit(hullWallCol, new Vector3(0f, 1.5f, 4.0f), Vector3.forward, 1.2f)
    };
    hover = null;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, mixedHits, player.m_eye.position, Vector3.forward, ref hover, null);
    Assert.That(hover?.GetComponent<VehicleEdgeGrabHoverTarget>(), Is.Not.Null);

    // Out-of-range player -> canGrab false -> hover unchanged
    player.transform.position = new Vector3(0f, 0f, 12.0f);
    hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), player.m_eye.position, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(hullWall));

    // Empty hull colliders -> SampleNearestSurface false -> hover unchanged
    player.transform.position = new Vector3(0f, 0f, 5.2f);
    vehicle.PiecesController.convexHullComponent.convexHullMeshColliders.Clear();
    hover = hullWall;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), player.m_eye.position, Vector3.back, ref hover, null);
    Assert.That(hover, Is.SameAs(hullWall));

    // Hud_UpdateCrosshair_EdgeClimbHints: idle & dedicated server no-ops
    var hudGo = new GameObject("Hud2");
    var hud = (Hud)FormatterServices.GetUninitializedObject(typeof(Hud));
    _unity.Registry.RegisterComponent(hudGo, hud);
    var textComp = (TextMeshProUGUI)FormatterServices.GetUninitializedObject(typeof(TextMeshProUGUI));
    _unity.Registry.RegisterComponent(hudGo, textComp);
    hud.m_hoverName = textComp;
    hud.m_hoverName.text = "Unchanged";
    EdgeClimb_Patches.Hud_UpdateCrosshair_EdgeClimbHints(hud, player);
    Assert.That(hud.m_hoverName.text, Is.EqualTo("Unchanged"));
    _isDedicated = true;
    EdgeClimb_Patches.Hud_UpdateCrosshair_EdgeClimbHints(hud, player);
    Assert.That(hud.m_hoverName.text, Is.EqualTo("Unchanged"));
    _isDedicated = false;
  }

  [Test]
  public void TryResolveSwimmingEdgeGrabHover_ProximityFallbackWhenCrosshairDips_AndOverhangPieceFallback()
  {
    var (vehicle, _) = CreateVehicle(604, Vector3.zero);
    var player = CreatePlayer(new Vector3(0f, 0f, 5.2f));

    // 1. Crosshair aimed down into water (raycast misses hull) while still facing toward vehicle -> proximity fallback resolves grab!
    GameObject? hover = null;
    var downTowardHullDir = new Vector3(0f, -0.7f, -0.7f).normalized;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), new Vector3(0f, 1.5f, 5.2f), downTowardHullDir, ref hover, null);
    Assert.That(hover?.GetComponent<VehicleEdgeGrabHoverTarget>(), Is.Not.Null);

    // 2. Facing away from vehicle -> proximity fallback does NOT trigger
    hover = null;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), new Vector3(0f, 1.5f, 5.2f), Vector3.forward, ref hover, null);
    Assert.That(hover, Is.Null);

    // 3. Overhang fallback: chest directly above flat top of hull (upDot = 1.0 -> non-climbable hull normal),
    // but a climbable vertical vehicle piece is within DetectDistance -> resolves grab onto piece!
    var sidePieceGo = new GameObject("OverhangUnderWall") { layer = LayerHelpers.PieceLayer };
    sidePieceGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var sidePieceCol = sidePieceGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(sidePieceCol).LocalBounds = new Bounds(new Vector3(0f, 2.0f, 3.0f), new Vector3(2f, 2f, 0.4f));
    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = sidePieceCol;
      return 1;
    };

    player.transform.position = new Vector3(0f, 2.2f, 3.5f); // chest at (0, 3.2, 3.5) -> nearest hull face is top (y=2, normal=+Y)
    hover = null;
    EdgeClimb_Patches.TryResolveSwimmingEdgeGrabHover(player, Array.Empty<RaycastHit>(), new Vector3(0f, 3.7f, 3.5f), Vector3.back, ref hover, null);
    Assert.That(hover?.GetComponent<VehicleEdgeGrabHoverTarget>(), Is.Not.Null);
  }
}
