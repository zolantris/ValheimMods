// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Enums;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using VehicleLand.Services;

namespace VehicleLand.Prefabs
{
  /// <summary>
  /// Registers the land vehicle prefab and ensures tread/wheel fallback prefabs are wired.
  /// </summary>
  public sealed class LandPrefabs : IPrefabModule
  {
    public const string Id = "VehicleLand";
    public string ModuleId => Id;
    public string ModGuid => VehicleLandPlugin.ModGuid;
    public int LoadOrder => 107;

    public static LandPrefabs Instance { get; } = new LandPrefabs();

    public void RegisterPrefabs() => RegisterLandVehiclePrefab();

    public static void RegisterLandVehiclePrefab()
    {
      LandVehicleService.Instance.EnsureFallbackPrefabs(
        LoadValheimVehicleAssets.TankTreadsSingle,
        LoadValheimVehicleAssets.WheelSingle);

      var landVehiclePrefab = PrefabManager.Instance.CreateClonedPrefab(
        PrefabNames.LandVehicle,
        LoadValheimVehicleAssets.VehicleLand);

      VehiclePrefabs.CreateBaseVehiclePrefab(landVehiclePrefab, VehicleVariant.Land);

      var piece = PrefabRegistryHelpers.AddPieceForPrefab(
        PrefabNames.LandVehicle,
        landVehiclePrefab);
      piece.m_primaryTarget = false;
      piece.m_randomTarget = true;
      piece.m_targetNonPlayerBuilt = true;
      piece.m_waterPiece = false;
      piece.m_noClipping = true;
      piece.m_canRotate = true;

      PrefabRegistryController.AddPiece(new CustomPiece(
        landVehiclePrefab,
        true,
        new PieceConfig
        {
          PieceTable = PrefabRegistryController.GetPieceTableName(),
          Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Vehicles),
          Enabled = PrefabConfig.EnableLandVehicles.Value,
          Requirements = VehiclePrefabs.GetLandVehicleRequirements()
        }));
    }
  }
}
