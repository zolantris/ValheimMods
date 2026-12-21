using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using NSubstitute;
using NUnit.Framework;
using ZdoWatcher;
using ZdoWatcher.Patches;
using ZdoWatcher.ZdoWatcher.Services;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class PersistentIdServiceControllerTests
{
  private PersistentIdRegistry _registry = null!;
  private IZdoStore _store = null!;
  private PersistentIdService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _registry = new PersistentIdRegistry();
    _store = Substitute.For<IZdoStore>();
    _store.IsAvailable.Returns(true);
    _service = new PersistentIdService(_registry, _store);
  }

  private static ZDOID Id(long user, uint id) => new ZDOID(user, id);

  [Test]
  public void Registry_IsExposed()
  {
    Assert.That(_service.Registry, Is.SameAs(_registry));
  }

  [TestCase(0, false)]
  [TestCase(5, true)]
  public void TryReadPersistentId_ReturnsNonZero(int raw, bool expected)
  {
    Assert.That(PersistentIdService.TryReadPersistentId(raw, out var id), Is.EqualTo(expected));
    Assert.That(id, Is.EqualTo(raw));
  }

  [Test]
  public void GetOrCreate_None_ReturnsZeroWithoutPersist()
  {
    var called = false;
    Assert.That(_service.GetOrCreate(ZDOID.None, 0, _ => called = true), Is.EqualTo(0));
    Assert.That(called, Is.False);
  }

  [Test]
  public void GetOrCreate_Existing_ReturnsExisting()
  {
    var called = false;
    Assert.That(_service.GetOrCreate(Id(1, 2), 77, _ => called = true), Is.EqualTo(77));
    Assert.That(called, Is.False);
  }

  [Test]
  public void GetOrCreate_New_AllocatesRegistersAndPersists()
  {
    var persisted = 0;
    var zdoId = Id(1, 2);
    var id = _service.GetOrCreate(zdoId, 0, v => persisted = v);
    Assert.That(id, Is.Not.EqualTo(0));
    Assert.That(persisted, Is.EqualTo(id));
    Assert.That(_registry.TryGet(id, out var got), Is.True);
    Assert.That(got, Is.EqualTo(zdoId));
  }

  [Test]
  public void ResolveZdoId_StoreUnavailable_ReturnsNull()
  {
    _registry.Register(3, Id(1, 1));
    _store.IsAvailable.Returns(false);
    Assert.That(_service.ResolveZdoId(3), Is.Null);
  }

  [Test]
  public void ResolveZdoId_KnownAndUnknown()
  {
    _registry.Register(3, Id(1, 1));
    Assert.That(_service.ResolveZdoId(3), Is.EqualTo(Id(1, 1)));
    Assert.That(_service.ResolveZdoId(4), Is.Null);
  }

  [Test]
  public void GetSyncTargets_FiltersByStateAndLiveness()
  {
    var live = Id(1, 1);
    var dead = Id(1, 2);
    _registry.Register(1, live);
    _registry.Register(2, dead);
    _store.IsLive(live).Returns(true);
    _store.IsLive(dead).Returns(false);

    var targets = _service.GetSyncTargets(true, true);
    Assert.That(targets, Is.EquivalentTo(new[] { live }));
    Assert.That(_service.GetSyncTargets(false, true), Is.Empty);
    Assert.That(_service.GetSyncTargets(true, false), Is.Empty);

    _store.IsAvailable.Returns(false);
    Assert.That(_service.GetSyncTargets(true, true), Is.Empty);
  }

  [TestCase(0, false, -1)]
  [TestCase(1, true, 0)]
  [TestCase(2, true, 1)]
  public void TryGetNewestPeerIndex_HandlesFirstAndLaterPeers(int peerCount, bool expected, int expectedIndex)
  {
    Assert.That(PersistentIdService.TryGetNewestPeerIndex(peerCount, out var index), Is.EqualTo(expected));
    Assert.That(index, Is.EqualTo(expectedIndex));
  }

  [Test]
  public void TrySyncNewestPeer_HandlesEmptyAndFirstPeerLists()
  {
    var manager = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    var peersField = typeof(ZDOMan).GetField("m_peers", BindingFlags.Instance | BindingFlags.Public |
                                                        BindingFlags.NonPublic);
    var peers = (IList)Activator.CreateInstance(peersField!.FieldType)!;
    peersField.SetValue(manager, peers);
    var syncNewest = typeof(ZDOMan_Patch).GetMethod("TrySyncNewestPeer",
      BindingFlags.Static | BindingFlags.NonPublic);

    var previous = ZdoWatchController.Instance;
    ZdoWatchController.Instance = null!;
    try
    {
      Assert.That(syncNewest!.Invoke(null, new object[] { manager }), Is.False);
      peers.Add(null);
      Assert.That(syncNewest.Invoke(null, new object[] { manager }), Is.True);
      Assert.DoesNotThrow(() =>
        typeof(ZDOMan_Patch).GetMethod("OnAddPeer", BindingFlags.Static | BindingFlags.NonPublic)!
          .Invoke(null, new object[] { manager }));
    }
    finally
    {
      ZdoWatchController.Instance = previous;
    }
  }

  [Test]
  public void RegisterFromZdo_ZeroAndNoneRejected_ValidRegistered()
  {
    Assert.That(_service.RegisterFromZdo(0, Id(1, 1)), Is.False);
    Assert.That(_service.RegisterFromZdo(5, ZDOID.None), Is.False);
    Assert.That(_service.RegisterFromZdo(5, Id(1, 1)), Is.True);
    Assert.That(_registry.Contains(5), Is.True);
  }

  [Test]
  public void DeregisterFromZdo_OnlyRemovesMatchingOwner()
  {
    _registry.Register(5, Id(1, 1));
    Assert.That(_service.DeregisterFromZdo(0, Id(1, 1)), Is.False);
    Assert.That(_service.DeregisterFromZdo(5, Id(1, 2)), Is.False);
    Assert.That(_service.DeregisterFromZdo(5, Id(1, 1)), Is.True);
    Assert.That(_registry.Contains(5), Is.False);
  }

  [Test]
  public void ShouldHandleReset_SkipsSaveClones()
  {
    Assert.That(PersistentIdService.ShouldHandleReset(true), Is.False);
    Assert.That(PersistentIdService.ShouldHandleReset(false), Is.True);
  }

  [Test]
  public void DecideServerRequest_CoversAllBranches()
  {
    Assert.That(_service.DecideServerRequest(true, true, true, true), Is.EqualTo(ServerRequestDecision.DedicatedServer));
    Assert.That(_service.DecideServerRequest(true, false, true, true), Is.EqualTo(ServerRequestDecision.AlreadyLocal));
    Assert.That(_service.DecideServerRequest(false, false, false, true), Is.EqualTo(ServerRequestDecision.AlreadyPending));
    Assert.That(_service.DecideServerRequest(false, false, false, false), Is.EqualTo(ServerRequestDecision.Request));
  }

  [Test]
  public void WaitStep_AllResults()
  {
    var zdoId = Id(1, 1);
    Assert.That(_service.WaitStep(9, 0), Is.EqualTo(WaitStepResult.Waiting));
    Assert.That(_service.WaitStep(9, 2000), Is.EqualTo(WaitStepResult.TimedOut));
    Assert.That(_service.WaitStep(9, 5, 10), Is.EqualTo(WaitStepResult.Waiting));

    _registry.Register(9, zdoId);
    _store.IsLive(zdoId).Returns(true);
    Assert.That(_service.WaitStep(9, 0), Is.EqualTo(WaitStepResult.Found));
    _store.IsLive(zdoId).Returns(false);
    Assert.That(_service.WaitStep(9, 0), Is.EqualTo(WaitStepResult.FoundInvalid));
    Assert.That(_service.WaitStep(9, 10, 10), Is.EqualTo(WaitStepResult.TimedOut));
  }

  [TestCase(0, 2000, false, false)]
  [TestCase(999, 2000, false, false)]
  [TestCase(1000, 2000, false, true)]
  [TestCase(1500, 2000, true, false)]
  [TestCase(500, 0, false, false)]
  [TestCase(500, -100, false, false)]
  public void ShouldRetryRequest_RetriesOnceAtHalfTimeout(long elapsedMs, int timeoutMs, bool hasRetried, bool expected)
  {
    Assert.That(PersistentIdService.ShouldRetryRequest(elapsedMs, timeoutMs, hasRetried), Is.EqualTo(expected));
  }

  [TestCase(0, 100, true)]
  [TestCase(-5, 100, true)]
  [TestCase(100, 100, true)]
  [TestCase(99, 100, true)]
  [TestCase(200, 100, false)]
  public void IsPendingQueryExpired_ChecksExpiryTimestamp(long expiresAtTicks, long nowTicks, bool expected)
  {
    Assert.That(PersistentIdService.IsPendingQueryExpired(expiresAtTicks, nowTicks), Is.EqualTo(expected));
  }
}
