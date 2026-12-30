using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.UI;

/// <summary>
/// Shared modern uGUI Docking Configurator built on <see cref="VehicleGuiWidgets"/> so both
/// the Vehicle Station GUI (<see cref="VehicleStationUIPanel"/> / <c>RailUIPanel</c>) and
/// the Vehicle GUI (<see cref="VehicleUIPanel"/> Docking tab) share identical layout, validation,
/// clearance controls, Entry/Exit point controls, and 3D dock point visualization toggles.
/// </summary>
public static class VehicleDockConfiguratorWidgets
{
  private static readonly Color CardBgColor = new(0.11f, 0.10f, 0.09f, 0.94f);
  private static readonly Color InputBgColor = new(0.08f, 0.07f, 0.06f, 0.96f);
  private static readonly Color ActiveToggleColor = new(0.55f, 0.36f, 0.14f, 1f);
  private static readonly Color InactiveToggleColor = new(0.20f, 0.18f, 0.16f, 0.95f);

  public sealed class ConfiguratorCallbacks
  {
    public string HeaderTitle { get; set; } = "Docking Defaults & Safety";
    public bool ShowDockPointOffset { get; set; }
    public bool ShowDockYaw { get; set; }
    public bool ShowMinClearance { get; set; } = true;
    public bool ShowKeepOutBox { get; set; }
    public bool ShowAutoDockZone { get; set; }
    public bool ShowMaxDockDistance { get; set; }
    public DockingProfileConfig Profile { get; set; }
    public Vector3 DefaultDockOffset { get; set; } = new(0f, 0.5f, 8f);

    public Action<Vector3>? OnApplyDockOffset { get; set; }
    public Action<float>? OnApplyDockYaw { get; set; }
    public Action<float>? OnApplyMinClearance { get; set; }
    public Action<bool>? OnToggleKeepOutBox { get; set; }
    public Action<Vector3>? OnApplyKeepOutBoxOffset { get; set; }
    public Action<Vector3>? OnApplyKeepOutBoxSize { get; set; }
    public Action<float>? OnApplyKeepOutBoxYaw { get; set; }
    public Action<Vector3>? OnApplyEntryExitOffset { get; set; }
    public Action<float>? OnApplyExitYaw { get; set; }
    public Action<bool>? OnToggleAutoDock { get; set; }
    public Action<float>? OnApplyAutoDockRadius { get; set; }
    public Action<float>? OnApplySafeDockRadius { get; set; }
    public Action<float>? OnApplyMaxDockDistance { get; set; }
    public Action<bool>? OnToggleVisualize { get; set; }
    public Action<string>? OnSaved { get; set; }
    public Action<string>? OnError { get; set; }
    public Action? OnRequestRebuild { get; set; }
  }

  /// <summary>
  /// Renders the shared Docking Configurator card into <paramref name="parent"/>.
  /// </summary>
  public static Transform Render(
    Transform parent,
    VehicleGuiWidgets widgets,
    ConfiguratorCallbacks callbacks)
  {
    var card = CreateCard(parent, "SharedDockConfiguratorCard");
    var profile = callbacks.Profile;

    // Header row + Visualize Dock Points toggle on the right
    var headerRow = VehicleGuiWidgets.CreateRow(card);
    var title = widgets.CreateText(headerRow, callbacks.HeaderTitle, 18, VehicleGuiWidgets.HeadingColor);
    title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    var visLabel = profile.VisualizeDockPoints ? "[ON] Hide Dock Points" : "Visualize Dock Points";
    var visBtn = widgets.CreateButton(
      headerRow,
      visLabel,
      200f,
      () =>
      {
        var next = !profile.VisualizeDockPoints;
        callbacks.OnToggleVisualize?.Invoke(next);
        callbacks.OnSaved?.Invoke($"visualize={next}");
        callbacks.OnRequestRebuild?.Invoke();
      },
      true,
      true);
    var visImg = visBtn.GetComponent<Image>();
    if (visImg != null) visImg.color = profile.VisualizeDockPoints ? ActiveToggleColor : InactiveToggleColor;

    // Optional: Dock Point Offset (Station)
    if (callbacks.ShowDockPointOffset)
    {
      BuildVectorSection(
        card,
        widgets,
        $"Dock Point Offset (Local X:{DockingConfiguratorCore.FormatNumber(profile.DockOffset.x)}m, Y:{DockingConfiguratorCore.FormatNumber(profile.DockOffset.y)}m, Z:{DockingConfiguratorCore.FormatNumber(profile.DockOffset.z)}m)",
        "DockOffset",
        profile.DockOffset,
        callbacks.DefaultDockOffset,
        next =>
        {
          callbacks.OnApplyDockOffset?.Invoke(next);
          callbacks.OnSaved?.Invoke(
            $"dockOffset={DockingConfiguratorCore.FormatNumber(next.x)},{DockingConfiguratorCore.FormatNumber(next.y)},{DockingConfiguratorCore.FormatNumber(next.z)}");
          callbacks.OnRequestRebuild?.Invoke();
        },
        err => callbacks.OnError?.Invoke(err));
    }

    // Optional: Dock Vehicle Rotation (Station, World Y: 0° = Cardinal North)
    if (callbacks.ShowDockYaw)
    {
      BuildYawSection(
        card,
        widgets,
        $"Dock Rotation (World Y: {StationDockAlignmentCore.FormatWorldYawCardinal(profile.DockYawOffset)})",
        profile.DockYawOffset,
        next =>
        {
          callbacks.OnApplyDockYaw?.Invoke(next);
          callbacks.OnSaved?.Invoke($"dockYaw={DockingConfiguratorCore.FormatNumber(next)}");
          callbacks.OnRequestRebuild?.Invoke();
        });
    }

    // Optional: Per-Station Max Dock Distance (5m–200m, default 100m)
    if (callbacks.ShowMaxDockDistance)
    {
      var maxDockDist = DockingConfiguratorCore.ClampMaxDockDistanceMeters(
        profile.MaxDockDistanceMeters > 0f
          ? profile.MaxDockDistanceMeters
          : StationDockConstants.DefaultDockRangeMeters);
      var maxDockDistStr = DockingConfiguratorCore.FormatNumber(maxDockDist);
      var maxDockDistDraft = maxDockDistStr;
      var maxDockDistDirty = false;

      widgets.CreateText(
        card,
        $"Max Dock Distance ({maxDockDistStr}m — max range to dock at this station, up to {StationDockConstants.MaxDockRangeMeters:0}m):",
        15,
        VehicleGuiWidgets.HeadingColor);

      var maxDockRow = VehicleGuiWidgets.CreateRow(card);
      var maxDockInput = CreateNumericInput(
        maxDockRow,
        widgets,
        "MaxDockDistanceInput",
        maxDockDistStr,
        "100",
        72f,
        val =>
        {
          maxDockDistDraft = val;
          maxDockDistDirty = true;
        });

      widgets.CreateButton(maxDockRow, "-10m", 72f, () =>
      {
        var next = DockingConfiguratorCore.StepMaxDockDistance(maxDockDist, -10f);
        callbacks.OnApplyMaxDockDistance?.Invoke(next);
        callbacks.OnSaved?.Invoke($"maxDockDistance={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(maxDockRow, "+10m", 72f, () =>
      {
        var next = DockingConfiguratorCore.StepMaxDockDistance(maxDockDist, 10f);
        callbacks.OnApplyMaxDockDistance?.Invoke(next);
        callbacks.OnSaved?.Invoke($"maxDockDistance={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(maxDockRow, "Apply", 82f, () =>
      {
        var rawDist = maxDockDistDirty ? maxDockDistDraft : maxDockInput.text;
        if (!DockingConfiguratorCore.TryParseMaxDockDistance(rawDist, out var parsed, out var err))
        {
          callbacks.OnError?.Invoke(err);
          return;
        }

        callbacks.OnApplyMaxDockDistance?.Invoke(parsed);
        callbacks.OnSaved?.Invoke($"maxDockDistance={DockingConfiguratorCore.FormatNumber(parsed)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(maxDockRow, $"Reset ({StationDockConstants.DefaultDockRangeMeters:0}m)", 114f, () =>
      {
        var def = StationDockConstants.DefaultDockRangeMeters;
        callbacks.OnApplyMaxDockDistance?.Invoke(def);
        callbacks.OnSaved?.Invoke($"maxDockDistance={DockingConfiguratorCore.FormatNumber(def)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);
    }

    // Optional: Minimum Hull Clearance (Vehicles, default 3m)
    if (callbacks.ShowMinClearance)
    {
      var clearanceStr = DockingConfiguratorCore.FormatNumber(profile.MinClearanceMeters);
      var clearanceDraft = clearanceStr;
      var clearanceDirty = false;
      widgets.CreateText(
        card,
        $"Min Hull Clearance ({clearanceStr}m — closest point never clips dock):",
        15,
        VehicleGuiWidgets.HeadingColor);
      var clearanceRow = VehicleGuiWidgets.CreateRow(card);
      var clearanceInput = CreateNumericInput(
        clearanceRow,
        widgets,
        "MinClearanceInput",
        clearanceStr,
        "3",
        84f,
        val =>
        {
          clearanceDraft = val;
          clearanceDirty = true;
        });

      widgets.CreateButton(clearanceRow, "-0.5m", 80f, () =>
      {
        var next = DockingConfiguratorCore.StepClearance(profile.MinClearanceMeters, -0.5f);
        callbacks.OnApplyMinClearance?.Invoke(next);
        callbacks.OnSaved?.Invoke($"minClearance={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(clearanceRow, "+0.5m", 80f, () =>
      {
        var next = DockingConfiguratorCore.StepClearance(profile.MinClearanceMeters, 0.5f);
        callbacks.OnApplyMinClearance?.Invoke(next);
        callbacks.OnSaved?.Invoke($"minClearance={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(clearanceRow, "Apply", 90f, () =>
      {
        var rawClearance = clearanceDirty ? clearanceDraft : clearanceInput.text;
        if (!DockingConfiguratorCore.TryParseClearance(rawClearance, out var parsed, out var err))
        {
          callbacks.OnError?.Invoke(err);
          return;
        }

        callbacks.OnApplyMinClearance?.Invoke(parsed);
        callbacks.OnSaved?.Invoke($"minClearance={DockingConfiguratorCore.FormatNumber(parsed)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(clearanceRow, "Reset (3m)", 110f, () =>
      {
        var def = StationDockConstants.DefaultMinDockClearanceMeters;
        callbacks.OnApplyMinClearance?.Invoke(def);
        callbacks.OnSaved?.Invoke($"minClearance={DockingConfiguratorCore.FormatNumber(def)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);
    }

    // Optional: Station Keep-Out Box (customizable rectangular exclusion zone protecting piers/docks)
    if (callbacks.ShowKeepOutBox)
    {
      var boxSize = DockingConfiguratorCore.ClampKeepOutBoxSize(
        profile.KeepOutBoxSize.sqrMagnitude > 1e-4f
          ? profile.KeepOutBoxSize
          : StationDockConstants.DefaultKeepOutBoxSize);
      var boxOffset = DockingConfiguratorCore.ClampOffset(profile.KeepOutBoxOffset);
      var boxYaw = DockingConfiguratorCore.NormalizeYawDegrees(profile.KeepOutBoxYawOffset);

      var keepOutHeaderRow = VehicleGuiWidgets.CreateRow(card);
      var keepOutTitle = widgets.CreateText(
        keepOutHeaderRow,
        $"Dock Keep-Out Box ({DockingConfiguratorCore.FormatNumber(boxSize.x)}x{DockingConfiguratorCore.FormatNumber(boxSize.y)}x{DockingConfiguratorCore.FormatNumber(boxSize.z)}m — prevents clipping into dock area):",
        15,
        VehicleGuiWidgets.HeadingColor);
      keepOutTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      var keepOutToggleLabel = profile.KeepOutBoxEnabled ? "Keep-Out: [ON]" : "Keep-Out: [OFF]";
      var keepOutToggleBtn = widgets.CreateButton(
        keepOutHeaderRow,
        keepOutToggleLabel,
        175f,
        () =>
        {
          var next = !profile.KeepOutBoxEnabled;
          callbacks.OnToggleKeepOutBox?.Invoke(next);
          callbacks.OnSaved?.Invoke($"keepOutBox={next}");
          callbacks.OnRequestRebuild?.Invoke();
        },
        true,
        true);
      var keepOutImg = keepOutToggleBtn.GetComponent<Image>();
      if (keepOutImg != null) keepOutImg.color = profile.KeepOutBoxEnabled ? ActiveToggleColor : InactiveToggleColor;

      BuildVectorSection(
        card,
        widgets,
        $"Keep-Out Box Offset (Local X:{DockingConfiguratorCore.FormatNumber(boxOffset.x)}m, Y:{DockingConfiguratorCore.FormatNumber(boxOffset.y)}m, Z:{DockingConfiguratorCore.FormatNumber(boxOffset.z)}m)",
        "KeepOutBoxOffset",
        boxOffset,
        StationDockConstants.DefaultKeepOutBoxOffset,
        next =>
        {
          callbacks.OnApplyKeepOutBoxOffset?.Invoke(next);
          callbacks.OnSaved?.Invoke(
            $"keepOutOffset={DockingConfiguratorCore.FormatNumber(next.x)},{DockingConfiguratorCore.FormatNumber(next.y)},{DockingConfiguratorCore.FormatNumber(next.z)}");
          callbacks.OnRequestRebuild?.Invoke();
        },
        err => callbacks.OnError?.Invoke(err));

      BuildKeepOutBoxSizeSection(
        card,
        widgets,
        $"Keep-Out Box Size (X:{DockingConfiguratorCore.FormatNumber(boxSize.x)}m, Y:{DockingConfiguratorCore.FormatNumber(boxSize.y)}m, Z:{DockingConfiguratorCore.FormatNumber(boxSize.z)}m)",
        boxSize,
        next =>
        {
          callbacks.OnApplyKeepOutBoxSize?.Invoke(next);
          callbacks.OnSaved?.Invoke(
            $"keepOutSize={DockingConfiguratorCore.FormatNumber(next.x)},{DockingConfiguratorCore.FormatNumber(next.y)},{DockingConfiguratorCore.FormatNumber(next.z)}");
          callbacks.OnRequestRebuild?.Invoke();
        },
        err => callbacks.OnError?.Invoke(err));

      BuildYawSection(
        card,
        widgets,
        $"Keep-Out Box Rotation (Local Y: {DockingConfiguratorCore.FormatNumber(boxYaw)}°)",
        boxYaw,
        next =>
        {
          callbacks.OnApplyKeepOutBoxYaw?.Invoke(next);
          callbacks.OnSaved?.Invoke($"keepOutYaw={DockingConfiguratorCore.FormatNumber(next)}");
          callbacks.OnRequestRebuild?.Invoke();
        });
    }

    // Optional: Auto-Dock Zone & Exit / Safe Radius (Opt-in per Station, with clamp-based rearm hysteresis)
    if (callbacks.ShowAutoDockZone)
    {
      var autoDockRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(profile.AutoDockRadiusMeters);
      var safeDockRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(
        profile.SafeDockRadiusMeters > 0f ? profile.SafeDockRadiusMeters : StationDockConstants.DefaultSafeDockRadiusMeters);
      var autoDockRadiusStr = DockingConfiguratorCore.FormatNumber(autoDockRadius);
      var safeDockRadiusStr = DockingConfiguratorCore.FormatNumber(safeDockRadius);
      var autoDockDraft = autoDockRadiusStr;
      var autoDockDirty = false;
      var safeDockDraft = safeDockRadiusStr;
      var safeDockDirty = false;

      widgets.CreateText(
        card,
        $"Auto-Dock Zone (Opt-In · Capture: {autoDockRadiusStr}m · Safe / Rearm: {safeDockRadiusStr}m):",
        15,
        VehicleGuiWidgets.HeadingColor);

      var autoDockRow = VehicleGuiWidgets.CreateRow(card);
      var autoDockBtnLabel = profile.AutoDockEnabled ? "Auto-Dock: [ON]" : "Auto-Dock: [OFF]";
      var autoDockToggleBtn = widgets.CreateButton(
        autoDockRow,
        autoDockBtnLabel,
        150f,
        () =>
        {
          var next = !profile.AutoDockEnabled;
          callbacks.OnToggleAutoDock?.Invoke(next);
          callbacks.OnSaved?.Invoke($"autoDock={next}");
          callbacks.OnRequestRebuild?.Invoke();
        },
        true,
        true);
      var autoDockImg = autoDockToggleBtn.GetComponent<Image>();
      if (autoDockImg != null) autoDockImg.color = profile.AutoDockEnabled ? ActiveToggleColor : InactiveToggleColor;

      var autoDockInput = CreateNumericInput(
        autoDockRow,
        widgets,
        "AutoDockRadiusInput",
        autoDockRadiusStr,
        "8",
        72f,
        val =>
        {
          autoDockDraft = val;
          autoDockDirty = true;
        });

      widgets.CreateButton(autoDockRow, "-1m", 68f, () =>
      {
        var next = DockingConfiguratorCore.StepAutoDockRadius(autoDockRadius, -1f);
        callbacks.OnApplyAutoDockRadius?.Invoke(next);
        callbacks.OnSaved?.Invoke($"autoDockRadius={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(autoDockRow, "+1m", 68f, () =>
      {
        var next = DockingConfiguratorCore.StepAutoDockRadius(autoDockRadius, 1f);
        callbacks.OnApplyAutoDockRadius?.Invoke(next);
        callbacks.OnSaved?.Invoke($"autoDockRadius={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(autoDockRow, "Apply", 82f, () =>
      {
        var rawRadius = autoDockDirty ? autoDockDraft : autoDockInput.text;
        if (!DockingConfiguratorCore.TryParseAutoDockRadius(rawRadius, out var parsed, out var err))
        {
          callbacks.OnError?.Invoke(err);
          return;
        }

        callbacks.OnApplyAutoDockRadius?.Invoke(parsed);
        callbacks.OnSaved?.Invoke($"autoDockRadius={DockingConfiguratorCore.FormatNumber(parsed)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(autoDockRow, "Reset (8m)", 100f, () =>
      {
        var def = StationDockConstants.DefaultAutoDockRadiusMeters;
        callbacks.OnApplyAutoDockRadius?.Invoke(def);
        callbacks.OnSaved?.Invoke($"autoDockRadius={DockingConfiguratorCore.FormatNumber(def)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateText(
        card,
        $"Exit / Safe Radius ({safeDockRadiusStr}m around Exit Point — clipped at Auto-Dock zone; Auto-Dock re-arms after exiting both):",
        14,
        VehicleGuiWidgets.ParagraphColor);

      var safeDockRow = VehicleGuiWidgets.CreateRow(card);
      var safeDockInput = CreateNumericInput(
        safeDockRow,
        widgets,
        "SafeDockRadiusInput",
        safeDockRadiusStr,
        "18",
        72f,
        val =>
        {
          safeDockDraft = val;
          safeDockDirty = true;
        });

      widgets.CreateButton(safeDockRow, "-1m", 68f, () =>
      {
        var next = DockingConfiguratorCore.StepSafeDockRadius(safeDockRadius, -1f);
        callbacks.OnApplySafeDockRadius?.Invoke(next);
        callbacks.OnSaved?.Invoke($"safeDockRadius={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(safeDockRow, "+1m", 68f, () =>
      {
        var next = DockingConfiguratorCore.StepSafeDockRadius(safeDockRadius, 1f);
        callbacks.OnApplySafeDockRadius?.Invoke(next);
        callbacks.OnSaved?.Invoke($"safeDockRadius={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(safeDockRow, "Apply", 82f, () =>
      {
        var rawRadius = safeDockDirty ? safeDockDraft : safeDockInput.text;
        if (!DockingConfiguratorCore.TryParseSafeDockRadius(rawRadius, out var parsed, out var err))
        {
          callbacks.OnError?.Invoke(err);
          return;
        }

        callbacks.OnApplySafeDockRadius?.Invoke(parsed);
        callbacks.OnSaved?.Invoke($"safeDockRadius={DockingConfiguratorCore.FormatNumber(parsed)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);

      widgets.CreateButton(safeDockRow, "Reset (18m)", 104f, () =>
      {
        var def = StationDockConstants.DefaultSafeDockRadiusMeters;
        callbacks.OnApplySafeDockRadius?.Invoke(def);
        callbacks.OnSaved?.Invoke($"safeDockRadius={DockingConfiguratorCore.FormatNumber(def)}");
        callbacks.OnRequestRebuild?.Invoke();
      }, true, true);
    }

    // Exit Point Offset (used only when player triggers Undock & Exit)
    BuildVectorSection(
      card,
      widgets,
      $"Exit Point Offset (Local X:{DockingConfiguratorCore.FormatNumber(profile.EntryExitOffset.x)}m, Y:{DockingConfiguratorCore.FormatNumber(profile.EntryExitOffset.y)}m, Z:{DockingConfiguratorCore.FormatNumber(profile.EntryExitOffset.z)}m)",
      "EntryExitOffset",
      profile.EntryExitOffset,
      StationDockConstants.DefaultEntryExitOffset,
      next =>
      {
        callbacks.OnApplyEntryExitOffset?.Invoke(next);
        callbacks.OnSaved?.Invoke(
          $"entryExit={DockingConfiguratorCore.FormatNumber(next.x)},{DockingConfiguratorCore.FormatNumber(next.y)},{DockingConfiguratorCore.FormatNumber(next.z)}");
        callbacks.OnRequestRebuild?.Invoke();
      },
      err => callbacks.OnError?.Invoke(err));

    // Exit Rotation (World Y: 0° = Cardinal North)
    BuildYawSection(
      card,
      widgets,
      $"Exit Rotation (World Y: {StationDockAlignmentCore.FormatWorldYawCardinal(profile.ExitYawOffset)})",
      profile.ExitYawOffset,
      next =>
      {
        callbacks.OnApplyExitYaw?.Invoke(next);
        callbacks.OnSaved?.Invoke($"exitYaw={DockingConfiguratorCore.FormatNumber(next)}");
        callbacks.OnRequestRebuild?.Invoke();
      });

    return card;
  }

  private static void BuildVectorSection(
    Transform card,
    VehicleGuiWidgets widgets,
    string label,
    string prefix,
    Vector3 current,
    Vector3 defaultValue,
    Action<Vector3> onApply,
    Action<string> onError)
  {
    widgets.CreateText(card, label, 15, VehicleGuiWidgets.HeadingColor);

    var stepperRow = VehicleGuiWidgets.CreateRow(card);
    widgets.CreateButton(stepperRow, "X-0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(-0.5f, 0f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "X+0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(0.5f, 0f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Y-0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(0f, -0.5f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Y+0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(0f, 0.5f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Z-0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(0f, 0f, -0.5f))), true, true);
    widgets.CreateButton(stepperRow, "Z+0.5", 72f, () => onApply(DockingConfiguratorCore.StepOffset(current, new Vector3(0f, 0f, 0.5f))), true, true);
    widgets.CreateButton(stepperRow, "Reset", 80f, () => onApply(defaultValue), true, true);

    var xDraft = DockingConfiguratorCore.FormatNumber(current.x);
    var yDraft = DockingConfiguratorCore.FormatNumber(current.y);
    var zDraft = DockingConfiguratorCore.FormatNumber(current.z);
    var xDirty = false;
    var yDirty = false;
    var zDirty = false;

    var inputRow = VehicleGuiWidgets.CreateRow(card);
    widgets.CreateText(inputRow, "X:", 15, VehicleGuiWidgets.ParagraphColor);
    var xInput = CreateNumericInput(inputRow, widgets, $"{prefix}XInput", xDraft, "0", 80f, v => { xDraft = v; xDirty = true; });
    widgets.CreateText(inputRow, "Y:", 15, VehicleGuiWidgets.ParagraphColor);
    var yInput = CreateNumericInput(inputRow, widgets, $"{prefix}YInput", yDraft, "0", 80f, v => { yDraft = v; yDirty = true; });
    widgets.CreateText(inputRow, "Z:", 15, VehicleGuiWidgets.ParagraphColor);
    var zInput = CreateNumericInput(inputRow, widgets, $"{prefix}ZInput", zDraft, "4", 80f, v => { zDraft = v; zDirty = true; });
    widgets.CreateButton(inputRow, "Apply", 90f, () =>
    {
      var rawX = xDirty ? xDraft : xInput.text;
      var rawY = yDirty ? yDraft : yInput.text;
      var rawZ = zDirty ? zDraft : zInput.text;
      if (!DockingConfiguratorCore.TryParseOffset(rawX, rawY, rawZ, out var parsed, out var err))
      {
        onError(err);
        return;
      }

      onApply(parsed);
    }, true, true);
  }

  private static void BuildKeepOutBoxSizeSection(
    Transform card,
    VehicleGuiWidgets widgets,
    string label,
    Vector3 current,
    Action<Vector3> onApply,
    Action<string> onError)
  {
    widgets.CreateText(card, label, 15, VehicleGuiWidgets.HeadingColor);

    var stepperRow = VehicleGuiWidgets.CreateRow(card);
    widgets.CreateButton(stepperRow, "X-1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(-1f, 0f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "X+1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(1f, 0f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Y-1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(0f, -1f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Y+1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(0f, 1f, 0f))), true, true);
    widgets.CreateButton(stepperRow, "Z-1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(0f, 0f, -1f))), true, true);
    widgets.CreateButton(stepperRow, "Z+1", 66f, () => onApply(DockingConfiguratorCore.StepKeepOutBoxSize(current, new Vector3(0f, 0f, 1f))), true, true);
    widgets.CreateButton(stepperRow, "Reset", 80f, () => onApply(StationDockConstants.DefaultKeepOutBoxSize), true, true);

    var xDraft = DockingConfiguratorCore.FormatNumber(current.x);
    var yDraft = DockingConfiguratorCore.FormatNumber(current.y);
    var zDraft = DockingConfiguratorCore.FormatNumber(current.z);
    var xDirty = false;
    var yDirty = false;
    var zDirty = false;

    var inputRow = VehicleGuiWidgets.CreateRow(card);
    widgets.CreateText(inputRow, "X:", 15, VehicleGuiWidgets.ParagraphColor);
    var xInput = CreateNumericInput(inputRow, widgets, "KeepOutBoxSizeXInput", xDraft, "6", 80f, v => { xDraft = v; xDirty = true; });
    widgets.CreateText(inputRow, "Y:", 15, VehicleGuiWidgets.ParagraphColor);
    var yInput = CreateNumericInput(inputRow, widgets, "KeepOutBoxSizeYInput", yDraft, "4", 80f, v => { yDraft = v; yDirty = true; });
    widgets.CreateText(inputRow, "Z:", 15, VehicleGuiWidgets.ParagraphColor);
    var zInput = CreateNumericInput(inputRow, widgets, "KeepOutBoxSizeZInput", zDraft, "6", 80f, v => { zDraft = v; zDirty = true; });
    widgets.CreateButton(inputRow, "Apply", 90f, () =>
    {
      var rawX = xDirty ? xDraft : xInput.text;
      var rawY = yDirty ? yDraft : yInput.text;
      var rawZ = zDirty ? zDraft : zInput.text;
      if (!DockingConfiguratorCore.TryParseKeepOutBoxSize(rawX, rawY, rawZ, out var parsed, out var err))
      {
        onError(err);
        return;
      }

      onApply(parsed);
    }, true, true);
  }

  private static void BuildYawSection(
    Transform card,
    VehicleGuiWidgets widgets,
    string label,
    float currentYaw,
    Action<float> onApply)
  {
    widgets.CreateText(card, label, 15, VehicleGuiWidgets.HeadingColor);
    var row = VehicleGuiWidgets.CreateRow(card);
    var norm = DockingConfiguratorCore.NormalizeYawDegrees(currentYaw);
    widgets.CreateButton(row, "-90°", 78f, () => onApply(DockingConfiguratorCore.NormalizeYawDegrees(norm - 90f)), true, true);
    widgets.CreateButton(row, "-15°", 78f, () => onApply(DockingConfiguratorCore.NormalizeYawDegrees(norm - 15f)), true, true);
    widgets.CreateButton(row, "+15°", 78f, () => onApply(DockingConfiguratorCore.NormalizeYawDegrees(norm + 15f)), true, true);
    widgets.CreateButton(row, "+90°", 78f, () => onApply(DockingConfiguratorCore.NormalizeYawDegrees(norm + 90f)), true, true);
    widgets.CreateButton(row, "Reset", 88f, () => onApply(0f), true, true);
  }

  private static Transform CreateCard(Transform parent, string name)
  {
    var card = new GameObject(
      name,
      typeof(RectTransform),
      typeof(Image),
      typeof(VerticalLayoutGroup),
      typeof(LayoutElement));
    card.transform.SetParent(parent, false);
    card.GetComponent<Image>().color = CardBgColor;

    var vl = card.GetComponent<VerticalLayoutGroup>();
    vl.padding = new RectOffset(12, 12, 10, 10);
    vl.spacing = 8f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;

    card.GetComponent<LayoutElement>().flexibleWidth = 1f;
    return card.transform;
  }

  private static InputField CreateNumericInput(
    Transform parent,
    VehicleGuiWidgets widgets,
    string name,
    string initialValue,
    string placeholderText,
    float width,
    Action<string>? onValueChanged = null)
  {
    var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    go.GetComponent<Image>().color = InputBgColor;

    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 36f;
    le.preferredHeight = 36f;
    le.minWidth = width;
    le.preferredWidth = width;
    le.flexibleWidth = 0f;

    var textComp = widgets.CreateText(go.transform, initialValue, 15, Color.white);
    VehicleGuiWidgets.StretchRect((RectTransform)textComp.transform, 8f, 4f);
    textComp.supportRichText = false;

    var placeholderComp = widgets.CreateText(go.transform, placeholderText, 15, new Color(0.65f, 0.65f, 0.65f, 0.7f));
    VehicleGuiWidgets.StretchRect((RectTransform)placeholderComp.transform, 8f, 4f);

    var input = go.GetComponent<InputField>();
    input.textComponent = textComp;
    input.placeholder = placeholderComp;
    input.text = initialValue;
    if (onValueChanged != null)
    {
      input.onValueChanged.AddListener(val => onValueChanged(val ?? string.Empty));
    }
    return input;
  }
}
