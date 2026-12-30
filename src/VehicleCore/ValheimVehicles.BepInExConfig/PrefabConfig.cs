using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using BepInEx.Configuration;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Serialization;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class PrefabConfig : BepInExBaseConfig<PrefabConfig>
{
  public static ConfigEntry<VehicleShipInitPiece>? StartingPiece { get; private set; }
  public static ConfigEntry<VehicleShipInitPiece>? LandVehicleStartingPiece { get; private set; }
  public static ConfigEntry<VehicleShipInitPiece>? RailVehicleStartingPiece { get; private set; }
  public static event Action? OnStartingPieceConfigChanged;

  public static ConfigEntry<bool> ProtectVehiclePiecesOnErrorFromWearNTearDamage { get; set; }

  public static ConfigEntry<bool> SortModePieceMenuItemsByMaterial = null!;

  public static ConfigEntry<int> VehicleLandMaxTreadWidth = null!;
  public static ConfigEntry<int> VehicleLandMaxTreadLength = null!;
  public static ConfigEntry<float> VehicleDockVerticalHeight = null!;
  public static ConfigEntry<float> VehicleDockSphericalRadius = null!;
  public static ConfigEntry<float> VehicleDockPositionChangeSpeed = null!;

  public static ConfigEntry<bool> MakeAllPiecesWaterProof { get; set; }
  public static ConfigEntry<bool> AllowTieredMastToRotate { get; set; }
  public static ConfigEntry<bool> AllowExperimentalPrefabs { get; set; }
  public static ConfigEntry<bool> AdminsCanOnlyBuildRaft { get; set; }

  public static ConfigEntry<Color> GlassDefaultColor { get; private set; } =
    null!;

  public static ConfigEntry<int> RopeLadderRunMultiplier { get; private set; } =
    null!;

  public static ConfigEntry<bool> RopeLadderHints { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    RopeLadderEjectionOffset { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessMalePositionOffset { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessMaleRotationOffset { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessMaleScale { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessFemalePositionOffset { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessFemaleRotationOffset { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessFemaleScale { get; private set; } = null!;

  public static ConfigEntry<Vector3>
    PlayerHarnessSafeReturnOffset { get; private set; } = null!;

  public static ConfigEntry<bool>
    PlayerHarnessEnableGlobalPullHotkey { get; private set; } = null!;

  public static ConfigEntry<KeyboardShortcut>
    PlayerHarnessGlobalPullShortcut { get; private set; } = null!;

  public static ConfigEntry<bool>
    PlayerHarnessEnableLineHotkeys { get; private set; } = null!;

  public static ConfigEntry<KeyboardShortcut>
    PlayerHarnessHoverToggleShortcut { get; private set; } = null!;

  public static ConfigEntry<float>
    PlayerHarnessHoverHoldDurationSeconds { get; private set; } = null!;

  public static ConfigEntry<KeyboardShortcut>
    PlayerHarnessAscendShortcut { get; private set; } = null!;

  public static ConfigEntry<KeyboardShortcut>
    PlayerHarnessDescendShortcut { get; private set; } = null!;

  [Obsolete("Hover Mode is now toggled directly via PlayerHarnessHoverToggleShortcut (Shift + E). Retained for ABI compatibility.")]
  public static ConfigEntry<KeyCode>
    PlayerHarnessReleaseHoldKeyPrimary { get; private set; } = null!;

  [Obsolete("Hover Mode is now toggled directly via PlayerHarnessHoverToggleShortcut (Shift + E). Retained for ABI compatibility.")]
  public static ConfigEntry<KeyCode>
    PlayerHarnessReleaseHoldKeySecondary { get; private set; } = null!;

  public static ConfigEntry<float>
    PlayerHarnessClimbSpeed { get; private set; } = null!;

  public static ConfigEntry<bool>
    PlayerHarnessReturnUseFixedTime { get; private set; } = null!;

  public static ConfigEntry<float>
    PlayerHarnessReturnSpeedMetersPerSecond { get; private set; } = null!;

  public static ConfigEntry<float>
    PlayerHarnessReturnFixedTimeSeconds { get; private set; } = null!;

  public static ConfigEntry<bool> EnableLandVehicles { get; private set; } =
    null!;

  public static ConfigEntry<float> VehicleStaminaHaulingCost = null!;
  public static ConfigEntry<bool> VehicleHaulingSnapsOnStaminaZero = null!;
  public static ConfigEntry<bool> Graphics_AllowSailsFadeInFog { get; set; } = null!;


  public enum VehicleShipInitPiece
  {
    HullFloor4X4Wood,
    HullFloor4X4Iron,
    HullFloor2X2Wood,
    HullFloor2X2Iron,
    WoodFloor2X2,
    Nautilus
  }

  public static ConfigEntry<float> ExperimentalTreadScaleX = null!;

  public const string PrefabConfigKey = "PrefabConfig";

  public static void UpdatePrefabEnabled(string prefabName, bool enabled)
  {
    if (PieceManager.Instance == null) return;
    var prefab = PieceManager.Instance.GetPiece(prefabName);
    if (prefab == null) return;
    prefab.Piece.m_enabled = enabled;
  }

  /// <summary>
  /// Handles user-configurable hammer category ordering via a single CSV string.
  /// </summary>
  public static class VehicleHammerOrder
  {
    // Canonical default order (frozen snapshot) to preserve default append behavior.
    public static readonly string[] DefaultOrder =
      VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames.ToArray();

    /// <summary>The effective, validated order after parsing user CSV.</summary>
    public static IReadOnlyList<string> EffectiveOrder => _effectiveOrder;

    /// <summary>Raised whenever the effective order changes (initial bind or user edit).</summary>
    public static event Action<IReadOnlyList<string>> OnOrderChanged;

    /// <summary>CSV config entry (string only for maximum compatibility with BepInEx).</summary>
    public static ConfigEntry<string> VehicleHammerCategoryOrderCsv { get; private set; }

    /// <summary>An IComparer you can feed into LINQ or sort APIs.</summary>
    public static IComparer<string> CategoryComparer { get; } = new CategoryIndexComparer();

    private static List<string> _effectiveOrder = new(DefaultOrder);

    /// <summary>Bind the CSV config and wire SettingChanged. Must be called during config bind.</summary>
    public static void Bind(ConfigFile config, string sectionName, string keyName = "VehicleHammerCategoryOrder")
    {
      var defaultCsv = string.Join(",", DefaultOrder);
      VehicleHammerCategoryOrderCsv = config.Bind(
        sectionName,
        keyName,
        defaultCsv,
        "Custom order for the Valheim Vehicles hammer categories. " +
        "Comma/semicolon/pipe separated. Unknown values are ignored; missing categories are appended."
      );

      // Compute once at bind.
      RecomputeEffectiveOrder(true);

      // React to user edits hot.
      VehicleHammerCategoryOrderCsv.SettingChanged += (_, __) => { RecomputeEffectiveOrder(false); };
    }

    /// <summary>Return a stable index for a category (unknown -> large index so they sort last).</summary>
    public static int GetIndex(string category)
    {
      var idx = _effectiveOrder.IndexOf(category);
      return idx < 0 ? int.MaxValue : idx;
    }

    /// <summary>Sorts a list of categories in-place per the effective order.</summary>
    public static void SortInPlace(List<string> categories)
    {
      categories.Sort(CategoryComparer);
    }

    /// <summary>Produces a normalized CSV string of the current effective order.</summary>
    public static string GetNormalizedCsv()
    {
      return string.Join(",", _effectiveOrder);
    }

    /// <summary>Parse, validate, dedupe, append-missing, and publish.</summary>
    private static void RecomputeEffectiveOrder(bool writeBackNormalizedCsv)
    {
      var parsed = ParseCsv(VehicleHammerCategoryOrderCsv.Value);

      // Keep only known categories, preserving user order, removing duplicates
      var knownSet = new HashSet<string>();
      var cleaned = new List<string>(parsed.Count);
      foreach (var c in parsed)
      {
        if (!VehicleHammerTableCategories.IsHammerTableCategory(c)) continue;
        if (knownSet.Add(c)) cleaned.Add(c);
      }

      // Append any missing ones in default order
      foreach (var c in DefaultOrder)
        if (!knownSet.Contains(c))
          cleaned.Add(c);

      // Publish if changed
      var changed = !SequenceEqual(_effectiveOrder, cleaned);
      if (changed)
      {
        _effectiveOrder = cleaned;
        OnOrderChanged?.Invoke(_effectiveOrder);
      }

      // Optionally normalize the CSV in the config file to keep it tidy
      if (writeBackNormalizedCsv)
      {
        var normalized = string.Join(",", _effectiveOrder);
        if (!string.Equals(VehicleHammerCategoryOrderCsv.Value, normalized, StringComparison.Ordinal))
          VehicleHammerCategoryOrderCsv.Value = normalized;
      }
    }

    private static List<string> ParseCsv(string raw)
    {
      if (string.IsNullOrWhiteSpace(raw))
        return new List<string>(DefaultOrder);

      // Accept commas, semicolons, pipes as separators
      var parts = raw.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
      var list = new List<string>(parts.Length);
      foreach (var p in parts)
      {
        var s = p.Trim();
        if (s.Length > 0) list.Add(s);
      }

      return list;
    }

    private static bool SequenceEqual(List<string> a, List<string> b)
    {
      if (a.Count != b.Count) return false;
      for (var i = 0; i < a.Count; i++)
        if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
          return false;
      return true;
    }

    private sealed class CategoryIndexComparer : IComparer<string>
    {
      public int Compare(string x, string y)
      {
        // Unknowns sort last but maintain relative order by name
        var ix = GetIndex(x);
        var iy = GetIndex(y);
        if (ix == iy) return string.CompareOrdinal(x, y);
        return ix.CompareTo(iy);
      }
    }
  }

  /// <summary>
  /// Expose the current normalized order list to consumers (UI builders, sorters, etc.).
  /// </summary>
  public static IReadOnlyList<string> GetVehicleHammerCategoryOrder()
  {
    return VehicleHammerOrder.EffectiveOrder;
  }


  public override void OnBindConfig(ConfigFile config)
  {
    SortModePieceMenuItemsByMaterial = config.BindUnique(PrefabConfigKey, "SortModePieceMenuItemsByMaterial", true,
      "Sorts by material instead of type. This means all wood pieces come before iron pieces. The other approach is each prefab type is cluster together alongside other material variants in same type.");


    VehicleHammerOrder.Bind(config, PrefabConfigKey,
      $"VehicleHammerCategoryOrder_{VersionedConfigUtil.GetDynamicMajorVersionKey()}");


    AllowTieredMastToRotate = config.BindUnique(PrefabConfigKey, "AllowTieredMastToRotateInWind", true,
      "allows the tiered mast to rotate in wind");
    RopeLadderEjectionOffset = config.BindUnique(PrefabConfigKey,
      "RopeLadderEjectionPoint", Vector3.zero,
      ConfigHelpers.CreateConfigDescription(
        "The place the player is placed after they leave the ladder. Defaults to Y +0.25 and Z +0.5 meaning you are placed forwards of the ladder."));

    PlayerHarnessMalePositionOffset = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessMalePositionOffset", new Vector3(0f, 0f, 0.05f),
      ConfigHelpers.CreateConfigDescription(
        "Local X, Y, Z position offset for the vehicle harness torso overlay on male player models."));

    PlayerHarnessMaleRotationOffset = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessMaleRotationOffset", new Vector3(18f, 0f, 0f),
      ConfigHelpers.CreateConfigDescription(
        "Local X, Y, Z Euler rotation offset (degrees) for the vehicle harness torso overlay on male player models."));

    PlayerHarnessMaleScale = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessMaleScale", Vector3.one,
      ConfigHelpers.CreateConfigDescription(
        "World X, Y, Z scale multiplier for the player harness torso overlay on male player models."));

    PlayerHarnessFemalePositionOffset = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessFemalePositionOffset", new Vector3(0f, 0f, 0.05f),
      ConfigHelpers.CreateConfigDescription(
        "Local X, Y, Z position offset for the vehicle harness torso overlay on female player models."));

    PlayerHarnessFemaleRotationOffset = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessFemaleRotationOffset", new Vector3(18f, 0f, 0f),
      ConfigHelpers.CreateConfigDescription(
        "Local X, Y, Z Euler rotation offset (degrees) for the vehicle harness torso overlay on female player models."));

    PlayerHarnessFemaleScale = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessFemaleScale", Vector3.one,
      ConfigHelpers.CreateConfigDescription(
        "World X, Y, Z scale multiplier for the player harness torso overlay on female player models."));

    PlayerHarnessSafeReturnOffset = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessSafeReturnOffset", Vector3.zero,
      ConfigHelpers.CreateConfigDescription(
        "Local X, Y, Z offset relative to the harness returnpoint where the player is safely wound back to when pulled back after falling off."));

    PlayerHarnessEnableGlobalPullHotkey = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessEnableGlobalPullHotkey", true,
      ConfigHelpers.CreateConfigDescription(
        "Enables a global hotkey (Sneak/Crouch + Jump or custom shortcut) while wearing a harness to immediately pull yourself back to the harness."));

    PlayerHarnessGlobalPullShortcut = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessGlobalPullShortcut", new KeyboardShortcut(KeyCode.Space, KeyCode.LeftControl),
      ConfigHelpers.CreateConfigDescription(
        "Custom keyboard or mouse shortcut to pull yourself back to the harness while equipped. Defaults to LeftCtrl + Space. Controller players can also use Crouch + Jump.",
        isSynchronized: false,
        isAdvanced: false));

    PlayerHarnessEnableLineHotkeys = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessEnableLineHotkeys", true,
      ConfigHelpers.CreateConfigDescription(
        "Enables customizable harness hover and line hotkeys (hold Shift+E to freeze in air / press again to release, Shift+W ascend, Shift+S descend) while tethered. Looking at the harness or its line always prioritizes direct interaction."));

    PlayerHarnessHoverToggleShortcut = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessHoverToggleShortcut", new KeyboardShortcut(KeyCode.E, KeyCode.LeftShift),
      ConfigHelpers.CreateConfigDescription(
        "Hold this shortcut while tethered for PlayerHarnessHoverHoldDurationSeconds to activate Hover Mode (freeze in air). Press again to instantly deactivate Hover Mode. Defaults to LeftShift + E.",
        isSynchronized: false,
        isAdvanced: false));

    PlayerHarnessHoverHoldDurationSeconds = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessHoverHoldDurationSeconds", 2.5f,
      ConfigHelpers.CreateConfigDescription(
        "Seconds you must hold PlayerHarnessHoverToggleShortcut to enter Hover Mode. Deactivating Hover Mode is always instant when pressed again. Defaults to 2.5 seconds.",
        false, false, new AcceptableValueRange<float>(0f, 10f)));

    PlayerHarnessAscendShortcut = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessAscendShortcut", new KeyboardShortcut(KeyCode.W, KeyCode.LeftShift),
      ConfigHelpers.CreateConfigDescription(
        "Hold this shortcut while in Hover Mode to ascend on the harness line until back at normal height. Defaults to LeftShift + W.",
        isSynchronized: false,
        isAdvanced: false));

    PlayerHarnessDescendShortcut = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessDescendShortcut", new KeyboardShortcut(KeyCode.S, KeyCode.LeftShift),
      ConfigHelpers.CreateConfigDescription(
        "Hold this shortcut while in Hover Mode to descend on the harness line until reaching the harness limit. Defaults to LeftShift + S.",
        isSynchronized: false,
        isAdvanced: false));

    PlayerHarnessClimbSpeed = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessClimbSpeed", 3f,
      ConfigHelpers.CreateConfigDescription(
        "Ascend and descend speed in meters per second while using harness line climb/descend hotkeys.",
        false, false, new AcceptableValueRange<float>(0.5f, 20f)));

    PlayerHarnessReturnUseFixedTime = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessReturnUseFixedTime", false,
      ConfigHelpers.CreateConfigDescription(
        "When enabled, harness return uses a fixed duration (PlayerHarnessReturnFixedTimeSeconds). When disabled, it uses speed in meters per second (PlayerHarnessReturnSpeedMetersPerSecond)."));

    PlayerHarnessReturnSpeedMetersPerSecond = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessReturnSpeedMetersPerSecond", 25f,
      ConfigHelpers.CreateConfigDescription(
        "Return speed in meters per second when pulling the player back to the harness (used when PlayerHarnessReturnUseFixedTime is false).",
        false, false, new AcceptableValueRange<float>(1f, 200f)));

    PlayerHarnessReturnFixedTimeSeconds = config.BindUnique(PrefabConfigKey,
      "PlayerHarnessReturnFixedTimeSeconds", 3f,
      ConfigHelpers.CreateConfigDescription(
        "Absolute maximum return duration in seconds (caps m/s pulls as a failsafe, or acts as the exact fixed duration when PlayerHarnessReturnUseFixedTime is true).",
        false, false, new AcceptableValueRange<float>(0.1f, 30f)));


    StartingPiece = config.BindUnique(PrefabConfigKey, "Vehicle Hull Starting Piece",
      VehicleShipInitPiece.HullFloor4X4Wood,
      ConfigHelpers.CreateConfigDescription(
        "Allows you to customize what v4 hull piece water vehicles initialize with (spawns 2x for 4x4 hull variants). Changing this automatically updates the vehicle build recipe to match the starter piece cost. Admins only.",
        true, true));
    StartingPiece.SettingChanged += (_, _) => OnStartingPieceConfigChanged?.Invoke();

    LandVehicleStartingPiece = config.BindUnique(PrefabConfigKey, "Land Vehicle Hull Starting Piece",
      VehicleShipInitPiece.HullFloor4X4Wood,
      ConfigHelpers.CreateConfigDescription(
        "Allows you to customize what v4 hull piece land vehicles initialize with (spawns 2x for 4x4 hull variants). Changing this automatically updates the land vehicle build recipe to match the starter piece cost. Admins only.",
        true, true));
    LandVehicleStartingPiece.SettingChanged += (_, _) => OnStartingPieceConfigChanged?.Invoke();

    RailVehicleStartingPiece = config.BindUnique(PrefabConfigKey, "Rail Vehicle Hull Starting Piece",
      VehicleShipInitPiece.HullFloor4X4Iron,
      ConfigHelpers.CreateConfigDescription(
        "Allows you to customize what v4 hull piece rail vehicles initialize with (spawns 2x for 4x4 hull variants). Changing this automatically updates the rail vehicle build recipe to match the starter piece cost. Admins only.",
        true, true));
    RailVehicleStartingPiece.SettingChanged += (_, _) => OnStartingPieceConfigChanged?.Invoke();
    RopeLadderRunMultiplier = config.BindUnique(PrefabConfigKey,
      "ropeLadderRunClimbSpeedMult", 2,
      ConfigHelpers.CreateConfigDescription(
        "Allows you to customize how fast you can climb a ladder when in run mode",
        false, true, new AcceptableValueRange<int>(1, 10)));
    RopeLadderHints = config.BindUnique(PrefabConfigKey, "ropeLadderHints", true,
      ConfigHelpers.CreateConfigDescription(
        "Shows the controls required to auto ascend/descend and run to speedup ladder"));

    ProtectVehiclePiecesOnErrorFromWearNTearDamage = config.BindUnique(
      PrefabConfigKey,
      "Protect Vehicle pieces from breaking on Error", true,
      ConfigHelpers.CreateConfigDescription(
        "Protects against crashes breaking raft/vehicle initialization causing raft/vehicles to slowly break pieces attached to it. This will make pieces attached to valid raft ZDOs unbreakable from damage, but still breakable with hammer",
        true, true));

    GlassDefaultColor = config.BindUnique(PrefabConfigKey,
      "GlassDefaultColor",
      new Color(0.60f, 0.60f, 0.60f, 0.05f),
      ConfigHelpers.CreateConfigDescription(
        "Set the experimental glass color for your vehicle. This will be used for most glass meshes. This is the default color. Eventually players can customize the color of the glass.",
        true, true));

    EnableLandVehicles = config.BindUnique(PrefabConfigKey, "enableLandVehicles", false,
      ConfigHelpers.CreateConfigDescription(
        "Vehicles land vehicle prefab will be enabled. LandVehicles will be available for all version above V3.0.0",
        true));

    VehicleStaminaHaulingCost = config.BindUnique(PrefabConfigKey,
      "VehicleStaminaHaulingCost",
      5f,
      ConfigHelpers.CreateConfigDescription(
        "The cost per 1 meter of hauling a vehicle. This cost is on incurred if the vehicle is being pulled towards the player. When stamina runs out, the player is damaged by this amount until they release the vehicle.",
        true, false, new AcceptableValueRange<float>(0, 10f)));
    VehicleHaulingSnapsOnStaminaZero = config.BindUnique(PrefabConfigKey,
      "VehicleHaulingSnapsOnStaminaZero", false,
      ConfigHelpers.CreateConfigDescription(
        "Instead of allowing the viking to use health. The vehicle hauling line will snap when you have zero stamina doing a single one-time damage.",
        true, false));

    ExperimentalTreadScaleX = config.BindUnique(PrefabConfigKey,
      "Experimental_TreadScaleX", 1f,
      ConfigHelpers.CreateConfigDescription(
        "Set the tank per tread piece X scale (width). This will make the treads larger or smaller allowing more/less grip.",
        true, false, new AcceptableValueRange<float>(0.5f, 5f)));

    AdminsCanOnlyBuildRaft = config.BindUnique("Server config",
      "AdminsCanOnlyBuildRaft", false,
      ConfigHelpers.CreateConfigDescription(
        "ValheimRAFT hammer menu pieces are registered as disabled unless the user is an Admin, allowing only admins to create rafts. This will update automatically make sure to un-equip the hammer to see it apply (if your remove yourself as admin). Server / client does not need to restart",
        true, true));

    AllowExperimentalPrefabs = config.BindUnique(PrefabConfigKey,
      "AllowExperimentalPrefabs", false,
      ConfigHelpers.CreateConfigDescription(
        "Allows >=v2.0.0 experimental prefabs such as Iron variants of slabs, hulls, and ribs. They do not look great so they are disabled by default",
        true, false));


    Graphics_AllowSailsFadeInFog = config.BindUnique("Graphics", "Sails Fade In Fog",
      false,
      "Allow sails to fade in fog using mist alpha dithering. Disabled by default because render queue 2999 blends with Mistlands fog natively.");


    MakeAllPiecesWaterProof = config.BindUnique<bool>("Server config",
      "MakeAllPiecesWaterProof", true, ConfigHelpers.CreateConfigDescription(
        "Makes it so all building pieces (walls, floors, etc) on the ship don't take rain damage.",
        true
      ));

    const string customSettingMessage =
      "This is just a default. Any vehicle can be configured directly via config menu.";


    VehicleLandMaxTreadWidth = config.BindUnique(PrefabConfigKey,
      "LandVehicle Max Tread Width",
      8,
      ConfigHelpers.CreateConfigDescription(
        $"Max width the treads can expand to. Lower values will let you make motor bikes. This affects all vehicles. {customSettingMessage}",
        true, false, new AcceptableValueRange<int>(1, 20)));

    VehicleLandMaxTreadLength = config.BindUnique(PrefabConfigKey,
      "LandVehicle Max Tread Length",
      20,
      ConfigHelpers.CreateConfigDescription(
        $"Max length the treads can expand to. {customSettingMessage}", true, false,
        new AcceptableValueRange<int>(4, 100)));

    VehicleDockPositionChangeSpeed = config.BindUnique(PrefabConfigKey,
      "VehicleDockPositionChangeSpeed",
      1f,
      ConfigHelpers.CreateConfigDescription(
        $"Dock position change speed. Higher values will make the vehicle move faster but could cause physics problems.",
        true, false, new AcceptableValueRange<float>(0.001f, 100f)));

    VehicleDockVerticalHeight = config.BindUnique(PrefabConfigKey,
      "VehicleDockVerticalHeight",
      200f,
      ConfigHelpers.CreateConfigDescription(
        $"MaxTowing height where a landvehicle can be grabbed/towed by a ship or flying ship. This is cast from the vehicle's upper most bounds and continues directly upwards without any rotation.",
        true, false, new AcceptableValueRange<float>(50f, 2000f)));
    VehicleDockSphericalRadius = config.BindUnique(PrefabConfigKey,
      "VehicleDockSphericalRadius",
      20f,
      ConfigHelpers.CreateConfigDescription(
        $"MaxTowing radius where a landvehicle can be grabbed/towed by a ship or flying ship. Spheres are significantly less accurate so a higher value could result in accidental matches with wrong vehicle",
        true, false, new AcceptableValueRange<float>(1f, 50f)));


    VehicleLandMaxTreadWidth.SettingChanged += (sender, args) => VehicleManager.UpdateAllLandMovementControllers();
    VehicleLandMaxTreadLength.SettingChanged += (sender, args) => VehicleManager.UpdateAllLandMovementControllers();

    AllowExperimentalPrefabs.SettingChanged +=
      ExperimentalPrefabRegistry.OnExperimentalPrefabSettingsChange;

    ExperimentalTreadScaleX.SettingChanged += (sender, args) => VehicleManager.UpdateAllLandMovementControllers();
    VehicleStaminaHaulingCost.SettingChanged += (_, __) =>
    {
      VehicleMovementController.staminaHaulCost = VehicleStaminaHaulingCost.Value;
    };
    VehicleHaulingSnapsOnStaminaZero.SettingChanged += (_, __) =>
    {
      VehicleMovementController.ShouldHaulingLineSnapOnZeroStamina = VehicleHaulingSnapsOnStaminaZero.Value;
    };
    EnableLandVehicles.SettingChanged +=
      (_, __) => UpdatePrefabEnabled(PrefabNames.LandVehicle, EnableLandVehicles.Value);
  }
}