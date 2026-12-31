// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Prefabs
{
  /// <summary>
  /// Canonical catalog of v6 prefabs that move into modular v7 packages (Section 5).
  /// Preserves exact <c>ValheimVehicles_*</c> prefab names so existing saves stay 100% compatible.
  /// </summary>
  public static class LegacyPrefabCatalogDefaults
  {
    public const string PowerSystemGuid = "zolantris.PowerSystem";
    public const string PowerSystemPackage = "zolantris-PowerSystem";

    public const string RailsGuid = "zolantris.VehicleRails";
    public const string RailsPackage = "zolantris-VehicleRails";

    public const string LogisticsGuid = "zolantris.VehicleLogistics";
    public const string LogisticsPackage = "zolantris-Logistics";

    public const string ToolsGuid = "zolantris.VehicleTools";
    public const string ToolsPackage = "zolantris-VehicleTools";

    public const string UnderwaterGuid = "zolantris.VehicleUnderwater";
    public const string UnderwaterPackage = "zolantris-VehicleUnderwater";

    public const string LandGuid = "zolantris.VehicleLand";
    public const string LandPackage = "zolantris-VehicleLand";

    public const string CannonsGuid = "zolantris.Cannons";
    public const string CannonsPackage = "zolantris-Cannons";

    public const string ValheimRaftGuid = "zolantris.ValheimRAFT";
    public const string ValheimRaftPackage = "zolantris-ValheimRAFT";

    public const string VehicleCoreGuid = "zolantris.VehicleCore";
    public const string VehicleCorePackage = "zolantris-VehicleCore";

    public const string SwivelMechanismsGuid = "zolantris.SwivelMechanisms";
    public const string SwivelMechanismsPackage = "zolantris-SwivelMechanisms";

    private static readonly string[] V4HullInverseBases =
    {
      "hull_rib_wood",
      "hull_rib_iron",
      "hull_bow_center",
      "hull_rib_expander",
      "hull_bow_tri",
      "hull_bow_curved",
      "hull_rib_aft_left",
      "hull_rib_aft_right"
    };

    private static readonly string[] V4HullBaseNames =
    {
      "hull_floor_2x2_wood",
      "hull_floor_2x2_iron",
      "hull_floor_4x4_wood",
      "hull_floor_4x4_iron",
      "hull_wall_2x1_wood",
      "hull_wall_2x1_iron",
      "hull_wall_2x2_iron",
      "hull_wall_4x4_iron",
      "hull_floor_keel_4x2_left_wood",
      "hull_floor_keel_4x2_right_wood",
      "hull_floor_keel_4x2_left_iron",
      "hull_floor_keel_4x2_right_iron",
      "hull_rib_wood",
      "hull_rib_iron",
      "hull_bow_center_wood",
      "hull_bow_center_iron",
      "hull_bow_curved_left_wood",
      "hull_bow_curved_right_wood",
      "hull_bow_curved_left_iron",
      "hull_bow_curved_right_iron",
      "hull_bow_tri_left_wood",
      "hull_bow_tri_right_wood",
      "hull_bow_tri_left_iron",
      "hull_bow_tri_right_iron",
      "hull_rib_aft_center_iron",
      "hull_rib_aft_center_wood",
      "hull_rib_aft_left_wood",
      "hull_rib_aft_right_wood",
      "hull_rib_aft_left_iron",
      "hull_rib_aft_right_iron",
      "hull_rib_expander_left_wood",
      "hull_rib_expander_right_wood",
      "hull_rib_expander_left_iron",
      "hull_rib_expander_right_iron",
      "hull_seal_bow_left_wood",
      "hull_seal_bow_right_wood",
      "hull_seal_bow_left_iron",
      "hull_seal_bow_right_iron",
      "hull_seal_corner_left_wood",
      "hull_seal_corner_right_wood",
      "hull_seal_corner_left_iron",
      "hull_seal_corner_right_iron",
      "hull_seal_expander_left_iron",
      "hull_seal_expander_right_iron",
      "hull_seal_expander_left_wood",
      "hull_seal_expander_right_wood",
      "hull_seal_tri_bow_left_wood",
      "hull_seal_tri_bow_right_wood",
      "hull_seal_tri_bow_left_iron",
      "hull_seal_tri_bow_right_iron",
      "hull_rail_straight_wood",
      "hull_rail_connector_wood",
      "hull_rail_25deg_wood",
      "hull_rail_45deg_wood",
      "hull_rail_corner_wood",
      "hull_rail_prow_corner_left_wood",
      "hull_rail_prow_corner_right_wood",
      "hull_rail_straight_iron",
      "hull_rail_connector_iron",
      "hull_rail_25deg_iron",
      "hull_rail_45deg_iron",
      "hull_rail_corner_iron",
      "hull_rail_prow_corner_left_iron",
      "hull_rail_prow_corner_right_iron"
    };

    private static bool SupportsInverseVariant(string hullName)
    {
      for (var i = 0; i < V4HullInverseBases.Length; i++)
      {
        if (hullName.StartsWith(V4HullInverseBases[i]))
        {
          return true;
        }
      }

      return false;
    }

    public static int RegisterV6MovedPrefabs()
    {
      var entries = new List<LegacyPrefabEntry>
      {
        // PowerSystem (only registered prefabs; Power_Source_Coal is intentionally excluded)
        new LegacyPrefabEntry(PowerPrefabNames.Mechanism_Power_Pylon, PowerPrefabNames.Mechanism_Power_Pylon, PowerSystemGuid, PowerSystemPackage),
        new LegacyPrefabEntry(PowerPrefabNames.Mechanism_Power_Source_Eitr, PowerPrefabNames.Mechanism_Power_Source_Eitr, PowerSystemGuid, PowerSystemPackage),
        new LegacyPrefabEntry(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate, PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate, PowerSystemGuid, PowerSystemPackage),
        new LegacyPrefabEntry(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate, PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate, PowerSystemGuid, PowerSystemPackage),
        new LegacyPrefabEntry(PowerPrefabNames.Mechanism_Power_Storage_Eitr, PowerPrefabNames.Mechanism_Power_Storage_Eitr, PowerSystemGuid, PowerSystemPackage),

        // VehicleRails
        new LegacyPrefabEntry(PrefabNames.RailVehicle, PrefabNames.RailVehicle, RailsGuid, RailsPackage),
        new LegacyPrefabEntry(RailPrefabNames.RailRelaySpire, RailPrefabNames.RailRelaySpire, RailsGuid, RailsPackage),
        new LegacyPrefabEntry(RailPrefabNames.RailController, RailPrefabNames.RailController, RailsGuid, RailsPackage),

        // Logistics
        new LegacyPrefabEntry(LogisticsPrefabNames.SupplyCrate, LogisticsPrefabNames.SupplyCrate, LogisticsGuid, LogisticsPackage),
        new LegacyPrefabEntry(LogisticsPrefabNames.DemandCrate, LogisticsPrefabNames.DemandCrate, LogisticsGuid, LogisticsPackage),
        new LegacyPrefabEntry(LogisticsPrefabNames.BufferCrate, LogisticsPrefabNames.BufferCrate, LogisticsGuid, LogisticsPackage),
        new LegacyPrefabEntry(LogisticsPrefabNames.CollectorCrate, LogisticsPrefabNames.CollectorCrate, LogisticsGuid, LogisticsPackage),

        // VehicleLand
        new LegacyPrefabEntry(PrefabNames.LandVehicle, PrefabNames.LandVehicle, LandGuid, LandPackage),

        // SwivelMechanisms
        new LegacyPrefabEntry(PrefabNames.SwivelPrefabName, PrefabNames.SwivelPrefabName, SwivelMechanismsGuid, SwivelMechanismsPackage),

        // VehicleTools
        new LegacyPrefabEntry(PrefabNames.HarnessMechanism, PrefabNames.HarnessMechanism, ToolsGuid, ToolsPackage),
        new LegacyPrefabEntry(PrefabNames.MBRopeAnchor, PrefabNames.MBRopeAnchor, ToolsGuid, ToolsPackage),
        new LegacyPrefabEntry(PrefabNames.MBRopeLadder, PrefabNames.MBRopeLadder, ToolsGuid, ToolsPackage),

        // VehicleCore (Dock Clamps & Haul Handles unified into DockAttachpoint in VehicleCore)
        new LegacyPrefabEntry(PrefabNames.DockAttachpoint, PrefabNames.DockAttachpoint, VehicleCoreGuid, VehicleCorePackage),
        new LegacyPrefabEntry(PrefabNames.VehicleHaulHandle, PrefabNames.DockAttachpoint, VehicleCoreGuid, VehicleCorePackage),

        // VehicleUnderwater
        new LegacyPrefabEntry(PrefabNames.CustomWaterMaskCreator, PrefabNames.CustomWaterMaskCreator, UnderwaterGuid, UnderwaterPackage),
        new LegacyPrefabEntry(PrefabNames.CustomWaterMask, PrefabNames.CustomWaterMask, UnderwaterGuid, UnderwaterPackage),
        new LegacyPrefabEntry(PrefabNames.CustomWaterMaskCube2x2, PrefabNames.CustomWaterMaskCube2x2, UnderwaterGuid, UnderwaterPackage),
        new LegacyPrefabEntry(PrefabNames.CustomWaterMaskCube4x4, PrefabNames.CustomWaterMaskCube4x4, UnderwaterGuid, UnderwaterPackage),
        new LegacyPrefabEntry(PrefabNames.WaterMaskEditModeToggle, PrefabNames.WaterMaskEditModeToggle, UnderwaterGuid, UnderwaterPackage),
        new LegacyPrefabEntry(PrefabNames.ShipWaterMaskEraser, PrefabNames.ShipWaterMaskEraser, UnderwaterGuid, UnderwaterPackage),

        // Cannons
        new LegacyPrefabEntry(PrefabNames.CannonFixedTier1, PrefabNames.CannonFixedTier1, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.CannonTurretTier1, PrefabNames.CannonTurretTier1, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.CannonHandHeldItem, PrefabNames.CannonHandHeldItem, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.PowderBarrel, PrefabNames.PowderBarrel, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.CannonControlCenter, PrefabNames.CannonControlCenter, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.CannonballSolid, PrefabNames.CannonballSolid, CannonsGuid, CannonsPackage),
        new LegacyPrefabEntry(PrefabNames.CannonballExplosive, PrefabNames.CannonballExplosive, CannonsGuid, CannonsPackage),
#if DEBUG
        new LegacyPrefabEntry(PrefabNames.TelescopeItem, PrefabNames.TelescopeItem, CannonsGuid, CannonsPackage),
#endif

        // ValheimRAFT (peer water add-on; preserved if user runs VehicleCore without ValheimRAFT)
        new LegacyPrefabEntry(PrefabNames.ShipAnchorWood, PrefabNames.ShipAnchorWood, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.BoardingRamp, PrefabNames.BoardingRamp, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.BoardingRampWide, PrefabNames.BoardingRampWide, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.ShipRudderBasic, PrefabNames.ShipRudderBasic, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.ShipRudderAdvancedWood, PrefabNames.ShipRudderAdvancedWood, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.ShipRudderAdvancedIron, PrefabNames.ShipRudderAdvancedIron, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.ShipRudderAdvancedDoubleWood, PrefabNames.ShipRudderAdvancedDoubleWood, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.ShipRudderAdvancedDoubleIron, PrefabNames.ShipRudderAdvancedDoubleIron, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.ONE), PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.ONE), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.TWO), PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.TWO), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.THREE), PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.THREE), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.Tier1RaftMastName, PrefabNames.Tier1RaftMastName, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.Tier2RaftMastName, PrefabNames.Tier2RaftMastName, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.Tier3RaftMastName, PrefabNames.Tier3RaftMastName, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.Tier4RaftMastName, PrefabNames.Tier4RaftMastName, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.Tier1CustomSailName, PrefabNames.Tier1CustomSailName, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry($"{PrefabNames.SailCreator}_3", $"{PrefabNames.SailCreator}_3", ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry($"{PrefabNames.SailCreator}_4", $"{PrefabNames.SailCreator}_4", ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.WindowWallPorthole2x2Prefab, PrefabNames.WindowWallPorthole2x2Prefab, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.WindowWallPorthole4x4Prefab, PrefabNames.WindowWallPorthole4x4Prefab, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.WindowWallPorthole6x4Prefab, PrefabNames.WindowWallPorthole6x4Prefab, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.WindowWallPorthole8x4Prefab, PrefabNames.WindowWallPorthole8x4Prefab, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.WindowFloorPorthole4x4Prefab, PrefabNames.WindowFloorPorthole4x4Prefab, ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetHullWallName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), PrefabNames.GetHullWallName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), ValheimRaftGuid, ValheimRaftPackage),
        new LegacyPrefabEntry(PrefabNames.GetHullWallName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), PrefabNames.GetHullWallName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), ValheimRaftGuid, ValheimRaftPackage),
      };

      for (var i = 0; i < V4HullBaseNames.Length; i++)
      {
        var baseName = V4HullBaseNames[i];
        var prefabName = $"ValheimVehicles_{baseName}";
        entries.Add(new LegacyPrefabEntry(prefabName, prefabName, ValheimRaftGuid, ValheimRaftPackage));
        if (SupportsInverseVariant(baseName))
        {
          var inverseName = $"{prefabName}_inverse";
          entries.Add(new LegacyPrefabEntry(inverseName, inverseName, ValheimRaftGuid, ValheimRaftPackage));
        }
      }

      LegacyPrefabCatalog.RegisterRange(entries);
      return entries.Count;
    }
  }
}
