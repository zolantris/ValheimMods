using PowerSystem.Config;
using PowerSystem.Prefabs;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using PowerSystem;
using PowerSystem.RPC;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class MechanismAndPowerPrefabsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly List<string> RegisteredPieces = new();
  private static readonly Dictionary<string, CustomPiece> PiecesByName = new();
  private static bool _fakePieceManagerNull;
  private static bool _fakeRecipeEnabled = true;
  private static long _fakeLocalOwner = 101L;
  private static bool _fakeGodMode;
  private static float _addedEitr;
  private static float _usedEitr;
  private static int _hudMessages;
  private static int _rpcSendCalls;

  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PlayerEitrField =
    typeof(Player).GetField("m_eitr", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo MessageHudInstanceField =
    typeof(MessageHud).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo NextNoticeTimeField =
    typeof(PlayerEitrRPC).GetField("_nextGodModeNoticeTime", BindingFlags.Static | BindingFlags.NonPublic)!;

  private object? _prevPlayer;
  private object? _prevHud;
  private SpriteAtlas _prevSprites = null!;
  private GameObject _prevSwitch = null!;
  private GameObject _prevStorage = null!;
  private GameObject _prevSource = null!;
  private GameObject _prevPlate = null!;
  private GameObject _prevPylon = null!;
  private ConfigEntry<bool>? _prevIgnoreGodMode;
  private Dictionary<string, PowerRpcEntity> _prevRpcEntities = null!;
  private HashSet<string> _prevRpcNames = null!;
  private Dictionary<int, string> _prevRpcHashes = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.mechpowerprefabs.{Guid.NewGuid():N}");

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_mp_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    _prevIgnoreGodMode = PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain;
    PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain = cfg.Bind("PowerSystem", "PowerPlate_IgnoreGodModeForEitrDrain", false);

    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevHud = MessageHudInstanceField.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevSwitch = LoadValheimVehicleAssets.Mechanism_Switch;
    _prevStorage = LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr;
    _prevSource = LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr;
    _prevPlate = LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate;
    _prevPylon = LoadValheimVehicleAssets.Mechanism_PowerPylon;
    _prevRpcEntities = new Dictionary<string, PowerRpcEntity>(PowerRpcManager.rpcEntities);
    _prevRpcNames = new HashSet<string>(PowerRpcManager.registeredRpcNames);
    _prevRpcHashes = new Dictionary<int, string>(PowerRpcManager.RPCHashIdsToHashNames);

    RegisteredPieces.Clear();
    PiecesByName.Clear();
    _fakePieceManagerNull = false;
    _fakeRecipeEnabled = true;
    _fakeLocalOwner = 101L;
    _fakeGodMode = false;
    _addedEitr = 0f;
    _usedEitr = 0f;
    _hudMessages = 0;
    _rpcSendCalls = 0;
    NextNoticeTimeField.SetValue(null, 0f);

    RemovePieceKeys();
    MechanismPrefabs.ResetListenerForTests();
    PowerRuntimeHost.Reset();
    PowerSystemPrefabs.ResetListenerForTests();
    PowerRuntimeHost.PrefabAssetProvider = key => key switch
    {
      "Mechanism_Power_Storage_Eitr" => LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr,
      "Mechanism_Power_Source_Eitr" => LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr,
      "Mechanism_Power_Activator_Plate" => LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate,
      "Mechanism_PowerPylon" => LoadValheimVehicleAssets.Mechanism_PowerPylon,
      _ => null
    };
    PowerRuntimeHost.SpriteAssetProvider = _ => null;
    PowerRuntimeHost.PieceTableNameProvider = () => "Hammer";
    PowerRuntimeHost.PowerCategoryNameProvider = () => "Power";
    PowerRuntimeHost.IsRecipeEnabledProvider = _ => _fakeRecipeEnabled;
    PowerRuntimeHost.RecipeRequirementsProvider = _ => Array.Empty<RequirementConfig>();
    PowerRuntimeHost.SubscribeRecipeChanged = cb => PrefabRecipeConfig.OnRecipeEnabledChanged += (n, e) => cb(n, e);
    PowerRuntimeHost.AddCustomPieceHandler = (cp, _) =>
    {
      if (cp is CustomPiece c && c.PiecePrefab != null) RegisteredPieces.Add(c.PiecePrefab.name);
    };

    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    LoadValheimVehicleAssets.Mechanism_Switch = new GameObject("SwitchSrc");
    LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr = new GameObject("StorageSrc");
    LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr = new GameObject("SourceSrc");
    LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate = new GameObject("PlateSrc");
    LoadValheimVehicleAssets.Mechanism_PowerPylon = new GameObject("PylonSrc");

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(ReturnNull));
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(Skip));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(Skip));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(CreateClonedPrefab));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManager));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(GetPiece));

    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.HoistSnapPointsToPrefab), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), nameof(AddPiece));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName), nameof(GetPieceTableName));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName), nameof(SetCategoryName));
    PatchAllOverloads(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.GetRequirements), nameof(GetRequirements));
    PatchAllOverloads(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.IsRecipeEnabled), nameof(IsRecipeEnabled));

    // Deactivate cloned prefabs in CreateClonedPrefab so Awake() never runs on dummy test prefabs
    // (avoids patching generic PowerNetworkDataEntity<,,>.Awake()).

    // PlayerEitrRPC boundaries
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)), nameof(GetLocalOwner));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InGodMode)), nameof(InGodMode));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)), nameof(GetPlayerName));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AddEitr)), nameof(AddEitr));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.UseEitr)), nameof(UseEitr));
    PatchPrefix(AccessTools.Method(typeof(MessageHud), nameof(MessageHud.ShowMessage)), nameof(ShowMessage));
    PatchAllOverloads(typeof(PowerRpcEntity), nameof(PowerRpcEntity.Send), nameof(RpcSend));
  }

  [TearDown]
  public void TearDown()
  {
    MechanismPrefabs.ResetListenerForTests();
    PowerSystemPrefabs.ResetListenerForTests();
    PowerRuntimeHost.Reset();
    RemovePieceKeys();
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites;
    LoadValheimVehicleAssets.Mechanism_Switch = _prevSwitch;
    LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr = _prevStorage;
    LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr = _prevSource;
    LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate = _prevPlate;
    LoadValheimVehicleAssets.Mechanism_PowerPylon = _prevPylon;
    PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain = _prevIgnoreGodMode!;
    PlayerLocalField.SetValue(null, _prevPlayer);
    MessageHudInstanceField.SetValue(null, _prevHud);
    PowerRpcManager.rpcEntities.Clear();
    foreach (var kvp in _prevRpcEntities) PowerRpcManager.rpcEntities[kvp.Key] = kvp.Value;
    PowerRpcManager.registeredRpcNames.Clear();
    foreach (var n in _prevRpcNames) PowerRpcManager.registeredRpcNames.Add(n);
    PowerRpcManager.RPCHashIdsToHashNames.Clear();
    foreach (var kvp in _prevRpcHashes) PowerRpcManager.RPCHashIdsToHashNames[kvp.Key] = kvp.Value;
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath)) File.Delete(_tempCfgPath);
  }

  private static void RemovePieceKeys()
  {
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.Mechanism_ToggleSwitch);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PowerPrefabNames.Mechanism_Power_Storage_Eitr);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PowerPrefabNames.Mechanism_Power_Source_Eitr);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PowerPrefabNames.Mechanism_Power_Pylon);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(MechanismAndPowerPrefabsTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string name, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == name) PatchPrefix(m, prefixName);
    }
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(MechanismAndPowerPrefabsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(MechanismAndPowerPrefabsTests), nameof(StripBody)));
  }

  private static IEnumerable<CodeInstruction> StripBody(IEnumerable<CodeInstruction> _, MethodBase original)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      yield return new CodeInstruction(OpCodes.Ldnull);
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool Skip() => false;
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManager(ref PieceManager? __result) { __result = _fakePieceManagerNull ? null : _fakePieceManager; return false; }
  private static bool CreateClonedPrefab(string __0, ref GameObject __result)
  {
    var go = new GameObject(__0);
    go.SetActive(false);
    __result = go;
    return false;
  }
  private static bool GetPiece(string __0, ref CustomPiece? __result) { PiecesByName.TryGetValue(__0, out __result); return false; }
  private static bool AddPiece(CustomPiece __0)
  {
    if (__0 != null && __0.PiecePrefab != null) RegisteredPieces.Add(__0.PiecePrefab.name);
    return false;
  }
  private static bool GetPieceTableName(ref string __result) { __result = "Hammer"; return false; }
  private static bool SetCategoryName(ref string __result) { __result = "Power"; return false; }
  private static bool GetRequirements(ref RequirementConfig[] __result) { __result = Array.Empty<RequirementConfig>(); return false; }
  private static bool IsRecipeEnabled(ref bool __result) { __result = _fakeRecipeEnabled; return false; }
  private static bool GetLocalOwner(ref long __result) { __result = _fakeLocalOwner; return false; }
  private static bool InGodMode(ref bool __result) { __result = _fakeGodMode; return false; }
  private static bool GetPlayerName(ref string __result) { __result = "Viking"; return false; }
  private static bool AddEitr(float __0) { _addedEitr += __0; return false; }
  private static bool UseEitr(float __0) { _usedEitr += __0; return false; }
  private static bool ShowMessage() { _hudMessages++; return false; }
  private static bool RpcSend() { _rpcSendCalls++; return false; }

  private CustomPiece CreateFakeCustomPiece(string name)
  {
    var go = new GameObject(name);
    go.AddComponent<Piece>();
    return new CustomPiece(go, false, new PieceConfig());
  }

  [Test]
  public void MechanismPrefabs_RegistersOnlyToggleSwitch_And_HandlesRecipeToggle()
  {
    var reg = new MechanismPrefabs();
    reg.OnRegister();

    Assert.That(RegisteredPieces, Is.EqualTo(new[] { PrefabNames.Mechanism_ToggleSwitch }));

    // Re-registering does not duplicate event hook
    RemovePieceKeys();
    reg.OnRegister();

    // OnRecipeEnabledChanged guards & update
    MechanismPrefabs.OnRecipeEnabledChanged("other_prefab", false);
    _fakePieceManagerNull = true;
    MechanismPrefabs.OnRecipeEnabledChanged(PrefabNames.Mechanism_ToggleSwitch, false);
    _fakePieceManagerNull = false;
    MechanismPrefabs.OnRecipeEnabledChanged(PrefabNames.Mechanism_ToggleSwitch, false);

    var cp = CreateFakeCustomPiece(PrefabNames.Mechanism_ToggleSwitch);
    PiecesByName[PrefabNames.Mechanism_ToggleSwitch] = cp;
    _fakeRecipeEnabled = false;
    MechanismPrefabs.OnRecipeEnabledChanged(PrefabNames.Mechanism_ToggleSwitch, false);
    Assert.That(cp.Piece.m_enabled, Is.False);
  }

  [Test]
  public void PowerSystemPrefabs_RegistersAllFivePowerPrefabs_And_HandlesRecipeToggle()
  {
    Assert.That(PowerSystemPrefabs.Instance.ModuleId, Is.EqualTo("PowerSystem"));
    Assert.That(PowerSystemPrefabs.Instance.ModGuid, Is.EqualTo("zolantris.PowerSystem"));
    Assert.That(PowerSystemPrefabs.Instance.LoadOrder, Is.EqualTo(100));

    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.That(RegisteredPieces, Is.EquivalentTo(new[]
    {
      PowerPrefabNames.Mechanism_Power_Pylon,
      PowerPrefabNames.Mechanism_Power_Source_Eitr,
      PowerPrefabNames.Mechanism_Power_Storage_Eitr,
      PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate,
      PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate
    }));

    // Re-register skips duplicate listener hook
    RemovePieceKeys();
    PowerSystemPrefabs.Instance.RegisterPrefabs();

    PowerSystemPrefabs.OnRecipeEnabledChanged("unrelated", false);
    _fakePieceManagerNull = true;
    PowerSystemPrefabs.OnRecipeEnabledChanged(PowerPrefabNames.Mechanism_Power_Pylon, false);
    _fakePieceManagerNull = false;
    PowerSystemPrefabs.OnRecipeEnabledChanged(PowerPrefabNames.Mechanism_Power_Pylon, false);

    var cp = CreateFakeCustomPiece(PowerPrefabNames.Mechanism_Power_Pylon);
    PiecesByName[PowerPrefabNames.Mechanism_Power_Pylon] = cp;
    _fakeRecipeEnabled = false;
    PowerSystemPrefabs.OnRecipeEnabledChanged(PowerPrefabNames.Mechanism_Power_Pylon, false);
    Assert.That(cp.Piece.m_enabled, Is.False);
  }

  [Test]
  public void PlayerEitrRPC_CoversRegisterRequestsGodModeAndCallbacks()
  {
    PlayerEitrRPC.RegisterAll();
    Assert.That(PlayerEitrRPC.AddEitr_RPCInstance, Is.Not.Null);
    Assert.That(PlayerEitrRPC.UseEitr_RPCInstance, Is.Not.Null);

    // Invalid inputs
    PlayerEitrRPC.Request_AddEitr(0, 10f);
    PlayerEitrRPC.Request_AddEitr(5, 0f);
    PlayerEitrRPC.Request_UseEitr(0, 10f);
    PlayerEitrRPC.Request_UseEitr(5, -1f);
    Assert.That(_rpcSendCalls, Is.EqualTo(0));

    // Remote sends
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    PlayerEitrField.SetValue(player, 25f);
    PlayerLocalField.SetValue(null, player);
    var hudGo = new GameObject("Hud");
    var hud = (MessageHud)RuntimeHelpers.GetUninitializedObject(typeof(MessageHud));
    _unity.Registry.RegisterComponent(hudGo, hud);
    MessageHudInstanceField.SetValue(null, hud);
    NextNoticeTimeField.SetValue(null, -10f);

    _fakeLocalOwner = 101L;
    PlayerEitrRPC.Request_AddEitr(202L, 12f);
    PlayerEitrRPC.Request_UseEitr(202L, 8f);
    Assert.That(_rpcSendCalls, Is.EqualTo(2));

    // Local add & normal use
    PlayerEitrRPC.Request_AddEitr(101L, 15f);
    Assert.That(_addedEitr, Is.EqualTo(15f));
    PlayerEitrRPC.Request_UseEitr(101L, 5f);
    Assert.That(_usedEitr, Is.EqualTo(5f));

    // Local GodMode: ignore=false shows message once (debounced); ignore=true drains m_eitr directly
    _fakeGodMode = true;
    PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain!.Value = false;
    PlayerEitrRPC.Request_UseEitr(101L, 5f);
    PlayerEitrRPC.Request_UseEitr(101L, 5f);
    Assert.That(_hudMessages, Is.EqualTo(1));

    PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain!.Value = true;
    PlayerEitrRPC.Request_UseEitr(101L, 10f);
    Assert.That((float)PlayerEitrField.GetValue(player)!, Is.EqualTo(15f));

    // Direct RPC callbacks
    var pkgAdd = MakeFloatPackage(7f);
    var pkgUse = MakeFloatPackage(5f);
    var rpcAdd = typeof(PlayerEitrRPC).GetMethod("RPC_AddEitr", BindingFlags.Static | BindingFlags.NonPublic)!;
    var rpcUse = typeof(PlayerEitrRPC).GetMethod("RPC_UseEitr", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)rpcAdd.Invoke(null, new object[] { 99L, pkgAdd })!);
    Drain((IEnumerator)rpcUse.Invoke(null, new object[] { 99L, pkgUse })!);
    Assert.That(_addedEitr, Is.EqualTo(22f));
    Assert.That((float)PlayerEitrField.GetValue(player)!, Is.EqualTo(10f));

    // Null local player exits cleanly
    PlayerLocalField.SetValue(null, null);
    Drain((IEnumerator)rpcAdd.Invoke(null, new object[] { 99L, MakeFloatPackage(7f) })!);
    Drain((IEnumerator)rpcUse.Invoke(null, new object[] { 99L, MakeFloatPackage(5f) })!);
  }

  private static ZPackage MakeFloatPackage(float val)
  {
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms);
    bw.Write(val);
    return new ZPackage(ms.ToArray());
  }

  private static void Drain(IEnumerator routine)
  {
    var steps = 0;
    while (steps++ < 10 && routine.MoveNext()) { }
  }
}
