using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.UI;

/// <summary>
/// Renders the Rail Station "Builder" tab:
/// - Blueprint selection & server-synced pinning
/// - Scrollable resource list with item icons and Current / Required counts
/// - Eitr / Coal power requirement indicator & Build button
/// - Info sub-tab listing all prefabs and counts
/// - Scrap sub-tab with container slot validation and Scrap button
/// </summary>
[ExcludeFromCodeCoverage]
public static class VehicleStationBuilderTabView
{
  private enum BuilderSubTab
  {
    Build = 0,
    Info = 1,
    Save = 2,
    Scrap = 3
  }

  private enum BuildSnapshotSubTab
  {
    Local = 0,
    Public = 1,
    Migrations = 2
  }

  private static BuilderSubTab _activeSubTab = BuilderSubTab.Build;
  private static BuildSnapshotSubTab _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Local;
  private static int _pendingScrapConfirmVehicleId;
  private static bool _isEditingBuildZone;
  private static string _lastSyncedStationId = string.Empty;
  private static int _selectedSaveVehicleId;
  private static readonly GuiListState _saveListState = new();
  private static readonly GuiListState _scrapListState = new();
  private static readonly GuiListState _buildListState = new();
  private static readonly RemotePackSourceRegistry _buildRemoteSources = new();
  private static readonly List<RemoteVehicleDescriptor> _buildPublicSnapshots = new();
  private static bool _buildRemoteSourcesLoaded;
  private static bool _isLoadingBuildPublicSnapshots;
  private static string _buildPublicLoadError = string.Empty;

  public static void Build(
    Transform contentRoot,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (contentRoot == null || string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (!string.Equals(_lastSyncedStationId, stationId, StringComparison.Ordinal))
    {
      _lastSyncedStationId = stationId;
      _activeSubTab = BuilderSubTab.Build;
      _pendingScrapConfirmVehicleId = 0;
      _selectedSaveVehicleId = 0;
      _isEditingBuildZone = false;
      _saveListState.Reset();
      _scrapListState.Reset();
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Local;
      _buildListState.Reset();
      _buildPublicSnapshots.Clear();
      _buildPublicLoadError = string.Empty;
      VehicleScrapController.ClearGuiScrapHighlight();
      FabricationRPC.RequestSync(stationId);
    }

    var snapshot = VehicleFabricationController.GetStationSnapshot(stationId);
    VehicleStationComponent.ActiveById.TryGetValue(stationId, out var stationComponent);

    // Sub-tab bar
    var subBar = CreateHorizontalRow(contentRoot, 30f);
    subBar.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
    CreateButton(subBar, "Build", _activeSubTab == BuilderSubTab.Build, () =>
    {
      _activeSubTab = BuilderSubTab.Build;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapController.ClearGuiScrapHighlight();
      requestRebuild();
    });
    CreateButton(subBar, "Info (Prefabs)", _activeSubTab == BuilderSubTab.Info, () =>
    {
      _activeSubTab = BuilderSubTab.Info;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapController.ClearGuiScrapHighlight();
      requestRebuild();
    });
    CreateButton(subBar, "Save Vehicle", _activeSubTab == BuilderSubTab.Save, () =>
    {
      _activeSubTab = BuilderSubTab.Save;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapController.ClearGuiScrapHighlight();
      requestRebuild();
    });
    CreateButton(subBar, "Scrap", _activeSubTab == BuilderSubTab.Scrap, () =>
    {
      _activeSubTab = BuilderSubTab.Scrap;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapController.ClearGuiScrapHighlight();
      requestRebuild();
    });

    if (!string.IsNullOrWhiteSpace(snapshot.StatusMessage))
    {
      CreateText(contentRoot, snapshot.StatusMessage, 13, new Color(0.85f, 0.92f, 1f));
    }

    if (_activeSubTab == BuilderSubTab.Info)
    {
      BuildInfoSubTab(contentRoot, snapshot);
      return;
    }

    if (_activeSubTab == BuilderSubTab.Save)
    {
      BuildSaveSubTab(contentRoot, stationComponent, requestRebuild, setStatus);
      return;
    }

    if (_activeSubTab == BuilderSubTab.Scrap)
    {
      BuildScrapSubTab(contentRoot, stationId, stationComponent, snapshot, requestRebuild, setStatus);
      return;
    }

    BuildFabricateSubTab(contentRoot, stationId, stationComponent, snapshot, requestRebuild, setStatus);
  }

  private static void BuildFabricateSubTab(
    Transform root,
    string stationId,
    VehicleStationComponent? station,
    StationFabricationSnapshot snapshot,
    Action requestRebuild,
    Action<string> setStatus)
  {
    var plan = snapshot.PinnedPlan;
    if (plan != null)
    {
      CreateText(root, $"Pinned Vehicle: {plan.VehicleName} ({plan.TotalPieceCount} pieces)", 15, Color.white);

      var isBusy = snapshot.State == FabricationState.Fabricating || snapshot.State == FabricationState.Scrapping;
      var actionRow = CreateHorizontalRow(root, 36f);
      CreateButton(actionRow, "Unpin", false, () =>
      {
        if (isBusy) return;
        FabricationRPC.RequestUnpinBlueprint(stationId);
        setStatus("Unpinning blueprint...");
      }, interactable: !isBusy);

      if (station != null)
      {
        var projector = station.GetComponent<FabricationHologramProjector>();
        if (projector == null)
        {
          projector = station.gameObject.AddComponent<FabricationHologramProjector>();
        }

        projector.BindStation(stationId);

        if (_isEditingBuildZone)
        {
          projector.Mode = FabricationHologramMode.DockProjection;
        }

        CreateButton(actionRow, $"Hologram: {projector.Mode}", false, () =>
        {
          _isEditingBuildZone = false;
          projector.Mode = (FabricationHologramMode)(((int)projector.Mode + 1) % 3);
          requestRebuild();
        });

        CreateButton(actionRow, _isEditingBuildZone ? "Done Build Zone" : "Edit Build Zone", _isEditingBuildZone, () =>
        {
          _isEditingBuildZone = !_isEditingBuildZone;
          if (_isEditingBuildZone)
          {
            projector.Mode = FabricationHologramMode.DockProjection;
          }

          requestRebuild();
        });
      }

      if (_isEditingBuildZone)
      {
        CreateText(
          root,
          $"Build Zone (Server-Owned): X={snapshot.BuildZoneOffsetX:0.#}  Y={snapshot.BuildZoneOffsetY:0.#}  Z={snapshot.BuildZoneOffsetZ:0.#}  Yaw={snapshot.BuildZoneYaw:0}°",
          13,
          new Color(1f, 0.85f, 0.35f));

        var posRow = CreateHorizontalRow(root, 36f);
        CreateButton(posRow, "X -2", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX - 2f, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, "X +2", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX + 2f, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, "Y -1", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY - 1f, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, "Y +1", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY + 1f, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));

        var zYawRow = CreateHorizontalRow(root, 36f);
        CreateButton(zYawRow, "Z -2", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ - 2f, snapshot.BuildZoneYaw));
        CreateButton(zYawRow, "Z +2", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ + 2f, snapshot.BuildZoneYaw));
        CreateButton(zYawRow, "Rot -15°", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw - 15f));
        CreateButton(zYawRow, "Rot +15°", false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw + 15f));
      }

      var spawnTypeLabel = snapshot.SpawnVehicleType switch
      {
        SpawnVehicleTypeOverride.Water => "Water",
        SpawnVehicleTypeOverride.Land => "Land",
        SpawnVehicleTypeOverride.Rail => "Rail",
        _ => "Inherit"
      };
      CreateButton(root, $"Spawn Vehicle Type: {spawnTypeLabel}", false, () =>
      {
        var nextType = snapshot.SpawnVehicleType switch
        {
          SpawnVehicleTypeOverride.Inherit => SpawnVehicleTypeOverride.Water,
          SpawnVehicleTypeOverride.Water => SpawnVehicleTypeOverride.Land,
          SpawnVehicleTypeOverride.Land => SpawnVehicleTypeOverride.Rail,
          _ => SpawnVehicleTypeOverride.Inherit
        };
        FabricationRPC.RequestSetSpawnVehicleType(stationId, nextType);
        setStatus($"Spawn vehicle type: {nextType}");
      });

      var available = station != null
        ? VehicleFabricationController.ScanAvailableResources(station, Player.m_localPlayer, out _)
        : new Dictionary<string, int>(StringComparer.Ordinal);

      var availableEitr = station != null ? VehicleFabricationController.GetStationAvailableEitr(station) : 0f;
      available.TryGetValue("Coal", out var availableCoal);
      var allowCoal = FabricationConfig.AllowCoalFallback == null || FabricationConfig.AllowCoalFallback.Value;

      var hasPower = FabricationCostCalculator.HasSufficientPower(plan, availableEitr, availableCoal, allowCoal);
      var hasResources = FabricationCostCalculator.HasAllResources(plan.ResourceCosts, available);

      var powerColor = hasPower ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.5f, 0.45f);
      var powerText = allowCoal && plan.RequiredCoalFallback > 0
        ? $"Power: {availableEitr:0}/{plan.RequiredPowerEitr:0} Eitr (or {availableCoal}/{plan.RequiredCoalFallback} Coal)"
        : $"Power: {availableEitr:0}/{plan.RequiredPowerEitr:0} Eitr";
      CreateText(root, powerText, 13, powerColor);

      if (snapshot.State == FabricationState.Fabricating)
      {
        CreateText(root, $"Fabricating: {snapshot.BuiltPieceCount} / {snapshot.TotalPieceCount}", 14, Color.cyan);
      }
      else if (snapshot.State == FabricationState.Scrapping)
      {
        CreateText(
          root,
          $"Scrapping in progress ({snapshot.ScrappedPieceCount} / {snapshot.TotalScrapPieceCount}) — wait before building.",
          14,
          new Color(1f, 0.85f, 0.35f));
        CreateButton(root, "Build Disabled (Scrapping In Progress)", false, () => { }, interactable: false);
      }
      else
      {
        var canBuild = hasResources && hasPower;
        var buildLabel = canBuild
          ? "Build Vehicle"
          : !hasResources && !hasPower
            ? "Build Disabled (Missing Resources & Power)"
            : !hasResources
              ? "Build Disabled (Missing Resources)"
              : "Build Disabled (Insufficient Power)";
        CreateButton(root, buildLabel, canBuild, () =>
        {
          if (!canBuild) return;
          FabricationRPC.RequestStartBuild(stationId);
          setStatus("Starting vehicle fabrication...");
        }, interactable: canBuild);
      }

      CreateText(root, "Required Resources (Current / Required):", 14, new Color(0.95f, 0.85f, 0.55f));
      foreach (var kvp in plan.ResourceCosts)
      {
        available.TryGetValue(kvp.Key, out var have);
        var row = CreateHorizontalRow(root, 26f);
        AddItemIcon(row, kvp.Key);
        var ok = have >= kvp.Value;
        CreateText(row, $"{kvp.Key}: {have} / {kvp.Value}", 13, ok ? Color.white : new Color(1f, 0.55f, 0.5f));
      }

      BuildSnapshotCatalog(root, stationId, requestRebuild, setStatus);
      return;
    }

    CreateText(root, "Select a saved vehicle blueprint to pin for this Rail Station:", 14, Color.white);
    BuildSnapshotCatalog(root, stationId, requestRebuild, setStatus);
  }

  private static void BuildSnapshotCatalog(
    Transform root,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    var categoryRow = CreateHorizontalRow(root, 34f);
    categoryRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
    CreateButton(categoryRow, "Local", _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Local, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Local) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Local;
      requestRebuild();
    });
    CreateButton(categoryRow, "Public", _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Public, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Public) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Public;
      requestRebuild();
      if (_buildPublicSnapshots.Count == 0 && !_isLoadingBuildPublicSnapshots)
      {
        _ = LoadBuildPublicSnapshotsAsync(requestRebuild, setStatus);
      }
    });
    CreateButton(categoryRow, "Migrations", _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Migrations;
      requestRebuild();
    });

    VehicleGuiListComponent.CreateListControls(
      root,
      _buildListState,
      "Sort: Name",
      "Search snapshot name or source...",
      requestRebuild);

    if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Public)
    {
      BuildPublicSnapshotRows(root, stationId, requestRebuild, setStatus);
      return;
    }

    var primaryDir = Path.Combine(
      BepInEx.Paths.ConfigPath,
      $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}",
      "SavedVehicles");
    var legacyDir = Path.Combine(BepInEx.Paths.ConfigPath, "zolantris-ValheimRAFT", "SavedVehicles");
    var entries = VehicleSnapshotCatalogFilter.LoadEntries(
      new[] { primaryDir, legacyDir },
      true,
      BepInExInstalledModProvider.Instance);

    if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations)
    {
      entries.RemoveAll(entry => !entry.NeedsMigration);
    }

    var filtered = VehicleSnapshotCatalogFilter.FilterAndSort(
      entries,
      _buildListState.SearchQuery,
      SnapshotSortField.Name,
      _buildListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(
        root,
        _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations
          ? "No snapshots require migration."
          : "No saved vehicle snapshots found.",
        13,
        Color.gray);
      return;
    }

    for (var i = 0; i < filtered.Count; i++)
    {
      var entry = filtered[i];
      var row = CreateHorizontalRow(root, 48f);
      var origin = string.IsNullOrWhiteSpace(entry.PackName)
        ? entry.OriginType.ToString()
        : $"{entry.OriginType}:{entry.PackName}";
      var details = entry.NeedsMigration
        ? $"v{entry.SchemaVersion} → v{VehicleSnapshotSchema.CurrentVersion}"
        : $"{entry.PieceCount} pieces";
      CreateText(
        row,
        $"{entry.VehicleName}  |  {details}  |  {origin}",
        14,
        entry.HasParseError
          ? new Color(1f, 0.55f, 0.5f)
          : entry.HasMissingMods
            ? new Color(1f, 0.85f, 0.35f)
            : Color.white);
      VehicleGuiListComponent.AddActionSpacer(row);
      var canBuild = !entry.HasParseError && !entry.HasMissingMods;
      CreateButton(row, "Build", canBuild, () =>
      {
        PinLocalSnapshot(entry, stationId, setStatus);
      }, interactable: canBuild);
    }
  }

  private static void PinLocalSnapshot(
    VehicleSnapshotCatalogEntry entry,
    string stationId,
    Action<string> setStatus)
  {
    try
    {
      var json = File.ReadAllText(entry.FilePath);
      if (entry.NeedsMigration)
      {
        var migration = new VehicleSnapshotMigrationRunner().MigrateJson(json, entry.VehicleName);
        if (!migration.Success || string.IsNullOrWhiteSpace(migration.MigratedJson))
        {
          setStatus($"Error: {migration.ErrorMessage ?? "Could not migrate snapshot."}");
          return;
        }

        json = migration.MigratedJson;
      }

      FabricationRPC.RequestPinBlueprint(stationId, json);
      setStatus($"Pinning {entry.VehicleName}...");
    }
    catch (Exception ex)
    {
      setStatus($"Error: Could not load {entry.VehicleName}: {ex.Message}");
    }
  }

  private static void BuildPublicSnapshotRows(
    Transform root,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (_isLoadingBuildPublicSnapshots)
    {
      CreateText(root, "Loading public snapshots...", 13, Color.gray);
      return;
    }

    if (!string.IsNullOrWhiteSpace(_buildPublicLoadError))
    {
      CreateText(root, $"Error: {_buildPublicLoadError}", 13, new Color(1f, 0.55f, 0.5f));
    }

    if (_buildPublicSnapshots.Count == 0)
    {
      CreateButton(root, "Refresh Public Snapshots", false, () =>
      {
        _ = LoadBuildPublicSnapshotsAsync(requestRebuild, setStatus);
      });
      return;
    }

    var entries = new List<VehicleSnapshotCatalogEntry>(_buildPublicSnapshots.Count);
    for (var i = 0; i < _buildPublicSnapshots.Count; i++)
    {
      var snapshot = _buildPublicSnapshots[i];
      entries.Add(new VehicleSnapshotCatalogEntry
      {
        FilePath = snapshot.DownloadUrl,
        VehicleName = snapshot.Name,
        PackName = snapshot.PackName,
        OriginType = snapshot.OriginType,
        OriginSource = snapshot.OriginSource
      });
    }

    var filtered = VehicleSnapshotCatalogFilter.FilterAndSort(
      entries,
      _buildListState.SearchQuery,
      SnapshotSortField.Name,
      _buildListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(root, "No public snapshots match the current search.", 13, Color.gray);
      return;
    }

    for (var i = 0; i < filtered.Count; i++)
    {
      var entry = filtered[i];
      var descriptor = _buildPublicSnapshots.Find(item =>
        string.Equals(item.DownloadUrl, entry.FilePath, StringComparison.OrdinalIgnoreCase));
      if (descriptor == null)
      {
        continue;
      }

      var row = CreateHorizontalRow(root, 48f);
      CreateText(row, $"{entry.VehicleName}  |  {entry.PackName} ({entry.OriginSource})", 14, Color.white);
      VehicleGuiListComponent.AddActionSpacer(row);
      CreateButton(row, "Build", false, () =>
      {
        _ = DownloadAndPinPublicSnapshotAsync(descriptor, stationId, requestRebuild, setStatus);
      });
    }
  }

  private static async Task LoadBuildPublicSnapshotsAsync(
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (_isLoadingBuildPublicSnapshots)
    {
      return;
    }

    _isLoadingBuildPublicSnapshots = true;
    _buildPublicLoadError = string.Empty;
    requestRebuild();
    EnsureBuildRemoteSourcesLoaded(setStatus);
    try
    {
      var service = new RemoteVehiclePackService(new SystemNetRemoteHttpClient());
      var allSnapshots = new List<RemoteVehicleDescriptor>();
      for (var i = 0; i < _buildRemoteSources.Sources.Count; i++)
      {
        var sourceSnapshots = await service.ListVehiclesAsync(_buildRemoteSources.Sources[i]);
        allSnapshots.AddRange(sourceSnapshots);
      }

      _buildPublicSnapshots.Clear();
      _buildPublicSnapshots.AddRange(allSnapshots);
    }
    catch (Exception ex)
    {
      _buildPublicLoadError = ex.Message;
      setStatus($"Error: Could not load public snapshots: {ex.Message}");
    }
    finally
    {
      _isLoadingBuildPublicSnapshots = false;
      requestRebuild();
    }
  }

  private static async Task DownloadAndPinPublicSnapshotAsync(
    RemoteVehicleDescriptor descriptor,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    try
    {
      var service = new RemoteVehiclePackService(new SystemNetRemoteHttpClient());
      var result = await service.DownloadAndSanitizeAsync(descriptor);
      if (!result.Success || string.IsNullOrWhiteSpace(result.SerializedJson))
      {
        setStatus($"Error: {result.ErrorMessage ?? "Could not download snapshot."}");
        return;
      }

      var missingMods = VehicleModDependencyChecker.FindMissingMods(
        result.Document,
        BepInExInstalledModProvider.Instance);
      if (missingMods.Count > 0)
      {
        setStatus($"Error: Missing {missingMods.Count} required mod(s) for {descriptor.Name}.");
        return;
      }

      FabricationRPC.RequestPinBlueprint(stationId, result.SerializedJson);
      setStatus($"Pinning {descriptor.Name}...");
    }
    catch (Exception ex)
    {
      setStatus($"Error: Could not build {descriptor.Name}: {ex.Message}");
    }
    finally
    {
      requestRebuild();
    }
  }

  private static void EnsureBuildRemoteSourcesLoaded(Action<string> setStatus)
  {
    if (_buildRemoteSourcesLoaded)
    {
      return;
    }

    _buildRemoteSourcesLoaded = true;
    var path = Path.Combine(
      BepInEx.Paths.ConfigPath,
      $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}",
      "RemoteVehicleSources.json");
    if (!File.Exists(path))
    {
      return;
    }

    try
    {
      _buildRemoteSources.LoadFromJson(File.ReadAllText(path));
    }
    catch (Exception ex)
    {
      setStatus($"Error: Could not load remote snapshot sources: {ex.Message}");
    }
  }

  private sealed class SystemNetRemoteHttpClient : IRemoteHttpClient
  {
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
      var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
      client.DefaultRequestHeaders.UserAgent.ParseAdd("ValheimVehicles-Mod/1.0");
      return client;
    }

    public Task<string> GetStringAsync(string url)
    {
      return Client.GetStringAsync(url);
    }

    public async Task<long?> GetContentLengthAsync(string url)
    {
      using var request = new HttpRequestMessage(HttpMethod.Head, url);
      using var response = await Client.SendAsync(request);
      return response.Content.Headers.ContentLength;
    }
  }

  private static void BuildInfoSubTab(Transform root, StationFabricationSnapshot snapshot)
  {
    var plan = snapshot.PinnedPlan;
    if (plan == null)
    {
      CreateText(root, "Pin a vehicle blueprint in the Build tab to inspect its prefabs.", 13, Color.gray);
      return;
    }

    CreateText(root, $"Prefabs in {plan.VehicleName} ({plan.PrefabCounts.Count} unique types):", 14, Color.white);
    foreach (var kvp in plan.PrefabCounts)
    {
      CreateText(root, $"  {kvp.Key} x{kvp.Value}", 13, new Color(0.88f, 0.88f, 0.88f));
    }
  }

  private static void BuildSaveSubTab(
    Transform root,
    VehicleStationComponent? station,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (station == null)
    {
      CreateText(root, "Station instance not loaded.", 13, Color.gray);
      return;
    }

    var vehicles = VehicleScrapController.FindVehiclesInStationRadius(station);
    if (vehicles.Count == 0)
    {
      CreateText(root, "No vehicles within Rail Station save radius.", 13, Color.gray);
      _selectedSaveVehicleId = 0;
      return;
    }

    var listItems = new List<ScrapVehicleListItem>(vehicles.Count);
    for (var i = 0; i < vehicles.Count; i++)
    {
      var vehicle = vehicles[i];
      var manifest = VehicleScrapController.BuildScrapManifest(station, vehicle);
      listItems.Add(new ScrapVehicleListItem(
        manifest.VehiclePersistentId,
        manifest.VehicleName,
        VehicleStorageController.GetVehicleType(vehicle).ToString(),
        Vector3.Distance(station.transform.position, vehicle.transform.position)));
    }

    VehicleGuiListComponent.CreateListControls(
      root,
      _saveListState,
      "Sort: Distance",
      "Search vehicle name or type...",
      requestRebuild);

    var filtered = ScrapVehicleListCore.FilterAndSort(
      listItems,
      _saveListState.SearchQuery,
      true,
      _saveListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(root, "No vehicles match the current search.", 13, Color.gray);
      return;
    }

    for (var i = 0; i < filtered.Count; i++)
    {
      var item = filtered[i];
      var vehicle = vehicles.Find(v =>
        VehicleScrapController.GetVehiclePersistentIdForGui(v) == item.VehiclePersistentId);
      if (vehicle == null)
      {
        continue;
      }

      var manifest = VehicleScrapController.BuildScrapManifest(station, vehicle);
      var isSelected = item.VehiclePersistentId == _selectedSaveVehicleId;
      var row = CreateHorizontalRow(root, 48f);
      CreateText(row, $"{(isSelected ? "[SELECTED] " : "")}{item.VehicleName}", 14,
        isSelected ? new Color(0.55f, 0.95f, 0.55f) : Color.white);
      CreateText(row, $"Type: {item.VehicleType}", 13,
        isSelected ? new Color(0.75f, 1f, 0.75f) : new Color(0.85f, 0.85f, 0.85f));
      CreateText(row, $"{item.Distance:0}m from station", 13, Color.cyan);
      CreateText(row, $"{manifest.PieceCount} pieces", 13, Color.white);

      var canSave = manifest.VehiclePersistentId != 0;
      VehicleGuiListComponent.AddActionSpacer(row);
      CreateButton(row, "Save Snapshot", true, () =>
      {
        if (!canSave)
        {
          setStatus("Error: Vehicle ID is not synced.");
          return;
        }

        _selectedSaveVehicleId = manifest.VehiclePersistentId;
        var timestampName = VehicleSnapshotFileNameUtility.BuildTimestampedName(
          $"{manifest.VehicleName}_{VehicleStorageController.GetVehicleType(vehicle)}",
          DateTime.UtcNow);
        if (VehicleStorageController.SaveVehicleSnapshot(vehicle, timestampName, null, out _))
        {
          setStatus($"Saved {timestampName}");
          requestRebuild();
        }
        else
        {
          setStatus("Error: Could not save vehicle snapshot.");
        }
      }, interactable: canSave);
    }
  }

  private static void BuildScrapSubTab(
    Transform root,
    string stationId,
    VehicleStationComponent? station,
    StationFabricationSnapshot snapshot,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (station == null)
    {
      CreateText(root, "Station instance not loaded.", 13, Color.gray);
      return;
    }

    if (snapshot.State == FabricationState.Scrapping)
    {
      var pct = snapshot.TotalScrapPieceCount > 0
        ? Mathf.RoundToInt(100f * snapshot.ScrappedPieceCount / snapshot.TotalScrapPieceCount)
        : 0;
      CreateText(
        root,
        $"Scrapping in progress: {snapshot.ScrappedPieceCount} / {snapshot.TotalScrapPieceCount} pieces ({pct}%)",
        14,
        new Color(1f, 0.85f, 0.35f));
      CreateText(
        root,
        "Please wait for the current vehicle scrap to finish before scrapping another vehicle.",
        12,
        new Color(0.9f, 0.9f, 0.9f));
      return;
    }

    if (snapshot.State == FabricationState.Fabricating)
    {
      CreateText(
        root,
        $"Fabrication in progress ({snapshot.BuiltPieceCount} / {snapshot.TotalPieceCount}). Please wait before scrapping.",
        13,
        Color.cyan);
      return;
    }

    var vehicles = VehicleScrapController.FindVehiclesInStationRadius(station);
    if (vehicles.Count == 0)
    {
      CreateText(root, "No vehicles within Rail Station scrapping radius.", 13, Color.gray);
      VehicleScrapController.ClearGuiScrapHighlight();
      return;
    }

    var listItems = new List<ScrapVehicleListItem>(vehicles.Count);
    for (var i = 0; i < vehicles.Count; i++)
    {
      var vehicle = vehicles[i];
      var manifest = VehicleScrapController.BuildScrapManifest(station, vehicle);
      var vehicleType = VehicleStorageController.GetVehicleType(vehicle).ToString();
      var distance = Vector3.Distance(station.transform.position, vehicle.transform.position);
      listItems.Add(new ScrapVehicleListItem(
        manifest.VehiclePersistentId,
        manifest.VehicleName,
        vehicleType,
        distance));
    }

    VehicleGuiListComponent.CreateListControls(
      root,
      _scrapListState,
      "Sort: Distance",
      "Search vehicle name or type...",
      requestRebuild);

    var filtered = ScrapVehicleListCore.FilterAndSort(
      listItems,
      _scrapListState.SearchQuery,
      true,
      _scrapListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(root, "No vehicles match the current search.", 13, Color.gray);
      VehicleScrapController.ClearGuiScrapHighlight();
      return;
    }

    var highlightItemIsVisible = filtered.Exists(item =>
      item.VehiclePersistentId == _pendingScrapConfirmVehicleId);
    var selectedVehicle = highlightItemIsVisible
      ? vehicles.Find(v => VehicleScrapController.GetVehiclePersistentIdForGui(v) == _pendingScrapConfirmVehicleId)
      : null;
    VehicleScrapController.SetGuiScrapHighlight(selectedVehicle);

    for (var i = 0; i < filtered.Count; i++)
    {
      var item = filtered[i];
      var vehicle = vehicles.Find(v =>
        VehicleScrapController.GetVehiclePersistentIdForGui(v) == item.VehiclePersistentId);
      if (vehicle == null)
      {
        continue;
      }

      var manifest = VehicleScrapController.BuildScrapManifest(station, vehicle);
      var statusLine = manifest.CanSafelyScrap
        ? $"Slots OK ({manifest.RequiredSlots} needed / {manifest.AvailableSlots} free)"
        : $"Need {manifest.MissingSlots} more container slots ({manifest.RequiredSlots} needed / {manifest.AvailableSlots} free)";

      var isPending = item.VehiclePersistentId == _pendingScrapConfirmVehicleId;
      var row = CreateHorizontalRow(root, 48f);
      CreateText(row, $"{(isPending ? "[SELECTED] " : "")}{item.VehicleName}", 14,
        isPending ? new Color(1f, 0.55f, 0.45f) : Color.white);
      CreateText(row, $"Type: {item.VehicleType}", 13,
        isPending ? new Color(1f, 0.75f, 0.55f) : new Color(0.85f, 0.85f, 0.85f));
      CreateText(row, $"{item.Distance:0}m from station", 13, Color.cyan);
      CreateText(row, $"{manifest.PieceCount} pieces, {manifest.OnboardContainerItems.Count} onboard stacks", 13, Color.white);
      CreateText(root, statusLine, 12, manifest.CanSafelyScrap ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.55f, 0.5f));

      var pid = manifest.VehiclePersistentId;
      if (_pendingScrapConfirmVehicleId == pid && pid != 0 && manifest.CanSafelyScrap)
      {
        CreateText(
          root,
          $"Confirm scrapping {manifest.VehicleName}? A timestamped backup will be saved under SavedVehicles/Scrap before dismantling.",
          12,
          new Color(1f, 0.85f, 0.35f));

        var confirmRow = CreateHorizontalRow(root, 30f);
        confirmRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
        CreateButton(confirmRow, "Confirm Scrap", true, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          VehicleScrapController.ClearGuiScrapHighlight();
          FabricationRPC.RequestStartScrap(stationId, pid);
          setStatus("Starting vehicle scrap...");
        });
        CreateButton(confirmRow, "Cancel", false, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          VehicleScrapController.ClearGuiScrapHighlight();
          requestRebuild();
        });
      }
      else
      {
        var canScrap = manifest.CanSafelyScrap && pid != 0;
        VehicleGuiListComponent.AddActionSpacer(row);
        CreateButton(row, "Scrap", canScrap, () =>
        {
          if (!canScrap) return;
          _pendingScrapConfirmVehicleId = pid;
          VehicleScrapController.SetGuiScrapHighlight(vehicle);
          requestRebuild();
        }, interactable: canScrap);
      }
    }
  }

  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    return VehicleGuiListComponent.CreateHorizontalRow(parent, height);
  }

  private static void AddItemIcon(Transform parent, string prefabName)
  {
    var prefab = PrefabManager.Instance?.GetPrefab(prefabName);
    var drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
    var sprite = drop?.m_itemData?.GetIcon();
    if (sprite == null)
    {
      return;
    }

    var go = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var img = go.GetComponent<Image>();
    img.sprite = sprite;
    img.preserveAspect = true;
    var le = go.GetComponent<LayoutElement>();
    le.preferredWidth = 22f;
    le.preferredHeight = 22f;
  }

  private static Text CreateText(Transform parent, string content, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var txt = go.GetComponent<Text>();
    txt.text = content;
    txt.fontSize = fontSize;
    txt.color = color;
    txt.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.alignment = TextAnchor.MiddleLeft;
    var le = go.GetComponent<LayoutElement>();
    le.preferredHeight = fontSize + 8f;
    return txt;
  }

  private static Button CreateButton(
    Transform parent,
    string label,
    bool highlighted,
    Action onClick,
    bool interactable = true)
  {
    var width = Math.Max(140f, label.Length * 9f + 32f);
    var btnGo = GUIManager.Instance.CreateButton(
      text: label,
      parent: parent,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      width: width,
      height: 36f);

    var btn = btnGo.GetComponent<Button>();
    btn.interactable = interactable;
    btn.onClick.AddListener(() => onClick());

    var img = btnGo.GetComponent<Image>();
    if (img != null)
    {
      if (!interactable)
      {
        img.color = new Color(0.45f, 0.45f, 0.45f, 0.7f);
      }
      else if (highlighted)
      {
        img.color = new Color(0.24f, 0.72f, 0.36f, 1f);
      }
    }

    var txt = btnGo.GetComponentInChildren<Text>();
    if (txt != null)
    {
      txt.font = GUIManager.Instance.AveriaSerifBold;
      txt.fontSize = 15;
      txt.color = interactable ? Color.white : new Color(0.65f, 0.65f, 0.65f, 1f);
    }

    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    le.preferredHeight = 36f;
    le.minWidth = width;
    le.preferredWidth = width;
    return btn;
  }
}
