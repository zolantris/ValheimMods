using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure math and formatting helpers for <see cref="ValheimVehicles.Components.RopeLadderComponent"/>.
/// </summary>
public static class RopeLadderMath
{
  public const float MinStepDistance = 0.05f;
  public const float DefaultStepDistance = 0.5f;
  public const float MaxTiltDegrees = 40f;

  public static string WithYellowBold(string val)
  {
    return $"[<color=yellow><b>{val}</b></color>]";
  }

  public static string BuildHoverLocalizationTemplate(
    bool isRunning,
    bool hasAutoClimb,
    bool showHints)
  {
    var localizationString = $"{WithYellowBold("$KEY_Use")} $mb_rope_ladder_use";

    var modifiers = new List<string>(2)
    {
      isRunning ? "$valheim_vehicles_fast" : "$valheim_vehicles_slow"
    };
    if (hasAutoClimb) modifiers.Add("$valheim_vehicles_auto");

    var modifiersString = WithYellowBold(string.Join(", ", modifiers.ToArray()));
    localizationString += $" {modifiersString}";

    if (showHints)
    {
      localizationString +=
        $"\n{WithYellowBold("$KEY_AutoRun")} $mb_rope_ladder_use $valheim_vehicles_auto";
      localizationString +=
        $"\n{WithYellowBold("$KEY_Run")} $mb_rope_ladder_use $valheim_vehicles_fast";
    }

    return localizationString;
  }

  public static bool IsTiltWithinLimit(Vector3 eulerAngles, float maxTiltDegrees = MaxTiltDegrees)
  {
    return Mathf.Abs(eulerAngles.x) <= maxTiltDegrees &&
           Mathf.Abs(eulerAngles.z) <= maxTiltDegrees;
  }

  public static float NormalizeStepDistance(float stepDistance)
  {
    return stepDistance <= MinStepDistance ? DefaultStepDistance : stepDistance;
  }

  public static int ComputeStepCount(
    float ladderHeight,
    float maxLadderHeight,
    float stepDistance,
    out float clampedHeight)
  {
    var safeStepDistance = NormalizeStepDistance(stepDistance);
    clampedHeight = Mathf.Clamp(ladderHeight, 0f, Mathf.Max(0f, maxLadderHeight));
    return Mathf.RoundToInt(clampedHeight / safeStepDistance);
  }

  public static Vector3 ComputeStepLocalPosition(int oneBasedStepIndex, float stepDistance)
  {
    return new Vector3(0f, -stepDistance * oneBasedStepIndex, 0f);
  }

  public static Vector3 ComputeColliderSize(float ladderHeight)
  {
    return new Vector3(1f, ladderHeight, 0.1f);
  }

  public static Vector3 ComputeColliderLocalPosition(float ladderHeight)
  {
    return new Vector3(0f, -ladderHeight * 0.5f, 0f);
  }
}
