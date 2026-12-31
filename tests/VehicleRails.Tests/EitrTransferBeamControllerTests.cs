using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using Zolantris.ModUtils;

namespace VehicleRails.Tests;

/// <summary>
/// Headless NUnity extension module providing stateful backing storage for rendering APIs
/// not yet covered by <see cref="UnityRenderingHarnessModule"/>: <see cref="MaterialPropertyBlock"/>,
/// <see cref="Renderer.sharedMaterials"/>, <see cref="LineRenderer"/> curve/alignment/positions,
/// <see cref="AnimationCurve"/> keyframes, <see cref="Shader.isSupported"/>, <see cref="Mesh.bounds"/>,
/// <see cref="MeshFilter.sharedMesh"/>, recursive <see cref="UnityEngine.Object.Instantiate"/>,
/// and <c>[RequireComponent(typeof(LineRenderer))]</c> for <see cref="EitrTransferBeamController"/>.
/// </summary>
internal sealed class BeamTestHarnessModule : IUnityHarnessModule
{
  public const string HarmonyId = "com.valheimvehicles.tests.beamharness";

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  public sealed class PropertyBlockSnapshot
  {
    public readonly Dictionary<int, Color> Colors = new();
    public readonly Dictionary<int, Vector4> Vectors = new();
    public readonly Dictionary<int, float> Floats = new();

    public void Clear()
    {
      Colors.Clear();
      Vectors.Clear();
      Floats.Clear();
    }

    public void CopyFrom(PropertyBlockSnapshot src)
    {
      Colors.Clear();
      foreach (var kv in src.Colors) Colors[kv.Key] = kv.Value;
      Vectors.Clear();
      foreach (var kv in src.Vectors) Vectors[kv.Key] = kv.Value;
      Floats.Clear();
      foreach (var kv in src.Floats) Floats[kv.Key] = kv.Value;
    }
  }

  public sealed class LineExtraState
  {
    public LineTextureMode TextureMode = LineTextureMode.Stretch;
    public LineAlignment Alignment = LineAlignment.View;
    public int NumCornerVertices;
    public int NumCapVertices;
    public AnimationCurve? WidthCurve;
  }

  private static BeamTestHarnessModule? _active;
  private readonly UnityRenderingHarnessModule _rendering;
  private Harmony? _harmony;

  private readonly Dictionary<MaterialPropertyBlock, PropertyBlockSnapshot> _blocks = new(RefEq<MaterialPropertyBlock>.Instance);
  private readonly Dictionary<Renderer, PropertyBlockSnapshot> _rendererBlocks = new(RefEq<Renderer>.Instance);
  private readonly Dictionary<Renderer, Material[]?> _rendererSharedMaterials = new(RefEq<Renderer>.Instance);
  private readonly Dictionary<LineRenderer, LineExtraState> _lineExtras = new(RefEq<LineRenderer>.Instance);
  private readonly Dictionary<AnimationCurve, Keyframe[]> _curveKeys = new(RefEq<AnimationCurve>.Instance);
  private readonly Dictionary<Shader, bool> _shaderSupported = new(RefEq<Shader>.Instance);
  private readonly Dictionary<Mesh, Bounds> _meshBounds = new(RefEq<Mesh>.Instance);
  private readonly Dictionary<MeshFilter, Mesh?> _meshFilterMeshes = new(RefEq<MeshFilter>.Instance);

  public Func<string, Shader?>? ShaderFindOverride { get; set; }
  public int InstantiateCount { get; private set; }

  public BeamTestHarnessModule(UnityRenderingHarnessModule rendering)
  {
    _rendering = rendering ?? throw new ArgumentNullException(nameof(rendering));
  }

  public void SetShaderSupported(Shader shader, bool supported) => _shaderSupported[shader] = supported;
  public void SetMeshBounds(Mesh mesh, Bounds bounds) => _meshBounds[mesh] = bounds;

  public LineExtraState GetLineExtra(LineRenderer lr)
  {
    if (!_lineExtras.TryGetValue(lr, out var state))
    {
      state = new LineExtraState();
      _lineExtras[lr] = state;
    }
    return state;
  }

  public PropertyBlockSnapshot? GetAppliedPropertyBlock(Renderer renderer)
  {
    return _rendererBlocks.TryGetValue(renderer, out var snap) ? snap : null;
  }

  public Keyframe[] GetCurveKeys(AnimationCurve? curve)
  {
    if (curve == null) return Array.Empty<Keyframe>();
    return _curveKeys.TryGetValue(curve, out var keys) ? (Keyframe[])keys.Clone() : Array.Empty<Keyframe>();
  }

  public void Apply(Harmony harmony, UnityObjectRegistry registry)
  {
    _active = this;
    _harmony = harmony;

    // Optional Shader.Find override (runs before UnityRenderingHarnessModule when set)
    var shaderFind = AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) });
    if (shaderFind != null)
    {
      _harmony.Patch(shaderFind, prefix: new HarmonyMethod(typeof(BeamTestHarnessModule), nameof(Shader_FindOverridePrefix)));
    }

    PatchPrefix(AccessTools.PropertyGetter(typeof(Shader), nameof(Shader.isSupported)), nameof(Shader_GetIsSupported));

    // MaterialPropertyBlock
    PatchPrefix(AccessTools.Constructor(typeof(MaterialPropertyBlock)), nameof(Mpb_Ctor));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(Mpb_SetColor));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }), nameof(Mpb_SetVector));
    PatchPrefix(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(Mpb_SetFloat));

    // Renderer extras
    PatchPrefix(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(Rend_SetPropertyBlock));
    PatchPrefix(AccessTools.Method(typeof(Renderer), nameof(Renderer.GetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(Rend_GetPropertyBlock));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Rend_GetSharedMaterials));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Rend_SetSharedMaterials));

    // LineRenderer extras
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(Lr_GetTextureMode));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(Lr_SetTextureMode));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(Lr_GetAlignment));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(Lr_SetAlignment));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(Lr_GetNumCornerVertices));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(Lr_SetNumCornerVertices));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(Lr_GetNumCapVertices));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(Lr_SetNumCapVertices));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(Lr_GetWidthCurve));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(Lr_SetWidthCurve));

    // AnimationCurve
    PatchPrefix(AccessTools.Constructor(typeof(AnimationCurve), new[] { typeof(Keyframe[]) }), nameof(Curve_Ctor));
    PatchPrefix(AccessTools.PropertyGetter(typeof(AnimationCurve), nameof(AnimationCurve.keys)), nameof(Curve_GetKeys));

    // Mesh & MeshFilter
    PatchPrefix(AccessTools.Constructor(typeof(Mesh)), nameof(Mesh_Ctor));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
    PatchPrefix(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_SetBounds));
    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(Mf_GetSharedMesh));
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(Mf_SetSharedMesh));

    // Instantiate with parent (used by UpdateOceanShaftExtensions)
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent",
        new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      nameof(Obj_CloneSingleWithParent));

    // Support [RequireComponent(typeof(LineRenderer))] when adding EitrTransferBeamController
    var addCompInternal = AccessTools.Method(typeof(GameObject), "Internal_AddComponentWithType", new[] { typeof(Type) });
    if (addCompInternal != null)
    {
      _harmony.Patch(addCompInternal, postfix: new HarmonyMethod(typeof(BeamTestHarnessModule), nameof(Go_AddComponentPostfix)));
    }
    var addCompPublic = AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) });
    if (addCompPublic != null)
    {
      _harmony.Patch(addCompPublic, postfix: new HarmonyMethod(typeof(BeamTestHarnessModule), nameof(Go_AddComponentPostfix)));
    }
  }

  public void Reset()
  {
    _harmony = null;
    _blocks.Clear();
    _rendererBlocks.Clear();
    _rendererSharedMaterials.Clear();
    _lineExtras.Clear();
    _curveKeys.Clear();
    _shaderSupported.Clear();
    _meshBounds.Clear();
    _meshFilterMeshes.Clear();
    ShaderFindOverride = null;
    InstantiateCount = 0;
    if (ReferenceEquals(_active, this)) _active = null;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null || _harmony == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(BeamTestHarnessModule), prefixName));
  }

  [HarmonyPriority(Priority.First)]
  private static bool Shader_FindOverridePrefix(string __0, ref Shader? __result)
  {
    var active = _active;
    if (active?.ShaderFindOverride == null) return true;
    __result = active.ShaderFindOverride(__0);
    return false;
  }

  private static bool Shader_GetIsSupported(Shader __instance, ref bool __result)
  {
    var active = _active;
    __result = active == null || !active._shaderSupported.TryGetValue(__instance, out var supported) || supported;
    return false;
  }

  private static PropertyBlockSnapshot GetOrCreateBlock(MaterialPropertyBlock block)
  {
    var active = _active!;
    if (!active._blocks.TryGetValue(block, out var snap))
    {
      snap = new PropertyBlockSnapshot();
      active._blocks[block] = snap;
    }
    return snap;
  }

  private static bool Mpb_Ctor(MaterialPropertyBlock __instance)
  {
    if (_active != null) _active._blocks[__instance] = new PropertyBlockSnapshot();
    return false;
  }

  private static bool Mpb_SetColor(MaterialPropertyBlock __instance, int __0, Color __1)
  {
    if (_active != null) GetOrCreateBlock(__instance).Colors[__0] = __1;
    return false;
  }

  private static bool Mpb_SetVector(MaterialPropertyBlock __instance, int __0, Vector4 __1)
  {
    if (_active != null) GetOrCreateBlock(__instance).Vectors[__0] = __1;
    return false;
  }

  private static bool Mpb_SetFloat(MaterialPropertyBlock __instance, int __0, float __1)
  {
    if (_active != null) GetOrCreateBlock(__instance).Floats[__0] = __1;
    return false;
  }

  private static bool Rend_SetPropertyBlock(Renderer __instance, MaterialPropertyBlock? __0)
  {
    var active = _active;
    if (active == null) return false;
    if (__0 == null)
    {
      active._rendererBlocks.Remove(__instance);
      return false;
    }

    var src = GetOrCreateBlock(__0);
    if (!active._rendererBlocks.TryGetValue(__instance, out var dst))
    {
      dst = new PropertyBlockSnapshot();
      active._rendererBlocks[__instance] = dst;
    }
    dst.CopyFrom(src);
    return false;
  }

  private static bool Rend_GetPropertyBlock(Renderer __instance, MaterialPropertyBlock? __0)
  {
    var active = _active;
    if (active == null || __0 == null) return false;
    var dst = GetOrCreateBlock(__0);
    if (active._rendererBlocks.TryGetValue(__instance, out var src))
    {
      dst.CopyFrom(src);
    }
    else
    {
      dst.Clear();
    }
    return false;
  }

  private static bool Rend_GetSharedMaterials(Renderer __instance, ref Material[] __result)
  {
    var active = _active;
    if (active == null || !active._rendererSharedMaterials.TryGetValue(__instance, out var mats) || mats == null)
    {
      __result = Array.Empty<Material>();
      return false;
    }
    __result = (Material[])mats.Clone();
    return false;
  }

  private static bool Rend_SetSharedMaterials(Renderer __instance, Material[]? __0)
  {
    var active = _active;
    if (active == null) return false;
    active._rendererSharedMaterials[__instance] = __0 != null ? (Material[])__0.Clone() : null;
    return false;
  }

  private static bool Lr_GetTextureMode(LineRenderer __instance, ref LineTextureMode __result)
  {
    __result = _active != null ? _active.GetLineExtra(__instance).TextureMode : LineTextureMode.Stretch;
    return false;
  }

  private static bool Lr_SetTextureMode(LineRenderer __instance, LineTextureMode __0)
  {
    if (_active != null) _active.GetLineExtra(__instance).TextureMode = __0;
    return false;
  }

  private static bool Lr_GetAlignment(LineRenderer __instance, ref LineAlignment __result)
  {
    __result = _active != null ? _active.GetLineExtra(__instance).Alignment : LineAlignment.View;
    return false;
  }

  private static bool Lr_SetAlignment(LineRenderer __instance, LineAlignment __0)
  {
    if (_active != null) _active.GetLineExtra(__instance).Alignment = __0;
    return false;
  }

  private static bool Lr_GetNumCornerVertices(LineRenderer __instance, ref int __result)
  {
    __result = _active != null ? _active.GetLineExtra(__instance).NumCornerVertices : 0;
    return false;
  }

  private static bool Lr_SetNumCornerVertices(LineRenderer __instance, int __0)
  {
    if (_active != null) _active.GetLineExtra(__instance).NumCornerVertices = __0;
    return false;
  }

  private static bool Lr_GetNumCapVertices(LineRenderer __instance, ref int __result)
  {
    __result = _active != null ? _active.GetLineExtra(__instance).NumCapVertices : 0;
    return false;
  }

  private static bool Lr_SetNumCapVertices(LineRenderer __instance, int __0)
  {
    if (_active != null) _active.GetLineExtra(__instance).NumCapVertices = __0;
    return false;
  }

  private static bool Lr_GetWidthCurve(LineRenderer __instance, ref AnimationCurve? __result)
  {
    __result = _active != null ? _active.GetLineExtra(__instance).WidthCurve : null;
    return false;
  }

  private static bool Lr_SetWidthCurve(LineRenderer __instance, AnimationCurve? __0)
  {
    if (_active != null) _active.GetLineExtra(__instance).WidthCurve = __0;
    return false;
  }

  private static bool Lr_SetPositions(LineRenderer __instance, Vector3[]? __0)
  {
    var active = _active;
    if (active == null || __0 == null) return false;
    var state = active._rendering.GetOrCreateLineRendererState(__instance);
    var count = Math.Min(state.Positions.Count, __0.Length);
    for (var i = 0; i < count; i++)
    {
      state.Positions[i] = __0[i];
    }
    return false;
  }

  private static bool Curve_Ctor(AnimationCurve __instance, Keyframe[]? __0)
  {
    if (_active != null)
    {
      _active._curveKeys[__instance] = __0 != null ? (Keyframe[])__0.Clone() : Array.Empty<Keyframe>();
    }
    return false;
  }

  private static bool Curve_GetKeys(AnimationCurve __instance, ref Keyframe[] __result)
  {
    __result = _active != null && _active._curveKeys.TryGetValue(__instance, out var keys)
      ? (Keyframe[])keys.Clone()
      : Array.Empty<Keyframe>();
    return false;
  }

  private static bool Mesh_Ctor(Mesh __instance)
  {
    if (_active != null) _active._meshBounds[__instance] = new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result)
  {
    __result = _active != null && _active._meshBounds.TryGetValue(__instance, out var b)
      ? b
      : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool Mesh_SetBounds(Mesh __instance, Bounds __0)
  {
    if (_active != null) _active._meshBounds[__instance] = __0;
    return false;
  }

  private static bool Mf_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    __result = _active != null && _active._meshFilterMeshes.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool Mf_SetSharedMesh(MeshFilter __instance, Mesh? __0)
  {
    if (_active != null) _active._meshFilterMeshes[__instance] = __0;
    return false;
  }

  private static bool Obj_CloneSingleWithParent(
    UnityEngine.Object __0,
    Transform __1,
    bool __2,
    ref UnityEngine.Object __result)
  {
    var active = _active;
    if (active != null) active.InstantiateCount++;

    if (__0 is GameObject src)
    {
      __result = CloneHierarchy(src, __1, __2);
      return false;
    }

    __result = __0;
    return false;
  }

  private static GameObject CloneHierarchy(GameObject src, Transform? parent, bool worldPositionStays)
  {
    var clone = new GameObject(src.name + "(Clone)");
    clone.SetActive(src.activeSelf);
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays);
    }
    clone.transform.localPosition = src.transform.localPosition;
    clone.transform.localRotation = src.transform.localRotation;
    clone.transform.localScale = src.transform.localScale;

    if (src.GetComponent<BoxCollider>() != null)
    {
      clone.AddComponent<BoxCollider>();
    }

    var srcFilter = src.GetComponent<MeshFilter>();
    if (srcFilter != null)
    {
      var dstFilter = clone.AddComponent<MeshFilter>();
      dstFilter.sharedMesh = srcFilter.sharedMesh;
    }

    for (var i = 0; i < src.transform.childCount; i++)
    {
      var child = src.transform.GetChild(i);
      if (child != null)
      {
        CloneHierarchy(child.gameObject, clone.transform, false);
      }
    }

    return clone;
  }

  private static void Go_AddComponentPostfix(GameObject __instance, Type __0)
  {
    if (__0.FullName == "Zolantris.ModUtils.EitrTransferBeamController" &&
        __instance.GetComponent<LineRenderer>() == null)
    {
      __instance.AddComponent<LineRenderer>();
    }
  }
}

[TestFixture]
[NonParallelizable]
public class EitrTransferBeamControllerTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private BeamTestHarnessModule _beamExt = null!;

  [SetUp]
  public void SetUp()
  {
    // Initialize NUnity rendering harness BEFORE referencing EitrTransferBeamController
    // so its static readonly Shader.PropertyToID(...) fields never hit native icalls.
    _unity = new UnityTestHarness();
    _rendering = new UnityRenderingHarnessModule();
    _beamExt = new BeamTestHarnessModule(_rendering);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(_rendering);
    _unity.UseModule(_beamExt);
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  private static EitrTransferBeamController CreateController(string name = "BeamHost")
  {
    var go = new GameObject(name);
    go.AddComponent<LineRenderer>();
    return go.AddComponent<EitrTransferBeamController>();
  }

  [Test]
  public void ShaderPropertyIds_AreAllUniqueAndNonZero()
  {
    var ids = new[]
    {
      EitrTransferBeamController.ColorShaderId,
      EitrTransferBeamController.ScrollSpeedShaderId,
      EitrTransferBeamController.IntensityShaderId,
      EitrTransferBeamController.ContrastShaderId,
      EitrTransferBeamController.PulseSpeedShaderId,
      EitrTransferBeamController.PulseWidthShaderId,
      EitrTransferBeamController.PulseIntensityShaderId,
      EitrTransferBeamController.EdgeFadeShaderId,
      EitrTransferBeamController.RadialSoftnessShaderId,
      EitrTransferBeamController.CoreOpacityShaderId,
      EitrTransferBeamController.MainTexStShaderId
    };

    Assert.Multiple(() =>
    {
      Assert.That(ids, Is.Unique);
      Assert.That(ids, Has.All.Not.EqualTo(0));
    });
  }

  [Test]
  public void Line_CachesExistingLineRenderer_AndAddComponentSatisfiesRequireComponent()
  {
    var go = new GameObject("AutoRequireHost");
    var controller = go.AddComponent<EitrTransferBeamController>();

    var first = controller.Line;
    var second = controller.Line;

    Assert.Multiple(() =>
    {
      Assert.That(first != null, Is.True);
      Assert.That(second, Is.SameAs(first));
      Assert.That(controller.BasePoints, Is.Empty);
    });
  }

  [Test]
  public void Initialize_ConfiguresLineRendererAndAssignsMaterialWhenProvided()
  {
    var controller = CreateController();
    var shader = Shader.Find("Custom/EitrTransferBeam");
    var mat = new Material(shader);

    controller.Initialize(mat, rngSeed: 42);

    var lr = controller.Line;
    Assert.Multiple(() =>
    {
      Assert.That(lr.useWorldSpace, Is.True);
      Assert.That(lr.alignment, Is.EqualTo(LineAlignment.View));
      Assert.That(lr.numCornerVertices, Is.EqualTo(2));
      Assert.That(lr.numCapVertices, Is.EqualTo(2));
      Assert.That(lr.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
      Assert.That(lr.receiveShadows, Is.False);
      Assert.That(EitrTransferBeamController.BeamRenderQueue, Is.EqualTo(3001));
      Assert.That(EitrTransferBeamController.DefaultBeamRenderQueue, Is.EqualTo(3001));
      Assert.That(EitrTransferBeamController.UnderwaterBeamRenderQueue, Is.EqualTo(2499));
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(3001));
      Assert.That(lr.sortingOrder, Is.EqualTo(EitrTransferBeamController.BeamSortingOrder));
      Assert.That(lr.sharedMaterial, Is.SameAs(mat));
      Assert.That(lr.textureMode, Is.EqualTo(LineTextureMode.Stretch));
      Assert.That(lr.widthMultiplier, Is.EqualTo(1f));
      Assert.That(lr.startColor, Is.EqualTo(Color.white));
      Assert.That(lr.endColor, Is.EqualTo(Color.white));
    });
  }

  [Test]
  public void Initialize_WithNullMaterial_PreservesExistingSharedMaterial()
  {
    var controller = CreateController();
    var existingMat = new Material(Shader.Find("Sprites/Default"));
    controller.Line.sharedMaterial = existingMat;

    controller.Initialize(null);

    Assert.That(controller.Line.sharedMaterial, Is.SameAs(existingMat));
  }

  [Test]
  public void ApplyConfig_ClonesAndSanitizesInput_AndForcesStretchModeWithExpectedWidthCurve()
  {
    var controller = CreateController();
    var custom = new EitrTransferBeamConfig
    {
      StartWidth = 50f,           // clamped to 3.0f
      EndWidth = -2f,             // clamped to 0.02f
      MidWidthMultiplier = 1.5f,
      TextureMode = LineTextureMode.Tile, // intentionally overridden to Stretch
      Intensity = 2.5f,
      Contrast = 1.8f,
      PulseSpeed = 3.2f,
      PulseWidth = 0.22f,
      PulseIntensity = 1.4f,
      EdgeFade = 0.1f,
      RadialSoftness = 1.2f,
      CoreOpacity = 0.8f,
      ScrollSpeed = new Vector2(-4f, 0.5f),
      Color = new Color(0.1f, 0.9f, 0.5f, 0.7f)
    };

    controller.ApplyConfig(custom);

    // Mutate caller's instance after ApplyConfig to verify cloning
    custom.Intensity = 9.9f;
    custom.Color = Color.red;

    var lr = controller.Line;
    var keys = _beamExt.GetCurveKeys(lr.widthCurve);
    var pb = _beamExt.GetAppliedPropertyBlock(lr)!;

    Assert.Multiple(() =>
    {
      Assert.That(controller.Config.StartWidth, Is.EqualTo(3.0f).Within(0.0001f));
      Assert.That(controller.Config.EndWidth, Is.EqualTo(0.02f).Within(0.0001f));
      Assert.That(controller.Config.Intensity, Is.EqualTo(2.5f).Within(0.0001f));
      Assert.That(controller.Config.Color, Is.EqualTo(new Color(0.1f, 0.9f, 0.5f, 0.7f)));
      Assert.That(lr.textureMode, Is.EqualTo(LineTextureMode.Stretch));
      Assert.That(lr.widthMultiplier, Is.EqualTo(1f));
      Assert.That(keys, Has.Length.EqualTo(3));
      Assert.That(keys[0].time, Is.EqualTo(0f));
      Assert.That(keys[0].value, Is.EqualTo(3.0f).Within(0.0001f));
      Assert.That(keys[1].time, Is.EqualTo(0.5f));
      Assert.That(keys[1].value, Is.EqualTo((3.0f + 0.02f) * 0.5f * 1.5f).Within(0.0001f));
      Assert.That(keys[2].time, Is.EqualTo(1f));
      Assert.That(keys[2].value, Is.EqualTo(0.02f).Within(0.0001f));
      Assert.That(pb.Colors[EitrTransferBeamController.ColorShaderId], Is.EqualTo(new Color(0.1f, 0.9f, 0.5f, 0.7f)));
      Assert.That(pb.Vectors[EitrTransferBeamController.ScrollSpeedShaderId], Is.EqualTo(new Vector4(-4f, 0.5f, 0f, 0f)));
      Assert.That(pb.Floats[EitrTransferBeamController.IntensityShaderId], Is.EqualTo(2.5f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.ContrastShaderId], Is.EqualTo(1.8f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.PulseSpeedShaderId], Is.EqualTo(3.2f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.PulseWidthShaderId], Is.EqualTo(0.22f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.PulseIntensityShaderId], Is.EqualTo(1.4f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.EdgeFadeShaderId], Is.EqualTo(0.1f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.RadialSoftnessShaderId], Is.EqualTo(1.2f).Within(0.0001f));
      Assert.That(pb.Floats[EitrTransferBeamController.CoreOpacityShaderId], Is.EqualTo(0.8f).Within(0.0001f));
    });
  }

  [Test]
  public void SetRuntimeBeamRenderQueue_ClampsInvokesEventOnChangeOnlyAndResets()
  {
    var observed = new List<int>();
    void Handler(int q) => observed.Add(q);
    EitrTransferBeamController.OnBeamRenderQueueChanged += Handler;
    try
    {
      Assert.That(EitrTransferBeamController.SetRuntimeBeamRenderQueue(100), Is.EqualTo(EitrTransferBeamController.MinBeamRenderQueue));
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(2000));

      // Repeating same clamped value does not re-fire
      Assert.That(EitrTransferBeamController.SetRuntimeBeamRenderQueue(1500), Is.EqualTo(2000));

      Assert.That(EitrTransferBeamController.SetRuntimeBeamRenderQueue(9999), Is.EqualTo(EitrTransferBeamController.MaxBeamRenderQueue));
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(4000));

      Assert.That(EitrTransferBeamController.SetRuntimeBeamRenderQueue(2889), Is.EqualTo(2889));
      EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(3001));

      Assert.That(observed, Is.EqualTo(new[] { 2000, 4000, 2889, 3001 }));
    }
    finally
    {
      EitrTransferBeamController.OnBeamRenderQueueChanged -= Handler;
      EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
    }
  }

  [Test]
  public void DualQueueUnderwaterPass_CreatesCached2499Material_AndSyncsLineRenderer()
  {
    EitrTransferBeamController.ClearUnderwaterMaterialCache();
    try
    {
      Assert.That(EitrTransferBeamController.GetOrCreateUnderwaterMaterial(null), Is.Null);

      var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
      var srcMat = new Material(shader) { renderQueue = EitrTransferBeamController.DefaultBeamRenderQueue };

      var controller = CreateController();
      controller.Initialize(srcMat, rngSeed: 42);
      controller.SetPath(Vector3.zero, new Vector3(0f, 10f, 0f), applyJitter: false);

      var uwLine = controller.UnderwaterLine;
      Assert.That(uwLine, Is.Not.Null);
      Assert.That(uwLine!.sharedMaterial, Is.Not.Null);
      Assert.That(uwLine.sharedMaterial.renderQueue, Is.EqualTo(EitrTransferBeamController.UnderwaterBeamRenderQueue));
      Assert.That(uwLine.positionCount, Is.EqualTo(controller.Line.positionCount));

      // Calling GetOrCreateUnderwaterMaterial again returns the cached instance and enforces 2499
      var cached = EitrTransferBeamController.GetOrCreateUnderwaterMaterial(srcMat);
      Assert.That(cached, Is.SameAs(uwLine.sharedMaterial));
      cached!.renderQueue = 3000;
      var repaired = EitrTransferBeamController.GetOrCreateUnderwaterMaterial(srcMat);
      Assert.That(repaired, Is.SameAs(cached));
      Assert.That(repaired!.renderQueue, Is.EqualTo(2499));

      // SyncUnderwaterPass null guards & position sync
      EitrTransferBeamController.SyncUnderwaterPass(null, uwLine, null, true);
      EitrTransferBeamController.SyncUnderwaterPass(controller.Line, null, null, true);
      controller.Line.positionCount = 2;
      controller.Line.SetPosition(0, new Vector3(1f, 2f, 3f));
      controller.Line.SetPosition(1, new Vector3(4f, 5f, 6f));
      EitrTransferBeamController.SyncUnderwaterPass(controller.Line, uwLine, null, syncPositions: true);
      Assert.That(uwLine.positionCount, Is.EqualTo(2));
    }
    finally
    {
      EitrTransferBeamController.ClearUnderwaterMaterialCache();
    }
  }

  [Test]
  public void ApplyConfig_WithNull_ResetsToDefaultPreset()
  {
    var controller = CreateController();
    controller.ApplyConfig(EitrTransferBeamConfig.CreateScrapperPreset());

    controller.ApplyConfig(null);

    var expected = EitrTransferBeamConfig.CreateDefault();
    Assert.Multiple(() =>
    {
      Assert.That(controller.Config.StartWidth, Is.EqualTo(expected.StartWidth).Within(0.0001f));
      Assert.That(controller.Config.EndWidth, Is.EqualTo(expected.EndWidth).Within(0.0001f));
      Assert.That(controller.Config.Intensity, Is.EqualTo(expected.Intensity).Within(0.0001f));
      Assert.That(controller.Config.Color, Is.EqualTo(expected.Color));
    });
  }

  [Test]
  public void SetPath_SetsMainTexTiling_PinsEndpoints_AndUsesBlockedCallback()
  {
    var controller = CreateController();
    controller.Initialize(null, rngSeed: 7);

    var start = new Vector3(0f, 1f, 0f);
    var end = new Vector3(10f, 1f, 0f);
    var blockedCalls = 0;

    controller.SetPath(
      start,
      end,
      isSegmentBlocked: (a, b) =>
      {
        blockedCalls++;
        // Block only the low middle region so the builder must select an arched detour
        // rather than failing unconditionally on the shared vertical launch/arrival stems.
        var midX = (a.x + b.x) * 0.5f;
        return midX > 2f && midX < 8f && Mathf.Max(a.y, b.y) < 2.6f;
      },
      applyJitter: false,
      startDirection: Vector3.up,
      endDirection: Vector3.up);

    var lr = controller.Line;
    var pb = _beamExt.GetAppliedPropertyBlock(lr)!;
    var expectedTilesX = Mathf.Max(0.5f, 10f * controller.Config.TextureTilingPerMeter);

    Assert.Multiple(() =>
    {
      Assert.That(blockedCalls, Is.GreaterThan(0));
      Assert.That(controller.BasePoints.Count, Is.EqualTo(19)); // 16 segments -> 17 curve pts + 2 stem pts
      Assert.That(lr.positionCount, Is.EqualTo(controller.BasePoints.Count));
      Assert.That(lr.GetPosition(0), Is.EqualTo(start));
      Assert.That(lr.GetPosition(lr.positionCount - 1), Is.EqualTo(end));
      Assert.That(pb.Vectors[EitrTransferBeamController.MainTexStShaderId],
        Is.EqualTo(new Vector4(expectedTilesX, 1f, 0f, 0f)));
      // Midpoint lifted above the blocked middle obstacle (direct path midpoint is 2.375)
      Assert.That(controller.GetMidpoint().y, Is.GreaterThan(2.6f));
    });
  }

  [Test]
  public void SetPath_ShortDistance_ClampsTilesXToMinimumHalf()
  {
    var controller = CreateController();
    controller.Initialize(null);
    controller.Config.TextureTilingPerMeter = 0.2f;

    controller.SetPath(Vector3.zero, new Vector3(0.05f, 0f, 0f), applyJitter: false);

    var pb = _beamExt.GetAppliedPropertyBlock(controller.Line)!;
    Assert.That(pb.Vectors[EitrTransferBeamController.MainTexStShaderId].x, Is.EqualTo(0.5f).Within(0.0001f));
  }

  [Test]
  public void RefreshPoints_WithJitter_PreservesBasePointsAndEndpoints_AndIsDeterministicPerSeed()
  {
    var start = new Vector3(0f, 0f, 0f);
    var end = new Vector3(12f, 0f, 0f);

    var c1 = CreateController("Beam1");
    c1.Initialize(null, rngSeed: 999);
    c1.Config.JitterAmplitude = 0.5f;
    c1.SetPath(start, end, applyJitter: true);

    var c2 = CreateController("Beam2");
    c2.Initialize(null, rngSeed: 999);
    c2.Config.JitterAmplitude = 0.5f;
    c2.SetPath(start, end, applyJitter: true);

    var count = c1.BasePoints.Count;
    var midIdx = count / 2;
    var baseMidBefore = c1.BasePoints[midIdx];
    var jitteredMid1 = c1.Line.GetPosition(midIdx);
    var jitteredMid2 = c2.Line.GetPosition(midIdx);

    // Disable jitter: rendered points must match unjittered BasePoints exactly
    c1.RefreshPoints(applyJitter: false);
    var restoredMid = c1.Line.GetPosition(midIdx);

    Assert.Multiple(() =>
    {
      Assert.That(jitteredMid1, Is.EqualTo(jitteredMid2));
      Assert.That(Vector3.Distance(jitteredMid1, baseMidBefore), Is.GreaterThan(0.0001f));
      Assert.That(restoredMid, Is.EqualTo(baseMidBefore));
      Assert.That(c1.Line.GetPosition(0), Is.EqualTo(start));
      Assert.That(c1.Line.GetPosition(count - 1), Is.EqualTo(end));
    });
  }

  [Test]
  public void RefreshPoints_SkipsJitterWhenAmplitudeNearZero()
  {
    var controller = CreateController();
    controller.Initialize(null, rngSeed: 123);
    controller.Config.JitterAmplitude = 0.00005f;
    controller.SetPath(Vector3.zero, new Vector3(10f, 0f, 0f), applyJitter: true);

    for (var i = 0; i < controller.BasePoints.Count; i++)
    {
      Assert.That(controller.Line.GetPosition(i), Is.EqualTo(controller.BasePoints[i]));
    }
  }

  [Test]
  public void ApplyFade_ScalesColorAlphaWithoutMutatingConfig_AndPreservesMainTexSt()
  {
    var controller = CreateController();
    controller.Initialize(null);
    controller.Config.FadeInFraction = 0.25f;
    controller.Config.FadeOutFraction = 0.25f;
    controller.Config.Color = new Color(0.2f, 0.4f, 0.8f, 0.6f);
    controller.SetPath(Vector3.zero, new Vector3(8f, 0f, 0f), applyJitter: false);

    var expectedSt = _beamExt.GetAppliedPropertyBlock(controller.Line)!
      .Vectors[EitrTransferBeamController.MainTexStShaderId];

    // Halfway through fade-in (t = 0.125 -> fade = 0.5)
    controller.ApplyFade(0.125f);
    var pb = _beamExt.GetAppliedPropertyBlock(controller.Line)!;
    var fadedColor = pb.Colors[EitrTransferBeamController.ColorShaderId];

    Assert.Multiple(() =>
    {
      Assert.That(fadedColor.r, Is.EqualTo(0.2f).Within(0.0001f));
      Assert.That(fadedColor.g, Is.EqualTo(0.4f).Within(0.0001f));
      Assert.That(fadedColor.b, Is.EqualTo(0.8f).Within(0.0001f));
      Assert.That(fadedColor.a, Is.EqualTo(0.3f).Within(0.0001f));
      Assert.That(controller.Config.Color.a, Is.EqualTo(0.6f).Within(0.0001f));
      Assert.That(pb.Vectors[EitrTransferBeamController.MainTexStShaderId], Is.EqualTo(expectedSt));
    });

    // At peak (t = 0.5 -> fade = 1.0)
    controller.ApplyFade(0.5f);
    Assert.That(_beamExt.GetAppliedPropertyBlock(controller.Line)!
      .Colors[EitrTransferBeamController.ColorShaderId].a, Is.EqualTo(0.6f).Within(0.0001f));

    // At end (t = 1.0 -> fade = 0.0)
    controller.ApplyFade(1.0f);
    Assert.That(_beamExt.GetAppliedPropertyBlock(controller.Line)!
      .Colors[EitrTransferBeamController.ColorShaderId].a, Is.EqualTo(0f).Within(0.0001f));
  }

  [Test]
  public void GetMidpoint_ReturnsTransformPositionWhenEmpty_AndMiddleBasePointWhenPopulated()
  {
    var controller = CreateController();
    controller.transform.position = new Vector3(5f, 3f, -2f);

    Assert.That(controller.GetMidpoint(), Is.EqualTo(new Vector3(5f, 3f, -2f)));

    controller.SetPath(new Vector3(0f, 0f, 0f), new Vector3(10f, 0f, 0f), applyJitter: false);
    Assert.That(controller.GetMidpoint(), Is.EqualTo(controller.BasePoints[controller.BasePoints.Count / 2]));
  }
}
