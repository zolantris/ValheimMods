// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Interfaces;
using Zolantris.Shared;

public class PowerConduitPlateBridge :
  PowerNetworkDataEntity<PowerConduitPlateBridge, PowerConduitPlateComponent, PowerConduitData>,
  IPowerConduit
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour delegation property; conduit behavior is covered by PowerConduitData.")]
  public string NetworkId => Logic.NetworkId;
  [ExcludeFromCodeCoverage(Justification = "Unity Transform native ICall wrapper.")]
  public Vector3 Position => transform.position;
  [ExcludeFromCodeCoverage(Justification = "Unity Transform native ICall wrapper.")]
  public Vector3 ConnectorPoint => Position;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour delegation property; conduit state is covered by PowerConduitData.")]
  public bool IsActive => Data.IsActive;
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour delegation property; conduit state is covered by PowerConduitData.")]
  public bool IsDemanding => Logic.IsDemanding;

  public static List<PowerConduitPlateBridge> Instances = new();
  private static Coroutine? _sharedPollCoroutine;
  private static PowerConduitPlateBridge? _sharedPollOwner;
  private const float SharedPollInterval = 0.25f;
  private const float MaxCheckRangeSqr = 16f; // 4m fast early-out before InverseTransformPoint

  public List<Player> m_localPlayers = new();
  private readonly PowerConduitLocalPlayerTracker _localPlayerTracker = new();
  public Coroutine? _triggerCoroutine;
  public float interval = 1f;
  public float playerBoundsMargin = 0.35f;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle hook; zone tracking state is covered by PowerConduitLocalPlayerTracker.")]
  public void OnEnable()
  {
    if (!Instances.Contains(this))
    {
      Instances.Add(this);
    }

    EnsureSharedPollRunning();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle hook; zone tracking cleanup is covered by PowerConduitLocalPlayerTracker.")]
  public void OnDisable()
  {
    if (_triggerCoroutine != null)
    {
      StopCoroutine(_triggerCoroutine);
      _triggerCoroutine = null;
    }

    ClearTrackedPlayers();
    Instances.Remove(this);
    Instances.RemoveAll(x => x == null);

    if (_sharedPollOwner == this)
    {
      if (_sharedPollCoroutine != null)
      {
        StopCoroutine(_sharedPollCoroutine);
        _sharedPollCoroutine = null;
      }
      _sharedPollOwner = null;
      EnsureSharedPollRunning();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity coroutine lifecycle adapter; zone tracking logic is covered by PowerConduitLocalPlayerTracker.")]
  private static void EnsureSharedPollRunning()
  {
    if (_sharedPollCoroutine != null && _sharedPollOwner != null && _sharedPollOwner.isActiveAndEnabled)
    {
      return;
    }

    _sharedPollCoroutine = null;
    _sharedPollOwner = null;

    for (var i = 0; i < Instances.Count; i++)
    {
      var instance = Instances[i];
      if (instance != null && instance.isActiveAndEnabled)
      {
        _sharedPollOwner = instance;
        _sharedPollCoroutine = instance.StartCoroutine(SharedPollPlayersInZoneRoutine());
        return;
      }
    }
  }

  /// <summary>
  /// Single shared polling loop across all active power plates so hundreds of plates only use one coroutine
  /// and no Rigidbody/FixedJoint is needed on vehicles.
  /// Polls only Player.m_localPlayer because Valheim does not sync m_eitr/m_maxEitr for remote player proxies.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity coroutine polling loop over Player.m_localPlayer; transition logic is covered by PowerConduitLocalPlayerTracker.")]
  private static IEnumerator SharedPollPlayersInZoneRoutine()
  {
    var wait = new WaitForSeconds(SharedPollInterval);
    while (_sharedPollOwner != null && _sharedPollOwner.isActiveAndEnabled)
    {
      var localPlayer = Player.m_localPlayer;
      for (var i = Instances.Count - 1; i >= 0; i--)
      {
        var instance = Instances[i];
        if (instance == null)
        {
          Instances.RemoveAt(i);
          continue;
        }
        if (instance.isActiveAndEnabled)
        {
          instance.UpdateLocalPlayerInZone(localPlayer);
        }
      }
      yield return wait;
    }

    _sharedPollCoroutine = null;
    _sharedPollOwner = null;
    EnsureSharedPollRunning();
  }

  [ExcludeFromCodeCoverage(Justification = "Deprecated IPowerConduit stub retained for interface compatibility.")]
  public float RequestPower(float deltaTime)
  {
    LoggerProvider.LogWarning("Deprecated RequestPower");
    return 0f;
  }

  [ExcludeFromCodeCoverage(Justification = "Deprecated IPowerConduit stub retained for interface compatibility.")]
  public float SupplyPower(float deltaTime)
  {
    LoggerProvider.LogWarning("Deprecated SupplyPower");
    return 0f;
  }

  public bool MustSync = false;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour cleanup adapter; local player exit state is covered by PowerConduitLocalPlayerTracker.")]
  private void ClearTrackedPlayers()
  {
    var hadLocalPlayer = _localPlayerTracker.Clear(Data, out var exitedPeerId);
    m_localPlayers.Clear();

    if (hadLocalPlayer && this.IsNetViewValid(out var netView))
    {
      PowerSystemRPC.Request_PlayerExitedConduit(netView.GetZDO().m_uid, exitedPeerId);
    }

    if (Logic != null && Data != null)
    {
      Logic.SetHasPlayerInRange(Data.HasPlayersWithEitr);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Transform/Collider hierarchy lookup.")]
  private Collider? FindTriggerCollider()
  {
    var colliders = transform.GetComponentsInChildren<Collider>(true);
    for (var i = 0; i < colliders.Length; i++)
    {
      if (colliders[i] != null && colliders[i].isTrigger)
      {
        return colliders[i];
      }
    }

    return transform.GetComponentInChildren<Collider>();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Collider/Transform bounds adapter; box containment math is covered by PowerConduitData.IsLocalPointInBox.")]
  private bool IsPlayerInsideTriggerZone(Player player)
  {
    if (player == null || player.IsDead()) return false;
    if (Logic == null) return false;

    var triggerCollider = Logic.m_triggerCollider;
    if (triggerCollider == null || !triggerCollider.isTrigger)
    {
      triggerCollider = FindTriggerCollider();
      Logic.m_triggerCollider = triggerCollider;
    }

    if (triggerCollider == null) return false;

    // Sample slightly above feet so a player standing on the plate is cleanly inside the trigger volume.
    var samplePoint = player.transform.position + Vector3.up * 0.5f;

    // Fast squared-distance early-out before InverseTransformPoint.
    if ((samplePoint - triggerCollider.transform.position).sqrMagnitude > MaxCheckRangeSqr)
    {
      return false;
    }

    if (triggerCollider is BoxCollider boxCollider)
    {
      var localPoint = boxCollider.transform.InverseTransformPoint(samplePoint);
      return PowerConduitData.IsLocalPointInBox(localPoint, boxCollider.center, boxCollider.size, playerBoundsMargin);
    }

    return triggerCollider.bounds.Contains(samplePoint);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Player/ZNetView polling adapter; enter/stay/exit transitions are covered by PowerConduitLocalPlayerTracker.")]
  private void UpdateLocalPlayerInZone(Player? localPlayer)
  {
    if (Data == null || Logic == null) return;

    var hasLiveLocalPlayer = localPlayer != null && !localPlayer.IsDead();
    var isInsideZone = hasLiveLocalPlayer && IsPlayerInsideTriggerZone(localPlayer!);
    var localPeerId = hasLiveLocalPlayer ? localPlayer!.GetOwner() : 0L;
    var localEitr = isInsideZone ? localPlayer!.GetEitr() : 0f;
    var localMaxEitr = isInsideZone ? localPlayer!.GetMaxEitr() : 0f;

    var step = _localPlayerTracker.Step(
      Data,
      hasLiveLocalPlayer,
      localPeerId,
      isInsideZone,
      localEitr,
      localMaxEitr);

    m_localPlayers.Clear();
    if (step.IsTrackedInsideZone && localPlayer != null)
    {
      m_localPlayers.Add(localPlayer);
    }

    Logic.SetHasPlayerInRange(Data.HasPlayersWithEitr);

    var hasNetView = this.IsNetViewValid(out var netView);
    if (step.ShouldSendExit && hasNetView)
    {
      PowerSystemRPC.Request_PlayerExitedConduit(netView.GetZDO().m_uid, step.ExitedPeerId);
    }

    if (step.IsTrackedInsideZone)
    {
      if (step.ShouldSendOffer && hasNetView && m_localPlayers.Count > 0)
      {
        PowerSystemRPC.Request_OfferAllPlayerEitr(netView.GetZDO(), m_localPlayers);
      }

      if (_triggerCoroutine == null)
      {
        _triggerCoroutine = StartCoroutine(HandleTriggerRoutine());
      }
    }
    else if (_triggerCoroutine != null)
    {
      StopCoroutine(_triggerCoroutine);
      _triggerCoroutine = null;
    }
  }

  /// <summary>
  /// A polling system to update the local player's eitr across active conduits.
  /// Waits one interval before the next refresh because entry already sends an immediate report.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity coroutine loop for periodic local player Eitr RPC refresh.")]
  private IEnumerator HandleTriggerRoutine()
  {
    if (!this.IsNetViewValid(out var netview))
    {
      _triggerCoroutine = null;
      yield break;
    }

    var wait = new WaitForSeconds(interval);
    while (isActiveAndEnabled && _localPlayerTracker.HasTrackedLocalPlayer && m_localPlayers.Count > 0 && netview != null && netview.IsValid())
    {
      yield return wait;
      if (!isActiveAndEnabled || !_localPlayerTracker.HasTrackedLocalPlayer || m_localPlayers.Count == 0 || netview == null || !netview.IsValid())
      {
        break;
      }

      var zdo = netview.GetZDO();
      if (zdo == null) break;
      PowerSystemRPC.Request_OfferAllPlayerEitr(zdo, m_localPlayers);
    }
    _triggerCoroutine = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Start wiring to PowerSystemRegistry coroutine.")]
  protected override void Start()
  {
    this.WaitForPowerSystemNodeData<PowerConduitData>((data) =>
    {
      Data = data;
      Data.Load();
      Logic.GetPlayerEitr = () => PowerConduitData.GetAverageEitr(Data.PlayerPeerToData.Values.ToList(), Data.PlayerPeerToData);
      Logic.AddPlayerEitr = val => Data.AddEitrToPlayers(val);
      Logic.SubtractPlayerEitr = val => Data.TryRemoveEitrFromPlayers(val);
    });

    base.Start();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle override.")]
  protected override void OnDestroy()
  {
    base.OnDestroy();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour RPC registration hook.")]
  protected override void RegisterDefaultRPCs() {}

  [ExcludeFromCodeCoverage(Justification = "Unity ZNetView/ZDO network ID sync wrapper.")]
  public void SetNetworkId(string id)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    var idFromZdo = netView.GetZDO().GetString(VehicleZdoVars.PowerSystem_NetworkId);
    Logic.SetNetworkId(idFromZdo);
  }
}