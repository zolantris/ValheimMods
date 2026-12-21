using System;
using HarmonyLib;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace Zolantris.Shared
{
  public static class HarmonyHelper
  {
#if DEBUG
    private const bool IsDebug = true;
#else
  private const bool IsDebug = false;
#endif
    public static Action<Harmony, Type>? PatchAllOverride;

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
          harmonyInstance.CreateClassProcessor(type).Patch();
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