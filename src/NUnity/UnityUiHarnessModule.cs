using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Headless uGUI / RectTransform module for <see cref="UnityTestHarness"/>.
/// Upgrades GameObjects to <see cref="RectTransform"/> when UI components are added,
/// tracks layout geometry (<c>anchorMin</c>, <c>anchorMax</c>, <c>pivot</c>,
/// <c>anchoredPosition</c>, <c>sizeDelta</c>, <c>rect</c>), sibling ordering,
/// <see cref="Screen"/> dimensions, and <see cref="Time.unscaledTime"/>.
/// </summary>
public sealed class UnityUiHarnessModule : IUnityHarnessModule
{
    public sealed class RectState
    {
        public Vector2 AnchorMin = new(0.5f, 0.5f);
        public Vector2 AnchorMax = new(0.5f, 0.5f);
        public Vector2 Pivot = new(0.5f, 0.5f);
        public Vector2 AnchoredPosition = Vector2.zero;
        public Vector2 SizeDelta = Vector2.zero;
        public bool SendChildDimensionsChange;
    }

    public sealed class RectOffsetState
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    private static UnityUiHarnessModule? _active;
    private static bool _patched;

    private readonly Dictionary<RectTransform, RectState> _rects = new(RefComparer<RectTransform>.Instance);
    private readonly Dictionary<RectOffset, RectOffsetState> _rectOffsets = new(RefComparer<RectOffset>.Instance);
    private readonly Dictionary<object, Color> _canvasColors = new(RefComparer<object>.Instance);
    private UnityObjectRegistry? _registry;

    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;

    public RectState GetOrCreateRectState(RectTransform rectTransform)
    {
        if (!_rects.TryGetValue(rectTransform, out var state))
        {
            state = new RectState();
            _rects[rectTransform] = state;
        }
        return state;
    }

    public RectOffsetState GetOrCreateRectOffsetState(RectOffset offset)
    {
        if (!_rectOffsets.TryGetValue(offset, out var state))
        {
            state = new RectOffsetState();
            _rectOffsets[offset] = state;
        }
        return state;
    }

    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
        _registry = registry;
        _active = this;

        var anchorGetter = AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.anchorMin));
        var existingInfo = anchorGetter != null ? Harmony.GetPatchInfo(anchorGetter) : null;
        if (_patched && existingInfo != null && existingInfo.Prefixes.Count > 0)
        {
            return;
        }
        _patched = true;

        var addComponentCore = AccessTools.Method(typeof(UnityHarmonyPatches), "AddComponentCore", new[] { typeof(GameObject), typeof(Type) });
        if (addComponentCore != null)
        {
            harmony.Patch(
                addComponentCore,
                prefix: new HarmonyMethod(typeof(UnityUiHarnessModule), nameof(AddComponentCore_Prefix)));
        }

        PatchStrip(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.GetSiblingIndex)), nameof(Tr_GetSiblingIndex));
        PatchStrip(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.SetSiblingIndex), new[] { typeof(int) }), nameof(Tr_SetSiblingIndex));
        PatchStrip(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.SetAsFirstSibling)), nameof(Tr_SetAsFirstSibling));
        PatchStrip(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.SetAsLastSibling)), nameof(Tr_SetAsLastSibling));

        PatchStrip(harmony, anchorGetter, nameof(RT_GetAnchorMin));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.anchorMin)), nameof(RT_SetAnchorMin));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.anchorMax)), nameof(RT_GetAnchorMax));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.anchorMax)), nameof(RT_SetAnchorMax));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.pivot)), nameof(RT_GetPivot));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.pivot)), nameof(RT_SetPivot));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.anchoredPosition)), nameof(RT_GetAnchoredPosition));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.anchoredPosition)), nameof(RT_SetAnchoredPosition));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.sizeDelta)), nameof(RT_GetSizeDelta));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.sizeDelta)), nameof(RT_SetSizeDelta));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.rect)), nameof(RT_GetRect));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectTransform), "sendChildDimensionsChange"), nameof(RT_GetSendChildDimensionsChange));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange"), nameof(RT_SetSendChildDimensionsChange));

        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.width)), nameof(Screen_GetWidth));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.height)), nameof(Screen_GetHeight));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.unscaledTime)), nameof(Time_GetUnscaledTime));

        PatchStrip(harmony, AccessTools.Method(typeof(RectOffset), "InternalCreate"), nameof(RO_InternalCreate));
        PatchStrip(harmony, AccessTools.Method(typeof(RectOffset), "InternalDestroy"), nameof(RO_InternalDestroy));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.left)), nameof(RO_GetLeft));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectOffset), nameof(RectOffset.left)), nameof(RO_SetLeft));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.right)), nameof(RO_GetRight));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectOffset), nameof(RectOffset.right)), nameof(RO_SetRight));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.top)), nameof(RO_GetTop));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectOffset), nameof(RectOffset.top)), nameof(RO_SetTop));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.bottom)), nameof(RO_GetBottom));
        PatchStrip(harmony, AccessTools.PropertySetter(typeof(RectOffset), nameof(RectOffset.bottom)), nameof(RO_SetBottom));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.horizontal)), nameof(RO_GetHorizontal));
        PatchStrip(harmony, AccessTools.PropertyGetter(typeof(RectOffset), nameof(RectOffset.vertical)), nameof(RO_GetVertical));

        var canvasRendererType = AccessTools.TypeByName("UnityEngine.CanvasRenderer");
        if (canvasRendererType != null)
        {
            try
            {
                PatchStrip(harmony, AccessTools.Method(canvasRendererType, "GetColor"), nameof(CR_GetColor));
                PatchStrip(harmony, AccessTools.Method(canvasRendererType, "SetColor", new[] { typeof(Color) }), nameof(CR_SetColor));
                PatchStrip(harmony, AccessTools.Method(canvasRendererType, "GetAlpha"), nameof(CR_GetAlpha));
                PatchStrip(harmony, AccessTools.Method(canvasRendererType, "SetAlpha", new[] { typeof(float) }), nameof(CR_SetAlpha));
            }
            catch (System.Security.SecurityException)
            {
                // UnityEngine.UIModule was loaded without NUnity InternalCall stripping in this test host.
            }
        }
    }

    public void Reset()
    {
        _rects.Clear();
        _rectOffsets.Clear();
        _canvasColors.Clear();
        ScreenWidth = 1920;
        ScreenHeight = 1080;
        if (ReferenceEquals(_active, this))
        {
            _active = null;
        }
    }

    private static bool RO_InternalCreate(ref IntPtr __result)
    {
        __result = IntPtr.Zero;
        return false;
    }

    private static bool RO_InternalDestroy() => false;

    private static bool RO_GetLeft(RectOffset __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateRectOffsetState(__instance).Left : 0;
        return false;
    }

    private static bool RO_SetLeft(RectOffset __instance, int value)
    {
        if (_active != null) _active.GetOrCreateRectOffsetState(__instance).Left = value;
        return false;
    }

    private static bool RO_GetRight(RectOffset __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateRectOffsetState(__instance).Right : 0;
        return false;
    }

    private static bool RO_SetRight(RectOffset __instance, int value)
    {
        if (_active != null) _active.GetOrCreateRectOffsetState(__instance).Right = value;
        return false;
    }

    private static bool RO_GetTop(RectOffset __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateRectOffsetState(__instance).Top : 0;
        return false;
    }

    private static bool RO_SetTop(RectOffset __instance, int value)
    {
        if (_active != null) _active.GetOrCreateRectOffsetState(__instance).Top = value;
        return false;
    }

    private static bool RO_GetBottom(RectOffset __instance, ref int __result)
    {
        __result = _active != null ? _active.GetOrCreateRectOffsetState(__instance).Bottom : 0;
        return false;
    }

    private static bool RO_SetBottom(RectOffset __instance, int value)
    {
        if (_active != null) _active.GetOrCreateRectOffsetState(__instance).Bottom = value;
        return false;
    }

    private static bool RO_GetHorizontal(RectOffset __instance, ref int __result)
    {
        if (_active == null) { __result = 0; return false; }
        var state = _active.GetOrCreateRectOffsetState(__instance);
        __result = state.Left + state.Right;
        return false;
    }

    private static bool RO_GetVertical(RectOffset __instance, ref int __result)
    {
        if (_active == null) { __result = 0; return false; }
        var state = _active.GetOrCreateRectOffsetState(__instance);
        __result = state.Top + state.Bottom;
        return false;
    }

    private static void PatchStrip(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null) return;
        harmony.Patch(
            target,
            prefix: new HarmonyMethod(typeof(UnityUiHarnessModule), prefixName),
            transpiler: new HarmonyMethod(typeof(UnityUiHarnessModule), nameof(StripOriginalBody)));
    }

    private static IEnumerable<CodeInstruction> StripOriginalBody(
        IEnumerable<CodeInstruction> instructions,
        MethodBase original,
        ILGenerator il)
    {
        if (original is MethodInfo mi && mi.ReturnType != typeof(void))
        {
            if (mi.ReturnType == typeof(int))
            {
                yield return new CodeInstruction(OpCodes.Ldc_I4_0);
            }
            else if (mi.ReturnType == typeof(float))
            {
                yield return new CodeInstruction(OpCodes.Ldc_R4, 0f);
            }
            else
            {
                var local = il.DeclareLocal(mi.ReturnType);
                yield return new CodeInstruction(OpCodes.Ldloca, local);
                yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
                yield return new CodeInstruction(OpCodes.Ldloc, local);
            }
        }
        yield return new CodeInstruction(OpCodes.Ret);
    }

    private static bool RequiresRectTransform(Type componentType)
    {
        if (typeof(RectTransform).IsAssignableFrom(componentType) ||
            string.Equals(componentType.Name, "Canvas", StringComparison.Ordinal) ||
            string.Equals(componentType.Name, "CanvasRenderer", StringComparison.Ordinal))
        {
            return true;
        }

        if (componentType.Namespace != null &&
            componentType.Namespace.StartsWith("UnityEngine.UI", StringComparison.Ordinal))
        {
            return true;
        }

        var attrs = componentType.GetCustomAttributes(typeof(RequireComponent), inherit: true);
        for (var i = 0; i < attrs.Length; i++)
        {
            if (attrs[i] is RequireComponent rc &&
                (rc.m_Type0 == typeof(RectTransform) ||
                 rc.m_Type1 == typeof(RectTransform) ||
                 rc.m_Type2 == typeof(RectTransform)))
            {
                return true;
            }
        }

        return false;
    }

    private static RectTransform EnsureRectTransform(UnityObjectRegistry registry, GameObject go)
    {
        if (registry.TryGetTransform(go, out var existing))
        {
            if (existing is RectTransform existingRect)
            {
                return existingRect;
            }

            var rectTransform = (RectTransform)RuntimeHelpers.GetUninitializedObject(typeof(RectTransform));
            var name = registry.GetName(go);
            var activeSelf = registry.GetActiveSelf(go);
            var tag = registry.GetTag(go);
            var layer = registry.GetLayer(go);
            registry.TryGetTransformState(existing, out var oldState);

            registry.RegisterGameObject(go, rectTransform, name);
            registry.SetActiveSelf(go, activeSelf);
            registry.SetTag(go, tag);
            registry.SetLayer(go, layer);

            if (registry.TryGetComponents(go, out var comps))
            {
                var trIndex = comps.IndexOf(existing);
                if (trIndex >= 0)
                {
                    comps[trIndex] = rectTransform;
                }
            }

            if (oldState != null)
            {
                var newState = registry.GetOrCreateTransformState(rectTransform);
                newState.LocalPosition = oldState.LocalPosition;
                newState.LocalRotation = oldState.LocalRotation;
                newState.LocalScale = oldState.LocalScale;
                newState.Parent = oldState.Parent;

                if (!ReferenceEquals(oldState.Parent, null) &&
                    registry.TryGetTransformState(oldState.Parent, out var parentState))
                {
                    var parentIdx = parentState.Children.IndexOf(existing);
                    if (parentIdx >= 0)
                    {
                        parentState.Children[parentIdx] = rectTransform;
                    }
                }

                for (var i = 0; i < oldState.Children.Count; i++)
                {
                    var child = oldState.Children[i];
                    newState.Children.Add(child);
                    if (registry.TryGetTransformState(child, out var childState))
                    {
                        childState.Parent = rectTransform;
                    }
                }
            }

            return rectTransform;
        }

        var created = (RectTransform)RuntimeHelpers.GetUninitializedObject(typeof(RectTransform));
        registry.RegisterGameObject(go, created);
        return created;
    }

    private static bool AddComponentCore_Prefix(GameObject go, Type componentType, ref Component __result)
    {
        var registry = _active?._registry;
        if (registry == null)
        {
            return true;
        }

        if (componentType == typeof(RectTransform))
        {
            __result = EnsureRectTransform(registry, go);
            return false;
        }

        if (RequiresRectTransform(componentType))
        {
            EnsureRectTransform(registry, go);
        }

        return true;
    }

    private static bool Tr_GetSiblingIndex(Transform __instance, ref int __result)
    {
        var registry = _active?._registry;
        if (registry == null)
        {
            __result = 0;
            return false;
        }

        var state = registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, null))
        {
            __result = 0;
            return false;
        }

        var parentChildren = registry.GetOrCreateTransformState(state.Parent).Children;
        var index = parentChildren.IndexOf(__instance);
        __result = index >= 0 ? index : 0;
        return false;
    }

    private static bool Tr_SetSiblingIndex(Transform __instance, int index)
    {
        var registry = _active?._registry;
        if (registry == null) return false;

        var state = registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, null)) return false;

        var parentChildren = registry.GetOrCreateTransformState(state.Parent).Children;
        var currentIndex = parentChildren.IndexOf(__instance);
        if (currentIndex < 0) return false;

        parentChildren.RemoveAt(currentIndex);
        var clamped = Math.Max(0, Math.Min(index, parentChildren.Count));
        parentChildren.Insert(clamped, __instance);
        return false;
    }

    private static bool Tr_SetAsFirstSibling(Transform __instance)
    {
        return Tr_SetSiblingIndex(__instance, 0);
    }

    private static bool Tr_SetAsLastSibling(Transform __instance)
    {
        var registry = _active?._registry;
        if (registry == null) return false;

        var state = registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, null)) return false;

        var parentChildren = registry.GetOrCreateTransformState(state.Parent).Children;
        return Tr_SetSiblingIndex(__instance, parentChildren.Count);
    }

    private static Rect ComputeRect(UnityUiHarnessModule module, RectTransform rt)
    {
        var rectState = module.GetOrCreateRectState(rt);
        float parentW = 0f;
        float parentH = 0f;

        if (module._registry != null)
        {
            var trState = module._registry.GetOrCreateTransformState(rt);
            if (trState.Parent is RectTransform parentRt)
            {
                var parentRect = ComputeRect(module, parentRt);
                parentW = parentRect.width;
                parentH = parentRect.height;
            }
        }

        var width = (rectState.AnchorMax.x - rectState.AnchorMin.x) * parentW + rectState.SizeDelta.x;
        var height = (rectState.AnchorMax.y - rectState.AnchorMin.y) * parentH + rectState.SizeDelta.y;
        return new Rect(-rectState.Pivot.x * width, -rectState.Pivot.y * height, width, height);
    }

    private static bool RT_GetAnchorMin(RectTransform __instance, ref Vector2 __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).AnchorMin ?? new Vector2(0.5f, 0.5f);
        return false;
    }

    private static bool RT_SetAnchorMin(RectTransform __instance, Vector2 value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).AnchorMin = value;
        return false;
    }

    private static bool RT_GetAnchorMax(RectTransform __instance, ref Vector2 __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).AnchorMax ?? new Vector2(0.5f, 0.5f);
        return false;
    }

    private static bool RT_SetAnchorMax(RectTransform __instance, Vector2 value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).AnchorMax = value;
        return false;
    }

    private static bool RT_GetPivot(RectTransform __instance, ref Vector2 __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).Pivot ?? new Vector2(0.5f, 0.5f);
        return false;
    }

    private static bool RT_SetPivot(RectTransform __instance, Vector2 value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).Pivot = value;
        return false;
    }

    private static bool RT_GetAnchoredPosition(RectTransform __instance, ref Vector2 __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).AnchoredPosition ?? Vector2.zero;
        return false;
    }

    private static bool RT_SetAnchoredPosition(RectTransform __instance, Vector2 value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).AnchoredPosition = value;
        return false;
    }

    private static bool RT_GetSizeDelta(RectTransform __instance, ref Vector2 __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).SizeDelta ?? Vector2.zero;
        return false;
    }

    private static bool RT_SetSizeDelta(RectTransform __instance, Vector2 value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).SizeDelta = value;
        return false;
    }

    private static bool RT_GetRect(RectTransform __instance, ref Rect __result)
    {
        __result = _active != null ? ComputeRect(_active, __instance) : default;
        return false;
    }

    private static bool RT_GetSendChildDimensionsChange(RectTransform __instance, ref bool __result)
    {
        __result = _active?.GetOrCreateRectState(__instance).SendChildDimensionsChange ?? false;
        return false;
    }

    private static bool RT_SetSendChildDimensionsChange(RectTransform __instance, bool value)
    {
        if (_active != null) _active.GetOrCreateRectState(__instance).SendChildDimensionsChange = value;
        return false;
    }

    private static bool Screen_GetWidth(ref int __result)
    {
        __result = _active?.ScreenWidth ?? 1920;
        return false;
    }

    private static bool Screen_GetHeight(ref int __result)
    {
        __result = _active?.ScreenHeight ?? 1080;
        return false;
    }

    private static bool Time_GetUnscaledTime(ref float __result)
    {
        __result = _active?._registry?.RealtimeSinceStartup ?? 0f;
        return false;
    }

    private static bool CR_GetColor(object __instance, ref Color __result)
    {
        if (_active != null && _active._canvasColors.TryGetValue(__instance, out var color))
        {
            __result = color;
        }
        else
        {
            __result = Color.white;
        }
        return false;
    }

    private static bool CR_SetColor(object __instance, Color color)
    {
        if (_active != null) _active._canvasColors[__instance] = color;
        return false;
    }

    private static bool CR_GetAlpha(object __instance, ref float __result)
    {
        if (_active != null && _active._canvasColors.TryGetValue(__instance, out var color))
        {
            __result = color.a;
        }
        else
        {
            __result = 1f;
        }
        return false;
    }

    private static bool CR_SetAlpha(object __instance, float alpha)
    {
        if (_active != null)
        {
            var color = _active._canvasColors.TryGetValue(__instance, out var existing) ? existing : Color.white;
            color.a = alpha;
            _active._canvasColors[__instance] = color;
        }
        return false;
    }
}
