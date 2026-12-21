using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Headless Harmony-backed UnityEngine harness for unit-testing real GameObject,
/// Transform, Component, and MonoBehaviour code without the Unity Editor.
/// </summary>
public sealed class UnityTestHarness : IDisposable
{
    public const string DefaultHarmonyId = "com.nunity.headless.harness";

    private static readonly object SyncRoot = new();
    private static int _activeRefCount;
    private static Harmony? _sharedHarmony;

    private readonly List<IUnityHarnessModule> _modules = new();
    private bool _disposed;

    /// <summary>
    /// Backing registry storing all simulated objects, transforms, components, and time state.
    /// </summary>
    public UnityObjectRegistry Registry { get; }

    /// <summary>
    /// Lifecycle and coroutine dispatcher bound to this harness.
    /// </summary>
    public UnityLifecycleRunner Lifecycle { get; }

    /// <summary>
    /// The currently active harness instance, or null when none is active.
    /// </summary>
    public static UnityTestHarness? Current { get; private set; }

    public UnityTestHarness()
    {
        Registry = new UnityObjectRegistry();
        Lifecycle = new UnityLifecycleRunner(Registry);

        lock (SyncRoot)
        {
            if (_activeRefCount == 0)
            {
                _sharedHarmony = new Harmony(DefaultHarmonyId);
                UnityHarmonyPatches.ApplyAll(_sharedHarmony);
            }

            _activeRefCount++;
            UnityHarmonyPatches.ActiveRegistry = Registry;
            UnityHarmonyPatches.ActiveLifecycle = Lifecycle;
            Current = this;
        }
    }

    /// <summary>
    /// Installs an extensible module patcher (e.g. PhysicsModule, AudioModule) into this harness.
    /// </summary>
    public UnityTestHarness UseModule(IUnityHarnessModule module)
    {
        if (module == null)
        {
            throw new ArgumentNullException(nameof(module));
        }

        lock (SyncRoot)
        {
            if (_sharedHarmony != null)
            {
                module.Apply(_sharedHarmony, Registry);
            }
            _modules.Add(module);
        }

        return this;
    }

    /// <summary>
    /// Advances one deterministic FixedUpdate step (flushes pending Start calls, runs FixedUpdate,
    /// advances fixedTime and WaitForFixedUpdate coroutines).
    /// </summary>
    public void StepFixedUpdate(float fixedDeltaTime = 0.02f)
    {
        ThrowIfDisposed();
        Lifecycle.StepFixedUpdate(fixedDeltaTime);
    }

    /// <summary>
    /// Advances one deterministic Update step (ticks delayed destroys, flushes pending Start calls,
    /// runs Update, advances time/frameCount and WaitForSeconds/null coroutines).
    /// </summary>
    public void StepUpdate(float deltaTime = 1f / 60f)
    {
        ThrowIfDisposed();
        Lifecycle.StepUpdate(deltaTime);
    }

    /// <summary>
    /// Advances one deterministic LateUpdate step (runs LateUpdate and WaitForEndOfFrame coroutines).
    /// </summary>
    public void StepLateUpdate()
    {
        ThrowIfDisposed();
        Lifecycle.StepLateUpdate();
    }

    /// <summary>
    /// Runs a full simulated frame: <paramref name="fixedSteps"/> FixedUpdate ticks,
    /// followed by one Update and one LateUpdate.
    /// </summary>
    public void StepFrame(float deltaTime = 1f / 60f, int fixedSteps = 1)
    {
        ThrowIfDisposed();
        float fixedDt = fixedSteps > 0 ? deltaTime / fixedSteps : Registry.FixedDeltaTime;
        for (int i = 0; i < fixedSteps; i++)
        {
            Lifecycle.StepFixedUpdate(fixedDt);
        }
        Lifecycle.StepUpdate(deltaTime);
        Lifecycle.StepLateUpdate();
    }

    /// <summary>
    /// Registers an in-memory backing store for an extern property on a Unity component type
    /// (for example <c>Renderer.enabled</c> or <c>AudioSource.volume</c>).
    /// </summary>
    public UnityTestHarness RegisterProperty<TComponent, TValue>(string propertyName, TValue defaultValue = default!)
        where TComponent : Component
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            throw new ArgumentException("Property name cannot be empty.", nameof(propertyName));
        }

        string key = $"{typeof(TComponent).FullName}.{propertyName}";
        var prop = AccessTools.Property(typeof(TComponent), propertyName)
            ?? throw new MissingMemberException(typeof(TComponent).FullName, propertyName);

        lock (SyncRoot)
        {
            if (_sharedHarmony != null)
            {
                var getter = prop.GetGetMethod(nonPublic: true);
                if (getter != null)
                {
                    _sharedHarmony.Patch(getter, prefix: new HarmonyMethod(
                        typeof(DynamicPropertyPatch<TValue>),
                        nameof(DynamicPropertyPatch<TValue>.Getter))
                    {
                        // Store context via closure-free static table
                    });
                    DynamicPropertyPatch<TValue>.Register(getter, key, defaultValue);
                }

                var setter = prop.GetSetMethod(nonPublic: true);
                if (setter != null)
                {
                    _sharedHarmony.Patch(setter, prefix: new HarmonyMethod(
                        typeof(DynamicPropertyPatch<TValue>),
                        nameof(DynamicPropertyPatch<TValue>.Setter)));
                    DynamicPropertyPatch<TValue>.Register(setter, key, defaultValue);
                }
            }
        }

        return this;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        foreach (var module in _modules)
        {
            module.Reset();
        }
        _modules.Clear();

        Lifecycle.Reset();
        Registry.Reset();

        lock (SyncRoot)
        {
            _activeRefCount = Math.Max(0, _activeRefCount - 1);
            if (_activeRefCount == 0)
            {
                _sharedHarmony?.UnpatchAll(DefaultHarmonyId);
                _sharedHarmony = null;
                UnityHarmonyPatches.ActiveRegistry = null;
                UnityHarmonyPatches.ActiveLifecycle = null;
                Current = null;
                DynamicPropertyPatch<object>.ClearAll();
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(UnityTestHarness));
        }
    }
}

internal static class DynamicPropertyPatchRegistry
{
    public static readonly List<Action> ClearActions = new();
}

internal static class DynamicPropertyPatch<TValue>
{
    private static readonly Dictionary<System.Reflection.MethodBase, (string Key, TValue Default)> Bindings = new();
    private static bool _registeredClear;

    public static void Register(System.Reflection.MethodBase method, string key, TValue defaultValue)
    {
        if (!_registeredClear)
        {
            _registeredClear = true;
            DynamicPropertyPatchRegistry.ClearActions.Add(() => Bindings.Clear());
        }
        Bindings[method] = (key, defaultValue);
    }

    public static bool Getter(object __instance, System.Reflection.MethodBase __originalMethod, ref TValue __result)
    {
        var registry = UnityHarmonyPatches.ActiveRegistry;
        if (registry != null && Bindings.TryGetValue(__originalMethod, out var binding))
        {
            if (registry.TryGetCustomProperty(binding.Key, __instance, out var value) && value is TValue typed)
            {
                __result = typed;
            }
            else
            {
                __result = binding.Default;
            }
            return false;
        }
        return true;
    }

    public static bool Setter(object __instance, System.Reflection.MethodBase __originalMethod, TValue value)
    {
        var registry = UnityHarmonyPatches.ActiveRegistry;
        if (registry != null && Bindings.TryGetValue(__originalMethod, out var binding))
        {
            registry.SetCustomProperty(binding.Key, __instance, value);
            return false;
        }
        return true;
    }

    public static void ClearAll()
    {
        foreach (var clear in DynamicPropertyPatchRegistry.ClearActions)
        {
            clear();
        }
    }
}
