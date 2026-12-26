using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Tests.Fabrication;

[TestFixture]
public class FabricationZdoVarsTests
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
    Assert.That(FabricationZdoVars.BuildZoneOffset, Does.StartWith("ValheimVehicles_"));
    Assert.That(FabricationZdoVars.BuildZoneYaw, Does.StartWith("ValheimVehicles_"));
    Assert.That(FabricationZdoVars.BuildZoneSet, Does.StartWith("ValheimVehicles_"));
    Assert.That(FabricationZdoVars.PinnedBlueprint, Does.StartWith("ValheimVehicles_"));
    Assert.That(FabricationZdoVars.SpawnVehicleType, Does.StartWith("ValheimVehicles_"));
    Assert.That(FabricationZdoVars.FabricationProtected, Does.StartWith("ValheimVehicles_"));
  }

  [Test]
  public void MigrateFabricationKeys_NullStore_ReturnsZero()
  {
    Assert.That(LegacyZdoKeyMapper.MigrateFabricationKeys(null!), Is.EqualTo(0));
  }

  [Test]
  public void Migrate_NullMappingsOrUnknownType_ReturnsZero()
  {
    var store = new InMemoryZdoKeyStore();
    Assert.That(LegacyZdoKeyMapper.Migrate(store, null!), Is.EqualTo(0));
    Assert.That(
      LegacyZdoKeyMapper.Migrate(store, new[] { new LegacyZdoKeyMapping("VV_Unknown", "ValheimVehicles_Unknown", (ZdoKeyValueType)99) }),
      Is.EqualTo(0));
  }

  [Test]
  public void MigrateFabricationKeys_EmptyStore_ReturnsZero()
  {
    var store = new InMemoryZdoKeyStore();
    Assert.That(LegacyZdoKeyMapper.MigrateFabricationKeys(store), Is.EqualTo(0));
  }

  [Test]
  public void MigrateFabricationKeys_MigratesAllLegacyKeysAndRemovesThem()
  {
    var store = new InMemoryZdoKeyStore();
    store.Vec3s["VV_Fab_BuildZoneOffset"] = new Vector3(1f, 2f, 12f);
    store.Floats["VV_Fab_BuildZoneYaw"] = 45f;
    store.Bools["VV_Fab_BuildZoneSet"] = true;
    store.Bools["VV_FabricationProtected"] = true;

    var count = LegacyZdoKeyMapper.MigrateFabricationKeys(store);

    Assert.That(count, Is.EqualTo(4));
    Assert.That(store.Vec3s[FabricationZdoVars.BuildZoneOffset], Is.EqualTo(new Vector3(1f, 2f, 12f)));
    Assert.That(store.Floats[FabricationZdoVars.BuildZoneYaw], Is.EqualTo(45f));
    Assert.That(store.Bools[FabricationZdoVars.BuildZoneSet], Is.True);
    Assert.That(store.Bools[FabricationZdoVars.FabricationProtected], Is.True);

    Assert.That(store.Vec3s.ContainsKey("VV_Fab_BuildZoneOffset"), Is.False);
    Assert.That(store.Floats.ContainsKey("VV_Fab_BuildZoneYaw"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_Fab_BuildZoneSet"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_FabricationProtected"), Is.False);
  }

  [Test]
  public void MigrateFabricationKeys_DoesNotOverwriteExistingCanonicalKeys()
  {
    var store = new InMemoryZdoKeyStore();
    store.Vec3s["VV_Fab_BuildZoneOffset"] = Vector3.one;
    store.Vec3s[FabricationZdoVars.BuildZoneOffset] = Vector3.zero;
    store.Floats["VV_Fab_BuildZoneYaw"] = 90f;
    store.Floats[FabricationZdoVars.BuildZoneYaw] = 15f;
    store.Bools["VV_Fab_BuildZoneSet"] = false;
    store.Bools[FabricationZdoVars.BuildZoneSet] = true;

    var count = LegacyZdoKeyMapper.MigrateFabricationKeys(store);

    Assert.That(count, Is.EqualTo(3));
    Assert.That(store.Vec3s[FabricationZdoVars.BuildZoneOffset], Is.EqualTo(Vector3.zero));
    Assert.That(store.Floats[FabricationZdoVars.BuildZoneYaw], Is.EqualTo(15f));
    Assert.That(store.Bools[FabricationZdoVars.BuildZoneSet], Is.True);
    Assert.That(store.Vec3s.ContainsKey("VV_Fab_BuildZoneOffset"), Is.False);
    Assert.That(store.Floats.ContainsKey("VV_Fab_BuildZoneYaw"), Is.False);
    Assert.That(store.Bools.ContainsKey("VV_Fab_BuildZoneSet"), Is.False);
  }
}
