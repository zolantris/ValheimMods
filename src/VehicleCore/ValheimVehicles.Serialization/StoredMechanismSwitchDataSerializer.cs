using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ZdoWatcher;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Pure serialization, swivel connection-point indexing, persistent-ID remapping,
/// and runtime restoration helpers for <see cref="MechanismSwitch"/> panels and
/// their associated swivels during vehicle snapshot, scrap, spawn, and fabrication.
/// </summary>
public static class StoredMechanismSwitchDataSerializer
{
  public static MechanismAction ParseAction(string? actionString, MechanismAction fallback = MechanismAction.None)
  {
    if (string.IsNullOrWhiteSpace(actionString)) return fallback;
    return Enum.TryParse(actionString, out MechanismAction parsed) ? parsed : fallback;
  }

  private static List<MechanismSwivelTargetEntry> ExtractTargetEntries(StoredMechanismSwitchData? switchData)
  {
    var result = new List<MechanismSwivelTargetEntry>();
    if (switchData == null) return result;

    if (switchData.SwivelTargets != null && switchData.SwivelTargets.Count > 0)
    {
      for (var i = 0; i < switchData.SwivelTargets.Count; i++)
      {
        var item = switchData.SwivelTargets[i];
        if (item == null || item.SwivelPersistentId == 0) continue;
        result.Add(new MechanismSwivelTargetEntry(item.SwivelPersistentId, item.TargetMode));
      }
    }

    result = MechanismSwivelTargetsCodec.NormalizeList(result);
    if (result.Count == 0 && switchData.TargetSwivelPersistentId != 0)
    {
      result.Add(new MechanismSwivelTargetEntry(
        switchData.TargetSwivelPersistentId,
        MechanismSwivelTargetMode.StartToEnd));
    }

    return result;
  }

  private static List<StoredMechanismSwivelTarget>? ToStoredTargets(
    IReadOnlyList<MechanismSwivelTargetEntry>? entries)
  {
    var normalized = MechanismSwivelTargetsCodec.NormalizeList(entries);
    if (normalized.Count == 0) return null;

    var list = new List<StoredMechanismSwivelTarget>(normalized.Count);
    for (var i = 0; i < normalized.Count; i++)
    {
      list.Add(new StoredMechanismSwivelTarget
      {
        SwivelPersistentId = normalized[i].SwivelId,
        TargetMode = normalized[i].TargetMode
      });
    }

    return list;
  }

  /// <summary>
  /// Reads a <see cref="StoredMechanismSwitchData"/> directly from a piece ZDO.
  /// Returns null when the ZDO is null/invalid or contains neither switch setting
  /// and <paramref name="isKnownMechanismSwitchPrefab"/> is false.
  /// </summary>
  public static StoredMechanismSwitchData? FromZdo(ZDO? zdo, bool isKnownMechanismSwitchPrefab = false)
  {
    if (zdo == null || !zdo.IsValid()) return null;

    var rawAction = zdo.GetString(VehicleZdoVars.ToggleSwitchAction, string.Empty);
    var legacyTargetSwivelId = zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId, 0);
    var rawTargets = zdo.GetString(VehicleZdoVars.Mechanism_Swivel_Targets, string.Empty);
    var targets = MechanismSwivelTargetsCodec.Deserialize(rawTargets, legacyTargetSwivelId);
    var primaryId = targets.Count > 0 ? targets[0].SwivelId : 0;
    var triggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(
      (MechanismSwivelTriggerMode)zdo.GetInt(
        VehicleZdoVars.Mechanism_Swivel_TriggerMode,
        (int)MechanismSwivelTriggerMode.SyncAll));
    var syncPhase = zdo.GetBool(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget, false);

    if (!isKnownMechanismSwitchPrefab &&
        string.IsNullOrEmpty(rawAction) &&
        primaryId == 0)
    {
      return null;
    }

    return new StoredMechanismSwitchData
    {
      SelectedAction = ParseAction(rawAction, MechanismAction.None),
      TargetSwivelPersistentId = primaryId,
      SwivelTriggerMode = triggerMode,
      SwivelTargets = ToStoredTargets(targets),
      SwivelSyncPhaseAtTarget = syncPhase
    };
  }

  /// <summary>
  /// Reads a <see cref="StoredMechanismSwitchData"/> from a live <see cref="MechanismSwitch"/>
  /// component, falling back to its ZDO if the component config has not finished loading yet.
  /// </summary>
  public static StoredMechanismSwitchData? FromMechanismSwitch(MechanismSwitch? mechanismSwitch, ZDO? zdo)
  {
    if (mechanismSwitch == null)
    {
      return FromZdo(zdo, isKnownMechanismSwitchPrefab: false);
    }

    var zdoAction = zdo != null && zdo.IsValid()
      ? zdo.GetString(VehicleZdoVars.ToggleSwitchAction, string.Empty)
      : string.Empty;
    var zdoTargetId = zdo != null && zdo.IsValid()
      ? zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId, 0)
      : 0;
    var zdoRawTargets = zdo != null && zdo.IsValid()
      ? zdo.GetString(VehicleZdoVars.Mechanism_Swivel_Targets, string.Empty)
      : string.Empty;
    var zdoTriggerMode = zdo != null && zdo.IsValid()
      ? MechanismSwivelTriggerCore.NormalizeTriggerMode(
          (MechanismSwivelTriggerMode)zdo.GetInt(
            VehicleZdoVars.Mechanism_Swivel_TriggerMode,
            (int)MechanismSwivelTriggerMode.SyncAll))
      : MechanismSwivelTriggerMode.SyncAll;
    var zdoSyncPhase = zdo != null && zdo.IsValid() &&
      zdo.GetBool(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget, false);

    var hasLoadedSync = mechanismSwitch.prefabConfigSync != null && mechanismSwitch.prefabConfigSync.HasInitLoaded;
    var selectedAction = hasLoadedSync
      ? mechanismSwitch.SelectedAction
      : (!string.IsNullOrEmpty(zdoAction)
        ? ParseAction(zdoAction, mechanismSwitch.SelectedAction)
        : mechanismSwitch.SelectedAction);

    var triggerMode = hasLoadedSync && mechanismSwitch.prefabConfigSync != null
      ? MechanismSwivelTriggerCore.NormalizeTriggerMode(mechanismSwitch.prefabConfigSync.Config.SwivelTriggerMode)
      : zdoTriggerMode;
    var syncPhase = hasLoadedSync && mechanismSwitch.prefabConfigSync != null
      ? mechanismSwitch.prefabConfigSync.Config.SwivelSyncPhaseAtTarget
      : zdoSyncPhase;

    List<MechanismSwivelTargetEntry> targets;
    if (hasLoadedSync && mechanismSwitch.prefabConfigSync != null)
    {
      targets = mechanismSwitch.prefabConfigSync.Config.GetNormalizedSwivelTargets();
      if (targets.Count == 0 && mechanismSwitch.TargetSwivelId != 0)
      {
        targets.Add(new MechanismSwivelTargetEntry(
          mechanismSwitch.TargetSwivelId,
          MechanismSwivelTargetMode.StartToEnd));
      }
    }
    else
    {
      targets = MechanismSwivelTargetsCodec.Deserialize(
        zdoRawTargets,
        mechanismSwitch.TargetSwivelId != 0 ? mechanismSwitch.TargetSwivelId : zdoTargetId);
    }

    if (targets.Count == 0 && zdoTargetId != 0 && !hasLoadedSync)
    {
      targets.Add(new MechanismSwivelTargetEntry(zdoTargetId, MechanismSwivelTargetMode.StartToEnd));
    }

    var primaryId = targets.Count > 0 ? targets[0].SwivelId : 0;

    return new StoredMechanismSwitchData
    {
      SelectedAction = selectedAction,
      TargetSwivelPersistentId = primaryId,
      SwivelTriggerMode = triggerMode,
      SwivelTargets = ToStoredTargets(targets),
      SwivelSyncPhaseAtTarget = syncPhase
    };
  }

  /// <summary>
  /// Populates swivel, mechanism-switch, and persistent-ID metadata on a
  /// <see cref="VehicleStorageController.StoredPieceData"/> directly from its ZDO
  /// (used by headless/dedicated-server ZDO scrap backups).
  /// </summary>
  public static void PopulateCustomPieceDataFromZdo(
    VehicleStorageController.StoredPieceData storedPieceData,
    ZDO? pieceZdo,
    string? prefabName)
  {
    if (storedPieceData == null || pieceZdo == null || !pieceZdo.IsValid()) return;

    var persistentId = pieceZdo.GetInt(ZdoVarController.PersistentUidHash, 0);
    if (persistentId != 0 && (!storedPieceData.PersistentId.HasValue || storedPieceData.PersistentId.Value == 0))
    {
      storedPieceData.PersistentId = persistentId;
    }

    var swivelParentId = pieceZdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
    if (swivelParentId != 0)
    {
      storedPieceData.PrefabSwivelParentId = swivelParentId;
    }

    if (string.Equals(prefabName, PrefabNames.SwivelPrefabName, StringComparison.Ordinal))
    {
      if (SwivelRuntimeBridgeRegistry.Current.TryReadStoredSwivelConfig(pieceZdo, out var storedSwivelConfig) &&
          storedSwivelConfig != null)
      {
        storedPieceData.SwivelConfigData = storedSwivelConfig;
      }
    }

    var isSwitchPrefab = string.Equals(prefabName, PrefabNames.Mechanism_ToggleSwitch, StringComparison.Ordinal);
    var switchData = FromZdo(pieceZdo, isKnownMechanismSwitchPrefab: isSwitchPrefab);
    if (switchData != null)
    {
      storedPieceData.MechanismSwitchData = switchData;
    }
  }

  /// <summary>
  /// Records all connected Mechanism Switch persistent IDs onto their target swivel's
  /// <see cref="StoredSwivelCustomConfig.ConnectedMechanismSwitchIds"/> so every swivel
  /// snapshot explicitly carries its connection points.
  /// </summary>
  public static void PopulateSwivelConnectionLinks(IList<VehicleStorageController.StoredPieceData>? pieces)
  {
    if (pieces == null || pieces.Count == 0) return;

    var swivelsById = new Dictionary<int, StoredSwivelCustomConfig>();
    for (var i = 0; i < pieces.Count; i++)
    {
      var piece = pieces[i];
      if (piece == null || piece.SwivelConfigData == null || !piece.PersistentId.HasValue || piece.PersistentId.Value == 0)
      {
        continue;
      }

      piece.SwivelConfigData.ConnectedMechanismSwitchIds?.Clear();
      swivelsById[piece.PersistentId.Value] = piece.SwivelConfigData;
    }

    if (swivelsById.Count == 0) return;

    for (var i = 0; i < pieces.Count; i++)
    {
      var piece = pieces[i];
      if (piece?.MechanismSwitchData == null) continue;

      var switchId = piece.PersistentId ?? 0;
      if (switchId == 0) continue;

      var targetEntries = ExtractTargetEntries(piece.MechanismSwitchData);
      for (var t = 0; t < targetEntries.Count; t++)
      {
        var targetSwivelId = targetEntries[t].SwivelId;
        if (targetSwivelId == 0 || !swivelsById.TryGetValue(targetSwivelId, out var swivelConfig))
        {
          continue;
        }

        swivelConfig.ConnectedMechanismSwitchIds ??= new List<int>();
        if (!swivelConfig.ConnectedMechanismSwitchIds.Contains(switchId))
        {
          swivelConfig.ConnectedMechanismSwitchIds.Add(switchId);
        }
      }
    }

    foreach (var swivelConfig in swivelsById.Values)
    {
      if (swivelConfig.ConnectedMechanismSwitchIds != null && swivelConfig.ConnectedMechanismSwitchIds.Count > 1)
      {
        swivelConfig.ConnectedMechanismSwitchIds.Sort();
      }
    }
  }

  /// <summary>
  /// Builds a reverse lookup from saved Mechanism Switch persistent ID to its saved
  /// target Swivel persistent ID using <see cref="StoredSwivelCustomConfig.ConnectedMechanismSwitchIds"/>.
  /// </summary>
  public static Dictionary<int, int> BuildSwitchToSwivelReverseIndex(
    IEnumerable<VehicleStorageController.StoredPieceData>? pieces)
  {
    var map = new Dictionary<int, int>();
    var multiMap = BuildSwitchToSwivelMultiReverseIndex(pieces);
    foreach (var kvp in multiMap)
    {
      if (kvp.Value.Count > 0)
      {
        map[kvp.Key] = kvp.Value[0];
      }
    }

    return map;
  }

  /// <summary>
  /// Builds a 1-to-many reverse lookup from saved Mechanism Switch persistent ID to all saved
  /// target Swivel persistent IDs using <see cref="StoredSwivelCustomConfig.ConnectedMechanismSwitchIds"/>.
  /// </summary>
  public static Dictionary<int, List<int>> BuildSwitchToSwivelMultiReverseIndex(
    IEnumerable<VehicleStorageController.StoredPieceData>? pieces)
  {
    var map = new Dictionary<int, List<int>>();
    if (pieces == null) return map;

    foreach (var piece in pieces)
    {
      if (piece?.SwivelConfigData?.ConnectedMechanismSwitchIds == null ||
          !piece.PersistentId.HasValue ||
          piece.PersistentId.Value == 0)
      {
        continue;
      }

      var swivelOldId = piece.PersistentId.Value;
      var switchIds = piece.SwivelConfigData.ConnectedMechanismSwitchIds;
      for (var i = 0; i < switchIds.Count; i++)
      {
        var switchOldId = switchIds[i];
        if (switchOldId == 0) continue;

        if (!map.TryGetValue(switchOldId, out var list))
        {
          list = new List<int>();
          map[switchOldId] = list;
        }

        if (!list.Contains(swivelOldId))
        {
          list.Add(swivelOldId);
        }
      }
    }

    return map;
  }

  /// <summary>
  /// Remaps a saved Mechanism Switch's target swivel persistent ID to the newly instantiated
  /// swivel's persistent ID using <paramref name="oldToNewPersistentIdMap"/>.
  /// Targets outside the vehicle (not present in the map) resolve to 0 so switches never
  /// point to stale or deleted external swivels.
  /// </summary>
  public static (MechanismAction SelectedAction, int RemappedTargetSwivelId) RemapConnection(
    StoredMechanismSwitchData? switchData,
    int switchOldPersistentId,
    IReadOnlyDictionary<int, int>? oldToNewPersistentIdMap,
    IReadOnlyDictionary<int, int>? switchToSwivelReverseIndex = null)
  {
    var (action, _, remappedTargets, _) = RemapConnections(
      switchData,
      switchOldPersistentId,
      oldToNewPersistentIdMap,
      switchToSwivelReverseIndex,
      null);

    return (action, remappedTargets.Count > 0 ? remappedTargets[0].SwivelId : 0);
  }

  /// <summary>
  /// Remaps all saved swivel targets on a Mechanism Switch while preserving each target's
  /// <see cref="MechanismSwivelTargetMode"/>, trigger mode, and sync phase.
  /// </summary>
  public static (
    MechanismAction SelectedAction,
    MechanismSwivelTriggerMode TriggerMode,
    List<MechanismSwivelTargetEntry> RemappedTargets,
    bool SyncPhaseAtTarget) RemapConnections(
    StoredMechanismSwitchData? switchData,
    int switchOldPersistentId,
    IReadOnlyDictionary<int, int>? oldToNewPersistentIdMap,
    IReadOnlyDictionary<int, int>? switchToSwivelReverseIndex = null,
    IReadOnlyDictionary<int, List<int>>? switchToSwivelMultiReverseIndex = null)
  {
    var action = switchData != null ? switchData.SelectedAction : MechanismAction.None;
    var triggerMode = switchData != null
      ? MechanismSwivelTriggerCore.NormalizeTriggerMode(switchData.SwivelTriggerMode)
      : MechanismSwivelTriggerMode.SyncAll;
    var syncPhase = switchData != null && switchData.SwivelSyncPhaseAtTarget;
    var savedEntries = ExtractTargetEntries(switchData);

    if (savedEntries.Count == 0 && switchOldPersistentId != 0)
    {
      if (switchToSwivelMultiReverseIndex != null &&
          switchToSwivelMultiReverseIndex.TryGetValue(switchOldPersistentId, out var reverseList) &&
          reverseList != null)
      {
        for (var i = 0; i < reverseList.Count; i++)
        {
          if (reverseList[i] != 0)
          {
            savedEntries.Add(new MechanismSwivelTargetEntry(
              reverseList[i],
              MechanismSwivelTargetMode.StartToEnd));
          }
        }
      }
      else if (switchToSwivelReverseIndex != null &&
               switchToSwivelReverseIndex.TryGetValue(switchOldPersistentId, out var reverseTargetId) &&
               reverseTargetId != 0)
      {
        savedEntries.Add(new MechanismSwivelTargetEntry(
          reverseTargetId,
          MechanismSwivelTargetMode.StartToEnd));
      }
    }

    var remapped = MechanismSwivelTargetsCodec.RemapIds(savedEntries, oldToNewPersistentIdMap);
    return (action, triggerMode, remapped, syncPhase);
  }

  /// <summary>
  /// Applies a restored action and remapped swivel link to a spawned/fabricated
  /// <see cref="MechanismSwitch"/> and persists it to its ZDO.
  /// </summary>
  public static bool ApplyRestoredSwitchData(
    MechanismSwitch? mechanismSwitch,
    MechanismAction selectedAction,
    int remappedTargetSwivelId,
    Component? resolvedSwivel = null)
  {
    var targets = remappedTargetSwivelId != 0
      ? new List<MechanismSwivelTargetEntry>
        {
          new MechanismSwivelTargetEntry(remappedTargetSwivelId, MechanismSwivelTargetMode.StartToEnd)
        }
      : new List<MechanismSwivelTargetEntry>();

    return ApplyRestoredSwitchData(
      mechanismSwitch,
      selectedAction,
      MechanismSwivelTriggerMode.SyncAll,
      targets,
      syncPhaseAtTarget: false,
      resolvedSwivel);
  }

  /// <summary>
  /// Applies a restored action, trigger mode, multi-swivel target list, and sync phase
  /// to a spawned/fabricated <see cref="MechanismSwitch"/> and persists it to its ZDO.
  /// </summary>
  public static bool ApplyRestoredSwitchData(
    MechanismSwitch? mechanismSwitch,
    MechanismAction selectedAction,
    MechanismSwivelTriggerMode triggerMode,
    IReadOnlyList<MechanismSwivelTargetEntry>? remappedTargets,
    bool syncPhaseAtTarget,
    Component? resolvedSwivel = null)
  {
    if (mechanismSwitch == null) return false;

    var normalizedTargets = MechanismSwivelTargetsCodec.NormalizeList(remappedTargets);
    var normalizedTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(triggerMode);
    var primaryId = normalizedTargets.Count > 0 ? normalizedTargets[0].SwivelId : 0;

    var config = new MechanismSwitchCustomConfig
    {
      SelectedAction = selectedAction,
      TargetSwivelId = primaryId,
      TargetSwivel = resolvedSwivel,
      SwivelTriggerMode = normalizedTriggerMode,
      SwivelTargets = normalizedTargets,
      SwivelSyncPhaseAtTarget = syncPhaseAtTarget
    };

    if (mechanismSwitch.prefabConfigSync != null)
    {
      mechanismSwitch.prefabConfigSync.Config.SelectedAction = selectedAction;
      mechanismSwitch.prefabConfigSync.Config.SwivelTriggerMode = normalizedTriggerMode;
      mechanismSwitch.prefabConfigSync.Config.SwivelTargets = new List<MechanismSwivelTargetEntry>(normalizedTargets);
      mechanismSwitch.prefabConfigSync.Config.SwivelSyncPhaseAtTarget = syncPhaseAtTarget;
      mechanismSwitch.prefabConfigSync.Config.TargetSwivelId = primaryId;
      mechanismSwitch.prefabConfigSync.Config.TargetSwivel = resolvedSwivel;
    }

    mechanismSwitch.SelectedAction = selectedAction;
    mechanismSwitch.SwivelTriggerMode = normalizedTriggerMode;
    mechanismSwitch.SwivelTargets = normalizedTargets;
    mechanismSwitch.SwivelSyncPhaseAtTarget = syncPhaseAtTarget;
    mechanismSwitch.TargetSwivelId = primaryId;
    if (resolvedSwivel != null)
    {
      mechanismSwitch.TargetSwivel = resolvedSwivel;
    }

    if (mechanismSwitch.IsNetViewValid(out var netView))
    {
      var zdo = netView.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        config.Save(zdo, config, null);
      }
    }

    return true;
  }

  /// <summary>
  /// Restores all pending <see cref="MechanismSwitch"/> panels after a vehicle is spawned or
  /// fabricated, remapping every saved swivel target ID to the newly spawned swivel instance.
  /// </summary>
  public static int RestorePendingMechanismSwitches(
    IReadOnlyList<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)>? pendingSwitchRestores,
    IReadOnlyDictionary<int, int>? oldToNewPersistentIdMap,
    IReadOnlyDictionary<int, ISwivelController>? instantiatedSwivelPieces,
    IReadOnlyDictionary<int, int>? switchToSwivelReverseIndex)
  {
    return RestorePendingMechanismSwitches(
      pendingSwitchRestores,
      oldToNewPersistentIdMap,
      instantiatedSwivelPieces,
      switchToSwivelReverseIndex,
      switchToSwivelMultiReverseIndex: null);
  }

  /// <summary>
  /// Restores all pending <see cref="MechanismSwitch"/> panels using a 1-to-many reverse index.
  /// </summary>
  public static int RestorePendingMechanismSwitches(
    IReadOnlyList<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)>? pendingSwitchRestores,
    IReadOnlyDictionary<int, int>? oldToNewPersistentIdMap,
    IReadOnlyDictionary<int, ISwivelController>? instantiatedSwivelPieces,
    IReadOnlyDictionary<int, int>? switchToSwivelReverseIndex,
    IReadOnlyDictionary<int, List<int>>? switchToSwivelMultiReverseIndex)
  {
    if (pendingSwitchRestores == null || pendingSwitchRestores.Count == 0) return 0;

    var restored = 0;
    for (var i = 0; i < pendingSwitchRestores.Count; i++)
    {
      var (mechanismSwitch, switchData, oldSwitchId) = pendingSwitchRestores[i];
      if (mechanismSwitch == null) continue;

      var action = switchData != null ? switchData.SelectedAction : MechanismAction.None;
      var triggerMode = switchData != null
        ? MechanismSwivelTriggerCore.NormalizeTriggerMode(switchData.SwivelTriggerMode)
        : MechanismSwivelTriggerMode.SyncAll;
      var syncPhase = switchData != null && switchData.SwivelSyncPhaseAtTarget;

      var savedEntries = ExtractTargetEntries(switchData);
      if (savedEntries.Count == 0 && oldSwitchId != 0)
      {
        if (switchToSwivelMultiReverseIndex != null &&
            switchToSwivelMultiReverseIndex.TryGetValue(oldSwitchId, out var reverseIds) &&
            reverseIds != null)
        {
          for (var r = 0; r < reverseIds.Count; r++)
          {
            if (reverseIds[r] != 0)
            {
              savedEntries.Add(new MechanismSwivelTargetEntry(
                reverseIds[r],
                MechanismSwivelTargetMode.StartToEnd));
            }
          }
        }
        else if (switchToSwivelReverseIndex != null &&
                 switchToSwivelReverseIndex.TryGetValue(oldSwitchId, out var reverseId) &&
                 reverseId != 0)
        {
          savedEntries.Add(new MechanismSwivelTargetEntry(
            reverseId,
            MechanismSwivelTargetMode.StartToEnd));
        }
      }

      var remappedEntries = new List<MechanismSwivelTargetEntry>(savedEntries.Count);
      var seenNewIds = new HashSet<int>();
      Component? primaryResolvedSwivel = null;

      for (var t = 0; t < savedEntries.Count; t++)
      {
        var saved = savedEntries[t];
        var newId = 0;
        if (oldToNewPersistentIdMap != null &&
            oldToNewPersistentIdMap.TryGetValue(saved.SwivelId, out var mappedId) &&
            mappedId != 0)
        {
          newId = mappedId;
        }

        Component? resolvedComp = null;
        if (instantiatedSwivelPieces != null &&
            instantiatedSwivelPieces.TryGetValue(saved.SwivelId, out var swivelBridge) &&
            swivelBridge != null)
        {
          resolvedComp = swivelBridge as Component;
          if (newId == 0)
          {
            newId = swivelBridge.SwivelPersistentId;
          }
        }

        if (newId == 0 || !seenNewIds.Add(newId))
        {
          continue;
        }

        remappedEntries.Add(new MechanismSwivelTargetEntry(newId, saved.TargetMode));
        if (primaryResolvedSwivel == null && resolvedComp != null)
        {
          primaryResolvedSwivel = resolvedComp;
        }
      }

      if (ApplyRestoredSwitchData(
            mechanismSwitch,
            action,
            triggerMode,
            remappedEntries,
            syncPhase,
            primaryResolvedSwivel))
      {
        restored++;
      }
    }

    return restored;
  }
}
