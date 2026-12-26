using HarmonyLib;
using ValheimVehicles.Components;

namespace ValheimVehicles.Patches;

[HarmonyPatch(typeof(Character), nameof(Character.ApplyDamage))]
public static class HarnessFallDamagePatch
{
  [HarmonyPrefix]
  public static bool Prefix(Character __instance, HitData hit)
  {
    if (__instance is Player player &&
        hit != null &&
        hit.m_hitType == HitData.HitType.Fall &&
        HarnessMechanismComponent.ShouldSuppressFallDamage(player))
    {
      return false;
    }

    return true;
  }
}
