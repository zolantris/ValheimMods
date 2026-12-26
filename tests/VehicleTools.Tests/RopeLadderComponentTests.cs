using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class RopeLadderComponentTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private sealed class FakeLineRendererState
  {
    public bool UseWorldSpace;
    public float WidthMultiplier;
    public Material? Material;
    public readonly Dictionary<int, Vector3> Positions = new();
  }

  private sealed class RefEq : IEqualityComparer<object>
  {
    public static readonly RefEq Instance = new();
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly Type LocalizationType =
    Type.GetType("Localization, assembly_guiutils")
    ?? AccessTools.TypeByName("Localization")!;
  private static readonly Type ZInputType =
    Type.GetType("ZInput, assembly_guiutils")
    ?? AccessTools.TypeByName("ZInput")!;
  private static readonly Type AnimatorType =
    Type.GetType("UnityEngine.Animator, UnityEngine.AnimationModule")
    ?? AccessTools.TypeByName("UnityEngine.Animator")!;
  private static readonly FieldInfo? LocalizationInstanceField =
    LocalizationType.GetField("m_instance", AnyMember);
  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", AnyMember);
  private static readonly FieldInfo? PlayerAttachPointField =
    typeof(Player).GetField("m_attachPoint", AnyMember)
    ?? typeof(Character).GetField("m_attachPoint", AnyMember);
  private static readonly MethodInfo UpdateIkMethod =
    typeof(RopeLadderComponent).GetMethod(nameof(RopeLadderComponent.UpdateIK), AnyMember)!;
  private static readonly FieldInfo? ZoneSystemInstanceField =
    typeof(ZoneSystem).GetField("m_instance", AnyMember)
    ?? typeof(ZoneSystem).GetField("s_instance", AnyMember);
  private static readonly FieldInfo TargetHeightBackingField =
    typeof(VehicleMovementController).GetField("<TargetHeight>k__BackingField", AnyMember)!;
  private static readonly FieldInfo RayMaskField =
    typeof(RopeLadderComponent).GetField("rayMask", AnyMember)!;
  private static readonly FieldInfo GhostObjectField =
    typeof(RopeLadderComponent).GetField("m_ghostObject", AnyMember)!;
  private static readonly FieldInfo GhostAttachPointField =
    typeof(RopeLadderComponent).GetField("m_ghostAttachPoint", AnyMember)!;
  private static readonly FieldInfo LastHitWaterDistanceField =
    typeof(RopeLadderComponent).GetField("m_lastHitWaterDistance", AnyMember)!;
  private static readonly FieldInfo StepsField =
    typeof(RopeLadderComponent).GetField("m_steps", AnyMember)!;
  private static readonly FieldInfo AutoClimbDirField =
    typeof(RopeLadderComponent).GetField("_autoClimbDir", AnyMember)!;
  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", AnyMember)!;
  private static readonly FieldInfo RaycastHitPointField =
    typeof(RaycastHit).GetField("m_Point", AnyMember)!;
  private static readonly FieldInfo RaycastHitDistanceField =
    typeof(RaycastHit).GetField("m_Distance", AnyMember)!;

  private static readonly MethodInfo UpdateStepsMethod =
    typeof(RopeLadderComponent).GetMethod("UpdateSteps", AnyMember)!;

  private static readonly Dictionary<LineRenderer, FakeLineRendererState> LineStates = new(RefEq.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new(RefEq.Instance);
  private static readonly Dictionary<int, Collider> CollidersById = new();
  private static readonly Type AvatarIkGoalType =
    Type.GetType("UnityEngine.AvatarIKGoal, UnityEngine.AnimationModule")!;
  private static readonly int IkGoalLeftHand = (int)Enum.Parse(AvatarIkGoalType, "LeftHand");
  private static readonly int IkGoalLeftFoot = (int)Enum.Parse(AvatarIkGoalType, "LeftFoot");
  private static readonly int IkGoalRightHand = (int)Enum.Parse(AvatarIkGoalType, "RightHand");
  private static readonly int IkGoalRightFoot = (int)Enum.Parse(AvatarIkGoalType, "RightFoot");

  private static readonly Dictionary<int, Vector3> IkPositions = new();
  private static readonly Dictionary<int, float> IkWeights = new();
  private static readonly Dictionary<string, bool> ButtonUpState = new();
  private static readonly Dictionary<string, bool> ButtonHeldState = new();
  private static readonly List<(string Method, float Time, float RepeatRate)> InvokeRepeatingCalls = new();

  private static RaycastHit[] _raycastHits = Array.Empty<RaycastHit>();
  private static int _nextColliderId = 1;
  private static bool _playerAttached;
  private static int _attachStartCalls;
  private static int _attachStopCalls;
  private static Transform? _lastAttachStartPoint;
  private static int _resetHighlightCalls;
  private static float _fakeWaterLevel;
  private static float _fakeColliderBottom;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private object? _prevLocalization;
  private object? _prevLocalPlayer;
  private object? _prevZoneSystem;
  private bool _prevForceDisableInit;
  private Shader? _prevCustomShader;
  private ConfigEntry<int>? _prevRunMult;
  private ConfigEntry<bool>? _prevHints;
  private ConfigEntry<Vector3>? _prevEjectionOffset;
  private ConfigEntry<global::ValheimVehicles.Enums.VehiclePhysicsMode>? _prevDefaultPhysicsMode;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private string _tempCfgPath = string.Empty;
  private Player _player = null!;

  [SetUp]
  public void SetUp()
  {
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    WaterZoneServiceRegistry.Reset();
    LineStates.Clear();
    BoxSizes.Clear();
    CollidersById.Clear();
    IkPositions.Clear();
    IkWeights.Clear();
    ButtonUpState.Clear();
    ButtonHeldState.Clear();
    InvokeRepeatingCalls.Clear();
    _raycastHits = Array.Empty<RaycastHit>();
    _nextColliderId = 1;
    _playerAttached = false;
    _attachStartCalls = 0;
    _attachStopCalls = 0;
    _lastAttachStartPoint = null;
    _resetHighlightCalls = 0;
    _fakeWaterLevel = 30f;
    _fakeColliderBottom = 10f;
    RayMaskField.SetValue(null, 0);

    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = false;

    _prevCustomShader = LoadValheimAssets.CustomPieceShader;
    LoadValheimAssets.CustomPieceShader = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));

    _prevRunMult = PrefabConfig.RopeLadderRunMultiplier;
    _prevHints = PrefabConfig.RopeLadderHints;
    _prevEjectionOffset = PrefabConfig.RopeLadderEjectionOffset;
    _prevDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;
    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_rope_ladder_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderRunMultiplier), AnyMember)!
      .SetValue(null, cfg.Bind("Prefab", "RopeLadderRunMultiplier", 3));
    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderHints), AnyMember)!
      .SetValue(null, cfg.Bind("Prefab", "RopeLadderHints", true));
    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderEjectionOffset), AnyMember)!
      .SetValue(null, cfg.Bind("Prefab", "RopeLadderEjectionOffset", new Vector3(0f, 1.5f, 0.5f)));
    PropulsionConfig.DefaultPhysicsMode = cfg.Bind("Propulsion", "DefaultPhysicsMode", global::ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);

    _harmony = new Harmony($"com.valheimvehicles.tests.ropeladder.{Guid.NewGuid():N}");
    PatchMethod(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(LocalizePrefix));
    PatchMethod(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Character), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Humanoid), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Humanoid), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "Update"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(Player), "LateUpdate"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(WearNTear), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(ZoneSystem), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "Start"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(VehicleMovementController), "OnDestroy"), nameof(SkipPrefix));
    PatchMethod(AccessTools.Method(typeof(WearNTear), "ResetHighlight"), nameof(ResetHighlightPrefix));
    PatchMethod(AccessTools.DeclaredMethod(typeof(Player), "IsAttached") ?? AccessTools.Method(typeof(Character), nameof(Character.IsAttached)), nameof(IsAttachedPrefix));
    PatchMethod(AccessTools.DeclaredMethod(typeof(Player), "AttachStop") ?? AccessTools.Method(typeof(Character), nameof(Character.AttachStop)), nameof(AttachStopPrefix));
    PatchMethod(AccessTools.DeclaredMethod(typeof(Player), "AttachStart") ?? AccessTools.Method(typeof(Character), nameof(Character.AttachStart)), nameof(AttachStartPrefix));
    PatchMethod(AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }), nameof(CloneSingleWithParentPrefix));
    PatchMethod(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.InvokeRepeating), new[] { typeof(string), typeof(float), typeof(float) }), nameof(InvokeRepeatingPrefix));

    PatchMethod(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LineUseWorldSpaceGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LineUseWorldSpaceSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineWidthGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineWidthSetPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(LineMaterialGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(LineMaterialSetPrefix));
    PatchMethod(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }), nameof(LineSetPositionPrefix));

    PatchMethod(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxSizeGetPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxSizeSetPrefix));

    PatchMethod(AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }), nameof(SkipPrefix));
    PatchMethod(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(SkipPrefix));

    PatchMethod(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(GetMaskPrefix));
    PatchMethod(AccessTools.Method(typeof(Physics), nameof(Physics.RaycastAll), new[] { typeof(Ray), typeof(float), typeof(int) }), nameof(RaycastAllPrefix));
    PatchMethod(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHitColliderGetPrefix));

    PatchMethod(AccessTools.Method(AnimatorType, "SetIKPosition", new[] { AvatarIkGoalType, typeof(Vector3) }), nameof(SetIkPosPrefix));
    PatchMethod(AccessTools.Method(AnimatorType, "SetIKPositionWeight", new[] { AvatarIkGoalType, typeof(float) }), nameof(SetIkWeightPrefix));

    PatchMethod(AccessTools.Method(ZInputType, "GetButtonUp", new[] { typeof(string) }), nameof(GetButtonUpPrefix));
    PatchMethod(AccessTools.Method(ZInputType, "GetButton", new[] { typeof(string) }), nameof(GetButtonPrefix));

    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetColliderBottom)), nameof(GetColliderBottomPrefix));

    _prevLocalization = LocalizationInstanceField?.GetValue(null);
    LocalizationInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(LocalizationType));

    _prevZoneSystem = ZoneSystemInstanceField?.GetValue(null);
    var fakeZone = (ZoneSystem)RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem));
    fakeZone.m_waterLevel = _fakeWaterLevel;
    ZoneSystemInstanceField?.SetValue(null, fakeZone);

    _prevLocalPlayer = PlayerLocalField?.GetValue(null);
    var playerGo = new GameObject("Player");
    _player = playerGo.AddComponent<Player>();
    PlayerLocalField?.SetValue(null, _player);
  }

  [TearDown]
  public void TearDown()
  {
    WaterZoneServiceRegistry.Reset();
    RayMaskField.SetValue(null, 0);
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    LoadValheimAssets.CustomPieceShader = _prevCustomShader!;

    PlayerLocalField?.SetValue(null, _prevLocalPlayer);
    ZoneSystemInstanceField?.SetValue(null, _prevZoneSystem);
    LocalizationInstanceField?.SetValue(null, _prevLocalization);

    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderRunMultiplier), AnyMember)!
      .SetValue(null, _prevRunMult);
    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderHints), AnyMember)!
      .SetValue(null, _prevHints);
    typeof(PrefabConfig).GetProperty(nameof(PrefabConfig.RopeLadderEjectionOffset), AnyMember)!
      .SetValue(null, _prevEjectionOffset);
    PropulsionConfig.DefaultPhysicsMode = _prevDefaultPhysicsMode!;

    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      try { File.Delete(_tempCfgPath); } catch { /* ignore */ }
    }

    LineStates.Clear();
    BoxSizes.Clear();
    CollidersById.Clear();
    IkPositions.Clear();
    IkWeights.Clear();
    ButtonUpState.Clear();
    ButtonHeldState.Clear();
    InvokeRepeatingCalls.Clear();

    _harmony.UnpatchAll(_harmony.Id);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity.Dispose();
  }

  private void PatchMethod(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(RopeLadderComponentTests), prefixName));
  }

  private static bool SkipPrefix() => false;
  private static bool LocalizePrefix(string text, ref string __result) { __result = text; return false; }
  private static bool ResetHighlightPrefix() { _resetHighlightCalls++; return false; }
  private static bool IsAttachedPrefix(ref bool __result) { __result = _playerAttached; return false; }
  private static bool AttachStopPrefix() { _attachStopCalls++; _playerAttached = false; return false; }
  private static bool AttachStartPrefix(Transform attachPoint)
  {
    _attachStartCalls++;
    _lastAttachStartPoint = attachPoint;
    _playerAttached = true;
    return false;
  }

  private static bool CloneSingleWithParentPrefix(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object __result)
  {
    var clone = new GameObject(data != null ? $"{data.name}(Clone)" : "Clone");
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays);
    }
    __result = clone;
    return false;
  }

  private static bool InvokeRepeatingPrefix(string methodName, float time, float repeatRate)
  {
    InvokeRepeatingCalls.Add((methodName, time, repeatRate));
    return false;
  }

  private static FakeLineRendererState GetLine(Renderer r)
  {
    var lr = (LineRenderer)r;
    if (!LineStates.TryGetValue(lr, out var state))
    {
      state = new FakeLineRendererState();
      LineStates[lr] = state;
    }
    return state;
  }

  private static bool LineUseWorldSpaceGetPrefix(LineRenderer __instance, ref bool __result) { __result = GetLine(__instance).UseWorldSpace; return false; }
  private static bool LineUseWorldSpaceSetPrefix(LineRenderer __instance, bool value) { GetLine(__instance).UseWorldSpace = value; return false; }
  private static bool LineWidthGetPrefix(LineRenderer __instance, ref float __result) { __result = GetLine(__instance).WidthMultiplier; return false; }
  private static bool LineWidthSetPrefix(LineRenderer __instance, float value) { GetLine(__instance).WidthMultiplier = value; return false; }
  private static bool LineMaterialGetPrefix(Renderer __instance, ref Material? __result) { if (__instance is not LineRenderer) return true; __result = GetLine(__instance).Material; return false; }
  private static bool LineMaterialSetPrefix(Renderer __instance, Material? value) { if (__instance is not LineRenderer) return true; GetLine(__instance).Material = value; return false; }
  private static bool LineSetPositionPrefix(LineRenderer __instance, int index, Vector3 position) { GetLine(__instance).Positions[index] = position; return false; }

  private static bool BoxSizeGetPrefix(BoxCollider __instance, ref Vector3 __result) { __result = BoxSizes.TryGetValue(__instance, out var s) ? s : new Vector3(1f, 5f, 0.1f); return false; }
  private static bool BoxSizeSetPrefix(BoxCollider __instance, Vector3 value) { BoxSizes[__instance] = value; return false; }

  private static bool GetMaskPrefix(ref int __result) { __result = 0b11111; return false; }
  private static bool RaycastAllPrefix(ref RaycastHit[] __result) { __result = _raycastHits; return false; }
  private static bool RaycastHitColliderGetPrefix(ref RaycastHit __instance, ref Collider? __result)
  {
    var id = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = CollidersById.TryGetValue(id, out var col) ? col : null;
    return false;
  }

  private static bool SetIkPosPrefix(int goal, Vector3 goalPosition) { IkPositions[goal] = goalPosition; return false; }
  private static bool SetIkWeightPrefix(int goal, float value) { IkWeights[goal] = value; return false; }
  private static bool GetButtonUpPrefix(string name, ref bool __result) { __result = ButtonUpState.TryGetValue(name, out var v) && v; return false; }
  private static bool GetButtonPrefix(string name, ref bool __result) { __result = ButtonHeldState.TryGetValue(name, out var v) && v; return false; }
  private static bool GetColliderBottomPrefix(ref float __result) { __result = _fakeColliderBottom; return false; }

  private static RaycastHit CreateHit(Collider col, Vector3 point, float distance)
  {
    var id = _nextColliderId++;
    CollidersById[id] = col;
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, id);
    RaycastHitPointField.SetValue(boxed, point);
    RaycastHitDistanceField.SetValue(boxed, distance);
    return (RaycastHit)boxed;
  }

  private (RopeLadderComponent Ladder, GameObject Step, Transform AttachPoint, Transform ExitPoint, BoxCollider Collider, LineRenderer Line, WearNTear Wnt) CreateLadder(
    bool ghost = false,
    bool withWearNTear = true,
    Vector3? position = null)
  {
    ZNetView.m_forceDisableInit = ghost;
    var root = new GameObject("RopeLadder");
    if (position.HasValue) root.transform.position = position.Value;

    var step = new GameObject("step");
    step.transform.SetParent(root.transform);

    var exit = new GameObject("exitpoint");
    exit.transform.SetParent(root.transform);
    exit.transform.localPosition = new Vector3(0f, 2f, 0f);

    var attach = new GameObject("attachpoint");
    attach.transform.SetParent(root.transform);
    attach.transform.localPosition = Vector3.zero;

    var colGo = new GameObject("collider");
    colGo.transform.SetParent(root.transform);
    var col = colGo.AddComponent<BoxCollider>();
    BoxSizes[col] = new Vector3(1f, 5f, 0.1f);

    var line = root.AddComponent<LineRenderer>();
    WearNTear? wnt = null;
    if (withWearNTear) wnt = root.AddComponent<WearNTear>();

    var ladder = root.AddComponent<RopeLadderComponent>();
    _unity.Lifecycle.FlushPendingStarts();
    return (ladder, step, attach.transform, exit.transform, col, line, wnt!);
  }

  private static List<GameObject> GetSteps(RopeLadderComponent ladder) =>
    (List<GameObject>)StepsField.GetValue(ladder)!;

  [Test]
  public void Awake_HoverMetadataAndUseItem_WorkForStandardAndGhost()
  {
    var (normal, step, attach, exit, col, line, _) = CreateLadder(ghost: false);
    Assert.That(normal.m_stepObject, Is.SameAs(step));
    Assert.That(normal.m_attachPoint, Is.SameAs(attach));
    Assert.That(normal.m_exitPoint, Is.SameAs(exit));
    Assert.That(normal.m_collider, Is.SameAs(col));
    Assert.That(normal.m_ropeLine, Is.SameAs(line));
    Assert.That(InvokeRepeatingCalls[^1], Is.EqualTo(("UpdateSteps", 0.1f, 5f)));

    Assert.That(normal.GetHoverName(), Is.EqualTo(""));
    Assert.That(normal.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(normal.UseItem(_player, null!), Is.False);
    Assert.That(RopeLadderComponent.WithYellowBold("Use"), Is.EqualTo("[<color=yellow><b>Use</b></color>]"));
    Assert.That(normal.GetHoverText(), Does.Contain("$valheim_vehicles_slow"));

    normal.isRunning = true;
    normal.hasAutoClimb = true;
    Assert.That(normal.GetHoverText(), Does.Contain("$valheim_vehicles_fast, $valheim_vehicles_auto"));

    var (_, _, _, _, _, _, _) = CreateLadder(ghost: true);
    Assert.That(InvokeRepeatingCalls[^1], Is.EqualTo(("UpdateSteps", 0.1f, 0.1f)));
  }

  [Test]
  public void Interact_HandlesNullPlayerAlreadyAttachedDetachedParentAndNormalClimb()
  {
    var (ladder, _, attach, _, _, _, _) = CreateLadder();

    // Null local player -> no-op
    PlayerLocalField?.SetValue(null, null);
    Assert.That(ladder.Interact(_player, false, false), Is.True);
    Assert.That(_attachStartCalls, Is.EqualTo(0));
    PlayerLocalField?.SetValue(null, _player);

    // Already attached -> calls AttachStop
    _playerAttached = true;
    Assert.That(ladder.Interact(_player, false, false), Is.True);
    Assert.That(_attachStopCalls, Is.EqualTo(1));

    // Normal climb -> sets localPosition.y clamped and calls AttachStart
    _player.transform.position = new Vector3(0f, -10f, 0f);
    Assert.That(ladder.Interact(_player, false, false), Is.True);
    Assert.That(_attachStartCalls, Is.EqualTo(1));
    Assert.That(_lastAttachStartPoint, Is.SameAs(attach));
    Assert.That(attach.localPosition.y, Is.EqualTo(-5f));
    Assert.That(ladder.m_currentLeft, Is.EqualTo(int.MaxValue));
    Assert.That(ladder.m_currentRight, Is.EqualTo(int.MaxValue));
    Assert.That(ladder.m_targetLeft, Is.EqualTo(int.MaxValue));
    Assert.That(ladder.m_targetRight, Is.EqualTo(int.MaxValue));

    // Detached attachpoint parent -> early return without AttachStart
    _playerAttached = false;
    attach.SetParent(null);
    Assert.That(ladder.Interact(_player, false, false), Is.True);
    Assert.That(_attachStartCalls, Is.EqualTo(1));
  }

  [Test]
  public void UpdateSteps_GuardsMissingStepAndTilt_AndFiltersRaycastHits()
  {
    var (ladder, _, _, _, col, line, _) = CreateLadder(position: new Vector3(0f, 50f, 0f));

    // Missing step object returns immediately
    ladder.m_stepObject = null!;
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(GetSteps(ladder), Is.Empty);

    // Restore step, tilt beyond limit returns immediately
    ladder.m_stepObject = new GameObject("step");
    ladder.transform.rotation = Quaternion.Euler(60f, 0f, 0f);
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(GetSteps(ladder), Is.Empty);

    // Reset tilt, set hits: self collider (ignored), character parent (ignored), valid hit at 4m
    ladder.transform.rotation = Quaternion.identity;
    var charGo = new GameObject("Char");
    charGo.AddComponent<Character>();
    var charColGo = new GameObject("CharCol");
    charColGo.transform.SetParent(charGo.transform);
    var charCol = charColGo.AddComponent<BoxCollider>();

    var groundGo = new GameObject("Ground");
    var groundCol = groundGo.AddComponent<BoxCollider>();

    _raycastHits = new[]
    {
      CreateHit(col, new Vector3(0f, 49f, 0f), 1f),
      CreateHit(charCol, new Vector3(0f, 48f, 0f), 2f),
      CreateHit(groundCol, new Vector3(0f, 46f, 0f), 4f)
    };

    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(ladder.m_ladderHeight, Is.EqualTo(4f).Within(1e-3f));
    Assert.That(GetSteps(ladder), Has.Count.EqualTo(8));
    Assert.That(_resetHighlightCalls, Is.EqualTo(1));
    Assert.That(LineStates[line].UseWorldSpace, Is.False);
    Assert.That(BoxSizes[col], Is.EqualTo(RopeLadderMath.ComputeColliderSize(4f)));
    Assert.That(col.transform.localPosition, Is.EqualTo(RopeLadderMath.ComputeColliderLocalPosition(4f)));

    // Calling again with smaller hit shrinks steps and destroys excess GameObjects
    _raycastHits = new[] { CreateHit(groundCol, new Vector3(0f, 48f, 0f), 2f) };
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(GetSteps(ladder), Has.Count.EqualTo(4));
  }

  [Test]
  public void UpdateSteps_FlyingNotAnchored_ClampsToColliderBottom()
  {
    var (ladder, _, _, _, _, _, _) = CreateLadder(position: new Vector3(0f, 25f, 0f));

    var vehGo = new GameObject("Vehicle");
    var pieces = vehGo.AddComponent<VehiclePiecesController>();
    var movement = vehGo.AddComponent<VehicleMovementController>();
    pieces.MovementController = movement;
    ladder.vehiclePiecesController = pieces;

    // TargetHeight == 0 -> not flying
    TargetHeightBackingField.SetValue(movement, 0f);
    movement.isAnchored = false;
    _fakeColliderBottom = 15f;
    var groundCol = new GameObject("Ground").AddComponent<BoxCollider>();
    _raycastHits = new[] { CreateHit(groundCol, new Vector3(0f, 5f, 0f), 20f) };
    LastHitWaterDistanceField.SetValue(ladder, 7f);

    // WaterZoneService active with underwater access = true keeps original hitpoint.y (5f) -> waterdist = 22f > 20f
    var underwaterSvc = Substitute.For<IWaterZoneService>();
    underwaterSvc.IsUnderwaterAccessEnabled.Returns(true);
    WaterZoneServiceRegistry.Register(underwaterSvc);
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(ladder.m_ladderHeight, Is.EqualTo(20f).Within(1e-3f));

    // Flying and NOT anchored -> clamps hitpoint to collider bottom (15f), height = 10f, resets lastHitWaterDistance = 0
    TargetHeightBackingField.SetValue(movement, 5f);
    movement.isAnchored = false;
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(ladder.m_ladderHeight, Is.EqualTo(10f).Within(1e-3f));
    Assert.That((float)LastHitWaterDistanceField.GetValue(ladder)!, Is.EqualTo(0f));

    // Flying but anchored -> does NOT clamp to collider bottom
    movement.isAnchored = true;
    UpdateStepsMethod.Invoke(ladder, null);
    Assert.That(ladder.m_ladderHeight, Is.EqualTo(20f).Within(1e-3f));
  }

  [Test]
  public void UpdateSteps_UnderwaterClamp_RespectsWaterZoneServiceRegistry()
  {
    var groundCol = new GameObject("SeaFloor").AddComponent<BoxCollider>();
    // Ladder top at y=40, seafloor at y=10 (hit distance 30), water level at y=30
    ZoneSystem.instance.m_waterLevel = 30f;

    // 1. IsUnderwaterAccessEnabled = false -> clamps hitpoint.y to m_waterLevel (30), waterdist = (40-30)+2 = 12
    var disabledSvc = Substitute.For<IWaterZoneService>();
    disabledSvc.IsUnderwaterAccessEnabled.Returns(false);
    WaterZoneServiceRegistry.Register(disabledSvc);

    var (ladderDisabled, _, _, _, _, _, _) = CreateLadder(position: new Vector3(0f, 40f, 0f));
    _raycastHits = new[] { CreateHit(groundCol, new Vector3(0f, 10f, 0f), 30f) };
    UpdateStepsMethod.Invoke(ladderDisabled, null);
    Assert.That(ladderDisabled.m_ladderHeight, Is.EqualTo(12f).Within(1e-3f));
    Assert.That((float)LastHitWaterDistanceField.GetValue(ladderDisabled)!, Is.EqualTo(12f).Within(1e-3f));

    // Second call with nonzero m_lastHitWaterDistance reuses cached water distance
    LastHitWaterDistanceField.SetValue(ladderDisabled, 9f);
    UpdateStepsMethod.Invoke(ladderDisabled, null);
    Assert.That(ladderDisabled.m_ladderHeight, Is.EqualTo(9f).Within(1e-3f));

    // 2. IsUnderwaterAccessEnabled = true -> does NOT clamp hitpoint.y to m_waterLevel,
    //    so waterdist = (40-10)+2 = 32 which is >= m_ladderHeight (30), leaving height at 30!
    var enabledSvc = Substitute.For<IWaterZoneService>();
    enabledSvc.IsUnderwaterAccessEnabled.Returns(true);
    WaterZoneServiceRegistry.Register(enabledSvc);

    var (ladderEnabled, _, _, _, _, _, _) = CreateLadder(position: new Vector3(0f, 40f, 0f));
    _raycastHits = new[] { CreateHit(groundCol, new Vector3(0f, 10f, 0f), 30f) };
    UpdateStepsMethod.Invoke(ladderEnabled, null);
    Assert.That(ladderEnabled.m_ladderHeight, Is.EqualTo(30f).Within(1e-3f));
    Assert.That((float)LastHitWaterDistanceField.GetValue(ladderEnabled)!, Is.EqualTo(0f));
  }

  [Test]
  public void UpdateSteps_GhostObject_CreatesAndReusesGhostLineWithoutUpdatingCollider()
  {
    var (ladder, _, attach, _, col, _, _) = CreateLadder(ghost: true, position: new Vector3(0f, 10f, 0f));
    var originalSize = BoxSizes[col];
    var groundCol = new GameObject("Ground").AddComponent<BoxCollider>();
    _raycastHits = new[] { CreateHit(groundCol, new Vector3(0f, 5f, 0f), 5f) };

    UpdateStepsMethod.Invoke(ladder, null);
    var ghostLine = (LineRenderer)GhostAttachPointField.GetValue(ladder)!;
    Assert.That(ghostLine != null, Is.True);
    Assert.That(LineStates[ghostLine].WidthMultiplier, Is.EqualTo(0.1f));
    Assert.That(LineStates[ghostLine].Positions[0], Is.EqualTo(attach.position));
    Assert.That(LineStates[ghostLine].Positions[1], Is.EqualTo(attach.position + Vector3.down * 5f));
    Assert.That(BoxSizes[col], Is.EqualTo(originalSize));

    // Second update reuses the same ghost line renderer
    UpdateStepsMethod.Invoke(ladder, null);
    var ghostLineAgain = (LineRenderer)GhostAttachPointField.GetValue(ladder)!;
    Assert.That(ghostLineAgain, Is.SameAs(ghostLine));
  }

  [Test]
  public void UpdateIK_InitializesAlternatesAndCompletesLeftAndRightSteps()
  {
    var (ladder, _, attach, _, _, _, _) = CreateLadder();
    var animator = ladder.gameObject.AddComponent(AnimatorType);

    attach.localPosition = new Vector3(0f, 1f, 0f);
    ladder.m_currentLeft = int.MaxValue;
    ladder.m_currentRight = int.MaxValue;
    ladder.m_targetLeft = int.MaxValue;
    ladder.m_targetRight = int.MaxValue;
    ladder.m_currentMoveDir = 1f;
    ladder.m_lastMovedLeft = false;

    // Starts left limb movement upward
    UpdateIkMethod.Invoke(ladder, new object[] { animator });
    Assert.That(ladder.m_currentLeft, Is.EqualTo(2));
    Assert.That(ladder.m_currentRight, Is.EqualTo(2));
    Assert.That(ladder.m_targetLeft, Is.EqualTo(3));
    Assert.That(ladder.m_lastMovedLeft, Is.True);
    Assert.That(IkWeights[IkGoalLeftHand], Is.EqualTo(1f));
    Assert.That(IkWeights[IkGoalLeftFoot], Is.EqualTo(1f));
    Assert.That(IkWeights[IkGoalRightHand], Is.EqualTo(1f));
    Assert.That(IkWeights[IkGoalRightFoot], Is.EqualTo(1f));

    // Advance time enough to finish left step (alpha == 1f)
    _unity.StepUpdate(1f);
    UpdateIkMethod.Invoke(ladder, new object[] { animator });
    Assert.That(ladder.m_currentLeft, Is.EqualTo(3));
    Assert.That(ladder.m_targetLeft, Is.EqualTo(int.MaxValue));

    // Next upward step with auto-climb moves right limb (since left > right and lastMovedLeft == true)
    ladder.hasAutoClimb = true;
    AutoClimbDirField.SetValue(ladder, UnityEngine.EventSystems.MoveDirection.Up);
    UpdateIkMethod.Invoke(ladder, new object[] { animator });
    Assert.That(ladder.m_targetRight, Is.EqualTo(3));
    Assert.That(ladder.m_lastMovedLeft, Is.False);

    // Advance time to finish right step
    _unity.StepUpdate(1f);
    UpdateIkMethod.Invoke(ladder, new object[] { animator });
    Assert.That(ladder.m_currentRight, Is.EqualTo(3));
    Assert.That(ladder.m_targetRight, Is.EqualTo(int.MaxValue));

    // Downward move when currentLeft > currentRight chooses left limb with m_stepOffsetDown
    ladder.m_currentLeft = 4;
    ladder.m_currentRight = 2;
    ladder.m_lastMovedLeft = true;
    AutoClimbDirField.SetValue(ladder, UnityEngine.EventSystems.MoveDirection.Down);
    UpdateIkMethod.Invoke(ladder, new object[] { animator });
    Assert.That(ladder.m_targetLeft, Is.EqualTo(2 + ladder.m_stepOffsetDown));
  }

  [Test]
  public void MoveOnLadder_DetectInputKeys_AndGetMovementDir_WorkCorrectly()
  {
    var (ladder, _, attach, _, col, _, _) = CreateLadder();
    BoxSizes[col] = new Vector3(1f, 5f, 0.1f);

    Assert.That(ladder.GetMovementDir(1f), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.Up));
    Assert.That(ladder.GetMovementDir(-1f), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.Down));
    Assert.That(ladder.GetMovementDir(0f), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.None));

    // Advance frame deltaTime so UpdateMoveOffset moves measurably
    _unity.StepUpdate(0.1f);

    // Move up normally
    attach.localPosition = Vector3.zero;
    ladder.MoveOnLadder(_player, 1f);
    Assert.That(attach.localPosition.y, Is.EqualTo(2f * Time.deltaTime).Within(1e-4f));
    Assert.That(ladder.m_currentMoveDir, Is.EqualTo(1f));

    // Press Run -> toggles isRunning = true, moves down at 3x speed
    ButtonUpState["Run"] = true;
    attach.localPosition = Vector3.zero;
    ladder.MoveOnLadder(_player, -1f);
    Assert.That(ladder.isRunning, Is.True);
    Assert.That(attach.localPosition.y, Is.EqualTo(-6f * Time.deltaTime).Within(1e-4f));
    ButtonUpState["Run"] = false;

    // JoyRun held -> toggles isRunning back to false
    ButtonHeldState["JoyRun"] = true;
    ladder.DetectInputKeys(0f);
    Assert.That(ladder.isRunning, Is.False);
    ButtonHeldState["JoyRun"] = false;

    // AutoRun toggles auto-climb on capturing direction, opposite direction cancels _autoClimbDir to None
    ButtonUpState["AutoRun"] = true;
    ladder.MoveOnLadder(_player, 1f);
    Assert.That(ladder.hasAutoClimb, Is.True);
    Assert.That(AutoClimbDirField.GetValue(ladder), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.Up));
    ButtonUpState["AutoRun"] = false;

    ladder.MoveOnLadder(_player, -1f);
    Assert.That(AutoClimbDirField.GetValue(ladder), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.None));

    // While _autoClimbDir is None, pressing a non-None direction adopts it
    ladder.MoveOnLadder(_player, -1f);
    Assert.That(AutoClimbDirField.GetValue(ladder), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.Down));

    // AutoRun pressed again disables auto-climb and resets dir
    ButtonUpState["AutoRun"] = true;
    ladder.DetectInputKeys(1f);
    Assert.That(ladder.hasAutoClimb, Is.False);
    Assert.That(AutoClimbDirField.GetValue(ladder), Is.EqualTo(UnityEngine.EventSystems.MoveDirection.None));
    ButtonUpState["AutoRun"] = false;

    // Clamp bounds
    attach.localPosition = new Vector3(0f, 10f, 0f);
    ladder.MoveOnLadder(_player, 1f);
    Assert.That(attach.localPosition.y, Is.EqualTo(0.5f));

    attach.localPosition = new Vector3(0f, -10f, 0f);
    ladder.MoveOnLadder(_player, -1f);
    Assert.That(attach.localPosition.y, Is.EqualTo(-5f));
  }

  [Test]
  public void OnStepOffLadder_AndOnNearTopExitForwards_EjectOnlyWhenNearTop()
  {
    var (ladder, _, attach, exit, _, _, _) = CreateLadder(position: Vector3.zero);
    exit.position = new Vector3(1f, 5f, 2f);

    // Near top (|deltaY| < 1f) -> clears attachPoint and ejects player to exit + offset
    PlayerAttachPointField!.SetValue(_player, attach);
    _player.transform.position = new Vector3(0f, 4.5f, 0f);
    ladder.OnStepOffLadder(_player);
    Assert.That((Transform?)PlayerAttachPointField.GetValue(_player) == null, Is.True);
    Assert.That(_player.transform.position, Is.EqualTo(exit.position + PrefabConfig.RopeLadderEjectionOffset.Value));

    // Far from top (|deltaY| >= 1f) -> clears attachPoint but leaves position unchanged
    PlayerAttachPointField.SetValue(_player, attach);
    var lowPos = new Vector3(0f, 0f, 0f);
    _player.transform.position = lowPos;
    ladder.OnStepOffLadder(_player);
    Assert.That((Transform?)PlayerAttachPointField.GetValue(_player) == null, Is.True);
    Assert.That(_player.transform.position, Is.EqualTo(lowPos));
  }
}
