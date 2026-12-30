using System;
using System.Collections.Generic;
using ValheimVehicles.Services;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.UI.State
{

public enum VehicleGuiTab
{
  LocalSettings = 0,
  Snapshots = 1,
  ModInfo = 2,
  Debugger = 3,
  Commands = 4,
  Docking = 5
}

public enum SnapshotsSubTab
{
  Local = 0,
  Public = 1,
  Migrations = 2
}

public enum ModInfoSubTab
{
  Docs = 0,
  Changelog = 1,
  Validation = 2,
  Announcements = 3,
  UpcomingChanges = 4
}

public enum SnapshotSortField
{
  Date = 0,
  Name = 1,
  Version = 2,
  Pack = 3
}

/// <summary>
/// Pure C# state machine for the unified tabbed VehicleUIPanel.
/// Tracks tab persistence, explicit target-tab overrides, transient editor resets,
/// and bottom toast status messages.
/// </summary>
public sealed class VehicleGuiState
{
  public const float EscapeCloseDelaySeconds = 5f;
  public const float StatusHoldSeconds = 4f;
  public const float ErrorStatusHoldSeconds = 7f;
  public const float StatusFadeSeconds = 1f;

  public bool IsOpen { get; private set; }
  public bool HasUserInteracted { get; private set; }
  public bool AllowEscapeToClose { get; set; }
  public bool IsClientSettingsOpen { get; private set; }
  public VehicleGuiTab ActiveTab { get; private set; } = VehicleGuiTab.LocalSettings;
  public VehicleGuiTab LastActiveTab { get; private set; } = VehicleGuiTab.LocalSettings;
  public SnapshotsSubTab ActiveSnapshotsSubTab { get; private set; } = SnapshotsSubTab.Local;
  public ModInfoSubTab ActiveModInfoSubTab { get; private set; } = ModInfoSubTab.Docs;
  public int? BoundVehicleNetId { get; private set; }
  public string? PendingConfirmationAction { get; private set; }
  public string StatusMessage { get; private set; } = string.Empty;
  public bool StatusIsError { get; private set; }
  public float StatusAlpha { get; private set; }
  public float StatusElapsedSeconds { get; private set; }
  public GuiListState WorldVehiclesListState { get; } = new(sortAscending: true);
  public GuiListState DockingListState { get; } = new(sortAscending: true);
  private readonly HashSet<VehicleZdoKey> _expandedWorldVehicleKeys = new();
  private readonly Dictionary<int, bool> _changelogMajorOverrides = new();

  public event Action? StateChanged;

  public void Open(
    VehicleGuiTab? targetTab = null,
    int? vehicleNetId = null,
    ModInfoSubTab? modInfoSubTab = null,
    bool hasTargetVehicle = true)
  {
    IsOpen = true;
    BoundVehicleNetId = vehicleNetId;
    if (modInfoSubTab.HasValue)
    {
      ActiveModInfoSubTab = modInfoSubTab.Value;
    }

    if (targetTab.HasValue)
    {
      ActiveTab = targetTab.Value;
      LastActiveTab = targetTab.Value;
    }
    else if (LastActiveTab == VehicleGuiTab.LocalSettings && !hasTargetVehicle)
    {
      ActiveTab = VehicleGuiTab.Snapshots;
    }
    else
    {
      ActiveTab = LastActiveTab;
    }

    ClearTransientState();
    StateChanged?.Invoke();
  }

  public void Close()
  {
    IsOpen = false;
    ClearTransientState();
    StateChanged?.Invoke();
  }

  public void SelectTab(VehicleGuiTab tab)
  {
    ActiveTab = tab;
    LastActiveTab = tab;
    PendingConfirmationAction = null;
    StateChanged?.Invoke();
  }

  public void SelectSnapshotsSubTab(SnapshotsSubTab subTab)
  {
    ActiveSnapshotsSubTab = subTab;
    PendingConfirmationAction = null;
    StateChanged?.Invoke();
  }

  public void SelectModInfoSubTab(ModInfoSubTab subTab)
  {
    ActiveModInfoSubTab = subTab;
    PendingConfirmationAction = null;
    StateChanged?.Invoke();
  }

  public void RequestConfirmation(string actionId)
  {
    PendingConfirmationAction = string.IsNullOrWhiteSpace(actionId) ? null : actionId;
    StateChanged?.Invoke();
  }

  public void ClearConfirmation()
  {
    PendingConfirmationAction = null;
    StateChanged?.Invoke();
  }

  public bool IsWorldVehicleExpanded(VehicleZdoKey key)
  {
    return !key.IsNone && _expandedWorldVehicleKeys.Contains(key);
  }

  public bool ToggleWorldVehicleExpanded(VehicleZdoKey key)
  {
    if (key.IsNone) return false;
    var added = _expandedWorldVehicleKeys.Add(key);
    if (!added)
    {
      _expandedWorldVehicleKeys.Remove(key);
    }

    StateChanged?.Invoke();
    return added;
  }

  /// <summary>Only the newest major is expanded until the user toggles a section.</summary>
  public bool IsChangelogMajorExpanded(int major, int latestMajor)
  {
    return _changelogMajorOverrides.TryGetValue(major, out var expanded)
      ? expanded
      : major == latestMajor;
  }

  public void ToggleChangelogMajor(int major, int latestMajor)
  {
    _changelogMajorOverrides[major] = !IsChangelogMajorExpanded(major, latestMajor);
    StateChanged?.Invoke();
  }

  public void SetAllChangelogMajors(IEnumerable<int> majors, bool expanded)
  {
    foreach (var major in majors)
    {
      _changelogMajorOverrides[major] = expanded;
    }

    StateChanged?.Invoke();
  }

  public void SetSavedStatus(string? debugDetails = null)
  {
    StatusIsError = false;
    StatusElapsedSeconds = 0f;
    StatusAlpha = 1f;
#if DEBUG
    StatusMessage = string.IsNullOrWhiteSpace(debugDetails)
      ? "Saved"
      : $"Saved ({debugDetails})";
#else
    StatusMessage = "Saved";
#endif
    StateChanged?.Invoke();
  }

  public void SetErrorStatus(string reason)
  {
    StatusIsError = true;
    StatusElapsedSeconds = 0f;
    StatusAlpha = 1f;
    var trimmed = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason.Trim();
    StatusMessage = trimmed.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
      ? trimmed
      : $"Error: {trimmed}";
    StateChanged?.Invoke();
  }

  public void ClearStatus()
  {
    if (string.IsNullOrEmpty(StatusMessage) && !StatusIsError && StatusAlpha == 0f && StatusElapsedSeconds == 0f)
    {
      return;
    }

    StatusMessage = string.Empty;
    StatusIsError = false;
    StatusElapsedSeconds = 0f;
    StatusAlpha = 0f;
    StateChanged?.Invoke();
  }

  public bool AdvanceStatusFade(float deltaTimeSeconds)
  {
    if (string.IsNullOrEmpty(StatusMessage))
    {
      StatusAlpha = 0f;
      StatusElapsedSeconds = 0f;
      return false;
    }

    if (float.IsNaN(deltaTimeSeconds) || float.IsInfinity(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
    {
      return false;
    }

    StatusElapsedSeconds += deltaTimeSeconds;
    var holdSeconds = StatusIsError ? ErrorStatusHoldSeconds : StatusHoldSeconds;
    var totalSeconds = holdSeconds + StatusFadeSeconds;

    if (StatusElapsedSeconds >= totalSeconds)
    {
      StatusMessage = string.Empty;
      StatusIsError = false;
      StatusElapsedSeconds = 0f;
      StatusAlpha = 0f;
      StateChanged?.Invoke();
      return true;
    }

    if (StatusElapsedSeconds <= holdSeconds)
    {
      return false;
    }

    var remaining = (totalSeconds - StatusElapsedSeconds) / StatusFadeSeconds;
    StatusAlpha = remaining < 0f ? 0f : (remaining > 1f ? 1f : remaining);
    return true;
  }

  public void ToggleClientSettings()
  {
    IsClientSettingsOpen = !IsClientSettingsOpen;
    StateChanged?.Invoke();
  }

  public void MarkInteracted()
  {
    HasUserInteracted = true;
  }

  public bool CanCloseOnEscape(float elapsedSecondsSinceOpen, bool isConsoleVisible)
  {
    if (!IsOpen || !AllowEscapeToClose || isConsoleVisible) return false;
    return HasUserInteracted || elapsedSecondsSinceOpen >= EscapeCloseDelaySeconds;
  }

  private void ClearTransientState()
  {
    HasUserInteracted = false;
    IsClientSettingsOpen = false;
    PendingConfirmationAction = null;
    StatusMessage = string.Empty;
    StatusIsError = false;
    StatusElapsedSeconds = 0f;
    StatusAlpha = 0f;
    WorldVehiclesListState.Reset(sortAscending: true);
    DockingListState.Reset(sortAscending: true);
    _expandedWorldVehicleKeys.Clear();
    _changelogMajorOverrides.Clear();
  }
}
}
