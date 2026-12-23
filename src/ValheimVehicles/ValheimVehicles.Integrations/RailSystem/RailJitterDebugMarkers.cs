#if DEBUG
using System;
using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.RailSystem;

public static class RailJitterDebugMarkerLayout
{
  public static bool TryComputeOffsets(float horizontalOffset, float verticalOffset, out Vector3 movementOffset, out Vector3 piecesOffset)
  {
    movementOffset = Vector3.zero;
    piecesOffset = Vector3.zero;
    if (float.IsNaN(horizontalOffset) || float.IsInfinity(horizontalOffset) ||
        float.IsNaN(verticalOffset) || float.IsInfinity(verticalOffset))
    {
      return false;
    }

    var safeHorizontalOffset = Mathf.Max(0.5f, Mathf.Abs(horizontalOffset));
    movementOffset = new Vector3(safeHorizontalOffset, verticalOffset, 0f);
    piecesOffset = new Vector3(-safeHorizontalOffset, verticalOffset, 0f);
    return true;
  }

  public static float ComputeUnexpectedTargetDistance(
    Vector3 previous,
    Vector3 current,
    float elapsedSeconds,
    float speed)
  {
    if (!RailSplineEvaluator.IsFinite(previous) || !RailSplineEvaluator.IsFinite(current) ||
        float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ||
        elapsedSeconds <= 0f || float.IsNaN(speed) || float.IsInfinity(speed))
    {
      return 0f;
    }

    var expectedDistance = Mathf.Max(0f, speed) * elapsedSeconds;
    return Mathf.Abs(Vector3.Distance(previous, current) - expectedDistance);
  }

  public static bool IsTargetReversal(Vector3 previousStep, Vector3 currentStep, float minimumStep = 0.0025f)
  {
    if (!RailSplineEvaluator.IsFinite(previousStep) ||
        !RailSplineEvaluator.IsFinite(currentStep))
    {
      return false;
    }

    var safeMinimum = Mathf.Max(0.0001f, minimumStep);
    if (previousStep.sqrMagnitude < safeMinimum * safeMinimum ||
        currentStep.sqrMagnitude < safeMinimum * safeMinimum)
    {
      return false;
    }

    return Vector3.Dot(previousStep, currentStep) < 0f;
  }

  public static bool ShouldReportTargetDiscontinuity(RailCarStatus status, float unexpectedDistance)
  {
    if (status != RailCarStatus.Moving ||
        float.IsNaN(unexpectedDistance) ||
        float.IsInfinity(unexpectedDistance))
    {
      return false;
    }

    return unexpectedDistance >= 0.001f;
  }
}

[HarmonyPatch(typeof(VehicleGui), nameof(VehicleGui.ToggleColliderDebugger))]
public static class RailJitterDebugMarkerPatches
{
  [HarmonyPostfix]
  [ExcludeFromCodeCoverage(Justification = "DEBUG-only debug-menu Harmony hook; marker layout is covered separately.")]
  public static void ToggleColliderDebugger()
  {
    var vehicle = VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: false);
    if (vehicle == null || vehicle.PiecesController == null || !vehicle.IsRailVehicle)
      return;

    RailJitterDebugMarkers.Toggle(vehicle.PiecesController);
  }
}

public sealed class RailJitterDebugMarkers : MonoBehaviour
{
  private const float HorizontalOffset = 10f;
  private const float VerticalOffset = 3f;
  private GameObject? _movementMarker;
  private GameObject? _piecesMarker;
  private GameObject? _targetMarker;
  private Material? _movementMaterial;
  private Material? _piecesMaterial;
  private Material? _targetMaterial;
  private bool _hasPreviousTarget;
  private Vector3 _previousTarget;
  private Vector3 _previousTargetStep;
  private Vector3 _previousMovement;
  private Vector3 _previousPieces;
  private float _previousTargetTime;
  private long _previousTargetTicks;
  private float _nextTargetHeartbeatTime;

  [ExcludeFromCodeCoverage(Justification = "DEBUG-only Unity GameObject creation adapter; marker layout is covered separately.")]
  public static bool Toggle(VehiclePiecesController controller)
  {
    if (controller == null || controller.Manager == null || !controller.Manager.IsRailVehicle)
    {
      return false;
    }

    var existing = controller.GetComponent<RailJitterDebugMarkers>();
    if (existing != null)
    {
      Destroy(existing);
      LoggerProvider.LogWarning("[RailJitterDebug] Rail physics markers hidden.");
      return false;
    }

    if (controller.m_syncRigidbody == null || controller.m_localRigidbody == null)
      return false;

    var markers = controller.gameObject.AddComponent<RailJitterDebugMarkers>();
    markers.Show(controller);
    LoggerProvider.LogWarning(
      "[RailJitterDebug] Showing markers: cyan +X follows the kinematic root; magenta -X follows the pieces rigidbody.");
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "DEBUG-only Unity primitive and transform adapter; marker layout is covered separately.")]
  private void Show(VehiclePiecesController controller)
  {
    if (!RailJitterDebugMarkerLayout.TryComputeOffsets(
          HorizontalOffset,
          VerticalOffset,
          out var movementOffset,
          out var piecesOffset))
    {
      return;
    }

    if (_movementMarker == null)
    {
      _movementMarker = CreateMarker(
        "ValheimVehicles_RailJitter_KinematicRoot_PositiveX",
        controller.m_syncRigidbody.transform,
        movementOffset,
        new Color(0f, 1f, 1f, 1f),
        out _movementMaterial);
    }

    if (_piecesMarker == null)
    {
      _piecesMarker = CreateMarker(
        "ValheimVehicles_RailJitter_PiecesRigidbody_NegativeX",
        controller.m_localRigidbody.transform,
        piecesOffset,
        new Color(1f, 0f, 1f, 1f),
        out _piecesMaterial);
    }

    if (_targetMarker == null)
    {
      _targetMarker = CreateMarker(
        "ValheimVehicles_RailJitter_CanonicalTarget",
        null,
        Vector3.zero,
        new Color(1f, 1f, 0f, 1f),
        out _targetMaterial);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "DEBUG-only world-space transform update adapter.")]
  public static void UpdateCanonicalTarget(
    VehiclePiecesController? controller,
    string? carId,
    float progressDistance,
    int networkVersion,
    Vector3 targetPosition,
    Quaternion targetRotation)
  {
    if (controller == null) return;
    var markers = controller.GetComponent<RailJitterDebugMarkers>();
    if (markers == null || markers._targetMarker == null) return;
    var currentTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    RailCarState? car = null;
    var railController = RailNetworkController.Instance;
    if (railController != null && !string.IsNullOrEmpty(carId))
    {
      railController.Simulation.TryGetCar(carId!, out car);
    }

    markers._targetMarker.transform.SetPositionAndRotation(
      targetPosition + Vector3.up * VerticalOffset * 2f,
      targetRotation);

    var now = Time.unscaledTime;
    if (markers._hasPreviousTarget)
    {
      var currentStep = targetPosition - markers._previousTarget;
      var movementPosition = controller.m_syncRigidbody.position;
      var piecesPosition = controller.m_localRigidbody.position;
      var movementStep = movementPosition - markers._previousMovement;
      var piecesStep = piecesPosition - markers._previousPieces;
      var rigidbodyDelta = piecesPosition - movementPosition;
      var movementTargetDelta = targetPosition - movementPosition;
      var piecesTargetDelta = targetPosition - piecesPosition;
      var movementLag = Vector3.Distance(movementPosition, targetPosition);
      var piecesLag = Vector3.Distance(piecesPosition, targetPosition);
      var tickElapsedSeconds =
        (float)((currentTicks - markers._previousTargetTicks) / (double)TimeSpan.TicksPerSecond);
      var unexpectedDistance = RailJitterDebugMarkerLayout.ComputeUnexpectedTargetDistance(
        markers._previousTarget,
        targetPosition,
        tickElapsedSeconds,
        car?.Speed ?? 0f);
      var isDiscontinuous = RailJitterDebugMarkerLayout.ShouldReportTargetDiscontinuity(
        car?.Status ?? RailCarStatus.Stopped,
        unexpectedDistance);
      var isReversal = RailJitterDebugMarkerLayout.IsTargetReversal(
        markers._previousTargetStep,
        currentStep);
      var isHeartbeat = now >= markers._nextTargetHeartbeatTime;

      if (isDiscontinuous || isReversal || isHeartbeat)
      {
        if (isHeartbeat)
          markers._nextTargetHeartbeatTime = now + 1f;

        LoggerProvider.LogWarning(
          $"[RailJitterTarget] {(isReversal ? "reversal" : isDiscontinuous ? "discontinuity" : "heartbeat")}; " +
          $"delta={currentStep.magnitude:F4}m; " +
          $"unexpected={unexpectedDistance:F4}m; " +
          $"elapsed={now - markers._previousTargetTime:F4}s; " +
          $"tickElapsed={tickElapsedSeconds:F4}s; " +
          $"status={car?.Status}; line={car?.ActiveLineId}; direction={car?.Direction}; " +
          $"speed={car?.Speed:F3}; progress={progressDistance:F3}; departureTicks={car?.DepartureTicks}; " +
          $"currentTicks={currentTicks}; networkVersion={networkVersion}; " +
          $"movementDelta={movementStep:F4}; piecesDelta={piecesStep:F4}; " +
          $"movementLag={movementLag:F4}m; piecesLag={piecesLag:F4}m; rbDivergence={Vector3.Distance(movementPosition, piecesPosition):F4}m; " +
          $"rbDelta={rigidbodyDelta:F4}; movementTargetDelta={movementTargetDelta:F4}; piecesTargetDelta={piecesTargetDelta:F4}; " +
          $"movement={movementPosition:F4}; pieces={piecesPosition:F4}; " +
          $"previous={markers._previousTarget:F4}; current={targetPosition:F4}");
      }

      markers._previousTargetStep = currentStep;
    }

    markers._hasPreviousTarget = true;
    markers._previousTarget = targetPosition;
    markers._previousMovement = controller.m_syncRigidbody.position;
    markers._previousPieces = controller.m_localRigidbody.position;
    markers._previousTargetTime = now;
    markers._previousTargetTicks = currentTicks;
    if (markers._nextTargetHeartbeatTime <= 0f)
      markers._nextTargetHeartbeatTime = now + 1f;
  }

  [ExcludeFromCodeCoverage(Justification = "DEBUG-only Unity primitive/material adapter.")]
  private static GameObject CreateMarker(
    string name,
    Transform? parent,
    Vector3 localOffset,
    Color color,
    out Material? material)
  {
    var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
    marker.name = name;
    marker.layer = LayerHelpers.IgnoreRaycastLayer;
    if (parent != null)
    {
      marker.transform.SetParent(parent, false);
    }
    marker.transform.localPosition = localOffset;
    marker.transform.localRotation = Quaternion.identity;
    marker.transform.localScale = new Vector3(1.5f, 1.5f, 1.5f);

    var collider = marker.GetComponent<Collider>();
    if (collider != null)
    {
      Destroy(collider);
    }

    material = null;
    var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
    var renderer = marker.GetComponent<Renderer>();
    if (shader != null && renderer != null)
    {
      material = new Material(shader);
      material.color = color;
      renderer.material = material;
    }

    return marker;
  }

  [ExcludeFromCodeCoverage(Justification = "DEBUG-only Unity destruction cleanup.")]
  private void OnDestroy()
  {
    if (_movementMarker != null) Destroy(_movementMarker);
    if (_piecesMarker != null) Destroy(_piecesMarker);
    if (_targetMarker != null) Destroy(_targetMarker);
    if (_movementMaterial != null) Destroy(_movementMaterial);
    if (_piecesMaterial != null) Destroy(_piecesMaterial);
    if (_targetMaterial != null) Destroy(_targetMaterial);
  }
}
#endif
