using HarmonyLib;
using PowerSystem.Prefabs;

namespace PowerSystem.Patches;

[HarmonyPatch]
public static class PowerRpcManagerPatches
{
  [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
  [HarmonyPostfix]
  public static void ZNet_Start_Postfix()
  {
    PowerRpcManager.RegisterAllRPCs();
  }

  [HarmonyPatch(typeof(Game), nameof(Game.Start))]
  [HarmonyPostfix]
  public static void Game_Start_Postfix()
  {
    PowerRpcManager.RegisterAllRPCs();
  }

  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.Awake))]
  [HarmonyPostfix]
  public static void ZNetScene_Awake_Postfix(ZNetScene __instance)
  {
    PowerLegacyPrefabMigration.ApplyToScene(__instance);
  }
}
