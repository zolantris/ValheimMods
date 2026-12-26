#region

using System;
using UnityEngine;

#endregion

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace Zolantris.ModUtils
{
  public class SingletonBehaviour<T> : MonoBehaviour where T : SingletonBehaviour<T>
  {
    public static T? Instance { get; protected set; }
    public static Action<MonoBehaviour> DestroyAction = m => Destroy(m.gameObject);
    public static Action<MonoBehaviour> PersistAction = m => DontDestroyOnLoad(m.gameObject);
    internal static bool UseReferenceEqualityForTesting;

    public virtual void Awake()
    {
      var hasExisting = UseReferenceEqualityForTesting
        ? !ReferenceEquals(Instance, null) && !ReferenceEquals(Instance, this)
        : Instance != null && Instance != this;
      if (hasExisting)
      {
        DestroyAction(this); // Destroy the whole GameObject, not just the component
        return;
      }

      Instance = (T)this;
      PersistAction(this); // Persist across scenes
      OnAwake();
      OnPostAwake?.Invoke();
    }

    protected virtual void OnDestroy()
    {
      // Only clear if this instance is the current one
      if (Instance == this)
        Instance = null;
    }

    public static event Action? OnPostAwake;

    // For Editor/Domain reloads, re-create singleton if missing
#if UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EditorDomainReloadInit()
    {
      if (Instance == null)
      {
        var go = new GameObject(typeof(T).Name);
        Instance = go.AddComponent<T>();
        DontDestroyOnLoad(go);
        Instance?.OnAwake();
        OnPostAwake?.Invoke();
      }
    }
#endif

    public virtual void OnAwake() { }
  }
}