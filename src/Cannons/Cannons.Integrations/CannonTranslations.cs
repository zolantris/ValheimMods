// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Zolantris.ModUtils;

namespace Cannons.Integrations;

/// <summary>
/// Per-mod localization class for <c>Cannons</c> (Section 0.10).
/// </summary>
public static class CannonTranslations
{
  public const string ModId = CannonsPlugin.ModGuid;

  public static string CannonControlTitle = "Cannon Control";
  public static string CannonFireLabel = "Fire";
  public static string CannonGroup_Backward = "Backward";
  public static string CannonGroup_Forward = "Forward";
  public static string CannonGroup_Left = "Left";
  public static string CannonGroup_Right = "Right";
  public static string VehicleCannon_AmmoText = "Ammo";
  public static string VehicleCannon_CannonBallItemExplosive = "Explosive Cannonball";
  public static string VehicleCannon_CannonBallItemSolid = "Solid Cannonball";
  public static string VehicleCannon_CannonMissingNearbyPowderBarrel = "Missing nearby powder barrel";
  public static string VehicleCannon_SwapCannonBallType = "Swap Cannonball";
  public static string Vehicle_Cannon_Controls_Tutorial = "Cannon controls";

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
    CannonControlTitle = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center", "Cannon Control");
    CannonFireLabel = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_fire", "Fire");
    CannonGroup_Backward = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_backward", "Backward");
    CannonGroup_Forward = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_forward", "Forward");
    CannonGroup_Left = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_left", "Left");
    CannonGroup_Right = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_right", "Right");
    VehicleCannon_AmmoText = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannons_ammo_text", "Ammo");
    VehicleCannon_CannonBallItemExplosive = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannonball_explosive", "Explosive Cannonball");
    VehicleCannon_CannonBallItemSolid = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannonball_solid", "Solid Cannonball");
    VehicleCannon_CannonMissingNearbyPowderBarrel = WrapBold(
      LocalizationHelper.SafeLocalize("$valheim_vehicles_cannons_missing_nearby_powder_barrels", "Missing nearby powder barrel"),
      "red");
    VehicleCannon_SwapCannonBallType = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannons_swap_cannonball_type", "Swap Cannonball");
    Vehicle_Cannon_Controls_Tutorial = LocalizationHelper.SafeLocalize("$valheim_vehicles_cannon_control_center_tutorial", "Cannon controls");
  }

  private static string WrapBold(string value, string color = "")
  {
    return string.IsNullOrEmpty(color)
      ? $"<b>{value}</b>"
      : $"<color={color}><b>{value}</b></color>";
  }
}
