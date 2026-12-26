namespace ValheimVehicles.Services;

/// <summary>
/// Pure, headless decision helpers for <see cref="ValheimVehicles.Components.EmbeddedMechanismSwitch"/>.
/// </summary>
public static class EmbeddedMechanismSwitchCore
{
  public const string DefaultSwitchChildName = "mechanism_switch";

  /// <summary>
  /// Returns true when an embedded switch interaction should play the lever pull
  /// and player hand IK animation.
  /// </summary>
  public static bool ShouldAnimatePull(bool interactionHandled, bool hold)
  {
    return interactionHandled && !hold;
  }

  /// <summary>
  /// Resolves the hover text to display for an embedded switch, falling back cleanly
  /// when the parent handler is unavailable or returns empty text.
  /// </summary>
  public static string ResolveHoverText(string? handlerHoverText, string? fallbackText = null)
  {
    if (!string.IsNullOrEmpty(handlerHoverText))
    {
      return handlerHoverText!;
    }

    return fallbackText ?? string.Empty;
  }

  /// <summary>
  /// Resolves the hover name to display for an embedded switch, falling back cleanly
  /// when the parent handler is unavailable or returns empty text.
  /// </summary>
  public static string ResolveHoverName(string? handlerHoverName, string? fallbackName = null)
  {
    if (!string.IsNullOrEmpty(handlerHoverName))
    {
      return handlerHoverName!;
    }

    return fallbackName ?? string.Empty;
  }

  /// <summary>
  /// Normalizes the embedded switch child name, defaulting to <see cref="DefaultSwitchChildName"/>.
  /// </summary>
  public static string ResolveSwitchChildName(string? childName)
  {
    return string.IsNullOrWhiteSpace(childName) ? DefaultSwitchChildName : childName!.Trim();
  }
}
