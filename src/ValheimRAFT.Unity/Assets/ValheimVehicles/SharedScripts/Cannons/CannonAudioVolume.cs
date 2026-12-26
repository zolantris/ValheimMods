// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using UnityEngine;

#endregion

namespace ValheimVehicles.SharedScripts
{
  public enum CannonAudioCategory
  {
    Fire = 0,
    Reload = 1,
    Explosion = 2,
    Impact = 3,
    Wind = 4
  }

  /// <summary>
  /// Computes effective cannon audio volume by combining the per-sound base volume,
  /// the local user <see cref="CannonVolume"/> config, Valheim's Effects (SFX) volume,
  /// and Valheim's Master volume (<c>baseVolume * CannonVolume * Effects * MasterVolume</c>),
  /// and throttles/attenuates overlapping cannon sounds so broadsides do not overwhelm audio tracks.
  /// </summary>
  public static class CannonAudioVolume
  {
    private const int CategoryCount = 5;
    private const int MaxTrackedSlots = 8;

    private struct CategoryLimit
    {
      public int MaxConcurrent;
      public float MinIntervalSeconds;
      public float VoiceDurationSeconds;
    }

    private static readonly CategoryLimit[] CategoryLimits =
    {
      // Fire: allow up to 4 overlapping shots, staggered by at least 35ms, ~0.8s voice window
      new CategoryLimit { MaxConcurrent = 4, MinIntervalSeconds = 0.035f, VoiceDurationSeconds = 0.8f },
      // Reload: allow up to 3 overlapping reloads, staggered by 80ms, ~1.0s voice window
      new CategoryLimit { MaxConcurrent = 3, MinIntervalSeconds = 0.08f, VoiceDurationSeconds = 1.0f },
      // Explosion: allow up to 4 overlapping explosions, staggered by 40ms, ~1.2s voice window
      new CategoryLimit { MaxConcurrent = 4, MinIntervalSeconds = 0.04f, VoiceDurationSeconds = 1.2f },
      // Impact: allow up to 4 overlapping impacts, staggered by 35ms, ~0.5s voice window
      new CategoryLimit { MaxConcurrent = 4, MinIntervalSeconds = 0.035f, VoiceDurationSeconds = 0.5f },
      // Wind: allow up to 3 overlapping wind whistles, staggered by 80ms, ~1.0s voice window
      new CategoryLimit { MaxConcurrent = 3, MinIntervalSeconds = 0.08f, VoiceDurationSeconds = 1.0f }
    };

    private static readonly float[,] ActiveEndTimes = new float[CategoryCount, MaxTrackedSlots];
    private static readonly float[] LastPlayTimes = new float[CategoryCount];

    static CannonAudioVolume()
    {
      ResetVoiceHistory();
    }

    public static float CannonVolume { get; set; } = 1f;

    public static Func<float> GetEffectsVolume { get; set; } = DefaultGetEffectsVolume;

    public static Func<float> GetMasterVolume { get; set; } = DefaultGetMasterVolume;

    public static Func<float> GetTime { get; set; } = DefaultGetTime;

    public static float GetEffectiveVolume(float baseVolume = 1f)
    {
      var clampedBase = ClampVolume(baseVolume);
      var clampedCannon = ClampVolume(CannonVolume);
      var effectsVolume = ClampVolume(GetEffectsVolume != null ? GetEffectsVolume() : 1f);
      var masterVolume = ClampVolume(GetMasterVolume != null ? GetMasterVolume() : 1f);

      return Mathf.Clamp01(clampedBase * clampedCannon * effectsVolume * masterVolume);
    }

    /// <summary>
    /// Attempts to reserve an audio playback slot for <paramref name="category"/>.
    /// Returns <c>false</c> if the category is already at its concurrent voice limit,
    /// within its minimum burst interval, or if the computed volume is silent.
    /// Applies equal-power attenuation (<c>1 / sqrt(activeVoices + 1)</c>) when voices overlap.
    /// </summary>
    public static bool TryAcquirePlaySlot(CannonAudioCategory category, float baseVolume, out float effectiveVolume)
    {
      effectiveVolume = 0f;
      var rawVolume = GetEffectiveVolume(baseVolume);
      if (rawVolume <= 0f)
      {
        return false;
      }

      var index = (int)category;
      if (index < 0 || index >= CategoryCount)
      {
        effectiveVolume = rawVolume;
        return true;
      }

      var limit = CategoryLimits[index];
      var now = GetTime != null ? GetTime() : 0f;

      if (now - LastPlayTimes[index] < limit.MinIntervalSeconds)
      {
        return false;
      }

      var activeCount = 0;
      var freeSlot = -1;
      for (var i = 0; i < MaxTrackedSlots; i++)
      {
        if (ActiveEndTimes[index, i] > now)
        {
          activeCount++;
        }
        else if (freeSlot < 0)
        {
          freeSlot = i;
        }
      }

      if (activeCount >= limit.MaxConcurrent || freeSlot < 0)
      {
        return false;
      }

      ActiveEndTimes[index, freeSlot] = now + limit.VoiceDurationSeconds;
      LastPlayTimes[index] = now;

      // Equal-power attenuation prevents overlapping broadsides from clipping.
      var overlapAttenuation = 1f / Mathf.Sqrt(activeCount + 1f);
      effectiveVolume = Mathf.Clamp01(rawVolume * overlapAttenuation);
      return effectiveVolume > 0f;
    }

    public static void ResetVoiceHistory()
    {
      for (var c = 0; c < CategoryCount; c++)
      {
        LastPlayTimes[c] = float.NegativeInfinity;
        for (var i = 0; i < MaxTrackedSlots; i++)
        {
          ActiveEndTimes[c, i] = float.NegativeInfinity;
        }
      }
    }

    public static void ResetDefaults()
    {
      CannonVolume = 1f;
      GetEffectsVolume = DefaultGetEffectsVolume;
      GetMasterVolume = DefaultGetMasterVolume;
      GetTime = DefaultGetTime;
      ResetVoiceHistory();
    }

    public static float ClampVolume(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value))
      {
        return 0f;
      }

      return Mathf.Clamp01(value);
    }

    private static float DefaultGetEffectsVolume() =>
#if VALHEIM
      AudioMan.GetSFXVolume();
#else
      1f;
#endif

    private static float DefaultGetMasterVolume() => AudioListener.volume;

    private static float DefaultGetTime() => Time.unscaledTime;
  }
}
