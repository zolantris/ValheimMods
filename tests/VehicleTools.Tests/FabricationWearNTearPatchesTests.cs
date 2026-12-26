using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class FabricationWearNTearPatchesTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private readonly List<ZDO> _createdZdos = new();
  private object? _prevZNet;
  private object? _prevIsServer;
  private object? _prevZdoMan;

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private static readonly FieldInfo ProtectedSetField =
    typeof(FabricationWearNTearGuard).GetField("_protectedZdoIds", AnyMember)!;

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", AnyMember)!;

  private static bool SkipPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.fabwearntear.{Guid.NewGuid():N}");
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: new HarmonyMethod(typeof(FabricationWearNTearPatchesTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: new HarmonyMethod(typeof(FabricationWearNTearPatchesTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(WearNTear), "Awake"), prefix: new HarmonyMethod(typeof(FabricationWearNTearPatchesTests), nameof(SkipPrefix)));

    _prevZNet = ZNetInstanceField?.GetValue(null);
    _prevIsServer = ZNetIsServerField != null && ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;
    _prevZdoMan = ZdoManInstanceField?.GetValue(null);

    var fakeZnet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetIsServerField?.SetValue(ZNetIsServerField.IsStatic ? null : fakeZnet, false);
    ZNetInstanceField?.SetValue(null, fakeZnet);

    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(fakeZdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(fakeZdoMan, 100L);
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(fakeZdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField?.SetValue(null, fakeZdoMan);

    ClearProtectedSet();
    _createdZdos.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    ClearProtectedSet();
    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();
    ZdoManInstanceField?.SetValue(null, _prevZdoMan);
    if (ZNetIsServerField != null && ZNetIsServerField.IsStatic)
    {
      ZNetIsServerField.SetValue(null, _prevIsServer);
    }
    ZNetInstanceField?.SetValue(null, _prevZNet);
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static void ClearProtectedSet()
  {
    ((HashSet<ZDOID>)ProtectedSetField.GetValue(null)!).Clear();
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(99L, id);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject go, ZNetView nview, WearNTear? wnt, ZDO? zdo) CreatePiece(uint zdoId, bool withWnt = true, bool withZdo = true)
  {
    var go = new GameObject($"FabPiece_{zdoId}");
    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    ZDO? zdo = null;
    if (withZdo)
    {
      zdo = CreateZdo(zdoId);
      ZNetViewZdoField.SetValue(nview, zdo);
    }

    WearNTear? wnt = null;
    if (withWnt)
    {
      wnt = (WearNTear)FormatterServices.GetUninitializedObject(typeof(WearNTear));
      _unity.Registry.RegisterComponent(go, wnt);
      AccessTools.Field(typeof(WearNTear), "m_nview")!.SetValue(wnt, nview);
      wnt.enabled = true;
    }

    return (go, nview, wnt, zdo);
  }

  private static bool InvokePatchPrefix(string methodName, WearNTear? wnt)
  {
    var method = typeof(FabricationWearNTear_Patches).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)!;
    return (bool)method.Invoke(null, new object?[] { wnt })!;
  }

  [Test]
  public void MarkAndUnmarkProtected_HandleNullAndInvalidInputsSafely()
  {
    Assert.DoesNotThrow(() => FabricationWearNTearGuard.MarkProtected(null));
    Assert.DoesNotThrow(() => FabricationWearNTearGuard.UnmarkProtected(null));
    Assert.That(FabricationWearNTearGuard.IsProtected(null), Is.False);

    var (_, invalidNview, wnt, _) = CreatePiece(1u, withWnt: true, withZdo: false);
    Assert.DoesNotThrow(() => FabricationWearNTearGuard.MarkProtected(invalidNview));
    Assert.That(wnt!.enabled, Is.False);
    Assert.That(FabricationWearNTearGuard.IsProtected(wnt), Is.False);

    Assert.DoesNotThrow(() => FabricationWearNTearGuard.UnmarkProtected(invalidNview));
    Assert.That(wnt.enabled, Is.True);

    var orphanWnt = (WearNTear)FormatterServices.GetUninitializedObject(typeof(WearNTear));
    _unity.Registry.RegisterComponent(new GameObject("OrphanWnt"), orphanWnt);
    AccessTools.Field(typeof(WearNTear), "m_nview")!.SetValue(orphanWnt, null);
    Assert.That(FabricationWearNTearGuard.IsProtected(orphanWnt), Is.False);
  }

  [Test]
  public void MarkProtected_DisablesWearNTearSetsZdoFlagAndProtectsUntilUnmarked()
  {
    var (_, nview, wnt, zdo) = CreatePiece(10u, withWnt: true, withZdo: true);

    FabricationWearNTearGuard.MarkProtected(nview);

    Assert.That(wnt!.enabled, Is.False);
    Assert.That(zdo!.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, false), Is.True);
    Assert.That(FabricationWearNTearGuard.IsProtected(wnt), Is.True);

    // Clearing in-memory set must still report protected via ZDO flag.
    ClearProtectedSet();
    Assert.That(FabricationWearNTearGuard.IsProtected(wnt), Is.True);

    FabricationWearNTearGuard.UnmarkProtected(nview);

    Assert.That(wnt.enabled, Is.True);
    Assert.That(zdo.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, true), Is.False);
    Assert.That(FabricationWearNTearGuard.IsProtected(wnt), Is.False);
  }

  [Test]
  public void MarkAndUnmarkProtected_WithoutWearNTearComponent_StillUpdatesZdoFlag()
  {
    var (go, nview, _, zdo) = CreatePiece(11u, withWnt: false, withZdo: true);

    FabricationWearNTearGuard.MarkProtected(nview);
    Assert.That(zdo!.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, false), Is.True);

    FabricationWearNTearGuard.UnmarkProtected(nview);
    Assert.That(zdo.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, true), Is.False);
    Assert.That(go != null, Is.True);
  }

  [Test]
  public void IsProtected_And_UnmarkProtected_MigrateLegacyFabricationProtectedKey()
  {
    const string legacyKey = "VV_FabricationProtected";
    var legacyHash = Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode(legacyKey);
    var sInts = (System.Collections.IDictionary)AccessTools.Field(typeof(ZDOExtraData), "s_ints")!.GetValue(null)!;

    var (_, _, wnt, zdo) = CreatePiece(20u, withWnt: true, withZdo: true);
    zdo!.Set(legacyHash, true);

    Assert.That(FabricationWearNTearGuard.IsProtected(wnt), Is.True);
    Assert.That(zdo.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, false), Is.True);
    var ints = sInts.Contains(zdo.m_uid) ? sInts[zdo.m_uid] as System.Collections.IDictionary : null;
    Assert.That(ints != null && ints.Contains(legacyHash), Is.False);

    var (_, nview2, _, zdo2) = CreatePiece(21u, withWnt: true, withZdo: true);
    zdo2!.Set(legacyHash, true);
    FabricationWearNTearGuard.UnmarkProtected(nview2);
    Assert.That(zdo2.GetBool(FabricationWearNTearGuard.FabricationProtectedZdoHash, true), Is.False);
    var ints2 = sInts.Contains(zdo2.m_uid) ? sInts[zdo2.m_uid] as System.Collections.IDictionary : null;
    Assert.That(ints2 != null && ints2.Contains(legacyHash), Is.False);
  }

  [Test]
  public void PatchPrefixes_SkipExecutionWhenProtectedAndAllowWhenUnprotected()
  {
    var (_, nview, wnt, _) = CreatePiece(30u, withWnt: true, withZdo: true);
    var prefixes = new[]
    {
      "UpdateSupport_Prefix",
      "UpdateWear_Prefix",
      "ApplyDamage_Prefix",
      "Destroy_Prefix"
    };

    foreach (var prefix in prefixes)
    {
      Assert.That(InvokePatchPrefix(prefix, wnt), Is.True, $"{prefix} should allow unprotected piece.");
      Assert.That(InvokePatchPrefix(prefix, null), Is.True, $"{prefix} should allow null WearNTear.");
    }

    FabricationWearNTearGuard.MarkProtected(nview);

    foreach (var prefix in prefixes)
    {
      Assert.That(InvokePatchPrefix(prefix, wnt), Is.False, $"{prefix} should block protected piece.");
    }

    FabricationWearNTearGuard.UnmarkProtected(nview);

    foreach (var prefix in prefixes)
    {
      Assert.That(InvokePatchPrefix(prefix, wnt), Is.True, $"{prefix} should allow piece after unmarking.");
    }
  }
}
