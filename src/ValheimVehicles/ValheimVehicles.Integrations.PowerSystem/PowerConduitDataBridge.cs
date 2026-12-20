using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Integrations.PowerSystem.Interfaces;
using ValheimVehicles.RPC;
namespace ValheimVehicles.SharedScripts.PowerSystem.Compute;

public partial class PowerConduitData : IPowerComputeZdoSync
{
  // for integration
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO construction wrapper; conduit behavior is covered through the shared data model.")]
  public PowerConduitData(ZDO zdo) : base(zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.GetPrefab();
    Mode = GetVariant(PrefabHash);
    OnLoad += OnLoadZDOSync;
    OnSave += OnSaveZDOSync;
    Load();
  }

  /// <summary>
  /// Todo might have to abstract this to a peer system if the player is accessible via server and just send the increment from the player.
  /// </summary>
  public class PlayerEitrDataBridge : PlayerEitrData
  {
    public PlayerEitrDataBridge(long playerId, float eitr, float eitrCapacity, PowerConduitData conduitData) : base(playerId, eitr, eitrCapacity, conduitData)
    {
      Request_UseEitr = PlayerEitrRPC.Request_UseEitr;
      Request_AddEitr = PlayerEitrRPC.Request_AddEitr;
    }
  }

  public void SanitizePlayerDataDictionary()
  {
    var keysToRemove = new List<long>();
    foreach (var playerEitrData in PlayerPeerToData)
    {
      if (playerEitrData.Key == 0 || playerEitrData.Value == null)
      {
        keysToRemove.Add(playerEitrData.Key);
      }
    }
    keysToRemove.ForEach(x => PlayerPeerToData.Remove(x));
  }

  public void ClearData()
  {
    // A report is merged on the server with reports from the other clients.
    // Clearing here makes the last client to report erase every other player.
    SanitizePlayerDataDictionary();
  }

  public bool AddOrUpdate(long playerId, float currentEitr, float maxEitr)
  {
    SanitizePlayerDataDictionary();

    var playerData = new PlayerEitrDataBridge(playerId, currentEitr, maxEitr, this);

    if (PlayerPeerToData.ContainsKey(playerId))
    {
      PlayerPeerToData[playerData.PlayerId] = playerData;
    }
    else
    {
      PlayerPeerToData.Add(playerData.PlayerId, playerData);
    }

    return true;
  }

  public bool TryApplyPeerReport(long senderPeerId, long playerPeerId, float currentEitr, float maxEitr)
  {
    if (!CanAcceptPeerReport(senderPeerId, playerPeerId))
    {
      return false;
    }

    return AddOrUpdate(playerPeerId, currentEitr, maxEitr);
  }

  public bool TryRemovePlayerFromPeer(long senderPeerId, long playerPeerId)
  {
    if (!CanAcceptPeerReport(senderPeerId, playerPeerId))
    {
      return false;
    }

    RemovePlayer(playerPeerId);
    return true;
  }

  public void RemovePlayer(long playerPeerId)
  {
    if (!PlayerPeerToData.Remove(playerPeerId))
    {
      SanitizePlayerDataDictionary();
    }
  }

  /// <summary>
  /// Main simulation method for Drain Mode.
  /// </summary>
  public float DrainSimulate(float requestedEnergy)
  {
    TryRemoveEitrFromPlayers(requestedEnergy);

    return 0f;
  }

  /// <summary>
  /// Main simulation method for Charge Mode. Not ready.
  /// TODO implement this. 
  /// </summary>
  public float ChargeSimulate(float availableEnergy)
  {
    return 0f;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO load wrapper; conduit behavior is covered through the shared data model.")]
  public void OnLoadZDOSync()
  {
    WithIsValidCheck((validZdo) =>
    {
      // shared config
      OnSharedConfigSync();
    });
  }

  public static float GetAverageEitr(List<PlayerEitrData> playersWithinZone, Dictionary<long, PlayerEitrData> playerDataById)
  {
    var total = 0f;
    var count = 0;

    foreach (var player in playersWithinZone)
    {
      if (player.Eitr < 0.5f)
      {
        playerDataById.Remove(player.PlayerId);
        continue;
      }
      total += player.Eitr;
      count++;
    }

    return count > 0 ? total / count : 0f;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO persistence wrapper; conduit behavior is covered through the shared data model.")]
  public void OnSaveZDOSync()
  {
    WithIsValidCheck(_ => OnSharedConfigSave());
  }

  public bool HasPlayersWithEitr => GetAllPlayerEitr() > 1f;
}

public readonly struct ConduitLocalPlayerZoneStep
{
  public readonly bool ShouldSendExit;
  public readonly long ExitedPeerId;
  public readonly bool ShouldSendOffer;
  public readonly bool IsTrackedInsideZone;

  public ConduitLocalPlayerZoneStep(bool shouldSendExit, long exitedPeerId, bool shouldSendOffer, bool isTrackedInsideZone)
  {
    ShouldSendExit = shouldSendExit;
    ExitedPeerId = exitedPeerId;
    ShouldSendOffer = shouldSendOffer;
    IsTrackedInsideZone = isTrackedInsideZone;
  }
}

/// <summary>
/// Tracks only the local player's presence on a conduit plate so each client reports
/// and exits exclusively its own authoritative Eitr without clobbering remote players.
/// </summary>
public sealed class PowerConduitLocalPlayerTracker
{
  public long TrackedPeerId { get; private set; }
  public bool HasTrackedLocalPlayer => TrackedPeerId != 0L;

  public ConduitLocalPlayerZoneStep Step(
    PowerConduitData? data,
    bool hasLiveLocalPlayer,
    long localPlayerPeerId,
    bool isLocalPlayerInsideZone,
    float localPlayerEitr,
    float localPlayerMaxEitr)
  {
    var shouldTrackLocalPlayer = hasLiveLocalPlayer && isLocalPlayerInsideZone && localPlayerPeerId != 0L;
    var shouldSendExit = false;
    var exitedPeerId = 0L;

    if (TrackedPeerId != 0L && (!shouldTrackLocalPlayer || TrackedPeerId != localPlayerPeerId))
    {
      exitedPeerId = TrackedPeerId;
      shouldSendExit = true;
      data?.RemovePlayer(exitedPeerId);
      TrackedPeerId = 0L;
    }

    var shouldSendOffer = false;
    if (shouldTrackLocalPlayer)
    {
      shouldSendOffer = TrackedPeerId != localPlayerPeerId;
      TrackedPeerId = localPlayerPeerId;
      data?.AddOrUpdate(localPlayerPeerId, localPlayerEitr, localPlayerMaxEitr);
    }

    return new ConduitLocalPlayerZoneStep(shouldSendExit, exitedPeerId, shouldSendOffer, TrackedPeerId != 0L);
  }

  public bool Clear(PowerConduitData? data, out long exitedPeerId)
  {
    if (TrackedPeerId == 0L)
    {
      exitedPeerId = 0L;
      return false;
    }

    exitedPeerId = TrackedPeerId;
    TrackedPeerId = 0L;
    data?.RemovePlayer(exitedPeerId);
    return true;
  }
}