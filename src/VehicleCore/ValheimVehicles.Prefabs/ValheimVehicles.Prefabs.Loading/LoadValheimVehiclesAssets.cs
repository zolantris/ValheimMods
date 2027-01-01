using Jotunn;
using TMPro;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Validation;
using Zolantris.ModUtils;

namespace ValheimVehicles.Prefabs;

/// <summary>
/// Loads all ValheimVehicles assets. All assets are strings with their type. `.material` or `.shader` or `.prefab` are optional
/// </summary>
public class LoadValheimVehicleAssets : ILoadAssets
{
  // CustomSail
  [SkipValidation] public static GameObject CustomSail = null!;

  public static TMP_FontAsset LiberationSansFontAsset = null!;

  public static Material DoubleSidedTransparentMat = null!;
  public static Material DebugLineMat = null!;

  public static GameObject VehicleHammer = null!;

  public static Material TransparentDepthMaskMaterial = null!;
  public static Material? UnderwaterShellMaterial;
  public static Material? WaterMaskDepthRestoreMaterial;
  public static Material? UnderwaterCameraEffectMaterial;
  public static Material? WaterUndersideMaterial;
  public static Material WaterHeightMaterial = null!;
  public static Material GlassNautilusNoTint = null!;

  [SkipValidation] public static GameObject ShipAnchorWood = null!;

  // mechanisms/energy
  public static GameObject Mechanism_Swivel = null!;

  // public static GameObject Mechanism_PowerSource_Coal = null!;
  [SkipValidation] public static GameObject Mechanism_Power_Source_Eitr = null!;
  [SkipValidation] public static GameObject Mechanism_Power_Storage_Eitr = null!;
  public static GameObject Mechanism_Power_Activator_Plate = null!;
  [SkipValidation] public static GameObject? Mechanism_Power_Shield_Generator;
  [SkipValidation] public static GameObject? Mechanism_Power_Shield_Emitter_Dome;
  [SkipValidation] public static GameObject? Mechanism_Power_Shield_Emitter_4x4;
  [SkipValidation] public static GameObject? Mechanism_Power_Shield_Emitter_8x8;
  [SkipValidation] public static GameObject? Mechanism_Power_Shield_Emitter_Custom;
  [SkipValidation] public static GameObject? Item_Power_Shield_Remote;
  [SkipValidation] public static Material? PowerShieldMaterial;

  // hull
  [SkipValidation] public static GameObject ShipHullWoodAsset = null!;
  [SkipValidation] public static GameObject ShipHullIronAsset = null!;

  public static GameObject RamStakeWood1X2 = null!;
  public static GameObject RamStakeWood2X4 = null!;
  public static GameObject RamStakeIron1X2 = null!;
  public static GameObject RamStakeIron2X4 = null!;

  public static GameObject RamBladeTop = null!;
  public static GameObject RamBladeBottom = null!;
  public static GameObject RamBladeRight = null!;
  public static GameObject RamBladeLeft = null!;

  // ships (like nautilus)
  [SkipValidation] public static GameObject ShipNautilus = null!;

  [SkipValidation] public static GameObject VehicleLand = null!;
  [SkipValidation] public static GameObject VehicleRail = null!;
  [SkipValidation] public static GameObject WheelSingle = null!;
  [SkipValidation] public static GameObject TankTreadsSingle = null!;
  [SkipValidation] public static GameObject? RailThrusterLeft;
  [SkipValidation] public static GameObject? RailThrusterRight;
  public static GameObject? HullFloor4X4IronAsset;
  [SkipValidation] public static GameObject? PylonTower;
  public static GameObject? VehicleStation;
  [SkipValidation] public static GameObject? RailVehicleControls;

  // Eitr storage network prefabs & transfer beam VFX
  [SkipValidation] public static GameObject? StorageSupply;
  [SkipValidation] public static GameObject? StorageDemand;
  [SkipValidation] public static GameObject? StorageBuffer;
  [SkipValidation] public static GameObject? StorageCollector;
  public static Material? EitrTransferBeamMaterial;

  // slabs (act as hulls too)
  [SkipValidation] public static GameObject ShipHullSlab2X2WoodAsset = null!;
  [SkipValidation] public static GameObject ShipHullSlab2X2IronAsset = null!;
  [SkipValidation] public static GameObject ShipHullSlab4X4WoodAsset = null!;
  [SkipValidation] public static GameObject ShipHullSlab4X4IronAsset = null!;

  [SkipValidation] public static GameObject ShipHullWall2X2WoodAsset = null!;
  [SkipValidation] public static GameObject ShipHullWall2X2IronAsset = null!;
  [SkipValidation] public static GameObject ShipHullWall4X4WoodAsset = null!;
  [SkipValidation] public static GameObject ShipHullWall4X4IronAsset = null!;

  // basic rudders/look like oars
  [SkipValidation] public static GameObject ShipRudderBasicAsset = null!;

  // advanced rudders
  [SkipValidation] public static GameObject ShipRudderAdvancedSingleWoodAsset = null!;
  [SkipValidation] public static GameObject ShipRudderAdvancedSingleIronAsset = null!;

  // advanced rudder tails (double rudder like a sub)
  [SkipValidation] public static GameObject ShipRudderAdvancedDoubleWoodAsset = null!;
  [SkipValidation] public static GameObject ShipRudderAdvancedDoubleIronAsset = null!;

  public static GameObject ShipKeelAsset = null!;

  // vehicles
  public static GameObject SteeringWheel = null!;
  [SkipValidation] public static GameObject PlayerHarness = null!;
  [SkipValidation] public static GameObject HarnessMechanism = null!;
  public static GameObject VehicleShipAsset = null!;
  public static GameObject VehiclePiecesAsset = null!;
  public static GameObject Mechanism_Switch = null!;

  [SkipValidation] public static GameObject ShipWindowPortholeWall2x2 = null!;
  [SkipValidation] public static GameObject ShipWindowPortholeWall4x4 = null!;
  [SkipValidation] public static GameObject ShipWindowPortholeWall8x4 = null!;
  [SkipValidation] public static GameObject ShipWindowPortholeWall6x4 = null!;
  [SkipValidation] public static GameObject ShipWindowPortholeFloor4x4 = null!;
  [SkipValidation] public static GameObject ShipWindowPortholeStandalone = null!;

  // hud
  public static GameObject HudAnchor = null!;

  // generic/misc
  public static SpriteAtlas VehicleSprites = null!;

  public static readonly LoadValheimVehicleAssets Instance = new();

  public static GameObject GetGhostContainer(GameObject obj)
  {
    return obj.FindDeepChild(PrefabNames.GhostContainer).gameObject;
  }

  public static Material LightningMaterial = null!;
  [SkipValidation] public static GameObject Mechanism_PowerPylon = null!;

  public static GameObject GetPiecesContainer(GameObject obj)
  {
    return obj.FindDeepChild(PrefabNames.VehiclePiecesContainer).gameObject;
  }

  public static GameObject GetVehicleContainer(GameObject obj)
  {
    return obj.FindDeepChild(PrefabNames.VehicleContainer).gameObject;
  }

  public static AssetBundle _bundle = null!;

  public static string GetShipProwAssetName(string materialVariant,
    PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var sizeName = PrefabNames.GetPrefabSizeVariantName(sizeVariant);
    const string baseName = "hull_prow";
    var assetName = $"{baseName}_{sizeName}_{materialVariant}";
    return assetName;
  }


  /// <summary>
  /// prow type can be either cutter|smooth
  /// </summary>
  /// <returns></returns>
  public static string GetShipProwRibSpecialVariantAssetName(string materialVariant,
    PrefabNames.PrefabSizeVariant sizeVariant, PrefabNames.DirectionVariant? directionVariant, string prefabVariant)
  {
    var sizeName = PrefabNames.GetPrefabSizeVariantName(sizeVariant);
    const string baseName = "hull_rib_prow";

    var assetName = $"{baseName}_{prefabVariant}_{sizeName}";

    if (directionVariant != null)
    {
      var directionName = PrefabNames.GetDirectionName(directionVariant.Value);
      assetName += $"_{directionName}";
    }

    assetName += $"_{materialVariant}";

    return assetName;
  }

  private static AssetBundle? ResolveRaftBundle()
  {
    return AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-raft") ?? _bundle;
  }

  /// <summary>
  /// Loads an asset from the split raft bundle (hulls, masts, etc.), falling back to the core bundle.
  /// If the asset is missing from the raft bundle, the core bundle is tried as a final fallback.
  /// </summary>
  public static T? LoadRaftAsset<T>(string assetName) where T : UnityEngine.Object
  {
    var raftBundle = ResolveRaftBundle();
    T? asset = null;
    if (raftBundle != null) asset = raftBundle.LoadAsset<T>(assetName);
    if (asset == null && _bundle != null && _bundle != raftBundle) asset = _bundle.LoadAsset<T>(assetName);
    return asset;
  }

  public static GameObject GetShipHullProw(string materialVariant,
    PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var assetName = GetShipProwAssetName(materialVariant, sizeVariant);
    var assetNameToLoad = $"{assetName}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }

  public static GameObject GetShipHullRibProwSpecialVariant(string materialVariant,
    PrefabNames.PrefabSizeVariant sizeVariant, PrefabNames.DirectionVariant? directionVariant, string prefabVariant)
  {
    var assetName =
      GetShipProwRibSpecialVariantAssetName(materialVariant, sizeVariant, directionVariant, prefabVariant);
    var assetNameToLoad = $"{assetName}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }

  public static GameObject GetShipHullRibCorner(string hullMaterial, PrefabNames.DirectionVariant? directionVariant,
    PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var assetString = GetShipHullRibCornerAssetName(hullMaterial, directionVariant, sizeVariant);
    var assetNameToLoad = $"{assetString}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }


  public static string GetShipHullCornerFloorAssetName(string materialVariant,
    PrefabNames.DirectionVariant directionVariant, PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var directionName = PrefabNames.GetDirectionName(directionVariant);
    var sizeVariantString = PrefabNames.GetPrefabSizeVariantName(sizeVariant);
    const string baseName = "hull_corner_floor";
    var assetString = $"{baseName}_{sizeVariantString}_{directionName}_{materialVariant}";

    return assetString;
  }

  public static GameObject GetShipHullCornerFloor(string materialVariant,
    PrefabNames.DirectionVariant directionVariant, PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var assetString = GetShipHullCornerFloorAssetName(materialVariant, directionVariant, sizeVariant);
    var assetNameToLoad = $"{assetString}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }

  public static string GetShipHullRibCornerAssetName(string materialVariant,
    PrefabNames.DirectionVariant? directionVariant, PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var sizeVariantName = PrefabNames.GetPrefabSizeVariantName(sizeVariant);
    const string baseName = "hull_rib_corner";

    var assetString = $"{baseName}_{sizeVariantName}";

    if (directionVariant != null)
    {
      var directionName = PrefabNames.GetDirectionName(directionVariant.Value);
      assetString += $"_{directionName}";
    }

    assetString += $"_{materialVariant}";

    return assetString;
  }

  public static string GetShipHullRibAssetName(string materialVariant, PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var sizeVariantName = PrefabNames.GetPrefabSizeVariantName(sizeVariant);
    const string baseName = "hull_rib";

    var assetString = $"{baseName}_{sizeVariantName}_{materialVariant}";
    return assetString;
  }

  public static GameObject GetShipHullRib(string materialVariant, PrefabNames.PrefabSizeVariant sizeVariant)
  {
    var assetString = GetShipHullRibAssetName(materialVariant, sizeVariant);
    var assetNameToLoad = $"{assetString}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }

  public static GameObject GetMastVariant(string mastType)
  {
    PrefabNames.ValidateMastTypeName(mastType);
    const string baseName = "mast";
    var assetNameToLoad = $"{baseName}_{mastType}.prefab";
    return LoadRaftAsset<GameObject>(assetNameToLoad)!;
  }

  /// <summary>
  /// This loads all the assets
  /// </summary>
  /// todo investigate if it's cleaner to do this load within the registration process.
  /// todo this approach retains the asset in memory adding a unnecessary (small) burden to valheim. Possibly swap this out for a dynamic name generator so things do not need to be hardcoded
  /// <param name="assetBundle"></param>
  public void Init(AssetBundle assetBundle)
  {
    _bundle = assetBundle;

    DoubleSidedTransparentMat =
      assetBundle.LoadAsset<Material>(
        "double_sided_transparent.mat");
    DebugLineMat =
      assetBundle.LoadAsset<Material>(
        "debug_line_material.mat");

    WaterHeightMaterial =
      assetBundle.LoadAsset<Material>("WaterHeightMaterial.mat");
    GlassNautilusNoTint =
      assetBundle.LoadAsset<Material>("glass_nautilus_notint.mat");
    TransparentDepthMaskMaterial =
      assetBundle.LoadAsset<Material>("TransparentDepthMask.mat");

    UnderwaterShellMaterial =
      assetBundle.LoadAsset<Material>("UnderwaterShellMaterial.mat");
    if (UnderwaterShellMaterial == null)
    {
      var shellShader = assetBundle.LoadAsset<Shader>("UnderwaterShell.shader");
      if (shellShader != null) UnderwaterShellMaterial = new Material(shellShader);
    }

    if (UnderwaterShellMaterial != null) UnderwaterShellMaterial.enableInstancing = true;

    var depthRestoreShader = assetBundle.LoadAsset<Shader>("WaterMaskDepthRestore.shader");
    if (depthRestoreShader != null)
    {
      WaterMaskDepthRestoreMaterial = new Material(depthRestoreShader);
    }

    var cameraEffectShader = assetBundle.LoadAsset<Shader>("UnderwaterCameraEffect.shader");
    if (cameraEffectShader != null)
    {
      UnderwaterCameraEffectMaterial = new Material(cameraEffectShader);
    }

    EitrTransferBeamMaterial =
      assetBundle.LoadAsset<Material>("M_EitrTransferBeam.mat");
    if (EitrTransferBeamMaterial == null)
    {
      var beamShader = assetBundle.LoadAsset<Shader>("S_EitrTransferBeam.shader");
      if (beamShader != null) EitrTransferBeamMaterial = new Material(beamShader);
    }
    if (EitrTransferBeamMaterial != null)
    {
      EitrTransferBeamMaterial.renderQueue = EitrTransferBeamController.RuntimeBeamRenderQueue;
    }

    StorageSupply = assetBundle.LoadAsset<GameObject>("storage-supply.prefab");
    StorageDemand = assetBundle.LoadAsset<GameObject>("storage-demand.prefab");
    StorageBuffer = assetBundle.LoadAsset<GameObject>("storage-buffer.prefab");
    StorageCollector = assetBundle.LoadAsset<GameObject>("storage-collector.prefab");

    CustomSail = assetBundle.LoadAsset<GameObject>("custom_sail.prefab");

    ShipNautilus = assetBundle.LoadAsset<GameObject>("nautilus.prefab");

    SteeringWheel = assetBundle.LoadAsset<GameObject>("steering_wheel.prefab");
    PlayerHarness = assetBundle.LoadAsset<GameObject>("player_harness.prefab");
    HarnessMechanism = assetBundle.LoadAsset<GameObject>("harness_mechanism.prefab");
    ShipKeelAsset = assetBundle.LoadAsset<GameObject>("keel");
    VehicleShipAsset =
      assetBundle.LoadAsset<GameObject>("vehicle_ship.prefab");
    VehiclePiecesAsset =
      assetBundle.LoadAsset<GameObject>("vehicle_ship_pieces.prefab");

    // hull slabs
    ShipHullSlab2X2WoodAsset =
      assetBundle.LoadAsset<GameObject>("hull_slab_wood_2x2.prefab");
    ShipHullSlab2X2IronAsset =
      assetBundle.LoadAsset<GameObject>("hull_slab_iron_2x2.prefab");
    ShipHullSlab4X4WoodAsset =
      assetBundle.LoadAsset<GameObject>("hull_slab_wood_4x4.prefab");
    ShipHullSlab4X4IronAsset =
      assetBundle.LoadAsset<GameObject>("hull_slab_iron_4x4.prefab");

    ShipHullWall2X2WoodAsset =
      assetBundle.LoadAsset<GameObject>("hull_wall_wood_2x2.prefab");
    ShipHullWall2X2IronAsset =
      assetBundle.LoadAsset<GameObject>("hull_wall_iron_2x2.prefab");
    ShipHullWall4X4WoodAsset =
      assetBundle.LoadAsset<GameObject>("hull_wall_wood_4x4.prefab");
    ShipHullWall4X4IronAsset =
      assetBundle.LoadAsset<GameObject>("hull_wall_iron_4x4.prefab");

    // hull center variants
    ShipHullWoodAsset =
      assetBundle.LoadAsset<GameObject>("hull_center_wood.prefab");
    ShipHullIronAsset =
      assetBundle.LoadAsset<GameObject>("hull_center_iron.prefab");

    // rudder variants
    ShipRudderBasicAsset =
      assetBundle.LoadAsset<GameObject>("rudder_basic.prefab");
    ShipRudderAdvancedSingleWoodAsset =
      assetBundle.LoadAsset<GameObject>(
        "rudder_advanced_single_wood.prefab");
    ShipRudderAdvancedSingleIronAsset = assetBundle.LoadAsset<GameObject>(
      "rudder_advanced_single_iron.prefab");


    ShipRudderAdvancedDoubleWoodAsset =
      assetBundle.LoadAsset<GameObject>(
        "rudder_advanced_double_wood.prefab");

    ShipRudderAdvancedDoubleIronAsset =
      assetBundle.LoadAsset<GameObject>(
        "rudder_advanced_double_iron.prefab");

    HudAnchor = assetBundle.LoadAsset<GameObject>("hud_anchor.prefab");

    VehicleSprites = assetBundle.LoadAsset<SpriteAtlas>(
      "vehicle_icons.spriteatlasv2");

    RamStakeWood1X2 =
      assetBundle.LoadAsset<GameObject>($"ram_stake_{PrefabTiers.Tier1}_1x2");
    RamStakeWood2X4 =
      assetBundle.LoadAsset<GameObject>($"ram_stake_{PrefabTiers.Tier1}_2x4");
    RamStakeIron1X2 =
      assetBundle.LoadAsset<GameObject>($"ram_stake_{PrefabTiers.Tier3}_1x2");
    RamStakeIron2X4 =
      assetBundle.LoadAsset<GameObject>($"ram_stake_{PrefabTiers.Tier3}_2x4");


    ShipWindowPortholeWall2x2 =
      assetBundle.LoadAsset<GameObject>(
        $"hull_wall_window_porthole_iron_2x2.prefab");
    ShipWindowPortholeWall4x4 =
      assetBundle.LoadAsset<GameObject>(
        $"hull_wall_window_porthole_iron_4x4.prefab");
    ShipWindowPortholeWall6x4 =
      assetBundle.LoadAsset<GameObject>(
        $"hull_wall_window_porthole_iron_6x4.prefab");
    ShipWindowPortholeWall8x4 =
      assetBundle.LoadAsset<GameObject>(
        $"hull_wall_window_porthole_iron_8x4.prefab");

    ShipWindowPortholeFloor4x4 =
      assetBundle.LoadAsset<GameObject>(
        $"hull_floor_window_porthole_iron_4x4.prefab");
    ShipWindowPortholeStandalone =
      assetBundle.LoadAsset<GameObject>($"window_porthole_standalone.prefab");

    ShipAnchorWood =
      assetBundle.LoadAsset<GameObject>($"anchor_full_wood.prefab");

    RamBladeTop = assetBundle.LoadAsset<GameObject>(
      "ram_blade_top.prefab");

    RamBladeBottom = assetBundle.LoadAsset<GameObject>(
      "ram_blade_bottom.prefab");

    RamBladeRight = assetBundle.LoadAsset<GameObject>(
      "ram_blade_right.prefab");

    RamBladeLeft = assetBundle.LoadAsset<GameObject>(
      "ram_blade_left.prefab");

    WheelSingle =
      assetBundle.LoadAsset<GameObject>(
        $"wheel_single.prefab");
    TankTreadsSingle = assetBundle.LoadAsset<GameObject>(
      $"shared_tank_tread.prefab");
    VehicleLand =
      assetBundle.LoadAsset<GameObject>(
        $"vehicle_land.prefab");
    VehicleRail =
      assetBundle.LoadAsset<GameObject>(
        $"vehicle_rail.prefab");
    RailThrusterLeft =
      assetBundle.LoadAsset<GameObject>("RailThrusterLeft.prefab") ??
      assetBundle.LoadAsset<GameObject>("RailThrusterLeft");
    RailThrusterRight =
      assetBundle.LoadAsset<GameObject>("RailThrusterRight.prefab") ??
      assetBundle.LoadAsset<GameObject>("RailThrusterRight");
    HullFloor4X4IronAsset =
      assetBundle.LoadAsset<GameObject>("hull_floor_4x4_iron.prefab") ??
      assetBundle.LoadAsset<GameObject>("hull_floor_4x4_iron");
    PylonTower =
      assetBundle.LoadAsset<GameObject>("rail_relay_spire.prefab") ??
      assetBundle.LoadAsset<GameObject>("rail_relay_spire") ??
      assetBundle.LoadAsset<GameObject>("pylon_tower.prefab") ??
      assetBundle.LoadAsset<GameObject>("pylon_tower");
    VehicleStation =
      assetBundle.LoadAsset<GameObject>("vehicle_station.prefab") ??
      assetBundle.LoadAsset<GameObject>("vehicle_station");
    RailVehicleControls =
      assetBundle.LoadAsset<GameObject>("rail_vehicle_controls.prefab") ??
      assetBundle.LoadAsset<GameObject>("rail_vehicle_controls");

    LiberationSansFontAsset = assetBundle.LoadAsset<TMP_FontAsset>("LiberationSans SDF.asset");

    VehicleHammer = assetBundle.LoadAsset<GameObject>("vehicle_hammer.prefab");

    // Mechanism prefabs
    Mechanism_Switch = assetBundle.LoadAsset<GameObject>("mechanism_switch");
    Mechanism_Swivel = assetBundle.LoadAsset<GameObject>("mechanism_swivel.prefab");
    // Mechanism_PowerSource_Coal = assetBundle.LoadAsset<GameObject>("mechanism_power_source_coal.prefab");
    Mechanism_Power_Source_Eitr = assetBundle.LoadAsset<GameObject>("mechanism_power_source_eitr.prefab");
    Mechanism_Power_Storage_Eitr = assetBundle.LoadAsset<GameObject>("mechanism_power_storage_eitr.prefab");
    Mechanism_Power_Activator_Plate = assetBundle.LoadAsset<GameObject>("mechanism_activator_plate.prefab");
    Mechanism_PowerPylon = assetBundle.LoadAsset<GameObject>("mechanism_power_pylon.prefab");

    // Effects Prefabs
    // from Plugin, todo rename the casing problematic asset.
    LightningMaterial = assetBundle.LoadAsset<Material>("lightning_bolt_material_animated_additive.mat");

    RuntimeDebugLineDrawer.DebugRayMaterial = new Material(DebugLineMat);

    ClassValidator.ValidateRequiredNonNullFields<LoadValheimVehicleAssets>();
  }

  /// <summary>
  /// Populates satellite-owned static asset fields from a split per-module AssetBundle.
  /// Safe to call with <c>null</c> or when assets were already loaded from the monolithic fallback bundle.
  /// </summary>
  public void InitModuleBundle(string bundleName, AssetBundle? moduleBundle)
  {
    if (string.IsNullOrWhiteSpace(bundleName) || moduleBundle == null)
    {
      return;
    }

    switch (bundleName.Trim().ToLowerInvariant())
    {
      case "valheim-vehicles-raft":
        CustomSail = moduleBundle.LoadAsset<GameObject>("custom_sail.prefab") ?? CustomSail;
        ShipAnchorWood = moduleBundle.LoadAsset<GameObject>("anchor_full_wood.prefab") ?? ShipAnchorWood;
        ShipHullSlab2X2WoodAsset = moduleBundle.LoadAsset<GameObject>("hull_slab_wood_2x2.prefab") ?? ShipHullSlab2X2WoodAsset;
        ShipHullSlab2X2IronAsset = moduleBundle.LoadAsset<GameObject>("hull_slab_iron_2x2.prefab") ?? ShipHullSlab2X2IronAsset;
        ShipHullSlab4X4WoodAsset = moduleBundle.LoadAsset<GameObject>("hull_slab_wood_4x4.prefab") ?? ShipHullSlab4X4WoodAsset;
        ShipHullSlab4X4IronAsset = moduleBundle.LoadAsset<GameObject>("hull_slab_iron_4x4.prefab") ?? ShipHullSlab4X4IronAsset;
        ShipHullWall2X2WoodAsset = moduleBundle.LoadAsset<GameObject>("hull_wall_wood_2x2.prefab") ?? ShipHullWall2X2WoodAsset;
        ShipHullWall2X2IronAsset = moduleBundle.LoadAsset<GameObject>("hull_wall_iron_2x2.prefab") ?? ShipHullWall2X2IronAsset;
        ShipHullWall4X4WoodAsset = moduleBundle.LoadAsset<GameObject>("hull_wall_wood_4x4.prefab") ?? ShipHullWall4X4WoodAsset;
        ShipHullWall4X4IronAsset = moduleBundle.LoadAsset<GameObject>("hull_wall_iron_4x4.prefab") ?? ShipHullWall4X4IronAsset;
        ShipHullWoodAsset = moduleBundle.LoadAsset<GameObject>("hull_center_wood.prefab") ?? ShipHullWoodAsset;
        ShipHullIronAsset = moduleBundle.LoadAsset<GameObject>("hull_center_iron.prefab") ?? ShipHullIronAsset;
        ShipRudderBasicAsset = moduleBundle.LoadAsset<GameObject>("rudder_basic.prefab") ?? ShipRudderBasicAsset;
        ShipRudderAdvancedSingleWoodAsset = moduleBundle.LoadAsset<GameObject>("rudder_advanced_single_wood.prefab") ?? ShipRudderAdvancedSingleWoodAsset;
        ShipRudderAdvancedSingleIronAsset = moduleBundle.LoadAsset<GameObject>("rudder_advanced_single_iron.prefab") ?? ShipRudderAdvancedSingleIronAsset;
        ShipRudderAdvancedDoubleWoodAsset = moduleBundle.LoadAsset<GameObject>("rudder_advanced_double_wood.prefab") ?? ShipRudderAdvancedDoubleWoodAsset;
        ShipRudderAdvancedDoubleIronAsset = moduleBundle.LoadAsset<GameObject>("rudder_advanced_double_iron.prefab") ?? ShipRudderAdvancedDoubleIronAsset;
        ShipWindowPortholeWall2x2 = moduleBundle.LoadAsset<GameObject>("hull_wall_window_porthole_iron_2x2.prefab") ?? ShipWindowPortholeWall2x2;
        ShipWindowPortholeWall4x4 = moduleBundle.LoadAsset<GameObject>("hull_wall_window_porthole_iron_4x4.prefab") ?? ShipWindowPortholeWall4x4;
        ShipWindowPortholeWall6x4 = moduleBundle.LoadAsset<GameObject>("hull_wall_window_porthole_iron_6x4.prefab") ?? ShipWindowPortholeWall6x4;
        ShipWindowPortholeWall8x4 = moduleBundle.LoadAsset<GameObject>("hull_wall_window_porthole_iron_8x4.prefab") ?? ShipWindowPortholeWall8x4;
        ShipWindowPortholeFloor4x4 = moduleBundle.LoadAsset<GameObject>("hull_floor_window_porthole_iron_4x4.prefab") ?? ShipWindowPortholeFloor4x4;
        ShipWindowPortholeStandalone = moduleBundle.LoadAsset<GameObject>("window_porthole_standalone.prefab") ?? ShipWindowPortholeStandalone;
        break;
      case "valheim-vehicles-land":
        WheelSingle = moduleBundle.LoadAsset<GameObject>("wheel_single.prefab") ?? WheelSingle;
        TankTreadsSingle = moduleBundle.LoadAsset<GameObject>("shared_tank_tread.prefab") ?? TankTreadsSingle;
        VehicleLand = moduleBundle.LoadAsset<GameObject>("vehicle_land.prefab") ?? VehicleLand;
        break;
      case "valheim-vehicles-logistics":
        StorageSupply = moduleBundle.LoadAsset<GameObject>("storage-supply.prefab") ?? StorageSupply;
        StorageDemand = moduleBundle.LoadAsset<GameObject>("storage-demand.prefab") ?? StorageDemand;
        StorageBuffer = moduleBundle.LoadAsset<GameObject>("storage-buffer.prefab") ?? StorageBuffer;
        StorageCollector = moduleBundle.LoadAsset<GameObject>("storage-collector.prefab") ?? StorageCollector;
        break;
      case "valheim-vehicles-rails":
        VehicleRail = moduleBundle.LoadAsset<GameObject>("vehicle_rail.prefab") ?? VehicleRail;
        RailThrusterLeft = moduleBundle.LoadAsset<GameObject>("RailThrusterLeft.prefab")
          ?? moduleBundle.LoadAsset<GameObject>("RailThrusterLeft")
          ?? RailThrusterLeft;
        RailThrusterRight = moduleBundle.LoadAsset<GameObject>("RailThrusterRight.prefab")
          ?? moduleBundle.LoadAsset<GameObject>("RailThrusterRight")
          ?? RailThrusterRight;
        PylonTower = moduleBundle.LoadAsset<GameObject>("rail_relay_spire.prefab")
          ?? moduleBundle.LoadAsset<GameObject>("rail_relay_spire")
          ?? moduleBundle.LoadAsset<GameObject>("pylon_tower.prefab")
          ?? moduleBundle.LoadAsset<GameObject>("pylon_tower")
          ?? PylonTower;
        RailVehicleControls = moduleBundle.LoadAsset<GameObject>("rail_vehicle_controls.prefab")
          ?? moduleBundle.LoadAsset<GameObject>("rail_vehicle_controls")
          ?? RailVehicleControls;
        break;
      case "valheim-vehicles-tools":
        PlayerHarness = moduleBundle.LoadAsset<GameObject>("player_harness.prefab") ?? PlayerHarness;
        HarnessMechanism = moduleBundle.LoadAsset<GameObject>("harness_mechanism.prefab") ?? HarnessMechanism;
        break;
      case "valheim-vehicles-underwater":
        ShipNautilus = moduleBundle.LoadAsset<GameObject>("nautilus.prefab") ?? ShipNautilus;
        break;
      case "valheim-vehicles-power":
        Mechanism_Power_Source_Eitr = moduleBundle.LoadAsset<GameObject>("mechanism_power_source_eitr.prefab") ?? Mechanism_Power_Source_Eitr;
        Mechanism_Power_Storage_Eitr = moduleBundle.LoadAsset<GameObject>("mechanism_power_storage_eitr.prefab") ?? Mechanism_Power_Storage_Eitr;
        Mechanism_Power_Activator_Plate = moduleBundle.LoadAsset<GameObject>("mechanism_activator_plate.prefab") ?? Mechanism_Power_Activator_Plate;
        Mechanism_PowerPylon = moduleBundle.LoadAsset<GameObject>("mechanism_power_pylon.prefab") ?? Mechanism_PowerPylon;
        Mechanism_Power_Shield_Generator = moduleBundle.LoadAsset<GameObject>("mechanism_power_shield_generator.prefab") ?? Mechanism_Power_Shield_Generator;
        Mechanism_Power_Shield_Emitter_Dome = moduleBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_dome.prefab") ?? Mechanism_Power_Shield_Emitter_Dome;
        Mechanism_Power_Shield_Emitter_4x4 = moduleBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_4x4.prefab") ?? Mechanism_Power_Shield_Emitter_4x4;
        Mechanism_Power_Shield_Emitter_8x8 = moduleBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_8x8.prefab") ?? Mechanism_Power_Shield_Emitter_8x8;
        Mechanism_Power_Shield_Emitter_Custom = moduleBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_custom.prefab") ?? Mechanism_Power_Shield_Emitter_Custom;
        Item_Power_Shield_Remote = moduleBundle.LoadAsset<GameObject>("item_power_shield_remote.prefab") ?? Item_Power_Shield_Remote;
        PowerShieldMaterial = moduleBundle.LoadAsset<Material>("M_PowerShield.mat") ?? PowerShieldMaterial;
        EitrTransferBeamMaterial = moduleBundle.LoadAsset<Material>("M_EitrTransferBeam.mat") ?? EitrTransferBeamMaterial;
        if (EitrTransferBeamMaterial != null)
        {
          EitrTransferBeamMaterial.renderQueue = EitrTransferBeamController.RuntimeBeamRenderQueue;
        }
        break;
    }
  }

  public void InitShaders(AssetBundle? shaderBundle)
  {
    if (shaderBundle == null) return;

    var shellShader = shaderBundle.LoadAsset<Shader>("UnderwaterShell.shader");
    if (shellShader != null)
    {
      UnderwaterShellMaterial = new Material(shellShader)
      {
        enableInstancing = true
      };
    }

    var depthRestoreShader = shaderBundle.LoadAsset<Shader>("WaterMaskDepthRestore.shader");
    if (depthRestoreShader != null)
    {
      WaterMaskDepthRestoreMaterial = new Material(depthRestoreShader);
    }

    var cameraEffectShader = shaderBundle.LoadAsset<Shader>("UnderwaterCameraEffect.shader");
    if (cameraEffectShader != null)
    {
      UnderwaterCameraEffectMaterial = new Material(cameraEffectShader);
    }

    var waterUndersideShader = shaderBundle.LoadAsset<Shader>("WaterUnderside.shader");
    if (waterUndersideShader != null)
    {
      WaterUndersideMaterial = new Material(waterUndersideShader);
    }

    var powerShieldShader = shaderBundle.LoadAsset<Shader>("S_PowerShield.shader");
    if (powerShieldShader != null && PowerShieldMaterial == null)
    {
      PowerShieldMaterial = new Material(powerShieldShader);
    }
  }
}