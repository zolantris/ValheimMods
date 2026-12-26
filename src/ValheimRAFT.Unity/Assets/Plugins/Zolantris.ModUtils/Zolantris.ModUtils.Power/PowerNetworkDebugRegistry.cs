// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Text;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Thread-safe registry allowing optional add-ons (such as RailSystem) to append
  /// network debug lines to power storage hover text without creating hard dependencies.
  /// </summary>
  public static class PowerNetworkDebugRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, Func<string, string?>> Providers =
      new Dictionary<string, Func<string, string?>>(StringComparer.OrdinalIgnoreCase);

    public static void RegisterProvider(string id, Func<string, string?> formatter)
    {
      if (string.IsNullOrWhiteSpace(id))
      {
        throw new ArgumentException("Provider id must not be null or whitespace.", nameof(id));
      }

      if (formatter == null)
      {
        throw new ArgumentNullException(nameof(formatter));
      }

      lock (SyncRoot)
      {
        Providers[id.Trim()] = formatter;
      }
    }

    public static bool UnregisterProvider(string id)
    {
      if (string.IsNullOrWhiteSpace(id)) return false;

      lock (SyncRoot)
      {
        return Providers.Remove(id.Trim());
      }
    }

    public static int ProviderCount
    {
      get
      {
        lock (SyncRoot)
        {
          return Providers.Count;
        }
      }
    }

    public static void AppendDebugLines(string networkId, StringBuilder sb)
    {
      if (string.IsNullOrEmpty(networkId) || sb == null) return;

      List<KeyValuePair<string, Func<string, string?>>> snapshot;
      lock (SyncRoot)
      {
        if (Providers.Count == 0) return;
        snapshot = new List<KeyValuePair<string, Func<string, string?>>>(Providers);
      }

      snapshot.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));

      for (var i = 0; i < snapshot.Count; i++)
      {
        try
        {
          var text = snapshot[i].Value(networkId);
          if (!string.IsNullOrEmpty(text))
          {
            sb.AppendLine(text);
          }
        }
        catch (Exception ex)
        {
          LoggerProvider.LogWarning($"[PowerNetworkDebugRegistry] Provider '{snapshot[i].Key}' failed: {ex.Message}");
        }
      }
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        Providers.Clear();
      }
    }
  }
}
