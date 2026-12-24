// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;
namespace ValheimVehicles.SharedScripts.UI
{
  public interface ISwivelConfig
  {
    public string SwivelName { get; set; }
    public SwivelMode Mode { get; set; }
    public float InterpolationSpeed { get; set; }
    public float MinTrackingRange { get; set; }
    public float MaxTrackingRange { get; set; }
    public HingeAxis HingeAxes { get; set; }
    public Vector3 MaxEuler { get; set; }
    public Vector3 MovementOffset { get; set; }
    public Vector3 StartPosition { get; set; }
    public Vector3 StartEuler { get; set; }
    public MotionState MotionState { get; set; }
    public SwivelActivationTrigger ActivationTrigger { get; set; }
    public SwivelStationDockedState StationDockedState { get; set; }
    public SwivelLoopMode LoopMode { get; set; }
    public int MaxLoops { get; set; }
    public SwivelLoopDelayMode LoopDelayMode { get; set; }
    public float LoopDelaySeconds { get; set; }
  }
}