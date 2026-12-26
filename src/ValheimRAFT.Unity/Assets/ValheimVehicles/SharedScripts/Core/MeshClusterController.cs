#region

  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Linq;
  using System.Text.RegularExpressions;
  using JetBrains.Annotations;
  using UnityEngine;
  using UnityEngine.Rendering;
  using Zolantris.ModUtils;

#endregion

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
  namespace ValheimVehicles.SharedScripts
  {
    /// <summary>
    /// Huge performance boost for larger ships using prefabs that share the same material resources.
    ///
    /// Ships go from 30 FPS with 1000+ pieces to over 80FPS again.
    /// </summary>
    public class MeshClusterController : MonoBehaviour
    {
      public static bool IsClusteringEnabled = true;
      public static int ClusterRenderingPieceThreshold = 500;
      public static Action<string> Logger = Debug.Log;


      /// <summary>
      /// enabling IsNonWearNTearMeshCombinationEnabled seems to cause a near infinite loop.
      /// todo We need to discover why this is happening
      /// </summary>
      public static bool IsNonWearNTearMeshCombinationEnabled = false;
      public static List<string> combinedMeshExcludePrefabNames =
        new()
        {
          "wheel", "portal",
          "door", "chest", "cart", PrefabNames.SwivelPrefabName, PrefabNames.Mechanism_ToggleSwitch, PrefabNames.Mechanism_Power_Source_Eitr, PrefabNames.Mechanism_Power_Storage_Eitr
        };
      public static List<string> combineMeshMeshFilterExcludeNames = new()
      {
        "Destruction", "Portal_destruction", "Destruction_Cube"
      };
      public static List<string> PrefabExcludeNames =
        new()
        {
          "wheel", "portal",
          "door", "chest", "cart",
          "mechanism",
          PrefabNames.SwivelPrefabName
        };
      public static List<string> MeshFilterExcludeNames = new()
      {
        "Destruction", "high", "large_lod", "vehicle_water_mesh", "largelod", "Portal_destruction", "Destruction_Cube", "animated", "animated_inner_core", "animated_outer_core", "energy_level", "energy_level_mesh"
      };
      public static List<string> MeshFilterIncludesNames = new()
      {
        "Combined", "Combined_Mesh"
      };
      internal List<MeshCollider> _currentCombinedMeshColliders = new(); // Store previous combined meshes
      internal Dictionary<Material, GameObject> _currentCombinedMeshObjects = new(); // Store previous combined meshes
      private readonly List<Mesh> _currentCombinedMeshes = new(); // Generated Mesh assets. Destroying the GameObject does not destroy these.
      private readonly HashSet<GameObject> _clusteredPieces = new(); // Every piece the current combined meshes are built from.
      public Dictionary<GameObject, List<Material>> _relatedGameObjectToMaterialsMap = new();
      internal Dictionary<Material, List<GameObject>> _relatedMaterialToGameObjectsMap = new(); // Store previous combined meshes
      public Dictionary<GameObject, List<Material>> CombinedMeshMaterialsObjMap = new();
      internal GameObject combinedMeshParent;
      private List<GameObject> currentMeshObjects = new();
      public Dictionary<GameObject, List<MeshRenderer>> hiddenMeshRenderersObjMap = new();

      public Action IgnoreAllVehicleCollidersCallback = () => {};


      // todo refactor this to point to a shared interface so we can move this into another mod.
      internal BasePiecesController MBasePiecesController;
      public readonly HashSet<GameObject> wntSubscribers = new();
      private List<GameObject> relatedDestroyedPrefabs = new();
      public void Awake()
      {
        MBasePiecesController = GetComponent<BasePiecesController>();
      }

      private Coroutine? _rebuildCombinedMeshesCoroutine;
      private List<GameObject> _scheduledRebuildGameObjects = new();

      public void ScheduleRebuildCombinedMeshes(GameObject go)
      {
        if (_rebuildCombinedMeshesCoroutine != null)
        {
          _scheduledRebuildGameObjects.Add(go);
          return;
        }

        _rebuildCombinedMeshesCoroutine = StartCoroutine(RebuildDestroyedMeshes());
      }

      private void OnDisable()
      {
        if (_rebuildCombinedMeshesCoroutine != null)
        {
          StopCoroutine(_rebuildCombinedMeshesCoroutine);
          _rebuildCombinedMeshesCoroutine = null;
        }
      }

      private void OnDestroy()
      {
        if (_rebuildCombinedMeshesCoroutine != null)
        {
          StopCoroutine(_rebuildCombinedMeshesCoroutine);
          _rebuildCombinedMeshesCoroutine = null;
        }

        DestroyCombinedMeshes();
      }

      public IEnumerator RebuildDestroyedMeshes()
      {
        if (!isActiveAndEnabled)
        {
          _rebuildCombinedMeshesCoroutine = null;
          yield break;
        }
        yield return new WaitForSeconds(1f);
        _scheduledRebuildGameObjects.Clear();
        if (!isActiveAndEnabled)
        {
          _rebuildCombinedMeshesCoroutine = null;
          yield break;
        }

        OnPieceDestroyHandler(_scheduledRebuildGameObjects.ToList());
        _scheduledRebuildGameObjects.Clear();
      }

      public void OnPieceDestroyHandler(List<GameObject> destroyedPrefabs)
      {
        relatedDestroyedPrefabs.Clear();
        foreach (var go in destroyedPrefabs)
        {
          if (!wntSubscribers.Contains(go)) continue;
          wntSubscribers.Remove(go);
          if (!MBasePiecesController) continue;
          if (!IsClusteringEnabled || MBasePiecesController.GetPieceCount() < ClusterRenderingPieceThreshold) continue;

          if (_relatedGameObjectToMaterialsMap.TryGetValue(go, out var items))
          {
            foreach (var material in items)
            {
              if (_relatedMaterialToGameObjectsMap.TryGetValue(material, out var relatedGameObjects))
              {
                relatedDestroyedPrefabs.AddRange(relatedGameObjects);
              }
              if (_currentCombinedMeshObjects.TryGetValue(material, out var previousCombinedMeshObject))
              {
                Destroy(previousCombinedMeshObject);
                _currentCombinedMeshObjects.Remove(material);
              }
            }
            if (relatedDestroyedPrefabs.Count < 1) return;
          }
        }

        if (relatedDestroyedPrefabs.Count < 1) return;

        // TODO [PERFORMANCE] may want to debounce this. But it will be very laggy looking if we delay this step. 
        GenerateCombinedMeshes(relatedDestroyedPrefabs.ToArray(), true);

        // do nothing if we have no colliders to ignore. This is super inefficient if we run it every time.
        if (_currentCombinedMeshObjects.Count > 0)
        {
          IgnoreAllVehicleCollidersCallback();
        }
        relatedDestroyedPrefabs.Clear();

        CleanupRelatedCombinedMeshes();
      }

      /// <summary>
      /// Cleanup potentially null lists or hashsets
      /// </summary>
      private void CleanupRelatedCombinedMeshes()
      {
        _relatedGameObjectToMaterialsMap = _relatedGameObjectToMaterialsMap.Where(x => x.Value != null && x.Key != null).ToDictionary(x => x.Key, y => y.Value);
        _relatedMaterialToGameObjectsMap = _relatedMaterialToGameObjectsMap.Where(x => x.Value != null && x.Key != null).ToDictionary(x => x.Key, y => y.Value.Where(x => x != null).ToList());
      }

      public static Regex GenerateRegexFromList(List<string> prefixes)
      {
        if (prefixes == null || prefixes.Count == 0)
        {
          return new Regex("$^"); // 🔹 Matches NOTHING if list is empty
        }
        // Escape special characters in the strings and join them with a pipe (|) for OR condition
        var escapedPrefixes = new List<string>();
        foreach (var prefix in prefixes)
        {
          escapedPrefixes.Add(Regex.Escape(prefix));
        }

        // Create a regex pattern that matches the start of the string (^)
        // It will match any of the provided prefixes at the start of the string
        var pattern = "^(" + string.Join("|", escapedPrefixes) + ")";
        return new Regex(pattern);
      }
      public GameObject GetWNTActiveComponent(IWearNTearStub wnt)
      {
        if (wnt.m_wet && wnt.m_wet.activeSelf) return wnt.m_wet;
        if (wnt.m_worn && wnt.m_worn.activeSelf) return wnt.m_worn;
        if (wnt.m_broken && wnt.m_broken.activeSelf) return wnt.m_broken;
        return wnt.m_new;
      }
      private List<MeshRenderer> GetValidNonNestedMeshRenderers(List<MeshRenderer> selectedRenders, Transform root, [CanBeNull] IWearNTearStub wnt)
      {
        List<MeshRenderer> validRenderers = new();
        HashSet<Transform> excludedLODs = new(); // 🔹 Track excluded lower LOD objects

        foreach (Transform child in root)
        {
          if (wnt != null && IsChildOfWNT(child, wnt)) continue; // 🔹 Skip WNT sub-objects

          var lodGroup = child.GetComponent<LODGroup>();
          if (lodGroup)
          {
            // 🔹 Get LOD0 (Highest Quality LOD)
            var lods = lodGroup.GetLODs();
            if (lods.Length > 0)
            {
              var maxLODRenderers = lods[0].renderers.OfType<MeshRenderer>().Where(x => !selectedRenders.Contains(x));
              validRenderers.AddRange(maxLODRenderers);

              // 🔹 Mark all other LOD objects for exclusion
              for (var i = 1; i < lods.Length; i++)
              {
                foreach (var lowerLodRenderer in lods[i].renderers)
                {
                  if (lowerLodRenderer)
                    excludedLODs.Add(lowerLodRenderer.transform);
                }
              }

              continue; // ✅ Skip further processing for this LODGroup
            }
          }

          // 🔹 If no LODGroup, only add if it's NOT part of an excluded LOD
          if (!excludedLODs.Contains(child))
          {
            validRenderers.AddRange(child.GetComponentsInChildren<MeshRenderer>(true));
          }
        }

        return validRenderers;
      }

      private bool IsChildOfWNT(Transform child, [CanBeNull] IWearNTearStub wnt)
      {
        // Ensure WNT exists before checking
        if (child == null || wnt == null) return false;

        // 🔹 Only call IsChildOf() if the transform is NOT null
        return wnt.m_wet && child.IsChildOf(wnt.m_wet.transform) ||
               wnt.m_worn && child.IsChildOf(wnt.m_worn.transform) ||
               wnt.m_broken && child.IsChildOf(wnt.m_broken.transform) ||
               wnt.m_new && child.IsChildOf(wnt.m_new.transform);
      }

      public void RestoreGeneratedMeshes(GameObject obj)
      {
        if (hiddenMeshRenderersObjMap.TryGetValue(obj, out var renderers))
        {
          renderers.ForEach(x =>
          {
            if (x) x.enabled = true;
          });
          renderers.Clear();
          hiddenMeshRenderersObjMap.Remove(obj);
        }
      }

      /// <summary>
      /// Re-enables every renderer hidden by a previous GenerateCombinedMeshes call.
      /// </summary>
      public void RestoreAllGeneratedMeshes()
      {
        foreach (var renderers in hiddenMeshRenderersObjMap.Values)
        {
          foreach (var renderer in renderers)
          {
            if (renderer) renderer.enabled = true;
          }
        }
        hiddenMeshRenderersObjMap.Clear();
      }

      /// <summary>
      /// Destroys the combined mesh objects and the Mesh assets generated for them.
      /// </summary>
      private void DestroyCombinedMeshes()
      {
        foreach (var combinedMeshObject in _currentCombinedMeshObjects.Values)
        {
          if (combinedMeshObject) Destroy(combinedMeshObject);
        }
        _currentCombinedMeshObjects.Clear();

        foreach (var combinedMesh in _currentCombinedMeshes)
        {
          if (combinedMesh) Destroy(combinedMesh);
        }
        _currentCombinedMeshes.Clear();
      }

      /// <summary>
      /// A renderer can only be merged per submesh when every submesh has its own material and uses triangles.
      /// </summary>
      private static bool HasMaterialPerSubMesh(Mesh mesh, Material[] materials)
      {
        if (mesh == null || materials == null || mesh.subMeshCount < 1 || materials.Length != mesh.subMeshCount) return false;
        for (var i = 0; i < materials.Length; i++)
        {
          if (materials[i] == null || mesh.GetTopology(i) != MeshTopology.Triangles) return false;
        }
        return true;
      }

      public void EnableCollisionsForCombinedMeshColliders()
      {
        for (var index = 0; index < _currentCombinedMeshColliders.Count; index++)
        {
          var current = _currentCombinedMeshColliders[index];
          if (!current)
          {
            _currentCombinedMeshColliders.RemoveAt(index);
            index--;
            continue;
          }

          current.enabled = true;
        }
      }

      public bool ShouldInclude(string objName, Regex IncludeRegex, Regex ExcludeRegex)
      {
        if (ExcludeRegex.IsMatch(objName))
        {
          return false;
        }

        if (!IncludeRegex.IsMatch(objName))
        {
          return false;
        }

        return true;
      }

      public void InitCombinedMeshParentObj()
      {
        if (!combinedMeshParent)
        {
          combinedMeshParent = new GameObject
          {
            name = "ValheimVehicles_VehicleCombinedMesh",
            gameObject = { layer = LayerHelpers.CustomRaftLayer },
            transform = { parent = transform }
          };
        }
      }

      public static bool ShouldRunPieceOverlapHelper = true;
      /// <summary>
      /// Main generator method.
      /// Every call rebuilds all combined meshes from the full list of clustered pieces, so the hidden renderers and the combined meshes can never get out of sync.
      /// - canRebuildExisting = false, prefabList is the complete list of pieces. It replaces the pieces tracked from previous calls.
      /// - canRebuildExisting = true, prefabList is a subset (eg from destroy commands). It is added to the pieces tracked from previous calls.
      /// </summary>
      /// TODO might be good to make this a coroutine and yield return to wait for fixed update per material generated if above a stopwatch increment.
      public void GenerateCombinedMeshes(GameObject[] prefabList, bool canRebuildExisting = false)
      {
        InitCombinedMeshParentObj();

        // Start from a clean state. Everything hidden by the previous call is shown again and all previous combined meshes are dropped.
        RestoreAllGeneratedMeshes();
        DestroyCombinedMeshes();
        _relatedGameObjectToMaterialsMap.Clear();
        _relatedMaterialToGameObjectsMap.Clear();

        if (!canRebuildExisting)
        {
          _clusteredPieces.Clear();
        }
        if (prefabList != null)
        {
          foreach (var prefabItem in prefabList)
          {
            if (prefabItem) _clusteredPieces.Add(prefabItem);
          }
        }
        _clusteredPieces.RemoveWhere(x => !x);

        Dictionary<Material, List<CombineInstance>> materialToMeshes = new();
        var prefabExclusionRegex = GenerateRegexFromList(PrefabExcludeNames); // Compile Regex once
        var meshFilterExclusionRegex = GenerateRegexFromList(MeshFilterExcludeNames); // Compile Regex once
        var meshFilterIncludeRegex = GenerateRegexFromList(MeshFilterIncludesNames); // Compile Regex once

        // Combined vertices are stored relative to combinedMeshParent, so the result does not depend on where the vehicle is in the world.
        var worldToCombinedMeshParent = combinedMeshParent.transform.worldToLocalMatrix;

        foreach (var prefabItem in _clusteredPieces)
        {
          if (prefabItem.transform.parent != null && prefabExclusionRegex.IsMatch(prefabItem.transform.parent.name)) continue;
          if (prefabExclusionRegex.IsMatch(prefabItem.gameObject.name)) continue; // 🔹 Skip excluded objects

          var wnt = prefabItem.GetWearNTear();
          List<MeshRenderer> selectedRenderers = new();

          if (wnt != null)
          {
            if (!wntSubscribers.Contains(prefabItem))
            {
              wntSubscribers.Add(prefabItem);
            }
            // 🔹 WNT Exists: Get the active component & its MeshRenderer
            var activeWNTObject = GetWNTActiveComponent(wnt);
            if (activeWNTObject)
            {
              List<MeshRenderer> selectedRenderersCombinedMesh = new();
              var tempRenderers = activeWNTObject.GetComponentsInChildren<MeshRenderer>(true);

              // if A combined mesh is found we skip all other mesh renderers without that name.
              foreach (var tempRenderer in tempRenderers)
              {
                if (ShouldInclude(tempRenderer.gameObject.name, meshFilterIncludeRegex, meshFilterExclusionRegex))
                {
                  selectedRenderersCombinedMesh.Add(tempRenderer);
                }
              }

              selectedRenderers.AddRange(selectedRenderersCombinedMesh.Count > 0 ? selectedRenderersCombinedMesh : tempRenderers);
            }
          }



          // This code should be considered experimental and unstable as it grab literally all children nodes of MeshRenderer and adds them to the iterator.
          if (IsNonWearNTearMeshCombinationEnabled)
          {
            var nonWntRenderers = GetValidNonNestedMeshRenderers(selectedRenderers, prefabItem.transform, wnt);
            var tempNonWntCombinedRenderers = new List<MeshRenderer>();

            // 🔹 Include non-WNT MeshRenderers that are not nested inside other WNT objects
            // if A combined mesh is found we skip all other mesh renderers inside that object.
            // todo move name skipping into the GetValidNonNestedMeshRenderers
            foreach (var nonWntRenderer in nonWntRenderers)
            {
              if (ShouldInclude(nonWntRenderer.gameObject.name, meshFilterIncludeRegex, meshFilterExclusionRegex))
              {
                tempNonWntCombinedRenderers.Add(nonWntRenderer);
              }
            }
            selectedRenderers.AddRange(tempNonWntCombinedRenderers.Count > 0 ? tempNonWntCombinedRenderers : nonWntRenderers);
          }

          var currentDeactivatedMeshes = new List<MeshRenderer>();

          foreach (var renderer in selectedRenderers)
          {
            if (!renderer) continue;
            if (meshFilterExclusionRegex.IsMatch(renderer.gameObject.name)) continue;

            // Disabled or inactive renderers are meant to be hidden. Merging them would draw them permanently.
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;

            var meshFilter = renderer.GetComponent<MeshFilter>();
            var mesh = meshFilter ? meshFilter.sharedMesh : null;

            // Every skipped renderer below stays enabled and is drawn normally. Never return from here, renderers of previous pieces are already hidden.
            if (mesh == null) continue;
            if (!mesh.isReadable)
            {
#if DEBUG
              LoggerProvider.LogDebugDebounced($"Skipping unreadable mesh {mesh.name}");
#endif
              continue; // Skip unreadable meshes
            }
            if (mesh.vertexCount == 0) continue;

            var materials = renderer.sharedMaterials;
            if (!HasMaterialPerSubMesh(mesh, materials)) continue;

            var combineMatrix = worldToCombinedMeshParent * renderer.transform.localToWorldMatrix;

            // Each submesh is merged under its own material, otherwise multi-material renderers are drawn entirely with their first material.
            for (var subMeshIndex = 0; subMeshIndex < materials.Length; subMeshIndex++)
            {
              var fixedMaterial = materials[subMeshIndex];
              if (!materialToMeshes.ContainsKey(fixedMaterial))
              {
                materialToMeshes[fixedMaterial] = new List<CombineInstance>();
              }

              materialToMeshes[fixedMaterial].Add(new CombineInstance
              {
                mesh = mesh,
                subMeshIndex = subMeshIndex,
                transform = combineMatrix
              });

              if (_relatedMaterialToGameObjectsMap.TryGetValue(fixedMaterial, out var relatedGameObjectsToMaterial))
              {
                // pieces are processed one at a time so a duplicate can only be the last entry.
                if (relatedGameObjectsToMaterial[relatedGameObjectsToMaterial.Count - 1] != prefabItem)
                {
                  relatedGameObjectsToMaterial.Add(prefabItem);
                }
              }
              else
              {
                _relatedMaterialToGameObjectsMap[fixedMaterial] = new List<GameObject>
                {
                  prefabItem
                };
              }

              if (_relatedGameObjectToMaterialsMap.TryGetValue(prefabItem, out var relatedMaterials))
              {
                if (!relatedMaterials.Contains(fixedMaterial))
                {
                  relatedMaterials.Add(fixedMaterial);
                }
              }
              else
              {
                _relatedGameObjectToMaterialsMap.Add(prefabItem, new List<Material>
                {
                  fixedMaterial
                });
              }
            }

            // Only hide the renderer once it is certain to be part of a combined mesh.
            renderer.enabled = false;
            currentDeactivatedMeshes.Add(renderer);
          }

          if (currentDeactivatedMeshes.Count > 0)
          {
            hiddenMeshRenderersObjMap[prefabItem] = currentDeactivatedMeshes;
          }
        }

        foreach (var entry in materialToMeshes)
        {
          var material = entry.Key;
          var combineInstances = entry.Value;

          var combinedMesh = new Mesh
          {
            name = "ValheimVehicles_CombinedMesh_" + material.name,
            indexFormat = IndexFormat.UInt32 // combined meshes surpass the 16Bit default. This is expected.
          };

          _currentCombinedMeshes.Add(combinedMesh);

          combinedMesh.CombineMeshes(combineInstances.ToArray(), true, true);

          var meshObject = new GameObject($"CombinedMesh_{material.name}");
          meshObject.gameObject.layer = LayerHelpers.CustomRaftLayer;
          // vertices are relative to combinedMeshParent so the object must keep an identity local transform.
          meshObject.transform.SetParent(combinedMeshParent.transform, false);

          var meshFilter = meshObject.AddComponent<MeshFilter>();
          meshFilter.sharedMesh = combinedMesh;

          var meshRenderer = meshObject.AddComponent<MeshRenderer>();

          // 🔹 Apply fixed material instance
          meshRenderer.sharedMaterial = material;

#if DEBUG
          // Mesh colliders are not needed unless we start removing the smaller colliders due to physics optimizations. This is not recommended though because then hit damage would have to be applied differently.
          // AddMeshCollider(meshObject, combinedMesh);
#endif
          _currentCombinedMeshObjects.Add(material, meshObject);
        }
      }

#if DEBUG
      /// <summary>
      /// We may want this in the future.
      /// </summary>
      /// <param name="meshObject"></param>
      /// <param name="combinedMesh"></param>
      public void AddMeshColliderToCombinedMesh(GameObject meshObject, Mesh combinedMesh)
      {
        var meshCollider = meshObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = combinedMesh;
        meshCollider.convex = false;
        meshCollider.enabled = false; // do not enable until we ignore collisions for this.
      }
#endif
    }
  }