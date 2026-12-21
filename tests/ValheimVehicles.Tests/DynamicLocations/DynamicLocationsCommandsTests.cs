using System.Collections.Generic;
using DynamicLocations.API;
using DynamicLocations.Commands;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using DynamicLocations.Structs;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;

namespace ValheimVehicles.Tests.DynamicLocations;

[TestFixture]
public class DynamicLocationsCommandsTests
{
  private IDynamicLocationsCommandHost _mockHost = null!;
  private List<string> _logs = null!;
  private List<DynamicLoginIntegration> _originalIntegrations = null!;

  private sealed class TestLoginIntegration : DynamicLoginIntegration
  {
    private readonly ZDO? _logoutTargetZdo;

    public TestLoginIntegration(string name, string guid, string version, int priority, ZDO? logoutTargetZdo = null)
      : base(new IntegrationConfig(guid, name, version, "TestPrefab")
      {
        Priority = priority
      })
    {
      _logoutTargetZdo = logoutTargetZdo;
    }

    public override ZDO? GetCurrentLogoutTargetZdo() => _logoutTargetZdo;
  }

  private sealed class DefaultHookLoginIntegration : DynamicLoginIntegration
  {
    public DefaultHookLoginIntegration(string name, string guid, string version, int priority)
      : base(new IntegrationConfig(guid, name, version, "TestPrefab")
      {
        Priority = priority
      })
    {
    }
  }

  private sealed class NestedSample
  {
    public string? NullValue { get; set; }
    public string Name { get; set; } = "sample";
    public int Count => 2;
    public List<int> Items { get; set; } = [1, 2];
    public ChildSample Child { get; set; } = new();
  }

  private sealed class ChildSample
  {
    public bool Flag = true;
  }

  [SetUp]
  public void SetUp()
  {
    _mockHost = Substitute.For<IDynamicLocationsCommandHost>();
    _logs = [];
    _mockHost.When(h => h.LogMessage(Arg.Any<string>()))
      .Do(ci => _logs.Add(ci.Arg<string>()));

    _originalIntegrations = [.. LoginAPIController.loginIntegrationsByPriority];
    LoginAPIController.loginIntegrationsByPriority.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    LoginAPIController.loginIntegrationsByPriority.Clear();
    LoginAPIController.loginIntegrationsByPriority.AddRange(_originalIntegrations);
  }

  [Test]
  public void KeyValueSerializer_HandlesNullPrimitiveEnumerableAndNestedObjects()
  {
    Assert.That(KeyValueSerializer.Serialize(null!), Is.EqualTo(string.Empty));

    var output = KeyValueSerializer.Serialize(new NestedSample());
    Assert.That(output, Does.Contain("NullValue: null"));
    Assert.That(output, Does.Contain("Name: sample"));
    Assert.That(output, Does.Contain("Count: 2"));
    Assert.That(output, Does.Contain("Items:"));
    Assert.That(output, Does.Contain("- Item: 1"));
    Assert.That(output, Does.Contain("Child:"));
    Assert.That(output, Does.Contain("Flag: True"));
  }

  [Test]
  public void Metadata_IncludesAddAndMoveToLogoutPointCommands()
  {
    Assert.That(DynamicLocationsCommandsCore.RootCommandName, Is.EqualTo("dynamic-locations"));
    Assert.That(DynamicLocationsCommandsCore.GetHelpText(), Does.Contain("add-logout-point"));
    Assert.That(DynamicLocationsCommandsCore.GetHelpText(), Does.Contain("move-to-logout-point"));
    Assert.That(DynamicLocationsCommandsCore.RootCommandOptions, Does.Contain("add-logout-point"));
    Assert.That(DynamicLocationsCommandsCore.RootCommandOptions, Does.Contain("move-to-logout-point"));
  }

  [Test]
  public void Run_HandlesEmptyNullAndUnknownCommands()
  {
    DynamicLocationsCommandsCore.Run([], _mockHost);
    _mockHost.DidNotReceive().LogMessage(Arg.Any<string>());

    DynamicLocationsCommandsCore.Run([""], _mockHost);
    Assert.That(_logs, Has.Some.Contains("Must provide a argument"));

    DynamicLocationsCommandsCore.Run(["does-not-exist"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("not recognized"));
  }

  [Test]
  public void Run_Help_LogsHelpText()
  {
    DynamicLocationsCommandsCore.Run(["help"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("DynamicLocationsCLI Mod CLI"));
    Assert.That(_logs, Has.Some.Contains("add-logout-point"));
    Assert.That(_logs, Has.Some.Contains("move-to-logout-point"));
  }

  [Test]
  public void Run_ListAllKeys_WorksWithoutExtraArgs()
  {
    DynamicLocationsCommandsCore.Run(["list-all-keys"], _mockHost);
    _mockHost.Received(1).ListAllKeys();
  }

  [Test]
  public void Run_PlayerClearLogout_CallsRemoveLogoutInsteadOfListAllKeys()
  {
    DynamicLocationsCommandsCore.Run(["playerClearLogout"], _mockHost);
    _mockHost.Received(1).RemoveLogout();
    _mockHost.DidNotReceive().ListAllKeys();
  }

  [Test]
  public void Run_PlayerClearAll_OnlyRunsWithNoExtraArgs()
  {
    DynamicLocationsCommandsCore.Run(["playerClearAll", "extra"], _mockHost);
    _mockHost.DidNotReceive().RemoveAllDynamicLocationKeys();

    DynamicLocationsCommandsCore.Run(["playerClearAll"], _mockHost);
    _mockHost.Received(1).RemoveAllDynamicLocationKeys();
  }

  [Test]
  public void Run_ModIntegrations_ListsCompactAndVerbose()
  {
    LoginAPIController.loginIntegrationsByPriority.Add(
      new TestLoginIntegration("TestMod", "com.test.mod", "1.0.0", 5));

    DynamicLocationsCommandsCore.Run(["mod-integrations"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("Listing all integrations by order"));
    Assert.That(_logs, Has.Some.Contains("ModName: TestMod"));

    _logs.Clear();
    DynamicLocationsCommandsCore.Run(["mod-integrations", "-v"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("LoginPrefabHashCode:"));

    _logs.Clear();
    DynamicLocationsCommandsCore.Run(["mod-integrations", "--verbose"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("LoginPrefabHashCode:"));

    _logs.Clear();
    DynamicLocationsCommandsCore.Run(["mod-integrations", "-verbose"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("LoginPrefabHashCode:"));
  }

  [Test]
  public void Run_MoveTo_ValidatesArgumentsAndDispatches()
  {
    DynamicLocationsCommandsCore.Run(["move-to"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("Requires an argument"));

    DynamicLocationsCommandsCore.Run(["move-to", "invalid"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("Invalid input invalid"));

    DynamicLocationsCommandsCore.Run(["move-to", "logout"], _mockHost);
    _mockHost.Received(1).MoveTo(LocationVariation.Logout);

    DynamicLocationsCommandsCore.Run(["move-to", "spawn"], _mockHost);
    _mockHost.Received(1).MoveTo(LocationVariation.Spawn);
  }

  [Test]
  public void AddLogoutPoint_GuardsMissingPlayerAndSpawnController()
  {
    _mockHost.HasPlayer.Returns(false);
    DynamicLocationsCommandsCore.Run(["add-logout-point"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("No local player found"));

    _logs.Clear();
    _mockHost.HasPlayer.Returns(true);
    _mockHost.HasSpawnController.Returns(false);
    DynamicLocationsCommandsCore.Run(["add-logout-point"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("PlayerSpawnController.Instance is null"));
  }

  [Test]
  public void AddLogoutPoint_WithParentZdo_SyncsAndLogsDiagnostics()
  {
    var zdo = new ZDO();

    _mockHost.HasPlayer.Returns(true);
    _mockHost.HasSpawnController.Returns(true);
    _mockHost.PlayerPosition.Returns(new Vector3(11f, 21f, 31f));
    _mockHost.GetParentTargetZdo().Returns(zdo);
    _mockHost.SyncLogoutPoint(zdo).Returns(true);
    _mockHost.GetStoredLogoutPersistentId().Returns(42);
    _mockHost.GetStoredLogoutOffset().Returns(new Vector3(1f, 2f, 3f));

    DynamicLocationsCommandsCore.Run(["add-logout-point"], _mockHost);

    _mockHost.Received(1).SyncLogoutPoint(zdo);
    Assert.That(_logs, Has.Some.Contains("add-logout-point synced=True"));
    Assert.That(_logs, Has.Some.Contains("storedId=42"));
  }

  [Test]
  public void AddLogoutPoint_WithoutParentZdo_LogsGuidance()
  {
    _mockHost.HasPlayer.Returns(true);
    _mockHost.HasSpawnController.Returns(true);
    _mockHost.GetParentTargetZdo().Returns((ZDO?)null);

    LoginAPIController.loginIntegrationsByPriority.Add(null!);
    LoginAPIController.loginIntegrationsByPriority.Add(
      new DefaultHookLoginIntegration("DefaultMod", "com.test.default", "1.0.0", 1));

    DynamicLocationsCommandsCore.Run(["add-logout-point"], _mockHost);

    _mockHost.DidNotReceive().SyncLogoutPoint(Arg.Any<ZDO>());
    Assert.That(_logs, Has.Some.Contains("not parented to a valid ZNetView"));
  }

  [Test]
  public void AddLogoutPoint_FallsBackToIntegrationTargetZdo_WhenNotParented()
  {
    var integrationZdo = new ZDO();

    _mockHost.HasPlayer.Returns(true);
    _mockHost.HasSpawnController.Returns(true);
    _mockHost.PlayerPosition.Returns(new Vector3(3f, 4f, 5f));
    _mockHost.GetParentTargetZdo().Returns((ZDO?)null);
    _mockHost.SyncLogoutPoint(integrationZdo).Returns(true);
    _mockHost.GetStoredLogoutPersistentId().Returns(88);
    _mockHost.GetStoredLogoutOffset().Returns(new Vector3(0.5f, 1f, 0.5f));

    LoginAPIController.loginIntegrationsByPriority.Add(null!);
    LoginAPIController.loginIntegrationsByPriority.Add(
      new DefaultHookLoginIntegration("DefaultMod", "com.test.default", "1.0.0", 1));
    LoginAPIController.loginIntegrationsByPriority.Add(
      new TestLoginIntegration("VehicleMod", "com.test.vehicle", "1.0.0", 2, integrationZdo));

    DynamicLocationsCommandsCore.Run(["add-logout-point"], _mockHost);

    _mockHost.Received(1).SyncLogoutPoint(integrationZdo);
    Assert.That(_logs, Has.Some.Contains("add-logout-point synced=True"));
    Assert.That(_logs, Has.Some.Contains("storedId=88"));
  }

  [Test]
  public void AddLogoutPoint_WithPersistentIdArg_HandlesInvalidMissingAndValid()
  {
    _mockHost.HasPlayer.Returns(true);
    _mockHost.HasSpawnController.Returns(true);

    DynamicLocationsCommandsCore.Run(["add-logout-point", "abc"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("Invalid persistent ID 'abc'"));

    _logs.Clear();
    _mockHost.GetZdoByPersistentId(99).Returns((ZDO?)null);
    DynamicLocationsCommandsCore.Run(["add-logout-point", "99"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("No ZDO found for persistent ID 99"));

    _logs.Clear();
    var zdo = new ZDO();
    _mockHost.GetZdoByPersistentId(77).Returns(zdo);
    _mockHost.SyncLogoutPoint(zdo).Returns(true);
    _mockHost.GetStoredLogoutPersistentId().Returns((int?)null);
    DynamicLocationsCommandsCore.Run(["add-logout-point", "77"], _mockHost);
    _mockHost.Received(1).SyncLogoutPoint(zdo);
    Assert.That(_logs, Has.Some.Contains("add-logout-point synced=True"));
    Assert.That(_logs, Has.Some.Contains("storedId=null"));
  }

  [Test]
  public void MoveToLogoutPoint_GuardsMissingControllerAndDispatchesWithDiagnostics()
  {
    _mockHost.HasSpawnController.Returns(false);
    DynamicLocationsCommandsCore.Run(["move-to-logout-point"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("PlayerSpawnController.Instance is null"));
    _mockHost.DidNotReceive().MoveTo(Arg.Any<LocationVariation>());

    _logs.Clear();
    _mockHost.HasSpawnController.Returns(true);
    _mockHost.GetStoredLogoutPersistentId().Returns(42);
    _mockHost.GetStoredLogoutOffset().Returns(new Vector3(0f, 1f, 0f));
    _mockHost.PlayerPosition.Returns(new Vector3(5f, 6f, 7f));

    DynamicLocationsCommandsCore.Run(["move-to-logout-point"], _mockHost);

    Assert.That(_logs, Has.Some.Contains("move-to-logout-point storedId=42"));
    _mockHost.Received(1).MoveTo(LocationVariation.Logout);

    _logs.Clear();
    _mockHost.GetStoredLogoutPersistentId().Returns((int?)null);
    DynamicLocationsCommandsCore.Run(["move-to-logout-point"], _mockHost);
    Assert.That(_logs, Has.Some.Contains("move-to-logout-point storedId=null"));
  }
}
