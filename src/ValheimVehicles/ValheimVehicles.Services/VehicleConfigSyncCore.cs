using System;
using ValheimVehicles.Enums;

namespace ValheimVehicles.Services;

/// <summary>
/// Host seam for <see cref="VehicleConfigSyncCore"/> decoupling ZNetView/ZDO
/// ownership checks and RPC dispatch from pure synchronization rules.
/// </summary>
public interface IVehicleConfigSyncHost
{
  bool IsNetViewValid { get; }
  bool IsOwner { get; }
  bool HasOwner { get; }
  long OwnerPeerId { get; }
  void SetLocalBuildMode(VehicleBuildMode mode);
  void CommitBuildModeChange(VehicleBuildMode mode);
  void CommitFloatationModeChange(bool isCustom, float relativeHeight);
  void SendSyncBuildModeRpc(long targetPeerId, VehicleBuildMode mode);
  void SendSyncFloatationModeRpc(long targetPeerId, bool isCustom, float relativeHeight);
}

/// <summary>
/// Pure C# synchronization logic for per-vehicle config RPCs (build mode and
/// custom floatation height) across singleplayer, LAN host, and dedicated servers.
/// </summary>
public sealed class VehicleConfigSyncCore
{
  private readonly IVehicleConfigSyncHost _host;

  public VehicleConfigSyncCore(IVehicleConfigSyncHost host)
  {
    _host = host ?? throw new ArgumentNullException(nameof(host));
  }

  /// <summary>
  /// Requests a build mode change. Owners and unowned ZDOs commit immediately;
  /// non-owners update local state optimistically and forward to the ZDO owner.
  /// </summary>
  public void RequestSyncBuildMode(VehicleBuildMode mode)
  {
    if (!_host.IsNetViewValid) return;

    if (_host.IsOwner || !_host.HasOwner)
    {
      _host.CommitBuildModeChange(mode);
      return;
    }

    _host.SetLocalBuildMode(mode);
    _host.SendSyncBuildModeRpc(_host.OwnerPeerId, mode);
  }

  /// <summary>
  /// Handles an incoming build mode RPC on the authoritative owner (or claims
  /// ownership if the ZDO currently has no owner).
  /// </summary>
  public void HandleSyncBuildModeRpc(VehicleBuildMode mode)
  {
    if (!CanCommitOnThisPeer()) return;
    _host.CommitBuildModeChange(mode);
  }

  /// <summary>
  /// Requests a custom floatation mode change. Owners and unowned ZDOs commit
  /// immediately; non-owners forward to the ZDO owner.
  /// </summary>
  public void RequestSyncFloatationMode(bool isCustom, float relativeHeight)
  {
    if (!_host.IsNetViewValid) return;

    if (_host.IsOwner || !_host.HasOwner)
    {
      _host.CommitFloatationModeChange(isCustom, relativeHeight);
      return;
    }

    _host.SendSyncFloatationModeRpc(_host.OwnerPeerId, isCustom, relativeHeight);
  }

  /// <summary>
  /// Handles an incoming floatation mode RPC on the authoritative owner (or
  /// claims ownership if the ZDO currently has no owner).
  /// </summary>
  public void HandleSyncFloatationModeRpc(bool isCustom, float relativeHeight)
  {
    if (!CanCommitOnThisPeer()) return;
    _host.CommitFloatationModeChange(isCustom, relativeHeight);
  }

  private bool CanCommitOnThisPeer()
  {
    if (!_host.IsNetViewValid) return false;
    return _host.IsOwner || !_host.HasOwner;
  }
}
