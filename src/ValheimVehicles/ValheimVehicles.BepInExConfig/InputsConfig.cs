using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts.UI;
using Zolantris.Shared;
namespace ValheimVehicles.BepInExConfig;

public class InputsConfig : BepInExBaseConfig<InputsConfig>
{

#if DEBUG
  public static ConfigEntry<KeyboardShortcut> AnchorKeyboardShortcut = null!;
#endif
  public static ConfigEntry<bool> PanelsCanUseKeyboardOrControllerInputs = null!;
  public static ConfigEntry<KeyboardShortcut> VehicleHammerGuiShortcut = null!;
  public static ConfigEntry<string> VehicleHammerGuiGamepadShortcut = null!;

  public static readonly KeyboardShortcut DefaultVehicleHammerGuiShortcut =
    new(KeyCode.Mouse2, KeyCode.LeftShift);

  public const string DefaultVehicleHammerGuiGamepadShortcut = "JoyAltKeys+JoyRemove";

  private static void OnPanelNavigatorDisable()
  {
    SwivelUIHelpers.CanNavigatorInteractWithPanel = PanelsCanUseKeyboardOrControllerInputs.Value;
  }

  public override void OnBindConfig(ConfigFile config)
  {
    // we do not want to sync player preferences and force players to use this for this config.
    ShouldSkipSyncOnBind = true;

    PanelsCanUseKeyboardOrControllerInputs = config.BindUnique("Input", "PanelsCanUseKeyboardOrControllerInputs", true, ConfigHelpers.CreateConfigDescription("This will allow the keyboard/controller to interact with the UI when selected. You can toggle with direction keys, press tab or up down to move to the next section and enter for button submit. Turning this off disable this feature requiring mouse to directly select.", false, false));
    PanelsCanUseKeyboardOrControllerInputs.SettingChanged += (_, _) => OnPanelNavigatorDisable();
    SwivelUIHelpers.CanNavigatorInteractWithPanel = PanelsCanUseKeyboardOrControllerInputs.Value;

    VehicleHammerGuiShortcut = config.BindUnique(
      "Input",
      "VehicleHammerGuiShortcut",
      DefaultVehicleHammerGuiShortcut,
      ConfigHelpers.CreateConfigDescription(
        "Mouse/keyboard hotkey to toggle the Vehicle GUI panel while holding the Vehicle Hammer. Defaults to LeftShift + Middle Click (Mouse2). Set to None to disable.",
        false,
        false));

    VehicleHammerGuiGamepadShortcut = config.BindUnique(
      "Input",
      "VehicleHammerGuiGamepadShortcut",
      DefaultVehicleHammerGuiGamepadShortcut,
      ConfigHelpers.CreateConfigDescription(
        "Gamepad hotkey to toggle the Vehicle GUI panel while holding the Vehicle Hammer. Supports a single Valheim ZInput button name (e.g. JoyButtonY) or a '+'-separated modifier chord (e.g. JoyAltKeys+JoyRemove, JoyLTrigger+JoyButtonY), or Unity KeyCode names (e.g. JoystickButton3). Leave empty or set to None to disable.",
        false,
        false));

#if DEBUG
    AnchorKeyboardShortcut =
      config.BindUnique("Input", "AnchorKeyboardShortcut",
        new KeyboardShortcut(KeyCode.LeftShift),
        new ConfigDescription(
          "Anchor keyboard hotkey. Only works for DEBUG currently"));
#endif
  }
}