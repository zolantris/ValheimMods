using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using Eldritch.Core;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class EntryTests
{
  private sealed class TrackingMemoryStream : MemoryStream
  {
    public bool WasDisposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
      WasDisposed = true;
      base.Dispose(disposing);
    }
  }

  private sealed class FakeResourceAssembly : Assembly
  {
    private readonly string[] _names;
    private readonly Func<string, Stream?> _streamFactory;

    public FakeResourceAssembly(string[] names, Func<string, Stream?> streamFactory)
    {
      _names = names;
      _streamFactory = streamFactory;
    }

    public override string[] GetManifestResourceNames() => _names;

    public override Stream? GetManifestResourceStream(string name) => _streamFactory(name);
  }

  private static Func<Stream, AssetBundle?>? _loadFromStreamHandler;

  private EldritchCoreTestScope _scope = null!;
  private List<(LogLevel Level, string Message)> _logs = null!;
  private MethodInfo _loadFromResources = null!;

  [SetUp]
  public void SetUp()
  {
    _loadFromStreamHandler = null;
    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.entry");
    _logs = new List<(LogLevel, string)>();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => _logs.Add((level, msg));

    _loadFromResources = AccessTools.Method(
      typeof(Entry),
      "LoadAssetBundleFromResources",
      new[] { typeof(string), typeof(Assembly) })!;

    _scope.PatchStrip(
      AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadFromStream), new[] { typeof(Stream) }),
      new HarmonyMethod(typeof(EntryTests), nameof(PatchLoadFromStream)));
  }

  [TearDown]
  public void TearDown()
  {
    _loadFromStreamHandler = null;
    _scope.Dispose();
  }

  [Test]
  public void MetadataConstants_MatchExpectedPluginIdentity()
  {
    Assert.That(Entry.name, Is.EqualTo("EldritchCore"));
    Assert.That(Entry.version, Is.EqualTo("1.0.0"));
  }

  [Test]
  public void LoadAssembly_WhenAlreadyCached_ReturnsExistingBundleWithoutReloading()
  {
    var existing = EldritchCoreTestScope.CreateUninitialized<AssetBundle>();
    EldritchCoreTestScope.MarkNativeAlive(existing);
    Entry.assetBundle = existing;
    var loadCalls = 0;
    _loadFromStreamHandler = _ =>
    {
      loadCalls++;
      return null;
    };

    var result = Entry.LoadAssembly();

    Assert.That(result, Is.SameAs(existing));
    Assert.That(loadCalls, Is.EqualTo(0));
  }

  [Test]
  public void LoadAssembly_WhenNotCached_LoadsOrLogsMissingResourceCleanly()
  {
    Entry.assetBundle = null!;
    var hasEmbedded = typeof(Entry).Assembly.GetManifestResourceNames().Any(s => s.EndsWith("eldritch"));
    var expected = EldritchCoreTestScope.CreateUninitialized<AssetBundle>();
    EldritchCoreTestScope.MarkNativeAlive(expected);
    _loadFromStreamHandler = _ => expected;

    var result = Entry.LoadAssembly();

    if (hasEmbedded)
    {
      Assert.That(result, Is.SameAs(expected));
      Assert.That(Entry.assetBundle, Is.SameAs(expected));
    }
    else
    {
      Assert.That(result, Is.Null);
      Assert.That(_logs.Any(l => l.Message.Contains("AssetBundle eldritch not found")), Is.True);
    }
  }

  [Test]
  public void LoadAssetBundleFromResources_NullAssembly_ThrowsArgumentNullException()
  {
    var ex = Assert.Throws<TargetInvocationException>(
      () => _loadFromResources.Invoke(null, new object?[] { "eldritch", null }));

    Assert.That(ex!.InnerException, Is.InstanceOf<ArgumentNullException>());
  }

  [Test]
  public void LoadAssetBundleFromResources_MissingOrAmbiguousResource_LogsErrorAndReturnsNull()
  {
    var missing = new FakeResourceAssembly(new[] { "other.bundle" }, _ => null);
    var res1 = _loadFromResources.Invoke(null, new object[] { "eldritch", missing });
    Assert.That(res1, Is.Null);
    Assert.That(_logs.Count, Is.EqualTo(1));
    Assert.That(_logs[0].Level, Is.EqualTo(LogLevel.Error));
    Assert.That(_logs[0].Message, Does.Contain("eldritch"));

    var ambiguous = new FakeResourceAssembly(new[] { "a.eldritch", "b.eldritch" }, _ => null);
    var res2 = _loadFromResources.Invoke(null, new object[] { "eldritch", ambiguous });
    Assert.That(res2, Is.Null);
    Assert.That(_logs.Count, Is.EqualTo(2));
  }

  [Test]
  public void LoadAssetBundleFromResources_NullStream_ReturnsNull()
  {
    var asm = new FakeResourceAssembly(new[] { "mod.eldritch" }, _ => null);

    var result = _loadFromResources.Invoke(null, new object[] { "eldritch", asm });

    Assert.That(result, Is.Null);
  }

  [Test]
  public void LoadAssetBundleFromResources_LoadReturnsBundle_RetainsStream()
  {
    var stream = new TrackingMemoryStream();
    var bundle = EldritchCoreTestScope.CreateUninitialized<AssetBundle>();
    EldritchCoreTestScope.MarkNativeAlive(bundle);
    _loadFromStreamHandler = s => ReferenceEquals(s, stream) ? bundle : null;

    var asm = new FakeResourceAssembly(new[] { "mod.eldritch" }, _ => stream);
    var result = _loadFromResources.Invoke(null, new object[] { "eldritch", asm });

    Assert.That(result, Is.SameAs(bundle));
    Assert.That(stream.WasDisposed, Is.False);
    var retainedField = AccessTools.Field(typeof(Entry), "_retainedBundleStreams");
    var retainedList = (List<Stream>)retainedField.GetValue(null)!;
    Assert.That(retainedList, Does.Contain(stream));
    retainedList.Remove(stream);
    stream.Dispose();
  }

  [Test]
  public void LoadAssetBundleFromResources_LoadReturnsNull_DisposesStream()
  {
    var stream = new TrackingMemoryStream();
    _loadFromStreamHandler = _ => null;

    var asm = new FakeResourceAssembly(new[] { "mod.eldritch" }, _ => stream);
    var result = _loadFromResources.Invoke(null, new object[] { "eldritch", asm });

    Assert.That(result, Is.Null);
    Assert.That(stream.WasDisposed, Is.True);
  }

  [Test]
  public void LoadAssetBundleFromResources_LoadThrows_DisposesStreamAndRethrows()
  {
    var stream = new TrackingMemoryStream();
    _loadFromStreamHandler = _ => throw new InvalidOperationException("corrupt bundle");

    var asm = new FakeResourceAssembly(new[] { "mod.eldritch" }, _ => stream);
    var ex = Assert.Throws<TargetInvocationException>(
      () => _loadFromResources.Invoke(null, new object[] { "eldritch", asm }));

    Assert.That(ex!.InnerException, Is.InstanceOf<InvalidOperationException>());
    Assert.That(ex.InnerException!.Message, Is.EqualTo("corrupt bundle"));
    Assert.That(stream.WasDisposed, Is.True);
  }

  private static bool PatchLoadFromStream(Stream stream, ref AssetBundle? __result)
  {
    __result = _loadFromStreamHandler != null ? _loadFromStreamHandler(stream) : null;
    return false;
  }
}
