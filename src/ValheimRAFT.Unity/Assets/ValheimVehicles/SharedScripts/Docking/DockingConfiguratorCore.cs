// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Globalization;
using UnityEngine;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Pure C# 9.0 shared docking configurator math, parsing, clamping, and formatting
  /// used by both the Vehicle Station GUI and the Vehicle GUI Docking tab.
  /// </summary>
  public static class DockingConfiguratorCore
  {
    public const float MaxOffsetComponentAbs = 100f;

    public static float ClampClearanceMeters(float value)
    {
      if (!StationDockAlignmentCore.IsFinite(value))
      {
        return StationDockConstants.DefaultMinDockClearanceMeters;
      }

      return Mathf.Clamp(
        value,
        StationDockConstants.MinConfigurableClearanceMeters,
        StationDockConstants.MaxConfigurableClearanceMeters);
    }

    public static float ClampAutoDockRadiusMeters(float value)
    {
      if (!StationDockAlignmentCore.IsFinite(value))
      {
        return StationDockConstants.DefaultAutoDockRadiusMeters;
      }

      return Mathf.Clamp(
        value,
        StationDockConstants.MinAutoDockRadiusMeters,
        StationDockConstants.MaxAutoDockRadiusMeters);
    }

    public static float StepAutoDockRadius(float current, float delta)
    {
      var safeCurrent = ClampAutoDockRadiusMeters(current);
      var safeDelta = StationDockAlignmentCore.IsFinite(delta) ? delta : 0f;
      return ClampAutoDockRadiusMeters(NormalizeZero(safeCurrent + safeDelta));
    }

    public static float ComputeAutoDockRearmRadiusMeters(
      float autoDockRadiusMeters,
      float rearmBufferMeters = StationDockConstants.DefaultAutoDockRearmBufferMeters)
    {
      var safeCapture = ClampAutoDockRadiusMeters(autoDockRadiusMeters);
      var safeBuffer = StationDockAlignmentCore.IsFinite(rearmBufferMeters) && rearmBufferMeters > 0f
        ? rearmBufferMeters
        : StationDockConstants.DefaultAutoDockRearmBufferMeters;
      return safeCapture + safeBuffer;
    }

    public static float ClampSafeDockRadiusMeters(float value)
    {
      if (!StationDockAlignmentCore.IsFinite(value))
      {
        return StationDockConstants.DefaultSafeDockRadiusMeters;
      }

      return Mathf.Clamp(
        value,
        StationDockConstants.MinSafeDockRadiusMeters,
        StationDockConstants.MaxSafeDockRadiusMeters);
    }

    public static float StepSafeDockRadius(float current, float delta)
    {
      var safeCurrent = ClampSafeDockRadiusMeters(current);
      var safeDelta = StationDockAlignmentCore.IsFinite(delta) ? delta : 0f;
      return ClampSafeDockRadiusMeters(NormalizeZero(safeCurrent + safeDelta));
    }

    public static bool TryParseSafeDockRadius(
      string? rawRadius,
      out float parsed,
      out string errorReason)
    {
      parsed = StationDockConstants.DefaultSafeDockRadiusMeters;
      if (!TryParseFiniteFloat(rawRadius, out var value))
      {
        errorReason = "Enter a valid number for Exit / Safe radius.";
        return false;
      }

      if (value < StationDockConstants.MinSafeDockRadiusMeters ||
          value > StationDockConstants.MaxSafeDockRadiusMeters)
      {
        errorReason = string.Format(
          CultureInfo.InvariantCulture,
          "Exit / Safe radius must be between {0:0}m and {1:0}m.",
          StationDockConstants.MinSafeDockRadiusMeters,
          StationDockConstants.MaxSafeDockRadiusMeters);
        return false;
      }

      parsed = NormalizeZero(value);
      errorReason = string.Empty;
      return true;
    }

    public static float ClampMaxDockDistanceMeters(float value)
    {
      if (!StationDockAlignmentCore.IsFinite(value))
      {
        return StationDockConstants.DefaultDockRangeMeters;
      }

      return Mathf.Clamp(
        value,
        StationDockConstants.MinDockRangeMeters,
        StationDockConstants.MaxDockRangeMeters);
    }

    public static float StepMaxDockDistance(float current, float delta)
    {
      var safeCurrent = ClampMaxDockDistanceMeters(current);
      var safeDelta = StationDockAlignmentCore.IsFinite(delta) ? delta : 0f;
      return ClampMaxDockDistanceMeters(NormalizeZero(safeCurrent + safeDelta));
    }

    public static bool TryParseMaxDockDistance(
      string? rawDistance,
      out float parsed,
      out string errorReason)
    {
      parsed = StationDockConstants.DefaultDockRangeMeters;
      if (!TryParseFiniteFloat(rawDistance, out var value))
      {
        errorReason = "Enter a valid number for Max Dock Distance.";
        return false;
      }

      if (value < StationDockConstants.MinDockRangeMeters ||
          value > StationDockConstants.MaxDockRangeMeters)
      {
        errorReason = string.Format(
          CultureInfo.InvariantCulture,
          "Max Dock Distance must be between {0:0}m and {1:0}m.",
          StationDockConstants.MinDockRangeMeters,
          StationDockConstants.MaxDockRangeMeters);
        return false;
      }

      parsed = NormalizeZero(value);
      errorReason = string.Empty;
      return true;
    }

    public static float ResolveEffectiveSafeDockRadiusMeters(
      float autoDockRadiusMeters,
      float configuredSafeRadiusMeters)
    {
      var safeCapture = ClampAutoDockRadiusMeters(autoDockRadiusMeters);
      var safeConfigured = ClampSafeDockRadiusMeters(configuredSafeRadiusMeters);
      return Mathf.Max(safeCapture, safeConfigured);
    }

    public static float ResolveEffectiveManualDockRangeMeters(
      float configDockRangeMeters,
      float stationSafeDockRadiusMeters)
    {
      var safeConfig = StationDockAlignmentCore.IsFinite(configDockRangeMeters) && configDockRangeMeters > 0f
        ? configDockRangeMeters
        : StationDockConstants.DefaultDockRangeMeters;
      var safeStation = ClampSafeDockRadiusMeters(stationSafeDockRadiusMeters);
      return Mathf.Max(safeConfig, safeStation);
    }

    /// <summary>
    /// Evaluates whether a vehicle reference point (closest Dock Clamp or vehicle center) is within
    /// manual docking range of a station:
    /// - Within <c>max(configDockRangeMeters, autoDockRadius + 5m, exitSafeRadius)</c> of <paramref name="dockPosition"/>, OR
    /// - Inside the station's Exit / Safe Radius around <paramref name="exitPosition"/>.
    /// </summary>
    public static bool IsWithinStationManualDockRange(
      Vector3 vehicleReferencePosition,
      Vector3 dockPosition,
      Vector3 exitPosition,
      float configDockRangeMeters,
      float autoDockRadiusMeters,
      float exitSafeRadiusMeters,
      out float distanceToDockMeters,
      out float effectiveDockRangeMeters)
    {
      var safeConfig = StationDockAlignmentCore.IsFinite(configDockRangeMeters) && configDockRangeMeters > 0f
        ? configDockRangeMeters
        : StationDockConstants.DefaultDockRangeMeters;
      var safeAutoDock = ClampAutoDockRadiusMeters(autoDockRadiusMeters);
      var safeExitRadius = ClampSafeDockRadiusMeters(exitSafeRadiusMeters);
      effectiveDockRangeMeters = Mathf.Max(
        safeConfig,
        Mathf.Max(safeAutoDock + StationDockConstants.AutoDockManualDockBufferMeters, safeExitRadius));

      if (!StationDockAlignmentCore.IsFinite(vehicleReferencePosition) ||
          !StationDockAlignmentCore.IsFinite(dockPosition))
      {
        distanceToDockMeters = float.PositiveInfinity;
        return false;
      }

      distanceToDockMeters = Vector3.Distance(vehicleReferencePosition, dockPosition);
      if (distanceToDockMeters <= effectiveDockRangeMeters)
      {
        return true;
      }

      if (StationDockAlignmentCore.IsFinite(exitPosition) &&
          Vector3.Distance(vehicleReferencePosition, exitPosition) <= safeExitRadius)
      {
        return true;
      }

      return false;
    }

    public static bool TryParseAutoDockRadius(
      string? rawRadius,
      out float parsed,
      out string errorReason)
    {
      parsed = StationDockConstants.DefaultAutoDockRadiusMeters;
      if (!TryParseFiniteFloat(rawRadius, out var value))
      {
        errorReason = "Enter a valid number for Auto-Dock radius.";
        return false;
      }

      if (value < StationDockConstants.MinAutoDockRadiusMeters ||
          value > StationDockConstants.MaxAutoDockRadiusMeters)
      {
        errorReason = string.Format(
          CultureInfo.InvariantCulture,
          "Auto-Dock radius must be between {0:0}m and {1:0}m.",
          StationDockConstants.MinAutoDockRadiusMeters,
          StationDockConstants.MaxAutoDockRadiusMeters);
        return false;
      }

      parsed = NormalizeZero(value);
      errorReason = string.Empty;
      return true;
    }

    public static float ResolveEffectiveClearanceMeters(float stationClearanceMeters, float vehicleClearanceMeters)
    {
      var safeStation = ClampClearanceMeters(stationClearanceMeters);
      var safeVehicle = ClampClearanceMeters(vehicleClearanceMeters);
      return Mathf.Max(safeStation, safeVehicle);
    }

    public static Vector3 ClampOffset(Vector3 offset)
    {
      var x = StationDockAlignmentCore.IsFinite(offset.x)
        ? Mathf.Clamp(offset.x, -MaxOffsetComponentAbs, MaxOffsetComponentAbs)
        : 0f;
      var y = StationDockAlignmentCore.IsFinite(offset.y)
        ? Mathf.Clamp(offset.y, -MaxOffsetComponentAbs, MaxOffsetComponentAbs)
        : 0f;
      var z = StationDockAlignmentCore.IsFinite(offset.z)
        ? Mathf.Clamp(offset.z, -MaxOffsetComponentAbs, MaxOffsetComponentAbs)
        : 0f;
      return new Vector3(NormalizeZero(x), NormalizeZero(y), NormalizeZero(z));
    }

    public static Vector3 StepOffset(Vector3 current, Vector3 delta)
    {
      return ClampOffset(current + delta);
    }

    public static Vector3 ClampKeepOutBoxSize(Vector3 size)
    {
      var x = StationDockAlignmentCore.IsFinite(size.x)
        ? Mathf.Clamp(size.x, StationDockConstants.MinKeepOutBoxSizeComponent, StationDockConstants.MaxKeepOutBoxSizeComponent)
        : StationDockConstants.DefaultKeepOutBoxSizeX;
      var y = StationDockAlignmentCore.IsFinite(size.y)
        ? Mathf.Clamp(size.y, StationDockConstants.MinKeepOutBoxSizeComponent, StationDockConstants.MaxKeepOutBoxSizeComponent)
        : StationDockConstants.DefaultKeepOutBoxSizeY;
      var z = StationDockAlignmentCore.IsFinite(size.z)
        ? Mathf.Clamp(size.z, StationDockConstants.MinKeepOutBoxSizeComponent, StationDockConstants.MaxKeepOutBoxSizeComponent)
        : StationDockConstants.DefaultKeepOutBoxSizeZ;
      return new Vector3(NormalizeZero(x), NormalizeZero(y), NormalizeZero(z));
    }

    public static Vector3 StepKeepOutBoxSize(Vector3 current, Vector3 delta)
    {
      var safeCurrent = ClampKeepOutBoxSize(current);
      var safeDelta = StationDockAlignmentCore.IsFinite(delta) ? delta : Vector3.zero;
      return ClampKeepOutBoxSize(safeCurrent + safeDelta);
    }

    public static bool TryParseKeepOutBoxSize(
      string? rawX,
      string? rawY,
      string? rawZ,
      out Vector3 parsed,
      out string errorReason)
    {
      parsed = StationDockConstants.DefaultKeepOutBoxSize;
      if (!TryParseFiniteFloat(rawX, out var x))
      {
        errorReason = "Enter a valid number for Keep-Out Box X size.";
        return false;
      }

      if (!TryParseFiniteFloat(rawY, out var y))
      {
        errorReason = "Enter a valid number for Keep-Out Box Y size.";
        return false;
      }

      if (!TryParseFiniteFloat(rawZ, out var z))
      {
        errorReason = "Enter a valid number for Keep-Out Box Z size.";
        return false;
      }

      if (x < StationDockConstants.MinKeepOutBoxSizeComponent || x > StationDockConstants.MaxKeepOutBoxSizeComponent ||
          y < StationDockConstants.MinKeepOutBoxSizeComponent || y > StationDockConstants.MaxKeepOutBoxSizeComponent ||
          z < StationDockConstants.MinKeepOutBoxSizeComponent || z > StationDockConstants.MaxKeepOutBoxSizeComponent)
      {
        errorReason = string.Format(
          CultureInfo.InvariantCulture,
          "Keep-Out Box dimensions must be between {0:0.#}m and {1:0}m.",
          StationDockConstants.MinKeepOutBoxSizeComponent,
          StationDockConstants.MaxKeepOutBoxSizeComponent);
        return false;
      }

      parsed = ClampKeepOutBoxSize(new Vector3(x, y, z));
      errorReason = string.Empty;
      return true;
    }

    public static float StepClearance(float current, float delta)
    {
      var safeCurrent = ClampClearanceMeters(current);
      var safeDelta = StationDockAlignmentCore.IsFinite(delta) ? delta : 0f;
      return ClampClearanceMeters(NormalizeZero(safeCurrent + safeDelta));
    }

    public static float NormalizeYawDegrees(float yawDegrees)
    {
      if (!StationDockAlignmentCore.IsFinite(yawDegrees)) return 0f;
      var normalized = yawDegrees % 360f;
      if (normalized > 180f) normalized -= 360f;
      if (normalized <= -180f) normalized += 360f;
      return Mathf.Abs(normalized) < 0.0001f ? 0f : normalized;
    }

    public static bool TryParseOffset(
      string? rawX,
      string? rawY,
      string? rawZ,
      out Vector3 parsed,
      out string errorReason)
    {
      parsed = Vector3.zero;
      if (!TryParseFiniteFloat(rawX, out var x))
      {
        errorReason = "Enter a valid number for X offset.";
        return false;
      }

      if (!TryParseFiniteFloat(rawY, out var y))
      {
        errorReason = "Enter a valid number for Y offset.";
        return false;
      }

      if (!TryParseFiniteFloat(rawZ, out var z))
      {
        errorReason = "Enter a valid number for Z offset.";
        return false;
      }

      parsed = ClampOffset(new Vector3(x, y, z));
      errorReason = string.Empty;
      return true;
    }

    public static bool TryParseClearance(
      string? rawClearance,
      out float parsed,
      out string errorReason)
    {
      parsed = StationDockConstants.DefaultMinDockClearanceMeters;
      if (!TryParseFiniteFloat(rawClearance, out var value))
      {
        errorReason = "Enter a valid number for minimum clearance.";
        return false;
      }

      if (value < StationDockConstants.MinConfigurableClearanceMeters ||
          value > StationDockConstants.MaxConfigurableClearanceMeters)
      {
        errorReason = string.Format(
          CultureInfo.InvariantCulture,
          "Minimum clearance must be between {0:0}m and {1:0}m.",
          StationDockConstants.MinConfigurableClearanceMeters,
          StationDockConstants.MaxConfigurableClearanceMeters);
        return false;
      }

      parsed = NormalizeZero(value);
      errorReason = string.Empty;
      return true;
    }

    public static string FormatNumber(float value)
    {
      if (!StationDockAlignmentCore.IsFinite(value)) return "0";
      return NormalizeZero(value).ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static bool TryParseFiniteFloat(string? raw, out float value)
    {
      value = 0f;
      if (string.IsNullOrWhiteSpace(raw)) return false;
      if (!float.TryParse(raw!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
      {
        return false;
      }

      return StationDockAlignmentCore.IsFinite(value);
    }

    private static float NormalizeZero(float value)
    {
      return Mathf.Abs(value) < 0.0001f ? 0f : value;
    }
  }
}
