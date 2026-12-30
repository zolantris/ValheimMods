// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.SharedScripts.Interfaces
{
  public interface IMechanismSwitchConfig
  {
    MechanismAction SelectedAction { get; set; }
    SwivelComponent? TargetSwivel { get; set; }
    int TargetSwivelId { get; set; }
    VehicleDockRole DockRole { get; set; }
    string TargetStationId { get; set; }
  }
}