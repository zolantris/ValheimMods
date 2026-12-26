using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Integrations;

/// <summary>
/// Per-mod localization class for standalone <c>PowerSystem</c> (Section 0.10).
/// Delegates generic plumbing to <see cref="LocalizationHelper"/> and keys to <see cref="PowerLocalization"/>.
/// </summary>
public static class PowerTranslations
{
  public const string ModId = PowerSystemPlugin.ModGuid;

  public static string PowerPylonName { get; private set; } = "Power Pylon";
  public static string ChargePlateName { get; private set; } = "Power Charge Plate";
  public static string DrainPlateName { get; private set; } = "Power Drain Plate";
  public static string NetworkStatus { get; private set; } = "Status";
  public static string NetworkId { get; private set; } = "Network ID";
  public static string NetworkPower { get; private set; } = "Power";
  public static string NetworkDemand { get; private set; } = "Power Demand";
  public static string PowerUI_Title { get; private set; } = "Power Settings";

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
    PowerPylonName = LocalizationHelper.SafeLocalize(PowerLocalization.Key_PowerPylonName, "Power Pylon");
    ChargePlateName = LocalizationHelper.SafeLocalize(PowerLocalization.Key_ChargePlateName, "Power Charge Plate");
    DrainPlateName = LocalizationHelper.SafeLocalize(PowerLocalization.Key_DrainPlateName, "Power Drain Plate");
    NetworkStatus = LocalizationHelper.SafeLocalize(PowerLocalization.Key_NetworkStatus, "Status");
    NetworkId = LocalizationHelper.SafeLocalize(PowerLocalization.Key_NetworkId, "Network ID");
    NetworkPower = LocalizationHelper.SafeLocalize(PowerLocalization.Key_NetworkPower, "Power");
    NetworkDemand = LocalizationHelper.SafeLocalize(PowerLocalization.Key_NetworkDemand, "Power Demand");
    PowerUI_Title = LocalizationHelper.SafeLocalize(PowerLocalization.Key_PowerUI_Title, "Power Settings");
  }
}
