using System.Linq;
using HarmonyLib;
using Zolantris.ModUtils;

namespace Eldritch.Valheim;

public static class PatchController
{
  private static Harmony? _harmonyInstance;

  public static void Apply(string harmonyGuid)
  {
    _harmonyInstance = new Harmony(harmonyGuid);

    HarmonyHelper.TryPatchAll(_harmonyInstance,
      typeof(Patch_Humanoid),
      typeof(Patch_Character)
    );
  }

  public static void UnpatchSelf()
  {
    if (_harmonyInstance == null) return;
    foreach (var method in _harmonyInstance.GetPatchedMethods().ToArray())
    {
      _harmonyInstance.Unpatch(method, HarmonyPatchType.All, _harmonyInstance.Id);
    }
  }
}