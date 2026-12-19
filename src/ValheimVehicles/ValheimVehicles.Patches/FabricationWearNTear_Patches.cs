using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Patches;

/// <summary>
/// Tracks pieces currently being fabricated or scrapped so WearNTear support/damage/destroy
/// cannot break them, drop duplicate loot, or cause NREs on server or clients.
/// </summary>
[ExcludeFromCodeCoverage]
public static class FabricationWearNTearGuard
{
  public static readonly int FabricationProtectedZdoHash = FabricationZdoVars.FabricationProtected.GetStableHashCode();
  private static readonly HashSet<ZDOID> _protectedZdoIds = new();

  public static void MarkProtected(ZNetView? nview)
  {
    if (nview == null)
    {
      return;
    }

    var wnt = nview.GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.enabled = false;
    }

    if (nview.IsValid())
    {
      var zdo = nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        _protectedZdoIds.Add(zdo.m_uid);
        zdo.Set(FabricationProtectedZdoHash, true);
      }
    }
  }

  public static void UnmarkProtected(ZNetView? nview)
  {
    if (nview == null)
    {
      return;
    }

    var wnt = nview.GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.enabled = true;
    }

    if (nview.IsValid())
    {
      var zdo = nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        _protectedZdoIds.Remove(zdo.m_uid);
        LegacyZdoKeyMapper.MigrateFabricationKeys(RailZdoMigration.CreateAdapter(zdo));
        zdo.Set(FabricationProtectedZdoHash, false);
      }
    }
  }

  public static bool IsProtected(WearNTear? wnt)
  {
    if (wnt == null || wnt.m_nview == null || !wnt.m_nview.IsValid())
    {
      return false;
    }

    var zdo = wnt.m_nview.GetZDO();
    if (zdo == null || !zdo.IsValid())
    {
      return false;
    }

    LegacyZdoKeyMapper.MigrateFabricationKeys(RailZdoMigration.CreateAdapter(zdo));
    return _protectedZdoIds.Contains(zdo.m_uid) || zdo.GetBool(FabricationProtectedZdoHash, false);
  }
}

[ExcludeFromCodeCoverage]
[HarmonyPatch(typeof(WearNTear))]
public static class FabricationWearNTear_Patches
{
  [HarmonyPatch(nameof(WearNTear.UpdateSupport))]
  [HarmonyPrefix]
  private static bool UpdateSupport_Prefix(WearNTear __instance)
  {
    return !FabricationWearNTearGuard.IsProtected(__instance);
  }

  [HarmonyPatch(nameof(WearNTear.UpdateWear))]
  [HarmonyPrefix]
  private static bool UpdateWear_Prefix(WearNTear __instance)
  {
    return !FabricationWearNTearGuard.IsProtected(__instance);
  }

  [HarmonyPatch(nameof(WearNTear.ApplyDamage))]
  [HarmonyPrefix]
  private static bool ApplyDamage_Prefix(WearNTear __instance)
  {
    return !FabricationWearNTearGuard.IsProtected(__instance);
  }

  [HarmonyPatch(nameof(WearNTear.Destroy))]
  [HarmonyPrefix]
  private static bool Destroy_Prefix(WearNTear __instance)
  {
    return !FabricationWearNTearGuard.IsProtected(__instance);
  }
}
