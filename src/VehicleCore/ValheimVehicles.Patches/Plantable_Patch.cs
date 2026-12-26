using System;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Interfaces;
using ZdoWatcher;

namespace ValheimVehicles.Patches;

[HarmonyPatch]
public class Plantable_Patch
{
  internal struct PlantGrowState
  {
    public int CultivatableParentId;
    public IPieceController? PieceController;
  }

  internal static bool IsLivePieceController(IPieceController? controller)
  {
    if (controller == null) return false;
    if (controller is UnityEngine.Object unityObj)
    {
      return unityObj != null;
    }
    return true;
  }

  internal static IPieceController? ResolveDirtFloorPieceController(
    Plant plant,
    int cultivatableParentId)
  {
    if (cultivatableParentId == 0) return null;

    if (plant != null)
    {
      var directController = plant.GetComponentInParent<IPieceController>();
      if (IsLivePieceController(directController))
      {
        return directController;
      }
    }

    // Fallback: if the sapling was somehow unparented before growing, resolve the controller
    // from its owning DirtFloor (CultivatableComponent) GameObject.
    var watcher = ZdoWatchController.Instance;
    if (watcher == null) return null;

    var dirtFloorObj = watcher.GetGameObject(cultivatableParentId);
    if (dirtFloorObj == null) return null;
    if (dirtFloorObj.GetComponent<CultivatableComponent>() == null) return null;

    var dirtFloorController = dirtFloorObj.GetComponentInParent<IPieceController>();
    return IsLivePieceController(dirtFloorController) ? dirtFloorController : null;
  }

  [HarmonyPatch(typeof(Player), "UpdatePlacementGhost")]
  [HarmonyPostfix]
  internal static void UpdatePlacementGhost_Postfix(Player __instance)
  {
    if (__instance == null) return;

    // Allow planting on cultivatable components even if status says NeedCultivated
    if (__instance.m_placementStatus == Player.PlacementStatus.NeedCultivated &&
        __instance.m_placementGhost != null)
    {
      var piece = __instance.m_placementGhost.GetComponent<Piece>();
      if (piece != null)
      {
        var rayPlayer = Player.m_localPlayer != null ? Player.m_localPlayer : __instance;
        // Check if we're hovering over a cultivatable component
        if (rayPlayer.PieceRayTest(out _, out _, out var hoverPiece,
              out _, out _, false) && hoverPiece != null)
        {
          var cmp = hoverPiece.GetComponent<CultivatableComponent>();
          if (cmp != null && cmp.isCultivatable)
          {
            __instance.m_placementStatus = Player.PlacementStatus.Valid;

            // Update the visual feedback to show green (valid placement)
            UpdatePlacementGhostVisuals(__instance.m_placementGhost, true);
          }
        }
      }
    }
  }

  internal static void UpdatePlacementGhostVisuals(GameObject ghost, bool valid)
  {
    if (ghost == null) return;

    // Get all renderers on the placement ghost
    var renderers = ghost.GetComponentsInChildren<Renderer>();
    foreach (var renderer in renderers)
    {
      if (renderer.sharedMaterial == null) continue;

      // Update emission color to green for valid, red for invalid
      // Valheim uses emission color for placement ghost feedback
      var color = valid ? new Color(0f, 1f, 0f, 0.5f) : new Color(1f, 0f, 0f, 0.5f);

      // Set the color on the material property block to avoid material instances
      var propertyBlock = new MaterialPropertyBlock();
      renderer.GetPropertyBlock(propertyBlock);
      propertyBlock.SetColor("_EmissionColor", color);
      renderer.SetPropertyBlock(propertyBlock);
    }
  }

  [HarmonyPatch(typeof(Plant), "HaveRoof")]
  [HarmonyPrefix]
  internal static bool HaveRoof(Plant __instance, ref bool __result)
  {
    if (__instance == null) return true;

    if (Plant.m_roofMask == 0)
      Plant.m_roofMask = LayerMask.GetMask("Default", "static_solid", "piece");

    if (Physics.Raycast(__instance.transform.position, Vector3.up, 100f,
          Plant.m_roofMask))
    {
      __result = true;
      return false;
    }

    __result = false;
    return false;
  }

  [HarmonyPatch(typeof(Plant), "Grow")]
  [HarmonyPrefix]
  internal static void Plant_Grow_Prefix(Plant __instance, out PlantGrowState __state)
  {
    // Capture the dirt floor parent ID and owning vehicle controller before the plant is destroyed
    __state = default;
    if (__instance == null || __instance.m_nview == null || __instance.m_nview.m_zdo == null) return;
    try
    {
      var cultivatableParentId = CultivatableComponent.GetParentID(__instance.m_nview);
      if (cultivatableParentId == 0) return;

      __state = new PlantGrowState
      {
        CultivatableParentId = cultivatableParentId,
        PieceController = ResolveDirtFloorPieceController(__instance, cultivatableParentId)
      };
    }
    catch (Exception ex)
    {
      ZLog.LogWarning($"[Plantable_Patch] Failed to get parent ID in Grow_Prefix: {ex.Message}");
    }
  }

  [HarmonyPatch(typeof(Plant), "Grow")]
  [HarmonyPostfix]
  internal static void Plant_Grow_Postfix(Plant __instance, GameObject __result, PlantGrowState __state)
  {
    if (__result == null || __state.CultivatableParentId == 0) return;

    try
    {
      var newPlantNetView = __result.GetComponent<ZNetView>();
      if (newPlantNetView == null || newPlantNetView.m_zdo == null) return;

      // Link to the dirt floor first so MBCultivatableParentIdHash is persisted and StaticPhysics is removed.
      CultivatableComponent.AddNewChild(__state.CultivatableParentId, newPlantNetView);

      // Attach to the dirt floor's owning vehicle/swivel controller; Plant.Grow instantiates unparented.
      if (IsLivePieceController(__state.PieceController))
      {
        __state.PieceController!.AddNewPiece(newPlantNetView);
      }
    }
    catch (Exception ex)
    {
      ZLog.LogWarning($"[Plantable_Patch] Failed to setup grown plant: {ex.Message}");
    }
  }

  [HarmonyPatch(typeof(Plant), "UpdateHealth")]
  [HarmonyPrefix]
  internal static bool Plant_UpdateHealth(Plant __instance,
    double timeSincePlanted)
  {
    if (__instance == null || __instance.m_nview == null || __instance.m_nview.m_zdo == null) return true;
    if (CultivatableComponent.GetParentID(__instance.m_nview) == 0) return true;

    __instance.m_status = Plant.Status.Healthy;
    return false;
  }

  [HarmonyPatch(typeof(Plant), "HaveGrowSpace")]
  [HarmonyPrefix]
  internal static bool Plant_HaveGrowSpace(Plant __instance, ref bool __result)
  {
    if (__instance == null || __instance.m_nview == null || __instance.m_nview.m_zdo == null) return true;
    if (CultivatableComponent.GetParentID(__instance.m_nview) == 0) return true;

    // Plants on vehicles always have grow space
    __result = true;
    return false;
  }

#region DEBUG ONLY CODE - REMOVE FOR RELEASE related to instant plant growth

#if DEBUG

  public static bool AllowNearInstantGrowTime = true;
  public static bool EnablePlantUpdateDebugLogging = true;

  [HarmonyPatch(typeof(Plant), "SUpdate")]
  [HarmonyPrefix]
  internal static void Plant_SUpdate_Debug(Plant __instance, float time, Vector2i referenceZone)
  {
    if (!EnablePlantUpdateDebugLogging) return;
    if (__instance == null || __instance.m_nview == null || __instance.m_nview.m_zdo == null) return;

    var parentId = CultivatableComponent.GetParentID(__instance.m_nview);
    if (parentId == 0) return; // Only log plants on vehicles

    var timeSincePlanted = __instance.TimeSincePlanted();
    var growTime = __instance.GetGrowTime();
    var status = __instance.GetStatus();
    var isOwner = __instance.m_nview.IsOwner();
    var spawnTimeDiff = time - __instance.m_spawnTime;

    ZLog.Log($"[Plant Debug] Plant on vehicle - Status: {status}, " +
             $"TimeSincePlanted: {timeSincePlanted:F1}s, GrowTime: {growTime:F1}s, " +
             $"IsOwner: {isOwner}, SpawnTimeDiff: {spawnTimeDiff:F1}s, " +
             $"ShouldGrow: {timeSincePlanted > growTime && spawnTimeDiff > 10.0 && isOwner}");
  }

  [HarmonyPatch(typeof(Plant), "GetGrowTime")]
  [HarmonyPrefix]
  internal static bool Plant_GetGrowTime_Debug(Plant __instance, ref float __result)
  {
    if (!AllowNearInstantGrowTime) return true;
    // Debug: Make plants grow in 11 seconds instead of minutes/hours
    __result = 11f;
    return false; // Skip original method
  }

  // Force plants to think they've been planted long enough to grow
  [HarmonyPatch(typeof(Plant), "TimeSincePlanted")]
  [HarmonyPostfix]
  internal static void Plant_TimeSincePlanted_Debug(Plant __instance, ref double __result)
  {
    if (!AllowNearInstantGrowTime) return;
    if (__instance == null || __instance.m_nview == null || __instance.m_nview.m_zdo == null) return;

    // If on a vehicle or cultivatable, make it think it's been planted for a long time
    var parentId = CultivatableComponent.GetParentID(__instance.m_nview);
    if (parentId != 0)
    {
      // Return a time well past the grow time (1 hour = 3600 seconds)
      __result = 3600.0;
    }
  }

#endif

#endregion

}