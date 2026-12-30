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
  private const string TeleportPointChildName = "teleport_point";

  private readonly struct TeleportTargetState
  {
    public readonly ZDOID TargetPortalId;
    public readonly int ParentVehicleId;
    public readonly Vector3 LocalPortalPosition;
    public readonly Quaternion LocalPortalRotation;
    public readonly float ExitDistance;
    public readonly bool UseDirectOffset;

    public TeleportTargetState(
      ZDOID targetPortalId,
      int parentVehicleId,
      Vector3 localPortalPosition,
      Quaternion localPortalRotation,
      float exitDistance,
      bool useDirectOffset = false)
    {
      TargetPortalId = targetPortalId;
      ParentVehicleId = parentVehicleId;
      LocalPortalPosition = localPortalPosition;
      LocalPortalRotation = localPortalRotation;
      ExitDistance = exitDistance;
      UseDirectOffset = useDirectOffset;
    }
  }

  public static Dictionary<Player, ZDOID> m_teleportTarget = new();
  private static readonly Dictionary<Player, TeleportTargetState> m_teleportState = new();
  private static readonly Dictionary<Player, Coroutine> m_activeCoroutines = new();

  /// <summary>
  /// Reads a vehicle-mounted piece's local rotation from its ZDO.
  /// VehiclePiecesController stores piece local rotations in <see cref="VehicleZdoVars.MBRotationVecHash"/>
  /// (Euler angles), while legacy/fabricated ZDOs may also populate <see cref="VehicleZdoVars.MBRotationHash"/>.
  /// </summary>
  public static Quaternion GetVehiclePieceLocalRotation(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return Quaternion.identity;

    if (zdo.GetVec3(VehicleZdoVars.MBRotationVecHash, out var euler))
    {
      return TeleportTargetTrackingCore.FromEulerDegrees(euler);
    }

    if (zdo.GetQuaternion(VehicleZdoVars.MBRotationHash, out var quat))
    {
      return TeleportTargetTrackingCore.NormalizeSafe(quat);
    }

    return Quaternion.identity;
  }

  /// <summary>
  /// Finds the <c>teleport_point</c> child transform on a piece/beacon prefab or live instance,
  /// checking direct children first and falling back to a recursive hierarchy scan.
  /// </summary>
  public static Transform? FindTeleportPointChild(Transform? root)
  {
    if (root == null) return null;

    var direct = root.Find(TeleportPointChildName);
    if (direct != null) return direct;

    for (var i = 0; i < root.childCount; i++)
    {
      var child = root.GetChild(i);
      if (child == null) continue;
      if (child.name == TeleportPointChildName) return child;

      var nested = FindTeleportPointChild(child);
      if (nested != null) return nested;
    }

    return null;
  }

  /// <summary>
  /// Returns true when <paramref name="pieceTransform"/> is parented under either the loaded
  /// vehicle root transform or its <see cref="VehiclePiecesController"/> pieces container
  /// (which is instantiated as a separate root GameObject in-game).
  /// </summary>
  public static bool IsTransformMountedOnVehicle(
    Transform? pieceTransform,
    Transform? vehicleTransform,
    VehicleManager? vehicleManager)
  {
    if (pieceTransform == null) return false;
    if (vehicleTransform != null && pieceTransform.IsChildOf(vehicleTransform))
    {
      return true;
    }

    var piecesContainer = vehicleManager != null && vehicleManager.PiecesController != null
      ? vehicleManager.PiecesController.GetPiecesContainer()
      : null;
    return piecesContainer != null && pieceTransform.IsChildOf(piecesContainer);
  }

  public static bool TeleportToObject(Player __instance, Vector3 pos,
    Quaternion rot,
    ZDOID objectId,
    int parentVehicleId = 0,
    Vector3 localPortalPos = default,
    Quaternion localPortalRot = default,
    float exitDistance = TeleportTargetTrackingCore.DefaultExitDistance,
    bool useDirectOffset = false)
  {
    // very important, without this the player gets deactivated or destroyed if the source vehicle unloads
    if (__instance != null)
    {
      DetachPlayerFromSourceVehicle(__instance);
    }

    if (__instance == null || !__instance.TeleportTo(pos, rot, true))
    {
      return false;
    }

    if (!TeleportTargetTrackingCore.ShouldTrackVehiclePortal(parentVehicleId))
    {
      ClearTeleportTracking(__instance);
      return true;
    }

    m_teleportTarget[__instance] = objectId;
    m_teleportState[__instance] = new TeleportTargetState(
      objectId,
      parentVehicleId,
      localPortalPos,
      localPortalRot == default ? Quaternion.identity : localPortalRot,
      exitDistance,
      useDirectOffset);
    return true;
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
    DetachPlayerFromSourceVehicle(player);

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
    var localPortalRot = GetVehiclePieceLocalRotation(targetPortalZdo);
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
    DetachPlayerFromSourceVehicle(player);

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

    if (TryResolveVehiclePortalExit(state, out _, out var livePos, out var liveRot))
    {
      SyncPlayerAndReference(__instance, livePos, liveRot);
      ApplyPlayerPose(__instance, livePos, liveRot);
      return livePos;
    }

    return __instance.m_teleportTargetPos;
  }

  private static void ApplyPlayerPose(Player player, Vector3 targetPos, Quaternion? targetRot = null)
  {
    if (player == null || !TeleportTargetTrackingCore.IsFinite(targetPos)) return;
    player.transform.position = targetPos;
    Quaternion? uprightRot = null;
    if (targetRot.HasValue && TeleportTargetTrackingCore.IsFinite(targetRot.Value))
    {
      uprightRot = TeleportTargetTrackingCore.ExtractUprightYawRotation(targetRot.Value);
      player.transform.rotation = uprightRot.Value;
    }

    if (player.m_body != null)
    {
      player.m_body.position = targetPos;
      if (uprightRot.HasValue)
      {
        player.m_body.rotation = uprightRot.Value;
      }
      if (!player.m_body.isKinematic)
      {
        player.m_body.linearVelocity = Vector3.zero;
        player.m_body.angularVelocity = Vector3.zero;
      }
    }
    Physics.SyncTransforms();
  }

  private static void DetachPlayerFromSourceVehicle(Player player)
  {
    if (player == null) return;

    var parentPieces = player.transform.parent != null
      ? player.transform.parent.GetComponentInParent<VehiclePiecesController>()
      : null;

    if (player.transform.parent != null)
    {
      player.transform.SetParent(null);
    }

    player.m_lastGroundBody = null;

    if (player.m_nview != null && player.m_nview.IsValid())
    {
      var onboardData = VehicleOnboardController.GetOnboardCharacterData(player);
      if (onboardData != null && onboardData.OnboardController != null)
      {
        onboardData.OnboardController.m_localPlayers.Remove(player);
        if (onboardData.OnboardController.PiecesController != null)
        {
          onboardData.OnboardController.PiecesController.RemoveTempPiece(player.m_nview);
        }

        if (Player.m_localPlayer == player && onboardData.OnboardController.MovementController != null)
        {
          ValheimBaseGameShip.s_currentShips.Remove(onboardData.OnboardController.MovementController);
        }

        player.InNumShipVolumes = Mathf.Max(0, player.InNumShipVolumes - 1);
      }

      VehicleOnboardController.CharacterOnboardDataItems.Remove(player.GetZDOID());
    }

    if (parentPieces != null && parentPieces.OnboardController != null)
    {
      parentPieces.OnboardController.m_localPlayers.Remove(player);
      if (player.m_nview != null)
      {
        parentPieces.RemoveTempPiece(player.m_nview);
      }

      if (Player.m_localPlayer == player && parentPieces.OnboardController.MovementController != null)
      {
        ValheimBaseGameShip.s_currentShips.Remove(parentPieces.OnboardController.MovementController);
      }
    }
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

  private static void SyncPlayerAndReference(Player player, Vector3 livePos, Quaternion? liveRot = null)
  {
    if (player == null || !TeleportTargetTrackingCore.IsFinite(livePos)) return;
    player.m_teleportTargetPos = livePos;
    if (liveRot.HasValue && TeleportTargetTrackingCore.IsFinite(liveRot.Value))
    {
      player.m_teleportTargetRot = TeleportTargetTrackingCore.ExtractUprightYawRotation(liveRot.Value);
    }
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
      IsTransformMountedOnVehicle(
        portalNv != null ? portalNv.transform : null,
        vehicleNv != null ? vehicleNv.transform : null,
        vehicleManager));

    if (isPortalMountedOnVehicle && portalNv != null)
    {
      if (state.UseDirectOffset)
      {
        var teleportPoint = FindTeleportPointChild(portalNv.transform);
        if (teleportPoint != null)
        {
          liveExitPos = teleportPoint.position;
          liveExitRot = teleportPoint.rotation;
          return true;
        }
      }

      var tp = portalNv.GetComponent<TeleportWorld>();
      var effectiveExit = tp != null ? tp.m_exitDistance : state.ExitDistance;
      var (resolvedPos, resolvedRot) = TeleportTargetTrackingCore.ResolveLiveTarget(
        portalNv.transform.position,
        portalNv.transform.rotation,
        portalZdo != null ? portalZdo.GetPosition() : Vector3.zero,
        portalZdo != null ? portalZdo.GetRotation() : Quaternion.identity,
        effectiveExit,
        isTeleportWorld: !state.UseDirectOffset && tp != null);
      liveExitPos = resolvedPos;
      liveExitRot = resolvedRot;
      return true;
    }

    if (vehicleNv != null)
    {
      (liveExitPos, liveExitRot) = state.UseDirectOffset
        ? TeleportTargetTrackingCore.ComputeVehicleDirectPose(
            vehicleNv.transform.position,
            vehicleNv.transform.rotation,
            state.LocalPortalPosition,
            state.LocalPortalRotation)
        : TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
            vehicleNv.transform.position,
            vehicleNv.transform.rotation,
            state.LocalPortalPosition,
            state.LocalPortalRotation,
            state.ExitDistance);
      return true;
    }

    if (vehicleZdo != null && vehicleZdo.IsValid())
    {
      if (ZNet.instance != null)
      {
        var rawCarId = vehicleZdo.GetString(RailZdoVars.RailCarId, string.Empty);
        if (Zolantris.ModUtils.Interfaces.RailServiceRegistry.Current.TryResolveRailVehiclePose(
              rawCarId,
              vehicleZdo.m_uid.UserID,
              vehicleZdo.m_uid.ID,
              ZNet.instance.GetTime().Ticks,
              vehicleZdo.GetPosition(),
              out var railPos,
              out var railRot))
        {
          (liveExitPos, liveExitRot) = state.UseDirectOffset
            ? TeleportTargetTrackingCore.ComputeVehicleDirectPose(
                railPos,
                railRot,
                state.LocalPortalPosition,
                state.LocalPortalRotation)
            : TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
                railPos,
                railRot,
                state.LocalPortalPosition,
                state.LocalPortalRotation,
                state.ExitDistance);
          return true;
        }
      }

      (liveExitPos, liveExitRot) = state.UseDirectOffset
        ? TeleportTargetTrackingCore.ComputeVehicleDirectPose(
            vehicleZdo.GetPosition(),
            vehicleZdo.GetRotation(),
            state.LocalPortalPosition,
            state.LocalPortalRotation)
        : TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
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
        isTeleportWorld: !state.UseDirectOffset);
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
      if (!wasKinematic)
      {
        player!.m_body.linearVelocity = Vector3.zero;
        player!.m_body.angularVelocity = Vector3.zero;
      }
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

        if (!TryResolveVehiclePortalExit(state, out var vehicleManager, out var liveExitPos, out var liveExitRot))
        {
          break;
        }

        var zoneId = ZoneSystem.GetZone(liveExitPos);
        ZoneSystem.instance.PokeLocalZone(zoneId);
        SyncPlayerAndReference(player, liveExitPos, liveExitRot);
        ApplyPlayerPose(player, liveExitPos, liveExitRot);

        var piecesController = vehicleManager != null && vehicleManager.Instance != null
          ? vehicleManager.Instance.PiecesController
          : null;
        var isVehicleReady = vehicleManager == null ||
          (piecesController != null &&
           (((BasePiecesController)piecesController).IsInitialPieceActivationComplete ||
            piecesController.IsActivationComplete));

        if (isVehicleReady && ZoneSystem.instance.IsZoneLoaded(zoneId))
        {
          break;
        }

        yield return new WaitForFixedUpdate();
      }

      timer.Stop();

      if (player != null && TryResolveVehiclePortalExit(state, out var finalVehicleManager, out var finalPos, out var finalRot))
      {
        ApplyPlayerPose(player, finalPos, finalRot);
        SyncPlayerAndReference(player, finalPos, finalRot);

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
        player.m_body.position = player.transform.position;
        Physics.SyncTransforms();
        player.m_body.isKinematic = wasKinematic;
      }
      ClearTeleportTracking(player);
    }
  }

  public static bool TeleportToVehicle(
    Player player,
    Vector3 targetWorldPos,
    Quaternion targetWorldRot,
    int parentVehicleId,
    Vector3 localBeaconOffset,
    Quaternion localBeaconRotation = default,
    ZDOID beaconZdoId = default)
  {
    if (player == null || parentVehicleId == 0) return false;

    // Detach player from any current vehicle or seat before teleporting.
    DetachPlayerFromSourceVehicle(player);

    return TeleportToObject(
      player,
      targetWorldPos,
      targetWorldRot == default ? Quaternion.identity : targetWorldRot,
      beaconZdoId,
      parentVehicleId,
      localBeaconOffset,
      localBeaconRotation == default ? Quaternion.identity : localBeaconRotation,
      0f,
      useDirectOffset: true);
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