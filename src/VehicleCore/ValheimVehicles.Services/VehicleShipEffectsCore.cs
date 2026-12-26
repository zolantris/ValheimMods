using UnityEngine;

namespace ValheimVehicles.Services;

public struct ShipEffectsInput
{
  public bool IsInitialized;
  public bool IsUnderWater;
  public Vector3 BodyVelocity;
  public float MinimumWakeVelocity;
  public bool HasMovementController;
  public bool IsSubmerged;
  public bool IsFlying;
  public float AverageWaterHeight;
  public bool IsSailUp;
  public float SailBaseVolume;
  public bool HasPlayersOnboard;
}

public struct ShipEffectsState
{
  public bool ShouldUpdate;
  public bool ShadowActive;
  public bool InWaterSoundsEnabled;
  public bool SpeedWakeRootActive;
  public bool WakeEnabled;
  public bool ShouldUpdateWakePositionY;
  public float WakePositionY;
  public float SailTargetVolume;
  public bool SplashEffectsActive;
}

public struct AudioFadeResult
{
  public float Volume;
  public bool ShouldPlay;
  public bool ShouldStop;
}

/// <summary>
/// Pure, headless state and audio-fade math for <see cref="ValheimVehicles.Components.VehicleShipEffects"/>.
/// </summary>
public static class VehicleShipEffectsCore
{
  public static ShipEffectsState EvaluateFrame(in ShipEffectsInput input)
  {
    if (!input.IsInitialized)
    {
      return new ShipEffectsState { ShouldUpdate = false };
    }

    if (!input.IsUnderWater)
    {
      return new ShipEffectsState
      {
        ShouldUpdate = true,
        ShadowActive = false,
        InWaterSoundsEnabled = false,
        SpeedWakeRootActive = false,
        WakeEnabled = false,
        ShouldUpdateWakePositionY = false,
        WakePositionY = 0f,
        SailTargetVolume = 0f,
        SplashEffectsActive = false
      };
    }

    var isMovingFastEnoughForWake = input.BodyVelocity.magnitude > input.MinimumWakeVelocity;
    var suppressWake = input.HasMovementController && (input.IsSubmerged || input.IsFlying);

    return new ShipEffectsState
    {
      ShouldUpdate = true,
      ShadowActive = true,
      InWaterSoundsEnabled = true,
      SpeedWakeRootActive = !suppressWake,
      WakeEnabled = !suppressWake && isMovingFastEnoughForWake,
      ShouldUpdateWakePositionY = !suppressWake && input.HasMovementController,
      WakePositionY = input.AverageWaterHeight,
      SailTargetVolume = input.HasMovementController && input.IsSailUp ? input.SailBaseVolume : 0f,
      SplashEffectsActive = input.HasMovementController && input.HasPlayersOnboard
    };
  }

  public static AudioFadeResult StepAudioFade(
    float currentVolume,
    bool isPlaying,
    float targetVolume,
    float fadeDuration,
    float deltaTime)
  {
    var safeDelta = Mathf.Max(0f, deltaTime);

    if (targetVolume > 0f)
    {
      var nextVolume = fadeDuration <= 0f
        ? targetVolume
        : Mathf.MoveTowards(currentVolume, targetVolume, safeDelta / fadeDuration);

      return new AudioFadeResult
      {
        Volume = nextVolume,
        ShouldPlay = !isPlaying,
        ShouldStop = false
      };
    }

    if (!isPlaying)
    {
      return new AudioFadeResult
      {
        Volume = currentVolume,
        ShouldPlay = false,
        ShouldStop = false
      };
    }

    var fadedVolume = fadeDuration <= 0f
      ? 0f
      : Mathf.MoveTowards(currentVolume, 0f, safeDelta / fadeDuration);

    return new AudioFadeResult
    {
      Volume = fadedVolume,
      ShouldPlay = false,
      ShouldStop = fadedVolume <= 0f
    };
  }
}
