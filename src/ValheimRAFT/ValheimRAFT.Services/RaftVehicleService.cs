// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Interfaces;

namespace ValheimRAFT.Services
{
  /// <summary>
  /// Production <see cref="IRaftVehicleService"/> registered by <c>ValheimRaftPlugin</c>.
  /// </summary>
  public sealed class RaftVehicleService : IRaftVehicleService
  {
    public static RaftVehicleService Instance { get; } = new RaftVehicleService();

    public bool IsRaftModuleActive => true;

    public bool IsMastComponent(Component component) => component is MastComponent;
    public bool IsSailComponent(Component component) => component is SailComponent;
    public bool IsRudderComponent(Component component) => component is RudderComponent;
    public bool IsBoardingRampComponent(Component component) => component is BoardingRampComponent;
    public bool IsAnchorMechanismComponent(Component component) => component is VehicleAnchorMechanismController;
    public bool IsSailPrefabName(string? name) => !string.IsNullOrEmpty(name) && SailPrefabs.IsSail(name!);

    public void OnBoardingRampAdded(Component ramp)
    {
      if (ramp is BoardingRampComponent boardingRamp)
      {
        boardingRamp.ForceRampUpdate();
      }
    }

    public void InitializeAnchorComponent(Component anchorComponent, MonoBehaviour? movementController)
    {
      if (anchorComponent is not VehicleAnchorMechanismController anchor) return;
      if (anchor.MovementController == null && movementController is VehicleMovementController vm)
      {
        anchor.MovementController = vm;
      }

      anchor.TryGuardAgainstAnchorSyncIssues();
    }

    public int GetAnchorComponentState(Component anchorComponent)
    {
      return anchorComponent is VehicleAnchorMechanismController anchor ? (int)anchor.currentState : 0;
    }

    public void ApplyVehicleAnchorState(Component anchorComponent, int anchorState, string stateText)
    {
      if (anchorComponent is VehicleAnchorMechanismController anchor)
      {
        anchor.UpdateAnchorState((AnchorState)anchorState, stateText);
      }
    }

    public string GetAnchorStateText(int anchorState, bool isLandVehicle)
    {
      return VehicleAnchorMechanismController.GetCurrentStateTextStatic((AnchorState)anchorState, isLandVehicle);
    }

    public int GetSafeAnchorState(int rawState)
    {
      return (int)AnchorMechanismController.GetSafeAnchorState(rawState);
    }

    public float GetCustomSailsArea(GameObject vehiclePiecesObject)
    {
      if (vehiclePiecesObject == null) return 0f;
      var sailComponents = vehiclePiecesObject.GetComponentsInChildren<SailComponent>();
      var area = 0f;
      for (var i = 0; i < sailComponents.Length; i++)
      {
        var sail = sailComponents[i];
        if (sail != null)
        {
          area += sail.GetSailArea();
        }
      }

      return area;
    }

    public bool TryUpdateSailParent(Component netView)
    {
      if (netView == null) return false;
      var znetView = netView as ZNetView ?? netView.GetComponent<ZNetView>();
      if (znetView == null || znetView.GetZDO() == null) return false;
      if (!znetView.name.StartsWith(PrefabNames.Tier1CustomSailName)) return false;
      if (znetView.GetZDO().GetInt(SailComponent.SailParentIdHash) == 0) return false;

      if (znetView.transform.parent == null)
      {
        var sail = znetView.GetComponent<SailComponent>();
        if (sail != null)
        {
          sail.UpdateSailParent();
        }
      }

      return true;
    }

    public Transform? GetMastRotationTransform(GameObject obj)
    {
      if (obj == null) return null;
      var mast = obj.GetComponent<MastComponent>();
      if (mast == null || mast.m_rotationTransform == null) return null;
      return mast.m_rotationTransform;
    }

    public int CountSails(GameObject vehiclePiecesObject)
    {
      if (vehiclePiecesObject == null) return 0;
      var sails = vehiclePiecesObject.GetComponentsInChildren<SailComponent>(true);
      var count = 0;
      for (var i = 0; i < sails.Length; i++)
      {
        if (sails[i] != null) count++;
      }

      return count;
    }

    public int DeleteAllSails(GameObject vehiclePiecesObject, Action<Component>? claimAndDestroy)
    {
      if (vehiclePiecesObject == null) return 0;
      var sails = vehiclePiecesObject.GetComponentsInChildren<SailComponent>(true);
      var count = 0;
      for (var i = 0; i < sails.Length; i++)
      {
        var sail = sails[i];
        if (sail == null) continue;
        var nview = sail.GetComponent<ZNetView>();
        if (nview != null && claimAndDestroy != null && ZNetScene.instance != null)
        {
          claimAndDestroy(nview);
        }
        else
        {
          UnityEngine.Object.Destroy(sail.gameObject);
        }

        count++;
      }

      return count;
    }

    public string GetTieredSailAreaText(int tier)
    {
      return SailPrefabs.GetTieredSailAreaText(tier);
    }

    public void SyncHudAnchorValues()
    {
      VehicleAnchorMechanismController.SyncHudAnchorValues();
    }

    public void SyncSailSettings(bool allowCollisions, int renderQueue, bool refreshExisting)
    {
      SailComponent.Config_AllowMeshCollision = allowCollisions;
      SailComponent.RenderQueueLevel = renderQueue;
      if (refreshExisting)
      {
        SailComponent.RefreshAllMeshColliders();
        SailComponent.RefreshAllMaterialRenderQueues();
      }
    }

    public bool TryCaptureSailZdoData(GameObject piecePrefabInstance, out object? sailData)
    {
      sailData = null;
      if (piecePrefabInstance == null) return false;
      var sail = piecePrefabInstance.GetComponent<SailComponent>();
      if (sail == null || sail.m_nview == null) return false;
      var sailZdo = sail.m_nview.GetZDO();
      if (sailZdo == null) return false;
      sailData = StoredSailDataExtensions.GetSerializableData(sailZdo, sail);
      return sailData != null;
    }

    public bool TryApplySailZdoData(GameObject piecePrefabInstance, object? sailData)
    {
      if (piecePrefabInstance == null || sailData is not StoredSailData storedSailData) return false;
      var sail = piecePrefabInstance.GetComponent<SailComponent>();
      if (sail == null || sail.m_nview == null || sail.m_nview.GetZDO() == null) return false;
      sail.ApplyLoadedSailData(storedSailData);
      sail.SaveZdo();
      return true;
    }

    public void RecoverRaftWithoutDryRun(string commandName)
    {
      RecoverRaftConsoleCommand.RecoverRaftWithoutDryRun(commandName);
    }

    public void UpdateMastVisual(Component mastComponent, bool allowBaseGameSailRotation, bool isWindSync, Quaternion windRotation, float fixedDeltaTime, float vanillaSailPosition, Vector3 sailScale)
    {
      if (mastComponent is not MastComponent mast) return;
      if (mast.m_allowSailRotation && allowBaseGameSailRotation)
      {
        if (mast.m_rotationTransform != null)
        {
          mast.m_rotationTransform.localRotation = isWindSync
            ? windRotation
            : Quaternion.Lerp(mast.m_rotationTransform.localRotation, Quaternion.identity, fixedDeltaTime);
        }
        else
        {
          mast.transform.localRotation = isWindSync
            ? windRotation
            : Quaternion.Lerp(mast.transform.localRotation, Quaternion.identity, fixedDeltaTime);
        }
      }

      mast.UpdateSail(vanillaSailPosition, sailScale);
    }

    public void UpdateRudderPivot(Component rudderComponent, float targetYawDegrees)
    {
      if (rudderComponent is not RudderComponent rudder) return;
      if (rudder.PivotPoint == null) return;

      rudder.PivotPoint.localRotation = Quaternion.Slerp(
        rudder.PivotPoint.localRotation,
        Quaternion.Euler(0f, targetYawDegrees, 0f),
        0.5f);
    }
  }
}
