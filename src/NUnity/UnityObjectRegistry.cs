using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace NUnity;

/// <summary>
/// Reference-identity equality comparer so internal registries never recurse
/// through UnityEngine.Object.Equals / CompareBaseObjects.
/// </summary>
internal sealed class RefComparer<T> : IEqualityComparer<T> where T : class
{
    public static readonly RefComparer<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
}

/// <summary>
/// In-memory backing store for simulated Unity objects, component graphs,
/// transform hierarchies, fake-null lifetime state, and deterministic simulation time.
/// </summary>
public sealed class UnityObjectRegistry
{
    public sealed class TransformState
    {
        public Vector3 LocalPosition = Vector3.zero;
        public Quaternion LocalRotation = Quaternion.identity;
        public Vector3 LocalScale = Vector3.one;
        public Transform? Parent;
        public readonly List<Transform> Children = new();
    }

    public sealed class DelayedDestroyEntry
    {
        public UnityEngine.Object Target = null!;
        public float RemainingSeconds;
    }

    // Object metadata
    private readonly Dictionary<UnityEngine.Object, string> _names = new(RefComparer<UnityEngine.Object>.Instance);
    private readonly Dictionary<UnityEngine.Object, int> _instanceIds = new(RefComparer<UnityEngine.Object>.Instance);
    private int _nextInstanceId = 1;
    private readonly HashSet<UnityEngine.Object> _destroyed = new(RefComparer<UnityEngine.Object>.Instance);
    private readonly HashSet<UnityEngine.Object> _dontDestroyOnLoad = new(RefComparer<UnityEngine.Object>.Instance);
    private readonly List<DelayedDestroyEntry> _delayedDestroys = new();

    // GameObject / Component graph
    private readonly List<GameObject> _gameObjects = new();
    private readonly Dictionary<GameObject, List<Component>> _components = new(RefComparer<GameObject>.Instance);
    private readonly Dictionary<Component, GameObject> _owners = new(RefComparer<Component>.Instance);
    private readonly Dictionary<GameObject, Transform> _transforms = new(RefComparer<GameObject>.Instance);
    private readonly Dictionary<Transform, TransformState> _transformStates = new(RefComparer<Transform>.Instance);

    // Active / enabled / tag / layer state
    private readonly Dictionary<GameObject, bool> _activeSelf = new(RefComparer<GameObject>.Instance);
    private readonly Dictionary<GameObject, string> _tags = new(RefComparer<GameObject>.Instance);
    private readonly Dictionary<GameObject, int> _layers = new(RefComparer<GameObject>.Instance);
    private readonly Dictionary<Behaviour, bool> _enabled = new(RefComparer<Behaviour>.Instance);

    // Custom consumer property backing stores: (target, key) -> value
    private readonly Dictionary<string, Dictionary<object, object?>> _customProperties = new();

    // Deterministic Time clock
    public float TimeSeconds { get; set; }
    public float FixedTimeSeconds { get; set; }
    public float DeltaTime { get; set; } = 1f / 60f;
    public float UnscaledDeltaTime { get; set; } = 1f / 60f;
    public float FixedDeltaTime { get; set; } = 0.02f;
    public float TimeScale { get; set; } = 1f;
    public float RealtimeSinceStartup { get; set; }
    public int FrameCount { get; set; }

    public IReadOnlyList<GameObject> GameObjects => _gameObjects;
    public IReadOnlyCollection<UnityEngine.Object> DontDestroyOnLoadObjects => _dontDestroyOnLoad;

    public void RegisterGameObject(GameObject go, Transform transform, string? name = null)
    {
        if (!_components.ContainsKey(go))
        {
            _gameObjects.Add(go);
            _components[go] = new List<Component> { transform };
        }

        _owners[transform] = go;
        _transforms[go] = transform;
        _transformStates[transform] = new TransformState();
        _activeSelf[go] = true;
        _tags[go] = "Untagged";
        _layers[go] = 0;
        _names[go] = name ?? "New Game Object";
    }

    public void RegisterComponent(GameObject go, Component component)
    {
        if (!_components.TryGetValue(go, out var list))
        {
            list = new List<Component>();
            _components[go] = list;
            if (!_gameObjects.Contains(go))
            {
                _gameObjects.Add(go);
            }
        }

        list.Add(component);
        _owners[component] = go;
        if (component is Behaviour behaviour)
        {
            _enabled[behaviour] = true;
        }
    }

    public bool TryGetComponents(GameObject go, out List<Component> components)
        => _components.TryGetValue(go, out components!);

    public bool TryGetOwner(Component component, out GameObject owner)
        => _owners.TryGetValue(component, out owner!);

    public bool TryGetTransform(GameObject go, out Transform transform)
        => _transforms.TryGetValue(go, out transform!);

    public TransformState GetOrCreateTransformState(Transform transform)
    {
        if (!_transformStates.TryGetValue(transform, out var state))
        {
            state = new TransformState();
            _transformStates[transform] = state;
        }
        return state;
    }

    public bool TryGetTransformState(Transform transform, out TransformState state)
        => _transformStates.TryGetValue(transform, out state!);

    public string GetName(UnityEngine.Object obj)
    {
        if (obj is Component comp && _owners.TryGetValue(comp, out var owner) && _names.TryGetValue(owner, out var ownerName))
        {
            return ownerName;
        }

        if (_names.TryGetValue(obj, out var name))
        {
            return name;
        }

        return string.Empty;
    }

    public void SetName(UnityEngine.Object obj, string value)
    {
        var normalized = value ?? string.Empty;
        if (obj is Component comp && _owners.TryGetValue(comp, out var owner))
        {
            _names[owner] = normalized;
            return;
        }

        _names[obj] = normalized;
    }

    public string GetTag(GameObject go) => _tags.TryGetValue(go, out var tag) ? tag : "Untagged";
    public void SetTag(GameObject go, string tag) => _tags[go] = tag ?? "Untagged";

    public int GetLayer(GameObject go) => _layers.TryGetValue(go, out var layer) ? layer : 0;
    public void SetLayer(GameObject go, int layer) => _layers[go] = layer;

    public bool GetActiveSelf(GameObject go) => _activeSelf.TryGetValue(go, out var active) && active;

    public void SetActiveSelf(GameObject go, bool value) => _activeSelf[go] = value;

    public bool IsActiveInHierarchy(GameObject go)
    {
        if (IsDestroyed(go) || !GetActiveSelf(go))
        {
            return false;
        }

        if (!_transforms.TryGetValue(go, out var tr))
        {
            return true;
        }

        var parent = GetOrCreateTransformState(tr).Parent;
        while (!ReferenceEquals(parent, null))
        {
            if (!_owners.TryGetValue(parent, out var parentGo) || IsDestroyed(parentGo) || !GetActiveSelf(parentGo))
            {
                return false;
            }
            parent = GetOrCreateTransformState(parent).Parent;
        }

        return true;
    }

    public bool GetEnabled(Behaviour behaviour)
        => !_destroyed.Contains(behaviour) && (!_enabled.TryGetValue(behaviour, out var enabled) || enabled);

    public void SetEnabled(Behaviour behaviour, bool value) => _enabled[behaviour] = value;

    public bool IsActiveAndEnabled(Behaviour behaviour)
    {
        if (_destroyed.Contains(behaviour) || !GetEnabled(behaviour))
        {
            return false;
        }

        return _owners.TryGetValue(behaviour, out var owner) && IsActiveInHierarchy(owner);
    }

    public bool IsAlive(UnityEngine.Object? obj)
        => !ReferenceEquals(obj, null) && !_destroyed.Contains(obj);

    public bool IsDestroyed(UnityEngine.Object obj)
        => _destroyed.Contains(obj);

    public int GetInstanceId(UnityEngine.Object obj)
    {
        if (!_instanceIds.TryGetValue(obj, out var id))
        {
            id = _nextInstanceId++;
            _instanceIds[obj] = id;
        }
        return id;
    }

    public void MarkDestroyed(UnityEngine.Object obj)
    {
        _destroyed.Add(obj);
        _dontDestroyOnLoad.Remove(obj);
    }

    public void MarkDontDestroyOnLoad(UnityEngine.Object obj)
    {
        if (!IsDestroyed(obj))
        {
            _dontDestroyOnLoad.Add(obj);
        }
    }

    public void ScheduleDestroy(UnityEngine.Object obj, float delaySeconds)
    {
        _delayedDestroys.Add(new DelayedDestroyEntry
        {
            Target = obj,
            RemainingSeconds = delaySeconds
        });
    }

    public List<UnityEngine.Object> TickDelayedDestroys(float deltaTime)
    {
        var ready = new List<UnityEngine.Object>();
        for (int i = _delayedDestroys.Count - 1; i >= 0; i--)
        {
            var entry = _delayedDestroys[i];
            entry.RemainingSeconds -= deltaTime;
            if (entry.RemainingSeconds <= 0f)
            {
                ready.Add(entry.Target);
                _delayedDestroys.RemoveAt(i);
            }
        }
        return ready;
    }

    public void RemoveFromParent(Transform child)
    {
        var state = GetOrCreateTransformState(child);
        if (!ReferenceEquals(state.Parent, null) && _transformStates.TryGetValue(state.Parent, out var parentState))
        {
            parentState.Children.Remove(child);
        }
        state.Parent = null;
    }

    public void SetCustomProperty(string key, object target, object? value)
    {
        if (!_customProperties.TryGetValue(key, out var map))
        {
            map = new Dictionary<object, object?>(RefComparer<object>.Instance);
            _customProperties[key] = map;
        }
        map[target] = value;
    }

    public bool TryGetCustomProperty(string key, object target, out object? value)
    {
        if (_customProperties.TryGetValue(key, out var map) && map.TryGetValue(target, out value))
        {
            return true;
        }
        value = null;
        return false;
    }

    public void Reset()
    {
        _names.Clear();
        _instanceIds.Clear();
        _nextInstanceId = 1;
        _destroyed.Clear();
        _dontDestroyOnLoad.Clear();
        _delayedDestroys.Clear();
        _gameObjects.Clear();
        _components.Clear();
        _owners.Clear();
        _transforms.Clear();
        _transformStates.Clear();
        _activeSelf.Clear();
        _tags.Clear();
        _layers.Clear();
        _enabled.Clear();
        _customProperties.Clear();

        TimeSeconds = 0f;
        FixedTimeSeconds = 0f;
        DeltaTime = 1f / 60f;
        UnscaledDeltaTime = 1f / 60f;
        FixedDeltaTime = 0.02f;
        TimeScale = 1f;
        RealtimeSinceStartup = 0f;
        FrameCount = 0;
    }
}
