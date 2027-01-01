using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Opt-in headless mesh &amp; <see cref="MaterialPropertyBlock"/> module for <see cref="UnityTestHarness"/>.
/// Provides in-memory backing state for <see cref="Mesh"/>, <see cref="MeshFilter"/>,
/// <see cref="MaterialPropertyBlock"/>, and <see cref="Renderer.SetPropertyBlock(MaterialPropertyBlock)"/>
/// without interfering with tests that install their own specialized mesh/property-block mocks.
/// </summary>
public sealed class UnityMeshHarnessModule : IUnityHarnessModule
{
    public sealed class MeshState
    {
        public Vector3[] Vertices = Array.Empty<Vector3>();
        public int[] Triangles = Array.Empty<int>();
        public Vector3[] Normals = Array.Empty<Vector3>();
        public Vector2[] Uvs = Array.Empty<Vector2>();
        public Bounds Bounds = new(Vector3.zero, Vector3.zero);
    }

    public sealed class MeshFilterState
    {
        public Mesh? SharedMesh;
    }

    public sealed class MaterialPropertyBlockState
    {
        public readonly Dictionary<int, Color> Colors = new();
        public readonly Dictionary<int, float> Floats = new();
        public readonly Dictionary<int, Vector4> Vectors = new();
    }

    private static UnityMeshHarnessModule? _active;
    private static bool _patched;

    private readonly Dictionary<Mesh, MeshState> _meshes = new(RefComparer<Mesh>.Instance);
    private readonly Dictionary<MeshFilter, MeshFilterState> _meshFilters = new(RefComparer<MeshFilter>.Instance);
    private readonly Dictionary<MaterialPropertyBlock, MaterialPropertyBlockState> _propertyBlocks = new(RefComparer<MaterialPropertyBlock>.Instance);
    private readonly Dictionary<Renderer, MaterialPropertyBlock?> _rendererPropertyBlocks = new(RefComparer<Renderer>.Instance);

    private UnityObjectRegistry? _registry;

    public MeshState GetOrCreateMeshState(Mesh mesh)
    {
        if (!_meshes.TryGetValue(mesh, out var state))
        {
            state = new MeshState();
            _meshes[mesh] = state;
        }
        return state;
    }

    public MeshFilterState GetOrCreateMeshFilterState(MeshFilter mf)
    {
        if (!_meshFilters.TryGetValue(mf, out var state))
        {
            state = new MeshFilterState();
            _meshFilters[mf] = state;
        }
        return state;
    }

    public MaterialPropertyBlockState GetOrCreatePropertyBlockState(MaterialPropertyBlock block)
    {
        if (!_propertyBlocks.TryGetValue(block, out var state))
        {
            state = new MaterialPropertyBlockState();
            _propertyBlocks[block] = state;
        }
        return state;
    }

    public MaterialPropertyBlock? GetAssignedPropertyBlock(Renderer renderer)
    {
        return _rendererPropertyBlocks.TryGetValue(renderer, out var block) ? block : null;
    }

    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
        _registry = registry;
        _active = this;

        var createMethod = AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) });
        var info = createMethod != null ? Harmony.GetPatchInfo(createMethod) : null;
        if (_patched && info != null && info.Prefixes.Count > 0)
        {
            return;
        }
        _patched = true;

        PatchStrip(harmony, createMethod, nameof(Mesh_InternalCreate));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), "canAccess"), nameof(Mesh_GetCanAccess));
        PatchStrip(harmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), Type.EmptyTypes), nameof(Mesh_Clear));
        PatchStrip(harmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), new[] { typeof(bool) }), nameof(Mesh_ClearBool));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVertices));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_SetNormals));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_GetUv));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.uv)), nameof(Mesh_SetUv));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
        PatchStrip(harmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));

        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MF_GetSharedMesh));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MF_SetSharedMesh));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MF_GetSharedMesh));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MF_SetSharedMesh));

        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), "CreateImpl", Type.EmptyTypes), nameof(MPB_CreateImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), "DestroyImpl", new[] { typeof(IntPtr) }), nameof(MPB_DestroyImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.Clear), Type.EmptyTypes), nameof(MPB_Clear));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(MPB_SetColorId));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.GetColor), new[] { typeof(int) }), nameof(MPB_GetColorId));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(MPB_SetFloatId));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.GetFloat), new[] { typeof(int) }), nameof(MPB_GetFloatId));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }), nameof(MPB_SetVectorId));
        PatchStrip(harmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.GetVector), new[] { typeof(int) }), nameof(MPB_GetVectorId));
        PatchStrip(harmony, AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(Renderer_SetPropertyBlock));
    }

    public void Reset()
    {
        _meshes.Clear();
        _meshFilters.Clear();
        _propertyBlocks.Clear();
        _rendererPropertyBlocks.Clear();
        _registry = null;
        if (ReferenceEquals(_active, this))
        {
            _active = null;
        }
    }

    private static void PatchStrip(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null) return;
        harmony.Patch(
            target,
            prefix: new HarmonyMethod(typeof(UnityMeshHarnessModule), prefixName),
            transpiler: new HarmonyMethod(typeof(UnityMeshHarnessModule), nameof(StripOriginalBody)));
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

    private static bool Mesh_InternalCreate(Mesh mono)
    {
        if (_active == null) return true;
        _active._registry?.SetName(mono, string.Empty);
        _active.GetOrCreateMeshState(mono);
        return false;
    }

    private static bool Mesh_GetCanAccess(ref bool __result)
    {
        if (_active == null) return true;
        __result = true;
        return false;
    }

    private static bool Mesh_Clear(Mesh __instance)
    {
        if (_active == null) return true;
        var s = _active.GetOrCreateMeshState(__instance);
        s.Vertices = Array.Empty<Vector3>();
        s.Triangles = Array.Empty<int>();
        s.Normals = Array.Empty<Vector3>();
        s.Uvs = Array.Empty<Vector2>();
        s.Bounds = new Bounds(Vector3.zero, Vector3.zero);
        return false;
    }

    private static bool Mesh_ClearBool(Mesh __instance, bool keepVertexLayout) => Mesh_Clear(__instance);

    private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshState(__instance).Vertices;
        return false;
    }

    private static bool Mesh_SetVertices(Mesh __instance, Vector3[] value)
    {
        if (_active == null) return true;
        _active.GetOrCreateMeshState(__instance).Vertices = value ?? Array.Empty<Vector3>();
        return false;
    }

    private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshState(__instance).Triangles;
        return false;
    }

    private static bool Mesh_SetTriangles(Mesh __instance, int[] value)
    {
        if (_active == null) return true;
        _active.GetOrCreateMeshState(__instance).Triangles = value ?? Array.Empty<int>();
        return false;
    }

    private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshState(__instance).Normals;
        return false;
    }

    private static bool Mesh_SetNormals(Mesh __instance, Vector3[] value)
    {
        if (_active == null) return true;
        _active.GetOrCreateMeshState(__instance).Normals = value ?? Array.Empty<Vector3>();
        return false;
    }

    private static bool Mesh_GetUv(Mesh __instance, ref Vector2[] __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshState(__instance).Uvs;
        return false;
    }

    private static bool Mesh_SetUv(Mesh __instance, Vector2[] value)
    {
        if (_active == null) return true;
        _active.GetOrCreateMeshState(__instance).Uvs = value ?? Array.Empty<Vector2>();
        return false;
    }

    private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshState(__instance).Bounds;
        return false;
    }

    private static bool Mesh_RecalculateBounds(Mesh __instance)
    {
        if (_active == null) return true;
        var s = _active.GetOrCreateMeshState(__instance);
        if (s.Vertices.Length == 0)
        {
            s.Bounds = new Bounds(Vector3.zero, Vector3.zero);
        }
        else
        {
            var b = new Bounds(s.Vertices[0], Vector3.zero);
            for (var i = 1; i < s.Vertices.Length; i++) b.Encapsulate(s.Vertices[i]);
            s.Bounds = b;
        }
        return false;
    }

    private static bool MF_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreateMeshFilterState(__instance).SharedMesh;
        return false;
    }

    private static bool MF_SetSharedMesh(MeshFilter __instance, Mesh? value)
    {
        if (_active == null) return true;
        _active.GetOrCreateMeshFilterState(__instance).SharedMesh = value;
        return false;
    }

    private static bool MPB_CreateImpl(ref IntPtr __result)
    {
        if (_active == null) return true;
        __result = new IntPtr(1);
        return false;
    }

    private static bool MPB_DestroyImpl(IntPtr mpb) => _active == null;

    private static bool MPB_Clear(MaterialPropertyBlock __instance)
    {
        if (_active == null) return true;
        var s = _active.GetOrCreatePropertyBlockState(__instance);
        s.Colors.Clear();
        s.Floats.Clear();
        s.Vectors.Clear();
        return false;
    }

    private static bool MPB_SetColorId(MaterialPropertyBlock __instance, int nameID, Color value)
    {
        if (_active == null) return true;
        _active.GetOrCreatePropertyBlockState(__instance).Colors[nameID] = value;
        return false;
    }

    private static bool MPB_GetColorId(MaterialPropertyBlock __instance, int nameID, ref Color __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreatePropertyBlockState(__instance).Colors.TryGetValue(nameID, out var c)
            ? c
            : Color.clear;
        return false;
    }

    private static bool MPB_SetFloatId(MaterialPropertyBlock __instance, int nameID, float value)
    {
        if (_active == null) return true;
        _active.GetOrCreatePropertyBlockState(__instance).Floats[nameID] = value;
        return false;
    }

    private static bool MPB_GetFloatId(MaterialPropertyBlock __instance, int nameID, ref float __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreatePropertyBlockState(__instance).Floats.TryGetValue(nameID, out var f)
            ? f
            : 0f;
        return false;
    }

    private static bool MPB_SetVectorId(MaterialPropertyBlock __instance, int nameID, Vector4 value)
    {
        if (_active == null) return true;
        _active.GetOrCreatePropertyBlockState(__instance).Vectors[nameID] = value;
        return false;
    }

    private static bool MPB_GetVectorId(MaterialPropertyBlock __instance, int nameID, ref Vector4 __result)
    {
        if (_active == null) return true;
        __result = _active.GetOrCreatePropertyBlockState(__instance).Vectors.TryGetValue(nameID, out var v)
            ? v
            : Vector4.zero;
        return false;
    }

    private static bool Renderer_SetPropertyBlock(Renderer __instance, MaterialPropertyBlock? properties)
    {
        if (_active == null) return true;
        _active._rendererPropertyBlocks[__instance] = properties;
        return false;
    }
}
