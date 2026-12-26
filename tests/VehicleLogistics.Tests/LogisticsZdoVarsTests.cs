using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsZdoVarsTests
{
  private sealed class InMemoryZdoKeyStore : IRailZdoKeyStore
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
  public void CanonicalKeys_AllUseValheimVehiclesPrefix()
  {
    Assert.That(LogisticsZdoVars.CrateId, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.Role, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.SettingsJson, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.LoopFlagged, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.LoopReason, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.LoopItem, Does.StartWith("ValheimVehicles_"));
    Assert.That(LogisticsZdoVars.InsufficientPower, Does.StartWith("ValheimVehicles_"));
  }

  [Test]
  public void MigrateLogisticsKeys_NullStore_ReturnsZero()
  {
    Assert.That(LegacyZdoKeyMapper.MigrateLogisticsKeys(null!), Is.EqualTo(0));
  }

  [Test]
  public void MigrateLogisticsKeys_EmptyStore_ReturnsZero()
  {
    var store = new InMemoryZdoKeyStore();
    Assert.That(LegacyZdoKeyMapper.MigrateLogisticsKeys(store), Is.EqualTo(0));
  }

  [Test]
  public void MigrateLogisticsKeys_MigratesAllLegacyKeysAndRemovesThem()
  {
    var store = new InMemoryZdoKeyStore();
    store.Strings["VV_LogisticsCrateId"] = "crate_1_2";
    store.Ints["VV_LogisticsRole"] = 2;
    store.Strings["VV_LogisticsSettingsJson"] = "{\"Enabled\":true}";
    store.Bools["VV_LogisticsLoopFlagged"] = true;
    store.Strings["VV_LogisticsLoopReason"] = "cycle";
    store.Strings["VV_LogisticsLoopItem"] = "Wood";
    store.Bools["VV_LogisticsInsufficientPower"] = true;

    var count = LegacyZdoKeyMapper.MigrateLogisticsKeys(store);

    Assert.That(count, Is.EqualTo(7));
    Assert.That(store.Strings[LogisticsZdoVars.CrateId], Is.EqualTo("crate_1_2"));
    Assert.That(store.Ints[LogisticsZdoVars.Role], Is.EqualTo(2));
    Assert.That(store.Strings[LogisticsZdoVars.SettingsJson], Is.EqualTo("{\"Enabled\":true}"));
    Assert.That(store.Bools[LogisticsZdoVars.LoopFlagged], Is.True);
    Assert.That(store.Strings[LogisticsZdoVars.LoopReason], Is.EqualTo("cycle"));
    Assert.That(store.Strings[LogisticsZdoVars.LoopItem], Is.EqualTo("Wood"));
    Assert.That(store.Bools[LogisticsZdoVars.InsufficientPower], Is.True);

    Assert.That(store.Strings.ContainsKey("VV_LogisticsCrateId"), Is.False);
    Assert.That(store.Ints.ContainsKey("VV_LogisticsRole"), Is.False);
    Assert.That(store.Strings.ContainsKey("VV_LogisticsSettingsJson"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_LogisticsLoopFlagged"), Is.False);
    Assert.That(store.Strings.ContainsKey("VV_LogisticsLoopReason"), Is.False);
    Assert.That(store.Strings.ContainsKey("VV_LogisticsLoopItem"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_LogisticsInsufficientPower"), Is.False);
  }

  [Test]
  public void MigrateLogisticsKeys_DoesNotOverwriteExistingCanonicalKeys()
  {
    var store = new InMemoryZdoKeyStore();
    store.Strings["VV_LogisticsCrateId"] = "old_crate";
    store.Strings[LogisticsZdoVars.CrateId] = "new_crate";
    store.Ints["VV_LogisticsRole"] = 0;
    store.Ints[LogisticsZdoVars.Role] = 3;
    store.Bools["VV_LogisticsLoopFlagged"] = true;
    store.Bools[LogisticsZdoVars.LoopFlagged] = false;

    var count = LegacyZdoKeyMapper.MigrateLogisticsKeys(store);

    Assert.That(count, Is.EqualTo(3));
    Assert.That(store.Strings[LogisticsZdoVars.CrateId], Is.EqualTo("new_crate"));
    Assert.That(store.Ints[LogisticsZdoVars.Role], Is.EqualTo(3));
    Assert.That(store.Bools[LogisticsZdoVars.LoopFlagged], Is.False);
    Assert.That(store.Strings.ContainsKey("VV_LogisticsCrateId"), Is.False);
    Assert.That(store.Ints.ContainsKey("VV_LogisticsRole"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_LogisticsLoopFlagged"), Is.False);
  }
}
