using System;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleConfigSyncCoreTests
{
  private IVehicleConfigSyncHost _host = null!;
  private VehicleConfigSyncCore _core = null!;

  [SetUp]
  public void SetUp()
  {
    _host = Substitute.For<IVehicleConfigSyncHost>();
    _host.IsNetViewValid.Returns(true);
    _core = new VehicleConfigSyncCore(_host);
  }

  [Test]
  public void Constructor_NullHost_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => _ = new VehicleConfigSyncCore(null!));
  }

  [Test]
  public void RequestSyncBuildMode_InvalidNetView_DoesNothing()
  {
    _host.IsNetViewValid.Returns(false);

    _core.RequestSyncBuildMode(VehicleBuildMode.Fixed);

    _host.DidNotReceiveWithAnyArgs().CommitBuildModeChange(default);
    _host.DidNotReceiveWithAnyArgs().SetLocalBuildMode(default);
    _host.DidNotReceiveWithAnyArgs().SendSyncBuildModeRpc(default, default);
  }

  [Test]
  public void RequestSyncBuildMode_WhenOwner_CommitsDirectlyWithoutRpc()
  {
    _host.IsOwner.Returns(true);
    _host.HasOwner.Returns(true);
    _host.OwnerPeerId.Returns(12345L);

    _core.RequestSyncBuildMode(VehicleBuildMode.Fixed);

    _host.Received(1).CommitBuildModeChange(VehicleBuildMode.Fixed);
    _host.DidNotReceiveWithAnyArgs().SetLocalBuildMode(default);
    _host.DidNotReceiveWithAnyArgs().SendSyncBuildModeRpc(default, default);
  }

  [Test]
  public void RequestSyncBuildMode_WhenUnownedOnDedicatedServer_CommitsDirectlyWithoutRpc()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(false);
    _host.OwnerPeerId.Returns(0L);

    _core.RequestSyncBuildMode(VehicleBuildMode.Disabled);

    _host.Received(1).CommitBuildModeChange(VehicleBuildMode.Disabled);
    _host.DidNotReceiveWithAnyArgs().SetLocalBuildMode(default);
    _host.DidNotReceiveWithAnyArgs().SendSyncBuildModeRpc(default, default);
  }

  [Test]
  public void RequestSyncBuildMode_WhenNonOwnerWithRemoteOwner_UpdatesLocalAndSendsRpcToOwner()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(true);
    _host.OwnerPeerId.Returns(98765L);

    _core.RequestSyncBuildMode(VehicleBuildMode.Fixed);

    Received.InOrder(() =>
    {
      _host.SetLocalBuildMode(VehicleBuildMode.Fixed);
      _host.SendSyncBuildModeRpc(98765L, VehicleBuildMode.Fixed);
    });
    _host.DidNotReceiveWithAnyArgs().CommitBuildModeChange(default);
  }

  [Test]
  public void RequestSyncBuildMode_RapidConsecutiveTogglesOnNonOwner_AdvancesThroughAllModes()
  {
    var localMode = VehicleBuildMode.Expandable;
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(true);
    _host.OwnerPeerId.Returns(4242L);
    _host.When(h => h.SetLocalBuildMode(Arg.Any<VehicleBuildMode>()))
      .Do(ci => localMode = ci.Arg<VehicleBuildMode>());

    var firstNext = localMode.GetNextMode();
    _core.RequestSyncBuildMode(firstNext);
    Assert.That(localMode, Is.EqualTo(VehicleBuildMode.Fixed));

    var secondNext = localMode.GetNextMode();
    _core.RequestSyncBuildMode(secondNext);
    Assert.That(localMode, Is.EqualTo(VehicleBuildMode.Disabled));

    var thirdNext = localMode.GetNextMode();
    _core.RequestSyncBuildMode(thirdNext);
    Assert.That(localMode, Is.EqualTo(VehicleBuildMode.Expandable));

    Received.InOrder(() =>
    {
      _host.SendSyncBuildModeRpc(4242L, VehicleBuildMode.Fixed);
      _host.SendSyncBuildModeRpc(4242L, VehicleBuildMode.Disabled);
      _host.SendSyncBuildModeRpc(4242L, VehicleBuildMode.Expandable);
    });
  }

  [Test]
  public void HandleSyncBuildModeRpc_InvalidNetView_DoesNothing()
  {
    _host.IsNetViewValid.Returns(false);

    _core.HandleSyncBuildModeRpc(VehicleBuildMode.Fixed);

    _host.DidNotReceiveWithAnyArgs().CommitBuildModeChange(default);
  }

  [Test]
  public void HandleSyncBuildModeRpc_WhenOwner_CommitsBuildMode()
  {
    _host.IsOwner.Returns(true);
    _host.HasOwner.Returns(true);

    _core.HandleSyncBuildModeRpc(VehicleBuildMode.Disabled);

    _host.Received(1).CommitBuildModeChange(VehicleBuildMode.Disabled);
  }

  [Test]
  public void HandleSyncBuildModeRpc_WhenUnowned_ClaimsAndCommitsBuildMode()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(false);

    _core.HandleSyncBuildModeRpc(VehicleBuildMode.Fixed);

    _host.Received(1).CommitBuildModeChange(VehicleBuildMode.Fixed);
  }

  [Test]
  public void HandleSyncBuildModeRpc_WhenOwnedByAnotherPeer_Ignores()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(true);

    _core.HandleSyncBuildModeRpc(VehicleBuildMode.Fixed);

    _host.DidNotReceiveWithAnyArgs().CommitBuildModeChange(default);
  }

  [Test]
  public void RequestSyncFloatationMode_InvalidNetView_DoesNothing()
  {
    _host.IsNetViewValid.Returns(false);

    _core.RequestSyncFloatationMode(true, 1.5f);

    _host.DidNotReceiveWithAnyArgs().CommitFloatationModeChange(default, default);
    _host.DidNotReceiveWithAnyArgs().SendSyncFloatationModeRpc(default, default, default);
  }

  [Test]
  public void RequestSyncFloatationMode_WhenOwner_CommitsDirectly()
  {
    _host.IsOwner.Returns(true);
    _host.HasOwner.Returns(true);

    _core.RequestSyncFloatationMode(true, -2.5f);

    _host.Received(1).CommitFloatationModeChange(true, -2.5f);
    _host.DidNotReceiveWithAnyArgs().SendSyncFloatationModeRpc(default, default, default);
  }

  [Test]
  public void RequestSyncFloatationMode_WhenUnowned_CommitsDirectly()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(false);

    _core.RequestSyncFloatationMode(false, 0f);

    _host.Received(1).CommitFloatationModeChange(false, 0f);
    _host.DidNotReceiveWithAnyArgs().SendSyncFloatationModeRpc(default, default, default);
  }

  [Test]
  public void RequestSyncFloatationMode_WhenNonOwnerWithRemoteOwner_SendsRpcToOwner()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(true);
    _host.OwnerPeerId.Returns(555L);

    _core.RequestSyncFloatationMode(true, 3.25f);

    _host.Received(1).SendSyncFloatationModeRpc(555L, true, 3.25f);
    _host.DidNotReceiveWithAnyArgs().CommitFloatationModeChange(default, default);
  }

  [Test]
  public void HandleSyncFloatationModeRpc_InvalidNetView_DoesNothing()
  {
    _host.IsNetViewValid.Returns(false);

    _core.HandleSyncFloatationModeRpc(true, 1f);

    _host.DidNotReceiveWithAnyArgs().CommitFloatationModeChange(default, default);
  }

  [Test]
  public void HandleSyncFloatationModeRpc_WhenOwner_Commits()
  {
    _host.IsOwner.Returns(true);
    _host.HasOwner.Returns(true);

    _core.HandleSyncFloatationModeRpc(true, 4.5f);

    _host.Received(1).CommitFloatationModeChange(true, 4.5f);
  }

  [Test]
  public void HandleSyncFloatationModeRpc_WhenUnowned_Commits()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(false);

    _core.HandleSyncFloatationModeRpc(false, 0f);

    _host.Received(1).CommitFloatationModeChange(false, 0f);
  }

  [Test]
  public void HandleSyncFloatationModeRpc_WhenOwnedByAnotherPeer_Ignores()
  {
    _host.IsOwner.Returns(false);
    _host.HasOwner.Returns(true);

    _core.HandleSyncFloatationModeRpc(true, 2f);

    _host.DidNotReceiveWithAnyArgs().CommitFloatationModeChange(default, default);
  }

  [Test]
  public void VehicleConfigSyncComponent_HostAdapterDefaults_AreSafeWithoutUnityRuntime()
  {
    var component = new VehicleConfigSyncComponent();
    var host = (IVehicleConfigSyncHost)component;

    Assert.That(component.IsBroadcastSuppressed, Is.False);
    Assert.That(component.Config, Is.Not.Null);
    Assert.That(host.IsNetViewValid, Is.False);
    Assert.That(host.IsOwner, Is.False);
    Assert.That(host.HasOwner, Is.False);
    Assert.That(host.OwnerPeerId, Is.EqualTo(0L));

    component.OnLoad();

    Assert.That(component.PiecesController, Is.Null);
    Assert.That(component.MovementController, Is.Null);
    Assert.That(component.VehicleConfigSync, Is.Null);
    Assert.That(component.OnboardController, Is.Null);
    Assert.That(component.LandMovementController, Is.Null);
    Assert.That(component.Manager, Is.Null);
  }
}
