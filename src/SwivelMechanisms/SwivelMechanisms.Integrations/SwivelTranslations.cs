using Zolantris.ModUtils;

namespace SwivelMechanisms.Integrations;

/// <summary>
/// Localization loader for <c>SwivelMechanisms</c>.
/// Existing <c>$valheim_vehicles_swivel_*</c> keys are preserved for full save &amp; translation parity.
/// </summary>
public static class SwivelTranslations
{
  public const string ModId = SwivelMechanismsPlugin.ModGuid;

  public static string SwivelName = "Swivel";
  public static string SwivelDescription = "A mechanism that allows for rotating and moving items on a vehicle or anywhere independently.";

  public static void Initialize(string? translationsDirectory = null)
  {
    if (!string.IsNullOrWhiteSpace(translationsDirectory))
    {
      LocalizationHelper.RegisterModuleTranslationSource(ModId, translationsDirectory!);
    }

    LocalizationHelper.RegisterLanguageChangedCallback(ModId, UpdateTranslations);
    UpdateTranslations();
  }

  public static void Reset()
  {
    LocalizationHelper.UnregisterLanguageChangedCallback(ModId);
  }

  public static void UpdateTranslations()
  {
    SwivelName = LocalizationHelper.SafeLocalize("$valheim_vehicles_mechanism_swivel", "Swivel");
    SwivelDescription = LocalizationHelper.SafeLocalize(
      "$valheim_vehicles_mechanism_swivel_desc",
      "A mechanism that allows for rotating and moving items on a vehicle or anywhere independently.");
  }
}
