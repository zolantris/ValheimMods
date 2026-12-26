using UnityEngine;

namespace ValheimVehicles.SharedScripts.UI
{
  /// <summary>
  /// Shared UI sizing defaults used across VehicleCore, VehicleLogistics, and VehicleRails panels.
  /// </summary>
  public static class VehicleGuiLayoutDefaults
  {
    public const float DropdownButtonHeight = 44f;
    public const float DropdownItemHeight = 38f;
    public const int DropdownFontSize = 18;
    public const int DropdownMinFontSize = 14;
    public const float ButtonHeight = 32f;
    public const int ButtonFontSize = 14;

    public static float ComputeButtonWidth(string? label, float fixedWidth = 0f)
    {
      if (fixedWidth > 0f) return Mathf.Max(56f, fixedWidth);
      var textLength = string.IsNullOrWhiteSpace(label) ? 1 : label!.Trim().Length;
      return Mathf.Clamp(textLength * 8f + 28f, 72f, 280f);
    }

    public static float ComputeDropdownTemplateHeight(int optionCount, float itemHeight = DropdownItemHeight)
    {
      var safeItemHeight = Mathf.Max(16f, itemHeight);
      return Mathf.Clamp(Mathf.Max(1, optionCount) * safeItemHeight + 16f, 80f, 260f);
    }
  }
}
