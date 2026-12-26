using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Integrations.RailSystem;

namespace VehicleRails.Tests;

[TestFixture]
[NonParallelizable]
public class RailNameCatalogTests
{
  private Harmony _harmony = null!;
  private string _tempPluginRoot = string.Empty;
  private string? _createdAssemblyNamesDir;
  private string? _createdAssemblyFile;
  private ConfigEntry<string>? _prevPluginFolderName;
  private static string _fakePluginPath = string.Empty;

  private static readonly FieldInfo CacheField =
    typeof(RailNameCatalog).GetField("Cache", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static bool GetPluginPathPrefix(ref string __result)
  {
    __result = _fakePluginPath;
    return false;
  }

  private static Dictionary<string, IReadOnlyList<string>> GetCache() =>
    (Dictionary<string, IReadOnlyList<string>>)CacheField.GetValue(null)!;

  [SetUp]
  public void SetUp()
  {
    _harmony = new Harmony($"test.railnamecatalog.{Guid.NewGuid():N}");
    _tempPluginRoot = Path.Combine(Path.GetTempPath(), $"rail_names_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempPluginRoot);
    _fakePluginPath = _tempPluginRoot;
    _prevPluginFolderName = ModSupportConfig.PluginFolderName;
    ModSupportConfig.PluginFolderName = null!;
    GetCache().Clear();
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Paths), nameof(Paths.PluginPath)),
      prefix: new HarmonyMethod(typeof(RailNameCatalogTests), nameof(GetPluginPathPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    GetCache().Clear();
    ModSupportConfig.PluginFolderName = _prevPluginFolderName!;
    _harmony.UnpatchAll(_harmony.Id);

    if (!string.IsNullOrEmpty(_createdAssemblyFile) && File.Exists(_createdAssemblyFile))
      File.Delete(_createdAssemblyFile);
    if (!string.IsNullOrEmpty(_createdAssemblyNamesDir) && Directory.Exists(_createdAssemblyNamesDir) &&
        Directory.GetFileSystemEntries(_createdAssemblyNamesDir).Length == 0)
      Directory.Delete(_createdAssemblyNamesDir);

    if (!string.IsNullOrEmpty(_tempPluginRoot) && Directory.Exists(_tempPluginRoot))
      Directory.Delete(_tempPluginRoot, true);
  }

  private string WriteNameFile(string modFolder, string fileName, string content)
  {
    var dir = Path.Combine(_tempPluginRoot, modFolder, "Assets", "Names");
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, fileName);
    File.WriteAllText(path, content);
    return path;
  }

  [Test]
  public void PickUniqueNames_FallBackDeterministically_WhenFilesMissingOrInputsEmpty()
  {
    Assert.Multiple(() =>
    {
      Assert.That(RailNameCatalog.PickUniqueVehicleName(null, "car_abcd"), Is.EqualTo("Rail Car abcd"));
      Assert.That(RailNameCatalog.PickUniqueVehicleName(Array.Empty<string>(), ""), Is.EqualTo("Rail Car"));
      Assert.That(RailNameCatalog.PickUniqueDockStationName(null, "station_1234"), Is.EqualTo("Station 1234"));
      Assert.That(RailNameCatalog.PickUniqueDockStationName(Array.Empty<string>(), ""), Is.EqualTo("Rail Station"));
      Assert.That(RailNameCatalog.PickUniqueRouteName(null, "North Express"), Is.EqualTo("North Express"));
      Assert.That(RailNameCatalog.PickUniqueRouteName(Array.Empty<string>(), ""), Is.EqualTo("Rail Car"));
    });
  }

  [Test]
  public void PickUniqueNames_LoadsFromConfiguredPluginFolder_AndCachesUniquely()
  {
    var cfgPath = Path.Combine(_tempPluginRoot, "test.cfg");
    var cfg = new ConfigFile(cfgPath, false) { SaveOnConfigSet = false };
    ModSupportConfig.PluginFolderName = cfg.Bind("ModSupport:Assets", "pluginFolderName", "CustomModFolder");

    WriteNameFile("CustomModFolder", "vehicle_names.txt", "# comment\nIron Draugr\nSilver Sled\n");
    WriteNameFile("CustomModFolder", "station_names.txt", "Fjord Gate\nMist Dock\n");
    WriteNameFile("CustomModFolder", "route_names.txt", "Frost Line\nEmber Run\n");

    var vehicle = RailNameCatalog.PickUniqueVehicleName(new[] { "iron draugr" }, "car_0001");
    var vehicleExhausted = RailNameCatalog.PickUniqueVehicleName(new[] { "Iron Draugr", "Silver Sled" }, "car_0002");
    var station = RailNameCatalog.PickUniqueDockStationName(new[] { "fjord gate" }, "st_0003");
    var route = RailNameCatalog.PickUniqueRouteName(new[] { "frost line" }, "Fallback Route");

    Assert.Multiple(() =>
    {
      Assert.That(vehicle, Is.EqualTo("Silver Sled"));
      Assert.That(vehicleExhausted, Is.EqualTo("Rail Car 0002"));
      Assert.That(station, Is.EqualTo("Mist Dock"));
      Assert.That(route, Is.EqualTo("Ember Run"));
    });

    // Subsequent call hits cache even after file removal
    Directory.Delete(Path.Combine(_tempPluginRoot, "CustomModFolder"), true);
    Assert.That(RailNameCatalog.PickUniqueVehicleName(new[] { "Iron Draugr" }, "car_9999"), Is.EqualTo("Silver Sled"));
  }

  [Test]
  public void PickUniqueNames_FallsBackToPossibleModFolderNames()
  {
    var fallbackFolder = ValheimRAFT_API.possibleModFolderNames[0];
    WriteNameFile(fallbackFolder, "vehicle_names.txt", "Odin Flyer\n");

    var picked = RailNameCatalog.PickUniqueVehicleName(Array.Empty<string>(), "car_5555");
    Assert.That(picked, Is.EqualTo("Odin Flyer"));
  }

  [Test]
  public void PickUniqueNames_FallsBackToExecutingAssemblyAssetsFolder()
  {
    _fakePluginPath = string.Empty;
    var asmDir = Path.GetDirectoryName(typeof(RailNameCatalog).Assembly.Location)!;
    var namesDir = Path.Combine(asmDir, "Assets", "Names");
    var filePath = Path.Combine(namesDir, "route_names.txt");

    if (!File.Exists(filePath))
    {
      _createdAssemblyNamesDir = namesDir;
      _createdAssemblyFile = filePath;
      Directory.CreateDirectory(namesDir);
      File.WriteAllText(filePath, "Local Route\n");
    }

    var picked = RailNameCatalog.PickUniqueRouteName(Array.Empty<string>(), "Route Fallback");
    Assert.That(picked, Is.Not.Empty);
    if (_createdAssemblyFile != null)
      Assert.That(picked, Is.EqualTo("Local Route"));
  }

  [Test]
  public void LoadNameList_HandlesUnreadableFileGracefully_AndFallsBack()
  {
    var fallbackFolder = ValheimRAFT_API.possibleModFolderNames[0];
    var filePath = WriteNameFile(fallbackFolder, "station_names.txt", "Locked Dock\n");

    using (new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
      var picked = RailNameCatalog.PickUniqueDockStationName(Array.Empty<string>(), "st_lock");
      Assert.That(picked, Is.EqualTo("Station lock"));
    }
  }
}
