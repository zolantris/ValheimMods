using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using BepInEx;
using ValheimVehicles.Compat;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Loads and caches Valheim-themed name pools from Assets/Names/*.txt in the plugin directory
/// and picks unique random names for newly created rail vehicles and dock stations.
/// Falls back cleanly to deterministic ID-based names when files are missing or exhausted.
/// </summary>
public static class RailNameCatalog
{
  private const string VehicleNamesFile = "vehicle_names.txt";
  private const string DockStationNamesFile = "station_names.txt";
  private const string RouteNamesFile = "route_names.txt";

  private static readonly Dictionary<string, IReadOnlyList<string>> Cache = new(StringComparer.OrdinalIgnoreCase);

  public static string PickUniqueVehicleName(IEnumerable<string>? existingNames, string carId)
  {
    var candidates = LoadNameList(VehicleNamesFile);
    return RailCarNaming.PickUniqueRandomName(
      candidates,
      existingNames,
      RailCarNaming.FormatDefaultCarName(carId));
  }

  public static string PickUniqueDockStationName(IEnumerable<string>? existingNames, string stationId)
  {
    var candidates = LoadNameList(DockStationNamesFile);
    return RailCarNaming.PickUniqueRandomName(
      candidates,
      existingNames,
      RailCarNaming.FormatDefaultStationName(stationId));
  }

  public static string PickUniqueRouteName(IEnumerable<string>? existingNames, string fallbackName)
  {
    var candidates = LoadNameList(RouteNamesFile);
    return RailCarNaming.PickUniqueRandomName(
      candidates,
      existingNames,
      fallbackName);
  }

  private static IReadOnlyList<string> LoadNameList(string fileName)
  {
    if (Cache.TryGetValue(fileName, out var cached))
    {
      return cached;
    }

    var path = ResolveNameFilePath(fileName);
    if (string.IsNullOrEmpty(path) || !File.Exists(path))
    {
      Cache[fileName] = Array.Empty<string>();
      return Cache[fileName];
    }

    try
    {
      var content = File.ReadAllText(path);
      var parsed = RailCarNaming.ParseNameList(content);
      Cache[fileName] = parsed;
      return parsed;
    }
    catch (Exception ex)
    {
      LoggerProvider.LogWarning($"RailNameCatalog: Failed to read '{path}': {ex.Message}");
      Cache[fileName] = Array.Empty<string>();
      return Cache[fileName];
    }
  }

  private static string? ResolveNameFilePath(string fileName)
  {
    var pluginPath = Paths.PluginPath;
    if (!string.IsNullOrWhiteSpace(pluginPath))
    {
      var modFolderName = ModSupportConfig.PluginFolderName?.Value;
      if (!string.IsNullOrWhiteSpace(modFolderName))
      {
        var configuredPath = Path.Combine(pluginPath, modFolderName, "Assets", "Names", fileName);
        if (File.Exists(configuredPath)) return configuredPath;
      }

      foreach (var possibleFolder in ValheimRAFT_API.possibleModFolderNames)
      {
        if (string.IsNullOrWhiteSpace(possibleFolder)) continue;
        var candidatePath = Path.Combine(pluginPath, possibleFolder, "Assets", "Names", fileName);
        if (File.Exists(candidatePath)) return candidatePath;
      }
    }

    var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    if (!string.IsNullOrWhiteSpace(assemblyDir))
    {
      var localPath = Path.Combine(assemblyDir, "Assets", "Names", fileName);
      if (File.Exists(localPath)) return localPath;
    }

    return null;
  }
}
