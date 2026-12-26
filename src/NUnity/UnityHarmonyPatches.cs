using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Harmony detours that redirect UnityEngine.CoreModule managed wrappers
/// to the active <see cref="UnityObjectRegistry"/> and <see cref="UnityLifecycleRunner"/>.
/// </summary>
internal static class UnityHarmonyPatches
{
    private delegate void WriteRefAtOffsetDelegate(IntPtr oneFurtherThanResultValue, object? value);

    private static readonly WriteRefAtOffsetDelegate WriteCastHelperResult = CreateWriteCastHelperResult();

    internal static UnityObjectRegistry? ActiveRegistry { get; set; }
    internal static UnityLifecycleRunner? ActiveLifecycle { get; set; }

    private static UnityObjectRegistry Registry => ActiveRegistry
        ?? throw new InvalidOperationException("No active UnityTestHarness. Create a UnityTestHarness before calling Unity APIs.");

    private static UnityLifecycleRunner Lifecycle => ActiveLifecycle
        ?? throw new InvalidOperationException("No active UnityTestHarness. Create a UnityTestHarness before calling Unity APIs.");

    public static void ApplyAll(Harmony harmony)
    {
        // UnityEngine.Object
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), "IsNativeObjectAlive", new[] { typeof(UnityEngine.Object) }), nameof(Obj_IsNativeObjectAlive));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), "CompareBaseObjects", new[] { typeof(UnityEngine.Object), typeof(UnityEngine.Object) }), nameof(Obj_CompareBaseObjects));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), "GetName"), nameof(Obj_GetName));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), "SetName", new[] { typeof(string) }), nameof(Obj_SetName));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.hideFlags)), nameof(Obj_GetHideFlags));
        TryPatch(harmony, AccessTools.PropertySetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.hideFlags)), nameof(Obj_SetHideFlags));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.GetInstanceID)), nameof(Obj_GetInstanceID));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Destroy), new[] { typeof(UnityEngine.Object), typeof(float) }), nameof(Obj_DestroyDelayed));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Destroy), new[] { typeof(UnityEngine.Object) }), nameof(Obj_Destroy));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.DestroyImmediate), new[] { typeof(UnityEngine.Object), typeof(bool) }), nameof(Obj_DestroyImmediate2));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.DestroyImmediate), new[] { typeof(UnityEngine.Object) }), nameof(Obj_DestroyImmediate1));
        Patch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.DontDestroyOnLoad), new[] { typeof(UnityEngine.Object) }), nameof(Obj_DontDestroyOnLoad));
        TryPatch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectsOfType), new[] { typeof(Type), typeof(bool) }), nameof(Obj_FindObjectsOfType));
        TryPatch(harmony, AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.FindObjectsByType), new[] { typeof(Type), typeof(FindObjectsInactive), typeof(FindObjectsSortMode) }), nameof(Obj_FindObjectsByType));

        // GameObject
        Patch(harmony, AccessTools.Constructor(typeof(GameObject)), nameof(GO_Ctor));
        Patch(harmony, AccessTools.Constructor(typeof(GameObject), new[] { typeof(string) }), nameof(GO_CtorName));
        Patch(harmony, AccessTools.Constructor(typeof(GameObject), new[] { typeof(string), typeof(Type[]) }), nameof(GO_CtorNameComponents));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "Internal_CreateGameObject", new[] { typeof(GameObject), typeof(string) }), nameof(GO_InternalCreate));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "Internal_AddComponentWithType", new[] { typeof(Type) }), nameof(GO_AddComponent));
        Patch(harmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) }), nameof(GO_AddComponent));
        Patch(harmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.GetComponent), new[] { typeof(Type) }), nameof(GO_GetComponent));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "GetComponentFastPath", new[] { typeof(Type), typeof(IntPtr) }), nameof(GO_GetComponentFastPath));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "TryGetComponentInternal", new[] { typeof(Type) }), nameof(GO_GetComponent));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "TryGetComponentFastPath", new[] { typeof(Type), typeof(IntPtr) }), nameof(GO_GetComponentFastPath));
        Patch(harmony, AccessTools.Method(typeof(GameObject), "GetComponentsInternal", new[] { typeof(Type), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(object) }), nameof(GO_GetComponentsInternal));
        Patch(harmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.GetComponentInChildren), new[] { typeof(Type), typeof(bool) }), nameof(GO_GetComponentInChildren));
        Patch(harmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.GetComponentInParent), new[] { typeof(Type), typeof(bool) }), nameof(GO_GetComponentInParent));
        Patch(harmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.transform)), nameof(GO_GetTransform));
        Patch(harmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.SetActive), new[] { typeof(bool) }), nameof(GO_SetActive));
        Patch(harmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.activeSelf)), nameof(GO_GetActiveSelf));
        Patch(harmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.activeInHierarchy)), nameof(GO_GetActiveInHierarchy));
        Patch(harmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.tag)), nameof(GO_GetTag));
        Patch(harmony, AccessTools.PropertySetter(typeof(GameObject), nameof(GameObject.tag)), nameof(GO_SetTag));
        Patch(harmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.layer)), nameof(GO_GetLayer));
        Patch(harmony, AccessTools.PropertySetter(typeof(GameObject), nameof(GameObject.layer)), nameof(GO_SetLayer));

        // Component
        Patch(harmony, AccessTools.PropertyGetter(typeof(Component), nameof(Component.gameObject)), nameof(Comp_GetGameObject));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform)), nameof(Comp_GetTransform));
        Patch(harmony, AccessTools.Method(typeof(Component), nameof(Component.GetComponent), new[] { typeof(Type) }), nameof(Comp_GetComponent));
        Patch(harmony, AccessTools.Method(typeof(Component), "GetComponentFastPath", new[] { typeof(Type), typeof(IntPtr) }), nameof(Comp_GetComponentFastPath));
        Patch(harmony, AccessTools.Method(typeof(Component), "GetComponentsForListInternal", new[] { typeof(Type), typeof(object) }), nameof(Comp_GetComponentsForListInternal));

        // Behaviour
        Patch(harmony, AccessTools.PropertyGetter(typeof(Behaviour), nameof(Behaviour.enabled)), nameof(Beh_GetEnabled));
        Patch(harmony, AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled)), nameof(Beh_SetEnabled));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Behaviour), nameof(Behaviour.isActiveAndEnabled)), nameof(Beh_GetIsActiveAndEnabled));

        // MonoBehaviour Coroutines & Invoke
        Patch(harmony, AccessTools.Method(typeof(MonoBehaviour), "IsObjectMonoBehaviour", new[] { typeof(UnityEngine.Object) }), nameof(MB_IsObjectMonoBehaviour));
        Patch(harmony, AccessTools.Method(typeof(MonoBehaviour), "StartCoroutineManaged2", new[] { typeof(IEnumerator) }), nameof(MB_StartCoroutine));
        Patch(harmony, AccessTools.Method(typeof(MonoBehaviour), "StopCoroutineManaged", new[] { typeof(Coroutine) }), nameof(MB_StopCoroutineHandle));
        Patch(harmony, AccessTools.Method(typeof(MonoBehaviour), "StopCoroutineFromEnumeratorManaged", new[] { typeof(IEnumerator) }), nameof(MB_StopCoroutineEnumerator));
        Patch(harmony, AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopAllCoroutines)), nameof(MB_StopAllCoroutines));
        TryPatch(harmony, AccessTools.Method(typeof(MonoBehaviour), "InvokeDelayed", new[] { typeof(MonoBehaviour), typeof(string), typeof(float), typeof(float) }), nameof(MB_NoOp));
        TryPatch(harmony, AccessTools.Method(typeof(MonoBehaviour), "CancelInvoke", new[] { typeof(MonoBehaviour) }), nameof(MB_NoOp));
        TryPatch(harmony, AccessTools.Method(typeof(MonoBehaviour), "Internal_CancelInvokeAll", new[] { typeof(MonoBehaviour) }), nameof(MB_NoOp));
        TryPatch(harmony, AccessTools.Method(typeof(MonoBehaviour), "CancelInvoke", new[] { typeof(MonoBehaviour), typeof(string) }), nameof(MB_NoOp));
        TryPatch(harmony, AccessTools.Method(typeof(MonoBehaviour), "IsInvoking", new[] { typeof(MonoBehaviour), typeof(string) }), nameof(MB_ReturnFalse));

        // Transform
        Patch(harmony, AccessTools.Method(typeof(Transform), "GetParent"), nameof(Tr_GetParent));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.SetParent), new[] { typeof(Transform), typeof(bool) }), nameof(Tr_SetParent));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.childCount)), nameof(Tr_GetChildCount));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.GetChild), new[] { typeof(int) }), nameof(Tr_GetChild));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.IsChildOf), new[] { typeof(Transform) }), nameof(Tr_IsChildOf));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localPosition)), nameof(Tr_GetLocalPosition));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.localPosition)), nameof(Tr_SetLocalPosition));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localRotation)), nameof(Tr_GetLocalRotation));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.localRotation)), nameof(Tr_SetLocalRotation));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localEulerAngles)), nameof(Tr_GetLocalEulerAngles));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.localEulerAngles)), nameof(Tr_SetLocalEulerAngles));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localScale)), nameof(Tr_GetLocalScale));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.localScale)), nameof(Tr_SetLocalScale));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position)), nameof(Tr_GetPosition));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.position)), nameof(Tr_SetPosition));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.rotation)), nameof(Tr_GetRotation));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.rotation)), nameof(Tr_SetRotation));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.eulerAngles)), nameof(Tr_GetEulerAngles));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.eulerAngles)), nameof(Tr_SetEulerAngles));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)), nameof(Tr_GetForward));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.forward)), nameof(Tr_SetForward));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.right)), nameof(Tr_GetRight));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.right)), nameof(Tr_SetRight));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.up)), nameof(Tr_GetUp));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.up)), nameof(Tr_SetUp));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.TransformPoint), new[] { typeof(Vector3) }), nameof(Tr_TransformPoint));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.InverseTransformPoint), new[] { typeof(Vector3) }), nameof(Tr_InverseTransformPoint));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.TransformDirection), new[] { typeof(Vector3) }), nameof(Tr_TransformDirection));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.InverseTransformDirection), new[] { typeof(Vector3) }), nameof(Tr_InverseTransformDirection));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.SetPositionAndRotation), new[] { typeof(Vector3), typeof(Quaternion) }), nameof(Tr_SetPositionAndRotation));
        Patch(harmony, AccessTools.Method(typeof(Transform), "FindRelativeTransformWithPath", new[] { typeof(string), typeof(bool) }), nameof(Tr_FindRelativeTransformWithPath));

        // Time (direct InternalCalls on Unity 2022.3; TryPatch gracefully skips if runtime rejects)
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.time)), nameof(Time_GetTime));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime)), nameof(Time_GetDeltaTime));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedTime)), nameof(Time_GetFixedTime));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.unscaledDeltaTime)), nameof(Time_GetUnscaledDeltaTime));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedDeltaTime)), nameof(Time_GetFixedDeltaTime));
        TryPatch(harmony, AccessTools.PropertySetter(typeof(Time), nameof(Time.fixedDeltaTime)), nameof(Time_SetFixedDeltaTime));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.timeScale)), nameof(Time_GetTimeScale));
        TryPatch(harmony, AccessTools.PropertySetter(typeof(Time), nameof(Time.timeScale)), nameof(Time_SetTimeScale));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.frameCount)), nameof(Time_GetFrameCount));
        TryPatch(harmony, AccessTools.PropertyGetter(typeof(Time), nameof(Time.realtimeSinceStartup)), nameof(Time_GetRealtimeSinceStartup));

        // Unity.Collections.LowLevel.Unsafe.UnsafeUtility (enables NativeArray<T> in headless tests)
        Patch(harmony, AccessTools.Method(typeof(UnsafeUtility), nameof(UnsafeUtility.Malloc), new[] { typeof(long), typeof(int), typeof(Allocator) }), nameof(Unsafe_Malloc));
        Patch(harmony, AccessTools.Method(typeof(UnsafeUtility), nameof(UnsafeUtility.MallocTracked), new[] { typeof(long), typeof(int), typeof(Allocator), typeof(int) }), nameof(Unsafe_Malloc));
        Patch(harmony, AccessTools.Method(typeof(UnsafeUtility), nameof(UnsafeUtility.Free), new[] { typeof(void*), typeof(Allocator) }), nameof(Unsafe_Free));
        Patch(harmony, AccessTools.Method(typeof(UnsafeUtility), nameof(UnsafeUtility.FreeTracked), new[] { typeof(void*), typeof(Allocator) }), nameof(Unsafe_Free));
        Patch(harmony, AccessTools.Method(typeof(UnsafeUtility), nameof(UnsafeUtility.MemCpy), new[] { typeof(void*), typeof(void*), typeof(long) }), nameof(Unsafe_MemCpy));
    }

    internal static readonly List<(string Target, string Error)> FailedPatches = new();

    private static void Patch(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null)
        {
            return;
        }
        try
        {
            harmony.Patch(
                target,
                prefix: new HarmonyMethod(typeof(UnityHarmonyPatches), prefixName),
                transpiler: new HarmonyMethod(typeof(UnityHarmonyPatches), nameof(StripOriginalBody)));
        }
        catch (Exception ex)
        {
            FailedPatches.Add(($"{target.DeclaringType?.Name}.{target.Name}", $"{ex.GetType().Name}: {ex.Message}"));
        }
    }

    private static bool TryPatch(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null)
        {
            return false;
        }

        try
        {
            harmony.Patch(
                target,
                prefix: new HarmonyMethod(typeof(UnityHarmonyPatches), prefixName),
                transpiler: new HarmonyMethod(typeof(UnityHarmonyPatches), nameof(StripOriginalBody)));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Strips the original Unity method IL so CoreCLR never attempts to JIT
    /// UnityEngine InternalCall/ECall instructions when Harmony builds the wrapper.
    /// </summary>
    private static IEnumerable<CodeInstruction> StripOriginalBody(
        IEnumerable<CodeInstruction> instructions,
        MethodBase original,
        ILGenerator il)
    {
        if (original is MethodInfo mi && mi.ReturnType != typeof(void))
        {
            if (mi.ReturnType.IsValueType)
            {
                if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int) || mi.ReturnType == typeof(byte) || mi.ReturnType == typeof(short))
                {
                    yield return new CodeInstruction(OpCodes.Ldc_I4_0);
                }
                else if (mi.ReturnType == typeof(float))
                {
                    yield return new CodeInstruction(OpCodes.Ldc_R4, 0f);
                }
                else if (mi.ReturnType == typeof(double))
                {
                    yield return new CodeInstruction(OpCodes.Ldc_R8, 0d);
                }
                else
                {
                    var local = il.DeclareLocal(mi.ReturnType);
                    yield return new CodeInstruction(OpCodes.Ldloca, local);
                    yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
                    yield return new CodeInstruction(OpCodes.Ldloc, local);
                }
            }
            else
            {
                yield return new CodeInstruction(OpCodes.Ldnull);
            }
        }
        yield return new CodeInstruction(OpCodes.Ret);
    }

    private static WriteRefAtOffsetDelegate CreateWriteCastHelperResult()
    {
        var dm = new DynamicMethod(
            "NUnity_WriteCastHelperResult",
            typeof(void),
            new[] { typeof(IntPtr), typeof(object) },
            typeof(UnityHarmonyPatches).Module,
            skipVisibility: true);

        var il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Sizeof, typeof(IntPtr));
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stind_Ref);
        il.Emit(OpCodes.Ret);

        return (WriteRefAtOffsetDelegate)dm.CreateDelegate(typeof(WriteRefAtOffsetDelegate));
    }

    // ==================== UnityEngine.Object ====================

    private static bool Obj_IsNativeObjectAlive(UnityEngine.Object o, ref bool __result)
    {
        __result = ActiveRegistry != null ? ActiveRegistry.IsAlive(o) : !ReferenceEquals(o, null);
        return false;
    }

    private static bool Obj_CompareBaseObjects(UnityEngine.Object lhs, UnityEngine.Object rhs, ref bool __result)
    {
        bool lhsAlive = ActiveRegistry != null ? ActiveRegistry.IsAlive(lhs) : !ReferenceEquals(lhs, null);
        bool rhsAlive = ActiveRegistry != null ? ActiveRegistry.IsAlive(rhs) : !ReferenceEquals(rhs, null);

        if (!lhsAlive && !rhsAlive)
        {
            __result = true;
            return false;
        }

        __result = ReferenceEquals(lhs, rhs);
        return false;
    }

    private static bool Obj_GetName(UnityEngine.Object __instance, ref string __result)
    {
        __result = Registry.GetName(__instance);
        return false;
    }

    private static bool Obj_SetName(UnityEngine.Object __instance, string name)
    {
        Registry.SetName(__instance, name);
        return false;
    }

    private static bool Obj_GetHideFlags(UnityEngine.Object __instance, ref HideFlags __result)
    {
        __result = ActiveRegistry != null &&
                   ActiveRegistry.TryGetCustomProperty("NUnity.Object.hideFlags", __instance, out var raw) &&
                   raw is HideFlags flags
            ? flags
            : HideFlags.None;
        return false;
    }

    private static bool Obj_SetHideFlags(UnityEngine.Object __instance, HideFlags value)
    {
        ActiveRegistry?.SetCustomProperty("NUnity.Object.hideFlags", __instance, value);
        return false;
    }

    private static bool Obj_GetInstanceID(UnityEngine.Object __instance, ref int __result)
    {
        __result = ActiveRegistry != null ? ActiveRegistry.GetInstanceId(__instance) : RuntimeHelpers.GetHashCode(__instance);
        return false;
    }

    private static bool Obj_DestroyDelayed(UnityEngine.Object obj, float t)
    {
        if (ReferenceEquals(obj, null) || Registry.IsDestroyed(obj))
        {
            return false;
        }

        if (t <= 0f)
        {
            Lifecycle.DestroyImmediate(obj);
        }
        else
        {
            Registry.ScheduleDestroy(obj, t);
        }
        return false;
    }

    private static bool Obj_Destroy(UnityEngine.Object obj)
    {
        if (!ReferenceEquals(obj, null) && !Registry.IsDestroyed(obj))
        {
            Lifecycle.DestroyImmediate(obj);
        }
        return false;
    }

    private static bool Obj_DestroyImmediate2(UnityEngine.Object obj, bool allowDestroyingAssets)
    {
        if (!ReferenceEquals(obj, null) && !Registry.IsDestroyed(obj))
        {
            Lifecycle.DestroyImmediate(obj);
        }
        return false;
    }

    private static bool Obj_DestroyImmediate1(UnityEngine.Object obj)
    {
        if (!ReferenceEquals(obj, null) && !Registry.IsDestroyed(obj))
        {
            Lifecycle.DestroyImmediate(obj);
        }
        return false;
    }

    private static bool Obj_DontDestroyOnLoad(UnityEngine.Object target)
    {
        if (!ReferenceEquals(target, null))
        {
            Registry.MarkDontDestroyOnLoad(target);
        }
        return false;
    }

    private static bool Obj_FindObjectsByType(Type type, FindObjectsInactive findObjectsInactive, FindObjectsSortMode sortMode, ref UnityEngine.Object[] __result)
    {
        return Obj_FindObjectsOfType(type, findObjectsInactive == FindObjectsInactive.Include, ref __result);
    }

    private static bool Obj_FindObjectsOfType(Type type, bool includeInactive, ref UnityEngine.Object[] __result)
    {
        var results = new List<UnityEngine.Object>();
        foreach (var go in Registry.GameObjects)
        {
            if (Registry.IsDestroyed(go))
            {
                continue;
            }

            if (!includeInactive && !Registry.IsActiveInHierarchy(go))
            {
                continue;
            }

            if (type.IsInstanceOfType(go))
            {
                results.Add(go);
                continue;
            }

            if (Registry.TryGetComponents(go, out var comps))
            {
                foreach (var comp in comps)
                {
                    if (!Registry.IsDestroyed(comp) && type.IsInstanceOfType(comp))
                    {
                        results.Add(comp);
                    }
                }
            }
        }

        __result = results.ToArray();
        return false;
    }

    // ==================== GameObject ====================

    private static bool GO_Ctor(GameObject __instance)
    {
        InitGameObject(__instance, null);
        return false;
    }

    private static bool GO_CtorName(GameObject __instance, string name)
    {
        InitGameObject(__instance, name);
        return false;
    }

    private static bool GO_CtorNameComponents(GameObject __instance, string name, Type[] components)
    {
        InitGameObject(__instance, name);
        if (components != null)
        {
            foreach (var type in components)
            {
                if (type != null)
                {
                    AddComponentCore(__instance, type);
                }
            }
        }
        return false;
    }

    private static bool GO_InternalCreate(GameObject self, string name)
    {
        InitGameObject(self, name);
        return false;
    }

    private static void InitGameObject(GameObject go, string? name)
    {
        var tr = (Transform)RuntimeHelpers.GetUninitializedObject(typeof(Transform));
        Registry.RegisterGameObject(go, tr, name);
    }

    private static Component AddComponentCore(GameObject go, Type componentType)
    {
        var comp = (Component)RuntimeHelpers.GetUninitializedObject(componentType);
        // Run user MonoBehaviour field initializers via parameterless constructor when available.
        if (typeof(MonoBehaviour).IsAssignableFrom(componentType))
        {
            var ctor = componentType.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null);
            if (ctor != null)
            {
                ctor.Invoke(comp, null);
            }
        }
        Registry.RegisterComponent(go, comp);
        if (comp is MonoBehaviour mb)
        {
            Lifecycle.RegisterBehaviour(mb);
        }
        return comp;
    }

    private static bool GO_AddComponent(GameObject __instance, Type componentType, ref Component __result)
    {
        __result = AddComponentCore(__instance, componentType);
        return false;
    }

    private static Component? FindComponentOnGameObject(GameObject go, Type type)
    {
        if (!Registry.TryGetComponents(go, out var list))
        {
            return null;
        }

        foreach (var comp in list)
        {
            if (!Registry.IsDestroyed(comp) && type.IsInstanceOfType(comp))
            {
                return comp;
            }
        }
        return null;
    }

    private static bool GO_GetComponent(GameObject __instance, Type type, ref Component? __result)
    {
        __result = FindComponentOnGameObject(__instance, type);
        return false;
    }

    private static bool GO_GetComponentFastPath(GameObject __instance, Type type, IntPtr oneFurtherThanResultValue)
    {
        var comp = FindComponentOnGameObject(__instance, type);
        WriteCastHelperResult(oneFurtherThanResultValue, comp);
        return false;
    }

    private static bool GO_GetComponentInChildren(GameObject __instance, Type type, bool includeInactive, ref Component? __result)
    {
        __result = FindInChildren(__instance, type, includeInactive);
        return false;
    }

    private static Component? FindInChildren(GameObject go, Type type, bool includeInactive)
    {
        if (Registry.IsDestroyed(go))
        {
            return null;
        }

        if (includeInactive || Registry.IsActiveInHierarchy(go))
        {
            var selfMatch = FindComponentOnGameObject(go, type);
            if (!ReferenceEquals(selfMatch, null))
            {
                return selfMatch;
            }
        }

        if (Registry.TryGetTransform(go, out var tr) && Registry.TryGetTransformState(tr, out var state))
        {
            foreach (var child in state.Children)
            {
                if (Registry.TryGetOwner(child, out var childGo))
                {
                    var match = FindInChildren(childGo, type, includeInactive);
                    if (!ReferenceEquals(match, null))
                    {
                        return match;
                    }
                }
            }
        }

        return null;
    }

    private static bool GO_GetComponentInParent(GameObject __instance, Type type, bool includeInactive, ref Component? __result)
    {
        GameObject? current = __instance;
        while (!ReferenceEquals(current, null) && !Registry.IsDestroyed(current))
        {
            if (includeInactive || Registry.IsActiveInHierarchy(current))
            {
                var match = FindComponentOnGameObject(current, type);
                if (!ReferenceEquals(match, null))
                {
                    __result = match;
                    return false;
                }
            }

            if (Registry.TryGetTransform(current, out var tr) &&
                Registry.TryGetTransformState(tr, out var state) &&
                !ReferenceEquals(state.Parent, null) &&
                Registry.TryGetOwner(state.Parent, out var parentGo))
            {
                current = parentGo;
            }
            else
            {
                current = null;
            }
        }

        __result = null;
        return false;
    }

    private static bool GO_GetComponentsInternal(
        GameObject __instance,
        Type type,
        bool useSearchTypeAsArrayReturnType,
        bool recursive,
        bool includeInactive,
        bool reverse,
        object? resultList,
        ref Array? __result)
    {
        var matches = new List<Component>();
        if (!recursive)
        {
            CollectComponentsOnObject(__instance, type, matches);
        }
        else if (reverse)
        {
            CollectComponentsInParents(__instance, type, includeInactive, matches);
        }
        else
        {
            CollectComponentsInChildren(__instance, type, includeInactive, matches);
        }

        if (resultList is IList list)
        {
            list.Clear();
            foreach (var m in matches)
            {
                list.Add(m);
            }
            __result = null;
            return false;
        }

        var elemType = useSearchTypeAsArrayReturnType ? type : typeof(Component);
        var arr = Array.CreateInstance(elemType, matches.Count);
        for (int i = 0; i < matches.Count; i++)
        {
            arr.SetValue(matches[i], i);
        }
        __result = arr;
        return false;
    }

    private static void CollectComponentsOnObject(GameObject go, Type type, List<Component> results)
    {
        if (Registry.IsDestroyed(go) || !Registry.TryGetComponents(go, out var comps))
        {
            return;
        }

        foreach (var comp in comps)
        {
            if (!Registry.IsDestroyed(comp) && type.IsInstanceOfType(comp))
            {
                results.Add(comp);
            }
        }
    }

    private static void CollectComponentsInChildren(GameObject go, Type type, bool includeInactive, List<Component> results)
    {
        if (Registry.IsDestroyed(go))
        {
            return;
        }

        if (includeInactive || Registry.IsActiveInHierarchy(go))
        {
            CollectComponentsOnObject(go, type, results);
        }

        if (Registry.TryGetTransform(go, out var tr) && Registry.TryGetTransformState(tr, out var state))
        {
            foreach (var child in state.Children)
            {
                if (Registry.TryGetOwner(child, out var childGo))
                {
                    CollectComponentsInChildren(childGo, type, includeInactive, results);
                }
            }
        }
    }

    private static void CollectComponentsInParents(GameObject go, Type type, bool includeInactive, List<Component> results)
    {
        GameObject? current = go;
        while (!ReferenceEquals(current, null) && !Registry.IsDestroyed(current))
        {
            if (includeInactive || Registry.IsActiveInHierarchy(current))
            {
                CollectComponentsOnObject(current, type, results);
            }

            if (Registry.TryGetTransform(current, out var tr) &&
                Registry.TryGetTransformState(tr, out var state) &&
                !ReferenceEquals(state.Parent, null) &&
                Registry.TryGetOwner(state.Parent, out var parentGo))
            {
                current = parentGo;
            }
            else
            {
                current = null;
            }
        }
    }

    private static bool GO_GetTransform(GameObject __instance, ref Transform? __result)
    {
        Registry.TryGetTransform(__instance, out __result);
        return false;
    }

    private static bool GO_SetActive(GameObject __instance, bool value)
    {
        if (Registry.GetActiveSelf(__instance) == value)
        {
            return false;
        }

        Registry.SetActiveSelf(__instance, value);
        Lifecycle.OnActiveOrEnabledChanged(__instance);
        return false;
    }

    private static bool GO_GetActiveSelf(GameObject __instance, ref bool __result)
    {
        __result = Registry.GetActiveSelf(__instance);
        return false;
    }

    private static bool GO_GetActiveInHierarchy(GameObject __instance, ref bool __result)
    {
        __result = Registry.IsActiveInHierarchy(__instance);
        return false;
    }

    private static bool GO_GetTag(GameObject __instance, ref string __result)
    {
        __result = Registry.GetTag(__instance);
        return false;
    }

    private static bool GO_SetTag(GameObject __instance, string value)
    {
        Registry.SetTag(__instance, value);
        return false;
    }

    private static bool GO_GetLayer(GameObject __instance, ref int __result)
    {
        __result = Registry.GetLayer(__instance);
        return false;
    }

    private static bool GO_SetLayer(GameObject __instance, int value)
    {
        Registry.SetLayer(__instance, value);
        return false;
    }

    // ==================== Component ====================

    private static bool Comp_GetGameObject(Component __instance, ref GameObject? __result)
    {
        Registry.TryGetOwner(__instance, out __result);
        return false;
    }

    private static bool Comp_GetTransform(Component __instance, ref Transform? __result)
    {
        if (Registry.TryGetOwner(__instance, out var go))
        {
            Registry.TryGetTransform(go, out __result);
        }
        else
        {
            __result = null;
        }
        return false;
    }

    private static bool Comp_GetComponent(Component __instance, Type type, ref Component? __result)
    {
        if (Registry.TryGetOwner(__instance, out var go))
        {
            __result = FindComponentOnGameObject(go, type);
        }
        else
        {
            __result = null;
        }
        return false;
    }

    private static bool Comp_GetComponentFastPath(Component __instance, Type type, IntPtr oneFurtherThanResultValue)
    {
        Component? comp = Registry.TryGetOwner(__instance, out var go)
            ? FindComponentOnGameObject(go, type)
            : null;
        WriteCastHelperResult(oneFurtherThanResultValue, comp);
        return false;
    }

    private static bool Comp_GetComponentsForListInternal(Component __instance, Type searchType, object? resultList)
    {
        if (resultList is IList list && Registry.TryGetOwner(__instance, out var go))
        {
            var matches = new List<Component>();
            CollectComponentsOnObject(go, searchType, matches);
            list.Clear();
            foreach (var m in matches)
            {
                list.Add(m);
            }
        }
        return false;
    }

    // ==================== Behaviour ====================

    private static bool Beh_GetEnabled(Behaviour __instance, ref bool __result)
    {
        __result = Registry.GetEnabled(__instance);
        return false;
    }

    private static bool Beh_SetEnabled(Behaviour __instance, bool value)
    {
        if (Registry.GetEnabled(__instance) == value)
        {
            return false;
        }

        Registry.SetEnabled(__instance, value);
        Lifecycle.OnBehaviourEnabledChanged(__instance, value);
        return false;
    }

    private static bool Beh_GetIsActiveAndEnabled(Behaviour __instance, ref bool __result)
    {
        __result = Registry.IsActiveAndEnabled(__instance);
        return false;
    }

    // ==================== MonoBehaviour Coroutines ====================

    private static bool MB_IsObjectMonoBehaviour(UnityEngine.Object obj, ref bool __result)
    {
        __result = obj is MonoBehaviour;
        return false;
    }

    private static bool MB_StartCoroutine(MonoBehaviour __instance, IEnumerator enumerator, ref Coroutine __result)
    {
        __result = Lifecycle.StartCoroutine(__instance, enumerator);
        return false;
    }

    private static bool MB_StopCoroutineHandle(MonoBehaviour __instance, Coroutine routine)
    {
        Lifecycle.StopCoroutine(__instance, routine);
        return false;
    }

    private static bool MB_StopCoroutineEnumerator(MonoBehaviour __instance, IEnumerator routine)
    {
        Lifecycle.StopCoroutine(__instance, routine);
        return false;
    }

    private static bool MB_StopAllCoroutines(MonoBehaviour __instance)
    {
        Lifecycle.StopAllCoroutines(__instance);
        return false;
    }

    private static bool MB_NoOp() => false;

    private static bool MB_ReturnFalse(ref bool __result)
    {
        __result = false;
        return false;
    }

    // ==================== Transform ====================

    private static System.Numerics.Matrix4x4 ToNumMatrix(Vector3 pos, Quaternion rot, Vector3 scale)
    {
        var q = new System.Numerics.Quaternion(rot.x, rot.y, rot.z, rot.w);
        return System.Numerics.Matrix4x4.CreateScale(scale.x, scale.y, scale.z)
             * System.Numerics.Matrix4x4.CreateFromQuaternion(q)
             * System.Numerics.Matrix4x4.CreateTranslation(pos.x, pos.y, pos.z);
    }

    private static System.Numerics.Matrix4x4 ComputeLocalToWorldNum(Transform tr)
    {
        var state = Registry.GetOrCreateTransformState(tr);
        var local = ToNumMatrix(state.LocalPosition, state.LocalRotation, state.LocalScale);
        if (ReferenceEquals(state.Parent, null))
        {
            return local;
        }
        return local * ComputeLocalToWorldNum(state.Parent);
    }

    private static Vector3 MultiplyPoint(System.Numerics.Matrix4x4 m, Vector3 p)
    {
        var v = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(p.x, p.y, p.z), m);
        return new Vector3(v.X, v.Y, v.Z);
    }

    private static System.Numerics.Matrix4x4 InvertMatrix(System.Numerics.Matrix4x4 m)
    {
        System.Numerics.Matrix4x4.Invert(m, out var inv);
        return inv;
    }

    private static Quaternion QuatFromEuler(Vector3 euler)
    {
        const float deg2Rad = (float)(Math.PI / 180.0);
        // Unity uses ZXY intrinsic Euler order (roll Z, pitch X, yaw Y)
        float hx = euler.x * deg2Rad * 0.5f;
        float hy = euler.y * deg2Rad * 0.5f;
        float hz = euler.z * deg2Rad * 0.5f;
        var qx = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, hx * 2f);
        var qy = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, hy * 2f);
        var qz = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, hz * 2f);
        var q = qy * qx * qz;
        q = System.Numerics.Quaternion.Normalize(q);
        return new Quaternion(q.X, q.Y, q.Z, q.W);
    }

    private static Vector3 QuatToEuler(Quaternion rot)
    {
        const float rad2Deg = (float)(180.0 / Math.PI);
        var q = new System.Numerics.Quaternion(rot.x, rot.y, rot.z, rot.w);
        if (q.LengthSquared() < 1e-12f)
        {
            return Vector3.zero;
        }
        q = System.Numerics.Quaternion.Normalize(q);

        // Unity ZXY Euler extraction
        float sinX = 2f * (q.W * q.X - q.Y * q.Z);
        float pitch;
        float yaw;
        float roll;
        if (Math.Abs(sinX) >= 0.999999f)
        {
            pitch = Math.Sign(sinX) * (float)(Math.PI * 0.5);
            yaw = (float)Math.Atan2(-2f * (q.X * q.Z - q.W * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
            roll = 0f;
        }
        else
        {
            pitch = (float)Math.Asin(sinX);
            yaw = (float)Math.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.X * q.X + q.Y * q.Y));
            roll = (float)Math.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.X * q.X + q.Z * q.Z));
        }

        float Wrap(float deg)
        {
            deg %= 360f;
            if (deg < 0f) deg += 360f;
            return deg;
        }

        return new Vector3(Wrap(pitch * rad2Deg), Wrap(yaw * rad2Deg), Wrap(roll * rad2Deg));
    }

    private static Quaternion QuatInverse(Quaternion q)
    {
        var nq = System.Numerics.Quaternion.Inverse(new System.Numerics.Quaternion(q.x, q.y, q.z, q.w));
        return new Quaternion(nq.X, nq.Y, nq.Z, nq.W);
    }

    private static Quaternion QuatLookRotation(Vector3 forward, Vector3 up)
    {
        var f = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(forward.x, forward.y, forward.z));
        var u = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(up.x, up.y, up.z));
        var r = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(u, f));
        u = System.Numerics.Vector3.Cross(f, r);
        var m = new System.Numerics.Matrix4x4(
            r.X, r.Y, r.Z, 0f,
            u.X, u.Y, u.Z, 0f,
            f.X, f.Y, f.Z, 0f,
            0f, 0f, 0f, 1f);
        var q = System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(m));
        return new Quaternion(q.X, q.Y, q.Z, q.W);
    }

    private static Quaternion QuatFromTo(Vector3 from, Vector3 to)
    {
        var a = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(from.x, from.y, from.z));
        var b = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(to.x, to.y, to.z));
        float dot = System.Numerics.Vector3.Dot(a, b);
        if (dot > 0.999999f)
        {
            return Quaternion.identity;
        }
        if (dot < -0.999999f)
        {
            var ortho = System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitX, a);
            if (ortho.LengthSquared() < 1e-6f)
            {
                ortho = System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, a);
            }
            var q180 = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.Normalize(ortho), (float)Math.PI);
            return new Quaternion(q180.X, q180.Y, q180.Z, q180.W);
        }
        var cross = System.Numerics.Vector3.Cross(a, b);
        var q = System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(cross.X, cross.Y, cross.Z, 1f + dot));
        return new Quaternion(q.X, q.Y, q.Z, q.W);
    }

    private static Quaternion ComputeWorldRotation(Transform tr)
    {
        var state = Registry.GetOrCreateTransformState(tr);
        if (ReferenceEquals(state.Parent, null))
        {
            return state.LocalRotation;
        }
        return ComputeWorldRotation(state.Parent) * state.LocalRotation;
    }

    private static bool Tr_GetParent(Transform __instance, ref Transform? __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).Parent;
        return false;
    }

    private static bool Tr_SetParent(Transform __instance, Transform? parent, bool worldPositionStays)
    {
        var state = Registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, parent))
        {
            return false;
        }

        Vector3 oldWorldPos = Vector3.zero;
        Quaternion oldWorldRot = Quaternion.identity;
        if (worldPositionStays)
        {
            oldWorldPos = MultiplyPoint(ComputeLocalToWorldNum(__instance), Vector3.zero);
            oldWorldRot = ComputeWorldRotation(__instance);
        }

        Registry.RemoveFromParent(__instance);

        state.Parent = parent;
        if (!ReferenceEquals(parent, null))
        {
            var parentState = Registry.GetOrCreateTransformState(parent);
            if (!parentState.Children.Contains(__instance))
            {
                parentState.Children.Add(__instance);
            }
        }

        if (worldPositionStays)
        {
            if (ReferenceEquals(parent, null))
            {
                state.LocalPosition = oldWorldPos;
                state.LocalRotation = oldWorldRot;
            }
            else
            {
                var parentWorldInv = InvertMatrix(ComputeLocalToWorldNum(parent));
                state.LocalPosition = MultiplyPoint(parentWorldInv, oldWorldPos);
                state.LocalRotation = QuatInverse(ComputeWorldRotation(parent)) * oldWorldRot;
            }
        }

        if (Registry.TryGetOwner(__instance, out var go))
        {
            Lifecycle.OnActiveOrEnabledChanged(go);
        }

        return false;
    }

    private static bool Tr_GetChildCount(Transform __instance, ref int __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).Children.Count;
        return false;
    }

    private static bool Tr_GetChild(Transform __instance, int index, ref Transform __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).Children[index];
        return false;
    }

    private static bool Tr_IsChildOf(Transform __instance, Transform parent, ref bool __result)
    {
        var current = __instance;
        while (!ReferenceEquals(current, null))
        {
            if (ReferenceEquals(current, parent))
            {
                __result = true;
                return false;
            }
            current = Registry.GetOrCreateTransformState(current).Parent;
        }
        __result = false;
        return false;
    }

    private static bool Tr_GetLocalPosition(Transform __instance, ref Vector3 __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).LocalPosition;
        return false;
    }

    private static bool Tr_SetLocalPosition(Transform __instance, Vector3 value)
    {
        Registry.GetOrCreateTransformState(__instance).LocalPosition = value;
        return false;
    }

    private static bool Tr_GetLocalRotation(Transform __instance, ref Quaternion __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).LocalRotation;
        return false;
    }

    private static bool Tr_SetLocalRotation(Transform __instance, Quaternion value)
    {
        Registry.GetOrCreateTransformState(__instance).LocalRotation = value;
        return false;
    }

    private static bool Tr_GetLocalEulerAngles(Transform __instance, ref Vector3 __result)
    {
        __result = QuatToEuler(Registry.GetOrCreateTransformState(__instance).LocalRotation);
        return false;
    }

    private static bool Tr_SetLocalEulerAngles(Transform __instance, Vector3 value)
    {
        Registry.GetOrCreateTransformState(__instance).LocalRotation = QuatFromEuler(value);
        return false;
    }

    private static bool Tr_GetLocalScale(Transform __instance, ref Vector3 __result)
    {
        __result = Registry.GetOrCreateTransformState(__instance).LocalScale;
        return false;
    }

    private static bool Tr_SetLocalScale(Transform __instance, Vector3 value)
    {
        Registry.GetOrCreateTransformState(__instance).LocalScale = value;
        return false;
    }

    private static bool Tr_GetPosition(Transform __instance, ref Vector3 __result)
    {
        __result = MultiplyPoint(ComputeLocalToWorldNum(__instance), Vector3.zero);
        return false;
    }

    private static bool Tr_SetPosition(Transform __instance, Vector3 value)
    {
        var state = Registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, null))
        {
            state.LocalPosition = value;
        }
        else
        {
            state.LocalPosition = MultiplyPoint(InvertMatrix(ComputeLocalToWorldNum(state.Parent)), value);
        }
        return false;
    }

    private static bool Tr_GetRotation(Transform __instance, ref Quaternion __result)
    {
        __result = ComputeWorldRotation(__instance);
        return false;
    }

    private static bool Tr_SetRotation(Transform __instance, Quaternion value)
    {
        var state = Registry.GetOrCreateTransformState(__instance);
        if (ReferenceEquals(state.Parent, null))
        {
            state.LocalRotation = value;
        }
        else
        {
            state.LocalRotation = QuatInverse(ComputeWorldRotation(state.Parent)) * value;
        }
        return false;
    }

    private static bool Tr_GetEulerAngles(Transform __instance, ref Vector3 __result)
    {
        __result = QuatToEuler(ComputeWorldRotation(__instance));
        return false;
    }

    private static bool Tr_SetEulerAngles(Transform __instance, Vector3 value)
    {
        Tr_SetRotation(__instance, QuatFromEuler(value));
        return false;
    }

    private static bool Tr_GetForward(Transform __instance, ref Vector3 __result)
    {
        __result = ComputeWorldRotation(__instance) * Vector3.forward;
        return false;
    }

    private static bool Tr_SetForward(Transform __instance, Vector3 value)
    {
        Tr_SetRotation(__instance, QuatLookRotation(value, Vector3.up));
        return false;
    }

    private static bool Tr_GetRight(Transform __instance, ref Vector3 __result)
    {
        __result = ComputeWorldRotation(__instance) * Vector3.right;
        return false;
    }

    private static bool Tr_SetRight(Transform __instance, Vector3 value)
    {
        Tr_SetRotation(__instance, QuatFromTo(Vector3.right, value));
        return false;
    }

    private static bool Tr_GetUp(Transform __instance, ref Vector3 __result)
    {
        __result = ComputeWorldRotation(__instance) * Vector3.up;
        return false;
    }

    private static bool Tr_SetUp(Transform __instance, Vector3 value)
    {
        Tr_SetRotation(__instance, QuatFromTo(Vector3.up, value));
        return false;
    }

    private static bool Tr_TransformPoint(Transform __instance, Vector3 position, ref Vector3 __result)
    {
        __result = MultiplyPoint(ComputeLocalToWorldNum(__instance), position);
        return false;
    }

    private static bool Tr_InverseTransformPoint(Transform __instance, Vector3 position, ref Vector3 __result)
    {
        __result = MultiplyPoint(InvertMatrix(ComputeLocalToWorldNum(__instance)), position);
        return false;
    }

    private static bool Tr_TransformDirection(Transform __instance, Vector3 direction, ref Vector3 __result)
    {
        __result = ComputeWorldRotation(__instance) * direction;
        return false;
    }

    private static bool Tr_InverseTransformDirection(Transform __instance, Vector3 direction, ref Vector3 __result)
    {
        __result = QuatInverse(ComputeWorldRotation(__instance)) * direction;
        return false;
    }

    private static bool Tr_SetPositionAndRotation(Transform __instance, Vector3 position, Quaternion rotation)
    {
        Tr_SetPosition(__instance, position);
        Tr_SetRotation(__instance, rotation);
        return false;
    }

    private static bool Tr_FindRelativeTransformWithPath(Transform __instance, string path, bool isActiveOnly, ref Transform? __result)
    {
        __result = null;
        if (ReferenceEquals(__instance, null) || string.IsNullOrEmpty(path)) return false;

        var segments = path.Split('/');
        var current = __instance;
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (string.IsNullOrEmpty(segment)) continue;

            var state = Registry.GetOrCreateTransformState(current);
            Transform? match = null;
            for (var c = 0; c < state.Children.Count; c++)
            {
                var child = state.Children[c];
                if (ReferenceEquals(child, null)) continue;
                if (!Registry.TryGetOwner(child, out var childGo) || ReferenceEquals(childGo, null)) continue;
                if (isActiveOnly && !Registry.GetActiveSelf(childGo)) continue;
                if (string.Equals(Registry.GetName(childGo), segment, StringComparison.Ordinal))
                {
                    match = child;
                    break;
                }
            }

            if (ReferenceEquals(match, null)) return false;
            current = match;
        }

        __result = current;
        return false;
    }

    // ==================== Time ====================

    private static bool Time_GetTime(ref float __result)
    {
        __result = Registry.TimeSeconds;
        return false;
    }

    private static bool Time_GetDeltaTime(ref float __result)
    {
        __result = Registry.DeltaTime;
        return false;
    }

    private static bool Time_GetFixedTime(ref float __result)
    {
        __result = Registry.FixedTimeSeconds;
        return false;
    }

    private static bool Time_GetUnscaledDeltaTime(ref float __result)
    {
        __result = Registry.UnscaledDeltaTime;
        return false;
    }

    private static bool Time_GetFixedDeltaTime(ref float __result)
    {
        __result = Registry.FixedDeltaTime;
        return false;
    }

    private static bool Time_SetFixedDeltaTime(float value)
    {
        Registry.FixedDeltaTime = value;
        return false;
    }

    private static bool Time_GetTimeScale(ref float __result)
    {
        __result = Registry.TimeScale;
        return false;
    }

    private static bool Time_SetTimeScale(float value)
    {
        Registry.TimeScale = value;
        return false;
    }

    private static bool Time_GetFrameCount(ref int __result)
    {
        __result = Registry.FrameCount;
        return false;
    }

    private static bool Time_GetRealtimeSinceStartup(ref float __result)
    {
        __result = Registry.RealtimeSinceStartup;
        return false;
    }

    // ==================== UnsafeUtility (NativeArray support) ====================

    private static readonly object UnsafeAllocLock = new();
    private static readonly HashSet<IntPtr> UnsafeAllocations = new();

    private static unsafe bool Unsafe_Malloc(long size, ref void* __result)
    {
        var byteCount = size > 0 ? (int)size : 1;
        var ptr = Marshal.AllocHGlobal(byteCount);
        Marshal.Copy(new byte[byteCount], 0, ptr, byteCount);
        lock (UnsafeAllocLock)
        {
            UnsafeAllocations.Add(ptr);
        }
        __result = (void*)ptr;
        return false;
    }

    private static unsafe bool Unsafe_Free(void* memory)
    {
        var ptr = (IntPtr)memory;
        if (ptr == IntPtr.Zero)
        {
            return false;
        }
        bool owned;
        lock (UnsafeAllocLock)
        {
            owned = UnsafeAllocations.Remove(ptr);
        }
        if (owned)
        {
            Marshal.FreeHGlobal(ptr);
        }
        return false;
    }

    private static unsafe bool Unsafe_MemCpy(void* destination, void* source, long size)
    {
        if (destination != null && source != null && size > 0)
        {
            Buffer.MemoryCopy(source, destination, size, size);
        }
        return false;
    }
}
