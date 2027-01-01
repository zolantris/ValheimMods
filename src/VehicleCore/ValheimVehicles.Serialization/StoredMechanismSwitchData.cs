using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Serializable per-swivel target link for a multi-swivel Mechanism Switch snapshot.
/// </summary>
[Serializable]
public class StoredMechanismSwivelTarget
{
  public int SwivelPersistentId;
  public MechanismSwivelTargetMode TargetMode = MechanismSwivelTargetMode.StartToEnd;
}

/// <summary>
/// Serializable Mechanism Switch configuration and swivel target link(s) for vehicle
/// snapshots, scrap backups, and fabrication. Pure data with no Unity object references.
/// </summary>
[Serializable]
public class StoredMechanismSwitchData
{
  public MechanismAction SelectedAction = MechanismAction.None;

  /// <summary>
  /// Saved persistent ID of the primary target swivel on the vehicle (0 if unconnected).
  /// Kept for backward compatibility with older JSON snapshots; remapped when restored.
  /// </summary>
  public int TargetSwivelPersistentId;

  public MechanismSwivelTriggerMode SwivelTriggerMode = MechanismSwivelTriggerMode.SyncAll;

  public List<StoredMechanismSwivelTarget>? SwivelTargets;

  public bool SwivelSyncPhaseAtTarget;
}
