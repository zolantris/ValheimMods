using System;
using BepInEx.Configuration;
using Eldritch.Valheim;
using NUnit.Framework;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class EldritchBepinExXenoDroneConfigTests
{
  private EldritchValheimTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.config");
    _scope.ClearXenoBoundKeys();
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void EditableSpawnConfig_DefaultsAndToSpawnConfig_MapAllFields()
  {
    var editable = new EditableSpawnConfig();
    Assert.That(editable.Biome, Is.EqualTo(Heightmap.Biome.Swamp));
    Assert.That(editable.SpawnChance, Is.EqualTo(100f));
    Assert.That(editable.MinGroupSize, Is.EqualTo(1));
    Assert.That(editable.MaxGroupSize, Is.EqualTo(3));
    Assert.That(editable.SpawnInterval, Is.EqualTo(200f));
    Assert.That(editable.SpawnAtDay, Is.True);
    Assert.That(editable.SpawnAtNight, Is.True);
    Assert.That(editable.MaxAltitude, Is.EqualTo(1000f));
    Assert.That(editable.MinAltitude, Is.EqualTo(0f));
    Assert.That(editable.HuntPlayer, Is.True);
    Assert.That(editable.MaxLevel, Is.EqualTo(10));

    editable.Biome = Heightmap.Biome.Plains;
    editable.SpawnChance = 42.5f;
    editable.MinGroupSize = 2;
    editable.MaxGroupSize = 5;
    editable.SpawnInterval = 900f;
    editable.SpawnAtDay = false;
    editable.SpawnAtNight = true;
    editable.MaxAltitude = 750f;
    editable.MinAltitude = 12f;
    editable.HuntPlayer = false;
    editable.MaxLevel = 4;

    var spawn = editable.ToSpawnConfig();
    Assert.That(spawn.Name, Is.EqualTo(EldritchPrefabRegistry.droneConfigName));
    Assert.That(spawn.Biome, Is.EqualTo(Heightmap.Biome.Plains));
    Assert.That(spawn.SpawnChance, Is.EqualTo(42.5f));
    Assert.That(spawn.MinGroupSize, Is.EqualTo(2));
    Assert.That(spawn.MaxGroupSize, Is.EqualTo(5));
    Assert.That(spawn.SpawnInterval, Is.EqualTo(900f));
    Assert.That(spawn.SpawnAtDay, Is.False);
    Assert.That(spawn.SpawnAtNight, Is.True);
    Assert.That(spawn.MaxAltitude, Is.EqualTo(750f));
    Assert.That(spawn.MinAltitude, Is.EqualTo(12f));
    Assert.That(spawn.HuntPlayer, Is.False);
    Assert.That(spawn.MaxLevel, Is.EqualTo(4));
  }

  [Test]
  public void OnBindConfig_BindsSpawnAndCharacterDefaultsAndRanges()
  {
    var configFile = _scope.CreateTempConfigFile();
    var sut = new EldritchBepinExXenoDroneConfig();

    sut.OnBindConfig(configFile);

    // Spawn config defaults
    Assert.That(EldritchBepinExXenoDroneConfig.Enabled.Value, Is.True);
    Assert.That(EldritchBepinExXenoDroneConfig.XenoSpawnConfig.Value, Does.Contain("SpawnChance"));
    Assert.That(EldritchBepinExXenoDroneConfig.BiomeSpawn.Value, Is.EqualTo(EldritchPrefabRegistry.DefaultBiomesAfterGlobalKey));
    Assert.That(EldritchBepinExXenoDroneConfig.BiomesAlwaysSpawn.Value, Is.EqualTo(EldritchPrefabRegistry.DefaultAlwaysSpawnInBiomes));
    Assert.That(EldritchBepinExXenoDroneConfig.GlobalKeysConditionalSpawn.Value, Is.EqualTo(GlobalKeys.defeated_goblinking));
    Assert.That(EldritchBepinExXenoDroneConfig.SpawnChance.Value, Is.EqualTo(5f));
    Assert.That(EldritchBepinExXenoDroneConfig.MinGroupSize.Value, Is.EqualTo(1));
    Assert.That(EldritchBepinExXenoDroneConfig.MaxGroupSize.Value, Is.EqualTo(3));
    Assert.That(EldritchBepinExXenoDroneConfig.SpawnInterval.Value, Is.EqualTo(600f));
    Assert.That(EldritchBepinExXenoDroneConfig.SpawnAtDay.Value, Is.True);
    Assert.That(EldritchBepinExXenoDroneConfig.SpawnAtNight.Value, Is.True);
    Assert.That(EldritchBepinExXenoDroneConfig.MaxAltitude.Value, Is.EqualTo(1000f));
    Assert.That(EldritchBepinExXenoDroneConfig.MinAltitude.Value, Is.EqualTo(0f));
    Assert.That(EldritchBepinExXenoDroneConfig.HuntPlayer.Value, Is.True);
    Assert.That(EldritchBepinExXenoDroneConfig.MaxLevel.Value, Is.EqualTo(10));

    // Character config defaults
    Assert.That(EldritchBepinExXenoDroneConfig.XenoHealth.Value, Is.EqualTo(200f));
    Assert.That(EldritchBepinExXenoDroneConfig.Speed.Value, Is.EqualTo(15f));
    Assert.That(EldritchBepinExXenoDroneConfig.XenoSwimSpeed.Value, Is.EqualTo(5f));
    Assert.That(EldritchBepinExXenoDroneConfig.RunSpeed.Value, Is.EqualTo(20f));
    Assert.That(EldritchBepinExXenoDroneConfig.XenoHealthMultiplier.Value, Is.EqualTo(1.0f));
    Assert.That(EldritchBepinExXenoDroneConfig.IsTameable.Value, Is.False);
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageTailAcid.Value, Is.EqualTo(12f));
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageTailPierce.Value, Is.EqualTo(18f));
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageTailSlash.Value, Is.EqualTo(18f));
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageArmsAcid.Value, Is.EqualTo(8f));
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageArmsPierce.Value, Is.EqualTo(10f));
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageArmsSlash.Value, Is.EqualTo(10f));
#if DEBUG
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageMouthPierce.Value, Is.EqualTo(22f));
#endif
    Assert.That(EldritchBepinExXenoDroneConfig.attackDamageBloodAcid.Value, Is.EqualTo(6f));

    // AcceptableValueRange enforcement
    var spawnChanceRange = EldritchBepinExXenoDroneConfig.SpawnChance.Description.AcceptableValues as AcceptableValueRange<float>;
    Assert.That(spawnChanceRange, Is.Not.Null);
    Assert.That(spawnChanceRange!.MinValue, Is.EqualTo(0f));
    Assert.That(spawnChanceRange.MaxValue, Is.EqualTo(100f));

    var maxAltRange = EldritchBepinExXenoDroneConfig.MaxAltitude.Description.AcceptableValues as AcceptableValueRange<float>;
    Assert.That(maxAltRange, Is.Not.Null);
    Assert.That(maxAltRange!.MinValue, Is.EqualTo(20f));
    Assert.That(maxAltRange.MaxValue, Is.EqualTo(10000f));
  }

  [Test]
  public void BindSpawnConfig_DuplicateKey_ThrowsInvalidOperationException()
  {
    var configFile = _scope.CreateTempConfigFile();
    EldritchBepinExXenoDroneConfig.BindSpawnConfig("Xeno Drone", configFile);

    Assert.Throws<InvalidOperationException>(() =>
      EldritchBepinExXenoDroneConfig.BindSpawnConfig("Xeno Drone", configFile));
  }

  [Test]
  public void BindCharacterConfig_BindsCharacterEntriesIndependently()
  {
    var configFile = _scope.CreateTempConfigFile();
    EldritchBepinExXenoDroneConfig.BindCharacterConfig("Xeno Drone", configFile);

    Assert.That(EldritchBepinExXenoDroneConfig.XenoHealth.Value, Is.EqualTo(200f));
    EldritchBepinExXenoDroneConfig.XenoHealth.Value = 350f;
    Assert.That(EldritchBepinExXenoDroneConfig.XenoHealth.Value, Is.EqualTo(350f));
  }
}
