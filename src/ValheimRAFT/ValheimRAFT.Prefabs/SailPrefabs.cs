using Jotunn;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Prefabs.Registry;

/**
 * example registry of a prefab
 */
public class SailPrefabs : RegisterPrefab<SailPrefabs>
{
  public override void OnRegister()
  {
    TryRegister(RegisterRaftMast);
    TryRegister(RegisterKarveMast);
    TryRegister(RegisterVikingMast);
    TryRegister(RegisterDrakkalMast);
    TryRegister(RegisterCustomSail);
    TryRegister(() => RegisterCustomSailCreator(3));
    TryRegister(() => RegisterCustomSailCreator(4));
  }

  public const string ValheimSailName = "Karve_Sail";

  public static bool IsSail(string objName)
  {
    return objName.StartsWith(PrefabNames.Tier1RaftMastName) &&
           objName.StartsWith(PrefabNames
             .Tier1CustomSailName) ||
           objName.StartsWith(PrefabNames.Tier2RaftMastName) ||
           objName.StartsWith(PrefabNames.Tier3RaftMastName) ||
           objName.StartsWith(PrefabNames.Tier4RaftMastName);
  }

  private void RegisterVikingMast()
  {
    var vikingShip = LoadValheimAssets.vikingShipPrefab.GetComponent<Ship>();
    var vikingShipMast = vikingShip.m_mastObject;
    var vikingShipMastPrefab =
      PrefabManager.Instance.CreateClonedPrefab(PrefabNames.Tier3RaftMastName,
        vikingShipMast);
    var vikingShipMastPrefabPiece = vikingShipMastPrefab.AddComponent<Piece>();

    // The connector is off by a bit, translating downwards should help but it doesn't work for the vikingmast
    vikingShipMastPrefabPiece.transform.localScale = new Vector3(2f, 2f, 2f);
    vikingShipMastPrefab.transform.localPosition = new Vector3(0, -1, 0);
    vikingShipMastPrefabPiece.m_name = "$mb_vikingship_mast";
    vikingShipMastPrefabPiece.m_description = GetTieredSailAreaText(3);
    vikingShipMastPrefabPiece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;

    PrefabRegistryHelpers.AddNetViewWithPersistence(vikingShipMastPrefab);

    var vikingShipMastComponent =
      vikingShipMastPrefab.AddComponent<MastComponent>();
    vikingShipMastComponent.m_sailObject =
      vikingShipMastPrefab.transform.Find(ValheimSailName).gameObject;

    vikingShipMastComponent.m_sailCloth =
      vikingShipMastComponent.m_sailObject.GetComponentInChildren<MagicaCloth2.MagicaCloth>();
    vikingShipMastComponent.ConfigureVanillaSail(vikingShip);
    vikingShipMastComponent.m_allowSailRotation = true;
    vikingShipMastComponent.m_allowSailShrinking = true;

    // shipCollider
    PrefabRegistryHelpers.AddSnapPoint("$hud_snappoint_bottom",
      vikingShipMastPrefab);

    // Set wear and tear can be abstracted
    PrefabRegistryHelpers.SetWearNTear(vikingShipMastPrefab, 3);

    PrefabRegistryHelpers.FixRopes(vikingShipMastPrefab);
    PrefabRegistryHelpers.FixCollisionLayers(vikingShipMastPrefab);

    PrefabRegistryController.AddPiece(new CustomPiece(vikingShipMastPrefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
          .VikingMast),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
        Enabled = true,
        Requirements =
        [
          new RequirementConfig
          {
            Amount = 10,
            Item = "FineWood",
            Recover = true
          },
          new RequirementConfig
          {
            Amount = 2,
            Item = "RoundLog",
            Recover = true
          },
          new RequirementConfig
          {
            Amount = 6,
            Item = "WolfPelt",
            Recover = true
          }
        ]
      }));
  }

  private void RegisterDrakkalMast()
  {
    var drakkar = LoadValheimAssets.drakkarPrefab.GetComponent<Ship>();
    var drakkalMast = drakkar.m_mastObject;

    var prefab =
      PrefabManager.Instance.CreateClonedPrefab(PrefabNames.Tier4RaftMastName,
        drakkalMast);
    var vikingShipMastPrefabPiece = prefab.AddComponent<Piece>();

    vikingShipMastPrefabPiece.transform.localScale = new Vector3(1, 1, 1);
    vikingShipMastPrefabPiece.m_name = "$valheim_vehicles_drakkalship_mast";
    vikingShipMastPrefabPiece.m_description = GetTieredSailAreaText(4);
    vikingShipMastPrefabPiece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var mastComponent = prefab.AddComponent<MastComponent>();
    mastComponent.ConfigureVanillaSail(drakkar);
    mastComponent.m_allowSailRotation = true;
    mastComponent.m_allowSailShrinking = true;

    // shipCollider
    PrefabRegistryHelpers.AddSnapPoint("$hud_snappoint_bottom", prefab);

    // Set wear and tear can be abstracted
    PrefabRegistryHelpers.SetWearNTear(prefab, 3);

    PrefabRegistryHelpers.FixRopes(prefab);
    PrefabRegistryHelpers.FixCollisionLayers(prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
        .VikingMast),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
      Enabled = true,
      Requirements =
      [
        new RequirementConfig
        {
          Amount = 20,
          Item = "YggdrasilWood",
          Recover = true
        },
        new RequirementConfig
        {
          Amount = 20,
          Item = "LinenThread",
          Recover = true
        }
      ]
    }));
  }


  private void RegisterCustomSail()
  {
    var prefab =
      PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.Tier1CustomSailName,
        LoadValheimVehicleAssets.CustomSail);

    var mbSailPrefabPiece =
      prefab.AddComponent<Piece>();

    mbSailPrefabPiece.m_name =
      "$mb_sail";

    mbSailPrefabPiece.m_description =
      "$mb_sail_desc";

    mbSailPrefabPiece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;

    PrefabRegistryHelpers.AddNetViewWithPersistence(
      prefab);

    /*
     * Mast first because SailComponent.Awake() needs it.
     */
    var mast =
      prefab.GetOrAddComponent<MastComponent>();

    mast.m_sailObject = prefab;
    mast.m_allowSailRotation = false;
    mast.m_allowSailShrinking = true;

    /*
     * SailComponent.Awake() can now safely initialize both MagicaCloth
     * and MastComponent linkage.
     */
    var sail =
      prefab.GetOrAddComponent<SailComponent>();

    mast.m_sailCloth =
      sail.m_sailCloth;

    PrefabRegistryHelpers.SetWearNTear(
      prefab,
      1);

    PrefabRegistryHelpers.FixSnapPoints(
      prefab);

    PrefabManager.Instance.AddPrefab(
      prefab);

    SailCreatorComponent.sailPrefab =
      PrefabManager.Instance.GetPrefab(
        PrefabNames.Tier1CustomSailName);
  }

  /**
   * this allows for registering N types of sails. Maybe in the future there will be more vertices supported
   */
  private void RegisterCustomSailCreator(int sailCount)
  {
    if (sailCount is not (3 or 4))
    {
      Logger.LogError(
        $"Attempted to register a sail that is not of type 3 or 4. Got {sailCount}");
      return;
    }

    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab($"{PrefabNames.SailCreator}_{sailCount}", false);
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");

    var piece = prefab.AddComponent<Piece>();
    var pieceName = sailCount == 3 ? "$mb_sail" : $"$mb_sail_{sailCount}";
    piece.m_name = pieceName;
    piece.m_description = $"$mb_sail_{sailCount}_desc";
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = false; // rotating causes weird behaviors for the points.

    var sailCreatorComponent = prefab.AddComponent<SailCreatorComponent>();
    sailCreatorComponent.m_sailSize = sailCount;

    var mesh = prefab.GetComponent<MeshRenderer>();

    if (!RuntimeEnv.IsHeadlessServer())
    {
      var material = new Material(LoadValheimAssets.CustomPieceShader)
      {
        color = Color.green
      };
      mesh.material = material;
      mesh.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
    }

    var sailIcon = sailCount == 3
      ? LoadValheimVehicleAssets.VehicleSprites.GetSprite("customsail_tri")
      : LoadValheimVehicleAssets.VehicleSprites.GetSprite("customsail");

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Description = $"$mb_sail_{sailCount}_desc",
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
      Enabled = true,
      Icon = sailIcon
    }));
  }

  public static string GetTieredSailAreaText(int tier)
  {
    var description = tier switch
    {
      1 =>
        $"$mb_raft_mast_desc\n$mb_raft_mast_generic_wind_desc [<color=yellow><b>{PropulsionConfig.SailTier1Area.Value}</b></color>]",
      2 =>
        $"$mb_karve_mast_desc\n$mb_raft_mast_generic_wind_desc [<color=yellow><b>{PropulsionConfig.SailTier2Area.Value}</b></color>]",
      3 =>
        $"$mb_vikingship_mast_desc\n$mb_raft_mast_generic_wind_desc [<color=yellow><b>{PropulsionConfig.SailTier3Area.Value}</b></color>]",
      4 =>
        $"$valheim_vehicles_drakkalship_mast_desc\n$mb_raft_mast_generic_wind_desc [<color=yellow><b>{PropulsionConfig.SailTier4Area.Value}</b></color>]",
      _ => ""
    };

    return description;
  }

  private void RegisterRaftMast()
  {
    var mbRaftMastPrefab =
      PrefabManager.Instance.CreateClonedPrefab(PrefabNames.Tier1RaftMastName,
        LoadValheimAssets.raftMast);

    var mbRaftMastPrefabPiece = mbRaftMastPrefab.AddComponent<Piece>();
    mbRaftMastPrefabPiece.m_name = "$mb_raft_mast";
    mbRaftMastPrefabPiece.m_description = "$mb_raft_mast_desc";
    mbRaftMastPrefabPiece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;

    PrefabRegistryHelpers.AddNetViewWithPersistence(mbRaftMastPrefab);

    var mastComponent = mbRaftMastPrefab.AddComponent<MastComponent>();
    mastComponent.m_allowSailRotation = true;
    mastComponent.m_allowSailShrinking = true;
    mastComponent.ConfigureVanillaSail(LoadValheimAssets.vanillaRaftPrefab.GetComponent<Ship>());

    PrefabRegistryHelpers.SetWearNTear(mbRaftMastPrefab);

    PrefabRegistryHelpers.AddSnapPoint("$hud_snappoint_bottom",
      mbRaftMastPrefab);

    PrefabRegistryHelpers.FixRopes(mbRaftMastPrefab);
    PrefabRegistryHelpers.FixCollisionLayers(mbRaftMastPrefab);
    PrefabRegistryController.AddPiece(new CustomPiece(mbRaftMastPrefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Description =
          GetTieredSailAreaText(1),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite("raftmast"),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
        Enabled = true,
        Requirements =
        [
          new RequirementConfig
          {
            Amount = 10,
            Item = "Wood",
            Recover = true
          },
          new RequirementConfig
          {
            Amount = 6,
            Item = "DeerHide",
            Recover = true
          }
        ]
      }));
  }

  public void RegisterKarveMast()
  {
    var karve = PrefabManager.Instance.GetPrefab("Karve");
    var karveShip = karve.GetComponent<Ship>();
    var karveMast = karveShip.m_mastObject;
    var mbKarveMastPrefab =
      PrefabManager.Instance.CreateClonedPrefab(PrefabNames.Tier2RaftMastName,
        karveMast);

    var mbKarveMastPiece = mbKarveMastPrefab.AddComponent<Piece>();
    mbKarveMastPiece.m_name = "$mb_karve_mast";
    mbKarveMastPiece.m_description = "$mb_karve_mast_desc";
    mbKarveMastPiece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;

    // PrefabRegistryHelpers.AddBoundsToAllChildren(mbKarveMastPrefab, mbKarveMastPrefab);
    PrefabRegistryHelpers.AddNetViewWithPersistence(mbKarveMastPrefab);

    // tweak the mast
    var mast = mbKarveMastPrefab.AddComponent<MastComponent>();
    mast.ConfigureVanillaSail(karveShip);
    mast.m_allowSailShrinking = true;
    mast.m_allowSailRotation = true;

    // Abstract wnt for masts
    PrefabRegistryHelpers.SetWearNTear(mbKarveMastPrefab, 2);

    PrefabRegistryHelpers.AddSnapPoint("$hud_snappoint_bottom",
      mbKarveMastPrefab);

    PrefabRegistryHelpers.FixRopes(mbKarveMastPrefab);
    PrefabRegistryHelpers.FixCollisionLayers(mbKarveMastPrefab);

    PrefabRegistryController.AddPiece(new CustomPiece(mbKarveMastPrefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Description = GetTieredSailAreaText(2),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite("karvemast"),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Propulsion),
        Enabled = true,
        Requirements = new RequirementConfig[3]
        {
          new()
          {
            Amount = 10,
            Item = "FineWood",
            Recover = true
          },
          new()
          {
            Amount = 2,
            Item = "RoundLog",
            Recover = true
          },
          new()
          {
            Amount = 6,
            Item = "TrollHide",
            Recover = true
          }
        }
      }));
  }
}