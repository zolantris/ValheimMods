// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using VehicleUnderwater.Helpers;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Controllers
{
  /// <summary>
  /// Production <see cref="IWaterZoneService"/> implementation backed by <see cref="WaterZoneController"/>,
  /// <see cref="WaterConfig"/>, <see cref="UnderwaterZoneUtils"/>, and <see cref="CustomMeshCreatorComponent"/>.
  /// </summary>
  public sealed class WaterZoneServiceImpl : IWaterZoneService
  {
    public static WaterZoneServiceImpl Instance { get; } = new WaterZoneServiceImpl();

    private readonly Func<Vector3, bool>? _dryZonePredicateOverride;
    private readonly Func<int, bool>? _characterUnderwaterPredicateOverride;

    public WaterZoneServiceImpl() { }

    internal WaterZoneServiceImpl(
      Func<Vector3, bool>? dryZonePredicateOverride,
      Func<int, bool>? characterUnderwaterPredicateOverride)
    {
      _dryZonePredicateOverride = dryZonePredicateOverride;
      _characterUnderwaterPredicateOverride = characterUnderwaterPredicateOverride;
    }

    public bool IsUnderwaterModuleActive => true;

    public bool IsUnderwaterAccessEnabled =>
      WaterConfig.UnderwaterAccessMode != null &&
      WaterConfig.UnderwaterAccessMode.Value != WaterConfig.UnderwaterAccessModeType.Disabled;

    public bool IsBallastEnabled =>
      WaterConfig.WaterBallastEnabled != null && WaterConfig.WaterBallastEnabled.Value;

    public float AboveSurfaceBallastMaxShipSizeAboveWater =>
      WaterConfig.AboveSurfaceBallastMaxShipSizeAboveWater != null
        ? WaterConfig.AboveSurfaceBallastMaxShipSizeAboveWater.Value
        : 0f;

    public bool AboveSurfaceBallastUsesShipMass =>
      WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass != null &&
      WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass.Value;

    public bool HasUnderwaterHullBubbleEffect =>
      WaterConfig.HasUnderwaterHullBubbleEffect != null &&
      WaterConfig.HasUnderwaterHullBubbleEffect.Value;

    public Color UnderwaterBubbleEffectColor =>
      WaterConfig.UnderwaterBubbleEffectColor != null
        ? WaterConfig.UnderwaterBubbleEffectColor.Value
        : Color.clear;

    public bool HasActiveWaterMaskPoints =>
      CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask) > 0;

    public UnderwaterShellSettings GetUnderwaterShellSettings()
    {
      var density = WaterConfig.UnderwaterShellDensity != null ? WaterConfig.UnderwaterShellDensity.Value : 0.065f;
      var deepStart = WaterConfig.UnderwaterShellDeepStartDistance != null ? WaterConfig.UnderwaterShellDeepStartDistance.Value : 18f;
      var distortion = WaterConfig.UnderwaterShellDistortion != null ? WaterConfig.UnderwaterShellDistortion.Value : 0.001f;
      var blur = WaterConfig.UnderwaterShellBlur != null ? WaterConfig.UnderwaterShellBlur.Value : 1.5f;
      var motionEnabled = WaterConfig.UnderwaterShellMotionEnabled == null || WaterConfig.UnderwaterShellMotionEnabled.Value;
      var motionSpeed = motionEnabled
        ? (WaterConfig.UnderwaterShellMotionSpeed != null ? WaterConfig.UnderwaterShellMotionSpeed.Value : 0.374f)
        : 0f;
      var renderQueue = WaterConfig.UnderwaterShellRenderQueue != null ? WaterConfig.UnderwaterShellRenderQueue.Value : 3001;
      var hasShallow = WaterConfig.UnderwaterShellShallowColor != null;
      var hasDeep = WaterConfig.UnderwaterShellDeepColor != null;
      var hasFresnel = WaterConfig.UnderwaterShellFresnelColor != null;

      return new UnderwaterShellSettings(
        density,
        deepStart,
        distortion,
        blur,
        motionSpeed,
        renderQueue,
        hasShallow,
        hasShallow ? WaterConfig.UnderwaterShellShallowColor!.Value : Color.clear,
        hasDeep,
        hasDeep ? WaterConfig.UnderwaterShellDeepColor!.Value : Color.clear,
        hasFresnel,
        hasFresnel ? WaterConfig.UnderwaterShellFresnelColor!.Value : Color.clear);
    }

    public bool IsPositionInDryWaterZone(Vector3 worldPosition)
    {
      if (float.IsNaN(worldPosition.x) || float.IsInfinity(worldPosition.x) ||
          float.IsNaN(worldPosition.y) || float.IsInfinity(worldPosition.y) ||
          float.IsNaN(worldPosition.z) || float.IsInfinity(worldPosition.z))
      {
        return false;
      }

      if (_dryZonePredicateOverride != null)
      {
        return _dryZonePredicateOverride(worldPosition);
      }

      if (WaterZoneController.Instances.Count == 0)
      {
        return false;
      }

      return WaterZoneController.IsPointInWaterFreeZone(worldPosition);
    }

    public bool IsCharacterUnderwater(int characterInstanceId)
    {
      if (characterInstanceId == 0)
      {
        return false;
      }

      if (_characterUnderwaterPredicateOverride != null)
      {
        return _characterUnderwaterPredicateOverride(characterInstanceId);
      }

      foreach (var kv in WaterZoneController.WaterZoneCharacterData)
      {
        var data = kv.Value;
        if (data == null || data.character == null) continue;
        if (data.character.GetInstanceID() == characterInstanceId)
        {
          return data.IsUnderwater;
        }
      }

      return false;
    }

    public bool IsAllowedUnderwater(object? character)
    {
      return character is Character c && UnderwaterZoneUtils.IsAllowedUnderwater(c);
    }

    public bool ShouldEnforceNoInWater(bool pieceNoInWater, Vector3 piecePos, Vector3 playerPos, bool isPlayerOnboard)
    {
      var mode = WaterConfig.UnderwaterAccessMode != null
        ? WaterConfig.UnderwaterAccessMode.Value
        : WaterConfig.UnderwaterAccessModeType.Disabled;
      var isOnboardMode =
        mode == WaterConfig.UnderwaterAccessModeType.OnboardOnly ||
        mode == WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
      var isInWaterFreeZone =
        WaterZoneController.IsPointInWaterFreeZone(piecePos) ||
        WaterZoneController.IsPointInWaterFreeZone(playerPos) ||
        (isOnboardMode && isPlayerOnboard);
      return WaterZoneAccessCore.ShouldEnforceNoInWater(pieceNoInWater, mode, isInWaterFreeZone);
    }

    public void OnCharacterEnterVehicle(object character)
    {
      if (character is Character c)
      {
        UnderwaterZoneUtils.UpdateDepthValues(c, LiquidType.Water);
      }
    }

    public void OnCharacterExitVehicle(object character)
    {
      if (character is Character c)
      {
        UnderwaterZoneUtils.UpdateDepthValues(c);
      }
    }

    public void OnPlayerCameraOnboardChanged(object player, bool isOnboard)
    {
      if (player is not Player p) return;
      if (Player.m_localPlayer == p && GameCamera.instance != null && !isOnboard && GameCamera.instance.m_blockCameraMask == 0)
      {
        GameCamera.instance.m_blockCameraMask = GameCamera_WaterPatches.BlockingWaterMask;
      }
    }

    public void SetEditMode(bool enabled)
    {
      WaterZoneController.OnToggleEditMode(enabled);
    }

    public bool TryEraseWaterMasksInBounds(Transform vehicleRoot, Bounds eraserBounds, Action<GameObject> destroyPiece)
    {
      if (vehicleRoot == null || destroyPiece == null) return false;
      var waterMaskCubes = vehicleRoot.GetComponentsInChildren<ScalableDoubleSidedCube>(true);
      var removedAny = false;

      foreach (var cube in waterMaskCubes)
      {
        if (cube == null) continue;
        var col = cube.GetComponentInChildren<Collider>(true);
        var targetBounds = col != null
          ? col.bounds
          : new Bounds(cube.transform.position, cube.transform.lossyScale);
        if (!VehiclePiecesCore.IsTargetOverlappingEraserArea(eraserBounds, cube.transform.position, targetBounds))
        {
          continue;
        }

        destroyPiece(cube.gameObject);
        removedAny = true;
      }

      return removedAny;
    }

    public string? GetWaterMaskReticleText(object player, bool isHoldingHammer, bool inPlaceMode, string? selectedPieceName)
    {
      if (!isHoldingHammer || player is not Player) return null;

      var count = CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask);
      var isPointCreatorSelected = inPlaceMode && CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(selectedPieceName);
      if (!isPointCreatorSelected && count <= 0) return null;

      var required = CustomMeshCreatorCore.GetRequiredPointCount(MeshCreatorTypeEnum.WaterMask);
      var key = Localization.instance != null
        ? Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]")
        : "[E]";
      var isTargetingExistingMask = count >= required && RaycastLookedAtWaterMesh() != null;
      return WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(count, required, key, isTargetingExistingMask);
    }

    public void HandleWaterMaskHammerInput(
      object player,
      bool inPlaceMode,
      string? selectedPieceName,
      bool isRemoveRequested,
      bool isUiBlocking)
    {
      if (player is not Player) return;

      var hasWaterPoints = CustomMeshCreatorComponent.GetActivePointCount(MeshCreatorTypeEnum.WaterMask) > 0;
      if ((inPlaceMode && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPieceName)) || hasWaterPoints)
      {
        if (!isUiBlocking && (ZInput.GetButtonDown("Use") || ZInput.GetButtonDown("JoyUse")))
        {
          var runHeld = ZInput.GetButton("Run") ||
                        ZInput.GetButton("JoyRun") ||
                        Input.GetKey(KeyCode.LeftShift) ||
                        Input.GetKey(KeyCode.RightShift);
          if (runHeld)
          {
            CustomMeshCreatorComponent.DestroyAll(MeshCreatorTypeEnum.WaterMask);
            if (Player.m_localPlayer != null)
            {
              Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Deleted all water mask points");
            }
          }
          else
          {
            CustomMeshCreatorComponent.TryAcceptWaterMesh(RaycastLookedAtWaterMesh());
          }
        }
      }

      if (inPlaceMode &&
          !isUiBlocking &&
          !string.IsNullOrEmpty(selectedPieceName) &&
          selectedPieceName!.StartsWith(PrefabNames.ShipWaterMaskEraser, StringComparison.Ordinal) &&
          isRemoveRequested)
      {
        var targetMask = RaycastLookedAtWaterMesh();
        if (targetMask != null)
        {
          targetMask.DeleteWaterMask(out _);
        }
      }
    }

    private const float WaterMeshRaycastDistance = 50f;

    private static WaterZoneController? RaycastLookedAtWaterMesh()
    {
      if (GameCamera.instance == null) return null;
      var camTransform = GameCamera.instance.transform;
      var layerMask = 1 << LayerHelpers.PieceNonSolidLayer;

      if (Physics.Raycast(
            camTransform.position,
            camTransform.forward,
            out var hit,
            WaterMeshRaycastDistance,
            layerMask,
            QueryTriggerInteraction.Collide))
      {
        if (hit.collider != null)
        {
          var hitZone = hit.collider.GetComponentInParent<WaterZoneController>();
          if (hitZone != null) return hitZone;
        }
      }

      var ray = new Ray(camTransform.position, camTransform.forward);
      WaterZoneController? closestZone = null;
      var closestDist = WaterMeshRaycastDistance;
      foreach (var zone in WaterZoneController.Instances.Values)
      {
        if (zone == null) continue;
        var bounds = zone.collider != null
          ? zone.collider.bounds
          : new Bounds(zone.GetWorldCenter(), zone.transform.lossyScale);
        if (bounds.IntersectRay(ray, out var dist) && dist >= 0f && dist < closestDist)
        {
          closestDist = dist;
          closestZone = zone;
        }
      }

      return closestZone;
    }
  }
}
