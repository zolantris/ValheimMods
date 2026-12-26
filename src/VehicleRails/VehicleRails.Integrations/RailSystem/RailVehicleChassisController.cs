using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Manages the flanking left/right 1x1x8 rail thrusters on a Rail Vehicle
/// that expand dynamically to match the vehicle's convex hull piece bounds.
/// Thrusters are parented inside the vehicle's pieces container on the piece layer with
/// their colliders preserved so players can stand and jump on them without phasing through,
/// while snappoints, pieces, rigidbodies, and networked components are stripped so they
/// never interfere with building, networking, or convex hull generation.
/// </summary>
public sealed class RailVehicleChassisController : MonoBehaviour
{
  public static readonly List<RailVehicleChassisController> ActiveInstances = new();

  private const string ChassisRootName = "RailChassisRoot";
  private const float ThrusterHalfLength = 4f;

  private Transform? _chassisRoot;
  private readonly List<GameObject> _leftThrusterPool = new();
  private readonly List<GameObject> _rightThrusterPool = new();

  private int _lastPlateCols = -1;
  private int _lastThrusterRows = -1;
  private Vector3 _lastAnchor = new(float.NaN, float.NaN, float.NaN);
  private bool _hasThrusterAnchors;
  private Vector3 _localLeftThrusterRear;
  private Vector3 _localLeftThrusterFront;
  private Vector3 _localRightThrusterRear;
  private Vector3 _localRightThrusterFront;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor cannot run outside Unity Player/Editor.")]
  public RailVehicleChassisController()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void OnEnable()
  {
    if (!ActiveInstances.Contains(this))
    {
      ActiveInstances.Add(this);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void OnDisable()
  {
    ActiveInstances.Remove(this);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  public bool TryGetThrusterBeamAnchors(
    out Vector3 leftRear,
    out Vector3 leftFront,
    out Vector3 rightRear,
    out Vector3 rightFront)
  {
    if (!_hasThrusterAnchors || _chassisRoot == null)
    {
      leftRear = leftFront = rightRear = rightFront = Vector3.zero;
      return false;
    }

    leftRear = _chassisRoot.TransformPoint(_localLeftThrusterRear);
    leftFront = _chassisRoot.TransformPoint(_localLeftThrusterFront);
    rightRear = _chassisRoot.TransformPoint(_localRightThrusterRear);
    rightFront = _chassisRoot.TransformPoint(_localRightThrusterFront);
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void Awake()
  {
    EnsureRoot();
    var netView = GetComponent<ZNetView>();
    var isGhostPreview = ZNetView.m_forceDisableInit ||
                         (netView != null && netView.m_ghost);
    if (isGhostPreview)
    {
      ConfigureRailGhostPreview(gameObject);
      return;
    }

    RebuildChassis(null);
  }

  /// <summary>
  /// Rail hammer ghosts must retain their placement collider while hiding generated
  /// vehicle visuals and recipe-prefab children that are not part of the ghost preview.
  /// </summary>
  public static void ConfigureRailGhostPreview(GameObject vehiclePrefab)
  {
    if (vehiclePrefab == null) return;

    Transform? ghostContainer = null;
    var transforms = vehiclePrefab.GetComponentsInChildren<Transform>(true);
    for (var i = 0; i < transforms.Length; i++)
    {
      if (transforms[i].name == PrefabNames.GhostContainer)
      {
        ghostContainer = transforms[i];
        break;
      }
    }
    if (ghostContainer == null) return;

    ghostContainer.gameObject.SetActive(true);

    Transform? placementCollider = null;
    for (var i = 0; i < transforms.Length; i++)
    {
      var candidate = transforms[i];
      if (candidate.name == "placement_collider" &&
          candidate.IsChildOf(ghostContainer))
      {
        placementCollider = candidate;
        break;
      }
    }

    var allowed = new HashSet<Transform>();
    for (var current = placementCollider; current != null; current = current.parent)
    {
      allowed.Add(current);
    }
    if (placementCollider != null)
    {
      var placementDescendants = placementCollider.GetComponentsInChildren<Transform>(true);
      for (var i = 0; i < placementDescendants.Length; i++)
      {
        allowed.Add(placementDescendants[i]);
      }
    }

    var ghostTransforms = ghostContainer.GetComponentsInChildren<Transform>(true);
    for (var i = 0; i < ghostTransforms.Length; i++)
    {
      var child = ghostTransforms[i];
      if (child != ghostContainer && !allowed.Contains(child))
      {
        child.gameObject.SetActive(false);
      }
    }

    if (placementCollider != null)
    {
      placementCollider.gameObject.SetActive(true);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void Start()
  {
    EnsureRoot();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private VehicleManager? GetVehicleManager()
  {
    var manager = GetComponent<VehicleManager>();
    if (manager != null) return manager;
    return GetComponentInParent<VehicleManager>();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void EnsureRoot()
  {
    var targetParent = GetChassisParent();
    if (_chassisRoot != null)
    {
      if (_chassisRoot.parent != targetParent)
      {
        _chassisRoot.SetParent(targetParent, false);
        _chassisRoot.localPosition = Vector3.zero;
        _chassisRoot.localRotation = Quaternion.identity;
      }
      return;
    }

    var existing = targetParent.Find(ChassisRootName);
    if (existing != null)
    {
      _chassisRoot = existing;
      return;
    }

    var rootObj = new GameObject(ChassisRootName);
    rootObj.transform.SetParent(targetParent, false);
    rootObj.transform.localPosition = Vector3.zero;
    rootObj.transform.localRotation = Quaternion.identity;
    rootObj.layer = LayerHelpers.PieceLayer;
    _chassisRoot = rootObj.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private Transform GetChassisParent()
  {
    var manager = GetVehicleManager();
    if (manager != null && manager.PiecesController != null)
    {
      return manager.PiecesController.GetPiecesContainer();
    }

    return transform;
  }

  /// <summary>
  /// Rebuilds or repositions the pooled left and right rail thrusters inside the
  /// vehicle's pieces container to match the current local convex hull bounds of the rail vehicle.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  public void RebuildChassis(Bounds? localPieceBounds)
  {
    EnsureRoot();
    if (_chassisRoot == null) return;

    var layout = RailChassisLayoutCalculator.Calculate(localPieceBounds);
    var anchor = new Vector3(layout.CenterX, layout.BottomY, layout.CenterZ);

    if (layout.PlateColumns == _lastPlateCols &&
        layout.ThrusterRows == _lastThrusterRows &&
        Vector3.SqrMagnitude(anchor - _lastAnchor) < 0.0001f)
    {
      return;
    }

    _lastPlateCols = layout.PlateColumns;
    _lastThrusterRows = layout.ThrusterRows;
    _lastAnchor = anchor;

    SyncPool(
      _leftThrusterPool,
      LoadValheimVehicleAssets.RailThrusterLeft,
      layout.LeftThrusterLocalPositions,
      "RailThrusterLeft");

    SyncPool(
      _rightThrusterPool,
      LoadValheimVehicleAssets.RailThrusterRight,
      layout.RightThrusterLocalPositions,
      "RailThrusterRight");

    IgnoreThrusterCollisionsWithConvexHull();
    CacheThrusterBeamAnchors(layout.LeftThrusterLocalPositions, layout.RightThrusterLocalPositions);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void IgnoreThrusterCollisionsWithConvexHull()
  {
    var manager = GetVehicleManager();
    if (manager == null || manager.PiecesController == null) return;
    var hullApi = manager.PiecesController.convexHullComponent;
    if (hullApi == null || hullApi.convexHullMeshColliders == null) return;

    IgnorePoolCollisionsWithConvexHull(_leftThrusterPool, hullApi.convexHullMeshColliders);
    IgnorePoolCollisionsWithConvexHull(_rightThrusterPool, hullApi.convexHullMeshColliders);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private static void IgnorePoolCollisionsWithConvexHull(
    List<GameObject> pool,
    List<MeshCollider> convexColliders)
  {
    for (var i = 0; i < pool.Count; i++)
    {
      var item = pool[i];
      if (item == null) continue;
      var thrusterColliders = item.GetComponentsInChildren<Collider>(true);
      for (var c = 0; c < thrusterColliders.Length; c++)
      {
        var thrusterCollider = thrusterColliders[c];
        if (thrusterCollider == null) continue;
        for (var h = 0; h < convexColliders.Count; h++)
        {
          var convexCollider = convexColliders[h];
          if (convexCollider == null) continue;
          Physics.IgnoreCollision(convexCollider, thrusterCollider, true);
        }
      }
    }
  }

  private const string PlasmaEntranceName = "plasma_entrance";
  private const string PlasmaExitName = "plasma_exit";

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void CacheThrusterBeamAnchors(List<Vector3> leftPositions, List<Vector3> rightPositions)
  {
    if (leftPositions.Count == 0 || rightPositions.Count == 0)
    {
      _hasThrusterAnchors = false;
      return;
    }

    if (!TryResolvePlasmaEndpoints(_leftThrusterPool, out _localLeftThrusterRear, out _localLeftThrusterFront))
    {
      ComputeThrusterRailEndpoints(leftPositions, out _localLeftThrusterRear, out _localLeftThrusterFront);
    }

    if (!TryResolvePlasmaEndpoints(_rightThrusterPool, out _localRightThrusterRear, out _localRightThrusterFront))
    {
      ComputeThrusterRailEndpoints(rightPositions, out _localRightThrusterRear, out _localRightThrusterFront);
    }

    _hasThrusterAnchors = true;
  }

  /// <summary>
  /// Resolves the back-most <c>plasma_exit</c> (rear) and front-most <c>plasma_entrance</c> (front)
  /// top-level child transforms on active RailThrusterLeft/RailThrusterRight instances in chassis-local space.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private bool TryResolvePlasmaEndpoints(List<GameObject> pool, out Vector3 rear, out Vector3 front)
  {
    rear = Vector3.zero;
    front = Vector3.zero;
    if (_chassisRoot == null) return false;

    var foundRear = false;
    var foundFront = false;
    var minRearZ = float.PositiveInfinity;
    var maxFrontZ = float.NegativeInfinity;

    for (var i = 0; i < pool.Count; i++)
    {
      var item = pool[i];
      if (item == null || !item.activeSelf) continue;

      var exitTr = item.transform.Find(PlasmaExitName);
      if (exitTr != null)
      {
        var localExit = _chassisRoot.InverseTransformPoint(exitTr.position);
        if (!foundRear || localExit.z < minRearZ)
        {
          minRearZ = localExit.z;
          rear = localExit;
          foundRear = true;
        }
      }

      var entranceTr = item.transform.Find(PlasmaEntranceName);
      if (entranceTr != null)
      {
        var localEntrance = _chassisRoot.InverseTransformPoint(entranceTr.position);
        if (!foundFront || localEntrance.z > maxFrontZ)
        {
          maxFrontZ = localEntrance.z;
          front = localEntrance;
          foundFront = true;
        }
      }
    }

    return foundRear && foundFront;
  }

  public static void ComputeThrusterRailEndpoints(List<Vector3> positions, out Vector3 rear, out Vector3 front)
  {
    var first = positions[0];
    var minZ = first.z;
    var maxZ = first.z;
    var x = first.x;
    var y = first.y;

    for (var i = 1; i < positions.Count; i++)
    {
      var p = positions[i];
      if (p.z < minZ) minZ = p.z;
      if (p.z > maxZ) maxZ = p.z;
    }

    rear = new Vector3(x, y, minZ - ThrusterHalfLength);
    front = new Vector3(x, y, maxZ + ThrusterHalfLength);
  }

  /// <summary>
  /// Position-preserving pool sync: already-existing active instances whose local position
  /// matches a target position stay untouched in-place when the thruster visuals expand.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private void SyncPool(
    List<GameObject> pool,
    GameObject? sourcePrefab,
    List<Vector3> positions,
    string namePrefix)
  {
    if (_chassisRoot == null) return;

    if (sourcePrefab == null)
    {
      LoggerProvider.LogWarning($"[RailVehicleChassisController] Missing prefab for {namePrefix}; skipping visual generation.");
      for (var i = 0; i < pool.Count; i++)
      {
        if (pool[i] != null) pool[i].SetActive(false);
      }
      return;
    }

    // Track which target positions are already satisfied by an active in-place instance
    var satisfiedTargets = new HashSet<int>();
    var reusable = new List<GameObject>();

    for (var i = 0; i < pool.Count; i++)
    {
      var item = pool[i];
      if (item == null) continue;

      if (item.activeSelf)
      {
        var matchedIndex = -1;
        for (var t = 0; t < positions.Count; t++)
        {
          if (satisfiedTargets.Contains(t)) continue;
          if (Vector3.SqrMagnitude(item.transform.localPosition - positions[t]) < 0.0001f)
          {
            matchedIndex = t;
            break;
          }
        }

        if (matchedIndex >= 0)
        {
          // Keep this existing floor/thruster completely untouched in-place
          satisfiedTargets.Add(matchedIndex);
          continue;
        }
      }

      reusable.Add(item);
    }

    // Fill any remaining (newly expanded) target positions from reusable pool or instantiate new
    var reuseIdx = 0;
    for (var t = 0; t < positions.Count; t++)
    {
      if (satisfiedTargets.Contains(t)) continue;

      GameObject item;
      if (reuseIdx < reusable.Count)
      {
        item = reusable[reuseIdx++];
      }
      else
      {
        item = Instantiate(sourcePrefab, _chassisRoot, false);
        item.name = $"{namePrefix}_{pool.Count}";
        SanitizeThrusterInstance(item);
        pool.Add(item);
      }

      item.transform.localPosition = positions[t];
      item.transform.localRotation = Quaternion.identity;
      if (!item.activeSelf) item.SetActive(true);
    }

    // Deactivate any leftover unused instances
    for (var i = reuseIdx; i < reusable.Count; i++)
    {
      if (reusable[i] != null && reusable[i].activeSelf)
      {
        reusable[i].SetActive(false);
      }
    }
  }

  /// <summary>
  /// Strips snappoints, rigidbodies, and Valheim networked/damageable components while
  /// preserving walkable colliders on the piece layer so players can stand and jump on
  /// the rail thrusters without phasing through.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and GameObject/Collider/Transform API glue.")]
  private static void SanitizeThrusterInstance(GameObject instance)
  {
    foreach (var nv in instance.GetComponentsInChildren<ZNetView>(true))
    {
      if (nv != null) DestroyImmediate(nv);
    }

    foreach (var zst in instance.GetComponentsInChildren<ZSyncTransform>(true))
    {
      if (zst != null) DestroyImmediate(zst);
    }

    foreach (var wnt in instance.GetComponentsInChildren<WearNTear>(true))
    {
      if (wnt != null) DestroyImmediate(wnt);
    }

    foreach (var piece in instance.GetComponentsInChildren<Piece>(true))
    {
      if (piece != null) DestroyImmediate(piece);
    }

    foreach (var rb in instance.GetComponentsInChildren<Rigidbody>(true))
    {
      if (rb != null) DestroyImmediate(rb);
    }

    foreach (var tr in instance.GetComponentsInChildren<Transform>(true))
    {
      if (tr == null) continue;
      if (tr.CompareTag("snappoint"))
      {
        DestroyImmediate(tr.gameObject);
        continue;
      }
      tr.gameObject.layer = LayerHelpers.PieceLayer;
    }
  }
}
