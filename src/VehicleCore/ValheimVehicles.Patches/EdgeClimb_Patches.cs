using HarmonyLib;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.EdgeClimb;
using Zolantris.ModUtils;

namespace ValheimVehicles.Patches;

/// <summary>
/// Dedicated Harmony patches for Vehicle Edge Grab and Convex-Hull Perimeter Climbing.
/// </summary>
[HarmonyPatch]
public static class EdgeClimb_Patches
{
  public const string ControlsHintLocalizationKey = "$valheim_vehicles_edge_climb_prompt_controls";
  public const string ModeHullLocalizationKey = "$valheim_vehicles_edge_climb_mode_hull";
  public const string ModePieceLocalizationKey = "$valheim_vehicles_edge_climb_mode_piece";

  [HarmonyPatch(typeof(Player), "Awake")]
  [HarmonyPostfix]
  public static void Player_Awake_AttachEdgeClimb(Player __instance)
  {
    if (__instance == null)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return;
    }

    if (__instance.GetComponent<VehicleEdgeClimbComponent>() == null)
    {
      __instance.gameObject.AddComponent<VehicleEdgeClimbComponent>();
    }
  }

  /// <summary>
  /// Lowest-priority fallback called from <c>Player_Patch.FindHoverObject</c> after standard
  /// hover resolution. Activates only when the player is swimming, aiming at a vehicle within
  /// grab distance, and no higher-priority <see cref="Interactable"/> or <see cref="Hoverable"/>
  /// handler matched along the raycast.
  /// </summary>
  public static void TryResolveSwimmingEdgeGrabHover(
    Player? player,
    RaycastHit[]? raycastHits,
    Vector3 rayOrigin,
    Vector3 rayDir,
    ref GameObject? hover,
    Character? hoverCreature)
  {
    if (player == null)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return;
    }

    var climbComp = VehicleEdgeClimbComponent.GetForPlayer(player);
    if (climbComp == null || !climbComp.CanEvaluateHoverForPlayer(player, out var config))
    {
      return;
    }

    // Strictly yield to any higher-priority Interactable or Hoverable handler.
    if (HasCompetingInteractionHandler(hover))
    {
      return;
    }

    if (hoverCreature != null && HasCompetingInteractionHandler(hoverCreature.gameObject))
    {
      return;
    }

    var eyePos = player.m_eye != null ? player.m_eye.position : player.transform.position + Vector3.up * 1.5f;
    var maxInteractDist = Mathf.Max(player.m_maxInteractDistance, config.DetectDistance);

    if (HasCompetingHitInRange(raycastHits, player.gameObject, eyePos, maxInteractDist))
    {
      return;
    }

    var targetVehicle = ResolveVehicleFromGameObject(hover);
    if (targetVehicle == null)
    {
      targetVehicle = ResolveVehicleFromHits(raycastHits, player.gameObject, eyePos, maxInteractDist + 1.5f);
    }

    if (targetVehicle == null)
    {
      var cameraToEye = Vector3.Distance(rayOrigin, eyePos);
      climbComp.Sampler.TryRaycastVehicleHull(
        rayOrigin,
        rayDir,
        cameraToEye + config.DetectDistance + 1.0f,
        out targetVehicle,
        out _);
    }

    var chestWorldPos = player.transform.position + Vector3.up * config.PlayerChestOffset;
    var playerVel = player.m_body != null ? player.m_body.linearVelocity : Vector3.zero;

    if (targetVehicle == null &&
        climbComp.Sampler.TryFindNearestVehicleSurface(
          chestWorldPos,
          playerVel,
          config.DetectDistance,
          config.MaxRelativeGrabSpeed,
          out var nearbyVehicle,
          out var nearbySample))
    {
      var toSurfaceHoriz = Vector3.ProjectOnPlane(nearbySample.WorldPoint - chestWorldPos, Vector3.up);
      var rayHoriz = Vector3.ProjectOnPlane(rayDir, Vector3.up);
      if (toSurfaceHoriz.sqrMagnitude < 0.04f ||
          (rayHoriz.sqrMagnitude > 1e-4f &&
           Vector3.Dot(rayHoriz.normalized, toSurfaceHoriz.normalized) > 0.1f))
      {
        targetVehicle = nearbyVehicle;
      }
    }

    if (targetVehicle == null || !ConvexHullSurfaceSampler.IsVehicleEligibleForGrab(targetVehicle))
    {
      return;
    }

    if (!climbComp.Sampler.SampleNearestSurface(targetVehicle, chestWorldPos, out var sample))
    {
      return;
    }

    // Overhang fallback: if a protruding deck/bumper tilts the convex hull normal past the
    // climbable range, fall back to the nearest climbable vehicle piece face underneath it.
    if (!EdgeClimbSurfaceCore.IsClimbableNormal(
          sample.LocalNormal,
          config.MinClimbableNormalUpDot,
          config.MaxClimbableNormalUpDot))
    {
      var playerCollider = player.GetComponent<Collider>();
      if (climbComp.Sampler.SampleNearestPieceSurface(
            targetVehicle,
            chestWorldPos,
            config.DetectDistance,
            playerCollider,
            out var pieceSample) &&
          EdgeClimbSurfaceCore.IsClimbableNormal(
            pieceSample.LocalNormal,
            config.MinClimbableNormalUpDot,
            config.MaxClimbableNormalUpDot))
      {
        sample = pieceSample;
      }
    }

    var relSpeed = (ConvexHullSurfaceSampler.GetVehicleVelocity(targetVehicle) - playerVel).magnitude;

    var canGrab = EdgeClimbSurfaceCore.CanInitiateGrab(
      config.Enabled,
      player.IsSwimming(),
      hasCompetingInteractionHandler: false,
      player.IsDead(),
      player.IsAttached(),
      player.IsSitting(),
      player.InDodge(),
      VehicleEdgeClimbComponent.IsUiBlockingInput(),
      Time.time - climbComp.LastDetachTime,
      config.RegrabCooldownSeconds,
      sample.Distance,
      config.DetectDistance,
      sample.LocalNormal,
      config.MinClimbableNormalUpDot,
      config.MaxClimbableNormalUpDot,
      relSpeed,
      config.MaxRelativeGrabSpeed);

    if (!canGrab)
    {
      return;
    }

    var hoverTarget = climbComp.GetOrCreateHoverTarget();
    hoverTarget.Configure(climbComp, targetVehicle, sample);
    hover = hoverTarget.gameObject;
  }

  [HarmonyPatch(typeof(Player), "SetControls")]
  [HarmonyPrefix]
  [HarmonyPriority(Priority.High)]
  public static bool Player_SetControls_EdgeClimb(
    Player __instance,
    Vector3 movedir,
    bool attack,
    bool attackHold,
    bool secondaryAttack,
    bool block,
    bool blockHold,
    bool jump,
    bool crouch,
    bool run,
    bool autoRun)
  {
    if (__instance == null)
    {
      return true;
    }

    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return true;
    }

    var comp = VehicleEdgeClimbComponent.GetForPlayer(__instance);
    if (comp == null || !comp.IsLocalClimbing)
    {
      return true;
    }

    comp.HandleClimbControls(movedir, block || blockHold, jump, crouch, run, Time.fixedDeltaTime);
    return false;
  }

  [HarmonyPatch(typeof(Player), "AttachStop")]
  [HarmonyPrefix]
  public static bool Player_AttachStop_EdgeClimb(Player __instance)
  {
    if (__instance == null)
    {
      return true;
    }

    var comp = VehicleEdgeClimbComponent.GetForPlayer(__instance);
    if (comp != null && (comp.IsLocalClimbing || comp.IsOwnedAttachPoint(__instance.m_attachPoint)))
    {
      comp.OnPlayerAttachStop();
    }

    return true;
  }

  [HarmonyPatch(typeof(Character), nameof(Character.Damage))]
  [HarmonyPostfix]
  public static void Character_Damage_EdgeClimb(Character __instance, HitData? hit)
  {
    if (__instance is not Player player || hit == null)
    {
      return;
    }

    var comp = VehicleEdgeClimbComponent.GetForPlayer(player);
    if (comp != null && comp.IsLocalClimbing)
    {
      comp.HandleIncomingDamage(hit.GetTotalDamage());
    }
  }

  [HarmonyPatch(typeof(Hud), nameof(Hud.UpdateCrosshair))]
  [HarmonyPostfix]
  public static void Hud_UpdateCrosshair_EdgeClimbHints(Hud __instance, Player player)
  {
    if (__instance == null || __instance.m_hoverName == null || player == null)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsDedicated())
    {
      return;
    }

    var hint = GetActiveClimbHintText(player);
    if (string.IsNullOrEmpty(hint))
    {
      return;
    }

    __instance.m_hoverName.text = string.IsNullOrEmpty(__instance.m_hoverName.text)
      ? hint
      : $"{__instance.m_hoverName.text}\n{hint}";
  }

  public static string? GetActiveClimbHintText(Player? player)
  {
    var comp = VehicleEdgeClimbComponent.GetForPlayer(player);
    if (comp == null || !comp.IsLocalClimbing)
    {
      return null;
    }

    var config = EdgeClimbConfig.CreateSnapshot();
    if (!config.ShowHints)
    {
      return null;
    }

    var controls = LocalizationHelper.SafeLocalize(
      ControlsHintLocalizationKey,
      ModTranslations.EdgeClimb_PromptControls);
    var modeLabel = comp.CurrentSurfaceMode == EdgeClimbSurfaceMode.PieceSurface
      ? LocalizationHelper.SafeLocalize(ModePieceLocalizationKey, ModTranslations.EdgeClimb_ModePiece)
      : LocalizationHelper.SafeLocalize(ModeHullLocalizationKey, ModTranslations.EdgeClimb_ModeHull);

    return $"[{modeLabel}] {controls}";
  }

  public static void StopEdgeClimbForPlayer(Player? player)
  {
    var comp = VehicleEdgeClimbComponent.GetForPlayer(player);
    if (comp != null && comp.IsLocalClimbing)
    {
      comp.StopClimb(callAttachStop: false);
    }
  }

  internal static bool HasCompetingInteractionHandler(GameObject? target)
  {
    if (target == null)
    {
      return false;
    }

    var interactable = target.GetComponentInParent<Interactable>();
    if (interactable != null && interactable is not VehicleEdgeGrabHoverTarget)
    {
      return true;
    }

    var hoverable = target.GetComponentInParent<Hoverable>();
    if (hoverable != null && hoverable is not VehicleEdgeGrabHoverTarget)
    {
      return true;
    }

    return false;
  }

  private static bool HasCompetingHitInRange(
    RaycastHit[]? raycastHits,
    GameObject playerGo,
    Vector3 eyePos,
    float maxDistance)
  {
    if (raycastHits == null || raycastHits.Length == 0)
    {
      return false;
    }

    var maxDistSqr = maxDistance * maxDistance;
    for (var i = 0; i < raycastHits.Length; i++)
    {
      var hit = raycastHits[i];
      var col = hit.collider;
      if (col == null)
      {
        continue;
      }

      if (col.attachedRigidbody != null && col.attachedRigidbody.gameObject == playerGo)
      {
        continue;
      }

      if ((hit.point - eyePos).sqrMagnitude > maxDistSqr)
      {
        continue;
      }

      if (HasCompetingInteractionHandler(col.gameObject))
      {
        return true;
      }
    }

    return false;
  }

  internal static VehicleManager? ResolveVehicleFromGameObject(GameObject? obj)
  {
    if (obj == null)
    {
      return null;
    }

    var piecesController = obj.GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.Manager != null)
    {
      return piecesController.Manager;
    }

    var manager = obj.GetComponentInParent<VehicleManager>();
    if (manager != null)
    {
      return manager;
    }

    var hullComp = obj.GetComponentInParent<ConvexHullComponent>();
    if (hullComp != null && hullComp.MovementController != null)
    {
      return hullComp.MovementController.Manager;
    }

    return null;
  }

  private static VehicleManager? ResolveVehicleFromHits(
    RaycastHit[]? raycastHits,
    GameObject playerGo,
    Vector3 eyePos,
    float maxDistance)
  {
    if (raycastHits == null || raycastHits.Length == 0)
    {
      return null;
    }

    var maxDistSqr = maxDistance * maxDistance;
    for (var i = 0; i < raycastHits.Length; i++)
    {
      var hit = raycastHits[i];
      var col = hit.collider;
      if (col == null)
      {
        continue;
      }

      if (col.attachedRigidbody != null && col.attachedRigidbody.gameObject == playerGo)
      {
        continue;
      }

      if ((hit.point - eyePos).sqrMagnitude > maxDistSqr)
      {
        continue;
      }

      var vehicle = ResolveVehicleFromGameObject(col.gameObject);
      if (vehicle != null)
      {
        return vehicle;
      }
    }

    return null;
  }
}
