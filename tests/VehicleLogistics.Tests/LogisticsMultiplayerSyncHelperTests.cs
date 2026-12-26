using NUnit.Framework;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsMultiplayerSyncHelperTests
{
  [TestCase(0L, 100L, true, false)]
  [TestCase(100L, 100L, true, false)]
  [TestCase(200L, 100L, false, false)]
  [TestCase(200L, 100L, true, true)]
  public void IsConnectedRemotePeerOwner_ReturnsExpectedResult(
    long ownerPeerId,
    long localSessionId,
    bool isOwnerConnected,
    bool expected)
  {
    var actual = LogisticsMultiplayerSyncHelper.IsConnectedRemotePeerOwner(
      ownerPeerId,
      localSessionId,
      isOwnerConnected);

    Assert.That(actual, Is.EqualTo(expected));
  }

  [Test]
  public void ResolveTransferExecutionMode_BothUnownedOrServerOwned_ReturnsDirectZdo()
  {
    var unowned = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 0L,
      isSrcOwnerConnected: false,
      dstOwnerPeerId: 0L,
      isDstOwnerConnected: false,
      localSessionId: 100L);
    Assert.That(unowned, Is.EqualTo(LogisticsTransferExecutionMode.DirectZdo));

    var serverOwned = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 100L,
      isSrcOwnerConnected: true,
      dstOwnerPeerId: 100L,
      isDstOwnerConnected: true,
      localSessionId: 100L);
    Assert.That(serverOwned, Is.EqualTo(LogisticsTransferExecutionMode.DirectZdo));
  }

  [Test]
  public void ResolveTransferExecutionMode_DisconnectedPeerOwners_FallsBackToDirectZdo()
  {
    var mode = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 200L,
      isSrcOwnerConnected: false,
      dstOwnerPeerId: 300L,
      isDstOwnerConnected: false,
      localSessionId: 100L);

    Assert.That(mode, Is.EqualTo(LogisticsTransferExecutionMode.DirectZdo));
  }

  [Test]
  public void ResolveTransferExecutionMode_ConnectedRemoteSource_ReturnsRemoteSourceFirst()
  {
    var modeBothRemote = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 200L,
      isSrcOwnerConnected: true,
      dstOwnerPeerId: 300L,
      isDstOwnerConnected: true,
      localSessionId: 100L);
    Assert.That(modeBothRemote, Is.EqualTo(LogisticsTransferExecutionMode.RemoteSourceFirst));

    var modeOnlySrcRemote = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 200L,
      isSrcOwnerConnected: true,
      dstOwnerPeerId: 0L,
      isDstOwnerConnected: false,
      localSessionId: 100L);
    Assert.That(modeOnlySrcRemote, Is.EqualTo(LogisticsTransferExecutionMode.RemoteSourceFirst));
  }

  [Test]
  public void ResolveTransferExecutionMode_LocalSourceAndConnectedRemoteDest_ReturnsLocalSourceRemoteDest()
  {
    var mode = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwnerPeerId: 100L,
      isSrcOwnerConnected: true,
      dstOwnerPeerId: 200L,
      isDstOwnerConnected: true,
      localSessionId: 100L);

    Assert.That(mode, Is.EqualTo(LogisticsTransferExecutionMode.LocalSourceRemoteDest));
  }

  [Test]
  public void ResolveCrateMetadataSyncAction_ConnectedRemoteOwner_SendsToOwnerPeer()
  {
    var action = LogisticsMultiplayerSyncHelper.ResolveCrateMetadataSyncAction(
      ownerPeerId: 200L,
      isOwnerConnected: true,
      localSessionId: 100L);

    Assert.That(action, Is.EqualTo(LogisticsCrateMetadataSyncAction.SendToOwnerPeer));
  }

  [TestCase(0L, false, 100L)]
  [TestCase(100L, true, 100L)]
  [TestCase(200L, false, 100L)]
  public void ResolveCrateMetadataSyncAction_UnownedServerOrDisconnected_UsesForceSendZdo(
    long ownerPeerId,
    bool isOwnerConnected,
    long localSessionId)
  {
    var action = LogisticsMultiplayerSyncHelper.ResolveCrateMetadataSyncAction(
      ownerPeerId,
      isOwnerConnected,
      localSessionId);

    Assert.That(action, Is.EqualTo(LogisticsCrateMetadataSyncAction.ForceSendZdo));
  }

  [Test]
  public void ShouldClaimOwnershipBeforeOpen_ClientOpeningServerOwnedOrUnownedCrate_ReturnsTrue()
  {
    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: false,
        isLocalZdoOwner: false,
        zdoOwnerPeerId: 100L,
        serverPeerId: 100L),
      Is.True);

    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: false,
        isLocalZdoOwner: false,
        zdoOwnerPeerId: 0L,
        serverPeerId: 100L),
      Is.True);
  }

  [Test]
  public void ShouldClaimOwnershipBeforeOpen_ServerOrAlreadyOwnedOrOtherClientOwned_ReturnsFalse()
  {
    // Listen server / host
    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: true,
        isLocalZdoOwner: false,
        zdoOwnerPeerId: 100L,
        serverPeerId: 100L),
      Is.False);

    // Client already owns ZDO
    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: false,
        isLocalZdoOwner: true,
        zdoOwnerPeerId: 200L,
        serverPeerId: 100L),
      Is.False);

    // Another connected client owns the ZDO (Container.Interact routes RequestOpen to that client)
    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: false,
        isLocalZdoOwner: false,
        zdoOwnerPeerId: 300L,
        serverPeerId: 100L),
      Is.False);

    // Unknown serverPeerId (0) with non-zero owner
    Assert.That(
      LogisticsMultiplayerSyncHelper.ShouldClaimOwnershipBeforeOpen(
        isLocalInstanceServer: false,
        isLocalZdoOwner: false,
        zdoOwnerPeerId: 300L,
        serverPeerId: 0L),
      Is.False);
  }
}
