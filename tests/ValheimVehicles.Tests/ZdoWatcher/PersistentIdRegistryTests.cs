using NUnit.Framework;
using ZdoWatcher.ZdoWatcher.Services;
using ZdoWatcher.ZdoWatcher.Utils;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class PersistentIdRegistryTests
{
  private PersistentIdRegistry _registry = null!;

  [SetUp]
  public void SetUp()
  {
    _registry = new PersistentIdRegistry();
  }

  [Test]
  public void Allocate_UsesZdoIdToIdAndRegisters()
  {
    var zdoId = new ZDOID(100L, 42u);
    var id = _registry.Allocate(zdoId);

    Assert.That(id, Is.EqualTo(ZdoUtils.ZdoIdToId(zdoId)));
    Assert.That(_registry.TryGet(id, out var found), Is.True);
    Assert.That(found, Is.EqualTo(zdoId));
    Assert.That(_registry.Contains(id), Is.True);
    Assert.That(_registry.Count, Is.EqualTo(1));
  }

  [Test]
  public void Allocate_IncrementsOnCollision()
  {
    // 100 + 42 == 90 + 52, so both hash to 142.
    var a = new ZDOID(100L, 42u);
    var b = new ZDOID(90L, 52u);
    var c = new ZDOID(80L, 62u);

    var idA = _registry.Allocate(a);
    var idB = _registry.Allocate(b);
    var idC = _registry.Allocate(c);

    Assert.That(idA, Is.EqualTo(142));
    Assert.That(idB, Is.EqualTo(143));
    Assert.That(idC, Is.EqualTo(144));
    Assert.That(_registry.Count, Is.EqualTo(3));
  }

  [Test]
  public void Register_RejectsNoneZdoId()
  {
    Assert.That(_registry.Register(5, ZDOID.None), Is.False);
    Assert.That(_registry.Contains(5), Is.False);
  }

  [Test]
  public void Register_OverwritesExistingId()
  {
    var a = new ZDOID(1L, 1u);
    var b = new ZDOID(2L, 2u);
    Assert.That(_registry.Register(7, a), Is.True);
    Assert.That(_registry.Register(7, b), Is.True);

    _registry.TryGet(7, out var found);
    Assert.That(found, Is.EqualTo(b));
    Assert.That(_registry.Count, Is.EqualTo(1));
  }

  [Test]
  public void TryGet_ReturnsFalseForUnknownId()
  {
    Assert.That(_registry.TryGet(999, out _), Is.False);
  }

  [Test]
  public void Deregister_RemovesOnlyWhenMappingMatches()
  {
    var a = new ZDOID(1L, 1u);
    var b = new ZDOID(2L, 2u);
    _registry.Register(7, a);

    Assert.That(_registry.Deregister(7, b), Is.False, "a different zdo must not remove the mapping");
    Assert.That(_registry.Contains(7), Is.True);
    Assert.That(_registry.Deregister(7, a), Is.True);
    Assert.That(_registry.Contains(7), Is.False);
  }

  [Test]
  public void Deregister_UnknownIdReturnsFalse()
  {
    Assert.That(_registry.Deregister(1, new ZDOID(1L, 1u)), Is.False);
  }

  [Test]
  public void Clear_RemovesEverything()
  {
    _registry.Register(1, new ZDOID(1L, 1u));
    _registry.Register(2, new ZDOID(2L, 2u));
    _registry.Clear();

    Assert.That(_registry.Count, Is.EqualTo(0));
    Assert.That(_registry.Values, Is.Empty);
  }

  [Test]
  public void Snapshot_IsACopy()
  {
    var a = new ZDOID(1L, 1u);
    _registry.Register(1, a);
    var snapshot = _registry.Snapshot();
    snapshot.Clear();
    _registry.Register(2, new ZDOID(2L, 2u));

    Assert.That(_registry.Count, Is.EqualTo(2));
    Assert.That(_registry.Snapshot(), Has.Count.EqualTo(2));
    Assert.That(_registry.Values, Does.Contain(a));
  }
}

[TestFixture]
public class ZdoCallbackInvokerTests
{
  [Test]
  public void TryInvoke_NullCallback_ReturnsTrue()
  {
    var errors = 0;
    Assert.That(ZdoCallbackInvoker.TryInvoke<int>(null, 1, _ => errors++), Is.True);
    Assert.That(errors, Is.EqualTo(0));
  }

  [Test]
  public void TryInvoke_InvokesCallbackWithArgument()
  {
    var received = 0;
    Assert.That(ZdoCallbackInvoker.TryInvoke<int>(v => received = v, 7, _ => { }), Is.True);
    Assert.That(received, Is.EqualTo(7));
  }

  [Test]
  public void TryInvoke_SwallowsExceptionAndReportsIt()
  {
    Exception? reported = null;
    var ok = ZdoCallbackInvoker.TryInvoke<int>(
      _ => throw new InvalidOperationException("boom"), 1, e => reported = e);

    Assert.That(ok, Is.False);
    Assert.That(reported, Is.TypeOf<InvalidOperationException>());
  }
}
