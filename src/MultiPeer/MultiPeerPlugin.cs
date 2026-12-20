using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace MultiPeer;

[BepInPlugin(BepInGuid, ModName, Version)]
[BepInDependency("zolantris.DirectWorld", BepInDependency.DependencyFlags.SoftDependency)]
public class MultiPeerPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string Version = "1.0.0";
  public const string ModName = "MultiPeer";
  public const string BepInGuid = $"{Author}.{ModName}";
  public static string HarmonyGuid => BepInGuid;
  private static Harmony _harmony = null!;
  public static ManualLogSource Log { get; private set; } = null!;

  public const string ModDescription =
    "Valheim dev mod for local multi-peer identity, admin simulation, and debugger-safe networking";

  public const string CopyRight = "Copyright © 2026, GNU-v3 licensed";

  [ExcludeFromCodeCoverage( /* Justification = "BepInEx lifecycle adapter binds configuration and registers Harmony patches." */)]
  public void Awake()
  {
    Log = Logger;
    MultiPeerConfig.Initialize(Log);
    _harmony = new Harmony(HarmonyGuid);
    foreach (var patchType in typeof(Patches.MultiPeerPatches)
               .GetNestedTypes(BindingFlags.NonPublic |
                               BindingFlags.Public |
                               BindingFlags.Static))
    {
      _harmony.PatchAll(patchType);
    }
    Log.LogInfo(
      $"MultiPeer applied {_harmony.GetPatchedMethods().Count()} Harmony methods.");
  }
}
