using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class CharacterPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;

  private object? _prevZNet;
  private object? _prevZdoMan;
  private bool _prevHasTargettingManager;
  private readonly List<ZDO> _createdZdos = new();

  private static readonly Dictionary<Collision, ContactPoint[]> CollisionContactsMap = new();
  private static readonly Dictionary<Collision, Collider?> CollisionColliderMap = new();
  private static readonly Dictionary<ContactPoint, (Vector3 Normal, Vector3 Point)> ContactPointMap = new();

  private static readonly FieldInfo ZNetInstanceField = typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetViewZdoField = typeof(ZNetView).GetField("m_zdo", AnyMember)!;
  private static readonly FieldInfo CharacterNViewField = typeof(Character).GetField("m_nview", AnyMember)!;
  private static readonly FieldInfo CharacterBodyField = typeof(Character).GetField("m_body", AnyMember)!;
  private static readonly FieldInfo CharacterColliderField = typeof(Character).GetField("m_collider", AnyMember)!;
  private static readonly FieldInfo CharacterLastGroundBodyField = typeof(Character).GetField("m_lastGroundBody", AnyMember)!;
  private static readonly FieldInfo CharacterJumpTimerField = typeof(Character).GetField("m_jumpTimer", AnyMember)!;
  private static readonly FieldInfo CharacterGroundContactField = typeof(Character).GetField("m_groundContact", AnyMember)!;
  private static readonly FieldInfo CharacterGroundContactNormalField = typeof(Character).GetField("m_groundContactNormal", AnyMember)!;
  private static readonly FieldInfo CharacterGroundContactPointField = typeof(Character).GetField("m_groundContactPoint", AnyMember)!;
  private static readonly FieldInfo CharacterLowestContactColliderField = typeof(Character).GetField("m_lowestContactCollider", AnyMember)!;
  private static readonly FieldInfo PlayerTeleportingField = typeof(Player).GetField("m_teleporting", AnyMember)!;
  private static readonly FieldInfo PlayerDebugFlyField = typeof(Player).GetField("m_debugFly", AnyMember)!;

  private static float _capsuleRadius = 0.5f;

  private static bool SkipPrefix() => false;

  private static bool CollisionGetContactsPrefix(Collision __instance, ref ContactPoint[] __result)
  {
    __result = CollisionContactsMap.TryGetValue(__instance, out var contacts) ? contacts : Array.Empty<ContactPoint>();
    return false;
  }

  private static bool CollisionGetColliderPrefix(Collision __instance, ref Collider? __result)
  {
    CollisionColliderMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ContactGetNormalPrefix(ref ContactPoint __instance, ref Vector3 __result)
  {
    __result = ContactPointMap.TryGetValue(__instance, out var data) ? data.Normal : Vector3.up;
    return false;
  }

  private static bool ContactGetPointPrefix(ref ContactPoint __instance, ref Vector3 __result)
  {
    __result = ContactPointMap.TryGetValue(__instance, out var data) ? data.Point : Vector3.zero;
    return false;
  }

  private static bool CapsuleGetRadiusPrefix(ref float __result)
  {
    __result = _capsuleRadius;
    return false;
  }

  private static bool TransformGetRootPrefix(Transform __instance, ref Transform __result)
  {
    var cur = __instance;
    while (cur != null && cur.parent != null)
    {
      cur = cur.parent;
    }
    __result = cur!;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevHasTargettingManager = Character_Patch.HasTargettingManager;
    Character_Patch.HasTargettingManager = false;

    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    CollisionContactsMap.Clear();
    CollisionColliderMap.Clear();
    ContactPointMap.Clear();
    _createdZdos.Clear();
    _capsuleRadius = 0.5f;

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    _harmony = new Harmony($"com.valheimvehicles.tests.characterpatch.{Guid.NewGuid():N}");
    var skip = new HarmonyMethod(typeof(CharacterPatchTests), nameof(SkipPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(CollisionGetContactsPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.collider)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(CollisionGetColliderPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.normal)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(ContactGetNormalPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.point)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(ContactGetPointPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(CapsuleGetRadiusPrefix)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.root)),
      prefix: new HarmonyMethod(typeof(CharacterPatchTests), nameof(TransformGetRootPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(NearestTargetScanManager), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(NearestTargetListener), "Awake"), prefix: skip);
  }

  [TearDown]
  public void TearDown()
  {
    Character_Patch.HasTargettingManager = _prevHasTargettingManager;
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    CollisionContactsMap.Clear();
    CollisionColliderMap.Clear();
    ContactPointMap.Clear();

    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);

    _physics.Reset();
    _unity.Dispose();
  }

  private ZDO CreateZdo(uint id, long ownerId = 100L)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, id);
    if (ownerId != 0L) zdo.SetOwner(ownerId);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject go, Player player, ZNetView nview, ZDO zdo, Rigidbody body, CapsuleCollider collider) CreatePlayer(
    uint zdoId = 1u,
    long ownerId = 100L)
  {
    var go = new GameObject($"Player_{zdoId}");
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    var zdo = CreateZdo(zdoId, ownerId);
    ZNetViewZdoField.SetValue(nview, zdo);
    CharacterNViewField.SetValue(player, nview);

    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(go, body);
    CharacterBodyField.SetValue(player, body);

    var collider = (CapsuleCollider)FormatterServices.GetUninitializedObject(typeof(CapsuleCollider));
    _unity.Registry.RegisterComponent(go, collider);
    CharacterColliderField.SetValue(player, collider);

    return (go, player, nview, zdo, body, collider);
  }

  private (GameObject piecesGo, VehiclePiecesController pieces, VehicleOnboardController onboard, Rigidbody piecesBody) CreateVehiclePieces(int persistentId = 42)
  {
    var managerGo = new GameObject($"ValheimVehicles_Manager_{persistentId}");
    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(managerGo, manager);
    typeof(VehicleManager).GetField("_persistentZdoId", AnyMember)!.SetValue(manager, persistentId);

    var piecesGo = new GameObject($"ValheimVehicles_Pieces_{persistentId}");
    var piecesBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(piecesGo, piecesBody);
    piecesBody.position = Vector3.zero;

    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    pieces.m_localRigidbody = piecesBody;

    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(piecesGo, onboard);
    onboard.PiecesController = pieces;
    onboard.Manager = manager;
    pieces.OnboardController = onboard;
    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    return (piecesGo, pieces, onboard, piecesBody);
  }

  private static void InvokeUpdateGroundContact(Character character)
  {
    var mi = typeof(Character_Patch).GetMethod("UpdateGroundContact", BindingFlags.Static | BindingFlags.NonPublic)!;
    mi.Invoke(null, new object?[] { character });
  }

  private static bool InvokeOnCollisionStay(Character character, Collision collision)
  {
    var mi = typeof(Character_Patch).GetMethod("OnCollisionStay", BindingFlags.Static | BindingFlags.NonPublic)!;
    return (bool)mi.Invoke(null, new object[] { character, collision })!;
  }

  private static bool InvokeGetStandingOnShipPrefix(Character character, ref object? result)
  {
    var mi = typeof(Character_Patch).GetMethod("Character_GetStandingOnShip", BindingFlags.Static | BindingFlags.NonPublic)!;
    var args = new object?[] { character, result };
    var runOriginal = (bool)mi.Invoke(null, args)!;
    result = args[1];
    return runOriginal;
  }

  private static Collision CreateCollision(Collider hitCollider, params (Vector3 Normal, Vector3 Point)[] contacts)
  {
    var col = (Collision)FormatterServices.GetUninitializedObject(typeof(Collision));
    CollisionColliderMap[col] = hitCollider;
    var arr = new ContactPoint[contacts.Length];
    for (var i = 0; i < contacts.Length; i++)
    {
      var cp = default(ContactPoint);
      var normalField = typeof(ContactPoint).GetField("m_Normal", AnyMember);
      var pointField = typeof(ContactPoint).GetField("m_Point", AnyMember);
      object boxed = cp;
      normalField?.SetValue(boxed, contacts[i].Normal);
      pointField?.SetValue(boxed, contacts[i].Point);
      cp = (ContactPoint)boxed;
      ContactPointMap[cp] = contacts[i];
      arr[i] = cp;
    }
    CollisionContactsMap[col] = arr;
    return col;
  }

  [Test]
  public void UpdateGroundContact_TeleportingPlayer_IsNeverReparentedToSourceVehicle()
  {
    var (piecesGo, _, onboard, piecesBody) = CreateVehiclePieces(77);
    var (_, player, _, _, _, _) = CreatePlayer(10u);

    player.transform.SetParent(piecesGo.transform, false);
    CharacterLastGroundBodyField.SetValue(player, piecesBody);
    VehicleOnboardController.CharacterOnboardDataItems[player.GetZDOID()] = new WaterZoneCharacterData(player, onboard);
    PlayerTeleportingField.SetValue(player, true);

    // Null guard does not throw
    Assert.DoesNotThrow(() => InvokeUpdateGroundContact(null!));

    // Teleporting player is unparented and NOT re-attached even with m_lastGroundBody + CharacterOnboardDataItems set
    InvokeUpdateGroundContact(player);
    Assert.That(player.transform.parent == null, Is.True);

    // Repeating while already unparented keeps parent null
    InvokeUpdateGroundContact(player);
    Assert.That(player.transform.parent == null, Is.True);
  }

  [Test]
  public void UpdateGroundContact_CoversDebugFlyOnboardAndOffVehicleParenting()
  {
    var (piecesGo, _, onboard, piecesBody) = CreateVehiclePieces(78);
    var (_, player, _, _, _, _) = CreatePlayer(11u);
    VehicleOnboardController.CharacterOnboardDataItems[player.GetZDOID()] = new WaterZoneCharacterData(player, onboard);

    // Normal onboard ground contact parents player to VehiclePiecesController
    CharacterLastGroundBodyField.SetValue(player, piecesBody);
    InvokeUpdateGroundContact(player);
    Assert.That(player.transform.parent, Is.SameAs(piecesGo.transform));

    // Debug fly unparents player
    PlayerDebugFlyField.SetValue(player, true);
    InvokeUpdateGroundContact(player);
    Assert.That(player.transform.parent == null, Is.True);
    PlayerDebugFlyField.SetValue(player, false);

    // Losing ground contact unparents player
    player.transform.SetParent(piecesGo.transform, false);
    CharacterLastGroundBodyField.SetValue(player, null);
    InvokeUpdateGroundContact(player);
    Assert.That(player.transform.parent == null, Is.True);
  }

  [Test]
  public void CharacterPatch_TranspilerWaterLifecycleSaveAndStandingOnShip_WorkAsExpected()
  {
    // Transpiler replaces Character.GetStandingOnShip call with Character_Patch.GetStandingOnShip
    var origMethod = AccessTools.Method(typeof(Character), "GetStandingOnShip");
    var instructions = new List<CodeInstruction>
    {
      new(OpCodes.Ldarg_0),
      new(OpCodes.Call, origMethod),
      new(OpCodes.Ret)
    };
    var transpiled = Character_Patch.Character_Patch_ApplyGroundForce(instructions).ToList();
    Assert.That(transpiled[1].Calls(AccessTools.Method(typeof(Character_Patch), nameof(Character_Patch.GetStandingOnShip))), Is.True);

    // Character_Awake with HasTargettingManager false and true
    var (_, player, nv, zdo, _, _) = CreatePlayer(20u);
    Assert.DoesNotThrow(() => Character_Patch.Character_Awake(player));
    Character_Patch.HasTargettingManager = true;
    Assert.DoesNotThrow(() => Character_Patch.Character_Awake(player));
    Character_Patch.HasTargettingManager = false;

    // SaveLastKnownPlaceOnVehicle handles null m_nview, null zdo, unparented, and parented character
    CharacterNViewField.SetValue(player, null);
    Character_Patch.SaveLastKnownPlaceOnVehicle(player);
    CharacterNViewField.SetValue(player, nv);
    ZNetViewZdoField.SetValue(nv, null);
    Character_Patch.SaveLastKnownPlaceOnVehicle(player);
    ZNetViewZdoField.SetValue(nv, zdo);
    Character_Patch.SaveLastKnownPlaceOnVehicle(player);

    var (piecesGo, pieces, onboard, piecesBody) = CreateVehiclePieces(99);
    player.transform.SetParent(piecesGo.transform, false);
    Character_Patch.SaveLastKnownPlaceOnVehicle(player);
    Assert.That(zdo.GetInt(VehicleZdoVars.TempPieceParentId, 0), Is.EqualTo(pieces.PersistentZdoId));

    // Character_IsInWater leaves true when off-vehicle and forces false when onboard
    player.transform.SetParent(null, false);
    var inWater = true;
    Character_Patch.Character_IsInWater(player, ref inWater);
    Assert.That(inWater, Is.True);

    player.transform.SetParent(piecesGo.transform, false);
    VehicleOnboardController.CharacterOnboardDataItems[player.GetZDOID()] = new WaterZoneCharacterData(player, onboard);
    Character_Patch.Character_IsInWater(player, ref inWater);
    Assert.That(inWater, Is.False);

    // Character_OnDisable & Character_OnDestroy invoke SaveLastKnownPlaceOnVehicle and release control cleanly
    Assert.DoesNotThrow(() => Character_Patch.Character_OnDisable(player));
    Assert.DoesNotThrow(() => Character_Patch.Character_OnDestroy(player));

    // GetStandingOnShip returns null when not grounded / no ship volumes
    object? shipResult = new object();
    Assert.That(InvokeGetStandingOnShipPrefix(player, ref shipResult), Is.False);
    Assert.That(shipResult, Is.Null);

    // Grounded onboard a ValheimVehicles ship returns compat wrapper (or null when VehicleShip unset)
    player.InNumShipVolumes = 1;
    CharacterGroundContactField.SetValue(player, true);
    CharacterLastGroundBodyField.SetValue(player, piecesBody);
    Assert.DoesNotThrow(() => Character_Patch.GetStandingOnShip(player));

    // Grounded on a non-vehicle ship returns that Ship
    player.transform.SetParent(null, false);
    var vanillaShipGo = new GameObject("VanillaShip");
    var vanillaShip = (Ship)FormatterServices.GetUninitializedObject(typeof(Ship));
    _unity.Registry.RegisterComponent(vanillaShipGo, vanillaShip);
    var vanillaBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(vanillaShipGo, vanillaBody);
    CharacterLastGroundBodyField.SetValue(player, vanillaBody);
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    Assert.That(Character_Patch.GetStandingOnShip(player), Is.SameAs(vanillaShip));

    // Grounded on unrelated body returns null
    var rockGo = new GameObject("Rock");
    var rockBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(rockGo, rockBody);
    CharacterLastGroundBodyField.SetValue(player, rockBody);
    Assert.That(Character_Patch.GetStandingOnShip(player), Is.Null);
  }

  [Test]
  public void OnCollisionStay_ComputesGroundContactAndHandlesFlippedAndBlendedNormals()
  {
    var (_, player, _, _, _, collider) = CreatePlayer(30u, ownerId: 100L);
    player.transform.position = Vector3.zero;
    _capsuleRadius = 0.5f;

    var col = CreateCollision(collider,
      (new Vector3(0f, -0.8f, 0.2f), new Vector3(0f, 0.05f, 0f)),
      (new Vector3(0.4f, 0.7f, 0f), new Vector3(0f, 0.1f, 0f)),
      (new Vector3(0f, 0.05f, 1f), new Vector3(0f, 0.1f, 0f))); // skipped: normal.y <= 0.1

    // Jump timer < 0.1 returns false early
    CharacterJumpTimerField.SetValue(player, 0.01f);
    Assert.That(InvokeOnCollisionStay(player, col), Is.False);
    Assert.That((bool)CharacterGroundContactField.GetValue(player)!, Is.False);

    // Jump timer >= 0.1 updates ground contact from flipped normal and blends second contact
    CharacterJumpTimerField.SetValue(player, 0.5f);
    CharacterGroundContactField.SetValue(player, false);
    Assert.That(InvokeOnCollisionStay(player, col), Is.False);
    Assert.That((bool)CharacterGroundContactField.GetValue(player)!, Is.True);
    Assert.That((Collider?)CharacterLowestContactColliderField.GetValue(player), Is.SameAs(collider));
    Assert.That(((Vector3)CharacterGroundContactNormalField.GetValue(player)!).y, Is.GreaterThan(0.8f));
    Assert.That((Vector3)CharacterGroundContactPointField.GetValue(player)!, Is.EqualTo(new Vector3(0f, 0.05f, 0f)));
  }
}
