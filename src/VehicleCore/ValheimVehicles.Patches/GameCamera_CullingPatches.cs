using HarmonyLib;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;

namespace ValheimVehicles.Patches;

public class GameCamera_CullingPatches
{
  public const float minimumMaxDistance = 6f;
  public static float originalMaxDistance = minimumMaxDistance;
  internal static readonly CameraFollowSpeedCore FollowSpeedCore = new();
  private static bool _hasPreUpdateState;
  private static Vector3 _preUpdatePlayerPos;
  private static Vector3 _preUpdatePlayerVel;

  [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.Awake))]
  [HarmonyPostfix]
  public static void InjectOcclusionComponent(GameCamera __instance)
  {
    FollowSpeedCore.Reset();
    _hasPreUpdateState = false;

    if (CameraConfig.CameraZoomOverridesEnabled.Value)
    {
      originalMaxDistance = __instance.m_maxDistance;
    }

    if (CameraConfig.CameraOcclusionEnabled.Value)
    {
      VehicleCameraCullingComponent.AddOrRemoveCameraCulling();
    }

    ReapplyOnboardCameraOverrides();
  }

  /// <summary>
  /// Reapplies onboard camera collision and zoom overrides when <see cref="GameCamera"/>
  /// initializes after the local player is already placed onboard a vehicle (e.g. login teleport).
  /// </summary>
  internal static void ReapplyOnboardCameraOverrides()
  {
    if (Player.m_localPlayer == null) return;

    var onboardData = VehicleOnboardController.GetOnboardCharacterData(Player.m_localPlayer);
    if (onboardData == null || onboardData.OnboardController == null) return;

    VehicleOnboardController.RemovePlayerBlockingCameraWhileOnboard(Player.m_localPlayer);
    onboardData.OnboardController.UpdateCameraZoom(Player.m_localPlayer, false);
  }

  /// <summary>
  /// Captures pre-vanilla <c>GameCamera.m_playerPos</c> and <c>m_playerVel</c> so the
  /// high-speed follow solver computes a single clean <c>SmoothDamp</c> pass instead of
  /// double-damping vanilla's output in the 15-35 m/s transition band.
  /// </summary>
  [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateBaseOffset))]
  [HarmonyPrefix]
  public static void UpdateBaseOffset_CapturePreState(GameCamera __instance)
  {
    if (__instance == null)
    {
      _hasPreUpdateState = false;
      return;
    }

    _preUpdatePlayerPos = __instance.m_playerPos;
    _preUpdatePlayerVel = __instance.m_playerVel;
    _hasPreUpdateState = true;
  }

  internal static bool IsPlayerOnboardRailVehicle(Player player)
  {
    var onboardData = VehicleOnboardController.GetOnboardCharacterData(player);
    return onboardData != null &&
           onboardData.OnboardController != null &&
           onboardData.OnboardController.Manager != null &&
           onboardData.OnboardController.Manager.IsRailVehicle;
  }

  internal static bool IsPlayerOnboardKinematicVehicle(Player player)
  {
    var onboardData = VehicleOnboardController.GetOnboardCharacterData(player);
    if (onboardData == null || onboardData.OnboardController == null) return false;

    var manager = onboardData.OnboardController.Manager;
    if (manager != null && manager.IsRailVehicle) return true;

    var pieces = onboardData.OnboardController.PiecesController;
    return pieces != null &&
           pieces.m_syncRigidbody != null &&
           pieces.m_syncRigidbody.isKinematic;
  }

  /// <summary>
  /// Prevents vanilla <c>GameCamera.m_playerPos</c> <c>SmoothDamp</c> lag and beat-frequency
  /// jitter on interpolated kinematic vehicles (RailVehicles and non-owner Water/Land vehicles
  /// at any speed 1..60 m/s) and high-speed vehicles (&gt; 15 m/s).
  /// </summary>
  [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateBaseOffset))]
  [HarmonyPostfix]
  public static void UpdateBaseOffset_HighSpeedFollow(GameCamera __instance, Player player, float dt)
  {
    var hasPreState = _hasPreUpdateState;
    _hasPreUpdateState = false;

    if (__instance == null || player == null) return;

    var playerPos = player.transform.position;
    var reportedSpeed = player.GetVelocity().magnitude;
    var camPlayerPos = hasPreState ? _preUpdatePlayerPos : __instance.m_playerPos;
    var camPlayerVel = hasPreState ? _preUpdatePlayerVel : __instance.m_playerVel;
    var forceDirectFollow = IsPlayerOnboardKinematicVehicle(player);

    if (FollowSpeedCore.TryApplyHighSpeedFollow(
          ref camPlayerPos,
          ref camPlayerVel,
          playerPos,
          __instance.m_smoothness,
          dt,
          reportedSpeed,
          forceDirectFollow))
    {
      __instance.m_playerPos = camPlayerPos;
      __instance.m_playerVel = camPlayerVel;
    }
  }
}