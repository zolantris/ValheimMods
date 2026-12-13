#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailScheduleSerializerTests
{
  private string _tempDir = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"RailScheduleSerializerTests_{Guid.NewGuid():N}");
  }

  [TearDown]
  public void TearDown()
  {
    if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
    {
      Directory.Delete(_tempDir, recursive: true);
    }
  }

  [Test]
  public void RoundTrip_PreservesStopsConditionsAndStripsTransientState()
  {
    var original = new RailPlatformSchedule
    {
      Enabled = true,
      Mode = RailScheduleMode.DemandShuttle,
      ChannelId = "ore-line",
      ActiveStopIndex = 2,
      ManualOverridePaused = true,
      LastDispatchTicks = 123456789L,
      DockedSinceTicks = 987654321L,
      LastStatusReason = "Waiting for Iron"
    };

    var stop1 = new RailScheduleStop
    {
      StationId = "MAIN-BASE",
      MinDwellSeconds = 15f,
      MaxDwellSeconds = 90f,
      RequireLogisticsIdle = false,
      Combinator = RailConditionCombinator.Any
    };
    stop1.Conditions.Add(new RailScheduleCondition
    {
      Type = RailScheduleConditionType.TimeElapsed,
      DurationSeconds = 45f
    });
    stop1.Conditions.Add(new RailScheduleCondition
    {
      Type = RailScheduleConditionType.StationSupplyAvailable,
      ReferenceStationId = "MINE-1",
      ItemPrefabName = "IronScrap",
      ThresholdCount = 30
    });
    original.Stops.Add(stop1);

    var stop2 = new RailScheduleStop
    {
      StationId = "OUTPOST-1",
      MinDwellSeconds = 5f,
      MaxDwellSeconds = 60f,
      Combinator = RailConditionCombinator.All
    };
    stop2.Conditions.Add(new RailScheduleCondition
    {
      Type = RailScheduleConditionType.OnboardCargoFull,
      FillRatioThreshold = 0.85f
    });
    stop2.Conditions.Add(new RailScheduleCondition
    {
      Type = RailScheduleConditionType.TimeOfDayWindow,
      DayFractionStart = 0.2f,
      DayFractionEnd = 0.8f
    });
    original.Stops.Add(stop2);

    var json = RailScheduleSerializer.SerializeSchedule(original, "Ore Express", pretty: true);
    var ok = RailScheduleSerializer.TryDeserializeSchedule(json, out var restored, out var name, out var error);

    Assert.That(ok, Is.True, error);
    Assert.That(error, Is.Empty);
    Assert.That(name, Is.EqualTo("Ore Express"));
    Assert.That(restored.Mode, Is.EqualTo(RailScheduleMode.DemandShuttle));
    Assert.That(restored.ChannelId, Is.EqualTo("ore-line"));

    // Transient runtime fields must be stripped/reset on paste/restore
    Assert.That(restored.Enabled, Is.False);
    Assert.That(restored.ActiveStopIndex, Is.EqualTo(0));
    Assert.That(restored.ManualOverridePaused, Is.False);
    Assert.That(restored.LastDispatchTicks, Is.EqualTo(0L));
    Assert.That(restored.DockedSinceTicks, Is.EqualTo(0L));
    Assert.That(restored.LastStatusReason, Is.Empty);

    Assert.That(restored.Stops.Count, Is.EqualTo(2));
    Assert.That(restored.Stops[0].StationId, Is.EqualTo("MAIN-BASE"));
    Assert.That(restored.Stops[0].MinDwellSeconds, Is.EqualTo(15f));
    Assert.That(restored.Stops[0].MaxDwellSeconds, Is.EqualTo(90f));
    Assert.That(restored.Stops[0].RequireLogisticsIdle, Is.False);
    Assert.That(restored.Stops[0].Combinator, Is.EqualTo(RailConditionCombinator.Any));
    Assert.That(restored.Stops[0].Conditions.Count, Is.EqualTo(2));
    Assert.That(restored.Stops[0].Conditions[1].ReferenceStationId, Is.EqualTo("MINE-1"));
    Assert.That(restored.Stops[0].Conditions[1].ItemPrefabName, Is.EqualTo("IronScrap"));
    Assert.That(restored.Stops[0].Conditions[1].ThresholdCount, Is.EqualTo(30));

    Assert.That(restored.Stops[1].Conditions[0].FillRatioThreshold, Is.EqualTo(0.85f).Within(0.001f));
    Assert.That(restored.Stops[1].Conditions[1].DayFractionStart, Is.EqualTo(0.2f).Within(0.001f));
  }

  [Test]
  public void SerializeSchedule_NullInput_ProducesValidEmptySchedule()
  {
    var json = RailScheduleSerializer.SerializeSchedule(null);
    Assert.That(RailScheduleSerializer.TryDeserializeSchedule(json, out var restored, out var name, out var error), Is.True, error);
    Assert.That(name, Is.Empty);
    Assert.That(restored.Stops, Is.Empty);
  }

  [Test]
  public void TryDeserializeSchedule_RejectsInvalidInputs()
  {
    Assert.That(RailScheduleSerializer.TryDeserializeSchedule("", out _, out _, out var err1), Is.False);
    Assert.That(err1, Does.Contain("empty"));

    Assert.That(RailScheduleSerializer.TryDeserializeSchedule("{not json", out _, out _, out var err2), Is.False);
    Assert.That(err2, Does.Contain("Invalid schedule JSON"));

    Assert.That(RailScheduleSerializer.TryDeserializeSchedule("null", out _, out _, out var err3), Is.False);
    Assert.That(err3, Does.Contain("could not be parsed"));

    Assert.That(RailScheduleSerializer.TryDeserializeSchedule("{\"Version\":99,\"Stops\":[]}", out _, out _, out var err4), Is.False);
    Assert.That(err4, Does.Contain("Unsupported schedule JSON version"));

    Assert.That(RailScheduleSerializer.TryDeserializeSchedule("{\"Version\":1,\"Stops\":null}", out _, out _, out var err5), Is.False);
    Assert.That(err5, Does.Contain("missing a Stops list"));
  }

  [Test]
  public void LocalPresets_SaveLoadAndDelete_WorksEndToEnd()
  {
    var schedule = new RailPlatformSchedule { Mode = RailScheduleMode.TimetableLoop };
    schedule.Stops.Add(new RailScheduleStop { StationId = "HUB" });

    Assert.That(RailScheduleSerializer.SaveLocalPreset("", "Test", schedule, out _, out _), Is.False);
    Assert.That(RailScheduleSerializer.SaveLocalPreset(_tempDir, "   ", schedule, out _, out _), Is.False);
    Assert.That(RailScheduleSerializer.LoadLocalPresets(_tempDir), Is.Empty);

    var saved = RailScheduleSerializer.SaveLocalPreset(_tempDir, "Main:Route/1", schedule, out var filePath, out var saveErr);
    Assert.That(saved, Is.True, saveErr);
    Assert.That(File.Exists(filePath), Is.True);

    // Also drop a corrupt JSON file and a nameless preset file to test fallback & skipping
    File.WriteAllText(Path.Combine(_tempDir, "corrupt.json"), "{bad");
    File.WriteAllText(Path.Combine(_tempDir, "NamelessPreset.json"), RailScheduleSerializer.SerializeSchedule(schedule, name: ""));

    var loaded = RailScheduleSerializer.LoadLocalPresets(_tempDir);
    Assert.That(loaded.Count, Is.EqualTo(2));
    Assert.That(loaded[0].Name, Is.EqualTo("Main:Route/1"));
    Assert.That(loaded[0].Schedule.Stops.Count, Is.EqualTo(1));
    Assert.That(loaded[0].Schedule.Stops[0].StationId, Is.EqualTo("HUB"));
    Assert.That(loaded[1].Name, Is.EqualTo("NamelessPreset"));

    Assert.That(RailScheduleSerializer.DeleteLocalPreset("", out _), Is.False);
    Assert.That(RailScheduleSerializer.DeleteLocalPreset(filePath, out var delErr), Is.True, delErr);
    Assert.That(File.Exists(filePath), Is.False);
    Assert.That(RailScheduleSerializer.LoadLocalPresets(_tempDir).Count, Is.EqualTo(1));
  }
}
