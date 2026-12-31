using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using PowerSystem;
using PowerSystem.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using PowerSystem.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem.Demo;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.RailSystem;

/// <summary>
/// Headless NUnity module supplying Unity engine externs needed to exercise the
/// standalone Rail Demo Harness MonoBehaviours without the Unity Editor.
/// Uses its own Harmony ID and unpatches cleanly in <see cref="Reset"/>.
/// </summary>
internal sealed class RailDemoHarnessModule : IUnityHarnessModule
{
  public const string HarmonyId = "com.valheimvehicles.tests.raildemoharness";

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static RailDemoHarnessModule? _active;
  private Harmony? _ownHarmony;
  private UnityObjectRegistry? _registry;

  private readonly Dictionary<Rigidbody, bool> _detectCollisions = new(RefEq<Rigidbody>.Instance);
  private readonly Dictionary<Collider, Bounds> _colliderBounds = new(RefEq<Collider>.Instance);
  private readonly Dictionary<Collider, bool> _colliderIsTrigger = new(RefEq<Collider>.Instance);
  private readonly Dictionary<Collider, bool> _colliderEnabled = new(RefEq<Collider>.Instance);
  private readonly Dictionary<Renderer, bool> _rendererEnabled = new(RefEq<Renderer>.Instance);
  private readonly Dictionary<Renderer, Material?> _rendererMaterial = new(RefEq<Renderer>.Instance);
  private readonly Dictionary<LineRenderer, int> _linePositionCount = new(RefEq<LineRenderer>.Instance);
  private readonly Dictionary<Mesh, Vector3[]> _meshVertices = new(RefEq<Mesh>.Instance);
  private readonly Dictionary<Mesh, int[]> _meshTriangles = new(RefEq<Mesh>.Instance);
  private readonly Dictionary<Mesh, Vector3[]> _meshNormals = new(RefEq<Mesh>.Instance);
  private readonly Dictionary<MeshFilter, Mesh?> _meshFilterMesh = new(RefEq<MeshFilter>.Instance);
  private readonly Dictionary<MeshCollider, Mesh?> _meshColliderMesh = new(RefEq<MeshCollider>.Instance);
  private readonly Dictionary<int, Collider> _raycastHitColliders = new();
  private int _nextHitColliderId = 1000;

  public bool IsPlaying { get; set; } = true;
  public bool IsEditor { get; set; }
  public string PersistentDataPath { get; set; } = Path.Combine(Path.GetTempPath(), "ValheimVehicles_RailDemoTests");
  public int ScreenHeight { get; set; } = 1080;

  public List<(Collider A, Collider B, bool Ignore)> IgnoredCollisions { get; } = new();
  public Func<Vector3, Vector3, RaycastHit[], float, int, int>? OnRaycastNonAlloc { get; set; }
  public Func<Vector3, Vector3, float, int, (bool Hit, RaycastHit Info)>? OnRaycast { get; set; }

  // IMGUI interaction scripting for RailTestSceneConfigurator.OnGUI tests
  public HashSet<string> ButtonsToClick { get; } = new(StringComparer.Ordinal);
  public HashSet<string> TogglesToFlip { get; } = new(StringComparer.Ordinal);
  public Dictionary<int, float> SliderOverridesByCallIndex { get; } = new();
  public int SliderCallCount { get; private set; }
  public List<string> RenderedLabels { get; } = new();

  public void ResetGuiFrame()
  {
    SliderCallCount = 0;
    RenderedLabels.Clear();
  }

  public void SetColliderBounds(Collider collider, Bounds bounds) => _colliderBounds[collider] = bounds;
  public void SetColliderIsTrigger(Collider collider, bool isTrigger) => _colliderIsTrigger[collider] = isTrigger;
  public bool GetRendererEnabled(Renderer renderer) => _rendererEnabled.TryGetValue(renderer, out var e) ? e : true;

  public RaycastHit CreateRaycastHit(Collider? collider, Vector3 point, Vector3 normal)
  {
    var hit = default(RaycastHit);
    hit.point = point;
    hit.normal = normal;
    if (collider != null)
    {
      var id = _nextHitColliderId++;
      _raycastHitColliders[id] = collider;
      var boxed = (object)hit;
      var field = typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic);
      field?.SetValue(boxed, id);
      hit = (RaycastHit)boxed;
    }
    return hit;
  }

  public void Apply(Harmony harmony, UnityObjectRegistry registry)
  {
    _registry = registry;
    _active = this;
    _ownHarmony = new Harmony(HarmonyId);

    // Object instantiation (non-generic internal calls only — never patch generic Instantiate<T>)
    Patch(_ownHarmony, AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingle", new[] { typeof(UnityEngine.Object) }), nameof(Obj_CloneSingle));
    Patch(_ownHarmony, AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }), nameof(Obj_CloneSingleWithParent));
    Patch(_ownHarmony, AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingle", new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }), nameof(Obj_InstantiateSingle));
    Patch(_ownHarmony, AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(Vector3), typeof(Quaternion) }), nameof(Obj_InstantiateSingleWithParent));

    // GameObject & Scene & Transform.root
    Patch(_ownHarmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.Find), new[] { typeof(string) }), nameof(GO_Find));
    Patch(_ownHarmony, AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(GO_CreatePrimitive));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(GameObject), nameof(GameObject.scene)), nameof(GO_GetScene));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Scene), nameof(Scene.name)), nameof(Scene_GetName));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.root)), nameof(Tr_GetRoot));

    // Support [RequireComponent(typeof(LineRenderer))] when adding EitrTransferBeamController
    var addCompInternal = AccessTools.Method(typeof(GameObject), "Internal_AddComponentWithType", new[] { typeof(Type) });
    if (addCompInternal != null)
    {
      _ownHarmony.Patch(addCompInternal, postfix: new HarmonyMethod(typeof(RailDemoHarnessModule), nameof(GO_AddComponentPostfix)));
    }
    var addCompPublic = AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) });
    if (addCompPublic != null)
    {
      _ownHarmony.Patch(addCompPublic, postfix: new HarmonyMethod(typeof(RailDemoHarnessModule), nameof(GO_AddComponentPostfix)));
    }

    // Rigidbody extras
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_GetWorldCenterOfMass));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.detectCollisions)), nameof(Rb_GetDetectCollisions));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.detectCollisions)), nameof(Rb_SetDetectCollisions));

    // Collider & Physics
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Col_GetBounds));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_GetIsTrigger));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_SetIsTrigger));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_GetEnabled));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_SetEnabled));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(BoxCol_GetCenter));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxCol_GetSize));
    Patch(_ownHarmony, AccessTools.Constructor(typeof(Mesh)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVertices));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_SetNormals));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), new[] { typeof(bool) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.Clear), Type.EmptyTypes), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.SetVertices), new[] { typeof(Vector3[]) }), nameof(Mesh_SetVertices));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.SetNormals), new[] { typeof(Vector3[]) }), nameof(Mesh_SetNormals));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(int[]), typeof(int) }), nameof(Mesh_SetTrianglesSubmesh));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.SetTriangles), new[] { typeof(int[]), typeof(int), typeof(bool) }), nameof(Mesh_SetTrianglesSubmesh));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.Optimize), Type.EmptyTypes), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.MarkDynamic), Type.EmptyTypes), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.UploadMeshData), new[] { typeof(bool) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_GetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_SetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MeshFilter_GetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh)), nameof(MeshFilter_SetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_GetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_SetSharedMesh));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.sharedMaterial)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.material)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.contactOffset)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }), nameof(Phys_IgnoreCollision));
    Patch(_ownHarmony, AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc), new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }), nameof(Phys_RaycastNonAlloc));
    Patch(_ownHarmony, AccessTools.Method(typeof(Physics), nameof(Physics.Raycast), new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }), nameof(Phys_Raycast));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(Hit_GetCollider));

    // Application
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Application), nameof(Application.isPlaying)), nameof(App_GetIsPlaying));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Application), nameof(Application.isEditor)), nameof(App_GetIsEditor));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Application), nameof(Application.persistentDataPath)), nameof(App_GetPersistentDataPath));

    // Shader / Material / MaterialPropertyBlock / Renderer / LineRenderer
    Patch(_ownHarmony, AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }), nameof(Shader_PropertyToID));
    Patch(_ownHarmony, AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }), nameof(Shader_Find));
    Patch(_ownHarmony, AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Material), nameof(Material.color)), nameof(Mat_GetColor));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Material), nameof(Material.renderQueue)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.SetColor), new[] { typeof(string), typeof(Color) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.SetColor), new[] { typeof(int), typeof(Color) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(string), typeof(float) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(int), typeof(float) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.SetInt), new[] { typeof(string), typeof(int) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.EnableKeyword), new[] { typeof(string) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.DisableKeyword), new[] { typeof(string) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Constructor(typeof(MaterialPropertyBlock)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(NoOp));

    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Rend_GetEnabled));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(Rend_SetEnabled));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Rend_GetSharedMaterial));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Rend_SetSharedMaterial));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(Rend_SetSharedMaterial));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.lightProbeUsage)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.reflectionProbeUsage)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Renderer), nameof(Renderer.GetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(NoOp));

    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(int) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Material), nameof(Material.renderQueue)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(Line_GetPositionCount));
    Patch(_ownHarmony, AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(Line_SetPositionCount));
    Patch(_ownHarmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }), nameof(NoOp));
    Patch(_ownHarmony, AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPosition), new[] { typeof(int), typeof(Vector3) }), nameof(NoOp));

    // Screen / GUI / GUILayout (resolved via AccessTools.TypeByName because IMGUIModule is loaded at runtime)
    Patch(_ownHarmony, AccessTools.PropertyGetter(typeof(Screen), nameof(Screen.height)), nameof(Screen_GetHeight));
    var guiType = AccessTools.TypeByName("UnityEngine.GUI");
    var guiSkinType = AccessTools.TypeByName("UnityEngine.GUISkin");
    var guiStyleType = AccessTools.TypeByName("UnityEngine.GUIStyle");
    var guiLayoutType = AccessTools.TypeByName("UnityEngine.GUILayout");
    var guiLayoutOptionArrayType = AccessTools.TypeByName("UnityEngine.GUILayoutOption")?.MakeArrayType();

    if (guiType != null && guiSkinType != null && guiStyleType != null && guiLayoutType != null && guiLayoutOptionArrayType != null)
    {
      Patch(_ownHarmony, AccessTools.PropertyGetter(guiType, "skin"), nameof(Gui_GetSkin));
      Patch(_ownHarmony, AccessTools.PropertyGetter(guiSkinType, "box"), nameof(GuiSkin_GetBox));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "BeginArea", new[] { typeof(Rect), guiStyleType }), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "EndArea"), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "BeginScrollView", new[] { typeof(Vector2), guiLayoutOptionArrayType }), nameof(GuiLayout_BeginScrollView));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "EndScrollView"), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "Label", new[] { typeof(string), guiLayoutOptionArrayType }), nameof(GuiLayout_Label));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "Space", new[] { typeof(float) }), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "BeginHorizontal", new[] { guiLayoutOptionArrayType }), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "EndHorizontal"), nameof(NoOp));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "Button", new[] { typeof(string), guiLayoutOptionArrayType }), nameof(GuiLayout_Button));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "HorizontalSlider", new[] { typeof(float), typeof(float), typeof(float), guiLayoutOptionArrayType }), nameof(GuiLayout_HorizontalSlider));
      Patch(_ownHarmony, AccessTools.Method(guiLayoutType, "Toggle", new[] { typeof(bool), typeof(string), guiLayoutOptionArrayType }), nameof(GuiLayout_Toggle));
    }
  }

  public void Reset()
  {
    _ownHarmony?.UnpatchAll(HarmonyId);
    _ownHarmony = null;
    _detectCollisions.Clear();
    _colliderBounds.Clear();
    _colliderIsTrigger.Clear();
    _colliderEnabled.Clear();
    _rendererEnabled.Clear();
    _rendererMaterial.Clear();
    _linePositionCount.Clear();
    _meshVertices.Clear();
    _meshTriangles.Clear();
    _meshNormals.Clear();
    _meshFilterMesh.Clear();
    _meshColliderMesh.Clear();
    _raycastHitColliders.Clear();
    IgnoredCollisions.Clear();
    ButtonsToClick.Clear();
    TogglesToFlip.Clear();
    SliderOverridesByCallIndex.Clear();
    RenderedLabels.Clear();
    OnRaycastNonAlloc = null;
    OnRaycast = null;
    if (ReferenceEquals(_active, this)) _active = null;
  }

  private static void Patch(Harmony harmony, MethodBase? target, string prefixName)
  {
    if (target == null) return;
    harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(RailDemoHarnessModule), prefixName),
      transpiler: new HarmonyMethod(typeof(RailDemoHarnessModule), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int) || mi.ReturnType == typeof(byte) || mi.ReturnType == typeof(short))
        {
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        }
        else if (mi.ReturnType == typeof(float))
        {
          yield return new CodeInstruction(OpCodes.Ldc_R4, 0f);
        }
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool NoOp() => false;

  private static GameObject CloneGameObject(GameObject src, Transform? parent, bool worldPositionStays, Vector3? position, Quaternion? rotation)
  {
    var clone = new GameObject(src.name + "(Clone)");
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays);
    }

    if (position.HasValue) clone.transform.position = position.Value;
    if (rotation.HasValue) clone.transform.rotation = rotation.Value;

    // Copy commonly used component types for rail demo prefabs & convex hull preview clones
    if (src.GetComponent<Rigidbody>() != null) clone.AddComponent<Rigidbody>();
    if (src.GetComponent<BoxCollider>() != null) clone.AddComponent<BoxCollider>();
    var srcMeshCol = src.GetComponent<MeshCollider>();
    if (srcMeshCol != null)
    {
      var dstMeshCol = clone.AddComponent<MeshCollider>();
      dstMeshCol.sharedMesh = srcMeshCol.sharedMesh;
    }
    if (src.GetComponent<RailTestPylonDriver>() != null) clone.AddComponent<RailTestPylonDriver>();
    return clone;
  }

  private static bool Obj_CloneSingle(UnityEngine.Object data, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, null, false, null, null);
    }
    else
    {
      __result = data;
    }
    return false;
  }

  private static bool Obj_CloneSingleWithParent(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, parent, worldPositionStays, null, null);
    }
    else
    {
      __result = data;
    }
    return false;
  }

  private static bool Obj_InstantiateSingle(UnityEngine.Object data, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, null, false, pos, rot);
    }
    else
    {
      __result = data;
    }
    return false;
  }

  private static bool Obj_InstantiateSingleWithParent(UnityEngine.Object data, Transform parent, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, parent, true, pos, rot);
    }
    else
    {
      __result = data;
    }
    return false;
  }

  private static bool GO_Find(string name, ref GameObject? __result)
  {
    __result = null;
    if (_active?._registry == null || string.IsNullOrEmpty(name)) return false;

    var all = UnityEngine.Object.FindObjectsOfType<Transform>(false);
    for (var i = 0; i < all.Length; i++)
    {
      var tr = all[i];
      if (tr != null && tr.gameObject.activeInHierarchy && tr.gameObject.name == name)
      {
        __result = tr.gameObject;
        return false;
      }
    }
    return false;
  }

  private static bool GO_CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject(type.ToString());
    go.AddComponent<BoxCollider>();
    __result = go;
    return false;
  }

  private static bool GO_GetScene(ref Scene __result)
  {
    __result = default;
    return false;
  }

  private static bool Scene_GetName(ref string __result)
  {
    __result = "RailNetworkTesting";
    return false;
  }

  private static bool Tr_GetRoot(Transform __instance, ref Transform __result)
  {
    var curr = __instance;
    while (curr.parent != null)
    {
      curr = curr.parent;
    }
    __result = curr;
    return false;
  }

  private static void GO_AddComponentPostfix(GameObject __instance, Type componentType)
  {
    if (componentType == typeof(EitrTransferBeamController) && __instance.GetComponent<LineRenderer>() == null)
    {
      __instance.AddComponent<LineRenderer>();
    }
  }

  private static bool Rb_GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = __instance != null ? __instance.position : Vector3.zero;
    return false;
  }

  private static bool Rb_GetDetectCollisions(Rigidbody __instance, ref bool __result)
  {
    __result = _active != null && _active._detectCollisions.TryGetValue(__instance, out var v) ? v : true;
    return false;
  }

  private static bool Rb_SetDetectCollisions(Rigidbody __instance, bool value)
  {
    if (_active != null) _active._detectCollisions[__instance] = value;
    return false;
  }

  private static bool Col_GetBounds(Collider __instance, ref Bounds __result)
  {
    if (_active != null && _active._colliderBounds.TryGetValue(__instance, out var b))
    {
      __result = b;
      return false;
    }
    var pos = __instance != null && __instance.transform != null ? __instance.transform.position : Vector3.zero;
    __result = new Bounds(pos, Vector3.one);
    return false;
  }

  private static bool Col_GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = _active != null && _active._colliderIsTrigger.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool Col_SetIsTrigger(Collider __instance, bool value)
  {
    if (_active != null) _active._colliderIsTrigger[__instance] = value;
    return false;
  }

  private static bool Col_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = _active == null || !_active._colliderEnabled.TryGetValue(__instance, out var v) || v;
    return false;
  }

  private static bool Col_SetEnabled(Collider __instance, bool value)
  {
    if (_active != null) _active._colliderEnabled[__instance] = value;
    return false;
  }

  private static bool BoxCol_GetCenter(ref Vector3 __result)
  {
    __result = Vector3.zero;
    return false;
  }

  private static bool BoxCol_GetSize(ref Vector3 __result)
  {
    __result = Vector3.one;
    return false;
  }

  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
  {
    __result = _active != null && _active._meshVertices.TryGetValue(__instance, out var v) ? v : Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_SetVertices(Mesh __instance, Vector3[] __0)
  {
    if (_active != null) _active._meshVertices[__instance] = __0 ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    __result = _active != null && _active._meshTriangles.TryGetValue(__instance, out var v) ? v : Array.Empty<int>();
    return false;
  }

  private static bool Mesh_SetTriangles(Mesh __instance, int[] __0)
  {
    if (_active != null) _active._meshTriangles[__instance] = __0 ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_SetTrianglesSubmesh(Mesh __instance, int[] __0)
  {
    if (_active != null) _active._meshTriangles[__instance] = __0 ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
  {
    __result = _active != null && _active._meshNormals.TryGetValue(__instance, out var v) ? v : Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_SetNormals(Mesh __instance, Vector3[] __0)
  {
    if (_active != null) _active._meshNormals[__instance] = __0 ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result)
  {
    if (_active != null && _active._meshVertices.TryGetValue(__instance, out var verts) && verts.Length > 0)
    {
      var b = new Bounds(verts[0], Vector3.zero);
      for (var i = 1; i < verts.Length; i++) b.Encapsulate(verts[i]);
      __result = b;
      return false;
    }
    __result = new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool MeshFilter_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    __result = _active != null && _active._meshFilterMesh.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool MeshFilter_SetSharedMesh(MeshFilter __instance, Mesh? value)
  {
    if (_active != null) _active._meshFilterMesh[__instance] = value;
    return false;
  }

  private static bool MeshCol_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = _active != null && _active._meshColliderMesh.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool MeshCol_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    if (_active != null) _active._meshColliderMesh[__instance] = value;
    return false;
  }

  private static bool Phys_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    _active?.IgnoredCollisions.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool Phys_RaycastNonAlloc(
    Vector3 origin,
    Vector3 direction,
    RaycastHit[] results,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref int __result)
  {
    __result = _active?.OnRaycastNonAlloc != null
      ? _active.OnRaycastNonAlloc(origin, direction, results, maxDistance, layerMask)
      : 0;
    return false;
  }

  private static bool Phys_Raycast(
    Vector3 origin,
    Vector3 direction,
    out RaycastHit hitInfo,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref bool __result)
  {
    if (_active?.OnRaycast != null)
    {
      var (hit, info) = _active.OnRaycast(origin, direction, maxDistance, layerMask);
      hitInfo = info;
      __result = hit;
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }

  private static bool Hit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    __result = null;
    if (_active == null) return false;
    var field = typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic);
    if (field != null && field.GetValue(__instance) is int id && _active._raycastHitColliders.TryGetValue(id, out var col))
    {
      __result = col;
    }
    return false;
  }

  private static bool App_GetIsPlaying(ref bool __result)
  {
    __result = _active?.IsPlaying ?? true;
    return false;
  }

  private static bool App_GetIsEditor(ref bool __result)
  {
    __result = _active?.IsEditor ?? false;
    return false;
  }

  private static bool App_GetPersistentDataPath(ref string __result)
  {
    __result = _active?.PersistentDataPath ?? Path.GetTempPath();
    return false;
  }

  private static bool Shader_PropertyToID(string name, ref int __result)
  {
    __result = name?.GetHashCode() ?? 0;
    return false;
  }

  private static bool Shader_Find(string name, ref Shader __result)
  {
    __result = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    return false;
  }

  private static bool Mat_GetColor(ref Color __result)
  {
    __result = Color.white;
    return false;
  }

  private static bool Rend_GetEnabled(Renderer __instance, ref bool __result)
  {
    __result = _active == null || !_active._rendererEnabled.TryGetValue(__instance, out var e) || e;
    return false;
  }

  private static bool Rend_SetEnabled(Renderer __instance, bool value)
  {
    if (_active != null) _active._rendererEnabled[__instance] = value;
    return false;
  }

  private static bool Rend_GetSharedMaterial(Renderer __instance, ref Material? __result)
  {
    __result = _active != null && _active._rendererMaterial.TryGetValue(__instance, out var m) ? m : null;
    return false;
  }

  private static bool Rend_SetSharedMaterial(Renderer __instance, Material? value)
  {
    if (_active != null) _active._rendererMaterial[__instance] = value;
    return false;
  }

  private static bool Line_GetPositionCount(LineRenderer __instance, ref int __result)
  {
    __result = _active != null && _active._linePositionCount.TryGetValue(__instance, out var c) ? c : 0;
    return false;
  }

  private static bool Line_SetPositionCount(LineRenderer __instance, int value)
  {
    if (_active != null) _active._linePositionCount[__instance] = value;
    return false;
  }

  private static bool Screen_GetHeight(ref int __result)
  {
    __result = _active?.ScreenHeight ?? 1080;
    return false;
  }

  private static bool Gui_GetSkin(ref object __result)
  {
    var guiSkinType = AccessTools.TypeByName("UnityEngine.GUISkin");
    __result = guiSkinType != null ? RuntimeHelpers.GetUninitializedObject(guiSkinType) : new object();
    return false;
  }

  private static bool GuiSkin_GetBox(ref object __result)
  {
    var guiStyleType = AccessTools.TypeByName("UnityEngine.GUIStyle");
    __result = guiStyleType != null ? RuntimeHelpers.GetUninitializedObject(guiStyleType) : new object();
    return false;
  }

  private static bool GuiLayout_BeginScrollView(Vector2 scrollPosition, ref Vector2 __result)
  {
    __result = scrollPosition;
    return false;
  }

  private static bool GuiLayout_Label(string text)
  {
    _active?.RenderedLabels.Add(text);
    return false;
  }

  private static bool GuiLayout_Button(string text, ref bool __result)
  {
    __result = _active != null && _active.ButtonsToClick.Contains(text);
    return false;
  }

  private static bool GuiLayout_HorizontalSlider(float value, float leftValue, float rightValue, ref float __result)
  {
    if (_active != null)
    {
      var idx = _active.SliderCallCount++;
      if (_active.SliderOverridesByCallIndex.TryGetValue(idx, out var overridden))
      {
        __result = Mathf.Clamp(overridden, leftValue, rightValue);
        return false;
      }
    }
    __result = value;
    return false;
  }

  private static bool GuiLayout_Toggle(bool value, string text, ref bool __result)
  {
    __result = _active != null && _active.TogglesToFlip.Contains(text) ? !value : value;
    return false;
  }
}

[TestFixture]
[NonParallelizable]
public class RailDemoHarnessCoverageTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private RailDemoHarnessModule _demo = null!;

  private bool _savedUseWorld;
  private Material? _savedDebugMaterial;
  private Material? _savedBubbleMaterial;
  private Color _savedDebugColor;
  private Color _savedBubbleColor;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _demo = new RailDemoHarnessModule();
    _unity.UseModule(_physics);
    _unity.UseModule(_demo);
    _unity.Registry.FixedDeltaTime = 0.02f;
    PowerRuntimeHost.RailPowerHarnessFactory = () => new PowerSystemHarnessSimulation();

    // Access ConvexHullAPI statics AFTER Shader.PropertyToID is patched by _demo
    _savedUseWorld = ConvexHullAPI.UseWorld;
    _savedDebugMaterial = ConvexHullAPI.DebugMaterial;
    _savedBubbleMaterial = ConvexHullAPI.BubbleMaterial;
    _savedDebugColor = ConvexHullAPI.DebugMaterialColor;
    _savedBubbleColor = ConvexHullAPI.BubbleMaterialColor;
  }

  [TearDown]
  public void TearDown()
  {
    if (_unity != null)
    {
      ConvexHullAPI.UseWorld = _savedUseWorld;
      ConvexHullAPI.DebugMaterial = _savedDebugMaterial;
      ConvexHullAPI.BubbleMaterial = _savedBubbleMaterial;
      ConvexHullAPI.DebugMaterialColor = _savedDebugColor;
      ConvexHullAPI.BubbleMaterialColor = _savedBubbleColor;
      PowerRuntimeHost.RailPowerHarnessFactory = null;
      _unity.Dispose();
    }
  }

  private static void InvokePrivate(object target, string methodName, params object?[]? args)
  {
    var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    Assert.That(method, Is.Not.Null, $"Expected method '{methodName}' on {target.GetType().Name}.");
    method!.Invoke(target, args);
  }

  private static Material CreateStubMaterial() =>
    (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));

  private static void SeedConvexHullBounds(ConvexHullAPI api, Bounds bounds)
  {
    var field = typeof(ConvexHullAPI).GetField("_cachedConvexHullBounds", BindingFlags.Instance | BindingFlags.NonPublic);
    Assert.That(field, Is.Not.Null);
    field!.SetValue(api, bounds);
  }

  private static GameObject CreatePowerSourceObject(string name)
  {
    var go = new GameObject(name);
    var meshes = new GameObject("meshes");
    meshes.transform.SetParent(go.transform, false);
    var rotator = new GameObject("power_rotator");
    rotator.transform.SetParent(meshes.transform, false);
    var core = new GameObject("power_core");
    core.transform.SetParent(meshes.transform, false);
    var inner = new GameObject("energy_core_inner");
    inner.transform.SetParent(core.transform, false);
    var animInner = new GameObject("animated_inner_core");
    animInner.transform.SetParent(core.transform, false);
    var animOuter = new GameObject("animated_outer_core");
    animOuter.transform.SetParent(core.transform, false);
    go.AddComponent<PowerSourceComponent>();
    return go;
  }

  private static GameObject CreatePowerStorageObject(string name)
  {
    var go = new GameObject(name);
    var meshes = new GameObject("meshes");
    meshes.transform.SetParent(go.transform, false);
    var rotator = new GameObject("power_rotator");
    rotator.transform.SetParent(meshes.transform, false);
    go.AddComponent<PowerStorageComponent>();
    return go;
  }

  // =========================================================================
  // 1. RailTestConvexHullPieceGenerator
  // =========================================================================

  [Test]
  public void PieceGenerator_Start_InitializesOnceAndIsIdempotent()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("VehicleRoot");
    var existingPieces = new GameObject("RailTestPiecesContainer");
    existingPieces.transform.SetParent(vehicleRoot.transform, false);
    var existingHull = new GameObject("RailTestConvexHullParent");
    existingHull.transform.SetParent(vehicleRoot.transform, false);
    var existingRb = vehicleRoot.AddComponent<Rigidbody>();
    var mat = CreateStubMaterial();

    ConvexHullAPI.DebugMaterial = null;
    ConvexHullAPI.BubbleMaterial = null;

    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.RailVehicleRoot = vehicleRoot.transform;
    gen.ConvexHullPreviewMaterial = mat;

    InvokePrivate(gen, "Start");

    Assert.Multiple(() =>
    {
      Assert.That(gen.PiecesParentObj, Is.EqualTo(existingPieces));
      Assert.That(gen.convexHullParentGameObject, Is.EqualTo(existingHull));
      Assert.That(gen.basePiecesController!.m_syncRigidbody, Is.EqualTo(existingRb));
      Assert.That(gen.convexHullAPI!.m_fallbackMaterial, Is.EqualTo(mat));
      Assert.That(ConvexHullAPI.DebugMaterial, Is.EqualTo(mat));
      Assert.That(ConvexHullAPI.BubbleMaterial, Is.EqualTo(mat));
      Assert.That(RailTestConvexHullPieceGenerator.DefaultCarIdValue, Is.EqualTo("scene_railcar"));
    });

    // Second Start() call is a no-op because _initialized is already true
    gen.ConvexHullPreviewMaterial = null;
    InvokePrivate(gen, "Start");
    Assert.That(gen.PiecesParentObj, Is.EqualTo(existingPieces));
  }

  [Test]
  public void PieceGenerator_EnsureHierarchy_ReturnsEarlyWhenVehicleRootNull()
  {
    var host = new GameObject("Host");
    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.RailVehicleRoot = null;

    gen.Initialize(null, null, null, null);
    gen.SyncAPIProperties();
    gen.FixedUpdate();
    gen.LateUpdate();
    gen.SampleSyncJitter();
    gen.Generate();
    gen.OnDisable();

    Assert.Multiple(() =>
    {
      Assert.That(gen.PiecesParentObj, Is.Null);
      Assert.That(gen.convexHullAPI, Is.Null);
      Assert.That(gen.JitterSampleCount, Is.Zero);
      Assert.That(gen.HullRegenerationCount, Is.Zero);
    });
  }

  [Test]
  public void PieceGenerator_InstantiatePiece_AddPieceBatch_Generate_Clear_AndDisable()
  {
    var host = new GameObject("Host");
    var stationA = new GameObject("StationA");
    stationA.transform.position = Vector3.zero;
    var stationB = new GameObject("StationB");
    stationB.transform.position = new Vector3(40f, 0f, 0f);
    var vehicleRoot = new GameObject("VehicleRoot");
    vehicleRoot.AddComponent<BoxCollider>();

    var power = host.AddComponent<RailTestPowerHarness>();
    var harness = host.AddComponent<RailTestRailHarness>();
    harness.Initialize(
      new List<Transform> { stationA.transform, stationB.transform },
      vehicleRoot.transform,
      power,
      new List<string> { "Alpha", "Beta" });

    var floorPrefab = new GameObject("FloorPrefab");
    floorPrefab.AddComponent<Rigidbody>();
    floorPrefab.AddComponent<BoxCollider>();
    var wallPrefab = new GameObject("WallPrefab");
    wallPrefab.AddComponent<BoxCollider>();

    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.maxPiecesToAdd = 3;
    gen.BatchAddSize = 2;
    gen.ConvexHullPreviewMaterial = CreateStubMaterial();
    gen.Initialize(vehicleRoot.transform, harness, floorPrefab, wallPrefab);

    // Null prefab returns null
    Assert.That(gen.InstantiatePiece(null!), Is.Null);

    // Add first batch of 2 (floor + wall)
    var added1 = gen.AddPieceBatch();
    Assert.Multiple(() =>
    {
      Assert.That(added1, Is.EqualTo(2));
      Assert.That(gen.GeneratedPieceCount, Is.EqualTo(2));
      Assert.That(gen.SpawnedPieces.Count, Is.EqualTo(2));
      Assert.That(gen.SpawnedPieces[0].GetComponent<Rigidbody>()!.isKinematic, Is.True);
      Assert.That(gen.SpawnedPieces[0].GetComponent<Rigidbody>()!.useGravity, Is.False);
    });

    // Add second batch stops at maxPiecesToAdd (3)
    var added2 = gen.AddPieceBatch();
    Assert.That(added2, Is.EqualTo(1));
    Assert.That(gen.GeneratedPieceCount, Is.EqualTo(3));

    // At cap, returns 0
    Assert.That(gen.AddPieceBatch(), Is.Zero);

    // Add filtered children under PiecesParentObj (inactive, MeshNamePrefix, VehicleShip)
    var inactiveChild = new GameObject("InactivePiece");
    inactiveChild.transform.SetParent(gen.PiecesParentObj!.transform, false);
    inactiveChild.SetActive(false);

    var meshChild = new GameObject($"{ConvexHullAPI.MeshNamePrefix}_0");
    meshChild.transform.SetParent(gen.PiecesParentObj.transform, false);

    var shipChild = new GameObject("VehicleShip_Ignored");
    shipChild.transform.SetParent(gen.PiecesParentObj.transform, false);

    // Detach PiecesParentObj root with a mismatched rotation so EnsurePiecesAlignedWithRoot force-aligns it
    var detachedRoot = new GameObject("DetachedRoot");
    detachedRoot.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
    gen.PiecesParentObj.transform.SetParent(detachedRoot.transform, false);

    gen.Generate();

    Assert.Multiple(() =>
    {
      Assert.That(gen.HullRegenerationCount, Is.EqualTo(1));
      Assert.That(gen.LastConvexHullBounds.size.sqrMagnitude, Is.GreaterThan(0.0001f));
      Assert.That(Quaternion.Angle(detachedRoot.transform.rotation, vehicleRoot.transform.rotation), Is.LessThan(0.01f));
      Assert.That(harness.VehicleSize, Is.EqualTo(gen.LastConvexHullBounds.size));
      Assert.That(_demo.IgnoredCollisions.Count, Is.GreaterThan(0));
    });

    // SampleSyncJitter computes HullCenterOffsetFromRoot when LastConvexHullBounds is non-zero
    gen.PiecesParentObj.transform.SetPositionAndRotation(vehicleRoot.transform.position, vehicleRoot.transform.rotation);
    gen.LogJitterWarnings = false;
    gen.SampleSyncJitter();
    var expectedCenterOffset = Vector3.Distance(
      gen.PiecesParentObj.transform.TransformPoint(gen.LastConvexHullBounds.center),
      vehicleRoot.transform.position);
    Assert.Multiple(() =>
    {
      Assert.That(gen.HullCenterOffsetFromRoot, Is.EqualTo(expectedCenterOffset).Within(0.01f));
      Assert.That(gen.JitterWarningCount, Is.Zero);
    });

    // ClearPiecesAndReset destroys spawned pieces and resets all state
    gen.ClearPiecesAndReset();
    Assert.Multiple(() =>
    {
      Assert.That(gen.GeneratedPieceCount, Is.Zero);
      Assert.That(gen.SpawnedPieces.Count, Is.Zero);
      Assert.That(gen.HullRegenerationCount, Is.Zero);
      Assert.That(gen.LastConvexHullBounds.size, Is.EqualTo(Vector3.zero));
      Assert.That(gen.JitterSampleCount, Is.Zero);
    });

    gen.OnDisable();
  }

  [Test]
  public void PieceGenerator_FixedUpdate_RunsInitialGenerateAndDebouncedBatchesAndResync()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("VehicleRoot");
    var floorPrefab = new GameObject("FloorPrefab");
    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.DebouncedUpdateInterval = 0.05f;
    gen.PieceGeneratorInterval = 0.03f;
    gen.HasTestPieceGeneration = true;
    gen.HasResyncFixedUpdate = true;
    gen.BatchAddSize = 1;
    gen.maxPiecesToAdd = 4;
    gen.Initialize(vehicleRoot.transform, null, floorPrefab, null);

    // Tick 1: first generate runs immediately (_hasCalledFirstGenerate was false)
    _unity.Registry.FixedDeltaTime = 0.02f;
    PowerRuntimeHost.RailPowerHarnessFactory = () => new PowerSystemHarnessSimulation();
    gen.FixedUpdate();
    Assert.That(gen.HullRegenerationCount, Is.EqualTo(1));
    Assert.That(gen.GeneratedPieceCount, Is.Zero);

    // Advance enough ticks to trigger both PieceGeneratorInterval (0.03s) and DebouncedUpdateInterval (0.05s)
    for (var i = 0; i < 6; i++)
    {
      gen.FixedUpdate();
    }

    Assert.Multiple(() =>
    {
      Assert.That(gen.GeneratedPieceCount, Is.GreaterThanOrEqualTo(1));
      Assert.That(gen.HullRegenerationCount, Is.GreaterThanOrEqualTo(2));
      Assert.That(gen.JitterSampleCount, Is.EqualTo(7));
    });
  }

  [Test]
  public void PieceGenerator_AddPieceBatch_StopsCleanlyWhenGridExhausted()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("VehicleRoot");
    var floorPrefab = new GameObject("FloorPrefab");
    var wallPrefab = new GameObject("WallPrefab");

    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.MaxXGeneration = 0;
    gen.MaxYGeneration = 0;
    gen.MaxZGeneration = 0;
    gen.BatchAddSize = 10;
    gen.maxPiecesToAdd = 10;
    gen.Initialize(vehicleRoot.transform, null, floorPrefab, wallPrefab);

    // Only a finite number of grid slots exist before GetPieceOffset() returns null
    var added = gen.AddPieceBatch();
    Assert.That(added, Is.GreaterThan(0));
    Assert.That(added, Is.LessThan(10));
    Assert.That(gen.InstantiatePiece(floorPrefab), Is.Null);
  }

  [Test]
  public void PieceGenerator_LateUpdate_PreservesPositionWhenFixedUpdateSyncEnabled()
  {
    var host = new GameObject("Host");
    var vehicleRoot = new GameObject("VehicleRoot");
    var gen = host.AddComponent<RailTestConvexHullPieceGenerator>();
    gen.SyncPiecesInFixedUpdate = true;
    gen.Initialize(vehicleRoot.transform, null, null, null);

    vehicleRoot.transform.position = new Vector3(5f, 0f, 0f);
    gen.PiecesParentObj!.transform.position = Vector3.zero;
    gen.LogJitterWarnings = true;
    gen.LateUpdate();

    Assert.Multiple(() =>
    {
      Assert.That(gen.PiecesParentObj.transform.position, Is.EqualTo(Vector3.zero));
      Assert.That(gen.PieceRootPositionDelta, Is.EqualTo(5f).Within(0.001f));
      Assert.That(gen.JitterWarningCount, Is.EqualTo(1));
    });

    // When SyncPiecesInFixedUpdate is disabled, LateUpdate snaps PiecesParentObj to RailVehicleRoot
    gen.SyncPiecesInFixedUpdate = false;
    gen.LateUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(gen.PiecesParentObj.transform.position, Is.EqualTo(vehicleRoot.transform.position));
      Assert.That(gen.PieceRootPositionDelta, Is.EqualTo(0f).Within(0.001f));
    });
  }

  // =========================================================================
  // 2. RailTestRailHarness
  // =========================================================================

  [Test]
  public void RailHarness_Initialize_HandlesEdgeCasesColliderBoundsAndTerrainRaycast()
  {
    // Uninitialized Update is a no-op
    var host = new GameObject("Host");
    var power = host.AddComponent<RailTestPowerHarness>();
    var harness = host.AddComponent<RailTestRailHarness>();
    InvokePrivate(harness, "Update");

    // < 2 non-null station anchors returns early without initializing
    var stationA = new GameObject("StationA");
    stationA.transform.position = new Vector3(0f, 0f, 0f);
    harness.Initialize(new List<Transform> { stationA.transform, null! }, null, power, null);
    Assert.That(harness.Stations.Count, Is.Zero);

    // Set up water environment + terrain/obstacle raycast hits for ResolveTerrainPosition
    var waterEnvGo = new GameObject("WaterEnv");
    var waterEnv = waterEnvGo.AddComponent<RailTestWaterEnvironment>();
    waterEnv.TerrainRaycastMask = 1 << 5;

    var terrainGo = new GameObject("Terrain");
    var terrainCol = terrainGo.AddComponent<BoxCollider>();
    var obstacleGo = new GameObject("Obstacle");
    obstacleGo.AddComponent<RailTestObstacleAvoidanceMarker>();
    var obstacleCol = obstacleGo.AddComponent<BoxCollider>();

    var raycastCalls = 0;
    _demo.OnRaycastNonAlloc = (origin, dir, results, maxDist, mask) =>
    {
      raycastCalls++;
      Assert.That(mask, Is.EqualTo(1 << 5));
      results[0] = _demo.CreateRaycastHit(null, new Vector3(origin.x, 99f, origin.z), Vector3.up);
      results[1] = _demo.CreateRaycastHit(obstacleCol, new Vector3(origin.x, 50f, origin.z), Vector3.up);
      results[2] = _demo.CreateRaycastHit(terrainCol, new Vector3(origin.x, 4.5f, origin.z), Vector3.up);
      results[3] = _demo.CreateRaycastHit(terrainCol, new Vector3(origin.x, 7.25f, origin.z), Vector3.up);
      return 4;
    };

    // Vehicle with both a solid collider and a trigger collider
    var vehicleRoot = new GameObject("Vehicle");
    var solidCol = vehicleRoot.AddComponent<BoxCollider>();
    _demo.SetColliderBounds(solidCol, new Bounds(Vector3.zero, new Vector3(5f, 3f, 9f)));
    _demo.SetColliderIsTrigger(solidCol, false);

    var triggerChild = new GameObject("TriggerChild");
    triggerChild.transform.SetParent(vehicleRoot.transform, false);
    var triggerCol = triggerChild.AddComponent<BoxCollider>();
    _demo.SetColliderBounds(triggerCol, new Bounds(Vector3.zero, new Vector3(50f, 50f, 50f)));
    _demo.SetColliderIsTrigger(triggerCol, true);

    var stationB = new GameObject("StationB");
    stationB.transform.position = new Vector3(60f, 0f, 0f);
    stationB.AddComponent<RailTestStationComponent>(); // pre-existing component reused
    vehicleRoot.AddComponent<RailTestVehicleComponent>(); // pre-existing component reused

    harness.RequireEitr = false;
    harness.Initialize(
      new List<Transform> { stationA.transform, stationB.transform },
      vehicleRoot.transform,
      power,
      new List<string> { "  ", "Beta" });

    Assert.Multiple(() =>
    {
      Assert.That(harness.Stations.Count, Is.EqualTo(2));
      Assert.That(harness.Stations[0].Name, Is.EqualTo("Station 1"));
      Assert.That(harness.Stations[1].Name, Is.EqualTo("Beta"));
      Assert.That(harness.VehicleSize, Is.EqualTo(new Vector3(5f, 3f, 9f)));
      Assert.That(raycastCalls, Is.GreaterThan(0));
      Assert.That(harness.Simulation.TryGetCar("scene_railcar", out var car), Is.True);
      Assert.That(car!.OnboardEitr, Is.Zero);
    });

    // Re-calling Initialize is a no-op
    harness.Initialize(new List<Transform> { stationA.transform, stationB.transform }, vehicleRoot.transform, power, new List<string> { "X", "Y" });
    Assert.That(harness.Stations[0].Name, Is.EqualTo("Station 1"));
  }

  [Test]
  public void RailHarness_SetRoutePylonTowers_ValidatesAndUpdatesOrRejects()
  {
    var host = new GameObject("Host");
    var stationA = new GameObject("StationA");
    stationA.transform.position = new Vector3(0f, 0f, 0f);
    var stationB = new GameObject("StationB");
    stationB.transform.position = new Vector3(40f, 0f, 0f);
    var vehicleRoot = new GameObject("Vehicle");
    var power = host.AddComponent<RailTestPowerHarness>();
    var harness = host.AddComponent<RailTestRailHarness>();
    harness.PylonDistance = 25f;
    harness.MinPylonTowersPerLine = 1;

    harness.Initialize(
      new List<Transform> { stationA.transform, stationB.transform },
      vehicleRoot.transform,
      power,
      new List<string> { "Alpha", "Beta" });

    // Rejected inputs
    Assert.Multiple(() =>
    {
      Assert.That(harness.SetRoutePylonTowers(-1, new[] { Vector3.zero }), Is.False);
      Assert.That(harness.SetRoutePylonTowers(1, new[] { Vector3.zero }), Is.False);
      Assert.That(harness.SetRoutePylonTowers(0, null!), Is.False);
      Assert.That(harness.SetRoutePylonTowers(0, Array.Empty<Vector3>()), Is.False);
    });

    // Valid tower list updates the line
    var validTowers = new List<Vector3> { new Vector3(20f, 2f, -3f) };
    Assert.That(harness.SetRoutePylonTowers(0, validTowers), Is.True);

    // Invalid tower list (too far apart for MaxPoleSpacing = 10f) triggers routeError path
    harness.PylonDistance = 10f;
    var invalidTowers = new List<Vector3> { new Vector3(20f, 2f, -3f) };
    Assert.That(harness.SetRoutePylonTowers(0, invalidTowers), Is.False);

    // Missing station in graph triggers missing-station branch
    harness.Simulation.Graph.RemoveStation(harness.Stations[1].Id);
    Assert.That(harness.SetRoutePylonTowers(0, validTowers), Is.False);
  }

  [Test]
  public void RailHarness_Update_StepsSimulationConsumesPowerAndMovesVehicle()
  {
    // Wire real PowerSource_Plains and PowerStorage_Mountain so PowerHarness has active energy
    CreatePowerSourceObject("PowerSource_Plains");
    CreatePowerStorageObject("PowerStorage_Mountain");

    var host = new GameObject("Host");
    var power = host.AddComponent<RailTestPowerHarness>();
    power.PowerEnabled = true;
    power.SimulatePowerOutage = false;
    power.StorageCapacity = 1000f;
    power.StorageEnergy = 500f;
    InvokePrivate(power, "Start");

    var stationA = new GameObject("StationA");
    stationA.transform.position = new Vector3(0f, 0f, 0f);
    var stationB = new GameObject("StationB");
    stationB.transform.position = new Vector3(50f, 0f, 0f);
    var vehicleRoot = new GameObject("Vehicle");

    var harness = host.AddComponent<RailTestRailHarness>();
    harness.DwellSeconds = 0.1f;
    harness.RailSpeed = 15f;
    harness.RequireEitr = true;
    harness.Initialize(
      new List<Transform> { stationA.transform, stationB.transform },
      vehicleRoot.transform,
      power,
      new List<string> { "Alpha", "Beta" });

    // Drain car's onboard Eitr slightly so docking charges it via PowerHarness.Consume
    Assert.That(harness.Simulation.TryGetCar("scene_railcar", out var car), Is.True);
    car!.OnboardEitr = 400f;

    var initialPos = vehicleRoot.transform.position;
    _unity.Registry.DeltaTime = 0.25f;

    // Step enough frames to charge, finish dwell, dispatch, and move toward Station B
    for (var i = 0; i < 20; i++)
    {
      InvokePrivate(power, "Update");
      InvokePrivate(harness, "Update");
    }

    Assert.Multiple(() =>
    {
      Assert.That(Vector3.Distance(vehicleRoot.transform.position, initialPos), Is.GreaterThan(1f));
      Assert.That(car.Status != RailCarStatus.Docked || car.OnboardEitr > 400f, Is.True);
    });
  }

  // =========================================================================
  // 3. RailTestSceneConfigurator
  // =========================================================================

  [Test]
  public void SceneConfigurator_Start_AutoDiscoversSceneAndBuildsPylonsBeamsAndHarnesses()
  {
    // Populate scene objects to exercise all discovery branches:
    // 1. Station_Plains (named station with child RailTestStationComponent)
    var plainsGo = new GameObject("Station_Plains");
    plainsGo.transform.position = new Vector3(0f, 0f, 0f);
    var plainsChild = new GameObject("StationChild");
    plainsChild.transform.SetParent(plainsGo.transform, false);
    plainsChild.AddComponent<RailTestStationComponent>();

    // 2. Station_Mountain (named station without component)
    var mountainGo = new GameObject("Station_Mountain");
    mountainGo.transform.position = new Vector3(30f, 4f, 0f);

    // 3. Station_Island (named station)
    var islandGo = new GameObject("Station_Island");
    islandGo.transform.position = new Vector3(60f, 0f, 0f);

    // 4. Obstacles (Obstacle, Tree, Rock) + non-obstacle
    var obstacleGo = new GameObject("Boulder_Obstacle");
    obstacleGo.transform.position = new Vector3(15f, 1f, 0f);
    obstacleGo.AddComponent<BoxCollider>();
    var treeGo = new GameObject("Pine_Tree");
    treeGo.AddComponent<BoxCollider>();
    var rockGo = new GameObject("Granite_Rock");
    var ignoredGo = new GameObject("HarmlessGrass");

    // 5. ManualPylons container with 2 child pylons
    var manualRoot = new GameObject("ManualPylons");
    var manualA = new GameObject("ManualPylon_0");
    manualA.transform.SetParent(manualRoot.transform, false);
    manualA.transform.position = new Vector3(5f, 0f, 0f);
    var manualB = new GameObject("ManualPylon_1");
    manualB.transform.SetParent(manualRoot.transform, false);
    manualB.transform.position = new Vector3(25f, 0f, 0f);

    // 6. Power objects
    var powerSrc = CreatePowerSourceObject("PowerSource_Plains");
    powerSrc.transform.position = new Vector3(-5f, 0f, 0f);
    var powerSto = CreatePowerStorageObject("PowerStorage_Mountain");
    powerSto.transform.position = new Vector3(30f, 4f, 5f);
    var powerPyl = new GameObject("PowerPylon_Island");
    powerPyl.transform.position = new Vector3(60f, 0f, 5f);

    // Configure SampleMountSurface raycast to return a wall hit on the first call and miss on others
    var mountRayCalls = 0;
    _demo.OnRaycast = (origin, dir, dist, mask) =>
    {
      mountRayCalls++;
      if (mountRayCalls == 1)
      {
        return (true, _demo.CreateRaycastHit(null, origin + dir * 1f, Vector3.right));
      }
      return (false, default);
    };

    var host = new GameObject("SceneConfigurator");
    var cfg = host.AddComponent<RailTestSceneConfigurator>();
    cfg.BeamConfig = new EitrTransferBeamConfig { StartWidth = 0.001f }; // triggers preset reset
    cfg.EitrBeamMaterial = CreateStubMaterial();
    cfg.EnableRealPieceHullTesting = true;

    InvokePrivate(cfg, "Start");

    Assert.Multiple(() =>
    {
      Assert.That(cfg.WaterEnvironment, Is.Not.Null);
      Assert.That(cfg.StationAnchors.Count, Is.EqualTo(3));
      Assert.That(cfg.RailVehicleRoot, Is.Not.Null);
      Assert.That(cfg.RailVehicleRoot!.name, Is.EqualTo("TestRailVehicle"));
      Assert.That(cfg.ManualPylons.Count, Is.EqualTo(2));
      Assert.That(cfg.PowerObjectAnchors.Count, Is.EqualTo(3));
      Assert.That(cfg.ConvexHullPieceGenerator, Is.Not.Null);
      Assert.That(cfg.BeamConfig.StartWidth, Is.GreaterThan(0.01f));
      Assert.That(obstacleGo.GetComponent<RailTestObstacleAvoidanceMarker>(), Is.Not.Null);
      Assert.That(treeGo.GetComponent<RailTestObstacleAvoidanceMarker>(), Is.Not.Null);
      Assert.That(rockGo.GetComponent<RailTestObstacleAvoidanceMarker>(), Is.Not.Null);
      Assert.That(ignoredGo.GetComponent<RailTestObstacleAvoidanceMarker>(), Is.Null);
    });

    // OnValidate in edit mode vs play mode
    _demo.IsPlaying = false;
    InvokePrivate(cfg, "OnValidate");
    _demo.IsPlaying = true;
    InvokePrivate(cfg, "OnValidate");

    // Update processes _configDirty, _routeDirty, syncs harnesses, and updates power transfer beams
    cfg.PowerEnabled = true;
    cfg.SimulatePowerOutage = false;
    cfg.ShowPowerTransferBeams = true;
    InvokePrivate(cfg, "Update");

    cfg.SimulatePowerOutage = true;
    InvokePrivate(cfg, "Update");

    // LateUpdate across all RouteModes, UseRouteColors, and vehicle-between-pylons expanded beams
    cfg.SimulatePowerOutage = false;
    cfg.AlwaysShowBeams = false;
    cfg.VehicleEitrCharge = 50f;
    cfg.UseRouteColors = true;
    cfg.RouteMode = RailTestRouteMode.Both;
    // Place vehicle right between ManualPylon_0 (5,0,0) and ManualPylon_1 (25,0,0)
    cfg.RailVehicleRoot!.position = new Vector3(15f, 0f, 0f);
    InvokePrivate(cfg, "LateUpdate");

    // AutomaticSpline mode (disables manual pylons)
    cfg.RouteMode = RailTestRouteMode.AutomaticSpline;
    cfg.UseRouteColors = false;
    cfg.RailVehicleRoot.position = new Vector3(500f, 0f, 500f); // far from all segments -> static beams
    InvokePrivate(cfg, "LateUpdate");

    // ManualPylons mode (disables auto pylons)
    cfg.RouteMode = RailTestRouteMode.ManualPylons;
    InvokePrivate(cfg, "LateUpdate");

    // Guide beams disabled
    cfg.EnableGuideBeams = false;
    InvokePrivate(cfg, "LateUpdate");

    // Rebuilding power transfer beams again destroys previous beam GameObjects cleanly
    InvokePrivate(cfg, "RebuildPowerTransferBeams");
  }

  [Test]
  public void SceneConfigurator_DiscoveryFallbackBranches_PrefabVehicleAndRootStations()
  {
    // Exercise root-level "vehicle_station" / "Station_*" fallback discovery (when < 2 stations found)
    var s1 = new GameObject("vehicle_station_west");
    s1.transform.position = new Vector3(40f, 0f, 0f);
    var s2 = new GameObject("Station_East");
    s2.transform.position = new Vector3(0f, 0f, 0f);

    // Exercise fallback vehicle discovery by "RailVehicle" name + PrepareRailVehiclePhysics
    var existingVeh = new GameObject("RailVehicle");
    var vehRb = existingVeh.AddComponent<Rigidbody>();
    vehRb.isKinematic = false;
    vehRb.useGravity = true;
    vehRb.linearVelocity = new Vector3(3f, 2f, 1f);
    vehRb.angularVelocity = new Vector3(1f, 1f, 1f);

    // Provide a PylonTowerPrefab to exercise Instantiate(PylonTowerPrefab, ...) path
    var pylonPrefab = new GameObject("PylonPrefab");
    pylonPrefab.AddComponent<RailTestPylonDriver>();

    var host = new GameObject("SceneConfigurator");
    var cfg = host.AddComponent<RailTestSceneConfigurator>();
    cfg.PylonTowerPrefab = pylonPrefab;
    cfg.EnableRealPieceHullTesting = false;
    cfg.EnableWaterChecks = false;

    InvokePrivate(cfg, "Start");

    Assert.Multiple(() =>
    {
      Assert.That(cfg.StationAnchors.Count, Is.EqualTo(2));
      // Sorted ascending by X: Station_East (x=0) then vehicle_station_west (x=40)
      Assert.That(cfg.StationAnchors[0], Is.EqualTo(s2.transform));
      Assert.That(cfg.StationAnchors[1], Is.EqualTo(s1.transform));
      Assert.That(cfg.RailVehicleRoot, Is.EqualTo(existingVeh.transform));
      Assert.That(vehRb.isKinematic, Is.True);
      Assert.That(vehRb.useGravity, Is.False);
      Assert.That(vehRb.linearVelocity, Is.EqualTo(Vector3.zero));
      Assert.That(vehRb.angularVelocity, Is.EqualTo(Vector3.zero));
      Assert.That(cfg.ConvexHullPieceGenerator, Is.Null);
    });
  }

  [Test]
  public void SceneConfigurator_EnsureRailVehicle_InstantiatesPrefabAndHandlesMissingStations()
  {
    var vehPrefab = new GameObject("RailVehiclePrefab");
    vehPrefab.AddComponent<Rigidbody>();

    var host = new GameObject("SceneConfigurator");
    var cfg = host.AddComponent<RailTestSceneConfigurator>();
    cfg.RailVehiclePrefab = vehPrefab;
    cfg.EnableRealPieceHullTesting = false;
    // Include a null anchor to exercise comparator null branches and < 2 stations error branch
    cfg.StationAnchors.Add(null!);

    InvokePrivate(cfg, "Start");

    Assert.Multiple(() =>
    {
      Assert.That(cfg.RailVehicleRoot, Is.Not.Null);
      Assert.That(cfg.RailVehicleRoot!.name, Is.EqualTo("TestRailVehicle"));
      Assert.That(cfg.RailVehicleRoot.GetComponent<Rigidbody>()!.isKinematic, Is.True);
    });

    // Also verify IsVehicleBetween edge cases via reflection (null root, degenerate segment, out-of-range t)
    cfg.RailVehicleRoot = null;
    var isBetween = typeof(RailTestSceneConfigurator).GetMethod("IsVehicleBetween", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var args = new object?[] { Vector3.zero, Vector3.right * 10f, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero };
    Assert.That((bool)isBetween.Invoke(cfg, args)!, Is.False);

    var veh = new GameObject("TestRailVehicle");
    cfg.RailVehicleRoot = veh.transform;
    // Degenerate segment (lenSq < 0.01)
    args = new object?[] { Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero };
    Assert.That((bool)isBetween.Invoke(cfg, args)!, Is.False);

    // Out-of-range t (t > 1.1)
    veh.transform.position = new Vector3(100f, 0f, 0f);
    args = new object?[] { Vector3.zero, Vector3.right * 10f, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero };
    Assert.That((bool)isBetween.Invoke(cfg, args)!, Is.False);

    // EnsureStandaloneHarnesses logs error and returns cleanly if RailVehicleRoot is null
    cfg.RailVehicleRoot = null;
    InvokePrivate(cfg, "EnsureStandaloneHarnesses");
  }

  [Test]
  public void SceneConfigurator_OnGUI_ExercisesAllHudControlsButtonsSlidersAndToggles()
  {
    var s1 = new GameObject("Station_Plains");
    s1.transform.position = Vector3.zero;
    var s2 = new GameObject("Station_Mountain");
    s2.transform.position = new Vector3(30f, 0f, 0f);
    var floorPrefab = new GameObject("FloorPrefab");

    var host = new GameObject("SceneConfigurator");
    var cfg = host.AddComponent<RailTestSceneConfigurator>();
    cfg.TestFloorPiecePrefab = floorPrefab;
    cfg.EnableRealPieceHullTesting = true;
    InvokePrivate(cfg, "Start");

    // 1. ShowHudOverlay = false returns immediately
    cfg.ShowHudOverlay = false;
    _demo.ResetGuiFrame();
    InvokePrivate(cfg, "OnGUI");
    Assert.That(_demo.RenderedLabels, Is.Empty);

    // 2. ShowHudOverlay = true, click ControlMode (Automatic -> Manual), RouteMode, Reset Beam, Rebuild Auto Pylons, Add Batch, Gen Hull
    cfg.ShowHudOverlay = true;
    cfg.ControlMode = RailTestControlMode.Automatic;
    cfg.RouteMode = RailTestRouteMode.AutomaticSpline;
    _demo.ResetGuiFrame();
    _demo.ButtonsToClick.Clear();
    _demo.ButtonsToClick.Add("Control Mode: Automatic");
    _demo.ButtonsToClick.Add("Route Mode: AutomaticSpline");
    _demo.ButtonsToClick.Add("Rebuild Auto Pylons");
    _demo.ButtonsToClick.Add("Add Batch");
    _demo.ButtonsToClick.Add("Gen Hull");
    _demo.TogglesToFlip.Clear();
    _demo.TogglesToFlip.Add("Enable Water Pillar Checks");
    // Override Beam StartWidth slider (call index 1: slider 0 is ManualThrottle since ControlMode just flipped to Manual, slider 1 is RailSpeed, slider 2 is StartWidth)
    _demo.SliderOverridesByCallIndex[2] = 1.75f;

    InvokePrivate(cfg, "OnGUI");

    Assert.Multiple(() =>
    {
      Assert.That(cfg.ControlMode, Is.EqualTo(RailTestControlMode.Manual));
      Assert.That(cfg.RouteMode, Is.EqualTo(RailTestRouteMode.ManualPylons));
      Assert.That(cfg.BeamConfig.StartWidth, Is.EqualTo(1.75f).Within(0.01f));
      Assert.That(cfg.BeamConfig.EndWidth, Is.EqualTo(1.75f).Within(0.01f));
      Assert.That(cfg.EnableWaterChecks, Is.False);
      Assert.That(cfg.ConvexHullPieceGenerator!.GeneratedPieceCount, Is.GreaterThan(0));
      Assert.That(cfg.ConvexHullPieceGenerator.HullRegenerationCount, Is.GreaterThan(0));
    });

    // 3. Second frame: click ControlMode (Manual -> Automatic), Reset Beam to RailPylonPreset, and Reset convex hull
    _demo.ResetGuiFrame();
    _demo.SliderOverridesByCallIndex.Clear();
    _demo.TogglesToFlip.Clear();
    _demo.ButtonsToClick.Clear();
    _demo.ButtonsToClick.Add("Control Mode: Manual");
    _demo.ButtonsToClick.Add("Reset Beam to RailPylonPreset");
    _demo.ButtonsToClick.Add("Reset");

    InvokePrivate(cfg, "OnGUI");

    var preset = EitrTransferBeamConfig.CreateRailPylonPreset();
    Assert.Multiple(() =>
    {
      Assert.That(cfg.ControlMode, Is.EqualTo(RailTestControlMode.Automatic));
      Assert.That(cfg.BeamConfig.StartWidth, Is.EqualTo(preset.StartWidth).Within(0.01f));
      Assert.That(cfg.ConvexHullPieceGenerator!.GeneratedPieceCount, Is.Zero);
    });
  }
}
