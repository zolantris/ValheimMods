using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace VehicleUnderwater.Prefabs;

/// <summary>
/// Registers all VehicleUnderwater prefabs (water mask creator, cubes, mask, edit-mode toggle,
/// water-mask eraser, and optional debug test masks) behind <see cref="IPrefabModule"/>.
/// </summary>
public sealed class UnderwaterPrefabs : IPrefabModule
{
  public const string Id = "VehicleUnderwater";
  public string ModuleId => Id;
  public string ModGuid => VehicleUnderwaterPlugin.ModGuid;
  public int LoadOrder => 106;

  public static UnderwaterPrefabs Instance { get; } = new();

  private static Material? _cachedWaterMaskCubePreviewMaterial;

  public void RegisterPrefabs() => Register();

  public void Register()
  {
    RegisterWaterMaskCreator();
    RegisterWaterMaskCube(2);
    RegisterWaterMaskCube(4);
    RegisterWaterMaskPrefab();
    RegisterWaterMaskEditModeTogglePrefab();
    RegisterShipWaterMaskEraser();

    if (CustomMeshConfig.EnableCustomWaterMeshTestPrefabs != null &&
        CustomMeshConfig.EnableCustomWaterMeshTestPrefabs.Value)
    {
      RegisterTestComponents();
    }
  }

  private static void RegisterWaterMaskEditModeTogglePrefab()
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.WaterMaskEditModeToggle, false);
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

    CustomMeshPrefabs.UpdateMeshRendererProperties(meshRenderer);
    PrefabRegistryHelpers.AddTempNetView(prefab);
    prefab.AddComponent<WaterMaskEditModeToggleComponent>();
    PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.WaterMaskEditModeToggle, prefab);

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
      Enabled = true
    }));
  }

  private static void RegisterWaterMaskCreator()
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.CustomWaterMaskCreator, false);
    var mesh = prefab.GetComponent<MeshRenderer>();
    var material = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
    {
      color = new Color(0.3f, 0.4f, 1, 0.8f),
      renderQueue = CustomMeshCreatorCore.WaterMaskCreatorRenderQueue
    };
    var collider = prefab.GetComponent<BoxCollider>();
    prefab.layer = LayerMask.NameToLayer("piece_nonsolid");
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;
    mesh.material = material;
    CustomMeshPrefabs.UpdateMeshRendererProperties(mesh);
    prefab.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);

    var creatorComponent = prefab.AddComponent<CustomMeshCreatorComponent>();
    creatorComponent.SetCreatorType(MeshCreatorTypeEnum.WaterMask);

    var piece = PrefabRegistryHelpers.AddPieceForPrefab(PrefabNames.CustomWaterMaskCreator, prefab);
    piece.m_canRotate = true;

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
      Enabled = true
    }));
  }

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
        : CustomMeshCreatorCore.WaterMaskCreatorRenderQueue;
      _cachedWaterMaskCubePreviewMaterial = new Material(LoadValheimVehicleAssets.DoubleSidedTransparentMat)
      {
        color = new Color(0.3f, 0.4f, 1f, 0.35f),
        renderQueue = overlayQueue
      };
    }

    meshRenderer.sharedMaterial = _cachedWaterMaskCubePreviewMaterial;
    CustomMeshPrefabs.UpdateMeshRendererProperties(meshRenderer);

    prefab.layer = LayerHelpers.PieceNonSolidLayer;
    var collider = prefab.GetComponent<BoxCollider>();
    collider.excludeLayers = LayerHelpers.CustomRaftLayerMask;

    prefab.transform.rotation = Quaternion.identity;
    prefab.transform.localScale = scale;

    var cornerLocalPositions = WaterMaskConfiguratorCore.ComputeColliderCornerLocalPositions(
      collider.center,
      collider.size);
    var cornerLabels = WaterMaskConfiguratorCore.CornerSnapPointLabels;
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

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
      Enabled = true
    }));
  }

  private static void RegisterWaterMaskPrefab()
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.CustomWaterMask);
    prefab.layer = LayerHelpers.IgnoreRaycastLayer;

    var meshRenderer = prefab.GetComponent<MeshRenderer>();
    CustomMeshPrefabs.UpdateMeshRendererProperties(meshRenderer);

    PrefabRegistryHelpers.AddNetViewWithPersistence(prefab);

    var piece = prefab.AddComponent<Piece>();
    piece.m_name = "$valheim_vehicles_water_mask";
    piece.m_description = "$valheim_vehicles_water_mask_desc";
    piece.m_placeEffect = LoadValheimAssets.woodFloorPiece.m_placeEffect;
    prefab.AddComponent<WaterZoneController>();
    PrefabManager.Instance.AddPrefab(prefab);
  }

  public void RegisterTestComponents()
  {
    var maskShader = LoadValheimAssets.waterMask.GetComponent<MeshRenderer>().sharedMaterial.shader;
    var maskMaterial = new Material(maskShader);
    AddTestPrefab("Default_water_mask", maskMaterial);
    AddTestPrefab("Custom_watermask", LoadValheimVehicleAssets.TransparentDepthMaskMaterial);
  }

  public void AddTestPrefab(string prefabName, Material material, bool shouldAddCubeComponent = false)
  {
    var name = $"{PrefabNames.CustomWaterMask}_{prefabName}";
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(name);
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

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, true, new PieceConfig
    {
      Name = "Vehicle Water Mask Test",
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Icon = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.WaterOpacityBucket),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
      Enabled = true
    }));
  }

  private static void RegisterShipWaterMaskEraser()
  {
    var prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabNames.ShipWaterMaskEraser);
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
      CustomMeshPrefabs.CachedBoundaryEraserColor.r,
      CustomMeshPrefabs.CachedBoundaryEraserColor.g,
      CustomMeshPrefabs.CachedBoundaryEraserColor.b,
      CustomMeshPrefabs.CachedBoundaryEraserColor.a + 0.15f);
    CustomMeshPrefabs.ChunkPrefabSharedSetup(prefab, piece, Vector3.one * 2, waterMaskEraserColor, addDefaultSelfDelete: false);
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
        : CustomMeshCreatorCore.WaterMaskCreatorRenderQueue;
    }

    PrefabRegistryController.AddPiece(new CustomPiece(prefab, false, new PieceConfig
    {
      PieceTable = PrefabRegistryController.GetPieceTableName(),
      Category = PrefabRegistryController.SetCategoryName(VehicleHammerTableCategories.Tools),
      Enabled = true
    }));
  }
}
