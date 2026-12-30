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
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.lossyScale)), nameof(Tr_GetLossyScale));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.TransformVector), new[] { typeof(Vector3) }), nameof(Tr_TransformVector));
        Patch(harmony, AccessTools.Method(typeof(Transform), nameof(Transform.InverseTransformVector), new[] { typeof(Vector3) }), nameof(Tr_InverseTransformVector));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.hasChanged)), nameof(Tr_GetHasChanged));
        Patch(harmony, AccessTools.PropertySetter(typeof(Transform), nameof(Transform.hasChanged)), nameof(Tr_SetHasChanged));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(Vector3) }), nameof(Quat_EulerVec));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(float), typeof(float), typeof(float) }), nameof(Quat_EulerFloats));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Slerp), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quat_Slerp));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.SlerpUnclamped), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quat_SlerpUnclamped));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.LookRotation), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Quat_LookRotation));
        Patch(harmony, AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Inverse), new[] { typeof(Quaternion) }), nameof(Quat_Inverse));
        Patch(harmony, AccessTools.PropertyGetter(typeof(Quaternion), nameof(Quaternion.eulerAngles)), nameof(Quat_GetEulerAngles));
        Patch(harmony, AccessTools.Method(typeof(Bounds), nameof(Bounds.ClosestPoint), new[] { typeof(Vector3) }), nameof(Bounds_ClosestPoint));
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

    private static bool Tr_GetLossyScale(Transform __instance, ref Vector3 __result)
    {
        var registry = _activeRegistry;
        if (registry == null)
        {
            __result = Vector3.one;
            return false;
        }

        var scale = Vector3.one;
        var current = __instance;
        while (!ReferenceEquals(current, null))
        {
            var state = registry.GetOrCreateTransformState(current);
            scale = new Vector3(
                scale.x * state.LocalScale.x,
                scale.y * state.LocalScale.y,
                scale.z * state.LocalScale.z);
            current = state.Parent;
        }
        __result = scale;
        return false;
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
        __result = SlerpUnclampedImpl(a, b, Mathf.Clamp01(t));
        return false;
    }

    private static bool Quat_SlerpUnclamped(Quaternion a, Quaternion b, float t, ref Quaternion __result)
    {
        __result = SlerpUnclampedImpl(a, b, t);
        return false;
    }

    private static Quaternion SlerpUnclampedImpl(Quaternion a, Quaternion b, float t)
    {
        var qa = new System.Numerics.Quaternion(a.x, a.y, a.z, a.w);
        var qb = new System.Numerics.Quaternion(b.x, b.y, b.z, b.w);
        qa = qa.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qa) : System.Numerics.Quaternion.Identity;
        qb = qb.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qb) : System.Numerics.Quaternion.Identity;

        var dot = System.Numerics.Quaternion.Dot(qa, qb);
        if (dot < 0f)
        {
            qb = new System.Numerics.Quaternion(-qb.X, -qb.Y, -qb.Z, -qb.W);
            dot = -dot;
        }

        if (dot > 0.9995f)
        {
            var lerped = new System.Numerics.Quaternion(
                qa.X + t * (qb.X - qa.X),
                qa.Y + t * (qb.Y - qa.Y),
                qa.Z + t * (qb.Z - qa.Z),
                qa.W + t * (qb.W - qa.W));
            lerped = lerped.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(lerped) : System.Numerics.Quaternion.Identity;
            return new Quaternion(lerped.X, lerped.Y, lerped.Z, lerped.W);
        }

        var theta0 = Math.Acos(Math.Min(1.0, Math.Max(-1.0, dot)));
        var theta = theta0 * t;
        var sinTheta0 = Math.Sin(theta0);
        var s0 = Math.Cos(theta) - dot * Math.Sin(theta) / sinTheta0;
        var s1 = Math.Sin(theta) / sinTheta0;
        var rx = (float)(s0 * qa.X + s1 * qb.X);
        var ry = (float)(s0 * qa.Y + s1 * qb.Y);
        var rz = (float)(s0 * qa.Z + s1 * qb.Z);
        var rw = (float)(s0 * qa.W + s1 * qb.W);
        return new Quaternion(rx, ry, rz, rw);
    }

    private static bool Bounds_ClosestPoint(ref Bounds __instance, Vector3 point, ref Vector3 __result)
    {
        var min = __instance.min;
        var max = __instance.max;
        __result = new Vector3(
            Mathf.Clamp(point.x, min.x, max.x),
            Mathf.Clamp(point.y, min.y, max.y),
            Mathf.Clamp(point.z, min.z, max.z));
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

    private static bool Quat_Inverse(Quaternion rotation, ref Quaternion __result)
    {
        var q = new System.Numerics.Quaternion(rotation.x, rotation.y, rotation.z, rotation.w);
        if (q.LengthSquared() < 1e-12f)
        {
            __result = Quaternion.identity;
            return false;
        }

        var inv = System.Numerics.Quaternion.Inverse(q);
        __result = new Quaternion(inv.X, inv.Y, inv.Z, inv.W);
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
