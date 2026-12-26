using System;
using HarmonyLib;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace Zolantris.ModUtils
{
  public static class HarmonyHelper
  {
#if DEBUG
    private const bool IsDebug = true;
#else
  private const bool IsDebug = false;
#endif
    public static Action<Harmony, Type>? PatchAllOverride;

    private static readonly Action<Harmony, Type> PatchClass =
      ResolveClassPatcher<Harmony>((harmony, type) => harmony.CreateClassProcessor(type).Patch());

    /// <summary>
    /// Prefers HarmonyX's <c>PatchAll(Type)</c> (the in-game runtime), which also patches classes without a
    /// class-level [HarmonyPatch]. <c>CreateClassProcessor(type)</c> silently skips those, so it is only the
    /// fallback for Harmony builds lacking that overload (Lib.Harmony in headless tests).
    /// </summary>
    public static Action<THarmony, Type> ResolveClassPatcher<THarmony>(Action<THarmony, Type> fallback)
      where THarmony : class
    {
      var patchAll = typeof(THarmony).GetMethod("PatchAll", new[] { typeof(Type) });
      return patchAll == null
        ? fallback
        : (Action<THarmony, Type>)patchAll.CreateDelegate(typeof(Action<THarmony, Type>));
    }

    /// <summary>
    /// Safely patches all annotated methods in the specified class. This will ensure the mod does not
    /// </summary>
    /// <param name="harmonyInstance">Harmony instance.</param>
    /// <param name="type">Class containing Harmony patch methods.</param>
    public static void TryPatchAll(Harmony harmonyInstance, Type type)
    {
      try
      {
        if (PatchAllOverride != null)
        {
          PatchAllOverride(harmonyInstance, type);
        }
        else
        {
          PatchClass(harmonyInstance, type);
        }
        if (IsDebug)
        {
          LoggerProvider.LogDebug($"[Harmony] Successfully patched: {type.Name}");
        }
      }
      catch (Exception ex)
      {
        LoggerProvider.LogError($"[Harmony] Failed to patch: {type.Name}\n{ex}");
      }
    }

    public static void TryPatchAll(Harmony harmonyInstance, params Type[] patchTypes)
    {
      foreach (var type in patchTypes)
      {
        TryPatchAll(harmonyInstance, type);
      }
    }
  }
}