using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts.UI;
using Zolantris.ModUtils;
namespace ValheimVehicles.BepInExConfig;

public class InputsConfig : BepInExBaseConfig<InputsConfig>
{
#if DEBUG
  public static ConfigEntry<KeyboardShortcut> AnchorKeyboardShortcut = null!;
#endif
  public static ConfigEntry<bool> PanelsCanUseKeyboardOrControllerInputs = null!;
  public static ConfigEntry<bool> PanelsBlockGameInput = null!;
  public static ConfigEntry<bool> PanelsBlockGameInputForController = null!;
  public static ConfigEntry<bool> VehiclePanelBlocksGameInput = null!;
  public static ConfigEntry<bool> RailPanelBlocksGameInput = null!;
  public static ConfigEntry<bool> RailMapBlocksGameInput = null!;
  public static ConfigEntry<bool> PowerSettingsPanelBlocksGameInput = null!;
  public static ConfigEntry<bool> LogisticsPanelBlocksGameInput = null!;
  public static ConfigEntry<KeyboardShortcut> VehicleHammerGuiShortcut = null!;
  public static ConfigEntry<string> VehicleHammerGuiGamepadShortcut = null!;
  public static ConfigEntry<KeyboardShortcut> StationDockKeyboardShortcut = null!;
  public static ConfigEntry<string> StationDockGamepadShortcut = null!;
  public static ConfigEntry<bool> StationDockUseValheimJumpBinding = null!;

  public static readonly KeyboardShortcut DefaultVehicleHammerGuiShortcut =
    new(KeyCode.Mouse2, KeyCode.LeftShift);

  public const string DefaultVehicleHammerGuiGamepadShortcut = "JoyAltKeys+JoyRemove";
  public static readonly KeyboardShortcut DefaultStationDockKeyboardShortcut = new(KeyCode.Space);
  public const string DefaultStationDockGamepadShortcut = "JoyButtonY";
  public const bool DefaultStationDockUseValheimJumpBinding = true;
  public const bool DefaultPanelsBlockGameInput = true;
  public const bool DefaultPanelsBlockGameInputForController = true;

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

    PanelsBlockGameInput = config.BindUnique(
      "Input",
      "PanelsBlockGameInput",
      DefaultPanelsBlockGameInput,
      ConfigHelpers.CreateConfigDescription(
        "Block mouse and game input while mod panels are open unless a panel-specific setting disables it.",
        false,
        false));

    PanelsBlockGameInputForController = config.BindUnique(
      "Input",
      "PanelsBlockGameInputForController",
      DefaultPanelsBlockGameInputForController,
      ConfigHelpers.CreateConfigDescription(
        "Block movement and game input while a mod panel is open and a controller is active. This defaults to enabled while mouse and keyboard users can continue moving unless PanelsBlockGameInput is enabled.",
        false,
        false));

    VehiclePanelBlocksGameInput = BindPanelInputSetting(config, "VehiclePanelBlocksGameInput");
    RailPanelBlocksGameInput = BindPanelInputSetting(config, "RailPanelBlocksGameInput");
    RailMapBlocksGameInput = BindPanelInputSetting(config, "RailMapBlocksGameInput");
    PowerSettingsPanelBlocksGameInput = BindPanelInputSetting(config, "PowerSettingsPanelBlocksGameInput");
    LogisticsPanelBlocksGameInput = BindPanelInputSetting(config, "LogisticsPanelBlocksGameInput");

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

    StationDockKeyboardShortcut = config.BindUnique(
      "Input",
      "StationDockKeyboardShortcut",
      DefaultStationDockKeyboardShortcut,
      ConfigHelpers.CreateConfigDescription(
        "Keyboard shortcut to dock/undock when near a Vehicle Station. Defaults to Space (Jump). Set to None to disable.",
        false,
        false));

    StationDockGamepadShortcut = config.BindUnique(
      "Input",
      "StationDockGamepadShortcut",
      DefaultStationDockGamepadShortcut,
      ConfigHelpers.CreateConfigDescription(
        "Gamepad button or '+'-separated chord (e.g. JoyButtonY, JoyLTrigger+JoyButtonY, JoystickButton3) to dock/undock near a Vehicle Station. Set to None to disable.",
        false,
        false));

    StationDockUseValheimJumpBinding = config.BindUnique(
      "Input",
      "StationDockUseValheimJumpBinding",
      DefaultStationDockUseValheimJumpBinding,
      ConfigHelpers.CreateConfigDescription(
        "When StationDockKeyboardShortcut is at its default (Space), also match Valheim's remapped 'Jump' binding automatically.",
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

  private static ConfigEntry<bool> BindPanelInputSetting(ConfigFile config, string key)
  {
    return config.BindUnique(
      "Input",
      key,
      true,
      ConfigHelpers.CreateConfigDescription(
        $"Block movement and game input while the {key.Replace("BlocksGameInput", string.Empty)} is open. Disable to keep this panel open while playing.",
        false,
        false));
  }
}