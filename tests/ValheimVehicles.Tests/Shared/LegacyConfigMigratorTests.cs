using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class LegacyConfigMigratorTests
{
  private string _tempDir = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_cfg_mig_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
    {
      Directory.Delete(_tempDir, true);
    }
  }

  [Test]
  public void ParseIniSections_HandlesCommentsBlankLinesAndMalformedEntries()
  {
    const string ini = """
      # Top comment
      ; Semicolon comment
      OrphanKey = ShouldBeIgnored

      [PowerSystem]
      # Setting description
      PylonRange = 45
      InvalidLineWithoutEquals
      = MissingKeyName
      EnablePower = true

      [RailSystem]
      MaxSpeed = 12.5
      """;

    var parsed = LegacyConfigMigrator.ParseIniSections(ini);

    Assert.That(parsed, Has.Count.EqualTo(2));
    Assert.That(parsed["PowerSystem"]["PylonRange"], Is.EqualTo("45"));
    Assert.That(parsed["powersystem"]["enablepower"], Is.EqualTo("true"));
    Assert.That(parsed["RailSystem"]["MaxSpeed"], Is.EqualTo("12.5"));
    Assert.That(LegacyConfigMigrator.ParseIniSections(null), Is.Empty);
    Assert.That(LegacyConfigMigrator.ParseIniSections(string.Empty), Is.Empty);
  }

  [Test]
  public void MigrateConfigContent_FiltersSectionsAndPreservesExistingTargetKeys()
  {
    const string legacy = """
      [PowerSystem]
      PylonRange = 60
      DrainRate = 2.5

      [RailSystem]
      MaxSpeed = 15
      """;

    const string target = """
      [PowerSystem]
      PylonRange = 80
      """;

    var merged = LegacyConfigMigrator.MigrateConfigContent(
      legacy,
      target,
      new[] { "PowerSystem", "  " },
      out var migratedCount);

    Assert.That(migratedCount, Is.EqualTo(1));
    var parsed = LegacyConfigMigrator.ParseIniSections(merged);
    Assert.That(parsed["PowerSystem"]["PylonRange"], Is.EqualTo("80"));
    Assert.That(parsed["PowerSystem"]["DrainRate"], Is.EqualTo("2.5"));
    Assert.That(parsed.ContainsKey("RailSystem"), Is.False);
  }

  [Test]
  public void MigrateConfigContent_MigratesMultipleSectionsIntoEmptyTarget()
  {
    const string legacy = """
      [SectionA]
      KeyA = 1

      [SectionB]
      KeyB = 2
      """;

    var merged = LegacyConfigMigrator.MigrateConfigContent(legacy, null, null, out var migratedCount);

    Assert.That(migratedCount, Is.EqualTo(2));
    var parsed = LegacyConfigMigrator.ParseIniSections(merged);
    Assert.That(parsed["SectionA"]["KeyA"], Is.EqualTo("1"));
    Assert.That(parsed["SectionB"]["KeyB"], Is.EqualTo("2"));
  }

  [Test]
  public void MigrateConfigContent_ReturnsOriginalWhenNothingToMigrate()
  {
    const string legacy = "[PowerSystem]\nPylonRange = 60\n";
    const string target = "[PowerSystem]\nPylonRange = 80\n";

    var merged = LegacyConfigMigrator.MigrateConfigContent(legacy, target, new[] { "PowerSystem" }, out var count);
    Assert.That(count, Is.EqualTo(0));
    Assert.That(merged, Is.EqualTo(target));

    var emptyMerged = LegacyConfigMigrator.MigrateConfigContent("", null, null, out var emptyCount);
    Assert.That(emptyCount, Is.EqualTo(0));
    Assert.That(emptyMerged, Is.Empty);
  }

  [Test]
  public void MigrateFileIfNeeded_CreatesTargetDirectoryAndMigratesOnce()
  {
    var legacyPath = Path.Combine(_tempDir, "zolantris.ValheimRAFT.cfg");
    var targetPath = Path.Combine(_tempDir, "nested", "zolantris.PowerSystem.cfg");

    File.WriteAllText(legacyPath, "[PowerSystem]\nPylonRange = 55\n[Other]\nSkip = true\n");

    var firstCount = LegacyConfigMigrator.MigrateFileIfNeeded(legacyPath, targetPath, new[] { "PowerSystem" });
    Assert.That(firstCount, Is.EqualTo(1));
    Assert.That(File.Exists(targetPath), Is.True);

    var secondCount = LegacyConfigMigrator.MigrateFileIfNeeded(legacyPath, targetPath, new[] { "PowerSystem" });
    Assert.That(secondCount, Is.EqualTo(0));

    // Guard cases
    Assert.That(LegacyConfigMigrator.MigrateFileIfNeeded("", targetPath), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFileIfNeeded(legacyPath, ""), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFileIfNeeded(legacyPath, legacyPath), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFileIfNeeded(Path.Combine(_tempDir, "missing.cfg"), targetPath), Is.EqualTo(0));
  }

  [Test]
  public void MigrateFromValheimRaft_MultiSectionAndNullOverload_MigratesMatchingSections()
  {
    var legacyPath = Path.Combine(_tempDir, LegacyConfigMigrator.DefaultLegacyValheimRaftConfigName);
    var targetPath = Path.Combine(_tempDir, "zolantris.VehicleUnderwater.cfg");

    File.WriteAllText(
      legacyPath,
      "[Underwater]\nMaskEnabled = true\n[CustomMesh]\nDebug = false\n[Unrelated]\nSkip = 1\n");

    Assert.That(LegacyConfigMigrator.MigrateSectionsFromValheimRaft("", new[] { "Underwater" }, _tempDir), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateSectionsFromValheimRaft(targetPath, new[] { " ", "" }, _tempDir), Is.EqualTo(0));
    Assert.That(LegacyConfigMigrator.MigrateFromValheimRaft(targetPath, " ", _tempDir), Is.EqualTo(0));

    var migrated = LegacyConfigMigrator.MigrateSectionsFromValheimRaft(
      targetPath,
      new[] { "Underwater", "CustomMesh" },
      _tempDir);
    Assert.That(migrated, Is.EqualTo(2));

    var allTarget = Path.Combine(_tempDir, "all.cfg");
    var allMigrated = LegacyConfigMigrator.MigrateSectionsFromValheimRaft(
      allTarget,
      (IEnumerable<string>?)null,
      _tempDir);
    Assert.That(allMigrated, Is.EqualTo(3));
  }
}
