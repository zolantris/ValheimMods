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
    get => SwivelBlueprintNormalization.NormalizeSwivelName(_swivelName);
    set => _swivelName = SwivelBlueprintNormalization.NormalizeSwivelName(value);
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
  } = new(SwivelBlueprintNormalization.DefaultMaxEuler);

  public SerializableVector3 MovementOffset
  {
    get;
    set;
  } = new(SwivelBlueprintNormalization.DefaultMovementOffset);

  public SerializableVector3 StartPosition
  {
    get;
    set;
  } = new(SwivelBlueprintNormalization.DefaultStartPosition);

  public SerializableVector3 StartEuler
  {
    get;
    set;
  } = new(SwivelBlueprintNormalization.DefaultStartEuler);

  public SwivelMode Mode
  {
    get;
    set;
  } = SwivelBlueprintNormalization.DefaultMode;

  private float _interpolationSpeed = SwivelBlueprintNormalization.DefaultInterpolationSpeed;

  public float InterpolationSpeed
  {
    get => SwivelBlueprintNormalization.NormalizeInterpolationSpeed(_interpolationSpeed);
    set => _interpolationSpeed = SwivelBlueprintNormalization.NormalizeInterpolationSpeed(value);
  }

  public HingeAxis HingeAxes
  {
    get;
    set;
  } = SwivelBlueprintNormalization.DefaultHingeAxes;

  private SwivelActivationTrigger _activationTrigger = SwivelActivationTrigger.Manual;
  public SwivelActivationTrigger ActivationTrigger
  {
    get => SwivelBlueprintNormalization.NormalizeActivationTrigger(_activationTrigger);
    set => _activationTrigger = SwivelBlueprintNormalization.NormalizeActivationTrigger(value);
  }

  private SwivelStationDockedState _stationDockedState = SwivelStationDockedState.AtTarget;
  public SwivelStationDockedState StationDockedState
  {
    get => SwivelBlueprintNormalization.NormalizeStationDockedState(_stationDockedState);
    set => _stationDockedState = SwivelBlueprintNormalization.NormalizeStationDockedState(value);
  }

  private SwivelLoopMode _loopMode = SwivelLoopMode.None;
  public SwivelLoopMode LoopMode
  {
    get => SwivelBlueprintNormalization.NormalizeLoopMode(_loopMode);
    set => _loopMode = SwivelBlueprintNormalization.NormalizeLoopMode(value);
  }

  private int _maxLoops = SwivelBlueprintNormalization.DefaultMaxLoops;
  public int MaxLoops
  {
    get => SwivelBlueprintNormalization.NormalizeMaxLoops(_maxLoops);
    set => _maxLoops = SwivelBlueprintNormalization.NormalizeMaxLoops(value);
  }

  private SwivelLoopDelayMode _loopDelayMode = SwivelLoopDelayMode.Instant;
  public SwivelLoopDelayMode LoopDelayMode
  {
    get => SwivelBlueprintNormalization.NormalizeLoopDelayMode(_loopDelayMode);
    set => _loopDelayMode = SwivelBlueprintNormalization.NormalizeLoopDelayMode(value);
  }

  private float _loopDelaySeconds = SwivelBlueprintNormalization.DefaultLoopDelaySeconds;
  public float LoopDelaySeconds
  {
    get => SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(_loopDelaySeconds);
    set => _loopDelaySeconds = SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(value);
  }
}
