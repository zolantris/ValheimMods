using System.Collections.Generic;
using BepInEx.Logging;
using Eldritch.Core;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class ComponentAITestTests
{
  private EldritchCoreTestScope _scope = null!;
  private List<(LogLevel Level, string Message)> _logs = null!;
  private Dictionary<string, float> _lastLogTimestamps = null!;
  private Dictionary<string, float> _prevLogTimestamps = null!;
  private float _fakeTime;

  [SetUp]
  public void SetUp()
  {
    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.component_ai_test");
    _logs = new List<(LogLevel, string)>();
    _lastLogTimestamps = (Dictionary<string, float>)AccessTools.Field(typeof(LoggerProvider), "_lastLogTimestamps").GetValue(null)!;
    _prevLogTimestamps = new Dictionary<string, float>(_lastLogTimestamps);
    _lastLogTimestamps.Clear();
    _fakeTime = 1000f;
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.TimeProvider = () => _fakeTime;
    LoggerProvider.FallbackLogSink = (level, msg) => _logs.Add((level, msg));
  }

  [TearDown]
  public void TearDown()
  {
    _lastLogTimestamps.Clear();
    foreach (var kv in _prevLogTimestamps)
    {
      _lastLogTimestamps[kv.Key] = kv.Value;
    }
    _scope.Dispose();
  }

  [Test]
  public void Update_InvokesHelloAndLogsDebugDebouncedMessage()
  {
    var go = new GameObject("ai_test");
    go.AddComponent<ComponentAITest>();

    _scope.Unity.StepUpdate(0.016f);

    Assert.That(_logs.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(_logs[0].Message, Does.Contain("hello world"));
  }

  [Test]
  public void Hello_WhenCalledRepeatedlyWithinDebounceWindow_LogsOnce()
  {
    var go = new GameObject("ai_test");
    var comp = go.AddComponent<ComponentAITest>();

    comp.Hello();
    comp.Hello();

    Assert.That(_logs.Count, Is.EqualTo(1));
    Assert.That(_logs[0].Message, Does.Contain("hello world"));

    _fakeTime += 10f;
    comp.Hello();

    Assert.That(_logs.Count, Is.EqualTo(2));
  }
}
