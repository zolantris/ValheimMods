using PowerSystem.Components;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using PowerSystem.Interfaces;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils;
namespace PowerSystem.Services;

#if DEBUG

public class DEBUG_ServerForceSpawn
{
  /// <summary>
  /// This is super silly we have to call to force valheim server to render all the missing ZDOs.
  ///
  /// The other alternative is to always have a client owner. But this would mean all ZDOs would have to be claimed via that client. For anything in the network.
  /// </summary>
  ///
  /// - This does not add new instances.
  /// - This does not show any spawned instances (server spawn only).
  /// 
  public IEnumerator ForceSpawnOnServerIfItDoesNotExist(List<ZDO> zdos)
  {
    var instances = new List<GameObject>();
    EnsureSpawnedInstances(zdos, instances);

    yield return null;

    LoggerProvider.LogInfoDebounced($"Instances without null references before fixed update {instances.Where(x => x && x != null).ToList().Count}");

    yield return new WaitForFixedUpdate();
    LoggerProvider.LogInfoDebounced($"Instances without null references after fixed update {instances.Where(x => x).ToList().Count}");

    InspectAndLogSpawnedInstances(zdos, instances);
    yield return null;

    LoggerProvider.LogDebug("Continuing on and manual regenerating networks");

    LoggerProvider.LogDebug("Finished RebuildPowerNetworkCoroutine triggered by ForceSpawnIfItDoesNotExist");
    yield return null;
  }

  private static void EnsureSpawnedInstances(List<ZDO> zdos, List<GameObject> instances)
  {
    foreach (var zdo in zdos)
    {
      ZNet.instance.SetReferencePosition(zdo.GetPosition());
      if (zdo.GetOwner() == 0 || zdo.GetOwner() != ZDOMan.GetSessionID())
      {
        zdo.SetOwner(ZDOMan.GetSessionID());
        LoggerProvider.LogDebug($"[ZDORebuild] Set ownership of ZDO {zdo.m_uid} to this server: {ZDOMan.GetSessionID()}");
      }

      var instance = ZNetScene.instance.FindInstance(zdo.m_uid);
      if (instance == null)
      {
        var prefabHash = zdo.GetPrefab();
        LoggerProvider.LogInfoDebounced($"Got prefabhash: {prefabHash}");
        var hasPrefab = ZNetScene.instance.m_namedPrefabs.ContainsKey(prefabHash);
        if (!hasPrefab)
        {
          LoggerProvider.LogError($"[ZDORebuild] ZNetScene is missing prefab hash {prefabHash}. Cannot safely CreateObject.");
        }
        else
        {
          var prefab = ZNetScene.instance.GetPrefab(prefabHash);
          if (prefab == null)
          {
            LoggerProvider.LogError($"[ZDORebuild] GetPrefab({prefabHash}) returned null.");
          }
          else
          {
            var go = ZNetScene.instance.CreateObject(zdo);
            instances.Add(ZNetScene.instance.FindInstance(zdo.m_uid));
            LoggerProvider.LogDebug($"[ZDORebuild] Successfully instantiated: {go?.name}");
          }
        }
      }
    }
  }

  private static int InspectAndLogSpawnedInstances(List<ZDO> zdos, List<GameObject> instances)
  {
    instances.Clear();

    foreach (var zdo in zdos)
    {
      instances.Add(ZNetScene.instance.FindInstance(zdo.m_uid));
    }

    LoggerProvider.LogInfoDebounced($"Instances without null references {instances.Where(x => x).ToList().Count}");

    var successCount = 0;

    foreach (var ri in instances)
    {
      try
      {
        if (!ri || ri == null) continue;
        var powerSource = ri.GetComponent<IPowerSource>();
        var powerStorage = ri.GetComponent<IPowerStorage>();
        var powerConsumer = ri.GetComponent<IPowerConsumer>();
        var powerPylon = ri.GetComponent<PowerPylon>();
        var powerConduit = ri.GetComponent<IPowerConduit>();
        var powerConduitIntegration = ri.GetComponent<PowerConduitPlateComponent>();

        var powerStorageIntegration = ri.GetComponent<PowerStorageBridge>();
        if (powerStorageIntegration)
        {
          LoggerProvider.LogDebug("Has powerStorageIntegration");
        }
        if (powerConduitIntegration)
        {
          LoggerProvider.LogDebug("Has powerConduitIntegration");
        }
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"Bad gameobject or something else.  {e}");
      }
    }

    LoggerProvider.LogInfoDebounced($"Finished ForceSpawnIfItDoesNotExist with successCount: {successCount} and instances.Count: {instances.Count}");

    try
    {
      if (instances.Count > 0)
      {
        var message = "";
        foreach (var go in instances)
        {
          if (go == null) continue;
          message += $"Spawned: {go?.name}";
        }
        LoggerProvider.LogInfoDebounced(message);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Bad message about spawned objects {e}");
    }

    return successCount;
  }
}
#endif