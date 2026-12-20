#region

  using System.Collections.Generic;
  using System.Diagnostics.CodeAnalysis;
  using Jotunn.Configs;
  using Jotunn.Entities;
  using Jotunn.Managers;
  using UnityEngine;
  using ValheimVehicles.Components;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Integrations.RailSystem;
  using ValheimVehicles.Services;
  using ValheimVehicles.SharedScripts;
  using ValheimVehicles.SharedScripts.Helpers;
  using ValheimVehicles.SharedScripts.RailSystem;
  using Zolantris.Shared;
  using Object = UnityEngine.Object;

#endregion

  namespace ValheimVehicles.Prefabs.Registry;

  /**
   * example registry of a prefab
   */
  public class VehiclePrefabs : RegisterPrefab<VehiclePrefabs>
  {
    /**
     * todo it's possible this all needs to be done in the Awake method to safely load valheim.
     * Should test this in development build of valheim
     */
    [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn prefab construction and native component wiring adapter.")]
    private static GameObject CreateWaterVehiclePrefab(
      GameObject prefab)
    {
      // top level netview must be passed along to other components from VehicleShip
      PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
      PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(prefab);

      /*
       * ShipControls were a gameObject with a script attached to them. This approach directly attaches the script instead of having the rudder show.
       */

      var vehicleManager = prefab.AddComponent<VehicleManager>();

      // required property otherwise it will match other mods.
      vehicleManager.SetVehicleVariant(VehicleVariant.Water);

      vehicleManager.gameObject.layer = LayerHelpers.CustomRaftLayer;

      // todo fix ship water effects so they do not cause ship materials to break

      var waterEffects =
        Object.Instantiate(LoadValheimAssets.shipWaterEffects, prefab.transform);
      waterEffects.name = PrefabNames.VehicleShipEffects;
      var shipEffects = waterEffects.GetComponent<ShipEffects>();
      var vehicleShipEffects = waterEffects.AddComponent<VehicleShipEffects>();
      VehicleShipEffects.CloneShipEffectsToInstance(vehicleShipEffects,
        shipEffects);
      Object.Destroy(shipEffects);

      vehicleShipEffects.transform.localPosition = new Vector3(0, -2, 0);
      vehicleManager.ShipEffectsObj = vehicleShipEffects.gameObject;
      vehicleManager.ShipEffects = vehicleShipEffects;

      // WearNTear may need to be removed or tweaked
      prefab.AddComponent<WearNTear>();
      var woodWnt = LoadValheimAssets.woodFloorPiece.GetComponent<WearNTear>();
      var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 1, true);
      PrefabRegistryHelpers.SetWearNTearSupport(wnt,
        WearNTear.MaterialType.HardWood);

      // no ash damage
      wnt.m_ashDamageImmune = true;
      wnt.m_ashDamageResist = true;
      // no fire damage
      wnt.m_burnable = false;
      wnt.m_onDestroyed += woodWnt.m_onDestroyed;
      // triggerPrivateArea will damage enemies/pieces when within it
      wnt.m_triggerPrivateArea = true;

      wnt.m_supports = true;
      wnt.m_support = 2000f;
      wnt.m_noSupportWear = true;
      wnt.m_noRoofWear = true;
      wnt.enabled = false;

      return prefab;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn prefab registration adapter.")]
    private static void RegisterWaterVehicleShipPrefab()
    {
      var prefab = PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.WaterVehicleShip,
        LoadValheimVehicleAssets.VehicleShipAsset);
      var waterVehiclePrefab = CreateWaterVehiclePrefab(prefab);
      // top level netview must be passed along to other components from VehicleShip
      PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
      PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(prefab);

      var woodWnt = LoadValheimAssets.woodFloorPiece.GetComponent<WearNTear>();
      var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 1, true);
      PrefabRegistryHelpers.SetWearNTearSupport(wnt,
        WearNTear.MaterialType.HardWood);

      wnt.m_onDestroyed += woodWnt.m_onDestroyed;
      // triggerPrivateArea will damage enemies/pieces when within it
      wnt.m_triggerPrivateArea = true;
      wnt.m_supports = true;
      wnt.m_support = 2000f;
      wnt.m_noSupportWear = true;
      wnt.m_noRoofWear = true;
      wnt.enabled = false;

      /*
       * ShipControls were a gameObject with a script attached to them. This approach directly attaches the script instead of having the rudder show.
       */

      var piece =
        PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.WaterVehicleShip,
          prefab);
      piece.m_waterPiece = true;
      piece.m_noClipping = true;
      piece.m_canRotate = true;

      PrefabRegistryController.AddPiece(new CustomPiece(waterVehiclePrefab, true,
        new PieceConfig
        {
          PieceTable = PrefabRegistryController.GetPieceTableName(),
          Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
          Enabled = true,
          Requirements = GetWaterVehicleRequirements()
        }));
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn prefab registration adapter.")]
    public static void RegisterLandVehiclePrefab()
    {
      var landVehiclePrefab = PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.LandVehicle,
        LoadValheimVehicleAssets.VehicleLand);

      CreateWaterVehiclePrefab(landVehiclePrefab);

      // Must set the vehicle to land mode.
      var vehicleManager = landVehiclePrefab.GetComponent<VehicleManager>();
      vehicleManager.SetVehicleVariant(VehicleVariant.Land);

      var piece =
        PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.LandVehicle,
          landVehiclePrefab);
      piece.m_primaryTarget = false;
      piece.m_randomTarget = true;
      piece.m_targetNonPlayerBuilt = true;
      piece.m_waterPiece = false;
      piece.m_noClipping = true;
      piece.m_canRotate = true;


      PrefabRegistryController.AddPiece(new CustomPiece(landVehiclePrefab, true,
        new PieceConfig
        {
          PieceTable = PrefabRegistryController.GetPieceTableName(),
          Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
          Enabled = PrefabConfig.EnableLandVehicles.Value,
          Requirements = GetLandVehicleRequirements()
        }));
    }

    private static bool _subscribedToRecipeUpdates;

    public static RequirementConfig[] GetWaterVehicleRequirements()
    {
      var option = VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Water,
        PrefabConfig.StartingPiece?.Value,
        PrefabConfig.LandVehicleStartingPiece?.Value,
        PrefabConfig.RailVehicleStartingPiece?.Value);
      return VehicleStarterPieceCore.BuildVehicleRequirements(
        VehicleVariant.Water,
        option,
        PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    }

    public static RequirementConfig[] GetLandVehicleRequirements()
    {
      var option = VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Land,
        PrefabConfig.StartingPiece?.Value,
        PrefabConfig.LandVehicleStartingPiece?.Value,
        PrefabConfig.RailVehicleStartingPiece?.Value);
      return VehicleStarterPieceCore.BuildVehicleRequirements(
        VehicleVariant.Land,
        option,
        PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    }

    public static bool IsRailPieceEnabled()
    {
      return (RailConfig.EnableRailPrefabs?.Value ?? true) &&
             PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.RailVehicle);
    }

    public static RequirementConfig[] GetRailVehicleRequirements()
    {
      var option = VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Rail,
        PrefabConfig.StartingPiece?.Value,
        PrefabConfig.LandVehicleStartingPiece?.Value,
        PrefabConfig.RailVehicleStartingPiece?.Value);
      return VehicleStarterPieceCore.BuildVehicleRequirements(
        VehicleVariant.Rail,
        option,
        PrefabRecipeConfig.GetHullMaterialRecipeConfig,
        PrefabRecipeConfig.GetRequirements(PrefabNames.RailVehicle));
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager recipe update orchestration adapter.")]
    public static void UpdateVehicleRecipes()
    {
      ApplyRequirementsToPiece(PrefabNames.WaterVehicleShip, GetWaterVehicleRequirements());
      ApplyRequirementsToPiece(PrefabNames.LandVehicle, GetLandVehicleRequirements());
      ApplyRequirementsToPiece(PrefabNames.RailVehicle, GetRailVehicleRequirements());
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager enabled-state integration adapter.")]
    public static void OnEnabledChange()
    {
      if (PieceManager.Instance == null) return;
      var piece = PieceManager.Instance.GetPiece(PrefabNames.RailVehicle);
      if (piece?.Piece != null)
      {
        piece.Piece.m_enabled = IsRailPieceEnabled();
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager recipe integration adapter.")]
    public static void UpdateRailVehicleRecipe()
    {
      ApplyRequirementsToPiece(PrefabNames.RailVehicle, GetRailVehicleRequirements());
    }

    [ExcludeFromCodeCoverage(Justification = "Prefab recipe config event adapter.")]
    private static void OnRecipeEnabledChanged(string prefabName, bool _)
    {
      if (prefabName != PrefabNames.RailVehicle) return;
      UpdateRailVehicleRecipe();
      OnEnabledChange();
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Jotunn rail vehicle prefab registration adapter.")]
    private static void RegisterRailPlatform()
    {
      var prefab = PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.RailVehicle,
        LoadValheimVehicleAssets.VehicleRail);

      PrefabRegistryHelpers.AddNetViewWithPersistence(prefab, true);
      PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(prefab);

      var vehicleManager = prefab.GetOrAddComponent<VehicleManager>();
      vehicleManager.SetVehicleVariant(VehicleVariant.Rail);
      vehicleManager.gameObject.layer = LayerHelpers.CustomRaftLayer;

      var rb = prefab.GetComponent<Rigidbody>();
      if (rb != null) rb.isKinematic = true;

      prefab.AddComponent<RailCarMovementDriver>();
      prefab.AddComponent<RailVehicleChassisController>();

      prefab.AddComponent<WearNTear>();
      var woodWnt = LoadValheimAssets.woodFloorPiece != null
        ? LoadValheimAssets.woodFloorPiece.GetComponent<WearNTear>()
        : null;
      var wnt = PrefabRegistryHelpers.SetWearNTear(prefab, 1, true);
      PrefabRegistryHelpers.SetWearNTearSupport(wnt, WearNTear.MaterialType.Iron);
      wnt.m_ashDamageImmune = true;
      wnt.m_ashDamageResist = true;
      wnt.m_burnable = false;
      if (woodWnt != null) wnt.m_onDestroyed += woodWnt.m_onDestroyed;
      wnt.m_triggerPrivateArea = true;
      wnt.m_supports = true;
      wnt.m_support = 2000f;
      wnt.m_noSupportWear = true;
      wnt.m_noRoofWear = true;
      wnt.enabled = false;

      var piece = PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.RailVehicle, prefab);
      piece.m_primaryTarget = false;
      piece.m_randomTarget = true;
      piece.m_targetNonPlayerBuilt = true;
      piece.m_waterPiece = false;
      piece.m_noClipping = true;
      piece.m_canRotate = true;

      var platformEnabled = IsRailPieceEnabled();
      PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailVehicle),
        Enabled = platformEnabled,
        Requirements = GetRailVehicleRequirements()
      }), platformEnabled);
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn PieceManager/ObjectDB integration adapter.")]
    public static void ApplyRequirementsToPiece(string prefabName, RequirementConfig[] requirements)
    {
      if (PieceManager.Instance == null || ObjectDB.instance == null) return;
      var customPiece = PieceManager.Instance.GetPiece(prefabName);
      if (customPiece == null || customPiece.Piece == null) return;

      var resolved = new List<Piece.Requirement>(requirements.Length);
      for (var i = 0; i < requirements.Length; i++)
      {
        var req = requirements[i];
        if (req == null || string.IsNullOrWhiteSpace(req.Item) || req.Amount <= 0) continue;
        var itemPrefab = ObjectDB.instance.GetItemPrefab(req.Item);
        if (itemPrefab == null)
        {
          LoggerProvider.LogWarning($"[VehiclePrefabs] Unable to find item prefab '{req.Item}' while updating recipe for {prefabName}.");
          continue;
        }

        var itemDrop = itemPrefab.GetComponent<ItemDrop>();
        if (itemDrop == null) continue;

        resolved.Add(new Piece.Requirement
        {
          m_resItem = itemDrop,
          m_amount = req.Amount,
          m_amountPerLevel = req.AmountPerLevel,
          m_recover = req.Recover
        });
      }

      customPiece.Piece.m_resources = resolved.ToArray();
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn prefab registry lifecycle adapter.")]
    public override void OnRegister()
    {
      if (!_subscribedToRecipeUpdates)
      {
        _subscribedToRecipeUpdates = true;
        PrefabConfig.OnStartingPieceConfigChanged += UpdateVehicleRecipes;
        PrefabRecipeConfig.OnHullRecipeConfigChanged += UpdateVehicleRecipes;
        PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
      }

      PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.RailVehicle] = new PrefabRegistryHelpers.PieceData
      {
        Name = "$valheim_vehicles_rail_platform",
        Description = "$valheim_vehicles_rail_platform_desc",
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.RailVehicle)
      };

      RegisterWaterVehicleShipPrefab();
      RegisterLandVehiclePrefab();
      RegisterRailPlatform();
    }
  }