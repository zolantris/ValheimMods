using System.Collections.Generic;
using BepInEx.Logging;
using NUnit.Framework;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class LoggerProviderTests
{
  private ManualLogSource _source = null!;
  private List<(LogLevel Level, string Data)> _captured = null!;
  private List<(LogLevel Level, string Data)> _fallback = null!;
  private float _now;

  [SetUp]
  public void SetUp()
  {
    LoggerProvider.ResetForTesting();
    _captured = new List<(LogLevel, string)>();
    _fallback = new List<(LogLevel, string)>();
    _now = 10f;
    LoggerProvider.TimeProvider = () => _now;
    LoggerProvider.FallbackLogSink = (lvl, msg) => _fallback.Add((lvl, msg));

    _source = new ManualLogSource("TestLogger");
    _source.LogEvent += (_, args) => _captured.Add((args.Level, args.Data?.ToString() ?? ""));
  }

  [TearDown]
  public void TearDown()
  {
    _source.Dispose();
    LoggerProvider.ResetForTesting();
  }

  [Test]
  public void Setup_InitializesOnce_And_DuplicateSetupLogsFallbackWarning()
  {
    LoggerProvider.Setup(_source);
    Assert.That(_captured, Has.Count.EqualTo(1));
    Assert.That(_captured[0].Data, Does.Contain("Logger initialized"));

    var fallbackBefore = _fallback.Count;
    LoggerProvider.Setup(_source);
    Assert.That(_fallback.Count, Is.EqualTo(fallbackBefore + 1));
    Assert.That(_fallback[^1].Level, Is.EqualTo(LogLevel.Warning));
    Assert.That(_fallback[^1].Data, Does.Contain("Setup called more than once"));
  }

  [Test]
  public void LogMethods_EmitToManualLogSource_WhenInitialized()
  {
    LoggerProvider.Setup(_source);
    _captured.Clear();

    LoggerProvider.LogError("err");
    LoggerProvider.LogWarning("warn");
    LoggerProvider.LogMessage("msg");
    LoggerProvider.LogInfo("info");
    LoggerProvider.LogDebug("dbg");
    LoggerProvider.LogDev("dev");

    Assert.That(_captured, Has.Count.GreaterThanOrEqualTo(5));
    Assert.That(_captured[0].Level, Is.EqualTo(LogLevel.Error));
    Assert.That(_captured[0].Data, Does.Contain("err"));
    Assert.That(_captured[1].Level, Is.EqualTo(LogLevel.Warning));
    Assert.That(_captured[2].Level, Is.EqualTo(LogLevel.Message));
    Assert.That(_captured[3].Level, Is.EqualTo(LogLevel.Info));
    Assert.That(_captured[4].Level, Is.EqualTo(LogLevel.Debug));
  }

  [Test]
  public void LogMethods_UseFallbackSink_WhenNotInitialized()
  {
    LoggerProvider.LogError("fallback-err");
    LoggerProvider.LogWarning("fallback-warn");
    LoggerProvider.LogInfo("fallback-info");

    Assert.That(_fallback, Has.Count.EqualTo(3));
    Assert.That(_fallback[0].Level, Is.EqualTo(LogLevel.Error));
    Assert.That(_fallback[1].Level, Is.EqualTo(LogLevel.Warning));
    Assert.That(_fallback[2].Level, Is.EqualTo(LogLevel.Info));
  }

  [Test]
  public void LogMethods_RespectActiveLogLevelFiltering()
  {
    LoggerProvider.Setup(_source);
    _captured.Clear();

    LoggerProvider.ActiveLogLevel = LogLevel.None;
    LoggerProvider.LogError("no");
    LoggerProvider.LogWarning("no");
    LoggerProvider.LogMessage("no");
    LoggerProvider.LogInfo("no");
    LoggerProvider.LogDebug("no");
    LoggerProvider.LogDev("no");
    LoggerProvider.LogInfoDebounced("key", "no");
    Assert.That(_captured, Is.Empty);

    LoggerProvider.ActiveLogLevel = LogLevel.Warning;
    LoggerProvider.LogError("yes-err");
    LoggerProvider.LogWarning("yes-warn");
    LoggerProvider.LogInfo("no-info");
    Assert.That(_captured, Has.Count.EqualTo(2));
  }

  [Test]
  public void DebouncedLogs_SuppressWithinWindow_And_EmitAfterWindow()
  {
    LoggerProvider.Setup(_source);
    _captured.Clear();

    void CallAllDebounced()
    {
      LoggerProvider.LogDevDebounced("d1", 5f);
      LoggerProvider.LogDebugDebounced("d2", 5f);
      LoggerProvider.LogInfoDebounced("i1", 5f);
      LoggerProvider.LogInfoDebounced("k1", "i2", 5f);
    }

    CallAllDebounced();
    Assert.That(_captured, Has.Count.EqualTo(4));

    // Within 5s window -> suppressed
    _now += 2f;
    CallAllDebounced();
    Assert.That(_captured, Has.Count.EqualTo(4));

    // Past 5s window -> emitted again
    _now += 4f;
    CallAllDebounced();
    Assert.That(_captured, Has.Count.EqualTo(8));
  }

  private class GenericCaller<T>
  {
    public void Emit() => LoggerProvider.LogInfo("from-generic");
  }

  [Test]
  public void Format_HandlesGenericDeclaringType_And_CachesCaller()
  {
    LoggerProvider.Setup(_source);
    _captured.Clear();

    var caller = new GenericCaller<int>();
    caller.Emit();
    caller.Emit();

    Assert.That(_captured, Has.Count.EqualTo(2));
    Assert.That(_captured[0].Data, Does.Contain("GenericCaller<T>"));
    Assert.That(_captured[1].Data, Does.Contain("GenericCaller<T>"));
  }

  [Test]
  public void SafeLog_CatchesSinkException_And_EmitsFallbackWarning()
  {
    _source.LogEvent += (_, _) => throw new System.InvalidOperationException("sink failure");
    LoggerProvider.Setup(_source);
    _fallback.Clear();

    LoggerProvider.LogError("trigger-exception");

    Assert.That(_fallback, Is.Not.Empty);
    Assert.That(_fallback[^1].Level, Is.EqualTo(LogLevel.Warning));
    Assert.That(_fallback[^1].Data, Does.Contain("Failed to log message"));
  }

  [Test]
  public void Setup_ReadsBepInExCfgConsoleLogLevel_WhenPresent()
  {
    var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vv-logger-test-" + System.Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(tempDir);
    try
    {
      LoggerProvider.ConfigPathProvider = () => tempDir;

      // Missing BepInEx.cfg defaults to LogLevel.All
      LoggerProvider.Setup(null);
      LoggerProvider.ResetForTesting();
      LoggerProvider.FallbackLogSink = (lvl, msg) => _fallback.Add((lvl, msg));
      LoggerProvider.ConfigPathProvider = () => tempDir;

      // Valid BepInEx.cfg sets GlobalLogLevel to Warning
      System.IO.File.WriteAllText(
        System.IO.Path.Combine(tempDir, "BepInEx.cfg"),
        "[Logging]\nConsoleDisplayedLevel = Warning\n");

      LoggerProvider.Setup(_source);
      _captured.Clear();

      LoggerProvider.LogError("allowed-err");
      LoggerProvider.LogInfo("blocked-by-global-level");
      Assert.That(_captured, Has.Count.EqualTo(1));
      Assert.That(_captured[0].Data, Does.Contain("allowed-err"));
    }
    finally
    {
      if (System.IO.Directory.Exists(tempDir))
        System.IO.Directory.Delete(tempDir, true);
    }
  }

  [Test]
  public void Setup_HandlesConfigPathException_And_DefaultsToAll()
  {
    LoggerProvider.ConfigPathProvider = () => throw new System.InvalidOperationException("config error");
    LoggerProvider.Setup(_source);

    Assert.That(_fallback, Is.Not.Empty);
    Assert.That(_fallback[^1].Data, Does.Contain("Failed to read BepInEx.cfg"));
  }

  [Test]
  public void Setup_MultipleAssemblies_RetainSeparateLoggersWithoutOverridingEachOther()
  {
    using var eldritchSource = new ManualLogSource("Eldritch");
    using var raftSource = new ManualLogSource("ValheimRAFT");
    var eldritchLogs = new List<string>();
    var raftLogs = new List<string>();

    eldritchSource.LogEvent += (_, args) => eldritchLogs.Add($"{args.Source.SourceName}: {args.Data}");
    raftSource.LogEvent += (_, args) => raftLogs.Add($"{args.Source.SourceName}: {args.Data}");

    var sharedAsm = typeof(LoggerProvider).Assembly;
    var testAsm = typeof(LoggerProviderTests).Assembly;

    // Eldritch registers first for Zolantris.ModUtils assembly; ValheimRAFT registers second for test assembly
    LoggerProvider.Setup(eldritchSource, sharedAsm);
    LoggerProvider.Setup(raftSource, testAsm);

    Assert.That(LoggerProvider.GetLoggerForAssembly(sharedAsm), Is.SameAs(eldritchSource));
    Assert.That(LoggerProvider.GetLoggerForAssembly(testAsm), Is.SameAs(raftSource));

    eldritchLogs.Clear();
    raftLogs.Clear();

    // Call from testAsm routes to ValheimRAFT (not overridden by Eldritch)
    LoggerProvider.LogInfo("raft-message");
    Assert.That(raftLogs, Has.Count.EqualTo(1));
    Assert.That(raftLogs[0], Does.StartWith("ValheimRAFT:"));
    Assert.That(raftLogs[0], Does.Contain("raft-message"));
    Assert.That(eldritchLogs, Is.Empty);

    // Call originating from Zolantris.ModUtils assembly routes to Eldritch (not overridden by ValheimRAFT)
    Zolantris.ModUtils.ModIntegrations.ConditionalImporter.ImportConditionally("eldritch.mod", "Missing.Type");
    Assert.That(eldritchLogs, Has.Count.EqualTo(1));
    Assert.That(eldritchLogs[0], Does.StartWith("Eldritch:"));
    Assert.That(raftLogs, Has.Count.EqualTo(1));
  }

  [Test]
  public void Setup_InvalidConsoleDisplayedLevelInCfg_DefaultsToAll()
  {
    var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vv-logger-invalid-" + System.Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(tempDir);
    try
    {
      System.IO.File.WriteAllText(
        System.IO.Path.Combine(tempDir, "BepInEx.cfg"),
        "[Logging]\nConsoleDisplayedLevel = NotAValidLogLevel\n");
      LoggerProvider.ConfigPathProvider = () => tempDir;

      LoggerProvider.Setup(_source);
      _captured.Clear();

      LoggerProvider.LogDebug("debug-allowed-when-default-all");
      Assert.That(_captured, Has.Count.EqualTo(1));
      Assert.That(_captured[0].Data, Does.Contain("debug-allowed-when-default-all"));
    }
    finally
    {
      if (System.IO.Directory.Exists(tempDir))
        System.IO.Directory.Delete(tempDir, true);
    }
  }
}
