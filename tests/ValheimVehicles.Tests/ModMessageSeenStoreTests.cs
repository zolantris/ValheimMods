using System;
using System.IO;
using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class ModMessageSeenStoreTests
{
  private sealed class MemoryFileStore : IClientStateFileStore
  {
    public string? Content;
    public int Writes;

    public string? Read() => Content;

    public void Write(string json)
    {
      Content = json;
      Writes++;
    }
  }

  private static readonly ModMessage A = new("a", "A", "body a");
  private static readonly ModMessage B = new("b", "B", "body b");

  [Test]
  public void MarkSeen_PersistsAndSurvivesReload()
  {
    var file = new MemoryFileStore();
    var store = new ModMessageSeenStore(file);
    Assert.That(store.CountUnseen(new[] { A, B }), Is.EqualTo(2));

    store.MarkSeen(new[] { A }, "6.0.3");

    var reloaded = new ModMessageSeenStore(file);
    Assert.That(reloaded.IsSeen("a"), Is.True);
    Assert.That(reloaded.IsSeen("b"), Is.False);
    Assert.That(reloaded.GetUnseen(new[] { A, B }), Is.EqualTo(new[] { B }));
  }

  [Test]
  public void MarkSeen_AlreadySeen_DoesNotRewriteFile()
  {
    var file = new MemoryFileStore();
    var store = new ModMessageSeenStore(file);
    store.MarkSeen(new[] { A }, "1");
    store.MarkSeen(new[] { A }, "2");

    Assert.That(file.Writes, Is.EqualTo(1));
  }

  [TestCase(null)]
  [TestCase("")]
  [TestCase("{ not json")]
  [TestCase("{\"seenMessages\":null}")]
  public void MissingOrCorruptState_MeansNothingSeen(string? content)
  {
    var store = new ModMessageSeenStore(new MemoryFileStore { Content = content });

    Assert.That(store.IsSeen("a"), Is.False);
    Assert.That(store.IsSeen(""), Is.False);
    Assert.That(store.CountUnseen(new[] { A }), Is.EqualTo(1));
  }

  [Test]
  public void FileClientStateStore_RoundTripsAndCreatesDirectory()
  {
    var dir = Path.Combine(Path.GetTempPath(), "vv-client-state-" + Guid.NewGuid().ToString("N"));
    var path = Path.Combine(dir, "nested", "ClientState.json");
    try
    {
      var fileStore = new FileClientStateStore(path);
      Assert.That(fileStore.Read(), Is.Null);

      new ModMessageSeenStore(fileStore).MarkSeen(new[] { A }, "6.0.3");

      Assert.That(new ModMessageSeenStore(new FileClientStateStore(path)).IsSeen("a"), Is.True);
    }
    finally
    {
      if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }
  }

  [Test]
  public void FileClientStateStore_UnwritablePath_DoesNotThrow()
  {
    var blockingFile = Path.GetTempFileName();
    try
    {
      var fileStore = new FileClientStateStore(Path.Combine(blockingFile, "child", "state.json"));
      Assert.DoesNotThrow(() => fileStore.Write("{}"));
      Assert.That(fileStore.Read(), Is.Null);
    }
    finally
    {
      File.Delete(blockingFile);
    }
  }

  [Test]
  public void TryPromptUnseen_OpensOnceThenMarksSeen()
  {
    var store = new ModMessageSeenStore(new MemoryFileStore());
    var prompted = false;
    var opens = 0;

    Assert.That(ModMessageTriggerCore.TryPromptUnseen(new[] { A }, store, ref prompted, "6", () => opens++), Is.True);
    Assert.That(ModMessageTriggerCore.TryPromptUnseen(new[] { A }, store, ref prompted, "6", () => opens++), Is.False);

    Assert.That(opens, Is.EqualTo(1));
    Assert.That(store.IsSeen("a"), Is.True);
  }

  [Test]
  public void TryPromptUnseen_NewSessionWithAllSeen_DoesNotOpen()
  {
    var store = new ModMessageSeenStore(new MemoryFileStore());
    store.MarkSeen(new[] { A }, "6");
    var prompted = false;
    var opens = 0;

    Assert.That(ModMessageTriggerCore.TryPromptUnseen(new[] { A }, store, ref prompted, "6", () => opens++), Is.False);
    Assert.That(opens, Is.Zero);
    Assert.That(prompted, Is.False);
  }

  [Test]
  public void TryPromptUnseen_OpenThrows_DoesNotMarkSeen()
  {
    var store = new ModMessageSeenStore(new MemoryFileStore());
    var prompted = false;

    Assert.Throws<InvalidOperationException>(() =>
      ModMessageTriggerCore.TryPromptUnseen(new[] { A }, store, ref prompted, "6", () => throw new InvalidOperationException()));

    Assert.That(store.IsSeen("a"), Is.False);
    Assert.That(prompted, Is.False);
  }

  [Test]
  public void Catalog_MessageIdsAreUniqueAndParsable()
  {
    var ids = new System.Collections.Generic.HashSet<string>();
    foreach (var message in ModMessageCatalog.Messages)
    {
      Assert.That(ids.Add(message.Id), Is.True, message.Id);
      Assert.That(MarkdownDocumentParser.Parse(message.Markdown), Is.Not.Empty);
    }

    foreach (var message in ModMessageCatalog.UpcomingChanges)
    {
      Assert.That(MarkdownDocumentParser.Parse(message.Markdown), Is.Not.Empty);
    }
  }
}
