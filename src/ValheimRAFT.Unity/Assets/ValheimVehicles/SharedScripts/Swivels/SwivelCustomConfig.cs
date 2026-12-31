// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using UnityEngine;
using ValheimVehicles.SharedScripts.UI;

#endregion

namespace ValheimVehicles.SharedScripts
{
  // ReSharper disable once PartialTypeWithSinglePart
  public partial class SwivelCustomConfig : ISwivelConfig
  {
    public const SwivelMode DefaultMode = SwivelMode.Rotate;
    public const HingeAxis DefaultHingeAxes = HingeAxis.X;
    public const float DefaultMinTrackingRange = 5f;
    public const float DefaultMaxTrackingRange = 50f;
    public static readonly Vector3 DefaultMaxEuler = new(45f, 90f, 45f);
    public static readonly Vector3 DefaultMovementOffset = Vector3.zero;
    public static readonly Vector3 DefaultStartPosition = Vector3.zero;
    public static readonly Vector3 DefaultStartEuler = Vector3.zero;

    private string _swivelName = string.Empty;

    public string SwivelName
    {
      get => SwivelPoseCore.NormalizeSwivelName(_swivelName);
      set => _swivelName = SwivelPoseCore.NormalizeSwivelName(value);
    }

    public Vector3 MaxEuler
    {
      get;
      set;
    } = DefaultMaxEuler;

    public Vector3 MovementOffset
    {
      get;
      set;
    } = DefaultMovementOffset;

    public Vector3 StartPosition
    {
      get;
      set;
    } = DefaultStartPosition;

    public Vector3 StartEuler
    {
      get;
      set;
    } = DefaultStartEuler;

    public SwivelMode Mode
    {
      get;
      set;
    } = DefaultMode;

    private float _interpolationSpeed = SwivelInterpolationCore.DefaultSpeed;

    public float InterpolationSpeed
    {
      get => SwivelInterpolationCore.Normalize(_interpolationSpeed);
      set => _interpolationSpeed = SwivelInterpolationCore.Normalize(value);
    }
    public float MinTrackingRange
    {
      get;
      set;
    } = DefaultMinTrackingRange;
    public float MaxTrackingRange
    {
      get;
      set;
    } = DefaultMaxTrackingRange;
    public HingeAxis HingeAxes
    {
      get;
      set;
    } = DefaultHingeAxes;
    public MotionState MotionState
    {
      get;
      set;
    } = MotionState.AtStart;

    private SwivelActivationTrigger _activationTrigger = SwivelActivationTrigger.Manual;
    public SwivelActivationTrigger ActivationTrigger
    {
      get => SwivelStationTriggerCore.NormalizeTrigger(_activationTrigger);
      set => _activationTrigger = SwivelStationTriggerCore.NormalizeTrigger(value);
    }

    private SwivelStationDockedState _stationDockedState = SwivelStationDockedState.AtTarget;
    public SwivelStationDockedState StationDockedState
    {
      get => SwivelStationTriggerCore.NormalizeDockedState(_stationDockedState);
      set => _stationDockedState = SwivelStationTriggerCore.NormalizeDockedState(value);
    }

    private SwivelLoopMode _loopMode = SwivelLoopMode.None;
    public SwivelLoopMode LoopMode
    {
      get => SwivelLoopCore.NormalizeLoopMode(_loopMode);
      set => _loopMode = SwivelLoopCore.NormalizeLoopMode(value);
    }

    private int _maxLoops = SwivelLoopCore.DefaultMaxLoops;
    public int MaxLoops
    {
      get => SwivelLoopCore.NormalizeMaxLoops(_maxLoops);
      set => _maxLoops = SwivelLoopCore.NormalizeMaxLoops(value);
    }

    private SwivelLoopDelayMode _loopDelayMode = SwivelLoopDelayMode.Instant;
    public SwivelLoopDelayMode LoopDelayMode
    {
      get => SwivelLoopCore.NormalizeDelayMode(_loopDelayMode);
      set => _loopDelayMode = SwivelLoopCore.NormalizeDelayMode(value);
    }

    private float _loopDelaySeconds = SwivelLoopCore.DefaultDelaySeconds;
    public float LoopDelaySeconds
    {
      get => SwivelLoopCore.NormalizeDelaySeconds(_loopDelaySeconds);
      set => _loopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(value);
    }

    public void ApplyTo(ISwivelConfig component)
    {
      component.SwivelName = SwivelName;
      component.Mode = Mode;
      component.InterpolationSpeed = SwivelInterpolationCore.Normalize(InterpolationSpeed);
      component.MinTrackingRange = MinTrackingRange;
      component.MaxTrackingRange = MaxTrackingRange;
      component.HingeAxes = HingeAxes;
      component.MaxEuler = SwivelPoseCore.SanitizeVector(MaxEuler);
      component.MovementOffset = SwivelPoseCore.SanitizeVector(MovementOffset);
      component.StartPosition = SwivelPoseCore.SanitizeVector(StartPosition);
      component.StartEuler = SwivelPoseCore.SanitizeVector(StartEuler);
      component.MotionState = MotionState;
      component.ActivationTrigger = ActivationTrigger;
      component.StationDockedState = StationDockedState;
      component.LoopMode = LoopMode;
      component.MaxLoops = MaxLoops;
      component.LoopDelayMode = LoopDelayMode;
      component.LoopDelaySeconds = LoopDelaySeconds;
    }

    public void ApplyFrom(ISwivelConfig component)
    {
      SwivelName = SwivelPoseCore.NormalizeSwivelName(component.SwivelName);
      Mode = component.Mode;
      InterpolationSpeed = SwivelInterpolationCore.Normalize(component.InterpolationSpeed);
      MinTrackingRange = component.MinTrackingRange;
      MaxTrackingRange = component.MaxTrackingRange;
      HingeAxes = component.HingeAxes;
      MaxEuler = SwivelPoseCore.SanitizeVector(component.MaxEuler);
      MovementOffset = SwivelPoseCore.SanitizeVector(component.MovementOffset);
      StartPosition = SwivelPoseCore.SanitizeVector(component.StartPosition);
      StartEuler = SwivelPoseCore.SanitizeVector(component.StartEuler);
      MotionState = component.MotionState;
      ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger(component.ActivationTrigger);
      StationDockedState = SwivelStationTriggerCore.NormalizeDockedState(component.StationDockedState);
      LoopMode = SwivelLoopCore.NormalizeLoopMode(component.LoopMode);
      MaxLoops = SwivelLoopCore.NormalizeMaxLoops(component.MaxLoops);
      LoopDelayMode = SwivelLoopCore.NormalizeDelayMode(component.LoopDelayMode);
      LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(component.LoopDelaySeconds);
    }

    public static MotionState GetCompleteMotionState(MotionState current)
    {
      return current switch
      {
        MotionState.AtStart => MotionState.AtStart,
        MotionState.AtTarget => MotionState.AtTarget,
        MotionState.ToStart => MotionState.AtStart,
        MotionState.ToTarget => MotionState.AtTarget,
        _ => MotionState.AtStart
      };
    }

    public static MotionState GetNextMotionState(MotionState current)
    {
      return current switch
      {
        MotionState.AtStart => MotionState.ToTarget,
        MotionState.AtTarget => MotionState.ToStart,
        MotionState.ToStart => MotionState.ToTarget,
        MotionState.ToTarget => MotionState.ToStart,
        _ => MotionState.AtStart
      };
    }
  }
}