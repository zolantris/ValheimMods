using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Prefabs;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class PlaceholderPrefabBuilderTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static PrefabManager? _fakePrefabManager;
  private static bool _addDefaultRootComponents;
  private static string? _lastCreatedPrefabName;
  private static bool _lastCreateEmptyAddZNetView;
  private static Shader? _customPieceShader;
  private static Shader? _spritesDefaultShader;
  private static readonly List<string> ShaderLookups = new();
  private static Material? _lastMaterialSource;
  private static Shader? _lastShaderSource;
  private static Color _lastMaterialColor;
  private static readonly Dictionary<Renderer, Material?> SharedMaterials = new();
  private static bool _omitRendererOnPrimitive;
  private static bool _omitColliderOnPrimitive;

  private Piece? _prevWoodFloor;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.placeholderprefabbuilder.{Guid.NewGuid():N}");

    _prevWoodFloor = LoadValheimAssets.woodFloorPiece;
    LoadValheimAssets.woodFloorPiece = null!;

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _addDefaultRootComponents = false;
    _lastCreatedPrefabName = null;
    _lastCreateEmptyAddZNetView = false;
    _customPieceShader = null;
    _spritesDefaultShader = null;
    ShaderLookups.Clear();
    _lastMaterialSource = null;
    _lastShaderSource = null;
    _lastMaterialColor = default;
    SharedMaterials.Clear();
    _omitRendererOnPrimitive = false;
    _omitColliderOnPrimitive = false;

    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }), nameof(CreateEmptyPrefab));

    PatchPrefix(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(CreatePrimitive));
    PatchPrefix(AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }), nameof(FindShader));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithShader", new[] { typeof(Material), typeof(Shader) }), nameof(CaptureCreateWithShader));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(CaptureCreateWithMaterial));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(CaptureMaterialColor));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(SetSharedMaterial));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(GetSharedMaterial));
  }

  [TearDown]
  public void TearDown()
  {
    LoadValheimAssets.woodFloorPiece = _prevWoodFloor!;
    SharedMaterials.Clear();
    ShaderLookups.Clear();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PlaceholderPrefabBuilderTests), prefixName));
  }

  private static bool Skip() => false;

  private static bool GetPrefabManager(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool CreateEmptyPrefab(string __0, bool __1, ref GameObject __result)
  {
    _lastCreatedPrefabName = __0;
    _lastCreateEmptyAddZNetView = __1;
    var go = new GameObject(__0);
    if (_addDefaultRootComponents)
    {
      var mr = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
      UnityTestHarness.Current!.Registry.RegisterComponent(go, mr);
      var mf = (MeshFilter)RuntimeHelpers.GetUninitializedObject(typeof(MeshFilter));
      UnityTestHarness.Current!.Registry.RegisterComponent(go, mf);
      var bc = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
      UnityTestHarness.Current!.Registry.RegisterComponent(go, bc);
    }
    __result = go;
    return false;
  }

  private static bool CreatePrimitive(PrimitiveType __0, ref GameObject __result)
  {
    var go = new GameObject(__0.ToString());
    if (!_omitColliderOnPrimitive)
    {
      var bc = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
      UnityTestHarness.Current!.Registry.RegisterComponent(go, bc);
    }
    if (!_omitRendererOnPrimitive)
    {
      var mr = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
      UnityTestHarness.Current!.Registry.RegisterComponent(go, mr);
    }
    __result = go;
    return false;
  }

  private static bool FindShader(string __0, ref Shader? __result)
  {
    ShaderLookups.Add(__0);
    if (__0 == "Custom/Piece")
    {
      __result = _customPieceShader;
      return false;
    }
    if (__0 == "Sprites/Default")
    {
      __result = _spritesDefaultShader;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool CaptureCreateWithShader(Shader __1)
  {
    _lastShaderSource = __1;
    return false;
  }

  private static bool CaptureCreateWithMaterial(Material __1)
  {
    _lastMaterialSource = __1;
    return false;
  }

  private static bool CaptureMaterialColor(Color __0)
  {
    _lastMaterialColor = __0;
    return false;
  }

  private static bool SetSharedMaterial(Renderer __instance, Material? __0)
  {
    SharedMaterials[__instance] = __0;
    return false;
  }

  private static bool GetSharedMaterial(Renderer __instance, ref Material? __result)
  {
    SharedMaterials.TryGetValue(__instance, out __result);
    return false;
  }

  [Test]
  public void CreatePlaceholderRoot_StripsMeshRendererMeshFilterAndBoxCollider()
  {
    _addDefaultRootComponents = true;

    var root = PlaceholderPrefabBuilder.CreatePlaceholderRoot("ValheimVehicles_TestPlaceholder");

    Assert.That(root != null, Is.True);
    Assert.That(_lastCreatedPrefabName, Is.EqualTo("ValheimVehicles_TestPlaceholder"));
    Assert.That(_lastCreateEmptyAddZNetView, Is.True);
    Assert.That(root.GetComponent<MeshRenderer>() == null, Is.True);
    Assert.That(root.GetComponent<MeshFilter>() == null, Is.True);
    Assert.That(root.GetComponent<BoxCollider>() == null, Is.True);
  }

  [Test]
  public void CreatePlaceholderRoot_WhenComponentsMissing_ReturnsCleanRoot()
  {
    _addDefaultRootComponents = false;

    var root = PlaceholderPrefabBuilder.CreatePlaceholderRoot("ValheimVehicles_EmptyPlaceholder");

    Assert.That(root != null, Is.True);
    Assert.That(root.name, Is.EqualTo("ValheimVehicles_EmptyPlaceholder"));
    Assert.That(root.GetComponent<MeshRenderer>() == null, Is.True);
    Assert.That(root.GetComponent<MeshFilter>() == null, Is.True);
    Assert.That(root.GetComponent<BoxCollider>() == null, Is.True);
  }

  [Test]
  public void AddCubePart_WithColliderTrueAndWoodFloorMaterial_ClonesBaseMaterialAndPreservesCollider()
  {
    var parent = new GameObject("Parent");
    var woodGo = new GameObject("WoodFloor");
    var woodPiece = woodGo.AddComponent<Piece>();
    var woodChild = new GameObject("Mesh");
    woodChild.transform.SetParent(woodGo.transform, false);
    var woodRenderer = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
    _unity.Registry.RegisterComponent(woodChild, woodRenderer);
    var baseMat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    SharedMaterials[woodRenderer] = baseMat;
    LoadValheimAssets.woodFloorPiece = woodPiece;

    var tint = new Color(0.25f, 0.5f, 0.75f, 1f);
    var pos = new Vector3(1f, 2f, 3f);
    var scale = new Vector3(2f, 0.5f, 4f);

    var cube = PlaceholderPrefabBuilder.AddCubePart(parent.transform, "DeckCube", pos, scale, tint, withCollider: true);

    Assert.That(cube.name, Is.EqualTo("DeckCube"));
    Assert.That(cube.transform.parent == parent.transform, Is.True);
    Assert.That(cube.transform.localPosition, Is.EqualTo(pos));
    Assert.That(cube.transform.localScale, Is.EqualTo(scale));
    Assert.That(cube.GetComponent<Collider>() != null, Is.True);
    Assert.That(_lastMaterialSource, Is.SameAs(baseMat));
    Assert.That(_lastShaderSource, Is.Null);
    Assert.That(_lastMaterialColor, Is.EqualTo(tint));
    Assert.That(ShaderLookups, Is.Empty);
    Assert.That(SharedMaterials[cube.GetComponent<Renderer>()], Is.Not.Null);
  }

  [Test]
  public void AddCubePart_WithColliderFalseAndCustomPieceShader_DestroysColliderAndUsesCustomShader()
  {
    var parent = new GameObject("Parent");
    var customShader = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    _customPieceShader = customShader;
    LoadValheimAssets.woodFloorPiece = null!;

    var tint = new Color(1f, 0.2f, 0.1f, 0.8f);
    var cube = PlaceholderPrefabBuilder.AddCubePart(parent.transform, "Trim", Vector3.up, Vector3.one * 2f, tint, withCollider: false);

    Assert.That(cube.GetComponent<Collider>() == null, Is.True);
    Assert.That(_lastMaterialSource, Is.Null);
    Assert.That(_lastShaderSource, Is.SameAs(customShader));
    Assert.That(_lastMaterialColor, Is.EqualTo(tint));
    Assert.That(ShaderLookups, Is.EqualTo(new[] { "Custom/Piece" }));
  }

  [Test]
  public void AddCubePart_WhenWoodFloorMaterialMissingAndCustomShaderMissing_FallsBackToSpritesDefault()
  {
    var parent = new GameObject("Parent");
    var woodGo = new GameObject("WoodFloorNoMat");
    LoadValheimAssets.woodFloorPiece = woodGo.AddComponent<Piece>();
    var woodRenderer = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
    _unity.Registry.RegisterComponent(woodGo, woodRenderer);
    // woodRenderer has no entry in SharedMaterials -> null sharedMaterial

    var fallbackShader = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    _customPieceShader = null;
    _spritesDefaultShader = fallbackShader;

    var cube = PlaceholderPrefabBuilder.AddCubePart(parent.transform, "FallbackCube", Vector3.zero, Vector3.one, Color.cyan, withCollider: false);

    Assert.That(cube.GetComponent<Collider>() == null, Is.True);
    Assert.That(_lastShaderSource, Is.SameAs(fallbackShader));
    Assert.That(_lastMaterialColor, Is.EqualTo(Color.cyan));
    Assert.That(ShaderLookups, Is.EqualTo(new[] { "Custom/Piece", "Sprites/Default" }));
  }

  [Test]
  public void AddCubePart_WhenRendererAndColliderAbsent_ReturnsConfiguredCubeWithoutThrowing()
  {
    var parent = new GameObject("Parent");
    _omitRendererOnPrimitive = true;
    _omitColliderOnPrimitive = true;

    var cube = PlaceholderPrefabBuilder.AddCubePart(
      parent.transform,
      "BareCube",
      new Vector3(0f, 3f, 0f),
      Vector3.one,
      Color.green,
      withCollider: false);

    Assert.That(cube != null, Is.True);
    Assert.That(cube.transform.localPosition, Is.EqualTo(new Vector3(0f, 3f, 0f)));
    Assert.That(cube.GetComponent<Renderer>() == null, Is.True);
    Assert.That(cube.GetComponent<Collider>() == null, Is.True);
    Assert.That(ShaderLookups, Is.Empty);
  }
}
