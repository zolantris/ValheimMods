using System.Collections.Generic;
using NUnit.Framework;
using ZdoWatcher.ZdoWatcher.Services;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class DestroyedInstancePurgerTests
{
  private class FakeZdo
  {
    public bool Created = true;
    public byte Earmark;
    public bool Persistent;
    public bool Owner;
    public bool Destroyed;
  }

  private class Ops : IPurgeZdoOps<FakeZdo>
  {
    public void SetCreated(FakeZdo zdo, bool created) => zdo.Created = created;
    public byte GetTempRemoveEarmark(FakeZdo zdo) => zdo.Earmark;
    public bool IsPersistent(FakeZdo zdo) => zdo.Persistent;
    public bool IsOwner(FakeZdo zdo) => zdo.Owner;
    public void DestroyZdo(FakeZdo zdo) => zdo.Destroyed = true;
  }

  private static int Run(Dictionary<FakeZdo, bool> scene, byte earmark)
  {
    var entries = new List<KeyValuePair<FakeZdo, bool>>(scene);
    return new DestroyedInstancePurger<FakeZdo>().Purge(entries, z => scene.Remove(z), new Ops(), earmark);
  }

  [Test]
  public void NoDestroyedInstances_ReturnsZeroAndChangesNothing()
  {
    var z = new FakeZdo();
    var scene = new Dictionary<FakeZdo, bool> { [z] = true };
    Assert.That(Run(scene, 1), Is.EqualTo(0));
    Assert.That(scene.ContainsKey(z));
    Assert.That(z.Created);
  }

  // regression: destroyed ZNetView left in m_instances kept Created=true and hung area loading.
  [Test]
  public void DestroyedView_IsRemovedAndCreatedReset()
  {
    var z = new FakeZdo { Earmark = 5 };
    var alive = new FakeZdo();
    var scene = new Dictionary<FakeZdo, bool> { [z] = false, [alive] = true };
    Assert.That(Run(scene, 5), Is.EqualTo(1));
    Assert.That(scene.ContainsKey(z), Is.False);
    Assert.That(z.Created, Is.False);
    Assert.That(z.Destroyed, Is.False);
    Assert.That(scene.ContainsKey(alive));
    Assert.That(alive.Created);
  }

  [TestCase(1, false, true, true)]
  [TestCase(5, false, true, false)]
  [TestCase(1, true, true, false)]
  [TestCase(1, false, false, false)]
  public void DestroyCondition(byte earmark, bool persistent, bool owner, bool expectDestroyed)
  {
    var z = new FakeZdo { Earmark = earmark, Persistent = persistent, Owner = owner };
    var scene = new Dictionary<FakeZdo, bool> { [z] = false };
    Run(scene, 5);
    Assert.That(z.Destroyed, Is.EqualTo(expectDestroyed));
    Assert.That(z.Created, Is.False);
  }

  [Test]
  public void NullZdo_IsSkipped()
  {
    var entries = new List<KeyValuePair<FakeZdo, bool>> { new(null!, false) };
    var removed = 0;
    var count = new DestroyedInstancePurger<FakeZdo>().Purge(entries, _ => removed++, new Ops(), 1);
    Assert.That(count, Is.EqualTo(1));
    Assert.That(removed, Is.EqualTo(0));
  }
}
