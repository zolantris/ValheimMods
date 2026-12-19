using System;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsPresetRepositoryTests
{
  [Test]
  public void PresetRepository_CrudVersioningSaveFromCrateAndScopeReplace()
  {
    var repo = new LogisticsPresetRepository();
    Assert.That(repo.Count, Is.EqualTo(0));
    Assert.That(repo.TryGet("", out _), Is.False);
    Assert.That(repo.Delete(""), Is.False);

    var created = repo.CreateOrUpdate(new LogisticsPreset
    {
      Name = "  Wood Run  ",
      Description = "Basic lumber",
      Scope = LogisticsPresetScope.Local,
      Rules =
      {
        new LogisticsItemRule("Wood", 100),
        new LogisticsItemRule("") // pruned
      }
    }, utcNowIso: "2026-01-01T00:00:00Z");

    Assert.That(created.Id, Is.Not.Empty);
    Assert.That(created.Name, Is.EqualTo("Wood Run"));
    Assert.That(created.Version, Is.EqualTo(1));
    Assert.That(created.Rules.Count, Is.EqualTo(1));
    Assert.That(repo.Count, Is.EqualTo(1));

    // Updating increments version
    created.Description = "Updated lumber";
    var updated = repo.CreateOrUpdate(created, utcNowIso: "2026-01-02T00:00:00Z");
    Assert.That(updated.Version, Is.EqualTo(2));
    Assert.That(repo.TryGet(created.Id, out var fetched), Is.True);
    Assert.That(fetched!.Description, Is.EqualTo("Updated lumber"));

    // SaveFromCrate resets IsPresetForked and links crate to saved preset
    var crateSettings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Buffer };
    crateSettings.ApplyPreset(updated);
    crateSettings.UpsertRule(new LogisticsItemRule("FineWood", 50));
    Assert.That(crateSettings.IsPresetForked, Is.True);

    var savedFromCrate = repo.SaveFromCrate(
      crateSettings,
      "Wood Run",
      LogisticsPresetScope.ServerSynced,
      existingPresetId: updated.Id,
      author: "Viking");
    Assert.That(savedFromCrate.Version, Is.EqualTo(3));
    Assert.That(savedFromCrate.Scope, Is.EqualTo(LogisticsPresetScope.ServerSynced));
    Assert.That(crateSettings.PresetId, Is.EqualTo(savedFromCrate.Id));
    Assert.That(crateSettings.IsPresetForked, Is.False);

    // Add a local preset and replace only ServerSynced scope
    var local = repo.CreateOrUpdate(new LogisticsPreset { Id = "local-1", Name = "Alpha Local", Scope = LogisticsPresetScope.Local });
    Assert.That(repo.GetAll().Count, Is.EqualTo(2));
    Assert.That(repo.GetAll(LogisticsPresetScope.Local).Count, Is.EqualTo(1));
    Assert.That(repo.GetAll(LogisticsPresetScope.ServerSynced).Count, Is.EqualTo(1));

    repo.ReplaceScope(LogisticsPresetScope.ServerSynced, new[]
    {
      new LogisticsPreset { Id = "srv-1", Name = "Server Ore", Rules = { new LogisticsItemRule("Iron", 60) } },
      new LogisticsPreset { Id = "" } // ignored
    });

    Assert.That(repo.TryGet(local.Id, out _), Is.True);
    Assert.That(repo.TryGet(savedFromCrate.Id, out _), Is.False);
    Assert.That(repo.TryGet("srv-1", out var srv), Is.True);
    Assert.That(srv!.Scope, Is.EqualTo(LogisticsPresetScope.ServerSynced));

    // Delete & Clear
    Assert.That(repo.Delete("srv-1"), Is.True);
    Assert.That(repo.Delete("srv-1"), Is.False);
    repo.Clear();
    Assert.That(repo.Count, Is.EqualTo(0));

    Assert.Throws<ArgumentNullException>(() => repo.CreateOrUpdate(null!));
    Assert.Throws<ArgumentNullException>(() => repo.SaveFromCrate(null!, "x", LogisticsPresetScope.Local));
  }
}

