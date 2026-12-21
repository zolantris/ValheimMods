using HarmonyLib;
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

  [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.Awake))]
  [HarmonyPostfix]
  public static void InjectOcclusionComponent(GameCamera __instance)
  {
    FollowSpeedCore.Reset();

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
  /// Prevents vanilla <c>GameCamera.m_playerPos</c> <c>SmoothDamp</c> lag from yanking the camera
  /// far behind the player when traveling at high speeds (e.g. &gt; 50 m/s on fast vehicles).
  /// </summary>
  [HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateBaseOffset))]
  [HarmonyPostfix]
  public static void UpdateBaseOffset_HighSpeedFollow(GameCamera __instance, Player player, float dt)
  {
    if (__instance == null || player == null) return;

    var playerPos = player.transform.position;
    var reportedSpeed = player.GetVelocity().magnitude;
    var camPlayerPos = __instance.m_playerPos;
    var camPlayerVel = __instance.m_playerVel;

    if (FollowSpeedCore.TryApplyHighSpeedFollow(
          ref camPlayerPos,
          ref camPlayerVel,
          playerPos,
          __instance.m_smoothness,
          dt,
          reportedSpeed))
    {
      __instance.m_playerPos = camPlayerPos;
      __instance.m_playerVel = camPlayerVel;
    }
  }
}