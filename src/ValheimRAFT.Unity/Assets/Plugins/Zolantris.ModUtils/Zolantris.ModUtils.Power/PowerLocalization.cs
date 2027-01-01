// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Engine-agnostic localization bridge for the PowerSystem module so PowerSystem UI and
  /// hover components do not hard-reference <c>ModTranslations</c> in <c>VehicleCore</c>.
  /// </summary>
  public static class PowerLocalization
  {
    public const string Key_NetworkFullPower = "$valheim_vehicles_mechanism_network_full_power";
    public const string Key_NetworkPartialPower = "$valheim_vehicles_mechanism_network_partial_power";
    public const string Key_NetworkLowPower = "$valheim_vehicles_mechanism_network_low_power";
    public const string Key_ChargePlateName = "$valheim_vehicles_mechanism_power_charge_plate";
    public const string Key_DrainPlateName = "$valheim_vehicles_mechanism_power_drain_plate";
    public const string Key_PowerPylonName = "$valheim_vehicles_mechanism_power_pylon";
    public const string Key_PylonShowNetworkInfo = "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_show_network_data";
    public const string Key_PylonHideNetworkInfo = "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_show_network_data";
    public const string Key_NetworkPowerCapacity = "$valheim_vehicles_mechanism_network_power_capacity";
    public const string Key_NetworkFuel = "$valheim_vehicles_mechanism_network_fuel";
    public const string Key_NetworkFuelCapacity = "$valheim_vehicles_mechanism_network_fuel_capacity";
    public const string Key_PowerSourceAddOne = "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_interact_add_one";
    public const string Key_PowerSourceAddMany = "[<color=yellow><b>$KEY_AltPlace+$KEY_Use</b></color>] $valheim_vehicles_mechanism_interact_add_many";
    public const string Key_PowerSourceFill = "$valheim_vehicles_mechanism_interact_fill";
    public const string Key_PowerSourceFuelNameEitr = "$valheim_vehicles_mechanism_fuel_name_eitr";
    public const string Key_PowerSourceAddedFromContainer = "$valheim_vehicles_mechanism_added_from_container";
    public const string Key_PowerSourceAddedFromPlayer = "$valheim_vehicles_mechanism_added_from_player";
    public const string Key_PowerSourceFailedToAdd = "$valheim_vehicles_mechanism_failed_to_add";

    public const string Key_PowerUI_DefaultPieceLabel = "$valheim_vehicles_power_ui_default_piece_label";
    public const string Key_PowerUI_TitleFormat = "$valheim_vehicles_power_ui_title_format";
    public const string Key_PowerUI_Title = "$valheim_vehicles_power_ui_title";
    public const string Key_PowerUI_Close = "$valheim_vehicles_power_ui_close";
    public const string Key_PowerUI_TabSettings = "$valheim_vehicles_power_ui_tab_settings";
    public const string Key_PowerUI_TabDebugger = "$valheim_vehicles_power_ui_tab_debugger";
    public const string Key_PowerUI_PieceNoLongerValid = "$valheim_vehicles_power_ui_piece_no_longer_valid";
    public const string Key_PowerUI_ScopeVehicle = "$valheim_vehicles_power_ui_scope_vehicle";
    public const string Key_PowerUI_ScopeBase = "$valheim_vehicles_power_ui_scope_base";
    public const string Key_PowerUI_ScopeFormat = "$valheim_vehicles_power_ui_scope_format";
    public const string Key_PowerUI_SharingModeLabel = "$valheim_vehicles_power_ui_sharing_mode_label";
    public const string Key_PowerUI_ModeInternalSelected = "$valheim_vehicles_power_ui_mode_internal_selected";
    public const string Key_PowerUI_ModeInternalUnselected = "$valheim_vehicles_power_ui_mode_internal_unselected";
    public const string Key_PowerUI_ModeSharedSelected = "$valheim_vehicles_power_ui_mode_shared_selected";
    public const string Key_PowerUI_ModeSharedUnselected = "$valheim_vehicles_power_ui_mode_shared_unselected";
    public const string Key_PowerUI_ModeInternalHint = "$valheim_vehicles_power_ui_mode_internal_hint";
    public const string Key_PowerUI_ModeSharedHint = "$valheim_vehicles_power_ui_mode_shared_hint";
    public const string Key_PowerUI_IgnoreVehiclesLabel = "$valheim_vehicles_power_ui_ignore_vehicles_label";
    public const string Key_PowerUI_IgnoreVehiclesSelected = "$valheim_vehicles_power_ui_ignore_vehicles_selected";
    public const string Key_PowerUI_IgnoreVehiclesUnselected = "$valheim_vehicles_power_ui_ignore_vehicles_unselected";
    public const string Key_PowerUI_IgnoreVehiclesHint = "$valheim_vehicles_power_ui_ignore_vehicles_hint";
    public const string Key_PowerUI_HoverOpenHint = "$valheim_vehicles_power_ui_hover_open_hint";
    public const string Key_PowerUI_ChannelLabel = "$valheim_vehicles_power_ui_channel_label";
    public const string Key_PowerUI_ChannelPlaceholder = "$valheim_vehicles_power_ui_channel_placeholder";
    public const string Key_PowerUI_ResetDefault = "$valheim_vehicles_power_ui_reset_default";
    public const string Key_PowerUI_SaveSettings = "$valheim_vehicles_power_ui_save_settings";
    public const string Key_PowerUI_DemandHistoryHeader = "$valheim_vehicles_power_ui_demand_history_header";
    public const string Key_PowerUI_ColTime = "$valheim_vehicles_power_ui_col_time";
    public const string Key_PowerUI_ColEvent = "$valheim_vehicles_power_ui_col_event";
    public const string Key_PowerUI_ColDemand = "$valheim_vehicles_power_ui_col_demand";
    public const string Key_PowerUI_ColSupply = "$valheim_vehicles_power_ui_col_supply";
    public const string Key_PowerUI_ColStatus = "$valheim_vehicles_power_ui_col_status";
    public const string Key_PowerUI_NoDemandEvents = "$valheim_vehicles_power_ui_no_demand_events";
    public const string Key_PowerUI_ErrorPieceInvalid = "$valheim_vehicles_power_ui_error_piece_invalid";
    public const string Key_PowerUI_ErrorChannelTooLong = "$valheim_vehicles_power_ui_error_channel_too_long";
    public const string Key_PowerUI_StatusSaved = "$valheim_vehicles_power_ui_status_saved";
    public const string Key_PowerUI_ErrorFormat = "$valheim_vehicles_power_ui_error_format";

    public const string Key_PowerState_Active = "$valheim_vehicles_mechanism_power_state_active";
    public const string Key_PowerState_Inactive = "$valheim_vehicles_mechanism_power_state_inactive";
    public const string Key_PowerState_StorageFull = "$valheim_vehicles_mechanism_power_state_storage_full";
    public const string Key_PowerState_InactiveNoEitr = "$valheim_vehicles_mechanism_power_state_no_eitr_detected";
    public const string Key_PowerState_HasPower = "$valheim_vehicles_mechanism_power_state_has_power";
    public const string Key_PowerState_NoPower = "$valheim_vehicles_mechanism_power_state_no_power";
    public const string Key_NetworkData = "$valheim_vehicles_mechanism_network_data";
    public const string Key_NetworkStatus = "$valheim_vehicles_mechanism_network_status";
    public const string Key_NetworkId = "$valheim_vehicles_mechanism_network_network_id";
    public const string Key_NetworkPower = "$valheim_vehicles_mechanism_network_power";
    public const string Key_NetworkDemand = "$valheim_vehicles_mechanism_network_demand";

    public static string WithBoldText(string text, string color = "white")
    {
      return $"<color={color}><b>{text}</b></color>";
    }

    private static readonly object SyncRoot = new object();
    private static Func<string, string, string>? _localizeHandler;

    public static Func<string, string, string>? LocalizeHandler
    {
      get
      {
        lock (SyncRoot)
        {
          return _localizeHandler;
        }
      }
      set
      {
        lock (SyncRoot)
        {
          _localizeHandler = value;
        }
      }
    }

    public static string Localize(string key, string fallback)
    {
      Func<string, string, string>? handler;
      lock (SyncRoot)
      {
        handler = _localizeHandler;
      }

      if (handler != null)
      {
        var resolved = handler(key, fallback);
        if (!string.IsNullOrEmpty(resolved))
        {
          return resolved;
        }
      }

      return fallback;
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        _localizeHandler = null;
      }
    }
  }
}
