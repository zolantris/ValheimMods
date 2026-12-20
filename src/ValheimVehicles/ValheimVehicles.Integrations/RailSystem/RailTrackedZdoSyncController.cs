using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Integrations;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Integrations.RailSystem;

public sealed class RailTrackedZdoSyncController : MonoBehaviour
{
  public static RailTrackedZdoSyncController? Instance;

  private readonly RailPowerZdoIndexCore _index;
  private readonly HashSet<long> _syncedPeers;
  private float _nextServerScan;
  private float _nextClientRequest;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour initialization wrapper; index behavior is covered by RailPowerZdoIndexCore.")]
  public RailTrackedZdoSyncController()
  {
    _index = new RailPowerZdoIndexCore();
    _syncedPeers = new HashSet<long>();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity singleton creation and DontDestroyOnLoad integration glue.")]
  public static RailTrackedZdoSyncController EnsureInstance()
  {
    if (Instance != null) return Instance;
    var go = new GameObject("ValheimVehicles_RailTrackedZdoSyncController");
    DontDestroyOnLoad(go);
    Instance = go.AddComponent<RailTrackedZdoSyncController>();
    return Instance;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle event-wiring adapter.")]
  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(gameObject);
      return;
    }

    Instance = this;
    ZdoWatchController.OnLoad += HandleZdoChanged;
    ZdoWatchController.OnDeserialize += HandleZdoChanged;
    ZdoWatchController.OnReset += HandleZdoRemoved;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle event-unwiring adapter.")]
  private void OnDestroy()
  {
    ZdoWatchController.OnLoad -= HandleZdoChanged;
    ZdoWatchController.OnDeserialize -= HandleZdoChanged;
    ZdoWatchController.OnReset -= HandleZdoRemoved;
    if (Instance == this) Instance = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity update loop adapter around Valheim ZDO and peer APIs.")]
  private void Update()
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var now = Time.unscaledTime;
    if (!ZNet.instance.IsServer())
    {
      if (now >= _nextClientRequest)
      {
        _nextClientRequest = now + 15f;
        RailTrackedZdoRPC.Request();
      }

      return;
    }

    if (now >= _nextServerScan)
    {
      _nextServerScan = now + 2f;
      ServerScanAllZdos();
    }

    ServerSyncNewPeers();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO load callback adapter.")]
  private void HandleZdoChanged(ZDO zdo)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    ServerTrackZdo(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO removal callback adapter.")]
  private void HandleZdoRemoved(ZDO zdo)
  {
    if (zdo == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (_index.Remove(zdo.m_uid.UserID, zdo.m_uid.ID))
      RailTrackedZdoRPC.Broadcast(_index.Snapshot());
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim global ZDO dictionary integration; index state is covered by RailPowerZdoIndexCore.")]
  private void ServerScanAllZdos()
  {
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null) return;
    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      ServerTrackZdo(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO integration and persistent-ID bridge; index state is covered by RailPowerZdoIndexCore.")]
  private void ServerTrackZdo(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return;
    var kind = RailPowerZdoKindResolver.Resolve(
      zdo.GetPrefab(),
      RailPrefabNames.RailRelaySpire.GetStableHashCode(),
      PrefabNames.VehicleStation.GetStableHashCode(),
      PrefabNames.RailVehicle.GetStableHashCode(),
      PrefabNameHashes.Mechanism_Power_Storage_Eitr);
    if (kind == null) return;

    ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
    ZdoWatchController.Instance?.HandleRegisterPersistentId(zdo);
    if (kind == RailPowerZdoKind.PowerStorage)
      PowerSystemClusterManager.RegisterPowerData(zdo);

    if (!_index.Add(zdo.m_uid.UserID, zdo.m_uid.ID, kind.Value)) return;
    RailTrackedZdoRPC.Broadcast(_index.Snapshot());
    ForceSendToAllReadyPeers(zdo.m_uid);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim peer lifecycle adapter.")]
  private void ServerSyncNewPeers()
  {
    var peers = ZNet.instance?.m_peers;
    if (peers == null) return;

    if (_syncedPeers.Count > 0)
    {
      var active = new HashSet<long>();
      for (var i = 0; i < peers.Count; i++)
        if (peers[i] != null && peers[i].IsReady())
          active.Add(peers[i].m_uid);
      _syncedPeers.RemoveWhere(id => !active.Contains(id));
    }

    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      if (_syncedPeers.Add(peer.m_uid)) ServerSyncToPeer(peer.m_uid);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC and ZDO peer transport adapter.")]
  public void ServerSyncToPeer(long peerId)
  {
    if (ZDOMan.instance == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var records = _index.Snapshot();
    RailTrackedZdoRPC.Broadcast(records, peerId);
    var peer = ZDOMan.instance.GetPeer(peerId);
    if (peer == null) return;
    for (var i = 0; i < records.Count; i++)
      peer.ForceSendZDO(new ZDOID(records[i].UserId, records[i].Id));
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim peer transport adapter.")]
  private void ForceSendToAllReadyPeers(ZDOID zdoId)
  {
    var peers = ZNet.instance?.m_peers;
    if (peers == null || ZDOMan.instance == null) return;
    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      ZDOMan.instance.GetPeer(peer.m_uid)?.ForceSendZDO(zdoId);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim client RPC adapter; replacement behavior is covered by RailPowerZdoIndexCore.")]
  public void ClientApply(IReadOnlyList<RailPowerZdoRecord>? records)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer()) return;
    _index.Replace(records);
  }
}
