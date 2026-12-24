using System;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Serializable Mechanism Switch configuration and swivel target link for vehicle
/// snapshots, scrap backups, and fabrication. Pure data with no Unity object references.
/// </summary>
[Serializable]
public class StoredMechanismSwitchData
{
  public MechanismAction SelectedAction = MechanismAction.CommandsHud;

  /// <summary>
  /// Saved persistent ID of the target swivel on the vehicle (0 if unconnected).
  /// Remapped to the newly spawned swivel's persistent ID when restored.
  /// </summary>
  public int TargetSwivelPersistentId;
}
