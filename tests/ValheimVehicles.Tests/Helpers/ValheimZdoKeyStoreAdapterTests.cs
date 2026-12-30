using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class ValheimZdoKeyStoreAdapterTests
{
  private static readonly FieldInfo ZdoUidField =
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private ZDOID _uid;
  private ZDO _zdo = null!;

  [SetUp]
  public void SetUp()
  {
    _uid = new ZDOID(777L, 888u);
    _zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoUidField.SetValue(_zdo, _uid);
    ZDOExtraData.Release(_zdo, _uid);
  }

  [TearDown]
  public void TearDown()
  {
    ZDOExtraData.Release(_zdo, _uid);
  }

  [Test]
  public void Adapter_ReadsWritesAndRemovesAllSupportedValueTypes()
  {
    var store = ValheimZdoKeyStoreAdapter.Create(_zdo);
    const string strKey = "TestKey_Str";
    const string fltKey = "TestKey_Flt";
    const string intKey = "TestKey_Int";
    const string boolKey = "TestKey_Bool";
    const string vecKey = "TestKey_Vec";

    var strHash = PowerPrefabNames.GetStableHashCode(strKey);
    var fltHash = PowerPrefabNames.GetStableHashCode(fltKey);
    var intHash = PowerPrefabNames.GetStableHashCode(intKey);
    var boolHash = PowerPrefabNames.GetStableHashCode(boolKey);
    var vecHash = PowerPrefabNames.GetStableHashCode(vecKey);

    // Missing keys return false + defaults
    Assert.That(store.TryGetString(strKey, out var s), Is.False);
    Assert.That(s, Is.EqualTo(string.Empty));
    Assert.That(store.TryGetFloat(fltKey, out var f), Is.False);
    Assert.That(f, Is.EqualTo(0f));
    Assert.That(store.TryGetInt(intKey, out var i), Is.False);
    Assert.That(i, Is.EqualTo(0));
    Assert.That(store.TryGetBool(boolKey, out var b), Is.False);
    Assert.That(b, Is.False);
    Assert.That(store.TryGetVec3(vecKey, out var v), Is.False);
    Assert.That(v, Is.EqualTo(Vector3.zero));

    // Seed maps directly via ZDOExtraData.Set
    ZDOExtraData.Set(_uid, strHash, "hello");
    ZDOExtraData.Set(_uid, fltHash, 3.5f);
    ZDOExtraData.Set(_uid, intHash, 42);
    ZDOExtraData.Set(_uid, boolHash, 1);
    ZDOExtraData.Set(_uid, vecHash, new Vector3(1f, 2f, 3f));

    Assert.That(store.TryGetString(strKey, out s), Is.True);
    Assert.That(s, Is.EqualTo("hello"));
    Assert.That(store.TryGetFloat(fltKey, out f), Is.True);
    Assert.That(f, Is.EqualTo(3.5f));
    Assert.That(store.TryGetInt(intKey, out i), Is.True);
    Assert.That(i, Is.EqualTo(42));
    Assert.That(store.TryGetBool(boolKey, out b), Is.True);
    Assert.That(b, Is.True);
    Assert.That(store.TryGetVec3(vecKey, out v), Is.True);
    Assert.That(v, Is.EqualTo(new Vector3(1f, 2f, 3f)));

    // Remove deletes each key cleanly
    store.RemoveString(strKey);
    store.RemoveFloat(fltKey);
    store.RemoveInt(intKey);
    store.RemoveBool(boolKey);
    store.RemoveVec3(vecKey);

    Assert.That(store.TryGetString(strKey, out _), Is.False);
    Assert.That(store.TryGetFloat(fltKey, out _), Is.False);
    Assert.That(store.TryGetInt(intKey, out _), Is.False);
    Assert.That(store.TryGetBool(boolKey, out _), Is.False);
    Assert.That(store.TryGetVec3(vecKey, out _), Is.False);

    Assert.That(RailZdoMigration.CreateAdapter(_zdo), Is.Not.Null);
    Assert.That(RailZdoMigration.MigrateIfNeeded(null), Is.EqualTo(0));

    var harmony = new Harmony("test.railzdomigration");
    try
    {
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
        prefix: new HarmonyMethod(typeof(ValheimZdoKeyStoreAdapterTests), nameof(ReturnTrue)));
      Assert.That(RailZdoMigration.MigrateIfNeeded(_zdo), Is.EqualTo(0));
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
    }
  }

  private static bool ReturnTrue(ref bool __result)
  {
    __result = true;
    return false;
  }
}
