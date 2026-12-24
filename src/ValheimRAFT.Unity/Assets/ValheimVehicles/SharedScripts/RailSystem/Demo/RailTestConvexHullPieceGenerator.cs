using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Replicates <see cref="ConvexHullTestGenerator"/>'s real-piece spawning and live
  /// convex hull regeneration for <see cref="RailTestRailHarness"/> / RailNetworkTesting.unity.
  /// Tracks position/rotation sync deltas and hull center drift between the moving rail
  /// vehicle root, its <see cref="BasePiecesController"/> container, and generated hull meshes.
  /// </summary>
  public class RailTestConvexHullPieceGenerator : MonoBehaviour
  {
    private const string DefaultPiecesContainerName = "RailTestPiecesContainer";
    private const string DefaultConvexHullParentName = "RailTestConvexHullParent";
    private const string DefaultCarId = "scene_railcar";
    private const float SyncJitterWarnThreshold = 0.05f;
    private const float RotationJitterWarnThresholdDeg = 0.5f;

    [Header("Generation Settings (Matches ConvexHullTestGenerator)")]
    public bool HasResyncFixedUpdate = true;
    public bool HasTestPieceGeneration = true;
    public float DebouncedUpdateInterval = 0.75f;
    public float PieceGeneratorInterval = 0.25f;
    public int maxPiecesToAdd = 12;
    public int BatchAddSize = 2;
    public int MaxXGeneration = 1;
    public int MaxYGeneration = 1;
    public int MaxZGeneration = 2;
    public float distanceThreshold = 0.2f;
    public bool useWorld = true;
    public Vector3 transformPreviewOffset = Vector3.zero;
    public bool CenterPiecesOnVehicle = true;
    public ConvexHullAPI.PreviewModes PreviewMode = ConvexHullAPI.PreviewModes.Debug;
    public Material? ConvexHullPreviewMaterial;

    [Header("Sync & Rail Bounds Settings")]
    public bool SyncPiecesInFixedUpdate = true;
    public bool UpdateRailCarBoundsOnRegenerate = true;
    public bool LogJitterWarnings = true;

    [Header("Real Piece Prefabs & Scene References")]
    public GameObject? prefabFloorPiece;
    public GameObject? prefabWallPiece;
    public Transform? RailVehicleRoot;
    public GameObject? PiecesParentObj;
    public GameObject? convexHullParentGameObject;
    public BasePiecesController? basePiecesController;
    public ConvexHullAPI? convexHullAPI;
    public RailTestRailHarness? RailHarness;

    [Header("Live Telemetry (Read-Only)")]
    public int GeneratedPieceCount;
    public int HullRegenerationCount;
    public float PieceRootPositionDelta;
    public float MaxPieceRootPositionDelta;
    public float PieceRootRotationDeltaDegrees;
    public float MaxPieceRootRotationDeltaDegrees;
    public float HullCenterOffsetFromRoot;
    public Bounds LastConvexHullBounds;
    public int JitterSampleCount;
    public int JitterWarningCount;

    private readonly List<GameObject> _spawnedPieces = new();
    private readonly List<GameObject> _childBuffer = new();
    private readonly List<Collider> _pieceCollidersBuffer = new();
    private readonly List<Collider> _vehicleCollidersBuffer = new();

    private Rigidbody? _rootRigidbody;
    private Rigidbody? _piecesRigidbody;
    private float _lastHullUpdate;
    private float _lastPieceGeneratorUpdate;
    private bool _hasCalledFirstGenerate;
    private bool _initialized;
    private int _xOffset;
    private int _yOffset;
    private int _zOffset;

    public IReadOnlyList<GameObject> SpawnedPieces => _spawnedPieces;

    public void Initialize(
      Transform? railVehicleRoot,
      RailTestRailHarness? railHarness,
      GameObject? floorPiecePrefab,
      GameObject? wallPiecePrefab)
    {
      if (railVehicleRoot != null) RailVehicleRoot = railVehicleRoot;
      if (railHarness != null) RailHarness = railHarness;
      if (floorPiecePrefab != null) prefabFloorPiece = floorPiecePrefab;
      if (wallPiecePrefab != null) prefabWallPiece = wallPiecePrefab;

      EnsureHierarchyAndComponents();
      SyncAPIProperties();
      _initialized = true;
    }

    private void Start()
    {
      if (!_initialized)
      {
        EnsureHierarchyAndComponents();
        SyncAPIProperties();
        _initialized = true;
      }
    }

    private void EnsureHierarchyAndComponents()
    {
      if (RailVehicleRoot == null) return;

      _rootRigidbody = RailVehicleRoot.GetComponent<Rigidbody>();
      if (_rootRigidbody == null)
      {
        _rootRigidbody = RailVehicleRoot.gameObject.AddComponent<Rigidbody>();
        _rootRigidbody.isKinematic = true;
        _rootRigidbody.useGravity = false;
      }

      if (PiecesParentObj == null)
      {
        var existing = RailVehicleRoot.Find(DefaultPiecesContainerName);
        if (existing != null)
        {
          PiecesParentObj = existing.gameObject;
        }
        else
        {
          PiecesParentObj = new GameObject(DefaultPiecesContainerName);
          PiecesParentObj.transform.SetParent(RailVehicleRoot, false);
          PiecesParentObj.transform.localPosition = Vector3.zero;
          PiecesParentObj.transform.localRotation = Quaternion.identity;
        }
      }

      _piecesRigidbody = PiecesParentObj.GetComponent<Rigidbody>();
      if (_piecesRigidbody == null)
      {
        _piecesRigidbody = PiecesParentObj.AddComponent<Rigidbody>();
      }

      _piecesRigidbody.isKinematic = true;
      _piecesRigidbody.useGravity = false;

      if (convexHullAPI == null)
      {
        convexHullAPI = PiecesParentObj.GetComponent<ConvexHullAPI>();
        if (convexHullAPI == null)
        {
          convexHullAPI = PiecesParentObj.AddComponent<ConvexHullAPI>();
        }
      }

      if (basePiecesController == null)
      {
        basePiecesController = PiecesParentObj.GetComponent<BasePiecesController>();
        if (basePiecesController == null)
        {
          basePiecesController = PiecesParentObj.AddComponent<BasePiecesController>();
        }
      }

      basePiecesController.m_convexHullAPI = convexHullAPI;
      basePiecesController.m_localRigidbody = _piecesRigidbody;
      basePiecesController.m_syncRigidbody = _rootRigidbody;
      basePiecesController.m_shouldSync = SyncPiecesInFixedUpdate;

      if (convexHullParentGameObject == null)
      {
        var existingHull = RailVehicleRoot.Find(DefaultConvexHullParentName);
        if (existingHull != null)
        {
          convexHullParentGameObject = existingHull.gameObject;
        }
        else
        {
          convexHullParentGameObject = new GameObject(DefaultConvexHullParentName);
          convexHullParentGameObject.transform.SetParent(RailVehicleRoot, false);
          convexHullParentGameObject.transform.localPosition = Vector3.zero;
          convexHullParentGameObject.transform.localRotation = Quaternion.identity;
        }
      }

      convexHullAPI.parentTransform = convexHullParentGameObject.transform;
      convexHullAPI.PreviewParent = PiecesParentObj.transform;
      convexHullAPI.m_rigidbody = _piecesRigidbody;
      convexHullAPI.PreviewMode = PreviewMode;
      if (ConvexHullPreviewMaterial != null)
      {
        convexHullAPI.m_fallbackMaterial = ConvexHullPreviewMaterial;
        ConvexHullAPI.DebugMaterial = ConvexHullPreviewMaterial;
        ConvexHullAPI.BubbleMaterial = ConvexHullPreviewMaterial;
      }
      convexHullAPI.AddLocalPhysicMaterial(0.01f, 0.01f);
      ConvexHullAPI.BubbleMaterialColor = new Color(0f, 1f, 1f, 0.25f);
      ConvexHullAPI.DebugMaterialColor = new Color(1f, 0.9f, 0.2f, 0.28f);
    }

    public void SyncAPIProperties()
    {
      ConvexHullAPI.UseWorld = useWorld;
      if (convexHullAPI == null) return;

      convexHullAPI.PreviewMode = PreviewMode;
      convexHullAPI.transformPreviewOffset = transformPreviewOffset;
      if (ConvexHullPreviewMaterial != null)
      {
        convexHullAPI.m_fallbackMaterial = ConvexHullPreviewMaterial;
        if (ConvexHullAPI.DebugMaterial == null) ConvexHullAPI.DebugMaterial = ConvexHullPreviewMaterial;
        if (ConvexHullAPI.BubbleMaterial == null) ConvexHullAPI.BubbleMaterial = ConvexHullPreviewMaterial;
      }
      if (PiecesParentObj != null)
      {
        convexHullAPI.PreviewParent = PiecesParentObj.transform;
      }
      if (basePiecesController != null)
      {
        basePiecesController.m_shouldSync = SyncPiecesInFixedUpdate;
      }
    }

    public void FixedUpdate()
    {
      if (RailVehicleRoot == null || PiecesParentObj == null) return;

      SyncAPIProperties();

      var canRunGenerate = AdvanceDebounce(ref _lastHullUpdate, DebouncedUpdateInterval, Time.fixedDeltaTime);
      var canRunPieceGenerator = AdvanceDebounce(ref _lastPieceGeneratorUpdate, PieceGeneratorInterval, Time.fixedDeltaTime);

      if (HasTestPieceGeneration && canRunPieceGenerator)
      {
        AddPieceBatch();
      }

      if (!_hasCalledFirstGenerate || (HasResyncFixedUpdate && canRunGenerate))
      {
        Generate();
        _hasCalledFirstGenerate = true;
      }

      SampleSyncJitter();
    }

    public void LateUpdate()
    {
      if (RailVehicleRoot == null || PiecesParentObj == null) return;

      if (!SyncPiecesInFixedUpdate)
      {
        PiecesParentObj.transform.SetPositionAndRotation(RailVehicleRoot.position, RailVehicleRoot.rotation);
      }

      SampleSyncJitter();
    }

    public static bool AdvanceDebounce(ref float accumulator, float interval, float deltaTime)
    {
      if (accumulator > interval)
      {
        accumulator = 0f;
        return true;
      }

      accumulator += deltaTime;
      return false;
    }

    public void SampleSyncJitter()
    {
      if (RailVehicleRoot == null || PiecesParentObj == null) return;

      PieceRootPositionDelta = Vector3.Distance(RailVehicleRoot.position, PiecesParentObj.transform.position);
      PieceRootRotationDeltaDegrees = Quaternion.Angle(RailVehicleRoot.rotation, PiecesParentObj.transform.rotation);

      if (PieceRootPositionDelta > MaxPieceRootPositionDelta)
      {
        MaxPieceRootPositionDelta = PieceRootPositionDelta;
      }

      if (PieceRootRotationDeltaDegrees > MaxPieceRootRotationDeltaDegrees)
      {
        MaxPieceRootRotationDeltaDegrees = PieceRootRotationDeltaDegrees;
      }

      if (convexHullAPI != null && LastConvexHullBounds.size.sqrMagnitude > 0.0001f)
      {
        var worldCenter = PiecesParentObj.transform.TransformPoint(LastConvexHullBounds.center);
        HullCenterOffsetFromRoot = Vector3.Distance(worldCenter, RailVehicleRoot.position);
      }
      else
      {
        HullCenterOffsetFromRoot = 0f;
      }

      JitterSampleCount++;
      if (LogJitterWarnings &&
          (PieceRootPositionDelta > SyncJitterWarnThreshold ||
           PieceRootRotationDeltaDegrees > RotationJitterWarnThresholdDeg))
      {
        JitterWarningCount++;
        RailTestDiagnostics.Write(
          $"HULL_SYNC_JITTER posDelta={PieceRootPositionDelta:F4}m maxPos={MaxPieceRootPositionDelta:F4}m " +
          $"rotDelta={PieceRootRotationDeltaDegrees:F3}deg maxRot={MaxPieceRootRotationDeltaDegrees:F3}deg " +
          $"fixedSync={SyncPiecesInFixedUpdate} pieces={GeneratedPieceCount}");
      }
    }

    public void ResetJitterTelemetry()
    {
      PieceRootPositionDelta = 0f;
      MaxPieceRootPositionDelta = 0f;
      PieceRootRotationDeltaDegrees = 0f;
      MaxPieceRootRotationDeltaDegrees = 0f;
      HullCenterOffsetFromRoot = 0f;
      JitterSampleCount = 0;
      JitterWarningCount = 0;
    }

    /// <summary>
    /// Grid offset generator matching <see cref="ConvexHullTestGenerator.GetPieceOffset"/>.
    /// </summary>
    public Vector3? GetPieceOffset()
    {
      if (_yOffset > MaxYGeneration)
      {
        return null;
      }

      var centerX = CenterPiecesOnVehicle ? MaxXGeneration * 2f : 0f;
      var centerZ = CenterPiecesOnVehicle ? MaxZGeneration * 2f : 0f;
      var currentVector = new Vector3(4f * _xOffset - centerX, 4f * _yOffset, 4f * _zOffset - centerZ);

      if (_zOffset > MaxZGeneration)
      {
        _zOffset = 0;
        _xOffset = 0;
        _yOffset += 1;
      }

      if (_xOffset > MaxXGeneration)
      {
        _xOffset = 0;
        _zOffset += 1;
      }
      else
      {
        _xOffset += 1;
      }

      return currentVector;
    }

    public GameObject? InstantiatePiece(GameObject prefab)
    {
      if (prefab == null || PiecesParentObj == null) return null;

      var localPosition = GetPieceOffset();
      if (localPosition == null) return null;

      var piece = Instantiate(prefab, PiecesParentObj.transform, false);
      piece.transform.localPosition = localPosition.Value;
      piece.transform.localRotation = Quaternion.identity;

      var pieceBody = piece.GetComponent<Rigidbody>();
      if (pieceBody != null)
      {
        pieceBody.isKinematic = true;
        pieceBody.useGravity = false;
      }

      if (basePiecesController != null)
      {
        basePiecesController.OnPieceAdded(piece);
      }

      _spawnedPieces.Add(piece);
      GeneratedPieceCount = _spawnedPieces.Count;
      return piece;
    }

    [ContextMenu("Add Piece Batch")]
    public int AddPieceBatch()
    {
      if (prefabFloorPiece == null && prefabWallPiece == null) return 0;
      if (_spawnedPieces.Count >= maxPiecesToAdd) return 0;

      var added = 0;
      while (added < BatchAddSize && _spawnedPieces.Count < maxPiecesToAdd)
      {
        if (prefabFloorPiece != null && _spawnedPieces.Count < maxPiecesToAdd)
        {
          if (InstantiatePiece(prefabFloorPiece) == null) break;
          added++;
        }

        if (prefabWallPiece != null && _spawnedPieces.Count < maxPiecesToAdd)
        {
          if (InstantiatePiece(prefabWallPiece) == null) break;
          added++;
        }
      }

      if (added > 0 && basePiecesController != null)
      {
        basePiecesController.RequestBoundsRebuild();
        RailTestDiagnostics.Write(
          $"HULL_PIECES_ADDED added={added} total={_spawnedPieces.Count} max={maxPiecesToAdd}");
      }

      return added;
    }

    [ContextMenu("Generate Mesh")]
    public void Generate()
    {
      if (RailVehicleRoot == null || PiecesParentObj == null || convexHullParentGameObject == null || convexHullAPI == null)
      {
        return;
      }

      SyncAPIProperties();
      EnsurePiecesAlignedWithRoot();

      _childBuffer.Clear();
      var allChildren = ConvexHullAPI.GetAllChildGameObjects(PiecesParentObj);
      for (var i = 0; i < allChildren.Count; i++)
      {
        var go = allChildren[i];
        if (go == null || !go.activeInHierarchy) continue;
        if (go.name.Contains(ConvexHullAPI.MeshNamePrefix)) continue;
        if (go.name.StartsWith("VehicleShip", StringComparison.Ordinal)) continue;
        _childBuffer.Add(go);
      }

      var offset = _piecesRigidbody != null
        ? convexHullParentGameObject.transform.position - _piecesRigidbody.worldCenterOfMass
        : Vector3.zero;

      convexHullAPI.GenerateMeshesFromChildColliders(
        convexHullParentGameObject,
        offset,
        distanceThreshold,
        _childBuffer);

      LastConvexHullBounds = convexHullAPI.GetConvexHullBounds(true);
      HullRegenerationCount++;

      if (UpdateRailCarBoundsOnRegenerate && RailHarness != null && LastConvexHullBounds.size.sqrMagnitude > 0.0001f)
      {
        RailHarness.UpdateVehicleBounds(LastConvexHullBounds);
      }

      if (basePiecesController != null)
      {
        basePiecesController.RebuildBounds();
      }

      IgnoreInternalCollisions();

      RailTestDiagnostics.Write(
        $"HULL_REGEN count={HullRegenerationCount} pieces={GeneratedPieceCount} " +
        $"boundsCenter={LastConvexHullBounds.center} boundsSize={LastConvexHullBounds.size} " +
        $"posDelta={PieceRootPositionDelta:F4}m rotDelta={PieceRootRotationDeltaDegrees:F3}deg");
    }

    private void EnsurePiecesAlignedWithRoot()
    {
      if (RailVehicleRoot == null || PiecesParentObj == null) return;
      if (PiecesParentObj.transform.root.rotation != RailVehicleRoot.root.rotation)
      {
        Debug.LogWarning(
          "[RailTestConvexHull] PiecesParentObj root rotation differs from RailVehicleRoot; force-aligning.");
        PiecesParentObj.transform.root.rotation = RailVehicleRoot.root.rotation;
      }
    }

    private void IgnoreInternalCollisions()
    {
      if (PiecesParentObj == null || RailVehicleRoot == null) return;

      _pieceCollidersBuffer.Clear();
      PiecesParentObj.GetComponentsInChildren(true, _pieceCollidersBuffer);
      _vehicleCollidersBuffer.Clear();
      RailVehicleRoot.GetComponentsInChildren(true, _vehicleCollidersBuffer);

      for (var i = 0; i < _pieceCollidersBuffer.Count; i++)
      {
        var a = _pieceCollidersBuffer[i];
        if (a == null) continue;
        for (var j = i + 1; j < _pieceCollidersBuffer.Count; j++)
        {
          var b = _pieceCollidersBuffer[j];
          if (b != null) Physics.IgnoreCollision(a, b, true);
        }

        for (var j = 0; j < _vehicleCollidersBuffer.Count; j++)
        {
          var b = _vehicleCollidersBuffer[j];
          if (b != null && b != a) Physics.IgnoreCollision(a, b, true);
        }
      }
    }

    [ContextMenu("Clear Pieces And Reset")]
    public void ClearPiecesAndReset()
    {
      for (var i = _spawnedPieces.Count - 1; i >= 0; i--)
      {
        var piece = _spawnedPieces[i];
        if (piece == null) continue;
        if (basePiecesController != null)
        {
          basePiecesController.OnPieceRemoved(piece);
        }
        DebugUnityHelpers.AdaptiveDestroy(piece);
      }

      _spawnedPieces.Clear();
      GeneratedPieceCount = 0;
      _xOffset = 0;
      _yOffset = 0;
      _zOffset = 0;
      _lastHullUpdate = 0f;
      _lastPieceGeneratorUpdate = 0f;
      _hasCalledFirstGenerate = false;
      HullRegenerationCount = 0;
      LastConvexHullBounds = new Bounds(Vector3.zero, Vector3.zero);
      ResetJitterTelemetry();

      if (convexHullAPI != null)
      {
        convexHullAPI.DestroyAllConvexMeshes();
      }
    }

    public void OnDisable()
    {
      if (convexHullAPI != null)
      {
        convexHullAPI.DestroyAllConvexMeshes();
      }
    }

    public static string DefaultCarIdValue => DefaultCarId;
  }
}
