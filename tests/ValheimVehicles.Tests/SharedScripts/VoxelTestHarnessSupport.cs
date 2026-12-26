using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVehicles.Tests.SharedScripts;

/// <summary>
/// Shared headless Harmony stubs for Unity Terrain, Texture2D, Mesh, MeshFilter,
/// GameObject.CreatePrimitive, Camera.main, and Random.Range used by VoxelGeneration tests.
/// Runs real production VoxelGeneration components without mocking domain logic.
/// </summary>
internal sealed class VoxelTestHarnessSupport : IDisposable
{
  private sealed class RefEqComparer<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEqComparer<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  public sealed class TerrainDataState
  {
    public int HeightmapResolution;
    public Vector3 Size;
    public float[,]? Heights;
    public TerrainLayer[]? Layers;
  }

  public sealed class TerrainLayerState
  {
    public Texture2D? DiffuseTexture;
    public Vector2 TileSize;
    public Vector2 TileOffset;
  }

  public sealed class MeshState
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public Vector2[] UVs = Array.Empty<Vector2>();
    public IndexFormat IndexFormat = IndexFormat.UInt16;
    public int RecalculateNormalsCount;
    public int RecalculateBoundsCount;
  }

  public sealed class TextureState
  {
    public int Width;
    public int Height;
    public int PixelWrites;
    public bool Applied;
  }

  private static VoxelTestHarnessSupport? _active;
  private readonly Harmony _harmony;

  public readonly Dictionary<TerrainData, TerrainDataState> TerrainDatas = new(RefEqComparer<TerrainData>.Instance);
  public readonly Dictionary<Terrain, TerrainData?> TerrainToData = new(RefEqComparer<Terrain>.Instance);
  public readonly Dictionary<TerrainLayer, TerrainLayerState> TerrainLayers = new(RefEqComparer<TerrainLayer>.Instance);
  public readonly Dictionary<Mesh, MeshState> Meshes = new(RefEqComparer<Mesh>.Instance);
  public readonly Dictionary<MeshFilter, Mesh?> MeshFilters = new(RefEqComparer<MeshFilter>.Instance);
  public readonly Dictionary<Texture2D, TextureState> Textures = new(RefEqComparer<Texture2D>.Instance);

  public Camera? MainCamera;
  public bool CreateTerrainWithoutComponent;
  public int CreateTerrainGameObjectCalls;
  public int NextRandomRangeInt = 4242;
  public int RandomRangeCalls;

  public VoxelTestHarnessSupport(string idSuffix)
  {
    _harmony = new Harmony($"com.valheimvehicles.tests.voxel.{idSuffix}.{Guid.NewGuid():N}");
    _active = this;
    ApplyPatches();
  }

  public void Dispose()
  {
    _harmony.UnpatchAll(_harmony.Id);
    if (ReferenceEquals(_active, this))
    {
      _active = null;
    }
    TerrainDatas.Clear();
    TerrainToData.Clear();
    TerrainLayers.Clear();
    Meshes.Clear();
    MeshFilters.Clear();
    Textures.Clear();
  }

  public TerrainDataState GetOrCreateTerrainData(TerrainData data)
  {
    if (!TerrainDatas.TryGetValue(data, out var state))
    {
      state = new TerrainDataState();
      TerrainDatas[data] = state;
    }
    return state;
  }

  public TerrainLayerState GetOrCreateTerrainLayer(TerrainLayer layer)
  {
    if (!TerrainLayers.TryGetValue(layer, out var state))
    {
      state = new TerrainLayerState();
      TerrainLayers[layer] = state;
    }
    return state;
  }

  public MeshState GetOrCreateMesh(Mesh mesh)
  {
    if (!Meshes.TryGetValue(mesh, out var state))
    {
      state = new MeshState();
      Meshes[mesh] = state;
    }
    return state;
  }

  public TextureState GetOrCreateTexture(Texture2D tex)
  {
    if (!Textures.TryGetValue(tex, out var state))
    {
      state = new TextureState();
      Textures[tex] = state;
    }
    return state;
  }

  private void ApplyPatches()
  {
    // Camera.main
    PatchStrip(AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)), nameof(Camera_GetMain));

    // Random.Range(int, int)
    PatchStrip(
      AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) }),
      nameof(Random_RangeInt));

    // GameObject.CreatePrimitive
    PatchStrip(
      AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }),
      nameof(GO_CreatePrimitive));

    // Terrain
    PatchStrip(
      AccessTools.Method(typeof(Terrain), nameof(Terrain.CreateTerrainGameObject), new[] { typeof(TerrainData) }),
      nameof(Terrain_CreateTerrainGameObject));
    PatchStrip(AccessTools.PropertyGetter(typeof(Terrain), nameof(Terrain.terrainData)), nameof(Terrain_GetData));
    PatchStrip(AccessTools.PropertySetter(typeof(Terrain), nameof(Terrain.terrainData)), nameof(Terrain_SetData));

    // TerrainData
    PatchStrip(AccessTools.Constructor(typeof(TerrainData)), nameof(NoOp));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainData), nameof(TerrainData.heightmapResolution)), nameof(TD_GetRes));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainData), nameof(TerrainData.heightmapResolution)), nameof(TD_SetRes));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainData), nameof(TerrainData.size)), nameof(TD_GetSize));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainData), nameof(TerrainData.size)), nameof(TD_SetSize));
    PatchStrip(
      AccessTools.Method(typeof(TerrainData), nameof(TerrainData.SetHeights), new[] { typeof(int), typeof(int), typeof(float[,]) }),
      nameof(TD_SetHeights));
    PatchStrip(
      AccessTools.Method(typeof(TerrainData), nameof(TerrainData.GetHeights), new[] { typeof(int), typeof(int), typeof(int), typeof(int) }),
      nameof(TD_GetHeights));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainData), nameof(TerrainData.terrainLayers)), nameof(TD_GetLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainData), nameof(TerrainData.terrainLayers)), nameof(TD_SetLayers));

    // TerrainLayer
    PatchStrip(AccessTools.Constructor(typeof(TerrainLayer)), nameof(NoOp));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainLayer), nameof(TerrainLayer.diffuseTexture)), nameof(TL_GetDiffuse));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainLayer), nameof(TerrainLayer.diffuseTexture)), nameof(TL_SetDiffuse));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainLayer), nameof(TerrainLayer.tileSize)), nameof(TL_GetTileSize));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainLayer), nameof(TerrainLayer.tileSize)), nameof(TL_SetTileSize));
    PatchStrip(AccessTools.PropertyGetter(typeof(TerrainLayer), nameof(TerrainLayer.tileOffset)), nameof(TL_GetTileOffset));
    PatchStrip(AccessTools.PropertySetter(typeof(TerrainLayer), nameof(TerrainLayer.tileOffset)), nameof(TL_SetTileOffset));

    // Texture2D
    PatchStrip(AccessTools.Constructor(typeof(Texture2D), new[] { typeof(int), typeof(int) }), nameof(Tex_Ctor));
    PatchStrip(
      AccessTools.Method(typeof(Texture2D), nameof(Texture2D.SetPixel), new[] { typeof(int), typeof(int), typeof(Color) }),
      nameof(Tex_SetPixel));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.Apply), Type.EmptyTypes), nameof(Tex_Apply));

    // Mesh
    PatchStrip(AccessTools.Constructor(typeof(Mesh)), nameof(NoOp));
    PatchStrip(AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) }), nameof(NoOp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVerticesProp));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVerticesProp));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_GetUv));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_SetUv));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_GetIndexFormat));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_SetIndexFormat));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.GetVertices), new[] { typeof(List<Vector3>) }), nameof(Mesh_GetVerticesList));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetVertices), new[] { typeof(List<Vector3>) }), nameof(Mesh_SetVerticesList));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(List<int>), typeof(int) }), nameof(Mesh_SetTrianglesList));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(Mesh_RecalculateNormals));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));

    // MeshFilter
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MF_GetMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MF_SetMesh));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MF_GetMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MF_SetMesh));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Expected target method for prefix '{prefixName}' to exist.");
    _harmony.Patch(
      target!,
      prefix: new HarmonyMethod(typeof(VoxelTestHarnessSupport), prefixName) { priority = Priority.First },
      transpiler: new HarmonyMethod(typeof(VoxelTestHarnessSupport), nameof(StripOriginalBody)));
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

  private static bool Camera_GetMain(ref Camera? __result)
  {
    __result = _active?.MainCamera;
    return false;
  }

  private static bool Random_RangeInt(int minInclusive, int maxExclusive, ref int __result)
  {
    if (_active != null)
    {
      _active.RandomRangeCalls++;
      __result = _active.NextRandomRangeInt;
    }
    else
    {
      __result = minInclusive;
    }
    return false;
  }

  private static bool GO_CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject($"Primitive_{type}");
    var mf = go.AddComponent<MeshFilter>();
    var mesh = new Mesh
    {
      vertices = new[]
      {
        new Vector3(-0.5f, -0.5f, -0.5f),
        new Vector3(0.5f, -0.5f, -0.5f),
        new Vector3(0.5f, 0.5f, -0.5f),
        new Vector3(-0.5f, 0.5f, -0.5f),
        new Vector3(-0.5f, -0.5f, 0.5f),
        new Vector3(0.5f, -0.5f, 0.5f),
        new Vector3(0.5f, 0.5f, 0.5f),
        new Vector3(-0.5f, 0.5f, 0.5f)
      },
      triangles = new[] { 0, 1, 2, 0, 2, 3 }
    };
    mf.sharedMesh = mesh;
    __result = go;
    return false;
  }

  private static bool Terrain_CreateTerrainGameObject(TerrainData assignTerrain, ref GameObject __result)
  {
    var go = new GameObject("GeneratedTerrain");
    if (_active != null)
    {
      _active.CreateTerrainGameObjectCalls++;
      if (!_active.CreateTerrainWithoutComponent)
      {
        var terrain = go.AddComponent<Terrain>();
        _active.TerrainToData[terrain] = assignTerrain;
      }
    }
    __result = go;
    return false;
  }

  private static bool Terrain_GetData(Terrain __instance, ref TerrainData? __result)
  {
    __result = _active != null && _active.TerrainToData.TryGetValue(__instance, out var data) ? data : null;
    return false;
  }

  private static bool Terrain_SetData(Terrain __instance, TerrainData value)
  {
    if (_active != null) _active.TerrainToData[__instance] = value;
    return false;
  }

  private static bool TD_GetRes(TerrainData __instance, ref int __result)
  {
    __result = _active != null ? _active.GetOrCreateTerrainData(__instance).HeightmapResolution : 0;
    return false;
  }

  private static bool TD_SetRes(TerrainData __instance, int value)
  {
    if (_active != null) _active.GetOrCreateTerrainData(__instance).HeightmapResolution = value;
    return false;
  }

  private static bool TD_GetSize(TerrainData __instance, ref Vector3 __result)
  {
    __result = _active != null ? _active.GetOrCreateTerrainData(__instance).Size : Vector3.zero;
    return false;
  }

  private static bool TD_SetSize(TerrainData __instance, Vector3 value)
  {
    if (_active != null) _active.GetOrCreateTerrainData(__instance).Size = value;
    return false;
  }

  private static bool TD_SetHeights(TerrainData __instance, int xBase, int yBase, float[,] heights)
  {
    if (_active != null) _active.GetOrCreateTerrainData(__instance).Heights = heights;
    return false;
  }

  private static bool TD_GetHeights(TerrainData __instance, int xBase, int yBase, int width, int height, ref float[,] __result)
  {
    if (_active != null && _active.GetOrCreateTerrainData(__instance).Heights is { } stored)
    {
      __result = stored;
      return false;
    }
    __result = new float[height, width];
    return false;
  }

  private static bool TD_GetLayers(TerrainData __instance, ref TerrainLayer[] __result)
  {
    __result = _active != null && _active.GetOrCreateTerrainData(__instance).Layers is { } layers
      ? layers
      : Array.Empty<TerrainLayer>();
    return false;
  }

  private static bool TD_SetLayers(TerrainData __instance, TerrainLayer[] value)
  {
    if (_active != null) _active.GetOrCreateTerrainData(__instance).Layers = value;
    return false;
  }

  private static bool TL_GetDiffuse(TerrainLayer __instance, ref Texture2D? __result)
  {
    __result = _active != null ? _active.GetOrCreateTerrainLayer(__instance).DiffuseTexture : null;
    return false;
  }

  private static bool TL_SetDiffuse(TerrainLayer __instance, Texture2D value)
  {
    if (_active != null) _active.GetOrCreateTerrainLayer(__instance).DiffuseTexture = value;
    return false;
  }

  private static bool TL_GetTileSize(TerrainLayer __instance, ref Vector2 __result)
  {
    __result = _active != null ? _active.GetOrCreateTerrainLayer(__instance).TileSize : Vector2.zero;
    return false;
  }

  private static bool TL_SetTileSize(TerrainLayer __instance, Vector2 value)
  {
    if (_active != null) _active.GetOrCreateTerrainLayer(__instance).TileSize = value;
    return false;
  }

  private static bool TL_GetTileOffset(TerrainLayer __instance, ref Vector2 __result)
  {
    __result = _active != null ? _active.GetOrCreateTerrainLayer(__instance).TileOffset : Vector2.zero;
    return false;
  }

  private static bool TL_SetTileOffset(TerrainLayer __instance, Vector2 value)
  {
    if (_active != null) _active.GetOrCreateTerrainLayer(__instance).TileOffset = value;
    return false;
  }

  private static bool Tex_Ctor(Texture2D __instance, int width, int height)
  {
    if (_active != null)
    {
      var state = _active.GetOrCreateTexture(__instance);
      state.Width = width;
      state.Height = height;
    }
    return false;
  }

  private static bool Tex_SetPixel(Texture2D __instance, int x, int y, Color color)
  {
    if (_active != null) _active.GetOrCreateTexture(__instance).PixelWrites++;
    return false;
  }

  private static bool Tex_Apply(Texture2D __instance)
  {
    if (_active != null) _active.GetOrCreateTexture(__instance).Applied = true;
    return false;
  }

  private static bool Mesh_GetVerticesProp(Mesh __instance, ref Vector3[] __result)
  {
    __result = _active != null ? _active.GetOrCreateMesh(__instance).Vertices : Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_SetVerticesProp(Mesh __instance, Vector3[] value)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).Vertices = value ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    __result = _active != null ? _active.GetOrCreateMesh(__instance).Triangles : Array.Empty<int>();
    return false;
  }

  private static bool Mesh_SetTriangles(Mesh __instance, int[] value)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).Triangles = value ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_GetUv(Mesh __instance, ref Vector2[] __result)
  {
    __result = _active != null ? _active.GetOrCreateMesh(__instance).UVs : Array.Empty<Vector2>();
    return false;
  }

  private static bool Mesh_SetUv(Mesh __instance, Vector2[] value)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).UVs = value ?? Array.Empty<Vector2>();
    return false;
  }

  private static bool Mesh_GetIndexFormat(Mesh __instance, ref IndexFormat __result)
  {
    __result = _active != null ? _active.GetOrCreateMesh(__instance).IndexFormat : IndexFormat.UInt16;
    return false;
  }

  private static bool Mesh_SetIndexFormat(Mesh __instance, IndexFormat value)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).IndexFormat = value;
    return false;
  }

  private static bool Mesh_GetVerticesList(Mesh __instance, List<Vector3> vertices)
  {
    vertices.Clear();
    if (_active != null) vertices.AddRange(_active.GetOrCreateMesh(__instance).Vertices);
    return false;
  }

  private static bool Mesh_SetVerticesList(Mesh __instance, List<Vector3> inVertices)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).Vertices = inVertices.ToArray();
    return false;
  }

  private static bool Mesh_SetTrianglesList(Mesh __instance, List<int> triangles, int submesh)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).Triangles = triangles.ToArray();
    return false;
  }

  private static bool Mesh_RecalculateNormals(Mesh __instance)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).RecalculateNormalsCount++;
    return false;
  }

  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    if (_active != null) _active.GetOrCreateMesh(__instance).RecalculateBoundsCount++;
    return false;
  }

  private static bool MF_GetMesh(MeshFilter __instance, ref Mesh? __result)
  {
    __result = _active != null && _active.MeshFilters.TryGetValue(__instance, out var mesh) ? mesh : null;
    return false;
  }

  private static bool MF_SetMesh(MeshFilter __instance, Mesh value)
  {
    if (_active != null) _active.MeshFilters[__instance] = value;
    return false;
  }
}
