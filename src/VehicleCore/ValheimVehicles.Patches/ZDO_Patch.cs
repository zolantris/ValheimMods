using System.Collections.Generic;
using HarmonyLib;
using ValheimVehicles.Prefabs;

namespace ValheimVehicles.ValheimVehicles.Patches;

[HarmonyPatch]
public class ZDO_Patch
{
  internal static IReadOnlyDictionary<int, int>? ActiveHashMigrationMap { get; set; }

  [HarmonyPatch(typeof(ZDO), nameof(ZDO.GetPrefab))]
  [HarmonyPostfix]
  internal static void ZDO_GetPrefab_AliasMigrationPatch(ZDO __instance, ref int __result)
  {
    if (__instance == null) return;
    var aliasHash = PrefabRegistryController.ResolveAliasedHash(__instance.m_prefab);
    if (aliasHash != __instance.m_prefab)
    {
      __instance.SetPrefab(aliasHash);
      __result = aliasHash;
    }
  }

  /// <summary>
  /// One-pass ZDO prefab-hash migration sweep on world load (Section 5 Case A).
  /// Fast-paths immediately when no rename aliases are active.
  /// </summary>
  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.Load))]
  [HarmonyPostfix]
  internal static void ZDOMan_Load_LegacyPrefabSweep(ZDOMan __instance)
  {
    if (__instance == null || __instance.m_objectsByID == null) return;
    var map = ActiveHashMigrationMap;
    if (map == null || map.Count == 0) return;

    LegacyPrefabCatalog.MigrateZdos(
      __instance.m_objectsByID.Values,
      map,
      static zdo => zdo.IsOwner(),
      static (zdo, targetHash) => zdo.SetPrefab(targetHash));
  }
}