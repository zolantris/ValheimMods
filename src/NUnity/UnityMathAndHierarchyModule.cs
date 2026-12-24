using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Headless Unity harness module that provides <see cref="Transform.root"/> and
/// <see cref="Quaternion"/> native math helpers (<c>Euler</c>, <c>Slerp</c>,
/// <c>LookRotation</c>, and <c>eulerAngles</c>) backed by <see cref="System.Numerics.Quaternion"/>.
/// </summary>
public sealed class UnityMathAndHierarchyModule : IUnityHarnessModule
{
    private static bool _patched;
    private static UnityObjectRegistry? _activeRegistry;
    private const string HasChangedKey = "NUnity.Transform.hasChanged";

    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
        _activeRegistry = registry;
        if (_patched)
        {
            return;
        }

        _patched = true;
        Patch(harmony, AccessTools.Method(typeof(Transform), "GetRoot"), nameof(Tr_GetRoot));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.TransformVector), new[] { typeof(Vector3) }), nameof(Tr_TransformVector));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.InverseTransformVector), new[] { typeof(Vector3) }), nameof(Tr_InverseTransformVector));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.hasChanged)), nameof(Tr_GetHasChanged));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.hasChanged)), nameof(Tr_SetHasChanged));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(Vector3) }), nameof(Quat_EulerVec));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(float), typeof(float), typeof(float) }), nameof(Quat_EulerFloats));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Slerp), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quat_Slerp));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.LookRotation), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Quat_LookRotation));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Quaternion), nameof(Quaternion.eulerAngles)), nameof(Quat_GetEulerAngles));
    }

    public void Reset()
    {
        _activeRegistry = null;
        _patched = false;
    }

    private static void Patch(Harmony harmony, MethodBase? target, string prefixName)
    {
        if (target == null)
        {
            return;
        }

        harmony.Patch(
            target,
            prefix: new HarmonyMethod(typeof(UnityMathAndHierarchyModule), prefixName),
            transpiler: new HarmonyMethod(typeof(UnityMathAndHierarchyModule), nameof(StripOriginalBody)));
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

    private static bool Tr_GetRoot(Transform __instance, ref Transform __result)
    {
        var registry = _activeRegistry;
        if (registry == null)
        {
            __result = __instance;
            return false;
        }

        var current = __instance;
        while (true)
        {
            var parent = registry.GetOrCreateTransformState(current).Parent;
            if (ReferenceEquals(parent, null))
            {
                __result = current;
                return false;
            }
            current = parent;
        }
    }

    private static bool Tr_GetHasChanged(Transform __instance, ref bool __result)
    {
        var registry = _activeRegistry;
        __result = registry != null &&
                   registry.TryGetCustomProperty(HasChangedKey, __instance, out var raw) &&
                   raw is bool changed &&
                   changed;
        return false;
    }

    private static bool Tr_SetHasChanged(Transform __instance, bool value)
    {
        _activeRegistry?.SetCustomProperty(HasChangedKey, __instance, value);
        return false;
    }

    private static bool Tr_TransformVector(Transform __instance, Vector3 vector, ref Vector3 __result)
    {
        __result = __instance.TransformPoint(vector) - __instance.TransformPoint(Vector3.zero);
        return false;
    }

    private static bool Tr_InverseTransformVector(Transform __instance, Vector3 vector, ref Vector3 __result)
    {
        __result = __instance.InverseTransformPoint(vector) - __instance.InverseTransformPoint(Vector3.zero);
        return false;
    }

    private static bool Quat_EulerVec(Vector3 euler, ref Quaternion __result)
    {
        __result = FromEuler(euler.x, euler.y, euler.z);
        return false;
    }

    private static bool Quat_EulerFloats(float x, float y, float z, ref Quaternion __result)
    {
        __result = FromEuler(x, y, z);
        return false;
    }

    private static bool Quat_Slerp(Quaternion a, Quaternion b, float t, ref Quaternion __result)
    {
        var clampedT = Mathf.Clamp01(t);
        var qa = new System.Numerics.Quaternion(a.x, a.y, a.z, a.w);
        var qb = new System.Numerics.Quaternion(b.x, b.y, b.z, b.w);
        qa = qa.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qa) : System.Numerics.Quaternion.Identity;
        qb = qb.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qb) : System.Numerics.Quaternion.Identity;
        var r = System.Numerics.Quaternion.Slerp(qa, qb, clampedT);
        __result = new Quaternion(r.X, r.Y, r.Z, r.W);
        return false;
    }

    private static bool Quat_LookRotation(Vector3 forward, Vector3 upwards, ref Quaternion __result)
    {
        var f = new System.Numerics.Vector3(forward.x, forward.y, forward.z);
        if (f.LengthSquared() < 1e-12f)
        {
            __result = Quaternion.identity;
            return false;
        }

        f = System.Numerics.Vector3.Normalize(f);
        var u = new System.Numerics.Vector3(upwards.x, upwards.y, upwards.z);
        u = u.LengthSquared() < 1e-12f ? System.Numerics.Vector3.UnitY : System.Numerics.Vector3.Normalize(u);
        var r = System.Numerics.Vector3.Cross(u, f);
        if (r.LengthSquared() < 1e-12f)
        {
            var fallback = Math.Abs(f.Y) < 0.99f ? System.Numerics.Vector3.UnitY : System.Numerics.Vector3.UnitX;
            r = System.Numerics.Vector3.Cross(fallback, f);
        }
        r = System.Numerics.Vector3.Normalize(r);
        u = System.Numerics.Vector3.Cross(f, r);

        var m = new System.Numerics.Matrix4x4(
            r.X, r.Y, r.Z, 0f,
            u.X, u.Y, u.Z, 0f,
            f.X, f.Y, f.Z, 0f,
            0f, 0f, 0f, 1f);
        var q = System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(m));
        __result = new Quaternion(q.X, q.Y, q.Z, q.W);
        return false;
    }

    private static bool Quat_GetEulerAngles(Quaternion __instance, ref Vector3 __result)
    {
        __result = ToEuler(__instance);
        return false;
    }

    private static Quaternion FromEuler(float x, float y, float z)
    {
        const float deg2Rad = (float)(Math.PI / 180.0);
        var qx = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, x * deg2Rad);
        var qy = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, y * deg2Rad);
        var qz = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, z * deg2Rad);
        var q = System.Numerics.Quaternion.Normalize(qy * qx * qz);
        return new Quaternion(q.X, q.Y, q.Z, q.W);
    }

    private static Vector3 ToEuler(Quaternion rot)
    {
        const float rad2Deg = (float)(180.0 / Math.PI);
        var q = new System.Numerics.Quaternion(rot.x, rot.y, rot.z, rot.w);
        if (q.LengthSquared() < 1e-12f)
        {
            return Vector3.zero;
        }

        q = System.Numerics.Quaternion.Normalize(q);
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

        return new Vector3(WrapDegrees(pitch * rad2Deg), WrapDegrees(yaw * rad2Deg), WrapDegrees(roll * rad2Deg));
    }

    private static float WrapDegrees(float deg)
    {
        deg %= 360f;
        if (deg < 0f)
        {
            deg += 360f;
        }
        return deg;
    }
}
