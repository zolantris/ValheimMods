// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Zolantris.ModUtils;

namespace ValheimRAFT.Integrations;

/// <summary>
/// Per-mod localization class for <c>ValheimRAFT</c> (Section 0.10).
/// </summary>
public static class RaftTranslations
{
  public const string ModId = ValheimRaftPlugin.ModGuid;

  public static string AnchorStateAnchored = "Anchored";
  public static string AnchorStateIdle = "Idle";
  public static string AnchorStateLowering = "Lowering";
  public static string AnchorStateReeling = "Reeling";
  public static string AnchorStateRecovered = "Recovered";
  public static string WaterVehicleName = "Water Vehicle";
  public static string AnchorPrefab_RecoveredAnchorText = "Recovered";
  public static string AnchorPrefab_breakingText = "Braking";
  public static string AnchorPrefab_idleText = "Idle";
  public static string AnchorPrefab_loweringText = "Lowering";
  public static string AnchorPrefab_reelingText = "Reeling";
  public static string CustomSail = "Sail Custom";
  public static string DrakkalSail = "Drakkal Sail";
  public static string KarveSail = "Karve Sail";
  public static string RaftSail = "Raft Sail";
  public static string SailVariant = "Sail Variant";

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
    AnchorStateAnchored = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_anchored", "Anchored");
    AnchorStateIdle = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_idle", "Idle");
    AnchorStateLowering = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_lowering", "Lowering");
    AnchorStateReeling = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_reeling", "Reeling");
    AnchorStateRecovered = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_recovered", "Recovered");
    WaterVehicleName = LocalizationHelper.SafeLocalize("$valheim_vehicles_water_vehicle", "Water Vehicle");
    AnchorPrefab_RecoveredAnchorText = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_recovered", "Recovered");
    AnchorPrefab_breakingText = LocalizationHelper.SafeLocalize("$valheim_vehicles_land_state_breaking", "Braking");
    AnchorPrefab_idleText = LocalizationHelper.SafeLocalize("$valheim_vehicles_land_state_idle", "Idle");
    AnchorPrefab_loweringText = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_lowering", "Lowering");
    AnchorPrefab_reelingText = LocalizationHelper.SafeLocalize("$valheim_vehicles_anchor_state_reeling", "Reeling");
    CustomSail = LocalizationHelper.SafeLocalize("$valheim_vehicles_sail_custom", "Sail Custom");
    DrakkalSail = LocalizationHelper.SafeLocalize("$valheim_vehicles_sail_drakkal", "Drakkal Sail");
    KarveSail = LocalizationHelper.SafeLocalize("$valheim_vehicles_sail_karve", "Karve Sail");
    RaftSail = LocalizationHelper.SafeLocalize("$valheim_vehicles_sail_raft", "Raft Sail");
    SailVariant = LocalizationHelper.SafeLocalize("$valheim_vehicles_sail_variant", "Sail Variant");
  }
}
