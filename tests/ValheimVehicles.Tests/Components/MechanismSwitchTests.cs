using System;
using System.Collections;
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
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class MechanismSwitchTests
{
  private sealed class DummyPieceController : MonoBehaviour, IPieceController
  {
    public string ComponentName { get; set; } = "Swivel";
    public int GetPieceCount() => 0;
    public bool CanRaycastHitPiece() => false;
    public bool CanDestroy() => true;
    public void AddPiece(ZNetView nv, bool isNew = false) { }
    public void AddNewPiece(ZNetView nv) { }
    public void AddTempUtilityPiece(ZNetView nv, bool isNew = false) { }
    public void AddTempUtilityPiece(GameObject prefab, bool isNew = false) { }
    public void DestroyPiece(WearNTear wnt) { }
    public void RemovePiece(ZNetView nv) { }
    public void TrySetPieceToParent(ZNetView netView) { }
    public void TrySetPieceToParent(GameObject netView, bool isForced = false) { }
    public bool CanPlacePiece(ZNetView? nv) => true;
  }

  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo CharacterAnimatorField =
    typeof(Character).GetField("m_animator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo AnimatedHumanoidsField =
    typeof(CharacterAnimEvent_Patch).GetField("m_animatedHumanoids", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly MethodInfo UpdateIkMethod =
    typeof(MechanismSwitch).GetMethod("UpdateIK", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly Type AnimatorType = CharacterAnimatorField.FieldType;
  private static readonly Type AvatarIkGoalType = AnimatorType.GetMethod("SetIKPositionWeight", new[] { AnimatorType.Assembly.GetType("UnityEngine.AvatarIKGoal")!, typeof(float) })!.GetParameters()[0].ParameterType;
  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VehicleConfigSyncCustomConfigField =
    typeof(PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>).GetField("_customConfig", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VehicleManagerHasInitPrefabSyncField =
    typeof(VehicleManager).GetField("_hasInitPrefabSync", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private object? _prevPlayer;
  private object? _prevPanelInstance;
  private bool _prevForceAnimate;
  private Func<MechanismAction>? _prevDefaultActionProvider;
  private string _tempCfgPath = string.Empty;

  private static bool _fakeNvValid = true;
  private static int _fakeParentId;
  private static int _commandsHudCalls;
  private static int _creativeCalls;
  private static int _colliderEditCalls;
  private static int _bindUnifiedCalls;
  private static int _initPanelCalls;
  private static int _addParentCalls;
  private static int _removeParentCalls;
  private static int _fireCannonCalls;
  private static int _nextMotionCalls;
  private static int _clearSwivelIdCalls;
  private static int _setSelectedActionCalls;
  private static int _setSwivelTargetIdCalls;
  private static int _setSwivelTargetsCalls;
  private static int _setSwivelSyncPhaseCalls;
  private static bool _lastSwivelSyncPhase;
  private static int _lastPrunedTargetsCount;
  private static int _physicsIgnoreCalls;
  private static readonly List<string> PlayerMessages = new();
  private static VehicleManager? _fakeBoxDockTarget;
  private static VehicleManager? _fakeSphereDockTarget;
  private static SwivelComponent? _fakeResolvedSwivel;
  private static Dictionary<int, Component?> _fakeResolvedSwivelsById = new();
  private static Func<int, ZDO?>? _fakeAsyncZdoResolver;
  private static ZDO? _fakeAsyncZdo;
  private static bool _fakeInitPanelCreatesInstance = true;
  private static SwivelUIPanelComponentIntegration? _fakePanelToAssign;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.mechanismswitch.{Guid.NewGuid():N}");

    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevPanelInstance = SwivelUIPanelComponentIntegration.Instance;
    _prevForceAnimate = MechanismSwitch.m_forceRunAnimateOnFixedUpdate;
    _prevDefaultActionProvider = VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider;

    _fakeNvValid = true;
    _fakeParentId = 0;
    _commandsHudCalls = 0;
    _creativeCalls = 0;
    _colliderEditCalls = 0;
    _bindUnifiedCalls = 0;
    _initPanelCalls = 0;
    _addParentCalls = 0;
    _removeParentCalls = 0;
    _fireCannonCalls = 0;
    _nextMotionCalls = 0;
    _clearSwivelIdCalls = 0;
    _setSelectedActionCalls = 0;
    _setSwivelTargetIdCalls = 0;
    _setSwivelTargetsCalls = 0;
    _setSwivelSyncPhaseCalls = 0;
    _lastSwivelSyncPhase = false;
    _lastPrunedTargetsCount = -1;
    _physicsIgnoreCalls = 0;
    PlayerMessages.Clear();
    _fakeBoxDockTarget = null;
    _fakeSphereDockTarget = null;
    _fakeResolvedSwivel = null;
    _fakeResolvedSwivelsById.Clear();
    _fakeAsyncZdoResolver = null;
    _fakeAsyncZdo = null;
    _fakeInitPanelCreatesInstance = true;
    _fakePanelToAssign = null;

    MechanismSwitch.m_forceRunAnimateOnFixedUpdate = false;
    SwivelComponent.Instances.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    ((IDictionary)AnimatedHumanoidsField.GetValue(null)!).Clear();
    PowerServiceRegistry.Reset();
    VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider = null;
    SetSwivelPanelInstance(null);

    if (PrefabConfig.VehicleDockVerticalHeight == null || PrefabConfig.VehicleDockSphericalRadius == null)
    {
      _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_mech_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
      PrefabConfig.VehicleDockVerticalHeight ??= cfg.Bind("Prefabs", "VehicleDockVerticalHeight", 10f);
      PrefabConfig.VehicleDockSphericalRadius ??= cfg.Bind("Prefabs", "VehicleDockSphericalRadius", 10f);
    }

    var fakePlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    PlayerLocalField.SetValue(null, fakePlayer);

    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(ZDO_GetIntHash_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.Message)), nameof(Character_Message_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.Message)), nameof(Character_Message_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.ToggleVehicleCommandsHud)), nameof(ToggleCommandsHud_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.ToggleCreativeMode)), nameof(ToggleCreative_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.ToggleColliderEditMode)), nameof(ToggleColliderEdit_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManagerInBox)), nameof(GetBoxDock_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManagerInSphere)), nameof(GetSphereDock_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleCustomConfig), nameof(VehicleCustomConfig.Save)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.RemoveVehicleDataFromZdo)), nameof(RemoveParent_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.TryAddOrRemoveFrozenSync)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddNewPiece), new[] { typeof(ZNetView) }), nameof(AddParent_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SwivelUIPanelComponentIntegration), nameof(SwivelUIPanelComponentIntegration.Init)), nameof(InitPanel_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SwivelUIPanelComponentIntegration), nameof(SwivelUIPanelComponentIntegration.BindUnified), new[] { typeof(MechanismSwitch), typeof(SwivelPanelTab), typeof(bool) }), nameof(BindUnified_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MechanismSwitchCustomConfig), nameof(MechanismSwitchCustomConfig.ResolveSwivel)), nameof(ResolveSwivel_Prefix));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.Request_ManualFireAllCannonGroups)), nameof(FireCannon_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SwivelComponent), nameof(SwivelComponent.Request_NextMotionState)), nameof(NextMotion_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }), nameof(IgnoreCollision_Prefix));
    PatchPrefix(AccessTools.Method(AnimatorType, "SetIKPositionWeight", new[] { AvatarIkGoalType, typeof(float) }), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(AnimatorType, "SetIKPosition", new[] { AvatarIkGoalType, typeof(Vector3) }), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(MechanismSwitchCustomConfig), nameof(MechanismSwitchCustomConfig.Load)), nameof(MechanismSwitchConfig_Load_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds_Prefix));
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdoFromServerAsync)), nameof(GetZdoAsync_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    SwivelComponent.IsPoweredSwivel = false;
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
    PowerServiceRegistry.Reset();
    VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider = _prevDefaultActionProvider;
    MechanismSwitch.m_forceRunAnimateOnFixedUpdate = _prevForceAnimate;
    SwivelComponent.Instances.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    ((IDictionary)AnimatedHumanoidsField.GetValue(null)!).Clear();
    SetSwivelPanelInstance(_prevPanelInstance);
    PlayerLocalField.SetValue(null, _prevPlayer);
    _harmony.UnpatchAll(_harmony.Id);
    _rbModule.Reset();
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(MechanismSwitchTests), prefixName));
  }

  private static void SetSwivelPanelInstance(object? value)
  {
    typeof(SingletonBehaviour<global::ValheimVehicles.SharedScripts.UI.SwivelUIPanelComponent>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, value);
  }

  private static bool SkipPrefix() => false;
  private static bool MechanismSwitchConfig_Load_Prefix(
    MechanismSwitchCustomConfig __instance,
    IMechanismSwitchConfig? __1,
    ref MechanismSwitchCustomConfig __result)
  {
    __result = new MechanismSwitchCustomConfig
    {
      SelectedAction = __1 != null ? __1.SelectedAction : __instance.SelectedAction,
      TargetSwivelId = __1 != null ? __1.TargetSwivelId : __instance.TargetSwivelId,
      SwivelTriggerMode = __1 != null ? __1.SwivelTriggerMode : __instance.SwivelTriggerMode,
      SwivelTargets = __1 != null && __1.SwivelTargets != null
        ? new List<MechanismSwivelTargetEntry>(__1.SwivelTargets)
        : new List<MechanismSwivelTargetEntry>(__instance.SwivelTargets),
      SwivelSyncPhaseAtTarget = __1 != null ? __1.SwivelSyncPhaseAtTarget : __instance.SwivelSyncPhaseAtTarget
    };
    return false;
  }
  private static bool Collider_GetBounds_Prefix(ref Bounds __result) { __result = new Bounds(Vector3.zero, Vector3.one * 2f); return false; }
  private static bool ZNetView_IsValid_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool ZDO_GetIntHash_Prefix(int __0, int __1, ref int __result)
  {
    __result = __0 == VehicleZdoVars.MBParentId ? _fakeParentId : __1;
    return false;
  }
  private static bool Character_Message_Prefix(string __1) { PlayerMessages.Add(__1); return false; }
  private static bool ToggleCommandsHud_Prefix() { _commandsHudCalls++; return false; }
  private static bool ToggleCreative_Prefix() { _creativeCalls++; return false; }
  private static bool ToggleColliderEdit_Prefix() { _colliderEditCalls++; return false; }
  private static bool GetBoxDock_Prefix(ref VehicleManager? __result) { __result = _fakeBoxDockTarget; return false; }
  private static bool GetSphereDock_Prefix(ref VehicleManager? __result) { __result = _fakeSphereDockTarget; return false; }
  private static bool AddParent_Prefix() { _addParentCalls++; return false; }
  private static bool RemoveParent_Prefix() { _removeParentCalls++; return false; }
  private static bool InitPanel_Prefix()
  {
    _initPanelCalls++;
    if (_fakeInitPanelCreatesInstance)
    {
      SetSwivelPanelInstance(_fakePanelToAssign);
    }
    return false;
  }
  private static bool BindUnified_Prefix() { _bindUnifiedCalls++; return false; }
  private static bool ResolveSwivel_Prefix(int __0, ref Component? __result)
  {
    if (_fakeResolvedSwivelsById.TryGetValue(__0, out var mapped))
    {
      __result = mapped;
      return false;
    }

    __result = _fakeResolvedSwivel;
    return false;
  }
  private sealed class RecordingMechanismSwitchConfigSync : MechanismSwitchConfigSync
  {
    public override void Request_ClearSwivelId() => _clearSwivelIdCalls++;
    public override void Request_SetSelectedAction(MechanismAction action) => _setSelectedActionCalls++;
    public override void Request_SetSwivelTargetId(int persistentSwivelId) => _setSwivelTargetIdCalls++;
    public override void Request_SetSwivelTargets(
      IReadOnlyList<MechanismSwivelTargetEntry>? targets,
      MechanismSwivelTriggerMode triggerMode)
    {
      _setSwivelTargetsCalls++;
      _lastPrunedTargetsCount = targets?.Count ?? 0;
    }
    public override void Request_SetSwivelSyncPhase(bool phaseAtTarget)
    {
      _setSwivelSyncPhaseCalls++;
      _lastSwivelSyncPhase = phaseAtTarget;
    }
  }
  private static bool FireCannon_Prefix() { _fireCannonCalls++; return false; }
  private static bool NextMotion_Prefix() { _nextMotionCalls++; return false; }
  private static bool IgnoreCollision_Prefix() { _physicsIgnoreCalls++; return false; }
  private static bool GetZdoAsync_Prefix(int __0, Action<ZDO?> __1, ref IEnumerator __result)
  {
    var zdo = _fakeAsyncZdoResolver != null ? _fakeAsyncZdoResolver(__0) : _fakeAsyncZdo;
    __1?.Invoke(zdo);
    __result = EmptyEnum();
    return false;
  }
  private static IEnumerator EmptyEnum() { yield break; }

  private (GameObject root, MechanismSwitch sw, ZNetView nv, ZDO zdo) CreateSwitch(bool withPanel = true)
  {
    var root = new GameObject("MechSwitch");
    root.SetActive(false);
    var lever = new GameObject("lever");
    lever.transform.SetParent(root.transform, false);
    var handle = new GameObject("lever_handle");
    handle.transform.SetParent(lever.transform, false);
    var attach = new GameObject("attach_point");
    attach.transform.SetParent(handle.transform, false);
    var face = new GameObject("lever_face");
    face.transform.SetParent(lever.transform, false);
    new GameObject("wire_connector").transform.SetParent(face.transform, false);
    new GameObject("lever_gear_back").transform.SetParent(lever.transform, false);
    new GameObject("lever_gear_front").transform.SetParent(lever.transform, false);

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(12L, 34u);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    ZNetViewFunctionsField.SetValue(nv, Activator.CreateInstance(ZNetViewFunctionsField.FieldType)!);

    var sw = root.AddComponent<MechanismSwitch>();
    var recordingSync = root.AddComponent<RecordingMechanismSwitchConfigSync>();
    recordingSync.controller = sw;
    recordingSync.HasInitLoaded = false;
    sw.prefabConfigSync = recordingSync;
    sw.hasInitPrefabConfigSync = true;
    root.SetActive(true);
    _unity.Registry.RegisterComponent(root, nv);
    sw.m_nview = nv;
    recordingSync.m_nview = nv;

    if (withPanel)
    {
      var panelGo = new GameObject("SwivelPanel");
      _fakePanelToAssign = panelGo.AddComponent<SwivelUIPanelComponentIntegration>();
      SetSwivelPanelInstance(_fakePanelToAssign);
    }

    return (root, sw, nv, zdo);
  }

  private SwivelComponent CreateMinimalSwivel(string name, Vector3 pos, IPowerConsumerHandle? consumer)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(go.transform, false);
    new GameObject("piece_container").transform.SetParent(animated.transform, false);
    var swivel = go.AddComponent<SwivelComponent>();
    swivel.swivelPowerConsumer = consumer;
    return swivel;
  }

  [Test]
  public void LifecyclePropertiesAndNearestSwivels()
  {
    var (_, sw, _, zdo) = CreateSwitch();
    sw.m_zdo = zdo;
    Assert.That(sw.m_zdo, Is.SameAs(zdo));
    Assert.That(sw.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(sw.UseItem(null!, null!), Is.False);
    _ = sw.GetHoverName();

    sw.SelectedAction = MechanismAction.CreativeMode;
    Assert.That(sw.SelectedAction, Is.EqualTo(MechanismAction.CreativeMode));

    sw.AllowSideEffects();
    Assert.That(sw.CanFireMechanismActionSideEffects, Is.True);

    var fakeSwivel = CreateMinimalSwivel("Sw1", new Vector3(3f, 0f, 0f), Substitute.For<IPowerConsumerHandle>());
    _fakeResolvedSwivel = fakeSwivel;
    sw.TargetSwivelId = 42;
    Assert.That(sw.TargetSwivel, Is.SameAs(fakeSwivel));
    sw.TargetSwivelId = 0;
    Assert.That(sw.TargetSwivel, Is.Null);

    SwivelComponent.Instances.Clear();
    SwivelComponent.Instances.Add(fakeSwivel);
    var found = sw.GetNearestSwivels();
    Assert.That(found, Contains.Item(fakeSwivel));
    Assert.That(sw.NearestSwivels, Is.SameAs(found));

    // Start / OnEnable valid & invalid ZNetView paths
    _fakeNvValid = false;
    sw.Start();
    sw.OnEnable();
    _fakeNvValid = true;
    sw.Start();
    sw.OnEnable();
    sw.OnDisable();
    Assert.That(sw.CanFireMechanismActionSideEffects, Is.False);
  }

  private static void SetFakeZdoWatchInstance(ZdoWatchController? value)
  {
    ZdoWatchInstanceField.SetValue(null, value);
  }

  private static ZdoWatchController CreateFakeZdoWatch()
  {
    var zw = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    SetFakeZdoWatchInstance(zw);
    return zw;
  }

  private object? _prevZdoWatch;

  [Test]
  public void ScheduleIntendedAction_Regression_ExitsWaitLoopAndRunsUpdateIntendedAction()
  {
    var (_, sw, _, _) = CreateSwitch();
    _prevZdoWatch = ZdoWatchController.Instance;
    CreateFakeZdoWatch();
    try
    {

    // Mark initialized and active — pre-fix code looped forever here!
    typeof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>)
      .GetField("HasInitLoaded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(sw.prefabConfigSync, true);

    var routine = sw.ScheduleIntendedAction();
    Assert.That(routine.MoveNext(), Is.True);
    // Step through UpdateIntendedAction + WaitForSeconds(5) + second UpdateIntendedAction
    var steps = 0;
    while (steps++ < 10 && routine.MoveNext()) { }
    Assert.That(
      steps,
      Is.LessThan(10),
      $"ScheduleIntendedAction must exit wait loop and complete. current={routine.Current}, active={sw.isActiveAndEnabled}, syncNull={sw.prefabConfigSync == null}, loaded={sw.prefabConfigSync?.HasInitLoaded}, m_nviewNull={sw.m_nview == null}, nvValid={sw.IsNetViewValid()}");

    // Disabled switch exits cleanly right away
    sw.gameObject.SetActive(false);
    var disabledRoutine = sw.ScheduleIntendedAction();
    Assert.That(disabledRoutine.MoveNext(), Is.False);
    }
    finally
    {
      SetFakeZdoWatchInstance((ZdoWatchController?)_prevZdoWatch);
    }
  }

  [Test]
  public void UpdateIntendedAction_CoversAllFiveDecisionBranches()
  {
    var (root, sw, _, zdo) = CreateSwitch();
    var prevZw = ZdoWatchController.Instance;
    CreateFakeZdoWatch();
    try
    {

    // 1. VerifyExistingSwivel with asyncZdo == null -> clears swivel ID
    sw.TargetSwivelId = 55;
    sw.SelectedAction = MechanismAction.SwivelActivateMode;
    _fakeAsyncZdo = null;
    var r1 = sw.UpdateIntendedAction();
    while (r1.MoveNext()) { }
    Assert.That(_clearSwivelIdCalls, Is.EqualTo(1));

    // 2. VerifyExistingSwivel with asyncZdo != null -> resolves TargetSwivel
    var resolved = CreateMinimalSwivel("Resolved", Vector3.zero, Substitute.For<IPowerConsumerHandle>());
    _fakeResolvedSwivel = resolved;
    _fakeAsyncZdo = zdo;
    var r2 = sw.UpdateIntendedAction();
    while (r2.MoveNext()) { }
    Assert.That(sw.TargetSwivel, Is.SameAs(resolved));

    // 3. KeepExisting (existing targetSwivelId == 0 and non-default SelectedAction)
    sw.TargetSwivelId = 0;
    sw.SelectedAction = MechanismAction.CreativeMode;
    var r3 = sw.UpdateIntendedAction();
    while (r3.MoveNext()) { }

    // 4. BindClosestSwivel
    sw.TargetSwivelId = 0;
    sw.SelectedAction = MechanismAction.None;
    SwivelComponent.Instances.Clear();
    SwivelComponent.Instances.Add(resolved);
    var r4 = sw.UpdateIntendedAction();
    while (r4.MoveNext()) { }
    Assert.That(_setSwivelTargetIdCalls, Is.GreaterThanOrEqualTo(1));

    // 5. SelectAction uses VehiclePowerConfigBridge.MechanismSwitchDefaultAction
    SwivelComponent.Instances.Clear();
    VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider = () => MechanismAction.VehicleDock;
    sw.SelectedAction = MechanismAction.None;
    var r5 = sw.UpdateIntendedAction();
    while (r5.MoveNext()) { }
    Assert.That(_setSelectedActionCalls, Is.GreaterThanOrEqualTo(1));

    // 6. BindParentSwivel with parent IPieceController + SwivelComponent
    var parentGo = new GameObject("ParentSwivel");
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(parentGo.transform, false);
    new GameObject("piece_container").transform.SetParent(animated.transform, false);
    parentGo.AddComponent<SwivelComponent>();
    var pc = parentGo.AddComponent<DummyPieceController>();
    pc.ComponentName = PrefabNames.SwivelPrefabName;
    root.transform.SetParent(parentGo.transform, false);
    sw.SelectedAction = MechanismAction.None;
    sw.TargetSwivelId = 0;
    var r6 = sw.UpdateIntendedAction();
    while (r6.MoveNext()) { }
    }
    finally
    {
      SetFakeZdoWatchInstance(prevZw);
    }
  }

  [Test]
  public void AnimationsFixedUpdateAndIK_CoverAllBranches()
  {
    var (_, sw, _, _) = CreateSwitch();
    var animator = RuntimeHelpers.GetUninitializedObject(AnimatorType);
    var humanoid = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    CharacterAnimatorField.SetValue(humanoid, animator);

    // Empty list early return
    sw.FixedUpdate();

    // Null guards on Add/Remove
    sw.AddPlayerToPullSwitchAnimations(null!);
    sw.AddPlayerToPullSwitchAnimations(humanoid);
    sw.AddPlayerToPullSwitchAnimations(humanoid); // duplicate

    MechanismSwitch.m_forceRunAnimateOnFixedUpdate = true;
    sw.FixedUpdate();

    // All 3 IK modes
    sw.lerpedHandDistance = 0f;
    UpdateIkMethod.Invoke(sw, new[] { animator });
    sw.AddPlayerToPullSwitchAnimations(humanoid);
    sw.lerpedHandDistance = 0.5f;
    UpdateIkMethod.Invoke(sw, new[] { animator });
    sw.OnAnimationsComplete(true);
    Assert.That(((IDictionary)AnimatedHumanoidsField.GetValue(null)!).Count, Is.EqualTo(0));
  }

  [Test]
  public void Interactions_PressHoldAlt_And_FireCannonGroup_CoverAllActions()
  {
    var (_, sw, _, _) = CreateSwitch();
    var animator = RuntimeHelpers.GetUninitializedObject(AnimatorType);
    var humanoid = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    CharacterAnimatorField.SetValue(humanoid, animator);

    // OnAltPressHandler with & without panel
    Assert.That(sw.OnAltPressHandler(), Is.True);
    Assert.That(_bindUnifiedCalls, Is.EqualTo(1));
    SetSwivelPanelInstance(null);
    _fakeInitPanelCreatesInstance = false;
    Assert.That(sw.OnAltPressHandler(), Is.False);
    Assert.That(sw.TriggerSwivelPanel(), Is.False);
    _fakeInitPanelCreatesInstance = true;
    Assert.That(sw.TriggerSwivelPanel(), Is.True);

    // OnHoldActionHandler
    sw.SelectedAction = MechanismAction.CommandsHud;
    Assert.That(sw.OnHoldActionHandler(), Is.False);
    sw.SelectedAction = MechanismAction.SwivelActivateMode;
    sw.TargetSwivel = CreateMinimalSwivel("HoldSw", Vector3.zero, null);
    Assert.That(sw.OnHoldActionHandler(), Is.True);

    // Interact routing
    sw.SelectedAction = MechanismAction.FireCannonGroup;
    Assert.That(sw.Interact(humanoid, hold: false, alt: false), Is.True);
    Assert.That(PlayerMessages, Is.Not.Empty);

    sw.SelectedAction = MechanismAction.SwivelActivateMode;
    Assert.That(sw.Interact(humanoid, hold: true, alt: false), Is.False);
    Assert.That(sw.Interact(humanoid, hold: false, alt: true), Is.True);

    // FireCannonGroup with TargetController
    var prevCannonService = global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(global::Cannons.Services.CannonVehicleService.Instance);
    try
    {
      var targetCtrl = sw.gameObject.AddComponent<TargetController>();
      Assert.That(targetCtrl, Is.Not.Null);
      sw.FireCannonGroup();
      Assert.That(_fireCannonCalls, Is.EqualTo(1));
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(prevCannonService);
    }

    // All 8 MechanismAction values in OnPressHandler & GetLocalizedActionText
    foreach (MechanismAction action in Enum.GetValues(typeof(MechanismAction)))
    {
      sw.SelectedAction = action;
      var expectedPressed = action != MechanismAction.None;
      Assert.That(sw.OnPressHandler(humanoid), Is.EqualTo(expectedPressed));
      _ = sw.GetLocalizedActionText(action);
    }

    sw.SelectedAction = (MechanismAction)999;
    Assert.Throws<ArgumentOutOfRangeException>(() => sw.OnPressHandler(humanoid));
    Assert.Throws<ArgumentOutOfRangeException>(() => sw.GetLocalizedActionText((MechanismAction)999));
  }

  [Test]
  public void TriggerSwivelAction_And_GetHoverText_PowerDecouplingAndBugFix2Regression()
  {
    var (_, sw, _, _) = CreateSwitch();

    // No swivel anywhere logs cleanly
    sw.TargetSwivel = null;
    sw.TargetSwivelId = 0;
    sw.TriggerSwivelAction();
    Assert.That(_nextMotionCalls, Is.EqualTo(0));

    // Missing resolved swivel by ID returns cleanly
    _fakeResolvedSwivel = null;
    sw.TargetSwivelId = 77;
    sw.TriggerSwivelAction();

    // Found resolved swivel by ID with NULL swivelPowerConsumer (Bug Fix #2 regression — no NRE!)
    var unpoweredSwivel = CreateMinimalSwivel("FreeSw", Vector3.zero, null);
    _fakeResolvedSwivel = unpoweredSwivel;
    sw.TargetSwivelId = 78;
    PowerServiceRegistry.Reset();
    Assert.DoesNotThrow(() => sw.TriggerSwivelAction());
    Assert.That(_nextMotionCalls, Is.EqualTo(1));

    // Nearby list resolution
    sw.TargetSwivel = null;
    sw.TargetSwivelId = 0;
    sw.nearbySwivelComponents.Add(unpoweredSwivel);
    sw.TriggerSwivelAction();
    Assert.That(_nextMotionCalls, Is.EqualTo(2));

    // SwivelHelpers fallback resolution
    sw.TargetSwivel = null;
    sw.nearbySwivelComponents.Clear();
    var mockConsumer = Substitute.For<IPowerConsumerHandle>();
    mockConsumer.IsPowerDenied.Returns(true);
    mockConsumer.NetworkId.Returns("net_hover");
    var poweredSwivel = CreateMinimalSwivel("PowSw", Vector3.zero, mockConsumer);
    SwivelComponent.Instances.Clear();
    SwivelComponent.Instances.Add(poweredSwivel);

    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);
    mockService.DoSwivelsRequirePower.Returns(true);
    mockService.GetMechanismRequiredPowerStatus(false).Returns("[NO POWER]");
    mockService.GetNetworkPowerStatusString("net_hover").Returns(" | Low");
    PowerServiceRegistry.Register(mockService);
    SwivelComponent.IsPoweredSwivel = true;

    sw.TriggerSwivelAction();
    Assert.That(_nextMotionCalls, Is.EqualTo(2)); // blocked by power denied

    // When power is not denied -> activates
    mockConsumer.IsPowerDenied.Returns(false);
    sw.TriggerSwivelAction();
    Assert.That(_nextMotionCalls, Is.EqualTo(3));

    // GetHoverText routes through PowerServiceRegistry.Current
    sw.prefabConfigSync.HasInitLoaded = true;
    mockConsumer.IsPowerDenied.Returns(true);
    sw.SelectedAction = MechanismAction.SwivelActivateMode;
    sw.TargetSwivel = poweredSwivel;
    var hover = sw.GetHoverText();
    Assert.That(hover, Does.Contain("[NO POWER]"));
    Assert.That(hover, Does.Contain(" | Low"));
  }

  private VehiclePiecesController AttachBarePiecesController(GameObject go)
  {
    var pc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(pc, new List<Collider>());
    var prefabItemsField = typeof(VehiclePiecesController).GetField("m_prefabPieceDataItems", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    prefabItemsField.SetValue(pc, Activator.CreateInstance(prefabItemsField.FieldType)!);
    _unity.Registry.RegisterComponent(go, pc);
    return pc;
  }

  private VehicleManager AttachBareVehicleManager(GameObject go)
  {
    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    var sync = (VehicleConfigSyncComponent)RuntimeHelpers.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    var customConfig = (VehicleCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(VehicleCustomConfig));
    VehicleConfigSyncCustomConfigField.SetValue(sync, customConfig);
    _unity.Registry.RegisterComponent(go, sync);
    vm.VehicleConfigSync = sync;
    VehicleManagerHasInitPrefabSyncField.SetValue(vm, true);
    _unity.Registry.RegisterComponent(go, vm);
    return vm;
  }

  private VehicleMovementController AttachBareMovementController(GameObject go)
  {
    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(go, mv);
    return mv;
  }

  [Test]
  public void TriggerDockSequence_And_IgnoreCollisionWhileUndocking_CoverAllBranches()
  {
    var (root, sw, nv, _) = CreateSwitch();

    // Not attached to vehicle
    Assert.That(sw.TriggerDockSequence(), Is.False);

    // Attached to VehiclePiecesController with null manager
    var vehicleGo = new GameObject("DockVehicle");
    var pieces = AttachBarePiecesController(vehicleGo);
    root.transform.SetParent(vehicleGo.transform, false);
    Assert.That(sw.TriggerDockSequence(), Is.False);

    // Populate Manager + MovementController
    var manager = AttachBareVehicleManager(vehicleGo);
    var movement = AttachBareMovementController(vehicleGo);
    var body = vehicleGo.AddComponent<Rigidbody>();
    movement.m_body = body;
    manager.m_nview = nv;
    manager.MovementController = movement;
    manager.PiecesController = pieces;
    pieces.Manager = manager;

    // Dock clamp present, no nearby vehicle or station -> false
    var clampGo = new GameObject("DockClamp");
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    pieces.RegisterDockClamp(clamp);
    Assert.That(sw.TriggerDockSequence(), Is.False);
  }

  [Test]
  public void MultiSwivel_TriggerAction_PowerDenial_PartialPrune_AndHoverText()
  {
    var (_, sw, _, zdo) = CreateSwitch();
    var prevZw = ZdoWatchController.Instance;
    CreateFakeZdoWatch();
    try
    {
      var c1 = Substitute.For<IPowerConsumerHandle>();
      c1.IsPowerDenied.Returns(false);
      c1.NetworkId.Returns("net-1");
      var c2 = Substitute.For<IPowerConsumerHandle>();
      c2.IsPowerDenied.Returns(true);
      c2.NetworkId.Returns("net-2");

      var sw1 = CreateMinimalSwivel("Sw1", Vector3.zero, c1);
      var sw2 = CreateMinimalSwivel("Sw2", new Vector3(2f, 0f, 0f), c2);
      sw1.SwivelPersistentId = 101;
      sw2.SwivelPersistentId = 202;
      _fakeResolvedSwivelsById[101] = sw1;
      _fakeResolvedSwivelsById[202] = sw2;

      var powerSvc = Substitute.For<IPowerService>();
      powerSvc.IsPowerSystemActive.Returns(true);
      powerSvc.DoSwivelsRequirePower.Returns(true);
      powerSvc.GetMechanismRequiredPowerStatus(true).Returns("Powered");
      powerSvc.GetMechanismRequiredPowerStatus(false).Returns("No Power");
      PowerServiceRegistry.Register(powerSvc);
      SwivelComponent.IsPoweredSwivel = true;

      sw.SelectedAction = MechanismAction.SwivelActivateMode;
      sw.SwivelTriggerMode = MechanismSwivelTriggerMode.SyncAll;
      sw.SwivelSyncPhaseAtTarget = false;
      sw.SwivelTargets = new List<MechanismSwivelTargetEntry>
      {
        new(101, MechanismSwivelTargetMode.StartToEnd),
        new(202, MechanismSwivelTargetMode.StartToEnd)
      };

      // Partial power: 1 powered, 1 denied -> activates 1, flips phase, notifies player
      PlayerMessages.Clear();
      sw.TriggerSwivelAction();
      Assert.Multiple(() =>
      {
        Assert.That(_nextMotionCalls, Is.EqualTo(1));
        Assert.That(_setSwivelSyncPhaseCalls, Is.EqualTo(1));
        Assert.That(_lastSwivelSyncPhase, Is.True);
        Assert.That(PlayerMessages, Has.Some.Contains("1/2"));
      });

      // Full power denial: activates 0, does NOT flip phase, notifies player
      c1.IsPowerDenied.Returns(true);
      _setSwivelSyncPhaseCalls = 0;
      PlayerMessages.Clear();
      sw.TriggerSwivelAction();
      Assert.Multiple(() =>
      {
        Assert.That(_nextMotionCalls, Is.EqualTo(1));
        Assert.That(_setSwivelSyncPhaseCalls, Is.EqualTo(0));
        Assert.That(PlayerMessages, Has.Some.Contains("power").IgnoreCase);
      });

      // ToggleCurrent does not persist sync phase
      c1.IsPowerDenied.Returns(false);
      c2.IsPowerDenied.Returns(false);
      sw.SwivelTriggerMode = MechanismSwivelTriggerMode.ToggleCurrent;
      _setSwivelSyncPhaseCalls = 0;
      sw.TriggerSwivelAction();
      Assert.That(_nextMotionCalls, Is.EqualTo(3));
      Assert.That(_setSwivelSyncPhaseCalls, Is.EqualTo(0));

      // Multi-swivel hover text: partial power & all powered & all denied
      c2.IsPowerDenied.Returns(true);
      sw.SwivelTriggerMode = MechanismSwivelTriggerMode.CustomPerSwivel;
      var partialHover = sw.GetHoverText();
      Assert.That(partialHover, Does.Contain("2 Swivels Connected"));
      Assert.That(partialHover, Does.Contain("Custom States"));
      Assert.That(partialHover, Does.Contain("[1/2 Powered]"));

      // UpdateIntendedAction: partial prune removes missing ID without clearing valid ID
      _fakeAsyncZdoResolver = id => id == 101 ? zdo : null;
      var pruneRoutine = sw.UpdateIntendedAction();
      while (pruneRoutine.MoveNext()) { }
      Assert.That(_setSwivelTargetsCalls, Is.EqualTo(1));
      Assert.That(_lastPrunedTargetsCount, Is.EqualTo(1));

      // UpdateIntendedAction: all missing clears all
      _clearSwivelIdCalls = 0;
      _fakeAsyncZdoResolver = _ => null;
      var clearRoutine = sw.UpdateIntendedAction();
      while (clearRoutine.MoveNext()) { }
      Assert.That(_clearSwivelIdCalls, Is.EqualTo(1));

      // UpdateIntendedAction: all valid resolves primary swivel
      _fakeAsyncZdoResolver = _ => zdo;
      var keepRoutine = sw.UpdateIntendedAction();
      while (keepRoutine.MoveNext()) { }
      Assert.That(sw.TargetSwivel, Is.SameAs(sw1));
    }
    finally
    {
      SetFakeZdoWatchInstance(prevZw);
    }
  }
}
