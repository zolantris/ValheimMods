using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils.Power;

namespace SwivelMechanisms.Services;

/// <summary>
/// Valheim-typed <see cref="ISwivelRuntimeBridge"/> implementation backed by
/// <see cref="SwivelComponentBridge"/>, <see cref="SwivelPrefabConfigRPC"/>,
/// and <see cref="SwivelUIPanelComponentIntegration"/>.
/// </summary>
public sealed class SwivelRuntimeBridge : ISwivelRuntimeBridge
{
  public static SwivelRuntimeBridge Instance { get; } = new();

  private static readonly HashSet<ZDOID> SeenZdos = new();
  private static readonly List<int> RetainedVehicleSeedScratch = new();

  public bool IsActive => true;

  public bool IsSwivelPanelOpen =>
    SwivelUIPanelComponentIntegration.Instance != null &&
    SwivelUIPanelComponentIntegration.Instance.IsOpen;

  public int ActiveSwivelCount => SwivelComponentBridge.ActiveInstances.Count;

  public bool IsSwivelParentActive(int persistentId)
  {
    if (persistentId == 0) return false;
    return SwivelComponentBridge.ActiveInstances.TryGetValue(persistentId, out var bridge) &&
           IsSwivelComponentActive(bridge);
  }

  public bool IsSwivelParent(ZDO? zdo)
  {
    return SwivelComponentBridge.IsSwivelParent(zdo);
  }

  public bool TryGetSwivelParentId(ZDO? zdo, out int parentId)
  {
    return SwivelComponentBridge.TryGetSwivelParentId(zdo, out parentId);
  }

  public void StartActivatePendingSwivelPieces(int parentId)
  {
    if (parentId == 0) return;
    if (SwivelComponentBridge.ActiveInstances.TryGetValue(parentId, out var swivel) && swivel != null)
    {
      swivel.StartActivatePendingSwivelPieces();
    }
  }

  public bool TryActivateSwivelChildPiece(ZNetView netView, ZDO zdo)
  {
    if (!SwivelComponentBridge.TryGetSwivelParentId(zdo, out var id) || id == 0)
    {
      return false;
    }

    var parentObj = ZdoWatchController.Instance != null ? ZdoWatchController.Instance.GetGameObject(id) : null;
    var activator = parentObj == null ? null : parentObj.GetComponent<SwivelPieceActivator>();
    if (activator == null)
    {
      return false;
    }

    activator.ActivatePiece(netView);
    return true;
  }

  public bool IsColliderOnSwivel(Collider? collider)
  {
    return collider != null && collider.GetComponentInParent<SwivelComponent>() != null;
  }

  public void ResetZdoScopedState()
  {
    SwivelComponentBridge.AllSwivelPieces.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
  }

  public Component? ResolveSwivelComponent(int persistentId)
  {
    if (persistentId == 0 || ZdoWatchController.Instance == null) return null;
    var netView = ZdoWatchController.Instance.GetInstance(persistentId);
    if (netView == null) return null;
    return netView.GetComponent<SwivelComponent>();
  }

  public int GetSwivelPersistentId(Component? swivelComponent)
  {
    return swivelComponent is SwivelComponent swivel ? swivel.SwivelPersistentId : 0;
  }

  public bool FindAllSwivelsWithinRange(Vector3 origin, out List<Component> nearbySwivels, out Component? closestSwivel)
  {
    var found = SwivelHelpers.FindAllSwivelsWithinRange(origin, out var swivels, out var closest);
    nearbySwivels = new List<Component>(swivels.Count);
    for (var i = 0; i < swivels.Count; i++)
    {
      if (swivels[i] != null)
      {
        nearbySwivels.Add(swivels[i]);
      }
    }

    closestSwivel = closest;
    return found;
  }

  public bool TryGetSwivelPowerStatus(Component? swivelComponent, out bool isPowerDenied, out string? networkId)
  {
    isPowerDenied = false;
    networkId = null;
    if (swivelComponent is not SwivelComponent swivel || swivel.swivelPowerConsumer == null)
    {
      return false;
    }

    isPowerDenied = swivel.swivelPowerConsumer.IsPowerDenied;
    networkId = swivel.swivelPowerConsumer.NetworkId;
    return true;
  }

  public bool TryGetSwivelMotionState(Component? swivelComponent, out MotionState motionState)
  {
    if (swivelComponent is SwivelComponent swivel)
    {
      motionState = swivel.MotionState;
      return true;
    }

    motionState = MotionState.AtStart;
    return false;
  }

  public bool TryTriggerSwivelAction(Component? swivelComponent, out bool powerDenied)
  {
    powerDenied = false;
    if (swivelComponent is not SwivelComponent swivel)
    {
      return false;
    }

    if (IsSwivelPowerDenied(swivel))
    {
      powerDenied = true;
      return false;
    }

    swivel.Request_NextMotionState();
    return true;
  }

  public bool TryTriggerSwivelBatch(
    IReadOnlyList<(Component Swivel, MechanismSwivelCommandKind Command)> commands,
    out int triggeredCount,
    out int powerDeniedCount)
  {
    triggeredCount = 0;
    powerDeniedCount = 0;
    if (commands == null || commands.Count == 0)
    {
      return false;
    }

    var rpcBatch = new List<(ZDO SwivelZdo, MechanismSwivelCommandKind Command)>();
    for (var i = 0; i < commands.Count; i++)
    {
      var (component, command) = commands[i];
      if (command == MechanismSwivelCommandKind.None || component is not SwivelComponent swivel)
      {
        continue;
      }

      if (IsSwivelPowerDenied(swivel))
      {
        powerDeniedCount++;
        continue;
      }

      if (swivel is SwivelComponentBridge bridge && bridge.IsNetViewValid(out var netView))
      {
        var zdo = netView.GetZDO();
        if (zdo != null && zdo.IsValid())
        {
          rpcBatch.Add((zdo, command));
          triggeredCount++;
          continue;
        }
      }

      swivel.Request_NextMotionState();
      triggeredCount++;
    }

    if (rpcBatch.Count > 0)
    {
      SwivelPrefabConfigRPC.Request_TriggerBatch(rpcBatch);
    }

    return triggeredCount > 0;
  }

  private static bool IsSwivelPowerDenied(SwivelComponent swivel)
  {
    return PowerServiceRegistry.Current.IsPowerSystemActive &&
           PowerServiceRegistry.Current.DoSwivelsRequirePower &&
           SwivelComponent.IsPoweredSwivel &&
           swivel.swivelPowerConsumer != null &&
           swivel.swivelPowerConsumer.IsPowerDenied;
  }

  public bool TryOpenUnifiedPanel(MechanismSwitch mechanismSwitch, bool openConfigTab, bool isToggle)
  {
    if (mechanismSwitch == null) return false;
    if (!SwivelUIPanelComponentIntegration.Instance)
    {
      SwivelUIPanelComponentIntegration.Init();
    }

    if (!SwivelUIPanelComponentIntegration.Instance)
    {
      return false;
    }

    SwivelUIPanelComponentIntegration.Instance.BindUnified(
      mechanismSwitch,
      openConfigTab ? SwivelPanelTab.Config : SwivelPanelTab.Connection,
      isToggle);
    return true;
  }

  public bool TryReadStoredSwivelConfig(ZDO pieceZdo, out StoredSwivelCustomConfig? storedConfig)
  {
    storedConfig = null;
    if (pieceZdo == null || !pieceZdo.IsValid()) return false;

    var loadedConfig = new SwivelCustomConfig();
    loadedConfig = loadedConfig.LoadAll(pieceZdo, loadedConfig);
    storedConfig = loadedConfig.SerializeToJson();
    return storedConfig != null;
  }

  public bool TryApplyStoredSwivelConfig(
    GameObject pieceGo,
    StoredSwivelCustomConfig storedConfig,
    out ISwivelController? swivelController)
  {
    swivelController = null;
    if (pieceGo == null || storedConfig == null) return false;

    var swivel = pieceGo.GetComponent<SwivelComponentBridge>();
    if (swivel == null) return false;

    swivel.Config.DeserializeFromJson(storedConfig);
    swivel.Config.ApplyTo(swivel);

    if (swivel.m_nview == null)
    {
      swivel.WaitForZNetView(nv =>
      {
        swivel.prefabConfigSync.Save(nv.GetZDO());
        swivel.prefabConfigSync.Load();
      });
    }
    else
    {
      swivel.prefabConfigSync.Save(swivel.m_nview.GetZDO());
      swivel.prefabConfigSync.Load();
    }

    swivelController = swivel;
    return true;
  }

  public void CollectCandidateSwivels(List<SwivelCandidateTarget> results)
  {
    SeenZdos.Clear();

    foreach (var kvp in SwivelComponentBridge.ZdoToComponent)
    {
      var zdo = kvp.Key;
      var bridge = kvp.Value;
      if (zdo == null || !zdo.IsValid() || !SeenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      var worldPos = bridge != null ? bridge.transform.position : zdo.GetPosition();
      results.Add(new SwivelCandidateTarget(zdo, parentId, worldPos));
    }

    foreach (var bridge in SwivelComponentBridge.ActiveInstances.Values)
    {
      if (bridge == null || !bridge.IsNetViewValid(out var netView)) continue;
      var zdo = netView.GetZDO();
      if (zdo == null || !zdo.IsValid() || !SeenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      results.Add(new SwivelCandidateTarget(zdo, parentId, bridge.transform.position));
    }

    if (ZDOMan.instance != null && ZDOMan.instance.m_objectsByID != null)
    {
      var swivelPrefabHash = PrefabNameHashes.Mechanism_Power_Consumer_Swivel;
      foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      {
        if (zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetPrefab() != swivelPrefabHash) continue;
        if (!SeenZdos.Add(zdo.m_uid)) continue;

        var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
        results.Add(new SwivelCandidateTarget(zdo, parentId, zdo.GetPosition()));
      }
    }
  }

  public bool ServerTryTriggerStationDockState(ZDO swivelZdo, bool isDocked)
  {
    return SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(swivelZdo, isDocked);
  }

  public bool TryReconcileSwivelDockState(object swivelBridge, Func<ZDO, int, Vector3, bool> reconcileCallback)
  {
    if (reconcileCallback == null || swivelBridge is not SwivelComponentBridge swivel) return false;
    if (!swivel.IsNetViewValid(out var netView)) return false;
    var zdo = netView.GetZDO();
    if (zdo == null || !zdo.IsValid()) return false;

    var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
    return reconcileCallback(zdo, parentId, swivel.transform.position);
  }

  public void CollectRetainedSwivelIds(
    Player localPlayer,
    HashSet<int> retainedSwivelIds,
    HashSet<int> retainedVehicleIds,
    Func<VehicleManager, bool> isVehicleActive,
    Func<VehicleManager, int> resolveVehicleId)
  {
    if (localPlayer == null || SwivelComponentBridge.ActiveInstances.Count == 0) return;

    var attachedSwivel = localPlayer.m_attached && localPlayer.m_attachPoint != null
      ? localPlayer.m_attachPoint.GetComponentInParent<SwivelComponentBridge>()
      : null;
    var parentedSwivel = localPlayer.transform.parent != null
      ? localPlayer.transform.parent.GetComponentInParent<SwivelComponentBridge>()
      : null;

    var isTeleporting = localPlayer.IsTeleporting();
    var playerPos = localPlayer.transform.position;
    var teleportTargetPos = localPlayer.m_teleportTargetPos;

    RetainedVehicleSeedScratch.Clear();

    foreach (var kvp in SwivelComponentBridge.ActiveInstances)
    {
      var swivelId = kvp.Key;
      var swivel = kvp.Value;
      if (swivelId == 0 || !IsSwivelComponentActive(swivel))
      {
        continue;
      }

      var isAttachedToSwivel = attachedSwivel != null && attachedSwivel == swivel;
      var isAssociatedWithSwivel = isAttachedToSwivel || (parentedSwivel != null && parentedSwivel == swivel);
      if (!isAssociatedWithSwivel)
      {
        continue;
      }

      if (VehicleZoneRetentionCore.ShouldRetainOccupiedSwivel(
            isSwivelActive: true,
            hasLocalPlayer: true,
            isLocalPlayerDead: false,
            isLocalPlayerTeleporting: isTeleporting,
            isPlayerAssociatedWithSwivel: true,
            isPlayerAttachedToSwivel: isAttachedToSwivel,
            playerPosition: playerPos,
            teleportTargetPosition: teleportTargetPos,
            swivelPosition: swivel.transform.position))
      {
        retainedSwivelIds.Add(swivelId);

        if (swivel.m_vehicle != null && isVehicleActive(swivel.m_vehicle))
        {
          var ownerVehicleId = resolveVehicleId(swivel.m_vehicle);
          if (ownerVehicleId != 0 && retainedVehicleIds.Add(ownerVehicleId))
          {
            RetainedVehicleSeedScratch.Add(ownerVehicleId);
          }
        }
      }
    }

    for (var i = 0; i < RetainedVehicleSeedScratch.Count; i++)
    {
      VehicleZoneRetentionCore.AddAncestorVehicleIds(
        RetainedVehicleSeedScratch[i],
        VehicleManager.VehicleChildToParentMap,
        retainedVehicleIds,
        id => VehicleManager.VehicleInstances.TryGetValue(id, out var vm) && isVehicleActive(vm));
    }
  }

  public bool ShouldRetainSwivelView(ZNetView znetView, ZDO zdo, HashSet<int> retainedSwivelIds)
  {
    if (znetView == null) return false;

    if (retainedSwivelIds.Count > 0)
    {
      var swivelBridge = znetView.GetComponent<SwivelComponentBridge>();
      if (swivelBridge != null && IsSwivelInRetainedSet(swivelBridge, retainedSwivelIds))
      {
        return true;
      }
    }

    if (znetView.transform.parent != null)
    {
      var parentSwivel = znetView.GetComponentInParent<SwivelComponentBridge>();
      if (parentSwivel != null && IsSwivelComponentActive(parentSwivel))
      {
        return true;
      }
    }

    return false;
  }

  public bool DoesAnyRetainedSwivelMatchZdo(ZDO zdo, HashSet<int> retainedSwivelIds)
  {
    if (zdo == null || retainedSwivelIds.Count == 0) return false;

    foreach (var swivelId in retainedSwivelIds)
    {
      if (SwivelComponentBridge.ActiveInstances.TryGetValue(swivelId, out var swivel) &&
          IsSwivelComponentActive(swivel) &&
          DoesSwivelMatchZdo(swivel, zdo))
      {
        return true;
      }
    }

    return false;
  }

  private static bool IsSwivelInRetainedSet(SwivelComponentBridge swivelBridge, HashSet<int> retainedSwivelIds)
  {
    foreach (var swivelId in retainedSwivelIds)
    {
      if (SwivelComponentBridge.ActiveInstances.TryGetValue(swivelId, out var retainedSwivel) &&
          retainedSwivel == swivelBridge)
      {
        return true;
      }
    }

    return false;
  }

  private static bool DoesSwivelMatchZdo(SwivelComponentBridge swivel, ZDO zdo)
  {
    if (ReferenceEquals(swivel.m_zdo, zdo) || ReferenceEquals(swivel._currentZdo, zdo))
    {
      return true;
    }

    return swivel.m_nview != null && ReferenceEquals(swivel.m_nview.GetZDO(), zdo);
  }

  private static bool IsSwivelComponentActive(SwivelComponentBridge? bridge)
  {
    if (bridge == null || !bridge.isActiveAndEnabled) return false;
    if (bridge.m_nview == null || !bridge.m_nview.IsValid()) return false;
    var swivelZdo = bridge.m_zdo ?? bridge._currentZdo ?? bridge.m_nview.GetZDO();
    return swivelZdo != null;
  }
}
