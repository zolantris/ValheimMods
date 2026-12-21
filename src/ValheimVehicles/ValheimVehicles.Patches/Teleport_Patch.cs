using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Jotunn;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Patches;

[HarmonyPatch]
public class Teleport_Patch
{
  private readonly struct TeleportTargetState
  {
    public readonly ZDOID TargetPortalId;
    public readonly int ParentVehicleId;
    public readonly Vector3 LocalPortalPosition;
    public readonly Quaternion LocalPortalRotation;
    public readonly float ExitDistance;

    public TeleportTargetState(
      ZDOID targetPortalId,
      int parentVehicleId,
      Vector3 localPortalPosition,
      Quaternion localPortalRotation,
      float exitDistance)
    {
      TargetPortalId = targetPortalId;
      ParentVehicleId = parentVehicleId;
      LocalPortalPosition = localPortalPosition;
      LocalPortalRotation = localPortalRotation;
      ExitDistance = exitDistance;
    }
  }

  public static Dictionary<Player, ZDOID> m_teleportTarget = new();
  private static readonly Dictionary<Player, TeleportTargetState> m_teleportState = new();
  private static readonly Dictionary<Player, Coroutine> m_activeCoroutines = new();

  public static void TeleportToObject(Player __instance, Vector3 pos,
    Quaternion rot,
    ZDOID objectId,
    int parentVehicleId = 0,
    Vector3 localPortalPos = default,
    Quaternion localPortalRot = default,
    float exitDistance = TeleportTargetTrackingCore.DefaultExitDistance)
  {
    // very important, without this the player gets deactivated or destroyed if the source vehicle unloads
    if (__instance != null && __instance.transform.parent != null)
    {
      __instance.transform.SetParent(null);
    }

    if (__instance != null && __instance.TeleportTo(pos, rot, true))
    {
      if (!TeleportTargetTrackingCore.ShouldTrackVehiclePortal(parentVehicleId))
      {
        ClearTeleportTracking(__instance);
        return;
      }

      m_teleportTarget[__instance] = objectId;
      m_teleportState[__instance] = new TeleportTargetState(
        objectId,
        parentVehicleId,
        localPortalPos,
        localPortalRot == default ? Quaternion.identity : localPortalRot,
        exitDistance);
      UpdateReferencePositionIfLocal(__instance, pos);
    }
  }

  public static void TeleportToActivePosition(TeleportWorld __instance,
    ZDOID playerId)
  {
    if (__instance == null || __instance.m_nview == null || !__instance.m_nview.IsValid()) return;
    var sourceZdo = __instance.m_nview.GetZDO();
    if (sourceZdo == null || ZDOMan.instance == null || ZNetScene.instance == null) return;

    var targetPortalZdo = ZDOMan.instance.GetZDO(
      sourceZdo.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal));
    if (targetPortalZdo == null || !targetPortalZdo.IsValid()) return;

    var playerGo = ZNetScene.instance.FindInstance(playerId);
    if (playerGo == null) return;

    var player = playerGo.GetComponent<Player>();
    if (player == null) return;

    // very important, without this the player gets deactivated or destroyed if the source vehicle unloads
    if (player.transform.parent != null) player.transform.SetParent(null);

    var parentVehicleId = targetPortalZdo.GetInt(VehicleZdoVars.MBParentId, 0);
    if (!TeleportTargetTrackingCore.ShouldTrackVehiclePortal(parentVehicleId))
    {
      // Normal (non-vehicle) portal: keep vanilla behavior untouched.
      var nv = ZNetScene.instance.FindInstance(targetPortalZdo);
      var (vanillaPos, vanillaRot) = TeleportTargetTrackingCore.ResolveLiveTarget(
        nv != null ? nv.transform.position : null,
        nv != null ? nv.transform.rotation : null,
        targetPortalZdo.GetPosition(),
        targetPortalZdo.GetRotation(),
        __instance.m_exitDistance,
        isTeleportWorld: true);
      player.TeleportTo(vanillaPos, vanillaRot, true);
      return;
    }

    var localPortalPos = targetPortalZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
    var localPortalRot = targetPortalZdo.GetQuaternion(VehicleZdoVars.MBRotationHash, Quaternion.identity);
    var state = new TeleportTargetState(
      targetPortalZdo.m_uid,
      parentVehicleId,
      localPortalPos,
      localPortalRot,
      __instance.m_exitDistance);

    var (pos, rotation) = TryResolveVehiclePortalExit(state, out _, out var resolvedPos, out var resolvedRot)
      ? (resolvedPos, resolvedRot)
      : TeleportTargetTrackingCore.ResolveLiveTarget(
          null,
          null,
          targetPortalZdo.GetPosition(),
          targetPortalZdo.GetRotation(),
          __instance.m_exitDistance,
          isTeleportWorld: true);

    // very important, without this the player gets deactivated
    if (player.transform.parent != null) player.transform.SetParent(null);

    TeleportToObject(
      player,
      pos,
      rotation,
      targetPortalZdo.m_uid,
      parentVehicleId,
      localPortalPos,
      localPortalRot,
      __instance.m_exitDistance);
  }

  [HarmonyPatch(typeof(TeleportWorld), nameof(TeleportWorld.Teleport))]
  [HarmonyTranspiler]
  public static IEnumerable<CodeInstruction> TeleportWorld_Teleport(
    IEnumerable<CodeInstruction> instructions)
  {
    var found = false;
    var list = instructions.ToList();
    for (var i = 0; i < list.Count; i++)
      if (list[i].Calls(AccessTools.Method(typeof(Character), "TeleportTo")))
      {
        list[i] = new CodeInstruction(OpCodes.Call,
          AccessTools.Method(typeof(Teleport_Patch),
            nameof(Player_TeleportTo)));
        list.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
        found = true;
        break;
      }

    if (!found) Jotunn.Logger.LogWarning("TeleportWorld patch failed.");

    return list;
  }

  public static bool Player_TeleportTo(Player player, Vector3 pos,
    Quaternion rot,
    bool distantTeleport, TeleportWorld __instance)
  {
    TeleportToActivePosition(__instance,
      ((Character)player).m_nview.m_zdo.m_uid);
    return true;
  }

  [HarmonyPatch(typeof(Player), "UpdateTeleport")]
  [HarmonyTranspiler]
  public static IEnumerable<CodeInstruction> Player_UpdateTeleport(
    IEnumerable<CodeInstruction> instructions)
  {
    var list = instructions.ToList();
    for (var i = 0; i < list.Count; i++)
    {
      if (list[i]
          .LoadsField(AccessTools.Field(typeof(Player), "m_teleportTargetPos")))
        list[i] = new CodeInstruction(OpCodes.Call,
          AccessTools.Method(typeof(Teleport_Patch),
            nameof(GetTeleportTargetPos)));

      if (list[i]
          .StoresField(AccessTools.Field(typeof(Player), "m_teleporting")))
        list[i] = new CodeInstruction(OpCodes.Call,
          AccessTools.Method(typeof(Teleport_Patch), nameof(SetIsTeleporting)));
    }

    return list;
  }

  private static Vector3 GetTeleportTargetPos(Player __instance)
  {
    if (__instance == null || !m_teleportState.TryGetValue(__instance, out var state))
      return __instance != null ? __instance.m_teleportTargetPos : Vector3.zero;

    if (TryResolveVehiclePortalExit(state, out _, out var livePos, out _))
    {
      SyncPlayerAndReference(__instance, livePos);
      return livePos;
    }

    return __instance.m_teleportTargetPos;
  }

  private static void UpdateReferencePositionIfLocal(Player player, Vector3 targetPos)
  {
    if (player == null || ZNet.instance == null || Player.m_localPlayer != player) return;
    var currentRef = ZNet.instance.GetReferencePosition();
    if (TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(currentRef, targetPos))
    {
      ZNet.instance.SetReferencePosition(targetPos);
    }
  }

  private static void SyncPlayerAndReference(Player player, Vector3 livePos)
  {
    if (player == null || !TeleportTargetTrackingCore.IsFinite(livePos)) return;
    player.m_teleportTargetPos = livePos;
    UpdateReferencePositionIfLocal(player, livePos);
    var playerZdo = player.m_nview != null && player.m_nview.IsValid()
      ? player.m_nview.GetZDO()
      : null;
    if (playerZdo != null && playerZdo.IsOwner())
    {
      playerZdo.SetPosition(livePos);
    }
  }

  private static void ClearTeleportTracking(Player player)
  {
    if (player == null) return;
    m_teleportTarget.Remove(player);
    m_teleportState.Remove(player);
    m_activeCoroutines.Remove(player);
  }

  /// <summary>
  /// Resolves a vehicle portal's authoritative exit pose by preferring:
  /// 1. The loaded portal ZNetView transform (once assembled/parented).
  /// 2. The loaded parent vehicle ZNetView transform + portal local offset.
  /// 3. The parent vehicle ZDO position/rotation + portal local offset.
  /// 4. The portal ZDO position/rotation fallback.
  /// </summary>
  private static bool TryResolveVehiclePortalExit(
    TeleportTargetState state,
    out VehicleManager? vehicleManager,
    out Vector3 liveExitPos,
    out Quaternion liveExitRot)
  {
    vehicleManager = null;
    liveExitPos = Vector3.zero;
    liveExitRot = Quaternion.identity;

    if (ZDOMan.instance == null || ZNetScene.instance == null) return false;

    // Resolve parent vehicle first so callers always know whether assembly is complete.
    var vehicleZdo = ZdoWatchController.Instance != null
      ? ZdoWatchController.Instance.GetZdo(state.ParentVehicleId)
      : null;
    ZNetView? vehicleNv = null;
    if (vehicleZdo != null && vehicleZdo.IsValid())
    {
      vehicleNv = ZNetScene.instance.FindInstance(vehicleZdo);
      if (vehicleNv != null)
      {
        vehicleManager = vehicleNv.GetComponent<VehicleManager>();
      }
    }

    var portalZdo = ZDOMan.instance.GetZDO(state.TargetPortalId);
    var portalNv = portalZdo != null && portalZdo.IsValid()
      ? ZNetScene.instance.FindInstance(portalZdo)
      : null;

    var isPortalMountedOnVehicle = TeleportTargetTrackingCore.IsPortalMountedOnLoadedVehicle(
      portalNv != null,
      vehicleNv != null,
      portalNv != null && vehicleNv != null && portalNv.transform.IsChildOf(vehicleNv.transform));

    if (isPortalMountedOnVehicle && portalNv != null)
    {
      var tp = portalNv.GetComponent<TeleportWorld>();
      var effectiveExit = tp != null ? tp.m_exitDistance : state.ExitDistance;
      var (resolvedPos, resolvedRot) = TeleportTargetTrackingCore.ResolveLiveTarget(
        portalNv.transform.position,
        portalNv.transform.rotation,
        portalZdo != null ? portalZdo.GetPosition() : Vector3.zero,
        portalZdo != null ? portalZdo.GetRotation() : Quaternion.identity,
        effectiveExit,
        isTeleportWorld: tp != null);
      liveExitPos = resolvedPos;
      liveExitRot = resolvedRot;
      return true;
    }

    if (vehicleNv != null)
    {
      (liveExitPos, liveExitRot) = TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
        vehicleNv.transform.position,
        vehicleNv.transform.rotation,
        state.LocalPortalPosition,
        state.LocalPortalRotation,
        state.ExitDistance);
      return true;
    }

    if (vehicleZdo != null && vehicleZdo.IsValid())
    {
      var railController = RailNetworkController.Instance;
      if (railController != null && ZNet.instance != null)
      {
        var rawCarId = vehicleZdo.GetString(RailZdoVars.RailCarId, string.Empty);
        if (MapPinSyncCore.TryResolveRailVehiclePose(
              railController.Simulation,
              rawCarId,
              vehicleZdo.m_uid.UserID,
              vehicleZdo.m_uid.ID,
              ZNet.instance.GetTime().Ticks,
              out var railPos,
              out var railRot))
        {
          (liveExitPos, liveExitRot) = TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
            railPos,
            railRot,
            state.LocalPortalPosition,
            state.LocalPortalRotation,
            state.ExitDistance);
          return true;
        }
      }

      (liveExitPos, liveExitRot) = TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
        vehicleZdo.GetPosition(),
        vehicleZdo.GetRotation(),
        state.LocalPortalPosition,
        state.LocalPortalRotation,
        state.ExitDistance);
      return true;
    }

    if (portalZdo != null && portalZdo.IsValid())
    {
      (liveExitPos, liveExitRot) = TeleportTargetTrackingCore.ResolveLiveTarget(
        null,
        null,
        portalZdo.GetPosition(),
        portalZdo.GetRotation(),
        state.ExitDistance,
        isTeleportWorld: true);
      return true;
    }

    return false;
  }

  private static IEnumerator TrackVehiclePortalArrival(
    Player player,
    TeleportTargetState state)
  {
    var hadBody = player != null && player.m_body != null;
    var wasKinematic = hadBody && player!.m_body.isKinematic;

    if (hadBody)
    {
      player!.m_body.isKinematic = true;
    }

    try
    {
      if (ZDOMan.instance == null || ZoneSystem.instance == null || ZNetScene.instance == null)
      {
        yield break;
      }

      var timer = Stopwatch.StartNew();
      while (timer.ElapsedMilliseconds < 10000)
      {
        if (player == null) yield break;

        if (!TryResolveVehiclePortalExit(state, out var vehicleManager, out var liveExitPos, out _))
        {
          break;
        }

        var zoneId = ZoneSystem.GetZone(liveExitPos);
        ZoneSystem.instance.PokeLocalZone(zoneId);
        SyncPlayerAndReference(player, liveExitPos);
        player.transform.position = liveExitPos;

        var piecesController = vehicleManager != null && vehicleManager.Instance != null
          ? vehicleManager.Instance.PiecesController
          : null;
        var isVehicleReady = piecesController != null &&
          (((BasePiecesController)piecesController).IsInitialPieceActivationComplete ||
           piecesController.IsActivationComplete);

        if (isVehicleReady && ZoneSystem.instance.IsZoneLoaded(zoneId))
        {
          break;
        }

        yield return new WaitForFixedUpdate();
      }

      timer.Stop();

      if (player != null && TryResolveVehiclePortalExit(state, out var finalVehicleManager, out var finalPos, out _))
      {
        player.transform.position = finalPos;
        SyncPlayerAndReference(player, finalPos);

        if (finalVehicleManager != null &&
            finalVehicleManager.Instance != null &&
            finalVehicleManager.Instance.OnboardController != null)
        {
          // Reuse the standard onboard entry path so camera collision exclusion,
          // camera zoom overrides, and vehicle parenting apply immediately on arrival.
          finalVehicleManager.Instance.OnboardController.AddPlayerToLocalShip(player);
        }
      }
    }
    finally
    {
      if (player != null && player.m_body != null)
      {
        player.m_body.isKinematic = wasKinematic;
      }
      ClearTeleportTracking(player);
    }
  }

  private static void SetIsTeleporting(Player __instance, bool isTeleporting)
  {
    __instance.m_teleporting = isTeleporting;
    if (isTeleporting ||
        !m_teleportState.TryGetValue(__instance, out var state))
      return;

    if (m_activeCoroutines.TryGetValue(__instance, out var existing) && existing != null)
    {
      __instance.StopCoroutine(existing);
      m_activeCoroutines.Remove(__instance);
    }

    m_activeCoroutines[__instance] = __instance.StartCoroutine(
      TrackVehiclePortalArrival(__instance, state));
  }
}