namespace ValheimVehicles.SharedScripts.Logistics
{
  public enum LogisticsTransferExecutionMode
  {
    DirectZdo = 0,
    RemoteSourceFirst = 1,
    LocalSourceRemoteDest = 2
  }

  public enum LogisticsCrateMetadataSyncAction
  {
    ForceSendZdo = 0,
    SendToOwnerPeer = 1
  }

  /// <summary>
  /// Pure C# multiplayer ownership and synchronization routing rules for Logistics Storage.
  /// Keeps dedicated-server ZDO ownership, remote-peer transfer dispatch, metadata replication,
  /// and safe chest-opening rules deterministic and unit-testable offline.
  /// </summary>
  public static class LogisticsMultiplayerSyncHelper
  {
    /// <summary>
    /// Returns true only when the ZDO is owned by a different, currently connected peer.
    /// Disconnected or unowned ZDOs (owner == 0) fall back to direct server ZDO execution
    /// so transfers never stall waiting on an unreachable peer.
    /// </summary>
    public static bool IsConnectedRemotePeerOwner(long ownerPeerId, long localSessionId, bool isOwnerConnected)
    {
      return ownerPeerId != 0L && ownerPeerId != localSessionId && isOwnerConnected;
    }

    /// <summary>
    /// Determines how the server should execute a planned transfer between source and destination crates.
    /// </summary>
    public static LogisticsTransferExecutionMode ResolveTransferExecutionMode(
      long srcOwnerPeerId,
      bool isSrcOwnerConnected,
      long dstOwnerPeerId,
      bool isDstOwnerConnected,
      long localSessionId)
    {
      var srcRemote = IsConnectedRemotePeerOwner(srcOwnerPeerId, localSessionId, isSrcOwnerConnected);
      if (srcRemote)
      {
        return LogisticsTransferExecutionMode.RemoteSourceFirst;
      }

      var dstRemote = IsConnectedRemotePeerOwner(dstOwnerPeerId, localSessionId, isDstOwnerConnected);
      if (dstRemote)
      {
        return LogisticsTransferExecutionMode.LocalSourceRemoteDest;
      }

      return LogisticsTransferExecutionMode.DirectZdo;
    }

    /// <summary>
    /// Determines how the server should propagate crate metadata changes (settings, loop status,
    /// insufficient power) so both the owning client and all nearby peers stay in sync without
    /// Valheim's ZDOMan silently skipping the ZDO owner or letting the client overwrite server changes.
    /// </summary>
    public static LogisticsCrateMetadataSyncAction ResolveCrateMetadataSyncAction(
      long ownerPeerId,
      bool isOwnerConnected,
      long localSessionId)
    {
      return IsConnectedRemotePeerOwner(ownerPeerId, localSessionId, isOwnerConnected)
        ? LogisticsCrateMetadataSyncAction.SendToOwnerPeer
        : LogisticsCrateMetadataSyncAction.ForceSendZdo;
    }

    /// <summary>
    /// On a dedicated server, if a crate ZDO is unowned or owned by the dedicated server
    /// (which has no instantiated Container MonoBehaviour to answer RPC_RequestOpen),
    /// a client interacting with the chest must claim ownership first so Container.Interact succeeds.
    /// </summary>
    public static bool ShouldClaimOwnershipBeforeOpen(
      bool isLocalInstanceServer,
      bool isLocalZdoOwner,
      long zdoOwnerPeerId,
      long serverPeerId)
    {
      if (isLocalInstanceServer || isLocalZdoOwner) return false;
      return zdoOwnerPeerId == 0L || (serverPeerId != 0L && zdoOwnerPeerId == serverPeerId);
    }
  }
}
