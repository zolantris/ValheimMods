using System;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure formatting helpers for <see cref="ValheimVehicles.ValheimVehicles.Components.TargetControlsInteractive"/>.
/// </summary>
public static class TargetControlsFormatting
{
  public static string ResolveCannonGroupLabel(
    CannonDirectionGroup cannonGroup,
    string forwardLabel,
    string rightLabel,
    string leftLabel,
    string backwardLabel)
  {
    return cannonGroup switch
    {
      CannonDirectionGroup.Forward => forwardLabel,
      CannonDirectionGroup.Right => rightLabel,
      CannonDirectionGroup.Left => leftLabel,
      CannonDirectionGroup.Back => backwardLabel,
      _ => throw new ArgumentOutOfRangeException(nameof(cannonGroup), cannonGroup, null)
    };
  }

  public static string FormatCannonGroupHoverText(string groupLabel, int groupSize)
  {
    return $"{groupLabel} ({groupSize})";
  }

  public static bool ShouldUpdateHoverText(string? currentText, string nextFormattedText)
  {
    return !string.Equals(currentText, nextFormattedText, StringComparison.Ordinal);
  }
}
