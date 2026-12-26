using System;
using System.Collections;
using JetBrains.Annotations;
using UnityEngine;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace Zolantris.ModUtils
{
  public class CoroutineHandle
  {
    [CanBeNull] private readonly MonoBehaviour _owner;
    public Func<IEnumerator, Coroutine>? StartCoroutineOverride;
    public Action<Coroutine>? StopCoroutineOverride;
    public Func<MonoBehaviour?, bool>? IsOwnerAliveOverride;

    public CoroutineHandle(MonoBehaviour owner)
    {
      _owner = owner;
    }

    private bool HasValidOwner()
    {
      if (IsOwnerAliveOverride != null) return IsOwnerAliveOverride(_owner);
      return _owner != null;
    }

    public MonoBehaviour GetOwner()
    {
      return _owner;
    }

    public bool IsRunning => Instance != null;

    public Coroutine Instance { get; private set; }
    private int _runGeneration;

    public bool IsValid(MonoBehaviour? instance)
    {
      if (IsOwnerAliveOverride != null)
      {
        if (!IsOwnerAliveOverride(instance)) return false;
      }
      else if (instance == null)
      {
        return false;
      }
      if (!HasValidOwner()) return false;
      if (!ReferenceEquals(instance, _owner)) return false;
      return true;
    }

    /// <summary>
    ///   Only allow a single instance of the routine to run. By default it will
    ///   restart the current routine.
    /// </summary>
    public void Start(IEnumerator routine, bool shouldStop = true)
    {
      if (shouldStop)
      {
        Stop();
      }
      if (IsRunning)
      {
        return;
      }
      if (HasValidOwner())
      {
        var generation = ++_runGeneration;
        var wrapped = Wrap(routine, generation);
        var started = StartCoroutineOverride != null
          ? StartCoroutineOverride(wrapped)
          : _owner.StartCoroutine(wrapped);
        if (generation == _runGeneration)
        {
          Instance = started;
        }
      }
    }

    public void Stop()
    {
      _runGeneration++;
      if (Instance != null)
      {
        if (HasValidOwner())
        {
          if (StopCoroutineOverride != null)
            StopCoroutineOverride(Instance);
          else
            _owner.StopCoroutine(Instance);
        }
        Instance = null;
      }
    }

    private IEnumerator Wrap(IEnumerator routine, int generation)
    {
      try
      {
        while (true)
        {
          try
          {
            if (!routine.MoveNext())
              break;
          }
          catch (Exception ex)
          {
            LoggerProvider.LogError($"[CoroutineHandle] Exception in coroutine: {ex}");
            break;
          }
          yield return routine.Current;
        }
      }
      finally
      {
        if (generation == _runGeneration)
        {
          _runGeneration++;
          Instance = null;
        }
      }
    }
  }
}