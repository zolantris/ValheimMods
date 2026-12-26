using PowerSystem.Services;
using System.Collections;
using UnityEngine;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils;
namespace PowerSystem.Integrations;

public static class PowerNetworkRebuildScheduler
{
  private static float _lastTriggerTime;
  private static float _firstTriggerTime;
  private static bool _rebuildRequested;
  private static Coroutine? _rebuildCoroutine;

  private const float MinInactivitySeconds = 1f;
  private const float MaxDelaySeconds = 3f;

  internal static void ResetForTests()
  {
    _lastTriggerTime = 0f;
    _firstTriggerTime = 0f;
    _rebuildRequested = false;
    _rebuildCoroutine = null;
  }

  public static void Trigger()
  {
    _lastTriggerTime = Time.realtimeSinceStartup;

    if (!_rebuildRequested)
    {
      _firstTriggerTime = _lastTriggerTime;
      _rebuildRequested = true;

      if (_rebuildCoroutine == null && PowerNetworkController.Instance != null)
      {
        _rebuildCoroutine = PowerNetworkController.Instance.StartCoroutine(RebuildWatcher());
      }
    }
  }

  private static IEnumerator RebuildWatcher()
  {
    LoggerProvider.LogDebug("[PowerNetworkRebuildScheduler] Debounced rebuild coroutine started.");

    while (_rebuildRequested)
    {
      yield return null;

      var now = Time.realtimeSinceStartup;
      var sinceLast = now - _lastTriggerTime;
      var sinceFirst = now - _firstTriggerTime;

      if (sinceLast >= MinInactivitySeconds || sinceFirst >= MaxDelaySeconds)
      {
        _rebuildRequested = false;
        _rebuildCoroutine = null;

        LoggerProvider.LogInfo("[PowerNetworkRebuildScheduler] Executing network rebuild.");
        PowerSystemClusterManager.RebuildClusters();
        yield break;
      }
    }
  }
}