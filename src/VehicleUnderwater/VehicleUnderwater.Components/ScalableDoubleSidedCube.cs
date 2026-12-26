using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components;

// [ExecuteInEditMode]
public class ScalableDoubleSidedCube : MonoBehaviour
{
  public Vector3
    rectangleSize =
      Vector3.one; // This should match the local scale of a Unity cube

  public float baseFaceSize = 1f;

  private static Material? _CubeMaskMaterial;
  private static Material? _VisibleSurfaceMaterial;

  public static Material CubeMaskMaterial => GetCubeMaskMaterial();

  public static Material CubeVisibleSurfaceMaterial =>
    GetVisibleSurfaceMaterial();

  private static readonly int ColorId = Shader.PropertyToID("_Color");
  private static readonly int MaxHeight = Shader.PropertyToID("_MaxHeight");

  /// <summary>
  /// Controller flags
  /// </summary>
  public bool CanRenderTopOfCube = false;

  public int CubeLayer = LayerHelpers.IgnoreRaycastLayer;
  public bool ShouldUpdateHeight = false;
  public float ForcedMaxHeight = 30f;
  public Color color = new(0.5f, 0.5f, 1f, 0.8f);
  public static bool EnabledFixedUpdateSync = false;

  public bool HasForcedHeight = true;

  // This should be only enabled for non-doublesided shaders
  public bool RenderDoubleSided = false;
  public bool RenderMaskOnSecondFace = false;

  private GameObject? _cubeMaskObj = null;
  private BoxCollider? _cubeCollider = null;

  public static Material GetCubeMaskMaterial()
  {
    if (_CubeMaskMaterial == null)
      _CubeMaskMaterial =
        new Material(LoadValheimVehicleAssets.TransparentDepthMaskMaterial);

    return _CubeMaskMaterial;
  }

  public static Material GetVisibleSurfaceMaterial()
  {
    if (_VisibleSurfaceMaterial == null)
      _VisibleSurfaceMaterial =
        new Material(LoadValheimVehicleAssets.WaterHeightMaterial);

    return _VisibleSurfaceMaterial;
  }

  private void Start()
  {
    Setup();
  }

  public void InitCubes()
  {
    if (CubeMaskMaterial == null || CubeVisibleSurfaceMaterial == null) return;

    CreateCube();
  }

  private void OnEnable()
  {
    Setup();
  }

  private void Setup()
  {
    if (ZNetView.m_forceDisableInit) return;
    var nv = GetComponent<ZNetView>();
    if (nv == null) return;
    if (nv.GetZDO() == null) return;

    var scale =
      nv.GetZDO().GetVec3(VehicleZdoVars.CustomMeshScale, Vector3.one);
    rectangleSize = ScalableCubeMath.ResolveScaleFromZdo(scale, rectangleSize);

    transform.localScale = rectangleSize;


    InitCubes();
  }

  public BoxCollider? GetCubeCollider()
  {
    if (!_cubeCollider && _cubeMaskObj != null)
      _cubeCollider = _cubeMaskObj.GetComponent<BoxCollider>();

    return _cubeCollider;
  }

  private void SafeDestroy(GameObject obj)
  {
    if (!Application.isPlaying)
      DestroyImmediate(obj);
    else
      Destroy(obj);
  }

  public void Cleanup()
  {
    if (_cubeMaskObj != null) SafeDestroy(_cubeMaskObj);
  }

  private void OnDestroy()
  {
    Cleanup();
  }

  private void OnDisable()
  {
    Cleanup();
  }

  /// <summary>
  /// Simplistic single cube to render the mask only
  /// </summary>
  private void CreateCube()
  {
    if (_cubeMaskObj) return;
    var halfSize = baseFaceSize / 2f;

    var topDirection = Vector3.up;
    var topPosition = new Vector3(0, halfSize, 0);
    var topRotation = new Vector3(90, 0, 0);

    CreateFaceMesh(topPosition, Quaternion.Euler(topRotation),
      topDirection, CubeFaceType.MaskFace);
    _cubeCollider = GetCubeCollider();
    if (_cubeCollider != null)
      _cubeCollider.gameObject.AddComponent<WaterMaskZoneColliderComponent>();
  }

  private enum CubeFaceType
  {
    MaskFace
  }

  public void UpdateScale(Vector3 scale)
  {
    rectangleSize = scale;
    transform.localScale = rectangleSize;
  }

  private void CreateFaceMesh(Vector3 position, Quaternion rotation,
    Vector3 normal, CubeFaceType faceType)
  {
    if (transform.localScale != rectangleSize)
      transform.localScale = rectangleSize;

    var cubeFace = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cubeFace.name = $"{Enum.GetName(typeof(CubeFaceType), (int)faceType)}";
    cubeFace.layer = CubeLayer;
    cubeFace.transform.SetParent(transform);
    cubeFace.transform.localPosition = position;
    cubeFace.transform.localRotation = rotation;
    cubeFace.transform.localScale = new Vector3(1, 1, 0.1f);

    var componentRenderer = cubeFace.GetComponent<MeshRenderer>();
    componentRenderer.sharedMaterial = CubeMaskMaterial;
    _cubeMaskObj = cubeFace;
  }
}