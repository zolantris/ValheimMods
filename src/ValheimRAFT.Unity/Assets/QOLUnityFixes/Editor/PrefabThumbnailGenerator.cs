// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JetBrains.Annotations;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

#endregion

/// <summary>
/// Window: Window > PrefabThumbnailGenerator
/// Full batch + single-runner; writes PNGs first, then does ONE import at the end.
/// Importer settings are applied by an AssetPostprocessor for the output folder.
/// Sprite Packer is disabled during that import, then we pack ONCE at the end,
/// without touching atlas packables (non-invasive).
/// </summary>
public class PrefabThumbnailGenerator : EditorWindow
{
  private const int GuiWidth = 150;

  private const string PrefabGenScenePath = "Assets/ValheimVehicles/Scene/GeneratePrefabIcons.unity";

  // Public so the postprocessor can access it
  public static string OutputDirPath => outputDirPath.TrimEnd('/', '\\') + "/";

  // You can change this from the UI
  private static string outputDirPath = "Assets/ValheimVehicles/GeneratedIcons/"; // output dir

  private static GameObject sceneLight;
  private static GameObject fillLight;

  public static string lastScenePath = "";

  [SerializeField] private List<string> excludeContainsPrefabNames = new()
  {
    "shared_", "steering_wheel", "rope_ladder", "dirt_floor", "dirtfloor_icon",
    "cannon_shoot_part", "chain_link", "rope_anchor", "rudder_basic",
    "custom_sail", "mechanism_swivel", "_old", "_test_variant", "tank_tread_icon",
    "vehicle_hammer", "_backup", "_deprecated"
  };

  [SerializeField] private List<string> excludeExactPrefabNames = new()
  {
    "shared_", "steering_wheel", "rope_ladder", "dirt_floor", "dirtfloor_icon",
    "rope_anchor", "rudder_basic", "custom_sail", "mechanism_swivel",
    "_old", "_test_variant", "tank_tread_icon", "vehicle_hammer"
  };

  [SerializeField] private List<string> excludeDirectoryNames = new List<string>
  {
    "test",
    "tests",
    "Backups",
    "Deprecated",
    "GUI"
  };

  public Object searchDirectory;
  public Object targetSpriteAtlas;
  public List<string> searchDirectoryPaths = new List<string>
  {
    "Assets/ValheimVehicles/Prefabs"
  };
  public string targetSpriteAtlasPath = "Assets/ValheimVehicles/vehicle_icons.spriteatlasv2";

  private readonly List<GameObject> objList = new();

  // Collected during capture pass
  private readonly List<string> spritePaths = new(); // generated png paths
  private readonly List<string> pendingImportPaths = new(); // imported once at end

  private int height = 100;
  private int width = 100;
  private bool isRunning;

  private Camera previewCamera;

  // Camera config: Pitch (X), Yaw (Y). Roll locked to 0.
  [SerializeField] private float cameraPitchDegrees = 25f; // look downward
  [SerializeField] private float cameraYawDegrees = 15f; // look slightly from right

  // Ensure tiny assets fill the frame (0.5..0.98). Used by OBB-fit distance calc.
  [SerializeField] private float minFrameFill = 0.85f;

  // Lighting config (camera-relative studio key + fill + ambient boost)
  [SerializeField] private float keyLightIntensity = 1f;
  [SerializeField] private float fillLightIntensity = 0f;
  [SerializeField] private float ambientBoost = 0f;
  [SerializeField] private float reflectionBoost = 0.8f;

  // ===== NEW: Bounds controls to avoid AOE / ghost geometry =====
  [Header("Bounds Filtering")]
  [SerializeField] private bool useCollidersForBounds = false; // if true, use colliders instead of renderers
  [SerializeField] private bool ignoreTriggerColliders = true; // skip isTrigger colliders (AOE / ranges)
  [SerializeField] private bool rejectFarOutliers = true; // remove far-away children from bounds
  [SerializeField] private float outlierFactor = 3.0f; // how aggressively to drop far nodes (2–5)
  [SerializeField] private List<string> boundsExcludeContains = new() // names to ignore when computing bounds
  {
    "aoe", "explosion", "range", "gizmo"
  };

  [Serializable]
  private class PrefabTransformOverride
  {
    public string prefabName = string.Empty;
    public Vector3 rotationEuler = Vector3.zero;
    public Vector3 positionOffset = Vector3.zero;
  }

  [SerializeField] private List<PrefabTransformOverride> prefabTransformOverrides = new()
  {
    new PrefabTransformOverride
    {
      prefabName = "player_harness",
      rotationEuler = new Vector3(0f, 0f, 0f), // for screenshots, items normally need +90,0,0 so -90,0,0 for correct orientation, but this is no longer an item so it's not necessary here
      positionOffset = Vector3.zero
    }
  };

  // --- Serialized binding for lists ---
  private SerializedObject _so;
  private SerializedProperty _spExcludeDirectories;
  private SerializedProperty _spExcludeContains;
  private SerializedProperty _spExcludeExact;
  private SerializedProperty _spPrefabTransformOverrides;
  private ReorderableList _rlExcludeDirectories;
  private ReorderableList _rlExcludeContains;
  private ReorderableList _rlExcludeExact;
  private ReorderableList _rlPrefabTransformOverrides;
  private static GameObject _previewRoot;
  private static Cubemap _studioReflectionCubemap;

  // Global sprite packer suppression (Unity 2022)
  private SpritePackerMode _prevPackerMode;
  private bool _packerToggled;

  private Vector2 _scroll;

  // Optional: repack atlas at the end (non-invasive)
  [SerializeField] private bool repackAtlasAtEnd = true;

  private GUIContent CaptureRunButtonText => new(isRunning ? "Generating icons...please wait" : "Generate New Sprite Icons");

  private void OnEnable()
  {
    EnsureDefaultSearchDirectories();
    _so = new SerializedObject(this);
    _spExcludeDirectories = _so.FindProperty("excludeDirectoryNames");
    _spExcludeContains = _so.FindProperty("excludeContainsPrefabNames");
    _spExcludeExact = _so.FindProperty("excludeExactPrefabNames");
    _spPrefabTransformOverrides = _so.FindProperty("prefabTransformOverrides");

    _rlExcludeDirectories = BuildStringReorderableList(
      _spExcludeDirectories,
      "Exclude Directories",
      "Folder names under the search root that will be skipped during recursive prefab discovery (case-insensitive)."
    );

    _rlExcludeContains = BuildStringReorderableList(
      _spExcludeContains,
      "ExcludeContains PrefabNames",
      "Names that, if contained in a prefab name, will be skipped."
    );

    _rlExcludeExact = BuildStringReorderableList(
      _spExcludeExact,
      "ExcludeExact PrefabNames",
      "Names that, if exactly matching a prefab name, will be skipped."
    );

    _rlPrefabTransformOverrides = BuildTransformOverrideReorderableList(_spPrefabTransformOverrides);
  }

  // Add this helper anywhere in the class
  private void EnsureExclusionUIBindings()
  {
    if (_so == null) _so = new SerializedObject(this);

    if (_spExcludeDirectories == null)
      _spExcludeDirectories = _so.FindProperty("excludeDirectoryNames");

    if (_spExcludeContains == null)
      _spExcludeContains = _so.FindProperty("excludeContainsPrefabNames");

    if (_spExcludeExact == null)
      _spExcludeExact = _so.FindProperty("excludeExactPrefabNames");

    if (_spPrefabTransformOverrides == null)
      _spPrefabTransformOverrides = _so.FindProperty("prefabTransformOverrides");

    if (_rlExcludeDirectories == null)
      _rlExcludeDirectories = BuildStringReorderableList(
        _spExcludeDirectories,
        "Exclude Directories",
        "Folder names under the search root that will be skipped during recursive prefab discovery (case-insensitive)."
      );

    if (_rlExcludeContains == null)
      _rlExcludeContains = BuildStringReorderableList(
        _spExcludeContains,
        "ExcludeContains PrefabNames",
        "Names that, if contained in a prefab name, will be skipped."
      );

    if (_rlExcludeExact == null)
      _rlExcludeExact = BuildStringReorderableList(
        _spExcludeExact,
        "ExcludeExact PrefabNames",
        "Names that, if exactly matching a prefab name, will be skipped."
      );

    if (_rlPrefabTransformOverrides == null)
      _rlPrefabTransformOverrides = BuildTransformOverrideReorderableList(_spPrefabTransformOverrides);
  }

  private static ReorderableList BuildTransformOverrideReorderableList(SerializedProperty prop)
  {
    var lineHeight = EditorGUIUtility.singleLineHeight;
    var spacing = 2f;

    var rl = new ReorderableList(prop.serializedObject, prop, true, true, true, true)
    {
      drawHeaderCallback = rect =>
      {
        EditorGUI.LabelField(
          rect,
          new GUIContent(
            "Prefab Transform Overrides",
            "Per-prefab rotation (Euler X,Y,Z) and position offset (X,Y,Z) applied when taking snapshots."
          )
        );
      },
      elementHeight = (lineHeight + spacing) * 3f + 6f
    };

    rl.drawElementCallback = (rect, index, active, focused) =>
    {
      var element = prop.GetArrayElementAtIndex(index);
      var nameProp = element.FindPropertyRelative("prefabName");
      var rotProp = element.FindPropertyRelative("rotationEuler");
      var offsetProp = element.FindPropertyRelative("positionOffset");

      var y = rect.y + 3f;
      var lineRect = new Rect(rect.x, y, rect.width, lineHeight);
      nameProp.stringValue = EditorGUI.TextField(lineRect, "Prefab Name", nameProp.stringValue);

      y += lineHeight + spacing;
      lineRect = new Rect(rect.x, y, rect.width, lineHeight);
      rotProp.vector3Value = EditorGUI.Vector3Field(lineRect, "Rotation (X,Y,Z)", rotProp.vector3Value);

      y += lineHeight + spacing;
      lineRect = new Rect(rect.x, y, rect.width, lineHeight);
      offsetProp.vector3Value = EditorGUI.Vector3Field(lineRect, "Offset (X,Y,Z)", offsetProp.vector3Value);
    };

    rl.onAddCallback = list =>
    {
      prop.arraySize++;
      var el = prop.GetArrayElementAtIndex(prop.arraySize - 1);
      el.FindPropertyRelative("prefabName").stringValue = string.Empty;
      el.FindPropertyRelative("rotationEuler").vector3Value = Vector3.zero;
      el.FindPropertyRelative("positionOffset").vector3Value = Vector3.zero;
    };

    return rl;
  }

  private static ReorderableList BuildStringReorderableList(SerializedProperty prop, string header, string tooltip)
  {
    var rl = new ReorderableList(prop.serializedObject, prop, true, true, true, true)
    {
      drawHeaderCallback = rect =>
      {
        EditorGUI.LabelField(rect, new GUIContent(header, tooltip));
      },
      elementHeight = EditorGUIUtility.singleLineHeight + 6
    };

    rl.drawElementCallback = (rect, index, active, focused) =>
    {
      var element = prop.GetArrayElementAtIndex(index);
      rect.y += 2;
      rect.height = EditorGUIUtility.singleLineHeight;
      element.stringValue = EditorGUI.TextField(rect, element.stringValue);
    };

    rl.onAddCallback = list =>
    {
      prop.arraySize++;
      var el = prop.GetArrayElementAtIndex(prop.arraySize - 1);
      el.stringValue = string.Empty;
    };

    return rl;
  }

  private Vector2 _scrollPos;
  [SerializeField] private GameObject testPrefab; // single-runner target
  [SerializeField] private bool deleteOutputOnFullRun = true;
  [SerializeField] private bool deleteOutputOnTestRun = false;

  private void OnGUI()
  {
    EnsureExclusionUIBindings(); // <— ensures lists are always bound
    _so.Update();
    var oldLabelWidth = EditorGUIUtility.labelWidth;
    EditorGUIUtility.labelWidth = GuiWidth;

    try
    {
      using (var scrollView = new EditorGUILayout.ScrollViewScope(_scrollPos))
      {
        _scrollPos = scrollView.scrollPosition;

    using (new EditorGUILayout.HorizontalScope())
    {
      if (GUILayout.Button("Generate New Sprite Icons (Full Run)"))
      {
        isRunning = true;
        if (TrySwitchToPrefabGenerationScene())
          EditorApplication.delayCall += RunGenerationAfterSceneLoad;
        else
          isRunning = false;
      }

      if (GUILayout.Button("Test Run (1 Prefab)"))
      {
        isRunning = true;
        if (TrySwitchToPrefabGenerationScene())
          EditorApplication.delayCall += RunSingleAfterSceneLoad;
        else
          isRunning = false;
      }
    }

    using (new EditorGUILayout.HorizontalScope())
    {
      EditorGUILayout.LabelField($"Status: {(isRunning ? "Running" : "Idle")}");
    }
    EditorGUILayout.Space();

    using (new EditorGUILayout.VerticalScope("box"))
    {
      testPrefab = EditorGUILayout.ObjectField("Test Prefab (optional):", testPrefab, typeof(GameObject), false) as GameObject;
      deleteOutputOnFullRun = EditorGUILayout.Toggle("Delete Output (Full Run):", deleteOutputOnFullRun);
      deleteOutputOnTestRun = EditorGUILayout.Toggle("Delete Output (Test Run):", deleteOutputOnTestRun);
    }
    EditorGUILayout.Space();

    using (new EditorGUILayout.VerticalScope("box"))
    {
      cameraPitchDegrees = EditorGUILayout.Slider("Camera Pitch X (deg):", cameraPitchDegrees, -60f, 60f);
      cameraYawDegrees = EditorGUILayout.Slider("Camera Yaw Y (deg):", cameraYawDegrees, -180f, 180f);
      minFrameFill = EditorGUILayout.Slider("Min Frame Fill:", minFrameFill, 0.50f, 0.98f);
      EditorGUILayout.HelpBox("Pitch looks down/up. Yaw rotates around the prefab. Roll is locked to 0° (upright sprites). Min Frame Fill ensures small prefabs are not tiny dots.", MessageType.None);
    }
    EditorGUILayout.Space();

    using (new EditorGUILayout.VerticalScope("box"))
    {
      EditorGUILayout.LabelField("Icon Lighting", EditorStyles.boldLabel);
      keyLightIntensity = EditorGUILayout.Slider("Key Light Intensity:", keyLightIntensity, 0f, 3f);
      fillLightIntensity = EditorGUILayout.Slider("Fill Light Intensity:", fillLightIntensity, 0f, 2f);
      ambientBoost = EditorGUILayout.Slider("Ambient Boost:", ambientBoost, 0f, 1f);
      reflectionBoost = EditorGUILayout.Slider("Metallic Reflection Boost:", reflectionBoost, 0f, 3f);
      EditorGUILayout.HelpBox("Uses a procedural HDR studio reflection cubemap so high-metallic hulls reflect bright softboxes instead of a black scene environment.", MessageType.None);
    }
    EditorGUILayout.Space();

    using (new EditorGUILayout.VerticalScope("box"))
    {
      targetSpriteAtlas = EditorGUILayout.ObjectField("Sprite Atlas (pack only)", targetSpriteAtlas, typeof(SpriteAtlas), false);
      repackAtlasAtEnd = EditorGUILayout.Toggle("Repack Atlas At End (non-invasive)", repackAtlasAtEnd);
      searchDirectory = EditorGUILayout.ObjectField("Search Directory :", searchDirectory, typeof(Object), true);
      outputDirPath = EditorGUILayout.TextField("Save directory :", outputDirPath);
    }
    EditorGUILayout.Space();

    using (new EditorGUILayout.HorizontalScope())
    {
      width = EditorGUILayout.IntField("Width :", width);
      height = EditorGUILayout.IntField("Height :", height);
    }
    EditorGUILayout.Space();

    // ===== NEW: Bounds filtering UI =====
    using (new EditorGUILayout.VerticalScope("box"))
    {
      EditorGUILayout.LabelField("Bounds Filtering", EditorStyles.boldLabel);
      useCollidersForBounds = EditorGUILayout.Toggle("Use Colliders For Bounds", useCollidersForBounds);
      ignoreTriggerColliders = EditorGUILayout.Toggle("Ignore Trigger Colliders", ignoreTriggerColliders);
      rejectFarOutliers = EditorGUILayout.Toggle("Reject Far Outliers", rejectFarOutliers);
      outlierFactor = EditorGUILayout.Slider("Outlier Factor", outlierFactor, 1.5f, 6f);
      EditorGUILayout.HelpBox("Use colliders (non-trigger) to avoid huge AOEs/ranges; or keep renderer mode to use visible meshes. 'Reject Far Outliers' drops children that are far from the cluster.", MessageType.None);

      // simple list editor for boundsExcludeContains
      EditorGUILayout.LabelField("Bounds Exclude Contains (names)", EditorStyles.miniBoldLabel);
      for (var i = 0; i < boundsExcludeContains.Count; i++)
      {
        using (new EditorGUILayout.HorizontalScope())
        {
          boundsExcludeContains[i] = EditorGUILayout.TextField(boundsExcludeContains[i]);
          if (GUILayout.Button("-", GUILayout.Width(22)))
          {
            boundsExcludeContains.RemoveAt(i);
            i--;
          }
        }
      }
      if (GUILayout.Button("+ Add Term", GUILayout.Width(100)))
      {
        boundsExcludeContains.Add(string.Empty);
      }
    }
    EditorGUILayout.Space();

    _rlPrefabTransformOverrides.DoLayoutList();
    EditorGUILayout.Space(6);
    _rlExcludeDirectories.DoLayoutList();
    EditorGUILayout.Space(6);
    _rlExcludeContains.DoLayoutList();
    EditorGUILayout.Space(6);
    _rlExcludeExact.DoLayoutList();
    EditorGUILayout.Space();

      }
    }
    finally
    {
      EditorGUIUtility.labelWidth = oldLabelWidth;
    }

    _so.ApplyModifiedProperties();
  }

  [MenuItem("Window/PrefabThumbnailGenerator")]
  private static void ShowWindow()
  {
    GetWindow(typeof(PrefabThumbnailGenerator));
  }

  private bool ShouldSkip(GameObject obj)
  {
    for (var i = 0; i < excludeContainsPrefabNames.Count; i++)
    {
      var s = excludeContainsPrefabNames[i];
      if (!string.IsNullOrEmpty(s) && obj.name.Contains(s)) return true;
    }
    for (var i = 0; i < excludeExactPrefabNames.Count; i++)
    {
      var s = excludeExactPrefabNames[i];
      if (!string.IsNullOrEmpty(s) && obj.name == s) return true;
    }
    return false;
  }

  private void CaptureSpecificPrefabs(IEnumerable<GameObject> prefabs, bool deleteOutputFirst)
  {
    AssetDatabase.DisallowAutoRefresh();
    var prevAmbientMode = RenderSettings.ambientMode;
    var prevAmbientLight = RenderSettings.ambientLight;
    var prevReflectionMode = RenderSettings.defaultReflectionMode;
    var prevCustomReflection = RenderSettings.customReflectionTexture;
    var prevReflectionIntensity = RenderSettings.reflectionIntensity;
    try
    {
      if (ambientBoost > 0f)
      {
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(ambientBoost, ambientBoost, ambientBoost, 1f);
      }

      if (reflectionBoost > 0f)
      {
        if (_studioReflectionCubemap == null)
          _studioReflectionCubemap = CreateStudioReflectionCubemap();

        RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = _studioReflectionCubemap;
        RenderSettings.reflectionIntensity = reflectionBoost;
      }

      spritePaths.Clear();
      pendingImportPaths.Clear();

      if (!Directory.Exists(OutputDirPath))
        Directory.CreateDirectory(OutputDirPath);

      if (deleteOutputFirst)
        DeleteAllPngsInOutputFolder();

      foreach (var obj in prefabs)
      {
        if (obj == null) continue;
        if (ShouldSkip(obj)) continue;

        try
        {
          Capture(obj); // write PNG + enqueue
        }
        catch (Exception e)
        {
          Debug.LogWarning($"Issue occurred while snapshotting {obj.name}: {e.Message}");
        }
      }

      // One single import at the end
      FinalizeCapturedSprites();
    }
    finally
    {
      RenderSettings.ambientMode = prevAmbientMode;
      RenderSettings.ambientLight = prevAmbientLight;
      RenderSettings.defaultReflectionMode = prevReflectionMode;
      RenderSettings.customReflectionTexture = prevCustomReflection;
      RenderSettings.reflectionIntensity = prevReflectionIntensity;
      AssetDatabase.AllowAutoRefresh();
      EditorUtility.UnloadUnusedAssetsImmediate();
      GC.Collect();

      if (sceneLight != null)
      {
        SafeDestroy(sceneLight);
        sceneLight = null;
      }

      if (fillLight != null)
      {
        SafeDestroy(fillLight);
        fillLight = null;
      }
    }
  }

  /// <summary>
  /// Imports all pending PNGs in one batch.
  /// Disables the global Sprite Packer to avoid per-import packing,
  /// then restores it. Importer settings applied by AssetPostprocessor.
  /// </summary>
  private void FinalizeCapturedSprites()
  {
    if (pendingImportPaths.Count == 0) return;

    DisableSpritePackerForBatch();

    try
    {
      AssetDatabase.StartAssetEditing();
      AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

      // Sanity: ensure sprites exist
      foreach (var path in pendingImportPaths)
      {
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null)
          Debug.LogWarning($"FinalizeCapturedSprites: Sprite missing after import for {path}");
      }
    }
    catch (Exception e)
    {
      Debug.LogWarning($"FinalizeCapturedSprites error: {e.Message}");
    }
    finally
    {
      AssetDatabase.StopAssetEditing();
      RestoreSpritePacker();
      AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }
  }

  private void DisableSpritePackerForBatch()
  {
    try
    {
      _prevPackerMode = EditorSettings.spritePackerMode;
      if (_prevPackerMode != SpritePackerMode.Disabled)
      {
        EditorSettings.spritePackerMode = SpritePackerMode.Disabled;
        _packerToggled = true;
      }
    }
    catch (Exception e)
    {
      Debug.LogWarning($"Could not disable SpritePacker: {e.Message}");
    }
  }

  private void RestoreSpritePacker()
  {
    try
    {
      if (_packerToggled)
      {
        EditorSettings.spritePackerMode = _prevPackerMode;
        _packerToggled = false;
      }
    }
    catch (Exception e)
    {
      Debug.LogWarning($"Could not restore SpritePacker: {e.Message}");
    }
  }

  private void CaptureTexturesForPrefabs()
  {
    var all = GetFilesFromSearchPath();
    CaptureSpecificPrefabs(all, deleteOutputOnFullRun);
  }

  private void RunSingleAfterSceneLoad()
  {
    EditorApplication.delayCall -= RunSingleAfterSceneLoad;

    var activeScene = SceneManager.GetActiveScene();
    if (!activeScene.path.EndsWith("GeneratePrefabIcons.unity"))
    {
      Debug.LogError("Scene not loaded as expected!");
      isRunning = false;
      return;
    }

    try
    {
      GameObject target = null;

      if (testPrefab != null)
      {
        target = testPrefab;
      }
      else
      {
        var list = GetFilesFromSearchPath();
        target = list.FirstOrDefault(go => go != null && !ShouldSkip(go));
        if (target == null)
        {
          Debug.LogWarning("Test Run: No suitable prefab found (all excluded or none discovered).");
        }
      }

      if (target != null)
      {
        CaptureSpecificPrefabs(new[] { target }, deleteOutputOnTestRun);
        RequestAtlasRepackNonInvasive(); // pack-only
      }
    }
    finally
    {
      isRunning = false;
    }

    try
    {
      if (!string.IsNullOrEmpty(lastScenePath))
        EditorSceneManager.OpenScene(lastScenePath, OpenSceneMode.Single);
    }
    catch
    {
      Debug.LogError($"Failed to open scene at {PrefabGenScenePath}");
    }
  }

  private void RunGenerationAfterSceneLoad()
  {
    EditorApplication.delayCall -= RunGenerationAfterSceneLoad;

    var activeScene = SceneManager.GetActiveScene();
    if (!activeScene.path.EndsWith("GeneratePrefabIcons.unity"))
    {
      Debug.LogError("Scene not loaded as expected!");
      isRunning = false;
      return;
    }

    try
    {
      CaptureTexturesForPrefabs();
      RequestAtlasRepackNonInvasive(); // pack-only
    }
    finally
    {
      isRunning = false;
    }

    try
    {
      if (lastScenePath != string.Empty)
      {
        EditorSceneManager.OpenScene(lastScenePath, OpenSceneMode.Single);
      }
    }
    catch (Exception)
    {
      Debug.LogError($"Failed to open scene at {PrefabGenScenePath}");
    }
  }

  private static bool TrySwitchToPrefabGenerationScene()
  {
    var activeScene = SceneManager.GetActiveScene();
    var isGenerationScene = activeScene.path.EndsWith("GeneratePrefabIcons.unity");
    lastScenePath = isGenerationScene ? "" : activeScene.path;

    if (!isGenerationScene && activeScene.isDirty)
    {
      if (!EditorSceneManager.SaveScene(activeScene))
      {
        Debug.LogError($"Failed to save active scene: {activeScene.path}");
        return false;
      }
    }

    var scene = EditorSceneManager.OpenScene(PrefabGenScenePath, OpenSceneMode.Single);
    if (!scene.IsValid())
    {
      Debug.LogError($"Failed to open scene at {PrefabGenScenePath}");
      return false;
    }
    return true;
  }

  private bool ShouldSkipDirectory(string rootDir, string prefabFilePath)
  {
    if (excludeDirectoryNames == null || excludeDirectoryNames.Count == 0)
      return false;

    var normalizedRoot = rootDir.Replace('\\', '/').TrimEnd('/');
    var normalizedFile = prefabFilePath.Replace('\\', '/');
    var directoryPart = Path.GetDirectoryName(normalizedFile);
    if (string.IsNullOrEmpty(directoryPart))
      return false;

    var normalizedDir = directoryPart.Replace('\\', '/').TrimEnd('/');
    var relativeDir = normalizedDir;
    if (normalizedDir.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
    {
      relativeDir = normalizedDir.Substring(normalizedRoot.Length).TrimStart('/');
    }

    if (string.IsNullOrEmpty(relativeDir))
      return false;

    var segments = relativeDir.Split('/');
    for (var i = 0; i < segments.Length; i++)
    {
      var segment = segments[i];
      if (string.IsNullOrEmpty(segment)) continue;

      for (var j = 0; j < excludeDirectoryNames.Count; j++)
      {
        var excluded = excludeDirectoryNames[j];
        if (string.IsNullOrWhiteSpace(excluded)) continue;
        if (string.Equals(segment, excluded.Trim(), StringComparison.OrdinalIgnoreCase))
          return true;
      }
    }

    return false;
  }

  private List<GameObject> GetFilesFromSearchPath()
  {
    objList.Clear();
    var rootDirs = searchDirectory
      ? new List<string> { AssetDatabase.GetAssetPath(searchDirectory) }
      : searchDirectoryPaths;

    var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var localList = new List<GameObject>();

    if (rootDirs == null)
      return localList;

    for (var i = 0; i < rootDirs.Count; i++)
    {
      var rootDir = rootDirs[i];
      if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
        continue;

      var filePaths = Directory.GetFiles(rootDir, "*.prefab", SearchOption.AllDirectories);
      for (var j = 0; j < filePaths.Length; j++)
      {
        var filePath = filePaths[j].Replace('\\', '/');
        if (!seenPaths.Add(filePath))
          continue;

        if (ShouldSkipDirectory(rootDir, filePath))
          continue;

        var obj = AssetDatabase.LoadAssetAtPath(filePath, typeof(GameObject)) as GameObject;
        if (obj != null)
        {
          objList.Add(obj);
          localList.Add(obj);
        }
      }
    }

    return localList;
  }

  // ===== Atlas: non-invasive repack only =====

  private void RequestAtlasRepackNonInvasive()
  {
    if (!repackAtlasAtEnd) return; // optional toggle

    var atlasPath = GetSpriteAtlasPath();
    var atlasObj = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
    if (!atlasObj)
    {
      Debug.LogWarning($"SpriteAtlas not found at {atlasPath}");
      return;
    }

    try
    {
      SpriteAtlasUtility.PackAtlases(new[] { atlasObj }, EditorUserBuildSettings.activeBuildTarget);
      Debug.Log("SpriteAtlas repacked (non-invasive).");
    }
    catch (Exception e)
    {
      Debug.LogWarning($"PackAtlases failed: {e.Message}");
    }
  }

  private string GetSpriteAtlasPath()
  {
    return targetSpriteAtlas ? AssetDatabase.GetAssetPath(targetSpriteAtlas) : targetSpriteAtlasPath;
  }

  private static void DeleteAllPngsInOutputFolder()
  {
    string[] folders = { OutputDirPath };
    foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", folders))
    {
      var path = AssetDatabase.GUIDToAssetPath(guid);
      if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
      {
        AssetDatabase.DeleteAsset(path);
      }
    }
  }

  // ===== Camera / capture =====

  private RenderTexture _rt;
  private const int RtDepth = 24;
  private const float CamFov = 35f;

  private static GameObject CreateOrGetPreviewRoot()
  {
    var active = SceneManager.GetActiveScene();

    if (_previewRoot != null)
    {
      if (_previewRoot.scene != active)
        SceneManager.MoveGameObjectToScene(_previewRoot, active);

      _previewRoot.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
      return _previewRoot;
    }

    _previewRoot = new GameObject("__PreviewRoot");
    _previewRoot.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

    SceneManager.MoveGameObjectToScene(_previewRoot, active);
    return _previewRoot;
  }

  private bool TryGetTransformOverride(string prefabName, out Vector3 rotationEuler, out Vector3 positionOffset)
  {
    rotationEuler = Vector3.zero;
    positionOffset = Vector3.zero;

    if (string.IsNullOrEmpty(prefabName) || prefabTransformOverrides == null)
      return false;

    for (var i = 0; i < prefabTransformOverrides.Count; i++)
    {
      var entry = prefabTransformOverrides[i];
      if (entry == null || string.IsNullOrWhiteSpace(entry.prefabName)) continue;

      if (string.Equals(entry.prefabName.Trim(), prefabName, StringComparison.OrdinalIgnoreCase))
      {
        rotationEuler = entry.rotationEuler;
        positionOffset = entry.positionOffset;
        return true;
      }
    }

    return false;
  }

  private void Capture(GameObject prefab)
  {
    EnsurePreviewCamera(width, height);

    GameObject instance = null;
    Texture2D tex = null;
    var prevActive = RenderTexture.active;
    var prevTarget = previewCamera.targetTexture;

    try
    {
      var root = CreateOrGetPreviewRoot();
      TryGetTransformOverride(prefab.name, out var rotationOverride, out var offsetOverride);

      // 1) Clone
      instance = Instantiate(prefab);
      instance.name = prefab.name + "_PreviewClone";
      instance.transform.SetParent(root.transform, false);
      instance.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
      instance.transform.position = Vector3.zero;
      instance.transform.rotation = Quaternion.Euler(rotationOverride);
      instance.transform.localScale = Vector3.one;
      Physics.SyncTransforms();

      // 2) Bounds & framing (NEW: robust bounds)
      var b = GetIconBounds(instance, useCollidersForBounds, ignoreTriggerColliders, rejectFarOutliers, outlierFactor, boundsExcludeContains);
      if (b.size == Vector3.zero)
      {
        // Fall back to renderer bounds if custom filtering found nothing
        b = GetRenderableBounds(instance);
        if (b.size == Vector3.zero)
        {
          Debug.LogWarning($"No visible bounds found on {prefab.name}, skipping.");
          return;
        }
      }

      var aspect = (float)width / Mathf.Max(1, height);

      // Camera orientation: pitch/yaw, roll locked to 0
      var camRot = Quaternion.Euler(cameraPitchDegrees, cameraYawDegrees, 0f);
      var forward = camRot * Vector3.forward;

      // Tight OBB-fit distance so the object fills at least 'minFrameFill' of the frame
      var distance = ComputeDistanceOBBFit(b, camRot, previewCamera.fieldOfView, aspect, minFrameFill) * 1.02f; // tiny guard band

      var camPos = b.center - forward * distance;
      previewCamera.transform.SetPositionAndRotation(camPos, camRot);

      if (offsetOverride != Vector3.zero)
      {
        instance.transform.position = offsetOverride;
      }

      // Near/Far clip safety
      var extMag = b.extents.magnitude + offsetOverride.magnitude;
      previewCamera.nearClipPlane = Mathf.Max(0.001f, distance - extMag * 2f);
      previewCamera.farClipPlane = Mathf.Max(previewCamera.farClipPlane, distance + extMag * 4f);

      // 3) Shared camera-relative studio lights (key + fill) + temporary ambient boost
      if (sceneLight == null)
      {
        sceneLight = new GameObject("PreviewLight");
        sceneLight.transform.SetParent(root.transform, false);
        sceneLight.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        var light = sceneLight.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = Color.white;
        light.shadows = LightShadows.None;
      }

      var keyLight = sceneLight.GetComponent<Light>();
      if (keyLight != null)
      {
        keyLight.intensity = keyLightIntensity;
        sceneLight.transform.rotation = camRot * Quaternion.Euler(25f, -30f, 0f);
      }

      if (fillLight == null)
      {
        fillLight = new GameObject("PreviewFillLight");
        fillLight.transform.SetParent(root.transform, false);
        fillLight.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        var light = fillLight.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(0.92f, 0.95f, 1f, 1f);
        light.shadows = LightShadows.None;
      }

      var fill = fillLight.GetComponent<Light>();
      if (fill != null)
      {
        fill.intensity = fillLightIntensity;
        fillLight.transform.rotation = camRot * Quaternion.Euler(-15f, 40f, 0f);
      }

      // 4) Render
      previewCamera.targetTexture = _rt;
      previewCamera.Render();

      // 5) Save PNG
      tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
      RenderTexture.active = _rt;
      tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
      tex.Apply();

      var texturePath = $"{OutputDirPath}{prefab.name}.png";
      File.WriteAllBytes(texturePath, tex.EncodeToPNG());

      spritePaths.Add(texturePath);
      pendingImportPaths.Add(texturePath);
    }
    finally
    {
      RenderTexture.active = prevActive;
      previewCamera.targetTexture = prevTarget;

      SafeDestroy(tex);
      SafeDestroy(instance);
    }
  }

  /// <summary>
  /// Compute camera distance so the camera-space AABB of the prefab fills the frame
  /// by at least 'minFill' in both axes (perspective camera).
  /// </summary>
  private static float ComputeDistanceOBBFit(Bounds worldBounds, Quaternion camRot, float fovDeg, float aspect, float minFill)
  {
    // World-space half-sizes of the AABB
    var e = worldBounds.extents;

    // Camera basis in world space
    var r = camRot * Vector3.right;
    var u = camRot * Vector3.up;
    var f = camRot * Vector3.forward;

    // Per-axis absolute dot products to project the AABB onto camera axes
    var ex = new Vector3(Mathf.Abs(Vector3.Dot(Vector3.right, r)),
      Mathf.Abs(Vector3.Dot(Vector3.up, r)),
      Mathf.Abs(Vector3.Dot(Vector3.forward, r)));
    var ey = new Vector3(Mathf.Abs(Vector3.Dot(Vector3.right, u)),
      Mathf.Abs(Vector3.Dot(Vector3.up, u)),
      Mathf.Abs(Vector3.Dot(Vector3.forward, u)));
    var ez = new Vector3(Mathf.Abs(Vector3.Dot(Vector3.right, f)),
      Mathf.Abs(Vector3.Dot(Vector3.up, f)),
      Mathf.Abs(Vector3.Dot(Vector3.forward, f)));

    // Camera-space half-sizes
    var halfX = ex.x * e.x + ex.y * e.y + ex.z * e.z; // horizontal
    var halfY = ey.x * e.x + ey.y * e.y + ey.z * e.z; // vertical
    var halfZ = ez.x * e.x + ez.y * e.y + ez.z * e.z; // depth (for near safety)

    // FOVs
    var fovV = fovDeg * Mathf.Deg2Rad;
    var tanV = Mathf.Tan(0.5f * fovV);
    var tanH = tanV * aspect;

    // Ensure the object occupies at least 'minFill' of the view
    minFill = Mathf.Clamp(minFill, 0.01f, 0.98f);
    var distX = halfX / (tanH * minFill);
    var distY = halfY / (tanV * minFill);

    // Choose the limiting axis and ensure we're in front of the geometry by a hair
    var dist = Mathf.Max(distX, distY);
    return Mathf.Max(dist, halfZ * 1.05f);
  }

  /// <summary>
  /// Robust bounds for icon: prefers colliders (optionally skipping triggers) or visible mesh renderers,
  /// ignores particle/VFX renderers, and drops far-out children by cluster distance.
  /// </summary>
  private static Bounds GetIconBounds(GameObject root, bool useColliders, bool skipTriggers, bool dropOutliers, float outlierMul, List<string> nameExcludes)
  {
    nameExcludes ??= new List<string>();
    var excludes = nameExcludes.Where(s => !string.IsNullOrEmpty(s)).Select(s => s.ToLowerInvariant()).ToList();

    var boundsList = new List<Bounds>();
    var centers = new List<Vector3>();

    if (useColliders)
    {
      var cols = root.GetComponentsInChildren<Collider>(includeInactive: false);
      foreach (var c in cols)
      {
        if (skipTriggers && c.isTrigger) continue;
        if (!c.enabled) continue;
        if (IsNameExcluded(c.gameObject.name, excludes)) continue;

        // Only colliders with positive size
        var b = c.bounds;
        if (b.size == Vector3.zero) continue;

        boundsList.Add(b);
        centers.Add(b.center);
      }
    }
    else
    {
      // Mesh + Skinned renderers only; ignore particle/VFX, trail, line, etc.
      var mrs = root.GetComponentsInChildren<Renderer>(includeInactive: false);
      foreach (var r in mrs)
      {
        if (!r.enabled) continue;
        if (r is ParticleSystemRenderer) continue; // ignore VFX shells
        if (IsNameExcluded(r.gameObject.name, excludes)) continue;

        // Skip "editor only" layers if you use them; example (optional):
        // if (r.gameObject.layer == LayerMask.NameToLayer("EditorOnly")) continue;

        var b = r.bounds;
        if (b.size == Vector3.zero) continue;

        boundsList.Add(b);
        centers.Add(b.center);
      }
    }

    if (boundsList.Count == 0)
      return new Bounds(root.transform.position, Vector3.zero);

    // Optional outlier rejection (robust to one child far away)
    if (dropOutliers && boundsList.Count > 1)
    {
      var centroid = Vector3.zero;
      for (var i = 0; i < centers.Count; i++) centroid += centers[i];
      centroid /= centers.Count;

      // distances of centers from centroid
      var dists = centers.Select(c => (c - centroid).magnitude).ToArray();
      var median = QuickMedian(dists);
      var mad = QuickMedian(dists.Select(d => Mathf.Abs(d - median)).ToArray());
      var thresh = median + outlierMul * (mad <= 1e-5f ? 1f : mad);

      var kept = new List<Bounds>();
      for (var i = 0; i < boundsList.Count; i++)
      {
        if (dists[i] <= thresh) kept.Add(boundsList[i]);
      }
      if (kept.Count > 0) boundsList = kept;
    }

    // Merge remaining bounds
    var merged = boundsList[0];
    for (var i = 1; i < boundsList.Count; i++) merged.Encapsulate(boundsList[i]);
    return merged;
  }

  private static bool IsNameExcluded(string name, List<string> excludes)
  {
    if (excludes == null || excludes.Count == 0) return false;
    var lower = name.ToLowerInvariant();
    for (var i = 0; i < excludes.Count; i++)
    {
      var t = excludes[i];
      if (string.IsNullOrEmpty(t)) continue;
      if (lower.Contains(t)) return true;
    }
    return false;
  }

  private static float QuickMedian(IList<float> arr)
  {
    if (arr == null || arr.Count == 0) return 0f;
    var tmp = new List<float>(arr);
    tmp.Sort();
    var n = tmp.Count;
    if (n % 2 == 1) return tmp[n / 2];
    return 0.5f * (tmp[n / 2 - 1] + tmp[n / 2]);
  }

  /// <summary>
  /// Legacy simple renderer-bounds (kept as fallback).
  /// </summary>
  private static Bounds GetRenderableBounds(GameObject root)
  {
    var renderers = root.GetComponentsInChildren<Renderer>();
    if (renderers == null || renderers.Length == 0) return new Bounds(root.transform.position, Vector3.zero);

    var b = renderers[0].bounds;
    for (var i = 1; i < renderers.Length; i++)
      b.Encapsulate(renderers[i].bounds);
    return b;
  }

  private void OnDisable()
  {
    if (_rt != null)
    {
      _rt.Release();
      _rt = null;
    }

    if (_previewRoot != null)
    {
      SafeDestroy(_previewRoot);
      _previewRoot = null;
    }
    if (_studioReflectionCubemap != null)
    {
      SafeDestroy(_studioReflectionCubemap);
      _studioReflectionCubemap = null;
    }
    sceneLight = null;
    fillLight = null;
  }

  private void EnsureDefaultSearchDirectories()
  {
    if (searchDirectoryPaths == null)
      searchDirectoryPaths = new List<string>();

    const string defaultRoot = "Assets/ValheimVehicles/Prefabs";
    if (!searchDirectoryPaths.Any(p => string.Equals(p?.TrimEnd('/', '\\'), defaultRoot, StringComparison.OrdinalIgnoreCase)))
    {
      searchDirectoryPaths.Add(defaultRoot);
    }

    if (excludeDirectoryNames == null)
    {
      excludeDirectoryNames = new List<string>
      {
        "test",
        "tests",
        "Backups",
        "Deprecated",
        "GUI"
      };
    }
  }

  /// <summary>
  /// Builds a bright HDR studio environment cubemap with overhead/side softboxes and a mid-bright
  /// floor bounce so PBR metallic materials (which get almost all brightness from specular reflections)
  /// render clearly instead of reflecting a black/unbaked scene skybox.
  /// </summary>
  private static Cubemap CreateStudioReflectionCubemap(int size = 64)
  {
    var cubemap = new Cubemap(size, TextureFormat.RGBAHalf, true)
    {
      name = "__PrefabIconStudioReflection",
      hideFlags = HideFlags.HideAndDontSave,
      wrapMode = TextureWrapMode.Clamp,
      filterMode = FilterMode.Trilinear
    };

    var keyDir = new Vector3(-0.45f, 0.72f, -0.52f).normalized;
    var fillDir = new Vector3(0.65f, 0.45f, -0.60f).normalized;
    var rimDir = new Vector3(0.15f, 0.55f, 0.82f).normalized;

    var pixels = new Color[size * size];
    var faces = new[]
    {
      CubemapFace.PositiveX,
      CubemapFace.NegativeX,
      CubemapFace.PositiveY,
      CubemapFace.NegativeY,
      CubemapFace.PositiveZ,
      CubemapFace.NegativeZ
    };

    foreach (var face in faces)
    {
      for (var y = 0; y < size; y++)
      {
        var v = ((y + 0.5f) / size) * 2f - 1f;
        for (var x = 0; x < size; x++)
        {
          var u = ((x + 0.5f) / size) * 2f - 1f;
          var dir = CubemapFaceDirection(face, u, v);

          // Studio dome gradient: bright ceiling, neutral horizon, mid-bright floor bounce
          Color baseCol;
          if (dir.y >= 0f)
          {
            baseCol = Color.Lerp(
              new Color(0.75f, 0.78f, 0.82f, 1f),
              new Color(1.10f, 1.12f, 1.15f, 1f),
              Mathf.Sqrt(dir.y)
            );
          }
          else
          {
            baseCol = Color.Lerp(
              new Color(0.70f, 0.72f, 0.75f, 1f),
              new Color(0.45f, 0.47f, 0.50f, 1f),
              Mathf.Sqrt(-dir.y)
            );
          }

          // Broad studio softbox lobes
          var keyLobe = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(dir, keyDir)), 6f);
          var fillLobe = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(dir, fillDir)), 5f);
          var rimLobe = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(dir, rimDir)), 8f);

          var col = baseCol
                    + new Color(1.0f, 0.98f, 0.94f, 0f) * (keyLobe * 1.4f)
                    + new Color(0.90f, 0.95f, 1.0f, 0f) * (fillLobe * 0.9f)
                    + new Color(0.95f, 0.97f, 1.0f, 0f) * (rimLobe * 0.8f);
          col.a = 1f;
          pixels[y * size + x] = col;
        }
      }

      cubemap.SetPixels(pixels, face);
    }

    cubemap.Apply(updateMipmaps: true, makeNoLongerReadable: false);
    return cubemap;
  }

  private static Vector3 CubemapFaceDirection(CubemapFace face, float u, float v)
  {
    return face switch
    {
      CubemapFace.PositiveX => new Vector3(1f, -v, -u).normalized,
      CubemapFace.NegativeX => new Vector3(-1f, -v, u).normalized,
      CubemapFace.PositiveY => new Vector3(u, 1f, v).normalized,
      CubemapFace.NegativeY => new Vector3(u, -1f, -v).normalized,
      CubemapFace.PositiveZ => new Vector3(u, -v, 1f).normalized,
      CubemapFace.NegativeZ => new Vector3(-u, -v, -1f).normalized,
      _ => Vector3.up
    };
  }

  private void EnsurePreviewCamera(int w, int h)
  {
    var root = CreateOrGetPreviewRoot();

    if (previewCamera == null)
    {
      var go = new GameObject("PreviewCamera");
      go.transform.SetParent(root.transform, false);
      go.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

      previewCamera = go.AddComponent<Camera>();
      previewCamera.clearFlags = CameraClearFlags.SolidColor;
      previewCamera.backgroundColor = new Color(0, 0, 0, 0);
      previewCamera.orthographic = false;
      previewCamera.fieldOfView = CamFov;
      previewCamera.nearClipPlane = 0.01f;
      previewCamera.farClipPlane = 1000f;
      previewCamera.enabled = false; // manual renders only
    }

    // (Re)make RT if size changed
    if (_rt == null || _rt.width != w || _rt.height != h)
    {
      if (_rt != null) _rt.Release();
      _rt = new RenderTexture(w, h, RtDepth, RenderTextureFormat.ARGB32)
      {
        antiAliasing = 4
      };
      _rt.Create();
    }
  }

  private static void SafeDestroy(Object obj)
  {
    if (obj == null) return;
    DestroyImmediate(obj);
  }

  [UsedImplicitly]
  private void CaptureWithCustomCamera(GameObject obj)
  {
    // Legacy helper; unused in the new pipeline
  }
}

/// <summary>
/// Applies sprite importer settings automatically for icons generated under OutputDirPath.
/// This guarantees correct settings without per-file SaveAndReimport spam.
/// </summary>
public class PrefabIconImportPostprocessor : AssetPostprocessor
{
  private void OnPreprocessTexture()
  {
    if (!(assetImporter is TextureImporter ti)) return;

    var outDir = PrefabThumbnailGenerator.OutputDirPath;
    if (string.IsNullOrEmpty(outDir)) return;

    // Normalize separators and compare prefix
    var path = assetPath.Replace('\\', '/');
    var dir = outDir.Replace('\\', '/');

    if (!path.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
      return;

    ti.textureType = TextureImporterType.Sprite;
    ti.spriteImportMode = SpriteImportMode.Single;
    ti.alphaIsTransparency = true;
    ti.textureCompression = TextureImporterCompression.Uncompressed;
    ti.mipmapEnabled = false;
    ti.sRGBTexture = true;
    ti.npotScale = TextureImporterNPOTScale.None;
  }
}