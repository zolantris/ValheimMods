#region

  using DynamicLocations.Controllers;
  using HarmonyLib;
  using ValheimVehicles.Controllers;

#endregion

  namespace ValheimVehicles.Patches;

  public class DynamicLocations_Game_LogoutPatch
  {
    /// <summary>
    /// Removes logouts that are done off the ship
    /// </summary>
    [HarmonyPatch(typeof(Game), nameof(Game.ContinueLogout))]
    [HarmonyPrefix]
    private static void Game_OnContinueLogout()
    {
      SyncLogoutPointForLocalPlayer();
    }

    /// <summary>
    /// Ensures quitting to desktop or any other profile save with setLogoutPoint=true
    /// clears stale vehicle logout points when the local player is not onboard a vehicle.
    /// </summary>
    [HarmonyPatch(typeof(Game), nameof(Game.SavePlayerProfile))]
    [HarmonyPrefix]
    private static void Game_OnSavePlayerProfile(bool setLogoutPoint)
    {
      if (!setLogoutPoint) return;
      SyncLogoutPointForLocalPlayer();
    }

    internal static void SyncLogoutPointForLocalPlayer()
    {
      if (Player.m_localPlayer == null) return;
      var playerZdoid = Player.m_localPlayer.GetZDOID();
      if (playerZdoid == ZDOID.None) return;
      if (PlayerSpawnController.Instance == null) return;

      var onboardData =
        VehicleOnboardController.GetOnboardCharacterData(playerZdoid);

      if (onboardData == null ||
          onboardData.OnboardController == null ||
          onboardData.OnboardController.m_nview == null ||
          !onboardData.OnboardController.m_nview.IsValid() ||
          onboardData.OnboardController.m_nview.GetZDO() == null)
      {
        PlayerSpawnController.Instance.SyncLogoutPoint(null, true);
        return;
      }

      PlayerSpawnController.Instance.SyncLogoutPoint(
        onboardData.OnboardController.m_nview.GetZDO());
    }
  }