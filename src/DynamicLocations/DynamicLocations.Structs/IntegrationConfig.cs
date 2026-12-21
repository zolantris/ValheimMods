using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using JetBrains.Annotations;
using Jotunn;

namespace DynamicLocations.Structs;

public struct IntegrationConfig
{
  [UsedImplicitly]
  public IntegrationConfig()
  {
    throw new Exception(
      "This constructor is not supported, please provide plugin and zdoTargetPrefabName");
  }

  [ExcludeFromCodeCoverage(Justification = "BepInEx BaseUnityPlugin (MonoBehaviour) cannot be instantiated outside Unity; field initialization is tested via the string-metadata constructor.")]
  public IntegrationConfig(BaseUnityPlugin plugin, string zdoTargetPrefabName)
    : this(
      plugin.Info.Metadata.GUID,
      plugin.Info.Metadata.Name,
      plugin.Info.Metadata.Version.ToString(),
      zdoTargetPrefabName)
  {
    Plugin = plugin;

    // todo remove logs, confirm setters work
    Logger.LogDebug(
      $"PluginVersion: {plugin.Info.Metadata.Version} stringVersion {Version}, Name: {Name}");
  }

  public IntegrationConfig(string guid, string name, string version, string zdoTargetPrefabName)
  {
    Plugin = null!;
    ZdoTargetTargetPrefabName = zdoTargetPrefabName;
    LoginPrefabHashCode = ComputePrefabHash(zdoTargetPrefabName);
    Name = name;
    Version = version;
    Guid = guid;
  }

  public static int ComputePrefabHash(string? prefabName)
  {
    return string.IsNullOrEmpty(prefabName) ? 0 : prefabName!.GetStableHashCode();
  }

  // todo might need to make this an array/list of prefab names to match with so mods do not need to have multiple integration calls, only first match would be needed, for now mods can just override the OnLoginMatchZdoPrefab
  public string ZdoTargetTargetPrefabName { get; private set; }
  public string Guid { get; set; }
  public string Version { get; set; }
  public string Name { get; set; }
  public BaseUnityPlugin Plugin { get; set; }
  public bool UseDefaultCallbacks { get; set; } = false;
  public int MovementTimeout { get; set; } = 0;
  public bool ShouldFreezePlayer { get; set; } = false;
  public int LoginPrefabHashCode { get; set; } = 0;
  public int Priority { get; set; } = 999;
  public List<string> RunBeforePlugins { get; } = [];
  public List<string> RunAfterPlugins { get; } = [];
}