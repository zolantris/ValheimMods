using System;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Serialization;
using ValheimVehicles.Attributes;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Structs;
using Zolantris.Shared;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class WaterZoneController : CreativeModeColliderComponent
{
  public ZNetView? netView;
  public static readonly Dictionary<ZDOID, WaterZoneController> Instances = [];

  private VehicleDebugHelpers? _debugComponent;
  private MeshCollider? _meshCollider;
  private Mesh? _generatedHullMesh;
  private static Material? _debugEditMaterial;

  private static Material GetDebugEditMaterial()
  {
    if (_debugEditMaterial == null)
    {
      _debugEditMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
      {
        color = new Color(0f, 0.55f, 1f, 0.35f)
      };
    }

    return _debugEditMaterial;
  }

  public static Dictionary<ZDOID, WaterZoneCharacterData>
    WaterZoneCharacterData = new();

  private ZDOID instanceZdoid = ZDOID.None;

  // can be null as this may not be the type of controller
  private VehicleOnboardController? _onboardController = null;

  public enum WaterZoneControllerType
  {
    Vehicle,
    Static
  }

  public WaterZoneControllerType zoneType = WaterZoneControllerType.Static;
  public Vector3 defaultScale = Vector3.one;

  private new void Awake()
  {
    base.Awake();
    netView = GetComponent<ZNetView>();
    _onboardController = GetComponentInParent<VehicleOnboardController>();
  }

  public void Start()
  {
    if (ZNetView.m_forceDisableInit) return;

    if (netView == null) netView = GetComponent<ZNetView>();

    if (netView != null)
    {
      instanceZdoid = netView.GetZDO().m_uid;
      if (!Instances.ContainsKey(instanceZdoid))
        Instances.Add(instanceZdoid, this);
    }

    if (_onboardController) zoneType = WaterZoneControllerType.Vehicle;

    InitMaskFromNetview();
  }

  private static bool IsInWaterFreeZone(Character character)
  {
    return WaterZoneCharacterData.ContainsKey(character.GetZDOID());
  }

  // todo to make an overload that takes vehicleonboard controller.
  public static bool GetWaterZoneController(Character character,
    out WaterZoneController? waterZoneController
    // out VehicleOnboardController? onboardController
  )
  {
    waterZoneController = null;
    if (WaterZoneCharacterData.TryGetValue(character.GetZDOID(),
          out var characterData))
    {
      waterZoneController = characterData.WaterZoneController;
      return characterData.WaterZoneController != null;
    }
    //
    //
    // if (VehicleOnboardController.GetCharacterVehicleMovementController(zdoid,
    //       out VehicleOnboardController? vehicleOnboardController))
    // {
    //   onboardController = vehicleOnboardController;
    //   return true;
    // }

    return false;
  }

  /// <summary>
  /// Main calc for checking zones where player can be underwater
  /// </summary>
  /// <param name="character"></param>
  /// <returns></returns>
  /// <exception cref="ArgumentOutOfRangeException"></exception>
  [GameCacheValue]
  public static bool IsCharacterInWaterFreeZone(Character character)
  {
    return WaterConfig.UnderwaterAccessMode.Value switch
    {
      WaterConfig.UnderwaterAccessModeType.Disabled => false,
      WaterConfig.UnderwaterAccessModeType.Everywhere => true,
      WaterConfig.UnderwaterAccessModeType.OnboardOnly =>
        WaterZoneUtils.IsOnboard(character),
      WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly =>
        IsInWaterFreeZone(
          character),
      _ => throw new ArgumentOutOfRangeException()
    };
  }

  /// <summary>
  /// To be combined with onboard data. Avoid complicated logic delegating to other controllers.
  /// </summary>
  /// <param name="character"></param>
  /// <param name="waterZoneData"></param>
  /// <returns></returns>
  /// <exception cref="ArgumentOutOfRangeException"></exception>
  public static bool GetCharacterDataFromWaterZone(Character character,
    out WaterZoneCharacterData? waterZoneData)
  {
    waterZoneData = null;
    switch (WaterConfig.UnderwaterAccessMode.Value)
    {
      case WaterConfig.UnderwaterAccessModeType.Disabled:
      case WaterConfig.UnderwaterAccessModeType.Everywhere:
        waterZoneData = null;
        return false;
      case WaterConfig.UnderwaterAccessModeType.OnboardOnly:
        waterZoneData =
          VehicleOnboardController.GetOnboardCharacterData(character);
        return waterZoneData != null;
      case WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly:
        waterZoneData = GetCharacterWaterZoneData(character);
        return waterZoneData != null;
      default:
        throw new ArgumentOutOfRangeException();
    }
  }

  public static WaterZoneCharacterData? GetCharacterWaterZoneData(
    Character character)
  {
    WaterZoneCharacterData.TryGetValue(character.GetZDOID(), out var data);
    return data;
  }

  private new void OnDestroy()
  {
    base.OnDestroy();
    if (_generatedHullMesh != null)
    {
      Destroy(_generatedHullMesh);
      _generatedHullMesh = null;
    }
    Instances.Remove(instanceZdoid);
  }

  public void OnTriggerEnter(Collider collider)
  {
    var character = collider.GetComponent<Character>();
    if (character == null) return;
    var characterZdoid = character.GetZDOID();

    // we do not need to keep transitioning the player between areas. This avoids an exit/entry call continuously fighting for ownership
    if (WaterZoneCharacterData.ContainsKey(characterZdoid)) return;

    WaterZoneCharacterData.Add(characterZdoid,
      new WaterZoneCharacterData(character, this));
  }

  public void OnTriggerExit(Collider collider)
  {
    var character = collider.GetComponent<Character>();
    if (character == null) return;

    if (!WaterZoneCharacterData.TryGetValue(instanceZdoid, out var data))
      return;

    // only removes the instance associated with it.
    if (data.controllerZdoId != instanceZdoid &&
        Instances.ContainsKey(instanceZdoid)) return;
    WaterZoneCharacterData.Remove(instanceZdoid);
  }

  public static void OnToggleEditMode(bool isDebug)
  {
    foreach (var waterMaskComponent in Instances.Values.ToList())
    {
      if (waterMaskComponent == null) continue;
      if (isDebug)
        waterMaskComponent.UseDebugComponents();
      else
        waterMaskComponent.UseHiddenComponents();
    }
  }

  private void CreateDebugHelperComponent()
  {
    if (_meshCollider != null) return;

    if (_debugComponent == null)
      _debugComponent = gameObject.AddComponent<VehicleDebugHelpers>();

    var boxCollider = GetComponent<BoxCollider>();
    if (boxCollider == null) return;

    _debugComponent.AddColliderToRerender(new DrawTargetColliders
    {
      collider = boxCollider,
      parent = transform,
      lineColor = new Color(0, 0.5f, 1f, 0.8f),
      width = 1f
    });
    _debugComponent.autoUpdateColliders = true;
  }

  /// <summary>
  /// Meant to show the mask in a "Debug mode" by swapping shaders
  /// Makes the component breakable and raycastable.
  /// </summary>
  public void UseDebugComponents()
  {
    CreateDebugHelperComponent();
    var meshRenderer = GetComponent<MeshRenderer>();
    if (meshRenderer != null)
    {
      meshRenderer.sharedMaterial = GetDebugEditMaterial();
    }
    gameObject.layer = LayerHelpers.PieceNonSolidLayer;
  }

  /// <summary>
  /// Makes the component untouchable and restores the invisible water-mask shader.
  /// </summary>
  public void UseHiddenComponents()
  {
    if (_debugComponent != null) Destroy(_debugComponent);

    var meshRenderer = GetComponent<MeshRenderer>();
    if (meshRenderer != null)
    {
      meshRenderer.sharedMaterial = CubeMaskMaterial;
    }

    gameObject.layer = LayerHelpers.IgnoreRaycastLayer;
  }

  private static PrimitiveType GetPrimitiveTypeFromZdo(ZDO zdo)
  {
    var primitiveType = zdo.GetInt(
      VehicleZdoVars.CustomMeshPrimitiveType,
      -1);

    // update zdo if invalid
    if (primitiveType == -1)
    {
      zdo.Set(VehicleZdoVars.CustomMeshPrimitiveType,
        (int)PrimitiveType.Cube);
      return PrimitiveType.Cube;
    }

    return (PrimitiveType)primitiveType;
  }

  public void InitPrimitive()
  {
    var zdo = netView!.GetZDO();
    if (zdo == null) return;
    var primitiveType = GetPrimitiveTypeFromZdo(zdo);
    var size = zdo.GetVec3(VehicleZdoVars.CustomMeshScale, defaultScale);
    if (size == Vector3.zero)
    {
      // invalid mesh, destroy it
      Destroy(gameObject);
      return;
    }

    var renderer = GetComponent<MeshRenderer>();
    var meshFilter = GetComponent<MeshFilter>();
    collider = GetComponent<BoxCollider>();
    collider.isTrigger = true;
    collider.includeLayers = LayerHelpers.CharacterLayer;

    var primitive = GameObject.CreatePrimitive(primitiveType);
    var primitiveMeshFilter = primitive.GetComponent<MeshFilter>();

    gameObject.layer = LayerHelpers.IgnoreRaycastLayer;
    renderer.sharedMaterial = CubeMaskMaterial;
    meshFilter.sharedMesh = primitiveMeshFilter.sharedMesh;
    transform.localScale = size;

    Destroy(primitive);
  }

  public void ApplyConvexHullMesh(Vector3[] vertices, int[] triangles)
  {
    if (_generatedHullMesh == null)
    {
      _generatedHullMesh = new Mesh
      {
        name = "CustomWaterMaskConvexHull"
      };
    }
    else
    {
      _generatedHullMesh.Clear();
    }

    _generatedHullMesh.vertices = vertices;
    _generatedHullMesh.triangles = triangles;
    _generatedHullMesh.RecalculateNormals();
    _generatedHullMesh.RecalculateBounds();

    var meshFilter = GetComponent<MeshFilter>();
    if (meshFilter != null)
    {
      meshFilter.sharedMesh = _generatedHullMesh;
    }

    transform.localScale = Vector3.one;

    var legacyBox = GetComponent<BoxCollider>();
    if (legacyBox != null)
    {
      legacyBox.enabled = false;
    }

    if (_meshCollider == null)
    {
      _meshCollider = GetComponent<MeshCollider>();
      if (_meshCollider == null)
      {
        _meshCollider = gameObject.AddComponent<MeshCollider>();
      }
    }

    _meshCollider.sharedMesh = null;
    _meshCollider.sharedMesh = _generatedHullMesh;
    _meshCollider.convex = true;
    _meshCollider.isTrigger = true;
    _meshCollider.includeLayers = LayerHelpers.CharacterLayer;
    _meshCollider.excludeLayers = LayerHelpers.PhysicalLayerMask;
    collider = _meshCollider;

    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
  }

  public bool RegenerateConvexHull(WaterMaskHullData hullData)
  {
    if (hullData == null || hullData.Vertices.Length < 4 || hullData.Triangles.Length < 12)
      return false;

    if (transform.parent != null)
    {
      transform.localPosition = hullData.LocalCenter;
    }
    else
    {
      transform.position = hullData.LocalCenter;
    }

    if (netView != null && netView.IsValid())
    {
      if (!netView.IsOwner())
      {
        netView.ClaimOwnership();
      }

      var zdo = netView.GetZDO();
      if (zdo != null)
      {
        var hullBytes = CustomMeshCreatorCore.SerializeHullData(hullData.Vertices, hullData.Triangles);
        zdo.SetPosition(transform.position);
        zdo.SetRotation(transform.rotation);
        zdo.Set(VehicleZdoVars.CustomMeshScale, hullData.LocalSize);
        zdo.Set(VehicleZdoVars.CustomMeshHullData, hullBytes);
      }
    }

    ApplyConvexHullMesh(hullData.Vertices, hullData.Triangles);
    return true;
  }

  public bool RegenerateFromExistingData()
  {
    if (netView != null && netView.IsValid())
    {
      var zdo = netView.GetZDO();
      if (zdo != null)
      {
        var hullBytes = zdo.GetByteArray(VehicleZdoVars.CustomMeshHullData);
        if (CustomMeshCreatorCore.TryDeserializeHullData(hullBytes, out var vertices, out var triangles))
        {
          ApplyConvexHullMesh(vertices, triangles);
          return true;
        }
      }
    }

    InitPrimitive();
    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
    return true;
  }

  public void InitMaskFromNetview()
  {
    if (ZNetView.m_forceDisableInit || netView == null || !netView.IsValid()) return;
    var zdo = netView.GetZDO();
    if (zdo == null) return;

    var hullBytes = zdo.GetByteArray(VehicleZdoVars.CustomMeshHullData);
    if (CustomMeshCreatorCore.TryDeserializeHullData(hullBytes, out var vertices, out var triangles))
    {
      ApplyConvexHullMesh(vertices, triangles);
      return;
    }

    InitPrimitive();

    if (IsEditMode)
      UseDebugComponents();
    else
      UseHiddenComponents();
  }
}