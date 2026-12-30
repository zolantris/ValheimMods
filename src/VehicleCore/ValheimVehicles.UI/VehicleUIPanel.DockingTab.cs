using System;
using System.Collections.Generic;
using ValheimVehicles.UI.State;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.UI;

public sealed partial class VehicleUIPanel
{
  private VehicleManager? _dockingTabVehicle;

  internal void RenderDockingTab()
  {
    if (_contentRoot == null) return;
    _dockingRowsRoot = null;

    var resolution = ResolveTargetVehicle();
    if (!resolution.Success || resolution.Target == null)
    {
      _dockingTabVehicle = null;
      var card = CreateColumnCard(_contentRoot, "DockingNoVehicleCard");
      CreateText(card, ResolveDockText(ModTranslations.DockUI_Title, "Vehicle Docking"), 22, VehicleGuiWidgets.HeadingColor);
      Widgets.CreateWrappedText(
        card,
        ResolveDockText(ModTranslations.DockUI_NoVehicle, "Board or look at a vehicle with the Vehicle Hammer to manage docking."),
        16,
        VehicleGuiWidgets.ErrorColor);
      return;
    }

    var vehicle = resolution.Target;
    _dockingTabVehicle = vehicle;
    var dockCtrl = vehicle.GetOrAddDockController();
    var candidates = dockCtrl.BuildDockCandidates(DockingConfig.DockRangeMeters);

    var headerCard = CreateColumnCard(_contentRoot, "DockingHeaderCard");
    var headerRow = CreateRow(headerCard);

    var statusText = FormatDockStatusSummary(dockCtrl);
    var statusLabel = CreateText(headerRow, statusText, 20, Color.white);
    statusLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    BuildDockQuickActionButton(headerRow, dockCtrl, candidates);

    // Station world yaw snap selector dropdown (Auto 90° / Auto 45° / 0°..315°) + optional Re-Align button
    var snapRow = CreateRow(headerCard);
    var snapLabel = CreateText(
      snapRow,
      ResolveDockText(ModTranslations.DockUI_WorldYawSnapLabel, "Station World Yaw Snap:"),
      16,
      VehicleGuiWidgets.ParagraphColor);
    snapLabel.gameObject.AddComponent<LayoutElement>().minWidth = 220f;

    var currentSnap = DockingConfig.WorldYawSnapDegrees;
    var snapOptions = StationDockConstants.WorldYawSnapOptions;
    var snapLabels = new List<string>(snapOptions.Length);
    for (var i = 0; i < snapOptions.Length; i++)
    {
      snapLabels.Add(FormatWorldYawSnapOptionLabel(snapOptions[i]));
    }

    var selectedSnapIndex = StationDockAlignmentCore.GetWorldYawSnapOptionIndex(currentSnap);
    var snapDropdown = Widgets.CreateDropdown(
      snapRow,
      snapLabels,
      selectedSnapIndex,
      240f,
      idx =>
      {
        if (idx < 0 || idx >= snapOptions.Length) return;
        var chosenSnap = snapOptions[idx];
        DockingConfig.SetWorldYawSnapDegrees(chosenSnap);
        if (dockCtrl.IsDockingOrDockedAtStation)
        {
          dockCtrl.RealignAtCurrentStation(chosenSnap);
        }

        State.SetSavedStatus($"worldYawSnap={chosenSnap}");
        RebuildContent();
      });
    snapDropdown.gameObject.name = "DockWorldYawSnapDropdown";

    if (dockCtrl.IsDockingOrDockedAtStation)
    {
      CreateButton(
        snapRow,
        ResolveDockText(ModTranslations.DockUI_RealignButton, "Re-Align"),
        130f,
        () =>
        {
          if (dockCtrl.RealignAtCurrentStation(DockingConfig.WorldYawSnapDegrees))
          {
            State.SetSavedStatus($"realigned={DockingConfig.WorldYawSnapDegrees}");
          }
          else
          {
            State.SetErrorStatus(FormatDockFailureReason(dockCtrl.LastFailureReason));
          }

          RebuildContent();
        },
        true,
        centerText: true);
    }

    // Docking channels editor (comma-separated, defaults to "default")
    var channelsRow = CreateRow(headerCard);
    var channelsLabel = CreateText(
      channelsRow,
      ResolveDockText(ModTranslations.DockUI_ChannelsLabel, "Docking Channels:"),
      16,
      VehicleGuiWidgets.ParagraphColor);
    channelsLabel.gameObject.AddComponent<LayoutElement>().minWidth = 220f;

    var channelsInputValue = dockCtrl.DockChannels;
    var channelsInput = CreateInlineInput(
      channelsRow,
      ResolveDockText(ModTranslations.DockUI_ChannelsPlaceholder, "default (comma-separated)"),
      channelsInputValue,
      null);
    channelsInput.gameObject.name = "DockChannelsInput";
    channelsInput.onValueChanged.AddListener(val => channelsInputValue = val ?? string.Empty);

    var saveChannelsBtn = CreateButton(
      channelsRow,
      ResolveDockText(ModTranslations.DockUI_ChannelsSaveButton, "Save"),
      110f,
      () =>
      {
        dockCtrl.ApplyDockChannels(channelsInputValue, persistToZdo: true);
        State.SetSavedStatus($"channels={dockCtrl.DockChannels}");
        RebuildContent();
      },
      true,
      centerText: true);
    saveChannelsBtn.gameObject.name = "DockChannelsSaveButton";

    var resetChannelsBtn = CreateButton(
      channelsRow,
      ResolveDockText(ModTranslations.DockUI_ChannelsResetButton, "Reset"),
      110f,
      () =>
      {
        dockCtrl.ApplyDockChannels(StationDockConstants.DefaultDockChannel, persistToZdo: true);
        State.SetSavedStatus($"channels={dockCtrl.DockChannels}");
        RebuildContent();
      },
      true,
      centerText: true);
    resetChannelsBtn.gameObject.name = "DockChannelsResetButton";

    // Dock clamp summary & optional selector when vehicle has > 1 clamp
    var clampCount = vehicle.PiecesController != null ? vehicle.PiecesController.m_dockClamps.Count : 0;
    var clampRequiredAndMissing = clampCount == 0 && DockingConfig.IsDockClampRequiredOnVehicle;
    var clampSummary = string.Format(
      CultureInfo.InvariantCulture,
      ResolveDockText(ModTranslations.DockUI_ClampsCountFormat, "Installed Dock Clamps: {0}"),
      clampCount);
    if (clampRequiredAndMissing)
    {
      clampSummary = $"{clampSummary} ({FormatDockFailureReason(StationDockFailureReason.MissingDockClamp)})";
    }

    var clampRow = CreateRow(headerCard);
    CreateText(
      clampRow,
      clampSummary,
      16,
      clampCount > 0
        ? AdminGreenColor
        : (clampRequiredAndMissing ? VehicleGuiWidgets.ErrorColor : VehicleGuiWidgets.ParagraphColor));

    if (clampCount > 1)
    {
      var autoLabel = _selectedDockClampIndex < 0
        ? $"[SELECTED] {ResolveDockText(ModTranslations.DockUI_ClampAuto, "Auto (Nearest)")}"
        : ResolveDockText(ModTranslations.DockUI_ClampAuto, "Auto (Nearest)");
      var autoBtn = CreateDockButton(
        clampRow,
        autoLabel,
        ComputeDockButtonWidth(autoLabel, 180f, 290f),
        () =>
        {
          _selectedDockClampIndex = -1;
          dockCtrl.SelectedClampIndex = -1;
          State.SetSavedStatus("clamp=auto");
          RebuildContent();
        },
        true);
      autoBtn.GetComponent<Image>().color = _selectedDockClampIndex < 0 ? TabActiveColor : TabInactiveColor;

      for (var c = 0; c < clampCount; c++)
      {
        var idx = c;
        var baseLabel = string.Format(
          CultureInfo.InvariantCulture,
          ResolveDockText(ModTranslations.DockUI_ClampIndexFormat, "Clamp #{0}"),
          idx + 1);
        var isSel = _selectedDockClampIndex == idx;
        var clampLabel = isSel ? $"[SELECTED] {baseLabel}" : baseLabel;
        var cBtn = CreateDockButton(
          clampRow,
          clampLabel,
          ComputeDockButtonWidth(clampLabel, 130f, 220f),
          () =>
          {
            _selectedDockClampIndex = idx;
            dockCtrl.SelectedClampIndex = idx;
            State.SetSavedStatus($"clamp={idx}");
            RebuildContent();
          },
          true);
        cBtn.GetComponent<Image>().color = isSel ? TabActiveColor : TabInactiveColor;
      }
    }

    // Shared Docking Configurator (per-vehicle safety clearance, Entry/Exit defaults & 3D visualizer)
    VehicleDockConfiguratorWidgets.Render(
      _contentRoot,
      Widgets,
      new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
      {
        HeaderTitle = "Vehicle Docking Defaults & Safety",
        ShowDockPointOffset = false,
        ShowDockYaw = false,
        Profile = dockCtrl.GetDockingProfile(),
        OnApplyMinClearance = val => dockCtrl.ApplyMinDockClearance(val, persistToZdo: true),
        OnApplyEntryExitOffset = val => dockCtrl.ApplyEntryExitOffset(val, persistToZdo: true),
        OnApplyExitYaw = val => dockCtrl.ApplyExitYawOffset(val, persistToZdo: true),
        OnToggleVisualize = val => dockCtrl.SetVisualizeDockPoints(val),
        OnSaved = details => State.SetSavedStatus(details),
        OnError = err => State.SetErrorStatus(err),
        OnRequestRebuild = RebuildContent
      });

    // Targets list card (Vehicle Stations + Nearby Vehicles)
    var listCard = CreateColumnCard(_contentRoot, "DockingTargetsCard");

    var controlsRow = CreateRow(listCard);
    var sortFieldLabel = _dockingSortField == StationDockSortField.Distance
      ? ResolveDockText(ModTranslations.DockUI_SortDistance, "Sort: Distance")
      : ResolveDockText(ModTranslations.DockUI_SortName, "Sort: Name");

    var sortFieldToggle = CreateButton(
      controlsRow,
      sortFieldLabel,
      160f,
      () =>
      {
        _dockingSortField = _dockingSortField == StationDockSortField.Distance
          ? StationDockSortField.Name
          : StationDockSortField.Distance;
        RebuildContent();
      },
      true,
      centerText: true);
    sortFieldToggle.gameObject.name = "DockSortFieldToggle";

    VehicleGuiListComponent.CreateListControls(
      listCard,
      State.DockingListState,
      sortFieldLabel,
      ResolveDockText(ModTranslations.DockUI_SearchPlaceholder, "Search stations or nearby vehicles..."),
      RebuildDockingTargetRows);

    var rowsObj = new GameObject("DockingTargetRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    rowsObj.transform.SetParent(listCard, false);
    var rowsLayout = rowsObj.GetComponent<VerticalLayoutGroup>();
    rowsLayout.spacing = 6f;
    rowsLayout.childControlWidth = true;
    rowsLayout.childControlHeight = true;
    rowsLayout.childForceExpandWidth = true;
    rowsLayout.childForceExpandHeight = false;
    rowsObj.GetComponent<LayoutElement>().flexibleWidth = 1f;
    _dockingRowsRoot = rowsObj.transform;

    RebuildDockingTargetRows();
  }

  private void BuildDockQuickActionButton(
    Transform rowParent,
    VehicleDockController dockCtrl,
    List<StationDockCandidate> candidates)
  {
    if (dockCtrl.IsDockingOrDocked)
    {
      CreateButton(
        rowParent,
        ResolveDockText(ModTranslations.DockUI_UndockButton, "Undock"),
        140f,
        () => ExecuteDockUiAction(() => dockCtrl.RequestUndock(), "Released dock", dockCtrl),
        true,
        centerText: true);

      if (dockCtrl.IsDockingOrDockedAtStation)
      {
        CreateButton(
          rowParent,
          ResolveDockText(ModTranslations.DockUI_UndockAndExitButton, "Undock & Exit"),
          160f,
          () => ExecuteDockUiAction(() => dockCtrl.RequestUndockAndExit(), "Exiting dock", dockCtrl),
          true,
          centerText: true);
      }

      return;
    }

    if (dockCtrl.HasDockedChildren)
    {
      var releaseAllLabel = ResolveDockText(ModTranslations.DockUI_ReleaseAllButton, "Release All Docked Vehicles");
      CreateDockButton(
        rowParent,
        releaseAllLabel,
        ComputeDockButtonWidth(releaseAllLabel, 280f, 380f),
        () => ExecuteDockUiAction(() => dockCtrl.ReleaseAllDockedChildren() > 0, "Released all docked vehicles", dockCtrl),
        true);
      return;
    }

    var sortedNearest = StationDockListCore.FilterAndSort(candidates, new GuiListState(sortAscending: true), StationDockSortField.Distance);
    StationDockCandidate? nearestEligible = null;
    for (var i = 0; i < sortedNearest.Count; i++)
    {
      var c = sortedNearest[i];
      if (c.IsInRange && !c.IsOccupied && !c.IsFabricating && c.IsChannelCompatible)
      {
        if (dockCtrl.Manager != null && dockCtrl.Manager.IsRailVehicle && c.TargetKind == StationDockTargetKind.Station)
        {
          continue;
        }
        nearestEligible = c;
        break;
      }
    }

    if (nearestEligible != null && (dockCtrl.Manager == null || !dockCtrl.Manager.IsRailVehicle))
    {
      var target = nearestEligible;
      var label = FormatDockAtNearestButtonLabel(target.DisplayName);
      CreateDockButton(
        rowParent,
        label,
        ComputeDockButtonWidth(label, 280f, 520f),
        () =>
        {
          if (target.TargetKind == StationDockTargetKind.Station)
          {
            ExecuteDockUiAction(
              () => dockCtrl.RequestStationDock(target.TargetId, _selectedDockClampIndex, DockingConfig.WorldYawSnapDegrees),
              $"Docked at {target.DisplayName}",
              dockCtrl);
          }
          else
          {
            var other = VehicleManager.GetVehicle(target.VehiclePersistentId);
            ExecuteDockUiAction(
              () => other != null && dockCtrl.RequestVehicleTether(other, _selectedDockClampIndex),
              $"Docked at {target.DisplayName}",
              dockCtrl);
          }
        },
        true);
    }
  }

  internal void RebuildDockingTargetRows()
  {
    if (_dockingRowsRoot == null || _dockingTabVehicle == null) return;
    ClearChildren(_dockingRowsRoot);

    var dockCtrl = _dockingTabVehicle.GetOrAddDockController();
    var isAdmin = LocalAdminPermission.IsLocalPlayerAdmin(SynchronizationManagerAdminProvider.Instance);
    var allCandidates = dockCtrl.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var visibleCandidates = new List<StationDockCandidate>(allCandidates.Count);
    for (var i = 0; i < allCandidates.Count; i++)
    {
      var c = allCandidates[i];
      if (!c.IsChannelCompatible && !c.IsDockedHere)
      {
        if (!isAdmin) continue;
        c.StatusBadge = StationDockQueryCore.FormatAdminChannelMismatchBadge(c.DockChannels);
      }

      visibleCandidates.Add(c);
    }

    var filtered = StationDockListCore.FilterAndSort(visibleCandidates, State.DockingListState, _dockingSortField);

    if (filtered.Count == 0)
    {
      Widgets.CreateWrappedText(
        _dockingRowsRoot,
        ResolveDockText(ModTranslations.DockUI_NoTargetsFound, "No Vehicle Stations or nearby vehicles found."),
        15,
        Color.gray);
      return;
    }

    var isCurrentRail = _dockingTabVehicle.IsRailVehicle;

    for (var i = 0; i < filtered.Count; i++)
    {
      var candidate = filtered[i];
      var row = VehicleGuiListComponent.CreateHorizontalRow(_dockingRowsRoot, 48f);
      row.gameObject.name = $"DockTargetRow_{candidate.TargetId}";

      var distText = $"{Mathf.RoundToInt(Mathf.Max(0f, candidate.DistanceMeters))}m";
      var clampInfo = candidate.TargetKind == StationDockTargetKind.Vehicle
        ? $" · Clamps: {candidate.ClampCount}"
        : string.Empty;
      var summary = $"{candidate.DisplayName}  [{candidate.VariantLabel}]  {distText}{clampInfo}  [{candidate.StatusBadge}]";
      if (candidate.IsDockedHere)
      {
        summary = $"[SELECTED] {summary}";
      }

      var label = CreateText(
        row,
        summary,
        16,
        candidate.IsDockedHere ? AdminGreenColor : Color.white);
      label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      VehicleGuiListComponent.AddActionSpacer(row);

      if (candidate.TargetKind == StationDockTargetKind.Station)
      {
        if (candidate.IsDockedHere)
        {
          CreateButton(
            row,
            ResolveDockText(ModTranslations.DockUI_UndockButton, "Undock"),
            110f,
            () => ExecuteDockUiAction(() => dockCtrl.RequestUndock(), "Released dock", dockCtrl),
            true,
            centerText: true);

          CreateButton(
            row,
            ResolveDockText(ModTranslations.DockUI_UndockAndExitButton, "Undock & Exit"),
            145f,
            () => ExecuteDockUiAction(() => dockCtrl.RequestUndockAndExit(), "Exiting dock", dockCtrl),
            true,
            centerText: true);
        }
        else if (!isCurrentRail)
        {
          var stationId = candidate.TargetId;
          var stationName = candidate.DisplayName;
          var canDock = candidate.IsInRange && !candidate.IsOccupied && !candidate.IsFabricating && candidate.IsChannelCompatible;
          CreateButton(
            row,
            ResolveDockText(ModTranslations.DockUI_DockButton, "Dock"),
            130f,
            () => ExecuteDockUiAction(
              () => dockCtrl.RequestStationDock(stationId, _selectedDockClampIndex, DockingConfig.WorldYawSnapDegrees),
              $"Docked at {stationName}",
              dockCtrl),
            canDock,
            centerText: true);
        }
      }
      else
      {
        var targetVehicleId = candidate.VehiclePersistentId;
        var targetName = candidate.DisplayName;
        if (candidate.IsCurrentParent)
        {
          CreateButton(
            row,
            ResolveDockText(ModTranslations.DockUI_ReleaseButton, "Release"),
            130f,
            () => ExecuteDockUiAction(() => dockCtrl.RequestUndock(), "Released dock", dockCtrl),
            true,
            centerText: true);
        }
        else if (candidate.IsCurrentChild)
        {
          CreateButton(
            row,
            ResolveDockText(ModTranslations.DockUI_ReleaseButton, "Release"),
            130f,
            () =>
            {
              var childVeh = VehicleManager.GetVehicle(targetVehicleId);
              ExecuteDockUiAction(
                () => childVeh != null && childVeh.GetOrAddDockController().RequestUndock(),
                $"Released {targetName}",
                dockCtrl);
            },
            true,
            centerText: true);
        }
        else
        {
          if (!isCurrentRail)
          {
            var dockToTargetLabel = ResolveDockText(ModTranslations.DockUI_DockToTargetButton, "Dock to Target (Target = Controller)");
            CreateDockButton(
              row,
              dockToTargetLabel,
              ComputeDockButtonWidth(dockToTargetLabel, 260f, 360f),
              () =>
              {
                var parentVeh = VehicleManager.GetVehicle(targetVehicleId);
                ExecuteDockUiAction(
                  () => parentVeh != null && dockCtrl.RequestVehicleTether(parentVeh, _selectedDockClampIndex),
                  $"Docked to {targetName}",
                  dockCtrl);
              },
              candidate.IsInRange && candidate.IsChannelCompatible);
          }

          var canPull = candidate.IsInRange && !candidate.IsRailVehicle && candidate.IsChannelCompatible;
          var pullTargetLabel = ResolveDockText(ModTranslations.DockUI_PullTargetButton, "Pull Target (This = Controller)");
          CreateDockButton(
            row,
            pullTargetLabel,
            ComputeDockButtonWidth(pullTargetLabel, 240f, 340f),
            () =>
            {
              var childVeh = VehicleManager.GetVehicle(targetVehicleId);
              ExecuteDockUiAction(
                () => childVeh != null && dockCtrl.RequestPullChildVehicle(childVeh),
                $"Pulled {targetName}",
                childVeh != null ? childVeh.GetOrAddDockController() : dockCtrl);
            },
            canPull);
        }
      }
    }
  }

  private void ExecuteDockUiAction(Func<bool> action, string successDetail, VehicleDockController failureSource)
  {
    if (action())
    {
      State.SetSavedStatus(successDetail);
    }
    else
    {
      State.SetErrorStatus(FormatDockFailureReason(failureSource.LastFailureReason));
    }

    RebuildContent();
  }

  internal static string FormatDockStatusSummary(VehicleDockController dockCtrl)
  {
    switch (dockCtrl.CurrentPhase)
    {
      case StationDockPhase.Docked:
        return string.Format(
          CultureInfo.InvariantCulture,
          ResolveDockText(ModTranslations.DockUI_StatusDockedChildFormat, "Docked as Child at {0} (Kinematic · No Damage)"),
          dockCtrl.ActiveTargetDisplayName);

      case StationDockPhase.Rotating:
        return string.Format(
          CultureInfo.InvariantCulture,
          ResolveDockText(ModTranslations.DockUI_StatusRotatingFormat, "Rotating to Align ({0})..."),
          dockCtrl.ActiveTargetDisplayName);

      case StationDockPhase.Translating:
        return string.Format(
          CultureInfo.InvariantCulture,
          ResolveDockText(ModTranslations.DockUI_StatusTranslatingFormat, "Moving to Dock ({0})..."),
          dockCtrl.ActiveTargetDisplayName);

      default:
        if (dockCtrl.HasDockedChildren)
        {
          return string.Format(
            CultureInfo.InvariantCulture,
            ResolveDockText(ModTranslations.DockUI_StatusParentFormat, "Parent Controller ({0} Docked Child(ren))"),
            dockCtrl.GetDockedChildCount());
        }

        return ResolveDockText(ModTranslations.DockUI_StatusNotDocked, "Not Docked");
    }
  }

  internal static string FormatDockFailureReason(StationDockFailureReason reason)
  {
    return reason switch
    {
      StationDockFailureReason.Disabled => "Vehicle docking is disabled in config.",
      StationDockFailureReason.RailCannotBeChild => "Rail vehicles are Parent-only and cannot dock as a Child.",
      StationDockFailureReason.SelfDocking => "A vehicle cannot dock to itself.",
      StationDockFailureReason.CircularParenting => "Circular parent-child docking is not allowed.",
      StationDockFailureReason.MissingDockClamp => "A Vehicle Dock Clamp is required on the vehicle to dock.",
      StationDockFailureReason.TargetUnavailable => "Selected dock target is no longer available.",
      StationDockFailureReason.OutOfRange => "Target is out of docking range.",
      StationDockFailureReason.StationOccupied => "This Vehicle Station dock is already occupied.",
      StationDockFailureReason.FabricationLocked => "Vehicle Station is busy fabricating.",
      StationDockFailureReason.BlockedOrTimedOut => "Docking approach timed out or was blocked.",
      StationDockFailureReason.NotDocked => "Vehicle is not currently docked.",
      StationDockFailureReason.ChannelMismatch => ResolveDockText(
        ModTranslations.DockUI_ErrorChannelMismatch,
        "Docking channel mismatch. Add a shared channel on both the vehicle and dock."),
      _ => "Unable to complete docking action."
    };
  }

  private static Button CreateDockButton(
    Transform parent,
    string label,
    float width,
    Action onClick,
    bool interactable)
  {
    var button = CreateButton(parent, label, width, onClick, interactable, centerText: true);
    var txt = button.GetComponentInChildren<Text>(true);
    if (txt != null)
    {
      txt.resizeTextForBestFit = true;
      txt.resizeTextMinSize = 13;
      txt.resizeTextMaxSize = 18;
      txt.horizontalOverflow = HorizontalWrapMode.Overflow;
      txt.verticalOverflow = VerticalWrapMode.Truncate;
    }

    return button;
  }

  internal static string FormatDockAtNearestButtonLabel(string? targetDisplayName, int maxTargetNameLength = 26)
  {
    var safeName = string.IsNullOrWhiteSpace(targetDisplayName) ? "Target" : targetDisplayName!.Trim();
    if (maxTargetNameLength >= 4 && safeName.Length > maxTargetNameLength)
    {
      safeName = safeName.Substring(0, maxTargetNameLength - 3).TrimEnd() + "...";
    }

    return string.Format(
      CultureInfo.InvariantCulture,
      ResolveDockText(ModTranslations.DockUI_DockAtNearestFormat, "Dock at Nearest ({0})"),
      safeName);
  }

  internal static float ComputeDockButtonWidth(string? label, float minWidth, float maxWidth)
  {
    var len = string.IsNullOrEmpty(label) ? 0 : label!.Length;
    var estimated = 36f + len * 11f;
    return Mathf.Clamp(estimated, minWidth, maxWidth);
  }

  internal static string FormatWorldYawSnapOptionLabel(int snapDegrees)
  {
    var normalized = StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(snapDegrees);
    if (normalized == StationDockConstants.AutoWorldYawSnap90Degrees)
    {
      return ResolveDockText(ModTranslations.DockUI_WorldYawSnapAuto90, "Auto (Nearest 90°)");
    }

    if (normalized == StationDockConstants.AutoWorldYawSnap45Degrees)
    {
      return ResolveDockText(ModTranslations.DockUI_WorldYawSnapAuto45, "Auto (Nearest 45°)");
    }

    return string.Format(CultureInfo.InvariantCulture, "{0}°", normalized);
  }

  private static string ResolveDockText(string? localized, string fallback)
  {
    return string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
  }
}
