using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleUIPanelTargetResolutionTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private Player? _prevLocalPlayer;
  private GameCamera? _prevGameCamera;

  private static readonly List<Collider?> RaycastHitResults = new();
  private static readonly Dictionary<int, Collider> RaycastHitColliders = new();
  private static int _vehicleNotDetectedCalls;
  private static int _getNearestVehicleManagerCalls;
  private static int _addOrRemoveDebuggerCalls;
  private static VehicleDebugHelpers? _createdDebugHelper;

  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo PlayerZdoIdMapField =
    typeof(VehicleOnboardController).GetField(nameof(VehicleOnboardController.CharacterOnboardDataItems), BindingFlags.Static | BindingFlags.Public)!;

  private static readonly Dictionary<Character, ZDOID> CharacterZdoIds = new(ReferenceEqualityComparer.Instance);

  private sealed class ReferenceEqualityComparer : IEqualityComparer<Character>
  {
    public static readonly ReferenceEqualityComparer Instance = new();
    public bool Equals(Character? x, Character? y) => ReferenceEquals(x, y);
    public int GetHashCode(Character obj) => RuntimeHelpers.GetHashCode(obj);
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevLocalPlayer = Player.m_localPlayer;
    _prevGameCamera = GetStaticField<GameCamera>("m_instance", typeof(GameCamera));

    ResetStubs();

    _harmony = new Harmony($"com.valheimvehicles.tests.vehicleuipanel.{Guid.NewGuid():N}");
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }),
      nameof(Physics_RaycastNonAlloc));
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider));

    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)), nameof(Character_GetZDOID));
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.VehicleNotDetectedMessage)), nameof(Spy_VehicleNotDetectedMessage));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManager)), nameof(Spy_GetNearestVehicleManager));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.AddOrRemoveVehicleDebugger)), nameof(Spy_AddOrRemoveVehicleDebugger));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetStubs();
    SetStaticField("m_localPlayer", typeof(Player), _prevLocalPlayer);
    SetStaticField("m_instance", typeof(GameCamera), _prevGameCamera);
    _unity.Dispose();
  }

  private static void ResetStubs()
  {
    RaycastHitResults.Clear();
    RaycastHitColliders.Clear();
    CharacterZdoIds.Clear();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    _vehicleNotDetectedCalls = 0;
    _getNearestVehicleManagerCalls = 0;
    _addOrRemoveDebuggerCalls = 0;
    _createdDebugHelper = null;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleUIPanelTargetResolutionTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleUIPanelTargetResolutionTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleUIPanelTargetResolutionTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType == typeof(int) || mi.ReturnType == typeof(bool))
      {
        yield return new CodeInstruction(OpCodes.Ldc_I4_0);
      }
      else if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool Physics_RaycastNonAlloc(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, ref int __result)
  {
    var count = Math.Min(RaycastHitResults.Count, results.Length);
    for (var i = 0; i < count; i++)
    {
      var hit = default(RaycastHit);
      var col = RaycastHitResults[i];
      if (col != null)
      {
        var handle = i + 1;
        RaycastHitColliders[handle] = col;
        object boxed = hit;
        RaycastHitColliderField.SetValue(boxed, handle);
        hit = (RaycastHit)boxed;
      }
      results[i] = hit;
    }

    __result = count;
    return false;
  }

  private static bool RaycastHit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    var handle = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = RaycastHitColliders.TryGetValue(handle, out var col) ? col : null;
    return false;
  }

  private static bool SkipMethod() => false;

  private static bool Character_GetZDOID(Character __instance, ref ZDOID __result)
  {
    __result = CharacterZdoIds.TryGetValue(__instance, out var id) ? id : ZDOID.None;
    return false;
  }

  private static bool Spy_VehicleNotDetectedMessage()
  {
    _vehicleNotDetectedCalls++;
    return false;
  }

  private static bool Spy_GetNearestVehicleManager(bool notifyIfNotFound, ref VehicleManager? __result)
  {
    _getNearestVehicleManagerCalls++;
    __result = null;
    return false;
  }

  private static bool Spy_AddOrRemoveVehicleDebugger(VehicleManager __instance)
  {
    _addOrRemoveDebuggerCalls++;
    if (_createdDebugHelper != null)
    {
      SetInstanceProperty(__instance, nameof(VehicleManager.VehicleDebugHelpersInstance), _createdDebugHelper);
    }
    return false;
  }

  private VehicleUIPanel CreatePanel()
  {
    var go = new GameObject("VehicleUIPanel_Test");
    return go.AddComponent<VehicleUIPanel>();
  }

  private Player CreatePlayer(string name, ZDOID zdoid)
  {
    var go = new GameObject(name);
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    CharacterZdoIds[player] = zdoid;
    return player;
  }

  private (GameObject rootGo, VehicleManager manager, GameObject piecesGo, VehiclePiecesController pieces) CreateVehicle(string name)
  {
    var rootGo = new GameObject(name);
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);

    var piecesGo = new GameObject($"{name}_Pieces");
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    manager.PiecesController = pieces;

    return (rootGo, manager, piecesGo, pieces);
  }

  private GameCamera CreateGameCamera(bool withUnityCamera)
  {
    var camGo = new GameObject("GameCamera");
    var gameCam = (GameCamera)RuntimeHelpers.GetUninitializedObject(typeof(GameCamera));
    _unity.Registry.RegisterComponent(camGo, gameCam);
    if (withUnityCamera)
    {
      var unityCam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
      _unity.Registry.RegisterComponent(camGo, unityCam);
      SetInstanceField(gameCam, "m_camera", unityCam);
    }
    SetStaticField("m_instance", typeof(GameCamera), gameCam);
    return gameCam;
  }

  private static T? GetStaticField<T>(string fieldName, Type type)
  {
    var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    return field != null ? (T?)field.GetValue(null) : default;
  }

  private static void SetStaticField(string fieldName, Type type, object? value)
  {
    var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, value);
  }

  private static void SetInstanceField(object target, string fieldName, object? value)
  {
    var type = target.GetType();
    while (type != null)
    {
      var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (field != null)
      {
        field.SetValue(target, value);
        return;
      }
      type = type.BaseType;
    }
  }

  private static void SetInstanceProperty(object target, string propertyName, object? value)
  {
    var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (prop != null && prop.CanWrite)
    {
      prop.SetValue(target, value);
      return;
    }

    SetInstanceField(target, $"<{propertyName}>k__BackingField", value);
  }

  [Test]
  public void ResolveTargetVehicle_WithNoVehicleNearby_NeverTriggersVehicleNotFoundToast_Regression()
  {
    var panel = CreatePanel();
    var player = CreatePlayer("Player_OnLand", new ZDOID(10L, 1u));
    SetStaticField("m_localPlayer", typeof(Player), player);
    CreateGameCamera(withUnityCamera: true);

    var resolution = panel.ResolveTargetVehicle();

    Assert.That(resolution.Success, Is.False);
    Assert.That(resolution.Target, Is.Null);
    Assert.That(_vehicleNotDetectedCalls, Is.EqualTo(0));
    Assert.That(_getNearestVehicleManagerCalls, Is.EqualTo(0));

    // Default open without targetTab detects no vehicle silently so State.Open falls back to Snapshots.
    Assert.That(panel.ResolveHasTargetVehicleForOpen(targetTab: null), Is.False);
    Assert.That(_vehicleNotDetectedCalls, Is.EqualTo(0));
    Assert.That(_getNearestVehicleManagerCalls, Is.EqualTo(0));

    // Explicit targetTab or non-LocalSettings LastActiveTab bypasses vehicle check entirely.
    Assert.That(panel.ResolveHasTargetVehicleForOpen(VehicleGuiTab.Commands), Is.True);
    panel.State.SelectTab(VehicleGuiTab.Debugger);
    Assert.That(panel.ResolveHasTargetVehicleForOpen(targetTab: null), Is.True);
  }

  [Test]
  public void ResolveLocalOnboardVehicle_DetectsOnboardTrackerAndParentFallbacks()
  {
    Assert.That(VehicleUIPanel.ResolveLocalOnboardVehicle(null), Is.Null);

    var player = CreatePlayer("Player_Sailor", new ZDOID(20L, 2u));
    Assert.That(VehicleUIPanel.ResolveLocalOnboardVehicle(player), Is.Null);

    // 1. Authoritative onboard tracker (VehicleOnboardController.CharacterOnboardDataItems)
    var (shipGo, shipManager, piecesGo, _) = CreateVehicle("Ship_A");
    var onboardController = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(shipGo, onboardController);
    onboardController.Manager = shipManager;
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(20L, 2u)] =
      new WaterZoneCharacterData(player, onboardController);

    Assert.That(VehicleUIPanel.ResolveLocalOnboardVehicle(player), Is.SameAs(shipManager));

    // 2. Fallback to parent VehiclePiecesController when not in CharacterOnboardDataItems
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    player.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    Assert.That(VehicleUIPanel.ResolveLocalOnboardVehicle(player), Is.SameAs(shipManager));

    // 3. Fallback to direct parent VehicleManager
    player.transform.SetParent(shipGo.transform, worldPositionStays: false);
    Assert.That(VehicleUIPanel.ResolveLocalOnboardVehicle(player), Is.SameAs(shipManager));
  }

  [Test]
  public void ResolveTargetVehicle_ResolvesLookedAtManager_PiecesContainer_Onboard_AndAmbiguity()
  {
    var panel = CreatePanel();
    var player = CreatePlayer("Player_Local", new ZDOID(30L, 3u));
    SetStaticField("m_localPlayer", typeof(Player), player);
    CreateGameCamera(withUnityCamera: false);

    var (shipAGo, shipAManager, shipAPiecesGo, _) = CreateVehicle("Ship_A");
    var (shipBGo, shipBManager, _, _) = CreateVehicle("Ship_B");

    var colOnManager = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(shipAGo, colOnManager);

    var colOnPieces = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(shipAPiecesGo, colOnPieces);

    var unrelatedGo = new GameObject("Rock");
    var colUnrelated = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(unrelatedGo, colUnrelated);

    // Looked-at VehicleManager + null/unrelated colliders ignored
    RaycastHitResults.Add(null);
    RaycastHitResults.Add(colUnrelated);
    RaycastHitResults.Add(colOnManager);
    var resManager = panel.ResolveTargetVehicle();
    Assert.That(resManager.Success, Is.True);
    Assert.That(resManager.Target, Is.SameAs(shipAManager));
    Assert.That(panel.ResolveHasTargetVehicleForOpen(targetTab: null), Is.True);

    // Looked-at collider under VehiclePiecesController (not parented to VehicleManager)
    RaycastHitResults.Clear();
    RaycastHitResults.Add(colOnPieces);
    var resPieces = panel.ResolveTargetVehicle();
    Assert.That(resPieces.Success, Is.True);
    Assert.That(resPieces.Target, Is.SameAs(shipAManager));

    // Standing on Ship B while looking at Ship A -> ambiguous
    player.transform.SetParent(shipBGo.transform, worldPositionStays: false);
    var resAmbiguous = panel.ResolveTargetVehicle();
    Assert.That(resAmbiguous.Success, Is.False);
    Assert.That(resAmbiguous.IsAmbiguous, Is.True);

    // Looking away while standing on Ship B -> resolves Ship B cleanly without raycast hits
    RaycastHitResults.Clear();
    SetStaticField("m_instance", typeof(GameCamera), null);
    var resOnboardOnly = panel.ResolveTargetVehicle();
    Assert.That(resOnboardOnly.Success, Is.True);
    Assert.That(resOnboardOnly.Target, Is.SameAs(shipBManager));
    Assert.That(_vehicleNotDetectedCalls, Is.EqualTo(0));
  }

  [Test]
  public void ResolveOnboardDebugHelper_ReturnsNullWhenNotOnboard_AndEnablesDebuggerWhenOnboard()
  {
    var player = CreatePlayer("Player_Flip", new ZDOID(40L, 4u));
    Assert.That(VehicleUIPanel.ResolveOnboardDebugHelper(player), Is.Null);
    Assert.That(_vehicleNotDetectedCalls, Is.EqualTo(0));

    var (shipGo, shipManager, _, _) = CreateVehicle("Ship_Flip");
    player.transform.SetParent(shipGo.transform, worldPositionStays: false);

    var helper = (VehicleDebugHelpers)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDebugHelpers));
    _unity.Registry.RegisterComponent(shipGo, helper);
    _createdDebugHelper = helper;

    // Creates/enables debugger when VehicleDebugHelpersInstance is initially null
    var resolved = VehicleUIPanel.ResolveOnboardDebugHelper(player);
    Assert.That(resolved, Is.SameAs(helper));
    Assert.That(shipManager.HasVehicleDebugger, Is.True);
    Assert.That(_addOrRemoveDebuggerCalls, Is.EqualTo(1));

    // Reuses existing helper without re-invoking AddOrRemoveVehicleDebugger
    var resolvedAgain = VehicleUIPanel.ResolveOnboardDebugHelper(player);
    Assert.That(resolvedAgain, Is.SameAs(helper));
    Assert.That(_addOrRemoveDebuggerCalls, Is.EqualTo(1));
  }
}
