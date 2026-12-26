// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Zolantris.ModUtils;

namespace VehicleUnderwater.Integrations;

/// <summary>
/// Per-mod localization class for <c>VehicleUnderwater</c> (Section 0.10).
/// </summary>
public static class UnderwaterTranslations
{
  public const string ModId = VehicleUnderwaterPlugin.ModGuid;

  public static string WaterZoneTitle = "Water Zone Editor";
  public static string CloseLabel = "Close";
  public static string WaterZoneUI_ActiveBadgeFormat = "{0}  [Active]";
  public static string WaterZoneUI_ActiveMasksHeader = "Active Water Masks (click to edit):";
  public static string WaterZoneUI_Close = "Close";
  public static string WaterZoneUI_CloseAndHideMasks = "Close & Hide Masks";
  public static string WaterZoneUI_DeleteMask = "Delete Selected Water Mask";
  public static string WaterZoneUI_EditingFormat = "Editing: {0}";
  public static string WaterZoneUI_EditingPlaceholder = "Editing: Mask #1";
  public static string WaterZoneUI_ErrorDeleteFailed = "Failed to delete water mask";
  public static string WaterZoneUI_ErrorMaskMissing = "Water mask no longer exists";
  public static string WaterZoneUI_ErrorUpdateFailed = "Failed to update water zone mode";
  public static string WaterZoneUI_NoActiveMasks = "No active water masks found nearby.";
  public static string WaterZoneUI_StatusSaved = "Saved";
  public static string WaterZoneUI_Title = "Water Mask Configurator";

  public static void Initialize(string? translationsDirectory = null)
  {
    if (!string.IsNullOrWhiteSpace(translationsDirectory))
    {
      LocalizationHelper.RegisterModuleTranslationSource(ModId, translationsDirectory!);
    }

    LocalizationHelper.RegisterLanguageChangedCallback(ModId, UpdateTranslations);
    UpdateTranslations();
  }

  public static void UpdateTranslations()
  {
    WaterZoneTitle = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_title", "Water Zone Editor");
    CloseLabel = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_close", "Close");
    WaterZoneUI_ActiveBadgeFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_active_badge_format", "{0}  [Active]");
    WaterZoneUI_ActiveMasksHeader = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_active_masks_header", "Active Water Masks (click to edit):");
    WaterZoneUI_Close = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_close", "Close");
    WaterZoneUI_CloseAndHideMasks = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_close_and_hide_masks", "Close & Hide Masks");
    WaterZoneUI_DeleteMask = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_delete_mask", "Delete Selected Water Mask");
    WaterZoneUI_EditingFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_editing_format", "Editing: {0}");
    WaterZoneUI_EditingPlaceholder = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_editing_placeholder", "Editing: Mask #1");
    WaterZoneUI_ErrorDeleteFailed = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_error_delete_failed", "Failed to delete water mask");
    WaterZoneUI_ErrorMaskMissing = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_error_mask_missing", "Water mask no longer exists");
    WaterZoneUI_ErrorUpdateFailed = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_error_update_failed", "Failed to update water zone mode");
    WaterZoneUI_NoActiveMasks = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_no_active_masks", "No active water masks found nearby.");
    WaterZoneUI_StatusSaved = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_status_saved", "Saved");
    WaterZoneUI_Title = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_zone_ui_title", "Water Mask Configurator");
  }
}
