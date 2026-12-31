// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils.Power;
using ValheimVehicles.SharedScripts.UI;
using Zolantris.ModUtils;

#endregion

namespace ValheimVehicles.SharedScripts
{
  public class SwivelComponent : MonoBehaviour, ISwivelConfig, ISwivelParentMarker
  {
    public enum HingeDirection
    {
      Forward,
      Backward
    }

    public const string SNAPPOINT_TAG = "snappoint";
    public const string AnimatedContainerName = "animated";

    private const float positionThreshold = 0.01f;
    private const float angleThreshold = 0.01f;

    private const float angleEpsilon = 0.5f; // degrees
    private const float positionEpsilon = 0.001f; // degrees

    public static float RotationInterpolateSpeedMultiplier = 3f;
    public static float MovementInterpolationSpeedMultiplier = 0.2f;

    [Description("Swivel Energy Settings")]
    public static float SwivelEnergyDrain = 0.01f;
    public static bool IsPoweredSwivel = false;

    public static List<SwivelComponent> Instances = new();
    public static float UpdateInterval = 0.01f;
    public static bool CanRunSwivelDuringFixedUpdate = true;
    public static bool CanRunSwivelDuringUpdate = true;

    public static bool CanAllClientsSync = true;
    public static bool ShouldSkipClientOnlyUpdate = true;
    public static bool ShouldSyncClientOnlyUpdate = false;

    public static float ParentVelocityThreshold = 0.3f;

    [Header("Swivel General Settings")]
    [SerializeField] public string swivelName = string.Empty;
    [SerializeField] public SwivelMode mode = SwivelCustomConfig.DefaultMode;

    [Description("per swivel this will be a shared transform. It is not meant to be mutated only observed.")]
    [SerializeField] public Transform windDirectionTransform;

    [SerializeField] private float interpolationSpeed = SwivelInterpolationCore.DefaultSpeed;
    [SerializeField] public Transform animatedTransform;
    [SerializeField] public MotionState currentMotionState = MotionState.AtStart;

    [Header("Enemy Tracking Settings")]
    [SerializeField] public float minTrackingRange = SwivelCustomConfig.DefaultMinTrackingRange;
    [SerializeField] public float maxTrackingRange = SwivelCustomConfig.DefaultMaxTrackingRange;
    [SerializeField] internal GameObject nearestTarget;

    [Header("Rotation Mode Settings")]
    [SerializeField] public HingeAxis hingeAxes = SwivelCustomConfig.DefaultHingeAxes;
    [SerializeField] public HingeDirection xHingeDirection = HingeDirection.Forward;
    [SerializeField] public HingeDirection yHingeDirection = HingeDirection.Forward;
    [SerializeField] public HingeDirection zHingeDirection = HingeDirection.Forward;
    [SerializeField] public Vector3 maxRotationEuler = SwivelCustomConfig.DefaultMaxEuler;
    [SerializeField] public Vector3 startRotationEuler = SwivelCustomConfig.DefaultStartEuler;

    [Header("Movement Mode Settings")]
    [SerializeField] public Vector3 movementOffset = SwivelCustomConfig.DefaultMovementOffset;
    [SerializeField] public bool useWorldPosition;

    [Header("Activation & Loop Settings")]
    [SerializeField] public SwivelActivationTrigger activationTrigger = SwivelActivationTrigger.Manual;
    [SerializeField] public SwivelStationDockedState stationDockedState = SwivelStationDockedState.AtTarget;
    [SerializeField] public SwivelLoopMode loopMode = SwivelLoopMode.None;
    [SerializeField] public int maxLoops = SwivelLoopCore.DefaultMaxLoops;
    [SerializeField] public SwivelLoopDelayMode loopDelayMode = SwivelLoopDelayMode.Instant;
    [SerializeField] public float loopDelaySeconds = SwivelLoopCore.DefaultDelaySeconds;

    [Description("Piece container containing all children to be rotated or moved.")]
    public Transform piecesContainer;

    [Description("Shown until an object is connected to the swivel.")]
    public Transform connectorContainer;

    public Transform directionDebuggerArrow;

    public IPowerConsumerHandle? swivelPowerConsumer;

    [Description("This speed is computed with the base interpolation value to get a final interpolation.")]
    public float computedInterpolationSpeed = SwivelInterpolationCore.DefaultSpeed;

    public Vector3 startLocalPosition;
    public Quaternion startRotation;
    public Vector3 targetMovementPosition;
    public Quaternion targetRotation;

    public float currentMovementLerp;

    // Update debouncing logic
    public float _lastUpdatedMotionTime;
    public float _lastUpdateTime;
    public float lastDeltaTime;
    public bool _IsReady = true;
    public Vector3 _motionFromLocalPos;
    public Vector3 _motionToLocalPos;
    public Quaternion _motionFromLocalRot;
    public Quaternion _motionToLocalRot;
    public float _motionFromProgress;
    public float _motionToProgress;

    private bool _didMoveDuringUpdate;
    protected bool _hasArrivedAtDestination = false;

    // authoratative updates
    protected bool _isAuthoritativeMotionActive;
    protected float _motionDuration;
    protected Vector3 _motionFromPosition;
    protected Quaternion _motionFromRotation;
    internal float _motionLerp; // Always between 0 (AtStart) and 1 (AtTarget)
    protected double _motionStartTime;
    protected Vector3 _motionToPosition;
    protected Quaternion _motionToRotation;
    internal float _nextUpdate;
    private Rigidbody animatedRigidbody;
    private Vector3 frozenLocalPos;
    private Quaternion frozenLocalRot;
    private bool hasParentRigidbody;

    private Vector3 hingeEndEuler;
    private float hingeLerpProgress;
    private bool isFrozen;
    public Action? onMovementReachedTarget;
    public Action? onMovementReturned;
    public Action? onRotationReachedTarget;
    public Action? onRotationReturned;
    private Rigidbody? parentRigidbody;
    private Transform snappoint;

    public HingeAxis HingeAxes => hingeAxes;
    public Vector3 MaxEuler => maxRotationEuler;

    public virtual int SwivelPersistentId { get; set; }

    public virtual void Awake()
    {
      snappoint = transform.Find(SNAPPOINT_TAG);

      animatedTransform = transform.Find(AnimatedContainerName);
      if (!animatedTransform)
        throw new MissingComponentException("Missing animated container");

      piecesContainer = animatedTransform.Find("piece_container");
      directionDebuggerArrow = piecesContainer?.Find("direction_debugger_arrow");
      connectorContainer = transform.Find("connector_container");

      if (startLocalPosition == Vector3.zero && startRotationEuler == Vector3.zero)
      {
        SetLocalStartValues(animatedTransform.localPosition, animatedTransform.localRotation);
      }
      else
      {
        SetLocalStartValues(
          SwivelPoseCore.GetStartLocalPosition(startLocalPosition),
          SwivelPoseCore.GetStartLocalRotation(startRotationEuler));
      }
      animatedRigidbody = animatedTransform.GetComponent<Rigidbody>();
      if (!animatedRigidbody)
        animatedRigidbody = animatedTransform.gameObject.AddComponent<Rigidbody>();

      animatedRigidbody.isKinematic = true;
      animatedRigidbody.interpolation = RigidbodyInterpolation.Interpolate;

      interpolationSpeed = SwivelInterpolationCore.Normalize(interpolationSpeed);
      computedInterpolationSpeed = Mathf.Clamp(
        interpolationSpeed * (Mode == SwivelMode.Move ? MovementInterpolationSpeedMultiplier : RotationInterpolateSpeedMultiplier),
        SwivelInterpolationCore.MinSpeed,
        200f);

      InitPowerConsumer();

      if (!Instances.Contains(this))
      {
        Instances.Add(this);
      }
    }

    public virtual void Start()
    {
      GuardSwivelValues();
      SetInterpolationSpeed(interpolationSpeed);
    }

    private void OnValidate()
    {
      swivelName = SwivelPoseCore.NormalizeSwivelName(swivelName);
      interpolationSpeed = SwivelInterpolationCore.Normalize(interpolationSpeed);
      startLocalPosition = SwivelPoseCore.GetStartLocalPosition(startLocalPosition);
      startRotationEuler = SwivelPoseCore.SanitizeVector(startRotationEuler);
      startRotation = SwivelPoseCore.GetStartLocalRotation(startRotationEuler);
      activationTrigger = SwivelStationTriggerCore.NormalizeTrigger(activationTrigger);
      stationDockedState = SwivelStationTriggerCore.NormalizeDockedState(stationDockedState);
      loopMode = SwivelLoopCore.NormalizeLoopMode(loopMode);
      maxLoops = SwivelLoopCore.NormalizeMaxLoops(maxLoops);
      loopDelayMode = SwivelLoopCore.NormalizeDelayMode(loopDelayMode);
      loopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(loopDelaySeconds);
    }

    public virtual void Update()
    {
      if (CanRunSwivelDuringUpdate)
      {
        SwivelUpdate();
      }
    }

    public virtual void FixedUpdate()
    {
      if (CanRunSwivelDuringFixedUpdate)
      {
        SwivelUpdate();
      }
    }

    protected virtual void OnDestroy()
    {
      Instances.Remove(this);
    }

    public virtual void OnTransformParentChanged()
    {
      if (transform.root != transform)
      {
        parentRigidbody = transform.GetComponentInParent<Rigidbody>();
        hasParentRigidbody = parentRigidbody != null;
      }
      else
      {
        parentRigidbody = null;
        hasParentRigidbody = false;
      }

      SetLocalStartValues(
        SwivelPoseCore.GetStartLocalPosition(startLocalPosition),
        SwivelPoseCore.GetStartLocalRotation(startRotationEuler));

      GuardSwivelValues();
    }

    public void SetLocalStartValues(Vector3 pos, Quaternion rot)
    {
      startLocalPosition = SwivelPoseCore.GetStartLocalPosition(pos);
      startRotation = rot;
    }

    public void ApplyRestPose()
    {
      if (!animatedTransform) return;

      if (currentMotionState == MotionState.AtTarget)
      {
        _motionLerp = 1f;
        if (mode == SwivelMode.Move)
        {
          animatedTransform.localPosition = SwivelPoseCore.GetTargetLocalPosition(startLocalPosition, movementOffset);
          animatedTransform.localRotation = startRotation;
        }
        else if (mode == SwivelMode.Rotate)
        {
          animatedTransform.localPosition = startLocalPosition;
          animatedTransform.localRotation = CalculateRotationTarget(1f);
        }
        else if (mode == SwivelMode.RotateAndMove)
        {
          animatedTransform.localPosition = SwivelPoseCore.GetTargetLocalPosition(startLocalPosition, movementOffset);
          animatedTransform.localRotation = CalculateRotationTarget(1f);
        }
        else
        {
          GuardSwivelValues();
        }
        return;
      }

      if (currentMotionState == MotionState.AtStart)
      {
        _motionLerp = 0f;
        animatedTransform.localPosition = startLocalPosition;
        animatedTransform.localRotation = startRotation;
      }
    }

    /// <summary>
    /// This guards against desyncs in rotation and movement from initialization and updates.
    /// </summary>
    public void GuardSwivelValues()
    {
      if (!animatedTransform) return;
      if (MotionState is MotionState.AtTarget)
      {
        if (Mode is SwivelMode.Move)
        {
          if (animatedTransform.localRotation != startRotation)
          {
            animatedTransform.localRotation = startRotation;
          }
        }

        if (Mode is SwivelMode.Rotate)
        {
          if (animatedTransform.localPosition != startLocalPosition)
          {
            animatedTransform.localPosition = startLocalPosition;
          }
        }
        return;
      }

      if (MotionState is MotionState.AtStart)
      {
        if (animatedTransform.localPosition != startLocalPosition)
        {
          animatedTransform.localPosition = startLocalPosition;
        }
        if (animatedTransform.localRotation != startRotation)
        {
          animatedTransform.localRotation = startRotation;
        }
      }
    }

    public virtual void Request_NextMotionState() {}

    protected virtual Vector3 GetCurrentTargetPosition()
    {
      return currentMotionState == MotionState.ToTarget
        ? startLocalPosition + movementOffset
        : startLocalPosition;
    }

    protected virtual Quaternion GetCurrentTargetRotation()
    {
      return SwivelPoseCore.UsesRotate(mode)
        ? CalculateRotationTarget(currentMotionState is MotionState.ToTarget or MotionState.AtTarget ? 1f : 0f)
        : startRotation;
    }

    /// <summary>
    /// - allow other checks to run if calling on the same frame.
    /// - decreases frame sync time if parent rigidbody exists and is moving fast.
    /// </summary>
    public bool CanUpdate()
    {
      if (!_IsReady) return false;
      if (Mathf.Approximately(_lastUpdateTime, Time.time)) return true;

      try
      {
        if (parentRigidbody && parentRigidbody!.linearVelocity.magnitude > ParentVelocityThreshold)
        {
          CanRunSwivelDuringUpdate = true;
          return true;
        }
      }
      catch (Exception e)
      {
        LoggerProvider.LogError($"Error while accessing rigidbody {e}");
        hasParentRigidbody = false;
        parentRigidbody = null;
      }

      CanRunSwivelDuringUpdate = false;
      if (Time.time < _nextUpdate) return false;
      _lastUpdateTime = _nextUpdate;
      _nextUpdate = Time.time + UpdateInterval;
      _lastUpdateTime = Time.time; // for comparison, if we run a check that hits this during same update.
      lastDeltaTime = _nextUpdate - _lastUpdateTime;
      return true;
    }


    protected void ApplyAnimatedLocalPose(Vector3 localPos, Quaternion localRot)
    {
      if (animatedRigidbody)
      {
        var newPosition = transform.TransformPoint(localPos);
        animatedRigidbody.Move(newPosition, transform.rotation * localRot);
      }
      else
      {
        LoggerProvider.LogWarning("[Swivel] animatedRigidbody missing, falling back to transform.");
        animatedTransform.localPosition = localPos;
        animatedTransform.localRotation = localRot;
      }
    }

    // Interpolates between two states (can be called by both bridge and base logic)
    protected void InterpolateAndMove(float t, Vector3 fromPos, Vector3 toPos, Quaternion fromRot, Quaternion toRot)
    {
      var pos = Vector3.Lerp(fromPos, toPos, t);
      var rot = Quaternion.Slerp(fromRot, toRot, t);
      ApplyAnimatedLocalPose(pos, rot);
    }

    public static float ComputeMotionDuration(SwivelCustomConfig config, MotionState direction)
    {
      return SwivelPoseCore.ComputeMotionDuration(config, direction);
    }

    public virtual double GetSyncedTime()
    {
      return Time.time;
    }

    public virtual float GetDeltaTime()
    {
      var now = GetSyncedTime();
      return Mathf.Clamp01((float)((now - _motionStartTime) / _motionDuration));
    }

    /// <summary>
    /// Setting Transforms per update causes conflicts with children calls for Move. This will only update for a single frame to avoid nested rigidbody conflicts.
    /// </summary>
    public void SetPositionIfNotNear(ref Transform targetTransform, Vector3 expectedPosition)
    {
      if ((targetTransform.localPosition - expectedPosition).sqrMagnitude > positionEpsilon * positionEpsilon)
      {
        // may need to use .Move/MovePosition
        targetTransform.localPosition = expectedPosition;
      }
    }

    /// <summary>
    /// Setting Transforms per update causes conflicts with children calls for Move. This will only update for a single frame to avoid nested rigidbody conflicts.
    /// </summary>
    public void SetRotationIfNotNear(ref Transform targetTransform, Quaternion expectedRotation)
    {
      if (Quaternion.Angle(targetTransform.localRotation, expectedRotation) > angleEpsilon)
      {
        // may need to use .Move/MoveRotation
        targetTransform.localRotation = expectedRotation;
      }
    }

    public virtual void SwivelRotateUpdate()
    {
      var t = GetDeltaTime();

      if (_isAuthoritativeMotionActive)
      {
        // Parametric progress sweep guarantees return rotation unwinds along the exact
        // opposite direction and never shortcuts across the shortest quaternion arc.
        var progress = SwivelPoseCore.EvaluateProgress(_motionFromProgress, _motionToProgress, t);
        _motionLerp = progress;
        var targetRot = CalculateRotationTarget(progress);
        ApplyAnimatedLocalPose(startLocalPosition, targetRot);
        return;
      }

      if (currentMotionState == MotionState.AtTarget)
      {
        _motionLerp = 1f;
        SetRotationIfNotNear(ref animatedTransform, CalculateRotationTarget(1f));
      }
      else if (currentMotionState == MotionState.AtStart)
      {
        _motionLerp = 0f;
        SetRotationIfNotNear(ref animatedTransform, CalculateRotationTarget(0f));
      }

      // on frozen should call this.
      GuardSwivelValues();
    }

    public virtual void SwivelMoveUpdate()
    {
      var t = GetDeltaTime();

      if (_isAuthoritativeMotionActive)
      {
        _motionLerp = SwivelPoseCore.EvaluateProgress(_motionFromProgress, _motionToProgress, t);
        InterpolateAndMove(t, _motionFromLocalPos, _motionToLocalPos, startRotation, startRotation);
        return;
      }

      if (currentMotionState == MotionState.AtTarget)
      {
        _motionLerp = 1f;
        SetPositionIfNotNear(ref animatedTransform, SwivelPoseCore.GetTargetLocalPosition(startLocalPosition, movementOffset));
      }
      else if (currentMotionState == MotionState.AtStart)
      {
        _motionLerp = 0f;
        SetPositionIfNotNear(ref animatedTransform, startLocalPosition);
      }

      // on frozen should call this.
      GuardSwivelValues();
    }

    public virtual void SwivelRotateAndMoveUpdate()
    {
      var t = GetDeltaTime();

      if (_isAuthoritativeMotionActive)
      {
        var progress = SwivelPoseCore.EvaluateProgress(_motionFromProgress, _motionToProgress, t);
        _motionLerp = progress;
        var targetPos = Vector3.Lerp(_motionFromLocalPos, _motionToLocalPos, t);
        var targetRot = CalculateRotationTarget(progress);
        ApplyAnimatedLocalPose(targetPos, targetRot);
        return;
      }

      if (currentMotionState == MotionState.AtTarget)
      {
        _motionLerp = 1f;
        SetPositionIfNotNear(ref animatedTransform, SwivelPoseCore.GetTargetLocalPosition(startLocalPosition, movementOffset));
        SetRotationIfNotNear(ref animatedTransform, CalculateRotationTarget(1f));
      }
      else if (currentMotionState == MotionState.AtStart)
      {
        _motionLerp = 0f;
        SetPositionIfNotNear(ref animatedTransform, startLocalPosition);
        SetRotationIfNotNear(ref animatedTransform, CalculateRotationTarget(0f));
      }

      GuardSwivelValues();
    }

    public virtual void SwivelTargetWindUpdate()
    {
      targetRotation = CalculateTargetWindDirectionRotation();
      animatedRigidbody.Move(transform.TransformPoint(startLocalPosition), transform.rotation * targetRotation);
      _didMoveDuringUpdate = true;
    }

    public virtual void SwivelTargetEnemyUpdate()
    {
      targetRotation = CalculateTargetNearestEnemyRotation();
      animatedRigidbody.Move(transform.TransformPoint(startLocalPosition), transform.rotation * targetRotation);
      _didMoveDuringUpdate = true;
    }

    public virtual void SwivelUpdate()
    {
      if (!animatedRigidbody || !animatedTransform.parent || !piecesContainer) return;

      _didMoveDuringUpdate = false;
      switch (mode)
      {
        case SwivelMode.Rotate:
          SwivelRotateUpdate();
          break;

        case SwivelMode.Move:
          SwivelMoveUpdate();
          break;
        case SwivelMode.RotateAndMove:
          SwivelRotateAndMoveUpdate();
          break;
        case SwivelMode.TargetWind:
          SwivelTargetWindUpdate();
          break;
#if DEBUG
        case SwivelMode.TargetEnemy:
          SwivelTargetEnemyUpdate();
          break;
#endif
        default:
          LoggerProvider.LogWarning($"SwivelMode {mode} not implemented");
          break;
      }
    }

    public virtual void InitPowerConsumer()
    {
      if (!PowerServiceRegistry.Current.IsPowerSystemActive)
      {
        swivelPowerConsumer = null;
        return;
      }

      if (swivelPowerConsumer == null)
      {
        swivelPowerConsumer = PowerConsumerHookRegistry.AttachConsumer(gameObject);
        if (swivelPowerConsumer != null)
        {
          UpdatePowerConsumer();
          UpdateBasePowerConsumption();
        }
      }
    }

    public void SetTrackingRange(float min, float max)
    {
      MinTrackingRange = min;
      MaxTrackingRange = max;
    }

    public Quaternion CalculateRotationTarget(float lerp)
    {
      return SwivelPoseCore.EvaluateRotation(
        startRotationEuler,
        hingeAxes,
        maxRotationEuler,
        lerp,
        xHingeDirection,
        yHingeDirection,
        zHingeDirection);
    }

    private Quaternion CalculateTargetNearestEnemyRotation()
    {
      if (!nearestTarget || !piecesContainer) return animatedTransform.localRotation;
      var toTarget = nearestTarget.transform.position - piecesContainer.position;
      if (toTarget.magnitude is < 5f or > 50f) return animatedTransform.localRotation;
      var flat = new Vector3(toTarget.x, toTarget.y, toTarget.z);
      if (flat.sqrMagnitude < 0.001f) return animatedTransform.localRotation;
      return QuaternionExtensions.LookRotationSafe(flat.normalized, Vector3.up);
    }

    private static float NormalizeAngle(float angle)
    {
      angle %= 360f;
      return angle > 180f ? angle - 360f : angle;
    }

    public virtual Quaternion CalculateTargetWindDirectionRotation()
    {
      if (!windDirectionTransform) return Quaternion.identity;
      // todo this logic might not be accurate. (for flat wind check)
      // Ensure direction is valid
      var windPosition = windDirectionTransform.position;
      var flatWind = new Vector3(windPosition.x, 0f, windPosition.z).normalized;
      if (flatWind.sqrMagnitude < 0.001f)
        return animatedTransform.localRotation;

      // Calculate target look rotation
      var target = QuaternionExtensions.LookRotationSafe(flatWind, Vector3.up);
      var current = animatedTransform.localRotation;

      // Lerp toward wind direction using movementLerpSpeed
      var next = Quaternion.Slerp(current, target, computedInterpolationSpeed * Time.fixedDeltaTime);

      // Clamp Y (yaw) rotation
      var euler = next.eulerAngles;
      var clampedY = Mathf.Clamp(
        NormalizeAngle(euler.y),
        -maxRotationEuler.y,
        maxRotationEuler.y
      );

      return Quaternion.Euler(0f, clampedY, 0f);
    }

    public static PowerIntensityLevel GetPowerIntensityLevelFromLerp(float lerp)
    {
      if (lerp <= 25f)
      {
        return PowerIntensityLevel.Low;
      }
      if (lerp > 25f && lerp < 50f)
      {
        return PowerIntensityLevel.Medium;
      }
      return PowerIntensityLevel.High;
    }

    public virtual void UpdateBasePowerConsumption()
    {
      if (!PowerServiceRegistry.Current.IsPowerSystemActive || !IsPoweredSwivel || swivelPowerConsumer == null) return;
      swivelPowerConsumer.SetPowerIntensity((int)GetPowerIntensityLevelFromLerp(_motionLerp));
    }

    public void DeactivatePowerConsumer()
    {
      if (PowerServiceRegistry.Current.IsPowerSystemActive && IsPoweredSwivel && swivelPowerConsumer != null)
      {
        swivelPowerConsumer.SetDemandState(false);
      }
    }

    public void ActivatePowerConsumer()
    {
      if (PowerServiceRegistry.Current.IsPowerSystemActive && IsPoweredSwivel && swivelPowerConsumer != null)
      {
        swivelPowerConsumer.SetDemandState(true);
      }
    }

    public virtual void UpdatePowerConsumer()
    {
      if (!PowerServiceRegistry.Current.IsPowerSystemActive || !IsPoweredSwivel) return;
      if (swivelPowerConsumer == null)
      {
        InitPowerConsumer();
        return;
      }

      if (SwivelPoseCore.SupportsMotion(mode))
      {
        if (currentMotionState == MotionState.ToStart || currentMotionState == MotionState.ToTarget)
        {
          ActivatePowerConsumer();
        }
        else
        {
          DeactivatePowerConsumer();
        }
      }
    }

    public void SetRotationReturned()
    {
      UpdatePowerConsumer();
      onRotationReturned?.Invoke();
    }

    public void SetRotationReachedTarget()
    {
      UpdatePowerConsumer();
      onRotationReachedTarget?.Invoke();
    }

    public void SetMoveReturned()
    {
      UpdatePowerConsumer();
      onMovementReturned?.Invoke();
    }

    public void SetMoveReachedTarget()
    {
      UpdatePowerConsumer();
      onMovementReachedTarget?.Invoke();
    }

    public void SetMode(SwivelMode newMode)
    {
      mode = newMode;
      SetInterpolationSpeed(interpolationSpeed);
    }
    public void SetSwivelName(string? name)
    {
      swivelName = SwivelPoseCore.NormalizeSwivelName(name);
    }
    public void SetHingeAxes(HingeAxis axes)
    {
      hingeAxes = axes;
    }
    public void SetMaxEuler(Vector3 maxEuler)
    {
      maxRotationEuler = SwivelPoseCore.SanitizeVector(maxEuler);
    }
    public void SetMovementOffset(Vector3 offset)
    {
      movementOffset = SwivelPoseCore.SanitizeVector(offset);
    }
    public void SetStartPosition(Vector3 pos)
    {
      startLocalPosition = SwivelPoseCore.GetStartLocalPosition(pos);
      if (!_isAuthoritativeMotionActive)
      {
        ApplyRestPose();
      }
    }
    public void SetStartEuler(Vector3 euler)
    {
      startRotationEuler = SwivelPoseCore.SanitizeVector(euler);
      startRotation = SwivelPoseCore.GetStartLocalRotation(startRotationEuler);
      if (!_isAuthoritativeMotionActive)
      {
        ApplyRestPose();
      }
    }
    public void SetActivationTrigger(SwivelActivationTrigger trigger)
    {
      activationTrigger = SwivelStationTriggerCore.NormalizeTrigger(trigger);
    }
    public void SetStationDockedState(SwivelStationDockedState state)
    {
      stationDockedState = SwivelStationTriggerCore.NormalizeDockedState(state);
    }
    public void SetLoopMode(SwivelLoopMode mode)
    {
      loopMode = SwivelLoopCore.NormalizeLoopMode(mode);
    }
    public void SetMaxLoops(int loops)
    {
      maxLoops = SwivelLoopCore.NormalizeMaxLoops(loops);
    }
    public void SetLoopDelayMode(SwivelLoopDelayMode delayMode)
    {
      loopDelayMode = SwivelLoopCore.NormalizeDelayMode(delayMode);
    }
    public void SetLoopDelaySeconds(float seconds)
    {
      loopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(seconds);
    }
    public void SetInterpolationSpeed(float speed)
    {
      interpolationSpeed = SwivelInterpolationCore.Normalize(speed);
      computedInterpolationSpeed = Mathf.Clamp(
        interpolationSpeed * (Mode == SwivelMode.Move ? MovementInterpolationSpeedMultiplier : RotationInterpolateSpeedMultiplier),
        SwivelInterpolationCore.MinSpeed,
        200f);
      UpdateBasePowerConsumption();
      UpdatePowerConsumer();
    }

    /// <summary>
    /// Must always be above this value otherwise the swivel could repeatedly fire the previous motion state as it is near that point..
    /// </summary>
    /// <returns></returns>
    public bool CanUpdateMotionState()
    {
      return Mathf.Abs(_lastUpdateTime - _lastUpdatedMotionTime) > 0.5f;
    }

    /// <summary>
    /// Integration will override this to prevent it from being called directly if not the owner.
    /// </summary>
    /// <param name="state"></param>
    public virtual void SetMotionState(MotionState state)
    {
      _lastUpdatedMotionTime = Time.time;
      currentMotionState = state;
      UpdatePowerConsumer();
    }

    #region ISwivelConfig

    public float InterpolationSpeed
    {
      get => SwivelInterpolationCore.Normalize(interpolationSpeed);
      set => SetInterpolationSpeed(value);
    }

    public float MinTrackingRange
    {
      get => minTrackingRange;
      set => minTrackingRange = value;
    }

    public float MaxTrackingRange
    {
      get => maxTrackingRange;
      set => maxTrackingRange = value;
    }

    HingeAxis ISwivelConfig.HingeAxes
    {
      get => hingeAxes;
      set => SetHingeAxes(value);
    }

    Vector3 ISwivelConfig.MaxEuler
    {
      get => maxRotationEuler;
      set => SetMaxEuler(value);
    }

    public Vector3 MovementOffset
    {
      get => movementOffset;
      set => SetMovementOffset(value);
    }

    public Vector3 StartPosition
    {
      get => startLocalPosition;
      set => SetStartPosition(value);
    }

    public Vector3 StartEuler
    {
      get => startRotationEuler;
      set => SetStartEuler(value);
    }

    public SwivelActivationTrigger ActivationTrigger
    {
      get => SwivelStationTriggerCore.NormalizeTrigger(activationTrigger);
      set => SetActivationTrigger(value);
    }

    public SwivelStationDockedState StationDockedState
    {
      get => SwivelStationTriggerCore.NormalizeDockedState(stationDockedState);
      set => SetStationDockedState(value);
    }

    public SwivelLoopMode LoopMode
    {
      get => SwivelLoopCore.NormalizeLoopMode(loopMode);
      set => SetLoopMode(value);
    }

    public int MaxLoops
    {
      get => SwivelLoopCore.NormalizeMaxLoops(maxLoops);
      set => SetMaxLoops(value);
    }

    public SwivelLoopDelayMode LoopDelayMode
    {
      get => SwivelLoopCore.NormalizeDelayMode(loopDelayMode);
      set => SetLoopDelayMode(value);
    }

    public float LoopDelaySeconds
    {
      get => SwivelLoopCore.NormalizeDelaySeconds(loopDelaySeconds);
      set => SetLoopDelaySeconds(value);
    }

    public virtual MotionState MotionState
    {
      get => currentMotionState;
      set => SetMotionState(value);
    }

    public string SwivelName
    {
      get => SwivelPoseCore.NormalizeSwivelName(swivelName);
      set => SetSwivelName(value);
    }

    public SwivelMode Mode
    {
      get => mode;
      set => SetMode(value);
    }

    #endregion

  }
}