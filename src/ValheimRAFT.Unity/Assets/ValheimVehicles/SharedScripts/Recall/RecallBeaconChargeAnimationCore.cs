// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Recall
{
  public enum RecallBeaconSlotAnimPhase
  {
    Idle = 0,
    SlottingIn = 1,
    Charging = 2,
    SlottingOut = 3
  }

  public struct RecallBeaconSlotAnimFrame
  {
    public bool IsVisible;
    public Vector3 LocalPositionOffset;
    public float LocalZRotationDegrees;
    public float HandIkWeight;
    public float LookAtWeight;
    public float GlowIntensity;
    public RecallBeaconSlotAnimPhase Phase;
  }

  /// <summary>
  /// Pure C# 9.0 evaluator for the Recall Beacon's <c>handheld_point</c> slot-in,
  /// charging Z-twist (-25 deg -> +25 deg -> 0 deg on <c>recall-beacon-handheld</c>),
  /// charging pulse/glow envelope, slot-out, player right-hand IK grab weight, and head look-at weight.
  /// </summary>
  public static class RecallBeaconChargeAnimationCore
  {
    public const float DefaultSlotInDurationSeconds = 0.5f;
    public const float DefaultChargingDurationSeconds = 1.6f;
    public const float MaxChargingDurationSeconds = 4.0f;
    public const float DefaultSlotOutDurationSeconds = 0.45f;
    public const float DefaultHandReleaseDurationSeconds = 0.35f;
    public const float DefaultGrabOnlyDurationSeconds = 0.5f;
    public const float DefaultMaxTwistDegrees = 25f;
    public const float DefaultChargingBobAmplitude = 0.008f;
    public const float DefaultChargingCycles = 2f;
    public const float DefaultSlotAbortDistanceMeters = 5.5f;
    public const float MaxLookAtWeight = 0.75f;

    public static readonly Vector3 DefaultSlideOutLocalOffset = new Vector3(0f, 0.05f, -0.18f);

    public static float TotalSlotAnimationDuration =>
      ComputeTotalSlotAnimationDuration(DefaultChargingDurationSeconds);

    public static float ComputeTotalSlotAnimationDuration(float chargingDurationSeconds)
    {
      var safeChargeDur = SanitizeChargingDuration(chargingDurationSeconds);
      return DefaultSlotInDurationSeconds + safeChargeDur + DefaultSlotOutDurationSeconds;
    }

    public static float ComputeChargingDuration(
      float missingCharge,
      float availableBeaconEnergy,
      float transferRatePerSecond)
    {
      var safeMissing = RecallBeaconStorageCore.SanitizeNonNegative(missingCharge);
      var safeAvailable = RecallBeaconStorageCore.SanitizeNonNegative(availableBeaconEnergy);
      var safeRate = RecallBeaconStorageCore.SanitizeNonNegative(transferRatePerSecond);
      var planned = Math.Min(safeMissing, safeAvailable);
      if (planned <= 0f || safeRate <= 0f)
      {
        return DefaultChargingDurationSeconds;
      }

      return Mathf.Clamp(planned / safeRate, DefaultChargingDurationSeconds, MaxChargingDurationSeconds);
    }

    public static float ComputeEffectiveTransferRate(
      float missingCharge,
      float availableBeaconEnergy,
      float configuredRatePerSecond,
      float chargingDurationSeconds)
    {
      var safeMissing = RecallBeaconStorageCore.SanitizeNonNegative(missingCharge);
      var safeAvailable = RecallBeaconStorageCore.SanitizeNonNegative(availableBeaconEnergy);
      var safeRate = RecallBeaconStorageCore.SanitizeNonNegative(configuredRatePerSecond);
      var safeDur = SanitizeChargingDuration(chargingDurationSeconds);
      var planned = Math.Min(safeMissing, safeAvailable);
      if (planned <= 0f)
      {
        return safeRate;
      }

      return Math.Max(safeRate, planned / safeDur);
    }

    public static RecallBeaconSlotAnimFrame EvaluateSlotAnimation(
      float elapsedSeconds,
      Vector3 slideOutOffset,
      float maxTwistDegrees = DefaultMaxTwistDegrees)
    {
      return EvaluateSlotAnimationWithDuration(
        elapsedSeconds,
        slideOutOffset,
        DefaultChargingDurationSeconds,
        maxTwistDegrees);
    }

    public static RecallBeaconSlotAnimFrame EvaluateSlotAnimationWithDuration(
      float elapsedSeconds,
      Vector3 slideOutOffset,
      float chargingDurationSeconds,
      float maxTwistDegrees = DefaultMaxTwistDegrees)
    {
      var frame = new RecallBeaconSlotAnimFrame
      {
        IsVisible = false,
        LocalPositionOffset = Vector3.zero,
        LocalZRotationDegrees = 0f,
        HandIkWeight = 0f,
        LookAtWeight = 0f,
        GlowIntensity = 0f,
        Phase = RecallBeaconSlotAnimPhase.Idle
      };

      if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds < 0f)
      {
        return frame;
      }

      var safeOffset = RecallLandingPositionCore.IsFinite(slideOutOffset)
        ? slideOutOffset
        : DefaultSlideOutLocalOffset;
      var safeChargeDur = SanitizeChargingDuration(chargingDurationSeconds);
      var safeTwist = float.IsNaN(maxTwistDegrees) || float.IsInfinity(maxTwistDegrees)
        ? DefaultMaxTwistDegrees
        : maxTwistDegrees;

      if (elapsedSeconds < DefaultSlotInDurationSeconds)
      {
        var t = SmoothStep01(elapsedSeconds / DefaultSlotInDurationSeconds);
        frame.IsVisible = true;
        frame.LocalPositionOffset = Vector3.Lerp(safeOffset, Vector3.zero, t);
        frame.LocalZRotationDegrees = 0f;
        frame.HandIkWeight = t;
        frame.LookAtWeight = t * MaxLookAtWeight;
        frame.GlowIntensity = t * 0.35f;
        frame.Phase = RecallBeaconSlotAnimPhase.SlottingIn;
        return frame;
      }

      var chargeElapsed = elapsedSeconds - DefaultSlotInDurationSeconds;
      if (chargeElapsed < safeChargeDur)
      {
        var u = Mathf.Clamp01(chargeElapsed / safeChargeDur);
        frame.IsVisible = true;
        frame.LocalPositionOffset = new Vector3(0f, Mathf.Sin(u * Mathf.PI * 8f) * DefaultChargingBobAmplitude, 0f);
        frame.LocalZRotationDegrees = -safeTwist * Mathf.Sin(2f * Mathf.PI * DefaultChargingCycles * u);
        var releaseT = Mathf.Clamp01(chargeElapsed / DefaultHandReleaseDurationSeconds);
        frame.HandIkWeight = 1f - SmoothStep01(releaseT);
        frame.LookAtWeight = MaxLookAtWeight;
        frame.GlowIntensity = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(u * Mathf.PI * 6f));
        frame.Phase = RecallBeaconSlotAnimPhase.Charging;
        return frame;
      }

      var outElapsed = chargeElapsed - safeChargeDur;
      if (outElapsed < DefaultSlotOutDurationSeconds)
      {
        var t = SmoothStep01(outElapsed / DefaultSlotOutDurationSeconds);
        frame.IsVisible = true;
        frame.LocalPositionOffset = Vector3.Lerp(Vector3.zero, safeOffset, t);
        frame.LocalZRotationDegrees = 0f;
        frame.HandIkWeight = Mathf.Sin(Mathf.PI * Mathf.Clamp01(outElapsed / DefaultSlotOutDurationSeconds));
        frame.LookAtWeight = (1f - t) * MaxLookAtWeight;
        frame.GlowIntensity = (1f - t) * 0.55f;
        frame.Phase = RecallBeaconSlotAnimPhase.SlottingOut;
        return frame;
      }

      return frame;
    }

    public static float EvaluateGrabOnlyIkWeight(float elapsedSeconds)
    {
      if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ||
          elapsedSeconds < 0f || elapsedSeconds >= DefaultGrabOnlyDurationSeconds)
      {
        return 0f;
      }

      var t = Mathf.Clamp01(elapsedSeconds / DefaultGrabOnlyDurationSeconds);
      return Mathf.Sin(Mathf.PI * t);
    }

    private static float SanitizeChargingDuration(float chargingDurationSeconds)
    {
      if (float.IsNaN(chargingDurationSeconds) ||
          float.IsInfinity(chargingDurationSeconds) ||
          chargingDurationSeconds <= 0.05f)
      {
        return DefaultChargingDurationSeconds;
      }

      return chargingDurationSeconds;
    }

    private static float SmoothStep01(float t)
    {
      var clamped = Mathf.Clamp01(t);
      return clamped * clamped * (3f - 2f * clamped);
    }
  }
}
