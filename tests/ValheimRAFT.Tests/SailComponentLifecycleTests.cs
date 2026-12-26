using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using MagicaCloth2;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Injections;
using ValheimVehicles.Prefabs;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimRAFT.Tests;

internal sealed class SailComponentTestHost : IDisposable
{
  public sealed class MeshState
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Vector4[] Tangents = Array.Empty<Vector4>();
    public Vector2[] Uv0 = Array.Empty<Vector2>();
    public Vector2[] Uv1 = Array.Empty<Vector2>();
    public int[] Triangles = Array.Empty<int>();
    public BoneWeight[] BoneWeights = Array.Empty<BoneWeight>();
    public Matrix4x4[] BindPoses = Array.Empty<Matrix4x4>();
    public Bounds Bounds = new(Vector3.zero, Vector3.zero);
    public bool IsDynamic;
  }

  public sealed class MaterialData
  {
    public readonly Dictionary<int, int> Ints = new();
    public readonly Dictionary<int, Texture?> Textures = new();
    public readonly Dictionary<int, Vector2> TextureOffsets = new();
    public readonly Dictionary<int, Vector2> TextureScales = new();
    public readonly HashSet<int> RegisteredProps = new();
  }

  public sealed class SkinnedRendererState
  {
    public Mesh? SharedMesh;
    public Bounds LocalBounds = new(Vector3.zero, Vector3.one);
    public bool UpdateWhenOffscreen;
    public Transform? RootBone;
    public Transform[] Bones = Array.Empty<Transform>();
    public Material[] SharedMaterials = Array.Empty<Material>();
  }

  public sealed class MeshColliderState
  {
    public Mesh? SharedMesh;
    public bool Convex;
    public bool Enabled = true;
  }

  public sealed class AddForceCall
  {
    public MagicaCloth Cloth = null!;
    public Vector3 Direction;
    public float Velocity;
    public ClothForceMode Mode;
  }

  public sealed class RpcInvokeCall
  {
    public ZNetView NetView = null!;
    public long TargetId;
    public string Method = string.Empty;
    public object[] Parameters = Array.Empty<object>();
  }

  private static SailComponentTestHost? _active;

  public UnityTestHarness Unity { get; }
  public UnityRenderingHarnessModule Rendering { get; }
  public Harmony Harmony { get; }
  private readonly string _tempDir;
  private readonly ConfigFile _tempConfig;

  // Saved global static state
  private readonly List<SailComponent> _prevSailComponents;
  private readonly object? _prevEditPanel;
  private readonly bool _prevRuntimeVersionLogged;
  private readonly bool _prevDefaultSailsRegistered;
  private readonly bool _prevAllowMeshCollision;
  private readonly int _prevRenderQueueLevel;
  private readonly GameObject? _prevVikingShip;
  private readonly GameObject? _prevDrakkar;
  private readonly GameObject? _prevVanillaRaft;
  private readonly Texture? _prevSailTexture;
  private readonly ConfigEntry<bool>? _prevFadeInFog;
  private readonly ConfigEntry<bool>? _prevDebugSails;
  private readonly ZNetScene? _prevZNetScene;
  private readonly EnvMan? _prevEnvMan;
  private readonly WorldGenerator? _prevWorldGenerator;
  private readonly Player? _prevLocalPlayer;
  private readonly ZdoWatchController? _prevZdoWatch;
  private readonly ZRoutedRpc? _prevZRoutedRpc;

  // Backing stores
  public readonly Dictionary<Mesh, MeshState> Meshes = new(ReferenceEqualityComparer.Instance);
  public readonly Dictionary<Material, MaterialData> Materials = new(ReferenceEqualityComparer.Instance);
  public readonly Dictionary<Renderer, SkinnedRendererState> SkinnedRenderers = new(ReferenceEqualityComparer.Instance);
  public readonly Dictionary<MeshFilter, Mesh?> MeshFilters = new(ReferenceEqualityComparer.Instance);
  public readonly Dictionary<MeshCollider, MeshColliderState> MeshColliders = new(ReferenceEqualityComparer.Instance);
  public readonly Dictionary<UnityEngine.Object, string> CustomNames = new(ReferenceEqualityComparer.Instance);

  // MagicaCloth state
  public readonly HashSet<MagicaCloth> ValidCloths = new(ReferenceEqualityComparer.Instance);
  public readonly HashSet<MagicaCloth> AutoBuildDisabledCloths = new(ReferenceEqualityComparer.Instance);
  public Func<MagicaCloth, bool> OnBuildAndRun = _ => true;
  public bool ThrowOnClothImport;
  public bool ReturnNullFromAddCloth;
  public readonly List<AddForceCall> ForceCalls = new();

  // ZNet / ZDO / Valheim state
  public readonly HashSet<int> ValidNetViewIds = new();
  public readonly HashSet<int> OwnerNetViewIds = new();
  public readonly HashSet<int> ClaimOwnershipCalledIds = new();
  public readonly Dictionary<(int NvId, string Name), Delegate> RegisteredRpcs = new();
  public readonly List<string> UnregisteredRpcNames = new();
  public readonly List<RpcInvokeCall> RpcInvokes = new();
  public readonly Dictionary<(ZDOID, int), int> ZdoInts = new();
  public readonly Dictionary<(ZDOID, int), float> ZdoFloats = new();
  public readonly Dictionary<(ZDOID, int), bool> ZdoBools = new();
  public readonly Dictionary<(ZDOID, int), Vector3> ZdoVec3s = new();
  public readonly Dictionary<(ZDOID, int), byte[]> ZdoBytes = new();
  public Func<ZDO, int, int>? OnZdoGetIntThrow;
  public long LocalUid = 42L;
  private uint _nextZdoId = 1000;

  // Environment / world state
  public Vector3 WindForce = Vector3.zero;
  public Func<Vector3, Heightmap.Biome> BiomeResolver = _ => Heightmap.Biome.Meadows;
  public Func<Vector3, bool> InsideMisterResolver = _ => false;
  public readonly Dictionary<int, GameObject> ZdoGameObjects = new();
  public readonly List<GameObject> ZNetSceneDestroyed = new();
  public bool ThrowOnZNetSceneDestroy;
  public readonly List<SailComponent> EditPanelShownFor = new();
  public readonly List<string> LoggedErrors = new();
  public readonly List<string> LoggedWarnings = new();
  public readonly List<string> LoggedInfo = new();
  public readonly List<string> LoggedDebug = new();
  public int GizmoWireCubeCount;
  public int GizmoSphereCount;
  public readonly List<Vector3> GizmoSphereCenters = new();
  public Color LastGizmoColor;
  public Matrix4x4 LastGizmoMatrix;

  private readonly Localization _fakeLocalization;

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo EditPanelField =
    typeof(SailComponent).GetField("m_editPanel", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RuntimeVersionLoggedField =
    typeof(SailComponent).GetField("_runtimeVersionLogged", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo DefaultSailsRegisteredField =
    typeof(SailComponent).GetField("_defaultSailsRegistered", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo EnvManInstanceField =
    typeof(EnvMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo WorldGenInstanceField =
    typeof(WorldGenerator).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedRpcInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly Dictionary<string, int> StableShaderPropertyIds = new(StringComparer.Ordinal);
  private static int _nextStableShaderPropertyId = 20000;
  private static readonly FieldInfo ShipSailClothField =
    typeof(Ship).GetField("m_sailCloth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo MagicaSerializeDataField =
    typeof(MagicaCloth).GetField("serializeData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo MagicaSerializeData2Field =
    typeof(MagicaCloth).GetField("serializeData2", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  public SailComponentTestHost()
  {
    _active = this;
    Unity = new UnityTestHarness();
    Unity.UseModule(new UnityMathAndHierarchyModule());
    Rendering = new UnityRenderingHarnessModule();
    Rendering.SetLayerMapping("piece", 10);
    Rendering.SetLayerMapping("piece_nonsolid", 16);
    Unity.UseModule(Rendering);

    Harmony = new Harmony($"com.valheimraft.tests.sailcomponent.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"ValheimRaftSailTests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _tempConfig = new ConfigFile(Path.Combine(_tempDir, "sail.cfg"), saveOnInit: false);

    // Save static state
    _prevSailComponents = new List<SailComponent>(SailComponent.m_sailComponents);
    _prevEditPanel = EditPanelField.GetValue(null);
    _prevRuntimeVersionLogged = (bool)RuntimeVersionLoggedField.GetValue(null)!;
    _prevDefaultSailsRegistered = (bool)DefaultSailsRegisteredField.GetValue(null)!;
    _prevAllowMeshCollision = SailComponent.Config_AllowMeshCollision;
    _prevRenderQueueLevel = SailComponent.RenderQueueLevel;
    _prevVikingShip = LoadValheimAssets.vikingShipPrefab;
    _prevDrakkar = LoadValheimAssets.drakkarPrefab;
    _prevVanillaRaft = LoadValheimAssets.vanillaRaftPrefab;
    _prevSailTexture = LoadValheimRaftAssets.sailTexture;
    _prevFadeInFog = PrefabConfig.Graphics_AllowSailsFadeInFog;
    _prevDebugSails = VehicleGuiMenuConfig.HasDebugSails;
    _prevZNetScene = (ZNetScene?)ZNetSceneInstanceField.GetValue(null);
    _prevEnvMan = (EnvMan?)EnvManInstanceField.GetValue(null);
    _prevWorldGenerator = (WorldGenerator?)WorldGenInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevZRoutedRpc = (ZRoutedRpc?)ZRoutedRpcInstanceField.GetValue(null);

    // Reset static state for clean test isolation
    SailComponent.m_sailComponents.Clear();
    EditPanelField.SetValue(null, null);
    RuntimeVersionLoggedField.SetValue(null, false);
    DefaultSailsRegisteredField.SetValue(null, false);
    SailComponent.Config_AllowMeshCollision = false;
    SailComponent.RenderQueueLevel = 2450;
    CustomTextureGroup.ClearGroups();

    PrefabConfig.Graphics_AllowSailsFadeInFog = _tempConfig.Bind("Graphics", "SailsFadeInFog", false);
    VehicleGuiMenuConfig.HasDebugSails = _tempConfig.Bind("Debug", "HasDebugSails", false);

    _fakeLocalization = (Localization)RuntimeHelpers.GetUninitializedObject(typeof(Localization));
    ZNetSceneInstanceField.SetValue(null, null);
    EnvManInstanceField.SetValue(null, null);
    WorldGenInstanceField.SetValue(null, null);
    Player.m_localPlayer = null;
    ZdoWatchController.Instance = null!;
    ZRoutedRpcInstanceField.SetValue(null, (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));

    SeedSailShaderPropertyIds();
    ApplyPatches();
  }

  private static void SeedSailShaderPropertyIds()
  {
    // SailComponent caches Shader.PropertyToID() results once in its static constructor.
    // Reuse those exact IDs across test hosts so UnityRenderingHarnessModule resets never collide.
    var map = new (string FieldName, string PropName)[]
    {
      ("MistAlpha", "_MistAlpha"),
      ("SailDeploy", "_SailDeploy"),
      ("MainColor", "_MainColor"),
      ("VegetationColor", "_Color"),
      ("PatternColor", "_PatternColor"),
      ("PatternTex", "_PatternTex"),
      ("PatternRotation", "_PatternRotation"),
      ("PatternNormal", "_PatternNormal"),
      ("MainTex", "_MainTex"),
      ("BumpMap", "_BumpMap"),
      ("MainNormal", "_MainNormal"),
      ("LogoTex", "_LogoTex"),
      ("LogoColor", "_LogoColor"),
      ("LogoRotation", "_LogoRotation"),
      ("LogoNormal", "_LogoNormal")
    };

    var scType = typeof(SailComponent);
    foreach (var (fieldName, propName) in map)
    {
      var fi = scType.GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
      if (fi != null)
      {
        StableShaderPropertyIds[propName] = (int)fi.GetValue(null)!;
      }
    }
  }

  private void ApplyPatches()
  {
    // Object.name for uninitialized textures/materials
    PatchPrefix(AccessTools.PropertyGetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.name)), nameof(Object_GetName));

    // Stable Shader.PropertyToID matching SailComponent's static readonly cached IDs
    PatchPrefix(AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }), nameof(Shader_StablePropertyToId), priority: Priority.First);

    // Transform.localToWorldMatrix for OnDrawGizmos
    PatchPrefix(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localToWorldMatrix)), nameof(Transform_GetLocalToWorldMatrix));

    // Mesh
    PatchPrefix(AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) }), nameof(Mesh_InternalCreate));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertexCount)), nameof(Mesh_GetVertexCount));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    PatchPrefix(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVerticesArr));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetVertices), new[] { typeof(List<Vector3>) }), nameof(Mesh_SetVerticesList));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetVertices), new[] { typeof(Vector3[]) }), nameof(Mesh_SetVerticesArr));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetNormals), new[] { typeof(List<Vector3>) }), nameof(Mesh_SetNormalsList));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.tangents)), nameof(Mesh_GetTangents));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_GetUv0));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.uv2)), nameof(Mesh_GetUv1));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetUVs), new[] { typeof(int), typeof(List<Vector2>) }), nameof(Mesh_SetUVsList));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetUVs), new[] { typeof(int), typeof(Vector2[]) }), nameof(Mesh_SetUVsArr));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchPrefix(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTrianglesArr));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(List<int>), typeof(int) }), nameof(Mesh_SetTrianglesList));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(int[]), typeof(int) }), nameof(Mesh_SetTrianglesSubmeshArr));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.boneWeights)), nameof(Mesh_GetBoneWeights));
    PatchPrefix(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.boneWeights)), nameof(Mesh_SetBoneWeights));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bindposes)), nameof(Mesh_GetBindPoses));
    PatchPrefix(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.bindposes)), nameof(Mesh_SetBindPoses));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(Mesh_RecalculateNormals));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateTangents), Type.EmptyTypes), nameof(Mesh_RecalculateTangents));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.MarkDynamic), Type.EmptyTypes), nameof(Mesh_MarkDynamic));
    PatchPrefix(AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), Type.EmptyTypes), nameof(Mesh_Clear));

    // SkinnedMeshRenderer / Renderer / MeshFilter / MeshCollider / Collider
    PatchPrefix(AccessTools.PropertyGetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.sharedMesh)), nameof(Smr_GetSharedMesh));
    PatchPrefix(AccessTools.PropertySetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.sharedMesh)), nameof(Smr_SetSharedMesh));
    PatchPrefix(AccessTools.PropertyGetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.updateWhenOffscreen)), nameof(Smr_GetUpdateWhenOffscreen));
    PatchPrefix(AccessTools.PropertySetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.updateWhenOffscreen)), nameof(Smr_SetUpdateWhenOffscreen));
    PatchPrefix(AccessTools.PropertyGetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.rootBone)), nameof(Smr_GetRootBone));
    PatchPrefix(AccessTools.PropertySetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.rootBone)), nameof(Smr_SetRootBone));
    PatchPrefix(AccessTools.PropertyGetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.bones)), nameof(Smr_GetBones));
    PatchPrefix(AccessTools.PropertySetter(typeof(SkinnedMeshRenderer), nameof(SkinnedMeshRenderer.bones)), nameof(Smr_SetBones));

    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Rend_GetSharedMaterials));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Rend_SetSharedMaterials));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.localBounds)), nameof(Rend_GetLocalBounds));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.localBounds)), nameof(Rend_SetLocalBounds));

    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(Mf_GetSharedMesh));
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(Mf_SetSharedMesh));

    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(Mc_GetSharedMesh));
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(Mc_SetSharedMesh));
    PatchPrefix(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(Mc_GetConvex));
    PatchPrefix(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(Mc_SetConvex));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_GetEnabled));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_SetEnabled));

    // Material texture / int / property checks complementing UnityRenderingHarnessModule
    PatchPostfix(AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(Mat_CopyFromSource));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(string) }), nameof(Mat_HasPropertyString));
    PatchPrefix(AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(int) }), nameof(Mat_HasPropertyInt), priority: Priority.First);
    PatchPrefix(AccessTools.Method(typeof(Material), "HasPropertyImpl", new[] { typeof(int) }), nameof(Mat_HasPropertyInt), priority: Priority.First);
    PatchPrefix(AccessTools.Method(typeof(Material), "SetIntImpl", new[] { typeof(int), typeof(int) }), nameof(Mat_SetIntImpl), priority: Priority.First);
    PatchPrefix(AccessTools.Method(typeof(Material), "GetIntImpl", new[] { typeof(int) }), nameof(Mat_GetIntImpl), priority: Priority.First);
    PatchPrefix(AccessTools.Method(typeof(Material), "SetTextureImpl", new[] { typeof(int), typeof(Texture) }), nameof(Mat_SetTextureImpl));
    PatchPrefix(AccessTools.Method(typeof(Material), "GetTextureImpl", new[] { typeof(int) }), nameof(Mat_GetTextureImpl));
    PatchPrefix(AccessTools.Method(typeof(Material), "SetTextureOffsetImpl", new[] { typeof(int), typeof(Vector2) }), nameof(Mat_SetTextureOffsetImpl));
    PatchPrefix(AccessTools.Method(typeof(Material), "SetTextureScaleImpl", new[] { typeof(int), typeof(Vector2) }), nameof(Mat_SetTextureScaleImpl));
    PatchPrefix(AccessTools.Method(typeof(Material), "GetTextureScaleAndOffsetImpl", new[] { typeof(int) }), nameof(Mat_GetTextureScaleAndOffsetImpl));

    // Gizmos
    PatchPrefix(AccessTools.PropertySetter(typeof(Gizmos), nameof(Gizmos.color)), nameof(Gizmos_SetColor));
    PatchPrefix(AccessTools.PropertySetter(typeof(Gizmos), nameof(Gizmos.matrix)), nameof(Gizmos_SetMatrix));
    PatchPrefix(AccessTools.Method(typeof(Gizmos), nameof(Gizmos.DrawWireCube), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Gizmos_DrawWireCube));
    PatchPrefix(AccessTools.Method(typeof(Gizmos), nameof(Gizmos.DrawSphere), new[] { typeof(Vector3), typeof(float) }), nameof(Gizmos_DrawSphere));

    // MagicaCloth2
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), "Awake"), nameof(Magica_Awake));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), "Start"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), "OnDisable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), "OnDestroy"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.DisableAutoBuild)), nameof(Magica_DisableAutoBuild));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.IsValid)), nameof(Magica_IsValid));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.BuildAndRun)), nameof(Magica_BuildAndRun));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.AddForce), new[] { typeof(Vector3), typeof(float), typeof(ClothForceMode) }), nameof(Magica_AddForce));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.SetParameterChange)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MagicaCloth), nameof(MagicaCloth.GetSerializeData2)), nameof(Magica_GetSerializeData2));
    PatchPrefix(AccessTools.Method(typeof(ClothSerializeData), nameof(ClothSerializeData.Import), new[] { typeof(ClothSerializeData), typeof(bool) }), nameof(ClothData_Import));

    // Optional intercept when simulating AddComponent<MagicaCloth>() returning null
    PatchPrefix(AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) }), nameof(Go_AddComponentIntercept), priority: Priority.First);

    // Valheim boundaries
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(Nv_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(Nv_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(Nv_ClaimOwnership));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(Nv_GetZdo));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Register), new[] { typeof(string), typeof(Action<long>) }), nameof(Nv_RegisterActionLong));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Unregister), new[] { typeof(string) }), nameof(Nv_Unregister));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }), nameof(Nv_InvokeRpc));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC), new[] { typeof(long), typeof(ZDOID), typeof(string), typeof(object[]) }), nameof(ZRouted_InvokeRoutedRpc));

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }), nameof(Zdo_SetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(Zdo_GetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDOExtraData), nameof(ZDOExtraData.Set), new[] { typeof(ZDOID), typeof(int), typeof(int) }), nameof(ZdoExtra_SetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDOExtraData), nameof(ZDOExtraData.GetInt), new[] { typeof(ZDOID), typeof(int), typeof(int) }), nameof(ZdoExtra_GetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(float) }), nameof(Zdo_SetFloat));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(int), typeof(float) }), nameof(Zdo_GetFloat));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(bool) }), nameof(Zdo_SetBool));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(int), typeof(bool) }), nameof(Zdo_GetBool));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_SetVec3));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_GetVec3));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(byte[]) }), nameof(Zdo_SetBytes));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetByteArray), new[] { typeof(int), typeof(byte[]) }), nameof(Zdo_GetBytes));

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetUID)), nameof(ZNet_GetUid));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy), new[] { typeof(GameObject) }), nameof(ZNetScene_Destroy));
    PatchPrefix(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindForce)), nameof(EnvMan_GetWindForce));
    PatchPrefix(AccessTools.Method(typeof(WorldGenerator), nameof(WorldGenerator.GetBiome), new[] { typeof(Vector3) }), nameof(WorldGen_GetBiome));
    PatchPrefix(AccessTools.Method(typeof(Mister), nameof(Mister.InsideMister), new[] { typeof(Vector3), typeof(float) }), nameof(Mister_InsideMister));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Localization), nameof(Localization.instance)), nameof(Loc_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(Localization), nameof(Localization.Localize), new[] { typeof(string) }), nameof(Loc_Localize));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetGameObject), new[] { typeof(int) }), nameof(ZdoWatch_GetGameObject));

    PatchPrefix(AccessTools.Method(typeof(MastComponent), nameof(MastComponent.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Ship), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Ship), "Start"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.Message), new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite) }), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(EditSailComponentPanel), nameof(EditSailComponentPanel.ShowPanel)), nameof(EditPanel_ShowPanel));

    // Logging capture
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogError), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureProviderError));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogWarning), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureProviderWarning));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogDebug), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureProviderDebug));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogDev), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureProviderDebug));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogError), new[] { typeof(object) }), nameof(CaptureJotunnError));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogWarning), new[] { typeof(object) }), nameof(CaptureJotunnWarning));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogInfo), new[] { typeof(object) }), nameof(CaptureJotunnInfo));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogDebug), new[] { typeof(object) }), nameof(CaptureJotunnDebug));
    PatchPrefix(
      AccessTools.Method(typeof(Jotunn.Logger), "Log", new[] { typeof(BepInEx.Logging.LogLevel), typeof(BepInEx.BepInPlugin), typeof(object) }),
      nameof(CaptureJotunnLog),
      priority: Priority.First);
  }

  private void PatchPrefix(MethodBase? target, string prefixName, int priority = Priority.Normal)
  {
    if (target == null) return;
    Harmony.Patch(target, prefix: new HarmonyMethod(typeof(SailComponentTestHost), prefixName) { priority = priority });
  }

  private void PatchPostfix(MethodBase? target, string postfixName, int priority = Priority.Normal)
  {
    if (target == null) return;
    Harmony.Patch(target, postfix: new HarmonyMethod(typeof(SailComponentTestHost), postfixName) { priority = priority });
  }

  public void Dispose()
  {
    try
    {
      SailComponent.m_sailComponents.Clear();
      SailComponent.m_sailComponents.AddRange(_prevSailComponents);
      EditPanelField.SetValue(null, _prevEditPanel);
      RuntimeVersionLoggedField.SetValue(null, _prevRuntimeVersionLogged);
      DefaultSailsRegisteredField.SetValue(null, _prevDefaultSailsRegistered);
      SailComponent.Config_AllowMeshCollision = _prevAllowMeshCollision;
      SailComponent.RenderQueueLevel = _prevRenderQueueLevel;
      LoadValheimAssets.vikingShipPrefab = _prevVikingShip!;
      LoadValheimAssets.drakkarPrefab = _prevDrakkar!;
      LoadValheimAssets.vanillaRaftPrefab = _prevVanillaRaft!;
      LoadValheimRaftAssets.sailTexture = _prevSailTexture!;
      PrefabConfig.Graphics_AllowSailsFadeInFog = _prevFadeInFog!;
      VehicleGuiMenuConfig.HasDebugSails = _prevDebugSails!;
      ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
      EnvManInstanceField.SetValue(null, _prevEnvMan);
      WorldGenInstanceField.SetValue(null, _prevWorldGenerator);
      Player.m_localPlayer = _prevLocalPlayer!;
      ZdoWatchController.Instance = _prevZdoWatch!;
      ZRoutedRpcInstanceField.SetValue(null, _prevZRoutedRpc);
      CustomTextureGroup.ClearGroups();
      _active = null;
    }
    finally
    {
      Harmony.UnpatchAll(Harmony.Id);
      Unity.Dispose();
      if (Directory.Exists(_tempDir))
      {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best-effort cleanup */ }
      }
    }
  }

  public static readonly List<Vector3> QuadCorners = new()
  {
    new Vector3(1f, 2f, 0f),   // 0: TR
    new Vector3(1f, 0f, 0f),   // 1: BR
    new Vector3(-1f, 0f, 0f),  // 2: BL
    new Vector3(-1f, 2f, 0f)   // 3: TL
  };

  public static readonly List<Vector3> TriangleCorners = new()
  {
    new Vector3(-1f, 0f, 0f),  // 0: BL
    new Vector3(1f, 0f, 0f),   // 1: BR
    new Vector3(0f, 2f, 0f)    // 2: TOP
  };

  public MeshState GetOrCreateMeshState(Mesh mesh)
  {
    if (!Meshes.TryGetValue(mesh, out var state))
    {
      state = new MeshState();
      Meshes[mesh] = state;
    }
    return state;
  }

  public MaterialData GetOrCreateMaterialData(Material mat)
  {
    if (!Materials.TryGetValue(mat, out var data))
    {
      data = new MaterialData();
      Materials[mat] = data;
    }
    return data;
  }

  public SkinnedRendererState GetOrCreateSmrState(Renderer r)
  {
    if (!SkinnedRenderers.TryGetValue(r, out var state))
    {
      state = new SkinnedRendererState();
      SkinnedRenderers[r] = state;
    }
    return state;
  }

  public MeshColliderState GetOrCreateColliderState(MeshCollider c)
  {
    if (!MeshColliders.TryGetValue(c, out var state))
    {
      state = new MeshColliderState();
      MeshColliders[c] = state;
    }
    return state;
  }

  public Texture CreateNamedTexture(string name)
  {
    var tex = (Texture)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
    CustomNames[tex] = name;
    return tex;
  }

  public Material CreateMaterial(string name, params string[] supportedProperties)
  {
    var shader = Shader.Find("ValheimRAFT/TestSailShader");
    var mat = new Material(shader);
    CustomNames[mat] = name;
    var data = GetOrCreateMaterialData(mat);
    foreach (var prop in supportedProperties)
    {
      data.RegisteredProps.Add(Shader.PropertyToID(prop));
    }
    return mat;
  }

  public void RegisterMaterialProperty(Material mat, string propName)
  {
    GetOrCreateMaterialData(mat).RegisteredProps.Add(Shader.PropertyToID(propName));
  }

  public ZDO CreateZdo()
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(1, ++_nextZdoId);
    return zdo;
  }

  public ZNetView AttachFakeZNetView(GameObject go, bool valid = true, bool owner = true, ZDO? zdo = null)
  {
    var nv = go.AddComponent<ZNetView>();
    var id = RuntimeHelpers.GetHashCode(nv);
    if (valid) ValidNetViewIds.Add(id);
    if (owner) OwnerNetViewIds.Add(id);
    ZNetViewZdoField.SetValue(nv, zdo);
    return nv;
  }

  public void EnableZNetScene()
  {
    var go = new GameObject("FakeZNetScene");
    var scene = go.AddComponent<ZNetScene>();
    ZNetSceneInstanceField.SetValue(null, scene);
  }

  public void EnableEnvMan(Vector3 windForce)
  {
    WindForce = windForce;
    var env = (EnvMan)RuntimeHelpers.GetUninitializedObject(typeof(EnvMan));
    EnvManInstanceField.SetValue(null, env);
  }

  public void EnableWorldGenerator(Func<Vector3, Heightmap.Biome> resolver)
  {
    BiomeResolver = resolver;
    var wg = (WorldGenerator)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenerator));
    WorldGenInstanceField.SetValue(null, wg);
  }

  public Player SpawnLocalPlayer(Vector3 position)
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = position;
    var player = go.AddComponent<Player>();
    Player.m_localPlayer = player;
    return player;
  }

  public void EnableZdoWatchController()
  {
    ZdoWatchController.Instance = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
  }

  public GameObject BuildVanillaShipPrefab(string shipName, string texName, string normalName, bool includeRenderer = true, bool includeMaterial = true)
  {
    var shipGo = new GameObject(shipName);
    var ship = shipGo.AddComponent<Ship>();
    var clothGo = new GameObject($"{shipName}_Cloth");
    clothGo.transform.SetParent(shipGo.transform, false);
    var cloth = clothGo.AddComponent<MagicaCloth>();
    EnsureClothData(cloth);
    cloth.SerializeData.updateMode = ClothUpdateMode.UnityPhysics;
    cloth.SerializeData.stablizationTimeAfterReset = 0.25f;
    ShipSailClothField.SetValue(ship, cloth);

    if (includeRenderer)
    {
      var smr = clothGo.AddComponent<SkinnedMeshRenderer>();
      if (includeMaterial)
      {
        var mat = CreateMaterial($"{shipName}_SailMat", "_MainTex", "_BumpMap", "_Color", "_Cull");
        mat.SetTexture("_MainTex", CreateNamedTexture(texName));
        mat.SetTexture("_BumpMap", CreateNamedTexture(normalName));
        smr.sharedMaterial = mat;
      }
      cloth.SerializeData.sourceRenderers.Add(smr);
    }

    return shipGo;
  }

  public void SeedAllVanillaShipPrefabs()
  {
    LoadValheimAssets.vikingShipPrefab = BuildVanillaShipPrefab("VikingShip", "viking_sail", "viking_sail_normal");
    LoadValheimAssets.drakkarPrefab = BuildVanillaShipPrefab("VikingShip_Ashlands", "drakkar_sail", "drakkar_sail_normal");
    LoadValheimAssets.vanillaRaftPrefab = BuildVanillaShipPrefab("Raft", "raft_sail", "raft_sail_normal");
    LoadValheimRaftAssets.sailTexture = CreateNamedTexture("fallback_sail_tex");
  }

  public SailComponent CreateSail(
    bool withRenderer = true,
    bool withCloth = true,
    bool withMast = true,
    bool withCollider = true,
    bool withZNetView = true,
    bool nviewValid = true,
    bool nviewOwner = true,
    ZDO? zdo = null,
    Material? material = null,
    bool runAwakeAndEnable = true)
  {
    var go = new GameObject("TestSail");
    if (!runAwakeAndEnable)
    {
      go.SetActive(false);
    }

    if (withRenderer)
    {
      var smr = go.AddComponent<SkinnedMeshRenderer>();
      var mat = material ?? CreateMaterial("CustomSailMat", "_MainTex", "_MainColor", "_MainNormal", "_BumpMap", "_PatternTex", "_PatternColor", "_PatternRotation", "_PatternNormal", "_LogoTex", "_LogoColor", "_LogoRotation", "_LogoNormal", "_MistAlpha", "_SailDeploy", "_Cull");
      smr.sharedMaterial = mat;
      smr.sharedMaterials = new[] { mat };
    }

    if (withCloth)
    {
      var cloth = go.AddComponent<MagicaCloth>();
      EnsureClothData(cloth);
    }

    if (withMast)
    {
      go.AddComponent<MastComponent>();
    }

    if (withCollider)
    {
      go.AddComponent<MeshCollider>();
    }

    if (withZNetView)
    {
      AttachFakeZNetView(go, valid: nviewValid, owner: nviewOwner, zdo: zdo ?? CreateZdo());
    }

    return go.AddComponent<SailComponent>();
  }

  public static void EnsureClothData(MagicaCloth cloth)
  {
    var sd = (ClothSerializeData?)MagicaSerializeDataField.GetValue(cloth);
    if (sd == null)
    {
      sd = new ClothSerializeData();
      MagicaSerializeDataField.SetValue(cloth, sd);
    }
    if (sd.sourceRenderers == null)
    {
      sd.sourceRenderers = new List<Renderer>();
    }
    var sd2 = (ClothSerializeData2?)MagicaSerializeData2Field.GetValue(cloth);
    if (sd2 == null)
    {
      sd2 = new ClothSerializeData2();
      MagicaSerializeData2Field.SetValue(cloth, sd2);
    }
    if (sd2.vertexAttributeList == null)
    {
      sd2.vertexAttributeList = new List<MagicaCloth2.VertexAttribute[]>();
    }
  }

  public static void SetPrivateField(object target, string fieldName, object? value)
  {
    var fi = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    fi.SetValue(target, value);
  }

  public static T GetPrivateField<T>(object target, string fieldName)
  {
    var fi = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    return (T)fi.GetValue(target)!;
  }

  public static object? InvokePrivate(object target, string methodName, params object?[] args)
  {
    var mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
      ?? throw new MissingMethodException(target.GetType().FullName, methodName);
    return mi.Invoke(mi.IsStatic ? null : target, args);
  }

  public void AdvanceFrames(int count, float dt = 1f / 60f)
  {
    for (var i = 0; i < count; i++)
    {
      Unity.StepFrame(dt, 1);
    }
  }

  public void ClearLogs()
  {
    LoggedErrors.Clear();
    LoggedWarnings.Clear();
    LoggedInfo.Clear();
    LoggedDebug.Clear();
  }

  // ===== Harmony Prefixes =====
  private static bool SkipNoOp() => false;

  private static bool Object_GetName(UnityEngine.Object __instance, ref string __result)
  {
    var active = _active;
    if (active != null && !ReferenceEquals(__instance, null) && active.CustomNames.TryGetValue(__instance, out var name))
    {
      __result = name;
      return false;
    }
    return true;
  }

  private static bool Shader_StablePropertyToId(string __0, ref int __result)
  {
    if (string.IsNullOrEmpty(__0))
    {
      __result = 0;
      return false;
    }
    if (!StableShaderPropertyIds.TryGetValue(__0, out var id))
    {
      // Ensure we never collide with any pre-seeded SailComponent property ID.
      while (StableShaderPropertyIds.ContainsValue(_nextStableShaderPropertyId))
      {
        _nextStableShaderPropertyId++;
      }
      id = _nextStableShaderPropertyId++;
      StableShaderPropertyIds[__0] = id;
    }
    __result = id;
    return false;
  }

  private static bool Transform_GetLocalToWorldMatrix(Transform __instance, ref Matrix4x4 __result)
  {
    __result = Matrix4x4.TRS(__instance.position, __instance.rotation, __instance.localScale);
    return false;
  }

  private static bool Mesh_InternalCreate(Mesh __0)
  {
    _active?.GetOrCreateMeshState(__0);
    return false;
  }

  private static bool Mesh_GetVertexCount(Mesh __instance, ref int __result)
  {
    __result = _active?.GetOrCreateMeshState(__instance).Vertices.Length ?? 0;
    return false;
  }

  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
  {
    var verts = _active?.GetOrCreateMeshState(__instance).Vertices ?? Array.Empty<Vector3>();
    __result = (Vector3[])verts.Clone();
    return false;
  }

  private static bool Mesh_SetVerticesArr(Mesh __instance, Vector3[] __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Vertices = __0 != null ? (Vector3[])__0.Clone() : Array.Empty<Vector3>();
    }
    return false;
  }

  private static bool Mesh_SetVerticesList(Mesh __instance, List<Vector3> __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Vertices = __0 != null ? __0.ToArray() : Array.Empty<Vector3>();
    }
    return false;
  }

  private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
  {
    var n = _active?.GetOrCreateMeshState(__instance).Normals ?? Array.Empty<Vector3>();
    __result = (Vector3[])n.Clone();
    return false;
  }

  private static bool Mesh_SetNormalsList(Mesh __instance, List<Vector3> __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Normals = __0 != null ? __0.ToArray() : Array.Empty<Vector3>();
    }
    return false;
  }

  private static bool Mesh_GetTangents(Mesh __instance, ref Vector4[] __result)
  {
    var t = _active?.GetOrCreateMeshState(__instance).Tangents ?? Array.Empty<Vector4>();
    __result = (Vector4[])t.Clone();
    return false;
  }

  private static bool Mesh_GetUv0(Mesh __instance, ref Vector2[] __result)
  {
    var uv = _active?.GetOrCreateMeshState(__instance).Uv0 ?? Array.Empty<Vector2>();
    __result = (Vector2[])uv.Clone();
    return false;
  }

  private static bool Mesh_GetUv1(Mesh __instance, ref Vector2[] __result)
  {
    var uv = _active?.GetOrCreateMeshState(__instance).Uv1 ?? Array.Empty<Vector2>();
    __result = (Vector2[])uv.Clone();
    return false;
  }

  private static bool Mesh_SetUVsList(Mesh __instance, int __0, List<Vector2> __1)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateMeshState(__instance);
    var copy = __1 != null ? __1.ToArray() : Array.Empty<Vector2>();
    if (__0 == 0) state.Uv0 = copy;
    else if (__0 == 1) state.Uv1 = copy;
    return false;
  }

  private static bool Mesh_SetUVsArr(Mesh __instance, int __0, Vector2[] __1)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateMeshState(__instance);
    var copy = __1 != null ? (Vector2[])__1.Clone() : Array.Empty<Vector2>();
    if (__0 == 0) state.Uv0 = copy;
    else if (__0 == 1) state.Uv1 = copy;
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    var tris = _active?.GetOrCreateMeshState(__instance).Triangles ?? Array.Empty<int>();
    __result = (int[])tris.Clone();
    return false;
  }

  private static bool Mesh_SetTrianglesArr(Mesh __instance, int[] __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Triangles = __0 != null ? (int[])__0.Clone() : Array.Empty<int>();
    }
    return false;
  }

  private static bool Mesh_SetTrianglesList(Mesh __instance, List<int> __0, int __1)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Triangles = __0 != null ? __0.ToArray() : Array.Empty<int>();
    }
    return false;
  }

  private static bool Mesh_SetTrianglesSubmeshArr(Mesh __instance, int[] __0, int __1)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).Triangles = __0 != null ? (int[])__0.Clone() : Array.Empty<int>();
    }
    return false;
  }

  private static bool Mesh_GetBoneWeights(Mesh __instance, ref BoneWeight[] __result)
  {
    var bw = _active?.GetOrCreateMeshState(__instance).BoneWeights ?? Array.Empty<BoneWeight>();
    __result = (BoneWeight[])bw.Clone();
    return false;
  }

  private static bool Mesh_SetBoneWeights(Mesh __instance, BoneWeight[] __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).BoneWeights = __0 != null ? (BoneWeight[])__0.Clone() : Array.Empty<BoneWeight>();
    }
    return false;
  }

  private static bool Mesh_GetBindPoses(Mesh __instance, ref Matrix4x4[] __result)
  {
    var bp = _active?.GetOrCreateMeshState(__instance).BindPoses ?? Array.Empty<Matrix4x4>();
    __result = (Matrix4x4[])bp.Clone();
    return false;
  }

  private static bool Mesh_SetBindPoses(Mesh __instance, Matrix4x4[] __0)
  {
    if (_active != null)
    {
      _active.GetOrCreateMeshState(__instance).BindPoses = __0 != null ? (Matrix4x4[])__0.Clone() : Array.Empty<Matrix4x4>();
    }
    return false;
  }

  private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result)
  {
    __result = _active?.GetOrCreateMeshState(__instance).Bounds ?? new Bounds(Vector3.zero, Vector3.zero);
    return false;
  }

  private static bool Mesh_RecalculateNormals(Mesh __instance)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateMeshState(__instance);
    var verts = state.Vertices;
    var tris = state.Triangles;
    var normals = new Vector3[verts.Length];
    for (var i = 0; i + 2 < tris.Length; i += 3)
    {
      var ia = tris[i];
      var ib = tris[i + 1];
      var ic = tris[i + 2];
      if (ia < 0 || ib < 0 || ic < 0 || ia >= verts.Length || ib >= verts.Length || ic >= verts.Length) continue;
      var faceNormal = Vector3.Cross(verts[ib] - verts[ia], verts[ic] - verts[ia]);
      normals[ia] += faceNormal;
      normals[ib] += faceNormal;
      normals[ic] += faceNormal;
    }
    for (var i = 0; i < normals.Length; i++)
    {
      normals[i] = normals[i].sqrMagnitude > Mathf.Epsilon ? normals[i].normalized : Vector3.forward;
    }
    state.Normals = normals;
    return false;
  }

  private static bool Mesh_RecalculateTangents(Mesh __instance)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateMeshState(__instance);
    var tangents = new Vector4[state.Vertices.Length];
    for (var i = 0; i < tangents.Length; i++)
    {
      var n = i < state.Normals.Length ? state.Normals[i] : Vector3.forward;
      var refAxis = Mathf.Abs(Vector3.Dot(n, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
      var t = Vector3.Cross(refAxis, n).normalized;
      tangents[i] = new Vector4(t.x, t.y, t.z, 1f);
    }
    state.Tangents = tangents;
    return false;
  }

  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateMeshState(__instance);
    if (state.Vertices.Length == 0)
    {
      state.Bounds = new Bounds(Vector3.zero, Vector3.zero);
      return false;
    }
    var min = state.Vertices[0];
    var max = state.Vertices[0];
    for (var i = 1; i < state.Vertices.Length; i++)
    {
      min = Vector3.Min(min, state.Vertices[i]);
      max = Vector3.Max(max, state.Vertices[i]);
    }
    var bounds = new Bounds();
    bounds.SetMinMax(min, max);
    state.Bounds = bounds;
    return false;
  }

  private static bool Mesh_MarkDynamic(Mesh __instance)
  {
    if (_active != null) _active.GetOrCreateMeshState(__instance).IsDynamic = true;
    return false;
  }

  private static bool Mesh_Clear(Mesh __instance)
  {
    if (_active != null)
    {
      var state = _active.GetOrCreateMeshState(__instance);
      state.Vertices = Array.Empty<Vector3>();
      state.Normals = Array.Empty<Vector3>();
      state.Tangents = Array.Empty<Vector4>();
      state.Uv0 = Array.Empty<Vector2>();
      state.Uv1 = Array.Empty<Vector2>();
      state.Triangles = Array.Empty<int>();
      state.BoneWeights = Array.Empty<BoneWeight>();
      state.BindPoses = Array.Empty<Matrix4x4>();
      state.Bounds = new Bounds(Vector3.zero, Vector3.zero);
    }
    return false;
  }

  private static bool Smr_GetSharedMesh(SkinnedMeshRenderer __instance, ref Mesh? __result)
  {
    __result = _active?.GetOrCreateSmrState(__instance).SharedMesh;
    return false;
  }

  private static bool Smr_SetSharedMesh(SkinnedMeshRenderer __instance, Mesh __0)
  {
    if (_active != null) _active.GetOrCreateSmrState(__instance).SharedMesh = __0;
    return false;
  }

  private static bool Smr_GetUpdateWhenOffscreen(SkinnedMeshRenderer __instance, ref bool __result)
  {
    __result = _active != null && _active.GetOrCreateSmrState(__instance).UpdateWhenOffscreen;
    return false;
  }

  private static bool Smr_SetUpdateWhenOffscreen(SkinnedMeshRenderer __instance, bool __0)
  {
    if (_active != null) _active.GetOrCreateSmrState(__instance).UpdateWhenOffscreen = __0;
    return false;
  }

  private static bool Smr_GetRootBone(SkinnedMeshRenderer __instance, ref Transform? __result)
  {
    __result = _active?.GetOrCreateSmrState(__instance).RootBone;
    return false;
  }

  private static bool Smr_SetRootBone(SkinnedMeshRenderer __instance, Transform __0)
  {
    if (_active != null) _active.GetOrCreateSmrState(__instance).RootBone = __0;
    return false;
  }

  private static bool Smr_GetBones(SkinnedMeshRenderer __instance, ref Transform[] __result)
  {
    __result = _active?.GetOrCreateSmrState(__instance).Bones ?? Array.Empty<Transform>();
    return false;
  }

  private static bool Smr_SetBones(SkinnedMeshRenderer __instance, Transform[] __0)
  {
    if (_active != null) _active.GetOrCreateSmrState(__instance).Bones = __0 ?? Array.Empty<Transform>();
    return false;
  }

  private static bool Rend_GetSharedMaterials(Renderer __instance, ref Material[] __result)
  {
    if (_active == null) { __result = Array.Empty<Material>(); return false; }
    var state = _active.GetOrCreateSmrState(__instance);
    if (state.SharedMaterials.Length > 0)
    {
      __result = state.SharedMaterials;
      return false;
    }
    var rState = _active.Rendering.GetOrCreateRendererState(__instance);
    __result = !ReferenceEquals(rState.SharedMaterial, null) ? new[] { rState.SharedMaterial } : Array.Empty<Material>();
    return false;
  }

  private static bool Rend_SetSharedMaterials(Renderer __instance, Material[] __0)
  {
    if (_active == null) return false;
    var mats = __0 ?? Array.Empty<Material>();
    _active.GetOrCreateSmrState(__instance).SharedMaterials = mats;
    var rState = _active.Rendering.GetOrCreateRendererState(__instance);
    rState.SharedMaterial = mats.Length > 0 ? mats[0] : null;
    rState.MaterialInstance = rState.SharedMaterial;
    return false;
  }

  private static bool Rend_GetLocalBounds(Renderer __instance, ref Bounds __result)
  {
    __result = _active?.GetOrCreateSmrState(__instance).LocalBounds ?? new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool Rend_SetLocalBounds(Renderer __instance, Bounds __0)
  {
    if (_active != null) _active.GetOrCreateSmrState(__instance).LocalBounds = __0;
    return false;
  }

  private static bool Mf_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    if (_active == null) { __result = null; return false; }
    _active.MeshFilters.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Mf_SetSharedMesh(MeshFilter __instance, Mesh __0)
  {
    if (_active != null) _active.MeshFilters[__instance] = __0;
    return false;
  }

  private static bool Mc_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = _active?.GetOrCreateColliderState(__instance).SharedMesh;
    return false;
  }

  private static bool Mc_SetSharedMesh(MeshCollider __instance, Mesh __0)
  {
    if (_active != null) _active.GetOrCreateColliderState(__instance).SharedMesh = __0;
    return false;
  }

  private static bool Mc_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = _active != null && _active.GetOrCreateColliderState(__instance).Convex;
    return false;
  }

  private static bool Mc_SetConvex(MeshCollider __instance, bool __0)
  {
    if (_active != null) _active.GetOrCreateColliderState(__instance).Convex = __0;
    return false;
  }

  private static bool Col_GetEnabled(Collider __instance, ref bool __result)
  {
    if (_active != null && __instance is MeshCollider mc)
    {
      __result = _active.GetOrCreateColliderState(mc).Enabled;
      return false;
    }
    return true;
  }

  private static bool Col_SetEnabled(Collider __instance, bool __0)
  {
    if (_active != null && __instance is MeshCollider mc)
    {
      _active.GetOrCreateColliderState(mc).Enabled = __0;
      return false;
    }
    return true;
  }

  private static bool HasOurMaterialProperty(Material mat, int propId)
  {
    var active = _active;
    if (active == null) return false;
    var data = active.GetOrCreateMaterialData(mat);
    return data.RegisteredProps.Contains(propId) ||
           data.Ints.ContainsKey(propId) ||
           data.Textures.ContainsKey(propId) ||
           data.TextureOffsets.ContainsKey(propId) ||
           data.TextureScales.ContainsKey(propId);
  }

  private static bool Mat_HasPropertyString(Material __instance, string __0, ref bool __result)
  {
    var propId = Shader.PropertyToID(__0);
    if (HasOurMaterialProperty(__instance, propId))
    {
      __result = true;
      return false;
    }
    var state = _active?.Rendering.GetOrCreateMaterialState(__instance);
    __result = state != null && (state.Colors.ContainsKey(propId) || state.Floats.ContainsKey(propId) || state.Ints.ContainsKey(propId));
    return false;
  }

  private static bool Mat_HasPropertyInt(Material __instance, int __0, ref bool __result)
  {
    if (HasOurMaterialProperty(__instance, __0))
    {
      __result = true;
      return false;
    }
    return true;
  }

  private static bool Mat_SetIntImpl(Material __instance, int __0, int __1)
  {
    var active = _active;
    if (active == null) return true;
    var data = active.GetOrCreateMaterialData(__instance);
    data.Ints[__0] = __1;
    data.RegisteredProps.Add(__0);
    active.Rendering.GetOrCreateMaterialState(__instance).Ints[__0] = __1;
    return false;
  }

  private static bool Mat_GetIntImpl(Material __instance, int __0, ref int __result)
  {
    var active = _active;
    if (active == null) return true;
    __result = active.GetOrCreateMaterialData(__instance).Ints.TryGetValue(__0, out var val) ? val : 0;
    return false;
  }

  private static bool Mat_SetTextureImpl(Material __instance, int __0, Texture __1)
  {
    if (_active == null) return false;
    var data = _active.GetOrCreateMaterialData(__instance);
    data.Textures[__0] = __1;
    data.RegisteredProps.Add(__0);
    return false;
  }

  private static bool Mat_GetTextureImpl(Material __instance, int __0, ref Texture? __result)
  {
    if (_active == null) { __result = null; return false; }
    _active.GetOrCreateMaterialData(__instance).Textures.TryGetValue(__0, out __result);
    return false;
  }

  private static bool Mat_SetTextureOffsetImpl(Material __instance, int __0, Vector2 __1)
  {
    if (_active == null) return false;
    var data = _active.GetOrCreateMaterialData(__instance);
    data.TextureOffsets[__0] = __1;
    data.RegisteredProps.Add(__0);
    return false;
  }

  private static bool Mat_SetTextureScaleImpl(Material __instance, int __0, Vector2 __1)
  {
    if (_active == null) return false;
    var data = _active.GetOrCreateMaterialData(__instance);
    data.TextureScales[__0] = __1;
    data.RegisteredProps.Add(__0);
    return false;
  }

  private static bool Mat_GetTextureScaleAndOffsetImpl(Material __instance, int __0, ref Vector4 __result)
  {
    if (_active == null) { __result = new Vector4(1f, 1f, 0f, 0f); return false; }
    var data = _active.GetOrCreateMaterialData(__instance);
    var scale = data.TextureScales.TryGetValue(__0, out var s) ? s : Vector2.one;
    var offset = data.TextureOffsets.TryGetValue(__0, out var o) ? o : Vector2.zero;
    __result = new Vector4(scale.x, scale.y, offset.x, offset.y);
    return false;
  }

  private static bool Gizmos_SetColor(Color __0)
  {
    if (_active != null) _active.LastGizmoColor = __0;
    return false;
  }

  private static bool Gizmos_SetMatrix(Matrix4x4 __0)
  {
    if (_active != null) _active.LastGizmoMatrix = __0;
    return false;
  }

  private static bool Gizmos_DrawWireCube(Vector3 __0, Vector3 __1)
  {
    if (_active != null) _active.GizmoWireCubeCount++;
    return false;
  }

  private static bool Gizmos_DrawSphere(Vector3 __0, float __1)
  {
    if (_active != null)
    {
      _active.GizmoSphereCount++;
      _active.GizmoSphereCenters.Add(__0);
    }
    return false;
  }

  private static bool Magica_Awake(MagicaCloth __instance)
  {
    EnsureClothData(__instance);
    return false;
  }

  private static bool Magica_DisableAutoBuild(MagicaCloth __instance)
  {
    _active?.AutoBuildDisabledCloths.Add(__instance);
    return false;
  }

  private static bool Magica_IsValid(MagicaCloth __instance, ref bool __result)
  {
    __result = _active != null && _active.ValidCloths.Contains(__instance);
    return false;
  }

  private static bool Magica_BuildAndRun(MagicaCloth __instance, ref bool __result)
  {
    __result = _active?.OnBuildAndRun(__instance) ?? true;
    return false;
  }

  private static bool Magica_AddForce(MagicaCloth __instance, Vector3 __0, float __1, ClothForceMode __2)
  {
    _active?.ForceCalls.Add(new AddForceCall
    {
      Cloth = __instance,
      Direction = __0,
      Velocity = __1,
      Mode = __2
    });
    return false;
  }

  private static bool Magica_GetSerializeData2(MagicaCloth __instance, ref ClothSerializeData2 __result)
  {
    EnsureClothData(__instance);
    __result = (ClothSerializeData2)MagicaSerializeData2Field.GetValue(__instance)!;
    return false;
  }

  private static bool ClothData_Import(ClothSerializeData __instance, ClothSerializeData __0, bool __1)
  {
    var active = _active;
    if (active == null) return false;
    if (active.ThrowOnClothImport)
    {
      throw new InvalidOperationException("Simulated Magica Import failure.");
    }
    if (__0 != null)
    {
      __instance.updateMode = __0.updateMode;
      __instance.clothType = __0.clothType;
      __instance.paintMode = __0.paintMode;
      __instance.meshWriteMode = __0.meshWriteMode;
      __instance.stablizationTimeAfterReset = __0.stablizationTimeAfterReset;
    }
    return false;
  }

  private static bool Go_AddComponentIntercept(Type __0, ref Component? __result)
  {
    if (_active != null && _active.ReturnNullFromAddCloth && __0 == typeof(MagicaCloth))
    {
      __result = null;
      return false;
    }
    return true;
  }

  private static bool Nv_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = _active != null && _active.ValidNetViewIds.Contains(RuntimeHelpers.GetHashCode(__instance));
    return false;
  }

  private static bool Nv_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = _active != null && _active.OwnerNetViewIds.Contains(RuntimeHelpers.GetHashCode(__instance));
    return false;
  }

  private static bool Nv_ClaimOwnership(ZNetView __instance)
  {
    _active?.ClaimOwnershipCalledIds.Add(RuntimeHelpers.GetHashCode(__instance));
    return false;
  }

  private static bool Nv_GetZdo(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool Nv_RegisterActionLong(ZNetView __instance, string __0, Action<long> __1)
  {
    if (_active != null)
    {
      _active.RegisteredRpcs[(RuntimeHelpers.GetHashCode(__instance), __0)] = __1;
    }
    return false;
  }

  private static bool Nv_Unregister(ZNetView __instance, string __0)
  {
    if (_active != null)
    {
      _active.RegisteredRpcs.Remove((RuntimeHelpers.GetHashCode(__instance), __0));
      _active.UnregisteredRpcNames.Add(__0);
    }
    return false;
  }

  private static bool Nv_InvokeRpc(ZNetView __instance, long __0, string __1, object[] __2)
  {
    _active?.RpcInvokes.Add(new RpcInvokeCall
    {
      NetView = __instance,
      TargetId = __0,
      Method = __1,
      Parameters = __2 ?? Array.Empty<object>()
    });
    return false;
  }

  private static bool ZRouted_InvokeRoutedRpc(long __0, ZDOID __1, string __2, object[] __3)
  {
    _active?.RpcInvokes.Add(new RpcInvokeCall
    {
      NetView = null!,
      TargetId = __0,
      Method = __2,
      Parameters = __3 ?? Array.Empty<object>()
    });
    return false;
  }

  private static void Mat_CopyFromSource(Material __0, Material __1)
  {
    var active = _active;
    if (active == null || ReferenceEquals(__0, null) || ReferenceEquals(__1, null)) return;
    var src = active.GetOrCreateMaterialData(__1);
    var dst = active.GetOrCreateMaterialData(__0);
    foreach (var kv in src.Ints) dst.Ints[kv.Key] = kv.Value;
    foreach (var kv in src.Textures) dst.Textures[kv.Key] = kv.Value;
    foreach (var kv in src.TextureOffsets) dst.TextureOffsets[kv.Key] = kv.Value;
    foreach (var kv in src.TextureScales) dst.TextureScales[kv.Key] = kv.Value;
    foreach (var prop in src.RegisteredProps) dst.RegisteredProps.Add(prop);
  }

  private static bool ZdoExtra_SetInt(ZDOID __0, int __1, int __2)
  {
    if (_active != null) _active.ZdoInts[(__0, __1)] = __2;
    return false;
  }

  private static bool ZdoExtra_GetInt(ZDOID __0, int __1, int __2, ref int __result)
  {
    var active = _active;
    if (active == null) { __result = __2; return false; }
    if (active.OnZdoGetIntThrow != null)
    {
      __result = active.OnZdoGetIntThrow(null!, __1);
      return false;
    }
    __result = active.ZdoInts.TryGetValue((__0, __1), out var v) ? v : __2;
    return false;
  }

  private static bool Zdo_SetInt(ZDO __instance, int __0, int __1)
  {
    if (_active != null) _active.ZdoInts[(__instance.m_uid, __0)] = __1;
    return false;
  }

  private static bool Zdo_GetInt(ZDO __instance, int __0, int __1, ref int __result)
  {
    var active = _active;
    if (active == null) { __result = __1; return false; }
    if (active.OnZdoGetIntThrow != null)
    {
      __result = active.OnZdoGetIntThrow(__instance, __0);
      return false;
    }
    __result = active.ZdoInts.TryGetValue((__instance.m_uid, __0), out var v) ? v : __1;
    return false;
  }

  private static bool Zdo_SetFloat(ZDO __instance, int __0, float __1)
  {
    if (_active != null) _active.ZdoFloats[(__instance.m_uid, __0)] = __1;
    return false;
  }

  private static bool Zdo_GetFloat(ZDO __instance, int __0, float __1, ref float __result)
  {
    __result = _active != null && _active.ZdoFloats.TryGetValue((__instance.m_uid, __0), out var v) ? v : __1;
    return false;
  }

  private static bool Zdo_SetBool(ZDO __instance, int __0, bool __1)
  {
    if (_active != null) _active.ZdoBools[(__instance.m_uid, __0)] = __1;
    return false;
  }

  private static bool Zdo_GetBool(ZDO __instance, int __0, bool __1, ref bool __result)
  {
    __result = _active != null && _active.ZdoBools.TryGetValue((__instance.m_uid, __0), out var v) ? v : __1;
    return false;
  }

  private static bool Zdo_SetVec3(ZDO __instance, int __0, Vector3 __1)
  {
    if (_active != null) _active.ZdoVec3s[(__instance.m_uid, __0)] = __1;
    return false;
  }

  private static bool Zdo_GetVec3(ZDO __instance, int __0, Vector3 __1, ref Vector3 __result)
  {
    __result = _active != null && _active.ZdoVec3s.TryGetValue((__instance.m_uid, __0), out var v) ? v : __1;
    return false;
  }

  private static bool Zdo_SetBytes(ZDO __instance, int __0, byte[] __1)
  {
    if (_active != null) _active.ZdoBytes[(__instance.m_uid, __0)] = __1;
    return false;
  }

  private static bool Zdo_GetBytes(ZDO __instance, int __0, byte[] __1, ref byte[] __result)
  {
    __result = _active != null && _active.ZdoBytes.TryGetValue((__instance.m_uid, __0), out var v) ? v : __1;
    return false;
  }

  private static bool ZNet_GetUid(ref long __result)
  {
    __result = _active?.LocalUid ?? 0L;
    return false;
  }

  private static bool ZNetScene_Destroy(GameObject __0)
  {
    var active = _active;
    if (active == null) return false;
    if (active.ThrowOnZNetSceneDestroy)
    {
      throw new InvalidOperationException("Simulated ZNetScene.Destroy failure.");
    }
    active.ZNetSceneDestroyed.Add(__0);
    if (__0 != null)
    {
      UnityEngine.Object.Destroy(__0);
    }
    return false;
  }

  private static bool EnvMan_GetWindForce(ref Vector3 __result)
  {
    __result = _active?.WindForce ?? Vector3.zero;
    return false;
  }

  private static bool WorldGen_GetBiome(Vector3 __0, ref Heightmap.Biome __result)
  {
    __result = _active?.BiomeResolver(__0) ?? Heightmap.Biome.Meadows;
    return false;
  }

  private static bool Mister_InsideMister(Vector3 __0, ref bool __result)
  {
    __result = _active != null && _active.InsideMisterResolver(__0);
    return false;
  }

  private static bool Loc_GetInstance(ref Localization? __result)
  {
    __result = _active?._fakeLocalization;
    return false;
  }

  private static bool Loc_Localize(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool ZdoWatch_GetGameObject(int __0, ref GameObject? __result)
  {
    if (_active != null && _active.ZdoGameObjects.TryGetValue(__0, out var go))
    {
      __result = go;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool EditPanel_ShowPanel(SailComponent __0)
  {
    _active?.EditPanelShownFor.Add(__0);
    return false;
  }

  private static bool CaptureProviderError(string val) { _active?.LoggedErrors.Add(val); return false; }
  private static bool CaptureProviderWarning(string val) { _active?.LoggedWarnings.Add(val); return false; }
  private static bool CaptureProviderDebug(string val) { _active?.LoggedDebug.Add(val); return false; }
  private static bool CaptureJotunnError(object data) { _active?.LoggedErrors.Add(data?.ToString() ?? string.Empty); return false; }
  private static bool CaptureJotunnWarning(object data) { _active?.LoggedWarnings.Add(data?.ToString() ?? string.Empty); return false; }
  private static bool CaptureJotunnInfo(object data) { _active?.LoggedInfo.Add(data?.ToString() ?? string.Empty); return false; }
  private static bool CaptureJotunnDebug(object data) { _active?.LoggedDebug.Add(data?.ToString() ?? string.Empty); return false; }

  private static bool CaptureJotunnLog(BepInEx.Logging.LogLevel __0, BepInEx.BepInPlugin? __1, object __2)
  {
    var active = _active;
    if (active == null) return false;
    var msg = __2?.ToString() ?? string.Empty;
    if (__0.HasFlag(BepInEx.Logging.LogLevel.Error) || __0.HasFlag(BepInEx.Logging.LogLevel.Fatal))
      active.LoggedErrors.Add(msg);
    else if (__0.HasFlag(BepInEx.Logging.LogLevel.Warning))
      active.LoggedWarnings.Add(msg);
    else if (__0.HasFlag(BepInEx.Logging.LogLevel.Info) || __0.HasFlag(BepInEx.Logging.LogLevel.Message))
      active.LoggedInfo.Add(msg);
    else if (__0.HasFlag(BepInEx.Logging.LogLevel.Debug))
      active.LoggedDebug.Add(msg);
    return false;
  }
}

[TestFixture]
[NonParallelizable]
public class SailComponentLifecycleTests
{
  private SailComponentTestHost _host = null!;

  [SetUp]
  public void SetUp()
  {
    _host = new SailComponentTestHost();
    _host.SeedAllVanillaShipPrefabs();
  }

  [TearDown]
  public void TearDown()
  {
    _host.Dispose();
  }

  [Test]
  public void Awake_LogsVersionOnce_RegistersComponent_CachesRefs_AndConfiguresMast()
  {
    CustomTextureGroup.GetOrCreate("Sails");
    var sail1 = _host.CreateSail(withCloth: true, withMast: true, withCollider: true);
    var sail2 = _host.CreateSail(withCloth: false, withMast: true, withCollider: true);

    Assert.Multiple(() =>
    {
      Assert.That(_host.LoggedInfo.Count(m => m.Contains(SailComponent.RuntimeImplementationVersion)), Is.EqualTo(1));
      Assert.That(SailComponent.m_sailComponents, Is.EqualTo(new[] { sail1, sail2 }));
      Assert.That(sail1.m_mesh, Is.Not.Null);
      Assert.That(sail1.m_meshCollider, Is.Not.Null);
      Assert.That(sail1.m_nview, Is.Not.Null);
      Assert.That(sail1.m_sailCloth, Is.Not.Null);
      Assert.That(sail2.m_sailCloth, Is.Not.Null);
      Assert.That(_host.AutoBuildDisabledCloths, Does.Contain(sail1.m_sailCloth));
      Assert.That(_host.AutoBuildDisabledCloths, Does.Contain(sail2.m_sailCloth));

      var mast1 = sail1.GetComponent<MastComponent>();
      Assert.That(mast1.m_allowSailRotation, Is.False);
      Assert.That(mast1.m_sailCloth, Is.SameAs(sail1.m_sailCloth));
      Assert.That(mast1.m_customSailComponent, Is.SameAs(sail1));
    });
  }

  [Test]
  public void Awake_WithoutSkinnedMeshRenderer_LogsErrorAndLeavesClothNull()
  {
    var sail = _host.CreateSail(withRenderer: false, withCloth: false);

    Assert.That(sail.m_sailCloth, Is.Null);
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("no SkinnedMeshRenderer")), Is.True);
  }

  [Test]
  public void EnsureSailCloth_WhenAddComponentReturnsNull_LogsErrorAndReturnsFalse()
  {
    var sail = _host.CreateSail(withCloth: false, runAwakeAndEnable: false);
    sail.m_mesh = sail.GetComponent<SkinnedMeshRenderer>();
    _host.ReturnNullFromAddCloth = true;

    var ok = (bool)SailComponentTestHost.InvokePrivate(sail, "EnsureSailCloth")!;

    Assert.That(ok, Is.False);
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("Unable to create MagicaCloth")), Is.True);
  }

  [Test]
  public void CaptureAndCreateReplacementCloth_ImportsParametersAndHandlesExceptions()
  {
    var sail = _host.CreateSail();
    var sourceCloth = sail.m_sailCloth;
    sourceCloth.SerializeData.stablizationTimeAfterReset = 0.77f;

    var snapshot = (ClothSerializeData)SailComponentTestHost.InvokePrivate(sail, "CaptureSailClothParameterSnapshot", sourceCloth)!;
    Assert.That(snapshot.stablizationTimeAfterReset, Is.EqualTo(0.77f).Within(0.001f));

    // From null source falls back to vanilla viking ship prefab
    var vanillaSnap = (ClothSerializeData)SailComponentTestHost.InvokePrivate(sail, "CaptureSailClothParameterSnapshot", new object?[] { null })!;
    Assert.That(vanillaSnap.stablizationTimeAfterReset, Is.EqualTo(0.25f).Within(0.001f));

    // Exception during capture logs warning and returns defaults
    _host.ThrowOnClothImport = true;
    var failedSnap = (ClothSerializeData)SailComponentTestHost.InvokePrivate(sail, "CaptureSailClothParameterSnapshot", sourceCloth)!;
    Assert.That(failedSnap, Is.Not.Null);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Unable to snapshot")), Is.True);

    // Replacement with exception logs warning
    var replFail = (MagicaCloth?)SailComponentTestHost.InvokePrivate(sail, "CreateReplacementSailCloth", snapshot);
    Assert.That(replFail, Is.Not.Null);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Unable to import")), Is.True);

    // Replacement with null snapshot imports vanilla
    _host.ThrowOnClothImport = false;
    var replVanilla = (MagicaCloth?)SailComponentTestHost.InvokePrivate(sail, "CreateReplacementSailCloth", new object?[] { null });
    Assert.That(replVanilla, Is.Not.Null);
    Assert.That(replVanilla!.SerializeData.stablizationTimeAfterReset, Is.EqualTo(0.25f).Within(0.001f));

    // Missing vikingShipPrefab / Ship / cloth returns gracefully
    LoadValheimAssets.vikingShipPrefab = null!;
    SailComponentTestHost.InvokePrivate(sail, "TryImportVanillaSailClothParameters", new ClothSerializeData());
    SailComponentTestHost.InvokePrivate(sail, "TryImportVanillaSailClothParameters", new object?[] { null });
    LoadValheimAssets.vikingShipPrefab = new GameObject("NoShip");
    SailComponentTestHost.InvokePrivate(sail, "TryImportVanillaSailClothParameters", new ClothSerializeData());

    // Null return from AddComponent
    _host.ReturnNullFromAddCloth = true;
    var nullRepl = (MagicaCloth?)SailComponentTestHost.InvokePrivate(sail, "CreateReplacementSailCloth", snapshot);
    Assert.That(nullRepl, Is.Null);
  }

  [Test]
  public void ProcessSailClothRebuildQueue_BuildsValidSail_CompletesSuccessfully_AndAppliesWind()
  {
    _host.EnableEnvMan(new Vector3(0f, 0f, 10f));
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    sail.m_windMultiplier = 5f;

    sail.CreateSailMesh();
    // Advance one frame so ProcessSailClothRebuildQueue yields and calls BuildAndRun()
    _host.Unity.StepFrame(0.02f, 1);

    var cloth = sail.m_sailCloth;
    Assert.That(cloth, Is.Not.Null);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_clothBuildInProgress"), Is.True);
    Assert.That(sail.m_mesh.sharedMesh, Is.Not.Null);
    Assert.That(sail.m_mesh.updateWhenOffscreen, Is.True);
    Assert.That(cloth.SerializeData.updateMode, Is.EqualTo(ClothUpdateMode.UnityPhysics));
    Assert.That(cloth.SerializeData.clothType, Is.EqualTo(ClothProcess.ClothType.MeshCloth));
    Assert.That(cloth.SerializeData.paintMode, Is.EqualTo(ClothSerializeData.PaintMode.Manual));
    Assert.That(cloth.SerializeData.meshWriteMode, Is.EqualTo(ClothMeshWriteMode.PositionAndNormalTangent));
    Assert.That(cloth.SerializeData.sourceRenderers, Does.Contain(sail.m_mesh));
    Assert.That(cloth.GetSerializeData2().vertexAttributeList, Has.Count.EqualTo(1));

    // Wind must NOT be injected while build is still in flight
    _host.ValidCloths.Add(cloth);
    sail.UpdateSailClothWind();
    Assert.That(_host.ForceCalls, Is.Empty);

    // Complete async build
    cloth.OnBuildComplete!.Invoke(cloth, true);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_clothBuildInProgress"), Is.False);
    Assert.That(sail.GetComponent<MastComponent>().m_sailCloth, Is.SameAs(cloth));

    // Now wind applies properly
    sail.UpdateSailClothWind();
    Assert.That(_host.ForceCalls, Has.Count.EqualTo(1));
    Assert.That(_host.ForceCalls[0].Direction, Is.EqualTo(Vector3.forward));
    Assert.That(_host.ForceCalls[0].Velocity, Is.EqualTo(50f * 0.02f).Within(0.01f));
    Assert.That(_host.ForceCalls[0].Mode, Is.EqualTo(ClothForceMode.VelocityAddWithoutDepth));

    // Zero wind skips AddForce
    _host.ForceCalls.Clear();
    _host.WindForce = Vector3.zero;
    sail.UpdateSailClothWind();
    Assert.That(_host.ForceCalls, Is.Empty);
  }

  [Test]
  public void ProcessSailClothRebuildQueue_ReplacesValidOldCloth_AndHandlesSupersededAndFailedBuilds()
  {
    var sail = _host.CreateSail();
    var oldCloth = sail.m_sailCloth;
    _host.ValidCloths.Add(oldCloth);
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);

    sail.CreateSailMesh();
    // First step destroys oldCloth and yields for teardown
    _host.Unity.StepFrame(0.02f, 1);
    Assert.That(oldCloth == null, Is.True);

    // Queue a newer geometry during teardown yield -> supersedes previous rebuild
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    sail.CreateSailMesh();
    _host.Unity.StepFrame(0.02f, 1);
    _host.Unity.StepFrame(0.02f, 1);

    var newCloth = sail.m_sailCloth;
    Assert.That(newCloth, Is.Not.Null);
    Assert.That(newCloth, Is.Not.SameAs(oldCloth));

    // Queue another geometry during post-configure yield -> destroys intermediate cloth
    sail.m_sailCorners = new List<Vector3>
    {
      new Vector3(2f, 2f, 0f),
      new Vector3(2f, 0f, 0f),
      new Vector3(-2f, 0f, 0f),
      new Vector3(-2f, 2f, 0f)
    };
    _host.OnBuildAndRun = _ => false;
    SailComponentTestHost.SetPrivateField(sail, "_clothBuildInProgress", false);
    sail.CreateSailMesh();
    _host.AdvanceFrames(6, 0.02f);

    Assert.That(_host.LoggedErrors.Any(e => e.Contains("BuildAndRun could not start")), Is.True);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_clothBuildInProgress"), Is.False);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_hasActiveClothBuildState"), Is.False);
    Assert.That(sail.m_sailCloth == null, Is.True);
  }

  [Test]
  public void ProcessSailClothRebuildQueue_WhenBuildStartsWithSupersededMeshDuringPostConfigureYield_RebuildsNewest()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);

    sail.CreateSailMesh();
    // After configure, before BuildAndRun, queue triangle sail
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    sail.CreateSailMesh();

    _host.AdvanceFrames(5, 0.02f);
    Assert.That(sail.m_sailCloth, Is.Not.Null);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_hasActiveClothBuildState"), Is.True);
  }

  [Test]
  public void ProcessSailClothRebuildQueue_WhenReplacementCannotBeCreated_LogsErrorAndClearsState()
  {
    var sail = _host.CreateSail();
    _host.ValidCloths.Add(sail.m_sailCloth);
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);

    _host.ReturnNullFromAddCloth = true;
    sail.CreateSailMesh();
    _host.AdvanceFrames(3, 0.02f);

    Assert.That(_host.LoggedErrors.Any(e => e.Contains("Unable to create MagicaCloth")), Is.True);
    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_hasRebuildClothBuildState"), Is.False);
  }

  [Test]
  public void ProcessSailClothRebuildQueue_WhenDeactivatedMidYield_AbortsCleanly()
  {
    var sail = _host.CreateSail();
    _host.ValidCloths.Add(sail.m_sailCloth);
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);

    sail.CreateSailMesh();
    // Deactivate before teardown yield completes
    sail.gameObject.SetActive(false);
    _host.AdvanceFrames(3, 0.02f);

    Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_clothBuildInProgress"), Is.False);
  }

  [Test]
  public void OnSailClothBuildComplete_HandlesFailureAndIgnoresStaleCallbacks()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    sail.CreateSailMesh();
    _host.Unity.StepFrame(0.02f, 1);

    var cloth = sail.m_sailCloth;
    var staleEvent = cloth.OnBuildComplete!;

    // Failure destroys cloth and clears mast reference
    staleEvent.Invoke(cloth, false);
    Assert.Multiple(() =>
    {
      Assert.That(_host.LoggedErrors.Any(e => e.Contains("asynchronous build failed")), Is.True);
      Assert.That(sail.m_sailCloth == null, Is.True);
      Assert.That(sail.GetComponent<MastComponent>().m_sailCloth == null, Is.True);
      Assert.That(SailComponentTestHost.GetPrivateField<bool>(sail, "_hasActiveClothBuildState"), Is.False);
    });

    // Stale callback on destroyed cloth is ignored
    _host.ClearLogs();
    staleEvent.Invoke(cloth, false);
    Assert.That(_host.LoggedErrors, Is.Empty);
  }

  [Test]
  public void FixedUpdate_ProcessesPendingRebuild_AndTogglesFogFadeRestore()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    PrefabConfig.Graphics_AllowSailsFadeInFog.Value = false;

    // Previously faded sail must restore back to 1f when fog fade is disabled
    sail.m_mistAlpha = 0.4f;
    sail.FixedUpdate();
    Assert.That(sail.m_mistAlpha, Is.EqualTo(1f).Within(0.001f));

    // When fog fade enabled without player, stays intact
    PrefabConfig.Graphics_AllowSailsFadeInFog.Value = true;
    sail.m_mistAlpha = 0.6f;
    sail.FixedUpdate();
    Assert.That(sail.m_mistAlpha, Is.EqualTo(0.6f).Within(0.001f));

    // Queue pending mesh manually and verify FixedUpdate starts rebuild routine
    var mesh = new Mesh();
    SailComponentTestHost.SetPrivateField(sail, "_pendingSailMesh", mesh);
    SailComponentTestHost.SetPrivateField(sail, "_hasPendingClothBuildState", true);
    SailComponentTestHost.SetPrivateField(sail, "_clothBuildInProgress", false);
    sail.FixedUpdate();

    Assert.That(SailComponentTestHost.GetPrivateField<CoroutineHandle>(sail, "_clothRebuildRoutine").IsRunning, Is.True);
  }

  [Test]
  public void UpdateSailClothWind_GuardsAgainstMissingDependencies()
  {
    var sail = _host.CreateSail();
    sail.UpdateSailClothWind(); // no active state
    Assert.That(_host.ForceCalls, Is.Empty);

    SailComponentTestHost.SetPrivateField(sail, "_hasActiveClothBuildState", true);
    sail.UpdateSailClothWind(); // no EnvMan.instance
    Assert.That(_host.ForceCalls, Is.Empty);

    _host.EnableEnvMan(Vector3.forward * 5f);
    sail.UpdateSailClothWind(); // cloth not valid
    Assert.That(_host.ForceCalls, Is.Empty);
  }

  [Test]
  public void OnDisable_StopsRoutines_ReleasesPendingMeshes_PreservesGeneratedMesh_AndUnregistersRpc()
  {
    var sail = _host.CreateSail();
    var generated = new Mesh();
    var pending = new Mesh();
    var rebuild = new Mesh();
    SailComponentTestHost.SetPrivateField(sail, "_generatedSailMesh", generated);
    SailComponentTestHost.SetPrivateField(sail, "_pendingSailMesh", pending);
    SailComponentTestHost.SetPrivateField(sail, "_rebuildSailMesh", rebuild);
    SailComponentTestHost.SetPrivateField(sail, "_hasPendingClothBuildState", true);
    SailComponentTestHost.SetPrivateField(sail, "_hasRebuildClothBuildState", true);
    sail.RegisterRPC();

    sail.OnDisable();

    Assert.Multiple(() =>
    {
      Assert.That(pending == null, Is.True);
      Assert.That(rebuild == null, Is.True);
      Assert.That(generated != null, Is.True);
      Assert.That(sail.hasRegisteredRPC, Is.False);
      Assert.That(_host.UnregisteredRpcNames, Does.Contain(nameof(SailComponent.RPC_SyncSailData)));
    });
  }

  [Test]
  public void OnDestroy_ReleasesAllOwnedResources_ClearsMatchingMastRefs_AndRemovesFromStaticList()
  {
    var sail = _host.CreateSail();
    var mast = sail.GetComponent<MastComponent>();
    var generated = new Mesh();
    var collision = new Mesh();
    var pending = new Mesh();
    var furlMesh = new Mesh();
    var variantMat = _host.CreateMaterial("VariantMat");
    var backMat = _host.CreateMaterial("BackMat");

    SailComponentTestHost.SetPrivateField(sail, "_generatedSailMesh", generated);
    SailComponentTestHost.SetPrivateField(sail, "_generatedCollisionMesh", collision);
    SailComponentTestHost.SetPrivateField(sail, "_pendingSailMesh", pending);
    SailComponentTestHost.SetPrivateField(sail, "_furlRollMesh", furlMesh);
    SailComponentTestHost.SetPrivateField(sail, "_variantSailMaterial", variantMat);
    SailComponentTestHost.SetPrivateField(sail, "_backSailMaterial", backMat);

    sail.OnDestroy();

    Assert.Multiple(() =>
    {
      Assert.That(generated == null, Is.True);
      Assert.That(collision == null, Is.True);
      Assert.That(pending == null, Is.True);
      Assert.That(furlMesh == null, Is.True);
      Assert.That(variantMat == null, Is.True);
      Assert.That(backMat == null, Is.True);
      Assert.That(mast.m_sailCloth == null, Is.True);
      Assert.That(mast.m_customSailComponent == null, Is.True);
      Assert.That(SailComponent.m_sailComponents, Does.Not.Contain(sail));
    });
  }

  [Test]
  public void DestroySelfOnError_UsesZNetScene_FallsBackToLocalDestroy_AndRecoversOnException()
  {
    // 1. Prefers ZNetScene.instance.Destroy
    _host.EnableZNetScene();
    var sail1 = _host.CreateSail();
    SailComponentTestHost.InvokePrivate(sail1, "DestroySelfOnError");
    Assert.That(_host.ZNetSceneDestroyed, Does.Contain(sail1.gameObject));

    // 2. Exception in ZNetScene.Destroy falls back to local Destroy
    _host.ThrowOnZNetSceneDestroy = true;
    var sail2 = _host.CreateSail();
    SailComponentTestHost.InvokePrivate(sail2, "DestroySelfOnError");
    Assert.That(sail2 == null, Is.True);

    // 3. No ZNetScene calls local Destroy
    _host.ThrowOnZNetSceneDestroy = false;
    var znsField = typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    znsField.SetValue(null, null);
    var sail3 = _host.CreateSail();
    SailComponentTestHost.InvokePrivate(sail3, "DestroySelfOnError");
    Assert.That(sail3 == null, Is.True);
  }

  [Test]
  public void OnDrawGizmos_DrawsWireCubeAndSpherePerCorner()
  {
    var sail = _host.CreateSail();
    sail.transform.position = new Vector3(10f, 0f, 5f);
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);

    SailComponentTestHost.InvokePrivate(sail, "OnDrawGizmos");

    Assert.Multiple(() =>
    {
      Assert.That(_host.LastGizmoColor, Is.EqualTo(Color.green));
      Assert.That(_host.GizmoWireCubeCount, Is.EqualTo(1));
      Assert.That(_host.GizmoSphereCount, Is.EqualTo(3));
      Assert.That(_host.GizmoSphereCenters[0], Is.EqualTo(sail.transform.position + SailComponentTestHost.TriangleCorners[0]));
    });
  }

  [Test]
  public void SetSailMastSetting_UpdatesFlagsAndMastComponent()
  {
    var sail = _host.CreateSail();
    var mast = sail.GetComponent<MastComponent>();

    sail.SetSailMastSetting(SailComponent.SailFlags.DisableCloth, true);
    Assert.That(sail.m_sailFlags.HasFlag(SailComponent.SailFlags.DisableCloth), Is.True);
    Assert.That(mast.m_disableCloth, Is.True);
    Assert.That(sail.m_sailCloth.enabled, Is.False);

    sail.SetSailMastSetting(SailComponent.SailFlags.DisableCloth, false);
    Assert.That(sail.m_sailFlags.HasFlag(SailComponent.SailFlags.DisableCloth), Is.False);
    Assert.That(mast.m_disableCloth, Is.False);
    Assert.That(sail.m_sailCloth.enabled, Is.True);

    sail.SetSailMastSetting(SailComponent.SailFlags.AllowSailShrinking, true);
    Assert.That(mast.m_allowSailShrinking, Is.True);
    sail.SetSailMastSetting(SailComponent.SailFlags.AllowSailShrinking, false);
    Assert.That(mast.m_allowSailShrinking, Is.False);

    sail.SetSailMastSetting(SailComponent.SailFlags.AllowSailRotation, true);
    Assert.That(mast.m_allowSailRotation, Is.False);
    Assert.That(_host.LoggedInfo.Any(m => m.Contains("AllowSailRotation not supported")), Is.True);

    sail.SetSailMastSetting(SailComponent.SailFlags.None, true);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("does not exist in SailFlags")), Is.True);

    // Without mast component is a no-op
    var noMast = _host.CreateSail(withMast: false);
    noMast.SetSailMastSetting(SailComponent.SailFlags.DisableCloth, true);
    Assert.That(noMast.m_sailFlags, Is.EqualTo(SailComponent.SailFlags.None));
  }

  [Test]
  public void InteractTryEditHoverUseItemAndEditHooks_BehaveAsContracted()
  {
    // Non-owner claims ownership and does NOT open panel
    var nonOwner = _host.CreateSail(nviewOwner: false);
    Assert.Multiple(() =>
    {
      Assert.That(nonOwner.GetHoverName(), Is.EqualTo(string.Empty));
      Assert.That(nonOwner.GetHoverOffset(), Is.EqualTo(0f));
      Assert.That(nonOwner.UseItem(null!, null!), Is.False);
      Assert.That(nonOwner.GetHoverText(), Does.Contain("$mb_sail_edit"));
      Assert.That(nonOwner.Interact(null!, false, false), Is.True);
      Assert.That(_host.ClaimOwnershipCalledIds, Does.Contain(RuntimeHelpers.GetHashCode(nonOwner.m_nview!)));
      Assert.That(_host.EditPanelShownFor, Is.Empty);
    });

    // Owner opens panel
    var owner = _host.CreateSail(nviewOwner: true);
    owner.Interact(null!, false, false);
    Assert.That(_host.EditPanelShownFor, Is.EqualTo(new[] { owner }));

    // TryEdit with null m_editPanel returns cleanly
    typeof(SailComponent).GetField("m_editPanel", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
    owner.TryEdit();
    Assert.That(_host.EditPanelShownFor, Has.Count.EqualTo(1));

    // StartEdit / EndEdit hooks (internal on SailComponent; invoked via reflection because GenerateAssemblyInfo=false omits InternalsVisibleTo)
    typeof(SailComponent).GetMethod("StartEdit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null);
    Assert.DoesNotThrow(() => typeof(SailComponent).GetMethod("EndEdit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null));
  }

  [Test]
  public void Initialize_WhenUninitialized_WaitsForZdoThenRegistersAndLoads()
  {
    var zdo = _host.CreateZdo();
    var sail = _host.CreateSail(zdo: zdo, runAwakeAndEnable: false);
    sail.gameObject.SetActive(true); // NUnity runs Awake() and OnEnable() -> Initialize()

    Assert.That(sail.hasRegisteredRPC, Is.False);
    var waitRoutine = SailComponentTestHost.GetPrivateField<CoroutineHandle>(sail, "_waitForInitRoutine");
    Assert.That(waitRoutine.IsRunning, Is.True);

    // Populate ZDO so WaitForInitialization unblocks on next FixedUpdate + 1 extra FixedUpdate
    _host.ZdoBools[(zdo.m_uid, SailComponent.HasInitializedHash)] = true;
    _host.ZdoInts[(zdo.m_uid, SailComponent.m_sailCornersCountHash)] = 3;
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner1Hash)] = SailComponentTestHost.TriangleCorners[0];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner2Hash)] = SailComponentTestHost.TriangleCorners[1];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner3Hash)] = SailComponentTestHost.TriangleCorners[2];

    _host.Unity.StepFixedUpdate(0.02f);
    _host.Unity.StepFixedUpdate(0.02f);
    _host.Unity.StepFixedUpdate(0.02f);

    Assert.That(sail.hasRegisteredRPC, Is.True);
    Assert.That(sail.m_sailCorners, Has.Count.EqualTo(3));
  }
}
