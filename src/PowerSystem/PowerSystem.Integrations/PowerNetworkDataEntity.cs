// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;

namespace PowerSystem.Integrations
{
  public abstract class PowerNetworkDataEntity<TComponent, TDelegateComponent, TData> : MonoBehaviour, IPowerNetView, INetworkedComponent
    where TComponent : MonoBehaviour
    where TData : PowerSystemComputeData, new()
    where TDelegateComponent : Component
  {
    private TDelegateComponent _logic;

    public TDelegateComponent Logic
    {
      get
      {
        EnsureInitialized(); // this check is O(1)
        return _logic;
      }
    }

    public ZNetView? m_nview { get; set; }
    public ZDO? m_zdo
    {
      get;
      set;
    }
    public bool hasLoadedInitialData { get; private set; }
    protected PowerSafeRpcHandler RpcHandler { get; private set; }

    protected TComponent Component => (TComponent)(object)this!;
    public TData Data = new();

    public string instanced_RpcNotifyStateUpdate = null!;
    private bool _isInitialized;
    private Coroutine? registerCoroutine;

    protected virtual void Awake()
    {
      EnsureInitialized();
    }

    public virtual void EnsureInitialized()
    {
      if (_isInitialized) return;
      _isInitialized = true;
      m_nview = GetComponent<ZNetView>();

      if (_logic == null)
      {
        _logic = gameObject.GetComponent<TDelegateComponent>();
        if (_logic == null)
        {
          _logic = gameObject.AddComponent<TDelegateComponent>();
        }
      }

      instanced_RpcNotifyStateUpdate = $"{GetType().Name}_{nameof(RPC_NotifyStateUpdated)}";
      RpcHandler = new PowerSafeRpcHandler(m_nview);
    }

    protected virtual void Start()
    {
      registerCoroutine = this.WaitForPowerSystemNodeData<TData>((data) =>
      {
        StartCoroutine(PowerNetViewHelpers.WaitForPowerZNetView(this, (nv) =>
        {
          data.zdo = nv.GetZDO();
          RpcHandler.Register(instanced_RpcNotifyStateUpdate, RPC_NotifyStateUpdated);
          RegisterDefaultRPCs();
          Data = data;
          Data.Load();
          hasLoadedInitialData = true;
          registerCoroutine = null;
        }));
      });
    }

    protected virtual void OnDestroy()
    {
      RpcHandler.UnregisterAll();
      if (registerCoroutine != null)
      {
        StopCoroutine(registerCoroutine);
        registerCoroutine = null;
      }
    }

    protected abstract void RegisterDefaultRPCs();
    public virtual void UpdateNetworkedData()
    {
      this.RunIfPowerServerOrSinglePlayer((nv) =>
      {
        Data.Save();
        nv.InvokeRPC(ZNetView.Everybody, instanced_RpcNotifyStateUpdate);
      });
    }

    public void RPC_NotifyStateUpdated(long sender)
    {
      if (this.IsNetViewValid(out var netView))
      {
        Data.Load();
      }
    }

    public virtual void SyncNetworkedData()
    {
      if (this.IsNetViewValid(out var netView))
      {
        Data.Load();
      }
    }
  }
}