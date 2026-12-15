// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections;
using System.Collections.Generic;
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
  public string NetworkId => Logic.NetworkId;
  public Vector3 Position => transform.position;
  public Vector3 ConnectorPoint => Position;

  public bool IsActive => Data.IsActive;
  public bool IsDemanding => Logic.IsDemanding;

  public static List<PowerConduitPlateBridge> Instances = new();
  private static Coroutine? _sharedPollCoroutine;
  private static PowerConduitPlateBridge? _sharedPollOwner;
  private const float SharedPollInterval = 0.25f;
  private const float MaxCheckRangeSqr = 16f; // 4m fast early-out before InverseTransformPoint

  public List<Player> m_localPlayers = new();
  private readonly List<Player> _playersInZoneScratch = new();
  public Coroutine? _triggerCoroutine;
  public float interval = 2f;
  public float playerBoundsMargin = 0.35f;

  public void OnEnable()
  {
    if (!Instances.Contains(this))
    {
      Instances.Add(this);
    }

    EnsureSharedPollRunning();
  }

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
  /// </summary>
  private static IEnumerator SharedPollPlayersInZoneRoutine()
  {
    var wait = new WaitForSeconds(SharedPollInterval);
    while (_sharedPollOwner != null && _sharedPollOwner.isActiveAndEnabled)
    {
      var allPlayers = Player.GetAllPlayers();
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
          instance.UpdatePlayersInZone(allPlayers);
        }
      }
      yield return wait;
    }

    _sharedPollCoroutine = null;
    _sharedPollOwner = null;
    EnsureSharedPollRunning();
  }

  public float RequestPower(float deltaTime)
  {
    LoggerProvider.LogWarning("Deprecated RequestPower");
    return 0f;
  }
  public float SupplyPower(float deltaTime)
  {
    LoggerProvider.LogWarning("Deprecated SupplyPower");
    return 0f;
  }

  public bool MustSync = false;

  private void HandlePlayerEnterActiveZone(Player player)
  {
    if (player == null) return;
    if (Data != null)
    {
      Data.AddOrUpdate(player.GetOwner(), player.GetEitr(), player.GetMaxEitr());
    }
    if (!m_localPlayers.Contains(player)) m_localPlayers.Add(player);
    if (Logic != null && Data != null)
    {
      Logic.SetHasPlayerInRange(Data.HasPlayersWithEitr);
    }
  }

  private void HandlePlayerExitActiveZone(Player player)
  {
    if (player == null) return;
    if (Data != null)
    {
      Data.RemovePlayer(player.GetOwner());
    }
    if (m_localPlayers.Contains(player)) m_localPlayers.Remove(player);
    if (Logic != null && Data != null)
    {
      Logic.SetHasPlayerInRange(Data.HasPlayersWithEitr);
    }
  }

  private void ClearTrackedPlayers()
  {
    if (m_localPlayers.Count == 0) return;

    var hasNetView = this.IsNetViewValid(out var netView);
    for (var i = m_localPlayers.Count - 1; i >= 0; i--)
    {
      var player = m_localPlayers[i];
      if (player != null)
      {
        var peerId = player.GetOwner();
        if (Data != null)
        {
          Data.RemovePlayer(peerId);
        }
        if (hasNetView)
        {
          PowerSystemRPC.Request_PlayerExitedConduit(netView.GetZDO().m_uid, peerId);
        }
      }
    }

    m_localPlayers.Clear();
    if (Logic != null && Data != null)
    {
      Logic.SetHasPlayerInRange(Data.HasPlayersWithEitr);
    }
  }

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

  private void UpdatePlayersInZone(List<Player>? allPlayers)
  {
    if (Data == null || Logic == null) return;

    _playersInZoneScratch.Clear();
    if (allPlayers != null)
    {
      for (var i = 0; i < allPlayers.Count; i++)
      {
        var player = allPlayers[i];
        if (player != null && IsPlayerInsideTriggerZone(player))
        {
          _playersInZoneScratch.Add(player);
        }
      }
    }

    // Handle players that exited or were destroyed.
    var hasNetView = this.IsNetViewValid(out var netView);
    for (var i = m_localPlayers.Count - 1; i >= 0; i--)
    {
      var tracked = m_localPlayers[i];
      if (tracked == null || !_playersInZoneScratch.Contains(tracked))
      {
        if (tracked != null)
        {
          var peerId = tracked.GetOwner();
          HandlePlayerExitActiveZone(tracked);
          if (hasNetView)
          {
            PowerSystemRPC.Request_PlayerExitedConduit(netView.GetZDO().m_uid, peerId);
          }
        }
        else
        {
          m_localPlayers.RemoveAt(i);
        }
      }
    }

    // Handle players that entered or remain in the zone.
    var anyEntered = false;
    for (var i = 0; i < _playersInZoneScratch.Count; i++)
    {
      var player = _playersInZoneScratch[i];
      if (!m_localPlayers.Contains(player))
      {
        anyEntered = true;
      }
      HandlePlayerEnterActiveZone(player);
    }

    if (m_localPlayers.Count > 0)
    {
      if (anyEntered && hasNetView)
      {
        PowerSystemRPC.Request_OfferAllPlayerEitr(netView.m_zdo, m_localPlayers);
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
  /// A polling system to update eitr across active conduits. Will only call from active client components.
  /// </summary>
  private IEnumerator HandleTriggerRoutine()
  {
    if (!this.IsNetViewValid(out var netview))
    {
      _triggerCoroutine = null;
      yield break;
    }
    while (isActiveAndEnabled && m_localPlayers.Count > 0 && netview != null && netview.m_zdo != null)
    {
      PowerSystemRPC.Request_OfferAllPlayerEitr(netview.m_zdo, m_localPlayers);
      yield return new WaitForSeconds(interval);
    }
    _triggerCoroutine = null;
  }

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

  protected override void OnDestroy()
  {
    base.OnDestroy();
  }
  protected override void RegisterDefaultRPCs() {}

  public void SetNetworkId(string id)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    var idFromZdo = netView.GetZDO().GetString(VehicleZdoVars.PowerSystem_NetworkId);
    Logic.SetNetworkId(idFromZdo);
  }
}