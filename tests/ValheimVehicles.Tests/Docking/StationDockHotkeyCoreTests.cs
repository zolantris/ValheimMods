using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
public class StationDockHotkeyCoreTests
{
  [Test]
  public void ParseGamepadShortcut_HandlesSingleChordNoneAndWhitespace()
  {
    Assert.That(StationDockHotkeyCore.ParseGamepadShortcut(null), Is.Null);
    Assert.That(StationDockHotkeyCore.ParseGamepadShortcut("   "), Is.Null);
    Assert.That(StationDockHotkeyCore.ParseGamepadShortcut("None"), Is.Null);
    Assert.That(StationDockHotkeyCore.ParseGamepadShortcut("none"), Is.Null);

    var single = StationDockHotkeyCore.ParseGamepadShortcut("JoyButtonY");
    Assert.That(single.HasValue, Is.True);
    Assert.That(single!.Value.Modifiers, Is.Empty);
    Assert.That(single.Value.MainButton, Is.EqualTo("JoyButtonY"));

    var chord = StationDockHotkeyCore.ParseGamepadShortcut("JoyLTrigger + JoyButtonY");
    Assert.That(chord.HasValue, Is.True);
    Assert.That(chord!.Value.Modifiers, Is.EqualTo(new[] { "JoyLTrigger" }));
    Assert.That(chord.Value.MainButton, Is.EqualTo("JoyButtonY"));
  }

  [Test]
  public void ShouldTriggerDockHotkey_HonorsDefaultSpaceJumpJoyYCustomChordsAndContextGates()
  {
    var joyY = StationDockHotkeyCore.ParseGamepadShortcut("JoyButtonY");

    // Default Space while piloting near station -> triggers
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        isDockingEnabled: true,
        isUiBlockingInput: false,
        isPilotingVehicle: true,
        isOnboardVehicle: true,
        allowWhileOnboardNotPiloting: false,
        canTriggerAction: true,
        isGamepadActive: false,
        keyboardMainKey: KeyCode.Space,
        keyboardModifiers: null,
        useValheimJumpBinding: true,
        gamepadShortcut: joyY,
        isKeyDown: k => k == KeyCode.Space,
        isKeyHeld: _ => false,
        isButtonDown: _ => false,
        isButtonHeld: _ => false),
      Is.True);

    // Remapped Valheim "Jump" ZInput binding triggers when default Space & useValheimJumpBinding=true
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, true, true, false, true, false,
        KeyCode.Space, null, true, joyY,
        _ => false, _ => false, b => b == "Jump", _ => false),
      Is.True);

    // Gamepad JoyButtonY triggers when gamepad active
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, true, true, false, true, true,
        KeyCode.Space, null, true, joyY,
        _ => false, _ => false, b => b == "JoyButtonY", _ => false),
      Is.True);

    // Blocked when UI is open
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, isUiBlockingInput: true, true, true, false, true, false,
        KeyCode.Space, null, true, joyY,
        k => k == KeyCode.Space, _ => false, _ => false, _ => false),
      Is.False);

    // Blocked when walking on deck not piloting and allowWhileOnboardNotPiloting=false
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, isPilotingVehicle: false, isOnboardVehicle: true, allowWhileOnboardNotPiloting: false, true, false,
        KeyCode.Space, null, true, joyY,
        k => k == KeyCode.Space, _ => false, _ => false, _ => false),
      Is.False);

    // Allowed on deck when allowWhileOnboardNotPiloting=true
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, isPilotingVehicle: false, isOnboardVehicle: true, allowWhileOnboardNotPiloting: true, true, false,
        KeyCode.Space, null, true, joyY,
        k => k == KeyCode.Space, _ => false, _ => false, _ => false),
      Is.True);

    // Blocked when away from stations (canTriggerAction=false)
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, true, true, false, canTriggerAction: false, false,
        KeyCode.Space, null, true, joyY,
        k => k == KeyCode.Space, _ => false, _ => false, _ => false),
      Is.False);

    // Custom keyboard chord LeftShift+F
    Assert.That(
      StationDockHotkeyCore.ShouldTriggerDockHotkey(
        true, false, true, true, false, true, false,
        KeyCode.F, new[] { KeyCode.LeftShift }, true, null,
        k => k == KeyCode.F, k => k == KeyCode.RightShift, _ => false, _ => false),
      Is.True);
  }

  [Test]
  public void ShouldSuppressJumpInput_And_FormatKeyBadge_BehaveAccurately()
  {
    Assert.That(StationDockHotkeyCore.ShouldSuppressJumpInput(false, false), Is.False);
    Assert.That(StationDockHotkeyCore.ShouldSuppressJumpInput(true, false), Is.True);
    Assert.That(StationDockHotkeyCore.ShouldSuppressJumpInput(false, true), Is.True);

    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(true, KeyCode.Space, null, StationDockHotkeyCore.ParseGamepadShortcut("JoyButtonY")),
      Is.EqualTo("Y"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(true, KeyCode.Space, null, StationDockHotkeyCore.ParseGamepadShortcut("JoyLTrigger+JoyButtonY")),
      Is.EqualTo("LT+Y"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(false, KeyCode.Space, null, null, "Space", true),
      Is.EqualTo("Space"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(false, KeyCode.F, new[] { KeyCode.LeftShift }, null),
      Is.EqualTo("Shift+F"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(false, KeyCode.None, null, null),
      Is.EqualTo("Unbound"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(true, KeyCode.Space, null, null),
      Is.EqualTo("Space"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(true, KeyCode.None, null, null),
      Is.EqualTo("Unbound"));
    Assert.That(
      StationDockHotkeyCore.FormatKeyBadge(false, KeyCode.G, new[] { KeyCode.LeftControl, KeyCode.LeftAlt }, null),
      Is.EqualTo("Ctrl+Alt+G"));

    // IsKeyboardShortcutPressed edge cases: None, null delegates, modifier held/down, Ctrl/Alt/custom modifier
    Assert.That(StationDockHotkeyCore.IsKeyboardShortcutPressed(KeyCode.None, null, _ => true, _ => true), Is.False);
    Assert.That(StationDockHotkeyCore.IsKeyboardShortcutPressed(KeyCode.F, null, null, _ => true), Is.False);
    Assert.That(
      StationDockHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F, new[] { KeyCode.LeftControl }, k => k == KeyCode.RightControl, k => k == KeyCode.F),
      Is.True);
    Assert.That(
      StationDockHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F, new[] { KeyCode.LeftAlt }, k => k == KeyCode.F, k => k == KeyCode.RightAlt),
      Is.True);
    Assert.That(
      StationDockHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F, new[] { KeyCode.LeftAlt }, k => k == KeyCode.F, _ => false),
      Is.False);
    Assert.That(
      StationDockHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F, new[] { KeyCode.Tab }, k => k == KeyCode.F, k => k == KeyCode.Tab),
      Is.True);

    // IsGamepadShortcutPressed edge cases: null parsed, modifier held vs missing, KeyCode fallback token
    Assert.That(StationDockHotkeyCore.IsGamepadShortcutPressed(null, _ => true, _ => true), Is.False);
    var combo = StationDockHotkeyCore.ParseGamepadShortcut("JoyLB+JoyButtonY");
    Assert.That(
      StationDockHotkeyCore.IsGamepadShortcutPressed(combo, b => b == "JoyButtonY", _ => false),
      Is.False);
    Assert.That(
      StationDockHotkeyCore.IsGamepadShortcutPressed(combo, b => b == "JoyButtonY", b => b == "JoyLB"),
      Is.True);
    var keyFallback = StationDockHotkeyCore.ParseGamepadShortcut("JoystickButton3");
    Assert.That(
      StationDockHotkeyCore.IsGamepadShortcutPressed(keyFallback, _ => false, _ => false, k => k == KeyCode.JoystickButton3, _ => false),
      Is.True);
  }
}
