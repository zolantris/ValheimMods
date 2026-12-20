using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using DirectWorld.Config;

namespace DirectWorld;

[BepInPlugin(BepInGuid, ModName, Version)]
public class DirectWorldPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string Version = "1.0.0";
  public const string ModName = "DirectWorld";
  public const string BepInGuid = $"{Author}.{ModName}";
  public static string HarmonyGuid => BepInGuid;
  private static Harmony _harmony = null!;
  public static ManualLogSource Log { get; private set; } = null!;

  public const string ModDescription =
    "Valheim Mod for rapid world startup and server joining without UI interaction";

  public const string CopyRight = "Copyright © 2024, GNU-v3 licensed";

  [ExcludeFromCodeCoverage( /* Justification = "BepInEx lifecycle adapter binds configuration and registers Harmony patches." */)]
  public void Awake()
  {
    Log = Logger;
#if DEBUG
    DirectWorldConfig.BindConfig(Config, null!);
#endif
    _harmony = new Harmony(HarmonyGuid);
    _harmony.PatchAll(typeof(Patches.DirectWorld_Patch));
    Log.LogInfo(
      $"DirectWorld applied {_harmony.GetPatchedMethods().Count()} Harmony methods.");
  }
}
