using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;

namespace VehicleTools.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleHaulHandleTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private sealed class FakeLineRendererState
  {
    public bool Enabled;
    public float WidthMultiplier = 1f;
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
  private static readonly FieldInfo? LocalizationInstanceField =
    LocalizationType.GetField("m_instance", AnyMember);
  private static readonly FieldInfo? OnLanguageChangeField =
    LocalizationType.GetField("OnLanguageChange", AnyMember);
  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", AnyMember);
  private static readonly FieldInfo? HumanoidVisEquipmentField =
    typeof(Humanoid).GetField("m_visEquipment", AnyMember);
  private static readonly FieldInfo? BundleField =
    typeof(LoadValheimVehicleAssets).GetField(nameof(LoadValheimVehicleAssets._bundle), AnyMember)!;
  private static readonly FieldInfo? UseKeyTextField =
    typeof(VehicleHaulHandleComponent).GetField("UseKeyText", AnyMember)!;
  private static readonly FieldInfo? HaulingStartTextField =
    typeof(VehicleHaulHandleComponent).GetField("HaulingStartText", AnyMember)!;
  private static readonly FieldInfo? HaulingStopTextField =
    typeof(VehicleHaulHandleComponent).GetField("HaulingStopText", AnyMember)!;
  private static readonly MethodInfo SetupLocalizationMethod =
    typeof(VehicleHaulHandleComponent).GetMethod("SetupLocalization", AnyMember)!;

  private static readonly Dictionary<LineRenderer, FakeLineRendererState> LineStates = new(RefEq.Instance);
  private static readonly Dictionary<Material, Material?> CopiedFromMaterials = new(RefEq.Instance);
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> BundleAssets = new(RefEq.Instance);
  private static readonly List<(AssetBundle Bundle, string AssetName)> LoadAssetCalls = new();
  private static readonly List<(string PrefabName, GameObject Source)> CreateClonedPrefabCalls = new();
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly Dictionary<CustomPiece, PieceConfig> PieceConfigs = new(RefEq.Instance);
  private static readonly List<string> RequestedSprites = new();

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static Material? _ropeSourceMaterial;
  private static Sprite? _ropeAnchorSprite;
  private static EffectList? _woodPlaceEffect;
  private static EffectList? _woodHitEffect;
  private static EffectList? _woodDestroyEffect;
  private const int FakePieceLayer = 12;

  private static readonly Harmony StaticInitHarmony = new("test.haulhandle.staticinits");
  private static bool _staticInitsPatched;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private object? _prevLocalization;
  private Delegate? _prevLanguageChange;
  private object? _prevLocalPlayer;
  private object? _prevBundle;
  private SpriteAtlas? _prevSprites;
  private GameObject? _prevRaftMast;
  private Piece? _prevWoodFloorPiece;
  private WearNTear? _prevWoodFloorWearNTear;

  private static bool Skip() => false;

  private static bool _returnNullLocalization;

  private static bool LocalizationInstanceGetterPrefix(ref object? __result)
  {
    __result = _returnNullLocalization ? null : LocalizationInstanceField?.GetValue(null);
    return false;
  }

  private static bool LocalizePrefix(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static LineRendererStateHelper GetOrCreateLineState(LineRenderer lr)
  {
    if (!LineStates.TryGetValue(lr, out var state))
    {
      state = new FakeLineRendererState();
      LineStates[lr] = state;
    }
    return new LineRendererStateHelper(state);
  }

  private readonly struct LineRendererStateHelper
  {
    public readonly FakeLineRendererState State;
    public LineRendererStateHelper(FakeLineRendererState state) => State = state;
  }

  private static bool RendererGetEnabledPrefix(Renderer __instance, ref bool __result)
  {
    __result = __instance is LineRenderer lr && LineStates.TryGetValue(lr, out var s) && s.Enabled;
    return false;
  }

  private static bool RendererSetEnabledPrefix(Renderer __instance, bool __0)
  {
    if (__instance is LineRenderer lr)
    {
      GetOrCreateLineState(lr).State.Enabled = __0;
    }
    return false;
  }

  private static bool RendererGetMaterialPrefix(Renderer __instance, ref Material? __result)
  {
    __result = __instance is LineRenderer lr && LineStates.TryGetValue(lr, out var s) ? s.Material : null;
    return false;
  }

  private static bool RendererSetMaterialPrefix(Renderer __instance, Material? __0)
  {
    if (__instance is LineRenderer lr)
    {
      GetOrCreateLineState(lr).State.Material = __0;
    }
    return false;
  }

  private static bool LineRendererGetWidthPrefix(LineRenderer __instance, ref float __result)
  {
    __result = LineStates.TryGetValue(__instance, out var s) ? s.WidthMultiplier : 1f;
    return false;
  }

  private static bool LineRendererSetWidthPrefix(LineRenderer __instance, float __0)
  {
    GetOrCreateLineState(__instance).State.WidthMultiplier = __0;
    return false;
  }

  private static bool LineRendererSetPositionPrefix(LineRenderer __instance, int __0, Vector3 __1)
  {
    GetOrCreateLineState(__instance).State.Positions[__0] = __1;
    return false;
  }

  private static bool CreateWithMaterialPrefix(Material __0, Material __1)
  {
    CopiedFromMaterials[__0] = __1;
    return false;
  }

  private static bool GetPrefabManagerPrefix(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool GetPieceManagerPrefix(ref PieceManager? __result)
  {
    __result = _fakePieceManager;
    return false;
  }

  private static bool AssetBundleLoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    LoadAssetCalls.Add((__instance, __0));
    if (BundleAssets.TryGetValue(__instance, out var map) && map.TryGetValue(__0, out var go))
    {
      __result = go;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool CreateClonedPrefabPrefix(string __0, GameObject __1, ref GameObject __result)
  {
    CreateClonedPrefabCalls.Add((__0, __1));
    var clone = new GameObject(__0);
    clone.SetActive(false);
    if (__1 != null)
    {
      for (var i = 0; i < __1.transform.childCount; i++)
      {
        var srcChild = __1.transform.GetChild(i);
        var child = new GameObject(srcChild.name);
        child.transform.SetParent(clone.transform, false);
        child.SetActive(srcChild.gameObject.activeSelf);
      }
    }
    __result = clone;
    return false;
  }

  private static bool NameToLayerPrefix(string __0, ref int __result)
  {
    __result = __0 == "piece" ? FakePieceLayer : 0;
    return false;
  }

  private static bool GetPieceTableNamePrefix(ref string __result)
  {
    __result = "_ValheimVehiclesPieceTable";
    return false;
  }

  private static bool SetCategoryNamePrefix(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool RegistryAddPiecePrefix(CustomPiece __0)
  {
    if (__0 != null) AddedPieces.Add(__0);
    return false;
  }

  private static bool CustomPieceCtorPrefix(CustomPiece __instance, GameObject __0, bool __1, PieceConfig __2)
  {
    PieceConfigs[__instance] = __2;
    return true;
  }

  private static bool GetSpritePrefix(string __0, ref Sprite? __result)
  {
    RequestedSprites.Add(__0);
    __result = __0 == "rope_anchor" ? _ropeAnchorSprite : null;
    return false;
  }

  private static IEnumerable<CodeInstruction> StripBody(
    IEnumerable<CodeInstruction> _,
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

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleHaulHandleTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleHaulHandleTests), nameof(StripBody)));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleHaulHandleTests), prefixName));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleHaulHandleTests), nameof(Skip));
    if (typeof(PieceManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PieceManager).TypeInitializer, prefix: skip);
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.haulhandle.{Guid.NewGuid():N}");

    _prevLocalization = LocalizationInstanceField?.GetValue(null);
    _prevLanguageChange = (Delegate?)OnLanguageChangeField?.GetValue(null);
    _prevLocalPlayer = PlayerLocalField?.GetValue(null);
    _prevBundle = BundleField?.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevRaftMast = LoadValheimAssets.raftMast;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevWoodFloorWearNTear = LoadValheimAssets.woodFloorPieceWearNTear;

    LineStates.Clear();
    CopiedFromMaterials.Clear();
    BundleAssets.Clear();
    LoadAssetCalls.Clear();
    CreateClonedPrefabCalls.Clear();
    AddedPieces.Clear();
    PieceConfigs.Clear();
    RequestedSprites.Clear();

    UseKeyTextField.SetValue(null, string.Empty);
    HaulingStartTextField.SetValue(null, string.Empty);
    HaulingStopTextField.SetValue(null, string.Empty);

    _returnNullLocalization = false;
    var locGetter = AccessTools.PropertyGetter(LocalizationType, "instance");
    PatchPrefix(locGetter, nameof(LocalizationInstanceGetterPrefix));
    var localizeMethod = LocalizationType.GetMethod("Localize", new[] { typeof(string) });
    PatchPrefix(localizeMethod, nameof(LocalizePrefix));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(RendererGetEnabledPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(RendererSetEnabledPrefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererGetMaterialPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererSetMaterialPrefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineRendererGetWidthPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineRendererSetWidthPrefix));
    PatchStrip(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }), nameof(LineRendererSetPositionPrefix));
    PatchStrip(AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(CreateWithMaterialPrefix));
    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(GetSpritePrefix));
    PatchStrip(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(NameToLayerPrefix));

    var fakeLoc = RuntimeHelpers.GetUninitializedObject(LocalizationType);
    LocalizationInstanceField?.SetValue(null, fakeLoc);
    OnLanguageChangeField?.SetValue(null, null);

    _ropeSourceMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    _ropeAnchorSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    _woodPlaceEffect = new EffectList();
    _woodHitEffect = new EffectList();
    _woodDestroyEffect = new EffectList();

    var mastGo = new GameObject("raft_mast");
    var mastLr = mastGo.AddComponent<LineRenderer>();
    GetOrCreateLineState(mastLr).State.Material = _ropeSourceMaterial;
    LoadValheimAssets.raftMast = mastGo;

    var woodFloorGo = new GameObject("wood_floor");
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    woodFloorPiece.m_placeEffect = _woodPlaceEffect;
    var woodFloorWnt = woodFloorGo.AddComponent<WearNTear>();
    woodFloorWnt.m_hitEffect = _woodHitEffect;
    woodFloorWnt.m_destroyedEffect = _woodDestroyEffect;
    LoadValheimAssets.woodFloorPiece = woodFloorPiece;
    LoadValheimAssets.woodFloorPieceWearNTear = woodFloorWnt;

    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchStrip(
      AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadAsset), new[] { typeof(string), typeof(Type) }),
      nameof(AssetBundleLoadAssetPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(SetCategoryNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(RegistryAddPiecePrefix));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(Skip));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(Skip));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(
      typeof(CustomPiece).GetConstructor(new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }),
      nameof(CustomPieceCtorPrefix));

    AssetBundleRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    LocalizationInstanceField?.SetValue(null, _prevLocalization);
    OnLanguageChangeField?.SetValue(null, _prevLanguageChange);
    PlayerLocalField?.SetValue(null, _prevLocalPlayer);
    BundleField?.SetValue(null, _prevBundle);
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    LoadValheimAssets.raftMast = _prevRaftMast!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
    LoadValheimAssets.woodFloorPieceWearNTear = _prevWoodFloorWearNTear!;
    AssetBundleRegistry.Reset();
    LineStates.Clear();
    CopiedFromMaterials.Clear();
    BundleAssets.Clear();
    LoadAssetCalls.Clear();
    CreateClonedPrefabCalls.Clear();
    AddedPieces.Clear();
    PieceConfigs.Clear();
    RequestedSprites.Clear();
    _harness.Dispose();
  }

  private Player CreatePlayerWithRightHand(Vector3 rightHandPos)
  {
    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);

    var rightHandGo = new GameObject("RightHand");
    rightHandGo.transform.position = rightHandPos;
    var visEquip = (VisEquipment)RuntimeHelpers.GetUninitializedObject(typeof(VisEquipment));
    visEquip.m_rightHand = rightHandGo.transform;
    HumanoidVisEquipmentField?.SetValue(player, visEquip);

    return player;
  }

  private (VehiclePiecesController Vpc, VehicleMovementController Vmc) CreateVehicleRig()
  {
    var vehicleRoot = new GameObject("VehicleRoot");
    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    var vmc = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(vehicleRoot, vpc);
    _harness.Registry.RegisterComponent(vehicleRoot, vmc);
    AccessTools.Field(typeof(VehiclePiecesController), nameof(VehiclePiecesController.MovementController))?.SetValue(vpc, vmc);
    AccessTools.Property(typeof(VehiclePiecesController), nameof(VehiclePiecesController.MovementController))?.SetValue(vpc, vmc);
    return (vpc, vmc);
  }

  private static AssetBundle CreateFakeBundle()
  {
    var bundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr")?.SetValue(bundle, new IntPtr(0x55001 + BundleAssets.Count));
    return bundle;
  }

  [Test]
  public void VehicleHaulHandleComponent_AwakeInteractToggleLateUpdateAndDestroy_WorksEndToEnd()
  {
    var (vpc, vmc) = CreateVehicleRig();
    var handleGo = new GameObject(PrefabNames.VehicleHaulHandle);
    handleGo.transform.SetParent(vpc.transform, false);
    var attachChild = new GameObject("attachpoint");
    attachChild.transform.SetParent(handleGo.transform, false);
    attachChild.transform.position = new Vector3(1f, 2f, 3f);

    var lr = handleGo.AddComponent<LineRenderer>();
    var wnt = handleGo.AddComponent<WearNTear>();
    handleGo.AddComponent<ZNetView>();
    var handle = handleGo.AddComponent<VehicleHaulHandleComponent>();

    var player = CreatePlayerWithRightHand(new Vector3(4f, 5f, 6f));
    PlayerLocalField?.SetValue(null, player);

    // Basic metadata
    Assert.Multiple(() =>
    {
      Assert.That(handle.AnchorTransform, Is.SameAs(handleGo.transform));
      Assert.That(handle.AttachPoint, Is.SameAs(attachChild.transform));
      Assert.That(handle.GetHoverName(), Is.EqualTo(string.Empty));
      Assert.That(handle.GetHoverOffset(), Is.EqualTo(0f));
      Assert.That(handle.UseItem(player, null!), Is.False);
      Assert.That(handle.GetHoverText(), Does.Contain("$valheim_vehicles_haul_vehicle_start"));
    });

    // Hold returns false and does not start hauling
    Assert.That(handle.Interact(player, true, false), Is.False);
    Assert.That(handle.isHauling, Is.False);

    // Press toggles hauling ON
    Assert.That(handle.Interact(player, false, false), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(handle.isHauling, Is.True);
      Assert.That(LineStates[lr].Enabled, Is.True);
      Assert.That(vmc.isPlayerHaulingVehicle, Is.True);
      Assert.That(vmc.HaulingPlayer, Is.SameAs(player));
      Assert.That(vmc.HaulingRopeComponent, Is.SameAs(handle));
      Assert.That(handle.GetHoverText(), Does.Contain("$valheim_vehicles_haul_vehicle_stop"));
    });

    // LateUpdate draws rope between attachpoint and player's right hand
    handle.LateUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(LineStates[lr].Positions[0], Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(LineStates[lr].Positions[1], Is.EqualTo(new Vector3(4f, 5f, 6f)));
    });

    // WearNTear destruction stops hauling and clears MovementController
    wnt.m_onDestroyed?.Invoke();
    Assert.Multiple(() =>
    {
      Assert.That(handle.isHauling, Is.False);
      Assert.That(LineStates[lr].Enabled, Is.False);
      Assert.That(vmc.isPlayerHaulingVehicle, Is.False);
      Assert.That(vmc.HaulingPlayer, Is.Null);
      Assert.That(vmc.HaulingRopeComponent, Is.Null);
    });

    // Re-start and verify OnDestroy also cleans up and unsubscribes localization
    Assert.That(handle.Interact(player, false, false), Is.True);
    Assert.That(vmc.isPlayerHaulingVehicle, Is.True);
    handle.OnDestroy();
    Assert.Multiple(() =>
    {
      Assert.That(handle.isHauling, Is.False);
      Assert.That(vmc.isPlayerHaulingVehicle, Is.False);
    });
  }

  [Test]
  public void VehicleHaulHandleComponent_HandlesMissingOptionalObjectsGracefully()
  {
    var handleGo = new GameObject("HandleNoChildren");
    handleGo.transform.position = new Vector3(7f, 8f, 9f);
    var handle = handleGo.AddComponent<VehicleHaulHandleComponent>();

    // AttachPoint falls back to transform when no attachpoint child exists
    Assert.That(handle.AttachPoint, Is.SameAs(handleGo.transform));

    // LateUpdate exits safely when not hauling or missing dependencies
    Assert.DoesNotThrow(() => handle.LateUpdate());

    // ToggleHaulingVehicle with null user or non-player Humanoid
    handle.ToggleHaulingVehicle(null);
    Assert.That(handle.isHauling, Is.True);
    handle.StopHauling();
    Assert.That(handle.isHauling, Is.False);

    var npcGo = new GameObject("Npc");
    var npc = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    _harness.Registry.RegisterComponent(npcGo, npc);
    handle.ToggleHaulingVehicle(npc);
    Assert.That(handle.isHauling, Is.True);

    // LateUpdate with missing local player / visEquipment / rightHand
    var lr = handleGo.AddComponent<LineRenderer>();
    handle.m_rope = lr;
    LineStates[lr] = new FakeLineRendererState { Enabled = true };
    PlayerLocalField?.SetValue(null, null);
    Assert.DoesNotThrow(() => handle.LateUpdate());

    var playerNoVis = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var pGo = new GameObject("PlayerNoVis");
    _harness.Registry.RegisterComponent(pGo, playerNoVis);
    HumanoidVisEquipmentField?.SetValue(playerNoVis, null);
    PlayerLocalField?.SetValue(null, playerNoVis);
    Assert.DoesNotThrow(() => handle.LateUpdate());

    // Player with valid rightHand uses transform.position when m_attachpoint is null
    var player = CreatePlayerWithRightHand(new Vector3(10f, 11f, 12f));
    PlayerLocalField?.SetValue(null, player);
    handle.LateUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(LineStates[lr].Positions[0], Is.EqualTo(new Vector3(7f, 8f, 9f)));
      Assert.That(LineStates[lr].Positions[1], Is.EqualTo(new Vector3(10f, 11f, 12f)));
    });

    // Player on detached handle (no parent VehiclePiecesController)
    handle.StopHauling();
    handle.ToggleHaulingVehicle(player);
    Assert.That(handle.isHauling, Is.True);

    // SetupLocalization when Localization.instance is null is a safe no-op
    _returnNullLocalization = true;
    Assert.DoesNotThrow(() => SetupLocalizationMethod.Invoke(null, null));
    _returnNullLocalization = false;
  }

  [Test]
  public void VehicleHaulHandlePrefabRegistry_OnRegister_RegistersWoodOnlyPrefab()
  {
    var toolsBundle = CreateFakeBundle();
    var sourcePrefab = new GameObject("anchor_rope_source");
    var snap = new GameObject("snap_top");
    snap.transform.SetParent(sourcePrefab.transform, false);
    BundleAssets[toolsBundle] = new Dictionary<string, GameObject>
    {
      ["anchor_rope.prefab"] = sourcePrefab
    };
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);
    BundleField?.SetValue(null, null);

    var registry = new VehicleHaulHandlePrefabRegistry();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(toolsBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("anchor_rope.prefab"));
      Assert.That(CreateClonedPrefabCalls, Has.Count.EqualTo(1));
      Assert.That(CreateClonedPrefabCalls[0].PrefabName, Is.EqualTo(PrefabNames.VehicleHaulHandle));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(RequestedSprites, Is.EqualTo(new[] { "rope_anchor" }));
    });

    var customPiece = AddedPieces[0];
    var prefab = customPiece.PiecePrefab;
    Assert.That(prefab != null, Is.True);

    var piece = prefab!.GetComponent<Piece>();
    var netView = prefab.GetComponent<ZNetView>();
    var handle = prefab.GetComponent<VehicleHaulHandleComponent>();
    var lr = prefab.GetComponent<LineRenderer>();
    var wnt = prefab.GetComponent<WearNTear>();

    Assert.Multiple(() =>
    {
      Assert.That(prefab.name, Is.EqualTo(PrefabNames.VehicleHaulHandle));
      Assert.That(piece != null && piece.m_name == "$valheim_vehicles_haul_handle", Is.True);
      Assert.That(piece!.m_description, Is.EqualTo("$valheim_vehicles_haul_handle_desc"));
      Assert.That(piece.m_placeEffect, Is.SameAs(_woodPlaceEffect));
      Assert.That(netView != null && netView.m_persistent, Is.True);
      Assert.That(handle != null && handle.m_rope == lr, Is.True);
      Assert.That(handle!.m_rope!.widthMultiplier, Is.EqualTo(0.05f));
      Assert.That(LineStates[lr!].Enabled, Is.False);
      Assert.That(CopiedFromMaterials[handle.m_rope.material], Is.SameAs(_ropeSourceMaterial));
      Assert.That(wnt != null && wnt.m_materialType == WearNTear.MaterialType.Wood, Is.True);
      Assert.That(wnt!.m_supports, Is.False);
    });

    Assert.That(PieceConfigs.TryGetValue(customPiece, out var config), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(config!.PieceTable, Is.EqualTo("_ValheimVehiclesPieceTable"));
      Assert.That(config.Description, Is.EqualTo("$valheim_vehicles_haul_handle_desc"));
      Assert.That(config.Icon, Is.SameAs(_ropeAnchorSprite));
      Assert.That(config.Category, Is.EqualTo(VehicleHammerTableCategories.Structure));
      Assert.That(config.Enabled, Is.True);
      Assert.That(config.Requirements, Has.Length.EqualTo(1));
      Assert.That(config.Requirements[0].Item, Is.EqualTo("Wood"));
      Assert.That(config.Requirements[0].Amount, Is.EqualTo(2));
      Assert.That(config.Requirements[0].Recover, Is.True);
    });
  }

  [Test]
  public void VehicleHaulHandlePrefabRegistry_Register_FallsBackToMonolithicBundle()
  {
    var fallbackBundle = CreateFakeBundle();
    var sourcePrefab = new GameObject("anchor_rope_source");
    BundleAssets[fallbackBundle] = new Dictionary<string, GameObject>
    {
      ["anchor_rope.prefab"] = sourcePrefab
    };
    BundleField?.SetValue(null, fallbackBundle);

    VehicleHaulHandlePrefabRegistry.Register();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(fallbackBundle));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(AddedPieces[0].PiecePrefab.name, Is.EqualTo(PrefabNames.VehicleHaulHandle));
    });
  }
}
