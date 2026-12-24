// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Controls what triggers automatic activation on a swivel.
  /// </summary>
  public enum SwivelActivationTrigger
  {
    Manual = 0,
    VehicleStationDock = 1
  }

  /// <summary>
  /// Controls which swivel endpoint corresponds to the docked condition at a Vehicle Station.
  /// </summary>
  public enum SwivelStationDockedState
  {
    /// <summary>
    /// Arriving/docking at a station drives the swivel to Target (or starts looping);
    /// exiting drives it back to Start.
    /// </summary>
    AtTarget = 0,

    /// <summary>
    /// Arriving/docking at a station drives the swivel to Start;
    /// exiting drives it to Target (or starts looping).
    /// </summary>
    AtStart = 1
  }

  /// <summary>
  /// Mutually exclusive loop configuration for a swivel.
  /// </summary>
  public enum SwivelLoopMode
  {
    None = 0,
    Infinite = 1,
    MaxLoops = 2
  }

  /// <summary>
  /// Mutually exclusive turnaround pause behavior between loop legs.
  /// </summary>
  public enum SwivelLoopDelayMode
  {
    Instant = 0,
    Delayed = 1
  }
}
