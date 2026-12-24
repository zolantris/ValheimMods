using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Per-character owner-side state used to estimate deck-local velocity by differentiating
/// vehicle-local position. Differentiating directly in the vehicle's frame automatically
/// cancels both linear and angular vehicle velocity—including kinematic vehicles (such as
/// RailVehicles or <c>m_localRigidbody</c>) whose <c>Rigidbody.linearVelocity</c> is zero.
/// </summary>
public struct CharacterVehicleOwnerVelocityState
{
  public int LastAnchorInstanceId;
  public Vector3 LastLocalPosition;
  public Vector3 SmoothedLocalVelocity;
  public bool HasSample;
}

/// <summary>
/// Per-character observer-side state for smoothly tracking a remote character in
/// vehicle-local space (relative to <c>VehiclePiecesContainer</c> or an onboard seat/attach
/// transform) without world-space lag or global <c>Physics.SyncTransforms()</c> flushes.
/// </summary>
public struct RemoteCharacterVehicleState
{
  public uint LastDataRevision;
  public float PacketAgeSeconds;
  public Vector3 TargetLocalPosition;
  public Quaternion TargetLocalRotation;
  public Vector3 TargetLocalVelocity;
  public Vector3 SmoothedLocalPosition;
  public Quaternion SmoothedLocalRotation;
  public bool HasPose;
  public bool SavedBodyState;
  public bool OriginalIsKinematic;
  public RigidbodyInterpolation OriginalInterpolation;
}

/// <summary>
/// Pure math and state transitions for vehicle-local character synchronization.
/// Eliminates visual jitter when viewing other players or creatures standing, walking,
/// jumping, or sitting on moving ships, land vehicles, and rail vehicles.
/// </summary>
public static class CharacterVehicleSyncCore
{
  public const float DefaultPositionSmoothRate = 18f;
  public const float DefaultRotationSmoothRate = 20f;
  public const float TeleportSnapDistance = 5.0f;
  public const float MaxLocalExtrapolationSeconds = 0.12f;
  public const float MaxLocalExtrapolationDistance = 0.75f;
  public const float MaxPacketAgeSeconds = 2.0f;
  public const float MaxOwnerLocalSpeed = 25f;
  public const float OwnerVelocityBlendFactor = 0.35f;
  public const float OwnerMaxSampleDeltaTime = 0.5f;
  private const float StationaryLocalDeltaSq = 1e-6f;
  private const float MinValidDeltaTime = 1e-4f;

  public static bool IsFinite(Vector3 v)
  {
    return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
           !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
           !float.IsNaN(v.z) && !float.IsInfinity(v.z);
  }

  public static bool IsFinite(Quaternion q)
  {
    return !float.IsNaN(q.x) && !float.IsInfinity(q.x) &&
           !float.IsNaN(q.y) && !float.IsInfinity(q.y) &&
           !float.IsNaN(q.z) && !float.IsInfinity(q.z) &&
           !float.IsNaN(q.w) && !float.IsInfinity(q.w) &&
           (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w) > 1e-8f;
  }

  public static bool ShouldUseVehicleRelativeObserverSync(
    bool hasCharacter,
    bool syncPosition,
    bool characterParentSync,
    bool isOwner,
    bool hasValidVehicleAnchor)
  {
    return hasCharacter && syncPosition && characterParentSync && !isOwner && hasValidVehicleAnchor;
  }

  public static Quaternion InvertQuaternion(Quaternion q)
  {
    var normSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
    if (normSq <= 1e-8f)
    {
      return Quaternion.identity;
    }
    var invNormSq = 1f / normSq;
    return new Quaternion(-q.x * invNormSq, -q.y * invNormSq, -q.z * invNormSq, q.w * invNormSq);
  }

  public static Quaternion SlerpQuaternion(Quaternion a, Quaternion b, float t)
  {
    var clampedT = Mathf.Clamp01(t);
    var dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
    var bx = b.x;
    var by = b.y;
    var bz = b.z;
    var bw = b.w;
    if (dot < 0f)
    {
      dot = -dot;
      bx = -bx;
      by = -by;
      bz = -bz;
      bw = -bw;
    }

    float scaleA;
    float scaleB;
    if (dot > 0.9995f)
    {
      scaleA = 1f - clampedT;
      scaleB = clampedT;
    }
    else
    {
      var theta = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f));
      var sinTheta = Mathf.Sin(theta);
      scaleA = Mathf.Sin((1f - clampedT) * theta) / sinTheta;
      scaleB = Mathf.Sin(clampedT * theta) / sinTheta;
    }

    var rx = scaleA * a.x + scaleB * bx;
    var ry = scaleA * a.y + scaleB * by;
    var rz = scaleA * a.z + scaleB * bz;
    var rw = scaleA * a.w + scaleB * bw;
    var mag = Mathf.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw);
    if (mag <= 1e-8f)
    {
      return Quaternion.identity;
    }
    var invMag = 1f / mag;
    return new Quaternion(rx * invMag, ry * invMag, rz * invMag, rw * invMag);
  }

  /// <summary>
  /// Converts a world-space character pose into an anchor transform's local coordinate frame.
  /// </summary>
  public static bool ComputeOwnerLocalPose(
    Vector3 anchorWorldPosition,
    Quaternion anchorWorldRotation,
    Vector3 characterWorldPosition,
    Quaternion characterWorldRotation,
    out Vector3 localPosition,
    out Quaternion localRotation)
  {
    if (!IsFinite(anchorWorldPosition) || !IsFinite(characterWorldPosition) ||
        !IsFinite(anchorWorldRotation) || !IsFinite(characterWorldRotation))
    {
      localPosition = Vector3.zero;
      localRotation = Quaternion.identity;
      return false;
    }

    var invAnchorRot = InvertQuaternion(anchorWorldRotation);
    localPosition = invAnchorRot * (characterWorldPosition - anchorWorldPosition);
    localRotation = invAnchorRot * characterWorldRotation;
    return true;
  }

  /// <summary>
  /// Estimates a character's filtered local velocity relative to their vehicle anchor.
  /// Returns <see cref="Vector3.zero"/> when stationary or on anchor transitions / pauses.
  /// </summary>
  public static Vector3 ComputeOwnerLocalVelocity(
    ref CharacterVehicleOwnerVelocityState state,
    int anchorInstanceId,
    Vector3 currentLocalPosition,
    float deltaTime)
  {
    if (!IsFinite(currentLocalPosition))
    {
      state.HasSample = false;
      state.SmoothedLocalVelocity = Vector3.zero;
      return Vector3.zero;
    }

    if (!state.HasSample ||
        state.LastAnchorInstanceId != anchorInstanceId ||
        float.IsNaN(deltaTime) ||
        float.IsInfinity(deltaTime) ||
        deltaTime < MinValidDeltaTime ||
        deltaTime > OwnerMaxSampleDeltaTime)
    {
      state.LastAnchorInstanceId = anchorInstanceId;
      state.LastLocalPosition = currentLocalPosition;
      state.SmoothedLocalVelocity = Vector3.zero;
      state.HasSample = true;
      return Vector3.zero;
    }

    var delta = currentLocalPosition - state.LastLocalPosition;
    state.LastLocalPosition = currentLocalPosition;

    Vector3 instantVelocity;
    if (delta.sqrMagnitude <= StationaryLocalDeltaSq)
    {
      instantVelocity = Vector3.zero;
    }
    else
    {
      instantVelocity = delta / deltaTime;
      var speedSq = instantVelocity.sqrMagnitude;
      if (speedSq > MaxOwnerLocalSpeed * MaxOwnerLocalSpeed)
      {
        instantVelocity *= MaxOwnerLocalSpeed / Mathf.Sqrt(speedSq);
      }
    }

    state.SmoothedLocalVelocity = Vector3.Lerp(
      state.SmoothedLocalVelocity,
      instantVelocity,
      OwnerVelocityBlendFactor);

    if (state.SmoothedLocalVelocity.sqrMagnitude <= StationaryLocalDeltaSq)
    {
      state.SmoothedLocalVelocity = Vector3.zero;
    }

    return state.SmoothedLocalVelocity;
  }

  /// <summary>
  /// Ingests the latest ZDO vehicle-local sample for a remote character.
  /// On initial boarding within <see cref="TeleportSnapDistance"/>, seeds smoothing from the
  /// character's current local pose so boarding produces zero visual snap.
  /// </summary>
  public static void IngestNetworkSample(
    ref RemoteCharacterVehicleState state,
    uint dataRevision,
    Vector3 incomingLocalPosition,
    Quaternion incomingLocalRotation,
    Vector3 incomingLocalVelocity,
    Vector3 currentLocalPosition,
    Quaternion currentLocalRotation,
    bool isFirstBoardFrame)
  {
    if (!IsFinite(incomingLocalPosition))
    {
      return;
    }

    var safeTargetRot = IsFinite(incomingLocalRotation) ? incomingLocalRotation : Quaternion.identity;
    var safeTargetVel = IsFinite(incomingLocalVelocity) ? incomingLocalVelocity : Vector3.zero;

    var velSq = safeTargetVel.sqrMagnitude;
    if (velSq > MaxOwnerLocalSpeed * MaxOwnerLocalSpeed)
    {
      safeTargetVel *= MaxOwnerLocalSpeed / Mathf.Sqrt(velSq);
    }

    if (!state.HasPose)
    {
      var canBlendFromCurrent = isFirstBoardFrame &&
                                IsFinite(currentLocalPosition) &&
                                IsFinite(currentLocalRotation) &&
                                (incomingLocalPosition - currentLocalPosition).sqrMagnitude <=
                                TeleportSnapDistance * TeleportSnapDistance;
      state.SmoothedLocalPosition = canBlendFromCurrent ? currentLocalPosition : incomingLocalPosition;
      state.SmoothedLocalRotation = canBlendFromCurrent ? currentLocalRotation : safeTargetRot;
      state.LastDataRevision = dataRevision;
      state.PacketAgeSeconds = 0f;
      state.HasPose = true;
    }
    else if (dataRevision != state.LastDataRevision)
    {
      state.LastDataRevision = dataRevision;
      state.PacketAgeSeconds = 0f;
    }

    state.TargetLocalPosition = incomingLocalPosition;
    state.TargetLocalRotation = safeTargetRot;
    state.TargetLocalVelocity = safeTargetVel;
  }

  /// <summary>
  /// Computes the gently extrapolated local-space target position, strictly bounded in both
  /// time and distance so remote players who stop walking never overshoot and snap back.
  /// </summary>
  public static Vector3 ComputePredictedLocalTarget(in RemoteCharacterVehicleState state)
  {
    if (!state.HasPose)
    {
      return Vector3.zero;
    }

    var extrapDt = Mathf.Clamp(state.PacketAgeSeconds, 0f, MaxLocalExtrapolationSeconds);
    if (extrapDt <= 0f || state.TargetLocalVelocity.sqrMagnitude <= StationaryLocalDeltaSq)
    {
      return state.TargetLocalPosition;
    }

    var offset = state.TargetLocalVelocity * extrapDt;
    var offsetSq = offset.sqrMagnitude;
    if (offsetSq > MaxLocalExtrapolationDistance * MaxLocalExtrapolationDistance)
    {
      offset *= MaxLocalExtrapolationDistance / Mathf.Sqrt(offsetSq);
    }

    return state.TargetLocalPosition + offset;
  }

  /// <summary>
  /// Advances the remote character's smoothed local pose using frame-rate-independent
  /// exponential damping in vehicle-local space. Because the character stays parented under
  /// the interpolated vehicle anchor, vehicle translation and rotation never induce lag.
  /// </summary>
  public static bool StepRenderPose(
    ref RemoteCharacterVehicleState state,
    float deltaTime,
    float positionSmoothRate = DefaultPositionSmoothRate,
    float rotationSmoothRate = DefaultRotationSmoothRate)
  {
    if (!state.HasPose)
    {
      return false;
    }

    if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
    {
      return true;
    }

    state.PacketAgeSeconds = Mathf.Min(state.PacketAgeSeconds + deltaTime, MaxPacketAgeSeconds);
    var predictedTarget = ComputePredictedLocalTarget(in state);

    var errorSq = (predictedTarget - state.SmoothedLocalPosition).sqrMagnitude;
    if (errorSq >= TeleportSnapDistance * TeleportSnapDistance)
    {
      state.SmoothedLocalPosition = state.TargetLocalPosition;
      state.SmoothedLocalRotation = state.TargetLocalRotation;
      return true;
    }

    var safePosRate = float.IsNaN(positionSmoothRate) || float.IsInfinity(positionSmoothRate) || positionSmoothRate <= 0f
      ? DefaultPositionSmoothRate
      : positionSmoothRate;
    var safeRotRate = float.IsNaN(rotationSmoothRate) || float.IsInfinity(rotationSmoothRate) || rotationSmoothRate <= 0f
      ? DefaultRotationSmoothRate
      : rotationSmoothRate;

    var posAlpha = 1f - Mathf.Exp(-safePosRate * deltaTime);
    var rotAlpha = 1f - Mathf.Exp(-safeRotRate * deltaTime);

    state.SmoothedLocalPosition = Vector3.Lerp(state.SmoothedLocalPosition, predictedTarget, posAlpha);
    state.SmoothedLocalRotation = SlerpQuaternion(state.SmoothedLocalRotation, state.TargetLocalRotation, rotAlpha);
    return true;
  }

  /// <summary>
  /// Transforms a vehicle-local pose into world space for stepping a remote character's
  /// kinematic collider <see cref="Rigidbody"/> via <c>Rigidbody.Move</c> in <c>FixedUpdate</c>.
  /// </summary>
  public static bool ComputeWorldPoseFromAnchor(
    Vector3 anchorWorldPosition,
    Quaternion anchorWorldRotation,
    Vector3 localPosition,
    Quaternion localRotation,
    out Vector3 worldPosition,
    out Quaternion worldRotation)
  {
    if (!IsFinite(anchorWorldPosition) || !IsFinite(anchorWorldRotation) ||
        !IsFinite(localPosition) || !IsFinite(localRotation))
    {
      worldPosition = anchorWorldPosition;
      worldRotation = Quaternion.identity;
      return false;
    }

    worldPosition = anchorWorldPosition + anchorWorldRotation * localPosition;
    worldRotation = anchorWorldRotation * localRotation;
    return true;
  }
}
