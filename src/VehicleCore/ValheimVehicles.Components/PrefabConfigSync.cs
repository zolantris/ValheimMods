using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components;

public class PrefabConfigSync<T, TComponentInterface> : MonoBehaviour, IPrefabCustomConfigRPCSync<T> where T : ISerializableConfig<T, TComponentInterface>, new()
{
  public ZNetView? m_nview { get; set; }
  public ZDO? m_zdo
  {
    get;
    set;
  }

  public bool HasInitLoaded;
  public bool _suppressMotionStateBroadcast;
  private bool _hasRegisteredRPCListeners;
  public bool hasRegisteredRPCListeners
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => _hasRegisteredRPCListeners;
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    set => _hasRegisteredRPCListeners = value;
  }
  public bool IsBroadcastSuppressed
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => _suppressMotionStateBroadcast;
  }

  private T? _customConfig;

  private T CustomConfig
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => Config;
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    set => _customConfig = value;
  }

  public T Config
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => _customConfig ??= new();
  }

  internal SafeRPCHandler? rpcHandler;
  internal RetryGuard? retryGuard;
  public TComponentInterface? controller;

  private Coroutine? _prefabSyncRoutine;
  private Stopwatch? _timer;
  public Stopwatch timer
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => _timer ??= new();
  }

  private static Dictionary<ZDO, ISerializableConfig<T, TComponentInterface>>? _zdoToConfig;
  public static Dictionary<ZDO, ISerializableConfig<T, TComponentInterface>> s_zdoToConfig
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
    get => _zdoToConfig ??= new();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void Awake()
  {
    if (ZNetView.m_forceDisableInit) return;
    retryGuard = new RetryGuard(this);
    controller = GetComponent<TComponentInterface>();
    if (controller is INetView nvController)
    {
      m_nview = nvController.m_nview;
    }
    else
    {
      m_nview = GetComponent<ZNetView>();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void OnEnable()
  {
    if (ZNetView.m_forceDisableInit) return;
    this.WaitForZNetView((nv) =>
    {
      InitRPCHandler();
      RegisterRPCListeners();
      PrefabConfigRPC.AddSubscription(nv.m_zdo, this);
      Load();
    }, 10f, true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void OnDisable()
  {
    if (ZNetView.m_forceDisableInit) return;
    UnregisterRPCListeners();

    if (m_nview != null && m_nview.m_zdo != null)
    {
      PrefabConfigRPC.RemoveSubscription(m_nview.m_zdo, this);
    }

    // cancel all Invoke calls from retryGuard.
    CancelInvoke();
    HasInitLoaded = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void SetComponentFromInstance(TComponentInterface instanceComponent)
  {
    if (controller != null) return;
    controller = instanceComponent;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void InitRPCHandler()
  {
    if (rpcHandler != null) return;
    if (m_nview == null)
    {
      LoggerProvider.LogError("InitRPCHandler failed to invoke");
      return;
    }
    rpcHandler = new SafeRPCHandler(m_nview);
  }

  /// Only allowed to be called by the owner/server
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void CommitConfigChange(T newConfig)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    if (!netView.IsOwner())
    {
      netView.ClaimOwnership();
    }

    LoggerProvider.LogDebug($"Received config for {typeof(T).Name}");

    CustomConfig = newConfig;
    CustomConfig.Save(netView.GetZDO(), CustomConfig);

    // load for self
    Load();

    // load for everyone else
    Request_Load();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Request_Load()
  {
    if (!this.IsNetViewValid(out var netView)) return;
    var pkg = new ZPackage();
    CustomConfig.Serialize(pkg);
    netView.InvokeRPC(0L, nameof(RPC_Load), pkg);
  }

  /// <summary>
  /// Tells all clients they need to update their local config as a value has been updated.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void RPC_Load(long sender, ZPackage pkg)
  {
    if (pkg.Size() == 0)
    {
      Load();
      return;
    }

    pkg.SetPos(0);

    try
    {
      var config = Config.Deserialize(pkg);
      CustomConfig = config;

      if (controller != null)
      {
        SuppressConfigSync(() =>
        {
          CustomConfig.ApplyTo(controller);
        });
      }

      if (!HasInitLoaded)
      {
        HasInitLoaded = true;
      }

      OnLoad();
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error with deserialization {e}");
      Load();
    }
  }

  /// <summary>
  /// Useful for lazy initialization without adding a FixedUpdate overhead.
  /// </summary>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  private IEnumerator SyncPrefabConfigRoutine()
  {
    timer.Restart();
    while (timer.ElapsedMilliseconds < 10000 && controller == null && !this.IsNetViewValid(out var netView))
    {
      yield return new WaitForFixedUpdate();
    }
    if (timer.ElapsedMilliseconds > 10000)
    {
      timer.Reset();
      yield break;
    }

    yield return new WaitForFixedUpdate();
    timer.Reset();
    _prefabSyncRoutine = null;
    Load();
  }

  /// <summary>
  /// Syncs RPC data from ZDO to local values. If it's not ready it queues up the sync.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Load(string[]? filterKeys = null, bool shouldSkipEvent = false)
  {
    if (controller == null || !this.IsNetViewValid(out var netView))
    {
      _prefabSyncRoutine ??= StartCoroutine(SyncPrefabConfigRoutine());
      return;
    }
    CustomConfig = CustomConfig.Load(netView.GetZDO(), controller, filterKeys);

    // very important. This sets the values from Config to the actual component.
    SuppressConfigSync(() =>
    {
      CustomConfig.ApplyTo(controller);
    });

    LoggerProvider.LogDebug($"Loaded config for {typeof(T).Name}");

    if (_prefabSyncRoutine != null)
    {
      StopCoroutine(_prefabSyncRoutine);
      _prefabSyncRoutine = null;
    }

    if (!HasInitLoaded)
    {
      HasInitLoaded = true;
    }

    if (!shouldSkipEvent)
    {
      OnLoad();
    }
  }
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Load(ZDO zdo, string[]? filterKeys = null)
  {
    if (controller == null) return;
    CustomConfig = Config.Load(zdo, controller, filterKeys);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Save(ZDO zdo, string[]? filterKeys = null)
  {
    CustomConfig.Save(zdo, Config, filterKeys);
  }

  /// <summary>
  /// Todo consider calling request load after. This might need to be guarded by a update check to avoid infinite loops.
  /// </summary>
  /// <param name="filterKeys"></param>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Save(string[]? filterKeys = null)
  {
    if (!this.IsNetViewValid(out var nv)) return;
    Save(nv.GetZDO(), filterKeys);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void OnLoad() {}

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Request_CommitConfigChange()
  {
    if (!this.IsNetViewValid(out var netView)) return;
    if (netView.IsOwner())
    {
      CommitConfigChange(Config);
    }
    else
    {
      var pkg = new ZPackage();
      Config.Serialize(pkg);
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_CommitConfigChange), pkg);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void Request_CommitConfigChange(T newConfig)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    if (netView.IsOwner() || !netView.HasOwner())
    {
      CommitConfigChange(newConfig);
    }
    else
    {
      var pkg = new ZPackage();
      newConfig.Serialize(pkg);
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_CommitConfigChange), pkg);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  private void RPC_CommitConfigChange(long sender, ZPackage pkg)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    if (!netView.IsOwner()) netView.ClaimOwnership();

    var newConfig = new T().Deserialize(pkg);
    CommitConfigChange(newConfig);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void RegisterRPCListeners()
  {
    rpcHandler?.Register<ZPackage>(nameof(RPC_Load), RPC_Load);
    rpcHandler?.Register<ZPackage>(nameof(RPC_CommitConfigChange), RPC_CommitConfigChange);
  }


  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public virtual void UnregisterRPCListeners()
  {
    rpcHandler?.UnregisterAll();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; config sync logic is tested via VehicleConfigSyncCore and VehicleCustomConfigTests.")]
  public void SuppressConfigSync(Action apply)
  {
    _suppressMotionStateBroadcast = true;
    try { apply(); }
    finally { _suppressMotionStateBroadcast = false; }
  }
}