using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Validation;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class LoadValheimVehiclesAssetsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static readonly HashSet<string> NullAssets = new(StringComparer.OrdinalIgnoreCase);
  private static readonly Dictionary<AssetBundle, HashSet<string>> PerBundleAllowedAssets = new(ReferenceEqualityComparer.Instance);
  private static readonly List<string> RequestedAssets = new();
  private static Material? _prevDebugRayMaterial;
  private static readonly Dictionary<Material, int> MaterialRenderQueues = new(ReferenceEqualityComparer.Instance);
  private static FieldInfo? _impactSoundField;
  private static object? _prevImpactSound;
  private static GameObject? _prevFallbackTread;
  private static AssetBundle? _prevBundle;
  private static readonly Dictionary<FieldInfo, object?> SavedFields = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.loadassets.{Guid.NewGuid():N}");
    AssetBundleRegistry.Reset();
    NullAssets.Clear();
    PerBundleAllowedAssets.Clear();
    MaterialRenderQueues.Clear();
    RequestedAssets.Clear();
    SavedFields.Clear();
    MaterialRenderQueues.Clear();

    foreach (var f in typeof(LoadValheimVehicleAssets).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (!f.IsInitOnly && !f.IsLiteral)
      {
        SavedFields[f] = f.GetValue(null);
      }
    }

    _prevDebugRayMaterial = RuntimeDebugLineDrawer.DebugRayMaterial;
    _impactSoundField = typeof(Cannonball).GetField("ImpactSoundOverride", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    _prevImpactSound = _impactSoundField?.GetValue(null);
    _prevFallbackTread = MovingTreadComponent.fallbackTreadPrefab;
    _prevBundle = LoadValheimVehicleAssets._bundle;

    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle")!;
    PatchStrip(AccessTools.Method(assetBundleType, "LoadAsset", new[] { typeof(string), typeof(Type) }), nameof(AssetBundle_LoadAsset));
    PatchStrip(AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }), nameof(NoOp));
    PatchStrip(AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }), nameof(NoOp));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.enableInstancing)), nameof(NoOp));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(NoOp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(Material_GetRenderQueue));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(Material_SetRenderQueue));
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var kvp in SavedFields)
    {
      kvp.Key.SetValue(null, kvp.Value);
    }

    RuntimeDebugLineDrawer.DebugRayMaterial = _prevDebugRayMaterial!;
    _impactSoundField?.SetValue(null, _prevImpactSound);
    MovingTreadComponent.fallbackTreadPrefab = _prevFallbackTread!;
    LoadValheimVehicleAssets._bundle = _prevBundle!;
    AssetBundleRegistry.Reset();
    PerBundleAllowedAssets.Clear();
    MaterialRenderQueues.Clear();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(LoadValheimVehiclesAssetsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(LoadValheimVehiclesAssetsTests), nameof(StripOriginalBody)));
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

  private static bool NoOp() => false;

  private static bool Material_GetRenderQueue(Material __instance, ref int __result)
  {
    __result = MaterialRenderQueues.TryGetValue(__instance, out var q) ? q : 2000;
    return false;
  }

  private static bool Material_SetRenderQueue(Material __instance, int __0)
  {
    MaterialRenderQueues[__instance] = __0;
    return false;
  }

  private static bool AssetBundle_LoadAsset(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    RequestedAssets.Add(__0);
    if (NullAssets.Contains(__0))
    {
      __result = null;
      return false;
    }

    if (PerBundleAllowedAssets.TryGetValue(__instance, out var allowed) && !allowed.Contains(__0))
    {
      __result = null;
      return false;
    }

    if (__1 == typeof(GameObject))
    {
      __result = new GameObject(__0);
    }
    else
    {
      __result = (UnityEngine.Object)RuntimeHelpers.GetUninitializedObject(__1);
    }

    return false;
  }

  [Test]
  public void Init_LoadsAllRequiredAssetsAndShadersAndSupportsHelpers()
  {
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    LoadValheimVehicleAssets.Instance.Init(fakeBundle);

    Assert.That(LoadValheimVehicleAssets.DoubleSidedTransparentMat, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.DebugLineMat, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.UnderwaterShellMaterial, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial!.renderQueue, Is.EqualTo(EitrTransferBeamController.RuntimeBeamRenderQueue));
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial.renderQueue, Is.EqualTo(3001));
    Assert.That(LoadValheimVehicleAssets.VehicleSprites, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.LiberationSansFontAsset, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.Mechanism_PowerPylon, Is.Not.Null);
    Assert.That(RuntimeDebugLineDrawer.DebugRayMaterial, Is.Not.Null);
    var prevBundle = LoadValheimVehicleAssets._bundle;
    LoadValheimVehicleAssets._bundle = fakeBundle;
    try
    {
      global::Cannons.CannonsPlugin.LoadImpactSoundOverride();
      Assert.That(_impactSoundField?.GetValue(null), Is.Not.Null);
    }
    finally
    {
      LoadValheimVehicleAssets._bundle = prevBundle;
    }
    global::VehicleLand.Services.LandVehicleService.Instance.EnsureFallbackPrefabs(
      LoadValheimVehicleAssets.TankTreadsSingle,
      LoadValheimVehicleAssets.WheelSingle);
    Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(LoadValheimVehicleAssets.TankTreadsSingle));

    // Container lookup helpers
    var root = new GameObject("Root");
    var ghost = new GameObject(PrefabNames.GhostContainer);
    ghost.transform.SetParent(root.transform, false);
    var pieces = new GameObject(PrefabNames.VehiclePiecesContainer);
    pieces.transform.SetParent(root.transform, false);
    var vehicle = new GameObject(PrefabNames.VehicleContainer);
    vehicle.transform.SetParent(root.transform, false);

    Assert.That(LoadValheimVehicleAssets.GetGhostContainer(root), Is.SameAs(ghost));
    Assert.That(LoadValheimVehicleAssets.GetPiecesContainer(root), Is.SameAs(pieces));
    Assert.That(LoadValheimVehicleAssets.GetVehicleContainer(root), Is.SameAs(vehicle));

    // Static asset name & loader helpers
    Assert.That(
      LoadValheimVehicleAssets.GetShipProwAssetName("wood", PrefabNames.PrefabSizeVariant.FourByFour),
      Is.EqualTo("hull_prow_4x4_wood"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipProwRibSpecialVariantAssetName("iron", PrefabNames.PrefabSizeVariant.TwoByTwo, PrefabNames.DirectionVariant.Left, "cutter"),
      Is.EqualTo("hull_rib_prow_cutter_2x2_left_iron"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipProwRibSpecialVariantAssetName("iron", PrefabNames.PrefabSizeVariant.TwoByTwo, null, "smooth"),
      Is.EqualTo("hull_rib_prow_smooth_2x2_iron"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipHullCornerFloorAssetName("wood", PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.TwoByTwo),
      Is.EqualTo("hull_corner_floor_2x2_right_wood"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipHullRibCornerAssetName("wood", PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour),
      Is.EqualTo("hull_rib_corner_4x4_left_wood"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipHullRibCornerAssetName("wood", null, PrefabNames.PrefabSizeVariant.FourByFour),
      Is.EqualTo("hull_rib_corner_4x4_wood"));
    Assert.That(
      LoadValheimVehicleAssets.GetShipHullRibAssetName("iron", PrefabNames.PrefabSizeVariant.FourByFour),
      Is.EqualTo("hull_rib_4x4_iron"));

    Assert.That(LoadValheimVehicleAssets.GetShipHullProw("wood", PrefabNames.PrefabSizeVariant.FourByFour), Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.GetShipHullRibProwSpecialVariant("iron", PrefabNames.PrefabSizeVariant.TwoByTwo, PrefabNames.DirectionVariant.Left, "cutter"), Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.GetShipHullRibCorner("wood", PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour), Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.GetShipHullCornerFloor("wood", PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.GetShipHullRib("iron", PrefabNames.PrefabSizeVariant.FourByFour), Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.GetMastVariant(PrefabNames.MastLevels.ONE), Is.Not.Null);
  }

  [Test]
  public void Init_CoversShaderFallbacksAndPrefabNameFallbacks_And_InitShaders()
  {
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    NullAssets.Add("UnderwaterShellMaterial.mat");
    NullAssets.Add("M_EitrTransferBeam.mat");
    NullAssets.Add("RailThrusterLeft.prefab");
    NullAssets.Add("RailThrusterRight.prefab");
    NullAssets.Add("hull_floor_4x4_iron.prefab");
    NullAssets.Add("rail_relay_spire.prefab");
    NullAssets.Add("rail_relay_spire");
    NullAssets.Add("pylon_tower.prefab");
    NullAssets.Add("vehicle_station.prefab");
    NullAssets.Add("rail_vehicle_controls.prefab");

    LoadValheimVehicleAssets.Instance.Init(fakeBundle);
    Assert.That(LoadValheimVehicleAssets.UnderwaterShellMaterial, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial!.renderQueue, Is.EqualTo(EitrTransferBeamController.RuntimeBeamRenderQueue));
    Assert.That(LoadValheimVehicleAssets.PylonTower, Is.Not.Null);

    // InitShaders null & valid & missing shaders
    LoadValheimVehicleAssets.Instance.InitShaders(null);
    LoadValheimVehicleAssets.Instance.InitShaders(fakeBundle);
    Assert.That(LoadValheimVehicleAssets.WaterUndersideMaterial, Is.Not.Null);
  }

  [Test]
  public void LoadRaftAsset_LoadsFromSplitRaftBundleAndFallsBackToCore_Regression()
  {
    // Regression: after bundles were split, only hull_floor_4x4_wood and hull_floor_4x4_iron
    // stayed in valheim-vehicles-core while the other 62 V4 hulls moved to valheim-vehicles-raft.
    var coreBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    var raftBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));

    PerBundleAllowedAssets[coreBundle] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      "hull_floor_4x4_wood.prefab",
      "hull_floor_4x4_iron.prefab"
    };
    PerBundleAllowedAssets[raftBundle] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      "hull_rib_wood.prefab"
    };

    LoadValheimVehicleAssets._bundle = coreBundle;
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-raft", raftBundle);

    // 1. Raft-only hull loads from valheim-vehicles-raft even though core does not contain it.
    var raftHull = LoadValheimVehicleAssets.LoadRaftAsset<GameObject>("hull_rib_wood.prefab");
    Assert.That(raftHull, Is.Not.Null);
    Assert.That(raftHull!.name, Is.EqualTo("hull_rib_wood.prefab"));

    // 2. Core-only hull misses in valheim-vehicles-raft and falls back to _bundle (core).
    var coreHull = LoadValheimVehicleAssets.LoadRaftAsset<GameObject>("hull_floor_4x4_iron.prefab");
    Assert.That(coreHull, Is.Not.Null);
    Assert.That(coreHull!.name, Is.EqualTo("hull_floor_4x4_iron.prefab"));

    // 3. Asset missing from both bundles returns null.
    Assert.That(LoadValheimVehicleAssets.LoadRaftAsset<GameObject>("missing_everywhere.prefab"), Is.Null);

    // 4. When no raft bundle is registered and _bundle is null, returns null.
    AssetBundleRegistry.Reset();
    LoadValheimVehicleAssets._bundle = null!;
    Assert.That(LoadValheimVehicleAssets.LoadRaftAsset<GameObject>("hull_rib_wood.prefab"), Is.Null);

    Assert.That(RequestedAssets, Does.Contain("hull_rib_wood.prefab"));
    Assert.That(RequestedAssets, Does.Contain("hull_floor_4x4_iron.prefab"));
  }

  [Test]
  public void InitModuleBundle_PopulatesAllSevenSatelliteBundles_And_HandlesNullAndUnknown()
  {
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    LoadValheimVehicleAssets.Instance.InitModuleBundle("", fakeBundle);
    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-raft", null);
    LoadValheimVehicleAssets.Instance.InitModuleBundle("unknown-bundle", fakeBundle);

    var raftCountBefore = RequestedAssets.Count;
    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-raft", fakeBundle);
    Assert.That(RequestedAssets.Count, Is.GreaterThan(raftCountBefore));
    Assert.That(LoadValheimVehicleAssets.CustomSail, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.ShipAnchorWood, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-land", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.WheelSingle, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.TankTreadsSingle, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.VehicleLand, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-logistics", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.StorageSupply, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.StorageDemand, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.StorageBuffer, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.StorageCollector, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-rails", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.VehicleRail, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.PylonTower, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.RailVehicleControls, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-tools", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.PlayerHarness, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.HarnessMechanism, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-underwater", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.ShipNautilus, Is.Not.Null);

    LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-power", fakeBundle);
    Assert.That(LoadValheimVehicleAssets.Mechanism_Power_Source_Eitr, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.Mechanism_Power_Storage_Eitr, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.Mechanism_Power_Activator_Plate, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.Mechanism_PowerPylon, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial, Is.Not.Null);
    Assert.That(LoadValheimVehicleAssets.EitrTransferBeamMaterial!.renderQueue, Is.EqualTo(EitrTransferBeamController.RuntimeBeamRenderQueue));

    // Verify raft helper methods resolve registered valheim-vehicles-raft bundle before _bundle.
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-raft", fakeBundle);
    try
    {
      LoadValheimVehicleAssets._bundle = null!;
      Assert.That(LoadValheimVehicleAssets.GetShipHullProw("wood", PrefabNames.PrefabSizeVariant.FourByFour), Is.Not.Null);
      Assert.That(LoadValheimVehicleAssets.GetMastVariant(PrefabNames.MastLevels.ONE), Is.Not.Null);
    }
    finally
    {
      AssetBundleRegistry.Reset();
    }
  }
}
