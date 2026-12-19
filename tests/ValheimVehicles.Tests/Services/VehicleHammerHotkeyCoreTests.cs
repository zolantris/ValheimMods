using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleHammerHotkeyCoreTests
{
  private static readonly KeyCode[] ShiftModifiers = { KeyCode.LeftShift };

  [Test]
  public void DefaultGamepadShortcut_IsAltKeysPlusRemove()
  {
    Assert.That(InputsConfig.DefaultVehicleHammerGuiGamepadShortcut, Is.EqualTo("JoyAltKeys+JoyRemove"));
  }

  [Test]
  public void InputsConfig_OnBindConfig_BindsShortcutsAndPanelNavigatorSetting()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"vv-inputs-config-{System.Guid.NewGuid():N}.cfg");
    try
    {
      var configFile = new ConfigFile(tempPath, saveOnInit: false);
      var inputsConfig = new InputsConfig();
      inputsConfig.OnBindConfig(configFile);

      Assert.That(InputsConfig.ShouldSkipSyncOnBind, Is.True);
      Assert.That(InputsConfig.PanelsCanUseKeyboardOrControllerInputs.Value, Is.True);
      Assert.That(SwivelUIHelpers.CanNavigatorInteractWithPanel, Is.True);
      Assert.That(InputsConfig.VehicleHammerGuiShortcut.Value, Is.EqualTo(InputsConfig.DefaultVehicleHammerGuiShortcut));
      Assert.That(InputsConfig.VehicleHammerGuiGamepadShortcut.Value, Is.EqualTo("JoyAltKeys+JoyRemove"));

      InputsConfig.PanelsCanUseKeyboardOrControllerInputs.Value = false;
      Assert.That(SwivelUIHelpers.CanNavigatorInteractWithPanel, Is.False);
    }
    finally
    {
      SwivelUIHelpers.CanNavigatorInteractWithPanel = true;
      if (File.Exists(tempPath))
        File.Delete(tempPath);
    }
  }

  [Test]
  public void DefaultShiftMiddleClick_DoesNotFireOnPlainMiddleClick_Regression()
  {
    var downKeys = new HashSet<KeyCode> { KeyCode.Mouse2 };
    var heldKeys = new HashSet<KeyCode> { KeyCode.Mouse2 };

    var fired = VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
      KeyCode.Mouse2,
      ShiftModifiers,
      downKeys.Contains,
      heldKeys.Contains);

    Assert.That(fired, Is.False);
  }

  [Test]
  public void DefaultShiftMiddleClick_DoesNotFireOnShiftLeftClick()
  {
    var downKeys = new HashSet<KeyCode> { KeyCode.Mouse0 };
    var heldKeys = new HashSet<KeyCode> { KeyCode.LeftShift, KeyCode.Mouse0 };

    var fired = VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
      KeyCode.Mouse2,
      ShiftModifiers,
      downKeys.Contains,
      heldKeys.Contains);

    Assert.That(fired, Is.False);
  }

  [Test]
  public void DefaultShiftMiddleClick_FiresWithLeftOrRightShift()
  {
    var downKeys = new HashSet<KeyCode> { KeyCode.Mouse2 };

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.Mouse2,
        ShiftModifiers,
        downKeys.Contains,
        k => k == KeyCode.LeftShift),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.Mouse2,
        ShiftModifiers,
        downKeys.Contains,
        k => k == KeyCode.RightShift),
      Is.True);
  }

  [Test]
  public void KeyboardShortcut_SupportsCustomRebindsAndModifiers()
  {
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F8,
        new[] { KeyCode.LeftControl },
        k => k == KeyCode.F8,
        k => k == KeyCode.RightControl),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.G,
        new[] { KeyCode.LeftAlt },
        k => k == KeyCode.G,
        k => k == KeyCode.RightAlt),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.V,
        new[] { KeyCode.Tab },
        k => k == KeyCode.V,
        k => k == KeyCode.Tab),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.F8,
        null,
        k => k == KeyCode.F8,
        _ => false),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.None,
        ShiftModifiers,
        _ => true,
        _ => true),
      Is.False);

    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(KeyCode.F8, null, null, _ => true),
      Is.False);
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(KeyCode.F8, null, _ => true, null),
      Is.False);
  }

  [Test]
  public void ParseGamepadShortcut_HandlesEmptyNoneSingleAndChords()
  {
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut(null), Is.Null);
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut(""), Is.Null);
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut("   "), Is.Null);
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut("None"), Is.Null);
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut("none"), Is.Null);
    Assert.That(VehicleHammerHotkeyCore.ParseGamepadShortcut(" + + "), Is.Null);

    var single = VehicleHammerHotkeyCore.ParseGamepadShortcut("  JoyButtonY  ");
    Assert.That(single.HasValue, Is.True);
    Assert.That(single!.Value.MainButton, Is.EqualTo("JoyButtonY"));
    Assert.That(single.Value.Modifiers, Is.Empty);

    var chord = VehicleHammerHotkeyCore.ParseGamepadShortcut(" JoyAltKeys + JoyPlace ");
    Assert.That(chord.HasValue, Is.True);
    Assert.That(chord!.Value.MainButton, Is.EqualTo("JoyPlace"));
    Assert.That(chord.Value.Modifiers, Is.EqualTo(new[] { "JoyAltKeys" }));

    var multi = VehicleHammerHotkeyCore.ParseGamepadShortcut("JoyLTrigger+JoyRTrigger+JoyButtonA");
    Assert.That(multi.HasValue, Is.True);
    Assert.That(multi!.Value.MainButton, Is.EqualTo("JoyButtonA"));
    Assert.That(multi.Value.Modifiers, Is.EqualTo(new[] { "JoyLTrigger", "JoyRTrigger" }));
  }

  [Test]
  public void GamepadShortcut_EvaluatesZInputButtonsAndKeyCodeFallback()
  {
    var chord = VehicleHammerHotkeyCore.ParseGamepadShortcut(InputsConfig.DefaultVehicleHammerGuiGamepadShortcut);

    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(
        chord,
        b => b == "JoyRemove",
        b => b == "JoyAltKeys"),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(
        chord,
        b => b == "JoyRemove",
        _ => false),
      Is.False);

    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(
        chord,
        _ => false,
        b => b == "JoyAltKeys"),
      Is.False);

    var keyCodeChord = VehicleHammerHotkeyCore.ParseGamepadShortcut("JoystickButton4+JoystickButton0");
    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(
        keyCodeChord,
        _ => false,
        _ => false,
        k => k == KeyCode.JoystickButton0,
        k => k == KeyCode.JoystickButton4),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(null, _ => true, _ => true),
      Is.False);
    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(chord, null, _ => true),
      Is.False);
    Assert.That(
      VehicleHammerHotkeyCore.IsGamepadShortcutPressed(chord, _ => true, null),
      Is.False);
  }

  [Test]
  public void ShouldTriggerVehicleHammerGui_RespectsUiBlockAndActiveInputMode()
  {
    var gamepad = VehicleHammerHotkeyCore.ParseGamepadShortcut("JoyAltKeys+JoyRemove");

    Assert.That(
      VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
        isUiBlockingInput: true,
        isGamepadActive: false,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        _ => true,
        _ => true,
        _ => true,
        _ => true),
      Is.False);

    Assert.That(
      VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
        isUiBlockingInput: false,
        isGamepadActive: false,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.Mouse2,
        k => k == KeyCode.LeftShift,
        _ => false,
        _ => false),
      Is.True);

    Assert.That(
      VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
        isUiBlockingInput: false,
        isGamepadActive: true,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.Mouse2,
        k => k == KeyCode.LeftShift,
        b => b == "JoyRemove",
        b => b == "JoyAltKeys"),
      Is.True);
  }
}
