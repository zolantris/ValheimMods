using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailPylonSurfaceHit
  {
    public Vector3 Point;
    public Vector3 Normal;
  }

  public struct RailPylonMountPose
  {
    public Vector3 Position;
    public Quaternion Rotation;
    public bool IsWallMounted;
  }

  /// <summary>
  /// Anchors a tower shaft into a nearby wall without moving its rail head or tilting the vehicle.
  /// Surface probing is an integration boundary; the mounting geometry is shared by game and demo.
  /// </summary>
  public static class RailPylonMountMath
  {
    public delegate RailPylonSurfaceHit? SurfaceProbe(Vector3 origin, Vector3 direction, float distance);

    public static RailPylonMountPose Resolve(Vector3 railHead, float headHeight, SurfaceProbe probe)
    {
      if (!RailSplineEvaluator.IsFinite(railHead) || float.IsNaN(headHeight) ||
          float.IsInfinity(headHeight) || headHeight <= 0f || probe == null)
      {
        throw new System.ArgumentException("A finite rail head, positive head height and surface probe are required.");
      }
      var pose = new RailPylonMountPose
      {
        Position = railHead - Vector3.up * headHeight,
        Rotation = Quaternion.identity
      };
      var closest = headHeight + 0.25f;
      for (var x = -1; x <= 1; x++)
      {
        for (var z = -1; z <= 1; z++)
        {
          if (x == 0 && z == 0) continue;
          var direction = new Vector3(x, 0f, z).normalized;
          var hit = probe(railHead, direction, headHeight + 0.25f);
          if (!hit.HasValue || !RailSplineEvaluator.IsFinite(hit.Value.Point) ||
              !RailSplineEvaluator.IsFinite(hit.Value.Normal) || hit.Value.Normal.sqrMagnitude < 0.0001f)
          {
            continue;
          }
          var normal = hit.Value.Normal.normalized;
          var distance = Vector3.Distance(railHead, hit.Value.Point);
          if (Mathf.Abs(normal.y) > 0.5f || Vector3.Dot(normal, direction) >= -0.1f || distance > closest)
          {
            continue;
          }
          closest = distance;
          pose.Position = railHead - normal * headHeight;
          var rotation = new Quaternion(normal.z, 0f, -normal.x, 1f + normal.y);
          var inverseLength = 1f / Mathf.Sqrt(rotation.x * rotation.x + rotation.z * rotation.z + rotation.w * rotation.w);
          pose.Rotation = new Quaternion(
            rotation.x * inverseLength, 0f, rotation.z * inverseLength, rotation.w * inverseLength);
          pose.IsWallMounted = true;
        }
      }
      return pose;
    }
  }
}
