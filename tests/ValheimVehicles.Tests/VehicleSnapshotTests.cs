using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests;

[TestFixture]
public class VehicleSnapshotTests
{
  [Test]
  public void VehiclePrefabResolver_MapsRailAndEverySupportedVariant()
  {
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.Rail),
      Is.EqualTo(PrefabNames.RailVehicle));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.Land),
      Is.EqualTo(PrefabNames.LandVehicle));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.Water),
      Is.EqualTo(PrefabNames.WaterVehicleShip));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.Air),
      Is.EqualTo(PrefabNames.AirVehicle));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.Sub),
      Is.EqualTo(PrefabNames.WaterVehicleShip));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName(VehicleVariant.All),
      Is.EqualTo(PrefabNames.WaterVehicleShip));
    Assert.That(VehicleSpawnPositionCore.ResolveVehiclePrefabName((VehicleVariant)999),
      Is.EqualTo(PrefabNames.WaterVehicleShip));
  }

  [Test]
  public void SpawnVehicleTypeOverride_ResolvesEffectiveVariant()
  {
    Assert.That(
      VehicleSpawnPositionCore.ResolveVehicleVariant(VehicleVariant.Rail, SpawnVehicleTypeOverride.Inherit),
      Is.EqualTo(VehicleVariant.Rail));
    Assert.That(
      VehicleSpawnPositionCore.ResolveVehicleVariant(VehicleVariant.Rail, SpawnVehicleTypeOverride.Water),
      Is.EqualTo(VehicleVariant.Water));
    Assert.That(
      VehicleSpawnPositionCore.ResolveVehicleVariant(VehicleVariant.Water, SpawnVehicleTypeOverride.Rail),
      Is.EqualTo(VehicleVariant.Rail));
    Assert.That(
      VehicleSpawnPositionCore.ResolveVehicleVariant(VehicleVariant.Water, SpawnVehicleTypeOverride.Land),
      Is.EqualTo(VehicleVariant.Land));
  }

  [Test]
  public void SafeSpawnY_ClampsAndRejectsInvalidInputs()
  {
    Assert.That(
      VehicleSpawnPositionCore.TryResolveSafeY(10f, 5f, 0.25f, out var safeY),
      Is.True);
    Assert.That(safeY, Is.EqualTo(10f));

    Assert.That(
      VehicleSpawnPositionCore.TryResolveSafeY(2f, 5f, 0.25f, out safeY),
      Is.True);
    Assert.That(safeY, Is.EqualTo(5.25f));

    Assert.That(
      VehicleSpawnPositionCore.TryResolveSafeY(float.NaN, 5f, 0.25f, out _),
      Is.False);
    Assert.That(
      VehicleSpawnPositionCore.TryResolveSafeY(10f, float.PositiveInfinity, 0.25f, out _),
      Is.False);
    Assert.That(
      VehicleSpawnPositionCore.TryResolveSafeY(10f, 5f, -1f, out _),
      Is.False);
  }

  [Test]
  public void FileNameUtility_SanitizesNamesAndCreatesTimestampedBackupNames()
  {
    Assert.That(VehicleSnapshotFileNameUtility.SanitizeName("  My:Vehicle / One  "), Is.EqualTo("My_Vehicle_One"));
    Assert.That(VehicleSnapshotFileNameUtility.SanitizeName(""), Is.EqualTo("Vehicle"));

    var timestamp = new DateTime(2026, 12, 19, 12, 34, 56, DateTimeKind.Utc);
    Assert.That(
      VehicleSnapshotFileNameUtility.BuildTimestampedName("Ship/Mk 1_scrapped", timestamp),
      Is.EqualTo("Ship_Mk_1_scrapped_2026-12-19_12-34-56"));
  }

  [Test]
  public void SchemaContractGuard_DetectsBreakingChangesWithoutVersionBumpAndMigration()
  {
    // CI / Release Guard:
    // If you add/remove/rename a serialized property on VehicleSnapshotDocument or VehicleSnapshotPiece,
    // bump VehicleSnapshotSchema.CurrentVersion (MAJOR for breaking changes, MINOR for backwards-compatible additions),
    // register a migration in VehicleSnapshotMigrationRunner.CreateDefaultMigrations(), and update this expected contract.
    Assert.That(VehicleSnapshotSchema.CurrentVersion, Is.EqualTo("2.0.0"));
    Assert.That(VehicleSnapshotSchema.CurrentSemVer, Is.EqualTo(new VehicleSnapshotSchemaVersion(2, 0, 0)));

    var docProps = typeof(VehicleSnapshotDocument)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Select(p => $"{p.Name}:{p.PropertyType.Name}")
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToArray();

    var expectedDocProps = new[]
    {
      "CreatedAtUtc:String",
      "ModVersion:String",
      "Origin:VehicleSnapshotOrigin",
      "Pieces:List`1",
      "RequiredMods:List`1",
      "SchemaUrl:String",
      "SchemaVersion:String",
      "VehicleName:String"
    };
    Assert.That(docProps, Is.EqualTo(expectedDocProps),
      "Schema change detected on VehicleSnapshotDocument! Bump VehicleSnapshotSchema.CurrentVersion (SemVer) and add a migration.");

    var pieceProps = typeof(VehicleSnapshotPiece)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Select(p => $"{p.Name}:{p.PropertyType.Name}")
      .OrderBy(s => s, StringComparer.Ordinal)
      .ToArray();

    var expectedPieceProps = new[]
    {
      "PosX:Single",
      "PosY:Single",
      "PosZ:Single",
      "PrefabId:Int32",
      "PrefabName:String",
      "RequiredModGuid:String",
      "RequiredModName:String",
      "RotW:Single",
      "RotX:Single",
      "RotY:Single",
      "RotZ:Single"
    };
    Assert.That(pieceProps, Is.EqualTo(expectedPieceProps),
      "Schema change detected on VehicleSnapshotPiece! Bump VehicleSnapshotSchema.CurrentVersion (SemVer) and add a migration.");

    // Verify a contiguous migration chain exists from 1.0.0 to CurrentSemVer
    var runner = new VehicleSnapshotMigrationRunner();
    var pending = runner.GetPendingMigrations(VehicleSnapshotSchema.LegacyDefaultSemVer);
    Assert.That(pending.Count, Is.EqualTo(1));
    Assert.That(pending[0].FromVersion, Is.EqualTo(new VehicleSnapshotSchemaVersion(1, 0, 0)));
    Assert.That(pending[0].ToVersion, Is.EqualTo(VehicleSnapshotSchema.CurrentSemVer));
  }

  [Test]
  public void SchemaVersion_SemVerParsingComparisonAndCompatibility()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VehicleSnapshotSchemaVersion(0, 0, 0));
    Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VehicleSnapshotSchemaVersion(1, -1, 0));
    Assert.Throws<ArgumentOutOfRangeException>(() => _ = new VehicleSnapshotSchemaVersion(1, 0, -1));

    Assert.That(VehicleSnapshotSchemaVersion.TryParse("2.1.0", out var v210), Is.True);
    Assert.That(v210, Is.EqualTo(new VehicleSnapshotSchemaVersion(2, 1, 0)));
    Assert.That(v210.ToString(), Is.EqualTo("2.1.0"));

    Assert.That(VehicleSnapshotSchemaVersion.TryParse("v2.1.3", out var v213), Is.True);
    Assert.That(v213, Is.EqualTo(new VehicleSnapshotSchemaVersion(2, 1, 3)));

    // Legacy integer strings map to MAJOR.0.0
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("1", out var v100), Is.True);
    Assert.That(v100, Is.EqualTo(new VehicleSnapshotSchemaVersion(1, 0, 0)));
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("2", out var v200), Is.True);
    Assert.That(v200, Is.EqualTo(new VehicleSnapshotSchemaVersion(2, 0, 0)));

    // Invalid inputs
    Assert.That(VehicleSnapshotSchemaVersion.TryParse(null, out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("", out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("0", out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("0.1.0", out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("2.1", out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParse("2.a.0", out _), Is.False);

    // Token parsing
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(null, out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(Newtonsoft.Json.Linq.JValue.CreateNull(), out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(new Newtonsoft.Json.Linq.JValue(0), out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(new Newtonsoft.Json.Linq.JValue(true), out _), Is.False);
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(new Newtonsoft.Json.Linq.JValue(2), out var tokInt), Is.True);
    Assert.That(tokInt, Is.EqualTo(v200));
    Assert.That(VehicleSnapshotSchemaVersion.TryParseToken(new Newtonsoft.Json.Linq.JValue("2.1.0"), out var tokStr), Is.True);
    Assert.That(tokStr, Is.EqualTo(v210));

    // Comparison, equality, operators, hash code
    Assert.That(v100 < v200, Is.True);
    Assert.That(v200 < v210, Is.True);
    Assert.That(v210 < v213, Is.True);
    Assert.That(v213 > v210, Is.True);
    Assert.That(v210 <= v210, Is.True);
    Assert.That(v210 >= v210, Is.True);
    Assert.That(v210 == tokStr, Is.True);
    Assert.That(v210 != v200, Is.True);
    Assert.That(v210.Equals((object)tokStr), Is.True);
    Assert.That(v210.Equals("2.1.0"), Is.False);
    Assert.That(v210.GetHashCode(), Is.EqualTo(tokStr.GetHashCode()));

    // SemVer compatibility helpers
    Assert.That(VehicleSnapshotSchema.IsSupportedVersion("1.0.0"), Is.True);
    Assert.That(VehicleSnapshotSchema.IsSupportedVersion("2.0.0"), Is.True);
    Assert.That(VehicleSnapshotSchema.IsSupportedVersion("2.9.0"), Is.True);
    Assert.That(VehicleSnapshotSchema.IsSupportedVersion("3.0.0"), Is.False);
    Assert.That(VehicleSnapshotSchema.IsSupportedVersion("invalid"), Is.False);

    Assert.That(VehicleSnapshotSchema.RequiresMigration("1.0.0"), Is.True);
    Assert.That(VehicleSnapshotSchema.RequiresMigration("2.0.0"), Is.False);
    Assert.That(VehicleSnapshotSchema.RequiresMigration("2.1.0"), Is.False);
    Assert.That(VehicleSnapshotSchema.RequiresMigration("invalid"), Is.False);
  }

  [Test]
  public void SchemaReference_UsesMainForDevelopmentAndReleaseTagForPublishedBuilds()
  {
    Assert.That(
      VehicleSnapshotSchema.GetSchemaUrl("6.0.4", false, "stable"),
      Is.EqualTo(VehicleSnapshotSchema.MainSchemaUrl));
    Assert.That(
      VehicleSnapshotSchema.GetSchemaUrl("6.0.4", true, "stable"),
      Is.EqualTo("https://raw.githubusercontent.com/zolantris/ValheimMods/ValheimRAFT-v6.0.4/vehicle-snapshots/vehicle-snapshot.schema.json"));
    Assert.That(
      VehicleSnapshotSchema.GetSchemaUrl("6.0.4", true, "beta"),
      Is.EqualTo("https://raw.githubusercontent.com/zolantris/ValheimMods/ValheimRAFT-v6.0.4-beta/vehicle-snapshots/vehicle-snapshot.schema.json"));
  }

  [Test]
  public void StoredVehicleData_UsesCurrentSemVer_AndDeserializesLegacyIntSchemaVersion()
  {
    var data = new global::ValheimVehicles.Controllers.VehicleStorageController.StoredVehicleData
    {
      ModVersion = "6.0.4",
      VehicleName = "SemVerShip",
      Pieces = new List<global::ValheimVehicles.Controllers.VehicleStorageController.StoredPieceData>()
    };
    Assert.That(data.SchemaVersion, Is.EqualTo(VehicleSnapshotSchema.CurrentVersion));

    var serialized = JsonConvert.SerializeObject(data);
    Assert.That(serialized, Does.Contain("\"SchemaVersion\":\"2.0.0\""));

    var fromLegacyInt = JsonConvert.DeserializeObject<global::ValheimVehicles.Controllers.VehicleStorageController.StoredVehicleData>(
      "{\"SchemaVersion\":2,\"ModVersion\":\"6.0.0\",\"VehicleName\":\"LegacyIntShip\",\"Pieces\":[]}");
    Assert.That(fromLegacyInt, Is.Not.Null);
    Assert.That(fromLegacyInt!.SchemaVersion, Is.EqualTo("2"));
    Assert.That(VehicleSnapshotSchemaVersion.TryParse(fromLegacyInt.SchemaVersion, out var parsed), Is.True);
    Assert.That(parsed, Is.EqualTo(new VehicleSnapshotSchemaVersion(2, 0, 0)));
  }

  [Test]
  public void ValidateJson_ValidCurrentSemVerDocument_Passes()
  {
    var doc = new VehicleSnapshotDocument
    {
      SchemaVersion = "2.0.0",
      ModVersion = "3.0.0",
      VehicleName = "Longship_Mk1",
      CreatedAtUtc = "2026-01-01T00:00:00Z",
      Origin = new VehicleSnapshotOrigin
      {
        Type = VehicleSnapshotOriginType.GitHub,
        Source = "zolantris/ValheimMods",
        PackName = "DefaultShips"
      },
      RequiredMods = new List<VehicleSnapshotModDependency>
      {
        new() { Guid = "zolantris.ValheimRAFT", Name = "ValheimRAFT", MinVersion = "3.0.0" }
      },
      Pieces = new List<VehicleSnapshotPiece>
      {
        new() { PrefabName = "wood_floor", PrefabId = 1, PosX = 1, PosY = 2, PosZ = 3, RotW = 1 }
      }
    };

    var json = JsonConvert.SerializeObject(doc);
    var result = VehicleSnapshotValidator.ValidateJson(json);

    Assert.That(result.IsValid, Is.True);
    Assert.That(result.NeedsMigration, Is.False);
    Assert.That(result.DetectedSchemaVersion, Is.EqualTo("2.0.0"));
    Assert.That(result.Document, Is.Not.Null);
    Assert.That(result.Document!.Origin.PackName, Is.EqualTo("DefaultShips"));
    Assert.That(result.Document!.RequiredMods[0].MinVersion, Is.EqualTo("3.0.0"));
  }

  [Test]
  public void ValidateJson_HandlesErrorsAndEdgeCases()
  {
    Assert.That(VehicleSnapshotValidator.ValidateJson(null).IsValid, Is.False);
    Assert.That(VehicleSnapshotValidator.ValidateJson("{not valid json").IsValid, Is.False);
    Assert.That(VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":0,\"VehicleName\":\"A\",\"Pieces\":[]}").IsValid, Is.False);
    Assert.That(VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":\"invalid\",\"VehicleName\":\"A\",\"Pieces\":[]}").IsValid, Is.False);
    Assert.That(VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":999,\"VehicleName\":\"A\",\"Pieces\":[]}").IsValid, Is.False);
    Assert.That(VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":\"3.0.0\",\"VehicleName\":\"A\",\"Pieces\":[]}").IsValid, Is.False);

    // Same-major newer minor is compatible with a warning (not an error)
    var newerMinor = VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":\"2.5.0\",\"VehicleName\":\"FutureMinor\",\"Pieces\":[]}");
    Assert.That(newerMinor.IsValid, Is.True);
    Assert.That(newerMinor.NeedsMigration, Is.False);
    Assert.That(newerMinor.DetectedSchemaVersion, Is.EqualTo("2.5.0"));
    Assert.That(newerMinor.Warnings, Is.Not.Empty);

    // Same-major older minor (2.0.0 or legacy int 2) is valid and does NOT require migration
    var v2Int = VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":2,\"VehicleName\":\"V2Ship\",\"Pieces\":[]}");
    Assert.That(v2Int.IsValid, Is.True);
    Assert.That(v2Int.NeedsMigration, Is.False);
    Assert.That(v2Int.DetectedSchemaVersion, Is.EqualTo("2.0.0"));

    // Oversized JSON
    var huge = "{\"VehicleName\":\"" + new string('a', VehicleSnapshotSchema.MaxJsonByteLength + 10) + "\"}";
    Assert.That(VehicleSnapshotValidator.ValidateJson(huge).IsValid, Is.False);

    // Legacy v1 triggers NeedsMigration warning
    var v1Result = VehicleSnapshotValidator.ValidateJson("{\"VehicleName\":\"OldBoat\",\"Pieces\":[]}");
    Assert.That(v1Result.IsValid, Is.True);
    Assert.That(v1Result.NeedsMigration, Is.True);
    Assert.That(v1Result.DetectedSchemaVersion, Is.EqualTo("1.0.0"));

    // Legacy v1 without VehicleName or Pieces uses fallbackVehicleName and assumes 1.0.0
    var legacyMinimal = VehicleSnapshotValidator.ValidateJson("{}", "FallbackBoat");
    Assert.That(legacyMinimal.IsValid, Is.True);
    Assert.That(legacyMinimal.NeedsMigration, Is.True);
    Assert.That(legacyMinimal.DetectedSchemaVersion, Is.EqualTo("1.0.0"));
    Assert.That(legacyMinimal.Document!.VehicleName, Is.EqualTo("FallbackBoat"));

    var legacyEmptyName = VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":1,\"VehicleName\":\"\",\"Pieces\":[]}");
    Assert.That(legacyEmptyName.IsValid, Is.True);
    Assert.That(legacyEmptyName.NeedsMigration, Is.True);

    var legacyDocumentEmptyName = new VehicleSnapshotDocument
    {
      SchemaVersion = "1.0.0",
      VehicleName = "",
      Pieces = new List<VehicleSnapshotPiece>()
    };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(legacyDocumentEmptyName).IsValid, Is.True);

    // Deserialization failure (Pieces is wrong type)
    var badDeser = VehicleSnapshotValidator.ValidateJson("{\"SchemaVersion\":\"2.0.0\",\"VehicleName\":\"A\",\"Pieces\":\"not_an_array\"}");
    Assert.That(badDeser.IsValid, Is.False);

    var badLegacyPiece = VehicleSnapshotValidator.ValidateJson(
      "{\"SchemaVersion\":1,\"VehicleName\":\"BadLegacy\",\"Pieces\":[{\"PrefabName\":\"p\",\"Position\":{\"x\":\"bad\",\"y\":99999,\"z\":0},\"Rotation\":{\"x\":\"bad\",\"y\":0,\"z\":0,\"w\":0}},{\"PrefabName\":\"q\",\"Position\":\"invalid\",\"Rotation\":\"invalid\"},null]}");
    Assert.That(badLegacyPiece.IsValid, Is.False);
    Assert.That(string.Join("; ", badLegacyPiece.Errors), Does.Contain("Legacy piece"));
  }

  [Test]
  public void ValidateDocument_RejectsInvalidFieldsAndBounds()
  {
    Assert.That(VehicleSnapshotValidator.ValidateDocument(null).IsValid, Is.False);

    var invalidVersion = new VehicleSnapshotDocument { SchemaVersion = "not-semver", VehicleName = "A" };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(invalidVersion).IsValid, Is.False);

    var badVersion = new VehicleSnapshotDocument { SchemaVersion = "99.0.0", VehicleName = "A" };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(badVersion).IsValid, Is.False);

    var newerMinorDoc = new VehicleSnapshotDocument { SchemaVersion = "2.9.0", VehicleName = "NewerMinor" };
    var newerMinorRes = VehicleSnapshotValidator.ValidateDocument(newerMinorDoc);
    Assert.That(newerMinorRes.IsValid, Is.True);
    Assert.That(newerMinorRes.NeedsMigration, Is.False);
    Assert.That(newerMinorRes.Warnings, Is.Not.Empty);

    var legacyDoc = new VehicleSnapshotDocument { SchemaVersion = "1.0.0", VehicleName = "Legacy" };
    var legacyRes = VehicleSnapshotValidator.ValidateDocument(legacyDoc);
    Assert.That(legacyRes.IsValid, Is.True);
    Assert.That(legacyRes.NeedsMigration, Is.True);

    var badName = new VehicleSnapshotDocument { VehicleName = "../evil" };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(badName).IsValid, Is.False);

    var emptyName = new VehicleSnapshotDocument { VehicleName = " " };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(emptyName).IsValid, Is.False);

    var nullPieces = new VehicleSnapshotDocument { VehicleName = "A", Pieces = null! };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(nullPieces).IsValid, Is.False);

    var tooMany = new VehicleSnapshotDocument
    {
      VehicleName = "Huge",
      Pieces = Enumerable.Range(0, VehicleSnapshotSchema.MaxPieceCount + 1)
        .Select(i => new VehicleSnapshotPiece { PrefabName = "p" })
        .ToList()
    };
    Assert.That(VehicleSnapshotValidator.ValidateDocument(tooMany).IsValid, Is.False);

    var badPieces = new VehicleSnapshotDocument
    {
      VehicleName = "BadPieces",
      Pieces = new List<VehicleSnapshotPiece>
      {
        null!,
        new() { PrefabName = "" },
        new() { PrefabName = "p1", PosX = float.NaN },
        new() { PrefabName = "p2", PosY = 99999f },
        new() { PrefabName = "p3", RotW = float.PositiveInfinity }
      }
    };
    var badPiecesRes = VehicleSnapshotValidator.ValidateDocument(badPieces);
    Assert.That(badPiecesRes.IsValid, Is.False);
    Assert.That(badPiecesRes.Errors.Count, Is.GreaterThanOrEqualTo(5));
  }

  [Test]
  public void ModDependencyChecker_DetectsMissingDocumentAndPieceMods()
  {
    Assert.That(VehicleModDependencyChecker.FindMissingMods(null, null), Is.Empty);

    var provider = Substitute.For<IInstalledModProvider>();
    provider.IsModInstalled("installed.mod").Returns(true);
    provider.IsModInstalled("missing.mod").Returns(false);
    provider.IsModInstalled("piece.only.mod").Returns(false);

    var doc = new VehicleSnapshotDocument
    {
      VehicleName = "ModdedShip",
      RequiredMods = new List<VehicleSnapshotModDependency>
      {
        null!,
        new() { Guid = "", Name = "Empty" },
        new() { Guid = "installed.mod", Name = "Installed" },
        new() { Guid = "missing.mod", Name = "Missing Mod" }
      },
      Pieces = new List<VehicleSnapshotPiece>
      {
        null!,
        new() { PrefabName = "a", RequiredModGuid = "installed.mod" },
        new() { PrefabName = "b", RequiredModGuid = "missing.mod", RequiredModName = "Missing Mod" },
        new() { PrefabName = "c", RequiredModGuid = "piece.only.mod", RequiredModName = "" }
      }
    };

    var missing = VehicleModDependencyChecker.FindMissingMods(doc, provider);
    Assert.That(missing.Count, Is.EqualTo(2));
    var m1 = missing.First(m => m.Guid == "missing.mod");
    Assert.That(m1.Name, Is.EqualTo("Missing Mod"));
    Assert.That(m1.AffectedPieceCount, Is.EqualTo(1));

    var m2 = missing.First(m => m.Guid == "piece.only.mod");
    Assert.That(m2.Name, Is.EqualTo("piece.only.mod"));
    Assert.That(m2.AffectedPieceCount, Is.EqualTo(1));
  }

  [Test]
  public void MigrationRunner_MigratesV1ToCurrentSemVer_AndCreatesBackupOnDisk()
  {
    var runner = new VehicleSnapshotMigrationRunner();
    Assert.Throws<ArgumentNullException>(() => new V1ToV2SnapshotMigration().Migrate(null!));

    Assert.That(runner.MigrateJson(null).Success, Is.False);
    Assert.That(runner.MigrateJson("{bad").Success, Is.False);
    Assert.That(runner.MigrateJson("{\"SchemaVersion\":\"bad\",\"VehicleName\":\"A\",\"Pieces\":[]}").Success, Is.False);
    Assert.That(runner.MigrateJson("{\"SchemaVersion\":\"99.0.0\",\"VehicleName\":\"A\",\"Pieces\":[]}").Success, Is.False);
    Assert.That(runner.MigrateJson("{\"VehicleName\":\"../bad\",\"Pieces\":[]}").Success, Is.False);

    // Missing migration step
    var emptyRunner = new VehicleSnapshotMigrationRunner(Array.Empty<IVehicleSnapshotMigration>());
    Assert.That(emptyRunner.GetPendingMigrations(VehicleSnapshotSchema.LegacyDefaultSemVer), Is.Empty);
    Assert.That(emptyRunner.MigrateJson("{\"VehicleName\":\"Old\",\"Pieces\":[]}").Success, Is.False);

    // Valid 1.0.0 -> 2.0.0 migration
    var v1Json = "{\"ModVersion\":\"2.5.0\",\"VehicleName\":\"ClassicRaft\",\"Pieces\":[{\"PrefabName\":\"wood_floor\",\"PosX\":0,\"PosY\":0,\"PosZ\":0,\"RotW\":1}]}";
    var res = runner.MigrateJson(v1Json);
    Assert.That(res.Success, Is.True);
    Assert.That(res.FromVersion, Is.EqualTo("1.0.0"));
    Assert.That(res.ToVersion, Is.EqualTo("2.0.0"));
    Assert.That(res.AppliedMigrations.Count, Is.EqualTo(1));
    Assert.That(res.MigratedJson, Does.Contain("\"SchemaVersion\": \"2.0.0\""));
    Assert.That(res.MigratedJson, Does.Contain("\"$schema\":"));

    // Already at 2.0.0 (legacy int 2) requires 0 migrations
    var v2NoOp = runner.MigrateJson("{\"SchemaVersion\":2,\"ModVersion\":\"6.0.0\",\"VehicleName\":\"ShipV2\",\"Pieces\":[]}");
    Assert.That(v2NoOp.Success, Is.True);
    Assert.That(v2NoOp.FromVersion, Is.EqualTo("2.0.0"));
    Assert.That(v2NoOp.ToVersion, Is.EqualTo("2.0.0"));
    Assert.That(v2NoOp.AppliedMigrations, Is.Empty);

    var legacyEmptyName = runner.MigrateJson(
      "{\"ModVersion\":\"6.0.0\",\"VehicleName\":\"\",\"Pieces\":[]}",
      "Zol_sails_ropes_persist_test");
    Assert.That(legacyEmptyName.Success, Is.True);
    Assert.That(legacyEmptyName.MigratedJson, Does.Contain("\"VehicleName\": \"Zol_sails_ropes_persist_test\""));
    Assert.That(legacyEmptyName.MigratedJson, Does.Contain("\"SchemaVersion\": \"2.0.0\""));
    Assert.That(legacyEmptyName.MigratedJson, Does.Contain("\"$schema\":"));

    // File migration with backup
    Assert.That(runner.MigrateFileWithBackup("nonexistent_file_12345.json").Success, Is.False);

    var tempDir = Path.Combine(Path.GetTempPath(), $"vv_mig_test_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
      var filePath = Path.Combine(tempDir, "classic.json");
      File.WriteAllText(filePath, v1Json);

      var fileRes = runner.MigrateFileWithBackup(filePath);
      Assert.That(fileRes.Success, Is.True);
      Assert.That(fileRes.BackupFilePath, Is.Not.Null);
      Assert.That(File.Exists(fileRes.BackupFilePath!), Is.True);
      Assert.That(File.ReadAllText(fileRes.BackupFilePath!), Is.EqualTo(v1Json));
      Assert.That(File.ReadAllText(filePath), Does.Contain("\"SchemaVersion\": \"2.0.0\""));

      // Invalid file on disk fails cleanly
      var badPath = Path.Combine(tempDir, "bad.json");
      File.WriteAllText(badPath, "{invalid");
      Assert.That(runner.MigrateFileWithBackup(badPath).Success, Is.False);
    }
    finally
    {
      Directory.Delete(tempDir, true);
    }
  }

  [Test]
  public void CatalogFilter_SearchesAndSortsByDateNameVersionAndPack()
  {
    Assert.That(VehicleSnapshotCatalogFilter.FilterAndSort(null, null, SnapshotSortField.Date, true), Is.Empty);

    var entries = new List<VehicleSnapshotCatalogEntry>
    {
      new()
      {
        FilePath = "a.json",
        VehicleName = "Zephyr",
        PieceCount = 50,
        OriginType = VehicleSnapshotOriginType.GitHub,
        OriginSource = "zolantris/ValheimMods",
        PackName = "Airships",
        ModVersion = "3.1.0",
        SchemaVersion = "2.10.0",
        SavedAtUtc = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)
      },
      new()
      {
        FilePath = "b.json",
        VehicleName = "Alpha",
        PieceCount = 12,
        OriginType = VehicleSnapshotOriginType.Local,
        PackName = "Boats",
        ModVersion = "2.9.0",
        SchemaVersion = "1.0.0",
        SavedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        MissingMods = new List<MissingModDependency> { new("m1", "Mod1", 2) }
      }
    };

    Assert.That(entries[0].NeedsMigration, Is.False);
    Assert.That(entries[1].NeedsMigration, Is.True);
    Assert.That(entries[1].HasMissingMods, Is.True);

    var byNameAsc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Name, true);
    Assert.That(byNameAsc[0].VehicleName, Is.EqualTo("Alpha"));
    var byNameDesc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Name, false);
    Assert.That(byNameDesc[0].VehicleName, Is.EqualTo("Zephyr"));

    var byDateAsc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Date, true);
    Assert.That(byDateAsc[0].VehicleName, Is.EqualTo("Alpha"));
    var byDateDesc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Date, false);
    Assert.That(byDateDesc[0].VehicleName, Is.EqualTo("Zephyr"));

    var byVerAsc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Version, true);
    Assert.That(byVerAsc[0].SchemaVersion, Is.EqualTo("1.0.0"));
    var byVerDesc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Version, false);
    Assert.That(byVerDesc[0].SchemaVersion, Is.EqualTo("2.10.0"));

    var byPackAsc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Pack, true);
    Assert.That(byPackAsc[0].PackName, Is.EqualTo("Airships"));
    var byPackDesc = VehicleSnapshotCatalogFilter.FilterAndSort(entries, null, SnapshotSortField.Pack, false);
    Assert.That(byPackDesc[0].PackName, Is.EqualTo("Boats"));

    var searched = VehicleSnapshotCatalogFilter.FilterAndSort(entries, "github", SnapshotSortField.Name, true);
    Assert.That(searched.Count, Is.EqualTo(1));
    Assert.That(searched[0].VehicleName, Is.EqualTo("Zephyr"));

    // RenameSnapshotFile tests
    Assert.That(VehicleSnapshotCatalogFilter.RenameSnapshotFile("missing.json", "New", out _, out _), Is.False);
    var tmpDir = Path.Combine(Path.GetTempPath(), $"vv_ren_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
      var p1 = Path.Combine(tmpDir, "old.json");
      var p2 = Path.Combine(tmpDir, "existing.json");
      File.WriteAllText(p1, "{}");
      File.WriteAllText(p2, "{}");

      Assert.That(VehicleSnapshotCatalogFilter.RenameSnapshotFile(p1, "../bad", out _, out _), Is.False);
      Assert.That(VehicleSnapshotCatalogFilter.RenameSnapshotFile(p1, "existing", out _, out _), Is.False);
      Assert.That(VehicleSnapshotCatalogFilter.RenameSnapshotFile(p1, "old.json", out _, out _), Is.True);
      Assert.That(VehicleSnapshotCatalogFilter.RenameSnapshotFile(p1, "renamed.json", out var newPath, out _), Is.True);
      Assert.That(File.Exists(newPath), Is.True);
      Assert.That(File.Exists(p1), Is.False);
    }
    finally
    {
      Directory.Delete(tmpDir, true);
    }
  }

  [Test]
  public void CatalogFilter_LoadEntries_UsesSharedValidationAndIncludesRecursiveSources()
  {
    Assert.That(
      VehicleSnapshotCatalogFilter.LoadEntries(null, true, null),
      Is.Empty);

    var root = Path.Combine(Path.GetTempPath(), $"vv_catalog_{Guid.NewGuid():N}");
    var nested = Path.Combine(root, "nested");
    Directory.CreateDirectory(nested);
    try
    {
      var document = new VehicleSnapshotDocument
      {
        VehicleName = "Shared Barge",
        Pieces = new List<VehicleSnapshotPiece>
        {
          new()
          {
            PrefabName = "Hull"
          }
        }
      };
      var validPath = Path.Combine(root, "valid.json");
      var nestedPath = Path.Combine(nested, "nested-invalid.json");
      File.WriteAllText(validPath, JsonConvert.SerializeObject(document));
      File.WriteAllText(nestedPath, "{invalid");

      var topLevel = VehicleSnapshotCatalogFilter.LoadEntries(
        new[] { root, root, Path.Combine(root, "missing") },
        false,
        null);
      Assert.That(topLevel, Has.Count.EqualTo(1));
      Assert.That(topLevel[0].VehicleName, Is.EqualTo("Shared Barge"));
      Assert.That(topLevel[0].PieceCount, Is.EqualTo(1));
      Assert.That(topLevel[0].HasParseError, Is.False);

      var recursive = VehicleSnapshotCatalogFilter.LoadEntries(
        new[] { root },
        true,
        null);
      Assert.That(recursive, Has.Count.EqualTo(2));
      Assert.That(recursive.Single(entry => entry.FilePath == nestedPath).HasParseError, Is.True);
    }
    finally
    {
      Directory.Delete(root, true);
    }
  }
}
