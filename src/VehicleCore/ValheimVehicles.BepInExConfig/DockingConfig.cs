using System;
using BepInEx.Configuration;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts.Docking;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

/// <summary>
/// Configuration entries for the unified Vehicle Docking system (Vehicle Stations,
/// Rail towing, and Vehicle-to-Vehicle tethering).
/// </summary>
public class DockingConfig : BepInExBaseConfig<DockingConfig>
{
  private const string SectionKey = "Docking";
  private const string ClientSectionKey = "Docking: Client";

  public static ConfigEntry<bool> EnableStationDocking = null!;
  public static ConfigEntry<bool> DisableDamageWhileStationDocked = null!;
  public static ConfigEntry<bool> RequireDockClampOnVehicle = null!;
  public static ConfigEntry<int> StationDockWorldYawSnapDegrees = null!;
  public static ConfigEntry<float> StationDockRangeMeters = null!;
  public static ConfigEntry<float> StationClampLinkRadiusMeters = null!;
  public static ConfigEntry<float> DockClampClearanceMeters = null!;
  public static ConfigEntry<float> StationDockYawTurnSpeedDegPerSec = null!;
  public static ConfigEntry<float> StationDockApproachSpeed = null!;
  public static ConfigEntry<float> StationDockSnapDistanceMeters = null!;
  public static ConfigEntry<float> StationDockApproachTimeoutSeconds = null!;
  public static ConfigEntry<float> MaxWaterDockVerticalDelta = null!;
  public static ConfigEntry<bool> AllowDockHotkeyWhileOnboardNotPiloting = null!;
  public static ConfigEntry<bool> ShowStationDockHudPrompt = null!;

  // Safe accessors with deterministic fallbacks for headless tests before OnBindConfig runs.
  public static bool IsStationDockingEnabled =>
    EnableStationDocking != null ? EnableStationDocking.Value : true;

  public static bool IsDisableDamageWhileStationDocked =>
    DisableDamageWhileStationDocked != null ? DisableDamageWhileStationDocked.Value : true;

  public static bool IsDockClampRequiredOnVehicle =>
    RequireDockClampOnVehicle != null ? RequireDockClampOnVehicle.Value : true;

  public static int WorldYawSnapDegrees =>
    StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(
      StationDockWorldYawSnapDegrees != null
        ? StationDockWorldYawSnapDegrees.Value
        : StationDockConstants.DefaultWorldYawSnapDegrees);

  public static float DockRangeMeters =>
    StationDockRangeMeters != null
      ? StationDockRangeMeters.Value
      : StationDockConstants.DefaultDockRangeMeters;

  public static float ClampLinkRadiusMeters =>
    StationClampLinkRadiusMeters != null
      ? StationClampLinkRadiusMeters.Value
      : StationDockConstants.DefaultStationClampLinkRadiusMeters;

  public static float ClampClearanceMeters =>
    DockClampClearanceMeters != null
      ? DockClampClearanceMeters.Value
      : StationDockConstants.DefaultClampClearanceMeters;

  public static float YawTurnSpeedDegPerSec =>
    StationDockYawTurnSpeedDegPerSec != null
      ? StationDockYawTurnSpeedDegPerSec.Value
      : StationDockConstants.DefaultYawTurnSpeedDegPerSec;

  public static float ApproachSpeedMetersPerSec =>
    StationDockApproachSpeed != null
      ? StationDockApproachSpeed.Value
      : StationDockConstants.DefaultApproachSpeedMetersPerSec;

  public static float SnapDistanceMeters =>
    StationDockSnapDistanceMeters != null
      ? StationDockSnapDistanceMeters.Value
      : StationDockConstants.DefaultSnapDistanceMeters;

  public static float ApproachTimeoutSeconds =>
    StationDockApproachTimeoutSeconds != null
      ? StationDockApproachTimeoutSeconds.Value
      : StationDockConstants.DefaultApproachTimeoutSeconds;

  public static float MaxWaterVerticalDelta =>
    MaxWaterDockVerticalDelta != null
      ? MaxWaterDockVerticalDelta.Value
      : StationDockConstants.DefaultMaxWaterDockVerticalDelta;

  public static bool IsDockHotkeyAllowedWhileOnboard =>
    AllowDockHotkeyWhileOnboardNotPiloting != null && AllowDockHotkeyWhileOnboardNotPiloting.Value;

  public static bool IsStationDockHudPromptVisible =>
    ShowStationDockHudPrompt != null ? ShowStationDockHudPrompt.Value : true;

  public static void SetWorldYawSnapDegrees(int snapDegrees)
  {
    var normalized = StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(snapDegrees);
    if (StationDockWorldYawSnapDegrees != null)
    {
      StationDockWorldYawSnapDegrees.Value = normalized;
    }
  }

  public override void OnBindConfig(ConfigFile config)
  {
    EnableStationDocking = config.BindUnique(
      SectionKey,
      "EnableStationDocking",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Master toggle for docking vehicles at Vehicle Stations and vehicle-to-vehicle tethering.",
        true,
        true));

    DisableDamageWhileStationDocked = config.BindUnique(
      SectionKey,
      "DisableDamageWhileStationDocked",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Server-synced safety flag guaranteeing docking and docked vehicles deal zero collision or ram damage to nearby bases, stations, players, and creatures.",
        true,
        true));

    RequireDockClampOnVehicle = config.BindUnique(
      SectionKey,
      "RequireDockClampOnVehicle",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Require at least one Vehicle Dock Clamp (ValheimVehicles_DockAttachpoint) on a vehicle to dock. When false, falls back to the vehicle center when no clamp is placed.",
        true,
        true));

    StationDockRangeMeters = config.BindUnique(
      SectionKey,
      "StationDockRangeMeters",
      StationDockConstants.DefaultDockRangeMeters,
      ConfigHelpers.CreateConfigDescription(
        "Default maximum distance in meters from a Vehicle Station (unless overridden per-station) or parent vehicle dock point to allow initiating docking.",
        true,
        true,
        new AcceptableValueRange<float>(
          StationDockConstants.MinDockRangeMeters,
          StationDockConstants.MaxDockRangeMeters)));

    StationClampLinkRadiusMeters = config.BindUnique(
      SectionKey,
      "StationClampLinkRadiusMeters",
      StationDockConstants.DefaultStationClampLinkRadiusMeters,
      ConfigHelpers.CreateConfigDescription(
        "Radius in meters around a Vehicle Station to automatically link a placed station-side Dock Clamp as the alignment target.",
        true,
        true,
        new AcceptableValueRange<float>(2f, 40f)));

    DockClampClearanceMeters = config.BindUnique(
      SectionKey,
      "DockClampClearanceMeters",
      StationDockConstants.DefaultClampClearanceMeters,
      ConfigHelpers.CreateConfigDescription(
        "Forward clearance distance in meters between opposing dock clamp attachpoints.",
        true,
        true,
        new AcceptableValueRange<float>(0f, 5f)));

    StationDockYawTurnSpeedDegPerSec = config.BindUnique(
      SectionKey,
      "StationDockYawTurnSpeedDegPerSec",
      StationDockConstants.DefaultYawTurnSpeedDegPerSec,
      ConfigHelpers.CreateConfigDescription(
        "Slow Phase-1 in-place rotation speed in degrees/sec before linear approach begins.",
        true,
        true,
        new AcceptableValueRange<float>(5f, 90f)));

    StationDockApproachSpeed = config.BindUnique(
      SectionKey,
      "StationDockApproachSpeed",
      StationDockConstants.DefaultApproachSpeedMetersPerSec,
      ConfigHelpers.CreateConfigDescription(
        "Phase-2 linear translation speed in meters/sec into the dock after rotation completes.",
        true,
        true,
        new AcceptableValueRange<float>(0.5f, 15f)));

    StationDockSnapDistanceMeters = config.BindUnique(
      SectionKey,
      "StationDockSnapDistanceMeters",
      StationDockConstants.DefaultSnapDistanceMeters,
      ConfigHelpers.CreateConfigDescription(
        "Distance threshold in meters to snap cleanly into the Docked state.",
        true,
        true,
        new AcceptableValueRange<float>(0.05f, 2f)));

    StationDockApproachTimeoutSeconds = config.BindUnique(
      SectionKey,
      "StationDockApproachTimeoutSeconds",
      StationDockConstants.DefaultApproachTimeoutSeconds,
      ConfigHelpers.CreateConfigDescription(
        "Maximum combined rotate + translate docking duration in seconds before snapping or safely aborting.",
        true,
        true,
        new AcceptableValueRange<float>(3f, 60f)));

    MaxWaterDockVerticalDelta = config.BindUnique(
      SectionKey,
      "MaxWaterDockVerticalDelta",
      StationDockConstants.DefaultMaxWaterDockVerticalDelta,
      ConfigHelpers.CreateConfigDescription(
        "Maximum vertical adjustment in meters allowed when docking water vehicles so rafts stay naturally floated.",
        true,
        true,
        new AcceptableValueRange<float>(0.5f, 15f)));

    // Client-local preferences (not server-forced).
    StationDockWorldYawSnapDegrees = config.BindUnique(
      ClientSectionKey,
      "StationDockWorldYawSnapDegrees",
      StationDockConstants.DefaultWorldYawSnapDegrees,
      ConfigHelpers.CreateConfigDescription(
        "Player-customizable world-coordinate yaw snap mode for station-docked vehicles: Auto nearest 90° (-90), Auto nearest 45° (-45), or an explicit world yaw angle (0, 45, 90, 135, 180, 225, 270, 315 degrees).",
        false,
        false,
        new AcceptableValueList<int>(StationDockConstants.WorldYawSnapOptions)));

    AllowDockHotkeyWhileOnboardNotPiloting = config.BindUnique(
      ClientSectionKey,
      "AllowDockHotkeyWhileOnboardNotPiloting",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Allow triggering the dock/undock hotkey while standing on deck without piloting. Defaults to false so jumping on deck does not accidentally undock.",
        false,
        false));

    ShowStationDockHudPrompt = config.BindUnique(
      ClientSectionKey,
      "ShowStationDockHudPrompt",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Show the on-screen popup prompt when near a dockable Vehicle Station or while docked.",
        false,
        false));
  }
}
