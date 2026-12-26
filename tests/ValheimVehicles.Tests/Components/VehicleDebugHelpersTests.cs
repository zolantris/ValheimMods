using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Serialization;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class VehicleDebugHelpersTests
{
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo GameCameraInstanceField =
    typeof(GameCamera).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VehicleDebugHelpersInstancePropBacking =
    typeof(VehicleManager).GetField("<VehicleDebugHelpersInstance>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private Player? _prevLocalPlayer;
  private GameCamera? _prevGameCamera;
  private Material? _prevDoubleSidedMat;
  private ConfigEntry<bool>? _prevAutoShow;
  private ConfigEntry<global::ValheimVehicles.Enums.VehiclePhysicsMode>? _prevPhysicsMode;
  private bool _prevForceDisableInit;

  private static Camera? _mainCamera;
  private static VehicleManager? _nearestVehicle;
  private static int _addOrRemoveDebuggerCalls;
  private static readonly Dictionary<BoxCollider, Vector3> BoxCenterMap = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizeMap = new();
  private static readonly Dictionary<TextMesh, string> TextMeshTexts = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _harmony = new Harmony($"test.vehicledebughelpers.{Guid.NewGuid():N}");

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-debug-helpers-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false) { SaveOnConfigSet = false };

    _prevLocalPlayer = (Player?)PlayerLocalField.GetValue(null);
    _prevGameCamera = (GameCamera?)GameCameraInstanceField.GetValue(null);
    _prevDoubleSidedMat = LoadValheimVehicleAssets.DoubleSidedTransparentMat;
    _prevAutoShow = VehicleGuiMenuConfig.AutoShowVehicleColliders;
    _prevPhysicsMode = global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode;
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = true;

    BoxCenterMap.Clear();
    BoxSizeMap.Clear();
    TextMeshTexts.Clear();
    _nearestVehicle = null;
    _stubFloatation = null;
    _addOrRemoveDebuggerCalls = 0;

    // Bind AutoShowVehicleColliders safely via property setter reflection
    var autoShowEntry = _configFile.Bind("Vehicle Debugging", "Always Show Vehicle Colliders", false);
    typeof(VehicleGuiMenuConfig).GetProperty(nameof(VehicleGuiMenuConfig.AutoShowVehicleColliders))!
      .SetValue(null, autoShowEntry);
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode =
      _configFile.Bind("Propulsion", "DefaultPhysicsMode", global::ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);

    LoadValheimVehicleAssets.DoubleSidedTransparentMat =
      (Material)FormatterServices.GetUninitializedObject(typeof(Material));

    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TMPro.TextMeshPro), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.GetShipFloatation)), nameof(GetShipFloatation_Prefix));

    var camGo = new GameObject("MainCam");
    _mainCamera = camGo.AddComponent<Camera>();
    var gameCamGo = new GameObject("GameCam");
    GameCameraInstanceField.SetValue(null, gameCamGo.AddComponent<GameCamera>());

    PatchPrefix(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(CreatePrimitive_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)), nameof(Camera_GetMain_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Transform), nameof(Transform.LookAt), new[] { typeof(Transform) }), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Transform), nameof(Transform.Rotate), new[] { typeof(float), typeof(float), typeof(float) }), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_GetWorldCenterOfMass_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(Box_GetCenter_Prefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(Box_SetCenter_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(Box_GetSize_Prefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(Box_SetSize_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_GetEnabled_Prefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.text)), nameof(TextMesh_SetText_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.text)), nameof(TextMesh_GetText_Prefix));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.fontSize)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.characterSize)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.anchor)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.alignment)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.color)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManager)), nameof(GetNearestVehicleManager_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.AddOrRemoveVehicleDebugger)), nameof(AddOrRemoveVehicleDebugger_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    PlayerLocalField.SetValue(null, _prevLocalPlayer);
    GameCameraInstanceField.SetValue(null, _prevGameCamera);
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    LoadValheimVehicleAssets.DoubleSidedTransparentMat = _prevDoubleSidedMat!;
    typeof(VehicleGuiMenuConfig).GetProperty(nameof(VehicleGuiMenuConfig.AutoShowVehicleColliders))!
      .SetValue(null, _prevAutoShow);
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode = _prevPhysicsMode!;

    _mainCamera = null;
    _nearestVehicle = null;
    _stubFloatation = null;
    BoxCenterMap.Clear();
    BoxSizeMap.Clear();
    TextMeshTexts.Clear();

    try
    {
      if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    }
    catch
    {
      // Best-effort cleanup
    }

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    _harmony.Patch(target!, prefix: new HarmonyMethod(typeof(VehicleDebugHelpersTests), prefixName));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleDebugHelpersTests), prefixName));
    }
  }

  private static bool SkipMethod() => false;

  private static bool CreatePrimitive_Prefix(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject($"Primitive_{type}");
    go.AddComponent<MeshRenderer>();
    go.AddComponent<BoxCollider>();
    __result = go;
    return false;
  }

  private static bool Camera_GetMain_Prefix(ref Camera? __result)
  {
    __result = _mainCamera;
    return false;
  }

  private static bool Rb_GetWorldCenterOfMass_Prefix(Rigidbody __instance, ref Vector3 __result)
  {
    __result = __instance.transform.position;
    return false;
  }

  private static bool Box_GetCenter_Prefix(BoxCollider __instance, ref Vector3 __result)
  {
    BoxCenterMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Box_SetCenter_Prefix(BoxCollider __instance, Vector3 value)
  {
    BoxCenterMap[__instance] = value;
    return false;
  }

  private static bool Box_GetSize_Prefix(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxSizeMap.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }

  private static bool Box_SetSize_Prefix(BoxCollider __instance, Vector3 value)
  {
    BoxSizeMap[__instance] = value;
    return false;
  }

  private static bool Collider_GetEnabled_Prefix(Collider __instance, ref bool __result)
  {
    __result = __instance.gameObject.activeSelf;
    return false;
  }

  private static bool TextMesh_SetText_Prefix(TextMesh __instance, string value)
  {
    TextMeshTexts[__instance] = value;
    return false;
  }

  private static bool TextMesh_GetText_Prefix(TextMesh __instance, ref string __result)
  {
    __result = TextMeshTexts.TryGetValue(__instance, out var t) ? t : string.Empty;
    return false;
  }

  private static bool GetNearestVehicleManager_Prefix(ref VehicleManager? __result)
  {
    __result = _nearestVehicle;
    return false;
  }

  private static bool AddOrRemoveVehicleDebugger_Prefix()
  {
    _addOrRemoveDebuggerCalls++;
    return false;
  }

  private (VehicleDebugHelpers Helper, VehicleManager Manager, VehicleMovementController Move, VehiclePiecesController Pieces, GameObject VehicleGo)
    CreateRig(bool includeChunks = true, bool includeFloatation = true)
  {
    var vehicleGo = new GameObject("Vehicle");
    var manager = vehicleGo.AddComponent<VehicleManager>();
    var moveGo = new GameObject("Move");
    var move = moveGo.AddComponent<VehicleMovementController>();
    move.m_body = moveGo.AddComponent<Rigidbody>();
    move.localCenterOfMassOffset = 1f;
    move.centerOfMassForceOffsetDifferenceMultiplier = 2f;
    move.vehicleAutomaticCenterOfMassPoint = new Vector3(0f, 1f, 0f);

    var piecesGo = new GameObject("Pieces");
    var pieces = piecesGo.AddComponent<VehiclePiecesController>();
    pieces.m_localRigidbody = piecesGo.AddComponent<Rigidbody>();
    pieces.vehicleCenter = new GameObject("VehicleCenter");

    if (includeChunks)
    {
      pieces.HullBoundaryConstraint.cachedChunkSizeDataItems = new HashSet<VehicleChunkSizeData>
      {
        new() { position = new SerializableVector3(10f, 0f, 0f), chunkSize = 8 },
        new() { position = new SerializableVector3(2000f, 0f, 0f), chunkSize = 8 }
      };
    }

    if (includeFloatation)
    {
      _stubFloatation = new ShipFloatation
      {
        ShipForward = new Vector3(0f, 0f, 5f),
        ShipBack = new Vector3(0f, 0f, -5f),
        ShipRight = new Vector3(5f, 0f, 0f),
        ShipLeft = new Vector3(-5f, 0f, 0f)
      };
    }
    else
    {
      _stubFloatation = null;
    }

    manager.MovementController = move;
    manager.PiecesController = pieces;

    var helperGo = new GameObject("DebugHelper");
    var helper = helperGo.AddComponent<VehicleDebugHelpers>();
    helper.VehicleObj = vehicleGo;
    helper.vehicleManagerInstance = manager;
    return (helper, manager, move, pieces, vehicleGo);
  }

  private static ShipFloatation? _stubFloatation;

  private static bool GetShipFloatation_Prefix(ref ShipFloatation? __result)
  {
    __result = _stubFloatation;
    return false;
  }

  [Test]
  public void SplitCamelCase_SplitsTransitionsAndTrims()
  {
    Assert.That(VehicleDebugHelpers.SplitCamelCase("helloWorldTest"), Is.EqualTo("hello World Test"));
    Assert.That(VehicleDebugHelpers.SplitCamelCase("  centerOfMass  "), Is.EqualTo("center Of Mass"));
    Assert.That(VehicleDebugHelpers.SplitCamelCase("simple"), Is.EqualTo("simple"));
  }

  [Test]
  public void FlipShip_ResetsPitchAndRollAndTogglesKinematicForNonCreative()
  {
    var (helper, manager, move, _, vehicleGo) = CreateRig(includeChunks: false, includeFloatation: false);
    vehicleGo.transform.rotation = Quaternion.Euler(30f, 90f, 25f);
    manager.isCreative = false;

    helper.FlipShip();

    Assert.That(move.m_body.isKinematic, Is.False);
    var euler = move.m_body.rotation.eulerAngles;
    Assert.That(euler.x, Is.EqualTo(0f).Within(1f));
    Assert.That(euler.y, Is.EqualTo(90f).Within(1f));
    Assert.That(euler.z, Is.EqualTo(0f).Within(1f));

    // Null vehicle guard returns safely
    helper.vehicleManagerInstance = null;
    Assert.DoesNotThrow(() => helper.FlipShip());
  }

  [Test]
  public void GetOnboardVehicleDebugHelper_ReturnsHelperWhenPlayerAndVehiclePresent()
  {
    PlayerLocalField.SetValue(null, null);
    Assert.That(VehicleDebugHelpers.GetOnboardVehicleDebugHelper(), Is.Null);

    PlayerLocalField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(Player)));
    _nearestVehicle = null;
    Assert.That(VehicleDebugHelpers.GetOnboardVehicleDebugHelper(), Is.Null);

    var (helper, manager, _, _, _) = CreateRig(includeChunks: false, includeFloatation: false);
    VehicleDebugHelpersInstancePropBacking.SetValue(manager, helper);
    _nearestVehicle = manager;

    var result = VehicleDebugHelpers.GetOnboardVehicleDebugHelper();
    Assert.That(result, Is.SameAs(helper));
    Assert.That(_addOrRemoveDebuggerCalls, Is.EqualTo(1));
  }

  [Test]
  public void RenderDebugCubes_StartLoop_DrawColliders_FixedUpdate_AndOnDestroy_WorkEndToEnd()
  {
    var (helper, _, _, pieces, _) = CreateRig(includeChunks: true, includeFloatation: true);

    var boxGo = new GameObject("TestBox");
    var box = boxGo.AddComponent<BoxCollider>();
    BoxCenterMap[box] = Vector3.zero;
    BoxSizeMap[box] = new Vector3(2f, 3f, 4f);

    // Disabled box ignored by AddColliderToRerender
    var disabledGo = new GameObject("DisabledBox");
    disabledGo.SetActive(false);
    var disabledBox = disabledGo.AddComponent<BoxCollider>();
    helper.AddColliderToRerender(new DrawTargetColliders { collider = disabledBox, name = "disabled" });

    helper.AddColliderToRerender(new DrawTargetColliders
    {
      collider = box,
      lineColor = Color.red,
      parent = pieces.transform,
      width = 0.2f,
      name = "HullBox"
    });

    // Toggle on -> creates cubes (both local & world positions) and lines/3D text
    helper.StartRenderAllCollidersLoop();
    Assert.That(helper.autoUpdateColliders, Is.True);

    var fixedUpdate = typeof(VehicleDebugHelpers).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!;
    fixedUpdate.Invoke(helper, null);

    // Second FixedUpdate updates existing lines and existing 3D text object
    fixedUpdate.Invoke(helper, null);

    var linesField = typeof(VehicleDebugHelpers).GetField("lines", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var linesDict = (Dictionary<string, List<LineRenderer>>)linesField.GetValue(helper)!;
    Assert.That(linesDict.ContainsKey("TestBox"), Is.True);
    Assert.That(linesDict["TestBox"].Count, Is.EqualTo(12));

    var textField = typeof(VehicleDebugHelpers).GetField("colliderTextObjects", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var textDict = (Dictionary<string, GameObject>)textField.GetValue(helper)!;
    Assert.That(textDict.ContainsKey("TestBox"), Is.True);

    // Inactive box returns early from DrawColliders
    boxGo.SetActive(false);
    helper.DrawColliders(box, pieces.transform, null, "Ignored");
    boxGo.SetActive(true);
    helper.DrawColliders(null!, pieces.transform, null, "NullBox");

    // Toggle off -> destroys cubes and line renderer objects
    helper.StartRenderAllCollidersLoop();
    Assert.That(helper.autoUpdateColliders, Is.False);
    Assert.That(linesDict["TestBox"], Is.Empty);

    // RenderDebugCube directly when off destroys existing cube
    GameObject? standaloneCube = new GameObject("TempCube");
    helper.RenderDebugCube(ref standaloneCube, Vector3.zero, "temp_cube", Color.blue, Vector3.zero);

    // OnDestroy cleans up everything without throwing
    var onDestroy = typeof(VehicleDebugHelpers).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.DoesNotThrow(() => onDestroy.Invoke(helper, null));
    Assert.That(linesDict, Is.Empty);
    Assert.That(textDict, Is.Empty);
  }
}
