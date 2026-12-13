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
  public void MigrateLegacyKeys_NullStore_ReturnsZero()
  {
    Assert.That(RailZdoVars.MigrateLegacyKeys(null!), Is.EqualTo(0));
  }

  [Test]
  public void MigrateLegacyKeys_EmptyStore_ReturnsZero()
  {
    var store = new InMemoryRailZdoKeyStore();
    Assert.That(RailZdoVars.MigrateLegacyKeys(store), Is.EqualTo(0));
  }

  [Test]
  public void MigrateLegacyKeys_MigratesAllLegacyKeysAndRemovesOldOnes()
  {
    var store = new InMemoryRailZdoKeyStore();
    store.Strings[RailZdoVars.LegacyRailCarId] = "railcar_1_2";
    store.Strings[RailZdoVars.LegacyRailStationId] = "station_1_3";
    store.Strings[RailZdoVars.LegacyRailStationName] = "Main Hub";
    store.Strings[RailZdoVars.LegacyRailPoleId] = "pole_1_4";
    store.Strings[RailZdoVars.LegacyRailPoleLineId] = "line-A";

    store.Floats[RailZdoVars.LegacyRailHeightOffset] = 2.5f;
    store.Floats[RailZdoVars.LegacyRailYawSmoothing] = 0.75f;
    store.Floats[RailZdoVars.LegacyRailMinHeight] = 12f;

    store.Ints[RailZdoVars.LegacyRailAlignMode] = 1;

    store.Bools[RailZdoVars.LegacyRailUseMinHeight] = true;
    store.Bools[RailZdoVars.LegacyRailDisableDamageColliders] = false;

    store.Vec3s[RailZdoVars.LegacyRailCarDockOffset] = new Vector3(1f, 2f, 3f);
    store.Vec3s[RailZdoVars.LegacyRailDockOffset] = new Vector3(5.5f, 0f, 0f);

    var count = RailZdoVars.MigrateLegacyKeys(store);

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

    Assert.That(store.Strings.ContainsKey(RailZdoVars.LegacyRailCarId), Is.False);
    Assert.That(store.Floats.ContainsKey(RailZdoVars.LegacyRailHeightOffset), Is.False);
    Assert.That(store.Ints.ContainsKey(RailZdoVars.LegacyRailAlignMode), Is.False);
    Assert.That(store.Bools.ContainsKey(RailZdoVars.LegacyRailUseMinHeight), Is.False);
    Assert.That(store.Vec3s.ContainsKey(RailZdoVars.LegacyRailDockOffset), Is.False);
  }

  [Test]
  public void MigrateLegacyKeys_PreservesExistingCanonicalValuesWhileRemovingLegacy()
  {
    var store = new InMemoryRailZdoKeyStore();
    store.Strings[RailZdoVars.LegacyRailStationName] = "Old Name";
    store.Strings[RailZdoVars.RailStationName] = "New Name";
    store.Floats[RailZdoVars.LegacyRailHeightOffset] = 99f;
    store.Floats[RailZdoVars.RailHeightOffset] = 1f;
    store.Ints[RailZdoVars.LegacyRailAlignMode] = 2;
    store.Ints[RailZdoVars.RailAlignMode] = 0;
    store.Bools[RailZdoVars.LegacyRailUseMinHeight] = true;
    store.Bools[RailZdoVars.RailUseMinHeight] = false;
    store.Vec3s[RailZdoVars.LegacyRailDockOffset] = Vector3.one;
    store.Vec3s[RailZdoVars.RailDockOffset] = Vector3.zero;

    var count = RailZdoVars.MigrateLegacyKeys(store);

    Assert.That(count, Is.EqualTo(5));
    Assert.That(store.Strings[RailZdoVars.RailStationName], Is.EqualTo("New Name"));
    Assert.That(store.Floats[RailZdoVars.RailHeightOffset], Is.EqualTo(1f));
    Assert.That(store.Ints[RailZdoVars.RailAlignMode], Is.EqualTo(0));
    Assert.That(store.Bools[RailZdoVars.RailUseMinHeight], Is.False);
    Assert.That(store.Vec3s[RailZdoVars.RailDockOffset], Is.EqualTo(Vector3.zero));
    Assert.That(store.Strings.ContainsKey(RailZdoVars.LegacyRailStationName), Is.False);
  }
}
