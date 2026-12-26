using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ConvexHullLib.Tests;

[TestFixture]
public class ConvexHullApiAndJobHandlerTests
{
  private const string HarmonyId = "com.convexhulllib.tests.api";

  private static Harmony? _harmony;
  private static readonly Dictionary<string, int> LayerMap = new()
  {
    { "Default", 0 },
    { "Ignore Raycast", 2 },
    { "Water", 4 },
    { "UI", 5 },
    { "terrain", 8 },
    { "character", 9 },
    { "piece", 10 },
    { "item", 12 },
    { "static_solid", 13 },
    { "character_trigger", 14 },
    { "Default_small", 15 },
    { "piece_nonsolid", 16 },
    { "hitbox", 17 },
    { "character_net", 18 },
    { "viewbox", 19 },
    { "character_nonenv", 20 },
    { "effect", 21 },
    { "ghost", 22 },
    { "skybox", 23 },
    { "WaterVolume", 24 },
    { "character_ghost", 25 },
    { "character_noenv", 26 },
    { "vehicle", 28 },
    { "vehicle_custom", 29 },
    { "smoke", 31 },
  };

  private static readonly Dictionary<int, string> LayerIdToName =
    LayerMap.ToDictionary(kvp => kvp.Value, kvp => kvp.Key);

  // Saved global providers/statics
  private static Func<string, int>? _origNameToLayer;
  private static Func<int, string>? _origLayerToName;
  private static Func<string[], int>? _origGetMask;

  // Per-test Harmony backing state
  private sealed class RefEq : IEqualityComparer<object>
  {
    public static readonly RefEq Instance = new();
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class MeshState
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Vector2[] Uv = Array.Empty<Vector2>();
    public IndexFormat IndexFormat = IndexFormat.UInt16;
    public bool IsReadable = true;
    public bool ThrowOnRead;
    public bool MarkedDynamic;
    public int RecalculateNormalsCalls;
    public int RecalculateBoundsCalls;
    public int ClearCalls;
  }

  private sealed class MaterialState
  {
    public Color Color = Color.white;
    public Dictionary<int, float> Floats = new();
  }

  private sealed class PhysicsMaterialState
  {
    public string Name = string.Empty;
    public float DynamicFriction;
    public float StaticFriction;
    public float Bounciness;
    public PhysicsMaterialCombine FrictionCombine;
  }

  private sealed class ColliderState
  {
    public bool Enabled = true;
    public bool IsTrigger;
    public Bounds Bounds = new(Vector3.zero, Vector3.one);
    public bool HasExplicitBounds;
    public LayerMask IncludeLayers;
    public LayerMask ExcludeLayers;
    public Vector3 Center = Vector3.zero;
    public Vector3 Size = Vector3.one;
    public float Radius = 0.5f;
    public float Height = 2f;
    public int Direction = 1;
    public Mesh? SharedMesh;
    public bool Convex;
    public PhysicsMaterial? Material;
    public MeshColliderCookingOptions CookingOptions;
    public bool ThrowOnCookingOptions;
  }

  private sealed class RendererState
  {
    public Material? Material;
    public Material? SharedMaterial;
    public ShadowCastingMode ShadowCastingMode;
    public bool ReceiveShadows = true;
    public LightProbeUsage LightProbeUsage;
    public ReflectionProbeUsage ReflectionProbeUsage;
  }

  private sealed class MeshFilterState
  {
    public Mesh? Mesh;
  }

  private sealed class RigidbodyState
  {
    public Vector3 WorldCenterOfMass;
    public LayerMask IncludeLayers;
    public LayerMask ExcludeLayers;
  }

  private static readonly Dictionary<object, MeshState> Meshes = new(RefEq.Instance);
  private static readonly Dictionary<object, MaterialState> Materials = new(RefEq.Instance);
  private static readonly Dictionary<object, PhysicsMaterialState> PhysicsMaterials = new(RefEq.Instance);
  private static readonly Dictionary<object, ColliderState> Colliders = new(RefEq.Instance);
  private static readonly Dictionary<object, RendererState> Renderers = new(RefEq.Instance);
  private static readonly Dictionary<object, MeshFilterState> MeshFilters = new(RefEq.Instance);
  private static readonly Dictionary<object, RigidbodyState> Rigidbodies = new(RefEq.Instance);

  private static readonly Dictionary<string, int> ShaderPropIds = new();
  private static int _nextShaderPropId = 100;
  private static int _gizmoDrawWireCubeCalls;
  private static Color _lastGizmoColor;
  private static readonly Queue<bool> JobIsCompletedQueue = new();
  private static bool _defaultJobIsCompleted = true;
  private static int _jobScheduleCalls;
  private static int _jobCompleteCalls;
  private static readonly List<string> Logs = new();

  private UnityTestHarness _harness = null!;
  private GameObject _root = null!;
  private ConvexHullAPI _api = null!;

  // Saved ConvexHullAPI static fields
  private PreviewModesBackup _savedStatics;

  private struct PreviewModesBackup
  {
    public bool CanRenderBubble;
    public bool HasInitialized;
    public Material? DebugMaterial;
    public Material? BubbleMaterial;
    public Color DebugMaterialColor;
    public Color BubbleMaterialColor;
    public Action<string> LoggerAPI;
    public bool UseWorld;
    public string MeshNamePrefix;
    public bool ShouldOptimizeGeneratedMeshes;
    public string MeshNameTriggerPrefix;
  }

  private sealed class StubHullSource : IHullColliderSource
  {
    public List<Collider> HullColliders { get; }

    public StubHullSource(IEnumerable<Collider> colliders)
    {
      HullColliders = new List<Collider>(colliders);
    }
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _origNameToLayer = LayerHelpers.NameToLayerProvider;
    _origLayerToName = LayerHelpers.LayerToNameProvider;
    _origGetMask = LayerHelpers.GetMaskProvider;

    LayerHelpers.NameToLayerProvider = name => LayerMap.TryGetValue(name, out var id) ? id : -1;
    LayerHelpers.LayerToNameProvider = id => LayerIdToName.TryGetValue(id, out var n) ? n : string.Empty;
    LayerHelpers.GetMaskProvider = names =>
    {
      var mask = 0;
      foreach (var name in names)
      {
        if (name != null && LayerMap.TryGetValue(name, out var id))
          mask |= 1 << id;
      }
      return mask;
    };
    LayerHelpers.InitializeLayerMasks();

    _harmony = new Harmony(HarmonyId);

    // Shader
    PatchStrip(AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }), nameof(Shader_PropertyToID));

    // Debug
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.Log), new[] { typeof(object) }), nameof(Debug_Log));
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.LogWarning), new[] { typeof(object) }), nameof(Debug_Log));
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) }), nameof(Debug_Log));

    // Gizmos
    PatchStrip(AccessTools.PropertySetter(typeof(Gizmos), nameof(Gizmos.color)), nameof(Gizmos_SetColor));
    PatchStrip(AccessTools.Method(typeof(Gizmos), nameof(Gizmos.DrawWireCube), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Gizmos_DrawWireCube));

    // GameObject.CreatePrimitive & Object.Instantiate
    PatchStrip(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(GO_CreatePrimitive));
    PatchStrip(AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }), nameof(Obj_CloneWithParent));

    // Transform.lossyScale
    PatchStrip(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)), nameof(Tr_GetLossyScale));

    // Mesh
    PatchStrip(AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) }), nameof(Mesh_InternalCreate));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.isReadable)), nameof(Mesh_GetIsReadable));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVerticesProp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTrianglesProp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_SetNormalsProp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_GetUv));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_SetUvProp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_GetIndexFormat));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_SetIndexFormat));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), new[] { typeof(bool) }), nameof(Mesh_Clear));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetVertices), new[] { typeof(Vector3[]) }), nameof(Mesh_SetVerticesArray));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetNormals), new[] { typeof(Vector3[]) }), nameof(Mesh_SetNormalsArray));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(int[]), typeof(int), typeof(bool) }), nameof(Mesh_SetTrianglesArray));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(Mesh_RecalculateNormals));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.MarkDynamic), Type.EmptyTypes), nameof(Mesh_MarkDynamic));

    // Material
    PatchStrip(AccessTools.Method(typeof(Material), "CreateWithShader", new[] { typeof(Material), typeof(Shader) }), nameof(NoOp));
    PatchStrip(AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(NoOp));
    PatchStrip(AccessTools.Method(typeof(Material), "CreateWithString", new[] { typeof(Material) }), nameof(NoOp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(Material_GetColor));
    PatchStrip(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(Material_SetColor));
    PatchStrip(AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(int), typeof(float) }), nameof(Material_SetFloatId));

    // PhysicsMaterial
    PatchStrip(AccessTools.Method(typeof(PhysicsMaterial), "Internal_CreateDynamicsMaterial", new[] { typeof(PhysicsMaterial), typeof(string) }), nameof(PhysMat_Create));
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.dynamicFriction)), nameof(PhysMat_GetDynamicFriction));
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.dynamicFriction)), nameof(PhysMat_SetDynamicFriction));
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.staticFriction)), nameof(PhysMat_GetStaticFriction));
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.staticFriction)), nameof(PhysMat_SetStaticFriction));
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounciness)), nameof(PhysMat_GetBounciness));
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounciness)), nameof(PhysMat_SetBounciness));
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.frictionCombine)), nameof(PhysMat_GetFrictionCombine));
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.frictionCombine)), nameof(PhysMat_SetFrictionCombine));

    // Collider base
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_GetEnabled));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_SetEnabled));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_GetIsTrigger));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_SetIsTrigger));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Col_GetBounds));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_GetIncludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_SetIncludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Col_GetExcludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Col_SetExcludeLayers));

    // BoxCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(Box_GetCenter));
    PatchStrip(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(Box_SetCenter));
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(Box_GetSize));
    PatchStrip(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(Box_SetSize));

    // SphereCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(SphereCollider), nameof(SphereCollider.center)), nameof(Sphere_GetCenter));
    PatchStrip(AccessTools.PropertySetter(typeof(SphereCollider), nameof(SphereCollider.center)), nameof(Sphere_SetCenter));
    PatchStrip(AccessTools.PropertyGetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(Sphere_GetRadius));
    PatchStrip(AccessTools.PropertySetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(Sphere_SetRadius));

    // CapsuleCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)), nameof(Capsule_GetCenter));
    PatchStrip(AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)), nameof(Capsule_SetCenter));
    PatchStrip(AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)), nameof(Capsule_GetRadius));
    PatchStrip(AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)), nameof(Capsule_SetRadius));
    PatchStrip(AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)), nameof(Capsule_GetHeight));
    PatchStrip(AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)), nameof(Capsule_SetHeight));
    PatchStrip(AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.direction)), nameof(Capsule_GetDirection));
    PatchStrip(AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.direction)), nameof(Capsule_SetDirection));

    // MeshCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_GetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_SetSharedMesh));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCol_GetConvex));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCol_SetConvex));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.material)), nameof(MeshCol_GetMaterial));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.material)), nameof(MeshCol_SetMaterial));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.cookingOptions)), nameof(MeshCol_GetCookingOptions));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.cookingOptions)), nameof(MeshCol_SetCookingOptions));

    // Renderer
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(Renderer_GetMaterial));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(Renderer_SetMaterial));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Renderer_GetSharedMaterial));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Renderer_SetSharedMaterial));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(Renderer_GetShadowCastingMode));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(Renderer_SetShadowCastingMode));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(Renderer_GetReceiveShadows));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(Renderer_SetReceiveShadows));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(Renderer_GetLightProbeUsage));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(Renderer_SetLightProbeUsage));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(Renderer_GetReflectionProbeUsage));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(Renderer_SetReflectionProbeUsage));

    // MeshFilter
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MeshFilter_GetMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MeshFilter_SetMesh));

    // Rigidbody
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_GetWorldCenterOfMass));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Rb_GetIncludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Rb_SetIncludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(Rb_GetExcludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(Rb_SetExcludeLayers));

    // Jobs
    PatchStrip(
      AccessTools.Method(typeof(IJobExtensions), nameof(IJobExtensions.Schedule), generics: new[] { typeof(ConvexHullJob) })
        ?? typeof(IJobExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)
          .First(m => m.Name == nameof(IJobExtensions.Schedule) && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
          .MakeGenericMethod(typeof(ConvexHullJob)),
      nameof(IJob_Schedule));
    PatchStrip(AccessTools.PropertyGetter(typeof(JobHandle), nameof(JobHandle.IsCompleted)), nameof(JobHandle_GetIsCompleted));
    PatchStrip(AccessTools.Method(typeof(JobHandle), nameof(JobHandle.Complete), Type.EmptyTypes), nameof(JobHandle_Complete));
    PatchStrip(
      AccessTools.Method(
        typeof(NativeArray<PrefabColliderPointData>),
        "CopySafe",
        new[] { typeof(PrefabColliderPointData[]), typeof(int), typeof(NativeArray<PrefabColliderPointData>), typeof(int), typeof(int) }),
      nameof(NoOp));

    // Bounds
    PatchStrip(AccessTools.Method(typeof(Bounds), nameof(Bounds.ClosestPoint), new[] { typeof(Vector3) }), nameof(Bounds_ClosestPoint));
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    _harmony?.UnpatchAll(HarmonyId);
    _harmony = null;

    if (_origNameToLayer != null) LayerHelpers.NameToLayerProvider = _origNameToLayer;
    if (_origLayerToName != null) LayerHelpers.LayerToNameProvider = _origLayerToName;
    if (_origGetMask != null) LayerHelpers.GetMaskProvider = _origGetMask;
    LayerHelpers.InitializeLayerMasks();
  }

  [SetUp]
  public void SetUp()
  {
    Meshes.Clear();
    Materials.Clear();
    PhysicsMaterials.Clear();
    Colliders.Clear();
    Renderers.Clear();
    MeshFilters.Clear();
    Rigidbodies.Clear();
    Logs.Clear();
    JobIsCompletedQueue.Clear();
    _defaultJobIsCompleted = true;
    _jobScheduleCalls = 0;
    _jobCompleteCalls = 0;
    _gizmoDrawWireCubeCalls = 0;
    _lastGizmoColor = default;

    _savedStatics = new PreviewModesBackup
    {
      CanRenderBubble = ConvexHullAPI.CanRenderBubble,
      HasInitialized = ConvexHullAPI.HasInitialized,
      DebugMaterial = ConvexHullAPI.DebugMaterial,
      BubbleMaterial = ConvexHullAPI.BubbleMaterial,
      DebugMaterialColor = ConvexHullAPI.DebugMaterialColor,
      BubbleMaterialColor = ConvexHullAPI.BubbleMaterialColor,
      LoggerAPI = ConvexHullAPI.LoggerAPI,
      UseWorld = ConvexHullAPI.UseWorld,
      MeshNamePrefix = ConvexHullAPI.MeshNamePrefix,
      ShouldOptimizeGeneratedMeshes = ConvexHullAPI.ShouldOptimizeGeneratedMeshes,
      MeshNameTriggerPrefix = ConvexHullAPI.MeshNameTriggerPrefix,
    };

    ConvexHullAPI.Instances.Clear();
    ConvexHullAPI.tempMeshPoints.Clear();
    ConvexHullAPI.DebugMaterial = null;
    ConvexHullAPI.BubbleMaterial = null;
    ConvexHullAPI.UseWorld = true;
    ConvexHullAPI.MeshNamePrefix = "ConvexHull";
    ConvexHullAPI.MeshNameTriggerPrefix = "ConvexHull_Preview";
    ConvexHullAPI.LoggerAPI = msg => Logs.Add(msg);

    _harness = new UnityTestHarness();
    _root = new GameObject("HullRoot");
    _api = _root.AddComponent<ConvexHullAPI>();
    _api.parentTransform = _root.transform;
    _api.PreviewParent = _root.transform;
  }

  [TearDown]
  public void TearDown()
  {
    ConvexHullAPI.Instances.Clear();
    ConvexHullAPI.tempMeshPoints.Clear();
    ConvexHullAPI.CanRenderBubble = _savedStatics.CanRenderBubble;
    ConvexHullAPI.HasInitialized = _savedStatics.HasInitialized;
    ConvexHullAPI.DebugMaterial = _savedStatics.DebugMaterial;
    ConvexHullAPI.BubbleMaterial = _savedStatics.BubbleMaterial;
    ConvexHullAPI.DebugMaterialColor = _savedStatics.DebugMaterialColor;
    ConvexHullAPI.BubbleMaterialColor = _savedStatics.BubbleMaterialColor;
    ConvexHullAPI.LoggerAPI = _savedStatics.LoggerAPI;
    ConvexHullAPI.UseWorld = _savedStatics.UseWorld;
    ConvexHullAPI.MeshNamePrefix = _savedStatics.MeshNamePrefix;
    ConvexHullAPI.ShouldOptimizeGeneratedMeshes = _savedStatics.ShouldOptimizeGeneratedMeshes;
    ConvexHullAPI.MeshNameTriggerPrefix = _savedStatics.MeshNameTriggerPrefix;

    _harness.Dispose();
  }

  // ==================== Harmony helpers ====================

  private static void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony!.Patch(
      target,
      prefix: new HarmonyMethod(typeof(ConvexHullApiAndJobHandlerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(ConvexHullApiAndJobHandlerTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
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

  private static bool NoOp() => false;

  private static T GetOrCreate<T>(Dictionary<object, T> dict, object key) where T : new()
  {
    if (!dict.TryGetValue(key, out var val))
    {
      val = new T();
      dict[key] = val;
    }
    return val;
  }

  private static Material CreateFakeMaterial(Color color)
  {
    var mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    Materials[mat] = new MaterialState { Color = color };
    return mat;
  }

  private static Mesh CreateUnitCubeMesh(bool isReadable = true)
  {
    var mesh = new Mesh
    {
      vertices = new[]
      {
        new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0),
        new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(0, 1, 1), new Vector3(1, 1, 1),
      },
      triangles = new[] { 0, 1, 2, 1, 3, 2 },
      normals = Enumerable.Repeat(Vector3.up, 8).ToArray(),
      uv = Enumerable.Repeat(Vector2.zero, 8).ToArray(),
      indexFormat = IndexFormat.UInt16
    };
    GetOrCreate(Meshes, mesh).IsReadable = isReadable;
    return mesh;
  }

  private static Vector3[] CreateCubePoints(Vector3 offset, float size = 1f)
  {
    return new[]
    {
      offset + new Vector3(0, 0, 0),
      offset + new Vector3(size, 0, 0),
      offset + new Vector3(0, size, 0),
      offset + new Vector3(size, size, 0),
      offset + new Vector3(0, 0, size),
      offset + new Vector3(size, 0, size),
      offset + new Vector3(0, size, size),
      offset + new Vector3(size, size, size),
    };
  }

  // ==================== Harmony prefix implementations ====================

  private static bool Shader_PropertyToID(string name, ref int __result)
  {
    if (!ShaderPropIds.TryGetValue(name, out __result))
    {
      __result = _nextShaderPropId++;
      ShaderPropIds[name] = __result;
    }
    return false;
  }

  private static bool Debug_Log(object message)
  {
    Logs.Add(message?.ToString() ?? string.Empty);
    return false;
  }

  private static bool Gizmos_SetColor(Color value)
  {
    _lastGizmoColor = value;
    return false;
  }

  private static bool Gizmos_DrawWireCube(Vector3 center, Vector3 size)
  {
    _gizmoDrawWireCubeCalls++;
    return false;
  }

  private static bool GO_CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject(type.ToString());
    go.AddComponent<MeshFilter>();
    go.AddComponent<MeshRenderer>();
    go.AddComponent<BoxCollider>();
    __result = go;
    return false;
  }

  private static bool Obj_CloneWithParent(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object __result)
  {
    if (data is GameObject src)
    {
      var clone = new GameObject($"{src.name}(Clone)");
      clone.layer = src.layer;
      if (parent != null) clone.transform.SetParent(parent, worldPositionStays);
      clone.transform.localPosition = src.transform.localPosition;
      clone.transform.localRotation = src.transform.localRotation;
      clone.transform.localScale = src.transform.localScale;

      var srcCol = src.GetComponent<MeshCollider>();
      if (srcCol != null)
      {
        var dstCol = clone.AddComponent<MeshCollider>();
        var ss = GetOrCreate(Colliders, srcCol);
        Colliders[dstCol] = new ColliderState
        {
          Enabled = ss.Enabled,
          IsTrigger = ss.IsTrigger,
          Bounds = ss.Bounds,
          HasExplicitBounds = ss.HasExplicitBounds,
          IncludeLayers = ss.IncludeLayers,
          ExcludeLayers = ss.ExcludeLayers,
          SharedMesh = ss.SharedMesh,
          Convex = ss.Convex,
          Material = ss.Material,
          CookingOptions = ss.CookingOptions,
        };
      }

      var srcRenderer = src.GetComponent<MeshRenderer>();
      if (srcRenderer != null)
      {
        var dstRenderer = clone.AddComponent<MeshRenderer>();
        var sr = GetOrCreate(Renderers, srcRenderer);
        Renderers[dstRenderer] = new RendererState
        {
          Material = sr.Material,
          SharedMaterial = sr.SharedMaterial,
          ShadowCastingMode = sr.ShadowCastingMode,
          ReceiveShadows = sr.ReceiveShadows,
          LightProbeUsage = sr.LightProbeUsage,
          ReflectionProbeUsage = sr.ReflectionProbeUsage,
        };
      }

      __result = clone;
      return false;
    }

    __result = data;
    return false;
  }

  private static bool Tr_GetLossyScale(Transform __instance, ref Vector3 __result)
  {
    var scale = Vector3.one;
    var cur = __instance;
    while (cur != null)
    {
      scale.Scale(cur.localScale);
      cur = cur.parent;
    }
    __result = scale;
    return false;
  }

  // Mesh
  private static bool Mesh_InternalCreate(Mesh mono)
  {
    Meshes[mono] = new MeshState();
    return false;
  }

  private static bool Mesh_GetIsReadable(Mesh __instance, ref bool __result)
  {
    __result = GetOrCreate(Meshes, __instance).IsReadable;
    return false;
  }

  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
  {
    var s = GetOrCreate(Meshes, __instance);
    if (s.ThrowOnRead) throw new InvalidOperationException("Simulated mesh read failure");
    __result = s.Vertices;
    return false;
  }

  private static bool Mesh_SetVerticesProp(Mesh __instance, Vector3[] value)
  {
    GetOrCreate(Meshes, __instance).Vertices = value ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    __result = GetOrCreate(Meshes, __instance).Triangles;
    return false;
  }

  private static bool Mesh_SetTrianglesProp(Mesh __instance, int[] value)
  {
    GetOrCreate(Meshes, __instance).Triangles = value ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
  {
    __result = GetOrCreate(Meshes, __instance).Normals;
    return false;
  }

  private static bool Mesh_SetNormalsProp(Mesh __instance, Vector3[] value)
  {
    GetOrCreate(Meshes, __instance).Normals = value ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetUv(Mesh __instance, ref Vector2[] __result)
  {
    __result = GetOrCreate(Meshes, __instance).Uv;
    return false;
  }

  private static bool Mesh_SetUvProp(Mesh __instance, Vector2[] value)
  {
    GetOrCreate(Meshes, __instance).Uv = value ?? Array.Empty<Vector2>();
    return false;
  }

  private static bool Mesh_GetIndexFormat(Mesh __instance, ref IndexFormat __result)
  {
    __result = GetOrCreate(Meshes, __instance).IndexFormat;
    return false;
  }

  private static bool Mesh_SetIndexFormat(Mesh __instance, IndexFormat value)
  {
    GetOrCreate(Meshes, __instance).IndexFormat = value;
    return false;
  }

  private static bool Mesh_Clear(Mesh __instance, bool keepVertexLayout)
  {
    var s = GetOrCreate(Meshes, __instance);
    s.Vertices = Array.Empty<Vector3>();
    s.Triangles = Array.Empty<int>();
    s.Normals = Array.Empty<Vector3>();
    s.ClearCalls++;
    return false;
  }

  private static bool Mesh_SetVerticesArray(Mesh __instance, Vector3[] inVertices)
  {
    GetOrCreate(Meshes, __instance).Vertices = inVertices ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_SetNormalsArray(Mesh __instance, Vector3[] inNormals)
  {
    GetOrCreate(Meshes, __instance).Normals = inNormals ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_SetTrianglesArray(Mesh __instance, int[] triangles, int submesh, bool calculateBounds)
  {
    var s = GetOrCreate(Meshes, __instance);
    s.Triangles = triangles ?? Array.Empty<int>();
    if (calculateBounds) s.RecalculateBoundsCalls++;
    return false;
  }

  private static bool Mesh_RecalculateNormals(Mesh __instance)
  {
    GetOrCreate(Meshes, __instance).RecalculateNormalsCalls++;
    return false;
  }

  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    GetOrCreate(Meshes, __instance).RecalculateBoundsCalls++;
    return false;
  }

  private static bool Mesh_MarkDynamic(Mesh __instance)
  {
    GetOrCreate(Meshes, __instance).MarkedDynamic = true;
    return false;
  }

  // Material
  private static bool Material_GetColor(Material __instance, ref Color __result)
  {
    __result = GetOrCreate(Materials, __instance).Color;
    return false;
  }

  private static bool Material_SetColor(Material __instance, Color value)
  {
    GetOrCreate(Materials, __instance).Color = value;
    return false;
  }

  private static bool Material_SetFloatId(Material __instance, int nameID, float value)
  {
    GetOrCreate(Materials, __instance).Floats[nameID] = value;
    return false;
  }

  // PhysicsMaterial
  private static bool PhysMat_Create(PhysicsMaterial mat, string name)
  {
    PhysicsMaterials[mat] = new PhysicsMaterialState { Name = name };
    return false;
  }

  private static bool PhysMat_GetDynamicFriction(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetOrCreate(PhysicsMaterials, __instance).DynamicFriction;
    return false;
  }

  private static bool PhysMat_SetDynamicFriction(PhysicsMaterial __instance, float value)
  {
    GetOrCreate(PhysicsMaterials, __instance).DynamicFriction = value;
    return false;
  }

  private static bool PhysMat_GetStaticFriction(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetOrCreate(PhysicsMaterials, __instance).StaticFriction;
    return false;
  }

  private static bool PhysMat_SetStaticFriction(PhysicsMaterial __instance, float value)
  {
    GetOrCreate(PhysicsMaterials, __instance).StaticFriction = value;
    return false;
  }

  private static bool PhysMat_GetBounciness(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetOrCreate(PhysicsMaterials, __instance).Bounciness;
    return false;
  }

  private static bool PhysMat_SetBounciness(PhysicsMaterial __instance, float value)
  {
    GetOrCreate(PhysicsMaterials, __instance).Bounciness = value;
    return false;
  }

  private static bool PhysMat_GetFrictionCombine(PhysicsMaterial __instance, ref PhysicsMaterialCombine __result)
  {
    __result = GetOrCreate(PhysicsMaterials, __instance).FrictionCombine;
    return false;
  }

  private static bool PhysMat_SetFrictionCombine(PhysicsMaterial __instance, PhysicsMaterialCombine value)
  {
    GetOrCreate(PhysicsMaterials, __instance).FrictionCombine = value;
    return false;
  }

  // Collider
  private static bool Col_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = GetOrCreate(Colliders, __instance).Enabled;
    return false;
  }

  private static bool Col_SetEnabled(Collider __instance, bool value)
  {
    GetOrCreate(Colliders, __instance).Enabled = value;
    return false;
  }

  private static bool Col_GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = GetOrCreate(Colliders, __instance).IsTrigger;
    return false;
  }

  private static bool Col_SetIsTrigger(Collider __instance, bool value)
  {
    GetOrCreate(Colliders, __instance).IsTrigger = value;
    return false;
  }

  private static bool Col_GetBounds(Collider __instance, ref Bounds __result)
  {
    var s = GetOrCreate(Colliders, __instance);
    if (s.HasExplicitBounds)
    {
      __result = s.Bounds;
      return false;
    }

    var center = __instance.transform != null ? __instance.transform.position + s.Center : s.Center;
    __result = new Bounds(center, s.Size);
    return false;
  }

  private static bool Col_GetIncludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = GetOrCreate(Colliders, __instance).IncludeLayers;
    return false;
  }

  private static bool Col_SetIncludeLayers(Collider __instance, LayerMask value)
  {
    GetOrCreate(Colliders, __instance).IncludeLayers = value;
    return false;
  }

  private static bool Col_GetExcludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = GetOrCreate(Colliders, __instance).ExcludeLayers;
    return false;
  }

  private static bool Col_SetExcludeLayers(Collider __instance, LayerMask value)
  {
    GetOrCreate(Colliders, __instance).ExcludeLayers = value;
    return false;
  }

  // BoxCollider
  private static bool Box_GetCenter(BoxCollider __instance, ref Vector3 __result)
  {
    __result = GetOrCreate(Colliders, __instance).Center;
    return false;
  }

  private static bool Box_SetCenter(BoxCollider __instance, Vector3 value)
  {
    GetOrCreate(Colliders, __instance).Center = value;
    return false;
  }

  private static bool Box_GetSize(BoxCollider __instance, ref Vector3 __result)
  {
    __result = GetOrCreate(Colliders, __instance).Size;
    return false;
  }

  private static bool Box_SetSize(BoxCollider __instance, Vector3 value)
  {
    GetOrCreate(Colliders, __instance).Size = value;
    return false;
  }

  // SphereCollider
  private static bool Sphere_GetCenter(SphereCollider __instance, ref Vector3 __result)
  {
    __result = GetOrCreate(Colliders, __instance).Center;
    return false;
  }

  private static bool Sphere_SetCenter(SphereCollider __instance, Vector3 value)
  {
    GetOrCreate(Colliders, __instance).Center = value;
    return false;
  }

  private static bool Sphere_GetRadius(SphereCollider __instance, ref float __result)
  {
    __result = GetOrCreate(Colliders, __instance).Radius;
    return false;
  }

  private static bool Sphere_SetRadius(SphereCollider __instance, float value)
  {
    GetOrCreate(Colliders, __instance).Radius = value;
    return false;
  }

  // CapsuleCollider
  private static bool Capsule_GetCenter(CapsuleCollider __instance, ref Vector3 __result)
  {
    __result = GetOrCreate(Colliders, __instance).Center;
    return false;
  }

  private static bool Capsule_SetCenter(CapsuleCollider __instance, Vector3 value)
  {
    GetOrCreate(Colliders, __instance).Center = value;
    return false;
  }

  private static bool Capsule_GetRadius(CapsuleCollider __instance, ref float __result)
  {
    __result = GetOrCreate(Colliders, __instance).Radius;
    return false;
  }

  private static bool Capsule_SetRadius(CapsuleCollider __instance, float value)
  {
    GetOrCreate(Colliders, __instance).Radius = value;
    return false;
  }

  private static bool Capsule_GetHeight(CapsuleCollider __instance, ref float __result)
  {
    __result = GetOrCreate(Colliders, __instance).Height;
    return false;
  }

  private static bool Capsule_SetHeight(CapsuleCollider __instance, float value)
  {
    GetOrCreate(Colliders, __instance).Height = value;
    return false;
  }

  private static bool Capsule_GetDirection(CapsuleCollider __instance, ref int __result)
  {
    __result = GetOrCreate(Colliders, __instance).Direction;
    return false;
  }

  private static bool Capsule_SetDirection(CapsuleCollider __instance, int value)
  {
    GetOrCreate(Colliders, __instance).Direction = value;
    return false;
  }

  // MeshCollider
  private static bool MeshCol_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = GetOrCreate(Colliders, __instance).SharedMesh;
    return false;
  }

  private static bool MeshCol_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    GetOrCreate(Colliders, __instance).SharedMesh = value;
    return false;
  }

  private static bool MeshCol_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = GetOrCreate(Colliders, __instance).Convex;
    return false;
  }

  private static bool MeshCol_SetConvex(MeshCollider __instance, bool value)
  {
    GetOrCreate(Colliders, __instance).Convex = value;
    return false;
  }

  private static bool MeshCol_GetMaterial(Collider __instance, ref PhysicsMaterial? __result)
  {
    __result = GetOrCreate(Colliders, __instance).Material;
    return false;
  }

  private static bool MeshCol_SetMaterial(Collider __instance, PhysicsMaterial? value)
  {
    GetOrCreate(Colliders, __instance).Material = value;
    return false;
  }

  private static bool MeshCol_GetCookingOptions(MeshCollider __instance, ref MeshColliderCookingOptions __result)
  {
    __result = GetOrCreate(Colliders, __instance).CookingOptions;
    return false;
  }

  private static bool MeshCol_SetCookingOptions(MeshCollider __instance, MeshColliderCookingOptions value)
  {
    var s = GetOrCreate(Colliders, __instance);
    if (s.ThrowOnCookingOptions) throw new NotSupportedException("Cooking options unsupported");
    s.CookingOptions = value;
    return false;
  }

  // Renderer
  private static bool Renderer_GetMaterial(Renderer __instance, ref Material? __result)
  {
    __result = GetOrCreate(Renderers, __instance).Material;
    return false;
  }

  private static bool Renderer_SetMaterial(Renderer __instance, Material? value)
  {
    GetOrCreate(Renderers, __instance).Material = value;
    return false;
  }

  private static bool Renderer_GetSharedMaterial(Renderer __instance, ref Material? __result)
  {
    __result = GetOrCreate(Renderers, __instance).SharedMaterial;
    return false;
  }

  private static bool Renderer_SetSharedMaterial(Renderer __instance, Material? value)
  {
    GetOrCreate(Renderers, __instance).SharedMaterial = value;
    return false;
  }

  private static bool Renderer_GetShadowCastingMode(Renderer __instance, ref ShadowCastingMode __result)
  {
    __result = GetOrCreate(Renderers, __instance).ShadowCastingMode;
    return false;
  }

  private static bool Renderer_SetShadowCastingMode(Renderer __instance, ShadowCastingMode value)
  {
    GetOrCreate(Renderers, __instance).ShadowCastingMode = value;
    return false;
  }

  private static bool Renderer_GetReceiveShadows(Renderer __instance, ref bool __result)
  {
    __result = GetOrCreate(Renderers, __instance).ReceiveShadows;
    return false;
  }

  private static bool Renderer_SetReceiveShadows(Renderer __instance, bool value)
  {
    GetOrCreate(Renderers, __instance).ReceiveShadows = value;
    return false;
  }

  private static bool Renderer_GetLightProbeUsage(Renderer __instance, ref LightProbeUsage __result)
  {
    __result = GetOrCreate(Renderers, __instance).LightProbeUsage;
    return false;
  }

  private static bool Renderer_SetLightProbeUsage(Renderer __instance, LightProbeUsage value)
  {
    GetOrCreate(Renderers, __instance).LightProbeUsage = value;
    return false;
  }

  private static bool Renderer_GetReflectionProbeUsage(Renderer __instance, ref ReflectionProbeUsage __result)
  {
    __result = GetOrCreate(Renderers, __instance).ReflectionProbeUsage;
    return false;
  }

  private static bool Renderer_SetReflectionProbeUsage(Renderer __instance, ReflectionProbeUsage value)
  {
    GetOrCreate(Renderers, __instance).ReflectionProbeUsage = value;
    return false;
  }

  // MeshFilter
  private static bool MeshFilter_GetMesh(MeshFilter __instance, ref Mesh? __result)
  {
    __result = GetOrCreate(MeshFilters, __instance).Mesh;
    return false;
  }

  private static bool MeshFilter_SetMesh(MeshFilter __instance, Mesh? value)
  {
    GetOrCreate(MeshFilters, __instance).Mesh = value;
    return false;
  }

  // Rigidbody
  private static bool Rb_GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = GetOrCreate(Rigidbodies, __instance).WorldCenterOfMass;
    return false;
  }

  private static bool Rb_GetIncludeLayers(Rigidbody __instance, ref LayerMask __result)
  {
    __result = GetOrCreate(Rigidbodies, __instance).IncludeLayers;
    return false;
  }

  private static bool Rb_SetIncludeLayers(Rigidbody __instance, LayerMask value)
  {
    GetOrCreate(Rigidbodies, __instance).IncludeLayers = value;
    return false;
  }

  private static bool Rb_GetExcludeLayers(Rigidbody __instance, ref LayerMask __result)
  {
    __result = GetOrCreate(Rigidbodies, __instance).ExcludeLayers;
    return false;
  }

  private static bool Rb_SetExcludeLayers(Rigidbody __instance, LayerMask value)
  {
    GetOrCreate(Rigidbodies, __instance).ExcludeLayers = value;
    return false;
  }

  // Jobs
  private static bool IJob_Schedule(ref JobHandle __result)
  {
    _jobScheduleCalls++;
    __result = default;
    return false;
  }

  private static bool JobHandle_GetIsCompleted(ref bool __result)
  {
    __result = JobIsCompletedQueue.Count > 0 ? JobIsCompletedQueue.Dequeue() : _defaultJobIsCompleted;
    return false;
  }

  private static bool JobHandle_Complete()
  {
    _jobCompleteCalls++;
    return false;
  }

  private static bool Bounds_ClosestPoint(Bounds __instance, Vector3 point, ref Vector3 __result)
  {
    var min = __instance.min;
    var max = __instance.max;
    __result = new Vector3(
      Mathf.Clamp(point.x, min.x, max.x),
      Mathf.Clamp(point.y, min.y, max.y),
      Mathf.Clamp(point.z, min.z, max.z));
    return false;
  }

  // ==================== Lifecycle & Initialization Tests ====================

  [Test]
  public void Awake_SetsFallbackMaterials_PreviewParent_AndRigidbody()
  {
    var fallback = CreateFakeMaterial(Color.cyan);
    var rb = _root.AddComponent<Rigidbody>();
    _api.m_fallbackMaterial = fallback;

    _api.Awake();

    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(fallback));
    Assert.That(ConvexHullAPI.DebugMaterial, Is.SameAs(fallback));
    Assert.That(_api.PreviewParent, Is.SameAs(_root.transform));
    Assert.That(_api.m_rigidbody, Is.SameAs(rb));

    // Subsequent Awake should not overwrite already-set BubbleMaterial/DebugMaterial
    var other = CreateFakeMaterial(Color.red);
    _api.m_fallbackMaterial = other;
    _api.Awake();
    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(fallback));
    Assert.That(ConvexHullAPI.DebugMaterial, Is.SameAs(fallback));
  }

  [Test]
  public void Start_ResolvesColliderParentAndParentTransform_WhenUnset()
  {
    var vehicleMovement = new GameObject("vehicle_movement");
    vehicleMovement.transform.SetParent(_root.transform);
    var collidersGo = new GameObject("colliders");
    collidersGo.transform.SetParent(vehicleMovement.transform);

    _api.m_colliderParentTransform = null!;
    _api.parentTransform = null!;

    _api.Start();

    Assert.That(_api.m_colliderParentTransform, Is.SameAs(collidersGo.transform));
    Assert.That(_api.parentTransform, Is.SameAs(_root.transform));

    // Existing references preserved
    var customParent = new GameObject("custom").transform;
    _api.m_colliderParentTransform = customParent;
    _api.parentTransform = customParent;
    _api.Start();
    Assert.That(_api.m_colliderParentTransform, Is.SameAs(customParent));
    Assert.That(_api.parentTransform, Is.SameAs(customParent));
  }

  [Test]
  public void OnEnable_And_OnDisable_ManageInstances_AndDestroyMeshes()
  {
    var onEnable = AccessTools.Method(typeof(ConvexHullAPI), "OnEnable");
    var onDisable = AccessTools.Method(typeof(ConvexHullAPI), "OnDisable");

    // OnDisable before OnEnable is a no-op
    onDisable.Invoke(_api, null);
    Assert.That(ConvexHullAPI.Instances, Is.Empty);

    onEnable.Invoke(_api, null);
    Assert.That(ConvexHullAPI.Instances, Has.Count.EqualTo(1));

    // Duplicate OnEnable is ignored
    onEnable.Invoke(_api, null);
    Assert.That(ConvexHullAPI.Instances, Has.Count.EqualTo(1));

    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2, 1, 3, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);
    Assert.That(_api.convexHullMeshes, Has.Count.EqualTo(1));

    onDisable.Invoke(_api, null);
    Assert.That(ConvexHullAPI.Instances, Is.Empty);
    Assert.That(_api.convexHullMeshes, Is.Empty);
    Assert.That(_api.convexHullMeshColliders, Is.Empty);
  }

  [Test]
  public void OnDrawGizmos_DrawsBoundsAndCenterOfMass_WhenPresent()
  {
    _api.m_colliderParentTransform = null!;
    _api.m_rigidbody = null!;

    // Nothing present -> 0 draws
    _api.OnDrawGizmos();
    Assert.That(_gizmoDrawWireCubeCalls, Is.EqualTo(0));

    // Only colliderParentTransform -> 1 draw (green)
    _api.m_colliderParentTransform = _root.transform;
    _api.OnDrawGizmos();
    Assert.That(_gizmoDrawWireCubeCalls, Is.EqualTo(1));
    Assert.That(_lastGizmoColor, Is.EqualTo(Color.green));

    // Add rigidbody -> resolves rb and draws white cube as well (2 more draws)
    _root.AddComponent<Rigidbody>();
    _api.OnDrawGizmos();
    Assert.That(_gizmoDrawWireCubeCalls, Is.EqualTo(3));
    Assert.That(_lastGizmoColor, Is.EqualTo(Color.white));
  }

  [Test]
  public void InitializeConvexMeshGeneratorApi_And_UpdatePropertiesForConvexHulls()
  {
    var dbgMat = CreateFakeMaterial(Color.red);
    var bubMat = CreateFakeMaterial(Color.blue);
    var logged = new List<string>();

    _api.InitializeConvexMeshGeneratorApi(
      ConvexHullAPI.PreviewModes.Debug,
      dbgMat,
      bubMat,
      Color.yellow,
      Color.green,
      "TestHull",
      msg => logged.Add(msg));

    Assert.That(ConvexHullAPI.MeshNamePrefix, Is.EqualTo("TestHull"));
    Assert.That(_api.PreviewMode, Is.EqualTo(ConvexHullAPI.PreviewModes.Debug));
    Assert.That(ConvexHullAPI.DebugMaterial, Is.SameAs(dbgMat));
    Assert.That(ConvexHullAPI.BubbleMaterial, Is.SameAs(bubMat));
    Assert.That(ConvexHullAPI.DebugMaterialColor, Is.EqualTo(Color.yellow));
    Assert.That(ConvexHullAPI.BubbleMaterialColor, Is.EqualTo(Color.green));
    ConvexHullAPI.LoggerAPI("hello");
    Assert.That(logged, Is.EqualTo(new[] { "hello" }));

    ConvexHullAPI.Instances.Add(_api);
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2, 1, 3, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);

    var offset = new Vector3(1, 2, 3);
    _api.UpdatePropertiesForConvexHulls(offset, ConvexHullAPI.PreviewModes.Debug, Color.magenta, Color.cyan);

    Assert.That(_api.transformPreviewOffset, Is.EqualTo(offset));
    Assert.That(ConvexHullAPI.DebugMaterialColor, Is.EqualTo(Color.magenta));
    Assert.That(ConvexHullAPI.BubbleMaterialColor, Is.EqualTo(Color.cyan));
    Assert.That(_api.convexHullPreviewMeshes, Has.Count.EqualTo(1));
  }

  // ==================== Collider Vertex Extraction Tests ====================

  [Test]
  public void GetCapsuleColliderVertices_SupportsAllDirections_AndRejectsInvalidDirection()
  {
    var go = new GameObject("cap");
    var cap = go.AddComponent<CapsuleCollider>();
    cap.center = new Vector3(0, 1, 0);
    cap.radius = 0.5f;
    cap.height = 3f;

    foreach (var dir in new[] { 0, 1, 2 })
    {
      cap.direction = dir;
      var pts = ConvexHullAPI.GetCapsuleColliderVertices(cap);
      Assert.That(pts.Count, Is.GreaterThan(100));
    }

    cap.direction = 99;
    Assert.Throws<ArgumentException>(() => ConvexHullAPI.GetCapsuleColliderVertices(cap));
  }

  [Test]
  public void GetMeshColliderVertices_HandlesNull_Readable_Unreadable_AndException()
  {
    Assert.That(ConvexHullAPI.GetMeshColliderVertices(null!), Is.Empty);

    var go = new GameObject("mesh_hull");
    var mc = go.AddComponent<MeshCollider>();
    mc.sharedMesh = null;
    Assert.That(ConvexHullAPI.GetMeshColliderVertices(mc), Is.Empty);

    var readable = CreateUnitCubeMesh(isReadable: true);
    mc.sharedMesh = readable;
    var pts = ConvexHullAPI.GetMeshColliderVertices(mc);
    Assert.That(pts, Has.Count.EqualTo(8));

    var unreadable = CreateUnitCubeMesh(isReadable: false);
    mc.sharedMesh = unreadable;
    var ptsUnreadable = ConvexHullAPI.GetMeshColliderVertices(mc);
    Assert.That(ptsUnreadable, Has.Count.EqualTo(8));

    GetOrCreate(Meshes, unreadable).ThrowOnRead = true;
    var ptsFailed = ConvexHullAPI.GetMeshColliderVertices(mc);
    Assert.That(ptsFailed, Is.Empty);
  }

  [Test]
  public void GetColliderPointsLocal_CoversAllColliderTypes_Disabled_AndUnsupported()
  {
    var go = new GameObject("local_cols");
    go.transform.localScale = new Vector3(2, 2, 2);

    var box = go.AddComponent<BoxCollider>();
    box.size = new Vector3(1, 2, 3);
    box.enabled = false;
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(box), Is.Empty);

    box.enabled = true;
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(box), Has.Count.EqualTo(8));

    var sphere = go.AddComponent<SphereCollider>();
    sphere.radius = 1.5f;
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(sphere).Count, Is.GreaterThan(100));

    var cap = go.AddComponent<CapsuleCollider>();
    cap.direction = 1;
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(cap).Count, Is.GreaterThan(100));

    var mc = go.AddComponent<MeshCollider>();
    mc.sharedMesh = CreateUnitCubeMesh(isReadable: true);
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(mc), Has.Count.EqualTo(8));

    // MeshCollider with null sharedMesh falls into unsupported branch
    var emptyMc = new GameObject("empty_mc").AddComponent<MeshCollider>();
    emptyMc.sharedMesh = null;
    Assert.That(ConvexHullAPI.GetColliderPointsLocal(emptyMc), Is.Empty);

    var combined = ConvexHullAPI.GetColliderPointsLocal(new List<Collider> { box, mc });
    Assert.That(combined.Count, Is.GreaterThan(0));
  }

  [Test]
  public void GetColliderPointsGlobal_Relative_AndWorldSpaceConversions()
  {
    var parent = new GameObject("parent");
    parent.transform.localScale = new Vector3(2, 1, 1);

    var child = new GameObject("child");
    child.layer = LayerHelpers.PieceLayer;
    child.transform.SetParent(parent.transform);
    child.transform.localPosition = new Vector3(3, 0, 0);

    var box = child.AddComponent<BoxCollider>();
    box.size = Vector3.one;
    var sphere = child.AddComponent<SphereCollider>();
    sphere.radius = 0.5f;
    var cap = child.AddComponent<CapsuleCollider>();
    cap.direction = 1;
    var mc = child.AddComponent<MeshCollider>();
    mc.sharedMesh = CreateUnitCubeMesh(isReadable: true);

    // Disabled collider returns empty
    box.enabled = false;
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(box), Is.Empty);
    box.enabled = true;

    // Non-physical layer returns empty
    child.layer = LayerHelpers.IgnoreRaycastLayer;
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(box), Is.Empty);
    child.layer = LayerHelpers.PieceLayer;

    // Inactive object returns empty
    child.SetActive(false);
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(box), Is.Empty);
    child.SetActive(true);

    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(box), Has.Count.EqualTo(8));
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(sphere).Count, Is.GreaterThan(50));
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(cap).Count, Is.GreaterThan(100));
    Assert.That(ConvexHullAPI.GetColliderPointsGlobal(mc), Has.Count.EqualTo(8));

    var worldPts = ConvexHullAPI.GetAllColliderPointsAsWorldPoints(new List<Collider> { box, sphere, cap, mc });
    Assert.That(worldPts.Count, Is.GreaterThan(50));

    var localPts = ConvexHullAPI.GetColliderPointsLocal(box);
    var relPts = ConvexHullAPI.ConvertToRelativeSpace(box, localPts);
    Assert.That(relPts, Has.Count.EqualTo(localPts.Count));
    Assert.That(relPts[0], Is.EqualTo(localPts[0] + child.transform.localPosition));

    var convertedWorld = ConvexHullAPI.ConvertToWorldSpace(box, localPts);
    Assert.That(convertedWorld, Has.Count.EqualTo(localPts.Count));

    var listRelative = ConvexHullAPI.GetColliderPointsRelative(new List<Collider> { box });
    Assert.That(listRelative, Has.Count.EqualTo(8));
  }

  // ==================== Filtering, Hull Eligibility & PhysicMaterial Tests ====================

  [Test]
  public void IsAllowedAsHull_ChecksDefaults_AndOverride()
  {
    var floor = new GameObject("Wood_Floor");
    var wall = new GameObject("Stone_Wall");
    var hull = new GameObject("Ship_Hull");
    var stairs = new GameObject("Wood_Stairs");

    Assert.That(_api.IsAllowedAsHull(floor), Is.True);
    Assert.That(_api.IsAllowedAsHull(wall), Is.True);
    Assert.That(_api.IsAllowedAsHull(hull), Is.True);
    Assert.That(_api.IsAllowedAsHull(stairs), Is.False);

    _api.IsAllowedAsHullOverride = name => name.Contains("stairs");
    Assert.That(_api.IsAllowedAsHull(stairs), Is.True);
  }

  [Test]
  public void AddLocalPhysicMaterial_CreatesOnce_AndReusesExisting()
  {
    _api.AddLocalPhysicMaterial(0.05f, 0.1f);
    Assert.That(_api.HasPhysicMaterial, Is.True);
    var first = _api.localPhysicMaterial;
    Assert.That(first, Is.Not.Null);
    Assert.That(first.dynamicFriction, Is.EqualTo(0.05f));
    Assert.That(first.staticFriction, Is.EqualTo(0.1f));
    Assert.That(first.bounciness, Is.EqualTo(0f));
    Assert.That(first.frictionCombine, Is.EqualTo(PhysicsMaterialCombine.Multiply));

    // Calling again reuses existing localPhysicMaterial instance
    _api.AddLocalPhysicMaterial(0.2f, 0.3f);
    Assert.That(_api.localPhysicMaterial, Is.SameAs(first));

    var custom = new PhysicsMaterial("custom");
    _api.AddLocalPhysicMaterial(custom);
    Assert.That(_api.localPhysicMaterial, Is.SameAs(custom));
  }

  [Test]
  public void FilterColliders_HandlesEmpty_LayerFiltering_AndInactive()
  {
    var empty = new List<Collider>();
    Assert.That(ConvexHullAPI.FilterColliders(empty), Is.Empty);

    var validGo = new GameObject("valid") { layer = LayerHelpers.PieceLayer };
    var validCol = validGo.AddComponent<BoxCollider>();

    var wrongLayerGo = new GameObject("wrong_layer") { layer = LayerHelpers.IgnoreRaycastLayer };
    var wrongLayerCol = wrongLayerGo.AddComponent<BoxCollider>();

    var inactiveGo = new GameObject("inactive") { layer = LayerHelpers.PieceLayer };
    var inactiveCol = inactiveGo.AddComponent<BoxCollider>();
    inactiveGo.SetActive(false);

    var filtered = ConvexHullAPI.FilterColliders(new List<Collider> { validCol, wrongLayerCol, inactiveCol });
    Assert.That(filtered, Is.EqualTo(new[] { validCol }));
  }

  // ==================== Proximity Clustering & Bounds Tests ====================

  [Test]
  public void GroupCollidersByProximityForPieceData_ClustersAndMergesNearby()
  {
    var aGo = new GameObject("floor_a") { layer = LayerHelpers.PieceLayer };
    aGo.transform.position = Vector3.zero;
    var aCol = aGo.AddComponent<BoxCollider>();

    var bGo = new GameObject("floor_b") { layer = LayerHelpers.PieceLayer };
    bGo.transform.position = new Vector3(10, 0, 0);
    var bCol = bGo.AddComponent<BoxCollider>();

    var cGo = new GameObject("floor_c") { layer = LayerHelpers.PieceLayer };
    cGo.transform.position = new Vector3(1.5f, 0, 0);
    var cCol = cGo.AddComponent<BoxCollider>();

    var items = new List<StubHullSource>
    {
      new(new[] { aCol }),
      new(new[] { bCol }),
      new(new[] { cCol }),
    };

    // With threshold 2.0: a and c merge, b remains separate
    var clusters = _api.GroupCollidersByProximityForPieceData(items, 2.0f);
    Assert.That(clusters, Has.Count.EqualTo(2));
    Assert.That(clusters.Any(c => c.Count == 2), Is.True);
    Assert.That(clusters.Any(c => c.Count == 1), Is.True);

    // With threshold 15.0: all merge into 1 cluster via MergeNearbyClusters
    var merged = _api.GroupCollidersByProximityForPieceData(items, 15.0f);
    Assert.That(merged, Has.Count.EqualTo(1));
    Assert.That(merged[0], Has.Count.EqualTo(3));

    // Also test explicit MergeNearbyClusters:
    // a at x=0 -> cluster 0 = [a]
    // b at x=4 -> ClosestPoint dist 3 >= 2.5 -> cluster 1 = [b]
    // c at x=2 -> near cluster 0 -> cluster 0 = [a, c]
    // MergeNearbyClusters sees center dist(c, b) = 2 < 2.5 -> merges cluster 1 into cluster 0!
    var mAGo = new GameObject("floor_ma") { layer = LayerHelpers.PieceLayer };
    mAGo.transform.position = new Vector3(0f, 0, 0);
    var mACol = mAGo.AddComponent<BoxCollider>();
    mACol.size = Vector3.one;

    var mBGo = new GameObject("floor_mb") { layer = LayerHelpers.PieceLayer };
    mBGo.transform.position = new Vector3(4f, 0, 0);
    var mBCol = mBGo.AddComponent<BoxCollider>();
    mBCol.size = Vector3.one;

    var mCGo = new GameObject("floor_mc") { layer = LayerHelpers.PieceLayer };
    mCGo.transform.position = new Vector3(2f, 0, 0);
    var mCCol = mCGo.AddComponent<BoxCollider>();
    mCCol.size = Vector3.one;

    var bridged = _api.GroupCollidersByProximityForPieceData(
      new List<StubHullSource>
      {
        new(new[] { mACol }),
        new(new[] { mBCol }),
        new(new[] { mCCol }),
      },
      2.5f);
    Assert.That(bridged, Has.Count.EqualTo(1));
    Assert.That(bridged[0], Has.Count.EqualTo(3));
  }

  [Test]
  public void IsBoundsNearCluster_ReturnsTrueWhenWithinThreshold_AndFalseWhenFar()
  {
    var target = new PrefabColliderPointData(Vector3.zero, CreateCubePoints(Vector3.zero), Allocator.Temp);
    var near = new PrefabColliderPointData(new Vector3(1.5f, 0, 0), CreateCubePoints(new Vector3(1.5f, 0, 0)), Allocator.Temp);
    var far = new PrefabColliderPointData(new Vector3(20f, 0, 0), CreateCubePoints(new Vector3(20f, 0, 0)), Allocator.Temp);

    Assert.That(ConvexHullAPI.IsBoundsNearCluster(target, new List<PrefabColliderPointData> { near }, 2.0f), Is.True);
    Assert.That(ConvexHullAPI.IsBoundsNearCluster(target, new List<PrefabColliderPointData> { far }, 2.0f), Is.False);
  }

  [Test]
  public void GetAllChildGameObjects_RespectsMaxDepth()
  {
    var root = new GameObject("root");
    var child = new GameObject("child");
    child.transform.SetParent(root.transform);
    var grandChild = new GameObject("grandchild");
    grandChild.transform.SetParent(child.transform);

    var shallow = ConvexHullAPI.GetAllChildGameObjects(root, 0, 0);
    Assert.That(shallow, Is.EqualTo(new[] { child }));

    var deep = ConvexHullAPI.GetAllChildGameObjects(root, 0, 2);
    Assert.That(deep, Is.EqualTo(new[] { child, grandChild }));
  }

  // ==================== Mesh Generation, Preview, Trigger & Bounds Tests ====================

  [Test]
  public void GenerateMeshesFromChildColliders_CoversWorldAndLocal_AndDestroyOnGenerate()
  {
    var targetParent = new GameObject("HullParent");
    var triggerParent = new GameObject("TriggerParent");
    _api.TriggerParent = triggerParent.transform;
    _api.PreviewMode = ConvexHullAPI.PreviewModes.Bubble;
    ConvexHullAPI.BubbleMaterial = CreateFakeMaterial(Color.blue);

    var floor1 = new GameObject("floor_1") { layer = LayerHelpers.PieceLayer };
    floor1.transform.position = Vector3.zero;
    floor1.AddComponent<BoxCollider>().size = Vector3.one * 2f;

    var floor2 = new GameObject("floor_2") { layer = LayerHelpers.PieceLayer };
    floor2.transform.position = new Vector3(1f, 0, 0);
    floor2.AddComponent<BoxCollider>().size = Vector3.one * 2f;

    var ignoredName = new GameObject("stairs_1") { layer = LayerHelpers.PieceLayer };
    ignoredName.AddComponent<BoxCollider>();

    var wrongLayer = new GameObject("wall_wrong") { layer = LayerHelpers.IgnoreRaycastLayer };
    wrongLayer.AddComponent<BoxCollider>();

    var emptyAllowed = new GameObject("hull_empty") { layer = LayerHelpers.PieceLayer };

    var children = new List<GameObject> { null!, floor1, floor2, ignoredName, wrongLayer, emptyAllowed };

    // UseWorld = true, ShouldDestroyOnGenerate = false
    ConvexHullAPI.UseWorld = true;
    _api.ShouldDestroyOnGenerate = false;
    _api.GenerateMeshesFromChildColliders(targetParent, Vector3.zero, 5f, children, triggerParent.transform);

    Assert.That(_api.convexHullMeshes, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullMeshColliders, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullPreviewMeshes, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullTriggerMeshes, Has.Count.EqualTo(1));

    // UseWorld = false, ShouldDestroyOnGenerate = true, separate clusters
    floor2.transform.position = new Vector3(50f, 0, 0);
    ConvexHullAPI.UseWorld = false;
    _api.ShouldDestroyOnGenerate = true;
    _api.GenerateMeshesFromChildColliders(targetParent, Vector3.zero, 2f, new List<GameObject> { floor1, floor2 });

    Assert.That(_api.convexHullMeshes, Has.Count.EqualTo(2));
    Assert.That(_api.convexHullMeshColliders, Has.Count.EqualTo(2));

    // Verify DestroyRemainingColliders trims extras (both alive GameObject with MeshCollider and a destroyed null slot)
    var destroyedGo = _api.convexHullMeshes[1];
    UnityEngine.Object.DestroyImmediate(destroyedGo);
    _api.DestroyRemainingColliders(0);
    Assert.That(_api.convexHullMeshes, Is.Empty);
    Assert.That(_api.convexHullMeshColliders, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullMeshColliders[0] == null, Is.True);

    // Calling DestroyRemainingColliders when extras <= 0 is a no-op
    _api.DestroyRemainingColliders(5);
  }

  [Test]
  public void GenerateConvexHullMesh_GuardsFewPoints_AndDegeneratePoints_AndSwitchesParent()
  {
    var parent1 = new GameObject("P1").transform;
    var parent2 = new GameObject("P2").transform;

    // < 3 points
    _api.GenerateConvexHullMesh(new List<Vector3> { Vector3.zero, Vector3.one }, parent1, Vector3.zero, 0);
    Assert.That(_api.convexHullMeshes, Is.Empty);

    // Coplanar / degenerate points (GenerateHull returns false)
    _api.GenerateConvexHullMesh(
      new List<Vector3> { Vector3.zero, Vector3.right, Vector3.right * 2f, Vector3.right * 3f },
      parent1,
      Vector3.zero,
      0);
    Assert.That(_api.convexHullMeshes, Is.Empty);

    // Valid points on a different parent resets calculator and creates mesh
    _api.GenerateConvexHullMesh(CreateCubePoints(Vector3.zero, 2f).ToList(), parent2, Vector3.zero, 0);
    Assert.That(_api.parentTransform, Is.SameAs(parent2));
    Assert.That(_api.convexHullMeshes, Has.Count.EqualTo(1));
  }

  [Test]
  public void GenerateMeshFromConvexOutput_CoversAllDefensiveBranches()
  {
    _api.AddLocalPhysicMaterial(0.1f, 0.2f);

    // 1. Valid mesh with mismatched normals (triggers RecalculateNormals) and trailing non-multiple-of-3 triangle index
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2, 99 }, // truncated to 3 indices
      new[] { Vector3.up },  // mismatched count
      0);

    Assert.That(_api.convexHullMeshes, Has.Count.EqualTo(1));
    var col = _api.convexHullMeshColliders[0];
    var mesh0 = col.sharedMesh;
    Assert.That(mesh0, Is.Not.Null);
    Assert.That(mesh0.indexFormat, Is.EqualTo(IndexFormat.UInt16));
    Assert.That(mesh0.triangles, Has.Length.EqualTo(3));
    Assert.That(Meshes[mesh0].RecalculateNormalsCalls, Is.EqualTo(1));
    Assert.That(Meshes[mesh0].MarkedDynamic, Is.True);
    Assert.That(col.material, Is.SameAs(_api.localPhysicMaterial));

    // 2. Reuse existing meshObject with matching normals and empty triangles (< 3)
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1 }, // valid == 0 -> empty triangles
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);
    Assert.That(mesh0.triangles, Is.Empty);

    // 3. Large vertex count (> 65535 -> UInt32), null triangles, cookingOptions exception
    GetOrCreate(Colliders, col).ThrowOnCookingOptions = true;
    var largeVerts = new Vector3[65536];
    _api.GenerateMeshFromConvexOutput(largeVerts, null!, null!, 0);
    Assert.That(mesh0.indexFormat, Is.EqualTo(IndexFormat.UInt32));
    Assert.That(mesh0.triangles, Is.Empty);

    // 4. Null vertices & empty triangles
    _api.GenerateMeshFromConvexOutput(null!, Array.Empty<int>(), null!, 0);
    Assert.That(mesh0.vertices, Is.Empty);

    // 5. Existing meshObject with null sharedMesh creates a new Mesh
    col.sharedMesh = null;
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);
    Assert.That(col.sharedMesh, Is.Not.Null);
  }

  [Test]
  public void PreviewModes_AddConvexHullMeshRenderer_AndGetMaterial_CoverAllModes()
  {
    var go = new GameObject("preview_target");
    var dbgMat = CreateFakeMaterial(Color.white);
    var bubMat = CreateFakeMaterial(Color.white);
    ConvexHullAPI.DebugMaterial = dbgMat;
    ConvexHullAPI.BubbleMaterial = bubMat;
    ConvexHullAPI.DebugMaterialColor = Color.red;
    ConvexHullAPI.BubbleMaterialColor = Color.blue;

    // None
    _api.PreviewMode = ConvexHullAPI.PreviewModes.None;
    Assert.That(_api.GetMaterial(), Is.Null);
    _api.AddConvexHullMeshRenderer(go);
    Assert.That(go.GetComponent<MeshRenderer>(), Is.Null);

    // Debug (adds renderer, updates material color)
    _api.PreviewMode = ConvexHullAPI.PreviewModes.Debug;
    Assert.That(_api.GetMaterial(), Is.SameAs(dbgMat));
    dbgMat.color = Color.green; // force mismatch branch
    _api.AddConvexHullMeshRenderer(go);
    var mr = go.GetComponent<MeshRenderer>();
    Assert.That(mr, Is.Not.Null);
    Assert.That(mr.sharedMaterial.color, Is.EqualTo(Color.red));
    Assert.That(_api.convexHullPreviewMeshRendererItems, Has.Count.EqualTo(1));

    // Bubble (reuses renderer, updates material color + shader float)
    _api.PreviewMode = ConvexHullAPI.PreviewModes.Bubble;
    Assert.That(_api.GetMaterial(), Is.SameAs(bubMat));
    Assert.That(Materials[bubMat].Floats.ContainsKey(ConvexHullAPI.MaxHeightShaderId), Is.True);
    bubMat.color = Color.black; // force mismatch branch
    _api.AddConvexHullMeshRenderer(go);
    Assert.That(mr.sharedMaterial.color, Is.EqualTo(Color.blue));
    Assert.That(_api.convexHullPreviewMeshRendererItems, Has.Count.EqualTo(1));
  }

  [Test]
  public void CreatePreviewConvexHullMeshes_AndGenerateUnderwaterBoxWrapper_CoverBranches()
  {
    // Disabled HasPreviewGeneration -> early return
    _api.HasPreviewGeneration = false;
    _api.CreatePreviewConvexHullMeshes();
    Assert.That(_api.convexHullPreviewMeshes, Is.Empty);

    // PreviewMode == None -> clears and returns
    _api.HasPreviewGeneration = true;
    _api.PreviewMode = ConvexHullAPI.PreviewModes.None;
    _api.CreatePreviewConvexHullMeshes();
    Assert.That(_api.convexHullPreviewMeshes, Is.Empty);

    // Generate a hull mesh
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2, 1, 3, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);

    // Put a null collider entry in convexHullMeshColliders to cover removal branch in GenerateUnderwaterBoxWrapper
    _api.convexHullMeshColliders.Add(null!);
    ConvexHullAPI.BubbleMaterial = CreateFakeMaterial(Color.cyan);
    _api.PreviewMode = ConvexHullAPI.PreviewModes.Bubble;
    _api.CreatePreviewConvexHullMeshes();
    Assert.That(_api.convexHullMeshColliders, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullPreviewMeshes, Has.Count.EqualTo(1));

    // Debug mode with Rigidbody on parent of PreviewParent
    var rbRoot = new GameObject("RbRoot");
    rbRoot.AddComponent<Rigidbody>();
    var previewChild = new GameObject("PreviewChild");
    previewChild.transform.SetParent(rbRoot.transform);
    _api.PreviewParent = previewChild.transform;
    _api.PreviewMode = ConvexHullAPI.PreviewModes.Debug;
    ConvexHullAPI.DebugMaterial = CreateFakeMaterial(Color.yellow);
    _api.transformPreviewOffset = new Vector3(0, 1, 0);

    _api.CreatePreviewConvexHullMeshes();
    Assert.That(_api.convexHullPreviewMeshes, Has.Count.EqualTo(1));
    Assert.That(_api.convexHullPreviewMeshes[0].name, Is.EqualTo($"{ConvexHullAPI.MeshNamePreviewPrefix}_0"));
  }

  [Test]
  public void CreateTriggerConvexHullMeshes_CoversNullParent_ParentRigidbody_AndExistingRenderer()
  {
    var rbParent = new GameObject("RbParent");
    var rb = rbParent.AddComponent<Rigidbody>();
    var previewChild = new GameObject("PreviewChild");
    previewChild.transform.SetParent(rbParent.transform);
    _api.PreviewParent = previewChild.transform;

    // Null triggerParent logs error and returns
    _api.CreateTriggerConvexHullMeshes(null!);
    Assert.That(Logs.Any(l => l.Contains("triggerParent is null")), Is.True);
    Assert.That(rb.includeLayers, Is.EqualTo(LayerHelpers.PhysicalLayerMask));
    Assert.That(rb.excludeLayers, Is.EqualTo(LayerHelpers.RamColliderExcludeLayers));

    // Valid hull mesh with a MeshRenderer attached so trigger creation destroys it
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(Vector3.zero),
      new[] { 0, 1, 2, 1, 3, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);
    _api.convexHullMeshes[0].AddComponent<MeshRenderer>();

    var triggerParent = new GameObject("TriggerParent").transform;
    _api.CreateTriggerConvexHullMeshes(triggerParent);
    Assert.That(_api.convexHullTriggerMeshes, Has.Count.EqualTo(1));
    var trig = _api.convexHullTriggerMeshes[0];
    Assert.That(trig.name, Is.EqualTo($"{ConvexHullAPI.MeshNameTriggerPrefix}_damage_trigger_0"));
    Assert.That(trig.GetComponent<MeshRenderer>(), Is.Null);
    var trigCol = trig.GetComponent<MeshCollider>();
    Assert.That(trigCol.isTrigger, Is.True);
    Assert.That(trigCol.includeLayers, Is.EqualTo(LayerHelpers.PhysicalLayerMask));
    Assert.That(trigCol.excludeLayers, Is.EqualTo(LayerHelpers.RamColliderExcludeLayers));
  }

  [Test]
  public void GetPreviewScale_ReturnsExpectedScaleByBoundsSize()
  {
    var go = new GameObject("scale_col");
    var mc = go.AddComponent<MeshCollider>();
    var s = GetOrCreate(Colliders, mc);
    s.HasExplicitBounds = true;

    s.Bounds = new Bounds(Vector3.zero, new Vector3(35, 2, 2));
    Assert.That(_api.GetPreviewScale(mc), Is.EqualTo(new Vector3(1.03f, 1.1f, 1.03f)));

    s.Bounds = new Bounds(Vector3.zero, new Vector3(2, 2, 15));
    Assert.That(_api.GetPreviewScale(mc), Is.EqualTo(Vector3.one * 1.05f));

    s.Bounds = new Bounds(Vector3.zero, new Vector3(5, 2, 5));
    Assert.That(_api.GetPreviewScale(mc), Is.EqualTo(Vector3.one * 1.1f));
  }

  [Test]
  public void GetOrInstantiateMesh_HandlesNew_NullSlot_AndExistingInstance()
  {
    var source = new GameObject("source");
    var parent = new GameObject("parent").transform;
    var list = new List<GameObject>();

    // Empty list -> instantiate & add
    var first = _api.GetOrInstantiateMesh(source, 0, parent, list);
    Assert.That(first, Is.Not.Null);
    Assert.That(list, Has.Count.EqualTo(1));

    // Existing live slot -> reuse
    var reused = _api.GetOrInstantiateMesh(source, 0, parent, list);
    Assert.That(reused, Is.SameAs(first));

    // Null slot -> instantiate & replace
    list[0] = null!;
    var replaced = _api.GetOrInstantiateMesh(source, 0, parent, list);
    Assert.That(replaced, Is.Not.Null);
    Assert.That(replaced, Is.Not.SameAs(first));
    Assert.That(list[0], Is.SameAs(replaced));
  }

  [Test]
  public void UpdateConvexHullBounds_AndGetConvexHullBounds_ComputeExpectedWorldAndRelativeBounds()
  {
    _api.GenerateMeshFromConvexOutput(
      CreateCubePoints(new Vector3(1, 2, 3), 4f),
      new[] { 0, 1, 2, 1, 3, 2 },
      Enumerable.Repeat(Vector3.up, 8).ToArray(),
      0);

    _api.UpdateConvexHullBounds();

    var relative = _api.GetConvexHullBounds(true);
    Assert.That(relative.center, Is.EqualTo(new Vector3(3, 4, 5)));
    Assert.That(relative.size, Is.EqualTo(new Vector3(4, 4, 4)));

    _root.transform.position = new Vector3(10, 20, 30);
    var worldImplicit = _api.GetConvexHullBounds(false);
    Assert.That(worldImplicit.center, Is.EqualTo(new Vector3(13, 20, 35)));

    var worldExplicit = _api.GetConvexHullBounds(false, new Vector3(100, 200, 300));
    Assert.That(worldExplicit.center, Is.EqualTo(new Vector3(103, 200, 305)));
  }

  [Test]
  public void DeleteMeshesFromChildColliders_HandlesEmptyAndNonEmptyLists()
  {
    var list = new List<GameObject>();
    ConvexHullAPI.DeleteMeshesFromChildColliders(list);
    Assert.That(list, Is.Empty);

    var go = new GameObject("to_delete");
    list.Add(go);
    ConvexHullAPI.DeleteMeshesFromChildColliders(list);
    Assert.That(list, Is.Empty);
    Assert.That(go == null, Is.True);
  }

  // ==================== ConvexHullJobHandler Tests ====================

  [Test]
  public void JobHandler_GuardsEmptyOrNull_SchedulesAndCompletes_AndBlocksConcurrent()
  {
    var handlerGo = new GameObject("JobHandler");
    var handler = handlerGo.AddComponent<ConvexHullJobHandler>();

    // Null & empty inputs return early without scheduling
    handler.ScheduleConvexHullJob(_api, null!, 2f);
    handler.ScheduleConvexHullJob(_api, Array.Empty<PrefabColliderPointData>(), 2f);
    Assert.That(_jobScheduleCalls, Is.EqualTo(0));

    // Valid input: StartCoroutine polls synchronously once (false -> yield return null),
    // StepUpdate #1 polls false (yield return null), StepUpdate #2 polls true (completes).
    JobIsCompletedQueue.Enqueue(false);
    JobIsCompletedQueue.Enqueue(false);
    JobIsCompletedQueue.Enqueue(true);
    _defaultJobIsCompleted = true;

    var data = new[]
    {
      new PrefabColliderPointData(Vector3.zero, CreateCubePoints(Vector3.zero), Allocator.Temp)
    };

    handler.ScheduleConvexHullJob(_api, data, 2f);
    Assert.That(_jobScheduleCalls, Is.EqualTo(1));

    // Second schedule while active logs warning and returns early
    handler.ScheduleConvexHullJob(_api, data, 2f);
    Assert.That(_jobScheduleCalls, Is.EqualTo(1));
    Assert.That(Logs.Any(l => l.Contains("already running")), Is.True);

    // Step update 1 -> yields null; Step update 2 -> completes and disposes
    _harness.StepUpdate();
    Assert.That(_jobCompleteCalls, Is.EqualTo(0));

    _harness.StepUpdate();
    Assert.That(_jobCompleteCalls, Is.EqualTo(1));

    // OnDestroy when idle is safe
    UnityEngine.Object.DestroyImmediate(handlerGo);
  }

  [Test]
  public void JobHandler_OnDestroy_StopsRunningCoroutineAndCompletesHandle()
  {
    var handlerGo = new GameObject("JobHandlerDestroy");
    var handler = handlerGo.AddComponent<ConvexHullJobHandler>();

    // Keep job incomplete so OnDestroy executes StopCoroutine + Complete + Dispose
    JobIsCompletedQueue.Enqueue(false);
    JobIsCompletedQueue.Enqueue(false);
    _defaultJobIsCompleted = false;

    var data = new[]
    {
      new PrefabColliderPointData(Vector3.zero, CreateCubePoints(Vector3.zero), Allocator.Temp)
    };

    handler.ScheduleConvexHullJob(_api, data, 2f);
    Assert.That(_jobScheduleCalls, Is.EqualTo(1));

    UnityEngine.Object.DestroyImmediate(handlerGo);
    Assert.That(_jobCompleteCalls, Is.EqualTo(1));
  }
}
