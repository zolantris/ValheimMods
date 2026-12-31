using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace NUnity;

/// <summary>
/// Headless rendering module for <see cref="UnityTestHarness"/> providing in-memory
/// backing state for <see cref="Shader"/>, <see cref="Material"/>, <see cref="Renderer"/>,
/// <see cref="LineRenderer"/>, and <see cref="LayerMask"/>.
/// </summary>
public sealed class UnityRenderingHarnessModule : IUnityHarnessModule
{
    public sealed class MaterialState
    {
        public Shader? Shader;
        public int RenderQueue = 2000;
        public readonly Dictionary<int, Color> Colors = new();
        public readonly Dictionary<int, float> Floats = new();
        public readonly Dictionary<int, int> Ints = new();
    }

    public sealed class RendererState
    {
        public bool Enabled = true;
        public Material? SharedMaterial;
        public Material? MaterialInstance;
        public Material[]? SharedMaterials;
        public ShadowCastingMode ShadowCastingMode = ShadowCastingMode.On;
        public bool ReceiveShadows = true;
        public int SortingOrder;
        public Bounds Bounds = new(Vector3.zero, Vector3.one);
    }

    public sealed class LineRendererState
    {
        public readonly List<Vector3> Positions = new() { Vector3.zero, Vector3.zero };
        public float StartWidth = 1f;
        public float EndWidth = 1f;
        public float WidthMultiplier = 1f;
        public Color StartColor = Color.white;
        public Color EndColor = Color.white;
        public bool UseWorldSpace = true;
        public bool Loop;
        public LineTextureMode TextureMode = LineTextureMode.Stretch;
    }

    private static UnityRenderingHarnessModule? _active;
    private static bool _patched;

    private readonly Dictionary<string, Shader> _shadersByName = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> _propertyIds = new(StringComparer.Ordinal);
    private static int _nextPropertyId = 1000;

    private readonly Dictionary<Material, MaterialState> _materials = new(RefComparer<Material>.Instance);
    private readonly Dictionary<Renderer, RendererState> _renderers = new(RefComparer<Renderer>.Instance);
    private readonly Dictionary<LineRenderer, LineRendererState> _lineRenderers = new(RefComparer<LineRenderer>.Instance);
    private readonly Dictionary<string, int> _layerNameToIndex = new(StringComparer.Ordinal);

    private UnityObjectRegistry? _registry;

    public UnityRenderingHarnessModule()
    {
        RegisterDefaultLayers();
    }

    private void RegisterDefaultLayers()
    {
        _layerNameToIndex["Default"] = 0;
        _layerNameToIndex["TransparentFX"] = 1;
        _layerNameToIndex["Ignore Raycast"] = 2;
        _layerNameToIndex["Water"] = 4;
        _layerNameToIndex["UI"] = 5;
        _layerNameToIndex["character"] = 9;
        _layerNameToIndex["piece"] = 10;
        _layerNameToIndex["terrain"] = 11;
        _layerNameToIndex["static_solid"] = 12;
        _layerNameToIndex["item"] = 13;
        _layerNameToIndex["Default_small"] = 14;
        _layerNameToIndex["character_net"] = 15;
        _layerNameToIndex["vehicle"] = 29;
    }

    public void SetLayerMapping(string layerName, int layerIndex)
    {
        if (string.IsNullOrEmpty(layerName)) return;
        _layerNameToIndex[layerName] = layerIndex;
    }

    public MaterialState GetOrCreateMaterialState(Material mat)
    {
        if (!_materials.TryGetValue(mat, out var state))
        {
            state = new MaterialState();
            _materials[mat] = state;
        }
        return state;
    }

    public RendererState GetOrCreateRendererState(Renderer renderer)
    {
        if (!_renderers.TryGetValue(renderer, out var state))
        {
            state = new RendererState();
            _renderers[renderer] = state;
        }
        return state;
    }

    public LineRendererState GetOrCreateLineRendererState(LineRenderer lr)
    {
        if (!_lineRenderers.TryGetValue(lr, out var state))
        {
            state = new LineRendererState();
            _lineRenderers[lr] = state;
        }
        return state;
    }

    private static int GetOrCreatePropertyId(string name)
    {
        if (!_propertyIds.TryGetValue(name, out var id))
        {
            id = _nextPropertyId++;
            _propertyIds[name] = id;
        }
        return id;
    }

    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
        _registry = registry;
        _active = this;

        var findMethod = AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) });
        var info = findMethod != null ? Harmony.GetPatchInfo(findMethod) : null;
        if (_patched && info != null && info.Prefixes.Count > 0)
        {
            return;
        }
        _patched = true;

        // Shader
        PatchStrip(harmony, findMethod, nameof(Shader_Find));
        PatchStrip(harmony, AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }), nameof(Shader_PropertyToID));

        // LayerMask
        PatchStrip(harmony, AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }), nameof(LayerMask_NameToLayer));

        // Material
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "CreateWithShader", new[] { typeof(Material), typeof(Shader) }), nameof(Mat_CreateWithShader));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(Mat_CreateWithMaterial));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "CreateWithString", new[] { typeof(Material), typeof(string) }), nameof(Mat_CreateWithString));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Material), nameof(Material.shader)), nameof(Mat_GetShader));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Material), nameof(Material.shader)), nameof(Mat_SetShader));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(Mat_GetColorProp));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(Mat_SetColorProp));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(Mat_GetRenderQueue));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(Mat_SetRenderQueue));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "SetColorImpl", new[] { typeof(int), typeof(Color) }), nameof(Mat_SetColorImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "GetColorImpl", new[] { typeof(int) }), nameof(Mat_GetColorImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "SetFloatImpl", new[] { typeof(int), typeof(float) }), nameof(Mat_SetFloatImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "GetFloatImpl", new[] { typeof(int) }), nameof(Mat_GetFloatImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "SetIntImpl", new[] { typeof(int), typeof(int) }), nameof(Mat_SetIntImpl));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(int) }), nameof(Mat_HasProperty));
        PatchStrip(harmony, AccessTools.Method(typeof(Material), "HasPropertyImpl", new[] { typeof(int) }), nameof(Mat_HasPropertyImpl));

        // Renderer
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Rend_GetEnabled));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Rend_SetEnabled));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(Rend_GetMaterial));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(Rend_SetMaterial));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Rend_GetSharedMaterial));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Rend_SetMaterial));
        PatchStrip(harmony, AccessTools.Method(typeof(Renderer), "GetMaterial"), nameof(Rend_GetMaterial));
        PatchStrip(harmony, AccessTools.Method(typeof(Renderer), "SetMaterial", new[] { typeof(Material) }), nameof(Rend_SetMaterial));
        PatchStrip(harmony, AccessTools.Method(typeof(Renderer), "GetSharedMaterial"), nameof(Rend_GetSharedMaterial));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(Rend_GetShadowCastingMode));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(Rend_SetShadowCastingMode));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(Rend_GetReceiveShadows));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(Rend_SetReceiveShadows));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), nameof(Rend_GetSortingOrder));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), nameof(Rend_SetSortingOrder));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.bounds)), nameof(Rend_GetBounds));

        // LineRenderer
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(LR_GetPositionCount));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(LR_SetPositionCount));
        PatchStrip(harmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }), nameof(LR_SetPosition));
        PatchStrip(harmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }), nameof(LR_SetPositions));
        PatchStrip(harmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.GetPositions), new[] { typeof(Vector3[]) }), nameof(LR_GetPositions));
        PatchStrip(harmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.GetPosition), new[] { typeof(int) }), nameof(LR_GetPosition));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startWidth)), nameof(LR_GetStartWidth));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startWidth)), nameof(LR_SetStartWidth));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endWidth)), nameof(LR_GetEndWidth));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endWidth)), nameof(LR_SetEndWidth));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LR_GetWidthMultiplier));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LR_SetWidthMultiplier));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), nameof(LR_GetStartColor));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), nameof(LR_SetStartColor));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), nameof(LR_GetEndColor));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), nameof(LR_SetEndColor));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LR_GetUseWorldSpace));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(LR_SetUseWorldSpace));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), nameof(LR_GetLoop));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), nameof(LR_SetLoop));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(LR_GetTextureMode));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(LR_SetTextureMode));
    }

    public void Reset()
    {
        _shadersByName.Clear();
        _materials.Clear();
        _renderers.Clear();
        _lineRenderers.Clear();
        _layerNameToIndex.Clear();
        RegisterDefaultLayers();
        _registry = null;
        if (ReferenceEquals(_active, this))
        {
            _active = null;
        }
    }

    private static void PatchStrip(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null) return;
        try
        {
            harmony.Patch(
                target,
                prefix: new HarmonyMethod(typeof(UnityRenderingHarnessModule), prefixName),
                transpiler: new HarmonyMethod(typeof(UnityRenderingHarnessModule), nameof(StripOriginalBody)));
        }
        catch
        {
            // Some Unity versions inline or differ in internal helper names; ignore missing optional hooks.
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

    private static bool Shader_Find(string name, ref Shader? __result)
    {
        var active = _active;
        if (active == null || string.IsNullOrEmpty(name))
        {
            __result = null;
            return false;
        }
        if (!active._shadersByName.TryGetValue(name, out var shader))
        {
            shader = (Shader)FormatterServices.GetUninitializedObject(typeof(Shader));
            active._registry?.SetName(shader, name);
            active._shadersByName[name] = shader;
        }
        __result = shader;
        return false;
    }

    private static bool Shader_PropertyToID(string name, ref int __result)
    {
        var active = _active;
        __result = name != null ? GetOrCreatePropertyId(name) : 0;
        return false;
    }

    private static bool LayerMask_NameToLayer(string layerName, ref int __result)
    {
        var active = _active;
        if (active != null && layerName != null && active._layerNameToIndex.TryGetValue(layerName, out var idx))
        {
            __result = idx;
            return false;
        }
        __result = -1;
        return false;
    }

    private static bool Mat_CreateWithShader(Material self, Shader shader)
    {
        var active = _active;
        if (active != null)
        {
            var state = active.GetOrCreateMaterialState(self);
            state.Shader = shader;
            state.Colors[GetOrCreatePropertyId("_Color")] = Color.white;
        }
        return false;
    }

    private static bool Mat_CreateWithMaterial(Material self, Material source)
    {
        var active = _active;
        if (active != null)
        {
            var dst = active.GetOrCreateMaterialState(self);
            if (!ReferenceEquals(source, null))
            {
                var src = active.GetOrCreateMaterialState(source);
                dst.Shader = src.Shader;
                dst.RenderQueue = src.RenderQueue;
                foreach (var kv in src.Colors) dst.Colors[kv.Key] = kv.Value;
                foreach (var kv in src.Floats) dst.Floats[kv.Key] = kv.Value;
                foreach (var kv in src.Ints) dst.Ints[kv.Key] = kv.Value;
            }
        }
        return false;
    }

    private static bool Mat_CreateWithString(Material self, string contents)
    {
        _active?.GetOrCreateMaterialState(self);
        return false;
    }

    private static bool Mat_GetShader(Material __instance, ref Shader? __result)
    {
        __result = _active != null ? _active.GetOrCreateMaterialState(__instance).Shader : null;
        return false;
    }

    private static bool Mat_SetShader(Material __instance, Shader value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).Shader = value;
        return false;
    }

    private static int ColorKey => _active != null ? GetOrCreatePropertyId("_Color") : 0;

    private static bool Mat_GetColorProp(Material __instance, ref Color __result)
    {
        var active = _active;
        if (active != null && active.GetOrCreateMaterialState(__instance).Colors.TryGetValue(ColorKey, out var c))
        {
            __result = c;
            return false;
        }
        __result = Color.white;
        return false;
    }

    private static bool Mat_SetColorProp(Material __instance, Color value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).Colors[ColorKey] = value;
        return false;
    }

    private static bool Mat_GetRenderQueue(Material __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateMaterialState(__instance).RenderQueue : 2000;
        return false;
    }

    private static bool Mat_SetRenderQueue(Material __instance, int value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).RenderQueue = value;
        return false;
    }

    private static bool Mat_SetColorImpl(Material __instance, int name, Color value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).Colors[name] = value;
        return false;
    }

    private static bool Mat_GetColorImpl(Material __instance, int name, ref Color __result)
    {
        if (_active != null && _active.GetOrCreateMaterialState(__instance).Colors.TryGetValue(name, out var c))
        {
            __result = c;
            return false;
        }
        __result = Color.clear;
        return false;
    }

    private static bool Mat_SetFloatImpl(Material __instance, int name, float value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).Floats[name] = value;
        return false;
    }

    private static bool Mat_GetFloatImpl(Material __instance, int name, ref float __result)
    {
        if (_active != null && _active.GetOrCreateMaterialState(__instance).Floats.TryGetValue(name, out var f))
        {
            __result = f;
            return false;
        }
        __result = 0f;
        return false;
    }

    private static bool Mat_SetIntImpl(Material __instance, int name, int value)
    {
        if (_active != null) _active.GetOrCreateMaterialState(__instance).Ints[name] = value;
        return false;
    }

    private static bool Mat_HasProperty(Material __instance, int nameID, ref bool __result)
    {
        return Mat_HasPropertyImpl(__instance, nameID, ref __result);
    }

    private static bool Mat_HasPropertyImpl(Material __instance, int name, ref bool __result)
    {
        if (_active == null) { __result = false; return false; }
        var state = _active.GetOrCreateMaterialState(__instance);
        __result = state.Colors.ContainsKey(name) || state.Floats.ContainsKey(name) || state.Ints.ContainsKey(name);
        return false;
    }

    private static bool Rend_GetEnabled(Renderer __instance, ref bool __result)
    {
        __result = _active != null && _active.GetOrCreateRendererState(__instance).Enabled;
        return false;
    }

    private static bool Rend_SetEnabled(Renderer __instance, bool value)
    {
        if (_active != null) _active.GetOrCreateRendererState(__instance).Enabled = value;
        return false;
    }

    private static bool Rend_GetMaterial(Renderer __instance, ref Material? __result)
    {
        var active = _active;
        if (active == null) { __result = null; return false; }
        var state = active.GetOrCreateRendererState(__instance);
        if (ReferenceEquals(state.MaterialInstance, null))
        {
            state.MaterialInstance = !ReferenceEquals(state.SharedMaterial, null)
                ? state.SharedMaterial
                : (Material)FormatterServices.GetUninitializedObject(typeof(Material));
        }
        __result = state.MaterialInstance;
        return false;
    }

    private static bool Rend_SetMaterial(Renderer __instance, Material value)
    {
        if (_active != null)
        {
            var state = _active.GetOrCreateRendererState(__instance);
            state.MaterialInstance = value;
            state.SharedMaterial = value;
        }
        return false;
    }

    private static bool Rend_GetSharedMaterial(Renderer __instance, ref Material? __result)
    {
        var active = _active;
        if (active == null) { __result = null; return false; }
        var state = active.GetOrCreateRendererState(__instance);
        __result = !ReferenceEquals(state.SharedMaterial, null) ? state.SharedMaterial : state.MaterialInstance;
        return false;
    }

    private static bool Rend_GetShadowCastingMode(Renderer __instance, ref ShadowCastingMode __result)
    {
        __result = _active != null ? _active.GetOrCreateRendererState(__instance).ShadowCastingMode : ShadowCastingMode.On;
        return false;
    }

    private static bool Rend_SetShadowCastingMode(Renderer __instance, ShadowCastingMode value)
    {
        if (_active != null) _active.GetOrCreateRendererState(__instance).ShadowCastingMode = value;
        return false;
    }

    private static bool Rend_GetReceiveShadows(Renderer __instance, ref bool __result)
    {
        __result = _active != null && _active.GetOrCreateRendererState(__instance).ReceiveShadows;
        return false;
    }

    private static bool Rend_SetReceiveShadows(Renderer __instance, bool value)
    {
        if (_active != null) _active.GetOrCreateRendererState(__instance).ReceiveShadows = value;
        return false;
    }

    private static bool Rend_GetSortingOrder(Renderer __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateRendererState(__instance).SortingOrder : 0;
        return false;
    }

    private static bool Rend_SetSortingOrder(Renderer __instance, int value)
    {
        if (_active != null) _active.GetOrCreateRendererState(__instance).SortingOrder = value;
        return false;
    }

    private static bool Rend_GetBounds(Renderer __instance, ref Bounds __result)
    {
        __result = _active != null ? _active.GetOrCreateRendererState(__instance).Bounds : new Bounds(Vector3.zero, Vector3.zero);
        return false;
    }

    private static bool LR_GetPositionCount(LineRenderer __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).Positions.Count : 0;
        return false;
    }

    private static bool LR_SetPositionCount(LineRenderer __instance, int value)
    {
        if (_active == null) return false;
        var list = _active.GetOrCreateLineRendererState(__instance).Positions;
        var count = Math.Max(0, value);
        while (list.Count < count) list.Add(Vector3.zero);
        while (list.Count > count) list.RemoveAt(list.Count - 1);
        return false;
    }

    private static bool LR_SetPosition(LineRenderer __instance, int index, Vector3 position)
    {
        if (_active == null || index < 0) return false;
        var list = _active.GetOrCreateLineRendererState(__instance).Positions;
        while (list.Count <= index) list.Add(Vector3.zero);
        list[index] = position;
        return false;
    }

    private static bool LR_SetPositions(LineRenderer __instance, Vector3[] positions)
    {
        if (_active == null || positions == null) return false;
        var list = _active.GetOrCreateLineRendererState(__instance).Positions;
        var copyCount = Math.Min(list.Count, positions.Length);
        for (var i = 0; i < copyCount; i++)
        {
            list[i] = positions[i];
        }

        return false;
    }

    private static bool LR_GetPositions(LineRenderer __instance, Vector3[] positions, ref int __result)
    {
        if (_active == null || positions == null) { __result = 0; return false; }
        var list = _active.GetOrCreateLineRendererState(__instance).Positions;
        var copyCount = Math.Min(list.Count, positions.Length);
        for (var i = 0; i < copyCount; i++)
        {
            positions[i] = list[i];
        }

        __result = copyCount;
        return false;
    }

    private static bool LR_GetPosition(LineRenderer __instance, int index, ref Vector3 __result)
    {
        if (_active == null || index < 0) { __result = Vector3.zero; return false; }
        var list = _active.GetOrCreateLineRendererState(__instance).Positions;
        __result = index < list.Count ? list[index] : Vector3.zero;
        return false;
    }

    private static bool LR_GetStartWidth(LineRenderer __instance, ref float __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).StartWidth : 0f;
        return false;
    }

    private static bool LR_SetStartWidth(LineRenderer __instance, float value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).StartWidth = value;
        return false;
    }

    private static bool LR_GetEndWidth(LineRenderer __instance, ref float __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).EndWidth : 0f;
        return false;
    }

    private static bool LR_SetEndWidth(LineRenderer __instance, float value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).EndWidth = value;
        return false;
    }

    private static bool LR_GetWidthMultiplier(LineRenderer __instance, ref float __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).WidthMultiplier : 1f;
        return false;
    }

    private static bool LR_SetWidthMultiplier(LineRenderer __instance, float value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).WidthMultiplier = value;
        return false;
    }

    private static bool LR_GetStartColor(LineRenderer __instance, ref Color __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).StartColor : Color.white;
        return false;
    }

    private static bool LR_SetStartColor(LineRenderer __instance, Color value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).StartColor = value;
        return false;
    }

    private static bool LR_GetEndColor(LineRenderer __instance, ref Color __result)
    {
        __result = _active != null ? _active.GetOrCreateLineRendererState(__instance).EndColor : Color.white;
        return false;
    }

    private static bool LR_SetEndColor(LineRenderer __instance, Color value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).EndColor = value;
        return false;
    }

    private static bool LR_GetUseWorldSpace(LineRenderer __instance, ref bool __result)
    {
        __result = _active != null && _active.GetOrCreateLineRendererState(__instance).UseWorldSpace;
        return false;
    }

    private static bool LR_SetUseWorldSpace(LineRenderer __instance, bool value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).UseWorldSpace = value;
        return false;
    }

    private static bool LR_GetLoop(LineRenderer __instance, ref bool __result)
    {
        __result = _active != null && _active.GetOrCreateLineRendererState(__instance).Loop;
        return false;
    }

    private static bool LR_SetLoop(LineRenderer __instance, bool value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).Loop = value;
        return false;
    }

    private static bool LR_GetTextureMode(LineRenderer __instance, ref LineTextureMode __result)
    {
        __result = _active != null
            ? _active.GetOrCreateLineRendererState(__instance).TextureMode
            : LineTextureMode.Stretch;
        return false;
    }

    private static bool LR_SetTextureMode(LineRenderer __instance, LineTextureMode value)
    {
        if (_active != null) _active.GetOrCreateLineRendererState(__instance).TextureMode = value;
        return false;
    }
}
