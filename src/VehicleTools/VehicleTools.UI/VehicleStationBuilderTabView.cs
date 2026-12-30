using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Jotunn.Managers;
using RemoteJsonLib;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI.State;
using VehicleTools.Integrations;

namespace ValheimVehicles.UI;

/// <summary>
/// Renders the Rail Station "Builder" tab:
/// - Blueprint selection & server-synced pinning
/// - Scrollable resource list with item icons and Current / Required counts
/// - Eitr / Coal power requirement indicator & Build button
/// - Info sub-tab listing all prefabs and counts
/// - Scrap sub-tab with container slot validation and Scrap button
/// </summary>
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
  private static readonly GuiListState _buildListState = new(sortAscending: false);
  private static SnapshotSortField _buildSortField = SnapshotSortField.Date;
  private static readonly RemotePackSourceRegistry _buildRemoteSources = new();
  private static readonly List<RemoteVehicleDescriptor> _buildPublicSnapshots = new();
  private static bool _buildRemoteSourcesLoaded;
  private static bool _isLoadingBuildPublicSnapshots;
  private static string _buildPublicLoadError = string.Empty;

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  internal static SnapshotSortField ToggleBuildSortField(SnapshotSortField current)
  {
    return current == SnapshotSortField.Date
      ? SnapshotSortField.Name
      : SnapshotSortField.Date;
  }

  internal static string GetBuildSortLabel(SnapshotSortField field)
  {
    return string.Format(
      ResolveText(ToolsTranslations.StationBuilder_SortFormat, "Sort: {0}"),
      field);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
      _buildSortField = SnapshotSortField.Date;
      _buildListState.Reset(sortAscending: false);
      _buildPublicSnapshots.Clear();
      _buildPublicLoadError = string.Empty;
      VehicleScrapHighlightController.ClearHighlight();
      FabricationRPC.RequestSync(stationId);
    }

    var snapshot = VehicleFabricationController.GetStationSnapshot(stationId);
    VehicleStationComponent.ActiveById.TryGetValue(stationId, out var stationComponent);

    // Sub-tab bar
    var subBar = CreateHorizontalRow(contentRoot, 30f);
    subBar.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
    CreateButton(subBar, ResolveText(ToolsTranslations.StationBuilder_TabBuild, "Build"), _activeSubTab == BuilderSubTab.Build, () =>
    {
      _activeSubTab = BuilderSubTab.Build;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapHighlightController.ClearHighlight();
      requestRebuild();
    });
    CreateButton(subBar, ResolveText(ToolsTranslations.StationBuilder_TabInfoPrefabs, "Info (Prefabs)"), _activeSubTab == BuilderSubTab.Info, () =>
    {
      _activeSubTab = BuilderSubTab.Info;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapHighlightController.ClearHighlight();
      requestRebuild();
    });
    CreateButton(subBar, ResolveText(ToolsTranslations.StationBuilder_TabSaveVehicle, "Save Vehicle"), _activeSubTab == BuilderSubTab.Save, () =>
    {
      _activeSubTab = BuilderSubTab.Save;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapHighlightController.ClearHighlight();
      requestRebuild();
    });
    CreateButton(subBar, ResolveText(ToolsTranslations.StationBuilder_TabScrap, "Scrap"), _activeSubTab == BuilderSubTab.Scrap, () =>
    {
      _activeSubTab = BuilderSubTab.Scrap;
      _pendingScrapConfirmVehicleId = 0;
      VehicleScrapHighlightController.ClearHighlight();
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
      CreateText(
        root,
        string.Format(
          ResolveText(ToolsTranslations.StationBuilder_PinnedVehicleFormat, "Pinned Vehicle: {0} ({1} pieces)"),
          plan.VehicleName,
          plan.TotalPieceCount),
        15,
        Color.white);

      var isBusy = snapshot.State == FabricationState.Fabricating || snapshot.State == FabricationState.Scrapping;
      var actionRow = CreateHorizontalRow(root, 36f);
      CreateButton(actionRow, ResolveText(ToolsTranslations.StationBuilder_Unpin, "Unpin"), false, () =>
      {
        if (isBusy) return;
        FabricationRPC.RequestUnpinBlueprint(stationId);
        setStatus(ResolveText(ToolsTranslations.StationBuilder_StatusUnpinningBlueprint, "Unpinning blueprint..."));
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

        CreateButton(
          actionRow,
          string.Format(
            ResolveText(ToolsTranslations.StationBuilder_HologramModeFormat, "Hologram: {0}"),
            projector.Mode),
          false,
          () =>
          {
            _isEditingBuildZone = false;
            projector.Mode = (FabricationHologramMode)(((int)projector.Mode + 1) % 3);
            requestRebuild();
          });

        CreateButton(
          actionRow,
          _isEditingBuildZone
            ? ResolveText(ToolsTranslations.StationBuilder_DoneBuildZone, "Done Build Zone")
            : ResolveText(ToolsTranslations.StationBuilder_EditBuildZone, "Edit Build Zone"),
          _isEditingBuildZone,
          () =>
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
          string.Format(
            ResolveText(
              ToolsTranslations.StationBuilder_BuildZoneCoordsFormat,
              "Build Zone (Server-Owned): X={0:0.#}  Y={1:0.#}  Z={2:0.#}  Yaw={3:0}°"),
            snapshot.BuildZoneOffsetX,
            snapshot.BuildZoneOffsetY,
            snapshot.BuildZoneOffsetZ,
            snapshot.BuildZoneYaw),
          13,
          new Color(1f, 0.85f, 0.35f));

        var posRow = CreateHorizontalRow(root, 36f);
        CreateButton(posRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneXMinus, "X -2"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX - 2f, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneXPlus, "X +2"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX + 2f, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneYMinus, "Y -1"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY - 1f, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));
        CreateButton(posRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneYPlus, "Y +1"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY + 1f, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw));

        var zYawRow = CreateHorizontalRow(root, 36f);
        CreateButton(zYawRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneZMinus, "Z -2"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ - 2f, snapshot.BuildZoneYaw));
        CreateButton(zYawRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneZPlus, "Z +2"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ + 2f, snapshot.BuildZoneYaw));
        CreateButton(zYawRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneRotMinus, "Rot -15°"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw - 15f));
        CreateButton(zYawRow, ResolveText(ToolsTranslations.StationBuilder_BuildZoneRotPlus, "Rot +15°"), false, () => FabricationRPC.RequestSetBuildZone(stationId, snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ, snapshot.BuildZoneYaw + 15f));
      }

      var spawnTypeLabel = snapshot.SpawnVehicleType switch
      {
        SpawnVehicleTypeOverride.Water => ResolveText(ToolsTranslations.StationBuilder_SpawnTypeWater, "Water"),
        SpawnVehicleTypeOverride.Land => ResolveText(ToolsTranslations.StationBuilder_SpawnTypeLand, "Land"),
        SpawnVehicleTypeOverride.Rail => ResolveText(ToolsTranslations.StationBuilder_SpawnTypeRail, "Rail"),
        _ => ResolveText(ToolsTranslations.StationBuilder_SpawnTypeInherit, "Inherit")
      };
      CreateButton(
        root,
        string.Format(
          ResolveText(ToolsTranslations.StationBuilder_SpawnVehicleTypeFormat, "Spawn Vehicle Type: {0}"),
          spawnTypeLabel),
        false,
        () =>
        {
          var nextType = snapshot.SpawnVehicleType switch
          {
            SpawnVehicleTypeOverride.Inherit => SpawnVehicleTypeOverride.Water,
            SpawnVehicleTypeOverride.Water => SpawnVehicleTypeOverride.Land,
            SpawnVehicleTypeOverride.Land => SpawnVehicleTypeOverride.Rail,
            _ => SpawnVehicleTypeOverride.Inherit
          };
          FabricationRPC.RequestSetSpawnVehicleType(stationId, nextType);
          setStatus(string.Format(
            ResolveText(ToolsTranslations.StationBuilder_StatusSpawnVehicleTypeFormat, "Spawn vehicle type: {0}"),
            nextType));
        });

      var available = station != null
        ? VehicleFabricationController.ScanAvailableResources(station, Player.m_localPlayer, out _)
        : new Dictionary<string, int>(StringComparer.Ordinal);

      var powerConfig = FabricationConfig.GetPowerConfig();
      var isPowerSystemActive = Zolantris.ModUtils.Power.PowerServiceRegistry.IsPowerSystemActive;
      var availableEitr = station != null && isPowerSystemActive
        ? VehicleFabricationController.GetStationAvailableEitr(station)
        : 0f;
      var currentCharge = VehicleFabricationController.GetStationCoreCharge(stationId);
      var powerEval = StationPowerCore.EvaluatePower(
        plan.RequiredPowerEitr,
        isPowerSystemActive,
        availableEitr,
        currentCharge,
        powerConfig);

      var hasPower = powerEval.HasSufficientPower;
      var hasResources = FabricationCostCalculator.HasAllResources(plan.ResourceCosts, available);

      if (powerConfig.EnableSurtlingCorePower)
      {
        available.TryGetValue(powerConfig.ChargeItemPrefabName, out var availableCores);
        var coresToFill = StationPowerCore.ComputeCoresToFill(
          currentCharge,
          powerConfig.MaxStationCharge,
          powerConfig.ChargePerSurtlingCore);

        var chargeStatusText = isPowerSystemActive && availableEitr > 0f
          ? $"Power: Eitr Network ({availableEitr:0} Eitr) | Core Charge: {currentCharge:0}/{powerConfig.MaxStationCharge:0} | Available {powerConfig.ChargeItemPrefabName}: {availableCores}"
          : $"Station Core Charge: {currentCharge:0} / {powerConfig.MaxStationCharge:0} (+{powerConfig.ChargePerSurtlingCore:0}/core) | Available {powerConfig.ChargeItemPrefabName}: {availableCores}";
        CreateText(root, chargeStatusText, 13, new Color(0.85f, 0.9f, 1f));

        var chargeRow = new GameObject("StationChargeRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        chargeRow.transform.SetParent(root, false);
        var chargeLayout = chargeRow.GetComponent<HorizontalLayoutGroup>();
        chargeLayout.spacing = 8f;
        chargeLayout.childControlWidth = true;
        chargeLayout.childControlHeight = true;
        chargeLayout.childForceExpandWidth = true;
        chargeLayout.childForceExpandHeight = false;

        var canAddOne = availableCores >= 1 && currentCharge < powerConfig.MaxStationCharge - 0.001f;
        var canFill = availableCores >= 1 && coresToFill >= 1;

        CreateButton(
          chargeRow.transform,
          $"Charge (+1 {powerConfig.ChargeItemPrefabName})",
          canAddOne,
          () =>
          {
            if (!canAddOne) return;
            FabricationRPC.RequestChargeFromContainers(stationId, 1);
            setStatus($"Charging station with 1 {powerConfig.ChargeItemPrefabName}...");
          },
          interactable: canAddOne);

        CreateButton(
          chargeRow.transform,
          $"Charge (Fill: {Mathf.Min(availableCores, coresToFill)})",
          canFill,
          () =>
          {
            if (!canFill) return;
            FabricationRPC.RequestChargeFromContainers(stationId, Mathf.Min(availableCores, coresToFill));
            setStatus($"Charging station with {powerConfig.ChargeItemPrefabName}...");
          },
          interactable: canFill);
      }

      var powerColor = hasPower ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.5f, 0.45f);
      string powerText;
      if (powerEval.SelectedSource == StationPowerSource.PowerNetworkEitr)
      {
        powerText = $"Required Energy: {plan.RequiredPowerEitr:0} — Ready (Eitr Network: {availableEitr:0} Eitr)";
      }
      else if (powerEval.SelectedSource == StationPowerSource.StationCoreCharge)
      {
        powerText = $"Required Energy: {plan.RequiredPowerEitr:0} — Ready (Core Charge: {currentCharge:0}/{powerConfig.MaxStationCharge:0})";
      }
      else if (powerEval.SelectedSource == StationPowerSource.FreePower)
      {
        powerText = $"Required Energy: {plan.RequiredPowerEitr:0} — Ready (Free Power)";
      }
      else
      {
        powerText = powerConfig.EnableSurtlingCorePower && powerEval.CoresNeededToMeetRequirement > 0
          ? $"Required Energy: {plan.RequiredPowerEitr:0} — Need {powerEval.CoresNeededToMeetRequirement} more {powerConfig.ChargeItemPrefabName}(s)"
          : $"Required Energy: {plan.RequiredPowerEitr:0} — Insufficient Power";
      }
      CreateText(root, powerText, 13, powerColor);

      if (snapshot.State == FabricationState.Fabricating)
      {
        CreateText(
          root,
          string.Format(
            ResolveText(ToolsTranslations.StationBuilder_FabricatingProgressFormat, "Fabricating: {0} / {1}"),
            snapshot.BuiltPieceCount,
            snapshot.TotalPieceCount),
          14,
          Color.cyan);
      }
      else if (snapshot.State == FabricationState.Scrapping)
      {
        CreateText(
          root,
          string.Format(
            ResolveText(
              ToolsTranslations.StationBuilder_ScrappingWaitBeforeBuildFormat,
              "Scrapping in progress ({0} / {1}) — wait before building."),
            snapshot.ScrappedPieceCount,
            snapshot.TotalScrapPieceCount),
          14,
          new Color(1f, 0.85f, 0.35f));
        CreateButton(
          root,
          ResolveText(ToolsTranslations.StationBuilder_BuildDisabledScrapping, "Build Disabled (Scrapping In Progress)"),
          false,
          () => { },
          interactable: false);
      }
      else
      {
        var canBuild = hasResources && hasPower;
        var buildLabel = canBuild
          ? ResolveText(ToolsTranslations.StationBuilder_BuildVehicle, "Build Vehicle")
          : !hasResources && !hasPower
            ? ResolveText(
              ToolsTranslations.StationBuilder_BuildDisabledMissingResourcesAndPower,
              "Build Disabled (Missing Resources & Power)")
            : !hasResources
              ? ResolveText(
                ToolsTranslations.StationBuilder_BuildDisabledMissingResources,
                "Build Disabled (Missing Resources)")
              : ResolveText(
                ToolsTranslations.StationBuilder_BuildDisabledInsufficientPower,
                "Build Disabled (Insufficient Power)");
        CreateButton(root, buildLabel, canBuild, () =>
        {
          if (!canBuild) return;
          FabricationRPC.RequestStartBuild(stationId);
          setStatus(ResolveText(ToolsTranslations.StationBuilder_StatusStartingFabrication, "Starting vehicle fabrication..."));
        }, interactable: canBuild);
      }

      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_RequiredResourcesHeader, "Required Resources (Current / Required):"),
        14,
        new Color(0.95f, 0.85f, 0.55f));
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

    CreateText(
      root,
      ResolveText(
        ToolsTranslations.StationBuilder_SelectBlueprintPrompt,
        "Select a saved vehicle blueprint to pin for this Rail Station:"),
      14,
      Color.white);
    BuildSnapshotCatalog(root, stationId, requestRebuild, setStatus);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static void BuildSnapshotCatalog(
    Transform root,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    var categoryRow = CreateHorizontalRow(root, 34f);
    categoryRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
    CreateButton(categoryRow, ResolveText(ToolsTranslations.StationBuilder_CategoryLocal, "Local"), _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Local, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Local) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Local;
      requestRebuild();
    });
    CreateButton(categoryRow, ResolveText(ToolsTranslations.StationBuilder_CategoryPublic, "Public"), _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Public, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Public) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Public;
      requestRebuild();
      if (_buildPublicSnapshots.Count == 0 && !_isLoadingBuildPublicSnapshots)
      {
        _ = LoadBuildPublicSnapshotsAsync(requestRebuild, setStatus);
      }
    });
    CreateButton(categoryRow, ResolveText(ToolsTranslations.StationBuilder_CategoryMigrations, "Migrations"), _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations, () =>
    {
      if (_activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations) return;
      _activeBuildSnapshotSubTab = BuildSnapshotSubTab.Migrations;
      requestRebuild();
    });

    VehicleGuiListComponent.CreateListControls(
      root,
      _buildListState,
      GetBuildSortLabel(_buildSortField),
      ResolveText(ToolsTranslations.StationBuilder_SearchSnapshotPlaceholder, "Search snapshot name or source..."),
      requestRebuild,
      () =>
      {
        _buildSortField = ToggleBuildSortField(_buildSortField);
      });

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
      _buildSortField,
      _buildListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(
        root,
        _activeBuildSnapshotSubTab == BuildSnapshotSubTab.Migrations
          ? ResolveText(ToolsTranslations.StationBuilder_NoSnapshotsRequireMigration, "No snapshots require migration.")
          : ResolveText(ToolsTranslations.StationBuilder_NoSavedSnapshotsFound, "No saved vehicle snapshots found."),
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
        : string.Format(ResolveText(ToolsTranslations.StationBuilder_PiecesCountFormat, "{0} pieces"), entry.PieceCount);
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
      CreateButton(row, ResolveText(ToolsTranslations.StationBuilder_TabBuild, "Build"), canBuild, () =>
      {
        PinLocalSnapshot(entry, stationId, setStatus);
      }, interactable: canBuild);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
          setStatus(string.Format(
            ResolveText(ToolsTranslations.StationBuilder_ErrorPrefixFormat, "Error: {0}"),
            migration.ErrorMessage ?? ResolveText(ToolsTranslations.StationBuilder_ErrorCouldNotMigrateSnapshot, "Could not migrate snapshot.")));
          return;
        }

        json = migration.MigratedJson;
      }

      FabricationRPC.RequestPinBlueprint(stationId, json);
      setStatus(string.Format(
        ResolveText(ToolsTranslations.StationBuilder_StatusPinningFormat, "Pinning {0}..."),
        entry.VehicleName));
    }
    catch (Exception ex)
    {
      setStatus(string.Format(
        ResolveText(ToolsTranslations.StationBuilder_ErrorCouldNotLoadFormat, "Error: Could not load {0}: {1}"),
        entry.VehicleName,
        ex.Message));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static void BuildPublicSnapshotRows(
    Transform root,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (_isLoadingBuildPublicSnapshots)
    {
      CreateText(root, ResolveText(ToolsTranslations.StationBuilder_LoadingPublicSnapshots, "Loading public snapshots..."), 13, Color.gray);
      return;
    }

    if (!string.IsNullOrWhiteSpace(_buildPublicLoadError))
    {
      CreateText(
        root,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_ErrorPrefixFormat, "Error: {0}"), _buildPublicLoadError),
        13,
        new Color(1f, 0.55f, 0.5f));
    }

    if (_buildPublicSnapshots.Count == 0)
    {
      CreateButton(root, ResolveText(ToolsTranslations.StationBuilder_RefreshPublicSnapshots, "Refresh Public Snapshots"), false, () =>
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
      _buildSortField,
      _buildListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_NoPublicSnapshotsMatchSearch, "No public snapshots match the current search."),
        13,
        Color.gray);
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
      CreateButton(row, ResolveText(ToolsTranslations.StationBuilder_TabBuild, "Build"), false, () =>
      {
        _ = DownloadAndPinPublicSnapshotAsync(descriptor, stationId, requestRebuild, setStatus);
      });
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
      var service = new RemoteVehiclePackService(SharedRemoteJsonClient);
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
      setStatus(string.Format(
        ResolveText(
          ToolsTranslations.StationBuilder_ErrorCouldNotLoadPublicSnapshotsFormat,
          "Error: Could not load public snapshots: {0}"),
        ex.Message));
    }
    finally
    {
      _isLoadingBuildPublicSnapshots = false;
      requestRebuild();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static async Task DownloadAndPinPublicSnapshotAsync(
    RemoteVehicleDescriptor descriptor,
    string stationId,
    Action requestRebuild,
    Action<string> setStatus)
  {
    try
    {
      var service = new RemoteVehiclePackService(SharedRemoteJsonClient);
      var result = await service.DownloadAndSanitizeAsync(descriptor);
      if (!result.Success || string.IsNullOrWhiteSpace(result.SerializedJson))
      {
        setStatus(string.Format(
          ResolveText(ToolsTranslations.StationBuilder_ErrorPrefixFormat, "Error: {0}"),
          result.ErrorMessage ?? ResolveText(ToolsTranslations.StationBuilder_ErrorCouldNotDownloadSnapshot, "Could not download snapshot.")));
        return;
      }

      var missingMods = VehicleModDependencyChecker.FindMissingMods(
        result.Document,
        BepInExInstalledModProvider.Instance);
      if (missingMods.Count > 0)
      {
        setStatus(string.Format(
          ResolveText(
            ToolsTranslations.StationBuilder_ErrorMissingModsFormat,
            "Error: Missing {0} required mod(s) for {1}."),
          missingMods.Count,
          descriptor.Name));
        return;
      }

      FabricationRPC.RequestPinBlueprint(stationId, result.SerializedJson);
      setStatus(string.Format(
        ResolveText(ToolsTranslations.StationBuilder_StatusPinningFormat, "Pinning {0}..."),
        descriptor.Name));
    }
    catch (Exception ex)
    {
      setStatus(string.Format(
        ResolveText(ToolsTranslations.StationBuilder_ErrorCouldNotBuildFormat, "Error: Could not build {0}: {1}"),
        descriptor.Name,
        ex.Message));
    }
    finally
    {
      requestRebuild();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
      setStatus(string.Format(
        ResolveText(
          ToolsTranslations.StationBuilder_ErrorCouldNotLoadRemoteSourcesFormat,
          "Error: Could not load remote snapshot sources: {0}"),
        ex.Message));
    }
  }

  private static readonly RemoteJsonClient SharedRemoteJsonClient = new();

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static void BuildInfoSubTab(Transform root, StationFabricationSnapshot snapshot)
  {
    var plan = snapshot.PinnedPlan;
    if (plan == null)
    {
      CreateText(
        root,
        ResolveText(
          ToolsTranslations.StationBuilder_InfoPinBlueprintPrompt,
          "Pin a vehicle blueprint in the Build tab to inspect its prefabs."),
        13,
        Color.gray);
      return;
    }

    CreateText(
      root,
      string.Format(
        ResolveText(ToolsTranslations.StationBuilder_InfoPrefabsHeaderFormat, "Prefabs in {0} ({1} unique types):"),
        plan.VehicleName,
        plan.PrefabCounts.Count),
      14,
      Color.white);
    foreach (var kvp in plan.PrefabCounts)
    {
      CreateText(root, $"  {kvp.Key} x{kvp.Value}", 13, new Color(0.88f, 0.88f, 0.88f));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static void BuildSaveSubTab(
    Transform root,
    VehicleStationComponent? station,
    Action requestRebuild,
    Action<string> setStatus)
  {
    if (station == null)
    {
      CreateText(root, ResolveText(ToolsTranslations.StationBuilder_StationNotLoaded, "Station instance not loaded."), 13, Color.gray);
      return;
    }

    var vehicles = VehicleScrapController.FindVehiclesInStationRadius(station);
    if (vehicles.Count == 0)
    {
      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_NoVehiclesInSaveRadius, "No vehicles within Rail Station save radius."),
        13,
        Color.gray);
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
      ResolveText(ToolsTranslations.StationBuilder_SortDistance, "Sort: Distance"),
      ResolveText(ToolsTranslations.StationBuilder_SearchVehiclePlaceholder, "Search vehicle name or type..."),
      requestRebuild);

    var filtered = ScrapVehicleListCore.FilterAndSort(
      listItems,
      _saveListState.SearchQuery,
      true,
      _saveListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_NoVehiclesMatchSearch, "No vehicles match the current search."),
        13,
        Color.gray);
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
      var selectedPrefix = isSelected
        ? ResolveText(ToolsTranslations.StationBuilder_SelectedPrefix, "[SELECTED] ")
        : string.Empty;
      CreateText(row, $"{selectedPrefix}{item.VehicleName}", 14,
        isSelected ? new Color(0.55f, 0.95f, 0.55f) : Color.white);
      CreateText(
        row,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_VehicleTypeFormat, "Type: {0}"), item.VehicleType),
        13,
        isSelected ? new Color(0.75f, 1f, 0.75f) : new Color(0.85f, 0.85f, 0.85f));
      CreateText(
        row,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_DistanceFromStationFormat, "{0:0}m from station"), item.Distance),
        13,
        Color.cyan);
      CreateText(
        row,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_PiecesCountFormat, "{0} pieces"), manifest.PieceCount),
        13,
        Color.white);

      var canSave = manifest.VehiclePersistentId != 0;
      VehicleGuiListComponent.AddActionSpacer(row);
      CreateButton(row, ResolveText(ToolsTranslations.StationBuilder_SaveSnapshot, "Save Snapshot"), true, () =>
      {
        if (!canSave)
        {
          setStatus(ResolveText(ToolsTranslations.StationBuilder_ErrorVehicleIdNotSynced, "Error: Vehicle ID is not synced."));
          return;
        }

        _selectedSaveVehicleId = manifest.VehiclePersistentId;
        var timestampName = VehicleSnapshotFileNameUtility.BuildTimestampedName(
          $"{manifest.VehicleName}_{VehicleStorageController.GetVehicleType(vehicle)}",
          DateTime.UtcNow);
        if (VehicleStorageController.SaveVehicleSnapshot(vehicle, timestampName, null, out _))
        {
          setStatus(string.Format(
            ResolveText(ToolsTranslations.StationBuilder_StatusSavedFormat, "Saved {0}"),
            timestampName));
          requestRebuild();
        }
        else
        {
          setStatus(ResolveText(
            ToolsTranslations.StationBuilder_ErrorCouldNotSaveSnapshot,
            "Error: Could not save vehicle snapshot."));
        }
      }, interactable: canSave);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
      CreateText(root, ResolveText(ToolsTranslations.StationBuilder_StationNotLoaded, "Station instance not loaded."), 13, Color.gray);
      return;
    }

    if (snapshot.State == FabricationState.Scrapping)
    {
      var pct = snapshot.TotalScrapPieceCount > 0
        ? Mathf.RoundToInt(100f * snapshot.ScrappedPieceCount / snapshot.TotalScrapPieceCount)
        : 0;
      CreateText(
        root,
        string.Format(
          ResolveText(
            ToolsTranslations.StationBuilder_ScrappingProgressFormat,
            "Scrapping in progress: {0} / {1} pieces ({2}%)"),
          snapshot.ScrappedPieceCount,
          snapshot.TotalScrapPieceCount,
          pct),
        14,
        new Color(1f, 0.85f, 0.35f));
      CreateText(
        root,
        ResolveText(
          ToolsTranslations.StationBuilder_ScrappingWaitBeforeAnother,
          "Please wait for the current vehicle scrap to finish before scrapping another vehicle."),
        12,
        new Color(0.9f, 0.9f, 0.9f));
      return;
    }

    if (snapshot.State == FabricationState.Fabricating)
    {
      CreateText(
        root,
        string.Format(
          ResolveText(
            ToolsTranslations.StationBuilder_FabricationWaitBeforeScrapFormat,
            "Fabrication in progress ({0} / {1}). Please wait before scrapping."),
          snapshot.BuiltPieceCount,
          snapshot.TotalPieceCount),
        13,
        Color.cyan);
      return;
    }

    var vehicles = VehicleScrapController.FindVehiclesInStationRadius(station);
    if (vehicles.Count == 0)
    {
      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_NoVehiclesInScrapRadius, "No vehicles within Rail Station scrapping radius."),
        13,
        Color.gray);
      VehicleScrapHighlightController.ClearHighlight();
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
      ResolveText(ToolsTranslations.StationBuilder_SortDistance, "Sort: Distance"),
      ResolveText(ToolsTranslations.StationBuilder_SearchVehiclePlaceholder, "Search vehicle name or type..."),
      requestRebuild);

    var filtered = ScrapVehicleListCore.FilterAndSort(
      listItems,
      _scrapListState.SearchQuery,
      true,
      _scrapListState.SortAscending);
    if (filtered.Count == 0)
    {
      CreateText(
        root,
        ResolveText(ToolsTranslations.StationBuilder_NoVehiclesMatchSearch, "No vehicles match the current search."),
        13,
        Color.gray);
      VehicleScrapHighlightController.ClearHighlight();
      return;
    }

    var highlightItemIsVisible = filtered.Exists(item =>
      item.VehiclePersistentId == _pendingScrapConfirmVehicleId);
    var selectedVehicle = highlightItemIsVisible
      ? vehicles.Find(v => VehicleScrapController.GetVehiclePersistentIdForGui(v) == _pendingScrapConfirmVehicleId)
      : null;
    VehicleScrapHighlightController.SetHighlight(selectedVehicle);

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
        ? string.Format(
          ResolveText(ToolsTranslations.StationBuilder_ScrapSlotsOkFormat, "Slots OK ({0} needed / {1} free)"),
          manifest.RequiredSlots,
          manifest.AvailableSlots)
        : string.Format(
          ResolveText(
            ToolsTranslations.StationBuilder_ScrapSlotsMissingFormat,
            "Need {0} more container slots ({1} needed / {2} free)"),
          manifest.MissingSlots,
          manifest.RequiredSlots,
          manifest.AvailableSlots);

      var isPending = item.VehiclePersistentId == _pendingScrapConfirmVehicleId;
      var row = CreateHorizontalRow(root, 48f);
      var pendingPrefix = isPending
        ? ResolveText(ToolsTranslations.StationBuilder_SelectedPrefix, "[SELECTED] ")
        : string.Empty;
      CreateText(row, $"{pendingPrefix}{item.VehicleName}", 14,
        isPending ? new Color(1f, 0.55f, 0.45f) : Color.white);
      CreateText(
        row,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_VehicleTypeFormat, "Type: {0}"), item.VehicleType),
        13,
        isPending ? new Color(1f, 0.75f, 0.55f) : new Color(0.85f, 0.85f, 0.85f));
      CreateText(
        row,
        string.Format(ResolveText(ToolsTranslations.StationBuilder_DistanceFromStationFormat, "{0:0}m from station"), item.Distance),
        13,
        Color.cyan);
      CreateText(
        row,
        string.Format(
          ResolveText(ToolsTranslations.StationBuilder_PiecesAndStacksFormat, "{0} pieces, {1} onboard stacks"),
          manifest.PieceCount,
          manifest.OnboardContainerItems.Count),
        13,
        Color.white);
      CreateText(root, statusLine, 12, manifest.CanSafelyScrap ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.55f, 0.5f));

      var pid = manifest.VehiclePersistentId;
      if (_pendingScrapConfirmVehicleId == pid && pid != 0 && manifest.CanSafelyScrap)
      {
        CreateText(
          root,
          string.Format(
            ResolveText(
              ToolsTranslations.StationBuilder_ConfirmScrapPromptFormat,
              "Confirm scrapping {0}? A timestamped backup will be saved under SavedVehicles/Scrap before dismantling."),
            manifest.VehicleName),
          12,
          new Color(1f, 0.85f, 0.35f));

        var confirmRow = CreateHorizontalRow(root, 30f);
        confirmRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
        CreateButton(confirmRow, ResolveText(ToolsTranslations.StationBuilder_ConfirmScrap, "Confirm Scrap"), true, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          VehicleScrapHighlightController.ClearHighlight();
          FabricationRPC.RequestStartScrap(stationId, pid);
          setStatus(ResolveText(ToolsTranslations.StationBuilder_StatusStartingScrap, "Starting vehicle scrap..."));
        });
        CreateButton(confirmRow, ResolveText(ToolsTranslations.StationBuilder_Cancel, "Cancel"), false, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          VehicleScrapHighlightController.ClearHighlight();
          requestRebuild();
        });
      }
      else
      {
        var canScrap = manifest.CanSafelyScrap && pid != 0;
        VehicleGuiListComponent.AddActionSpacer(row);
        CreateButton(row, ResolveText(ToolsTranslations.StationBuilder_TabScrap, "Scrap"), canScrap, () =>
        {
          if (!canScrap) return;
          _pendingScrapConfirmVehicleId = pid;
          VehicleScrapHighlightController.SetHighlight(vehicle);
          requestRebuild();
        }, interactable: canScrap);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    return VehicleGuiListComponent.CreateHorizontalRow(parent, height);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn uGUI panel adapter.")]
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
