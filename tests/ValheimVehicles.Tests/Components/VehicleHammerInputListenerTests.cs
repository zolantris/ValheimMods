using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class VehicleHammerInputListenerTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private Player? _prevLocalPlayer;
  private ZNet? _prevZNet;
  private ZNetScene? _prevZNetScene;
  private Hud? _prevHud;
  private GameCamera? _prevGameCamera;
  private Chat? _prevChat;
  private object? _prevLocalization;
  private static readonly Type? LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization");
  private static readonly Type? UnityInputType =
    Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule") ?? AccessTools.TypeByName("UnityEngine.Input");
  private static readonly Type? ZInputType =
    Type.GetType("ZInput, assembly_guiutils") ?? AccessTools.TypeByName("ZInput");
  private ConfigEntry<KeyboardShortcut>? _prevKeyboardShortcut;
  private ConfigEntry<string>? _prevGamepadShortcut;
  private bool _prevManualEditMode;
  private bool _prevEditMode;

  private static readonly HashSet<KeyCode> ZInputDownKeys = new();
  private static readonly HashSet<KeyCode> ZInputHeldKeys = new();
  private static readonly HashSet<KeyCode> UnityDownKeys = new();
  private static readonly HashSet<KeyCode> UnityHeldKeys = new();
  private static readonly HashSet<int> UnityMouseButtonsDown = new();
  private static readonly HashSet<string> ZInputDownButtons = new(StringComparer.Ordinal);
  private static readonly HashSet<string> ZInputHeldButtons = new(StringComparer.Ordinal);
  private static bool _gamepadActive;
  private static bool _consoleVisible;
  private static bool _menuVisible;
  private static bool _inventoryVisible;
  private static bool _chatHasFocus;
  private static bool _inLoadingScreen;
  private static bool _playerInPlaceMode;
  private static bool _playerIsTeleporting;
  private static bool _playerInIntro;
  private static bool _playerIsDead;
  private static Piece? _selectedPiece;
  private static int _toggleGuiCallCount;
  private static bool _simulatedGuiOpen;
  private static readonly List<(bool enabled, bool isManual)> SetColliderEditModeCalls = new();
  private static int _activeWaterPoints;
  private static int _destroyAllWaterMaskCalls;
  private static readonly List<WaterZoneController?> TryAcceptWaterMeshCalls = new();
  private static readonly List<string> PlayerMessages = new();
  private static readonly List<bool> ModMessagePromptReadyCalls = new();
  private static object? _mockLocalizationInstance;
  private static int _deleteWaterMaskCalls;
  private static Collider? _physicsRaycastCollider;
  private static readonly Dictionary<int, Collider> RaycastHitColliders = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new(ReferenceEqualityComparer.Instance);
  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private sealed class ReferenceEqualityComparer : IEqualityComparer<Collider>
  {
    public static readonly ReferenceEqualityComparer Instance = new();
    public bool Equals(Collider? x, Collider? y) => ReferenceEquals(x, y);
    public int GetHashCode(Collider obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly MethodInfo UpdateMethod =
    typeof(VehicleHammerInputListener).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-hammer-listener-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);

    _prevLocalPlayer = Player.m_localPlayer;
    _prevZNet = GetSingletonInstance<ZNet>(typeof(ZNet));
    _prevZNetScene = GetSingletonInstance<ZNetScene>(typeof(ZNetScene));
    _prevHud = GetSingletonInstance<Hud>(typeof(Hud));
    _prevGameCamera = GetSingletonInstance<GameCamera>(typeof(GameCamera));
    _prevChat = GetSingletonInstance<Chat>(typeof(Chat));
    _prevLocalization = LocalizationType != null ? GetSingletonInstance<object>(LocalizationType) : null;
    _prevKeyboardShortcut = InputsConfig.VehicleHammerGuiShortcut;
    _prevGamepadShortcut = InputsConfig.VehicleHammerGuiGamepadShortcut;
    _prevManualEditMode = CreativeModeColliderComponent.IsManualEditMode;
    _prevEditMode = CreativeModeColliderComponent.IsEditMode;

    ResetStubState();

    InputsConfig.VehicleHammerGuiShortcut = _configFile.Bind(
      "Input",
      "VehicleHammerGuiShortcut",
      InputsConfig.DefaultVehicleHammerGuiShortcut);
    InputsConfig.VehicleHammerGuiGamepadShortcut = _configFile.Bind(
      "Input",
      "VehicleHammerGuiGamepadShortcut",
      InputsConfig.DefaultVehicleHammerGuiGamepadShortcut);

    _harmony = new Harmony($"com.valheimvehicles.tests.hammerlistener.{Guid.NewGuid():N}");
    ApplyPatches();
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
  }

  [TearDown]
  public void TearDown()
  {
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    _harmony.UnpatchAll(_harmony.Id);
    ResetStubState();
    WaterZoneController.Instances.Clear();

    SetStaticField("m_localPlayer", typeof(Player), _prevLocalPlayer);
    SetSingletonInstance(typeof(ZNet), _prevZNet);
    SetSingletonInstance(typeof(ZNetScene), _prevZNetScene);
    SetSingletonInstance(typeof(Hud), _prevHud);
    SetSingletonInstance(typeof(GameCamera), _prevGameCamera);
    SetSingletonInstance(typeof(Chat), _prevChat);
    if (LocalizationType != null) SetSingletonInstance(LocalizationType, _prevLocalization);
    InputsConfig.VehicleHammerGuiShortcut = _prevKeyboardShortcut!;
    InputsConfig.VehicleHammerGuiGamepadShortcut = _prevGamepadShortcut!;
    CreativeModeColliderComponent.IsManualEditMode = _prevManualEditMode;
    CreativeModeColliderComponent.IsEditMode = _prevEditMode;

    _unity.Dispose();
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  private static void ResetStubState()
  {
    ZInputDownKeys.Clear();
    ZInputHeldKeys.Clear();
    UnityDownKeys.Clear();
    UnityHeldKeys.Clear();
    UnityMouseButtonsDown.Clear();
    ZInputDownButtons.Clear();
    ZInputHeldButtons.Clear();
    _gamepadActive = false;
    _consoleVisible = false;
    _menuVisible = false;
    _inventoryVisible = false;
    _chatHasFocus = false;
    _inLoadingScreen = false;
    _playerInPlaceMode = false;
    _playerIsTeleporting = false;
    _playerInIntro = false;
    _playerIsDead = false;
    _selectedPiece = null;
    _toggleGuiCallCount = 0;
    _simulatedGuiOpen = false;
    SetColliderEditModeCalls.Clear();
    _activeWaterPoints = 0;
    _destroyAllWaterMaskCalls = 0;
    TryAcceptWaterMeshCalls.Clear();
    PlayerMessages.Clear();
    ModMessagePromptReadyCalls.Clear();
    _mockLocalizationInstance = null;
    _deleteWaterMaskCalls = 0;
    _physicsRaycastCollider = null;
    RaycastHitColliders.Clear();
    ColliderBoundsMap.Clear();
    WaterZoneController.Instances.Clear();
    CreativeModeColliderComponent.IsManualEditMode = false;
    CreativeModeColliderComponent.IsEditMode = false;
  }

  private void ApplyPatches()
  {
    // Native UnityEngine Input & Physics stubs (strip original ICall body)
    if (UnityInputType != null)
    {
      PatchStrip(AccessTools.Method(UnityInputType, "GetKeyDown", new[] { typeof(KeyCode) }), nameof(Input_GetKeyDown));
      PatchStrip(AccessTools.Method(UnityInputType, "GetKey", new[] { typeof(KeyCode) }), nameof(Input_GetKey));
      PatchStrip(AccessTools.Method(UnityInputType, "GetMouseButtonDown", new[] { typeof(int) }), nameof(Input_GetMouseButtonDown));
    }
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_Raycast));
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds));
    PatchStrip(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)), nameof(Transform_GetLossyScale));
    PatchStrip(
      AccessTools.Method(typeof(Bounds), nameof(Bounds.IntersectRay), new[] { typeof(Ray), typeof(float).MakeByRefType() }),
      nameof(Bounds_IntersectRay));

    // Valheim ZInput / UI / Player stubs
    if (ZInputType != null)
    {
      PatchPrefix(AccessTools.Method(ZInputType, "IsGamepadActive"), nameof(ZInput_IsGamepadActive));
      PatchPrefix(AccessTools.Method(ZInputType, "GetKeyDown", new[] { typeof(KeyCode), typeof(bool) }), nameof(ZInput_GetKeyDown));
      PatchPrefix(AccessTools.Method(ZInputType, "GetKey", new[] { typeof(KeyCode), typeof(bool) }), nameof(ZInput_GetKey));
      PatchPrefix(AccessTools.Method(ZInputType, "GetButtonDown", new[] { typeof(string) }), nameof(ZInput_GetButtonDown));
      PatchPrefix(AccessTools.Method(ZInputType, "GetButton", new[] { typeof(string) }), nameof(ZInput_GetButton));
    }
    PatchPrefix(AccessTools.Method(typeof(Console), nameof(Console.IsVisible)), nameof(Console_IsVisible));
    PatchPrefix(AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)), nameof(Menu_IsVisible));
    PatchPrefix(AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)), nameof(InventoryGui_IsVisible));
    PatchPrefix(AccessTools.Method(typeof(Chat), nameof(Chat.HasFocus)), nameof(Chat_HasFocus));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "InLoadingScreen"), nameof(ZNetScene_InLoadingScreen));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InPlaceMode)), nameof(Player_InPlaceMode));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)), nameof(Player_IsTeleporting));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InIntro)), nameof(Player_InIntro));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), nameof(Character_IsDead));
    PatchPrefix(
      AccessTools.Method(typeof(Player), nameof(Player.Message), new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }),
      nameof(Character_Message));
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Player), "Start"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Player), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Player), "FixedUpdate"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Player), "LateUpdate"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNet), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNet), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Hud), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Hud), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(GameCamera), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Chat), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Chat), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneController), "Update"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PieceTable), nameof(PieceTable.GetSelectedPiece)), nameof(PieceTable_GetSelectedPiece));
    if (LocalizationType != null)
    {
      PatchPrefix(AccessTools.PropertyGetter(LocalizationType, "instance"), nameof(Localization_GetInstance));
      PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(Localization_Localize));
    }

    // ValheimVehicles integration boundary stubs
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.ToggleVehicleCommandsHud)), nameof(VehicleCommands_ToggleHud));
    PatchPrefix(AccessTools.Method(typeof(VehicleCommands), nameof(VehicleCommands.SetColliderEditMode)), nameof(VehicleCommands_SetColliderEditMode));
    PatchPrefix(AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.GetActivePointCount)), nameof(CustomMesh_GetActivePointCount));
    PatchPrefix(AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.DestroyAll)), nameof(CustomMesh_DestroyAll));
    PatchPrefix(AccessTools.Method(typeof(CustomMeshCreatorComponent), nameof(CustomMeshCreatorComponent.TryAcceptWaterMesh)), nameof(CustomMesh_TryAcceptWaterMesh));
    PatchPrefix(AccessTools.Method(typeof(ModMessagePrompt), nameof(ModMessagePrompt.TryPromptWhenReady)), nameof(ModMessagePrompt_TryPrompt));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.DeleteWaterMask)), nameof(WaterZone_DeleteWaterMask));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleHammerInputListenerTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleHammerInputListenerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleHammerInputListenerTests), nameof(StripOriginalBody)));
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
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int))
        {
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        }
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool Input_GetKeyDown(KeyCode key, ref bool __result) { __result = UnityDownKeys.Contains(key); return false; }
  private static bool Input_GetKey(KeyCode key, ref bool __result) { __result = UnityHeldKeys.Contains(key); return false; }
  private static bool Input_GetMouseButtonDown(int button, ref bool __result) { __result = UnityMouseButtonsDown.Contains(button); return false; }
  private static bool Physics_Raycast(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, QueryTriggerInteraction queryTriggerInteraction, ref bool __result)
  {
    hitInfo = default;
    if (_physicsRaycastCollider != null)
    {
      var handle = 1;
      RaycastHitColliders[handle] = _physicsRaycastCollider;
      object boxed = hitInfo;
      RaycastHitColliderField.SetValue(boxed, handle);
      hitInfo = (RaycastHit)boxed;
      __result = true;
      return false;
    }

    __result = false;
    return false;
  }
  private static bool RaycastHit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    var handle = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = RaycastHitColliders.TryGetValue(handle, out var col) ? col : null;
    return false;
  }
  private static bool Collider_GetBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBoundsMap.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }
  private static bool Transform_GetLossyScale(Transform __instance, ref Vector3 __result)
  {
    __result = __instance.localScale;
    return false;
  }

  private static bool Bounds_IntersectRay(ref Bounds __instance, Ray ray, out float distance, ref bool __result)
  {
    var min = __instance.min;
    var max = __instance.max;
    var tMin = 0f;
    var tMax = float.PositiveInfinity;

    for (var axis = 0; axis < 3; axis++)
    {
      var origin = ray.origin[axis];
      var dir = ray.direction[axis];
      if (Mathf.Abs(dir) < 1e-6f)
      {
        if (origin < min[axis] || origin > max[axis])
        {
          distance = 0f;
          __result = false;
          return false;
        }
      }
      else
      {
        var invDir = 1f / dir;
        var t1 = (min[axis] - origin) * invDir;
        var t2 = (max[axis] - origin) * invDir;
        if (t1 > t2) (t1, t2) = (t2, t1);
        tMin = Mathf.Max(tMin, t1);
        tMax = Mathf.Min(tMax, t2);
        if (tMin > tMax)
        {
          distance = 0f;
          __result = false;
          return false;
        }
      }
    }

    distance = tMin;
    __result = true;
    return false;
  }

  private static bool ZInput_IsGamepadActive(ref bool __result) { __result = _gamepadActive; return false; }
  private static bool ZInput_GetKeyDown(KeyCode key, bool logWarning, ref bool __result) { __result = ZInputDownKeys.Contains(key); return false; }
  private static bool ZInput_GetKey(KeyCode key, bool logWarning, ref bool __result) { __result = ZInputHeldKeys.Contains(key); return false; }
  private static bool ZInput_GetButtonDown(string name, ref bool __result) { __result = ZInputDownButtons.Contains(name); return false; }
  private static bool ZInput_GetButton(string name, ref bool __result) { __result = ZInputHeldButtons.Contains(name); return false; }
  private static bool Console_IsVisible(ref bool __result) { __result = _consoleVisible; return false; }
  private static bool Menu_IsVisible(ref bool __result) { __result = _menuVisible; return false; }
  private static bool InventoryGui_IsVisible(ref bool __result) { __result = _inventoryVisible; return false; }
  private static bool Chat_HasFocus(ref bool __result) { __result = _chatHasFocus; return false; }
  private static bool ZNetScene_InLoadingScreen(ref bool __result) { __result = _inLoadingScreen; return false; }
  private static bool Player_InPlaceMode(ref bool __result) { __result = _playerInPlaceMode; return false; }
  private static bool Player_IsTeleporting(ref bool __result) { __result = _playerIsTeleporting; return false; }
  private static bool Player_InIntro(ref bool __result) { __result = _playerInIntro; return false; }
  private static bool Character_IsDead(ref bool __result) { __result = _playerIsDead; return false; }
  private static bool SkipMethod() => false;
  private static bool Character_Message(string msg)
  {
    PlayerMessages.Add(msg);
    return false;
  }
  private static bool PieceTable_GetSelectedPiece(ref Piece? __result) { __result = _selectedPiece; return false; }
  private static bool Localization_GetInstance(ref object? __result) { __result = _mockLocalizationInstance; return false; }
  private static bool Localization_Localize(string text, ref string __result) { __result = text.Replace("$KEY_Use", "E"); return false; }
  private static bool VehicleCommands_ToggleHud(VehicleGuiTab? targetTab)
  {
    _toggleGuiCallCount++;
    _simulatedGuiOpen = !_simulatedGuiOpen;
    return false;
  }
  private static bool VehicleCommands_SetColliderEditMode(bool enabled, bool isManual)
  {
    SetColliderEditModeCalls.Add((enabled, isManual));
    CreativeModeColliderComponent.IsEditMode = enabled;
    if (isManual)
    {
      CreativeModeColliderComponent.IsManualEditMode = enabled;
    }
    return false;
  }
  private static bool CustomMesh_GetActivePointCount(global::ValheimVehicles.Services.MeshCreatorTypeEnum cType, ref int __result)
  {
    __result = _activeWaterPoints;
    return false;
  }
  private static bool CustomMesh_DestroyAll(global::ValheimVehicles.Services.MeshCreatorTypeEnum cType)
  {
    _destroyAllWaterMaskCalls++;
    _activeWaterPoints = 0;
    return false;
  }
  private static bool CustomMesh_TryAcceptWaterMesh(WaterZoneController? targetToRegenerate, ref bool __result)
  {
    TryAcceptWaterMeshCalls.Add(targetToRegenerate);
    __result = true;
    return false;
  }
  private static bool ModMessagePrompt_TryPrompt(bool isReady)
  {
    ModMessagePromptReadyCalls.Add(isReady);
    return false;
  }
  private static bool WaterZone_DeleteWaterMask(out string? error, ref bool __result)
  {
    error = null;
    _deleteWaterMaskCalls++;
    __result = true;
    return false;
  }

  private void SetupWorldSingletons()
  {
    var znetGo = new GameObject("ZNet");
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    _unity.Registry.RegisterComponent(znetGo, znet);
    SetSingletonInstance(typeof(ZNet), znet);

    var znetSceneGo = new GameObject("ZNetScene");
    var znetScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    _unity.Registry.RegisterComponent(znetSceneGo, znetScene);
    SetSingletonInstance(typeof(ZNetScene), znetScene);

    var hudGo = new GameObject("Hud");
    var hud = (Hud)RuntimeHelpers.GetUninitializedObject(typeof(Hud));
    _unity.Registry.RegisterComponent(hudGo, hud);
    SetSingletonInstance(typeof(Hud), hud);
  }

  private (GameObject go, Player player, VehicleHammerInputListener listener) CreatePlayerWithListener(string name, bool equipHammer)
  {
    var go = new GameObject(name);
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    if (equipHammer)
    {
      EquipVehicleHammer(player);
    }

    var listener = go.AddComponent<VehicleHammerInputListener>();
    return (go, player, listener);
  }

  private static void EquipVehicleHammer(Player player, bool viaDropPrefabOnly = false)
  {
    var item = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = viaDropPrefabOnly ? "$other_name" : WaterZoneEditModeCore.VehicleHammerSharedName
      }
    };
    if (viaDropPrefabOnly)
    {
      item.m_dropPrefab = new GameObject(PrefabNames.VehicleHammer);
    }
    SetInstanceField(player, "m_rightItem", item);
  }

  private static void UnequipRightItem(Player player)
  {
    SetInstanceField(player, "m_rightItem", null);
    SetInstanceField(player, "m_leftItem", null);
  }

  private GameCamera CreateGameCameraAt(Vector3 position, Vector3 forward)
  {
    var camGo = new GameObject("GameCamera");
    camGo.transform.position = position;
    camGo.transform.forward = forward;
    var cam = (GameCamera)RuntimeHelpers.GetUninitializedObject(typeof(GameCamera));
    _unity.Registry.RegisterComponent(camGo, cam);
    SetSingletonInstance(typeof(GameCamera), cam);
    return cam;
  }

  private (WaterZoneController zone, Collider collider) CreateWaterZoneAt(Vector3 position, bool withCollider, Vector3? boundsSize = null)
  {
    var go = new GameObject("WaterZone");
    go.transform.position = position;
    go.transform.localScale = boundsSize ?? new Vector3(4f, 4f, 4f);
    var zone = (WaterZoneController)RuntimeHelpers.GetUninitializedObject(typeof(WaterZoneController));
    _unity.Registry.RegisterComponent(go, zone);
    Collider? col = null;
    if (withCollider)
    {
      col = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
      _unity.Registry.RegisterComponent(go, col);
      zone.collider = col;
      ColliderBoundsMap[col] = new Bounds(position, boundsSize ?? new Vector3(4f, 4f, 4f));
    }

    WaterZoneController.Instances[new ZDOID((long)(WaterZoneController.Instances.Count + 1), 1u)] = zone;
    return (zone, col!);
  }

  private static FieldInfo? FindSingletonField(Type type)
  {
    foreach (var candidate in new[] { "s_instance", "m_instance", "<instance>k__BackingField" })
    {
      var field = type.GetField(candidate, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
      if (field != null) return field;
    }

    foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (field.FieldType == type) return field;
    }

    return null;
  }

  private static T? GetSingletonInstance<T>(Type type)
  {
    var field = FindSingletonField(type);
    return field != null ? (T?)field.GetValue(null) : default;
  }

  private static void SetSingletonInstance(Type type, object? value)
  {
    FindSingletonField(type)?.SetValue(null, value);
  }

  private static void SetStaticField(string fieldName, Type type, object? value)
  {
    var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, value);
  }

  private static void SetStaticProperty(Type type, string propertyName, object? value)
  {
    var prop = type.GetProperty(propertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    prop?.SetValue(null, value);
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

  [Test]
  public void Update_WithRemotePeerPlayerInScene_TriggersGuiToggleExactlyOncePerKeypress_Regression()
  {
    SetupWorldSingletons();
    var (_, localPlayer, localListener) = CreatePlayerWithListener("Player_MpA", equipHammer: true);
    var (_, _, remoteListener) = CreatePlayerWithListener("Player_MpB", equipHammer: true);
    SetStaticField("m_localPlayer", typeof(Player), localPlayer);

    Assert.That(localListener.IsOwnedByLocalPlayer(localPlayer), Is.True);
    Assert.That(remoteListener.IsOwnedByLocalPlayer(localPlayer), Is.False);
    Assert.That(localListener.IsOwnedByLocalPlayer(null), Is.False);

    // Press Shift + Mouse2 once while both Player listeners tick in the same frame.
    UnityHeldKeys.Add(KeyCode.LeftShift);
    UnityDownKeys.Add(KeyCode.Mouse2);

    _unity.StepUpdate();

    // Regression: previously both local and remote listeners fired ToggleVehicleCommandsHud()
    // in the same frame (count=2), opening and immediately closing the GUI.
    Assert.That(_toggleGuiCallCount, Is.EqualTo(1));
    Assert.That(_simulatedGuiOpen, Is.True);

    // Second keypress cleanly toggles the panel closed.
    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(2));
    Assert.That(_simulatedGuiOpen, Is.False);
  }

  [Test]
  public void Awake_DestroysDuplicateListenerOnSamePlayer()
  {
    SetupWorldSingletons();
    var (go, localPlayer, firstListener) = CreatePlayerWithListener("Player_Local", equipHammer: true);
    SetStaticField("m_localPlayer", typeof(Player), localPlayer);

    var duplicate = go.AddComponent<VehicleHammerInputListener>();
    Assert.That(firstListener != null, Is.True);
    Assert.That(duplicate == null, Is.True);

    UnityHeldKeys.Add(KeyCode.LeftShift);
    UnityDownKeys.Add(KeyCode.Mouse2);
    _unity.StepUpdate();

    Assert.That(_toggleGuiCallCount, Is.EqualTo(1));
  }

  [Test]
  public void Update_ExitsSafelyWhenSingletonsMissingOrLocalPlayerChangesOrWithoutOwnerPlayer()
  {
    var (_, firstPlayer, firstListener) = CreatePlayerWithListener("Player_Old", equipHammer: true);
    var orphanGo = new GameObject("OrphanListener");
    var orphanListener = orphanGo.AddComponent<VehicleHammerInputListener>();

    // Missing ZNet / ZNetScene -> no-op
    UnityHeldKeys.Add(KeyCode.LeftShift);
    UnityDownKeys.Add(KeyCode.Mouse2);
    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(0));

    // ZNet + ZNetScene set, but Player.m_localPlayer is null -> no-op
    SetupWorldSingletons();
    SetStaticField("m_localPlayer", typeof(Player), null);
    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(0));

    // Switch local player (e.g. respawn) -> old listener stops, new listener handles input
    var (_, respawnedPlayer, respawnedListener) = CreatePlayerWithListener("Player_New", equipHammer: true);
    SetStaticField("m_localPlayer", typeof(Player), respawnedPlayer);

    Assert.That(orphanListener.IsOwnedByLocalPlayer(respawnedPlayer), Is.False);
    Assert.That(firstListener.IsOwnedByLocalPlayer(respawnedPlayer), Is.False);
    Assert.That(respawnedListener.IsOwnedByLocalPlayer(respawnedPlayer), Is.True);

    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(1));

    // Unequipping hammer stops hotkey triggers
    UnequipRightItem(respawnedPlayer);
    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(1));
  }

  [Test]
  public void OnHammerEquippedAndUnequipped_OnlyAffectLocalPlayer()
  {
    SetupWorldSingletons();
    var localGo = new GameObject("Player_Local");
    var localPlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(localGo, localPlayer);

    var remoteGo = new GameObject("Player_Remote");
    var remotePlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(remoteGo, remotePlayer);

    SetStaticField("m_localPlayer", typeof(Player), localPlayer);

    // Null and remote player are ignored
    VehicleHammerInputListener.OnHammerEquipped(null!);
    VehicleHammerInputListener.OnHammerEquipped(remotePlayer);
    Assert.That(remoteGo.GetComponent<VehicleHammerInputListener>() == null, Is.True);

    // Unequip when local player has no listener yet is safe
    VehicleHammerInputListener.OnHammerUnequipped(null!);
    VehicleHammerInputListener.OnHammerUnequipped(remotePlayer);
    VehicleHammerInputListener.OnHammerUnequipped(localPlayer);

    // Equip adds and enables listener on local player
    VehicleHammerInputListener.OnHammerEquipped(localPlayer);
    var listener = localGo.GetComponent<VehicleHammerInputListener>();
    Assert.That(listener != null, Is.True);
    Assert.That(listener.enabled, Is.True);

    // Calling equip again re-enables existing listener without adding duplicate
    listener.enabled = false;
    VehicleHammerInputListener.OnHammerEquipped(localPlayer);
    Assert.That(listener.enabled, Is.True);

    // Unequip resets edit mode visibility after hammer had activated it
    EquipVehicleHammer(localPlayer);
    var pieceTable = (PieceTable)RuntimeHelpers.GetUninitializedObject(typeof(PieceTable));
    SetInstanceField(localPlayer, "m_buildPieces", pieceTable);
    _playerInPlaceMode = true;
    var creatorGo = new GameObject(PrefabNames.CustomWaterMaskCreator);
    var creatorPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(creatorGo, creatorPiece);
    _selectedPiece = creatorPiece;
    _unity.StepUpdate();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.True);

    VehicleHammerInputListener.OnHammerUnequipped(localPlayer);
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.False);
  }

  [Test]
  public void IsHoldingCustomHammer_AndIsCustomHammerItem_HandleAllItemSlotsAndNulls()
  {
    Assert.That(VehicleHammerInputListener.IsHoldingCustomHammer(null!), Is.False);
    Assert.That(VehicleHammerInputListener.IsCustomHammerItem(null), Is.False);
    Assert.That(VehicleHammerInputListener.IsCustomHammerItem(new ItemDrop.ItemData { m_shared = null }), Is.False);

    var go = new GameObject("Player_WeaponCheck");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);

    // No weapon equipped
    Assert.That(VehicleHammerInputListener.IsHoldingCustomHammer(player), Is.False);

    // Matched via m_dropPrefab name on m_rightItem
    EquipVehicleHammer(player, viaDropPrefabOnly: true);
    Assert.That(VehicleHammerInputListener.IsHoldingCustomHammer(player), Is.True);

    // Fallback to GetCurrentWeapon() via m_leftItem when m_rightItem is not the hammer
    SetInstanceField(player, "m_rightItem", new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$sword",
        m_itemType = ItemDrop.ItemData.ItemType.OneHandedWeapon
      }
    });
    SetInstanceField(player, "m_leftItem", new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = WaterZoneEditModeCore.VehicleHammerSharedName,
        m_itemType = ItemDrop.ItemData.ItemType.OneHandedWeapon
      }
    });
    Assert.That(VehicleHammerInputListener.IsHoldingCustomHammer(player), Is.False);

    SetInstanceField(player, "m_rightItem", null);
    Assert.That(VehicleHammerInputListener.IsHoldingCustomHammer(player), Is.True);
  }

  [Test]
  public void ShouldSuppressHammerRemovePiece_AndUiBlockingChecks_BehaveCorrectly()
  {
    SetupWorldSingletons();
    var (_, localPlayer, _) = CreatePlayerWithListener("Player_Local", equipHammer: true);
    var (_, remotePlayer, _) = CreatePlayerWithListener("Player_Remote", equipHammer: true);
    SetStaticField("m_localPlayer", typeof(Player), localPlayer);

    UnityHeldKeys.Add(KeyCode.LeftShift);

    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(null), Is.False);
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(remotePlayer), Is.False);
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.True);

    // UI blocking checks: Console, Menu, Inventory, Chat focus
    _consoleVisible = true;
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.False);
    _consoleVisible = false;

    _menuVisible = true;
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.False);
    _menuVisible = false;

    _inventoryVisible = true;
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.False);
    _inventoryVisible = false;

    var chatGo = new GameObject("Chat");
    var chat = (Chat)RuntimeHelpers.GetUninitializedObject(typeof(Chat));
    _unity.Registry.RegisterComponent(chatGo, chat);
    SetSingletonInstance(typeof(Chat), chat);
    _chatHasFocus = true;
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.False);
    _chatHasFocus = false;

    // Fallback defaults when InputsConfig entries are null + gamepad chord
    InputsConfig.VehicleHammerGuiShortcut = null!;
    InputsConfig.VehicleHammerGuiGamepadShortcut = null!;
    UnityHeldKeys.Clear();
    _gamepadActive = true;
    ZInputHeldButtons.Add("JoyAltKeys");
    Assert.That(VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(localPlayer), Is.True);

    // Gamepad hotkey trigger in Update when InputsConfig entries are null
    ZInputDownButtons.Add("JoyRemove");
    _unity.StepUpdate();
    Assert.That(_toggleGuiCallCount, Is.EqualTo(1));
  }

  [Test]
  public void WaterMeshVisibility_AcceptDeleteEraser_AndReticleHoverText_WorkCorrectly()
  {
    SetupWorldSingletons();
    var (_, localPlayer, _) = CreatePlayerWithListener("Player_Local", equipHammer: true);
    SetStaticField("m_localPlayer", typeof(Player), localPlayer);

    var pieceTable = (PieceTable)RuntimeHelpers.GetUninitializedObject(typeof(PieceTable));
    SetInstanceField(localPlayer, "m_buildPieces", pieceTable);
    _playerInPlaceMode = true;

    // Select WaterMaskPointCreator piece -> enables edit mode automatically
    var creatorGo = new GameObject(PrefabNames.CustomWaterMaskCreator);
    var creatorPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(creatorGo, creatorPiece);
    _selectedPiece = creatorPiece;

    _unity.StepUpdate();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.True);
    Assert.That(ModMessagePromptReadyCalls[^1], Is.True);

    // LeftAlt peek hides overlays temporarily, second LeftAlt restores them
    UnityDownKeys.Add(KeyCode.LeftAlt);
    _unity.StepUpdate();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.False);

    _unity.StepUpdate();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.True);
    UnityDownKeys.Clear();

    // Hover prompt without Localization, then with Localization + targeted existing mask
    _activeWaterPoints = 0;
    var promptZero = VehicleHammerInputListener.GetWaterMeshReticleHoverText(localPlayer);
    Assert.That(promptZero, Does.Contain("Water Mask Creator (0/"));

    if (LocalizationType != null)
    {
      _mockLocalizationInstance = RuntimeHelpers.GetUninitializedObject(LocalizationType);
    }
    CreateGameCameraAt(Vector3.zero, Vector3.forward);
    var (zone, zoneCollider) = CreateWaterZoneAt(new Vector3(0f, 0f, 5f), withCollider: true);
    _physicsRaycastCollider = zoneCollider;
    _activeWaterPoints = CustomMeshCreatorCore.GetRequiredPointCount(global::ValheimVehicles.Services.MeshCreatorTypeEnum.WaterMask);

    var promptReady = VehicleHammerInputListener.GetWaterMeshReticleHoverText(localPlayer);
    Assert.That(promptReady, Does.Contain("Replace looked-at water mask"));

    // Use button accepts water mesh using looked-at Physics.Raycast hit
    ZInputDownButtons.Add("Use");
    _unity.StepUpdate();
    Assert.That(TryAcceptWaterMeshCalls.Count, Is.EqualTo(1));
    Assert.That(TryAcceptWaterMeshCalls[0], Is.SameAs(zone));

    // Bounds ray-intersection fallback (no Physics.Raycast hit, zone without collider uses transform bounds)
    _physicsRaycastCollider = null;
    WaterZoneController.Instances.Clear();
    var (fallbackZone, _) = CreateWaterZoneAt(new Vector3(0f, 0f, 8f), withCollider: false);
    _unity.StepUpdate();
    Assert.That(TryAcceptWaterMeshCalls.Count, Is.EqualTo(2));
    Assert.That(TryAcceptWaterMeshCalls[1], Is.SameAs(fallbackZone));

    // Shift + Use deletes all water mask points and sends center message
    UnityHeldKeys.Add(KeyCode.LeftShift);
    _unity.StepUpdate();
    Assert.That(_destroyAllWaterMaskCalls, Is.EqualTo(1));
    Assert.That(PlayerMessages, Does.Contain("Deleted all water mask points"));
    UnityHeldKeys.Clear();
    ZInputDownButtons.Clear();

    // WaterMaskEraser + middle click deletes looked-at water mask
    var eraserGo = new GameObject(PrefabNames.ShipWaterMaskEraser);
    var eraserPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(eraserGo, eraserPiece);
    _selectedPiece = eraserPiece;
    WaterZoneController.Instances.Clear();
    var (_, eraserTargetCol) = CreateWaterZoneAt(new Vector3(0f, 0f, 6f), withCollider: true);
    _physicsRaycastCollider = eraserTargetCol;
    UnityMouseButtonsDown.Add(2);
    _unity.StepUpdate();
    Assert.That(_deleteWaterMaskCalls, Is.EqualTo(1));
    UnityMouseButtonsDown.Clear();

    // Switching to non-water piece disables auto edit mode
    var otherGo = new GameObject("wood_floor");
    var otherPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(otherGo, otherPiece);
    _selectedPiece = otherPiece;
    _activeWaterPoints = 0;
    _unity.StepUpdate();
    Assert.That(CreativeModeColliderComponent.IsEditMode, Is.False);
    Assert.That(VehicleHammerInputListener.GetWaterMeshReticleHoverText(localPlayer), Is.Null);
    Assert.That(VehicleHammerInputListener.GetWaterMeshReticleHoverText(null), Is.Null);

    // Loading screen prevents ModMessagePrompt readiness
    _inLoadingScreen = true;
    _unity.StepUpdate();
    Assert.That(ModMessagePromptReadyCalls[^1], Is.False);
  }
}
