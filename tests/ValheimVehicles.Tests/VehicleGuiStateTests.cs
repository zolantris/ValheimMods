using System;
using System.Linq;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.UI.State;
using ValheimVehicles.ConsoleCommands;

namespace ValheimVehicles.Tests;

[TestFixture]
public class VehicleGuiStateTests
{
  [Test]
  public void VehicleCommandCatalog_ListsSortsAndRejectsUnknownGuiCommands()
  {
    var definitions = VehicleCommands.GetCommandDefinitions(includeDebugOnly: true);
    Assert.That(definitions.Count, Is.GreaterThan(10));
    Assert.That(definitions.Select(x => x.CommandName), Does.Contain("rotate"));
    Assert.That(definitions.Select(x => x.CommandName), Does.Contain("fixNearbyVehiclePositions"));
#if DEBUG
    Assert.That(definitions.Select(x => x.CommandName), Does.Contain("debug-jitter"));
    Assert.That(definitions.First(x => x.CommandName == "debug-jitter").ArgumentHint,
      Is.EqualTo("<start|stop>"));
#else
    Assert.That(definitions.Select(x => x.CommandName), Does.Not.Contain("debug-jitter"));
#endif
    Assert.That(definitions.First(x => x.CommandName == "rotate").ArgumentHint,
      Is.EqualTo("<x y z>"));

    var ascending = VehicleCommands.FilterAndSortCommandDefinitions("", true);
    var descending = VehicleCommands.FilterAndSortCommandDefinitions("", false);
    Assert.That(ascending.Count, Is.GreaterThan(0));
    Assert.That(ascending.Select(x => x.CommandName),
      Is.Ordered.Ascending);
    Assert.That(descending.Select(x => x.CommandName),
      Is.Ordered.Descending);

    var search = VehicleCommands.FilterAndSortCommandDefinitions("radius", true);
    Assert.That(search.Count, Is.EqualTo(1));
    Assert.That(search[0].CommandName, Is.EqualTo("fixNearbyVehiclePositions"));

    var unknown = VehicleCommands.TryRunFromGui(new[] { "not-a-real-command" });
    Assert.That(unknown.Success, Is.False);
    Assert.That(unknown.Message, Does.Contain("Unknown vehicle command"));

    var missing = VehicleCommands.TryRunFromGui(Array.Empty<string>());
    Assert.That(missing.Success, Is.False);
    Assert.That(missing.Message, Does.Contain("required"));
  }

  [Test]
  public void VehicleCommandDescription_FormatsCollapsedAndExpandedText()
  {
    Assert.That(
      VehicleCommands.GuiCommandDescriptionNeedsExpansion("short", 150),
      Is.False);
    Assert.That(
      VehicleCommands.GuiCommandDescriptionNeedsExpansion("line one\nline two", 150),
      Is.True);

    var longDescription = new string('x', 151);
    Assert.That(
      VehicleCommands.GuiCommandDescriptionNeedsExpansion(longDescription, 150),
      Is.True);
    Assert.That(
      VehicleCommands.FormatGuiCommandDescription(longDescription, false, 150),
      Is.EqualTo(new string('x', 150) + "..."));
    Assert.That(
      VehicleCommands.FormatGuiCommandDescription(longDescription, true, 150),
      Is.EqualTo(longDescription));
  }

  [Test]
  public void Open_WithModInfoSubTab_SelectsItAndKeepsItWhenOmitted()
  {
    var state = new VehicleGuiState();
    state.Open(VehicleGuiTab.ModInfo, modInfoSubTab: ModInfoSubTab.Announcements);

    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.ModInfo));
    Assert.That(state.ActiveModInfoSubTab, Is.EqualTo(ModInfoSubTab.Announcements));

    state.Open(VehicleGuiTab.ModInfo);
    Assert.That(state.ActiveModInfoSubTab, Is.EqualTo(ModInfoSubTab.Announcements));
  }

  [Test]
  public void ModInfoSubTabLabels_UseAnnouncementsAndValidation()
  {
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.LocalSettings, 0), Is.EqualTo("Local Settings"));
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.Docking, 0), Is.EqualTo("Docking"));
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.Snapshots, 0), Is.EqualTo("Snapshots"));
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.ModInfo, 2), Is.EqualTo("Mod Info (2)"));
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.Debugger, 0), Is.EqualTo("Debugger"));
    Assert.That(VehicleGuiLabels.GetTabLabel(VehicleGuiTab.Commands, 0), Is.EqualTo("Commands"));
    Assert.That(VehicleGuiLabels.GetTabLabel((VehicleGuiTab)999, 0), Is.EqualTo("999"));

    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.Docs, 0), Is.EqualTo("Docs"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.Changelog, 0), Is.EqualTo("Changelog"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.Announcements, 0),
      Is.EqualTo("Announcements"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.Announcements, 3),
      Is.EqualTo("Announcements (3)"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.UpcomingChanges, 0),
      Is.EqualTo("Upcoming Changes"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel(ModInfoSubTab.Validation, 0),
      Is.EqualTo("Validation"));
    Assert.That(VehicleGuiLabels.GetModInfoSubTabLabel((ModInfoSubTab)999, 0), Is.EqualTo("999"));

    Assert.That(VehicleGuiLabels.GetSnapshotsSubTabLabel(SnapshotsSubTab.Local), Is.EqualTo("Local"));
    Assert.That(VehicleGuiLabels.GetSnapshotsSubTabLabel(SnapshotsSubTab.Public), Is.EqualTo("Public"));
    Assert.That(VehicleGuiLabels.GetSnapshotsSubTabLabel(SnapshotsSubTab.Migrations), Is.EqualTo("Migrations"));

    Assert.That(VehicleGuiLabels.ModInfoSubTabOrder.Count, Is.EqualTo(5));
    Assert.That(VehicleGuiLabels.TabOrder.Count, Is.EqualTo(6));
  }

  [Test]
  public void ChangelogMajors_OnlyLatestExpandedByDefault_AndToggleOverrides()
  {
    var state = new VehicleGuiState();
    var changes = 0;
    state.StateChanged += () => changes++;

    Assert.That(state.IsChangelogMajorExpanded(6, 6), Is.True);
    Assert.That(state.IsChangelogMajorExpanded(5, 6), Is.False);

    state.ToggleChangelogMajor(5, 6);
    state.ToggleChangelogMajor(6, 6);

    Assert.That(state.IsChangelogMajorExpanded(5, 6), Is.True);
    Assert.That(state.IsChangelogMajorExpanded(6, 6), Is.False);
    Assert.That(changes, Is.EqualTo(2));
  }

  [Test]
  public void ChangelogMajors_SetAllAndResetOnReopen()
  {
    var state = new VehicleGuiState();
    state.SetAllChangelogMajors(new[] { 4, 5, 6 }, true);
    Assert.That(state.IsChangelogMajorExpanded(4, 6), Is.True);

    state.SetAllChangelogMajors(new[] { 4, 5, 6 }, false);
    Assert.That(state.IsChangelogMajorExpanded(6, 6), Is.False);

    state.Open();
    Assert.That(state.IsChangelogMajorExpanded(6, 6), Is.True);
    Assert.That(state.IsChangelogMajorExpanded(4, 6), Is.False);
  }

  [Test]
  public void Open_WithoutTargetTab_RestoresLastActiveTab()
  {
    var state = new VehicleGuiState();
    state.Open(VehicleGuiTab.Debugger, 42);
    Assert.That(state.IsOpen, Is.True);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.Debugger));
    Assert.That(state.BoundVehicleNetId, Is.EqualTo(42));

    state.Close();
    Assert.That(state.IsOpen, Is.False);
    Assert.That(state.LastActiveTab, Is.EqualTo(VehicleGuiTab.Debugger));

    state.Open();
    Assert.That(state.IsOpen, Is.True);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.Debugger));
    Assert.That(state.BoundVehicleNetId, Is.Null);
  }

  [Test]
  public void Open_WithExplicitTargetTab_OverridesLastActiveTab()
  {
    var state = new VehicleGuiState();
    state.SelectTab(VehicleGuiTab.ModInfo);
    state.Open(VehicleGuiTab.LocalSettings, 7);

    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));
    Assert.That(state.LastActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));
    Assert.That(state.BoundVehicleNetId, Is.EqualTo(7));
  }

  [Test]
  public void Open_WithoutVehicleAndNoTargetTab_FallsBackToSnapshotsWithoutOverwritingLastActiveTab()
  {
    var state = new VehicleGuiState();
    Assert.That(state.LastActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));

    // Opening away from a vehicle should land on a vehicle-independent tab instead of LocalSettings.
    state.Open(targetTab: null, hasTargetVehicle: false);
    Assert.That(state.IsOpen, Is.True);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.Snapshots));
    Assert.That(state.LastActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));

    // Later opening while targeting a vehicle still resumes LocalSettings.
    state.Close();
    state.Open(targetTab: null, hasTargetVehicle: true);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));

    // Non-LocalSettings LastActiveTab is preserved even without a target vehicle.
    state.SelectTab(VehicleGuiTab.Commands);
    state.Close();
    state.Open(targetTab: null, hasTargetVehicle: false);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.Commands));

    // Explicit targetTab still opens LocalSettings even without a vehicle (e.g. `vehicle config`).
    state.Close();
    state.Open(targetTab: VehicleGuiTab.LocalSettings, hasTargetVehicle: false);
    Assert.That(state.ActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));
    Assert.That(state.LastActiveTab, Is.EqualTo(VehicleGuiTab.LocalSettings));
  }

  [Test]
  public void OpenAndClose_ClearTransientConfirmationAndStatus()
  {
    var state = new VehicleGuiState();
    state.Open();
    state.RequestConfirmation("delete_sails");
    state.SetErrorStatus("No vehicle found");

    Assert.That(state.PendingConfirmationAction, Is.EqualTo("delete_sails"));
    Assert.That(state.StatusIsError, Is.True);
    Assert.That(state.StatusMessage, Is.EqualTo("Error: No vehicle found"));

    state.Close();
    Assert.That(state.PendingConfirmationAction, Is.Null);
    Assert.That(state.StatusMessage, Is.Empty);
    Assert.That(state.StatusIsError, Is.False);
  }

  [Test]
  public void SelectSubTabs_AndConfirmationLifecycle_WorkAsExpected()
  {
    var state = new VehicleGuiState();
    var events = 0;
    state.StateChanged += () => events++;

    state.RequestConfirmation("delete_vehicle");
    state.SelectSnapshotsSubTab(SnapshotsSubTab.Migrations);
    Assert.That(state.ActiveSnapshotsSubTab, Is.EqualTo(SnapshotsSubTab.Migrations));
    Assert.That(state.PendingConfirmationAction, Is.Null);

    state.RequestConfirmation("  ");
    Assert.That(state.PendingConfirmationAction, Is.Null);

    state.RequestConfirmation("rebuild");
    state.SelectModInfoSubTab(ModInfoSubTab.Validation);
    Assert.That(state.ActiveModInfoSubTab, Is.EqualTo(ModInfoSubTab.Validation));
    Assert.That(state.PendingConfirmationAction, Is.Null);

    state.RequestConfirmation("x");
    state.ClearConfirmation();
    Assert.That(state.PendingConfirmationAction, Is.Null);
    Assert.That(events, Is.GreaterThanOrEqualTo(6));
  }

  [Test]
  public void StatusHelpers_FormatSavedAndErrorMessages()
  {
    var state = new VehicleGuiState();

    state.SetSavedStatus();
    Assert.That(state.StatusIsError, Is.False);
    Assert.That(state.StatusMessage, Is.EqualTo("Saved"));

    state.SetSavedStatus("tab=LocalSettings");
    Assert.That(state.StatusIsError, Is.False);
#if DEBUG
    Assert.That(state.StatusMessage, Is.EqualTo("Saved (tab=LocalSettings)"));
#else
    Assert.That(state.StatusMessage, Is.EqualTo("Saved"));
#endif

    state.SetErrorStatus("Error: Already prefixed");
    Assert.That(state.StatusIsError, Is.True);
    Assert.That(state.StatusMessage, Is.EqualTo("Error: Already prefixed"));

    state.SetErrorStatus("   ");
    Assert.That(state.StatusIsError, Is.True);
    Assert.That(state.StatusMessage, Is.EqualTo("Error: Unknown error"));
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
  }

  [Test]
  public void StatusFade_HoldsThenFadesAndClearsSavedStatus()
  {
    var state = new VehicleGuiState();
    var events = 0;
    state.StateChanged += () => events++;

    Assert.That(state.StatusAlpha, Is.EqualTo(0f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(state.AdvanceStatusFade(1f), Is.False);

    state.SetSavedStatus("opened https://example.com");
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    var eventsAfterSet = events;

    // Non-finite and non-positive deltas are ignored without mutating elapsed/alpha.
    Assert.That(state.AdvanceStatusFade(float.NaN), Is.False);
    Assert.That(state.AdvanceStatusFade(float.PositiveInfinity), Is.False);
    Assert.That(state.AdvanceStatusFade(float.NegativeInfinity), Is.False);
    Assert.That(state.AdvanceStatusFade(0f), Is.False);
    Assert.That(state.AdvanceStatusFade(-1f), Is.False);
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));

    // Holding phase keeps full alpha and returns false to avoid redundant UI writes.
    Assert.That(state.AdvanceStatusFade(VehicleGuiState.StatusHoldSeconds), Is.False);
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));
    Assert.That(state.StatusMessage, Is.Not.Empty);

    // Mid-fade window lowers alpha linearly while keeping message text visible.
    Assert.That(state.AdvanceStatusFade(VehicleGuiState.StatusFadeSeconds * 0.5f), Is.True);
    Assert.That(state.StatusAlpha, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(state.StatusMessage, Is.Not.Empty);

    // Setting a new status mid-fade resets elapsed time and restores full alpha.
    state.SetSavedStatus("refreshed");
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));

    // Reaching hold + fade clears message and raises StateChanged once.
    Assert.That(state.AdvanceStatusFade(VehicleGuiState.StatusHoldSeconds + VehicleGuiState.StatusFadeSeconds), Is.True);
    Assert.That(state.StatusMessage, Is.Empty);
    Assert.That(state.StatusIsError, Is.False);
    Assert.That(state.StatusAlpha, Is.EqualTo(0f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(events, Is.GreaterThan(eventsAfterSet));

    // Subsequent ticks are no-ops.
    Assert.That(state.AdvanceStatusFade(1f), Is.False);
  }

  [Test]
  public void StatusFade_ErrorStatusUsesLongerHoldAndClearStatusResets()
  {
    var state = new VehicleGuiState();
    var events = 0;
    state.StateChanged += () => events++;

    // ClearStatus on already empty state is a no-op.
    state.ClearStatus();
    Assert.That(events, Is.EqualTo(0));

    state.SetErrorStatus("boom");
    Assert.That(events, Is.EqualTo(1));
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));

    // Still solid past the normal saved-status total duration (5s).
    Assert.That(state.AdvanceStatusFade(5f), Is.False);
    Assert.That(state.StatusAlpha, Is.EqualTo(1f));
    Assert.That(state.StatusMessage, Is.EqualTo("Error: boom"));

    // Fade window starts after ErrorStatusHoldSeconds (7s).
    Assert.That(state.AdvanceStatusFade(2.5f), Is.True);
    Assert.That(state.StatusAlpha, Is.EqualTo(0.5f).Within(1e-4f));

    // Clearing at >= 8s clears message and error flag.
    Assert.That(state.AdvanceStatusFade(0.6f), Is.True);
    Assert.That(state.StatusMessage, Is.Empty);
    Assert.That(state.StatusIsError, Is.False);
    Assert.That(state.StatusAlpha, Is.EqualTo(0f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));

    // Manual ClearStatus clears an active status and emits StateChanged.
    state.SetSavedStatus();
    var eventsBeforeClear = events;
    state.ClearStatus();
    Assert.That(state.StatusMessage, Is.Empty);
    Assert.That(state.StatusAlpha, Is.EqualTo(0f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(events, Is.EqualTo(eventsBeforeClear + 1));

    // Open and Close reset alpha and elapsed time.
    state.Open();
    state.SetSavedStatus();
    state.AdvanceStatusFade(VehicleGuiState.StatusHoldSeconds + 0.25f);
    Assert.That(state.StatusAlpha, Is.LessThan(1f));
    state.Close();
    Assert.That(state.StatusAlpha, Is.EqualTo(0f));
    Assert.That(state.StatusElapsedSeconds, Is.EqualTo(0f));
    Assert.That(state.StatusMessage, Is.Empty);
  }

  [Test]
  public void VehicleAdminGate_EvaluatesAdminAndNonAdmin()
  {
    var adminProvider = Substitute.For<IAdminPermissionProvider>();
    adminProvider.IsLocalPlayerAdmin().Returns(true);
    var adminBadge = VehicleAdminGate.Evaluate(adminProvider);
    Assert.That(adminBadge.IsAdmin, Is.True);
    Assert.That(adminBadge.IsInteractable, Is.True);
    Assert.That(adminBadge.BadgeText, Is.EqualTo("[Admin]"));

    var nonAdminProvider = Substitute.For<IAdminPermissionProvider>();
    nonAdminProvider.IsLocalPlayerAdmin().Returns(false);
    var nonAdminBadge = VehicleAdminGate.Evaluate(nonAdminProvider);
    Assert.That(nonAdminBadge.IsAdmin, Is.False);
    Assert.That(nonAdminBadge.IsInteractable, Is.False);
    Assert.That(nonAdminBadge.BadgeText, Is.EqualTo("[Admin Only]"));

    var nullBadge = VehicleAdminGate.Evaluate(null);
    Assert.That(nullBadge.IsAdmin, Is.False);
    Assert.That(nullBadge.IsInteractable, Is.False);
    Assert.That(nullBadge.BadgeText, Is.EqualTo("[Admin Only]"));
    Assert.That(SynchronizationManagerAdminProvider.Instance, Is.Not.Null);
  }

  [Test]
  public void LocalAdminPermission_FakeOverride_OverridesGuiAndResetsWithoutChangingRealStatus()
  {
    try
    {
      Assert.That(LocalAdminPermission.IsAdmin(true), Is.True);

      LocalAdminPermission.SetFakeAdmin(false);
      Assert.That(LocalAdminPermission.IsAdmin(true), Is.False);
      Assert.That(LocalAdminPermission.FakeAdminOverride, Is.False);

      LocalAdminPermission.SetFakeAdmin(true);
      Assert.That(LocalAdminPermission.IsAdmin(false), Is.True);

      LocalAdminPermission.SetFakeAdmin(null);
      Assert.That(LocalAdminPermission.IsAdmin(false), Is.False);
      Assert.That(LocalAdminPermission.FakeAdminOverride, Is.Null);
    }
    finally
    {
      LocalAdminPermission.SetFakeAdmin(null);
    }
  }

  [Test]
  public void VehicleAdminGate_CanRunPrivilegedCommand_HandlesDedicatedServerAdminsAndConfig()
  {
    // Config allows non-admins -> always allowed regardless of network/admin state.
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: true,
        hasLocalPlayer: false,
        hasZNet: false,
        isServerOrHost: false,
        isSyncedAdmin: false),
      Is.True);

    // Missing local player or ZNet -> denied when admin-only.
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: false,
        hasLocalPlayer: false,
        hasZNet: true,
        isServerOrHost: true,
        isSyncedAdmin: true),
      Is.False);
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: false,
        hasLocalPlayer: true,
        hasZNet: false,
        isServerOrHost: true,
        isSyncedAdmin: true),
      Is.False);

    // Host / singleplayer -> allowed.
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: false,
        hasLocalPlayer: true,
        hasZNet: true,
        isServerOrHost: true,
        isSyncedAdmin: false),
      Is.True);

    // Dedicated server admin client (IsServer == false, Jotunn PlayerIsAdmin == true) -> allowed.
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: false,
        hasLocalPlayer: true,
        hasZNet: true,
        isServerOrHost: false,
        isSyncedAdmin: true),
      Is.True);

    // Dedicated server non-admin client -> denied.
    Assert.That(
      VehicleAdminGate.CanRunPrivilegedCommand(
        allowForNonAdmins: false,
        hasLocalPlayer: true,
        hasZNet: true,
        isServerOrHost: false,
        isSyncedAdmin: false),
      Is.False);
  }

  [Test]
  public void CanCloseOnEscape_GuardsConsoleAndRequiresInteractionOrDelay()
  {
    var state = new VehicleGuiState();
    Assert.That(state.AllowEscapeToClose, Is.False);
    Assert.That(state.IsClientSettingsOpen, Is.False);

    state.ToggleClientSettings();
    Assert.That(state.IsClientSettingsOpen, Is.True);

    Assert.That(state.CanCloseOnEscape(10f, false), Is.False);

    state.Open(VehicleGuiTab.Debugger);
    Assert.That(state.IsClientSettingsOpen, Is.False);
    // Disabled by default even after 10s
    Assert.That(state.CanCloseOnEscape(10f, false), Is.False);

    state.AllowEscapeToClose = true;
    Assert.That(state.CanCloseOnEscape(0f, true), Is.False);
    Assert.That(state.CanCloseOnEscape(10f, true), Is.False);
    Assert.That(state.CanCloseOnEscape(1f, false), Is.False);
    Assert.That(state.CanCloseOnEscape(VehicleGuiState.EscapeCloseDelaySeconds, false), Is.True);

    state.MarkInteracted();
    Assert.That(state.HasUserInteracted, Is.True);
    Assert.That(state.CanCloseOnEscape(0.1f, false), Is.True);
    Assert.That(state.CanCloseOnEscape(0.1f, true), Is.False);

    state.Close();
    Assert.That(state.HasUserInteracted, Is.False);
  }

  [Test]
  public void PanelResizeMath_ClampsAndHandlesNonFiniteInputs()
  {
    var min = new UnityEngine.Vector2(600f, 400f);
    var max = new UnityEngine.Vector2(1600f, 950f);

    // Dragging right (+100) and down (-80) grows width and height
    var grown = PanelResizeMath.ComputeClampedSize(new UnityEngine.Vector2(900f, 600f), new UnityEngine.Vector2(100f, -80f), min, max);
    Assert.That(grown.x, Is.EqualTo(1000f));
    Assert.That(grown.y, Is.EqualTo(680f));

    // Clamps to min and max
    var clampedMin = PanelResizeMath.ComputeClampedSize(new UnityEngine.Vector2(900f, 600f), new UnityEngine.Vector2(-500f, 500f), min, max);
    Assert.That(clampedMin, Is.EqualTo(min));

    var clampedMax = PanelResizeMath.ComputeClampedSize(new UnityEngine.Vector2(900f, 600f), new UnityEngine.Vector2(1500f, -1500f), min, max);
    Assert.That(clampedMax, Is.EqualTo(max));

    // Non-finite inputs fall back safely
    var safe = PanelResizeMath.ComputeClampedSize(
      new UnityEngine.Vector2(float.NaN, float.PositiveInfinity),
      new UnityEngine.Vector2(float.NaN, float.NegativeInfinity),
      new UnityEngine.Vector2(float.NaN, float.NaN),
      new UnityEngine.Vector2(float.NaN, float.NaN));
    Assert.That(safe.x, Is.EqualTo(400f));
    Assert.That(safe.y, Is.EqualTo(300f));

    // ClampAnchoredPositionToParent refuses dragging any edge off-screen
    var parent = new UnityEngine.Vector2(1920f, 1080f);
    var panel = new UnityEngine.Vector2(1000f, 600f);
    // maxOffsetX = (1920-1000)/2 - 8 = 452, maxOffsetY = (1080-600)/2 - 8 = 232
    var clampedPos = PanelResizeMath.ClampAnchoredPositionToParent(new UnityEngine.Vector2(9999f, -9999f), panel, parent);
    Assert.That(clampedPos.x, Is.EqualTo(452f));
    Assert.That(clampedPos.y, Is.EqualTo(-232f));

    var safePos = PanelResizeMath.ClampAnchoredPositionToParent(
      new UnityEngine.Vector2(float.NaN, float.PositiveInfinity),
      new UnityEngine.Vector2(-1f, float.NaN),
      new UnityEngine.Vector2(0f, float.NaN),
      -5f);
    Assert.That(safePos, Is.EqualTo(UnityEngine.Vector2.zero));
  }

  [Test]
  public void VehicleTargetResolver_ResolvesLookedAtOrOnboard_AndErrorsOnMultiple()
  {
    var none = VehicleTargetResolver.Resolve<string>(null, null);
    Assert.That(none.Success, Is.False);
    Assert.That(none.IsAmbiguous, Is.False);
    Assert.That(none.ErrorMessage, Does.StartWith("Error:"));

    var lookedAtOnly = VehicleTargetResolver.Resolve(new[] { "ShipA", null!, "ShipA" }, null);
    Assert.That(lookedAtOnly.Success, Is.True);
    Assert.That(lookedAtOnly.Target, Is.EqualTo("ShipA"));

    var onboardOnly = VehicleTargetResolver.Resolve<string>(null, "ShipB");
    Assert.That(onboardOnly.Success, Is.True);
    Assert.That(onboardOnly.Target, Is.EqualTo("ShipB"));

    var sameBoth = VehicleTargetResolver.Resolve(new[] { "ShipA" }, "ShipA");
    Assert.That(sameBoth.Success, Is.True);
    Assert.That(sameBoth.Target, Is.EqualTo("ShipA"));

    var ambiguous = VehicleTargetResolver.Resolve(new[] { "ShipA" }, "ShipB");
    Assert.That(ambiguous.Success, Is.False);
    Assert.That(ambiguous.IsAmbiguous, Is.True);
    Assert.That(ambiguous.ErrorMessage, Does.Contain("Multiple vehicles detected"));
  }

  [Test]
  public void WorldVehiclesListState_AndExpandedKeys_ResetOnOpenAndClose()
  {
    var state = new VehicleGuiState();
    var key = new global::ValheimVehicles.Services.VehicleZdoKey(12L, 34U);

    Assert.That(state.WorldVehiclesListState.SortAscending, Is.True);
    Assert.That(state.IsWorldVehicleExpanded(global::ValheimVehicles.Services.VehicleZdoKey.None), Is.False);
    Assert.That(state.ToggleWorldVehicleExpanded(global::ValheimVehicles.Services.VehicleZdoKey.None), Is.False);

    Assert.That(state.ToggleWorldVehicleExpanded(key), Is.True);
    Assert.That(state.IsWorldVehicleExpanded(key), Is.True);
    Assert.That(state.ToggleWorldVehicleExpanded(key), Is.False);
    Assert.That(state.IsWorldVehicleExpanded(key), Is.False);

    Assert.That(state.ToggleWorldVehicleExpanded(key), Is.True);
    state.WorldVehiclesListState.SetSearchQuery("galleon");
    state.WorldVehiclesListState.ToggleSortDirection();
    Assert.That(state.WorldVehiclesListState.SortAscending, Is.False);

    state.Open(VehicleGuiTab.Debugger);
    Assert.That(state.WorldVehiclesListState.SearchQuery, Is.Empty);
    Assert.That(state.WorldVehiclesListState.SortAscending, Is.True);
    Assert.That(state.IsWorldVehicleExpanded(key), Is.False);

    Assert.That(state.ToggleWorldVehicleExpanded(key), Is.True);
    state.WorldVehiclesListState.SetSearchQuery("raft");
    state.Close();
    Assert.That(state.WorldVehiclesListState.SearchQuery, Is.Empty);
    Assert.That(state.WorldVehiclesListState.SortAscending, Is.True);
    Assert.That(state.IsWorldVehicleExpanded(key), Is.False);
  }
}
