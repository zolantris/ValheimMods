// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace PowerSystem.Services
{
  /// <summary>
  /// Standalone delta-checked ZDO writer for PowerSystem so power persistence
  /// carries zero dependency on <c>ValheimVehicles.Helpers.ValheimExtensions</c>.
  /// </summary>
  public static class PowerZdoDeltaWriter
  {
    public static void SetDelta(ZDO? zdo, string key, bool currentValue)
    {
      if (zdo == null || !zdo.IsValid()) return;
      if (zdo.GetBool(key) != currentValue)
      {
        zdo.Set(key, currentValue);
      }
    }

    public static void SetDelta(ZDO? zdo, string key, int currentValue)
    {
      if (zdo == null || !zdo.IsValid()) return;
      if (zdo.GetInt(key) != currentValue)
      {
        zdo.Set(key, currentValue);
      }
    }

    public static void SetDelta(ZDO? zdo, string key, float currentValue)
    {
      if (zdo == null || !zdo.IsValid()) return;
      if (!Mathf.Approximately(zdo.GetFloat(key), currentValue))
      {
        zdo.Set(key, currentValue);
      }
    }

    public static void SetDelta(ZDO? zdo, string key, string currentValue)
    {
      if (zdo == null || !zdo.IsValid()) return;
      if (zdo.GetString(key) != currentValue)
      {
        zdo.Set(key, currentValue);
      }
    }
  }
}
