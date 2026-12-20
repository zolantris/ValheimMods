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
      Assert.That(InputsConfig.PanelsBlockGameInput.Value, Is.True);
      Assert.That(InputsConfig.PanelsBlockGameInputForController.Value, Is.True);
      Assert.That(InputsConfig.VehiclePanelBlocksGameInput.Value, Is.True);
      Assert.That(InputsConfig.RailPanelBlocksGameInput.Value, Is.True);
      Assert.That(InputsConfig.RailMapBlocksGameInput.Value, Is.True);
      Assert.That(InputsConfig.PowerSettingsPanelBlocksGameInput.Value, Is.True);
      Assert.That(InputsConfig.LogisticsPanelBlocksGameInput.Value, Is.True);
      Assert.That(SwivelUIHelpers.CanNavigatorInteractWithPanel, Is.True);
      Assert.That(InputsConfig.VehicleHammerGuiShortcut.Value, Is.EqualTo(InputsConfig.DefaultVehicleHammerGuiShortcut));
      Assert.That(InputsConfig.VehicleHammerGuiGamepadShortcut.Value, Is.EqualTo("JoyAltKeys+JoyRemove"));

      InputsConfig.VehiclePanelBlocksGameInput.Value = false;
      Assert.That(InputsConfig.VehiclePanelBlocksGameInput.Value, Is.False);
      Assert.That(InputsConfig.RailPanelBlocksGameInput.Value, Is.True);
      Assert.That(InputsConfig.PowerSettingsPanelBlocksGameInput.Value, Is.True);

      InputsConfig.PanelsCanUseKeyboardOrControllerInputs.Value = false;
      Assert.That(SwivelUIHelpers.CanNavigatorInteractWithPanel, Is.False);
      InputsConfig.PanelsBlockGameInput.Value = false;
      Assert.That(
        PanelInputBlockPolicy.ShouldBlockInput(hasOpenPanel: true, blockGameInputWhenPanelsOpen: false),
        Is.False);
      Assert.That(
        PanelInputBlockPolicy.ShouldBlockInput(hasOpenPanel: true, blockGameInputWhenPanelsOpen: true),
        Is.True);
      Assert.That(
        PanelInputBlockPolicy.ShouldBlockInput(hasOpenPanel: false, blockGameInputWhenPanelsOpen: true),
        Is.False);
      Assert.That(
        PanelInputBlockPolicy.ShouldBlockInput(
          hasOpenPanel: true,
          blockGameInputWhenPanelsOpen: false,
          isControllerActive: true,
          blockGameInputForController: true),
        Is.True);
      Assert.That(
        PanelInputBlockPolicy.ShouldBlockInput(
          hasOpenPanel: true,
          blockGameInputWhenPanelsOpen: false,
          isControllerActive: false,
          blockGameInputForController: true),
        Is.False);

      // Unblock requests must always pass through so Jotunn's InputBlockRequests counter stays balanced.
      Assert.That(
        PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
          requestedState: false,
          blockGameInputWhenPanelsOpen: false,
          isControllerActive: false,
          blockGameInputForController: false),
        Is.True);
      Assert.That(
        PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
          requestedState: true,
          blockGameInputWhenPanelsOpen: false,
          isControllerActive: false,
          blockGameInputForController: true),
        Is.False);
      Assert.That(
        PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
          requestedState: true,
          blockGameInputWhenPanelsOpen: false,
          isControllerActive: true,
          blockGameInputForController: true),
        Is.True);
      Assert.That(
        PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
          requestedState: true,
          blockGameInputWhenPanelsOpen: true,
          isControllerActive: false,
          blockGameInputForController: false),
        Is.True);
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

    // Keyboard shortcut still works when a gamepad is connected/active if keyboard chord is pressed.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
        isUiBlockingInput: false,
        isGamepadActive: true,
        KeyCode.T,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.T,
        k => k == KeyCode.LeftShift,
        _ => false,
        _ => false),
      Is.True);
  }

  [Test]
  public void KeyboardShortcut_CompletesReversedChordForCustomKeys_AndBlocksPrimaryMouseClicks()
  {
    // Pressing T one frame before LeftShift still fires when LeftShift goes down while T is held.
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.T,
        ShiftModifiers,
        k => k == KeyCode.LeftShift,
        k => k == KeyCode.T || k == KeyCode.LeftShift),
      Is.True);

    // Holding both T and LeftShift with neither newly pressed this frame does not re-fire continuously.
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.T,
        ShiftModifiers,
        _ => false,
        k => k == KeyCode.T || k == KeyCode.LeftShift),
      Is.False);

    // Primary mouse clicks (Mouse0/Mouse1) never trigger via reversed modifier press.
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.Mouse0,
        ShiftModifiers,
        k => k == KeyCode.LeftShift,
        k => k == KeyCode.Mouse0 || k == KeyCode.LeftShift),
      Is.False);
    Assert.That(
      VehicleHammerHotkeyCore.IsKeyboardShortcutPressed(
        KeyCode.Mouse1,
        ShiftModifiers,
        k => k == KeyCode.LeftShift,
        k => k == KeyCode.Mouse1 || k == KeyCode.LeftShift),
      Is.False);
  }

  [Test]
  public void ShouldSuppressHammerRemovePiece_SuppressesOnlyWhenHoldingHammerAndRemoveShortcutModifier()
  {
    var gamepad = VehicleHammerHotkeyCore.ParseGamepadShortcut("JoyAltKeys+JoyRemove");

    // Shift held with Mouse2+Shift shortcut while holding Vehicle Hammer -> suppress vanilla RemovePiece.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: false,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.LeftShift,
        _ => false),
      Is.True);

    // Plain middle-click without Shift -> allow normal RemovePiece.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: false,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        _ => false,
        _ => false),
      Is.False);

    // Not holding Vehicle Hammer -> never suppress vanilla RemovePiece.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: false,
        isGamepadActive: false,
        KeyCode.Mouse2,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.LeftShift,
        _ => false),
      Is.False);

    // Rebound to non-Mouse2 key (e.g. T+Shift) -> do not suppress Mouse2 RemovePiece.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: false,
        KeyCode.T,
        ShiftModifiers,
        gamepad,
        k => k == KeyCode.LeftShift,
        _ => false),
      Is.False);

    // Gamepad JoyAltKeys held with JoyAltKeys+JoyRemove shortcut -> suppress JoyRemove.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: true,
        KeyCode.T,
        ShiftModifiers,
        gamepad,
        _ => false,
        b => b == "JoyAltKeys"),
      Is.True);

    // Mouse2 with empty modifiers should never suppress normal RemovePiece.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: false,
        KeyCode.Mouse2,
        System.Array.Empty<KeyCode>(),
        gamepad,
        _ => true,
        _ => false),
      Is.False);

    // Gamepad JoyAltKeys NOT held -> do not suppress JoyRemove.
    Assert.That(
      VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
        isHoldingCustomHammer: true,
        isGamepadActive: true,
        KeyCode.T,
        ShiftModifiers,
        gamepad,
        _ => false,
        _ => false),
      Is.False);
  }
}
