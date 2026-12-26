using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnity;
using NUnit.Framework;
using PowerSystem.Integrations;
using PowerSystem.Patches;
using PowerSystem.Prefabs;
using UnityEngine;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
public class PowerLegacyPrefabMigrationTests
{
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo NamedPrefabsField =
    typeof(ZNetScene).GetField("m_namedPrefabs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    PowerLegacyPrefabMigration.Reset();
    LocalizationHelper.Reset();
    PowerLocalization.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    PowerLegacyPrefabMigration.Reset();
    LocalizationHelper.Reset();
    PowerLocalization.Reset();
  }

  [Test]
  public void RegisterAlias_AndApplyToScene_RegistersStandaloneAliasAndHandlesGuards()
  {
    using var harness = new UnityTestHarness();
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    var named = new Dictionary<int, GameObject>();
    NamedPrefabsField.SetValue(scene, named);

    Assert.That(PowerLegacyPrefabMigration.HasAliases, Is.False);
    Assert.That(PowerLegacyPrefabMigration.ApplyToScene(null), Is.EqualTo(0));
    Assert.That(PowerLegacyPrefabMigration.ApplyToScene(scene), Is.EqualTo(0));

    PowerLegacyPrefabMigration.RegisterAlias("", "NewName");
    PowerLegacyPrefabMigration.RegisterAlias("OldName", " ");
    Assert.That(PowerLegacyPrefabMigration.HasAliases, Is.False);

    var targetGo = new GameObject("PowerSystem_Pylon");
    var legacyHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_Power_Pylon");
    var targetHash = PowerPrefabNames.GetStableHashCode("PowerSystem_Pylon");
    named[targetHash] = targetGo;

    PowerLegacyPrefabMigration.RegisterAlias("ValheimVehicles_Power_Pylon", "PowerSystem_Pylon");
    PowerLegacyPrefabMigration.RegisterAlias("SameName", "SameName");
    Assert.That(PowerLegacyPrefabMigration.HasAliases, Is.True);

    Assert.That(PowerLegacyPrefabMigration.ApplyToScene(scene), Is.EqualTo(1));
    Assert.That(named[legacyHash], Is.SameAs(targetGo));

    // Idempotent via postfix
    PowerRpcManagerPatches.ZNetScene_Awake_Postfix(scene);
    Assert.That(PowerLegacyPrefabMigration.ApplyToScene(scene), Is.EqualTo(0));
  }

  [Test]
  public void TryMigrateZdo_RewritesOnlyOwnedValidMatchingZdo()
  {
    PowerLegacyPrefabMigration.RegisterAlias("ValheimVehicles_Power_Pylon", "PowerSystem_Pylon");
    var legacyHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_Power_Pylon");
    var targetHash = PowerPrefabNames.GetStableHashCode("PowerSystem_Pylon");

    var owned = CreateZdo(legacyHash, new ZDOID(1, 10));
    var unowned = CreateZdo(legacyHash, new ZDOID(1, 11));
    var other = CreateZdo(PowerPrefabNames.GetStableHashCode("Other"), new ZDOID(1, 12));
    var invalid = CreateZdo(legacyHash, ZDOID.None);

    var updated = new Dictionary<ZDO, int>();
    Assert.That(PowerLegacyPrefabMigration.TryMigrateZdo(null, _ => true, (z, h) => updated[z] = h), Is.False);
    Assert.That(PowerLegacyPrefabMigration.TryMigrateZdo(invalid, _ => true, (z, h) => updated[z] = h), Is.False);
    Assert.That(PowerLegacyPrefabMigration.TryMigrateZdo(other, _ => true, (z, h) => updated[z] = h), Is.False);
    Assert.That(PowerLegacyPrefabMigration.TryMigrateZdo(unowned, _ => false, (z, h) => updated[z] = h), Is.False);
    Assert.That(PowerLegacyPrefabMigration.TryMigrateZdo(owned, _ => true, (z, h) => updated[z] = h), Is.True);
    Assert.That(updated[owned], Is.EqualTo(targetHash));
  }

  [Test]
  public void PowerTranslations_InitializesAndUpdatesViaLocalizationHelper()
  {
    LocalizationHelper.LocalizeDelegate = key => key == PowerLocalization.Key_PowerPylonName ? "Pylone" : key;
    LocalizationHelper.SelectedLanguageProvider = () => "French";
    PowerTranslations.Initialize("src/PowerSystem/Assets/Translations");

    Assert.That(PowerTranslations.PowerPylonName, Is.EqualTo("Pylone"));
    Assert.That(LocalizationHelper.GetModuleTranslationSources().ContainsKey(PowerTranslations.ModId), Is.True);
  }

  private static ZDO CreateZdo(int prefabHash, ZDOID uid)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPrefabField.SetValue(zdo, prefabHash);
    return zdo;
  }
}
