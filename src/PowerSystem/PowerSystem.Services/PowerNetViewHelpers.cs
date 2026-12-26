// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zolantris.ModUtils;

namespace PowerSystem.Services
{
  /// <summary>
  /// PowerSystem-local ZNetView contract so PowerSystem components and helpers do not depend on
  /// <c>ValheimVehicles.Interfaces.INetView</c> or <c>ValheimVehicles.Helpers</c>.
  /// </summary>
  public interface IPowerNetView
  {
    ZNetView? m_nview { get; set; }
    ZDO? m_zdo { get; set; }
  }

  /// <summary>
  /// Standalone ZNetView / coroutine helpers for the PowerSystem module.
  /// </summary>
  public static class PowerNetViewHelpers
  {
    public static bool IsNetViewValid(this IPowerNetView? obj, out ZNetView netView)
    {
      if (obj != null && obj.m_nview != null && obj.m_nview.IsValid() && obj.m_nview.GetZDO() != null)
      {
        netView = obj.m_nview;
        return true;
      }

      netView = null!;
      return false;
    }

    public static void RunIfPowerServerOrSinglePlayer(this IPowerNetView? obj, Action<ZNetView> onValid)
    {
      if (onValid == null) return;
      if (!obj.IsNetViewValid(out var nv)) return;
      if (ZNet.instance != null && (ZNet.instance.IsServer() || ZNet.IsSinglePlayer))
      {
        onValid(nv);
      }
    }

    public static IEnumerator WaitForPowerZNetView(MonoBehaviour runner, Action<ZNetView> onReady, float timeoutSeconds = 10f)
    {
      if (runner == null || onReady == null)
      {
        yield break;
      }

      var elapsed = 0f;
      while (runner != null)
      {
        var nv = runner.GetComponent<ZNetView>();
        if (nv != null && nv.IsValid() && nv.GetZDO() != null)
        {
          onReady(nv);
          yield break;
        }

        if (elapsed >= timeoutSeconds)
        {
          yield break;
        }

        elapsed += Mathf.Max(0.016f, Time.unscaledDeltaTime);
        yield return null;
      }
    }
  }

  /// <summary>
  /// Standalone ZNetView RPC registration handler for PowerSystem entities.
  /// </summary>
  public sealed class PowerSafeRpcHandler : IPowerNetView
  {
    private readonly HashSet<string> _registeredRpcs = new HashSet<string>();

    public ZNetView? m_nview { get; set; }
    public ZDO? m_zdo { get; set; }

    public PowerSafeRpcHandler(ZNetView? netView)
    {
      if (netView == null)
      {
        LoggerProvider.LogError("PowerSafeRpcHandler attempted to init with null netView");
        return;
      }

      m_nview = netView;
    }

    public void Register(string name, Action<long> method)
    {
      if (!this.IsNetViewValid(out var netView)) return;
      if (netView.m_functions.ContainsKey(name.GetStableHashCode())) return;
      netView.Register(name, method);
      _registeredRpcs.Add(name);
    }

    public void UnregisterAll()
    {
      if (!this.IsNetViewValid(out var netView)) return;
      foreach (var rpc in _registeredRpcs)
      {
        if (netView.m_functions.ContainsKey(rpc.GetStableHashCode()))
        {
          netView.Unregister(rpc);
        }
      }

      _registeredRpcs.Clear();
    }

    public bool IsRegistered(string name)
    {
      return _registeredRpcs.Contains(name);
    }
  }
}
