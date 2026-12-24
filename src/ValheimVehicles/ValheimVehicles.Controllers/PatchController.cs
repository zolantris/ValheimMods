using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Jotunn;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Patches;
using ValheimVehicles.ValheimVehicles.Patches;
using Zolantris.Shared;

namespace ValheimVehicles.Controllers;

public static class PatchController
{
  private const string PlanBuildGuid = "marcopogo.PlanBuild";
  private static Harmony? _harmonyInstance;

  public static readonly Type[] CorePatchTypes =
  {
    typeof(Character_Patch),
    typeof(HarnessFallDamagePatch),
    typeof(CharacterAnimEvent_Patch),
    typeof(Plantable_Patch),
    typeof(Player_Patch),
    typeof(Piece_Patch),
    typeof(Teleport_Patch),
    typeof(WearNTear_Patch),
    typeof(ZNetScene_Patch),
    typeof(ZNetView_Patch),
    typeof(ZSyncTransform_VehiclePatches),
    typeof(GUIManager_Patches),
    typeof(Hud_Patch),
    typeof(MonoUpdaterPatches),
    typeof(EffectsArea_VehiclePatches),
    // object loading optimizations
    typeof(ZNetScene_CreateObjects_Patch),
    // water effects
    typeof(WaterVolume_WaterPatches),
    typeof(GameCamera_WaterPatches),
    typeof(GameCamera_CullingPatches),
    typeof(Character_WaterPatches),
    typeof(Fireplace_WaterPatches),
    typeof(Minimap_VehicleIcons),
    typeof(ZDO_Patch),
#if DEBUG
    typeof(RPCRegistryDebugger_Patches),
    typeof(RailJitterDebugMarkerPatches),
    // TODO Migrate to It's own mod
    typeof(Valheim_GravityMagic_Patches),
    typeof(ZInput_Patches),
#endif
    typeof(RPCManager_Patches),
    typeof(Humanoid_EquipPatch),
    typeof(Container_Patches),
    typeof(ZNet_WorldSession_Patches),
    typeof(Logistics_Patches),
    typeof(RailNetwork_Patches),
    typeof(BuildUi_VehicleCategories_Patch),
    typeof(Vagon_Patch),
    typeof(ShieldGenerator_Patches)
  };

  public static void ApplyCorePatches(Harmony harmonyInstance)
  {
    HarmonyHelper.TryPatchAll(harmonyInstance, CorePatchTypes);
  }

  [ExcludeFromCodeCoverage(Justification = "BepInEx Chainloader and runtime plugin-discovery patch orchestration; core patch registration is tested via CorePatchTypes and ApplyCorePatches.")]
  public static void Apply(string harmonyGuid)
  {
    _harmonyInstance = new Harmony(harmonyGuid);

    ApplyCorePatches(_harmonyInstance);

    if (PatchConfig.MineRockPatch.Value)
    {
      HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(MineRock_Patches));
    }


    TryPatchDynamicLocations();


    HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(GamePause_Patch));

    if (ModSupportConfig.DebugRemoveStartMenuBackground.Value)
    {
      HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(StartScene_Patch));
    }

    TryPatchGizmoMod();
    TryPatchPlanBuild();
  }

  [ExcludeFromCodeCoverage(Justification = "BepInEx Chainloader runtime plugin check.")]
  public static void TryPatchDynamicLocations()
  {
    if (_harmonyInstance == null) return;
    if (Chainloader.PluginInfos.ContainsKey("zolantris.DynamicLocations"))
    {
      HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(DynamicLocations_Game_LogoutPatch));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "BepInEx Chainloader runtime plugin check.")]
  public static void TryPatchGizmoMod()
  {
    if (_harmonyInstance == null) return;
    PatchConfig.CheckForGizmoMod();
    if (PatchConfig.HasGizmoModEnabled && PatchConfig.ComfyGizmoPatches.Value)
    {
      Logger.LogInfo("Patching ComfyGizmo GetRotation");
      HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(ComfyGizmo_Patch));
    }
  }

  /// <summary>
  /// Planbuild does not get detected by chainloader well. Likely due to hooks-gen.
  /// 
  /// Note: planbuild force-disable will turn off planbuild patching. Meaning it will not work for vehicles.
  ///
  /// Note: >=3.2.0 as you can copy vehicles directly now so planbuild is not needed.
  /// 
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "BepInEx Chainloader and Paths.PluginPath runtime plugin check.")]
  public static void TryPatchPlanBuild()
  {
    if (_harmonyInstance == null) return;
    if (PatchConfig.ForceDisablePlanBuildPatches.Value || Directory.Exists(Path.Combine(Paths.PluginPath, "MathiasDecrock-PlanBuild")) ||
        Directory.Exists(Path.Combine(Paths.PluginPath, "PlanBuild")) ||
        Chainloader.PluginInfos.ContainsKey(PlanBuildGuid))
    {
      Logger.LogInfo("Applying PlanBuild Patch");
      HarmonyHelper.TryPatchAll(_harmonyInstance, typeof(PlanBuild_Patch));
    }
  }

  public static void UnpatchSelf()
  {
    if (_harmonyInstance == null) return;
    foreach (var method in _harmonyInstance.GetPatchedMethods().ToArray())
    {
      _harmonyInstance.Unpatch(method, HarmonyPatchType.All, _harmonyInstance.Id);
    }
  }
}