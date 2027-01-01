using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using Newtonsoft.Json;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI;
using ZdoWatcher;
using Object = UnityEngine.Object;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleStorageControllerTests
{
  private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

  private string _tempConfigPath = null!;
  private UnityTestHarness _unity = null!;
  private Harmony? _harmony;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_storage_prefab_cfg_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    if (PrefabConfig.VehicleLandMaxTreadWidth == null)
    {
      new PrefabConfig().OnBindConfig(cfg);
    }
    if (PhysicsConfig.VehicleCenterOfMassOffset == null)
    {
      new PhysicsConfig().OnBindConfig(cfg);
    }
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    try
    {
      if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    }
    catch
    {
      // Best-effort cleanup
    }
  }
  private string _tempDir = null!;
  private string _prevSavedFolder = null!;
  private string _prevSelectedVehicle = null!;
  private SpawnVehicleTypeOverride _prevSpawnType;
  private Player? _prevLocalPlayer;
  private TMP_Dropdown? _prevVehicleSelectDropdown;
  private bool _prevCanInitHullPiece;
  private object? _prevZNetScene;
  private object? _prevPrefabManager;
  private object? _prevZdoWatchController;

  // Test hook state
  private static VehicleManager? _nearestVehicle;
  private static bool _canRunCheatCommand = true;
  private static string _playerName = "TestViking";
  private static int _terrainMask = 1 << 11;
  private static bool _raycastHitSuccess = true;
  private static Vector3 _raycastHitPoint = new(0f, 5f, 0f);
  private static Dictionary<string, GameObject> _prefabsByName = new(StringComparer.Ordinal);
  private static Dictionary<int, GameObject> _prefabsByHash = new();
  private static Func<Object, Vector3, Quaternion, Transform?, GameObject?>? _customInstantiate;
  private static int _nextPersistentId = 5000;
  private static Dictionary<ZDO, int> _zdoPersistentIds = new();

  // Captured side effects
  private static List<GameObject> _addedVehiclePieces = new();
  private static List<(SwivelComponentBridge Swivel, GameObject Piece)> _addedSwivelPieces = new();
  private static int _activatePendingCalls;
  private static int _destroyedZNetViews;
  private static int _sailApplyCalls;
  private static int _sailSaveCalls;
  private static int _swivelSyncSaveCalls;
  private static int _swivelSyncLoadCalls;
  private static int _waitForZNetViewCalls;
  private static List<List<RopeAttachmentTarget>> _appliedRopes = new();
  private static List<RopeAttachmentTarget> _stubRopeTargets = new();
  private static List<(MechanismSwitch Switch, StoredMechanismSwitchData? Data, int OldId)> _restoredSwitches = new();
  private static List<string> _dropdownOptions = new();
  private static string _dropdownCaption = "";
  private static int _dropdownValue;
  private static bool _throwOnAddNewPiece;
  private static string? _throwOnAddNewPiecePrefabName;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _prevSavedFolder = VehicleStorageController.SavedVehiclesFolderPath;
    _prevSelectedVehicle = VehicleStorageController.SelectedVehicle;
    _prevSpawnType = VehicleStorageController.SelectedSpawnVehicleType;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevVehicleSelectDropdown = VehicleGui.VehicleSelectDropdown;
    _prevCanInitHullPiece = VehicleManager.CanInitHullPiece;
    _prevZNetScene = GetStaticFieldOrProp(typeof(ZNetScene), "s_instance", "m_instance");
    _prevPrefabManager = GetStaticFieldOrProp(typeof(PrefabManager), "_instance", "m_instance", "Instance");
    _prevZdoWatchController = GetStaticFieldOrProp(typeof(ZdoWatchController), "_instance", "m_instance", "Instance");

    _tempDir = Path.Combine(Path.GetTempPath(), $"VV_StorageTests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    VehicleStorageController.SavedVehiclesFolderPath = _tempDir;
    VehicleStorageController.SelectedVehicle = "";
    VehicleStorageController.SetSpawnVehicleTypeOverride(0);
    Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(VehicleTools.Services.ToolsService.Instance);
    VehicleGui.VehicleSelectDropdown = null!;
    Player.m_localPlayer = null!;

    ResetHookState();

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclestorage.{Guid.NewGuid():N}");

    // Patch Unity / Valheim / Jotunn integration boundaries
    PatchStrip(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      nameof(LayerMask_GetMask));

    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.Raycast),
        new[]
        {
          typeof(Vector3),
          typeof(Vector3),
          typeof(RaycastHit).MakeByRefType(),
          typeof(float),
          typeof(int),
          typeof(QueryTriggerInteraction)
        }),
      nameof(Physics_Raycast));

    PatchPrefix(
      AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.GetNearestVehicleManager)),
      nameof(VehicleCommands_GetNearestVehicleManager));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.CanRunCheatCommand)),
      nameof(VehicleCommands_CanRunCheatCommand));
    PatchPrefix(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      nameof(Player_GetPlayerName));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }),
      nameof(PrefabManager_GetPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(int) }),
      nameof(ZNetScene_GetPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Destroy)),
      nameof(ZNetView_Destroy));
    PatchPrefix(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }),
      nameof(ZDO_GetInt_PersistentId));
    PatchPrefix(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }),
      nameof(ZDO_SetInt_PersistentId));

    // Patch Instantiate overloads used by VehicleStorageController
    var instantiatePosRot = typeof(Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
      .FirstOrDefault(m => m.Name == nameof(Object.Instantiate) && !m.IsGenericMethod &&
                           m.GetParameters().Length == 3 &&
                           m.GetParameters()[0].ParameterType == typeof(Object) &&
                           m.GetParameters()[1].ParameterType == typeof(Vector3) &&
                           m.GetParameters()[2].ParameterType == typeof(Quaternion));
    if (instantiatePosRot != null)
    {
      PatchPrefix(instantiatePosRot, nameof(Object_Instantiate_PosRot));
    }

    var instantiatePosRotParent = typeof(Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
      .FirstOrDefault(m => m.Name == nameof(Object.Instantiate) && !m.IsGenericMethod &&
                           m.GetParameters().Length == 4 &&
                           m.GetParameters()[0].ParameterType == typeof(Object) &&
                           m.GetParameters()[1].ParameterType == typeof(Vector3) &&
                           m.GetParameters()[2].ParameterType == typeof(Quaternion) &&
                           m.GetParameters()[3].ParameterType == typeof(Transform));
    if (instantiatePosRotParent != null)
    {
      PatchPrefix(instantiatePosRotParent, nameof(Object_Instantiate_PosRotParent));
    }

    // Patch non-generic Internal_InstantiateSingle / Internal_InstantiateSingleWithParent (avoids .NET 8 generic Harmony ABI issues)
    var internalInstantiate = typeof(Object).GetMethod("Internal_InstantiateSingle", AnyMember);
    if (internalInstantiate != null)
    {
      PatchStrip(internalInstantiate, nameof(Object_InternalInstantiateSingle));
    }

    var internalInstantiateParent = typeof(Object).GetMethod("Internal_InstantiateSingleWithParent", AnyMember);
    if (internalInstantiateParent != null)
    {
      PatchStrip(internalInstantiateParent, nameof(Object_InternalInstantiateSingleWithParent));
    }

    // Patch component/controller hooks so we test VehicleStorageController's real orchestration without full Valheim world bootstrap
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddNewPiece), new[] { typeof(GameObject) }),
      nameof(PiecesController_AddNewPiece));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartActivatePendingPieces)),
      nameof(PiecesController_StartActivatePendingPieces));
    PatchPrefix(
      AccessTools.Method(typeof(SwivelComponentBridge), nameof(SwivelComponentBridge.AddNewPiece), new[] { typeof(GameObject) }),
      nameof(Swivel_AddNewPiece));
    PatchPrefix(
      AccessTools.Method(
        typeof(ValheimExtensions),
        nameof(ValheimExtensions.WaitForZNetView),
        new[] { typeof(MonoBehaviour), typeof(Action<ZNetView>), typeof(float), typeof(bool) }),
      nameof(Swivel_WaitForZNetView));
    PatchPrefix(
      AccessTools.Method(typeof(SwivelComponentBridge), nameof(SwivelComponentBridge.GetPersistentId)),
      nameof(Swivel_GetPersistentId));
    PatchPrefix(
      AccessTools.Method(typeof(SwivelCustomConfig), nameof(SwivelCustomConfig.ApplyTo)),
      nameof(SkipMethod));
    var swivelConfigSyncBase = typeof(SwivelConfigSync).BaseType!;
    foreach (var saveMethod in swivelConfigSyncBase.GetMethods(AnyMember).Where(m => m.Name == "Save"))
    {
      PatchPrefix(saveMethod, nameof(PrefabConfigSync_Save));
    }
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.ApplyLoadedSailData)),
      nameof(SailComponent_ApplyLoadedSailData));
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.SaveZdo)),
      nameof(SailComponent_SaveZdo));
    PatchPrefix(
      AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.GetSerializedRopeTargets)),
      nameof(RopeAnchor_GetSerializedRopeTargets));
    PatchPrefix(
      AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.ApplySerializedRopes)),
      nameof(RopeAnchor_ApplySerializedRopes));
    PatchPrefix(
      AccessTools.Method(
        typeof(StoredMechanismSwitchDataSerializer),
        nameof(StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches),
        new[]
        {
          typeof(IReadOnlyList<(MechanismSwitch, StoredMechanismSwitchData?, int)>),
          typeof(IReadOnlyDictionary<int, int>),
          typeof(IReadOnlyDictionary<int, global::ValheimVehicles.Interfaces.ISwivelController>),
          typeof(IReadOnlyDictionary<int, int>)
        }),
      nameof(SwitchSerializer_RestorePending));
    PatchPrefix(
      AccessTools.Method(typeof(TMP_Dropdown), nameof(TMP_Dropdown.ClearOptions)),
      nameof(Dropdown_ClearOptions));
    PatchPrefix(
      AccessTools.Method(typeof(DropdownHelpers), nameof(DropdownHelpers.SetupOptionsAndSelectFirst)),
      nameof(DropdownHelpers_SetupOptionsAndSelectFirst));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);

    VehicleStorageController.SavedVehiclesFolderPath = _prevSavedFolder;
    VehicleStorageController.SelectedVehicle = _prevSelectedVehicle;
    VehicleStorageController.SetSpawnVehicleTypeOverride((int)_prevSpawnType);
    Player.m_localPlayer = _prevLocalPlayer!;
    VehicleGui.VehicleSelectDropdown = _prevVehicleSelectDropdown!;
    VehicleManager.CanInitHullPiece = _prevCanInitHullPiece;
    SetStaticFieldOrProp(typeof(ZNetScene), _prevZNetScene, "s_instance", "m_instance");
    SetStaticFieldOrProp(typeof(PrefabManager), _prevPrefabManager, "_instance", "m_instance", "Instance");
    SetStaticFieldOrProp(typeof(ZdoWatchController), _prevZdoWatchController, "_instance", "m_instance", "Instance");

    ResetHookState();
    Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Reset();
    _unity.Dispose();

    try
    {
      if (Directory.Exists(_tempDir))
      {
        Directory.Delete(_tempDir, recursive: true);
      }
    }
    catch
    {
      // Best-effort cleanup
    }
  }

  private static void ResetHookState()
  {
    _nearestVehicle = null;
    _canRunCheatCommand = true;
    _playerName = "TestViking";
    _terrainMask = 1 << 11;
    _raycastHitSuccess = true;
    _raycastHitPoint = new Vector3(0f, 5f, 0f);
    _prefabsByName.Clear();
    _prefabsByHash.Clear();
    _customInstantiate = null;
    _nextPersistentId = 5000;
    _zdoPersistentIds.Clear();
    _addedVehiclePieces.Clear();
    _addedSwivelPieces.Clear();
    _activatePendingCalls = 0;
    _destroyedZNetViews = 0;
    _sailApplyCalls = 0;
    _sailSaveCalls = 0;
    _swivelSyncSaveCalls = 0;
    _swivelSyncLoadCalls = 0;
    _waitForZNetViewCalls = 0;
    _appliedRopes.Clear();
    _stubRopeTargets.Clear();
    _restoredSwitches.Clear();
    _dropdownOptions.Clear();
    _dropdownCaption = "";
    _dropdownValue = -1;
    _throwOnAddNewPiece = false;
    _throwOnAddNewPiecePrefabName = null;
  }

  #region Harmony Helpers & Stubs

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleStorageControllerTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleStorageControllerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleStorageControllerTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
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

  private static bool SkipMethod() => false;

  private static bool LayerMask_GetMask(string[] layerNames, ref int __result)
  {
    __result = _terrainMask;
    return false;
  }

  private static bool Physics_Raycast(
    Vector3 origin,
    Vector3 direction,
    out RaycastHit hitInfo,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref bool __result)
  {
    hitInfo = default;
    if (_raycastHitSuccess)
    {
      hitInfo.point = _raycastHitPoint;
      __result = true;
    }
    else
    {
      __result = false;
    }
    return false;
  }

  private static bool VehicleCommands_GetNearestVehicleManager(ref VehicleManager? __result)
  {
    __result = _nearestVehicle;
    return false;
  }

  private static bool VehicleCommands_CanRunCheatCommand(ref bool __result)
  {
    __result = _canRunCheatCommand;
    return false;
  }

  private static bool Player_GetPlayerName(ref string __result)
  {
    __result = _playerName;
    return false;
  }

  private static bool PrefabManager_GetPrefab(string name, ref GameObject? __result)
  {
    _prefabsByName.TryGetValue(name, out __result);
    return false;
  }

  private static bool ZNetScene_GetPrefab(int hash, ref GameObject? __result)
  {
    _prefabsByHash.TryGetValue(hash, out __result);
    return false;
  }

  private static bool ZNetView_Destroy()
  {
    _destroyedZNetViews++;
    return false;
  }

  private static bool ZDO_GetInt_PersistentId(ZDO __instance, int __0, int __1, ref int __result)
  {
    if (__0 == global::ZdoWatcher.ZdoVarController.PersistentUidHash)
    {
      __result = __instance != null && _zdoPersistentIds.TryGetValue(__instance, out var id) ? id : __1;
      return false;
    }
    return true;
  }

  private static bool ZDO_SetInt_PersistentId(ZDO __instance, int __0, int __1, bool __2)
  {
    if (__0 == global::ZdoWatcher.ZdoVarController.PersistentUidHash && __instance != null)
    {
      _zdoPersistentIds[__instance] = __1;
      return false;
    }
    return true;
  }

  private static bool Object_Instantiate_PosRot(Object original, Vector3 position, Quaternion rotation, ref Object? __result)
  {
    if (_customInstantiate != null)
    {
      __result = _customInstantiate(original, position, rotation, null);
      return false;
    }
    __result = ClonePrefabGameObject(original as GameObject, position, rotation, null);
    return false;
  }

  private static bool Object_Instantiate_PosRotParent(Object original, Vector3 position, Quaternion rotation, Transform? parent, ref Object? __result)
  {
    if (_customInstantiate != null)
    {
      __result = _customInstantiate(original, position, rotation, parent);
      return false;
    }
    __result = ClonePrefabGameObject(original as GameObject, position, rotation, parent);
    return false;
  }

  private static bool Object_InternalInstantiateSingle(Object data, Vector3 pos, Quaternion rot, ref Object? __result)
  {
    if (_customInstantiate != null)
    {
      __result = _customInstantiate(data, pos, rot, null);
      return false;
    }
    __result = ClonePrefabGameObject(data as GameObject, pos, rot, null);
    return false;
  }

  private static bool Object_InternalInstantiateSingleWithParent(Object data, Transform parent, Vector3 pos, Quaternion rot, ref Object? __result)
  {
    if (_customInstantiate != null)
    {
      __result = _customInstantiate(data, pos, rot, parent);
      return false;
    }
    __result = ClonePrefabGameObject(data as GameObject, pos, rot, parent);
    return false;
  }

  private static GameObject? ClonePrefabGameObject(GameObject? original, Vector3 position, Quaternion rotation, Transform? parent)
  {
    if (original == null) return null;

    var clone = new GameObject(original.name);
    clone.transform.position = position;
    clone.transform.rotation = rotation;
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays: true);
    }

    // Clone known test components attached to the prefab
    var origVm = original.GetComponent<VehicleManager>();
    if (origVm != null)
    {
      var vm = CreateUninitialized<VehicleManager>(clone);
      vm.vehicleVariant = origVm.vehicleVariant;
      if (origVm.PiecesController != null)
      {
        var pc = CreateUninitialized<VehiclePiecesController>(clone);
        pc.m_pieces = new List<ZNetView>();
        vm.PiecesController = pc;
      }
    }

    var origNv = original.GetComponent<ZNetView>();
    ZNetView? clonedNv = null;
    if (origNv != null)
    {
      clonedNv = AttachZNetView(clone, origNv.GetZDO() != null ? CreateValidZdo() : null);
    }

    var origSwivel = original.GetComponent<SwivelComponentBridge>();
    if (origSwivel != null)
    {
      var sw = CreateUninitialized<SwivelComponentBridge>(clone);
      var sync = CreateUninitialized<SwivelConfigSync>(clone);
      typeof(SwivelConfigSync).BaseType!
        .GetField("_customConfig", AnyMember)!
        .SetValue(sync, new SwivelCustomConfig());
      sw.prefabConfigSync = sync;
      sw.m_nview = origSwivel.m_nview != null ? clonedNv : null;
    }

    var origSail = original.GetComponent<SailComponent>();
    if (origSail != null)
    {
      var sail = CreateUninitialized<SailComponent>(clone);
      sail.m_nview = clonedNv;
    }

    var origRope = original.GetComponent<RopeAnchorComponent>();
    if (origRope != null)
    {
      CreateUninitialized<RopeAnchorComponent>(clone);
    }

    var origSwitch = original.GetComponent<MechanismSwitch>();
    if (origSwitch != null)
    {
      CreateUninitialized<MechanismSwitch>(clone);
    }

    return clone;
  }

  private static bool PiecesController_AddNewPiece(GameObject obj)
  {
    if (_throwOnAddNewPiece && (_throwOnAddNewPiecePrefabName == null || obj.name == _throwOnAddNewPiecePrefabName))
    {
      throw new InvalidOperationException("Simulated AddNewPiece failure");
    }
    _addedVehiclePieces.Add(obj);
    return false;
  }

  private static bool PiecesController_StartActivatePendingPieces()
  {
    _activatePendingCalls++;
    return false;
  }

  private static bool Swivel_AddNewPiece(SwivelComponentBridge __instance, GameObject obj)
  {
    _addedSwivelPieces.Add((__instance, obj));
    return false;
  }

  private static bool Swivel_WaitForZNetView(MonoBehaviour instance, Action<ZNetView> action, ref Coroutine? __result)
  {
    _waitForZNetViewCalls++;
    var nv = instance.GetComponent<ZNetView>() ?? AttachZNetView(instance.gameObject, CreateValidZdo());
    action?.Invoke(nv);
    __result = null;
    return false;
  }

  private static bool Swivel_GetPersistentId(SwivelComponentBridge __instance, ref int __result)
  {
    var field = typeof(SwivelComponentBridge).GetField("_persistentZdoId", AnyMember);
    __result = field != null ? (int)(field.GetValue(__instance) ?? 0) : 0;
    return false;
  }

  private static bool PrefabConfigSync_Save()
  {
    _swivelSyncSaveCalls++;
    return false;
  }

  private static bool PrefabConfigSync_Load()
  {
    _swivelSyncLoadCalls++;
    return false;
  }

  private static bool SailComponent_ApplyLoadedSailData()
  {
    _sailApplyCalls++;
    return false;
  }

  private static bool SailComponent_SaveZdo()
  {
    _sailSaveCalls++;
    return false;
  }

  private static bool RopeAnchor_GetSerializedRopeTargets(ref List<RopeAttachmentTarget> __result)
  {
    __result = new List<RopeAttachmentTarget>(_stubRopeTargets);
    return false;
  }

  private static bool RopeAnchor_ApplySerializedRopes(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    if (targets != null)
    {
      _appliedRopes.Add(new List<RopeAttachmentTarget>(targets));
    }
    return false;
  }

  private static bool SwitchSerializer_RestorePending(
    List<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)> pendingSwitchRestores)
  {
    _restoredSwitches.AddRange(pendingSwitchRestores);
    return false;
  }

  private static bool Dropdown_ClearOptions()
  {
    _dropdownOptions.Clear();
    return false;
  }

  private static bool DropdownHelpers_SetupOptionsAndSelectFirst(TMP_Dropdown dropdown, List<TMP_Dropdown.OptionData> options)
  {
    _dropdownOptions = options.Select(o => o.text).ToList();
    _dropdownValue = 0;
    _dropdownCaption = options.Count > 0 ? options[0].text : "";
    return false;
  }

  #endregion

  #region Object Factory Helpers

  private static T CreateUninitialized<T>(GameObject go) where T : Component
  {
    var comp = (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, comp);
    return comp;
  }

  private static ZDO CreateValidZdo(int prefabHash = 0)
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(1, (uint)++_nextPersistentId);
    if (prefabHash != 0)
    {
      typeof(ZDO).GetField("m_prefab", AnyMember)?.SetValue(zdo, prefabHash);
    }
    return zdo;
  }

  private static int GetStableHash(string str)
  {
    var num1 = 5381;
    var num2 = num1;
    for (var i = 0; i < str.Length && str[i] != '\0'; i += 2)
    {
      num1 = ((num1 << 5) + num1) ^ str[i];
      if (i == str.Length - 1 || str[i + 1] == '\0') break;
      num2 = ((num2 << 5) + num2) ^ str[i + 1];
    }
    return num1 + num2 * 1566083941;
  }

  private static void SetZdoVec3(ZDO zdo, int hash, Vector3 value) => ZDOExtraData.Set(zdo.m_uid, hash, value);
  private static void SetZdoInt(ZDO zdo, string key, int value) => ZDOExtraData.Set(zdo.m_uid, GetStableHash(key), value);
  private static void SetZdoString(ZDO zdo, string key, string value) => ZDOExtraData.Set(zdo.m_uid, GetStableHash(key), value);

  private static ZNetView AttachZNetView(GameObject go, ZDO? zdo)
  {
    var nv = CreateUninitialized<ZNetView>(go);
    var zdoField = typeof(ZNetView).GetField("m_zdo", AnyMember);
    zdoField?.SetValue(nv, zdo);
    return nv;
  }

  private static void SetPrefabManagerSingleton()
  {
    var pm = (PrefabManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    SetStaticFieldOrProp(typeof(PrefabManager), pm, "_instance", "m_instance", "Instance");
  }

  private static void SetZNetSceneSingleton()
  {
    var go = new GameObject("ZNetScene");
    var zns = CreateUninitialized<ZNetScene>(go);
    SetStaticFieldOrProp(typeof(ZNetScene), zns, "s_instance", "m_instance");
  }

  private static void SetZdoWatchControllerSingleton()
  {
    var zdoWatch = (ZdoWatchController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    typeof(ZdoWatchController).GetField("_registry", AnyMember)?.SetValue(zdoWatch, new global::ZdoWatcher.ZdoWatcher.Services.PersistentIdRegistry());
    SetStaticFieldOrProp(typeof(ZdoWatchController), zdoWatch, "_instance", "m_instance", "Instance");
  }

  private static Player CreateLocalPlayer(Vector3 pos, Vector3 forward)
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = pos;
    go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
    var player = CreateUninitialized<Player>(go);
    Player.m_localPlayer = player;
    return player;
  }

  private static object? GetStaticFieldOrProp(Type type, params string[] names)
  {
    foreach (var name in names)
    {
      var field = type.GetField(name, AnyMember);
      if (field != null && field.IsStatic) return field.GetValue(null);
      var prop = type.GetProperty(name, AnyMember);
      if (prop != null && prop.GetMethod != null && prop.GetMethod.IsStatic) return prop.GetValue(null);
    }
    return null;
  }

  private static void SetStaticFieldOrProp(Type type, object? value, params string[] names)
  {
    foreach (var name in names)
    {
      var field = type.GetField(name, AnyMember);
      if (field != null && field.IsStatic)
      {
        field.SetValue(null, value);
        return;
      }
      var prop = type.GetProperty(name, AnyMember);
      if (prop != null && prop.SetMethod != null && prop.SetMethod.IsStatic)
      {
        prop.SetValue(null, value);
        return;
      }
      var backingField = type.GetField($"<{name}>k__BackingField", AnyMember);
      if (backingField != null && backingField.IsStatic)
      {
        backingField.SetValue(null, value);
        return;
      }
    }
  }

  private static VehicleStorageController.StoredVehicleData MakeSampleVehicleData(
    string name = "TestShip",
    VehicleVariant variant = VehicleVariant.Water,
    List<VehicleStorageController.StoredPieceData>? pieces = null)
  {
    return new VehicleStorageController.StoredVehicleData
    {
      ModVersion = "6.0.4",
      VehicleName = name,
      Settings = new VehicleStorageController.VehicleSettings { vehicleVariant = variant },
      Pieces = pieces ?? new List<VehicleStorageController.StoredPieceData>()
    };
  }

  #endregion

  #region Selection, Variant & CRUD Tests

  [TestCase(0, SpawnVehicleTypeOverride.Inherit)]
  [TestCase(1, SpawnVehicleTypeOverride.Water)]
  [TestCase(2, SpawnVehicleTypeOverride.Land)]
  [TestCase(3, SpawnVehicleTypeOverride.Rail)]
  [TestCase(-1, SpawnVehicleTypeOverride.Inherit)]
  [TestCase(99, SpawnVehicleTypeOverride.Inherit)]
  public void SetSpawnVehicleTypeOverride_MapsDropdownIndexCorrectly(int index, SpawnVehicleTypeOverride expected)
  {
    VehicleStorageController.SetSpawnVehicleTypeOverride(index);
    Assert.That(VehicleStorageController.SelectedSpawnVehicleType, Is.EqualTo(expected));
  }

  [Test]
  public void SetSelectedVehicle_SelectsExistingFile_AndClearsForMissingFile()
  {
    VehicleStorageController.SaveOrUpdateVehicle("AlphaShip", MakeSampleVehicleData("AlphaShip"));

    VehicleStorageController.SetSelectedVehicle("AlphaShip");
    Assert.That(VehicleStorageController.SelectedVehicle, Is.EqualTo("AlphaShip"));

    VehicleStorageController.SetSelectedVehicle("DoesNotExist");
    Assert.That(VehicleStorageController.SelectedVehicle, Is.EqualTo(""));
  }

  [Test]
  public void GetVehicleType_ReturnsVehicleManagerVariant()
  {
    var go = new GameObject("Vehicle");
    var vm = CreateUninitialized<VehicleManager>(go);
    vm.vehicleVariant = VehicleVariant.Air;

    Assert.That(VehicleStorageController.GetVehicleType(vm), Is.EqualTo(VehicleVariant.Air));
  }

  [Test]
  public void GetVehiclePrefabName_And_GetVehicleTypeFromVehicleData_ResolveExpectedPrefab()
  {
    SetPrefabManagerSingleton();
    var landPrefab = new GameObject(PrefabNames.LandVehicle);
    _prefabsByName[PrefabNames.LandVehicle] = landPrefab;

    Assert.That(VehicleStorageController.GetVehiclePrefabName(VehicleVariant.Land), Is.EqualTo(PrefabNames.LandVehicle));
    Assert.That(VehicleStorageController.GetVehiclePrefabName(VehicleVariant.Rail), Is.EqualTo(PrefabNames.RailVehicle));

    var data = MakeSampleVehicleData("Rover", VehicleVariant.Land);
    var resolved = VehicleStorageController.GetVehicleTypeFromVehicleData(data);
    Assert.That(resolved, Is.SameAs(landPrefab));
  }

  [Test]
  public void ApplySpawnVehicleTypeOverride_HandlesNullInheritAndOverrides()
  {
    Assert.That(
      VehicleStorageController.ApplySpawnVehicleTypeOverride(null!, SpawnVehicleTypeOverride.Land),
      Is.Null);

    var original = MakeSampleVehicleData("Boat", VehicleVariant.Water, new List<VehicleStorageController.StoredPieceData>
    {
      new() { PrefabName = "wood_floor" }
    });

    var inherited = VehicleStorageController.ApplySpawnVehicleTypeOverride(original, SpawnVehicleTypeOverride.Inherit);
    Assert.That(inherited, Is.SameAs(original));

    var overridden = VehicleStorageController.ApplySpawnVehicleTypeOverride(original, SpawnVehicleTypeOverride.Rail);
    Assert.That(overridden, Is.Not.SameAs(original));
    Assert.That(overridden.Settings.vehicleVariant, Is.EqualTo(VehicleVariant.Rail));
    Assert.That(overridden.VehicleName, Is.EqualTo("Boat"));
    Assert.That(overridden.ModVersion, Is.EqualTo("6.0.4"));
    Assert.That(overridden.Pieces, Is.SameAs(original.Pieces));
    Assert.That(original.Settings.vehicleVariant, Is.EqualTo(VehicleVariant.Water));
  }

  [Test]
  public void SaveGetAllDeleteAndRenderVehicles_FullLifecycleAndErrorPaths()
  {
    // Non-existent folder returns empty list
    var missingDir = Path.Combine(_tempDir, "DoesNotExistYet");
    VehicleStorageController.SavedVehiclesFolderPath = missingDir;
    Assert.That(VehicleStorageController.GetAllVehicles(), Is.Empty);
    Assert.That(VehicleStorageController.GetVehicle("Ghost"), Is.Null);

    // Switch back to existing temp folder
    VehicleStorageController.SavedVehiclesFolderPath = _tempDir;
    var shipA = MakeSampleVehicleData("ShipA", VehicleVariant.Water);
    var shipB = MakeSampleVehicleData("ShipB", VehicleVariant.Land);
    VehicleStorageController.SaveOrUpdateVehicle("ShipA", shipA);
    VehicleStorageController.SaveOrUpdateVehicle("ShipB", shipB);

    var loadedA = VehicleStorageController.GetVehicle("ShipA");
    Assert.That(loadedA, Is.Not.Null);
    Assert.That(loadedA!.Settings.vehicleVariant, Is.EqualTo(VehicleVariant.Water));

    var all = VehicleStorageController.GetAllVehicles();
    Assert.That(all.Select(v => v.VehicleName), Is.EquivalentTo(new[] { "ShipA", "ShipB" }));

    // LogAllVehicles & RenderAvailableVehicles execute cleanly
    Assert.DoesNotThrow(() => VehicleStorageController.LogAllVehicles(all));
    Assert.DoesNotThrow(VehicleStorageController.RenderAvailableVehicles);

    // Delete existing and non-existing
    VehicleStorageController.DeleteVehicle("ShipA");
    Assert.That(VehicleStorageController.GetVehicle("ShipA"), Is.Null);
    Assert.DoesNotThrow(() => VehicleStorageController.DeleteVehicle("ShipA"));

    // Invalid filename triggers catch block in SaveOrUpdateVehicle; locked file triggers catch block in DeleteVehicle
    Assert.DoesNotThrow(() => VehicleStorageController.SaveOrUpdateVehicle("bad<>name|?", shipB));
    var lockedPath = Path.Combine(_tempDir, "LockedShip.json");
    using (var lockStream = new FileStream(lockedPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
    {
      Assert.DoesNotThrow(() => VehicleStorageController.DeleteVehicle("LockedShip"));
    }
    Assert.That(File.Exists(lockedPath), Is.True);

    // Corrupt JSON triggers catch in GetVehicle and GetAllVehicles
    File.WriteAllText(Path.Combine(_tempDir, "Corrupt.json"), "{ not valid json");
    Assert.That(VehicleStorageController.GetVehicle("Corrupt"), Is.Null);
    Assert.DoesNotThrow(() => VehicleStorageController.GetAllVehicles());
  }

  [Test]
  public void RefreshVehicleSelectionGui_HandlesNullEmptyAndPopulatedDropdown()
  {
    Assert.DoesNotThrow(() => VehicleStorageController.RefreshVehicleSelectionGui(null!));

    var ddGo = new GameObject("Dropdown");
    var dropdown = CreateUninitialized<TMP_Dropdown>(ddGo);

    // No saved vehicles -> "No Vehicles"
    VehicleStorageController.RefreshVehicleSelectionGui(dropdown);
    Assert.That(_dropdownOptions, Is.EqualTo(new[] { "No Vehicles" }));
    Assert.That(_dropdownCaption, Is.EqualTo("No Vehicles"));

    // With saved vehicles -> "None" + vehicle names
    VehicleStorageController.SaveOrUpdateVehicle("VikingBoat", MakeSampleVehicleData("VikingBoat"));
    VehicleStorageController.RefreshVehicleSelectionGui(dropdown);
    Assert.That(_dropdownOptions, Is.EqualTo(new[] { "None", "VikingBoat" }));
    Assert.That(_dropdownCaption, Is.EqualTo("None"));
  }

  #endregion

  #region SaveClosestVehicle, SaveVehicleSnapshot, SaveVehicleZdoSnapshot, AddCustomPieceData, InitPieceCustomData

  [Test]
  public void SaveClosestVehicle_GuardsAndSavesSnapshot()
  {
    // No local player -> no file written
    Player.m_localPlayer = null!;
    VehicleStorageController.SaveClosestVehicle();
    Assert.That(Directory.GetFiles(_tempDir, "*.json"), Is.Empty);

    // Local player exists, nearest vehicle null -> no file written
    CreateLocalPlayer(Vector3.zero, Vector3.forward);
    _nearestVehicle = null;
    VehicleStorageController.SaveClosestVehicle();
    Assert.That(Directory.GetFiles(_tempDir, "*.json"), Is.Empty);

    // Nearest vehicle has null PiecesController -> no file written
    var vGo = new GameObject("ShipRoot");
    var vm = CreateUninitialized<VehicleManager>(vGo);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.PiecesController = null!;
    _nearestVehicle = vm;
    VehicleStorageController.SaveClosestVehicle();
    Assert.That(Directory.GetFiles(_tempDir, "*.json"), Is.Empty);

    // Valid nearest vehicle -> saves snapshot with player name and variant
    var pc = CreateUninitialized<VehiclePiecesController>(vGo);
    pc.m_pieces = new List<ZNetView>();
    vm.PiecesController = pc;
    _playerName = "Ragnar";
    VehicleStorageController.SaveClosestVehicle();

    var files = Directory.GetFiles(_tempDir, "*.json");
    Assert.That(files.Length, Is.EqualTo(1));
    Assert.That(Path.GetFileName(files[0]), Does.StartWith("Ragnar_Water_"));
  }

  [Test]
  public void SaveVehicleSnapshot_SavesAllCustomPieceTypes_Subfolder_AndHandlesGuardsAndErrors()
  {
    // Null vehicle / null pieces controller
    Assert.That(VehicleStorageController.SaveVehicleSnapshot(null!, "x", null, out var emptyPath), Is.False);
    Assert.That(emptyPath, Is.EqualTo(string.Empty));

    var vGo = new GameObject("Ship");
    var vm = CreateUninitialized<VehicleManager>(vGo);
    vm.vehicleVariant = VehicleVariant.Air;
    vm.PiecesController = null!;
    Assert.That(VehicleStorageController.SaveVehicleSnapshot(vm, "x", null, out emptyPath), Is.False);

    var pc = CreateUninitialized<VehiclePiecesController>(vGo);
    pc.m_pieces = new List<ZNetView>();
    vm.PiecesController = pc;

    // 1. Null piece in m_pieces (skipped)
    pc.m_pieces.Add(null!);

    // 2. Piece with null ZDO (skipped)
    var noZdoGo = new GameObject("wood_beam");
    var noZdoNv = AttachZNetView(noZdoGo, null);
    pc.m_pieces.Add(noZdoNv);

    // 3. Swivel piece
    var swivelGo = new GameObject(PrefabNames.SwivelPrefabName);
    swivelGo.transform.localPosition = new Vector3(1f, 2f, 3f);
    var swivelZdo = CreateValidZdo();
    SetZdoVec3(swivelZdo, VehicleZdoVars.MBPositionHash, new Vector3(1f, 2f, 3f));
    SetZdoVec3(swivelZdo, VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 90f, 0f));
    var swivelNv = AttachZNetView(swivelGo, swivelZdo);
    var swivel = CreateUninitialized<SwivelComponentBridge>(swivelGo);
    var swivelSync = CreateUninitialized<SwivelConfigSync>(swivelGo);
    typeof(SwivelConfigSync).BaseType!
      .GetField("_customConfig", AnyMember)!
      .SetValue(swivelSync, new SwivelCustomConfig());
    swivel.prefabConfigSync = swivelSync;
    typeof(SwivelComponentBridge).GetField("_persistentZdoId", AnyMember)!.SetValue(swivel, 777);
    pc.m_pieces.Add(swivelNv);

    // 4. Sail + Rope + MechanismSwitch + SwivelParentId + ZdoWatch persistent ID piece
    var comboGo = new GameObject("custom_combo_piece");
    var comboZdo = CreateValidZdo();
    SetZdoVec3(comboZdo, VehicleZdoVars.MBPositionHash, new Vector3(4f, 5f, 6f));
    SetZdoInt(comboZdo, VehicleZdoVars.SwivelParentId, 777);
    _zdoPersistentIds[comboZdo] = 888;
    var comboNv = AttachZNetView(comboGo, comboZdo);

    var sail = CreateUninitialized<SailComponent>(comboGo);
    sail.m_nview = comboNv;

    CreateUninitialized<RopeAnchorComponent>(comboGo);
    _stubRopeTargets = new List<RopeAttachmentTarget>
    {
      new(777, 0)
    };

    var swComp = CreateUninitialized<MechanismSwitch>(comboGo);
    swComp.SelectedAction = MechanismAction.SwivelActivateMode;
    typeof(MechanismSwitch).GetField("targetSwivelId", AnyMember)!.SetValue(swComp, 777);
    SetZdoString(comboZdo, VehicleZdoVars.ToggleSwitchAction, MechanismAction.SwivelActivateMode.ToString());
    SetZdoInt(comboZdo, VehicleZdoVars.Mechanism_Swivel_TargetId, 777);

    pc.m_pieces.Add(comboNv);

    // Remove folder first to also exercise EnsureStorageFolderExists creating it
    var freshRoot = Path.Combine(_tempDir, "FreshRoot");
    VehicleStorageController.SavedVehiclesFolderPath = freshRoot;

    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    var prevSwivelBridge = global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Current;
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    bool ok;
    string savedPath;
    try
    {
      ok = VehicleStorageController.SaveVehicleSnapshot(vm, "My Airship", "Backups", out savedPath);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(prevSwivelBridge);
    }
    Assert.That(ok, Is.True);
    Assert.That(File.Exists(savedPath), Is.True);
    Assert.That(savedPath, Does.Contain("Backups"));

    var deserialized = JsonConvert.DeserializeObject<VehicleStorageController.StoredVehicleData>(File.ReadAllText(savedPath));
    Assert.That(deserialized, Is.Not.Null);
    Assert.That(deserialized!.Settings.vehicleVariant, Is.EqualTo(VehicleVariant.Air));
    Assert.That(deserialized.Pieces.Count, Is.EqualTo(2));

    var savedCombo = deserialized.Pieces.First(p => p.PrefabName == "custom_combo_piece");
    Assert.That(savedCombo.PrefabSwivelParentId, Is.EqualTo(777));
    Assert.That(savedCombo.PersistentId, Is.EqualTo(888));
    Assert.That(savedCombo.SailData, Is.Not.Null);
    Assert.That(savedCombo.RopeData, Is.Not.Null);
    Assert.That(savedCombo.MechanismSwitchData, Is.Not.Null);
    Assert.That(savedCombo.MechanismSwitchData!.TargetSwivelPersistentId, Is.EqualTo(777));

    var savedSwivel = deserialized.Pieces.First(p => p.PrefabName == PrefabNames.SwivelPrefabName);
    Assert.That(savedSwivel.PersistentId, Is.EqualTo(777));
    Assert.That(savedSwivel.SwivelConfigData, Is.Not.Null);
    Assert.That(savedSwivel.SwivelConfigData!.ConnectedMechanismSwitchIds, Contains.Item(888));

    // Exception path: point SavedVehiclesFolderPath to a file path so Directory.CreateDirectory fails
    var blockingFile = Path.Combine(_tempDir, "blocker.txt");
    File.WriteAllText(blockingFile, "block");
    VehicleStorageController.SavedVehiclesFolderPath = blockingFile;
    Assert.That(VehicleStorageController.SaveVehicleSnapshot(vm, "Fail", null, out _), Is.False);
  }

  [Test]
  public void SaveVehicleZdoSnapshot_SavesValidPieceZdos_SkipsInvalid_AndHandlesErrors()
  {
    SetZNetSceneSingleton();

    Assert.That(VehicleStorageController.SaveVehicleZdoSnapshot(null!, new List<ZDO>(), "x", out _), Is.False);
    Assert.That(VehicleStorageController.SaveVehicleZdoSnapshot(CreateValidZdo(), null!, "x", out _), Is.False);

    const int validPrefabHash = 1001;
    const int emptyNamePrefabHash = 1002;
    _prefabsByHash[validPrefabHash] = new GameObject("wood_floor");
    _prefabsByHash[emptyNamePrefabHash] = new GameObject("");

    var invalidZdo = new ZDO(); // m_uid == ZDOID.None => IsValid() == false
    var missingPrefabZdo = CreateValidZdo(prefabHash: 123456);
    var emptyNameZdo = CreateValidZdo(prefabHash: emptyNamePrefabHash);
    var validZdo = CreateValidZdo(prefabHash: validPrefabHash);
    SetZdoVec3(validZdo, VehicleZdoVars.MBPositionHash, new Vector3(1f, 2f, 3f));
    SetZdoVec3(validZdo, VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 45f, 0f));

    var pieceZdos = new List<ZDO> { null!, invalidZdo, missingPrefabZdo, emptyNameZdo, validZdo };
    var ok = VehicleStorageController.SaveVehicleZdoSnapshot(CreateValidZdo(), pieceZdos, "ScrappedShip", out var savedPath);

    Assert.That(ok, Is.True);
    Assert.That(File.Exists(savedPath), Is.True);
    Assert.That(savedPath, Does.Contain("Scrap"));

    var deserialized = JsonConvert.DeserializeObject<VehicleStorageController.StoredVehicleData>(File.ReadAllText(savedPath));
    Assert.That(deserialized, Is.Not.Null);
    Assert.That(deserialized!.Settings.vehicleVariant, Is.EqualTo(VehicleVariant.All));
    Assert.That(deserialized.Pieces.Count, Is.EqualTo(1));
    Assert.That(deserialized.Pieces[0].PrefabName, Is.EqualTo("wood_floor"));
    Assert.That(deserialized.Pieces[0].Position.ToVector3(), Is.EqualTo(new Vector3(1f, 2f, 3f)));

    // Exception path
    var blockingFile = Path.Combine(_tempDir, "zdo_blocker.txt");
    File.WriteAllText(blockingFile, "block");
    VehicleStorageController.SavedVehiclesFolderPath = blockingFile;
    Assert.That(VehicleStorageController.SaveVehicleZdoSnapshot(CreateValidZdo(), pieceZdos, "Fail", out _), Is.False);
  }

  [Test]
  public void AddCustomPieceData_ReturnsEarlyWithoutValidZNetViewOrZdo()
  {
    var pieceGo = new GameObject("NoNv");
    var data = new VehicleStorageController.StoredPieceData();
    VehicleStorageController.AddCustomPieceData(data, pieceGo);
    Assert.That(data.SailData, Is.Null);
    Assert.That(data.SwivelConfigData, Is.Null);

    AttachZNetView(pieceGo, null);
    VehicleStorageController.AddCustomPieceData(data, pieceGo);
    Assert.That(data.SailData, Is.Null);
  }

  [Test]
  public void InitPieceCustomData_AppliesAndSavesSailDataWhenPresent()
  {
    var sailGo = new GameObject("Sail");
    var nv = AttachZNetView(sailGo, CreateValidZdo());
    var sail = CreateUninitialized<SailComponent>(sailGo);
    sail.m_nview = nv;

    // Null SailData -> no-op
    VehicleStorageController.InitPieceCustomData(new VehicleStorageController.StoredPieceData(), sailGo);
    Assert.That(_sailApplyCalls, Is.EqualTo(0));

    // Non-null SailData -> applies and saves
    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    try
    {
      VehicleStorageController.InitPieceCustomData(
        new VehicleStorageController.StoredPieceData { SailData = new StoredSailData() },
        sailGo);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
    }
    Assert.That(_sailApplyCalls, Is.EqualTo(1));
    Assert.That(_sailSaveCalls, Is.EqualTo(1));
  }

  #endregion

  #region SpawnSelectedVehicle & SpawnVehicleFromData Tests

  [Test]
  public void SpawnSelectedVehicle_GuardsCheatPermission_EmptyList_MissingMatch_AndSpawnsMatch()
  {
    // Cheat disabled -> early return
    _canRunCheatCommand = false;
    VehicleStorageController.SpawnSelectedVehicle();
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // Cheat enabled, no saved vehicles -> early return
    _canRunCheatCommand = true;
    VehicleStorageController.SpawnSelectedVehicle();
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // Saved vehicle exists, but SelectedVehicle is "" and then "NonExistent"
    VehicleStorageController.SaveOrUpdateVehicle("SavedBoat", MakeSampleVehicleData("SavedBoat"));
    VehicleStorageController.SelectedVehicle = "";
    VehicleStorageController.SpawnSelectedVehicle();
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    VehicleStorageController.SelectedVehicle = "NonExistent";
    VehicleStorageController.SpawnSelectedVehicle();
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // Matching SelectedVehicle -> spawns vehicle
    SetPrefabManagerSingleton();
    SetZdoWatchControllerSingleton();
    CreateLocalPlayer(new Vector3(10f, 10f, 10f), Vector3.forward);
    RegisterVehicleHullPrefab(PrefabNames.WaterVehicleShip, VehicleVariant.Water, withPiecesController: true);

    VehicleStorageController.SetSelectedVehicle("SavedBoat");
    VehicleStorageController.SpawnSelectedVehicle();
    Assert.That(_activatePendingCalls, Is.EqualTo(1));
  }

  [Test]
  public void SpawnVehicleFromData_GuardPaths_SafePosition_InstantiateFailure_MissingControllers()
  {
    var data = MakeSampleVehicleData("Ship", VehicleVariant.Water);

    // 1. No local player
    Player.m_localPlayer = null!;
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // 2. Local player set, PrefabManager null
    CreateLocalPlayer(new Vector3(0f, 10f, 0f), Vector3.forward);
    SetStaticFieldOrProp(typeof(PrefabManager), null, "_instance", "m_instance", "Instance");
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    SetPrefabManagerSingleton();
    RegisterVehicleHullPrefab(PrefabNames.WaterVehicleShip, VehicleVariant.Water, withPiecesController: true);

    // 3. Terrain mask == 0
    _terrainMask = 0;
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));
    _terrainMask = 1 << 11;

    // 4. Raycast misses
    _raycastHitSuccess = false;
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));
    _raycastHitSuccess = true;

    // 5. TryResolveSafeY fails (NaN ground hit)
    _raycastHitPoint = new Vector3(0f, float.NaN, 0f);
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));
    _raycastHitPoint = new Vector3(0f, 5f, 0f);

    // 6. Instantiate throws exception -> resets CanInitHullPiece = true
    _customInstantiate = (_, _, _, _) => throw new InvalidOperationException("Instantiate boom");
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(VehicleManager.CanInitHullPiece, Is.True);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // 7. Regression test (Bug 3): Instantiate returns null -> still resets CanInitHullPiece = true
    _customInstantiate = (_, _, _, _) => null;
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(VehicleManager.CanInitHullPiece, Is.True);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));
    _customInstantiate = null;

    // 8. Spawned prefab has no VehicleManager
    _prefabsByName[PrefabNames.WaterVehicleShip] = new GameObject("NoVehicleManager");
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_activatePendingCalls, Is.EqualTo(0));

    // 9. Spawned VehicleManager has null PiecesController -> destroys ZNetView
    var brokenHull = RegisterVehicleHullPrefab(PrefabNames.WaterVehicleShip, VehicleVariant.Water, withPiecesController: false);
    AttachZNetView(brokenHull, CreateValidZdo());
    VehicleStorageController.SpawnVehicleFromData(data);
    Assert.That(_destroyedZNetViews, Is.EqualTo(1));
    Assert.That(_activatePendingCalls, Is.EqualTo(0));
  }

  [Test]
  public void SpawnVehicleFromData_FullOrchestration_SortsSwivelsWithoutDuplication_HandlesCyclesAndRestoresAllAttachments()
  {
    SetPrefabManagerSingleton();
    SetZdoWatchControllerSingleton();
    CreateLocalPlayer(new Vector3(0f, 10f, 0f), Vector3.forward);

    RegisterVehicleHullPrefab(PrefabNames.WaterVehicleShip, VehicleVariant.Water, withPiecesController: true);

    // Register swivel prefab (with m_nview on root, and we'll also test null m_nview via custom instantiate for child swivel)
    var swivelPrefab = new GameObject(PrefabNames.SwivelPrefabName);
    var swivelNv = AttachZNetView(swivelPrefab, CreateValidZdo());
    var swivelComp = CreateUninitialized<SwivelComponentBridge>(swivelPrefab);
    swivelComp.m_nview = swivelNv;
    _prefabsByName[PrefabNames.SwivelPrefabName] = swivelPrefab;

    // Register piece prefabs
    var woodPrefab = new GameObject("wood_floor");
    AttachZNetView(woodPrefab, CreateValidZdo());
    _prefabsByName["wood_floor"] = woodPrefab;

    var sailPrefab = new GameObject("custom_sail");
    var sailNv = AttachZNetView(sailPrefab, CreateValidZdo());
    var sailComp = CreateUninitialized<SailComponent>(sailPrefab);
    sailComp.m_nview = sailNv;
    _prefabsByName["custom_sail"] = sailPrefab;

    var ropePrefab = new GameObject("rope_anchor");
    AttachZNetView(ropePrefab, CreateValidZdo());
    CreateUninitialized<RopeAnchorComponent>(ropePrefab);
    _prefabsByName["rope_anchor"] = ropePrefab;

    var switchPrefab = new GameObject(PrefabNames.Mechanism_ToggleSwitch);
    AttachZNetView(switchPrefab, CreateValidZdo());
    CreateUninitialized<MechanismSwitch>(switchPrefab);
    _prefabsByName[PrefabNames.Mechanism_ToggleSwitch] = switchPrefab;

    var throwingPrefab = new GameObject("exploding_piece");
    AttachZNetView(throwingPrefab, CreateValidZdo());
    _prefabsByName["exploding_piece"] = throwingPrefab;

    // Make the second instantiated swivel have m_nview == null to cover WaitForZNetView branch
    var swivelSpawnCount = 0;
    _customInstantiate = (orig, pos, rot, parent) =>
    {
      var clone = ClonePrefabGameObject(orig as GameObject, pos, rot, parent);
      if (clone != null && clone.name == PrefabNames.SwivelPrefabName)
      {
        swivelSpawnCount++;
        var sw = clone.GetComponent<SwivelComponentBridge>();
        if (swivelSpawnCount == 2 && sw != null)
        {
          sw.m_nview = null;
        }
      }
      return clone;
    };

    _throwOnAddNewPiece = true;
    _throwOnAddNewPiecePrefabName = "exploding_piece";

    // Intentionally supply grandchild (300) BEFORE child (200) BEFORE root (100),
    // plus a circular pair (400 <-> 401), to verify Bug 1 (no root duplication) & Bug 2 (no StackOverflow).
    var pieces = new List<VehicleStorageController.StoredPieceData>
    {
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 300,
        PrefabSwivelParentId = 200,
        SwivelConfigData = new StoredSwivelCustomConfig()
      },
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 200,
        PrefabSwivelParentId = 100,
        SwivelConfigData = new StoredSwivelCustomConfig()
      },
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 100,
        SwivelConfigData = new StoredSwivelCustomConfig()
      },
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 400,
        PrefabSwivelParentId = 401,
        SwivelConfigData = new StoredSwivelCustomConfig()
      },
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 401,
        PrefabSwivelParentId = 400,
        SwivelConfigData = new StoredSwivelCustomConfig()
      },
      new()
      {
        PrefabName = "missing_prefab_name"
      },
      new()
      {
        PrefabName = "wood_floor",
        PersistentId = 500,
        PrefabSwivelParentId = 100
      },
      new()
      {
        PrefabName = "custom_sail",
        PersistentId = 501,
        PrefabSwivelParentId = 100,
        SailData = new StoredSailData()
      },
      new()
      {
        PrefabName = "rope_anchor",
        PersistentId = 502,
        RopeData = new StoredRopeData
        {
          Connections = new List<StoredRopeConnection>
          {
            new() { TargetPersistentId = 500, AttachmentIndex = 0 }
          }
        }
      },
      new()
      {
        PrefabName = PrefabNames.Mechanism_ToggleSwitch,
        PersistentId = 503,
        MechanismSwitchData = new StoredMechanismSwitchData
        {
          SelectedAction = MechanismAction.SwivelActivateMode,
          TargetSwivelPersistentId = 100
        }
      },
      new()
      {
        PrefabName = "exploding_piece",
        PersistentId = 504
      }
    };

    var data = MakeSampleVehicleData("FullShip", VehicleVariant.Water, pieces);

    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    var prevSwivelBridge = global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    try
    {
      VehicleStorageController.SpawnVehicleFromData(data);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(prevSwivelBridge);
    }

    // Verify topological sort order: root 100 first (only once!), then 200, then 300, then cycle 400 & 401, then non-swivels
    var swivelIdsInOrder = data.Pieces
      .Where(p => p.PrefabName == PrefabNames.SwivelPrefabName)
      .Select(p => p.PersistentId!.Value)
      .ToList();
    Assert.That(swivelIdsInOrder, Is.EqualTo(new[] { 100, 200, 300, 400, 401 }));

    // Verify swivel sync calls (both direct m_nview and WaitForZNetView callback path)
    Assert.That(_waitForZNetViewCalls, Is.EqualTo(1));
    Assert.That(_swivelSyncSaveCalls, Is.EqualTo(5));

    // Verify child pieces attached to their parent swivels (200 -> 100, 300 -> 200, 401 -> 400, wood_floor -> 100, custom_sail -> 100)
    Assert.That(_addedSwivelPieces.Count, Is.EqualTo(5));

    // Verify sail, rope, and mechanism switch restorations ran
    Assert.That(_sailApplyCalls, Is.EqualTo(1));
    Assert.That(_sailSaveCalls, Is.EqualTo(1));
    Assert.That(_appliedRopes.Count, Is.EqualTo(1));
    Assert.That(_appliedRopes[0].Count, Is.EqualTo(1));
    Assert.That(_restoredSwitches.Count, Is.EqualTo(1));
    Assert.That(_restoredSwitches[0].OldId, Is.EqualTo(503));

    // Verify vehicle activation completed even though exploding_piece threw
    Assert.That(_activatePendingCalls, Is.EqualTo(1));
  }

  [Test]
  public void SpawnVehicleFromData_SkipsSwivelPrefabMissingSwivelComponent()
  {
    SetPrefabManagerSingleton();
    SetZdoWatchControllerSingleton();
    CreateLocalPlayer(new Vector3(0f, 10f, 0f), Vector3.forward);
    RegisterVehicleHullPrefab(PrefabNames.WaterVehicleShip, VehicleVariant.Water, withPiecesController: true);

    // Swivel prefab intentionally missing SwivelComponentBridge
    _prefabsByName[PrefabNames.SwivelPrefabName] = new GameObject(PrefabNames.SwivelPrefabName);

    var data = MakeSampleVehicleData("BrokenSwivelShip", VehicleVariant.Water, new List<VehicleStorageController.StoredPieceData>
    {
      new()
      {
        PrefabName = PrefabNames.SwivelPrefabName,
        PersistentId = 100,
        SwivelConfigData = new StoredSwivelCustomConfig()
      }
    });

    VehicleStorageController.SpawnVehicleFromData(data);

    Assert.That(_swivelSyncSaveCalls, Is.EqualTo(0));
    Assert.That(_activatePendingCalls, Is.EqualTo(1));
  }

  private GameObject RegisterVehicleHullPrefab(string prefabName, VehicleVariant variant, bool withPiecesController)
  {
    var hullPrefab = new GameObject(prefabName);
    var vm = CreateUninitialized<VehicleManager>(hullPrefab);
    vm.vehicleVariant = variant;
    if (withPiecesController)
    {
      var pc = CreateUninitialized<VehiclePiecesController>(hullPrefab);
      pc.m_pieces = new List<ZNetView>();
      vm.PiecesController = pc;
    }
    _prefabsByName[prefabName] = hullPrefab;
    return hullPrefab;
  }

  #endregion
}
