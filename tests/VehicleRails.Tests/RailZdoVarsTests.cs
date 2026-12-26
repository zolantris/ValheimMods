using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailZdoVarsTests
{
  private sealed class InMemoryRailZdoKeyStore : IRailZdoKeyStore
  {
    public readonly Dictionary<string, string> Strings = new();
    public readonly Dictionary<string, float> Floats = new();
    public readonly Dictionary<string, int> Ints = new();
    public readonly Dictionary<string, bool> Bools = new();
    public readonly Dictionary<string, Vector3> Vec3s = new();

    public bool TryGetString(string key, out string value) => Strings.TryGetValue(key, out value!);
    public void SetString(string key, string value) => Strings[key] = value;
    public void RemoveString(string key) => Strings.Remove(key);

    public bool TryGetFloat(string key, out float value) => Floats.TryGetValue(key, out value);
    public void SetFloat(string key, float value) => Floats[key] = value;
    public void RemoveFloat(string key) => Floats.Remove(key);

    public bool TryGetInt(string key, out int value) => Ints.TryGetValue(key, out value);
    public void SetInt(string key, int value) => Ints[key] = value;
    public void RemoveInt(string key) => Ints.Remove(key);

    public bool TryGetBool(string key, out bool value) => Bools.TryGetValue(key, out value);
    public void SetBool(string key, bool value) => Bools[key] = value;
    public void RemoveBool(string key) => Bools.Remove(key);

    public bool TryGetVec3(string key, out Vector3 value) => Vec3s.TryGetValue(key, out value);
    public void SetVec3(string key, Vector3 value) => Vec3s[key] = value;
    public void RemoveVec3(string key) => Vec3s.Remove(key);
  }

  [Test]
  public void MigrateRailKeys_NullStore_ReturnsZero()
  {
    Assert.That(LegacyZdoKeyMapper.MigrateRailKeys(null!), Is.EqualTo(0));
  }

  [Test]
  public void MigrateRailKeys_EmptyStore_ReturnsZero()
  {
    var store = new InMemoryRailZdoKeyStore();
    Assert.That(LegacyZdoKeyMapper.MigrateRailKeys(store), Is.EqualTo(0));
  }

  [Test]
  public void MigrateRailKeys_MigratesAllLegacyKeysAndRemovesOldOnes()
  {
    var store = new InMemoryRailZdoKeyStore();
    store.Strings["VV_RailCarId"] = "railcar_1_2";
    store.Strings["VV_RailStationId"] = "station_1_3";
    store.Strings["VV_RailStationName"] = "Main Hub";
    store.Strings["VV_RailPoleId"] = "pole_1_4";
    store.Strings["VV_RailPoleLineId"] = "line-A";

    store.Floats["VV_RailHeightOffset"] = 2.5f;
    store.Floats["VV_RailYawSmoothing"] = 0.75f;
    store.Floats["VV_RailMinHeight"] = 12f;

    store.Ints["VV_RailAlignMode"] = 1;

    store.Bools["VV_RailUseMinHeight"] = true;
    store.Bools["VV_RailDisableDamageColliders"] = false;

    store.Vec3s["VV_RailCarDockOffset"] = new Vector3(1f, 2f, 3f);
    store.Vec3s["VV_RailDockOffset"] = new Vector3(5.5f, 0f, 0f);

    var count = LegacyZdoKeyMapper.MigrateRailKeys(store);

    Assert.That(count, Is.EqualTo(13));
    Assert.That(store.Strings[RailZdoVars.RailCarId], Is.EqualTo("railcar_1_2"));
    Assert.That(store.Strings[RailZdoVars.RailStationId], Is.EqualTo("station_1_3"));
    Assert.That(store.Strings[RailZdoVars.RailStationName], Is.EqualTo("Main Hub"));
    Assert.That(store.Strings[RailZdoVars.RailPoleId], Is.EqualTo("pole_1_4"));
    Assert.That(store.Strings[RailZdoVars.RailPoleLineId], Is.EqualTo("line-A"));
    Assert.That(store.Floats[RailZdoVars.RailHeightOffset], Is.EqualTo(2.5f));
    Assert.That(store.Floats[RailZdoVars.RailYawSmoothing], Is.EqualTo(0.75f));
    Assert.That(store.Floats[RailZdoVars.RailMinHeight], Is.EqualTo(12f));
    Assert.That(store.Ints[RailZdoVars.RailAlignMode], Is.EqualTo(1));
    Assert.That(store.Bools[RailZdoVars.RailUseMinHeight], Is.True);
    Assert.That(store.Bools[RailZdoVars.RailDisableDamageColliders], Is.False);
    Assert.That(store.Vec3s[RailZdoVars.RailCarDockOffset], Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(store.Vec3s[RailZdoVars.RailDockOffset], Is.EqualTo(new Vector3(5.5f, 0f, 0f)));

    Assert.That(store.Strings.ContainsKey("VV_RailCarId"), Is.False);
    Assert.That(store.Floats.ContainsKey("VV_RailHeightOffset"), Is.False);
    Assert.That(store.Ints.ContainsKey("VV_RailAlignMode"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_RailUseMinHeight"), Is.False);
    Assert.That(store.Vec3s.ContainsKey("VV_RailDockOffset"), Is.False);
  }

  [Test]
  public void MigrateRailKeys_PreservesExistingCanonicalValuesWhileRemovingLegacy()
  {
    var store = new InMemoryRailZdoKeyStore();
    store.Strings["VV_RailStationName"] = "Old Name";
    store.Strings[RailZdoVars.RailStationName] = "New Name";
    store.Floats["VV_RailHeightOffset"] = 99f;
    store.Floats[RailZdoVars.RailHeightOffset] = 1f;
    store.Ints["VV_RailAlignMode"] = 2;
    store.Ints[RailZdoVars.RailAlignMode] = 0;
    store.Bools["VV_RailUseMinHeight"] = true;
    store.Bools[RailZdoVars.RailUseMinHeight] = false;
    store.Vec3s["VV_RailDockOffset"] = Vector3.one;
    store.Vec3s[RailZdoVars.RailDockOffset] = Vector3.zero;

    var count = LegacyZdoKeyMapper.MigrateRailKeys(store);

    Assert.That(count, Is.EqualTo(5));
    Assert.That(store.Strings[RailZdoVars.RailStationName], Is.EqualTo("New Name"));
    Assert.That(store.Floats[RailZdoVars.RailHeightOffset], Is.EqualTo(1f));
    Assert.That(store.Ints[RailZdoVars.RailAlignMode], Is.EqualTo(0));
    Assert.That(store.Bools[RailZdoVars.RailUseMinHeight], Is.False);
    Assert.That(store.Vec3s[RailZdoVars.RailDockOffset], Is.EqualTo(Vector3.zero));
    Assert.That(store.Strings.ContainsKey("VV_RailStationName"), Is.False);
  }
}
