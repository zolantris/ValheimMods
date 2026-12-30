using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts.EdgeClimb;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Zero-allocation convex-hull surface sampler, raycaster, deck landing probe,
/// and capsule clearance verifier for vehicle edge climbing.
/// </summary>
public sealed class ConvexHullSurfaceSampler
{
  private const float InsideSurfaceDistanceSqrThreshold = 1e-5f;
  private const float OutwardRaycastExtension = 0.25f;
  private const float InsideProbeOffset = 0.5f;
  private const float InsideProbeDistance = 0.85f;
  private const float DeckProbeDownExtension = 1.5f;
  private const float CapsuleBottomSkinOffset = 0.12f;
  private const float BoundsCullMargin = 2.0f;

  private readonly List<MeshCollider> _hullColliderBuffer = new(8);
  private readonly List<MeshCollider> _treadColliderBuffer = new(4);
  private readonly Collider[] _pieceColliderBuffer = new Collider[32];
  private readonly RaycastHit[] _raycastBuffer = new RaycastHit[16];

  public static bool IsVehicleEligibleForGrab(VehicleManager? vehicle)
  {
    if (vehicle == null || vehicle.IsDestroying)
    {
      return false;
    }

    var piecesController = vehicle.PiecesController;
    if (piecesController == null || piecesController.convexHullComponent == null)
    {
      return false;
    }

    if (vehicle.PersistentZdoId != 0 &&
        FabricationServiceRegistry.Current.IsVehicleFabricating(vehicle.PersistentZdoId))
    {
      return false;
    }

    return true;
  }

  public static Transform? GetHullParentTransform(VehicleManager? vehicle)
  {
    if (vehicle == null || vehicle.PiecesController == null)
    {
      return null;
    }

    var hullComp = vehicle.PiecesController.convexHullComponent;
    if (hullComp == null)
    {
      return null;
    }

    return hullComp.parentTransform != null ? hullComp.parentTransform : hullComp.transform;
  }

  public static Vector3 GetVehicleVelocity(VehicleManager? vehicle)
  {
    if (vehicle == null || vehicle.MovementController == null)
    {
      return Vector3.zero;
    }

    var body = vehicle.MovementController.m_body;
    return body != null ? body.linearVelocity : Vector3.zero;
  }

  public int CollectHullColliders(VehicleManager? vehicle, List<MeshCollider> results)
  {
    results.Clear();
    if (!IsVehicleEligibleForGrab(vehicle))
    {
      return 0;
    }

    var hullComp = vehicle!.PiecesController.convexHullComponent;
    var hullColliders = hullComp.convexHullMeshColliders;
    if (hullColliders != null)
    {
      for (var i = 0; i < hullColliders.Count; i++)
      {
        var col = hullColliders[i];
        if (IsUsableHullCollider(col))
        {
          results.Add(col);
        }
      }
    }

    var landController = vehicle.LandMovementController;
    if (landController != null)
    {
      _treadColliderBuffer.Clear();
      landController.CollectTreadConvexHullColliders(_treadColliderBuffer);
      for (var i = 0; i < _treadColliderBuffer.Count; i++)
      {
        var treadCol = _treadColliderBuffer[i];
        if (IsUsableHullCollider(treadCol) && !ContainsReference(results, treadCol))
        {
          results.Add(treadCol);
        }
      }
    }

    return results.Count;
  }

  public bool SampleNearestSurface(
    VehicleManager? vehicle,
    Vector3 queryWorldPos,
    out EdgeClimbSurfaceSample sample,
    Vector3? fallbackOutwardHint = null)
  {
    sample = default;
    if (!EdgeClimbSurfaceCore.IsFinite(queryWorldPos))
    {
      return false;
    }

    var count = CollectHullColliders(vehicle, _hullColliderBuffer);
    if (count == 0)
    {
      return false;
    }

    var hullParent = GetHullParentTransform(vehicle);
    if (hullParent == null)
    {
      return false;
    }

    MeshCollider? bestCollider = null;
    var bestIndex = -1;
    var bestClosestWorld = Vector3.zero;
    var bestDistSqr = float.PositiveInfinity;

    for (var i = 0; i < count; i++)
    {
      var col = _hullColliderBuffer[i];
      var closest = col.ClosestPoint(queryWorldPos);
      var distSqr = (queryWorldPos - closest).sqrMagnitude;
      if (distSqr < bestDistSqr)
      {
        bestDistSqr = distSqr;
        bestClosestWorld = closest;
        bestCollider = col;
        bestIndex = i;
      }
    }

    if (bestCollider == null)
    {
      return false;
    }

    var worldNormal = ResolveSurfaceNormal(
      bestCollider,
      queryWorldPos,
      bestClosestWorld,
      bestDistSqr,
      fallbackOutwardHint);

    var localPoint = hullParent.InverseTransformPoint(bestClosestWorld);
    var localNormalRaw = hullParent.InverseTransformDirection(worldNormal);
    if (!EdgeClimbSurfaceCore.TryNormalize(localNormalRaw, out var localNormal))
    {
      localNormal = Vector3.forward;
    }

    sample = new EdgeClimbSurfaceSample
    {
      IsValid = true,
      WorldPoint = bestClosestWorld,
      WorldNormal = worldNormal,
      LocalPoint = localPoint,
      LocalNormal = localNormal,
      Distance = Mathf.Sqrt(bestDistSqr),
      ColliderIndex = bestIndex
    };
    return true;
  }

  public bool TryFindNearestVehicleSurface(
    Vector3 queryWorldPos,
    Vector3 playerVelocity,
    float maxDetectDistance,
    float maxRelativeGrabSpeed,
    out VehicleManager? bestVehicle,
    out EdgeClimbSurfaceSample bestSample)
  {
    bestVehicle = null;
    bestSample = default;

    if (!EdgeClimbSurfaceCore.IsFinite(queryWorldPos) ||
        !EdgeClimbSurfaceCore.IsFinite(maxDetectDistance) ||
        maxDetectDistance <= 0f)
    {
      return false;
    }

    var cullRadius = maxDetectDistance + BoundsCullMargin;
    var cullRadiusSqr = cullRadius * cullRadius;
    var maxRelativeSpeedSqr = maxRelativeGrabSpeed > 0f
      ? maxRelativeGrabSpeed * maxRelativeGrabSpeed
      : float.PositiveInfinity;
    var bestDist = maxDetectDistance;

    foreach (var vehicle in VehicleManager.VehicleInstances.Values)
    {
      if (!IsVehicleEligibleForGrab(vehicle))
      {
        continue;
      }

      var hullBounds = vehicle.PiecesController.convexHullComponent.GetConvexHullBounds(false);
      var boundsClosest = hullBounds.ClosestPoint(queryWorldPos);
      if ((boundsClosest - queryWorldPos).sqrMagnitude > cullRadiusSqr)
      {
        continue;
      }

      if (maxRelativeGrabSpeed > 0f)
      {
        var relVel = GetVehicleVelocity(vehicle) - playerVelocity;
        if (relVel.sqrMagnitude > maxRelativeSpeedSqr)
        {
          continue;
        }
      }

      if (!SampleNearestSurface(vehicle, queryWorldPos, out var candidate))
      {
        continue;
      }

      if (candidate.Distance <= bestDist)
      {
        bestDist = candidate.Distance;
        bestVehicle = vehicle;
        bestSample = candidate;
      }
    }

    return bestVehicle != null && bestSample.IsValid;
  }

  public bool TryRaycastVehicleHull(
    Vector3 rayOrigin,
    Vector3 rayDirection,
    float maxRayDistance,
    out VehicleManager? hitVehicle,
    out EdgeClimbSurfaceSample hitSample)
  {
    hitVehicle = null;
    hitSample = default;

    if (!EdgeClimbSurfaceCore.IsFinite(rayOrigin) ||
        !EdgeClimbSurfaceCore.TryNormalize(rayDirection, out var dir) ||
        !EdgeClimbSurfaceCore.IsFinite(maxRayDistance) ||
        maxRayDistance <= 0f)
    {
      return false;
    }

    var ray = new Ray(rayOrigin, dir);
    var bestHitDistance = maxRayDistance;
    RaycastHit bestHit = default;
    var bestColliderIndex = -1;

    foreach (var vehicle in VehicleManager.VehicleInstances.Values)
    {
      if (!IsVehicleEligibleForGrab(vehicle))
      {
        continue;
      }

      var count = CollectHullColliders(vehicle, _hullColliderBuffer);
      for (var i = 0; i < count; i++)
      {
        var col = _hullColliderBuffer[i];
        if (col.Raycast(ray, out var hit, bestHitDistance) && hit.distance <= bestHitDistance)
        {
          bestHitDistance = hit.distance;
          bestHit = hit;
          hitVehicle = vehicle;
          bestColliderIndex = i;
        }
      }
    }

    if (hitVehicle == null)
    {
      return false;
    }

    var hullParent = GetHullParentTransform(hitVehicle);
    if (hullParent == null)
    {
      hitVehicle = null;
      return false;
    }

    var worldNormal = EdgeClimbSurfaceCore.TryNormalize(bestHit.normal, out var normalizedWorldNormal)
      ? normalizedWorldNormal
      : -dir;
    var localPoint = hullParent.InverseTransformPoint(bestHit.point);
    var localNormal = EdgeClimbSurfaceCore.TryNormalize(hullParent.InverseTransformDirection(worldNormal), out var normLocal)
      ? normLocal
      : Vector3.forward;

    hitSample = new EdgeClimbSurfaceSample
    {
      IsValid = true,
      WorldPoint = bestHit.point,
      WorldNormal = worldNormal,
      LocalPoint = localPoint,
      LocalNormal = localNormal,
      Distance = bestHit.distance,
      ColliderIndex = bestColliderIndex
    };
    return true;
  }

  public bool TryFindSafeDeckLanding(
    VehicleManager? vehicle,
    Vector3 edgeLocalPoint,
    Vector3 inwardLocalDir,
    float primaryInwardOffset,
    float fallbackInwardOffset,
    float probeHeight,
    Collider? ignorePlayerCollider,
    out Vector3 deckLocalPoint)
  {
    deckLocalPoint = Vector3.zero;
    var hullParent = GetHullParentTransform(vehicle);
    if (hullParent == null)
    {
      return false;
    }

    if (TryProbeDeckAtOffset(
          hullParent,
          edgeLocalPoint,
          inwardLocalDir,
          primaryInwardOffset,
          probeHeight,
          ignorePlayerCollider,
          out deckLocalPoint))
    {
      return true;
    }

    if (fallbackInwardOffset > 0f && !Mathf.Approximately(fallbackInwardOffset, primaryInwardOffset))
    {
      return TryProbeDeckAtOffset(
        hullParent,
        edgeLocalPoint,
        inwardLocalDir,
        fallbackInwardOffset,
        probeHeight,
        ignorePlayerCollider,
        out deckLocalPoint);
    }

    return false;
  }

  /// <summary>
  /// Samples the nearest solid piece collider belonging to <paramref name="vehicle"/> on the
  /// piece layer so Shift piece-surface climbing hugs actual piece faces and wraps between faces.
  /// Handles concave <see cref="MeshCollider"/>s safely without triggering Unity PhysX errors.
  /// </summary>
  public bool SampleNearestPieceSurface(
    VehicleManager? vehicle,
    Vector3 queryWorldPos,
    float searchRadius,
    Collider? ignorePlayerCollider,
    out EdgeClimbSurfaceSample sample,
    Vector3? fallbackOutwardHint = null)
  {
    sample = default;
    if (!IsVehicleEligibleForGrab(vehicle) ||
        !EdgeClimbSurfaceCore.IsFinite(queryWorldPos) ||
        !EdgeClimbSurfaceCore.IsFinite(searchRadius) ||
        searchRadius <= 0f)
    {
      return false;
    }

    var hullParent = GetHullParentTransform(vehicle);
    if (hullParent == null)
    {
      return false;
    }

    var piecesTransform = vehicle!.PiecesController.transform;
    var vehicleRoot = vehicle.transform;
    var pieceAndDefaultMask = LayerHelpers.PieceLayerMask | (1 << 0);
    var overlapCount = Physics.OverlapSphereNonAlloc(
      queryWorldPos,
      searchRadius,
      _pieceColliderBuffer,
      pieceAndDefaultMask,
      QueryTriggerInteraction.Ignore);

    var defaults = EdgeClimbConfigSnapshot.CreateDefault();
    var hasClimbable = false;
    var bestClimbableDistSqr = float.PositiveInfinity;
    EdgeClimbSurfaceSample bestClimbableSample = default;

    var hasAny = false;
    var bestAnyDistSqr = float.PositiveInfinity;
    EdgeClimbSurfaceSample bestAnySample = default;

    for (var i = 0; i < overlapCount; i++)
    {
      var col = _pieceColliderBuffer[i];
      if (!IsUsableVehiclePieceCollider(col, ignorePlayerCollider, piecesTransform, vehicleRoot))
      {
        continue;
      }

      var closest = ResolveColliderClosestPointSafe(col, queryWorldPos);
      var distSqr = (queryWorldPos - closest).sqrMagnitude;
      var worldNormal = ResolveSurfaceNormal(
        col,
        queryWorldPos,
        closest,
        distSqr,
        fallbackOutwardHint);

      var localPoint = hullParent.InverseTransformPoint(closest);
      var localNormalRaw = hullParent.InverseTransformDirection(worldNormal);
      if (!EdgeClimbSurfaceCore.TryNormalize(localNormalRaw, out var localNormal))
      {
        localNormal = Vector3.forward;
      }

      var candidateSample = new EdgeClimbSurfaceSample
      {
        IsValid = true,
        WorldPoint = closest,
        WorldNormal = worldNormal,
        LocalPoint = localPoint,
        LocalNormal = localNormal,
        Distance = Mathf.Sqrt(distSqr),
        ColliderIndex = i
      };

      var isClimbable = EdgeClimbSurfaceCore.IsClimbableNormal(
        localNormal,
        defaults.MinClimbableNormalUpDot,
        defaults.MaxClimbableNormalUpDot);

      if (isClimbable && distSqr < bestClimbableDistSqr)
      {
        bestClimbableDistSqr = distSqr;
        bestClimbableSample = candidateSample;
        hasClimbable = true;
      }

      if (distSqr < bestAnyDistSqr)
      {
        bestAnyDistSqr = distSqr;
        bestAnySample = candidateSample;
        hasAny = true;
      }
    }

    if (hasClimbable)
    {
      sample = bestClimbableSample;
      return true;
    }

    if (hasAny)
    {
      sample = bestAnySample;
      return true;
    }

    return false;
  }

  /// <summary>
  /// Probes straight inward from a piece surface to detect an open doorway, hatch, or corridor
  /// entrance with clear passage and a walkable interior floor.
  /// </summary>
  public bool TryFindPieceEntranceLanding(
    VehicleManager? vehicle,
    Vector3 edgeLocalPoint,
    Vector3 localNormal,
    float inwardDepth,
    float probeHeight,
    Collider? ignorePlayerCollider,
    out Vector3 entranceDeckLocalPoint)
  {
    entranceDeckLocalPoint = Vector3.zero;
    var hullParent = GetHullParentTransform(vehicle);
    if (hullParent == null)
    {
      return false;
    }

    var doorwayMidLocal = EdgeClimbVaultCore.ComputeEntranceProbePointLocal(
      edgeLocalPoint,
      localNormal,
      inwardDepth * 0.5f,
      0f);
    var doorwayMidWorld = hullParent.TransformPoint(doorwayMidLocal);
    var vehicleUp = hullParent.up;

    // Verify the doorway/opening path itself is unobstructed by piece walls/doors.
    if (!HasCapsuleClearance(doorwayMidWorld, vehicleUp, 0.28f, 1.50f, LayerHelpers.PieceLayerMask))
    {
      return false;
    }

    var probeOriginLocal = EdgeClimbVaultCore.ComputeEntranceProbePointLocal(
      edgeLocalPoint,
      localNormal,
      inwardDepth,
      Mathf.Max(0.8f, probeHeight));
    var probeOriginWorld = hullParent.TransformPoint(probeOriginLocal);
    var rayDistance = Mathf.Max(1.0f, probeHeight + DeckProbeDownExtension);

    var hitCount = Physics.RaycastNonAlloc(
      probeOriginWorld,
      -vehicleUp,
      _raycastBuffer,
      rayDistance,
      LayerHelpers.PieceAndCustomVehicleMask,
      QueryTriggerInteraction.Ignore);

    var bestDist = float.PositiveInfinity;
    var hasDeckHit = false;
    var deckWorldPoint = Vector3.zero;

    for (var i = 0; i < hitCount; i++)
    {
      var hit = _raycastBuffer[i];
      var hitCol = hit.collider;
      if (hitCol == null || hitCol == ignorePlayerCollider ||
          hitCol.gameObject.layer == LayerHelpers.CustomRaftLayer)
      {
        continue;
      }

      if (hit.distance < bestDist)
      {
        bestDist = hit.distance;
        deckWorldPoint = hit.point;
        hasDeckHit = true;
      }
    }

    if (!hasDeckHit)
    {
      return false;
    }

    if (!HasCapsuleClearance(deckWorldPoint, vehicleUp, 0.32f, 1.70f, LayerHelpers.GroundLayers))
    {
      return false;
    }

    entranceDeckLocalPoint = hullParent.InverseTransformPoint(deckWorldPoint);
    return true;
  }

  public static bool HasCapsuleClearance(
    Vector3 footWorldPos,
    Vector3 upDir,
    float radius,
    float height,
    LayerMask layerMask)
  {
    if (!EdgeClimbSurfaceCore.IsFinite(footWorldPos) ||
        !EdgeClimbSurfaceCore.TryNormalize(upDir, out var upNorm))
    {
      return false;
    }

    var safeRadius = Mathf.Max(0.1f, radius);
    var bottomCenter = footWorldPos + upNorm * (safeRadius + CapsuleBottomSkinOffset);
    var topHeight = Mathf.Max(safeRadius + CapsuleBottomSkinOffset + 0.05f, height - safeRadius);
    var topCenter = footWorldPos + upNorm * topHeight;

    return !Physics.CheckCapsule(bottomCenter, topCenter, safeRadius, layerMask, QueryTriggerInteraction.Ignore);
  }

  private bool TryProbeDeckAtOffset(
    Transform hullParent,
    Vector3 edgeLocalPoint,
    Vector3 inwardLocalDir,
    float inwardOffset,
    float probeHeight,
    Collider? ignorePlayerCollider,
    out Vector3 deckLocalPoint)
  {
    deckLocalPoint = Vector3.zero;
    var probeOriginLocal = EdgeClimbVaultCore.ComputeDeckProbeOriginLocal(
      edgeLocalPoint,
      inwardLocalDir,
      inwardOffset,
      probeHeight);
    var probeOriginWorld = hullParent.TransformPoint(probeOriginLocal);
    var vehicleUp = hullParent.up;
    var rayDistance = Mathf.Max(0.5f, probeHeight + DeckProbeDownExtension);

    var hitCount = Physics.RaycastNonAlloc(
      probeOriginWorld,
      -vehicleUp,
      _raycastBuffer,
      rayDistance,
      LayerHelpers.PieceAndCustomVehicleMask,
      QueryTriggerInteraction.Ignore);

    var bestDist = float.PositiveInfinity;
    var hasDeckHit = false;
    var deckWorldPoint = Vector3.zero;

    for (var i = 0; i < hitCount; i++)
    {
      var hit = _raycastBuffer[i];
      var hitCol = hit.collider;
      if (hitCol == null || hitCol == ignorePlayerCollider)
      {
        continue;
      }

      if (hitCol.gameObject.layer == LayerHelpers.CustomRaftLayer)
      {
        continue;
      }

      if (hit.distance < bestDist)
      {
        bestDist = hit.distance;
        deckWorldPoint = hit.point;
        hasDeckHit = true;
      }
    }

    if (!hasDeckHit)
    {
      return false;
    }

    if (!HasCapsuleClearance(deckWorldPoint, vehicleUp, 0.35f, 1.75f, LayerHelpers.GroundLayers))
    {
      return false;
    }

    deckLocalPoint = hullParent.InverseTransformPoint(deckWorldPoint);
    return true;
  }

  private static Vector3 ResolveSurfaceNormal(
    Collider collider,
    Vector3 queryWorldPos,
    Vector3 closestWorld,
    float distSqr,
    Vector3? fallbackOutwardHint)
  {
    if (distSqr > InsideSurfaceDistanceSqrThreshold)
    {
      var dist = Mathf.Sqrt(distSqr);
      var toSurface = (closestWorld - queryWorldPos) / dist;
      var ray = new Ray(queryWorldPos, toSurface);
      if (collider.Raycast(ray, out var hit, dist + OutwardRaycastExtension) &&
          EdgeClimbSurfaceCore.TryNormalize(hit.normal, out var hitNorm))
      {
        return hitNorm;
      }

      return -toSurface;
    }

    Vector3 probeOutwardDir;
    if (fallbackOutwardHint.HasValue &&
        EdgeClimbSurfaceCore.TryNormalize(fallbackOutwardHint.Value, out var hintNorm))
    {
      probeOutwardDir = hintNorm;
    }
    else if (!EdgeClimbSurfaceCore.TryNormalize(closestWorld - collider.bounds.center, out probeOutwardDir))
    {
      probeOutwardDir = Vector3.forward;
    }

    var probeOrigin = closestWorld + probeOutwardDir * InsideProbeOffset;
    var inwardRay = new Ray(probeOrigin, -probeOutwardDir);
    if (collider.Raycast(inwardRay, out var inwardHit, InsideProbeDistance) &&
        EdgeClimbSurfaceCore.TryNormalize(inwardHit.normal, out var inwardNorm))
    {
      return inwardNorm;
    }

    return probeOutwardDir;
  }

  private static bool IsUsableHullCollider(MeshCollider? collider)
  {
    return collider != null && collider.enabled && collider.sharedMesh != null;
  }

  private static bool IsUsableVehiclePieceCollider(
    Collider? collider,
    Collider? ignorePlayerCollider,
    Transform piecesTransform,
    Transform vehicleRoot)
  {
    if (collider == null || !collider.enabled || collider == ignorePlayerCollider)
    {
      return false;
    }

    if (collider.gameObject.layer == LayerHelpers.CustomRaftLayer)
    {
      return false;
    }

    var tr = collider.transform;
    if (tr == null)
    {
      return false;
    }

    return tr.IsChildOf(piecesTransform) || tr.IsChildOf(vehicleRoot);
  }

  private static Vector3 ResolveColliderClosestPointSafe(Collider collider, Vector3 queryWorldPos)
  {
    if (collider is MeshCollider mc && !mc.convex)
    {
      return collider.bounds.ClosestPoint(queryWorldPos);
    }

    return collider.ClosestPoint(queryWorldPos);
  }

  private static bool ContainsReference(List<MeshCollider> list, MeshCollider item)
  {
    for (var i = 0; i < list.Count; i++)
    {
      if (ReferenceEquals(list[i], item))
      {
        return true;
      }
    }

    return false;
  }
}
