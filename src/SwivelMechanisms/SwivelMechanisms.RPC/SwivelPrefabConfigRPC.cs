using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.RPC;

/// <summary>
/// This only needs to be a class due to DurationLerp being mutated.
/// </summary>
public class SwivelMotionUpdateData
{
  public MotionState MotionState;
  public double StartTime;
  public float Duration;
  public float DurationLerp;
  public float FromProgress;
  public float ToProgress;

  public float RemainingDuration => Mathf.Max(0.01f, Duration - DurationLerp * Duration);

  public static void ResolveProgressEndpoints(
    MotionState state,
    SwivelMotionUpdateData? previousUpdate,
    out float fromProgress,
    out float toProgress,
    out float initialDurationLerp)
  {
    toProgress = state is MotionState.ToTarget or MotionState.AtTarget ? 1f : 0f;

    if (previousUpdate != null)
    {
      fromProgress = SwivelPoseCore.EvaluateProgress(
        previousUpdate.FromProgress,
        previousUpdate.ToProgress,
        previousUpdate.DurationLerp);
    }
    else
    {
      fromProgress = state switch
      {
        MotionState.ToTarget => 0f,
        MotionState.ToStart => 1f,
        MotionState.AtTarget => 1f,
        _ => 0f
      };
    }

    var remainingFraction = Mathf.Clamp01(Mathf.Abs(toProgress - fromProgress));
    initialDurationLerp = Mathf.Clamp01(1f - remainingFraction);
  }

  public void WriteTo(ZPackage pkg)
  {
    pkg.Write((int)MotionState);
    pkg.Write(StartTime);
    pkg.Write(Duration);
    pkg.Write(DurationLerp);
    pkg.Write(FromProgress);
    pkg.Write(ToProgress);
  }

  public static SwivelMotionUpdateData ReadFrom(ZPackage pkg)
  {
    var motionState = (MotionState)pkg.ReadInt();
    var startTime = pkg.ReadDouble();
    var duration = pkg.ReadSingle();
    var durationLerp = pkg.ReadSingle();

    float fromProgress;
    float toProgress;
    if (pkg.GetPos() < pkg.Size())
    {
      fromProgress = pkg.ReadSingle();
      toProgress = pkg.GetPos() < pkg.Size()
        ? pkg.ReadSingle()
        : SwivelPoseCore.GetRestProgress(motionState);
    }
    else
    {
      toProgress = SwivelPoseCore.GetRestProgress(motionState);
      fromProgress = motionState switch
      {
        MotionState.ToTarget => Mathf.Clamp01(durationLerp),
        MotionState.ToStart => Mathf.Clamp01(1f - durationLerp),
        MotionState.AtTarget => 1f,
        _ => 0f
      };
    }

    return new SwivelMotionUpdateData
    {
      MotionState = motionState,
      StartTime = startTime,
      Duration = duration,
      DurationLerp = durationLerp,
      FromProgress = Mathf.Clamp01(SwivelPoseCore.SanitizeFloat(fromProgress)),
      ToProgress = Mathf.Clamp01(SwivelPoseCore.SanitizeFloat(toProgress))
    };
  }
}

public static class SwivelPrefabConfigRPC
{
  public static RPCEntity BroadCastMotionRPC;
  public static RPCEntity NextMotionRPC;
  public static RPCEntity SetMotionRPC;
  public static RPCEntity TriggerBatchRPC;

  private static readonly Dictionary<ZDOID, Coroutine?> _pendingMotionCoroutines = new();
  private static readonly Dictionary<ZDOID, SwivelMotionUpdateData> _pendingMotionUpdateLerps = new();
  private static readonly Dictionary<ZDOID, SwivelLoopSession> _activeLoopSessions = new();
  private static readonly Dictionary<ZDOID, Coroutine?> _pendingLoopDelayCoroutines = new();

  /// <summary>
  /// Injectable coroutine host provider so swivel motion/loop coroutines do not hard-reference
  /// <c>PowerNetworkController.Instance</c>.
  /// </summary>
  public static Func<MonoBehaviour?>? CoroutineHostProvider { get; set; }

  private static MonoBehaviour? ResolveCoroutineHost()
  {
    return CoroutineHostProvider != null ? CoroutineHostProvider() : ValheimVehiclesPlugin.Instance;
  }

  public static bool IsLoopActive(ZDOID zdoid) => _activeLoopSessions.ContainsKey(zdoid);

  public static void ResetRuntimeState()
  {
    _pendingMotionCoroutines.Clear();
    _pendingMotionUpdateLerps.Clear();
    _activeLoopSessions.Clear();
    _pendingLoopDelayCoroutines.Clear();
  }

  public static void RegisterAll()
  {
    BroadCastMotionRPC = RPCManager.RegisterRPC(nameof(RPC_Swivel_BroadCastMotionUpdate), RPC_Swivel_BroadCastMotionUpdate);
    NextMotionRPC = RPCManager.RegisterRPC(nameof(RPC_Swivel_NextMotionState), RPC_Swivel_NextMotionState);
    SetMotionRPC = RPCManager.RegisterRPC(nameof(RPC_Swivel_SetMotionState), RPC_Swivel_SetMotionState);
    TriggerBatchRPC = RPCManager.RegisterRPC(nameof(RPC_Swivel_TriggerBatch), RPC_Swivel_TriggerBatch);
  }

  public static void Request_TriggerBatch(
    IReadOnlyList<(ZDO SwivelZdo, MechanismSwivelCommandKind Command)>? commands)
  {
    if (commands == null || commands.Count == 0) return;

    var pkg = new ZPackage();
    pkg.Write(commands.Count);
    for (var i = 0; i < commands.Count; i++)
    {
      pkg.Write(commands[i].SwivelZdo.m_uid);
      pkg.Write((int)commands[i].Command);
    }

    TriggerBatchRPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void Request_SetMotionState(ZDO zdo, MotionState motionState)
  {
    var pkg = new ZPackage();
    pkg.Write(zdo.m_uid);
    pkg.Write((int)motionState);

    SetMotionRPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void Request_NextMotion(ZDO zdo, MotionState currentMotionState)
  {
    var pkg = new ZPackage();
    var zdoid = zdo.m_uid;

    pkg.Write(zdoid);
    pkg.Write((int)currentMotionState);

    NextMotionRPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static IEnumerator RPC_Swivel_NextMotionState(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);

    var zdoId = pkg.ReadZDOID();
    var clientMotionState = (MotionState)pkg.ReadInt();

    var zdo = ZDOMan.instance.GetZDO(zdoId);

    if (zdo == null)
    {
      LoggerProvider.LogError("No ZDO found for RPC_NextMotionState. Bailing...");
      yield break;
    }

    var swivelConfig = new SwivelCustomConfig();
    swivelConfig = swivelConfig.Load(zdo, swivelConfig);

    // server motion state is used to determine the next motion state. client only used for comparison if desynced.
    var currentMotionState = (MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState);
    var nextMotionState = SwivelCustomConfig.GetNextMotionState(currentMotionState);

#if DEBUG
    LoggerProvider.LogDebug($"Server previous has current MotionState: {currentMotionState}, (pending) nextMotionState: {nextMotionState}");
#endif

    // Validate if client was expecting the correct next state
    if (clientMotionState != currentMotionState)
    {
      LoggerProvider.LogDev($"[Swivel] MotionState desync. Got <{clientMotionState}> but expected <{nextMotionState}> Re-sending config.");
      PrefabConfigRPC.Request_SyncConfigKeys(zdo, [SwivelCustomConfig.Key_MotionState], sender);
    }

    ExecuteToggleNextCommand(zdo, swivelConfig, currentMotionState, nextMotionState, overrideStartTime: null);
    yield break;
  }

  public static IEnumerator RPC_Swivel_TriggerBatch(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    pkg.SetPos(0);

    var count = pkg.ReadInt();
    if (count <= 0) yield break;

    var batchStartTime = ZNet.instance != null ? ZNet.instance.GetTimeSeconds() : 0.0;
    for (var i = 0; i < count; i++)
    {
      var zdoId = pkg.ReadZDOID();
      var command = (MechanismSwivelCommandKind)pkg.ReadInt();
      var zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoId) : null;
      if (zdo == null || !zdo.IsValid())
      {
        continue;
      }

      Server_ExecuteSwivelCommand(zdo, command, batchStartTime);
    }
  }

  /// <summary>
  /// Server-authoritative single-entry executor for multi-swivel mechanism switch commands.
  /// Passing <paramref name="batchStartTime"/> starts all swivels in a batch on the exact same server tick.
  /// </summary>
  public static bool Server_ExecuteSwivelCommand(
    ZDO? zdo,
    MechanismSwivelCommandKind command,
    double? batchStartTime = null)
  {
    if (zdo == null || !zdo.IsValid()) return false;

    var swivelConfig = new SwivelCustomConfig();
    swivelConfig = swivelConfig.Load(zdo, swivelConfig);
    var currentMotionState = (MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState, (int)swivelConfig.MotionState);

    if (command == MechanismSwivelCommandKind.ToggleNext)
    {
      var nextMotionState = SwivelCustomConfig.GetNextMotionState(currentMotionState);
      ExecuteToggleNextCommand(zdo, swivelConfig, currentMotionState, nextMotionState, batchStartTime);
      return true;
    }

    if (command != MechanismSwivelCommandKind.DriveToEnd &&
        command != MechanismSwivelCommandKind.DriveToStart)
    {
      return false;
    }

    var isLoopRunning = _activeLoopSessions.ContainsKey(zdo.m_uid);
    if (!SwivelStationTriggerCore.TryResolveMechanismCommandAction(
          swivelConfig,
          currentMotionState,
          isLoopRunning,
          command,
          out var action))
    {
      return false;
    }

    return ExecuteResolvedSwivelAction(zdo, swivelConfig, currentMotionState, action, batchStartTime);
  }

  private static void ExecuteToggleNextCommand(
    ZDO zdo,
    SwivelCustomConfig swivelConfig,
    MotionState currentMotionState,
    MotionState nextMotionState,
    double? overrideStartTime)
  {
    // Manual activation while a loop is already active cancels the loop cleanly
    // and settles the swivel back to Start so Infinite loops can always be turned off.
    if (_activeLoopSessions.ContainsKey(zdo.m_uid))
    {
      CancelLoop(zdo.m_uid);
      if (currentMotionState == MotionState.AtStart)
      {
        StopSwivelUpdate(zdo.m_uid);
        PowerConsumerHookRegistry.SetConsumerDemand(zdo, false);
        return;
      }

      Internal_SetAndNotifyMotionState(zdo, MotionState.ToStart, true, overrideStartTime);
      return;
    }

    if (SwivelPoseCore.SupportsMotion(swivelConfig.Mode) &&
        SwivelLoopCore.NormalizeLoopMode(swivelConfig.LoopMode) != SwivelLoopMode.None)
    {
      var session = SwivelLoopSession.TryCreate(
        swivelConfig.LoopMode,
        swivelConfig.MaxLoops,
        currentMotionState,
        out var firstLeg);
      if (session != null)
      {
        _activeLoopSessions[zdo.m_uid] = session;
        Internal_SetAndNotifyMotionState(zdo, firstLeg, true, overrideStartTime);
        return;
      }
    }

    Internal_SetAndNotifyMotionState(zdo, nextMotionState, true, overrideStartTime);
  }

  public static void Server_OnSwivelConfigLoaded(ZDO zdo, SwivelCustomConfig config)
  {
    if (zdo == null || !zdo.IsValid()) return;
    if (!SwivelPoseCore.SupportsMotion(config.Mode) ||
        SwivelLoopCore.NormalizeLoopMode(config.LoopMode) == SwivelLoopMode.None)
    {
      CancelLoop(zdo.m_uid);
    }
  }

  /// <summary>
  /// Server-authoritative station dock trigger entry point. Evaluates the swivel's
  /// <see cref="SwivelActivationTrigger"/>, <see cref="SwivelStationDockedState"/>, and
  /// <see cref="SwivelLoopMode"/> against <paramref name="isDocked"/> and starts or stops motion.
  /// </summary>
  public static bool Server_TryTriggerStationDockState(ZDO? zdo, bool isDocked)
  {
    if (zdo == null || !zdo.IsValid()) return false;

    var swivelConfig = new SwivelCustomConfig();
    swivelConfig = swivelConfig.Load(zdo, swivelConfig);

    var currentMotionState = (MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState, (int)swivelConfig.MotionState);
    var isLoopRunning = _activeLoopSessions.ContainsKey(zdo.m_uid);

    if (!SwivelStationTriggerCore.TryResolveStationAction(
          swivelConfig,
          currentMotionState,
          isLoopRunning,
          isDocked,
          out var action))
    {
      return false;
    }

    return ExecuteResolvedSwivelAction(zdo, swivelConfig, currentMotionState, action, overrideStartTime: null);
  }

  private static bool ExecuteResolvedSwivelAction(
    ZDO zdo,
    SwivelCustomConfig swivelConfig,
    MotionState currentMotionState,
    SwivelStationAction action,
    double? overrideStartTime)
  {
    switch (action.Kind)
    {
      case SwivelStationActionKind.TransitionSingle:
        CancelLoop(zdo.m_uid);
        Internal_SetAndNotifyMotionState(zdo, action.TargetTransitionState, true, overrideStartTime);
        return true;

      case SwivelStationActionKind.StartLoop:
      {
        CancelLoop(zdo.m_uid);
        var session = SwivelLoopSession.TryCreate(
          swivelConfig.LoopMode,
          swivelConfig.MaxLoops,
          currentMotionState,
          out _);
        if (session == null) return false;
        _activeLoopSessions[zdo.m_uid] = session;
        Internal_SetAndNotifyMotionState(zdo, action.TargetTransitionState, true, overrideStartTime);
        return true;
      }

      case SwivelStationActionKind.CancelLoopAndReturn:
        CancelLoop(zdo.m_uid);
        if (SwivelStationTriggerCore.TryResolveSingleTransition(currentMotionState, MotionState.AtStart, out var returnLeg))
        {
          Internal_SetAndNotifyMotionState(zdo, returnLeg, true, overrideStartTime);
        }
        else
        {
          StopSwivelUpdate(zdo.m_uid);
          PowerConsumerHookRegistry.SetConsumerDemand(zdo, false);
        }
        return true;

      default:
        return false;
    }
  }

  public static void CancelLoop(ZDOID zdoid)
  {
    _activeLoopSessions.Remove(zdoid);
    if (_pendingLoopDelayCoroutines.TryGetValue(zdoid, out var delayCoroutine))
    {
      var host = ResolveCoroutineHost();
      if (delayCoroutine != null && host != null)
      {
        host.StopCoroutine(delayCoroutine);
      }
      _pendingLoopDelayCoroutines.Remove(zdoid);
    }
  }

  public static void StopSwivelUpdate(ZDOID zdoid)
  {
    var host = ResolveCoroutineHost();
    if (host == null || !_pendingMotionCoroutines.TryGetValue(zdoid, out var coroutine)) return;
    if (coroutine != null)
    {
      host.StopCoroutine(coroutine);
    }
    _pendingMotionCoroutines.Remove(zdoid);
  }

  public static void StartSwivelUpdate(ZDOID zdoid, ZDO zdo, MotionState currentState, SwivelMotionUpdateData motionUpdateData)
  {
    var host = ResolveCoroutineHost();
    if (host == null) return;
    if (_pendingMotionCoroutines.TryGetValue(zdoid, out var coroutine) && coroutine != null)
    {
      host.StopCoroutine(coroutine);
    }
    _pendingMotionCoroutines[zdoid] = host.StartCoroutine(WaitAndFinishMotion(host, zdo, currentState, motionUpdateData));
  }

  /// <summary>
  /// Motion should always be from a "ToStart" or "ToTarget" state.
  /// </summary>
  /// <param name="zdo"></param>
  /// <param name="currentState"></param>
  /// <param name="overrideStartTime"></param>
  public static void Server_StartMotion(ZDO zdo, MotionState currentState, double? overrideStartTime = null)
  {
    if (ResolveCoroutineHost() == null) return;
    var swivelConfig = new SwivelCustomConfig();
    swivelConfig = swivelConfig.Load(zdo, swivelConfig);

    var duration = SwivelComponentBridge.ComputeMotionDuration(swivelConfig, currentState);

    _pendingMotionUpdateLerps.TryGetValue(zdo.m_uid, out var lastUpdate);
    _pendingMotionUpdateLerps.Remove(zdo.m_uid);

    SwivelMotionUpdateData.ResolveProgressEndpoints(
      currentState,
      lastUpdate,
      out var fromProgress,
      out var toProgress,
      out var initialDurationLerp);

    var update = new SwivelMotionUpdateData
    {
      StartTime = overrideStartTime ?? ZNet.instance.GetTimeSeconds(), // Use the game/server clock, not Time.time!
      Duration = duration,
      DurationLerp = initialDurationLerp,
      MotionState = currentState,
      FromProgress = fromProgress,
      ToProgress = toProgress
    };

    _pendingMotionUpdateLerps[zdo.m_uid] = update;

    var pkg = new ZPackage();
    pkg.Write(zdo.m_uid);
    update.WriteTo(pkg);

    RPCUtils.RunIfNearby(zdo, 100f, (sender) =>
    {
      BroadCastMotionRPC.Send(sender, pkg);
    });

    StopSwivelUpdate(zdo.m_uid);
    StartSwivelUpdate(zdo.m_uid, zdo, currentState, update);
  }

  public static IEnumerator RPC_Swivel_BroadCastMotionUpdate(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);
    var zdoid = pkg.ReadZDOID();
    var motionUpdate = SwivelMotionUpdateData.ReadFrom(pkg);
    var zdo = ZDOMan.instance.GetZDO(zdoid);

    if (zdo == null) yield break;

    if (!SwivelComponentBridge.ZdoToComponent.TryGetValue(zdo, out var swivelComponentBridge))
    {
      yield break;
    }

    swivelComponentBridge.SetAuthoritativeMotion(motionUpdate, true);
  }

  private static IEnumerator WaitLoopDelayAndContinue(
    MonoBehaviour behavior,
    ZDO zdo,
    SwivelLoopSession expectedSession,
    MotionState nextLeg,
    float delaySeconds)
  {
    var zdoid = zdo.m_uid;
    yield return new WaitForSeconds(delaySeconds);

    _pendingLoopDelayCoroutines.Remove(zdoid);

    if (!ZNet.instance || zdo == null || !zdo.IsValid() || !behavior || !behavior.isActiveAndEnabled)
    {
      _activeLoopSessions.Remove(zdoid);
      yield break;
    }

    if (!_activeLoopSessions.TryGetValue(zdoid, out var activeSession) || !ReferenceEquals(activeSession, expectedSession))
    {
      yield break;
    }

    var latestConfig = new SwivelCustomConfig();
    latestConfig = latestConfig.Load(zdo, latestConfig);
    if (!SwivelPoseCore.SupportsMotion(latestConfig.Mode) ||
        SwivelLoopCore.NormalizeLoopMode(latestConfig.LoopMode) == SwivelLoopMode.None)
    {
      _activeLoopSessions.Remove(zdoid);
      yield break;
    }

    Internal_SetAndNotifyMotionState(zdo, nextLeg, true);
  }

  public static IEnumerator WaitAndFinishMotion(MonoBehaviour behavior, ZDO zdo, MotionState currentMotion, SwivelMotionUpdateData swivelMotionUpdateData)
  {
    if (zdo == null || !zdo.IsValid()) yield break;

    // always start from the lerped value * Duration to get a difference between.
    var currentDuration = swivelMotionUpdateData.DurationLerp * swivelMotionUpdateData.Duration;

    var zdoid = zdo.m_uid;
    // we lerp track motion updates per frame so we accurately match things.
    while (behavior != null && behavior.isActiveAndEnabled && currentDuration < swivelMotionUpdateData.Duration)
    {
      yield return null;
      if (behavior == null || !behavior.isActiveAndEnabled) break;
      currentDuration += Time.deltaTime;
      swivelMotionUpdateData.DurationLerp = Mathf.Clamp01(currentDuration / swivelMotionUpdateData.Duration);
    }
    if (!ZNet.instance || zdo == null || !zdo.IsValid() || !behavior || !behavior.isActiveAndEnabled)
    {
      _pendingMotionUpdateLerps.Remove(zdoid);
      _activeLoopSessions.Remove(zdoid);
      yield break;
    }

    // Only finish if state not canceled
    var completedMotionState = SwivelCustomConfig.GetCompleteMotionState(currentMotion);
    zdo.TryClaimOwnership();
    zdo.Set(SwivelCustomConfig.Key_MotionState, (int)completedMotionState);
    yield return null;

    var restProgress = SwivelPoseCore.GetRestProgress(completedMotionState);
    var hasLocalInstance = SwivelComponentBridge.ZdoToComponent.TryGetValue(zdo, out var swivelComponentBridge);

    // stop authoritative update.
    if (hasLocalInstance && swivelComponentBridge != null)
    {
      swivelComponentBridge.SetAuthoritativeMotion(new SwivelMotionUpdateData
      {
        MotionState = completedMotionState,
        StartTime = 0f,
        Duration = 0f,
        FromProgress = restProgress,
        ToProgress = restProgress
      }, false);
    }
    _pendingMotionUpdateLerps.Remove(zdo.m_uid);

    // Check if an active loop session should continue with the reverse leg.
    if (_activeLoopSessions.TryGetValue(zdoid, out var loopSession))
    {
      var swivelConfig = new SwivelCustomConfig();
      swivelConfig = swivelConfig.Load(zdo, swivelConfig);

      if (SwivelPoseCore.SupportsMotion(swivelConfig.Mode) &&
          SwivelLoopCore.NormalizeLoopMode(swivelConfig.LoopMode) != SwivelLoopMode.None &&
          loopSession.TryAdvanceAfterLegCompleted(completedMotionState, out var nextLeg))
      {
        var delaySeconds = SwivelLoopCore.ResolveEffectiveDelaySeconds(
          swivelConfig.LoopDelayMode,
          swivelConfig.LoopDelaySeconds);

        if (delaySeconds <= 0f)
        {
          Internal_SetAndNotifyMotionState(zdo, nextLeg, true);
          yield break;
        }

        // Pause cleanly between legs without draining power while waiting.
        PowerConsumerHookRegistry.SetConsumerDemand(zdo, false);
        PrefabConfigRPC.Request_SyncConfigKeys(zdo, [SwivelCustomConfig.Key_MotionState]);
        _pendingLoopDelayCoroutines[zdoid] = behavior.StartCoroutine(
          WaitLoopDelayAndContinue(behavior, zdo, loopSession, nextLeg, delaySeconds));
        yield break;
      }

      _activeLoopSessions.Remove(zdoid);
    }

    PowerConsumerHookRegistry.SetConsumerDemand(zdo, false, notifyNearby: true);

    // should always sync otherwise there is a desync on clients that are servers.
    PrefabConfigRPC.Request_SyncConfigKeys(zdo, [SwivelCustomConfig.Key_MotionState]);
  }

  private static void Internal_SetAndNotifyMotionState(
    ZDO zdo,
    MotionState state,
    bool canStartMotion,
    double? overrideStartTime = null)
  {
    if (zdo == null) return;

    // take ownership if not owner
    zdo.TryClaimOwnership();

    // set the ZDO
    zdo.Set(SwivelCustomConfig.Key_MotionState, (int)state);

    StopSwivelUpdate(zdo.m_uid);
    if (canStartMotion && (state == MotionState.ToStart || state == MotionState.ToTarget))
    {
      PowerConsumerHookRegistry.SetConsumerDemand(zdo, true);
      Server_StartMotion(zdo, state, overrideStartTime);
    }
    else
    {
      PowerConsumerHookRegistry.SetConsumerDemand(zdo, false);
      _pendingMotionUpdateLerps.Remove(zdo.m_uid);
    }

    // only run subscriber update for side-effect/reload callback.
    // Dedicated server will not have any of these components so skip it.
    if (!ZNet.instance.IsDedicated())
    {
      if (PrefabConfigRPC.ZdoToPrefabConfigListeners.TryGetValue(zdo, out var subscriber))
      {
        if (subscriber == null) return;
        subscriber.Load(zdo, [SwivelCustomConfig.Key_MotionState]);
      }
    }
  }

  public static IEnumerator RPC_Swivel_SetMotionState(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);
    var zdoId = pkg.ReadZDOID();
    var clientMotionState = (MotionState)pkg.ReadInt();

    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null) yield break;

    // Read client-reported MotionState
    var serverMotionState = (MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState);

    if (clientMotionState == serverMotionState)
    {
      yield break;
    }

    CancelLoop(zdo.m_uid);
    // do not start motion sync. This call should be for force syncing a motion state.
    Internal_SetAndNotifyMotionState(zdo, clientMotionState, false);
  }
}
