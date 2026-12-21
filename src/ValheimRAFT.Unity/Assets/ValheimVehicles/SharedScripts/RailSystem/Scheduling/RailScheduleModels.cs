#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailScheduleMode
  {
    TimetableLoop = 0,
    DemandShuttle = 1
  }

  public enum RailConditionCombinator
  {
    All = 0,
    Any = 1
  }

  public enum RailScheduleConditionType
  {
    TimeElapsed = 0,
    TimeOfDayWindow = 1,
    OnboardCargoAtLeast = 2,
    OnboardCargoEmpty = 3,
    OnboardCargoFull = 4,
    StationSupplyAvailable = 5,
    StationDemandActive = 6
  }

  /// <summary>
  /// Pure C# configuration snapshot for rail platform scheduling.
  /// </summary>
  public struct RailScheduleConfig
  {
    public bool EnableRailScheduling;
    public float ScheduleEvaluationIntervalSeconds;
    public float DefaultMinDwellSeconds;
    public float DefaultMaxDwellSeconds;
    public float DispatchCooldownSeconds;

    public static RailScheduleConfig Default => new()
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 1.0f,
      DefaultMinDwellSeconds = 10f,
      DefaultMaxDwellSeconds = 120f,
      DispatchCooldownSeconds = 5f
    };

    public void Sanitize()
    {
      if (!IsFinite(ScheduleEvaluationIntervalSeconds) || ScheduleEvaluationIntervalSeconds < 0.25f)
      {
        ScheduleEvaluationIntervalSeconds = 0.25f;
      }

      if (!IsFinite(DefaultMinDwellSeconds) || DefaultMinDwellSeconds < 0f)
      {
        DefaultMinDwellSeconds = 0f;
      }

      if (!IsFinite(DefaultMaxDwellSeconds) || DefaultMaxDwellSeconds < 0f)
      {
        DefaultMaxDwellSeconds = 0f;
      }

      if (!IsFinite(DispatchCooldownSeconds) || DispatchCooldownSeconds < 0f)
      {
        DispatchCooldownSeconds = 0f;
      }
    }

    private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
  }

  [Serializable]
  public class RailScheduleCondition
  {
    public RailScheduleConditionType Type = RailScheduleConditionType.TimeElapsed;
    public string ReferenceStationId = string.Empty;
    public string ItemPrefabName = string.Empty;
    public int ThresholdCount = 1;
    public float FillRatioThreshold = 0.95f;
    public float DurationSeconds = 30f;
    public float DayFractionStart;
    public float DayFractionEnd = 1f;

    public RailScheduleCondition Clone()
    {
      return new RailScheduleCondition
      {
        Type = Type,
        ReferenceStationId = ReferenceStationId ?? string.Empty,
        ItemPrefabName = ItemPrefabName ?? string.Empty,
        ThresholdCount = ThresholdCount,
        FillRatioThreshold = FillRatioThreshold,
        DurationSeconds = DurationSeconds,
        DayFractionStart = DayFractionStart,
        DayFractionEnd = DayFractionEnd
      };
    }

    public void Normalize()
    {
      ReferenceStationId = (ReferenceStationId ?? string.Empty).Trim();
      ItemPrefabName = (ItemPrefabName ?? string.Empty).Trim();
      if (ThresholdCount < 1) ThresholdCount = 1;
      if (float.IsNaN(FillRatioThreshold) || float.IsInfinity(FillRatioThreshold)) FillRatioThreshold = 0.95f;
      FillRatioThreshold = Mathf.Clamp01(FillRatioThreshold);
      if (float.IsNaN(DurationSeconds) || float.IsInfinity(DurationSeconds) || DurationSeconds < 0f) DurationSeconds = 0f;
      if (float.IsNaN(DayFractionStart) || float.IsInfinity(DayFractionStart)) DayFractionStart = 0f;
      if (float.IsNaN(DayFractionEnd) || float.IsInfinity(DayFractionEnd)) DayFractionEnd = 1f;
      DayFractionStart = Mathf.Clamp01(DayFractionStart);
      DayFractionEnd = Mathf.Clamp01(DayFractionEnd);
    }

    public bool RequiresLogistics()
    {
      return Type == RailScheduleConditionType.OnboardCargoAtLeast ||
             Type == RailScheduleConditionType.OnboardCargoEmpty ||
             Type == RailScheduleConditionType.OnboardCargoFull ||
             Type == RailScheduleConditionType.StationSupplyAvailable ||
             Type == RailScheduleConditionType.StationDemandActive;
    }
  }

  [Serializable]
  public class RailScheduleStop
  {
    public string StationId = string.Empty;
    public float MinDwellSeconds = 10f;
    public float MaxDwellSeconds = 120f;
    public bool RequireLogisticsIdle = true;
    public RailConditionCombinator Combinator = RailConditionCombinator.All;
    public List<RailScheduleCondition> Conditions = new();

    public RailScheduleStop Clone()
    {
      var clone = new RailScheduleStop
      {
        StationId = StationId ?? string.Empty,
        MinDwellSeconds = MinDwellSeconds,
        MaxDwellSeconds = MaxDwellSeconds,
        RequireLogisticsIdle = RequireLogisticsIdle,
        Combinator = Combinator,
        Conditions = new List<RailScheduleCondition>(Conditions?.Count ?? 0)
      };

      if (Conditions != null)
      {
        for (var i = 0; i < Conditions.Count; i++)
        {
          if (Conditions[i] != null)
          {
            clone.Conditions.Add(Conditions[i].Clone());
          }
        }
      }

      return clone;
    }

    public void Normalize()
    {
      StationId = (StationId ?? string.Empty).Trim();
      if (float.IsNaN(MinDwellSeconds) || float.IsInfinity(MinDwellSeconds) || MinDwellSeconds < 0f)
      {
        MinDwellSeconds = 0f;
      }

      if (float.IsNaN(MaxDwellSeconds) || float.IsInfinity(MaxDwellSeconds) || MaxDwellSeconds < 0f)
      {
        MaxDwellSeconds = 0f;
      }

      if (MaxDwellSeconds > 0f && MaxDwellSeconds < MinDwellSeconds)
      {
        MaxDwellSeconds = MinDwellSeconds;
      }

      Conditions ??= new List<RailScheduleCondition>();
      for (var i = Conditions.Count - 1; i >= 0; i--)
      {
        if (Conditions[i] == null)
        {
          Conditions.RemoveAt(i);
        }
        else
        {
          Conditions[i].Normalize();
        }
      }
    }
  }

  [Serializable]
  public class RailPlatformSchedule
  {
    public bool Enabled;
    public RailScheduleMode Mode = RailScheduleMode.TimetableLoop;
    public string ChannelId = "default";
    public int ActiveStopIndex;
    public List<RailScheduleStop> Stops = new();
    public bool ManualOverridePaused;
    public long LastDispatchTicks;
    public long DockedSinceTicks;
    public float RestoredDockedElapsedSeconds;
    public float RestoredDispatchCooldownElapsedSeconds;
    public string LastStatusReason = string.Empty;

    public RailPlatformSchedule Clone()
    {
      var clone = new RailPlatformSchedule
      {
        Enabled = Enabled,
        Mode = Mode,
        ChannelId = ChannelId ?? "default",
        ActiveStopIndex = ActiveStopIndex,
        ManualOverridePaused = ManualOverridePaused,
        LastDispatchTicks = LastDispatchTicks,
        DockedSinceTicks = DockedSinceTicks,
        RestoredDockedElapsedSeconds = RestoredDockedElapsedSeconds,
        RestoredDispatchCooldownElapsedSeconds = RestoredDispatchCooldownElapsedSeconds,
        LastStatusReason = LastStatusReason ?? string.Empty,
        Stops = new List<RailScheduleStop>(Stops?.Count ?? 0)
      };

      if (Stops != null)
      {
        for (var i = 0; i < Stops.Count; i++)
        {
          if (Stops[i] != null)
          {
            clone.Stops.Add(Stops[i].Clone());
          }
        }
      }

      return clone;
    }

    public void Normalize()
    {
      ChannelId = string.IsNullOrWhiteSpace(ChannelId) ? "default" : ChannelId.Trim();
      LastStatusReason ??= string.Empty;
      Stops ??= new List<RailScheduleStop>();
      for (var i = Stops.Count - 1; i >= 0; i--)
      {
        if (Stops[i] == null || string.IsNullOrWhiteSpace(Stops[i].StationId))
        {
          Stops.RemoveAt(i);
        }
        else
        {
          Stops[i].Normalize();
        }
      }

      if (Stops.Count == 0)
      {
        ActiveStopIndex = 0;
      }
      else if (ActiveStopIndex < 0 || ActiveStopIndex >= Stops.Count)
      {
        ActiveStopIndex = 0;
      }
    }
  }
}
