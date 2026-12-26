#region

  using System;
  using System.Collections.Generic;
  using System.Diagnostics.CodeAnalysis;
  using System.IO;
  using System.Linq;
  using UnityEngine;
  using UnityEngine.Serialization;
  using ValheimVehicles.Components;
  using ValheimVehicles.BepInExConfig;
  using ValheimVehicles.Enums;
  using ValheimVehicles.Helpers;
  using ValheimVehicles.Interfaces;
  using ValheimVehicles.RPC;
  using ValheimVehicles.Serialization;
  using ValheimVehicles.Services;
  using ValheimVehicles.SharedScripts;
  using Zolantris.ModUtils;

#endregion

  namespace ValheimVehicles.Controllers;

  public class VehicleConfigSyncComponent : PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>, IVehicleSharedProperties, IVehicleConfigSyncHost
  {
    private VehicleManager? _vehicle;
    private VehicleConfigSyncCore? _syncCore;
    private VehicleConfigSyncCore SyncCore
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => _syncCore ??= new VehicleConfigSyncCore(this);
    }
    private BoxCollider? FloatCollider
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => _vehicle != null ? _vehicle.FloatCollider : null;
    }
    private VehicleFloatationMode _cachedFloatationMode;
    private float _cachedFloatationHeight;

    public Action? OnLoadSubscriptions;

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public override void Awake()
    {
      _vehicle = GetComponent<VehicleManager>();
      base.Awake();
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public override void OnLoad()
    {
      OnLoadSubscriptions?.Invoke();
    }

  #region IRPCSync

    /// <summary>
    /// This adds a retryGuard.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public override void RegisterRPCListeners()
    {
      if (retryGuard == null) return;
      if (hasRegisteredRPCListeners) return;
      if (!this.IsNetViewValid(out var netView))
      {
        retryGuard.Retry(RegisterRPCListeners, 1);
        return;
      }

      base.RegisterRPCListeners();

      rpcHandler?.Register<ZPackage>(nameof(RPC_SyncBounds), RPC_SyncBounds);
      rpcHandler?.Register<ZPackage>(nameof(RPC_SyncFloatationMode), RPC_SyncFloatationMode);
      rpcHandler?.Register<ZPackage>(nameof(RPC_SyncBuildMode), RPC_SyncBuildMode);

      hasRegisteredRPCListeners = true;
    }

  #endregion

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public VehicleFloatationMode GetWaterFloatationHeightMode()
    {
      if (Config.HasCustomFloatationHeight) return VehicleFloatationMode.Custom;
      return PhysicsConfig.HullFloatationColliderLocation.Value;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public void Request_SyncFloatationMode(bool isCustom, float relativeHeight)
    {
      SyncCore.RequestSyncFloatationMode(isCustom, relativeHeight);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    private void RPC_SyncFloatationMode(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var isCustom = pkg.ReadBool();
      var relativeHeight = pkg.ReadSingle();
      SyncCore.HandleSyncFloatationModeRpc(isCustom, relativeHeight);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public void Request_SyncBuildMode(VehicleBuildMode mode)
    {
      SyncCore.RequestSyncBuildMode(mode);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    private void RPC_SyncBuildMode(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var buildMode = (VehicleBuildMode)pkg.ReadInt();
      SyncCore.HandleSyncBuildModeRpc(buildMode);
    }

  #region IVehicleConfigSyncHost

    bool IVehicleConfigSyncHost.IsNetViewValid
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => this.IsNetViewValid(out _);
    }

    bool IVehicleConfigSyncHost.IsOwner
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => this.IsNetViewValid(out var netView) && netView.IsOwner();
    }

    bool IVehicleConfigSyncHost.HasOwner
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => this.IsNetViewValid(out var netView) && netView.HasOwner();
    }

    long IVehicleConfigSyncHost.OwnerPeerId
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => this.IsNetViewValid(out var netView) ? netView.GetZDO().GetOwner() : 0L;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    void IVehicleConfigSyncHost.SetLocalBuildMode(VehicleBuildMode mode)
    {
      Config.BuildMode = mode;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    void IVehicleConfigSyncHost.CommitBuildModeChange(VehicleBuildMode mode)
    {
      var updated = new VehicleCustomConfig();
      updated.ApplyFrom(Config);
      updated.BuildMode = mode;
      CommitConfigChange(updated);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    void IVehicleConfigSyncHost.CommitFloatationModeChange(bool isCustom, float relativeHeight)
    {
      var updated = new VehicleCustomConfig();
      updated.ApplyFrom(Config);
      updated.HasCustomFloatationHeight = isCustom;
      updated.CustomFloatationHeight = relativeHeight;
      CommitConfigChange(updated);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    void IVehicleConfigSyncHost.SendSyncBuildModeRpc(long targetPeerId, VehicleBuildMode mode)
    {
      if (!this.IsNetViewValid(out var netView)) return;
      var pkg = new ZPackage();
      pkg.Write((int)mode);
      netView.InvokeRPC(targetPeerId, nameof(RPC_SyncBuildMode), pkg);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    void IVehicleConfigSyncHost.SendSyncFloatationModeRpc(long targetPeerId, bool isCustom, float relativeHeight)
    {
      if (!this.IsNetViewValid(out var netView)) return;
      var pkg = new ZPackage();
      pkg.Write(isCustom);
      pkg.Write(relativeHeight);
      netView.InvokeRPC(targetPeerId, nameof(RPC_SyncFloatationMode), pkg);
    }

  #endregion

    /// <summary>
    /// bounds sync for all players on the boat.
    /// Todo integrate this and confirm it works. This will help avoid any one player from updating too quickly.
    ///
    /// Also should prevent desyncs if we can synchronize it.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public void SendSyncBounds(int hullRevision, byte[] payload)
    {
      if (!this.IsNetViewValid(out _)) return;
      if (!this || OnboardController == null) return;
      if (m_zdo == null || !m_zdo.IsValid()) return;

      var localPlayer = Player.m_localPlayer;
      if (localPlayer == null) return;


      // ensures that the latest data is sent to other clients.
      var package = new ZPackage();
      package.Write(hullRevision);
      package.Write(payload);

      // sends the update only to peers nearby on server, or broadcasts to zone peers via Everybody on clients.
      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        RPCUtils.RunIfNearby(m_zdo, 250f, (peerId) =>
        {
          rpcHandler?.InvokeRPC(peerId, nameof(RPC_SyncBounds), package);
        });
      }
      else
      {
        rpcHandler?.InvokeRPC(ZNetView.Everybody, nameof(RPC_SyncBounds), package);
      }

      // Recalculate once on this machine.
      SyncVehicleBounds();
    }

    /// <summary>
    ///   Forces a resync of bounds for all players on the ship, this may need to be
    ///   only from host but then would require syncing all collider data that updates
    ///   in the OnBoundsUpdate
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public void RPC_SyncBounds(long sender, ZPackage pkg)
    {
      if (!PiecesController) return;
      pkg.SetPos(0);

      var hashId = pkg.ReadInt();
      var binaryStream = pkg.ReadByteArray();

      try
      {
        var data = ConvexHullDataSerializer.Deserialize(binaryStream);
        if (data.Count == 0)
        {
          SyncVehicleBounds();
        }
        else
        {
          PiecesController.RebuildHullFromData(hashId, data);
        }
      }
      catch (InvalidDataException ex)
      {
        LoggerProvider.LogError(
          $"Failed to restore convex hull geometry: {ex.Message}");
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
    public void SyncVehicleBounds()
    {
      if (PiecesController == null) return;
      if (PiecesController.m_nview == null) return;

      // owner should not resync to avoid a loop
      if (PiecesController.m_nview.IsOwner()) return;

      // only update chunkbounds data. Rebuild will be requested after all updates are done.
      PiecesController.UpdateChunkBoundsData(false);
      PiecesController.RequestBoundsRebuild();
    }

  #region IVehicleSharedProperties

    public VehiclePiecesController? PiecesController
    {
      get;
      set;
    }
    public VehicleMovementController? MovementController
    {
      get;
      set;
    }
    public VehicleConfigSyncComponent? VehicleConfigSync
    {
      get;
      set;
    }
    public VehicleOnboardController? OnboardController
    {
      get;
      set;
    }
    public global::Zolantris.ModUtils.Interfaces.ILandVehicleController? LandMovementController
    {
      get;
      set;
    }
    public VehicleManager Manager
    {
      get;
      set;
    } = null!;

    public bool IsControllerValid
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => Manager.IsControllerValid;
    }

    public bool IsInitialized
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => Manager.IsInitialized;
    }

    public bool IsDestroying
    {
      [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/ZDO adapter; sync and ownership logic is tested via VehicleConfigSyncCore.")]
      get => Manager.IsDestroying;
    }

  #endregion

  }