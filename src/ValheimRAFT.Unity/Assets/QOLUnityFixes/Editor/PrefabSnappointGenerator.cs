#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using ValheimVehicles.SharedScripts.Helpers;

#endregion

namespace ValheimVehicles.EditorTools
{
  /// <summary>
  /// Unity Editor window and menu commands for generating Valheim-formatted snappoints
  /// around combined mesh bounds and stripping existing snappoints from prefabs/hierarchies.
  /// </summary>
  public class PrefabSnappointGenerator : EditorWindow
  {
    [SerializeField] private GameObject targetRoot;
    [SerializeField] private bool combineAllSceneRoots;
    [SerializeField] private SnappointGenerationMode mode = SnappointGenerationMode.Auto;
    [SerializeField] private float gridSize = 0.5f;
    [SerializeField] private string parentFolderName = SnappointGeneratorLogic.DefaultParentName;
    [SerializeField] private bool includeCenterFirst = true;
    [SerializeField] private bool includeInnerOuter;
    [SerializeField] private float innerInsetRatio = 0.5f;
    [SerializeField] private float bottomSliceRatio = 0.25f;
    [SerializeField] private bool stripExistingBeforeGenerate = true;
    [SerializeField] private bool exactNameMatch;
    [SerializeField] private List<GameObject> omittedObjects = new();
    [SerializeField] private List<string> omittedNames = new() { "collider", "trigger", "watermask" };

    private SerializedObject serializedWindow;
    private SerializedProperty omittedObjectsProp;
    private SerializedProperty omittedNamesProp;
    private Vector2 scrollPos;

    [MenuItem("Window/ValheimVehicles/Snappoint Generator")]
    [MenuItem("Tools/ValheimVehicles/Snappoint Generator")]
    public static void ShowWindow()
    {
      var window = GetWindow<PrefabSnappointGenerator>("Snappoint Generator");
      window.minSize = new Vector2(360f, 440f);
      window.Show();
    }

    [MenuItem("GameObject/ValheimVehicles/Generate Snappoints (Auto)", false, 20)]
    [MenuItem("Tools/ValheimVehicles/Generate Snappoints (Auto)")]
    public static void GenerateAutoForSelection()
    {
      var root = ResolveDefaultTargetRoot();
      if (root == null)
      {
        Debug.LogWarning("[SnappointGenerator] No target GameObject selected or Prefab Stage open.");
        return;
      }

      var options = new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.Auto,
        GridSize = 0.5f,
        IncludeCenterFirst = true
      };

      GenerateForTarget(
        root,
        combineSceneRoots: false,
        options,
        SnappointGeneratorLogic.DefaultParentName,
        stripExisting: true,
        omittedObjects: null,
        omittedNames: null,
        exactNameMatch: false
      );
    }

    [MenuItem("GameObject/ValheimVehicles/Strip Snappoints", false, 21)]
    [MenuItem("Tools/ValheimVehicles/Strip Snappoints")]
    public static void StripSnappointsForSelection()
    {
      var root = ResolveDefaultTargetRoot();
      if (root == null)
      {
        Debug.LogWarning("[SnappointGenerator] No target GameObject selected or Prefab Stage open.");
        return;
      }

      var removed = StripSnappoints(root);
      Debug.Log($"[SnappointGenerator] Stripped {removed} snappoint object(s) from '{root.name}'.");
    }

    [MenuItem("GameObject/ValheimVehicles/Forward Center Prefab (+X, +Y, +Z)", false, 22)]
    [MenuItem("Tools/ValheimVehicles/Forward Center Prefab (+X, +Y, +Z)")]
    public static void ForwardCenterForSelection()
    {
      var root = ResolveDefaultTargetRoot();
      if (root == null)
      {
        Debug.LogWarning("[SnappointGenerator] No target GameObject selected or Prefab Stage open.");
        return;
      }

      ForwardCenterTarget(root, includeColliders: true, omittedObjects: null, omittedNames: null, exactNameMatch: false);
    }

    private void OnEnable()
    {
      serializedWindow = new SerializedObject(this);
      omittedObjectsProp = serializedWindow.FindProperty(nameof(omittedObjects));
      omittedNamesProp = serializedWindow.FindProperty(nameof(omittedNames));
    }

    private void OnGUI()
    {
      if (serializedWindow == null)
      {
        OnEnable();
      }

      serializedWindow.Update();
      scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

      EditorGUILayout.LabelField("Target", EditorStyles.boldLabel);
      targetRoot = (GameObject)EditorGUILayout.ObjectField(
        new GUIContent("Target Prefab / Root", "Leave empty to use the active selection or open Prefab Stage root."),
        targetRoot,
        typeof(GameObject),
        true
      );
      combineAllSceneRoots = EditorGUILayout.Toggle(
        new GUIContent("Combine All Scene Prefabs", "Computes combined mesh bounds across all root GameObjects in the active scene (except omitted ones)."),
        combineAllSceneRoots
      );

      EditorGUILayout.Space(6f);
      EditorGUILayout.LabelField("Snappoint Layout", EditorStyles.boldLabel);
      mode = (SnappointGenerationMode)EditorGUILayout.EnumPopup("Snappoint Type", mode);
      gridSize = EditorGUILayout.FloatField(new GUIContent("Grid Size (m)", "Set <= 0 to disable grid snapping."), gridSize);
      parentFolderName = EditorGUILayout.TextField("Parent Folder Name", parentFolderName);
      includeCenterFirst = EditorGUILayout.Toggle("Include $hud_snappoint_center First", includeCenterFirst);
      includeInnerOuter = EditorGUILayout.Toggle("Include Inner / Outer", includeInnerOuter);
      if (includeInnerOuter)
      {
        innerInsetRatio = EditorGUILayout.Slider("Inner Inset Ratio", innerInsetRatio, 0.1f, 0.9f);
      }

      if (mode == SnappointGenerationMode.Auto || mode == SnappointGenerationMode.TopAndBottomAuto)
      {
        bottomSliceRatio = EditorGUILayout.Slider("Auto Bottom Slice Ratio", bottomSliceRatio, 0.05f, 1f);
      }

      stripExistingBeforeGenerate = EditorGUILayout.Toggle(
        new GUIContent("Strip Existing First", "Removes existing snappoints and snappoint/snappoints folders before generating."),
        stripExistingBeforeGenerate
      );

      EditorGUILayout.Space(6f);
      EditorGUILayout.LabelField("Exclusions (Children Are Also Skipped)", EditorStyles.boldLabel);
      EditorGUILayout.PropertyField(omittedObjectsProp, new GUIContent("Omit GameObjects"), true);
      exactNameMatch = EditorGUILayout.Toggle("Exact Name Match", exactNameMatch);
      EditorGUILayout.PropertyField(omittedNamesProp, new GUIContent("Omit By Name"), true);

      serializedWindow.ApplyModifiedProperties();

      EditorGUILayout.Space(12f);
      using (new EditorGUILayout.HorizontalScope())
      {
        if (GUILayout.Button("Generate Snappoints", GUILayout.Height(30f)))
        {
          var resolvedTarget = targetRoot != null ? targetRoot : ResolveDefaultTargetRoot();
          if (resolvedTarget == null)
          {
            EditorUtility.DisplayDialog("Snappoint Generator", "Select a GameObject or open a Prefab Stage first.", "OK");
          }
          else
          {
            var options = new SnappointGenerationOptions
            {
              Mode = mode,
              GridSize = gridSize,
              IncludeCenterFirst = includeCenterFirst,
              IncludeInnerOuter = includeInnerOuter,
              InnerInsetRatio = innerInsetRatio,
              BottomSliceRatio = bottomSliceRatio
            };

            GenerateForTarget(
              resolvedTarget,
              combineAllSceneRoots,
              options,
              string.IsNullOrWhiteSpace(parentFolderName) ? SnappointGeneratorLogic.DefaultParentName : parentFolderName.Trim(),
              stripExistingBeforeGenerate,
              omittedObjects,
              omittedNames,
              exactNameMatch
            );
          }
        }

        if (GUILayout.Button("Strip Snappoints", GUILayout.Height(30f)))
        {
          var resolvedTarget = targetRoot != null ? targetRoot : ResolveDefaultTargetRoot();
          if (resolvedTarget == null)
          {
            EditorUtility.DisplayDialog("Snappoint Generator", "Select a GameObject or open a Prefab Stage first.", "OK");
          }
          else
          {
            var removed = StripSnappoints(resolvedTarget);
            Debug.Log($"[SnappointGenerator] Stripped {removed} snappoint object(s) from '{resolvedTarget.name}'.");
          }
        }
      }

      EditorGUILayout.Space(6f);
      if (GUILayout.Button("Forward Center (+X, +Y, +Z)", GUILayout.Height(28f)))
      {
        var resolvedTarget = targetRoot != null ? targetRoot : ResolveDefaultTargetRoot();
        if (resolvedTarget == null)
        {
          EditorUtility.DisplayDialog("Snappoint Generator", "Select a GameObject or open a Prefab Stage first.", "OK");
        }
        else
        {
          ForwardCenterTarget(resolvedTarget, includeColliders: true, omittedObjects, omittedNames, exactNameMatch);
        }
      }

      EditorGUILayout.EndScrollView();
    }

    public static void GenerateForTarget(
      GameObject target,
      bool combineSceneRoots,
      SnappointGenerationOptions options,
      string folderName,
      bool stripExisting,
      IReadOnlyList<GameObject> omittedObjects,
      IReadOnlyList<string> omittedNames,
      bool exactNameMatch)
    {
      if (target == null)
      {
        return;
      }

      EnsureSnappointTagExists();

      var omittedSet = new HashSet<GameObject>();
      if (omittedObjects != null)
      {
        for (var i = 0; i < omittedObjects.Count; i++)
        {
          if (omittedObjects[i] != null)
          {
            omittedSet.Add(omittedObjects[i]);
          }
        }
      }

      var localPoints = new List<Vector3>();
      var roots = new List<GameObject>();
      if (combineSceneRoots)
      {
        var scene = target.scene.IsValid() ? target.scene : SceneManager.GetActiveScene();
        if (scene.IsValid())
        {
          scene.GetRootGameObjects(roots);
        }
      }

      if (roots.Count == 0)
      {
        roots.Add(target);
      }

      var targetTransform = target.transform;
      for (var i = 0; i < roots.Count; i++)
      {
        CollectMeshPointsRecursive(roots[i].transform, targetTransform, omittedSet, omittedNames, exactNameMatch, localPoints);
      }

      if (!SnappointGeneratorLogic.TryComputeBounds(localPoints, out var bounds))
      {
        Debug.LogWarning($"[SnappointGenerator] No eligible meshes found for '{target.name}'.");
        return;
      }

      Undo.IncrementCurrentGroup();
      Undo.SetCurrentGroupName("Generate Snappoints");
      var undoGroup = Undo.GetCurrentGroup();

      if (stripExisting)
      {
        StripSnappoints(target);
      }

      var specs = SnappointGeneratorLogic.GenerateSnappoints(bounds, options, localPoints);
      var container = GetOrCreateSnappointParent(target, folderName);

      for (var i = 0; i < specs.Count; i++)
      {
        var spec = specs[i];
        var snapGo = new GameObject(spec.Name);
        Undo.RegisterCreatedObjectUndo(snapGo, "Create Snappoint");
        snapGo.transform.SetParent(container.transform, false);
        snapGo.transform.localPosition = spec.LocalPosition;
        snapGo.transform.localRotation = Quaternion.identity;
        snapGo.transform.localScale = Vector3.one;
        snapGo.tag = SnappointGeneratorLogic.SnappointTag;
        snapGo.layer = target.layer;
      }

      EditorUtility.SetDirty(target);
      Undo.CollapseUndoOperations(undoGroup);
      Debug.Log($"[SnappointGenerator] Generated {specs.Count} snappoint(s) under '{target.name}/{container.name}' (Mode: {options.Mode}).");
    }

    /// <summary>
    /// Removes all GameObjects tagged "snappoint" and all parent folders named "snappoint" or "snappoints"
    /// anywhere under <paramref name="root"/> (including nested prefabs where editable).
    /// </summary>
    public static int StripSnappoints(GameObject root)
    {
      if (root == null)
      {
        return 0;
      }

      var toRemove = new List<GameObject>();
      CollectSnappointsToStrip(root.transform, isRoot: true, toRemove);

      var removedCount = 0;
      for (var i = toRemove.Count - 1; i >= 0; i--)
      {
        var obj = toRemove[i];
        if (obj == null)
        {
          continue;
        }

        if (PrefabUtility.IsPartOfPrefabInstance(obj) && !PrefabUtility.IsOutermostPrefabInstanceRoot(obj))
        {
          // Avoid throwing when attempting to destroy a nested prefab child directly.
          Debug.LogWarning($"[SnappointGenerator] Skipped nested prefab child '{obj.name}'. Unpack or edit its source prefab to remove it.");
          continue;
        }

        Undo.DestroyObjectImmediate(obj);
        removedCount++;
      }

      if (removedCount > 0)
      {
        EditorUtility.SetDirty(root);
      }

      return removedCount;
    }

    private static void CollectSnappointsToStrip(Transform current, bool isRoot, List<GameObject> results)
    {
      if (current == null)
      {
        return;
      }

      var go = current.gameObject;
      if (!isRoot && (go.CompareTag(SnappointGeneratorLogic.SnappointTag) ||
                      SnappointGeneratorLogic.IsSnappointContainerName(go.name)))
      {
        results.Add(go);
        return;
      }

      for (var i = 0; i < current.childCount; i++)
      {
        CollectSnappointsToStrip(current.GetChild(i), isRoot: false, results);
      }
    }

    private static GameObject GetOrCreateSnappointParent(GameObject target, string folderName)
    {
      var existing = target.transform.Find(folderName);
      if (existing != null)
      {
        return existing.gameObject;
      }

      var container = new GameObject(folderName);
      Undo.RegisterCreatedObjectUndo(container, "Create Snappoint Container");
      container.transform.SetParent(target.transform, false);
      container.transform.localPosition = Vector3.zero;
      container.transform.localRotation = Quaternion.identity;
      container.transform.localScale = Vector3.one;
      container.layer = target.layer;
      return container;
    }

    /// <summary>
    /// Shifts all direct children (and any direct-on-root primitive colliders) of <paramref name="target"/>
    /// as a single rigid group so the combined mesh + collider minimum corner sits at local (0, 0, 0)
    /// and everything extends into the positive (+X, +Y, +Z) octant.
    /// </summary>
    public static Vector3 ForwardCenterTarget(
      GameObject target,
      bool includeColliders,
      IReadOnlyList<GameObject> omittedObjects,
      IReadOnlyList<string> omittedNames,
      bool exactNameMatch,
      bool alignX = true,
      bool alignY = true,
      bool alignZ = true)
    {
      if (target == null)
      {
        return Vector3.zero;
      }

      var omittedSet = new HashSet<GameObject>();
      if (omittedObjects != null)
      {
        for (var i = 0; i < omittedObjects.Count; i++)
        {
          if (omittedObjects[i] != null)
          {
            omittedSet.Add(omittedObjects[i]);
          }
        }
      }

      var localPoints = new List<Vector3>();
      CollectMeshPointsRecursive(
        target.transform,
        target.transform,
        omittedSet,
        omittedNames,
        exactNameMatch,
        localPoints,
        includeColliders
      );

      if (!SnappointGeneratorLogic.TryComputeBounds(localPoints, out var bounds))
      {
        Debug.LogWarning($"[SnappointGenerator] Forward Center found no eligible meshes or colliders on '{target.name}'.");
        return Vector3.zero;
      }

      var offset = SnappointGeneratorLogic.ComputeForwardCenterOffset(bounds, alignX, alignY, alignZ);
      if (offset.sqrMagnitude <= 1e-10f)
      {
        Debug.Log($"[SnappointGenerator] '{target.name}' is already forward-centered at (0, 0, 0).");
        return Vector3.zero;
      }

      Undo.IncrementCurrentGroup();
      Undo.SetCurrentGroupName("Forward Center Prefab");
      var undoGroup = Undo.GetCurrentGroup();

      // Move all direct children together by the same local offset so nested meshes/colliders stay attached.
      var rootTransform = target.transform;
      for (var i = 0; i < rootTransform.childCount; i++)
      {
        var child = rootTransform.GetChild(i);
        Undo.RecordObject(child, "Forward Center Child");
        child.localPosition += offset;
      }

      // If primitive colliders live directly on the root object, shift their centers too.
      var rootColliders = target.GetComponents<Collider>();
      for (var i = 0; i < rootColliders.Length; i++)
      {
        var col = rootColliders[i];
        if (col is BoxCollider box)
        {
          Undo.RecordObject(box, "Forward Center Root BoxCollider");
          box.center += offset;
        }
        else if (col is SphereCollider sphere)
        {
          Undo.RecordObject(sphere, "Forward Center Root SphereCollider");
          sphere.center += offset;
        }
        else if (col is CapsuleCollider capsule)
        {
          Undo.RecordObject(capsule, "Forward Center Root CapsuleCollider");
          capsule.center += offset;
        }
      }

      if (target.GetComponent<MeshFilter>() != null || target.GetComponent<MeshCollider>() != null)
      {
        Debug.LogWarning(
          $"[SnappointGenerator] '{target.name}' has a MeshFilter or MeshCollider directly on the root GameObject. " +
          "Move it to a child GameObject if you want its mesh shifted relative to the root pivot."
        );
      }

      EditorUtility.SetDirty(target);
      Undo.CollapseUndoOperations(undoGroup);
      Debug.Log($"[SnappointGenerator] Forward-centered '{target.name}' by local offset {offset:F4}.");
      return offset;
    }

    private static void CollectMeshPointsRecursive(
      Transform current,
      Transform referenceRoot,
      HashSet<GameObject> omittedObjects,
      IReadOnlyList<string> omittedNames,
      bool exactNameMatch,
      List<Vector3> localPoints,
      bool includeColliders = false)
    {
      if (current == null)
      {
        return;
      }

      var go = current.gameObject;
      if (omittedObjects.Contains(go) ||
          SnappointGeneratorLogic.IsNameExcluded(go.name, omittedNames, exactNameMatch) ||
          SnappointGeneratorLogic.IsSnappointContainerName(go.name) ||
          go.CompareTag(SnappointGeneratorLogic.SnappointTag))
      {
        // Stop traversal here so children of excluded objects are not inspected.
        return;
      }

      var meshFilter = go.GetComponent<MeshFilter>();
      if (meshFilter != null && meshFilter.sharedMesh != null)
      {
        AddMeshVertices(meshFilter.sharedMesh, current, referenceRoot, localPoints);
      }
      else
      {
        var skinned = go.GetComponent<SkinnedMeshRenderer>();
        if (skinned != null && skinned.sharedMesh != null)
        {
          AddMeshVertices(skinned.sharedMesh, current, referenceRoot, localPoints);
        }
        else
        {
          var renderer = go.GetComponent<Renderer>();
          if (renderer != null)
          {
            AddBoundsCorners(renderer.bounds, referenceRoot, localPoints);
          }
        }
      }

      if (includeColliders)
      {
        var colliders = go.GetComponents<Collider>();
        for (var i = 0; i < colliders.Length; i++)
        {
          var col = colliders[i];
          if (col != null && col.enabled)
          {
            AddColliderPoints(col, current, referenceRoot, localPoints);
          }
        }
      }

      for (var i = 0; i < current.childCount; i++)
      {
        CollectMeshPointsRecursive(current.GetChild(i), referenceRoot, omittedObjects, omittedNames, exactNameMatch, localPoints, includeColliders);
      }
    }

    private static void AddColliderPoints(Collider col, Transform colTransform, Transform referenceRoot, List<Vector3> localPoints)
    {
      var matrix = referenceRoot.worldToLocalMatrix * colTransform.localToWorldMatrix;
      if (col is BoxCollider box)
      {
        AddLocalBoundsCorners(new Bounds(box.center, box.size), matrix, localPoints);
        return;
      }

      if (col is SphereCollider sphere)
      {
        var d = sphere.radius * 2f;
        AddLocalBoundsCorners(new Bounds(sphere.center, new Vector3(d, d, d)), matrix, localPoints);
        return;
      }

      if (col is CapsuleCollider capsule)
      {
        var d = capsule.radius * 2f;
        var h = Mathf.Max(capsule.height, d);
        var size = capsule.direction switch
        {
          0 => new Vector3(h, d, d),
          2 => new Vector3(d, d, h),
          _ => new Vector3(d, h, d)
        };
        AddLocalBoundsCorners(new Bounds(capsule.center, size), matrix, localPoints);
        return;
      }

      if (col is MeshCollider meshCol && meshCol.sharedMesh != null)
      {
        AddMeshVertices(meshCol.sharedMesh, colTransform, referenceRoot, localPoints);
        return;
      }

      AddBoundsCorners(col.bounds, referenceRoot, localPoints);
    }

    private static void AddMeshVertices(Mesh mesh, Transform meshTransform, Transform referenceRoot, List<Vector3> localPoints)
    {
      if (mesh.isReadable)
      {
        var verts = mesh.vertices;
        if (verts != null && verts.Length > 0)
        {
          var toLocal = referenceRoot.worldToLocalMatrix * meshTransform.localToWorldMatrix;
          for (var i = 0; i < verts.Length; i++)
          {
            localPoints.Add(toLocal.MultiplyPoint3x4(verts[i]));
          }

          return;
        }
      }

      var b = mesh.bounds;
      var matrix = referenceRoot.worldToLocalMatrix * meshTransform.localToWorldMatrix;
      AddLocalBoundsCorners(b, matrix, localPoints);
    }

    private static void AddBoundsCorners(Bounds worldBounds, Transform referenceRoot, List<Vector3> localPoints)
    {
      AddLocalBoundsCorners(worldBounds, referenceRoot.worldToLocalMatrix, localPoints);
    }

    private static void AddLocalBoundsCorners(Bounds b, Matrix4x4 matrix, List<Vector3> localPoints)
    {
      var min = b.min;
      var max = b.max;
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(min.x, min.y, min.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(min.x, min.y, max.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(min.x, max.y, min.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(min.x, max.y, max.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(max.x, min.y, min.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(max.x, min.y, max.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(max.x, max.y, min.z)));
      localPoints.Add(matrix.MultiplyPoint3x4(new Vector3(max.x, max.y, max.z)));
    }

    private static GameObject ResolveDefaultTargetRoot()
    {
      if (Selection.activeGameObject != null)
      {
        return Selection.activeGameObject;
      }

      var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
      return prefabStage != null ? prefabStage.prefabContentsRoot : null;
    }

    private static void EnsureSnappointTagExists()
    {
      var tags = InternalEditorUtility.tags;
      for (var i = 0; i < tags.Length; i++)
      {
        if (string.Equals(tags[i], SnappointGeneratorLogic.SnappointTag, StringComparison.Ordinal))
        {
          return;
        }
      }

      var tagManagerAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
      if (tagManagerAssets == null || tagManagerAssets.Length == 0)
      {
        return;
      }

      var tagManager = new SerializedObject(tagManagerAssets[0]);
      var tagsProp = tagManager.FindProperty("tags");
      if (tagsProp == null || !tagsProp.isArray)
      {
        return;
      }

      var index = tagsProp.arraySize;
      tagsProp.InsertArrayElementAtIndex(index);
      tagsProp.GetArrayElementAtIndex(index).stringValue = SnappointGeneratorLogic.SnappointTag;
      tagManager.ApplyModifiedProperties();
    }
  }
}
