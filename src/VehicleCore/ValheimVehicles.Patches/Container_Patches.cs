using HarmonyLib;
using ValheimVehicles.ModSupport;

namespace ValheimVehicles.Patches;

/// <summary>
/// Patches for all Valheim Containers which are not easy to track without a patch.
/// </summary>
public static class Container_Patches
{
  [HarmonyPatch(typeof(Container), nameof(Container.Awake))]
  [HarmonyPostfix]
  public static void Container_OnAwake(Container __instance)
  {
    if (__instance == null) return;
    ValheimContainerTracker.AddContainer(__instance);
  }

  /// <summary>
  /// Detaches tracked container listeners BEFORE Container.OnDestroyed() runs DropAllItems() ->
  /// Inventory.RemoveAll() -> Inventory.Changed(), ensuring no controller callback fires on a
  /// container mid-destruction.
  /// </summary>
  [HarmonyPatch(typeof(Container), nameof(Container.OnDestroyed))]
  [HarmonyPrefix]
  public static void Container_OnDestroyed_Prefix(Container __instance)
  {
    if (ReferenceEquals(__instance, null)) return;
    ValheimContainerTracker.RemoveContainer(__instance);
  }

  [HarmonyPatch(typeof(Container), nameof(Container.OnDestroyed))]
  [HarmonyPostfix]
  public static void Container_OnDestroyed(Container __instance)
  {
    if (ReferenceEquals(__instance, null)) return;
    ValheimContainerTracker.RemoveContainer(__instance);
  }
}
