// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.SharedScripts.Interfaces
{
  public interface IMechanismSwitchConfig
  {
    MechanismAction SelectedAction { get; set; }
    Component? TargetSwivel { get; set; }
    int TargetSwivelId { get; set; }
    MechanismSwivelTriggerMode SwivelTriggerMode { get; set; }
    List<MechanismSwivelTargetEntry> SwivelTargets { get; set; }
    bool SwivelSyncPhaseAtTarget { get; set; }
    VehicleDockRole DockRole { get; set; }
    string TargetStationId { get; set; }
  }
}