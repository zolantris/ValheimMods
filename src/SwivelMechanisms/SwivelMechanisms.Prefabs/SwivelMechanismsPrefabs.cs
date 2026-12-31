using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace SwivelMechanisms.Prefabs;

/// <summary>
/// Registers the <c>ValheimVehicles_Mechanism_Swivel</c> prefab as an extensible
/// <see cref="IPrefabModule"/> using <see cref="PrefabRecipeConfig"/> as the single
/// source of truth for recipe costs and runtime enable/disable toggling.
/// </summary>
public class SwivelMechanismsPrefabs : IPrefabModule
{
  public static readonly SwivelMechanismsPrefabs Instance = new();
  private static bool _recipeListenerRegistered;

  public string ModuleId => "SwivelMechanisms";
  public string ModGuid => SwivelMechanismsPlugin.ModGuid;
  public int LoadOrder => 105;

  internal static void ResetListenerForTests()
  {
    if (_recipeListenerRegistered)
    {
      PrefabRecipeConfig.OnRecipeEnabledChanged -= OnRecipeEnabledChanged;
      _recipeListenerRegistered = false;
    }
  }

  internal static void OnRecipeEnabledChanged(string prefabName, bool _)
  {
    if (prefabName != PrefabNames.SwivelPrefabName) return;
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(prefabName);
    if (piece?.Piece != null)
    {
      var isEnabled = PrefabRecipeConfig.IsRecipeEnabled(prefabName);
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated {prefabName} enabled: {isEnabled}");
    }
  }

  private static GameObject? ResolveSwivelAsset()
  {
    var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-swivels");
    var asset = bundle != null ? bundle.LoadAsset<GameObject>("mechanism_swivel.prefab") : null;
    return asset != null ? asset : LoadValheimVehicleAssets.Mechanism_Swivel;
  }

  private static void RegisterSwivelPrefabPieceData()
  {
    if (PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.SwivelPrefabName))
    {
      return;
    }

    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.SwivelPrefabName, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_swivel",
      Description = "$valheim_vehicles_mechanism_swivel_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.MechanismSwivel)
    });
  }

  /// <summary>
  /// This prefab does not have WearNTear as it would just further complicate the component.
  /// </summary>
  private static void RegisterSwivelComponent()
  {
    var sourceAsset = ResolveSwivelAsset();
    if (sourceAsset == null)
    {
      LoggerProvider.LogError("SwivelMechanismsPrefabs: could not locate mechanism_swivel.prefab in valheim-vehicles-swivels or core bundle.");
      return;
    }

    var prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabNames.SwivelPrefabName, sourceAsset);
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    prefab.AddComponent<SwivelComponentBridge>();
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.SwivelPrefabName, prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
        Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.SwivelPrefabName),
        Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.SwivelPrefabName)
      }));
  }

  public void RegisterPrefabs()
  {
    if (!_recipeListenerRegistered)
    {
      _recipeListenerRegistered = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterSwivelPrefabPieceData();
    RegisterSwivelComponent();
  }
}
