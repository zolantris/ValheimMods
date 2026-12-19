using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Pure C# math for resolving pylon base height and seabed shaft extensions
  /// against a simulated water plane and terrain/seabed height.
  /// </summary>
  public static class RailTestWaterPlacementMath
  {
    public const float DefaultWaterLevel = 0f;
    public const float DefaultMinClearanceAboveWater = 1.5f;

    public static bool IsOverWater(float groundY, float waterLevel)
    {
      if (float.IsNaN(groundY) || float.IsInfinity(groundY)) return false;
      if (float.IsNaN(waterLevel) || float.IsInfinity(waterLevel)) return false;
      return groundY < waterLevel;
    }

    public static float ComputePylonBaseY(
      float groundY,
      float waterLevel,
      float minClearanceAboveWater,
      bool enableWaterChecks)
    {
      if (float.IsNaN(groundY) || float.IsInfinity(groundY))
      {
        groundY = 0f;
      }

      if (!enableWaterChecks || float.IsNaN(waterLevel) || float.IsInfinity(waterLevel))
      {
        return groundY;
      }

      var clearance = float.IsNaN(minClearanceAboveWater) || float.IsInfinity(minClearanceAboveWater)
        ? 0f
        : Mathf.Max(0f, minClearanceAboveWater);

      var minSurfaceY = waterLevel + clearance;
      return groundY < minSurfaceY ? minSurfaceY : groundY;
    }

    public static int ComputeRequiredOceanShaftSegments(
      float pylonBaseY,
      float seabedY,
      float segmentHeight = RailPylonShaftMath.DefaultShaftHeight)
    {
      return RailPylonShaftMath.ComputeExtensionShaftCount(pylonBaseY, seabedY, segmentHeight);
    }
  }

  /// <summary>
  /// Scene-level simulated water plane and terrain/seabed height sampler for testing
  /// over-water rail pylons and ocean shaft extensions in the Unity Editor.
  /// </summary>
  public class RailTestWaterEnvironment : MonoBehaviour
  {
    public bool EnableWaterChecks = true;
    public float WaterLevel = RailTestWaterPlacementMath.DefaultWaterLevel;
    public float MinClearanceAboveWater = RailTestWaterPlacementMath.DefaultMinClearanceAboveWater;
    public float FallbackSeabedY = -10f;
    public Transform? WaterPlaneTransform;
    public LayerMask TerrainRaycastMask = ~0;

    private readonly RaycastHit[] _hits = new RaycastHit[8];

    public void ApplyWaterPlaneHeight()
    {
      if (WaterPlaneTransform == null) return;
      var pos = WaterPlaneTransform.position;
      pos.y = WaterLevel;
      WaterPlaneTransform.position = pos;
    }

    public float SampleGroundHeight(Vector3 worldPos)
    {
      var origin = new Vector3(worldPos.x, Mathf.Max(worldPos.y + 80f, 120f), worldPos.z);
      var count = Physics.RaycastNonAlloc(
        origin,
        Vector3.down,
        _hits,
        240f,
        TerrainRaycastMask,
        QueryTriggerInteraction.Ignore);

      var bestY = float.NegativeInfinity;
      var foundSeabed = false;
      var seabedY = FallbackSeabedY;
      for (var i = 0; i < count; i++)
      {
        var hit = _hits[i];
        if (hit.collider == null) continue;
        if (hit.collider.GetComponentInParent<RailTestObstacleAvoidanceMarker>() != null) continue;
        if (WaterPlaneTransform != null && hit.collider.transform == WaterPlaneTransform) continue;
        if (hit.collider.gameObject.name.StartsWith("pylon_", System.StringComparison.OrdinalIgnoreCase)) continue;
        if (hit.collider.gameObject.name.IndexOf("Seabed", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
          foundSeabed = true;
          seabedY = hit.point.y;
          continue;
        }

        if (hit.point.y > bestY)
        {
          bestY = hit.point.y;
        }
      }

      if (!float.IsNegativeInfinity(bestY))
      {
        return bestY;
      }

      return foundSeabed ? seabedY : FallbackSeabedY;
    }

    public Vector3 ResolvePylonPosition(Vector3 desiredPos, out float groundY, out bool overWater)
    {
      groundY = SampleGroundHeight(desiredPos);
      overWater = EnableWaterChecks && RailTestWaterPlacementMath.IsOverWater(groundY, WaterLevel);
      var baseY = RailTestWaterPlacementMath.ComputePylonBaseY(
        groundY,
        WaterLevel,
        MinClearanceAboveWater,
        EnableWaterChecks);
      RailTestDiagnostics.Write(
        $"WATER desired={desiredPos} ground={groundY} base={baseY} overWater={overWater} waterLevel={WaterLevel}");
      return new Vector3(desiredPos.x, baseY, desiredPos.z);
    }
  }
}
