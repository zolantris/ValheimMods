using PowerSystem.Integrations;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UnityEngine;
using PowerSystem.Compute;
using Zolantris.ModUtils;
namespace PowerSystem.Services;

/// <summary>
/// Meant for Valheim objects and bridging between valheim objects and our network data.
/// </summary>
public static class PowerSystemRegistry
{
  // Backing sets/maps (all use reference or value equality)
  internal static readonly Dictionary<ZDOID, PowerNetworkData> _byZdoId = new();
  internal static readonly Dictionary<PowerSystemComputeData, PowerNetworkData> _byData = new();

  // precomputed lists for quick lookups
  internal static readonly List<PowerStorageData> _storages = new();
  internal static readonly List<PowerSourceData> _sources = new();
  internal static readonly List<PowerConduitData> _conduits = new();
  internal static readonly List<PowerConsumerData> _consumers = new();
  internal static readonly List<PowerPylonData> _pylons = new();
  internal static readonly List<PowerShieldGeneratorData> _shieldGenerators = new();
  internal static readonly List<PowerShieldEmitterData> _shieldEmitters = new();

  // linq batches for common types, for faster lookups
  private static readonly Dictionary<Type, IList> _typeBatches = new();

  // Register new PowerNetworkData (called during ZDO spawn/load)
  public static PowerNetworkData Register(ZDO zdo, PowerSystemComputeData data)
  {
    var d = new PowerNetworkData(zdo, data);
    _byZdoId[d.Zdoid] = d;
    _byData[d.Data] = d;

    // Add to precomputed list by type
    if (data is PowerStorageData storage) _storages.Add(storage);
    else if (data is PowerSourceData source) _sources.Add(source);
    else if (data is PowerConduitData conduit) _conduits.Add(conduit);
    else if (data is PowerConsumerData consumer) _consumers.Add(consumer);
    else if (data is PowerPylonData pylon) _pylons.Add(pylon);
    else if (data is PowerShieldGeneratorData shieldGenerator) _shieldGenerators.Add(shieldGenerator);
    else if (data is PowerShieldEmitterData shieldEmitter) _shieldEmitters.Add(shieldEmitter);

    PowerNetworkRebuildScheduler.Trigger();

    return d;
  }

  public static void Unregister(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return;

    if (!_byZdoId.TryGetValue(zdo.m_uid, out var d))
    {
      PowerNetworkRebuildScheduler.Trigger();
      return;
    }

    _byZdoId.Remove(d.Zdoid);
    _byData.Remove(d.Data);

    // Remove from precomputed list by type
    if (d.Data is PowerStorageData storage) _storages.Remove(storage);
    else if (d.Data is PowerSourceData source) _sources.Remove(source);
    else if (d.Data is PowerConduitData conduit) _conduits.Remove(conduit);
    else if (d.Data is PowerConsumerData consumer) _consumers.Remove(consumer);
    else if (d.Data is PowerPylonData pylon) _pylons.Remove(pylon);
    else if (d.Data is PowerShieldGeneratorData shieldGenerator) _shieldGenerators.Remove(shieldGenerator);
    else if (d.Data is PowerShieldEmitterData shieldEmitter) _shieldEmitters.Remove(shieldEmitter);

    PowerNetworkRebuildScheduler.Trigger();
  }

  public static IReadOnlyList<PowerStorageData> GetAllStorages()
  {
    return _storages;
  }
  public static IReadOnlyList<PowerSourceData> GetAllSources()
  {
    return _sources;
  }
  public static IReadOnlyList<PowerConduitData> GetAllConduits()
  {
    return _conduits;
  }
  public static IReadOnlyList<PowerConsumerData> GetAllConsumers()
  {
    return _consumers;
  }
  public static IReadOnlyList<PowerPylonData> GetAllPylons()
  {
    return _pylons;
  }
  public static IReadOnlyList<PowerShieldGeneratorData> GetAllShieldGenerators()
  {
    return _shieldGenerators;
  }
  public static IReadOnlyList<PowerShieldEmitterData> GetAllShieldEmitters()
  {
    return _shieldEmitters;
  }

  // Optionally: get all PowerNetworkData or raw PowerSystemComputeData
  public static IReadOnlyCollection<PowerNetworkData> GetAll()
  {
    return _byZdoId.Values;
  }

  private static readonly List<ZDO> _zdoBuffer = new();

  /// <summary>
  /// This gets all zdos and is optimized to not allocate per call
  /// </summary>
  /// <returns></returns>
  public static IReadOnlyCollection<ZDO> GetAllZDOs()
  {
    _zdoBuffer.Clear();

    foreach (var zdoId in _byZdoId.Keys)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        _zdoBuffer.Add(zdo);
      }
    }

    return _zdoBuffer;
  }

  public static IReadOnlyCollection<PowerSystemComputeData> GetAllData()
  {
    return _byData.Keys;
  }


  public static IReadOnlyList<T> GetAllOfType<T>() where T : PowerSystemComputeData
  {
    if (typeof(T) == typeof(PowerStorageData)) return (IReadOnlyList<T>)_storages;
    if (typeof(T) == typeof(PowerSourceData)) return (IReadOnlyList<T>)_sources;
    if (typeof(T) == typeof(PowerConduitData)) return (IReadOnlyList<T>)_conduits;
    if (typeof(T) == typeof(PowerConsumerData)) return (IReadOnlyList<T>)_consumers;
    if (typeof(T) == typeof(PowerPylonData)) return (IReadOnlyList<T>)_pylons;
    if (typeof(T) == typeof(PowerShieldGeneratorData)) return (IReadOnlyList<T>)_shieldGenerators;
    if (typeof(T) == typeof(PowerShieldEmitterData)) return (IReadOnlyList<T>)_shieldEmitters;

    // fallback: slow path, dynamically filter and cache for less common types
    if (!_typeBatches.TryGetValue(typeof(T), out var batch))
    {
      var list = _byData.Keys.OfType<T>().ToList();
      _typeBatches[typeof(T)] = list;
      return list;
    }
    return (IReadOnlyList<T>)batch;
  }

  public static bool ContainsZDO(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    var zdoId = zdo.m_uid;
    return _byZdoId.ContainsKey(zdoId);
  }

  public static bool TryGetByZdo(ZDO? zdo, [NotNullWhen(true)] out PowerNetworkData? data)
  {
    data = null;
    if (zdo == null || !zdo.IsValid()) return false;
    return _byZdoId.TryGetValue(zdo.m_uid, out data);
  }
  public static bool TryGetByZdoid(ZDOID? zdoid, [NotNullWhen(true)] out PowerNetworkData? data)
  {
    data = null;
    if (zdoid == null) return false;
    return _byZdoId.TryGetValue(zdoid.Value, out data);
  }
  public static bool TryGetByData(PowerSystemComputeData? data, [NotNullWhen(true)] out PowerNetworkData? pnd)
  {
    pnd = null;
    if (data == null) return false;
    return _byData.TryGetValue(data, out pnd);
  }

  // (Optional) TryGet with type constraint for Data
  public static bool TryGetData<T>(ZDO? zdo, [NotNullWhen(true)] out T? typedData) where T : PowerSystemComputeData
  {
    typedData = null;
    if (zdo == null) return false;
    if (TryGetByZdo(zdo, out var pnd) && pnd.Data is T t)
    {
      typedData = t;
      return true;
    }
    typedData = null;
    return false;
  }

  // for component Integrations to avoid desyncs and gross per-component logic to wait for data.

  public static float MaxPowerSystemCoroutineWaitTime = 10000f;

  /// <summary>
  /// Waits for the PowerStorageData for this ZNetView to be available, then invokes the callback.
  ///
  /// Bails if MonoBehavior is null or the ZNetView is null or zdo is null or data is null or data is mismatched.
  /// </summary>
  public static Coroutine WaitForPowerSystemNodeData<T>(this MonoBehaviour runner, Action<T> onAvailable) where T : PowerSystemComputeData
  {
    return runner.StartCoroutine(WaitForNodeData(runner, onAvailable));
  }

  public static Coroutine WaitForPowerSystemNodeData<T>(this MonoBehaviour runner, Action<T, ZNetView> onAvailable) where T : PowerSystemComputeData
  {
    return runner.StartCoroutine(WaitForNodeData(runner, onAvailable));
  }

  public static IEnumerator WaitForNodeData<T>(MonoBehaviour runner, Action<T> onAvailable) where T : PowerSystemComputeData
  {
    yield return WaitForNodeData<T>(runner, (data, _) =>
    {
      onAvailable.Invoke(data);
    });
  }
  /// <summary>
  /// Coroutine: Waits until a ZDO is registered in the PowerSystemRegistry,
  /// then returns the strongly typed PowerData via callback or as yield return.
  /// </summary>
  public static IEnumerator WaitForNodeData<T>(MonoBehaviour runner, Action<T, ZNetView> onAvailable) where T : PowerSystemComputeData
  {
    ZNetView? netView = null;
    yield return PowerNetViewHelpers.WaitForPowerZNetView(runner, (nv) =>
    {
      netView = nv;
    });

    if (netView == null)
    {
      yield break;
    }

    // attempt to self-register the node. If it is not present this is critical.
    PowerSystemClusterManager.RegisterPowerData(netView.GetZDO());

    var timer = Stopwatch.StartNew();

    T data = null;
    // Poll until the node is registered
    while (runner != null && timer.ElapsedMilliseconds < MaxPowerSystemCoroutineWaitTime && !TryGetData(netView.GetZDO(), out data))
      yield return null;

    if (runner == null)
    {
#if DEBUG
      LoggerProvider.LogDebug("Runner is null, aborting WaitForNodeData");
#endif
      yield break;
    }
    if (data == null || data is not T)
    {
      timer.Stop();
      LoggerProvider.LogWarning($"Current node type: <{data?.GetType()}> does not match requested type {typeof(T)}");
      yield break;
    }

    onAvailable.Invoke(data, netView);
    timer.Stop();
  }
}