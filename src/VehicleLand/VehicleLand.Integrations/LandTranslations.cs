// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Zolantris.ModUtils;

namespace VehicleLand.Integrations;

/// <summary>
/// Per-mod localization class for <c>VehicleLand</c> (Section 0.10).
/// </summary>
public static class LandTranslations
{
  public const string ModId = VehicleLandPlugin.ModGuid;

  public static string LandVehicleSection = "Land Vehicle";
  public static string TreadsLabel = "Treads";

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
    LandVehicleSection = LocalizationHelper.SafeLocalize("$valheim_vehicles_land_vehicle", "Land Vehicle");
    TreadsLabel = LocalizationHelper.SafeLocalize("$valheim_vehicles_treads_max_length", "Treads");
  }
}
