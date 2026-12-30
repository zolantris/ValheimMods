using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
public class StationDockQueryCoreTests
{
  [Test]
  public void EvaluateHudAvailability_SelectsNearestAvailableAndHandlesMissingClampAndBlockedStates()
  {
    var candidates = new List<StationDockCandidate>
    {
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_far", DisplayName = "Far Harbor", DistanceMeters = 18f, IsInRange = true },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_near", DisplayName = "Near Pier", DistanceMeters = 8f, IsInRange = true }
    };

    var available = StationDockQueryCore.EvaluateHudAvailability(
      isDockingEnabled: true,
      isOnValidVehicle: true,
      isRailVehicle: false,
      currentPhase: StationDockPhase.Undocked,
      dockedTargetName: null,
      hasParentDockedChildren: false,
      dockedChildCount: 0,
      requireDockClampOnVehicle: true,
      vehicleHasDockClamp: true,
      candidates: candidates);

    Assert.That(available.Availability, Is.EqualTo(StationDockAvailability.Available));
    Assert.That(available.TargetName, Is.EqualTo("Near Pier"));
    Assert.That(available.CanTriggerHotkey, Is.True);
    Assert.That(available.IsUndockAction, Is.False);

    // Missing clamp when required
    var missingClamp = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0,
      requireDockClampOnVehicle: true, vehicleHasDockClamp: false, candidates: candidates);

    Assert.That(missingClamp.Availability, Is.EqualTo(StationDockAvailability.MissingClamp));
    Assert.That(missingClamp.CanTriggerHotkey, Is.False);

    // Occupied & Fabricating stations
    var blockedCandidates = new List<StationDockCandidate>
    {
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_occ", DisplayName = "Busy Dock", DistanceMeters = 10f, IsInRange = true, IsOccupied = true },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_fab", DisplayName = "Fab Dock", DistanceMeters = 6f, IsInRange = true, IsFabricating = true }
    };

    var fabricating = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0, true, true, blockedCandidates);
    Assert.That(fabricating.Availability, Is.EqualTo(StationDockAvailability.Fabricating));
    Assert.That(fabricating.CanTriggerHotkey, Is.False);

    blockedCandidates.RemoveAt(1);
    var occupied = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0, true, true, blockedCandidates);
    Assert.That(occupied.Availability, Is.EqualTo(StationDockAvailability.Occupied));
    Assert.That(occupied.CanTriggerHotkey, Is.False);
  }

  [Test]
  public void EvaluateHudAvailability_HandlesActivePhasesAndRailParentOnlyRule()
  {
    var rotating = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Rotating, "North Dock", false, 0, true, true, null);
    Assert.That(rotating.Availability, Is.EqualTo(StationDockAvailability.Rotating));
    Assert.That(rotating.IsUndockAction, Is.True);

    var translating = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Translating, "North Dock", false, 0, true, true, null);
    Assert.That(translating.Availability, Is.EqualTo(StationDockAvailability.Translating));

    var docked = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Docked, "North Dock", false, 0, true, true, null);
    Assert.That(docked.Availability, Is.EqualTo(StationDockAvailability.Docked));
    Assert.That(docked.CanTriggerHotkey, Is.True);

    // Rail vehicle without towed children is incompatible as a child
    var railIdle = StationDockQueryCore.EvaluateHudAvailability(
      true, true, isRailVehicle: true, StationDockPhase.Undocked, null, false, 0, true, true, null);
    Assert.That(railIdle.Availability, Is.EqualTo(StationDockAvailability.Incompatible));
    Assert.That(railIdle.CanTriggerHotkey, Is.False);

    // Rail vehicle towing 2 children can release them via hotkey
    var railTowing = StationDockQueryCore.EvaluateHudAvailability(
      true, true, isRailVehicle: true, StationDockPhase.Undocked, null, true, 2, true, true, null);
    Assert.That(railTowing.Availability, Is.EqualTo(StationDockAvailability.Docked));
    Assert.That(railTowing.CanTriggerHotkey, Is.True);
    Assert.That(railTowing.IsUndockAction, Is.True);
    Assert.That(railTowing.TargetName, Does.Contain("2 towed"));
  }

  [Test]
  public void FormatHudPromptText_CoversEveryAvailabilityState()
  {
    Assert.That(StationDockQueryCore.FormatHudPromptText(null, "Space"), Is.Empty);

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Available,
        TargetName = "Port Valheim",
        DistanceMeters = 12.4f
      }, "Y"),
      Is.EqualTo("[Y] Dock at Port Valheim (12m)"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Rotating,
        TargetName = "Port Valheim"
      }, "Space"),
      Does.Contain("Aligning to Port Valheim"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Translating,
        TargetName = "Port Valheim"
      }, "Space"),
      Does.Contain("Docking at Port Valheim"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Docked,
        TargetName = "Port Valheim"
      }, "Space"),
      Is.EqualTo("Docked at Port Valheim — [Space] Undock"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.MissingClamp,
        TargetName = "Port Valheim",
        DistanceMeters = 9f
      }, "Space"),
      Does.Contain("Place a Dock Clamp"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Occupied,
        TargetName = "Port Valheim"
      }, "Space"),
      Is.EqualTo("Port Valheim — Dock Occupied"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Fabricating,
        TargetName = "Port Valheim"
      }, "Space"),
      Does.Contain("Fabrication"));

    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.OutOfRange
      }, "Space"),
      Is.Empty);

    // Invalid format string falls back safely without throwing FormatException
    Assert.That(
      StationDockQueryCore.FormatHudPromptText(new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.Occupied,
        TargetName = "Port Valheim"
      }, "Space", occupiedFormat: "{invalid"),
      Is.EqualTo("{invalid"));

    // Disabled docking, empty candidates, vehicle missing clamp, and tie-breaking (Station > Vehicle, then TargetId)
    var disabled = StationDockQueryCore.EvaluateHudAvailability(
      false, true, false, StationDockPhase.Undocked, null, false, 0, true, true, null);
    Assert.That(disabled.Availability, Is.EqualTo(StationDockAvailability.OutOfRange));

    var empty = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0, true, true, new List<StationDockCandidate>());
    Assert.That(empty.Availability, Is.EqualTo(StationDockAvailability.OutOfRange));

    var targetVehicleNoClamp = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0, true, true,
      new List<StationDockCandidate>
      {
        new() { TargetKind = StationDockTargetKind.Vehicle, TargetId = "v1", DisplayName = "Bare Boat", DistanceMeters = 5f, IsInRange = true, HasDockClamp = false }
      });
    Assert.That(targetVehicleNoClamp.Availability, Is.EqualTo(StationDockAvailability.MissingClamp));
    Assert.That(targetVehicleNoClamp.CanTriggerHotkey, Is.False);

    var tiedCandidates = new List<StationDockCandidate>
    {
      new() { TargetKind = StationDockTargetKind.Vehicle, TargetId = "v1", DisplayName = "Boat", DistanceMeters = 10f, IsInRange = true, HasDockClamp = true },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_b", DisplayName = "Pier B", DistanceMeters = 10f, IsInRange = true, HasDockClamp = true },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_a", DisplayName = "Pier A", DistanceMeters = 10f, IsInRange = true, HasDockClamp = true }
    };
    var tieWinner = StationDockQueryCore.EvaluateHudAvailability(
      true, true, false, StationDockPhase.Undocked, null, false, 0, true, true, tiedCandidates);
    Assert.That(tieWinner.NearestCandidate?.TargetId, Is.EqualTo("st_a"));
  }

  [Test]
  public void StationVehicleHelpers_FormatBadge_Eligibility_AndCurrentScopeVisibility()
  {
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(true, StationDockPhase.Docked, false, true, true, false, false, true),
      Is.EqualTo("Docked Here"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Rotating, false, true, true, false, false, true),
      Is.EqualTo("Aligning"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Translating, false, true, true, false, false, true),
      Is.EqualTo("Docking"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, true, true, true, false, false, true),
      Is.EqualTo("Docked Elsewhere"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, false, false, false, true),
      Is.EqualTo("Needs Dock Clamp"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, true, true, false, true),
      Is.EqualTo("Fabricating"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, true, false, true, true),
      Is.EqualTo("Occupied"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, true, false, false, true),
      Is.EqualTo("In Range"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, true, false, false, false),
      Is.EqualTo("Out of Range"));
    Assert.That(
      StationDockQueryCore.FormatStationVehicleStatusBadge(false, StationDockPhase.Undocked, false, true, true, false, false, false, true, 34f, 30f),
      Is.EqualTo("Out of Range (34m / 30m — 4m closer)"));

    Assert.That(StationDockQueryCore.CanStationDockCandidate(null, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Station, IsInRange = true, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsRailVehicle = true, IsInRange = true, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsDockedHere = true, IsInRange = true, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = false, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = true, IsOccupied = true, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = true, IsFabricating = true, HasDockClamp = true }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = true, HasDockClamp = false }, true), Is.False);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = true, HasDockClamp = false }, false), Is.True);
    Assert.That(StationDockQueryCore.CanStationDockCandidate(new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, IsInRange = true, HasDockClamp = true }, true), Is.True);

    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(null, false), Is.False);
    var farVehicle = new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, DistanceMeters = 150f, IsInRange = false, IsDockedHere = false };
    var nearbyOutOfRange = new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, DistanceMeters = 35f, IsInRange = false, IsDockedHere = false };
    var nearVehicle = new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, DistanceMeters = 18f, IsInRange = true, IsDockedHere = false };
    var dockedVehicle = new StationDockCandidate { TargetKind = StationDockTargetKind.Vehicle, DistanceMeters = 2f, IsInRange = false, IsDockedHere = true };
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(farVehicle, true), Is.False);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(farVehicle, false), Is.True);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(nearbyOutOfRange, true), Is.True);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(nearVehicle, true), Is.True);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(dockedVehicle, true), Is.True);

    // PvP dock channel privacy: different-channel vehicles are hidden for non-admins in both Current & All,
    // hidden for admins in Current, and visible for admins in All mode with explicit admin-only badge.
    var otherChannelVehicle = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      DistanceMeters = 10f,
      IsInRange = true,
      IsDockedHere = false,
      IsChannelCompatible = false,
      DockChannels = "pvp_red"
    };
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(otherChannelVehicle, currentScopeOnly: true, isAdmin: false), Is.False);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(otherChannelVehicle, currentScopeOnly: false, isAdmin: false), Is.False);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(otherChannelVehicle, currentScopeOnly: true, isAdmin: true), Is.False);
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(otherChannelVehicle, currentScopeOnly: false, isAdmin: true), Is.True);
    Assert.That(StationDockQueryCore.FormatAdminChannelMismatchBadge("pvp_red"), Is.EqualTo("[Admin Only] Different Dock Channel (pvp_red)"));
    Assert.That(StationDockQueryCore.FormatAdminChannelMismatchBadge(""), Is.EqualTo("[Admin Only] Different Dock Channel"));
  }
}
