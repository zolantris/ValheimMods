using System;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Components;

/// <summary>
/// Manages the local player's recall channeling lifecycle:
/// wave-tolerant horizontal drift checks (land vs water), incoming damage cancel,
/// configurable Eitr-beam-style teleport lightning VFX that intensify just before teleport
/// (without forcing any sitting or levitation animation on the player), explicit cancel,
/// and completion callback (charge is only deducted after completion).
/// </summary>
public class VehicleRecallChannelComponent : MonoBehaviour
{
  private const int BaseRingCount = 3;
  private const int TotalRingCount = 5;
  private const int RingVertexCount = 36;
  private const int SkyBeamCount = 2;
  private const int SkyBeamVertexCount = 28;
  private const float DefaultRingRadius = 0.95f;
  private const float BreakEffectDurationSeconds = 0.22f;
  private static readonly Color HotSurgeColor = new(1.0f, 0.96f, 0.84f, 1.0f);

  /// <summary>
  /// Optional programmatic override for the teleport animation set (takes precedence over <see cref="RecallConfig.TeleportAnimationSet"/>).
  /// </summary>
  public static Func<RecallTeleportAnimationSet>? AnimationSetOverride { get; set; }

  /// <summary>
  /// Optional programmatic override for the Eitr transfer beam visual config (takes precedence over <see cref="RecallConfig.BuildTeleportBeamConfig"/>).
  /// </summary>
  public static Func<EitrTransferBeamConfig>? BeamConfigOverride { get; set; }

  private Player? _player;
  private ItemDrop.ItemData? _toolItem;
  private Vector3 _startPosition;
  private float _startHealth;
  private float _duration;
  private float _elapsed;
  private float _effectElapsed;
  private bool _isChanneling;
  private Action<Player, ItemDrop.ItemData>? _onComplete;
  private Action<RecallFailureReason>? _onCancel;

  private LineRenderer?[]? _ringRenderers;
  private LineRenderer?[]? _ringUnderwaterRenderers;
  private MaterialPropertyBlock?[]? _propBlocks;
  private readonly Vector3[] _ringBuffer = new Vector3[RingVertexCount];
  private LineRenderer?[]? _skyBeamRenderers;
  private LineRenderer?[]? _skyBeamUnderwaterRenderers;
  private MaterialPropertyBlock?[]? _skyBeamPropBlocks;
  private readonly Vector3[] _skyBeamBuffer = new Vector3[SkyBeamVertexCount];
  private Vector3 _targetWorldPosition;
  private Transform? _targetTransform;
  private Transform? _destinationTransform;
  private bool _hasTargetWorldPosition;
  private bool _isBreakEffectActive;
  private float _breakEffectElapsed;
  private Vector3 _breakCenter;
  private Vector3 _breakTargetWorldPosition;
  private bool _hasBreakTargetWorldPosition;
  private bool _isRemoteVisualOnly;
  private bool _isDestinationBeamOnly;
  private Vector3 _remoteFallbackCenter;
  private RecallTeleportAnimationSet? _remoteAnimationSetOverride;
  private Color? _remoteVfxColorOverride;
  private float? _remoteWidthScaleOverride;
  private EitrTransferBeamConfig _activeBeamConfig = EitrTransferBeamConfig.CreateRecallTeleportPreset();
  private RecallTeleportAnimationSet _activeAnimationSet = RecallTeleportAnimationSet.RisingRings;
  private bool _hasBeamMaterial;

  public bool IsChanneling => _isChanneling;
  public bool IsRemoteVisualOnly => _isRemoteVisualOnly;
  public bool IsDestinationBeamOnly => _isDestinationBeamOnly;
  public bool IsBreakEffectActive => _isBreakEffectActive;
  public bool HasTargetWorldPosition => _hasTargetWorldPosition;
  public Vector3 TargetWorldPosition => _targetTransform != null ? _targetTransform.position : _targetWorldPosition;
  public Transform? TargetTransform => _targetTransform;
  public Transform? DestinationTransform => _destinationTransform;
  public RecallTeleportAnimationSet ActiveAnimationSet => _activeAnimationSet;
  public Color ActiveBeamColor => _activeBeamConfig.Color;
  public float Elapsed => _elapsed;
  public float EffectElapsed => _effectElapsed;
  public float Duration => _duration;
  public float Progress01 => _duration > 0f ? Mathf.Clamp01(_elapsed / _duration) : 0f;
  public RecallChannelIntensityProfile CurrentIntensity => RecallSwirlVfxCore.EvaluateChannelIntensity(Progress01);

  public void BeginChannel(
    Player player,
    ItemDrop.ItemData toolItem,
    float durationSeconds,
    Action<Player, ItemDrop.ItemData> onComplete,
    Action<RecallFailureReason>? onCancel = null,
    Vector3? targetWorldPosition = null,
    Transform? targetTransform = null)
  {
    if (player == null || toolItem == null || onComplete == null) return;

    // Immediately clear any in-progress break/fade effect and destroy previous LineRenderers
    // so rapid quick-recall + cancel cycles always start with 100% fresh Unity renderers at full intensity.
    ResetBreakEffect();
    DestroyChannelVisuals();

    _isRemoteVisualOnly = false;
    _isDestinationBeamOnly = false;
    _remoteAnimationSetOverride = null;
    _remoteVfxColorOverride = null;
    _remoteWidthScaleOverride = null;
    _player = player;
    _toolItem = toolItem;
    _startPosition = player.transform.position;
    _startHealth = player.GetHealth();
    _duration = durationSeconds > 0.05f ? durationSeconds : 0.1f;
    _elapsed = 0f;
    _effectElapsed = 0f;
    _targetTransform = targetTransform;
    _destinationTransform = null;
    _hasTargetWorldPosition = targetTransform != null || targetWorldPosition.HasValue;
    _targetWorldPosition = targetTransform != null ? targetTransform.position : (targetWorldPosition ?? Vector3.zero);
    _isChanneling = true;
    _onComplete = onComplete;
    _onCancel = onCancel;

    EnsureRingRenderers();
    UpdateRingVisuals(0f);
    LoggerProvider.LogInfo(
      $"[VehicleRecallChannel] BeginChannel (remote=false, dur={_duration:0.00}s, anim={_activeAnimationSet}, hasBeamMat={_hasBeamMaterial}, hasTarget={_hasTargetWorldPosition}, liveTarget={targetTransform != null}).");
  }

  /// <summary>
  /// Plays the channeling rings and connection/sky beams on remote peers without running
  /// local damage/drift checks or firing teleport completion callbacks.
  /// Optional <paramref name="animationSetOverride"/>, <paramref name="colorOverride"/>, and
  /// <paramref name="widthScaleOverride"/> apply the recalling player's own VFX preferences.
  /// </summary>
  public void BeginRemoteChannel(
    Player? remotePlayer,
    Vector3 startPosition,
    float durationSeconds,
    Vector3? targetWorldPosition = null,
    RecallTeleportAnimationSet? animationSetOverride = null,
    Color? colorOverride = null,
    float? widthScaleOverride = null,
    Transform? targetTransform = null)
  {
    ResetBreakEffect();
    DestroyChannelVisuals();

    _isRemoteVisualOnly = true;
    _isDestinationBeamOnly = false;
    _remoteAnimationSetOverride = animationSetOverride;
    _remoteVfxColorOverride = colorOverride;
    _remoteWidthScaleOverride = widthScaleOverride;
    _player = remotePlayer;
    _toolItem = null;
    _remoteFallbackCenter = startPosition;
    _startPosition = startPosition;
    _duration = durationSeconds > 0.05f ? durationSeconds : 0.1f;
    _elapsed = 0f;
    _effectElapsed = 0f;
    _targetTransform = targetTransform;
    _destinationTransform = null;
    _hasTargetWorldPosition = targetTransform != null || targetWorldPosition.HasValue;
    _targetWorldPosition = targetTransform != null ? targetTransform.position : (targetWorldPosition ?? Vector3.zero);
    _isChanneling = true;
    _onComplete = null;
    _onCancel = null;

    EnsureRingRenderers();
    UpdateRingVisuals(0f);
    LoggerProvider.LogInfo(
      $"[VehicleRecallChannel] BeginRemoteChannel (hasPlayer={remotePlayer != null}, dur={_duration:0.00}s, anim={_activeAnimationSet}, hasBeamMat={_hasBeamMaterial}, hasTarget={_hasTargetWorldPosition}, liveTarget={targetTransform != null}).");
  }

  /// <summary>
  /// Plays the incoming sky recall beam at the recall zone/beacon for remote peers who are
  /// near the destination while the recalling player is far away. The beam arcs up into the sky
  /// toward the distant point the player is recalling from.
  /// </summary>
  public void BeginRemoteDestinationBeam(
    Vector3 destinationPosition,
    Vector3 remotePlayerOrigin,
    float durationSeconds,
    RecallTeleportAnimationSet? animationSetOverride = null,
    Color? colorOverride = null,
    float? widthScaleOverride = null,
    Transform? destinationTransform = null)
  {
    ResetBreakEffect();
    DestroyChannelVisuals();

    _isRemoteVisualOnly = true;
    _isDestinationBeamOnly = true;
    _remoteAnimationSetOverride = animationSetOverride;
    _remoteVfxColorOverride = colorOverride;
    _remoteWidthScaleOverride = widthScaleOverride;
    _player = null;
    _toolItem = null;
    _destinationTransform = destinationTransform;
    _targetTransform = null;
    _remoteFallbackCenter = destinationTransform != null ? destinationTransform.position : destinationPosition;
    _startPosition = _remoteFallbackCenter;
    _duration = durationSeconds > 0.05f ? durationSeconds : 0.1f;
    _elapsed = 0f;
    _effectElapsed = 0f;
    _hasTargetWorldPosition = true;
    _targetWorldPosition = remotePlayerOrigin;
    _isChanneling = true;
    _onComplete = null;
    _onCancel = null;

    EnsureRingRenderers();
    UpdateRingVisuals(0f);

    var nearestBeacon = destinationTransform != null
      ? destinationTransform
      : VehicleRecallBeaconComponent.FindNearestBeaconTransform(_remoteFallbackCenter, 5.0f);
    if (nearestBeacon != null)
    {
      var beaconComp = nearestBeacon.GetComponent<VehicleRecallBeaconComponent>();
      if (beaconComp != null)
      {
        beaconComp.TriggerTeleportPulse(_duration, _activeBeamConfig.Color);
      }
    }

    LoggerProvider.LogInfo(
      $"[VehicleRecallChannel] BeginRemoteDestinationBeam (dur={_duration:0.00}s, anim={_activeAnimationSet}, hasBeamMat={_hasBeamMaterial}, liveDest={destinationTransform != null}).");
  }

  public void StopRemoteChannel(bool playBreakEffect)
  {
    if (!_isChanneling)
    {
      if (!playBreakEffect && _isBreakEffectActive)
      {
        ResetBreakEffect();
        StopChannelVisuals();
        ClearCallbacks();
      }

      return;
    }
    LoggerProvider.LogInfo(
      $"[VehicleRecallChannel] StopRemoteChannel (playBreak={playBreakEffect}, elapsed={_elapsed:0.00}/{_duration:0.00}s).");
    var breakCenter = GetActiveCenter();
    var hadTarget = _hasTargetWorldPosition;
    var breakTarget = GetActiveTargetPosition();
    _isChanneling = false;
    _isRemoteVisualOnly = false;

    if (playBreakEffect)
    {
      StartBreakEffect(breakCenter, hadTarget, breakTarget);
    }
    else
    {
      ResetBreakEffect();
      StopChannelVisuals();
    }

    ClearCallbacks();
  }

  private Vector3 GetActiveCenter()
  {
    if (_isDestinationBeamOnly && _destinationTransform != null)
    {
      return _destinationTransform.position;
    }

    return _player != null
      ? _player.transform.position
      : (_isRemoteVisualOnly ? _remoteFallbackCenter : _startPosition);
  }

  private Vector3 GetActiveTargetPosition()
  {
    return _targetTransform != null ? _targetTransform.position : _targetWorldPosition;
  }

  public void StopChannelImmediate()
  {
    _isChanneling = false;
    _isRemoteVisualOnly = false;
    _isDestinationBeamOnly = false;
    _remoteAnimationSetOverride = null;
    _remoteVfxColorOverride = null;
    _remoteWidthScaleOverride = null;
    ResetBreakEffect();
    DestroyChannelVisuals();
    ClearCallbacks();
  }

  public void CancelChannel(RecallFailureReason reason = RecallFailureReason.CancelledByPlayer)
  {
    if (!_isChanneling) return;
    var breakCenter = GetActiveCenter();
    var hadTarget = _hasTargetWorldPosition;
    var breakTarget = GetActiveTargetPosition();
    LoggerProvider.LogInfo(
      $"[VehicleRecallChannel] CancelChannel (reason={reason}, elapsed={_elapsed:0.00}/{_duration:0.00}s).");
    _isChanneling = false;
    _isRemoteVisualOnly = false;
    StartBreakEffect(breakCenter, hadTarget, breakTarget);
    var callback = _onCancel;
    ClearCallbacks();
    callback?.Invoke(reason);
  }

  internal void Step(float deltaTime)
  {
    var safeDt = deltaTime > 0f ? deltaTime : 0f;

    if (!_isChanneling)
    {
      if (_isBreakEffectActive)
      {
        StepBreakEffect(safeDt);
      }

      return;
    }

    if (_isRemoteVisualOnly)
    {
      _elapsed += safeDt;
      var remoteProfile = RecallSwirlVfxCore.EvaluateChannelIntensity(Progress01);
      _effectElapsed += safeDt * remoteProfile.SpeedScale;
      UpdateRingVisuals(_effectElapsed);

      if (_elapsed >= _duration)
      {
        _isChanneling = false;
        _isRemoteVisualOnly = false;
        ResetBreakEffect();
        StopChannelVisuals();
        ClearCallbacks();
      }

      return;
    }

    if (_player == null || _toolItem == null || _player.IsDead())
    {
      CancelChannel(RecallFailureReason.CancelledByPlayer);
      return;
    }

    var cancelOnDamage = RecallConfig.CancelChannelOnDamage != null ? RecallConfig.CancelChannelOnDamage.Value : true;
    if (cancelOnDamage && !_player.InGodMode())
    {
      var currentHealth = _player.GetHealth();
      if (currentHealth < _startHealth - 0.01f)
      {
        LoggerProvider.LogInfo($"[VehicleRecallChannel] Recall cancelled due to health drop (start={_startHealth:0.000}, current={currentHealth:0.000}, elapsed={_elapsed:0.00}s).");
        CancelChannel(RecallFailureReason.CancelledByDamage);
        return;
      }
    }

    var delta = _player.transform.position - _startPosition;
    var horizontalDrift = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
    var maxLandDrift = RecallConfig.MaxChannelDriftLandMeters != null ? RecallConfig.MaxChannelDriftLandMeters.Value : 1.0f;
    var maxWaterDrift = RecallConfig.MaxChannelDriftWaterMeters != null ? RecallConfig.MaxChannelDriftWaterMeters.Value : 2.5f;

    if (RecallValidationCore.ExceedsDriftTolerance(horizontalDrift, _player.IsSwimming(), maxLandDrift, maxWaterDrift))
    {
      CancelChannel(RecallFailureReason.CancelledByMovement);
      return;
    }

    _elapsed += safeDt;
    var profile = RecallSwirlVfxCore.EvaluateChannelIntensity(Progress01);
    _effectElapsed += safeDt * profile.SpeedScale;
    UpdateRingVisuals(_effectElapsed);

    if (_elapsed >= _duration)
    {
      var complete = _onComplete;
      var player = _player;
      var item = _toolItem;
      _isChanneling = false;
      ResetBreakEffect();
      StopChannelVisuals();
      ClearCallbacks();
      complete?.Invoke(player, item);
    }
  }

  private void Update()
  {
    Step(Time.deltaTime);
  }

  private void OnDisable()
  {
    _isChanneling = false;
    ResetBreakEffect();
    StopChannelVisuals();
    ClearCallbacks();
  }

  private void OnDestroy()
  {
    _isChanneling = false;
    ResetBreakEffect();
    DestroyChannelVisuals();
    ClearCallbacks();
  }

  private RecallTeleportAnimationSet ResolveAnimationSet()
  {
    if (_remoteAnimationSetOverride.HasValue)
    {
      return _remoteAnimationSetOverride.Value;
    }

    return AnimationSetOverride != null
      ? AnimationSetOverride()
      : RecallConfig.GetTeleportAnimationSet();
  }

  private EitrTransferBeamConfig ResolveBeamConfig()
  {
    EitrTransferBeamConfig cfg;
    if (_remoteVfxColorOverride.HasValue || _remoteWidthScaleOverride.HasValue)
    {
      cfg = EitrTransferBeamConfig.CreateRecallTeleportPreset();
      if (_remoteVfxColorOverride.HasValue)
      {
        cfg.Color = _remoteVfxColorOverride.Value;
      }

      if (_remoteWidthScaleOverride.HasValue)
      {
        var widthScale = Mathf.Clamp(_remoteWidthScaleOverride.Value, 0.2f, 3.0f);
        cfg.StartWidth *= widthScale;
        cfg.EndWidth *= widthScale;
      }
    }
    else
    {
      cfg = BeamConfigOverride != null
        ? BeamConfigOverride()
        : RecallConfig.BuildTeleportBeamConfig();
    }

    if (cfg == null)
    {
      cfg = EitrTransferBeamConfig.CreateRecallTeleportPreset();
    }

    cfg.Sanitize();
    return cfg;
  }

  private void EnsureRingRenderers()
  {
    _activeAnimationSet = ResolveAnimationSet();
    _activeBeamConfig = ResolveBeamConfig();

    if (_activeAnimationSet == RecallTeleportAnimationSet.None && !_isDestinationBeamOnly)
    {
      StopChannelVisuals();
      return;
    }

    if (_ringRenderers == null)
    {
      _ringRenderers = new LineRenderer?[TotalRingCount];
    }

    if (_propBlocks == null)
    {
      _propBlocks = new MaterialPropertyBlock?[TotalRingCount];
    }

    var mat = RecallTransferVfxPool.ResolveBeamMaterial(out _hasBeamMaterial);

    _activeBeamConfig.GetWidthProfile(out var startW, out var midW, out var endW);

    var isLoop = _activeAnimationSet == RecallTeleportAnimationSet.RisingRings ||
                 _activeAnimationSet == RecallTeleportAnimationSet.OrbitalSwirl;
    var currentWidthMultiplier = RecallSwirlVfxCore.EvaluateChannelIntensity(Progress01).WidthMultiplier;
    var activeCenter = GetActiveCenter();

    for (var i = 0; i < TotalRingCount; i++)
    {
      var lr = _ringRenderers[i];
      if (lr == null)
      {
        var go = new GameObject($"ValheimVehicles_RecallChannelRing_{i}");
        go.transform.position = activeCenter;
        DontDestroyOnLoad(go);
        lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.View;
        lr.numCornerVertices = 2;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = RingVertexCount;
        _ringRenderers[i] = lr;
      }

      if (lr.gameObject != null && !lr.gameObject.activeSelf)
      {
        lr.gameObject.SetActive(true);
      }

      lr.positionCount = RingVertexCount;
      lr.loop = isLoop;
      lr.textureMode = LineTextureMode.Stretch;
      lr.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
      lr.widthCurve = new AnimationCurve(
        new Keyframe(0f, startW),
        new Keyframe(0.5f, midW),
        new Keyframe(1f, endW));
      lr.widthMultiplier = currentWidthMultiplier;
      lr.startColor = Color.white;
      lr.endColor = Color.white;
      if (mat != null)
      {
        lr.sharedMaterial = mat;
      }

      lr.enabled = i < BaseRingCount;
      _ringUnderwaterRenderers ??= new LineRenderer?[TotalRingCount];
      EitrTransferBeamController.EnsureUnderwaterPassLine(lr, ref _ringUnderwaterRenderers[i]);
      EitrTransferBeamController.SyncUnderwaterPass(lr, _ringUnderwaterRenderers[i], null, syncPositions: false);
    }

    if (_skyBeamRenderers == null)
    {
      _skyBeamRenderers = new LineRenderer?[SkyBeamCount];
    }

    if (_skyBeamPropBlocks == null)
    {
      _skyBeamPropBlocks = new MaterialPropertyBlock?[SkyBeamCount];
    }

    for (var i = 0; i < SkyBeamCount; i++)
    {
      var lr = _skyBeamRenderers[i];
      if (lr == null)
      {
        var go = new GameObject($"ValheimVehicles_RecallChannelSkyBeam_{i}");
        go.transform.position = activeCenter;
        DontDestroyOnLoad(go);
        lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.View;
        lr.numCornerVertices = 2;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = SkyBeamVertexCount;
        _skyBeamRenderers[i] = lr;
      }

      if (lr.gameObject != null && !lr.gameObject.activeSelf)
      {
        lr.gameObject.SetActive(true);
      }

      lr.positionCount = SkyBeamVertexCount;
      lr.loop = false;
      lr.textureMode = LineTextureMode.Stretch;
      lr.sortingOrder = RecallTransferVfxPool.TeleportVfxSortingOrder;
      lr.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
      lr.widthMultiplier = RecallTransferVfxPool.SkyTeleportBeamWidth;
      lr.startColor = Color.white;
      lr.endColor = Color.white;
      if (mat != null)
      {
        lr.sharedMaterial = mat;
      }

      lr.enabled = _hasTargetWorldPosition && (!_isDestinationBeamOnly || i == 0);
      _skyBeamUnderwaterRenderers ??= new LineRenderer?[SkyBeamCount];
      EitrTransferBeamController.EnsureUnderwaterPassLine(lr, ref _skyBeamUnderwaterRenderers[i]);
      EitrTransferBeamController.SyncUnderwaterPass(lr, _skyBeamUnderwaterRenderers[i], null, syncPositions: false);
    }
  }

  /// <summary>
  /// Reconciles all channeling/break LineRenderers with the current component state.
  /// If a channel is already in progress, rebuilds any missing/disabled renderers and
  /// immediately resumes rendering at the current midway progress without restarting the timer.
  /// </summary>
  public void SyncVisualsToCurrentState()
  {
    if (_isChanneling)
    {
      EnsureRingRenderers();
      UpdateRingVisuals(_effectElapsed);
      return;
    }

    if (_isBreakEffectActive)
    {
      UpdateBreakEffectVisuals(Mathf.Clamp01(_breakEffectElapsed / BreakEffectDurationSeconds));
      return;
    }

    StopChannelVisuals();
  }

  private bool NeedsRendererRebuild()
  {
    if (_ringRenderers == null || _ringRenderers.Length < TotalRingCount) return true;
    for (var i = 0; i < _ringRenderers.Length; i++)
    {
      if (_ringRenderers[i] == null) return true;
    }

    if (_hasTargetWorldPosition)
    {
      if (_skyBeamRenderers == null || _skyBeamRenderers.Length < SkyBeamCount) return true;
      for (var i = 0; i < _skyBeamRenderers.Length; i++)
      {
        if (_skyBeamRenderers[i] == null) return true;
      }
    }

    return false;
  }

  private void UpdateRingVisuals(float effectElapsedSeconds)
  {
    if (_activeAnimationSet == RecallTeleportAnimationSet.None && !_isDestinationBeamOnly)
    {
      StopChannelVisuals();
      return;
    }

    if (!_isRemoteVisualOnly && _player == null) return;
    if (NeedsRendererRebuild())
    {
      EnsureRingRenderers();
    }

    if (_ringRenderers == null) return;

    var center = GetActiveCenter();
    var progress01 = Progress01;
    var profile = RecallSwirlVfxCore.EvaluateChannelIntensity(progress01);
    var baseColor = _activeBeamConfig.Color;
    var escalatedColor = Color.Lerp(baseColor, HotSurgeColor, profile.HotCoreBlend);
    escalatedColor.a = baseColor.a;

    var pathLength = _activeAnimationSet == RecallTeleportAnimationSet.RisingRings ||
                     _activeAnimationSet == RecallTeleportAnimationSet.OrbitalSwirl
      ? 2f * Mathf.PI * DefaultRingRadius * profile.RadiusScale
      : 3.5f;
    var tilesX = Mathf.Max(0.5f, pathLength * _activeBeamConfig.TextureTilingPerMeter);

    for (var i = 0; i < _ringRenderers.Length; i++)
    {
      var lr = _ringRenderers[i];
      if (lr == null) continue;

      if (_isDestinationBeamOnly)
      {
        lr.enabled = false;
        continue;
      }

      var isSurgeStrand = i >= BaseRingCount;
      var strandVisibility = isSurgeStrand ? profile.SurgeStrandAlpha : 1f;
      if (strandVisibility <= 0.001f)
      {
        lr.enabled = false;
        continue;
      }

      var phaseOffset = isSurgeStrand
        ? ((i - BaseRingCount) + 0.25f) / BaseRingCount
        : (i + 0.5f) / BaseRingCount;

      var count = RecallSwirlVfxCore.FillTeleportAnimationVertices(
        _activeAnimationSet,
        _ringBuffer,
        center,
        radius: DefaultRingRadius,
        elapsedSeconds: effectElapsedSeconds,
        progress01: progress01,
        strandPhaseOffset01: phaseOffset,
        out var alpha,
        out var isLoop);

      if (count <= 0)
      {
        lr.enabled = false;
        if (_ringUnderwaterRenderers != null && _ringUnderwaterRenderers[i] != null)
        {
          _ringUnderwaterRenderers[i]!.enabled = false;
        }
        continue;
      }

      lr.enabled = true;
      lr.loop = isLoop;
      lr.positionCount = count;
      lr.widthMultiplier = isSurgeStrand
        ? profile.WidthMultiplier * (0.75f + 0.25f * strandVisibility)
        : profile.WidthMultiplier;
      lr.SetPositions(_ringBuffer);
      if (_ringUnderwaterRenderers != null && _ringUnderwaterRenderers[i] != null)
      {
        var uw = _ringUnderwaterRenderers[i]!;
        uw.enabled = true;
        uw.loop = isLoop;
        uw.positionCount = count;
        uw.widthMultiplier = lr.widthMultiplier;
        uw.SetPositions(_ringBuffer);
      }

      var tinted = escalatedColor;
      tinted.a = Mathf.Clamp01(escalatedColor.a * alpha * strandVisibility);

      if (_hasBeamMaterial)
      {
        var pb = _propBlocks != null ? _propBlocks[i] : null;
        if (pb == null)
        {
          pb = new MaterialPropertyBlock();
          if (_propBlocks != null) _propBlocks[i] = pb;
        }

        ApplyBeamShaderProperties(lr, pb, tinted, tilesX, isLoop ? 0f : 0.06f, profile, progress01);
      }
      else
      {
        lr.startColor = tinted;
        lr.endColor = tinted;
      }
    }

    UpdateSkyBeamVisuals(effectElapsedSeconds, progress01, profile, escalatedColor);
  }

  private void UpdateSkyBeamVisuals(
    float effectElapsedSeconds,
    float progress01,
    in RecallChannelIntensityProfile profile,
    Color escalatedColor)
  {
    if (_skyBeamRenderers == null || (!_isRemoteVisualOnly && _player == null)) return;
    if (!_hasTargetWorldPosition)
    {
      for (var i = 0; i < _skyBeamRenderers.Length; i++)
      {
        var lr = _skyBeamRenderers[i];
        if (lr != null) lr.enabled = false;
      }

      return;
    }

    var origin = GetActiveCenter() + Vector3.up * (_isDestinationBeamOnly ? 1.35f : 1.1f);
    var activeTargetPos = GetActiveTargetPosition();
    var useDirectBeam = !_isDestinationBeamOnly &&
                        RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, activeTargetPos);
    var directTargetEnd = activeTargetPos + Vector3.up * 1.35f;
    var beamLength = useDirectBeam
      ? Mathf.Max(0.5f, Vector3.Distance(origin, directTargetEnd))
      : RecallSwirlVfxCore.DefaultSkyBeamHeight;
    var edgeFade = useDirectBeam ? 0.04f : 0.08f;

    // Match the exact single-bolt visual of the arrival SkyTeleportBeam (RecallTransferVfxPool).
    var arrivalFade = _isDestinationBeamOnly
      ? RecallSwirlVfxCore.ComputeFadeAlpha(_elapsed, _duration, fadeInSeconds: 0.15f, fadeOutSeconds: 0.65f)
      : 1f;
    var baseColor = _activeBeamConfig.Color;
    var tinted = _isDestinationBeamOnly ? baseColor : escalatedColor;
    tinted.a = Mathf.Clamp01(baseColor.a * arrivalFade);

    for (var i = 0; i < _skyBeamRenderers.Length; i++)
    {
      var lr = _skyBeamRenderers[i];
      if (lr == null) continue;

      if (_isDestinationBeamOnly && i > 0)
      {
        lr.enabled = false;
        continue;
      }

      var count = useDirectBeam
        ? RecallSwirlVfxCore.FillDirectBeamVertices(
            _skyBeamBuffer,
            origin,
            directTargetEnd,
            effectElapsedSeconds,
            phaseOffset01: (float)i / SkyBeamCount,
            jitterScale: RecallTransferVfxPool.SkyTeleportBeamJitterScale)
        : RecallSwirlVfxCore.FillSkyBeamVertices(
            _skyBeamBuffer,
            origin,
            activeTargetPos,
            effectElapsedSeconds,
            phaseOffset01: _isDestinationBeamOnly ? 0f : (float)i / SkyBeamCount,
            jitterScale: RecallTransferVfxPool.SkyTeleportBeamJitterScale);

      if (count <= 0)
      {
        lr.enabled = false;
        continue;
      }

      lr.enabled = true;
      lr.loop = false;
      lr.positionCount = count;
      lr.widthMultiplier = RecallTransferVfxPool.SkyTeleportBeamWidth;
      lr.SetPositions(_skyBeamBuffer);
      if (_skyBeamUnderwaterRenderers != null && _skyBeamUnderwaterRenderers[i] != null)
      {
        var uw = _skyBeamUnderwaterRenderers[i]!;
        uw.enabled = true;
        uw.loop = false;
        uw.positionCount = count;
        uw.widthMultiplier = lr.widthMultiplier;
        uw.SetPositions(_skyBeamBuffer);
      }

      if (_hasBeamMaterial)
      {
        var pb = _skyBeamPropBlocks != null ? _skyBeamPropBlocks[i] : null;
        if (pb == null)
        {
          pb = new MaterialPropertyBlock();
          if (_skyBeamPropBlocks != null) _skyBeamPropBlocks[i] = pb;
        }

        RecallTransferVfxPool.ApplySkyBeamMaterialProperties(lr, pb, _activeBeamConfig, tinted, beamLength, edgeFade);
        if (_skyBeamUnderwaterRenderers != null && _skyBeamUnderwaterRenderers[i] != null)
        {
          EitrTransferBeamController.SyncUnderwaterPass(lr, _skyBeamUnderwaterRenderers[i], pb, syncPositions: false);
        }
      }
      else
      {
        lr.startColor = tinted;
        lr.endColor = tinted;
      }
    }
  }

  private void ApplyBeamShaderProperties(
    LineRenderer lr,
    MaterialPropertyBlock pb,
    Color color,
    float tilesX,
    float edgeFade,
    in RecallChannelIntensityProfile profile,
    float progress01)
  {
    // Keep _ScrollSpeed, _PulseSpeed, and _PulseIntensity constant per channel:
    // S_EitrTransferBeam multiplies speed uniforms by _Time.y, so mutating them per frame
    // causes large phase jumps / strobing. Vertical UV scrolling must stay 0 so the clamped
    // lightning mask texture never drifts into its pure-black top/bottom borders. Escalate
    // smoothly via width, glow intensity, opacity, core warmth, and ring count instead.
    pb.SetColor(EitrTransferBeamController.ColorShaderId, color);
    pb.SetVector(
      EitrTransferBeamController.ScrollSpeedShaderId,
      new Vector4(_activeBeamConfig.ScrollSpeed.x, 0f, 0f, 0f));
    pb.SetFloat(EitrTransferBeamController.IntensityShaderId, Mathf.Min(10f, _activeBeamConfig.Intensity * profile.IntensityMultiplier));
    pb.SetFloat(EitrTransferBeamController.ContrastShaderId, _activeBeamConfig.Contrast);
    pb.SetFloat(EitrTransferBeamController.PulseSpeedShaderId, _activeBeamConfig.PulseSpeed);
    pb.SetFloat(EitrTransferBeamController.PulseWidthShaderId, _activeBeamConfig.PulseWidth);
    pb.SetFloat(EitrTransferBeamController.PulseIntensityShaderId, _activeBeamConfig.PulseIntensity);
    pb.SetFloat(EitrTransferBeamController.EdgeFadeShaderId, edgeFade);
    pb.SetFloat(EitrTransferBeamController.RadialSoftnessShaderId, _activeBeamConfig.RadialSoftness);
    pb.SetFloat(EitrTransferBeamController.CoreOpacityShaderId, Mathf.Clamp01(_activeBeamConfig.CoreOpacity * (0.95f + 0.05f * progress01)));
    pb.SetVector(EitrTransferBeamController.MainTexStShaderId, new Vector4(tilesX, 1f, 0f, 0f));

    lr.SetPropertyBlock(pb);
    lr.startColor = Color.white;
    lr.endColor = Color.white;
    SyncChannelUnderwaterProperties(lr, pb);
  }

  private void StartBreakEffect(Vector3 center, bool hasTarget, Vector3 targetPos)
  {
    _activeBeamConfig = ResolveBeamConfig();
    _isBreakEffectActive = true;
    _breakEffectElapsed = 0f;
    _breakCenter = center;
    _hasBreakTargetWorldPosition = hasTarget;
    _breakTargetWorldPosition = targetPos;
    UpdateBreakEffectVisuals(0f);
  }

  private void ResetBreakEffect()
  {
    _isBreakEffectActive = false;
    _breakEffectElapsed = 0f;
    _breakCenter = Vector3.zero;
    _hasBreakTargetWorldPosition = false;
    _breakTargetWorldPosition = Vector3.zero;
  }

  private void StepBreakEffect(float deltaTime)
  {
    _breakEffectElapsed += deltaTime;
    if (_breakEffectElapsed >= BreakEffectDurationSeconds)
    {
      ResetBreakEffect();
      StopChannelVisuals();
      return;
    }

    // If the player moves far away from the break origin, reset immediately.
    var localPlayer = Player.m_localPlayer;
    if (localPlayer != null)
    {
      var distSqr = (localPlayer.transform.position - _breakCenter).sqrMagnitude;
      var maxDist = RecallConstants.DefaultVfxBroadcastRadius;
      if (distSqr > maxDist * maxDist)
      {
        ResetBreakEffect();
        StopChannelVisuals();
        return;
      }
    }

    UpdateBreakEffectVisuals(_breakEffectElapsed / BreakEffectDurationSeconds);
  }

  private void UpdateBreakEffectVisuals(float t01)
  {
    if (_activeAnimationSet == RecallTeleportAnimationSet.None && !_isDestinationBeamOnly)
    {
      StopChannelVisuals();
      return;
    }

    var fadeOut = Mathf.Clamp01(1f - t01);
    var expand = 1f + t01 * 0.55f;
    var jitter = 1.6f + t01 * 2.2f;
    var baseColor = _activeBeamConfig.Color;
    var breakColor = baseColor;
    breakColor.a = Mathf.Clamp01(baseColor.a * fadeOut);
    var breakProfile = new RecallChannelIntensityProfile(
      widthMultiplier: Mathf.Max(0.55f, 1.35f * fadeOut),
      intensityMultiplier: 1.8f * fadeOut + 0.4f,
      pulseSpeedMultiplier: 1.0f,
      pulseIntensityMultiplier: 1.0f,
      alphaMultiplier: fadeOut,
      hotCoreBlend: 0f,
      speedScale: 1.0f,
      jitterScale: jitter,
      radiusScale: expand,
      surgeStrandAlpha: fadeOut);

    if (_ringRenderers != null && !_isDestinationBeamOnly)
    {
      var tilesX = Mathf.Max(0.5f, 2f * Mathf.PI * DefaultRingRadius * expand * _activeBeamConfig.TextureTilingPerMeter);
      for (var i = 0; i < _ringRenderers.Length; i++)
      {
        var lr = _ringRenderers[i];
        if (lr == null) continue;
        var phaseOffset = i >= BaseRingCount
          ? ((i - BaseRingCount) + 0.5f) / BaseRingCount
          : (float)i / BaseRingCount;
        var count = RecallSwirlVfxCore.FillTeleportAnimationVertices(
          _activeAnimationSet,
          _ringBuffer,
          _breakCenter,
          radius: DefaultRingRadius * expand,
          elapsedSeconds: _effectElapsed + _breakEffectElapsed * 4.5f,
          progress01: 1f,
          strandPhaseOffset01: phaseOffset,
          out var alpha,
          out var isLoop);
        if (count <= 0)
        {
          lr.enabled = false;
          continue;
        }

        lr.enabled = true;
        lr.loop = isLoop;
        lr.positionCount = count;
        lr.widthMultiplier = breakProfile.WidthMultiplier;
        lr.SetPositions(_ringBuffer);

        var tinted = breakColor;
        tinted.a = Mathf.Clamp01(breakColor.a * Mathf.Max(0.2f, alpha));
        if (_hasBeamMaterial)
        {
          var pb = _propBlocks != null ? _propBlocks[i] : null;
          if (pb == null)
          {
            pb = new MaterialPropertyBlock();
            if (_propBlocks != null) _propBlocks[i] = pb;
          }

          ApplyBeamShaderProperties(lr, pb, tinted, tilesX, isLoop ? 0f : 0.06f, breakProfile, 1f);
        }
        else
        {
          lr.startColor = tinted;
          lr.endColor = tinted;
        }
      }
    }

    if (_skyBeamRenderers != null)
    {
      if (!_hasBreakTargetWorldPosition)
      {
        for (var i = 0; i < _skyBeamRenderers.Length; i++)
        {
          var lr = _skyBeamRenderers[i];
          if (lr != null) lr.enabled = false;
        }

        return;
      }

      var origin = _breakCenter + Vector3.up * (_isDestinationBeamOnly ? 1.35f : 1.1f);
      var useDirectBeam = !_isDestinationBeamOnly &&
                          RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, _breakTargetWorldPosition);
      var directTargetEnd = _breakTargetWorldPosition + Vector3.up * 1.35f;
      var skyTilesX = Mathf.Max(
        1.0f,
        (useDirectBeam ? Mathf.Max(1.0f, Vector3.Distance(origin, directTargetEnd)) : RecallSwirlVfxCore.DefaultSkyBeamHeight) *
        _activeBeamConfig.TextureTilingPerMeter * 0.5f);
      for (var i = 0; i < _skyBeamRenderers.Length; i++)
      {
        var lr = _skyBeamRenderers[i];
        if (lr == null) continue;
        var count = useDirectBeam
          ? RecallSwirlVfxCore.FillDirectBeamVertices(
              _skyBeamBuffer,
              origin,
              directTargetEnd,
              _effectElapsed + _breakEffectElapsed * 5.0f,
              phaseOffset01: (float)i / SkyBeamCount,
              jitterScale: jitter)
          : RecallSwirlVfxCore.FillSkyBeamVertices(
              _skyBeamBuffer,
              origin,
              _breakTargetWorldPosition,
              _effectElapsed + _breakEffectElapsed * 5.0f,
              phaseOffset01: (float)i / SkyBeamCount,
              jitterScale: jitter);
        if (count <= 0)
        {
          lr.enabled = false;
          continue;
        }

        lr.enabled = true;
        lr.loop = false;
        lr.positionCount = count;
        lr.widthMultiplier = breakProfile.WidthMultiplier * (i == 0 ? 1.15f : 0.65f);
        lr.SetPositions(_skyBeamBuffer);

        if (_hasBeamMaterial)
        {
          var pb = _skyBeamPropBlocks != null ? _skyBeamPropBlocks[i] : null;
          if (pb == null)
          {
            pb = new MaterialPropertyBlock();
            if (_skyBeamPropBlocks != null) _skyBeamPropBlocks[i] = pb;
          }

          ApplyBeamShaderProperties(lr, pb, breakColor, skyTilesX, useDirectBeam ? 0.04f : 0.08f, breakProfile, 1f);
        }
        else
        {
          lr.startColor = breakColor;
          lr.endColor = breakColor;
        }
      }
    }
  }

  private void StopChannelVisuals()
  {
    DestroyChannelVisuals();
  }

  private void DestroyChannelVisuals()
  {
    if (_ringUnderwaterRenderers != null)
    {
      for (var i = 0; i < _ringUnderwaterRenderers.Length; i++)
      {
        var uw = _ringUnderwaterRenderers[i];
        if (uw != null)
        {
          uw.enabled = false;
          if (_hasBeamMaterial)
          {
            uw.SetPropertyBlock(null);
          }
        }
      }
    }

    _ringUnderwaterRenderers = null;

    if (_ringRenderers != null)
    {
      for (var i = 0; i < _ringRenderers.Length; i++)
      {
        var lr = _ringRenderers[i];
        if (lr != null)
        {
          lr.enabled = false;
          if (_hasBeamMaterial)
          {
            lr.SetPropertyBlock(null);
          }

          lr.startColor = Color.white;
          lr.endColor = Color.white;
          if (lr.gameObject != null)
          {
            Destroy(lr.gameObject);
          }
        }
      }

      _ringRenderers = null;
    }

    _propBlocks = null;

    if (_skyBeamUnderwaterRenderers != null)
    {
      for (var i = 0; i < _skyBeamUnderwaterRenderers.Length; i++)
      {
        var uw = _skyBeamUnderwaterRenderers[i];
        if (uw != null)
        {
          uw.enabled = false;
          if (_hasBeamMaterial)
          {
            uw.SetPropertyBlock(null);
          }
        }
      }
    }

    _skyBeamUnderwaterRenderers = null;

    if (_skyBeamRenderers != null)
    {
      for (var i = 0; i < _skyBeamRenderers.Length; i++)
      {
        var lr = _skyBeamRenderers[i];
        if (lr != null)
        {
          lr.enabled = false;
          if (_hasBeamMaterial)
          {
            lr.SetPropertyBlock(null);
          }

          lr.startColor = Color.white;
          lr.endColor = Color.white;
          if (lr.gameObject != null)
          {
            Destroy(lr.gameObject);
          }
        }
      }

      _skyBeamRenderers = null;
    }

    _skyBeamPropBlocks = null;
  }

  private void SyncChannelUnderwaterProperties(LineRenderer source, MaterialPropertyBlock pb)
  {
    if (_ringRenderers != null && _ringUnderwaterRenderers != null)
    {
      for (var i = 0; i < _ringRenderers.Length && i < _ringUnderwaterRenderers.Length; i++)
      {
        if (_ringRenderers[i] == source && _ringUnderwaterRenderers[i] != null)
        {
          EitrTransferBeamController.SyncUnderwaterPass(source, _ringUnderwaterRenderers[i], pb, syncPositions: false);
          return;
        }
      }
    }
  }

  private void ClearCallbacks()
  {
    _onComplete = null;
    _onCancel = null;
    _player = null;
    _toolItem = null;
    _targetTransform = null;
    _destinationTransform = null;
    _hasTargetWorldPosition = false;
    _targetWorldPosition = Vector3.zero;
  }
}
