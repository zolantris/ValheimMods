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

  /// <summary>
  /// Reads a <see cref="StoredMechanismSwitchData"/> directly from a piece ZDO.
  /// Returns null when the ZDO is null/invalid or contains neither switch setting
  /// and <paramref name="isKnownMechanismSwitchPrefab"/> is false.
  /// </summary>
  public static StoredMechanismSwitchData? FromZdo(ZDO? zdo, bool isKnownMechanismSwitchPrefab = false)
  {
    if (zdo == null || !zdo.IsValid()) return null;

    var rawAction = zdo.GetString(VehicleZdoVars.ToggleSwitchAction, string.Empty);
    var targetSwivelId = zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId, 0);

    if (!isKnownMechanismSwitchPrefab &&
        string.IsNullOrEmpty(rawAction) &&
        targetSwivelId == 0)
    {
      return null;
    }

    return new StoredMechanismSwitchData
    {
      SelectedAction = ParseAction(rawAction, MechanismAction.None),
      TargetSwivelPersistentId = targetSwivelId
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

    var hasLoadedSync = mechanismSwitch.prefabConfigSync != null && mechanismSwitch.prefabConfigSync.HasInitLoaded;
    var selectedAction = hasLoadedSync
      ? mechanismSwitch.SelectedAction
      : (!string.IsNullOrEmpty(zdoAction)
        ? ParseAction(zdoAction, mechanismSwitch.SelectedAction)
        : mechanismSwitch.SelectedAction);

    var targetSwivelId = mechanismSwitch.TargetSwivelId != 0
      ? mechanismSwitch.TargetSwivelId
      : (hasLoadedSync && mechanismSwitch.prefabConfigSync != null && mechanismSwitch.prefabConfigSync.Config.TargetSwivelId != 0
        ? mechanismSwitch.prefabConfigSync.Config.TargetSwivelId
        : zdoTargetId);

    return new StoredMechanismSwitchData
    {
      SelectedAction = selectedAction,
      TargetSwivelPersistentId = targetSwivelId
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

      var targetSwivelId = piece.MechanismSwitchData.TargetSwivelPersistentId;
      if (targetSwivelId == 0 || !swivelsById.TryGetValue(targetSwivelId, out var swivelConfig))
      {
        continue;
      }

      var switchId = piece.PersistentId ?? 0;
      if (switchId == 0) continue;

      swivelConfig.ConnectedMechanismSwitchIds ??= new List<int>();
      if (!swivelConfig.ConnectedMechanismSwitchIds.Contains(switchId))
      {
        swivelConfig.ConnectedMechanismSwitchIds.Add(switchId);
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
        if (switchOldId != 0 && !map.ContainsKey(switchOldId))
        {
          map[switchOldId] = swivelOldId;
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
    var action = switchData != null ? switchData.SelectedAction : MechanismAction.None;
    var savedTargetSwivelId = switchData != null ? switchData.TargetSwivelPersistentId : 0;

    if (savedTargetSwivelId == 0 &&
        switchOldPersistentId != 0 &&
        switchToSwivelReverseIndex != null &&
        switchToSwivelReverseIndex.TryGetValue(switchOldPersistentId, out var reverseTargetId))
    {
      savedTargetSwivelId = reverseTargetId;
    }

    if (savedTargetSwivelId == 0 || oldToNewPersistentIdMap == null || oldToNewPersistentIdMap.Count == 0)
    {
      return (action, 0);
    }

    if (oldToNewPersistentIdMap.TryGetValue(savedTargetSwivelId, out var remappedId) && remappedId != 0)
    {
      return (action, remappedId);
    }

    return (action, 0);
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
    if (mechanismSwitch == null) return false;

    var config = new MechanismSwitchCustomConfig
    {
      SelectedAction = selectedAction,
      TargetSwivelId = remappedTargetSwivelId,
      TargetSwivel = resolvedSwivel
    };

    if (mechanismSwitch.prefabConfigSync != null)
    {
      mechanismSwitch.prefabConfigSync.Config.SelectedAction = selectedAction;
      mechanismSwitch.prefabConfigSync.Config.TargetSwivelId = remappedTargetSwivelId;
      mechanismSwitch.prefabConfigSync.Config.TargetSwivel = resolvedSwivel;
    }

    mechanismSwitch.SelectedAction = selectedAction;
    mechanismSwitch.TargetSwivelId = remappedTargetSwivelId;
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
    if (pendingSwitchRestores == null || pendingSwitchRestores.Count == 0) return 0;

    var restored = 0;
    for (var i = 0; i < pendingSwitchRestores.Count; i++)
    {
      var (mechanismSwitch, switchData, oldSwitchId) = pendingSwitchRestores[i];
      if (mechanismSwitch == null) continue;

      var (selectedAction, remappedSwivelId) = RemapConnection(
        switchData,
        oldSwitchId,
        oldToNewPersistentIdMap,
        switchToSwivelReverseIndex);

      Component? resolvedSwivel = null;
      var savedSwivelId = switchData?.TargetSwivelPersistentId ?? 0;
      if (savedSwivelId == 0 && oldSwitchId != 0 && switchToSwivelReverseIndex != null)
      {
        switchToSwivelReverseIndex.TryGetValue(oldSwitchId, out savedSwivelId);
      }

      if (savedSwivelId != 0 &&
          instantiatedSwivelPieces != null &&
          instantiatedSwivelPieces.TryGetValue(savedSwivelId, out var swivelBridge) &&
          swivelBridge != null)
      {
        resolvedSwivel = swivelBridge as Component;
        if (remappedSwivelId == 0)
        {
          remappedSwivelId = swivelBridge.SwivelPersistentId;
        }
      }

      if (ApplyRestoredSwitchData(mechanismSwitch, selectedAction, remappedSwivelId, resolvedSwivel))
      {
        restored++;
      }
    }

    return restored;
  }
}
