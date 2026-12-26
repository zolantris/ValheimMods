using BepInEx.Configuration;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class HudConfig : BepInExBaseConfig<HudConfig>
{
  public static ConfigEntry<bool> HudAnchorTextAboveAnchors = null!;
  public static ConfigEntry<int> HudAnchorMessageTimer = null!;
  public static ConfigEntry<int> HudAnchorTextSize = null!;

  private const string SectionKey = "Hud";

  public override void OnBindConfig(ConfigFile config)
  {
    HudAnchorTextAboveAnchors = config.BindUnique(SectionKey,
      "HudAnchorTextAboveAnchors", true,
      ConfigHelpers.CreateConfigDescription(
        "Shows the anchored status above vehicle anchors prefab. This text will update based on state change",
        false, false));

    HudAnchorMessageTimer = config.BindUnique(SectionKey,
      "HideAnchorStateMessageTimer", 3, ConfigHelpers.CreateConfigDescription(
        $"Hides the {HudAnchorTextAboveAnchors.Description} after X seconds a specific amount of time has passed. Setting this to 0 will mean it never hides",
        false, false, new AcceptableValueRange<int>(0, 20)));

    HudAnchorTextSize = config.BindUnique(SectionKey,
      "HudAnchorTextSize", 4,
      ConfigHelpers.CreateConfigDescription(
        $"Sets the anchor text size. Potentially Useful for those with different monitor sizes",
        false, false, new AcceptableValueRange<int>(0, 20)));

    HudAnchorTextAboveAnchors.SettingChanged += (sender, args) =>
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.SyncHudAnchorValues();
    HudAnchorMessageTimer.SettingChanged += (sender, args) =>
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.SyncHudAnchorValues();
  }
}