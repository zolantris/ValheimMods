using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Prefabs.Registry;

/// <summary>
/// Registers core vehicle mechanism prefabs (toggle switch).
/// PowerSystem prefabs are registered separately by <c>PowerSystemPrefabs</c>.
/// </summary>
public class MechanismPrefabs : RegisterPrefab<MechanismPrefabs>
{
  private static bool _recipeListenerRegistered;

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
    if (prefabName != PrefabNames.Mechanism_ToggleSwitch) return;
    if (PieceManager.Instance == null) return;
    var piece = PieceManager.Instance.GetPiece(prefabName);
    if (piece?.Piece != null)
    {
      var isEnabled = PrefabRecipeConfig.IsRecipeEnabled(prefabName);
      piece.Piece.m_enabled = isEnabled;
      LoggerProvider.LogMessage($"Updated {prefabName} enabled: {isEnabled}");
    }
  }

  // ToggleSwitch and possibly a register multi-level switches
  private void RegisterToggleSwitch()
  {
    var prefab = PrefabManager.Instance.CreateClonedPrefab(
      PrefabNames.Mechanism_ToggleSwitch,
      LoadValheimVehicleAssets.Mechanism_Switch);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab, AnimatedLeverMechanism.GetSnappointsContainer(prefab));
    PrefabRegistryHelpers.SetWearNTear(prefab);
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    PrefabRegistryHelpers.PieceDataDictionary.Add(PrefabNames.Mechanism_ToggleSwitch, new PrefabRegistryHelpers.PieceData
    {
      Name = "$valheim_vehicles_mechanism_toggle_switch",
      Description = "$valheim_vehicles_mechanism_toggle_switch_desc",
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.MechanismSwitch)
    });

    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.Mechanism_ToggleSwitch, prefab);

    prefab.AddComponent<MechanismSwitch>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Power),
      Enabled = PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.Mechanism_ToggleSwitch),
      Requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_ToggleSwitch)
    }));
  }

  public override void OnRegister()
  {
    if (!_recipeListenerRegistered)
    {
      _recipeListenerRegistered = true;
      PrefabRecipeConfig.OnRecipeEnabledChanged += OnRecipeEnabledChanged;
    }

    RegisterToggleSwitch();
    LoggerProvider.LogInfo($"Registered MechanismPrefabs at: {Time.time}");
  }
}
