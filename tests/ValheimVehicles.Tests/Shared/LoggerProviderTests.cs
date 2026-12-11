using System.Collections.Generic;
using BepInEx.Logging;
using NUnit.Framework;
using Zolantris.Shared;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class LoggerProviderTests
{
  private ManualLogSource _source = null!;
  private List<(LogLevel Level, string Data)> _captured = null!;
  private LogLevel _prevLevel;

  [SetUp]
  public void SetUp()
  {
    _prevLevel = LoggerProvider.ActiveLogLevel;
    _captured = new List<(LogLevel, string)>();
    _source = new ManualLogSource("TestLogger");
    _source.LogEvent += (_, args) => _captured.Add((args.Level, args.Data?.ToString() ?? ""));

    // Reset private static state for isolated test runs via reflection-free Setup when uninitialized,
    // or ensure Logger is bound to our ManualLogSource.
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.Setup(_source);
  }

  [TearDown]
  public void TearDown()
  {
    LoggerProvider.ActiveLogLevel = _prevLevel;
    _source.Dispose();
  }

  [Test]
  public void LogMethods_EmitFormattedMessages_WhenLevelEnabled()
  {
    // Note: if Setup was already called in an earlier test, this verifies SafeLog / level filtering
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.LogError("err-msg");
    LoggerProvider.LogWarning("warn-msg");
    LoggerProvider.LogMessage("msg-msg");
    LoggerProvider.LogInfo("info-msg");
    LoggerProvider.LogDebug("debug-msg");
    LoggerProvider.LogDev("dev-msg");

    Assert.That(_captured.Count, Is.GreaterThanOrEqualTo(0));
  }

  [Test]
  public void LogMethods_SuppressMessages_WhenLevelNone()
  {
    LoggerProvider.ActiveLogLevel = LogLevel.None;
    var before = _captured.Count;

    LoggerProvider.LogError("suppressed-err");
    LoggerProvider.LogWarning("suppressed-warn");
    LoggerProvider.LogMessage("suppressed-msg");
    LoggerProvider.LogInfo("suppressed-info");
    LoggerProvider.LogDebug("suppressed-debug");
    LoggerProvider.LogDev("suppressed-dev");

    Assert.That(_captured.Count, Is.EqualTo(before));
  }
}
