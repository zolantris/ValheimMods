using System.Collections.Generic;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.ValheimVehicles.Components;
using Zolantris.Shared;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Prefabs.Registry;

/**
 * example registry of a prefab
 */
public class CustomMeshPrefabs : RegisterPrefab<CustomMeshPrefabs>
{
  public static Color CachedBoundaryAdderColor = new(0, 1f, 0, 0.08f);
  public static Color CachedBoundaryEraserColor = new(1f, 0, 0, 0.08f);

  public override void OnRegister()
  {
    RegisterWaterMaskCreator();
    RegisterWaterMaskCube(2);
    RegisterWaterMaskCube(4);
    RegisterWaterMaskPrefab();
    RegisterWaterMaskEditModeTogglePrefab();
    RegisterCustomFloatationPrefab();
    RegisterVehicleModeTogglePrefab();
    RegisterShipChunkBoundaryFromMultiplier(2);
    RegisterShipChunkBoundaryFromMultiplier(4);
    RegisterShipChunkBoundaryFromMultiplier(8);
    RegisterShipChunkBoundaryFromMultiplier(16);
    RegisterShipChunkBoundaryEraser();
    RegisterShipSailEraser();
    RegisterShipWaterMaskEraser();

    if (CustomMeshConfig.EnableCustomWaterMeshTestPrefabs.Value) RegisterTestComponents();
  }

  // public void RegisterVehicleTreadsDistanceCreator()
  // {
  //   var prefab =
  //     PrefabManager.Instance.CreateEmptyPrefab(
  //       PrefabNames.CustomWaterMaskCreator,
  //       false);
  //
  //   var mesh = prefab.GetComponent<MeshRenderer>();
  //   var material = new Material(LoadValheimAssets.CustomPieceShader)
  //   {
  //     color = Color.green
  //   };
  //   var collider = prefab.GetComponent<BoxCollider>();
  //   prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
  //   collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
  //   mesh.material = material;
  //   prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
  //
  //   var creatorComponent = prefab.AddComponent<CustomMeshCreatorComponent>();
  //   creatorComponent.SetCreatorType(CustomMeshCreatorComponent
  //     .MeshCreatorTypeEnum.WaterMask);
  //
  //   var piece = PrefabRegistryHelpers.AddPieceForPrefab(
  //     PrefabNames.CustomTreadDistanceCreator,
  //     prefab);
  //   piece.m_canRotate = true;
  //
  //   PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
  //     new PieceConfig
  //     {
  //       PieceTable = PrefabRegistryController.GetPieceTableName(),
  //       Category = PrefabNames.ValheimRaftMenuName,
  //       Enabled = true
  //     }));
  // }

  // public void RegisterVehicleHeight()
  // {
  //   var prefab =
  //     PrefabManager.Instance.CreateEmptyPrefab(
  //       PrefabNames.CustomWaterMaskCreator,
  //       false);
  //
  //   var mesh = prefab.GetComponent<MeshRenderer>();
  //   var material = new Material(LoadValheimAssets.CustomPieceShader)
  //   {
  //     color = Color.green
  //   };
  //   var collider = prefab.GetComponent<BoxCollider>();
  //   prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
  //   collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
  //   mesh.material = material;
  //   prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
  //
  //   var creatorComponent = prefab.AddComponent<CustomMeshCreatorComponent>();
  //   creatorComponent.SetCreatorType(CustomMeshCreatorComponent
  //     .MeshCreatorTypeEnum.WaterMask);
  //
  //   var piece = PrefabRegistryHelpers.AddPieceForPrefab(
  //     PrefabNames.CustomTreadDistanceCreator,
  //     prefab);
  //   piece.m_canRotate = true;
  //
  //   PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
  //     new PieceConfig
  //     {
  //       PieceTable = PrefabRegistryController.GetPieceTableName(),
  //       Category = PrefabNames.ValheimRaftMenuName,
  //       Enabled = true
  //     }));
  // }
  private static void RegisterVehicleModeTogglePrefab()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.BuildModeToggle, false);
    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    var material = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
    {
      color = new Color(0f, 1f, 0f, 0.8f)
    };
    var collider = prefab.GetComponent<BoxCollider>();
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
    meshRenderer.material = material;
    prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);

    // No special-effects, etc. Should be completely empty area invisible.
    UpdateMeshRendererProperties(meshRenderer);


    PrefabRegistryHelpers.AddTempNetView(prefab);

    prefab.AddComponent<DelayedSelfDeletingComponent>();
    prefab.AddComponent<VehicleBuildModePreview>();

    List<VehicleBuildMode> buildModes =
      [VehicleBuildMode.Fixed, VehicleBuildMode.Disabled, VehicleBuildMode.Expandable];

    // TODO experimental to see if this works.
    // Adds the snappoints which will be listened for when placing to swap the mode immediately to that other mode.
    foreach (var vehicleBuildMode in buildModes)
      PrefabRegistryHelpers.AddSnapPoint(vehicleBuildMode.GetModeText(), prefab);

    PrefabRegistryHelpers.AddPieceForPrefab(
      PrefabNames.BuildModeToggle,
      prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static void RegisterWaterMaskEditModeTogglePrefab()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.WaterMaskEditModeToggle, false);
    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    var material = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
    {
      color = new Color(0f, 0.7f, 1f, 0.8f)
    };
    var collider = prefab.GetComponent<BoxCollider>();
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
    meshRenderer.material = material;
    prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);

    UpdateMeshRendererProperties(meshRenderer);

    PrefabRegistryHelpers.AddTempNetView(prefab);

    prefab.AddComponent<WaterMaskEditModeToggleComponent>();

    PrefabRegistryHelpers.AddPieceForPrefab(
      PrefabNames.WaterMaskEditModeToggle,
      prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static void RegisterCustomFloatationPrefab()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.CustomWaterFloatation, false);
    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    var material = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
    {
      color = new Color(0.5f, 0.4f, 0.5f, 0.8f)
    };
    var collider = prefab.GetComponent<BoxCollider>();
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
    meshRenderer.material = material;
    prefab.transform.localScale = new Vector3(0.4f, 0.1f, 0.4f);

    // No special-effects, etc. Should be completely empty area invisible.
    UpdateMeshRendererProperties(meshRenderer);

    PrefabRegistryHelpers.AddTempNetView(prefab);

    prefab.AddComponent<DelayedSelfDeletingComponent>();

    PrefabRegistryHelpers.AddPieceForPrefab(
      PrefabNames.CustomWaterFloatation,
      prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private void RegisterWaterMaskCreator()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(
        PrefabNames.CustomWaterMaskCreator,
        false);

    var mesh = prefab.GetComponent<MeshRenderer>();
    var material = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
    {
      color = new Color(0.3f, 0.4f, 1, 0.8f),
      renderQueue = Services.CustomMeshCreatorCore.WaterMaskCreatorRenderQueue
    };
    var collider = prefab.GetComponent<BoxCollider>();
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
    mesh.material = material;
    UpdateMeshRendererProperties(mesh);
    prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);

    var creatorComponent = prefab.AddComponent<CustomMeshCreatorComponent>();
    creatorComponent.SetCreatorType(CustomMeshCreatorComponent
      .MeshCreatorTypeEnum.WaterMask);

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(
      PrefabNames.CustomWaterMaskCreator,
      prefab);
    piece.m_canRotate = true;

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static Material? _cachedWaterMaskCubePreviewMaterial;

  private static void RegisterWaterMaskCube(int size)
  {
    var prefabName = PrefabNames.GetCustomWaterMaskCubeName(size);
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(prefabName);
    var scale = Vector3.one * size;

    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    if (_cachedWaterMaskCubePreviewMaterial == null)
    {
      var overlayQueue = WaterConfig.WaterMaskOverlayRenderQueue != null
        ? WaterConfig.WaterMaskOverlayRenderQueue.Value
        : Services.CustomMeshCreatorCore.WaterMaskCreatorRenderQueue;
      _cachedWaterMaskCubePreviewMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
      {
        color = new Color(0.3f, 0.4f, 1f, 0.35f),
        renderQueue = overlayQueue
      };
    }

    meshRenderer.sharedMaterial = _cachedWaterMaskCubePreviewMaterial;
    UpdateMeshRendererProperties(meshRenderer);

    prefab.layer = LayerHelpers.PieceNonSolidLayer;
    var collider = prefab.GetComponent<BoxCollider>();
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;

    prefab.transform.rotation = Quaternion.identity;
    prefab.transform.localScale = scale;

    var cornerLocalPositions = Services.WaterMaskConfiguratorCore.ComputeColliderCornerLocalPositions(
      collider.center,
      collider.size);
    var cornerLabels = Services.WaterMaskConfiguratorCore.CornerSnapPointLabels;
    for (var i = 0; i < cornerLocalPositions.Length; i++)
    {
      var label = i < cornerLabels.Length ? cornerLabels[i] : $"Corner {i + 1}";
      var snapPoint = new GameObject(label)
      {
        tag = "snappoint",
        layer = LayerHelpers.PieceLayer
      };
      snapPoint.transform.SetParent(prefab.transform, false);
      snapPoint.transform.localPosition = cornerLocalPositions[i];
      snapPoint.transform.localRotation = Quaternion.identity;
      snapPoint.transform.localScale = Vector3.one;
    }

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var waterZoneController = prefab.AddComponent<WaterZoneController>();
    waterZoneController.defaultScale = scale;

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(prefabName, prefab);
    piece.m_canRotate = true;
    piece.m_allowRotatedOverlap = true;
    piece.m_clipEverything = true;
    piece.m_clipGround = true;
    piece.m_noClipping = false;
    piece.m_extraPlacementDistance = 10;

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  public static void UpdateMeshRendererProperties(MeshRenderer meshRenderer)
  {
    // No special effects etc. Should be completely empty area invisible.
    meshRenderer.lightProbeUsage = LightProbeUsage.Off;
    meshRenderer.receiveShadows = false;
    meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
    meshRenderer.rayTracingMode = RayTracingMode.Off;
    meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
  }

  private static void RegisterWaterMaskPrefab()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.CustomWaterMask);
    prefab.layer = LayerHelpers.IgnoreRaycastLayer;

    var meshRenderer = prefab.GetComponent<MeshRenderer>();

    UpdateMeshRendererProperties(meshRenderer);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var piece = prefab.AddComponent<Piece>();
    piece.m_name = "$valheim_vehicles_water_mask";
    piece.m_description = "$valheim_vehicles_water_mask_desc";
    piece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;
    prefab.AddComponent<WaterZoneController>();
    PrefabManager.Instance.AddPrefab(prefab);
  }

  public void AddTestCube(string prefabName, Vector3 size)
  {
    var waterMaskPrefab = new GameObject("WaterMaskPrefab")
    {
      layer = LayerHelpers.PieceNonSolidLayer
    };

    var prefab =
      PrefabManager.Instance.CreateClonedPrefab($"{
        PrefabNames.CustomWaterMask}_{prefabName}", waterMaskPrefab);
    var nv = PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);
    var piece = prefab.AddComponent<Piece>();
    piece.m_name = $"WM Test {prefabName}";
    piece.m_description =
      $"TestComponent: {prefabName}";
    piece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;
    var waterMaskComponent = prefab.AddComponent<WaterZoneController>();
    waterMaskComponent.defaultScale = size;

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        Name = piece.name,
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
          .WaterOpacityBucket),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  public void RegisterTestComponents()
  {
    var maskShader = LoadValheimAssets.waterMask.GetComponent<MeshRenderer>()
      .sharedMaterial.shader;
    var maskMaterial = new Material(maskShader);
    AddTestPrefab("Default_water_mask", maskMaterial);
    AddTestPrefab("Custom_watermask",
      LoadValheimVehicleAssets.TransparentDepthMaskMaterial);
    // AddTestCube("Test2", Vector3.one * 4);
    // AddTestCube("Test3", Vector3.one * 2);
    // AddTestCube("Test4", Vector3.one * 8);
  }

  public void AddTestPrefab(string prefabName,
    Material material, bool shouldAddCubeComponent = false)
  {
    var name = $"{PrefabNames.CustomWaterMask}_{prefabName}";
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(name);
    var piece = prefab.AddComponent<Piece>();

    piece.m_name = $"$valheim_vehicles_water_mask {prefabName}";
    piece.m_description = "$valheim_vehicles_water_mask_desc";
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.gameObject.layer = LayerMask.NameToLayer("piece_nonsolid");
    piece.m_allowRotatedOverlap = true;

    piece.m_clipEverything = true;

    var prefabMeshRenderer = prefab.GetComponent<MeshRenderer>();
    prefabMeshRenderer.transform.localScale = new Vector3(4f, 4f, 4f);
    prefabMeshRenderer.sharedMaterial = material;

    if (shouldAddCubeComponent) prefab.AddComponent<ScalableDoubleSidedCube>();

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true,
      new PieceConfig
      {
        Name = "Vehicle Water Mask Test",
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
          .WaterOpacityBucket),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static Material? cachedBoundaryMaterial = null;

  public static void ChunkPrefabSharedSetup(GameObject prefab, Piece piece, Vector3 scale, Color color, bool addDefaultSelfDelete = true)
  {
    var meshRenderer = prefab.GetComponent<MeshRenderer>();

    // allow placing further.
    piece.m_extraPlacementDistance = 10;

    prefab.transform.rotation = Quaternion.identity;


    if (addDefaultSelfDelete) prefab.AddComponent<DelayedSelfDeletingComponent>();
    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    piece.m_canRotate = true;
    piece.m_allowRotatedOverlap = true;
    piece.m_noClipping = false;

    // injects snappoints per each transform and scales them properly.
    var convexHullBoundary = new ConvexHullBoundaryConstraint();
    convexHullBoundary.AddBoundaryPiecePoints(prefab.transform.localPosition, scale);
    var snappoints = convexHullBoundary.boundaryVertices;
    var count = 1;

    var collider = prefab.GetComponent<BoxCollider>();
    collider.includeLayers = LayerMask.GetMask("piece_nonsolid");

    prefab.transform.localScale = scale;

    foreach (var position in snappoints)
    {
      var go = new GameObject($"$hud_snappoint_corner ${count}")
      {
        transform =
        {
          position = position,
          parent = prefab.transform
        },
        tag = "snappoint",
        layer = LayerHelpers.PieceLayer
      };
      count++;
    }

    if (cachedBoundaryMaterial == null)
      cachedBoundaryMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
      {
        color = new Color(0.3f, 0.4f, 1, 0.8f)
      };

    meshRenderer.sharedMaterial = cachedBoundaryMaterial;

    if (color != meshRenderer.material.color) meshRenderer.material.color = color;

    meshRenderer.material.renderQueue = 3000;

    UpdateMeshRendererProperties(meshRenderer);
  }

  private static void RegisterShipChunkBoundaryFromMultiplier(int multiplier)
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.GetShipChunkBoundaryName(multiplier));

    var piece = prefab.AddComponent<Piece>();
    piece.m_name = $"$valheim_vehicles_boundary_mesh {multiplier}x{multiplier}";
    piece.m_description =
      "$valheim_vehicles_boundary_mesh_desc";
    piece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
      .VehicleBorderAdd);

    ChunkPrefabSharedSetup(prefab, piece, Vector3.one * multiplier, CachedBoundaryAdderColor);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static void RegisterShipChunkBoundaryEraser()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.ShipChunkBoundaryEraser);

    var piece = prefab.AddComponent<Piece>();

    piece.m_name = "$valheim_vehicles_boundary_mesh_eraser";
    piece.m_description =
      "$valheim_vehicles_boundary_mesh_eraser_desc";
    piece.m_icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames
      .VehicleBorderErase);
    piece.m_placeEffect =
      LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    ChunkPrefabSharedSetup(prefab, piece, Vector3.one * 4, CachedBoundaryEraserColor);


    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static void RegisterShipSailEraser()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.ShipSailEraser);

    var piece = prefab.AddComponent<Piece>();

    piece.m_name = "$valheim_vehicles_sail_eraser";
    piece.m_description = "$valheim_vehicles_sail_eraser_desc";
    piece.m_icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.SailDeleteIcon);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;

    ChunkPrefabSharedSetup(prefab, piece, Vector3.one * 4, CachedBoundaryEraserColor);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }

  private static void RegisterShipWaterMaskEraser()
  {
    var prefab =
      PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.ShipWaterMaskEraser);

    var piece = prefab.AddComponent<Piece>();

    piece.m_name = "$valheim_vehicles_water_mask_eraser";
    piece.m_description = "$valheim_vehicles_water_mask_eraser_desc";
    piece.m_icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.WaterOpacityBucketReset);
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    piece.m_canRotate = true;
    piece.m_allowRotatedOverlap = true;
    piece.m_clipEverything = true;
    piece.m_clipGround = true;
    piece.m_groundPiece = false;
    piece.m_noClipping = false;

    var waterMaskEraserColor = new Color(
      CachedBoundaryEraserColor.r,
      CachedBoundaryEraserColor.g,
      CachedBoundaryEraserColor.b,
      CachedBoundaryEraserColor.a + 0.15f);
    ChunkPrefabSharedSetup(prefab, piece, Vector3.one * 2, waterMaskEraserColor, addDefaultSelfDelete: false);
    prefab.AddComponent<WaterMaskEraserComponent>();

    var collider = prefab.GetComponentInChildren<Collider>();
    if (collider != null)
    {
      collider.isTrigger = true;
      collider.gameObject.layer = LayerMask.NameToLayer("piece_nonsolid");
    }

    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    if (meshRenderer != null && meshRenderer.material != null)
    {
      meshRenderer.material.renderQueue = WaterConfig.WaterMaskOverlayRenderQueue != null
        ? WaterConfig.WaterMaskOverlayRenderQueue.Value
        : Services.CustomMeshCreatorCore.WaterMaskCreatorRenderQueue;
    }

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false,
      new PieceConfig
      {
        PieceTable = PrefabRegistryController.GetPieceTableName(),
        Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
        Enabled = true
      }));
  }
}