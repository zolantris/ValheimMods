using System.Reflection;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;

namespace ValheimVehicles.Tests;

[SetUpFixture]
public class JotunnManagerStaticCtorGuard
{
  private static Harmony? _guardHarmony;

  [OneTimeSetUp]
  public void GuardJotunnManagerStaticConstructors()
  {
    if (_guardHarmony != null) return;
    _guardHarmony = new Harmony("com.valheimvehicles.tests.jotunn.cctor.guard");
    var skip = new HarmonyMethod(typeof(JotunnManagerStaticCtorGuard), nameof(SkipStaticCtor));
    TryPatch(_guardHarmony, typeof(PrefabManager).TypeInitializer, skip);
    TryPatch(_guardHarmony, typeof(ItemManager).TypeInitializer, skip);
    TryPatch(_guardHarmony, typeof(PieceManager).TypeInitializer, skip);
    TryPatch(_guardHarmony, typeof(GUIManager).TypeInitializer, skip);
  }

  private static void TryPatch(Harmony harmony, MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null) return;
    try { harmony.Patch(target, prefix: prefix); }
    catch { /* already initialized or patched */ }
  }

  private static bool SkipStaticCtor() => false;
}
