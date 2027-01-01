using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Structs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;
using Random = UnityEngine.Random;

namespace ValheimVehicles.Components;

public class MechanismSwitch : AnimatedLeverMechanism, IAnimatorHandler, Interactable, IHoverableObj, IMechanismActionSetter, INetView, IPrefabConfig<MechanismSwitchCustomConfig>
{
  // todo might be better to just run OnAnimatorIK in the fixed update loop.
  private List<Humanoid> m_localAnimatedHumanoids = new();
  private SmoothToggleLerp _handDistanceLerp = new();
  public static bool m_forceRunAnimateOnFixedUpdate = false;
  private MechanismAction _selectedMechanismAction = MechanismAction.None;
  internal Action<string>? PlayerMessageHandler;
  private SafeRPCHandler? _safeRPCHandler;
  public ZNetView? m_nview
  {
    get;
    set;
  }
  public ZDO? m_zdo
  {
    get;
    set;
  }
  public List<Component> nearbySwivelComponents = new();
  public MechanismSwitchConfigSync prefabConfigSync = new();
  public bool hasInitPrefabConfigSync = false;
  public MechanismSwitchCustomConfig Config => this.GetOrCache<MechanismSwitchConfigSync>(ref prefabConfigSync, ref hasInitPrefabConfigSync).Config;
  public static Vector3 detachOffset = new(0f, 0.5f, 0f);

  public Component? TargetSwivel
  {
    get;
    set;
  }

  private int targetSwivelId;

  public int TargetSwivelId
  {
    get => targetSwivelId;
    set
    {
      targetSwivelId = value;
      var config = Config;
      if (value == 0)
      {
        TargetSwivel = null;
        config.TargetSwivelId = 0;
        config.SwivelTargets.Clear();
      }
      else
      {
        TargetSwivel = MechanismSwitchCustomConfig.ResolveSwivel(value);
        config.TargetSwivelId = value;
        if (config.SwivelTargets.Count == 0 || config.SwivelTargets[0].SwivelId != value)
        {
          config.SwivelTargets = new List<MechanismSwivelTargetEntry>
          {
            new MechanismSwivelTargetEntry(value, MechanismSwivelTargetMode.StartToEnd)
          };
        }
      }
    }
  }

  public MechanismSwivelTriggerMode SwivelTriggerMode
  {
    get => MechanismSwivelTriggerCore.NormalizeTriggerMode(Config.SwivelTriggerMode);
    set => Config.SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(value);
  }

  public List<MechanismSwivelTargetEntry> SwivelTargets
  {
    get => Config.SwivelTargets;
    set
    {
      var normalized = MechanismSwivelTargetsCodec.NormalizeList(value);
      Config.SwivelTargets = normalized;
      var primaryId = normalized.Count > 0 ? normalized[0].SwivelId : 0;
      targetSwivelId = primaryId;
      Config.TargetSwivelId = primaryId;
      TargetSwivel = primaryId != 0 ? MechanismSwitchCustomConfig.ResolveSwivel(primaryId) : null;
    }
  }

  public bool SwivelSyncPhaseAtTarget
  {
    get => Config.SwivelSyncPhaseAtTarget;
    set => Config.SwivelSyncPhaseAtTarget = value;
  }

  public List<Component> NearestSwivels
  {
    get => nearbySwivelComponents;
    set => nearbySwivelComponents = value;
  }

  public float lerpedHandDistance = 0f;

  public bool CanFireMechanismActionSideEffects = false;

  public MechanismAction SelectedAction
  {
    get => Config.SelectedAction;
    set => Config.SelectedAction = value;
  }

  public VehicleDockRole DockRole
  {
    get => Config.DockRole;
    set => Config.DockRole = value;
  }

  public string TargetStationId
  {
    get => Config.TargetStationId;
    set => Config.TargetStationId = value ?? string.Empty;
  }

  public List<Component> GetNearestSwivels()
  {
    SwivelRuntimeBridgeRegistry.Current.FindAllSwivelsWithinRange(transform.position, out var nearbySwivels, out _);
    NearestSwivels = nearbySwivels;
    return nearbySwivels;
  }

  public override void Awake()
  {
    base.Awake();
    m_nview = GetComponent<ZNetView>();
    if (!hasInitPrefabConfigSync)
    {
      var existingSync = GetComponent<MechanismSwitchConfigSync>();
      prefabConfigSync = existingSync != null ? existingSync : gameObject.AddComponent<MechanismSwitchConfigSync>();
    }
  }

  public void Start()
  {
    if (!this.IsNetViewValid()) return;
    StartCoroutine(ScheduleIntendedAction());

    // Do not run any updaters until the awake method has called for a bit.
    Invoke(nameof(AllowSideEffects), 2f);
  }

  public void AllowSideEffects()
  {
    CanFireMechanismActionSideEffects = true;
  }

  private readonly Stopwatch _timer = new();

  public IEnumerator ScheduleIntendedAction()
  {
    _timer.Restart();
    while (_timer.ElapsedMilliseconds < 10000f && isActiveAndEnabled && (prefabConfigSync == null || !prefabConfigSync.HasInitLoaded || !this.IsNetViewValid()))
    {
      yield return new WaitForFixedUpdate();
    }

    if (_timer.ElapsedMilliseconds >= 10000f || !isActiveAndEnabled || prefabConfigSync == null || !prefabConfigSync.HasInitLoaded || !this.IsNetViewValid())
    {
      _timer.Reset();
      yield break;
    }

    yield return UpdateIntendedAction();

    // further delayed load in case we did not get the data
    yield return new WaitForSeconds(5f);

    if (!isActiveAndEnabled)
    {
      _timer.Reset();
      yield break;
    }

    yield return UpdateIntendedAction();
    _timer.Reset();
  }

  /// <summary>
  /// Automatically finds the most likely action of this lever.
  /// </summary>
  public IEnumerator UpdateIntendedAction()
  {
    prefabConfigSync.Load();
    Component? closestSwivel = null;
    var hasClosestSwivel = TargetSwivelId == 0 &&
      SwivelRuntimeBridgeRegistry.Current.FindAllSwivelsWithinRange(transform.position, out _, out closestSwivel) &&
      closestSwivel != null;
    var closestSwivelDistance = hasClosestSwivel
      ? Vector3.Distance(transform.position, closestSwivel!.transform.position)
      : float.PositiveInfinity;
    var pieceController = transform.GetComponentInParent<IPieceController>();
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId,
      SelectedAction,
      hasClosestSwivel,
      closestSwivelDistance,
      pieceController?.ComponentName,
      VehiclePowerConfigBridge.MechanismSwitchDefaultAction);

    switch (decision.Kind)
    {
      case MechanismIntendedActionKind.VerifyExistingSwivel:
      {
        var configuredTargets = Config.GetNormalizedSwivelTargets();
        if (configuredTargets.Count > 1)
        {
          var validTargets = new List<MechanismSwivelTargetEntry>(configuredTargets.Count);
          for (var i = 0; i < configuredTargets.Count; i++)
          {
            var entry = configuredTargets[i];
            yield return ZdoWatchController.Instance.GetZdoFromServerAsync(entry.SwivelId, (asyncZdo) =>
            {
              if (asyncZdo != null)
              {
                validTargets.Add(entry);
              }
            });
          }

          if (validTargets.Count == 0)
          {
            LoggerProvider.LogDebug("All configured swivels not found. Resetting mechanism settings");
            prefabConfigSync.Request_ClearSwivelId();
          }
          else if (validTargets.Count < configuredTargets.Count)
          {
            LoggerProvider.LogDebug($"Pruned {configuredTargets.Count - validTargets.Count} missing swivel target(s).");
            prefabConfigSync.Request_SetSwivelTargets(validTargets, SwivelTriggerMode);
          }
          else
          {
            TargetSwivel = MechanismSwitchCustomConfig.ResolveSwivel(validTargets[0].SwivelId);
          }

          yield break;
        }

        var shouldResolve = false;
        yield return ZdoWatchController.Instance.GetZdoFromServerAsync(targetSwivelId, (asyncZdo) =>
        {
          shouldResolve = asyncZdo != null;
          if (!shouldResolve)
          {
            LoggerProvider.LogDebug($"Swivel with id {targetSwivelId} not found. Resetting mechanism settings");
            prefabConfigSync.Request_ClearSwivelId();
          }
          else
          {
            TargetSwivel = MechanismSwitchCustomConfig.ResolveSwivel(TargetSwivelId);
          }
        });
        yield break;
      }
      case MechanismIntendedActionKind.KeepExisting:
        yield break;
      case MechanismIntendedActionKind.BindClosestSwivel:
        TargetSwivel = closestSwivel;
        SetMechanismAction(decision.Action);
        SetMechanismSwivel(closestSwivel!);
        yield break;
      case MechanismIntendedActionKind.BindParentSwivel:
        SetMechanismAction(decision.Action);
        if (decision.ShouldBindParentSwivel && pieceController != null)
        {
          var swivelComponent = pieceController.transform.GetComponent<ISwivelController>() as Component;
          SetMechanismSwivel(swivelComponent);
        }
        yield break;
      case MechanismIntendedActionKind.SelectAction:
        SetMechanismAction(decision.Action);
        yield break;
    }
  }

  public void OnEnable()
  {
    if (!this.IsNetViewValid(out var netView)) return;
    OnToggleCompleted += OnAnimationsComplete;
    StartCoroutine(ScheduleIntendedAction());
  }

  public void OnDisable()
  {
    _safeRPCHandler?.UnregisterAll();
    CanFireMechanismActionSideEffects = false;
    CancelInvoke();
    StopAllCoroutines();
  }

  public override void FixedUpdate()
  {
    base.FixedUpdate();

    if (m_localAnimatedHumanoids.Count == 0) return;

    if (m_forceRunAnimateOnFixedUpdate)
    {
      for (var index = 0; index < m_localAnimatedHumanoids.Count; index++)
      {
        var humanoid = m_localAnimatedHumanoids[index];
        if (humanoid == null)
        {
          m_localAnimatedHumanoids.FastRemoveAt(ref index);
          continue;
        }
        UpdateIK(humanoid.m_animator);
      }
    }

    _handDistanceLerp.Update(IsToggleInProgress, Time.fixedDeltaTime);
    lerpedHandDistance = _handDistanceLerp.Value;
  }

  public void SetMechanismAction(MechanismAction action)
  {
    prefabConfigSync.Request_SetSelectedAction(action);
  }

  /// <summary>
  /// All syncing is delegated through config when calling Save.
  /// </summary>
  /// <param name="swivel"></param>
  public void SetMechanismSwivel(Component? swivel)
  {
    var persistentId = swivel != null ? SwivelRuntimeBridgeRegistry.Current.GetSwivelPersistentId(swivel) : 0;
    prefabConfigSync.Request_SetSwivelTargetId(persistentId);
  }

  // public MechanismAction GetActivationActionFromString(string activationActionString)
  // {
  //   if (!Enum.TryParse<MechanismAction>(activationActionString, out var result))
  //   {
  //     result = MechanismAction.CommandsHud;
  //   }
  //
  //   return result;
  // }

  // public void SyncMechanismAction()
  // {
  //   if (!isActiveAndEnabled || !this.IsNetViewValid(out var netView)) return;
  //   var activationActionString = netView.GetZDO().GetString(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.CreativeMode));
  //   SelectedAction = GetActivationActionFromString(activationActionString);
  // }

  private void HandleToggleCreativeMode()
  {
    VehicleCommands.ToggleCreativeMode();
  }

  private void HandleToggleCommandsHud()
  {
    VehicleCommands.ToggleVehicleCommandsHud();
  }

  public void OnAnimationsComplete(bool _)
  {
    RemoveAllAnimatorsFromPullSwitchAnimations();
  }

  public void RemoveAllAnimatorsFromPullSwitchAnimations()
  {
    foreach (var humanoid in m_localAnimatedHumanoids.ToList())
    {
      if (humanoid == null || humanoid.m_animator == null) continue;
      if (CharacterAnimEvent_Patch.m_animatedHumanoids.TryGetValue(humanoid.m_animator, out _))
      {
        CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(humanoid.m_animator);
      }
    }

    m_localAnimatedHumanoids.Clear();
  }

  public void AddPlayerToPullSwitchAnimations(Humanoid humanoid)
  {
    if (humanoid == null || humanoid.m_animator == null) return;
    if (!CharacterAnimEvent_Patch.m_animatedHumanoids.TryGetValue(humanoid.m_animator, out _))
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids.Add(humanoid.m_animator, this);
    }

    if (!m_localAnimatedHumanoids.Contains(humanoid))
    {
      m_localAnimatedHumanoids.Add(humanoid);
    }
  }

  public bool OnHoldActionHandler()
  {
    var hasSwivel = TargetSwivel != null || Config.GetNormalizedSwivelTargets().Count > 0;
    if (!MechanismSwitchCore.CanTriggerHoldAction(SelectedAction, hasSwivel)) return false;

    TriggerSwivelPanel();
    return true;
  }

  public bool OnPressHandler(Humanoid humanoid)
  {
    if (SelectedAction == MechanismAction.None)
    {
      return false;
    }

    switch (SelectedAction)
    {
      case MechanismAction.CommandsHud:
        HandleToggleCommandsHud();
        break;
      case MechanismAction.CreativeMode:
        HandleToggleCreativeMode();
        break;
      case MechanismAction.ColliderEditMode:
        VehicleCommands.ToggleColliderEditMode();
        break;
      case MechanismAction.SwivelEditMode:
        TriggerSwivelPanel();
        break;
      case MechanismAction.VehicleDock:
        TriggerDockSequence();
        break;
      case MechanismAction.SwivelActivateMode:
      {
        TriggerSwivelAction();
        break;
      }
      case MechanismAction.FireCannonGroup:
      {
        FireCannonGroup();
        break;
      }
      default:
        throw new ArgumentOutOfRangeException();
    }

    ToggleVisualActivationState();
    AddPlayerToPullSwitchAnimations(humanoid);

    return true;
  }

  public void FireCannonGroup()
  {
    if (!global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current.TryFireAllCannonGroups(this))
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.Center, "No target controller. This must be used on a vehicle for now.");
    }
  }

  private void NotifyLocalPlayer(string? message, string fallback)
  {
    var text = string.IsNullOrWhiteSpace(message) ? fallback : message!;
    if (PlayerMessageHandler != null)
    {
      PlayerMessageHandler(text);
      return;
    }

    if (Player.m_localPlayer != null)
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.Center, text);
    }
  }

  public bool TriggerDockSequence()
  {
    var piecesController = transform.GetComponentInParent<VehiclePiecesController>();
    if (piecesController == null)
    {
      NotifyLocalPlayer(ModTranslations.DockingMessages_NotAttachedToVehicle, "Switch must be placed on a vehicle to dock.");
      return false;
    }

    var manager = piecesController.Manager;
    if (manager == null || manager.MovementController == null || manager.PiecesController == null) return false;

    var dockCtrl = manager.GetOrAddDockController();
    var parentId = manager.m_nview != null && manager.m_nview.GetZDO() != null
      ? manager.m_nview.GetZDO().GetInt(VehicleZdoVars.MBParentId, 0)
      : manager.ParentManagerId;

    // Case 1: Currently docked or approaching as a Child -> Undock.
    if (MechanismSwitchCore.IsCurrentlyDocked(dockCtrl.IsDockingOrDocked, manager.VehicleParent != null, parentId))
    {
      dockCtrl.TryDockOrUndockNearest(out var undockMessage);
      NotifyLocalPlayer(undockMessage, "Undocked");
      return true;
    }

    // Case 2: Configured as Parent with docked children -> Release docked children.
    if (DockRole == VehicleDockRole.Parent && string.IsNullOrWhiteSpace(TargetStationId) && dockCtrl.HasDockedChildren)
    {
      dockCtrl.ReleaseAllDockedChildren();
      NotifyLocalPlayer(ModTranslations.DockingMessages_Undocked, "Released docked vehicle(s)");
      return true;
    }

    // Case 3: Bound to an exact Vehicle (vehicle_<id>) or Vehicle Station.
    if (!string.IsNullOrWhiteSpace(TargetStationId))
    {
      if (TargetStationId.StartsWith("vehicle_", StringComparison.Ordinal) &&
          int.TryParse(TargetStationId.Substring("vehicle_".Length), out var targetVehicleId) &&
          targetVehicleId != 0)
      {
        var targetVehicle = VehicleManager.GetVehicle(targetVehicleId);
        if (targetVehicle == null)
        {
          NotifyLocalPlayer(
            VehicleUIPanel.FormatDockFailureReason(StationDockFailureReason.TargetUnavailable),
            "Selected vehicle is unavailable.");
          return false;
        }

        var vehicleDockOk = DockRole == VehicleDockRole.Parent
          ? dockCtrl.RequestPullChildVehicle(targetVehicle)
          : dockCtrl.RequestVehicleTether(targetVehicle);
        if (vehicleDockOk)
        {
          NotifyLocalPlayer(ModTranslations.DockingMessages_Docked, "Docking initiated");
          return true;
        }

        NotifyLocalPlayer(
          VehicleUIPanel.FormatDockFailureReason(dockCtrl.LastFailureReason),
          "Unable to dock with bound vehicle.");
        return false;
      }

      if (dockCtrl.RequestStationDock(TargetStationId))
      {
        NotifyLocalPlayer(ModTranslations.DockingMessages_Docked, "Docking initiated");
        return true;
      }

      NotifyLocalPlayer(
        VehicleUIPanel.FormatDockFailureReason(dockCtrl.LastFailureReason),
        "Unable to dock at bound station.");
      return false;
    }

    // Case 4: Parent role -> This vehicle stays put as Controller and pulls nearest eligible non-rail vehicle as Child.
    if (DockRole == VehicleDockRole.Parent)
    {
      var candidates = dockCtrl.BuildDockCandidates(DockingConfig.DockRangeMeters);
      var sorted = StationDockListCore.FilterAndSort(candidates, new GuiListState(sortAscending: true), StationDockSortField.Distance);
      for (var i = 0; i < sorted.Count; i++)
      {
        var candidate = sorted[i];
        if (candidate.TargetKind != StationDockTargetKind.Vehicle || !candidate.IsInRange || candidate.IsRailVehicle || !candidate.IsChannelCompatible) continue;
        var childVehicle = VehicleManager.GetVehicle(candidate.VehiclePersistentId);
        if (childVehicle == null) continue;

        if (dockCtrl.RequestPullChildVehicle(childVehicle))
        {
          NotifyLocalPlayer(ModTranslations.DockingMessages_Docked, "Pulling target vehicle to dock");
          return true;
        }
      }

      NotifyLocalPlayer(ModTranslations.DockingMessages_NoVehicleToDockFound, "No dockable vehicle in range.");
      return false;
    }

    // Case 5: Child role (default) -> Dock this vehicle as Child to nearest eligible Station or Parent Vehicle.
    var docked = dockCtrl.TryDockOrUndockNearest(out var dockMessage);
    NotifyLocalPlayer(dockMessage, docked ? "Docking initiated" : "No dockable station or vehicle in range.");
    return docked;
  }

  public bool TriggerSwivelPanel()
  {
    if (!TargetSwivel && TargetSwivelId != 0)
    {
      TargetSwivel = MechanismSwitchCustomConfig.ResolveSwivel(TargetSwivelId);
    }

    if (SwivelRuntimeBridgeRegistry.Current.TryOpenUnifiedPanel(this, openConfigTab: true, isToggle: true))
    {
      return true;
    }

    LoggerProvider.LogWarning("SwivelMechanisms panel is not installed.");
    return false;
  }

  public void TriggerSwivelAction()
  {
    var targets = Config.GetNormalizedSwivelTargets();
    if (targets.Count > 1)
    {
      TriggerConfiguredSwivels(targets);
      return;
    }

    if (!TargetSwivel)
    {
      if (TargetSwivelId == 0)
      {
        if (nearbySwivelComponents.Count > 0)
        {
          TargetSwivel = nearbySwivelComponents[0];
        }
        else if (SwivelRuntimeBridgeRegistry.Current.FindAllSwivelsWithinRange(transform.position, out nearbySwivelComponents, out _))
        {
          TargetSwivel = nearbySwivelComponents[0];
        }
      }
      else
      {
        TargetSwivel = MechanismSwitchCustomConfig.ResolveSwivel(TargetSwivelId);
        if (!TargetSwivel)
        {
          return;
        }
      }
    }

    if (TargetSwivel != null)
    {
      SwivelRuntimeBridgeRegistry.Current.TryTriggerSwivelAction(TargetSwivel, out var powerDenied);
      if (powerDenied)
      {
        NotifyLocalPlayer(ModTranslations.Switch_NoPowerSingleSwivel, "Not enough power to activate this swivel.");
      }
    }
    else
    {
      LoggerProvider.LogError("No swivel detected but the user is toggling a swivel action.");
    }
  }

  private void TriggerConfiguredSwivels(List<MechanismSwivelTargetEntry> targets)
  {
    var resolvedEntries = new List<MechanismSwivelTargetEntry>(targets.Count);
    var resolvedComponents = new Dictionary<int, Component>(targets.Count);
    var currentStates = new List<MotionState>(targets.Count);

    for (var i = 0; i < targets.Count; i++)
    {
      var entry = targets[i];
      var comp = MechanismSwitchCustomConfig.ResolveSwivel(entry.SwivelId);
      if (comp == null && entry.SwivelId == TargetSwivelId && TargetSwivel != null)
      {
        comp = TargetSwivel;
      }

      if (comp == null) continue;
      if (resolvedComponents.ContainsKey(entry.SwivelId)) continue;

      resolvedEntries.Add(entry);
      resolvedComponents[entry.SwivelId] = comp;

      if (SwivelRuntimeBridgeRegistry.Current.TryGetSwivelMotionState(comp, out var motionState))
      {
        currentStates.Add(motionState);
      }
    }

    if (resolvedEntries.Count == 0)
    {
      return;
    }

    var triggerMode = SwivelTriggerMode;
    var nextPhase = MechanismSwivelTriggerCore.ResolveNextSwitchPhase(
      triggerMode,
      SwivelSyncPhaseAtTarget,
      currentStates);
    var commands = MechanismSwivelTriggerCore.ResolveCommands(
      triggerMode,
      resolvedEntries,
      nextPhase);

    var batch = new List<(Component Swivel, MechanismSwivelCommandKind Command)>(commands.Count);
    for (var i = 0; i < commands.Count; i++)
    {
      var cmd = commands[i];
      if (resolvedComponents.TryGetValue(cmd.SwivelId, out var comp) && cmd.Kind != MechanismSwivelCommandKind.None)
      {
        batch.Add((comp, cmd.Kind));
      }
    }

    SwivelRuntimeBridgeRegistry.Current.TryTriggerSwivelBatch(batch, out var triggeredCount, out var powerDeniedCount);

    if (triggeredCount == 0 && powerDeniedCount > 0)
    {
      NotifyLocalPlayer(ModTranslations.Switch_NoPowerMultiSwivel, "Not enough power to activate connected swivels.");
      return;
    }

    if (triggeredCount > 0)
    {
      if (triggerMode != MechanismSwivelTriggerMode.ToggleCurrent)
      {
        SwivelSyncPhaseAtTarget = nextPhase;
        prefabConfigSync.Request_SetSwivelSyncPhase(nextPhase);
      }

      if (powerDeniedCount > 0)
      {
        var total = triggeredCount + powerDeniedCount;
        var format = string.IsNullOrWhiteSpace(ModTranslations.Switch_PartialPowerActivatedFormat)
          ? "Activated {0}/{1} swivels (some lack power)."
          : ModTranslations.Switch_PartialPowerActivatedFormat;
        NotifyLocalPlayer(string.Format(format, triggeredCount, total), format);
      }
    }
  }


  /// <summary>
  /// TODO might need to make this more optimized. The IK animations are basic to test things.
  /// </summary>
  /// <param name="animator"></param>
  public void UpdateIK(Animator animator)
  {
    switch (MechanismSwitchCore.EvaluateIkMode(IsToggleInProgress, lerpedHandDistance))
    {
      case MechanismIkMode.ClearAndZeroWeight:
        RemoveAllAnimatorsFromPullSwitchAnimations();
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
        break;
      case MechanismIkMode.WeightOnly:
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, lerpedHandDistance);
        break;
      case MechanismIkMode.AttachAndWeight:
        animator.SetIKPosition(AvatarIKGoal.RightHand, attachPoint.position);
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, lerpedHandDistance);
        break;
    }
  }

  public bool OnAltPressHandler()
  {
    if (SwivelRuntimeBridgeRegistry.Current.TryOpenUnifiedPanel(this, openConfigTab: false, isToggle: true))
    {
      return true;
    }

    if (!MechanismSelectorPanel.Instance && Game.instance != null)
    {
      MechanismSelectorPanelIntegration.Init();
    }

    if (MechanismSelectorPanel.Instance != null)
    {
      MechanismSelectorPanel.Instance.BindTo(this, isToggle: true);
      return true;
    }

    return false;
  }

  private bool hasHoldDelay = false;
  private Stopwatch holdTimer = new();

  public bool Interact(Humanoid character, bool hold, bool alt)
  {
    if (MechanismSwitchCore.ShouldResetHoldTimer(holdTimer.ElapsedMilliseconds))
    {
      CancelInvoke(nameof(OnHoldActionHandler));
      holdTimer.Reset();
    }

    var outcome = MechanismSwitchCore.ResolveInteraction(SelectedAction, hold, alt, holdTimer.IsRunning);
    switch (outcome)
    {
      case MechanismInteractionOutcome.FireCannonGroup:
        FireCannonGroup();
        return true;
      case MechanismInteractionOutcome.StartSwivelHoldTimer:
        Invoke(nameof(OnHoldActionHandler), 1f);
        holdTimer.Restart();
        return false;
      case MechanismInteractionOutcome.Press:
        return OnPressHandler(character);
      case MechanismInteractionOutcome.AltPress:
        return OnAltPressHandler();
      default:
        return false;
    }
  }

  public string GetLocalizedActionText(MechanismAction action)
  {
    return action switch
    {
      MechanismAction.CommandsHud => ModTranslations.MechanismSwitch_CommandsHudText,
      MechanismAction.CreativeMode => ModTranslations.CreativeMode,
      MechanismAction.ColliderEditMode => ModTranslations.MechanismSwitch_MaskColliderEditMode,
      MechanismAction.SwivelEditMode => ModTranslations.MechanismMode_Swivel_Edit,
      MechanismAction.SwivelActivateMode => ModTranslations.Swivel_Name,
      MechanismAction.None => ModTranslations.MechanismMode_None,
      MechanismAction.VehicleDock => ModTranslations.MechanismMode_VehicleDock,
      MechanismAction.FireCannonGroup => ModTranslations.MechanismMode_FireCannonGroup,
      // MechanismAction.VehicleConfig => ModTranslations.MechanismMode_VehicleConfig,
      _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }


  public string GetHoverName()
  {
    return ModTranslations.MechanismSwitch_SwitchName;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    if (prefabConfigSync && !prefabConfigSync.HasInitLoaded)
    {
      prefabConfigSync.Load();
    }

    var targets = Config.GetNormalizedSwivelTargets();
    var connectedCount = targets.Count;
    var hasTargetSwivel = TargetSwivel != null || connectedCount > 0;
    var isPowerDenied = false;
    string? networkId = null;
    var hasPowerConsumer = false;
    var poweredCount = 0;
    var deniedCount = 0;

    if (connectedCount > 1)
    {
      for (var i = 0; i < targets.Count; i++)
      {
        var comp = MechanismSwitchCustomConfig.ResolveSwivel(targets[i].SwivelId);
        if (comp == null && targets[i].SwivelId == TargetSwivelId)
        {
          comp = TargetSwivel;
        }

        if (comp != null && SwivelRuntimeBridgeRegistry.Current.TryGetSwivelPowerStatus(comp, out var targetDenied, out var targetNetId))
        {
          hasPowerConsumer = true;
          if (targetDenied)
          {
            deniedCount++;
          }
          else
          {
            poweredCount++;
          }

          if (networkId == null)
          {
            networkId = targetNetId;
          }
        }
      }

      isPowerDenied = hasPowerConsumer && poweredCount == 0 && deniedCount > 0;
    }
    else
    {
      var singleTarget = TargetSwivel;
      if (singleTarget == null && connectedCount == 1)
      {
        singleTarget = MechanismSwitchCustomConfig.ResolveSwivel(targets[0].SwivelId);
      }

      hasPowerConsumer = singleTarget != null &&
        SwivelRuntimeBridgeRegistry.Current.TryGetSwivelPowerStatus(singleTarget, out isPowerDenied, out networkId);
    }

    string? requiredPowerStatus = null;
    string? networkPowerStatus = null;
    if (hasPowerConsumer)
    {
      requiredPowerStatus = PowerServiceRegistry.Current.GetMechanismRequiredPowerStatus(!isPowerDenied);
      if (SelectedAction == MechanismAction.SwivelActivateMode && connectedCount <= 1)
      {
        networkPowerStatus = PowerServiceRegistry.Current.GetNetworkPowerStatusString(networkId ?? string.Empty);
      }
    }

    var triggerModeLabel = SwivelTriggerMode switch
    {
      MechanismSwivelTriggerMode.ToggleCurrent => ModTranslations.Swivel_TriggerModeToggleCurrent,
      MechanismSwivelTriggerMode.CustomPerSwivel => ModTranslations.Swivel_TriggerModeCustomPerSwivel,
      _ => ModTranslations.Swivel_TriggerModeSyncAll
    };

    return MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = SelectedAction,
      CurrentActionPrefix = ModTranslations.MechanismSwitch_CurrentActionString,
      ActionLabel = GetLocalizedActionText(SelectedAction),
      AltActionLabel = ModTranslations.MechanismSwitch_AltActionString,
      AltHoldActionLabel = ModTranslations.MechanismSwitch_AltHoldActionString,
      NoMechanismNearbyLabel = ModTranslations.NoMechanismNearby,
      HasTargetSwivel = hasTargetSwivel,
      HasPowerConsumer = hasPowerConsumer,
      RequiredPowerStatus = requiredPowerStatus,
      NetworkPowerStatus = networkPowerStatus,
      ConnectedSwivelCount = connectedCount > 0 ? connectedCount : (TargetSwivel != null ? 1 : 0),
      SwivelTriggerModeLabel = triggerModeLabel,
      PoweredSwivelCount = poweredCount,
      PowerDeniedSwivelCount = deniedCount
    });
  }
}