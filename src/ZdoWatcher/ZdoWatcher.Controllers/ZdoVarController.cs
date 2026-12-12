using System;
using System.Collections.Generic;
using BepInEx;
using Jotunn;

namespace ZdoWatcher;

public static class ZdoVarController
{
  private static readonly Dictionary<string, string> ZdoVariables = new();

  // This is the same UUID hash from ValheimRAFT FYI
  public static readonly int PersistentUidHash =
    "PersistentID".GetStableHashCode();

  public static string NameToVar(BaseUnityPlugin unityPlugin, string key)
  {
    return NameToVar(unityPlugin.name, key);
  }

  public static string NameToVar(string pluginName, string key)
  {
    return $"{pluginName}_{key}";
  }

  public static void RegisterPublicVar(string pluginName, string key, int value)
  {
    ZdoVariables.Add(NameToVar(pluginName, key), value.ToString());
  }

  public static void RegisterPublicVar(string pluginName, string key, string value)
  {
    ZdoVariables.Add(NameToVar(pluginName, key), value);
  }

  public static void RegisterPublicVar(BaseUnityPlugin unityPlugin,
    string key,
    int value)
  {
    var keyId = NameToVar(unityPlugin, key);
    ZdoVariables.Add(keyId, value.ToString());
  }

  public static void RegisterPublicVar(BaseUnityPlugin unityPlugin, string key,
    string value)
  {
    var keyId = NameToVar(unityPlugin, key);
    ZdoVariables.Add(keyId, value);
  }

  public static void ListPublicVar(bool shouldLog = true)
  {
    ListPublicVar(shouldLog, null);
  }

  public static void ListPublicVar(bool shouldLog, Action<string>? logAction)
  {
    if (!shouldLog)
    {
      return;
    }

    var sink = logAction ?? Logger.LogInfo;
    foreach (var keyValuePair in ZdoVariables)
    {
      sink($"Key: {keyValuePair.Key}, Value: {keyValuePair.Value}");
    }
  }
}