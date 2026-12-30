using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using VehicleTools.Integrations;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class HarnessMechanismComponentTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private sealed class RefEq : IEqualityComparer<object>
  {
    public static readonly RefEq Instance = new();
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class FakeLineRendererState
  {
    public bool Enabled;
    public float WidthMultiplier;
    public LineTextureMode TextureMode;
    public bool UseWorldSpace;
    public int PositionCount;
    public Material? Material;
    public Color StartColor = Color.white;
    public Color EndColor = Color.white;
    public readonly Dictionary<int, Vector3> Positions = new();
  }

  private sealed class FakeZdoStore
  {
    public long OwnerPeerId = 100L;
    public readonly Dictionary<string, bool> Bools = new();
    public readonly Dictionary<string, long> Longs = new();
    public readonly Dictionary<string, float> Floats = new();
  }

  private static readonly FieldInfo SuppressedPlayersField =
    typeof(HarnessMechanismComponent).GetField("SuppressedPlayers", AnyMember)!;
  private static readonly FieldInfo ActiveHarnessByPlayerField =
    typeof(HarnessMechanismComponent).GetField("ActiveHarnessByPlayer", AnyMember)!;
  private static readonly FieldInfo HarnessObjectField =
    typeof(HarnessMechanismComponent).GetField("m_harnessObject", AnyMember)!;
  private static readonly FieldInfo HarnessInteractableField =
    typeof(HarnessMechanismComponent).GetField("m_harnessInteractable", AnyMember)!;
  private static readonly FieldInfo PlayerHarnessVisualField =
    typeof(HarnessMechanismComponent).GetField("m_playerHarnessVisual", AnyMember)!;
  private static readonly FieldInfo RpcRegisteredField =
    typeof(HarnessMechanismComponent).GetField("m_rpcRegistered", AnyMember)!;
  private static readonly FieldInfo DefaultArialSdfField =
    typeof(HoverFadeText).GetField("s_DefaultArialSdf", AnyMember)!;
  private static readonly FieldInfo FontAssetMaterialField =
    typeof(TMP_FontAsset).GetField("m_Material", AnyMember)!;
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", AnyMember)!;
  private static readonly FieldInfo CharacterBodyField =
    typeof(Character).GetField("m_body", AnyMember)!;
  private static readonly FieldInfo CharacterAnimatorField =
    typeof(Character).GetField("m_animator", AnyMember)!;
  private static readonly FieldInfo HumanoidVisEquipmentField =
    typeof(Humanoid).GetField("m_visEquipment", AnyMember)!;
  private static readonly Type ZInputType =
    Type.GetType("ZInput, assembly_guiutils")
    ?? AccessTools.TypeByName("ZInput")!;
  private static readonly FieldInfo ZNetViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", AnyMember)!;
  private static readonly FieldInfo BoundConfigKeysField =
    typeof(BepInExConfigUtils).GetField("BoundKeys", AnyMember)!;

  private static readonly Dictionary<LineRenderer, FakeLineRendererState> LineStates = new(RefEq.Instance);
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new(RefEq.Instance);
  private static readonly Dictionary<BoxCollider, bool> BoxTriggers = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, FakeZdoStore> ZdoStoresByView = new(RefEq.Instance);
  private static readonly Dictionary<ZDO, FakeZdoStore> ZdoStoresByZdo = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, ZDO?> ZdoByView = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, bool> ValidByView = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, bool> OwnerByView = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, bool> AllowClaimByView = new(RefEq.Instance);
  private static readonly Dictionary<ZNetView, int> ClaimCountByView = new(RefEq.Instance);
  private static readonly List<(ZNetView View, long Target, string Name, object[] Args)> SentRpcs = new();
  private static readonly Dictionary<long, Player> PlayersById = new();
  private static readonly Dictionary<Player, long> IdsByPlayer = new(RefEq.Instance);
  private static readonly Dictionary<Player, bool> AttachedByPlayer = new(RefEq.Instance);
  private static readonly Dictionary<Player, bool> TakeInputByPlayer = new(RefEq.Instance);
  private static readonly Dictionary<Player, GameObject?> HoverObjectByPlayer = new(RefEq.Instance);
  private static readonly Dictionary<Player, int> AttachStartCount = new(RefEq.Instance);
  private static readonly Dictionary<Player, int> AttachStopCount = new(RefEq.Instance);
  private static readonly Dictionary<VisEquipment, int> ModelIndexByVis = new(RefEq.Instance);
  private static readonly Dictionary<Animator, Dictionary<HumanBodyBones, Transform>> BonesByAnimator = new(RefEq.Instance);
  private static readonly List<(Player Player, MessageHud.MessageType Type, string Text)> PlayerMessages = new();
  private static readonly HashSet<KeyCode> HeldKeys = new();
  private static readonly HashSet<KeyCode> DownKeys = new();
  private static readonly HashSet<string> HeldButtons = new();
  private static readonly HashSet<string> DownButtons = new();
  private static readonly Dictionary<TMP_Text, TMP_FontAsset?> TmpFonts = new(RefEq.Instance);
  private static readonly Dictionary<TMP_Text, Material?> TmpFontMaterials = new(RefEq.Instance);
  private static readonly Dictionary<TMP_Text, Color> TmpColors = new(RefEq.Instance);
  private static readonly Dictionary<TMP_Text, List<OTL_FeatureTag>?> TmpFontFeatures = new(RefEq.Instance);
  private static readonly Dictionary<TMP_Text, float> TmpOutlineWidths = new(RefEq.Instance);
  private static readonly Dictionary<TMP_Text, string> TmpTexts = new(RefEq.Instance);
  private static readonly Dictionary<Rigidbody, bool> DetectCollisionsByBody = new(RefEq.Instance);
  private static readonly List<(Rigidbody Body, Vector3 Force, ForceMode Mode)> AppliedForces = new();
  private static readonly Dictionary<VehiclePiecesController, Bounds> BoundsByVehicle = new(RefEq.Instance);
  private static readonly List<HarnessMechanismComponent> ConfigPanelOpenedFor = new();

  private static Camera? _fakeMainCamera;
  private static TMP_FontAsset? _fakeDefaultFontAsset;
  private static bool _dispatchRpcImmediately = true;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private ConfigFile _configFile = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private object? _prevLocalPlayer;
  private GameObject? _prevRaftMast;
  private GameObject? _prevPlayerHarnessPrefab;
  private bool _prevHasHudEnabled;

  [SetUp]
  public void SetUp()
  {
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _prevLocalPlayer = PlayerLocalField.GetValue(null);
    _prevRaftMast = LoadValheimAssets.raftMast;
    _prevPlayerHarnessPrefab = LoadValheimVehicleAssets.PlayerHarness;
    _prevHasHudEnabled = HoverFadeText.hasHudEnabled;
    HoverFadeText.hasHudEnabled = true;
    DefaultArialSdfField.SetValue(null, null);

    ClearStaticHarnessCollections();
    ClearTestDictionaries();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);

    _harmony = new Harmony($"com.valheimvehicles.tests.harness.{Guid.NewGuid():N}");
    InstallPatches();

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_harness_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    ((HashSet<string>)BoundConfigKeysField.GetValue(null)!).Clear();
    new PrefabConfig().OnBindConfig(_configFile);

    _fakeDefaultFontAsset = CreateFakeFontAsset("HarnessDefaultTMP");
    CreateMainCamera(new Vector3(0f, 2f, -5f));
    LoadValheimAssets.raftMast = null;
    LoadValheimVehicleAssets.PlayerHarness = null;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ClearStaticHarnessCollections();
    ClearTestDictionaries();
    PlayerLocalField.SetValue(null, _prevLocalPlayer);
    LoadValheimAssets.raftMast = _prevRaftMast;
    LoadValheimVehicleAssets.PlayerHarness = _prevPlayerHarnessPrefab;
    HoverFadeText.hasHudEnabled = _prevHasHudEnabled;
    DefaultArialSdfField.SetValue(null, null);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }
  }

  private static void ClearStaticHarnessCollections()
  {
    ((HashSet<long>)SuppressedPlayersField.GetValue(null)!).Clear();
    ((Dictionary<long, HarnessMechanismComponent>)ActiveHarnessByPlayerField.GetValue(null)!).Clear();
  }

  private static void ClearTestDictionaries()
  {
    LineStates.Clear();
    BoxSizes.Clear();
    BoxTriggers.Clear();
    ZdoStoresByView.Clear();
    ZdoStoresByZdo.Clear();
    ZdoByView.Clear();
    ValidByView.Clear();
    OwnerByView.Clear();
    AllowClaimByView.Clear();
    ClaimCountByView.Clear();
    SentRpcs.Clear();
    PlayersById.Clear();
    IdsByPlayer.Clear();
    AttachedByPlayer.Clear();
    TakeInputByPlayer.Clear();
    HoverObjectByPlayer.Clear();
    AttachStartCount.Clear();
    AttachStopCount.Clear();
    ModelIndexByVis.Clear();
    BonesByAnimator.Clear();
    PlayerMessages.Clear();
    HeldKeys.Clear();
    DownKeys.Clear();
    HeldButtons.Clear();
    DownButtons.Clear();
    TmpFonts.Clear();
    TmpFontMaterials.Clear();
    TmpColors.Clear();
    TmpFontFeatures.Clear();
    TmpOutlineWidths.Clear();
    TmpTexts.Clear();
    BoundsByVehicle.Clear();
    DetectCollisionsByBody.Clear();
    AppliedForces.Clear();
    ConfigPanelOpenedFor.Clear();
    _fakeMainCamera = null;
    _fakeDefaultFontAsset = null;
    _dispatchRpcImmediately = true;
  }

  private void InstallPatches()
  {
    void PatchSkip(Type type, string methodName, Type[]? paramTypes = null)
    {
      var method = paramTypes != null
        ? AccessTools.Method(type, methodName, paramTypes)
        : AccessTools.DeclaredMethod(type, methodName);
      if (method != null)
      {
        _harmony.Patch(
          method,
          prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(SkipPrefix)),
          transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
      }
    }

    void PatchProp(Type type, string propName, string? getterName, string? setterName)
    {
      if (getterName != null)
      {
        var getter = AccessTools.PropertyGetter(type, propName);
        if (getter != null)
        {
          _harmony.Patch(
            getter,
            prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), getterName),
            transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
        }
      }

      if (setterName != null)
      {
        var setter = AccessTools.PropertySetter(type, propName);
        if (setter != null)
        {
          _harmony.Patch(
            setter,
            prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), setterName),
            transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
        }
      }
    }

    void PatchMethod(MethodBase? target, string prefixName)
    {
      if (target != null)
      {
        _harmony.Patch(
          target,
          prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), prefixName),
          transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
      }
    }

    // Skip Valheim MonoBehaviour lifecycles that should not execute on uninitialized test stubs
    PatchSkip(typeof(ZNetView), "Awake");
    PatchSkip(typeof(ZNetView), "OnEnable");
    PatchSkip(typeof(ZNetView), "Start");
    PatchSkip(typeof(ZNetView), "OnDisable");
    PatchSkip(typeof(ZNetView), "OnDestroy");
    PatchSkip(typeof(Character), "Awake");
    PatchSkip(typeof(Character), "OnEnable");
    PatchSkip(typeof(Character), "Start");
    PatchSkip(typeof(Character), "Update");
    PatchSkip(typeof(Character), "FixedUpdate");
    PatchSkip(typeof(Character), "LateUpdate");
    PatchSkip(typeof(Character), "OnDisable");
    PatchSkip(typeof(Character), "OnDestroy");
    PatchSkip(typeof(Humanoid), "Awake");
    PatchSkip(typeof(Humanoid), "OnEnable");
    PatchSkip(typeof(Humanoid), "Start");
    PatchSkip(typeof(Humanoid), "Update");
    PatchSkip(typeof(Humanoid), "FixedUpdate");
    PatchSkip(typeof(Humanoid), "LateUpdate");
    PatchSkip(typeof(Humanoid), "OnDisable");
    PatchSkip(typeof(Humanoid), "OnDestroy");
    PatchSkip(typeof(Player), "Awake");
    PatchSkip(typeof(Player), "OnEnable");
    PatchSkip(typeof(Player), "Start");
    PatchSkip(typeof(Player), "Update");
    PatchSkip(typeof(Player), "FixedUpdate");
    PatchSkip(typeof(Player), "LateUpdate");
    PatchSkip(typeof(Player), "OnDisable");
    PatchSkip(typeof(Player), "OnDestroy");
    PatchSkip(typeof(VisEquipment), "Awake");
    PatchSkip(typeof(VisEquipment), "OnEnable");
    PatchSkip(typeof(VisEquipment), "Start");
    PatchSkip(typeof(VisEquipment), "Update");
    PatchSkip(typeof(VisEquipment), "LateUpdate");
    PatchSkip(typeof(VehiclePiecesController), "Awake");
    PatchSkip(typeof(VehiclePiecesController), "OnEnable");
    PatchSkip(typeof(VehiclePiecesController), "Start");
    PatchSkip(typeof(VehiclePiecesController), "Update");
    PatchSkip(typeof(VehiclePiecesController), "FixedUpdate");
    PatchSkip(typeof(VehiclePiecesController), "LateUpdate");
    PatchSkip(typeof(VehiclePiecesController), "OnDisable");
    PatchSkip(typeof(VehiclePiecesController), "OnDestroy");

    // LineRenderer
    PatchProp(typeof(Renderer), nameof(Renderer.enabled), nameof(GetRendererEnabled), nameof(SetRendererEnabled));
    PatchProp(typeof(Renderer), nameof(Renderer.material), nameof(GetRendererMaterial), nameof(SetRendererMaterial));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier), nameof(GetLineWidth), nameof(SetLineWidth));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.textureMode), nameof(GetLineTextureMode), nameof(SetLineTextureMode));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace), nameof(GetLineUseWorldSpace), nameof(SetLineUseWorldSpace));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.positionCount), nameof(GetLinePositionCount), nameof(SetLinePositionCount));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.startColor), nameof(GetLineStartColor), nameof(SetLineStartColor));
    PatchProp(typeof(LineRenderer), nameof(LineRenderer.endColor), nameof(GetLineEndColor), nameof(SetLineEndColor));
    PatchMethod(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition)), nameof(SetLinePosition));

    // BoxCollider / Collider
    PatchProp(typeof(Collider), nameof(Collider.isTrigger), nameof(GetIsTrigger), nameof(SetIsTrigger));
    PatchProp(typeof(BoxCollider), nameof(BoxCollider.size), nameof(GetBoxSize), nameof(SetBoxSize));

    // ZNetView & ZDO
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership));
    PatchMethod(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));
    PatchMethod(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      nameof(ZNetView_InvokeRPC));

    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)), nameof(ZDO_GetOwner));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }), nameof(ZDO_GetBool));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }), nameof(ZDO_SetBool));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetLong), new[] { typeof(string), typeof(long) }), nameof(ZDO_GetLong));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(long) }), nameof(ZDO_SetLong));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }), nameof(ZDO_GetFloat));
    PatchMethod(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }), nameof(ZDO_SetFloat));

    // Player / Character / VisEquipment / Animator
    PatchMethod(AccessTools.Method(typeof(Player), nameof(Player.GetPlayer), new[] { typeof(long) }), nameof(Player_GetPlayer));
    PatchMethod(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), nameof(Player_GetPlayerID));
    PatchMethod(AccessTools.Method(typeof(Player), "TakeInput"), nameof(Player_TakeInput));
    PatchMethod(AccessTools.Method(typeof(Player), nameof(Player.GetHoverObject)), nameof(Player_GetHoverObject));
    PatchAllByName(typeof(Character), nameof(Character.IsAttached), nameof(Character_IsAttached));
    PatchAllByName(typeof(Player), nameof(Player.IsAttached), nameof(Character_IsAttached));
    PatchAllByName(typeof(Character), nameof(Character.AttachStart), nameof(Character_AttachStart));
    PatchAllByName(typeof(Player), nameof(Player.AttachStart), nameof(Character_AttachStart));
    PatchAllByName(typeof(Character), nameof(Character.AttachStop), nameof(Character_AttachStop));
    PatchAllByName(typeof(Player), nameof(Player.AttachStop), nameof(Character_AttachStop));
    PatchAllMessageMethods(typeof(Character));
    PatchAllMessageMethods(typeof(Player));
    PatchMethod(AccessTools.Method(typeof(VisEquipment), nameof(VisEquipment.GetModelIndex)), nameof(VisEquipment_GetModelIndex));
    PatchMethod(AccessTools.Method(typeof(Animator), nameof(Animator.GetBoneTransform), new[] { typeof(HumanBodyBones) }), nameof(Animator_GetBoneTransform));

    // Input & ZInput
    PatchMethod(AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) }), nameof(Input_GetKey));
    PatchMethod(AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) }), nameof(Input_GetKeyDown));
    PatchMethod(AccessTools.Method(ZInputType, "GetButton", new[] { typeof(string) }), nameof(ZInput_GetButton));
    PatchMethod(AccessTools.Method(ZInputType, "GetButtonDown", new[] { typeof(string) }), nameof(ZInput_GetButtonDown));

    // LayerMask / VehiclePiecesController / HarnessConfiguratorPanel / Rigidbody extras / Instantiate
    PatchMethod(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(LayerMask_NameToLayer));
    PatchMethod(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetVehicleBounds)), nameof(Vehicle_GetBounds));
    PatchMethod(AccessTools.Method(typeof(HarnessConfiguratorPanel), nameof(HarnessConfiguratorPanel.Open)), nameof(ConfigPanel_Open));
    PatchProp(typeof(Rigidbody), nameof(Rigidbody.detectCollisions), nameof(GetDetectCollisions), nameof(SetDetectCollisions));
    PatchMethod(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }),
      nameof(Rigidbody_AddForce));
    PatchMethod(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingle", new[] { typeof(UnityEngine.Object) }),
      nameof(Object_InternalCloneSingle));

    // TMP / HoverFadeText support
    PatchSkip(typeof(TextMeshPro), "Awake");
    PatchSkip(typeof(TextMeshPro), "OnEnable");
    PatchSkip(typeof(TextMeshPro), "OnDisable");
    PatchSkip(typeof(TextMeshPro), "SetAllDirty");
    PatchSkip(typeof(TextMeshPro), "SetLayoutDirty");
    PatchSkip(typeof(TextMeshPro), "SetVerticesDirty");
    PatchSkip(typeof(TextMeshPro), "SetMaterialDirty");
    PatchSkip(typeof(TextMeshPro), "Rebuild", new[] { typeof(UnityEngine.UI.CanvasUpdate) });
    PatchProp(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset), nameof(GetDefaultFontAsset), null);
    PatchProp(typeof(TMP_Asset), nameof(TMP_Asset.material), nameof(GetFontAssetMaterial), null);
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.font), nameof(GetTmpFont), nameof(SetTmpFont));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.fontMaterial), nameof(GetTmpFontMaterial), nameof(SetTmpFontMaterial));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.color), nameof(GetTmpColor), nameof(SetTmpColor));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.fontFeatures), nameof(GetTmpFontFeatures), nameof(SetTmpFontFeatures));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.outlineWidth), nameof(GetTmpOutlineWidth), nameof(SetTmpOutlineWidth));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.text), nameof(GetTmpText), nameof(SetTmpText));
    var setOutlineThickness = AccessTools.Method(typeof(TextMeshPro), "SetOutlineThickness", new[] { typeof(float) });
    if (setOutlineThickness != null) PatchMethod(setOutlineThickness, nameof(SkipPrefix));
    PatchProp(typeof(Camera), nameof(Camera.main), nameof(GetMainCamera), null);
    PatchMethod(AccessTools.Method(typeof(Transform), nameof(Transform.LookAt), new[] { typeof(Transform) }), nameof(SkipPrefix));
  }

  private void PatchAllByName(Type type, string methodName, string prefixName)
  {
    foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
    {
      if (method.Name != methodName) continue;
      _harmony.Patch(
        method,
        prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), prefixName),
        transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
    }
  }

  private void PatchAllMessageMethods(Type type)
  {
    foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
    {
      if (method.Name != "Message") continue;
      var parameters = method.GetParameters();
      if (parameters.Length >= 2 && parameters[0].ParameterType == typeof(MessageHud.MessageType) && parameters[1].ParameterType == typeof(string))
      {
        _harmony.Patch(
          method,
          prefix: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(Character_Message)),
          transpiler: new HarmonyMethod(typeof(HarnessMechanismComponentTests), nameof(StripOriginalBody)));
      }
    }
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

  private static bool SkipPrefix() => false;

  private static FakeLineRendererState GetLineState(LineRenderer lr)
  {
    if (!LineStates.TryGetValue(lr, out var state))
    {
      state = new FakeLineRendererState();
      LineStates[lr] = state;
    }
    return state;
  }

  private static bool GetRendererEnabled(Renderer __instance, ref bool __result)
  {
    __result = __instance is LineRenderer lr && GetLineState(lr).Enabled;
    return false;
  }

  private static bool SetRendererEnabled(Renderer __instance, bool value)
  {
    if (__instance is LineRenderer lr) GetLineState(lr).Enabled = value;
    return false;
  }

  private static bool GetRendererMaterial(Renderer __instance, ref Material? __result)
  {
    __result = __instance is LineRenderer lr ? GetLineState(lr).Material : null;
    return false;
  }

  private static bool SetRendererMaterial(Renderer __instance, Material? value)
  {
    if (__instance is LineRenderer lr) GetLineState(lr).Material = value;
    return false;
  }

  private static bool GetLineWidth(LineRenderer __instance, ref float __result)
  {
    __result = GetLineState(__instance).WidthMultiplier;
    return false;
  }

  private static bool SetLineWidth(LineRenderer __instance, float value)
  {
    GetLineState(__instance).WidthMultiplier = value;
    return false;
  }

  private static bool GetLineTextureMode(LineRenderer __instance, ref LineTextureMode __result)
  {
    __result = GetLineState(__instance).TextureMode;
    return false;
  }

  private static bool SetLineTextureMode(LineRenderer __instance, LineTextureMode value)
  {
    GetLineState(__instance).TextureMode = value;
    return false;
  }

  private static bool GetLineUseWorldSpace(LineRenderer __instance, ref bool __result)
  {
    __result = GetLineState(__instance).UseWorldSpace;
    return false;
  }

  private static bool SetLineUseWorldSpace(LineRenderer __instance, bool value)
  {
    GetLineState(__instance).UseWorldSpace = value;
    return false;
  }

  private static bool GetLinePositionCount(LineRenderer __instance, ref int __result)
  {
    __result = GetLineState(__instance).PositionCount;
    return false;
  }

  private static bool SetLinePositionCount(LineRenderer __instance, int value)
  {
    GetLineState(__instance).PositionCount = value;
    return false;
  }

  private static bool GetLineStartColor(LineRenderer __instance, ref Color __result)
  {
    __result = GetLineState(__instance).StartColor;
    return false;
  }

  private static bool SetLineStartColor(LineRenderer __instance, Color value)
  {
    GetLineState(__instance).StartColor = value;
    return false;
  }

  private static bool GetLineEndColor(LineRenderer __instance, ref Color __result)
  {
    __result = GetLineState(__instance).EndColor;
    return false;
  }

  private static bool SetLineEndColor(LineRenderer __instance, Color value)
  {
    GetLineState(__instance).EndColor = value;
    return false;
  }

  private static bool SetLinePosition(LineRenderer __instance, int index, Vector3 position)
  {
    GetLineState(__instance).Positions[index] = position;
    return false;
  }

  private static bool GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = __instance is BoxCollider bc && BoxTriggers.TryGetValue(bc, out var t) && t;
    return false;
  }

  private static bool SetIsTrigger(Collider __instance, bool value)
  {
    if (__instance is BoxCollider bc) BoxTriggers[bc] = value;
    return false;
  }

  private static bool GetBoxSize(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxSizes.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }

  private static bool SetBoxSize(BoxCollider __instance, Vector3 value)
  {
    BoxSizes[__instance] = value;
    return false;
  }

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = ValidByView.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = OwnerByView.TryGetValue(__instance, out var o) && o;
    return false;
  }

  private static bool ZNetView_ClaimOwnership(ZNetView __instance)
  {
    ClaimCountByView[__instance] = ClaimCountByView.TryGetValue(__instance, out var c) ? c + 1 : 1;
    if (!AllowClaimByView.TryGetValue(__instance, out var allow) || allow)
    {
      OwnerByView[__instance] = true;
      if (ZdoStoresByView.TryGetValue(__instance, out var store))
      {
        store.OwnerPeerId = 1L;
      }
    }
    return false;
  }

  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    ZdoByView.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZNetView_InvokeRPC(ZNetView __instance, long targetID, string method, params object[] parameters)
  {
    SentRpcs.Add((__instance, targetID, method, parameters));
    if (_dispatchRpcImmediately &&
        ZNetViewFunctionsField.GetValue(__instance) is System.Collections.IDictionary functions)
    {
      var key = method.GetStableHashCode();
      var routedMethod = functions.Contains(key) ? functions[key] : null;
      var actionField = routedMethod?.GetType().GetField("m_action", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (actionField?.GetValue(routedMethod) is Delegate del)
      {
        var args = new object[parameters.Length + 1];
        args[0] = 1L;
        for (var i = 0; i < parameters.Length; i++)
        {
          args[i + 1] = parameters[i] is ZPackage pkg ? new ZPackage(pkg.GetArray()) : parameters[i];
        }
        del.DynamicInvoke(args);
      }
    }
    return false;
  }

  private static bool ZDO_GetOwner(ZDO __instance, ref long __result)
  {
    __result = ZdoStoresByZdo.TryGetValue(__instance, out var s) ? s.OwnerPeerId : 0L;
    return false;
  }

  private static bool ZDO_GetBool(ZDO __instance, string name, bool defaultValue, ref bool __result)
  {
    __result = ZdoStoresByZdo.TryGetValue(__instance, out var s) && s.Bools.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool ZDO_SetBool(ZDO __instance, string name, bool value)
  {
    if (ZdoStoresByZdo.TryGetValue(__instance, out var s)) s.Bools[name] = value;
    return false;
  }

  private static bool ZDO_GetLong(ZDO __instance, string name, long defaultValue, ref long __result)
  {
    __result = ZdoStoresByZdo.TryGetValue(__instance, out var s) && s.Longs.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool ZDO_SetLong(ZDO __instance, string name, long value)
  {
    if (ZdoStoresByZdo.TryGetValue(__instance, out var s)) s.Longs[name] = value;
    return false;
  }

  private static bool ZDO_GetFloat(ZDO __instance, string name, float defaultValue, ref float __result)
  {
    __result = ZdoStoresByZdo.TryGetValue(__instance, out var s) && s.Floats.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool ZDO_SetFloat(ZDO __instance, string name, float value)
  {
    if (ZdoStoresByZdo.TryGetValue(__instance, out var s)) s.Floats[name] = value;
    return false;
  }

  private static bool Player_GetPlayer(long playerID, ref Player? __result)
  {
    PlayersById.TryGetValue(playerID, out __result);
    return false;
  }

  private static bool Player_GetPlayerID(Player __instance, ref long __result)
  {
    __result = IdsByPlayer.TryGetValue(__instance, out var id) ? id : 0L;
    return false;
  }

  private static bool Player_TakeInput(Player __instance, ref bool __result)
  {
    __result = !TakeInputByPlayer.TryGetValue(__instance, out var take) || take;
    return false;
  }

  private static bool Player_GetHoverObject(Player __instance, ref GameObject? __result)
  {
    HoverObjectByPlayer.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Character_IsAttached(Character __instance, ref bool __result)
  {
    __result = __instance is Player p && AttachedByPlayer.TryGetValue(p, out var a) && a;
    return false;
  }

  private static bool Character_AttachStart(Character __instance)
  {
    if (__instance is Player p)
    {
      AttachedByPlayer[p] = true;
      AttachStartCount[p] = AttachStartCount.TryGetValue(p, out var c) ? c + 1 : 1;
    }
    return false;
  }

  private static bool Character_AttachStop(Character __instance)
  {
    if (__instance is Player p)
    {
      AttachedByPlayer[p] = false;
      AttachStopCount[p] = AttachStopCount.TryGetValue(p, out var c) ? c + 1 : 1;
    }
    return false;
  }

  private static bool Character_Message(Character __instance, MessageHud.MessageType type, string msg)
  {
    if (__instance is Player p) PlayerMessages.Add((p, type, msg));
    return false;
  }

  private static bool VisEquipment_GetModelIndex(VisEquipment __instance, ref int __result)
  {
    __result = ModelIndexByVis.TryGetValue(__instance, out var idx) ? idx : 0;
    return false;
  }

  private static bool Animator_GetBoneTransform(Animator __instance, HumanBodyBones humanBoneId, ref Transform? __result)
  {
    __result = BonesByAnimator.TryGetValue(__instance, out var map) && map.TryGetValue(humanBoneId, out var t) ? t : null;
    return false;
  }

  private static bool Input_GetKey(KeyCode key, ref bool __result)
  {
    __result = HeldKeys.Contains(key);
    return false;
  }

  private static bool Input_GetKeyDown(KeyCode key, ref bool __result)
  {
    __result = DownKeys.Contains(key);
    return false;
  }

  private static bool ZInput_GetButton(string name, ref bool __result)
  {
    __result = HeldButtons.Contains(name);
    return false;
  }

  private static bool ZInput_GetButtonDown(string name, ref bool __result)
  {
    __result = DownButtons.Contains(name);
    return false;
  }

  private static bool LayerMask_NameToLayer(string layerName, ref int __result)
  {
    __result = layerName switch
    {
      "UI" => 5,
      "piece_nonsolid" => 12,
      _ => 0
    };
    return false;
  }

  private static bool Vehicle_GetBounds(VehiclePiecesController __instance, ref Bounds __result)
  {
    __result = BoundsByVehicle.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one * 10f);
    return false;
  }

  private static bool ConfigPanel_Open(HarnessMechanismComponent harness)
  {
    ConfigPanelOpenedFor.Add(harness);
    return false;
  }

  private static bool GetDetectCollisions(Rigidbody __instance, ref bool __result)
  {
    __result = !DetectCollisionsByBody.TryGetValue(__instance, out var v) || v;
    return false;
  }

  private static bool SetDetectCollisions(Rigidbody __instance, bool value)
  {
    DetectCollisionsByBody[__instance] = value;
    return false;
  }

  private static bool Rigidbody_AddForce(Rigidbody __instance, Vector3 force, ForceMode mode)
  {
    AppliedForces.Add((__instance, force, mode));
    return false;
  }

  private static bool Object_InternalCloneSingle(UnityEngine.Object data, ref UnityEngine.Object __result)
  {
    if (data is GameObject source)
    {
      var clone = new GameObject(source.name + "(Clone)");
      clone.transform.localScale = source.transform.localScale;
      foreach (var rb in source.GetComponents<Rigidbody>()) clone.AddComponent<Rigidbody>();
      foreach (var box in source.GetComponents<BoxCollider>()) clone.AddComponent<BoxCollider>();
      foreach (var lr in source.GetComponents<LineRenderer>()) clone.AddComponent<LineRenderer>();
      __result = clone;
      return false;
    }

    __result = data;
    return false;
  }

  private static bool GetDefaultFontAsset(ref TMP_FontAsset? __result)
  {
    __result = _fakeDefaultFontAsset;
    return false;
  }

  private static bool GetFontAssetMaterial(TMP_Asset __instance, ref Material? __result)
  {
    __result = __instance is TMP_FontAsset ? (Material?)FontAssetMaterialField.GetValue(__instance) : null;
    return false;
  }

  private static bool GetTmpFont(TMP_Text __instance, ref TMP_FontAsset? __result)
  {
    TmpFonts.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFont(TMP_Text __instance, TMP_FontAsset? value)
  {
    TmpFonts[__instance] = value;
    return false;
  }

  private static bool GetTmpFontMaterial(TMP_Text __instance, ref Material? __result)
  {
    TmpFontMaterials.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFontMaterial(TMP_Text __instance, Material? value)
  {
    TmpFontMaterials[__instance] = value;
    return false;
  }

  private static bool GetTmpColor(TMP_Text __instance, ref Color __result)
  {
    __result = TmpColors.TryGetValue(__instance, out var c) ? c : Color.white;
    return false;
  }

  private static bool SetTmpColor(TMP_Text __instance, Color value)
  {
    TmpColors[__instance] = value;
    return false;
  }

  private static bool GetTmpFontFeatures(TMP_Text __instance, ref List<OTL_FeatureTag>? __result)
  {
    TmpFontFeatures.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFontFeatures(TMP_Text __instance, List<OTL_FeatureTag>? value)
  {
    TmpFontFeatures[__instance] = value;
    return false;
  }

  private static bool GetTmpOutlineWidth(TMP_Text __instance, ref float __result)
  {
    __result = TmpOutlineWidths.TryGetValue(__instance, out var w) ? w : 0f;
    return false;
  }

  private static bool SetTmpOutlineWidth(TMP_Text __instance, float value)
  {
    TmpOutlineWidths[__instance] = value;
    return false;
  }

  private static bool GetTmpText(TMP_Text __instance, ref string __result)
  {
    __result = TmpTexts.TryGetValue(__instance, out var t) ? t : string.Empty;
    return false;
  }

  private static bool SetTmpText(TMP_Text __instance, string value)
  {
    TmpTexts[__instance] = value;
    return false;
  }

  private static bool GetMainCamera(ref Camera? __result)
  {
    __result = _fakeMainCamera;
    return false;
  }

  private TMP_FontAsset CreateFakeFontAsset(string name)
  {
    var fontAsset = (TMP_FontAsset)RuntimeHelpers.GetUninitializedObject(typeof(TMP_FontAsset));
    _unity.Registry.SetName(fontAsset, name);
    var mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    _unity.Registry.SetName(mat, $"{name}_Mat");
    FontAssetMaterialField.SetValue(fontAsset, mat);
    return fontAsset;
  }

  private Camera CreateMainCamera(Vector3 position)
  {
    var camGo = new GameObject("MainCamera");
    camGo.transform.position = position;
    var cam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    _unity.Registry.RegisterComponent(camGo, cam);
    _fakeMainCamera = cam;
    return cam;
  }

  private (HarnessMechanismComponent Harness, ZNetView NetView, FakeZdoStore Store, GameObject Go) CreateHarness(
    bool validNetView = true,
    bool isOwner = true,
    long ownerPeerId = 1L,
    bool withChildren = true,
    Vector3? position = null)
  {
    var go = new GameObject("ValheimVehicles_HarnessMechanism");
    go.SetActive(false);
    if (position.HasValue) go.transform.position = position.Value;

    if (withChildren)
    {
      var attach = new GameObject("seat_attach_point");
      attach.transform.SetParent(go.transform, false);
      attach.transform.localPosition = new Vector3(0f, 0.25f, 0f);

      var ropeAttach = new GameObject("ropeattachpoint");
      ropeAttach.transform.SetParent(go.transform, false);
      ropeAttach.transform.localPosition = new Vector3(0f, 0.75f, 0f);

      var returnPt = new GameObject("returnpoint");
      returnPt.transform.SetParent(go.transform, false);
      returnPt.transform.localPosition = new Vector3(0f, 1.0f, 0f);
    }

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewFunctionsField.SetValue(nview, Activator.CreateInstance(ZNetViewFunctionsField.FieldType));
    _unity.Registry.RegisterComponent(go, nview);

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var store = new FakeZdoStore { OwnerPeerId = ownerPeerId };
    ZdoStoresByView[nview] = store;
    ZdoStoresByZdo[zdo] = store;
    ZdoByView[nview] = validNetView ? zdo : null;
    ValidByView[nview] = validNetView;
    OwnerByView[nview] = isOwner;
    AllowClaimByView[nview] = true;

    var harness = go.AddComponent<HarnessMechanismComponent>();
    go.SetActive(true);
    return (harness, nview, store, go);
  }

  private (Player Player, Rigidbody Body, Transform ChestBone, GameObject Go) CreatePlayer(
    long playerId,
    Vector3 position,
    bool setAsLocal = true,
    int modelIndex = 0)
  {
    var go = new GameObject($"Player_{playerId}");
    go.transform.position = position;
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    var rb = go.AddComponent<Rigidbody>();
    CharacterBodyField.SetValue(player, rb);

    var chestGo = new GameObject("Chest");
    chestGo.transform.SetParent(go.transform, false);
    chestGo.transform.localPosition = new Vector3(0f, 1.2f, 0f);
    var animator = (Animator)RuntimeHelpers.GetUninitializedObject(typeof(Animator));
    _unity.Registry.RegisterComponent(go, animator);
    CharacterAnimatorField.SetValue(player, animator);
    BonesByAnimator[animator] = new Dictionary<HumanBodyBones, Transform>
    {
      [HumanBodyBones.Chest] = chestGo.transform
    };

    var vis = (VisEquipment)RuntimeHelpers.GetUninitializedObject(typeof(VisEquipment));
    _unity.Registry.RegisterComponent(go, vis);
    HumanoidVisEquipmentField.SetValue(player, vis);
    ModelIndexByVis[vis] = modelIndex;

    PlayersById[playerId] = player;
    IdsByPlayer[player] = playerId;
    TakeInputByPlayer[player] = true;
    AttachedByPlayer[player] = false;
    if (setAsLocal) PlayerLocalField.SetValue(null, player);

    return (player, rb, chestGo.transform, go);
  }

  [Test]
  public void HoverMode_HoldShiftEFor2Point5Seconds_ActivatesFreezesShowsPopupAndInstantDeactivates()
  {
    var (harness, _, _, _) = CreateHarness(position: Vector3.zero);
    var (player, rb, chest, _) = CreatePlayer(42L, new Vector3(0f, -4f, 3f));

    // Attach player via Interact
    Assert.That(harness.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(42L));
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player), Is.True);

    // Hold Shift+W from Free -> must NOT activate hover mode
    HeldKeys.Add(KeyCode.LeftShift);
    HeldKeys.Add(KeyCode.W);
    _unity.StepUpdate(1.0f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));
    HeldKeys.Remove(KeyCode.W);

    // Hold Shift+E for 1.2s -> charging popup shown, still Free
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate(1.2f);
    _unity.StepLateUpdate();

    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(harness.StatusPopup, Is.Not.Null);
    Assert.That(harness.StatusPopup.transform.parent, Is.SameAs(harness.transform));
    Assert.That(harness.StatusPopup.gameObject.activeSelf, Is.True);
    Assert.That(harness.StatusPopup.GetCurrentText(), Is.EqualTo("Hover Mode (1.2s / 2.5s)"));
    Assert.That(
      harness.StatusPopup.transform.position,
      Is.EqualTo(chest.position + HarnessCore.DefaultHoverPopupOffset));

    // Release Shift+E early -> charge resets and popup hides immediately
    HeldKeys.Remove(KeyCode.E);
    _unity.StepUpdate(0.1f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(harness.StatusPopup.gameObject.activeSelf, Is.False);

    // Hold Shift+E across 2.5s -> enters Holding, latches so continuing to hold does not turn off
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate(1.5f);
    _unity.StepUpdate(1.1f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(harness.StatusPopup.gameObject.activeSelf, Is.True);
    Assert.That(harness.StatusPopup.hideTextTimer, Is.Zero);
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Hover Mode: Holding"));
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Shift + W"));
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Shift + S"));
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Shift + E"));

    // Keep holding Shift+E -> still Holding (latched)
    _unity.StepUpdate(1.0f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Holding));

    // FixedUpdate freezes player velocity and holds offset
    rb.linearVelocity = new Vector3(0f, -15f, 0f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.linearVelocity, Is.EqualTo(Vector3.zero));

    // Release Shift+E, then hold Shift+W -> Ascending
    HeldKeys.Remove(KeyCode.E);
    _unity.StepUpdate(0.05f);
    HeldKeys.Add(KeyCode.W);
    _unity.StepUpdate(0.1f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Ascending));
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Hover Mode: Ascending"));
    _unity.StepFixedUpdate(0.5f);
    _rbModule.SimulateStep();
    Assert.That(player.transform.position.y, Is.GreaterThan(-4f));

    // Switch to Shift+S -> Descending
    HeldKeys.Remove(KeyCode.W);
    HeldKeys.Add(KeyCode.S);
    _unity.StepUpdate(0.1f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Descending));
    Assert.That(harness.StatusPopup.GetCurrentText(), Does.Contain("Hover Mode: Descending"));
    var yBeforeDescend = player.transform.position.y;
    _unity.StepFixedUpdate(0.5f);
    _rbModule.SimulateStep();
    Assert.That(player.transform.position.y, Is.LessThan(yBeforeDescend));

    // Press Shift+E again -> INSTANT deactivation, flashes transient Hover Mode: Off popup
    HeldKeys.Remove(KeyCode.S);
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate(0.01f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(harness.StatusPopup.gameObject.activeSelf, Is.True);
    Assert.That(harness.StatusPopup.GetCurrentText(), Is.EqualTo("Hover Mode: Off"));
    Assert.That(harness.StatusPopup.hideTextTimer, Is.EqualTo(HarnessCore.DefaultHoverDeactivateFadeSeconds));

    // Release Shift+E -> popup remains in transient fade while tracking player
    HeldKeys.Remove(KeyCode.E);
    HeldKeys.Remove(KeyCode.LeftShift);
    _unity.StepUpdate(0.05f);
    _unity.StepLateUpdate();
    Assert.That(harness.StatusPopup.gameObject.activeSelf, Is.True);
  }

  [Test]
  public void ReleaseHarness_FixesNonOwnerUnownedInvalidZdoAndShiftLineInteractBugs()
  {
    // Case 1: Non-owner with claimable ZDO releases reliably and writes ZDO.
    var (harness, nview, store, _) = CreateHarness(validNetView: true, isOwner: true);
    var (player, _, _, _) = CreatePlayer(10L, new Vector3(0f, 0f, 3f));

    harness.Interact(player, hold: false, alt: false);
    Assert.That(store.Bools[HarnessMechanismComponent.Key_BeltActive], Is.True);

    // Simulate another peer taking ownership of the ZDO.
    OwnerByView[nview] = false;
    store.OwnerPeerId = 999L;

    // Pressing E on harness mechanism claims ownership and releases!
    harness.Interact(player, hold: false, alt: false);
    Assert.That(ClaimCountByView[nview], Is.GreaterThanOrEqualTo(1));
    Assert.That(store.Bools[HarnessMechanismComponent.Key_BeltActive], Is.False);
    Assert.That(harness.BeltPlayerId, Is.Zero);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player), Is.False);

    // Case 2: Non-owner where ClaimOwnership does NOT flip IsOwner immediately ->
    // optimistic release clears local state and next Update() does NOT re-attach from stale ZDO!
    OwnerByView[nview] = true;
    harness.Interact(player, hold: false, alt: false);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(10L));
    _unity.StepUpdate(0.02f);

    OwnerByView[nview] = false;
    AllowClaimByView[nview] = false;
    _dispatchRpcImmediately = false;
    SentRpcs.Clear();

    // Release via HarnessLineInteractable with Shift held even when alt == false!
    var lineInteractable = (HarnessLineInteractable)HarnessInteractableField.GetValue(harness)!;
    HeldKeys.Add(KeyCode.LeftShift);
    Assert.That(lineInteractable.Interact(player, hold: false, alt: false), Is.True);
    HeldKeys.Remove(KeyCode.LeftShift);

    Assert.That(SentRpcs, Has.Count.EqualTo(1));
    Assert.That(SentRpcs[0].Name, Is.EqualTo("RPC_HarnessRequest"));
    Assert.That(harness.BeltPlayerId, Is.Zero);

    // Next Update with stale ZDO still showing BeltActive=true must NOT re-attach the player!
    _unity.StepUpdate(0.02f);
    Assert.That(harness.BeltPlayerId, Is.Zero);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player), Is.False);

    // Case 3: Invalid/null ZNetView still releases locally instead of trapping the player.
    _dispatchRpcImmediately = true;
    AllowClaimByView[nview] = true;
    OwnerByView[nview] = true;
    store.Bools[HarnessMechanismComponent.Key_BeltActive] = false;
    store.Longs[HarnessMechanismComponent.Key_PlayerId] = 0L;
    _unity.StepUpdate(0.02f);

    harness.Interact(player, hold: false, alt: false);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(10L));
    ValidByView[nview] = false;
    harness.ReleaseHarness(player);
    Assert.That(harness.BeltPlayerId, Is.Zero);
  }

  [Test]
  public void RegisterRpc_RetriesWhenNetViewBecomesValidAfterAwake_AndLineColliderTrimsNearAnchor()
  {
    var (harness, nview, store, _) = CreateHarness(validNetView: false, isOwner: true);
    // Chest bone sits +1.2y above player root, so y = -0.45 puts torso at (0, 0.75, 0.4) — 0.4m from anchor.
    var (player, _, _, _) = CreatePlayer(22L, new Vector3(0f, -0.45f, 0.4f));

    // Awake ran while ZNetView was invalid -> must NOT mark m_rpcRegistered true.
    Assert.That((bool)RpcRegisteredField.GetValue(harness)!, Is.False);

    // Become valid later and initialize controls -> registers RPCs cleanly.
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoStoresByZdo[zdo] = store;
    ZdoByView[nview] = zdo;
    ValidByView[nview] = true;

    harness.InitializeControls(nview);
    Assert.That((bool)RpcRegisteredField.GetValue(harness)!, Is.True);

    harness.Interact(player, hold: false, alt: false);
    _unity.StepLateUpdate();

    // Player right next to anchor -> rope collider disabled so harness mechanism stays clickable!
    var harnessObj = (GameObject)HarnessObjectField.GetValue(harness)!;
    Assert.That(harnessObj.activeSelf, Is.False);

    // Move player away -> rope collider enabled with anchor clearance trimmed.
    player.transform.position = new Vector3(0f, 0f, 4f);
    _unity.StepLateUpdate();
    Assert.That(harnessObj.activeSelf, Is.True);
    var box = harnessObj.GetComponent<BoxCollider>();
    Assert.That(BoxSizes[box].z, Is.LessThan(Vector3.Distance(new Vector3(0f, 0.75f, 0f), player.transform.position + new Vector3(0f, 1.2f, 0f))));
  }

  [Test]
  public void LookingAtHarnessOrLine_PreventsHoverActivation_AndLineHoverTextReflectsState()
  {
    var (harness, _, _, harnessGo) = CreateHarness();
    var (player, _, _, _) = CreatePlayer(33L, new Vector3(0f, 0f, 3f));
    var lineInteractable = (HarnessLineInteractable)HarnessInteractableField.GetValue(harness)!;
    var harnessObj = (GameObject)HarnessObjectField.GetValue(harness)!;

    harness.Interact(player, hold: false, alt: false);
    _unity.StepLateUpdate();

    // Looking at harness mechanism itself while holding Shift+E must not activate hover.
    HoverObjectByPlayer[player] = harnessGo;
    HeldKeys.Add(KeyCode.LeftShift);
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate(3.0f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));

    // Looking at harness line while holding Shift+E must not activate hover either.
    HoverObjectByPlayer[player] = harnessObj;
    _unity.StepUpdate(3.0f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Free));

    // Hover text when Free vs Holding
    Assert.That(lineInteractable.GetHoverName(), Is.EqualTo(ToolsTranslations.Harness_Name));
    Assert.That(lineInteractable.GetHoverOffset(), Is.Zero);
    Assert.That(lineInteractable.GetHoverText(), Is.EqualTo(ToolsTranslations.Harness_LineReleaseText));
    Assert.That(lineInteractable.UseItem(player, null!), Is.False);
    Assert.That(lineInteractable.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(lineInteractable.Interact(null!, hold: false, alt: false), Is.False);

    // Look away, release Shift+E, then activate hover mode -> line hover text includes Shift + E release hint.
    HoverObjectByPlayer[player] = null;
    HeldKeys.Remove(KeyCode.E);
    _unity.StepUpdate(0.05f);
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate(2.6f);
    Assert.That(harness.CurrentSuspensionMode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(lineInteractable.GetHoverText(), Does.Contain("Hover Mode: Holding"));
    Assert.That(lineInteractable.GetHoverText(), Does.Contain("Shift + E"));

    // Alt interact on harness mechanism opens configurator panel.
    Assert.That(harness.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(ConfigPanelOpenedFor, Does.Contain(harness));
    Assert.That(harness.GetHoverName(), Is.EqualTo(ToolsTranslations.Harness_Name));
    Assert.That(harness.GetHoverOffset(), Is.Zero);
    Assert.That(harness.GetHoverText(), Is.EqualTo(ToolsTranslations.Harness_HoverText));
    Assert.That(harness.UseItem(player, null!), Is.False);
    Assert.That(harness.Interact(player, hold: true, alt: false), Is.False);
    Assert.That(harness.Interact(null!, hold: false, alt: false), Is.False);
  }

  [Test]
  public void WindBackBounceDistanceConfigAndStaleOccupant_BehaveCorrectly()
  {
    var (harness, nview, store, _) = CreateHarness(position: Vector3.zero);
    var (player, rb, _, _) = CreatePlayer(50L, new Vector3(0f, 0f, 3f));

    harness.Interact(player, hold: false, alt: false);
    harness.SetMaxDistance(12f);
    harness.SetBounceAtMaxDistance(true);
    Assert.That(harness.MaxHarnessDistance, Is.EqualTo(12f));
    Assert.That(harness.BounceAtMaxDistance, Is.True);

    // Non-owner RPC path for SetMaxDistance and SetBounceAtMaxDistance
    OwnerByView[nview] = false;
    _dispatchRpcImmediately = false;
    SentRpcs.Clear();
    harness.SetMaxDistance(15f);
    harness.SetBounceAtMaxDistance(false);
    Assert.That(SentRpcs, Has.Count.EqualTo(2));
    OwnerByView[nview] = true;
    _dispatchRpcImmediately = true;
    harness.SetMaxDistance(10f);
    harness.SetBounceAtMaxDistance(true);

    // Bounce at max distance clamps position and reflects outward velocity.
    player.transform.position = new Vector3(0f, 0.75f, 12f);
    rb.linearVelocity = new Vector3(0f, 0f, 10f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.linearVelocity.z, Is.LessThan(0f));

    // Disable bounce -> exceeding max distance triggers wind-back and returns to returnpoint.
    harness.SetBounceAtMaxDistance(false);
    player.transform.position = new Vector3(0f, 0.75f, 15f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.True);
    for (var i = 0; i < 40; i++)
    {
      _unity.StepFixedUpdate(0.05f);
      _rbModule.SimulateStep();
    }
    Assert.That(rb.isKinematic, Is.False);
    Assert.That(player.transform.position, Is.EqualTo(new Vector3(0f, 1f, 0f)));

    // Global pull via Crouch + Jump triggers wind-back too.
    player.transform.position = new Vector3(0f, 0.75f, 5f);
    HeldButtons.Add("Crouch");
    DownButtons.Add("Jump");
    _unity.StepUpdate(0.02f);
    HeldButtons.Clear();
    DownButtons.Clear();
    Assert.That(rb.isKinematic, Is.True);

    // Player attaching to a chair ends wind-back.
    AttachedByPlayer[player] = true;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.False);
    AttachedByPlayer[player] = false;

    // Stale occupant missing beyond grace period is auto-released by owner.
    PlayersById.Remove(50L);
    _unity.StepUpdate(1.5f);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(50L));
    _unity.StepUpdate(2.0f);
    Assert.That(harness.BeltPlayerId, Is.Zero);
    Assert.That(store.Bools[HarnessMechanismComponent.Key_BeltActive], Is.False);
  }

  [Test]
  public void MultiHarnessConflictForcedSeatOverlayAndVehicleDistance_WorkAsExpected()
  {
    var overlayPrefab = new GameObject("PlayerHarnessPrefab");
    overlayPrefab.AddComponent<BoxCollider>();
    LoadValheimVehicleAssets.PlayerHarness = overlayPrefab;

    var vehicleGo = new GameObject("Vehicle");
    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(vehicleGo, piecesController);
    BoundsByVehicle[piecesController] = new Bounds(Vector3.zero, new Vector3(6f, 6f, 6f));

    var (harness1, _, store1, go1) = CreateHarness(position: Vector3.zero);
    go1.transform.SetParent(vehicleGo.transform, false);
    var (harness2, _, _, _) = CreateHarness(position: new Vector3(2f, 0f, 0f));
    var (player1, _, _, _) = CreatePlayer(61L, new Vector3(0f, 0f, 2f), setAsLocal: true, modelIndex: 1);
    var (player2, _, _, _) = CreatePlayer(62L, new Vector3(2f, 0f, 2f), setAsLocal: false);

    Assert.That(harness1.IsOnVehicle, Is.True);
    harness1.SetMaxDistance(5f);

    // Player 1 attaches to harness1 -> overlay created & parented to chest bone.
    harness1.Interact(player1, hold: false, alt: false);
    _unity.StepLateUpdate();
    var overlay = (GameObject?)PlayerHarnessVisualField.GetValue(harness1);
    Assert.That(overlay, Is.Not.Null);
    Assert.That(overlay!.name, Is.EqualTo("ValheimVehicles_PlayerHarness_Overlay"));

    // Player 1 cannot attach to harness2 while attached to harness1.
    harness2.Interact(player1, hold: false, alt: false);
    Assert.That(harness2.BeltPlayerId, Is.Not.EqualTo(61L));
    Assert.That(PlayerMessages, Has.Some.Matches<(Player, MessageHud.MessageType, string)>(
      m => m.Item3.Contains("Release your current harness")));

    // Player 2 cannot steal harness1 while player 1 is present.
    harness1.Interact(player2, hold: false, alt: false);
    Assert.That(harness1.BeltPlayerId, Is.EqualTo(61L));
    Assert.That(PlayerMessages, Has.Some.Matches<(Player, MessageHud.MessageType, string)>(
      m => m.Item3 == "$msg_inuse"));

    // Forced seat ZDO sync attaches & detaches local player cleanly.
    store1.Bools[HarnessMechanismComponent.Key_ForcedSeat] = true;
    _unity.StepUpdate(0.02f);
    Assert.That(AttachStartCount[player1], Is.EqualTo(1));

    store1.Bools[HarnessMechanismComponent.Key_ForcedSeat] = false;
    _unity.StepUpdate(0.02f);
    // AttachStop is called once prior to AttachStart on entry and once on exit.
    Assert.That(AttachStopCount[player1], Is.EqualTo(2));

    // Destroying harness1 cleans up overlay, popup, suppression, and active harness map.
    UnityEngine.Object.DestroyImmediate(go1);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player1), Is.False);

    // Player 1 can now cleanly attach to harness2.
    harness2.Interact(player1, hold: false, alt: false);
    Assert.That(harness2.BeltPlayerId, Is.EqualTo(61L));
  }

  [Test]
  public void AwakeFallbacksTorsoHierarchyGuardsAndRpcBranches_AreCovered()
  {
    // Awake with raftMast material and belt_anchor fallback (no ropeattachpoint)
    var mastGo = new GameObject("RaftMast");
    var mastLine = mastGo.AddComponent<LineRenderer>();
    var mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    mastLine.material = mat;
    LoadValheimAssets.raftMast = mastGo;

    var customGo = new GameObject("CustomHarness");
    customGo.SetActive(false);
    var beltAnchor = new GameObject("belt_anchor");
    beltAnchor.transform.SetParent(customGo.transform, false);
    beltAnchor.transform.localPosition = new Vector3(0f, 0.5f, 0f);
    var customHarness = customGo.AddComponent<HarnessMechanismComponent>();
    customGo.SetActive(true);
    var customLine = customGo.GetComponent<LineRenderer>();
    Assert.That(customLine, Is.Not.Null);
    Assert.That(customLine.material, Is.Not.Null);
    LoadValheimAssets.raftMast = null;

    // RequestSelfPull returns false when null or not tethered
    Assert.That(customHarness.RequestSelfPull(null!), Is.False);
    var (player, rb, chest, playerGo) = CreatePlayer(71L, new Vector3(0f, 0f, 3f));
    Assert.That(customHarness.RequestSelfPull(player), Is.False);

    // Local wind-back fallback when m_nview == null
    var (harnessNoNv, _, _, _) = CreateHarness(validNetView: false, isOwner: true);
    harnessNoNv.m_nview = null;
    Assert.That(harnessNoNv.Interact(player, hold: false, alt: false), Is.True);
    harnessNoNv.SetMaxDistance(10f);
    harnessNoNv.SetBounceAtMaxDistance(true);
    typeof(HarnessMechanismComponent).GetField("m_beltActive", AnyMember)!.SetValue(harnessNoNv, true);
    typeof(HarnessMechanismComponent).GetField("m_beltPlayerId", AnyMember)!.SetValue(harnessNoNv, 71L);
    typeof(HarnessMechanismComponent).GetField("m_beltPlayer", AnyMember)!.SetValue(harnessNoNv, player);
    Assert.That(harnessNoNv.RequestSelfPull(player), Is.True);
    Assert.That(rb.isKinematic, Is.True);
    UnityEngine.Object.DestroyImmediate(harnessNoNv.gameObject);

    // Non-owner RPC guard branches and null package handling
    var (harness, nview, store, _) = CreateHarness(validNetView: true, isOwner: false, ownerPeerId: 999L);
    var rpcSetMax = typeof(HarnessMechanismComponent).GetMethod("RPC_HarnessSetMaxDistance", AnyMember)!;
    var rpcSetBounce = typeof(HarnessMechanismComponent).GetMethod("RPC_HarnessSetBounceMode", AnyMember)!;
    var rpcReq = typeof(HarnessMechanismComponent).GetMethod("RPC_HarnessRequest", AnyMember)!;
    var rpcReturn = typeof(HarnessMechanismComponent).GetMethod("RPC_HarnessReturnToSafePoint", AnyMember)!;
    Assert.DoesNotThrow(() => rpcSetMax.Invoke(harness, new object[] { 2L, 15f }));
    Assert.DoesNotThrow(() => rpcSetBounce.Invoke(harness, new object[] { 2L, true }));
    Assert.DoesNotThrow(() => rpcReq.Invoke(harness, new object[] { 2L, null! }));
    Assert.DoesNotThrow(() => rpcReturn.Invoke(harness, new object[] { 2L, 999L }));
    Assert.DoesNotThrow(() => harness.ReleaseHarness(null!));
    Assert.DoesNotThrow(() => harness.ReleaseHarness(player));

    // Owner RPC handlers succeed when ZDO exists, and guard when ZDO is missing
    OwnerByView[nview] = true;
    rpcSetMax.Invoke(harness, new object[] { 2L, 18f });
    Assert.That(store.Floats[HarnessMechanismComponent.Key_MaxDistance], Is.EqualTo(18f));
    rpcSetBounce.Invoke(harness, new object[] { 2L, true });
    Assert.That(store.Bools[HarnessMechanismComponent.Key_BounceMode], Is.True);

    // Switching playerId cleans up previous player from SuppressedPlayers and handles missing player
    var (otherPlayer, _, _, _) = CreatePlayer(72L, new Vector3(0f, 0f, 3f), setAsLocal: false);
    Assert.That(harness.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player), Is.True);

    PlayersById.Remove(71L);
    store.Longs[HarnessMechanismComponent.Key_PlayerId] = 72L;
    _unity.StepUpdate(0.02f);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(player), Is.False);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(otherPlayer), Is.True);

    // ApplySyncedState when m_beltPlayer is null disables visuals; LateUpdate re-resolves player
    PlayersById.Remove(72L);
    store.Longs[HarnessMechanismComponent.Key_PlayerId] = 73L;
    _unity.StepUpdate(0.02f);
    PlayersById[73L] = otherPlayer;
    IdsByPlayer[otherPlayer] = 73L;
    _unity.StepLateUpdate();
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(otherPlayer), Is.True);

    // ResolvePlayerTorsoTransform fallbacks: UpperChest, Spine, and transform
    var resolveTorso = typeof(HarnessMechanismComponent).GetMethod("ResolvePlayerTorsoTransform", AnyMember)!;
    Assert.That(resolveTorso.Invoke(null, new object[] { null! }), Is.Null);
    var animator = (Animator)CharacterAnimatorField.GetValue(player)!;
    BonesByAnimator[animator].Clear();
    BonesByAnimator[animator][HumanBodyBones.UpperChest] = chest;
    Assert.That(resolveTorso.Invoke(null, new object[] { player }), Is.SameAs(chest));
    BonesByAnimator[animator].Clear();
    BonesByAnimator[animator][HumanBodyBones.Spine] = chest;
    Assert.That(resolveTorso.Invoke(null, new object[] { player }), Is.SameAs(chest));
    BonesByAnimator[animator].Clear();
    Assert.That(resolveTorso.Invoke(null, new object[] { player }), Is.SameAs(playerGo.transform));
    CharacterAnimatorField.SetValue(player, null);
    Assert.That(resolveTorso.Invoke(null, new object[] { player }), Is.SameAs(playerGo.transform));

    // HarnessLineInteractable.GetHoverText with null Owner and Interact pulling back
    var lineGo = new GameObject("StandaloneLine");
    var standaloneLine = lineGo.AddComponent<HarnessLineInteractable>();
    Assert.That(standaloneLine.GetHoverText(), Is.EqualTo(ToolsTranslations.Harness_LineReleaseText));

    var (pullHarness, _, _, _) = CreateHarness(validNetView: true, isOwner: true);
    var (localPullPlayer, pullRb, _, _) = CreatePlayer(80L, new Vector3(0f, 0.75f, 4f), setAsLocal: true);
    pullHarness.Interact(localPullPlayer, hold: false, alt: false);
    var lineInteractable = (HarnessLineInteractable)HarnessInteractableField.GetValue(pullHarness)!;
    Assert.That(lineInteractable.Interact(localPullPlayer, hold: false, alt: false), Is.True);
    Assert.That(pullRb.isKinematic, Is.True);

    // FixedUpdate returns cleanly when m_beltPlayer.m_body is null
    CharacterBodyField.SetValue(localPullPlayer, null);
    Assert.DoesNotThrow(() => _unity.StepFixedUpdate(0.02f));
    CharacterBodyField.SetValue(localPullPlayer, pullRb);

    // Stale ActiveHarnessByPlayer entry does not block attaching to another harness
    var activeMap = (Dictionary<long, HarnessMechanismComponent>)ActiveHarnessByPlayerField.GetValue(null)!;
    activeMap[80L] = null!;
    Assert.That(customHarness.Interact(localPullPlayer, hold: false, alt: false), Is.True);

    // Release path when m_nview == null still clears state cleanly
    var (noNvHarness2, _, _, _) = CreateHarness(validNetView: false, isOwner: true);
    typeof(HarnessMechanismComponent).GetField("m_beltActive", AnyMember)!.SetValue(noNvHarness2, true);
    typeof(HarnessMechanismComponent).GetField("m_beltPlayerId", AnyMember)!.SetValue(noNvHarness2, 80L);
    typeof(HarnessMechanismComponent).GetField("m_beltPlayer", AnyMember)!.SetValue(noNvHarness2, localPullPlayer);
    noNvHarness2.m_nview = null;
    noNvHarness2.ReleaseHarness(localPullPlayer);
    Assert.That(noNvHarness2.BeltPlayerId, Is.Zero);
  }

  [Test]
  public void NegativePlayerId_SupportsAttachSuppressionSelfPullBlockStaleReleaseAndDestroy()
  {
    const long negativeId = -424242L;
    const long otherId = 101L;

    var (harness, _, store, _) = CreateHarness(validNetView: true, isOwner: true);
    Assert.That(harness.BeltPlayerId, Is.Zero);

    var (negPlayer, negRb, _, _) = CreatePlayer(negativeId, new Vector3(0f, 0.75f, 4f), setAsLocal: true);
    var (otherPlayer, _, _, _) = CreatePlayer(otherId, new Vector3(0f, 0.75f, 2f), setAsLocal: false);

    // Attach succeeds and enables fall-damage suppression + ActiveHarnessByPlayer registration
    Assert.That(harness.Interact(negPlayer, hold: false, alt: false), Is.True);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(negativeId));
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.True);
    var activeMap = (Dictionary<long, HarnessMechanismComponent>)ActiveHarnessByPlayerField.GetValue(null)!;
    Assert.That(activeMap.TryGetValue(negativeId, out var active), Is.True);
    Assert.That(active, Is.SameAs(harness));

    // Another player cannot steal the harness occupied by a negative player ID
    Assert.That(harness.Interact(otherPlayer, hold: false, alt: false), Is.True);
    Assert.That(harness.BeltPlayerId, Is.EqualTo(negativeId));
    Assert.That(PlayerMessages, Has.Some.Matches<(Player, MessageHud.MessageType, string)>(m => m.Item3 == "$msg_inuse"));

    // Self-pull works for negative player ID
    Assert.That(harness.RequestSelfPull(negPlayer), Is.True);
    Assert.That(negRb.isKinematic, Is.True);

    // LateUpdate re-resolves a temporarily missing negative-ID player
    var (harness2, _, store2, _) = CreateHarness(validNetView: true, isOwner: true);
    PlayersById.Remove(negativeId);
    store2.Bools[HarnessMechanismComponent.Key_BeltActive] = true;
    store2.Longs[HarnessMechanismComponent.Key_PlayerId] = negativeId;
    _unity.StepUpdate(0.02f);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.False);
    PlayersById[negativeId] = negPlayer;
    _unity.StepLateUpdate();
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.True);

    // Stale occupant cleanup releases a missing negative-ID occupant after grace period
    PlayersById.Remove(negativeId);
    _unity.StepUpdate(1.5f);
    Assert.That(harness2.BeltPlayerId, Is.EqualTo(negativeId));
    _unity.StepUpdate(2.0f);
    Assert.That(harness2.BeltPlayerId, Is.Zero);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.False);

    // Re-attach and verify OnDestroy cleans up SuppressedPlayers and ActiveHarnessByPlayer
    PlayersById[negativeId] = negPlayer;
    store2.Bools[HarnessMechanismComponent.Key_BeltActive] = true;
    store2.Longs[HarnessMechanismComponent.Key_PlayerId] = negativeId;
    _unity.StepUpdate(0.02f);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.True);
    UnityEngine.Object.DestroyImmediate(harness2.gameObject);
    Assert.That(HarnessMechanismComponent.ShouldSuppressFallDamage(negPlayer), Is.False);
    Assert.That(activeMap.ContainsKey(negativeId), Is.False);

    // Explicit release clears negative-ID state
    harness.ReleaseHarness(negPlayer);
    Assert.That(harness.BeltPlayerId, Is.Zero);
    Assert.That(store.Bools[HarnessMechanismComponent.Key_BeltActive], Is.False);
  }

  [Test]
  public void VehicleHarness_OffCenterAnchorAllowsFullVehicleMovementAndEnforcesAdditionalDistanceBeyondBounds()
  {
    var vehicleGo = new GameObject("LongVehicle");
    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(vehicleGo, piecesController);
    // Vehicle spans x:[-4,4], y:[-2,2], z:[-12,12]. extents.magnitude is ~12.8m.
    BoundsByVehicle[piecesController] = new Bounds(Vector3.zero, new Vector3(8f, 4f, 24f));

    // Mount harness near the bow (z = +9). Walking to stern (z = -11) is 20m from the anchor.
    var (harness, _, _, harnessGo) = CreateHarness(position: new Vector3(0f, 0f, 9f));
    harnessGo.transform.SetParent(vehicleGo.transform, worldPositionStays: true);
    var (player, rb, _, _) = CreatePlayer(91L, new Vector3(0f, 0f, 9f), setAsLocal: true);

    Assert.That(harness.IsOnVehicle, Is.True);
    harness.SetMaxDistance(0f);
    Assert.That(harness.Interact(player, hold: false, alt: false), Is.True);

    // Standing near the stern (still inside vehicle bounds, 20m from bow anchor) must NOT pull or wind back.
    player.transform.position = new Vector3(0f, 0f, -11f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.False);

    // With additional distance 5m beyond vehicle bounds:
    harness.SetMaxDistance(5f);
    // 4m beyond stern (z = -16, 25m from bow anchor) must NOT pull back.
    player.transform.position = new Vector3(0f, 0f, -16f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.False);

    // Bounce mode clamps at 5m beyond stern (z = -17), not relative to anchor.
    harness.SetBounceAtMaxDistance(true);
    player.transform.position = new Vector3(0f, 0f, -20f);
    rb.linearVelocity = new Vector3(0f, 0f, -10f);
    _unity.StepFixedUpdate(0.02f);
    _rbModule.SimulateStep();
    Assert.That(rb.isKinematic, Is.False);
    Assert.That(rb.linearVelocity.z, Is.GreaterThan(0f));
    Assert.That(player.transform.position.z, Is.EqualTo(-17f).Within(1e-3f));

    // Non-bounce mode winds back once exceeding 5m beyond stern.
    harness.SetBounceAtMaxDistance(false);
    player.transform.position = new Vector3(0f, 0f, -18f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.True);
  }

  [Test]
  public void VehicleHarness_WithEmptyBounds_UsesSafeFallbackInsteadOfSnappingAtZero()
  {
    var vehicleGo = new GameObject("UnbuiltVehicle");
    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(vehicleGo, piecesController);
    BoundsByVehicle[piecesController] = new Bounds(Vector3.zero, Vector3.zero);

    var (harness, _, _, harnessGo) = CreateHarness(position: Vector3.zero);
    harnessGo.transform.SetParent(vehicleGo.transform, worldPositionStays: true);
    var (player, rb, _, _) = CreatePlayer(92L, new Vector3(0f, 0f, 3f), setAsLocal: true);

    harness.SetMaxDistance(0f);
    Assert.That(harness.Interact(player, hold: false, alt: false), Is.True);

    _unity.StepFixedUpdate(0.02f);
    Assert.That(rb.isKinematic, Is.False);
  }
}
