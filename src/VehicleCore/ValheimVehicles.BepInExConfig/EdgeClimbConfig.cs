using BepInEx.Configuration;
using ValheimVehicles.SharedScripts.EdgeClimb;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class EdgeClimbConfig : BepInExBaseConfig<EdgeClimbConfig>
{
  public const string SectionKey = "Edge Climb";

  public static ConfigEntry<bool> EnableVehicleEdgeClimb = null!;
  public static ConfigEntry<float> EdgeGrabDetectDistance = null!;
  public static ConfigEntry<float> ClimbVerticalSpeed = null!;
  public static ConfigEntry<float> ClimbHorizontalSpeed = null!;
  public static ConfigEntry<float> ClimbRunSpeedMultiplier = null!;
  public static ConfigEntry<bool> CancelClimbOnDamage = null!;
  public static ConfigEntry<float> MaxRelativeGrabSpeed = null!;
  public static ConfigEntry<bool> UseCameraAlignedTraversal = null!;
  public static ConfigEntry<bool> ShowEdgeClimbHints = null!;
  public static ConfigEntry<bool> EnablePieceSurfaceClimbMode = null!;
  public static ConfigEntry<float> JumpForwardHorizontalSpeed = null!;
  public static ConfigEntry<float> JumpForwardVerticalSpeed = null!;

  public override void OnBindConfig(ConfigFile config)
  {
    EnableVehicleEdgeClimb = config.BindUnique(
      SectionKey,
      "EnableVehicleEdgeClimb",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Master toggle for vehicle convex-hull edge grab and perimeter climbing while swimming.",
        isSynchronized: true));

    EdgeGrabDetectDistance = config.BindUnique(
      SectionKey,
      "EdgeGrabDetectDistance",
      2.5f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum raycast and grab distance (meters) from a vehicle edge while swimming.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(1.0f, 6.0f)));

    ClimbVerticalSpeed = config.BindUnique(
      SectionKey,
      "ClimbVerticalSpeed",
      2.2f,
      ConfigHelpers.CreateConfigDescription(
        "Base upward and downward climb speed (m/s) along a vehicle convex hull.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(0.5f, 8.0f)));

    ClimbHorizontalSpeed = config.BindUnique(
      SectionKey,
      "ClimbHorizontalSpeed",
      2.0f,
      ConfigHelpers.CreateConfigDescription(
        "Base sideways shimmy speed (m/s) around a vehicle perimeter.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(0.5f, 8.0f)));

    ClimbRunSpeedMultiplier = config.BindUnique(
      SectionKey,
      "ClimbRunSpeedMultiplier",
      1.5f,
      ConfigHelpers.CreateConfigDescription(
        "Speed multiplier when holding Run/Sprint while edge climbing.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(1.0f, 3.0f)));

    CancelClimbOnDamage = config.BindUnique(
      SectionKey,
      "CancelClimbOnDamage",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Cancel edge climb if the player takes significant incoming damage.",
        isSynchronized: true));

    MaxRelativeGrabSpeed = config.BindUnique(
      SectionKey,
      "MaxRelativeGrabSpeed",
      12.0f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum relative vehicle speed (m/s) allowing an edge grab. Set to 0 for unlimited.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(0.0f, 50.0f)));

    UseCameraAlignedTraversal = config.BindUnique(
      SectionKey,
      "UseCameraAlignedTraversal",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Align horizontal left/right climb direction with camera facing around the hull.",
        isSynchronized: false));

    ShowEdgeClimbHints = config.BindUnique(
      SectionKey,
      "ShowEdgeClimbHints",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Show climbing control hints on the HUD while actively climbing a vehicle edge.",
        isSynchronized: false));

    EnablePieceSurfaceClimbMode = config.BindUnique(
      SectionKey,
      "EnablePieceSurfaceClimbMode",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Holding Shift while edge climbing switches from outer convex-hull edge mode to piece-surface mode so you can climb individual piece faces and step forward through open entrances.",
        isSynchronized: true));

    JumpForwardHorizontalSpeed = config.BindUnique(
      SectionKey,
      "JumpForwardHorizontalSpeed",
      3.2f,
      ConfigHelpers.CreateConfigDescription(
        "Forward/inward horizontal launch speed (m/s) when exiting a climb with Forward+Jump so players can hop onto decks or through openings instead of falling back into the sea.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(0.5f, 10.0f)));

    JumpForwardVerticalSpeed = config.BindUnique(
      SectionKey,
      "JumpForwardVerticalSpeed",
      5.5f,
      ConfigHelpers.CreateConfigDescription(
        "Upward launch speed (m/s) when exiting a climb with Forward+Jump.",
        isSynchronized: true,
        isAdvanced: false,
        acceptableValues: new AcceptableValueRange<float>(1.0f, 12.0f)));
  }

  public static EdgeClimbConfigSnapshot CreateSnapshot()
  {
    var snapshot = EdgeClimbConfigSnapshot.CreateDefault();
    if (EnableVehicleEdgeClimb != null) snapshot.Enabled = EnableVehicleEdgeClimb.Value;
    if (EdgeGrabDetectDistance != null) snapshot.DetectDistance = EdgeGrabDetectDistance.Value;
    if (ClimbVerticalSpeed != null) snapshot.VerticalSpeed = ClimbVerticalSpeed.Value;
    if (ClimbHorizontalSpeed != null) snapshot.HorizontalSpeed = ClimbHorizontalSpeed.Value;
    if (ClimbRunSpeedMultiplier != null) snapshot.RunSpeedMultiplier = ClimbRunSpeedMultiplier.Value;
    if (CancelClimbOnDamage != null) snapshot.CancelOnDamage = CancelClimbOnDamage.Value;
    if (MaxRelativeGrabSpeed != null) snapshot.MaxRelativeGrabSpeed = MaxRelativeGrabSpeed.Value;
    if (UseCameraAlignedTraversal != null) snapshot.UseCameraAlignedTraversal = UseCameraAlignedTraversal.Value;
    if (ShowEdgeClimbHints != null) snapshot.ShowHints = ShowEdgeClimbHints.Value;
    if (EnablePieceSurfaceClimbMode != null) snapshot.EnablePieceSurfaceClimbMode = EnablePieceSurfaceClimbMode.Value;
    if (JumpForwardHorizontalSpeed != null) snapshot.JumpForwardHorizontalSpeed = JumpForwardHorizontalSpeed.Value;
    if (JumpForwardVerticalSpeed != null) snapshot.JumpForwardVerticalSpeed = JumpForwardVerticalSpeed.Value;
    return snapshot;
  }
}
