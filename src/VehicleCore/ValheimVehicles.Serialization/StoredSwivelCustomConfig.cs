// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts;

#endregion

namespace ValheimVehicles.Serialization;

// ReSharper disable once PartialTypeWithSinglePart
[Serializable]
public class StoredSwivelCustomConfig
{
  private string _swivelName = string.Empty;

  public string SwivelName
  {
    get => SwivelPoseCore.NormalizeSwivelName(_swivelName);
    set => _swivelName = SwivelPoseCore.NormalizeSwivelName(value);
  }

  /// <summary>
  /// Saved persistent IDs of Mechanism Switches on the same vehicle that target this swivel.
  /// Used alongside <see cref="StoredMechanismSwitchData"/> during snapshot/scrap restoration.
  /// </summary>
  public List<int>? ConnectedMechanismSwitchIds
  {
    get;
    set;
  }

  public SerializableVector3 MaxEuler
  {
    get;
    set;
  } = new(SwivelCustomConfig.DefaultMaxEuler);

  public SerializableVector3 MovementOffset
  {
    get;
    set;
  } = new(SwivelCustomConfig.DefaultMovementOffset);

  public SerializableVector3 StartPosition
  {
    get;
    set;
  } = new(SwivelCustomConfig.DefaultStartPosition);

  public SerializableVector3 StartEuler
  {
    get;
    set;
  } = new(SwivelCustomConfig.DefaultStartEuler);

  public SwivelMode Mode
  {
    get;
    set;
  } = SwivelCustomConfig.DefaultMode;

  private float _interpolationSpeed = SwivelInterpolationCore.DefaultSpeed;

  public float InterpolationSpeed
  {
    get => SwivelInterpolationCore.Normalize(_interpolationSpeed);
    set => _interpolationSpeed = SwivelInterpolationCore.Normalize(value);
  }

  public HingeAxis HingeAxes
  {
    get;
    set;
  } = SwivelCustomConfig.DefaultHingeAxes;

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
}
