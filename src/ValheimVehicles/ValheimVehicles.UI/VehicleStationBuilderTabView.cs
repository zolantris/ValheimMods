using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Fabrication;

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
    Scrap = 2
  }

  private static BuilderSubTab _activeSubTab = BuilderSubTab.Build;
  private static int _pendingScrapConfirmVehicleId;
  private static bool _isEditingBuildZone;
  private static string _lastSyncedStationId = string.Empty;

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
      FabricationRPC.RequestSync(stationId);
    }

    var snapshot = VehicleFabricationController.GetStationSnapshot(stationId);
    VehicleStationComponent.ActiveById.TryGetValue(stationId, out var stationComponent);

    // Sub-tab bar
    var subBar = CreateHorizontalRow(contentRoot, 30f);
    CreateButton(subBar, "Build", _activeSubTab == BuilderSubTab.Build, () =>
    {
      _activeSubTab = BuilderSubTab.Build;
      _pendingScrapConfirmVehicleId = 0;
      requestRebuild();
    });
    CreateButton(subBar, "Info (Prefabs)", _activeSubTab == BuilderSubTab.Info, () =>
    {
      _activeSubTab = BuilderSubTab.Info;
      _pendingScrapConfirmVehicleId = 0;
      requestRebuild();
    });
    CreateButton(subBar, "Scrap", _activeSubTab == BuilderSubTab.Scrap, () =>
    {
      _activeSubTab = BuilderSubTab.Scrap;
      _pendingScrapConfirmVehicleId = 0;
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
          projector.StationId = stationId;
          projector.RebuildMeshCache(plan.BlueprintHash);
        }

        projector.DockOffset = new Vector3(snapshot.BuildZoneOffsetX, snapshot.BuildZoneOffsetY, snapshot.BuildZoneOffsetZ);
        projector.DockYaw = snapshot.BuildZoneYaw;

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

      return;
    }

    CreateText(root, "Select a saved vehicle blueprint to pin for this Rail Station:", 14, Color.white);
    var primaryDir = Path.Combine(
      BepInEx.Paths.ConfigPath,
      $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}",
      "SavedVehicles");
    var legacyDir = Path.Combine(BepInEx.Paths.ConfigPath, "zolantris-ValheimRAFT", "SavedVehicles");

    var filePaths = new List<string>();
    var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    if (Directory.Exists(primaryDir))
    {
      var primaryFiles = Directory.GetFiles(primaryDir, "*.json", SearchOption.AllDirectories);
      for (var i = 0; i < primaryFiles.Length; i++)
      {
        var name = Path.GetFileNameWithoutExtension(primaryFiles[i]);
        if (seenNames.Add(name))
        {
          filePaths.Add(primaryFiles[i]);
        }
      }
    }

    if (!string.Equals(primaryDir, legacyDir, StringComparison.OrdinalIgnoreCase) && Directory.Exists(legacyDir))
    {
      var legacyFiles = Directory.GetFiles(legacyDir, "*.json", SearchOption.AllDirectories);
      for (var i = 0; i < legacyFiles.Length; i++)
      {
        var name = Path.GetFileNameWithoutExtension(legacyFiles[i]);
        if (seenNames.Add(name))
        {
          filePaths.Add(legacyFiles[i]);
        }
      }
    }

    if (filePaths.Count == 0)
    {
      CreateText(root, $"No saved vehicle JSON files found in:\n{primaryDir}", 13, Color.gray);
      return;
    }

    filePaths.Sort(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < filePaths.Count; i++)
    {
      var filePath = filePaths[i];
      var fileName = Path.GetFileNameWithoutExtension(filePath);
      CreateButton(root, $"Pin: {fileName}", false, () =>
      {
        var json = File.ReadAllText(filePath);
        FabricationRPC.RequestPinBlueprint(stationId, json);
        setStatus($"Pinning {fileName}...");
      });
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
      return;
    }

    for (var i = 0; i < vehicles.Count; i++)
    {
      var vehicle = vehicles[i];
      var manifest = VehicleScrapController.BuildScrapManifest(station, vehicle);
      var statusLine = manifest.CanSafelyScrap
        ? $"Slots OK ({manifest.RequiredSlots} needed / {manifest.AvailableSlots} free)"
        : $"Need {manifest.MissingSlots} more container slots ({manifest.RequiredSlots} needed / {manifest.AvailableSlots} free)";

      CreateText(
        root,
        $"{manifest.VehicleName} — {manifest.PieceCount} pieces, {manifest.OnboardContainerItems.Count} onboard stacks",
        14,
        Color.white);
      CreateText(root, statusLine, 12, manifest.CanSafelyScrap ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.55f, 0.5f));

      var pid = manifest.VehiclePersistentId;
      if (_pendingScrapConfirmVehicleId == pid && pid != 0 && manifest.CanSafelyScrap)
      {
        CreateText(
          root,
          $"Confirm scrapping {manifest.VehicleName}? This will dismantle the vehicle and transfer items to nearby chests.",
          12,
          new Color(1f, 0.85f, 0.35f));

        var confirmRow = CreateHorizontalRow(root, 30f);
        CreateButton(confirmRow, "Confirm Scrap", true, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          FabricationRPC.RequestStartScrap(stationId, pid);
          setStatus("Starting vehicle scrap...");
        });
        CreateButton(confirmRow, "Cancel", false, () =>
        {
          _pendingScrapConfirmVehicleId = 0;
          requestRebuild();
        });
      }
      else
      {
        var canScrap = manifest.CanSafelyScrap && pid != 0;
        var scrapLabel = canScrap
          ? "Scrap Vehicle"
          : pid == 0
            ? "Scrap Disabled (Vehicle ID Not Synced)"
            : $"Scrap Disabled (Need {manifest.MissingSlots} More Slots)";
        CreateButton(root, scrapLabel, canScrap, () =>
        {
          if (!canScrap) return;
          _pendingScrapConfirmVehicleId = pid;
          requestRebuild();
        }, interactable: canScrap);
      }
    }
  }

  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var layout = go.GetComponent<HorizontalLayoutGroup>();
    layout.spacing = 6f;
    layout.childControlWidth = false;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    var le = go.GetComponent<LayoutElement>();
    le.preferredHeight = height;
    return go.transform;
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
