using System;
using System.Diagnostics.CodeAnalysis;
using PowerSystem.Config;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Enums;
using UnityEngine;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

// must be same namespace to override.
namespace PowerSystem.Compute;

/// <summary>
/// All overrides for integrations of PowerSystemComputeData. This injects ZDO data into the loaders allowing for the data to be populated when calling Load()
/// </summary>
public abstract partial class PowerSystemComputeData
{
  public ZDO? zdo;

  public PowerSystemComputeData(ZDO zdo)
  {
    OnNetworkIdChange += HandleNetworkIdUpdate;
  }

  /// <summary>
  /// Guard for validation so we do not continue a bad sync without evaluating some values again.
  /// </summary>
  /// short-circuits until an error occurs
  /// <returns></returns>
  public bool TryValidate([NotNullWhen(true)] out ZDO? validZdo)
  {
    validZdo = zdo;
    if (IsValid) return true;
    if (!IsValid)
    {
      IsValid = zdo != null && zdo.IsValid();
    }
    return IsValid;
  }

  public void WithIsValidCheck(Action<ZDO> action)
  {
    if (TryValidate(out var validZdo))
    {
      try
      {
        action.Invoke(validZdo);
      }
      catch (Exception e)
      {
#if DEBUG
        LoggerProvider.LogDebug($"Error when calling {action.Method.Name} on {validZdo.m_uid} \n {e.Message} \n {e.StackTrace}");
#endif
        IsValid = false;
      }
    }
  }

  public void HandleNetworkIdUpdate(string val)
  {
    if (!zdo.IsOwner())
    {
      zdo.SetOwner(ZDOMan.GetSessionID());
    }
    PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_NetworkId, val);
  }

  /// <summary>
  /// Resolves a power node's true world position. Vehicle-mounted pieces periodically have
  /// their ZDO world position stamped to the vehicle origin by <c>VehiclePiecesController</c>,
  /// so prefer the live scene transform when loaded, then reconstruct from parent vehicle ZDO
  /// pose + <c>MBPosition</c> local offset, and finally fall back to <c>zdo.GetPosition()</c>.
  /// </summary>
  public static Vector3 ResolveWorldPosition(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid())
    {
      return Vector3.zero;
    }

    if (ZNetScene.instance != null)
    {
      var instance = ZNetScene.instance.FindInstance(zdo);
      if (instance != null)
      {
        return instance.transform.position;
      }
    }

    var vehicleId = zdo.GetInt(PowerZdoVars.MBParentIdKey, 0);
    if (vehicleId != 0 && ZdoWatchController.Instance != null)
    {
      var parentZdo = ZdoWatchController.Instance.GetZdo(vehicleId);
      if (parentZdo != null && parentZdo.IsValid() &&
          zdo.GetVec3(PowerZdoVars.MBPositionHash, out var localOffset))
      {
        return parentZdo.GetPosition() + parentZdo.GetRotation() * localOffset;
      }
    }

    return zdo.GetPosition();
  }

  /// <summary>
  /// Should be run inside the validator.
  /// </summary>
  /// <param name="isPylon"></param>
  public void OnSharedConfigSync(bool isPylon = false)
  {
    _isActive = zdo.GetBool(PowerZdoVars.PowerSystem_IsActive, true);
    NetworkId = zdo.GetString(PowerZdoVars.PowerSystem_NetworkId, "");
    var rawSharingMode = zdo.GetInt(PowerZdoVars.PowerSystem_SharingMode, (int)PowerSharingMode.VehicleInternalOnly);
    SharingMode = Enum.IsDefined(typeof(PowerSharingMode), rawSharingMode)
      ? (PowerSharingMode)rawSharingMode
      : PowerSharingMode.VehicleInternalOnly;
    Channel = NormalizeChannel(zdo.GetString(PowerZdoVars.PowerSystem_Channel, string.Empty));
    IgnoreVehicles = zdo.GetBool(PowerZdoVars.PowerSystem_IgnoreVehicles, false);
    VehicleId = zdo.GetInt(PowerZdoVars.MBParentIdKey, 0);
    Position = ResolveWorldPosition(zdo);
    // config sync.
    ConnectionRange = isPylon
      ? (PowerSystemConfig.PowerPylonRange?.Value ?? 25f)
      : (PowerSystemConfig.PowerMechanismRange?.Value ?? 15f);
  }

  /// <summary>
  /// Must be run last in Save method.
  /// </summary>
  public void OnSharedConfigSave()
  {
    foreach (var dirtyField in _dirtyFields)
    {
      switch (dirtyField)
      {
        case PowerZdoVars.PowerSystem_IsActive:
          PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_IsActive, IsActive);
          break;
        case PowerZdoVars.PowerSystem_NetworkId:
          if (!IsTempNetworkId)
          {
            PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_NetworkId, NetworkId);
          }
          break;
        case PowerZdoVars.PowerSystem_SharingMode:
          PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_SharingMode, (int)SharingMode);
          break;
        case PowerZdoVars.PowerSystem_Channel:
          PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_Channel, Channel);
          break;
        case PowerZdoVars.PowerSystem_IgnoreVehicles:
          PowerZdoDeltaWriter.SetDelta(zdo, PowerZdoVars.PowerSystem_IgnoreVehicles, IgnoreVehicles);
          break;
      }
    }

    // always clears. Must be run last otherwise it will clear other config checks.
    ClearDirty();
  }
}