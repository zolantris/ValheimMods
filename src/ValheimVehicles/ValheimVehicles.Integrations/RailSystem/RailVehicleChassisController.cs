using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Manages the visual-only, buildable bottom chassis of a Rail Vehicle:
/// a centered grid of 4x4 iron plates flanked by left/right 1x1x8 rail thrusters
/// that expands dynamically as the vehicle's piece bounds grow.
/// Also implements Hoverable/Interactable so any player can Shift+E delete
/// the empty rail vehicle when it has 0 pieces.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class RailVehicleChassisController : MonoBehaviour, Hoverable, Interactable
{
  public static readonly List<RailVehicleChassisController> ActiveInstances = new();

  private const string ChassisRootName = "RailChassisRoot";
  private const float ThrusterHalfLength = 4f;

  private Transform? _chassisRoot;
  private Piece? _chassisPiece;
  private readonly List<GameObject> _platePool = new();
  private readonly List<GameObject> _leftThrusterPool = new();
  private readonly List<GameObject> _rightThrusterPool = new();
  private readonly List<GameObject> _hoistedSnapPoints = new();

  private int _lastPlateCols = -1;
  private int _lastThrusterRows = -1;
  private Vector3 _lastAnchor = new(float.NaN, float.NaN, float.NaN);
  private bool _hasThrusterAnchors;
  private Vector3 _localLeftThrusterRear;
  private Vector3 _localLeftThrusterFront;
  private Vector3 _localRightThrusterRear;
  private Vector3 _localRightThrusterFront;

  private void OnEnable()
  {
    if (!ActiveInstances.Contains(this))
    {
      ActiveInstances.Add(this);
    }
  }

  private void OnDisable()
  {
    ActiveInstances.Remove(this);
  }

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

  private void Awake()
  {
    EnsureRoot();
    RebuildChassis(null);
  }

  private void Start()
  {
    EnsureRoot();
  }

  private VehicleManager? GetVehicleManager()
  {
    return GetComponent<VehicleManager>() ?? GetComponentInParent<VehicleManager>();
  }

  public bool IsEmptyRailVehicle()
  {
    var manager = GetVehicleManager();
    if (manager == null || manager.PiecesController == null) return false;
    return RailSelfDestructPolicy.CanZeroPieceShiftDelete(
      manager.IsRailVehicle,
      manager.PiecesController.GetPieceCount());
  }

  public bool TryDestroyEmptyRailVehicle()
  {
    if (!IsEmptyRailVehicle()) return false;
    var manager = GetVehicleManager();
    if (manager == null) return false;
    return VehicleSelfDestructController.StartSelfDestruct(manager);
  }

  public string GetHoverText()
  {
    if (!IsEmptyRailVehicle()) return string.Empty;
    return Localization.instance.Localize(
      "Rail Vehicle Frame (0 pieces)\n[<color=yellow><b>Shift + $KEY_Use</b></color>] Delete Rail Vehicle");
  }

  public string GetHoverName()
  {
    return IsEmptyRailVehicle() ? "Rail Vehicle Frame" : string.Empty;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || !IsEmptyRailVehicle()) return false;

    var shiftHeld = alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    if (!shiftHeld) return false;

    var manager = GetVehicleManager();
    if (manager == null) return false;

    return VehicleSelfDestructController.StartSelfDestruct(manager);
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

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
      EnsureInteractProxy(_chassisRoot.gameObject);
      return;
    }

    var rootObj = new GameObject(ChassisRootName);
    rootObj.transform.SetParent(targetParent, false);
    rootObj.transform.localPosition = Vector3.zero;
    rootObj.transform.localRotation = Quaternion.identity;
    rootObj.layer = LayerHelpers.PieceLayer;
    EnsureInteractProxy(rootObj);
    _chassisRoot = rootObj.transform;
  }

  private Transform GetChassisParent()
  {
    var manager = GetVehicleManager();
    if (manager != null && manager.PiecesController != null)
    {
      return manager.PiecesController.GetPiecesContainer();
    }

    return transform;
  }

  private void EnsureInteractProxy(GameObject rootObj)
  {
    var proxy = rootObj.GetComponent<RailChassisInteractProxy>() ??
                rootObj.AddComponent<RailChassisInteractProxy>();
    proxy.Controller = this;

    _chassisPiece = rootObj.GetComponent<Piece>() ?? rootObj.AddComponent<Piece>();
    ConfigureChassisPiece(_chassisPiece);
  }

  /// <summary>
  /// Rebuilds or repositions the pooled iron floor plates and rail thrusters
  /// to match the current local piece bounds of the rail vehicle.
  /// </summary>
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
      _platePool,
      LoadValheimVehicleAssets.HullFloor4X4IronAsset,
      layout.PlateLocalPositions,
      "RailChassisPlate");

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

    CacheThrusterBeamAnchors(layout.LeftThrusterLocalPositions, layout.RightThrusterLocalPositions);
    RegenerateHoistedSnapPoints();
    UpdateChassisRemovableState();
  }

  private const string PlasmaEntranceName = "plasma_entrance";
  private const string PlasmaExitName = "plasma_exit";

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

  private static void ComputeThrusterRailEndpoints(List<Vector3> positions, out Vector3 rear, out Vector3 front)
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
  /// Valheim's Piece.GetSnapPoints only inspects direct children of the Piece transform.
  /// Hoists all "snappoint" transforms from active iron floor plates (and thrusters) up to
  /// direct children of RailChassisRoot so Valheim's build hammer snaps cleanly.
  /// </summary>
  private void RegenerateHoistedSnapPoints()
  {
    if (_chassisRoot == null) return;

    for (var i = 0; i < _hoistedSnapPoints.Count; i++)
    {
      if (_hoistedSnapPoints[i] != null)
      {
        Destroy(_hoistedSnapPoints[i]);
      }
    }
    _hoistedSnapPoints.Clear();

    HoistSnapPointsFromPool(_platePool);
    HoistSnapPointsFromPool(_leftThrusterPool);
    HoistSnapPointsFromPool(_rightThrusterPool);
  }

  private void HoistSnapPointsFromPool(List<GameObject> pool)
  {
    if (_chassisRoot == null) return;

    for (var i = 0; i < pool.Count; i++)
    {
      var item = pool[i];
      if (item == null || !item.activeSelf) continue;

      foreach (var tr in item.GetComponentsInChildren<Transform>(true))
      {
        if (tr == null || !tr.CompareTag("snappoint")) continue;

        var localPos = _chassisRoot.InverseTransformPoint(tr.position);
        var snapObj = new GameObject(tr.name);
        snapObj.tag = "snappoint";
        snapObj.transform.SetParent(_chassisRoot, false);
        snapObj.transform.localPosition = localPos;
        snapObj.transform.localRotation = Quaternion.identity;
        snapObj.SetActive(false); // Valheim snappoints are inactive GameObjects tagged "snappoint"
        _hoistedSnapPoints.Add(snapObj);
      }
    }
  }

  private void UpdateChassisRemovableState()
  {
    if (_chassisPiece != null)
    {
      _chassisPiece.m_canBeRemoved = IsEmptyRailVehicle();
    }
  }

  /// <summary>
  /// Position-preserving pool sync: already-existing active instances whose local position
  /// matches a target position stay untouched in-place so players standing on them never
  /// experience a physics drop when the chassis expands.
  /// </summary>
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
        SanitizeVisualOnlyInstance(item);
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
  /// Strips Valheim networked/damageable components so the generated chassis
  /// acts purely as a visual + buildable surface without ZDOs or WearNTear.
  /// </summary>
  private static void SanitizeVisualOnlyInstance(GameObject instance)
  {
    foreach (var nv in instance.GetComponentsInChildren<ZNetView>(true))
    {
      if (nv != null) DestroyImmediate(nv);
    }

    foreach (var zst in instance.GetComponentsInChildren<ZSyncTransform>(true))
    {
      if (zst != null) DestroyImmediate(zst);
    }

    // Strip WearNTear and child Piece components so Valheim never NREs on a WearNTear
    // with m_nview == null; snappoints are hoisted to RailChassisRoot's single Piece instead.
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

    // Set layer to PieceLayer so players stand solidly on the chassis and build raycasts snap to it
    foreach (var tr in instance.GetComponentsInChildren<Transform>(true))
    {
      if (tr != null) tr.gameObject.layer = LayerHelpers.PieceLayer;
    }
  }

  private static void ConfigureChassisPiece(Piece piece)
  {
    piece.m_name = "$valheim_vehicles_rail_platform";
    piece.m_description = "$valheim_vehicles_rail_platform_desc";
    piece.m_icon = LoadValheimVehicleAssets.VehicleSprites != null
      ? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.LandVehicle)
      : null;
    if (LoadValheimAssets.woodFloorPiece != null)
    {
      piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    }
    piece.m_canBeRemoved = false;
    piece.m_resources = System.Array.Empty<Piece.Requirement>();
    piece.m_primaryTarget = false;
    piece.m_randomTarget = false;
    piece.m_targetNonPlayerBuilt = false;
  }
}

/// <summary>
/// Attached to <c>RailChassisRoot</c> under <see cref="VehiclePiecesController"/> so
/// Valheim's <c>GetComponentInParent&lt;Hoverable/Interactable&gt;()</c> on chassis colliders
/// routes to <see cref="RailVehicleChassisController"/>.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class RailChassisInteractProxy : MonoBehaviour, Hoverable, Interactable
{
  public RailVehicleChassisController? Controller { get; set; }

  public string GetHoverText() => Controller != null ? Controller.GetHoverText() : string.Empty;
  public string GetHoverName() => Controller != null ? Controller.GetHoverName() : string.Empty;
  public float GetHoverOffset() => Controller != null ? Controller.GetHoverOffset() : 0f;
  public bool Interact(Humanoid user, bool hold, bool alt) => Controller != null && Controller.Interact(user, hold, alt);
  public bool UseItem(Humanoid user, ItemDrop.ItemData item) => Controller != null && Controller.UseItem(user, item);
}
