#region

  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Linq;
  using Unity.Collections;
  using UnityEngine;
  using ValheimVehicles.Serialization;
  using ValheimVehicles.Shared.Constants;
  using Zolantris.ModUtils;
  using Debug = UnityEngine.Debug;

#endregion

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
  namespace ValheimVehicles.SharedScripts
  {
    /// <summary>
    /// This is meant to be extended for VehiclePiecesController, allowing non-Valheim asset replication of movement without all other piece logic.
    /// </summary>
    public class BasePiecesController : MonoBehaviour
    {

      public enum HullGenerationMode
      {
        ConvexHullForeground, // works but a bit Heavy. Very accurate collisions.
        ConvexHullBackground // not supported yet
      }

      public static GameObject m_convexHullJobHandlerObj;
      public static float RebuildPieceMinDelay = 0.1f;
      public static float RebuildPieceMaxDelay = 60f;
      internal static float RebuildBoundsDelayPerPiece = 0.02f;

      // unstable for now
      public bool UNSTABLE_canUpdateVehicleCentral = false;

      public static bool isBasicHullCalculation = false;

      public static int clusterThreshold = 500;
      public Rigidbody m_syncRigidbody;
      public Rigidbody m_localRigidbody;

      public bool m_shouldSync = true;
      public Vector3 convexAPIThresholdDistance = Vector3.one;

      /// <summary>
      /// TODO this might not be set.
      /// </summary>
      public List<Collider> vehicleCollidersToIgnore = new();
      public ConvexHullAPI m_convexHullAPI;
      public MeshClusterController m_meshClusterComponent;
      public int pieceDataChangeIndex;

      public bool HasClusterMeshesEnabled;
      public int MinClusterThreshold = 500;

      // convexJobHandler is used for scheduling all piece updates.
      public ConvexHullJobHandler m_convexHullJobHandler;

      public HullGenerationMode selectedHullGenerationMode = HullGenerationMode.ConvexHullForeground;

      private readonly ConvexHullCalculator m_convexHullCalculator = new();

      public readonly Dictionary<GameObject, PrefabPieceData> m_prefabPieceDataItems = new();
      internal int _lastPieceRevision = 1;

      // for bounds and piece building revisions.
      internal int _lastRebuildItemCount;
      // revisions must be different
      internal int _lastRebuildPieceRevision = -1;

      internal float _lastRebuildTime;
      internal Coroutine? _rebuildBoundsRoutineInstance;

      // collision logic
      internal bool _shouldUpdatePieceColliders;
      internal bool _shouldUpdateVehicleColliders;

      // boolean for detecting bounds rebuilds so owner can be guarded.
      internal bool isRebuildingVehicle = false;

      public virtual bool IsInitialPieceActivationComplete
      {
        get;
        set;
      }
      private List<Vector3> normals = new();
      private List<int> tris = new();

      private List<Vector3> verts = new();
      public global::Zolantris.ModUtils.Interfaces.ILandVehicleController? LandMovementController { get; set; }

      public List<GameObject> convexHullMeshes =>
        m_convexHullAPI.convexHullMeshes;
      public List<GameObject> convexHullTriggerMeshes =>
        m_convexHullAPI.convexHullTriggerMeshes;

      public bool enableOriginRecentering = true;
      public bool recenterOnlyXZ = true;
      public float originShiftMinDistance = 0.01f;

      /// <summary>
      /// Fired after piece transforms have been shifted in local space.
      /// Payload = the local origin shift that was applied.
      /// Consumers should usually subtract this from their stored local offsets.
      /// </summary>
      public event Action<Vector3>? OnLocalOriginShiftApplied;

      public virtual bool IsActivationComplete
      {
        get;
      }

      public virtual void Awake()
      {
        m_convexHullAPI = GetComponent<ConvexHullAPI>();
        if (!m_convexHullAPI)
        {
          m_convexHullAPI = gameObject.AddComponent<ConvexHullAPI>();
        }
        if (!m_meshClusterComponent)
        {
          m_meshClusterComponent = gameObject.AddComponent<MeshClusterController>();
        }

        m_localRigidbody = GetComponent<Rigidbody>();
        TryAddConvexHullJobHandler();
      }

#if !VALHEIM
    public void FixedUpdate()
    {
      CustomFixedUpdate(Time.fixedDeltaTime);
    }
#endif

      public virtual void OnEnable()
      {
#if !VALHEIM
      // injects any existing children as pieces in case they were added before the controller was enabled. In Valheim this is not needed since pieces are added through the PieceManager which calls OnPieceAdded.
      for (var i = 0; i < transform.childCount; i++)
      {
        var child = transform.GetChild(i).gameObject;
        if (child.name.StartsWith("colliders")) continue;
        OnPieceAdded(child);
      }
#endif
      }

      public virtual void OnDisable()
      {
        if (_rebuildBoundsRoutineInstance != null)
        {
          StopCoroutine(_rebuildBoundsRoutineInstance);
          _rebuildBoundsRoutineInstance = null;
        }
      }

      public virtual void CustomFixedUpdate(float deltaTime)
      {
        if (m_shouldSync)
        {
          m_localRigidbody.Move(m_syncRigidbody.position, m_syncRigidbody.rotation);
        }
      }

      /// <summary>
      /// Adds the jobhandler to any gameobject supplied. In the VehiclePiecesController this is the ZNetScene but in Unity.Editor this can be any object.
      /// </summary>
      public void TryAddConvexHullJobHandler()
      {
#if !VALHEIM
      if (m_convexHullJobHandlerObj == null)
      {
        m_convexHullJobHandlerObj = gameObject;
      }
#endif
        if (m_convexHullJobHandler != null || m_convexHullJobHandlerObj == null) return;

        m_convexHullJobHandler = m_convexHullJobHandlerObj.GetComponent<ConvexHullJobHandler>();
        if (m_convexHullJobHandler == null)
        {
          m_convexHullJobHandler = m_convexHullJobHandlerObj.AddComponent<ConvexHullJobHandler>();
        }
      }

      public void OnPieceAdded(GameObject piece)
      {
#if !VALHEIM
      piece.transform.SetParent(transform, false);
#endif
        // ReSharper disable once CanSimplifyDictionaryLookupWithTryAdd
        if (!m_prefabPieceDataItems.ContainsKey(piece))
        {
          var prefabPieceData = new PrefabPieceData(piece, Allocator.Persistent);
          m_prefabPieceDataItems.Add(piece, prefabPieceData);
        }

        pieceDataChangeIndex++;


#if !VALHEIM
      if (!IsInitialPieceActivationComplete)
      {
        IsInitialPieceActivationComplete = true;
      }
#endif

      }

      public void OnPieceRemoved(GameObject piece)
      {
#if !VALHEIM
      piece.transform.SetParent(null);
#endif
        if (!m_prefabPieceDataItems.TryGetValue(piece, out var prefabPieceData)) return;

        // ✅ Avoid LINQ allocation by using `foreach`
        var shouldRebuild = true;

        // if (convexHullMeshes.Count > 0)
        // {
        //   foreach (var meshCollider in m_convexHullAPI.convexHullMeshColliders)
        //   {
        //     // if (prefabPieceData.AreAllPointsValid(meshCollider, transform, convexAPIThresholdDistance))
        //     // {
        //     // shouldRebuild = false;
        //     // break;
        //     // }
        //   }
        // }

        // will only update if there is a subscription for this texture.
        if (IsInitialPieceActivationComplete)
        {
          m_meshClusterComponent.ScheduleRebuildCombinedMeshes(piece);
        }

        if (shouldRebuild)
        {
          RequestBoundsRebuild();
        }

        m_prefabPieceDataItems.Remove(piece);
        pieceDataChangeIndex++;
      }

      /// <summary>
      /// Requests a delayed convex hull rebuild.
      /// </summary>
      public virtual void RequestBoundsRebuild()
      {
        if (!isActiveAndEnabled) return;
        // if we are already queuing up an update, we can skip any additional requests.
        if (_rebuildBoundsRoutineInstance != null)
        {
          return;
        }
        // No need to run the revision
        if (_lastPieceRevision == _lastRebuildPieceRevision)
        {
          return;
        }

        // we do not rebuild bounds until this generation is completed
        if (!IsInitialPieceActivationComplete)
        {
          return;
        }

        _rebuildBoundsRoutineInstance = StartCoroutine(RebuildBoundsThrottleRoutine(() => RebuildBounds()));
      }

      protected void CompleteSuccessfulBoundsRebuild()
      {
        _lastRebuildPieceRevision = _lastPieceRevision;
        _lastRebuildItemCount = m_prefabPieceDataItems.Count;

        isRebuildingVehicle = false;
      }

      /// <summary>
      /// Exposed as a separate method to rebuildbounds to allow calling this method if skipping the rebuild and using data instead.
      /// </summary>
      /// <param name="isForced"></param>
      public void RebuildResetVariables(bool isForced)
      {
        if (!isActiveAndEnabled) return;

        _rebuildBoundsRoutineInstance = null;
        isRebuildingVehicle = true;

        _shouldUpdateVehicleColliders = true;
        _lastRebuildTime = Time.fixedTime;
        _lastRebuildItemCount = m_prefabPieceDataItems.Count;

        if (_lastRebuildPieceRevision != _lastPieceRevision || isForced)
        {
          _shouldUpdatePieceColliders = true;
        }
      }

      public virtual void RebuildBoundsFromData(List<ConvexHullDataSerializer.ColliderData> hulls, bool isForced)
      {
        if (!isActiveAndEnabled) return;
        RebuildResetVariables(isForced);

        try
        {

          for (var i = 0; i < hulls.Count; i++)
          {
            var hull = hulls[i];
            m_convexHullAPI.GenerateMeshFromConvexOutput(
              hull.Vertices,
              hull.Triangles,
              null,
              i);
          }
        }
        catch (Exception e)
        {
          LoggerProvider.LogError(e.ToString());
        }

        // assume success.
        OnConvexHullGenerated(true);
      }

      /// <summary>
      /// - This RebuildBounds must be called within the override if overridden. 
      /// - Additional logic is implemented in the VehiclePiecesController
      /// </summary>
      /// <param name="isForced"></param>
      public virtual void RebuildBounds(bool isForced = false)
      {
        if (!isActiveAndEnabled) return;

        RebuildResetVariables(isForced);

        TryGenerateConvexHull(clusterThreshold, success =>
        {
          // A rejected point set leaves the previous colliders intact. It must not
          // leave an otherwise usable vehicle waiting for a rebuild forever.
          // Vehicles without a hull remain protected by the movement controller.
          if (!success)
          {
            isRebuildingVehicle = false;
            // A forced rebuild can change boundary constraints without adding a
            // piece. Keep that failure eligible for the same throttled retry.
            if (_lastRebuildPieceRevision == _lastPieceRevision)
              _lastRebuildPieceRevision = unchecked(_lastPieceRevision - 1);
          }
          OnConvexHullGenerated(success);
        });
      }

      public virtual void OnConvexHullGenerated(bool hasSucceeded)
      {
        m_convexHullAPI.PostGenerateConvexMeshes();
        IgnoreAllCollisionsFromConvexColliders();

        if (!hasSucceeded)
        {
          RequestBoundsRebuild();
          return;
        }

        // this method currently shifts pieces origin and is not garunteed to run on all pieces that exists for Valheim. This might work in unity but valheim context will need an override for the gameobjects iteration to use the persisted zdoids and iterate through those.
        if (UNSTABLE_canUpdateVehicleCentral)
        {
          UpdateVehicleTrueCenter((success) =>
          {
            if (!success)
            {
              RequestBoundsRebuild();
              return;
            }


            CompleteSuccessfulBoundsRebuild();
          });
        }
        else
        {
          CompleteSuccessfulBoundsRebuild();
        }
      }

      /// <summary>
      /// This method is unsafe but it is meant to fix vehicles that have drastically migrated away from the central point.
      /// </summary>
      /// TODO convert this into a placeable prefab so that the centerpoint is a manual update that players have to trigger
      ///
      /// 
      public virtual void UpdateVehicleTrueCenter(Action<bool> onComplete)
      {
        var currentBounds = m_convexHullAPI.GetConvexHullBounds(true);

        var didShift = TryRecenterPiecesToBounds(currentBounds);

        if (didShift)
        {
          // Rebuild immediately using the shifted piece transforms so the final convex hull
          // and movement bounds are aligned to the new effective origin.
          TryGenerateConvexHull(clusterThreshold, (success) =>
          {
            if (success)
            {
              FinalizeBoundsGenerationAfterShift();
              Physics.SyncTransforms();
              onComplete.Invoke(true);
            }
            else
            {
              onComplete.Invoke(false);
            }
          });

          return;
        }

        onComplete?.Invoke(true);
      }

      protected virtual Vector3 GetDesiredLocalOriginShift(Bounds bounds)
      {
        return recenterOnlyXZ
          ? new Vector3(bounds.center.x, 0f, bounds.center.z)
          : bounds.center;
      }

      protected virtual bool ShouldApplyLocalOriginShift(Vector3 localShift)
      {
        return enableOriginRecentering && localShift.magnitude >= originShiftMinDistance;
      }

      /// <summary>
      /// Shifts all tracked prefab pieces by -localShift so the effective controller-local origin
      /// moves toward the desired center without moving the controller transform itself.
      /// This is Unity-testable and integration-agnostic.
      ///
      /// Critical update to ensure that a vehicle's physics is aligned in the correct place
      ///
      /// For landvehicles this could be the position between the treads.
      /// For watervehicles this could be the position near the back where the propeller is.
      /// </summary>
      protected virtual bool TryApplyLocalOriginShift(Vector3 localShift)
      {
        if (!ShouldApplyLocalOriginShift(localShift))
        {
          return false;
        }

        if (m_prefabPieceDataItems.Count == 0)
        {
          return false;
        }

        var movedAny = false;
        var keys = m_prefabPieceDataItems.Keys.ToList();

        foreach (var piece in keys)
        {
          if (!piece) continue;
          if (!m_prefabPieceDataItems.TryGetValue(piece, out var data)) continue;
          // swivel children should not be shifted. Only swivels themselves can be shifted and even then only the top most swivel. Nested swivels would just inherit from top most swivel.
          if (data.IsSwivelChild) continue;

          data.ApplyLocalShift(localShift);
          m_prefabPieceDataItems[piece] = data;
          movedAny = true;
        }

        if (!movedAny)
        {
          return false;
        }

        var worldShift = transform.TransformVector(localShift);

        if (m_localRigidbody)
        {
          m_localRigidbody.position += worldShift;
        }

        if (m_syncRigidbody)
        {
          m_syncRigidbody.position += worldShift;
        }

        Physics.SyncTransforms();
        OnLocalOriginShiftApplied?.Invoke(localShift);
        return true;
      }

      /// <summary>
      /// Rebuilds PrefabPieceData entries after transforms have been shifted.
      /// This keeps bounds/collider point caches accurate for subsequent hull rebuilds.
      /// </summary>
      protected virtual void RebuildPrefabPieceDataForShiftedPieces(List<GameObject> movedPieces)
      {
        foreach (var piece in movedPieces)
        {
          if (!piece) continue;

          if (m_prefabPieceDataItems.ContainsKey(piece))
          {
            m_prefabPieceDataItems.Remove(piece);
          }

          var newData = new PrefabPieceData(piece, Allocator.Persistent);
          m_prefabPieceDataItems[piece] = newData;
        }
      }

      protected virtual bool TryRecenterPiecesToBounds(Bounds bounds)
      {
        var localShift = GetDesiredLocalOriginShift(bounds);
        return TryApplyLocalOriginShift(localShift);
      }

      protected virtual void FinalizeBoundsGenerationAfterShift()
      {
        var items = m_prefabPieceDataItems.Keys.Where(x => x != null && !m_prefabPieceDataItems[x].IsSwivelChild).ToArray();

        if (HasClusterMeshesEnabled && items.Length >= MinClusterThreshold)
        {
          m_meshClusterComponent.GenerateCombinedMeshes(items);
        }

        if (LandMovementController != null)
        {
          var bounds = m_convexHullAPI.GetConvexHullBounds(true);
          LandMovementController.Initialize(bounds);
        }
      }

      public virtual int GetPieceCount()
      {
        return m_prefabPieceDataItems.Count;
      }

      /// <summary>
      /// This is virtual in case there needs to be an override to this routine.
      /// </summary>
      /// <param name="onRebuildReadyCallback"></param>
      /// <returns></returns>
      internal IEnumerator RebuildBoundsThrottleRoutine(Action onRebuildReadyCallback)
      {

        var pieceCount = GetPieceCount();
        yield return new WaitUntil(() => _lastRebuildTime + 5f < Time.fixedTime);

        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 2000f && !IsInitialPieceActivationComplete)
        {
          if (!isActiveAndEnabled) yield break;
          yield return new WaitForFixedUpdate();
        }

        if (pieceCount <= 0)
        {
          _rebuildBoundsRoutineInstance = null;
          yield break;
        }

        timer.Reset();

        // in case the local m_nviewPieces are somehow larger we check.
        var allItems = Math.Max(m_prefabPieceDataItems.Count, pieceCount);

        // these calcs ensure we rebuild if there is a significant difference between currentItems
        var allVsCurrentRebuildItems = allItems - _lastRebuildItemCount;
        var newItemsDiff = Mathf.Abs(allVsCurrentRebuildItems);
        var itemDiffRatio = newItemsDiff / Mathf.Max(allItems, 1);

        // if more than 20 items are added or the vehicle grows in item size by 10% we need to update bounds sooner.
        if (newItemsDiff > 20 || itemDiffRatio > 0.1f)
        {
          yield return new WaitForSeconds(RebuildPieceMinDelay);
        }
        else
        {
          var additionalWaitTimeFromItems = Mathf.Min(allItems * RebuildBoundsDelayPerPiece, 0.1f);
          var timeToWait = Mathf.Clamp(additionalWaitTimeFromItems, RebuildPieceMinDelay, RebuildPieceMaxDelay);
          yield return new WaitForSeconds(timeToWait);
        }

        // always wait 1 second.
        yield return new WaitForSeconds(1f);

        _rebuildBoundsRoutineInstance = null;

        // wait for 1 more frame in-case WaitForSeconds was low.
        yield return null;
        onRebuildReadyCallback.Invoke();
      }

      /// <summary>
      /// Updates collision ignores for a specific `PrefabPieceData` instance.
      /// </summary>
      public void UpdateCollidersIgnoresOnChange(PrefabPieceData prefabPieceData)
      {
        // foreach (var prefabCollider in prefabPieceData.AllColliders)
        // {
        //     if (prefabCollider == null) continue;
        //
        //     foreach (var vehicleCollider in vehicleCollidersToIgnore)
        //     {
        //         if (vehicleCollider == null) continue;
        //         Physics.IgnoreCollision(prefabCollider, vehicleCollider, true);
        //     }
        //
        //     foreach (var convexCollider in m_convexHullAPI.convexHullMeshColliders)
        //     {
        //         if (convexCollider == null) continue;
        //         Physics.IgnoreCollision(prefabCollider, convexCollider, true);
        //     }
        // }
      }

      /// <summary>
      /// Ignores all collisions between convex colliders and tracked vehicle colliders.
      /// </summary>
      public void IgnoreAllCollisionsFromConvexColliders()
      {
        var allColliders = new HashSet<Collider>();
        foreach (var prefabPieceData in m_prefabPieceDataItems.Values)
        {
          allColliders.UnionWith(prefabPieceData.AllColliders);
        }

        foreach (var convexCollider in m_convexHullAPI.convexHullMeshColliders)
        {
          if (convexCollider == null) continue;

          foreach (var prefabCollider in allColliders)
          {
            if (prefabCollider == null) continue;
            Physics.IgnoreCollision(convexCollider, prefabCollider, true);
          }

          foreach (var vehicleCollider in vehicleCollidersToIgnore)
          {
            if (vehicleCollider == null) continue;
            Physics.IgnoreCollision(convexCollider, vehicleCollider, true);
          }
        }
      }

      public void TryGenerateConvexHull(float maxClusters, Action<bool>? callback)
      {
        switch (selectedHullGenerationMode)
        {
          case HullGenerationMode.ConvexHullForeground:
            GenerateConvexHullOnMainThread(clusterThreshold, callback);
            break;
          case HullGenerationMode.ConvexHullBackground:
            GenerateConvexHullOnBackgroundThread(clusterThreshold, callback);
            break;
          default:
            throw new ArgumentOutOfRangeException();
        }
      }
      /// <summary>
      /// </summary>
      /// TODO this method should be removed once BackgroundThread is optimized.
      /// 
      /// <param name="maxClusters"></param>
      /// <param name="callback"></param>
      public void GenerateConvexHullOnMainThread(float maxClusters, Action<bool>? callback)
      {
        verts.Clear();
        tris.Clear();
        normals.Clear();

        var points = new List<Vector3>();
        if (isBasicHullCalculation)
        {
          points = m_prefabPieceDataItems.Values.Where(x => x.ColliderPointData != null).Select(x => x.ColliderPointData!.Value.LocalBounds.center).ToList();
        }
        else
        {
          foreach (var item in m_prefabPieceDataItems.Values)
          {
            var itemCollectionData = item.ColliderPointData;
            if (item.IsSwivelChild) continue;
            if (item.Prefab == null || item.Prefab.name.StartsWith(PrefabNames.SwivelPrefabName)) continue;
            if (itemCollectionData == null) continue;
            if (itemCollectionData.Value.Points.Length == 0)
            {
              LoggerProvider.LogDebug($"Unexpected Points list has zero points for item: {item}");
              continue;
            }

            try
            {
              foreach (var point in itemCollectionData.Value.Points)
              {
                // It's possible to get a NRE when adding collections so adding this to guard it.
                // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                if (point == null)
                {
                  LoggerProvider.LogDebug($"ValheimRAFT: Point is null for item: {item}");
                  continue;
                }
                points.Add(point);
              }
            }
            catch (Exception e)
            {
              LoggerProvider.LogError($"ValheimRAFT: Error while adding points for item: {item}. Error \n {e}");
            }
          }
        }

        // Apply boundary constraint filtering if implemented by derived class
        points = ApplyBoundaryConstraints(points);

        // Keep the previous mesh while pieces are loading or cannot form a solid hull.
        // Cap triangles to ConvexHullDataSerializer.MaxTrianglesPerCollider (255, matching Unity PhysX).
        if (!m_convexHullCalculator.GenerateBoundedHull(
              points,
              false,
              ConvexHullDataSerializer.MaxTrianglesPerCollider,
              ref verts,
              ref tris,
              ref normals,
              out _))
        {
          callback?.Invoke(false);
          return;
        }

        m_convexHullAPI.GenerateMeshFromConvexOutput(verts.ToArray(), tris.ToArray(), normals.ToArray(), 0);

        Debug.Log("✅ Convex Hull Generation Complete!");
        callback?.Invoke(true);
      }

      /// <summary>
      /// Virtual method that can be overridden by derived classes to apply boundary constraints to hull points.
      /// By default, returns the points unchanged.
      /// </summary>
      protected virtual List<Vector3> ApplyBoundaryConstraints(List<Vector3> points)
      {
        return points;
      }

      /// <summary>
      /// Requests convex hull generation for a tracked prefab.
      /// TODO must be optimized so that native arrays are not nested and pass references to those native array points so we do not allocate
      /// </summary>
      public void GenerateConvexHullOnBackgroundThread(float maxClusters, Action<bool>? callback)
      {
        var pointDataList = new List<PrefabColliderPointData>(m_prefabPieceDataItems.Count);
        foreach (var item in m_prefabPieceDataItems.Values)
        {
          if (item.ColliderPointData.HasValue)
          {
            pointDataList.Add(item.ColliderPointData.Value);
          }
        }
        m_convexHullJobHandler.ScheduleConvexHullJob(m_convexHullAPI, pointDataList.ToArray(), maxClusters, () =>
        {
          m_convexHullAPI.PostGenerateConvexMeshes();
          Debug.Log("✅ Convex Hull Generation Complete!");
          IgnoreAllCollisionsFromConvexColliders();
          callback?.Invoke(true);
        });
      }
    }
  }