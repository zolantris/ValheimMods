// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Engine-agnostic static registry for Valheim ZDO-backed power consumer hooks.
  /// Uses <c>object</c> for the ZDO argument so <c>Zolantris.ModUtils</c> remains free of
  /// Valheim assembly references while decoupling callers from concrete PowerSystem RPC/data types.
  /// </summary>
  public static class PowerConsumerHookRegistry
  {
    private static readonly object SyncRoot = new object();
    private static Action<object, bool, bool>? _setConsumerDemandHandler;
    private static Func<object, IPowerConsumerHandle?>? _createConsumerHandleHandler;
    private static Func<GameObject, IPowerConsumerHandle?>? _attachConsumerHandler;
    private static Action<object, IPowerConsumerHandle>? _requestUpdateConsumerHandler;
    private static Action<object>? _registerPowerDataHandler;
    private static Action<GameObject>? _attachPylonHandler;

    public static Action<object, bool, bool>? SetConsumerDemandHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _setConsumerDemandHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _setConsumerDemandHandler = value;
        }
      }
    }

    public static Func<object, IPowerConsumerHandle?>? CreateConsumerHandleHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _createConsumerHandleHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _createConsumerHandleHandler = value;
        }
      }
    }

    public static Func<GameObject, IPowerConsumerHandle?>? AttachConsumerHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _attachConsumerHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _attachConsumerHandler = value;
        }
      }
    }

    public static Action<object, IPowerConsumerHandle>? RequestUpdateConsumerHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _requestUpdateConsumerHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _requestUpdateConsumerHandler = value;
        }
      }
    }

    public static void SetConsumerDemand(object? zdo, bool isDemanding, bool notifyNearby = false)
    {
      if (zdo == null) return;
      Action<object, bool, bool>? handler;
      lock (SyncRoot)
      {
        handler = _setConsumerDemandHandler;
      }

      handler?.Invoke(zdo, isDemanding, notifyNearby);
    }

    public static IPowerConsumerHandle? CreateConsumerHandle(object? zdo)
    {
      if (zdo == null) return null;
      Func<object, IPowerConsumerHandle?>? handler;
      lock (SyncRoot)
      {
        handler = _createConsumerHandleHandler;
      }

      return handler != null ? handler(zdo) : null;
    }

    public static IPowerConsumerHandle? AttachConsumer(GameObject? target)
    {
      if (target == null) return null;
      Func<GameObject, IPowerConsumerHandle?>? handler;
      lock (SyncRoot)
      {
        handler = _attachConsumerHandler;
      }

      return handler != null ? handler(target) : null;
    }

    public static void RequestUpdateConsumer(object? zdo, IPowerConsumerHandle? handle)
    {
      if (zdo == null || handle == null) return;
      Action<object, IPowerConsumerHandle>? handler;
      lock (SyncRoot)
      {
        handler = _requestUpdateConsumerHandler;
      }

      handler?.Invoke(zdo, handle);
    }

    public static Action<object>? RegisterPowerDataHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _registerPowerDataHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _registerPowerDataHandler = value;
        }
      }
    }

    public static void RegisterPowerData(object? zdo)
    {
      if (zdo == null) return;
      Action<object>? handler;
      lock (SyncRoot)
      {
        handler = _registerPowerDataHandler;
      }

      handler?.Invoke(zdo);
    }

    public static Action<GameObject>? AttachPylonHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _attachPylonHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _attachPylonHandler = value;
        }
      }
    }

    public static void AttachPylon(GameObject? prefab)
    {
      if (prefab == null) return;
      Action<GameObject>? handler;
      lock (SyncRoot)
      {
        handler = _attachPylonHandler;
      }

      handler?.Invoke(prefab);
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        _setConsumerDemandHandler = null;
        _createConsumerHandleHandler = null;
        _attachConsumerHandler = null;
        _requestUpdateConsumerHandler = null;
        _registerPowerDataHandler = null;
        _attachPylonHandler = null;
      }
    }
  }
}
