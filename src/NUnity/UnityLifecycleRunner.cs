using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Drives Unity MonoBehaviour lifecycle callbacks (Awake, OnEnable, Start, FixedUpdate,
/// Update, LateUpdate, OnDisable, OnDestroy) and deterministic coroutines.
/// </summary>
public sealed class UnityLifecycleRunner
{
    private const BindingFlags LifecycleFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly FieldInfo? WaitForSecondsField =
        typeof(WaitForSeconds).GetField("m_Seconds", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private sealed class CoroutineEntry
    {
        public MonoBehaviour Owner = null!;
        public Coroutine Handle = null!;
        public IEnumerator Root = null!;
        public readonly Stack<IEnumerator> Stack = new();
        public float WaitSecondsRemaining;
        public bool WaitingForFixedUpdate;
        public bool WaitingForEndOfFrame;
        public bool Stopped;
    }

    private readonly UnityObjectRegistry _registry;
    private readonly List<MonoBehaviour> _behaviours = new();
    private readonly HashSet<MonoBehaviour> _awakened = new(RefComparer<MonoBehaviour>.Instance);
    private readonly HashSet<MonoBehaviour> _enabledNotified = new(RefComparer<MonoBehaviour>.Instance);
    private readonly HashSet<MonoBehaviour> _started = new(RefComparer<MonoBehaviour>.Instance);
    private readonly HashSet<MonoBehaviour> _pendingStart = new(RefComparer<MonoBehaviour>.Instance);
    private readonly HashSet<UnityEngine.Object> _destroying = new(RefComparer<UnityEngine.Object>.Instance);
    private readonly Dictionary<(Type, string), MethodInfo?> _methodCache = new();
    private readonly List<CoroutineEntry> _coroutines = new();

    public UnityLifecycleRunner(UnityObjectRegistry registry)
    {
        _registry = registry;
    }

    public void RegisterBehaviour(MonoBehaviour behaviour)
    {
        if (!_behaviours.Contains(behaviour))
        {
            _behaviours.Add(behaviour);
        }

        if (_registry.TryGetOwner(behaviour, out var owner) && _registry.IsActiveInHierarchy(owner))
        {
            EnsureAwake(behaviour);
            if (_registry.GetEnabled(behaviour))
            {
                EnsureEnabled(behaviour);
                EnqueueStart(behaviour);
            }
        }
    }

    public void OnActiveOrEnabledChanged(GameObject root)
    {
        // Collect subtree depth-first so parents transition before children (matching Unity)
        var visited = new List<GameObject>();
        CollectSubtree(root, visited);

        foreach (var go in visited)
        {
            if (!_registry.TryGetComponents(go, out var comps))
            {
                continue;
            }

            bool activeInHierarchy = _registry.IsActiveInHierarchy(go);
            foreach (var comp in comps.ToArray())
            {
                if (comp is not MonoBehaviour mb || _registry.IsDestroyed(mb))
                {
                    continue;
                }

                bool shouldBeActive = activeInHierarchy && _registry.GetEnabled(mb);
                if (shouldBeActive)
                {
                    EnsureAwake(mb);
                    EnsureEnabled(mb);
                    EnqueueStart(mb);
                }
                else
                {
                    EnsureDisabled(mb);
                }
            }
        }
    }

    public void OnBehaviourEnabledChanged(Behaviour behaviour, bool newEnabled)
    {
        if (behaviour is not MonoBehaviour mb || _registry.IsDestroyed(mb))
        {
            return;
        }

        bool activeInHierarchy = _registry.TryGetOwner(mb, out var owner) && _registry.IsActiveInHierarchy(owner);
        if (newEnabled && activeInHierarchy)
        {
            EnsureAwake(mb);
            EnsureEnabled(mb);
            EnqueueStart(mb);
        }
        else if (!newEnabled)
        {
            EnsureDisabled(mb);
        }
    }

    public void FlushPendingStarts()
    {
        if (_pendingStart.Count == 0)
        {
            return;
        }

        var snapshot = _behaviours.ToArray();
        foreach (var mb in snapshot)
        {
            if (!_pendingStart.Contains(mb))
            {
                continue;
            }

            if (_registry.IsDestroyed(mb) || !_registry.IsActiveAndEnabled(mb))
            {
                continue;
            }

            _pendingStart.Remove(mb);
            if (_started.Add(mb))
            {
                InvokeLifecycle(mb, "Start");
            }
        }
    }

    public void StepFixedUpdate(float fixedDeltaTime)
    {
        _registry.FixedDeltaTime = fixedDeltaTime;
        FlushPendingStarts();

        var snapshot = _behaviours.ToArray();
        foreach (var mb in snapshot)
        {
            if (_registry.IsActiveAndEnabled(mb))
            {
                InvokeLifecycle(mb, "FixedUpdate");
            }
        }

        _registry.FixedTimeSeconds += fixedDeltaTime * _registry.TimeScale;
        TickCoroutines(fixedDeltaTime * _registry.TimeScale, isFixedUpdate: true, isEndOfFrame: false);
    }

    public void StepUpdate(float deltaTime)
    {
        _registry.UnscaledDeltaTime = deltaTime;
        _registry.DeltaTime = deltaTime * _registry.TimeScale;

        // Tick delayed destroys before Update
        var ready = _registry.TickDelayedDestroys(_registry.DeltaTime);
        foreach (var target in ready)
        {
            DestroyImmediate(target);
        }

        FlushPendingStarts();

        var snapshot = _behaviours.ToArray();
        foreach (var mb in snapshot)
        {
            if (_registry.IsActiveAndEnabled(mb))
            {
                InvokeLifecycle(mb, "Update");
            }
        }

        _registry.TimeSeconds += _registry.DeltaTime;
        _registry.RealtimeSinceStartup += deltaTime;
        _registry.FrameCount++;

        TickCoroutines(_registry.DeltaTime, isFixedUpdate: false, isEndOfFrame: false);
    }

    public void StepLateUpdate()
    {
        var snapshot = _behaviours.ToArray();
        foreach (var mb in snapshot)
        {
            if (_registry.IsActiveAndEnabled(mb))
            {
                InvokeLifecycle(mb, "LateUpdate");
            }
        }

        TickCoroutines(0f, isFixedUpdate: false, isEndOfFrame: true);
    }

    public void DestroyImmediate(UnityEngine.Object target)
    {
        if (ReferenceEquals(target, null) || _registry.IsDestroyed(target) || !_destroying.Add(target))
        {
            return;
        }

        try
        {
            if (target is GameObject go)
            {
                DestroyGameObjectRecursive(go);
                return;
            }

            if (target is Component comp)
            {
                if (comp is MonoBehaviour mb)
                {
                    StopAllCoroutines(mb);
                    EnsureDisabled(mb);
                    if (_awakened.Contains(mb))
                    {
                        InvokeLifecycle(mb, "OnDestroy");
                    }
                    _behaviours.Remove(mb);
                    _awakened.Remove(mb);
                    _enabledNotified.Remove(mb);
                    _started.Remove(mb);
                    _pendingStart.Remove(mb);
                }

                if (_registry.TryGetOwner(comp, out var owner) && _registry.TryGetComponents(owner, out var list))
                {
                    list.Remove(comp);
                }
                _registry.MarkDestroyed(comp);
                return;
            }

            _registry.MarkDestroyed(target);
        }
        finally
        {
            _destroying.Remove(target);
        }
    }

    public Coroutine StartCoroutine(MonoBehaviour owner, IEnumerator routine)
    {
        if (routine == null)
        {
            throw new ArgumentNullException(nameof(routine));
        }

        var handle = (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
        var entry = new CoroutineEntry
        {
            Owner = owner,
            Handle = handle,
            Root = routine
        };
        entry.Stack.Push(routine);
        _coroutines.Add(entry);

        // Unity runs the first segment of a coroutine synchronously on StartCoroutine
        AdvanceCoroutine(entry);
        return handle;
    }

    public void StopCoroutine(MonoBehaviour owner, Coroutine? handle)
    {
        if (handle == null)
        {
            return;
        }

        foreach (var entry in _coroutines)
        {
            if (ReferenceEquals(entry.Owner, owner) && ReferenceEquals(entry.Handle, handle))
            {
                entry.Stopped = true;
            }
        }
    }

    public void StopCoroutine(MonoBehaviour owner, IEnumerator? routine)
    {
        if (routine == null)
        {
            return;
        }

        foreach (var entry in _coroutines)
        {
            if (ReferenceEquals(entry.Owner, owner) && ReferenceEquals(entry.Root, routine))
            {
                entry.Stopped = true;
            }
        }
    }

    public void StopAllCoroutines(MonoBehaviour owner)
    {
        foreach (var entry in _coroutines)
        {
            if (ReferenceEquals(entry.Owner, owner))
            {
                entry.Stopped = true;
            }
        }
    }

    public void Reset()
    {
        _behaviours.Clear();
        _awakened.Clear();
        _enabledNotified.Clear();
        _started.Clear();
        _pendingStart.Clear();
        _destroying.Clear();
        _coroutines.Clear();
    }

    private void DestroyGameObjectRecursive(GameObject go)
    {
        if (_registry.IsDestroyed(go))
        {
            return;
        }

        var addedGuard = _destroying.Add(go);
        try
        {
            if (_registry.TryGetTransform(go, out var tr))
            {
                var state = _registry.GetOrCreateTransformState(tr);
                var childrenSnapshot = state.Children.ToArray();
                foreach (var childTr in childrenSnapshot)
                {
                    if (_registry.TryGetOwner(childTr, out var childGo))
                    {
                        DestroyGameObjectRecursive(childGo);
                    }
                }
                _registry.RemoveFromParent(tr);
            }

            if (_registry.TryGetComponents(go, out var comps))
            {
                foreach (var comp in comps.ToArray())
                {
                    if (comp is MonoBehaviour mb && _destroying.Add(mb))
                    {
                        try
                        {
                            StopAllCoroutines(mb);
                            EnsureDisabled(mb);
                            if (_awakened.Contains(mb))
                            {
                                InvokeLifecycle(mb, "OnDestroy");
                            }
                            _behaviours.Remove(mb);
                            _awakened.Remove(mb);
                            _enabledNotified.Remove(mb);
                            _started.Remove(mb);
                            _pendingStart.Remove(mb);
                        }
                        finally
                        {
                            _destroying.Remove(mb);
                        }
                    }
                    _registry.MarkDestroyed(comp);
                }
            }

            _registry.MarkDestroyed(go);
        }
        finally
        {
            if (addedGuard)
            {
                _destroying.Remove(go);
            }
        }
    }

    private void CollectSubtree(GameObject root, List<GameObject> results)
    {
        if (_registry.IsDestroyed(root))
        {
            return;
        }

        results.Add(root);
        if (_registry.TryGetTransform(root, out var tr) && _registry.TryGetTransformState(tr, out var state))
        {
            foreach (var child in state.Children)
            {
                if (_registry.TryGetOwner(child, out var childGo))
                {
                    CollectSubtree(childGo, results);
                }
            }
        }
    }

    private void EnsureAwake(MonoBehaviour mb)
    {
        if (_awakened.Add(mb))
        {
            InvokeLifecycle(mb, "Awake");
        }
    }

    private void EnsureEnabled(MonoBehaviour mb)
    {
        if (!_registry.IsDestroyed(mb) && _enabledNotified.Add(mb))
        {
            InvokeLifecycle(mb, "OnEnable");
        }
    }

    private void EnsureDisabled(MonoBehaviour mb)
    {
        if (_enabledNotified.Remove(mb))
        {
            InvokeLifecycle(mb, "OnDisable");
        }
    }

    private void EnqueueStart(MonoBehaviour mb)
    {
        if (!_started.Contains(mb))
        {
            _pendingStart.Add(mb);
        }
    }

    private void InvokeLifecycle(MonoBehaviour target, string methodName)
    {
        var method = FindLifecycleMethod(target.GetType(), methodName);
        if (method == null)
        {
            return;
        }

        try
        {
            method.Invoke(target, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    private MethodInfo? FindLifecycleMethod(Type type, string methodName)
    {
        var key = (type, methodName);
        if (_methodCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        MethodInfo? found = null;
        var current = type;
        while (current != null && current != typeof(MonoBehaviour) && current != typeof(object))
        {
            found = current.GetMethod(methodName, LifecycleFlags | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (found != null)
            {
                break;
            }
            current = current.BaseType;
        }

        _methodCache[key] = found;
        return found;
    }

    private void TickCoroutines(float deltaTime, bool isFixedUpdate, bool isEndOfFrame)
    {
        if (_coroutines.Count == 0)
        {
            return;
        }

        var snapshot = _coroutines.ToArray();
        foreach (var entry in snapshot)
        {
            if (entry.Stopped || _registry.IsDestroyed(entry.Owner))
            {
                _coroutines.Remove(entry);
                continue;
            }

            if (isFixedUpdate)
            {
                if (!entry.WaitingForFixedUpdate)
                {
                    continue;
                }
                entry.WaitingForFixedUpdate = false;
                AdvanceCoroutine(entry);
                continue;
            }

            if (isEndOfFrame)
            {
                if (!entry.WaitingForEndOfFrame)
                {
                    continue;
                }
                entry.WaitingForEndOfFrame = false;
                AdvanceCoroutine(entry);
                continue;
            }

            if (entry.WaitingForFixedUpdate || entry.WaitingForEndOfFrame)
            {
                continue;
            }

            if (entry.WaitSecondsRemaining > 0f)
            {
                entry.WaitSecondsRemaining -= deltaTime;
                if (entry.WaitSecondsRemaining > 0f)
                {
                    continue;
                }
            }

            AdvanceCoroutine(entry);
        }
    }

    private void AdvanceCoroutine(CoroutineEntry entry)
    {
        while (!entry.Stopped && entry.Stack.Count > 0)
        {
            var top = entry.Stack.Peek();
            if (!top.MoveNext())
            {
                entry.Stack.Pop();
                continue;
            }

            var yielded = top.Current;
            switch (yielded)
            {
                case null:
                    return;
                case WaitForFixedUpdate:
                    entry.WaitingForFixedUpdate = true;
                    return;
                case WaitForEndOfFrame:
                    entry.WaitingForEndOfFrame = true;
                    return;
                case WaitForSeconds wfs:
                    entry.WaitSecondsRemaining = GetWaitSeconds(wfs);
                    if (entry.WaitSecondsRemaining <= 0f)
                    {
                        return;
                    }
                    return;
                case IEnumerator nested:
                    entry.Stack.Push(nested);
                    continue;
                default:
                    return;
            }
        }

        _coroutines.Remove(entry);
    }

    private static float GetWaitSeconds(WaitForSeconds wfs)
    {
        if (WaitForSecondsField != null)
        {
            return (float)(WaitForSecondsField.GetValue(wfs) ?? 0f);
        }
        return 0f;
    }
}
