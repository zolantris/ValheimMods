// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Parsed gamepad button/chord representation for docking shortcuts (C# 9.0 compatible).
  /// </summary>
  public readonly struct ParsedDockGamepadShortcut
  {
    public readonly string[] Modifiers;
    public readonly string MainButton;

    public ParsedDockGamepadShortcut(string[] modifiers, string mainButton)
    {
      Modifiers = modifiers ?? Array.Empty<string>();
      MainButton = mainButton ?? string.Empty;
    }
  }

  /// <summary>
  /// Pure C# 9.0 hotkey parser, context gate, Jump/Ascend suppression logic, and key-badge formatter
  /// for customizable vehicle docking hotkeys.
  /// </summary>
  public static class StationDockHotkeyCore
  {
    public const string DefaultGamepadBinding = "JoyButtonY";
    public const KeyCode DefaultKeyboardMainKey = KeyCode.Space;

    /// <summary>
    /// Parses a gamepad shortcut such as "JoyButtonY", "JoyLTrigger+JoyButtonY", or "JoystickButton3".
    /// Returns null when empty, whitespace, or "None".
    /// </summary>
    public static ParsedDockGamepadShortcut? ParseGamepadShortcut(string? binding)
    {
      if (string.IsNullOrWhiteSpace(binding))
      {
        return null;
      }

      var trimmed = binding!.Trim();
      if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
      {
        return null;
      }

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
      {
        return null;
      }

      var mainButton = tokens[tokens.Count - 1];
      var modifiers = tokens.Count > 1
        ? tokens.GetRange(0, tokens.Count - 1).ToArray()
        : Array.Empty<string>();

      return new ParsedDockGamepadShortcut(modifiers, mainButton);
    }

    /// <summary>
    /// Evaluates whether the player is currently in an eligible context to trigger the docking hotkey.
    /// </summary>
    public static bool IsDockHotkeyContextEligible(
      bool isDockingEnabled,
      bool isUiBlockingInput,
      bool isPilotingVehicle,
      bool isOnboardVehicle,
      bool allowWhileOnboardNotPiloting,
      bool canTriggerAction)
    {
      if (!isDockingEnabled || isUiBlockingInput || !canTriggerAction)
      {
        return false;
      }

      if (isPilotingVehicle)
      {
        return true;
      }

      return allowWhileOnboardNotPiloting && isOnboardVehicle;
    }

    /// <summary>
    /// Evaluates whether the docking hotkey was pressed this frame within an eligible context.
    /// </summary>
    public static bool ShouldTriggerDockHotkey(
      bool isDockingEnabled,
      bool isUiBlockingInput,
      bool isPilotingVehicle,
      bool isOnboardVehicle,
      bool allowWhileOnboardNotPiloting,
      bool canTriggerAction,
      bool isGamepadActive,
      KeyCode keyboardMainKey,
      IEnumerable<KeyCode>? keyboardModifiers,
      bool useValheimJumpBinding,
      ParsedDockGamepadShortcut? gamepadShortcut,
      Func<KeyCode, bool>? isKeyDown,
      Func<KeyCode, bool>? isKeyHeld,
      Func<string, bool>? isButtonDown,
      Func<string, bool>? isButtonHeld)
    {
      if (!IsDockHotkeyContextEligible(
            isDockingEnabled,
            isUiBlockingInput,
            isPilotingVehicle,
            isOnboardVehicle,
            allowWhileOnboardNotPiloting,
            canTriggerAction))
      {
        return false;
      }

      if (isGamepadActive &&
          IsGamepadShortcutPressed(gamepadShortcut, isButtonDown, isButtonHeld, isKeyDown, isKeyHeld))
      {
        return true;
      }

      if (IsKeyboardShortcutPressed(keyboardMainKey, keyboardModifiers, isKeyDown, isKeyHeld))
      {
        return true;
      }

      // When keyboard shortcut is at its default (Space, no modifiers) and UseValheimJumpBinding is enabled,
      // also honor Valheim's remapped "Jump" ZInput binding automatically.
      if (!isGamepadActive &&
          useValheimJumpBinding &&
          keyboardMainKey == DefaultKeyboardMainKey &&
          !HasAnyModifier(keyboardModifiers) &&
          isButtonDown != null &&
          isButtonDown("Jump"))
      {
        return true;
      }

      return false;
    }

    /// <summary>
    /// Returns true when Jump/Ascend flight or ballast input should be suppressed for the current frame
    /// because the docking hotkey fired (or is actively toggling docking) on this frame.
    /// </summary>
    public static bool ShouldSuppressJumpInput(bool dockHotkeyTriggeredThisFrame, bool isCurrentlyDockingOrDocked)
    {
      return dockHotkeyTriggeredThisFrame || isCurrentlyDockingOrDocked;
    }

    /// <summary>
    /// Formats a compact human-readable keybind badge for the active input device (e.g. "Space", "Y", "LT+Y").
    /// </summary>
    public static string FormatKeyBadge(
      bool isGamepadActive,
      KeyCode keyboardMainKey,
      IEnumerable<KeyCode>? keyboardModifiers,
      ParsedDockGamepadShortcut? gamepadShortcut,
      string? valheimJumpKeyLabel = null,
      bool useValheimJumpBinding = true)
    {
      if (isGamepadActive && gamepadShortcut.HasValue)
      {
        var gp = gamepadShortcut.Value;
        if (gp.Modifiers.Length == 0)
        {
          return FormatTokenLabel(gp.MainButton);
        }

        var parts = new string[gp.Modifiers.Length + 1];
        for (var i = 0; i < gp.Modifiers.Length; i++)
        {
          parts[i] = FormatTokenLabel(gp.Modifiers[i]);
        }
        parts[gp.Modifiers.Length] = FormatTokenLabel(gp.MainButton);
        return string.Join("+", parts);
      }

      if (keyboardMainKey == KeyCode.None)
      {
        return "Unbound";
      }

      var modLabels = new List<string>();
      if (keyboardModifiers != null)
      {
        foreach (var mod in keyboardModifiers)
        {
          if (mod != KeyCode.None)
          {
            modLabels.Add(FormatKeyCodeLabel(mod));
          }
        }
      }

      if (modLabels.Count == 0 &&
          keyboardMainKey == DefaultKeyboardMainKey &&
          useValheimJumpBinding &&
          !string.IsNullOrWhiteSpace(valheimJumpKeyLabel))
      {
        return valheimJumpKeyLabel!.Trim();
      }

      modLabels.Add(FormatKeyCodeLabel(keyboardMainKey));
      return string.Join("+", modLabels.ToArray());
    }

    public static bool IsKeyboardShortcutPressed(
      KeyCode mainKey,
      IEnumerable<KeyCode>? modifiers,
      Func<KeyCode, bool>? isKeyDown,
      Func<KeyCode, bool>? isKeyHeld)
    {
      if (mainKey == KeyCode.None || isKeyDown == null || isKeyHeld == null)
      {
        return false;
      }

      var mainDown = isKeyDown(mainKey);
      var allowModifierCompletion = mainKey != KeyCode.Mouse0 && mainKey != KeyCode.Mouse1;
      var mainHeld = !mainDown && allowModifierCompletion && isKeyHeld(mainKey);
      if (!mainDown && !mainHeld)
      {
        return false;
      }

      var hasModifiers = false;
      var anyModifierDown = false;
      if (modifiers != null)
      {
        foreach (var modifier in modifiers)
        {
          if (modifier == KeyCode.None) continue;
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

    public static bool IsGamepadShortcutPressed(
      ParsedDockGamepadShortcut? parsed,
      Func<string, bool>? isButtonDown,
      Func<string, bool>? isButtonHeld,
      Func<KeyCode, bool>? isKeyDown = null,
      Func<KeyCode, bool>? isKeyHeld = null)
    {
      if (!parsed.HasValue || isButtonDown == null || isButtonHeld == null)
      {
        return false;
      }

      var shortcut = parsed.Value;
      if (!IsGamepadTokenTriggered(shortcut.MainButton, isButtonDown, isKeyDown))
      {
        return false;
      }

      for (var i = 0; i < shortcut.Modifiers.Length; i++)
      {
        if (!IsGamepadTokenTriggered(shortcut.Modifiers[i], isButtonHeld, isKeyHeld))
        {
          return false;
        }
      }

      return true;
    }

    private static bool HasAnyModifier(IEnumerable<KeyCode>? modifiers)
    {
      if (modifiers == null) return false;
      foreach (var m in modifiers)
      {
        if (m != KeyCode.None) return true;
      }

      return false;
    }

    private static bool IsModifierPressed(KeyCode modifier, Func<KeyCode, bool> checkKey)
    {
      if (modifier == KeyCode.LeftShift || modifier == KeyCode.RightShift)
      {
        return checkKey(KeyCode.LeftShift) || checkKey(KeyCode.RightShift);
      }

      if (modifier == KeyCode.LeftControl || modifier == KeyCode.RightControl)
      {
        return checkKey(KeyCode.LeftControl) || checkKey(KeyCode.RightControl);
      }

      if (modifier == KeyCode.LeftAlt || modifier == KeyCode.RightAlt)
      {
        return checkKey(KeyCode.LeftAlt) || checkKey(KeyCode.RightAlt);
      }

      return checkKey(modifier);
    }

    private static bool IsGamepadTokenTriggered(
      string token,
      Func<string, bool> checkButton,
      Func<KeyCode, bool>? checkKey)
    {
      if (checkButton(token))
      {
        return true;
      }

      if (checkKey != null &&
          Enum.TryParse(token, true, out KeyCode keyCode) &&
          keyCode != KeyCode.None)
      {
        return checkKey(keyCode);
      }

      return false;
    }

    private static string FormatTokenLabel(string token)
    {
      if (string.IsNullOrWhiteSpace(token)) return string.Empty;
      var trimmed = token.Trim();
      if (string.Equals(trimmed, "JoyButtonY", StringComparison.OrdinalIgnoreCase)) return "Y";
      if (string.Equals(trimmed, "JoyButtonX", StringComparison.OrdinalIgnoreCase)) return "X";
      if (string.Equals(trimmed, "JoyButtonA", StringComparison.OrdinalIgnoreCase)) return "A";
      if (string.Equals(trimmed, "JoyButtonB", StringComparison.OrdinalIgnoreCase)) return "B";
      if (string.Equals(trimmed, "JoyLTrigger", StringComparison.OrdinalIgnoreCase)) return "LT";
      if (string.Equals(trimmed, "JoyRTrigger", StringComparison.OrdinalIgnoreCase)) return "RT";
      if (string.Equals(trimmed, "JoyLBumper", StringComparison.OrdinalIgnoreCase) ||
          string.Equals(trimmed, "JoyAltKeys", StringComparison.OrdinalIgnoreCase)) return "LB";
      if (string.Equals(trimmed, "JoyRBumper", StringComparison.OrdinalIgnoreCase)) return "RB";
      return trimmed;
    }

    private static string FormatKeyCodeLabel(KeyCode keyCode)
    {
      if (keyCode == KeyCode.LeftShift || keyCode == KeyCode.RightShift) return "Shift";
      if (keyCode == KeyCode.LeftControl || keyCode == KeyCode.RightControl) return "Ctrl";
      if (keyCode == KeyCode.LeftAlt || keyCode == KeyCode.RightAlt) return "Alt";
      return keyCode.ToString();
    }
  }
}
