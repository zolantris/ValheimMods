using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# evaluation and parsing logic for Vehicle Hammer GUI hotkeys
/// (both mouse/keyboard shortcuts and gamepad ZInput/KeyCode chords).
/// </summary>
public static class VehicleHammerHotkeyCore
{
  public readonly struct ParsedGamepadShortcut
  {
    public readonly string[] Modifiers;
    public readonly string MainButton;

    public ParsedGamepadShortcut(string[] modifiers, string mainButton)
    {
      Modifiers = modifiers;
      MainButton = mainButton;
    }
  }

  /// <summary>
  /// Parses a gamepad shortcut string such as <c>"JoyAltKeys+JoyPlace"</c>, <c>"JoyButtonY"</c>,
  /// or <c>"JoystickButton3"</c>. Returns <c>null</c> when empty, whitespace, or <c>"None"</c>.
  /// </summary>
  public static ParsedGamepadShortcut? ParseGamepadShortcut(string? binding)
  {
    if (string.IsNullOrWhiteSpace(binding))
      return null;

    var trimmed = binding!.Trim();
    if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
      return null;

    var rawParts = trimmed.Split('+');
    var tokens = new List<string>(rawParts.Length);
    for (var i = 0; i < rawParts.Length; i++)
    {
      var token = rawParts[i].Trim();
      if (!string.IsNullOrEmpty(token))
      {
        tokens.Add(token);
      }
    }

    if (tokens.Count == 0)
      return null;

    var mainButton = tokens[tokens.Count - 1];
    var modifiers = tokens.Count > 1
      ? tokens.GetRange(0, tokens.Count - 1).ToArray()
      : Array.Empty<string>();

    return new ParsedGamepadShortcut(modifiers, mainButton);
  }

  /// <summary>
  /// Evaluates whether a mouse/keyboard shortcut (<paramref name="mainKey"/> + <paramref name="modifiers"/>)
  /// was pressed this frame. Left/Right Shift, Control, and Alt modifiers are treated as interchangeable
  /// so either side works. Also tolerates simultaneous/reversed chord order (e.g. pressing <c>T</c> one
  /// frame before <c>LeftShift</c>) for non-primary-click keys.
  /// </summary>
  public static bool IsKeyboardShortcutPressed(
    KeyCode mainKey,
    IEnumerable<KeyCode>? modifiers,
    Func<KeyCode, bool>? isKeyDown,
    Func<KeyCode, bool>? isKeyHeld)
  {
    if (mainKey == KeyCode.None || isKeyDown == null || isKeyHeld == null)
      return false;

    var mainDown = isKeyDown(mainKey);
    var allowModifierCompletion = mainKey != KeyCode.Mouse0 && mainKey != KeyCode.Mouse1;
    var mainHeld = !mainDown && allowModifierCompletion && isKeyHeld(mainKey);
    if (!mainDown && !mainHeld)
      return false;

    var hasModifiers = false;
    var anyModifierDown = false;
    if (modifiers != null)
    {
      foreach (var modifier in modifiers)
      {
        hasModifiers = true;
        if (IsModifierPressed(modifier, isKeyDown))
        {
          anyModifierDown = true;
        }
        else if (!IsModifierPressed(modifier, isKeyHeld))
        {
          return false;
        }
      }
    }

    return mainDown || (hasModifiers && anyModifierDown);
  }

  /// <summary>
  /// Returns <c>true</c> when vanilla hammer piece removal (<c>Mouse2</c> / <c>JoyRemove</c>)
  /// should be suppressed because the player is holding the Vehicle Hammer GUI shortcut modifier(s).
  /// </summary>
  public static bool ShouldSuppressHammerRemovePiece(
    bool isHoldingCustomHammer,
    bool isGamepadActive,
    KeyCode keyboardMainKey,
    IEnumerable<KeyCode>? keyboardModifiers,
    ParsedGamepadShortcut? gamepadShortcut,
    Func<KeyCode, bool>? isKeyHeld,
    Func<string, bool>? isButtonHeld)
  {
    if (!isHoldingCustomHammer)
      return false;

    if (isGamepadActive && gamepadShortcut.HasValue && isButtonHeld != null)
    {
      var gp = gamepadShortcut.Value;
      if (string.Equals(gp.MainButton, "JoyRemove", StringComparison.OrdinalIgnoreCase) &&
          gp.Modifiers.Length > 0 &&
          AreAllGamepadModifiersHeld(gp.Modifiers, isButtonHeld, isKeyHeld))
      {
        return true;
      }
    }

    if (keyboardMainKey == KeyCode.Mouse2 && keyboardModifiers != null && isKeyHeld != null)
    {
      var hasAnyModifier = false;
      foreach (var modifier in keyboardModifiers)
      {
        hasAnyModifier = true;
        if (!IsModifierPressed(modifier, isKeyHeld))
          return false;
      }

      if (hasAnyModifier)
        return true;
    }

    return false;
  }

  /// <summary>
  /// Evaluates whether a parsed gamepad shortcut was pressed this frame.
  /// Supports Valheim ZInput button names (e.g. <c>JoyAltKeys</c>, <c>JoyPlace</c>)
  /// and Unity <see cref="KeyCode"/> names (e.g. <c>JoystickButton3</c>).
  /// </summary>
  public static bool IsGamepadShortcutPressed(
    ParsedGamepadShortcut? parsed,
    Func<string, bool>? isButtonDown,
    Func<string, bool>? isButtonHeld,
    Func<KeyCode, bool>? isKeyDown = null,
    Func<KeyCode, bool>? isKeyHeld = null)
  {
    if (!parsed.HasValue || isButtonDown == null || isButtonHeld == null)
      return false;

    var shortcut = parsed.Value;
    if (!IsGamepadTokenTriggered(shortcut.MainButton, isButtonDown, isKeyDown))
      return false;

    return AreAllGamepadModifiersHeld(shortcut.Modifiers, isButtonHeld, isKeyHeld);
  }

  /// <summary>
  /// Top-level gate deciding whether the Vehicle Hammer GUI hotkey should fire this frame.
  /// </summary>
  public static bool ShouldTriggerVehicleHammerGui(
    bool isUiBlockingInput,
    bool isGamepadActive,
    KeyCode keyboardMainKey,
    IEnumerable<KeyCode>? keyboardModifiers,
    ParsedGamepadShortcut? gamepadShortcut,
    Func<KeyCode, bool>? isKeyDown,
    Func<KeyCode, bool>? isKeyHeld,
    Func<string, bool>? isButtonDown,
    Func<string, bool>? isButtonHeld)
  {
    if (isUiBlockingInput)
      return false;

    if (isGamepadActive &&
        IsGamepadShortcutPressed(
          gamepadShortcut,
          isButtonDown,
          isButtonHeld,
          isKeyDown,
          isKeyHeld))
    {
      return true;
    }

    return IsKeyboardShortcutPressed(keyboardMainKey, keyboardModifiers, isKeyDown, isKeyHeld);
  }

  private static bool IsModifierPressed(KeyCode modifier, Func<KeyCode, bool> checkKey)
  {
    return modifier switch
    {
      KeyCode.LeftShift or KeyCode.RightShift =>
        checkKey(KeyCode.LeftShift) || checkKey(KeyCode.RightShift),
      KeyCode.LeftControl or KeyCode.RightControl =>
        checkKey(KeyCode.LeftControl) || checkKey(KeyCode.RightControl),
      KeyCode.LeftAlt or KeyCode.RightAlt =>
        checkKey(KeyCode.LeftAlt) || checkKey(KeyCode.RightAlt),
      _ => checkKey(modifier)
    };
  }

  private static bool AreAllGamepadModifiersHeld(
    string[] modifiers,
    Func<string, bool> isButtonHeld,
    Func<KeyCode, bool>? isKeyHeld)
  {
    for (var i = 0; i < modifiers.Length; i++)
    {
      if (!IsGamepadTokenTriggered(modifiers[i], isButtonHeld, isKeyHeld))
        return false;
    }

    return true;
  }

  private static bool IsGamepadTokenTriggered(
    string token,
    Func<string, bool> checkButton,
    Func<KeyCode, bool>? checkKey)
  {
    if (checkButton(token))
      return true;

    if (checkKey != null &&
        Enum.TryParse<KeyCode>(token, ignoreCase: true, out var keyCode) &&
        keyCode != KeyCode.None)
    {
      return checkKey(keyCode);
    }

    return false;
  }
}
