using System.Collections.Generic;
using System;
using NUnit.Framework;
using global::ZdoWatcher;

namespace ValheimVehicles.Tests.ZdoWatcher;

[TestFixture]
public class ZdoVarControllerTests
{
  [Test]
  public void NameToVar_FormatsName()
  {
    Assert.That(ZdoVarController.NameToVar("plug", "k"), Is.EqualTo("plug_k"));
  }

  [Test]
  public void Register_StringAndInt_ThenListDoesNotThrow()
  {
    var id = Guid.NewGuid().ToString("N");
    ZdoVarController.RegisterPublicVar(id, "a", "v");
    ZdoVarController.RegisterPublicVar(id, "b", 5);
    Assert.DoesNotThrow(() => ZdoVarController.ListPublicVar(false));
  }

  [Test]
  public void Register_DuplicateKey_Throws()
  {
    var id = Guid.NewGuid().ToString("N");
    ZdoVarController.RegisterPublicVar(id, "a", "v");
    Assert.Throws<ArgumentException>(() => ZdoVarController.RegisterPublicVar(id, "a", "w"));
    Assert.Throws<ArgumentException>(() => ZdoVarController.RegisterPublicVar(id, "a", 1));
  }

  [Test]
  public void PersistentUidHash_IsStable()
  {
    Assert.That(ZdoVarController.PersistentUidHash, Is.EqualTo(ZdoVarController.PersistentUidHash));
    Assert.That(ZdoVarController.PersistentUidHash, Is.Not.EqualTo(0));
  }

  [Test]
  public void ListPublicVar_LogsEntries()
  {
    var id = Guid.NewGuid().ToString("N");
    var logs = new List<string>();
    ZdoVarController.RegisterPublicVar(id, "key1", "value1");
    ZdoVarController.RegisterPublicVar(id, "key2", "value2");
    ZdoVarController.ListPublicVar(true, logs.Add);
    Assert.That(logs, Does.Contain($"Key: {id}_key1, Value: value1"));
    Assert.That(logs, Does.Contain($"Key: {id}_key2, Value: value2"));
  }
}
