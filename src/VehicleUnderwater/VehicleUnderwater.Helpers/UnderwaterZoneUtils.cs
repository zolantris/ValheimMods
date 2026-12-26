using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using ValheimVehicles.Attributes;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using Zolantris.ModUtils;

namespace VehicleUnderwater.Helpers;

/// <summary>
/// Underwater liquid/depth/swim/allow-list helpers extracted from <c>WaterZoneUtils</c>.
/// Core vehicle onboarding checks remain in <see cref="WaterZoneUtils"/>.
/// </summary>
public static class UnderwaterZoneUtils
{
  private static readonly Regex _waterZoneRegexDefault = new(@"^Player\(Clone\)$");
  private static Regex _underwaterAllowList = _waterZoneRegexDefault;

  public static Dictionary<ZDOID, WaterVolume> CharacterWaterVolumeRefs = [];

  public static void IsInLiquidSwimDepth(Character character, ref bool result)
  {
    if (WaterConfig.UnderwaterAccessMode.Value == WaterConfig.UnderwaterAccessModeType.Disabled) return;
    if (!IsAllowedUnderwater(character)) return;
    if (WaterZoneController.IsCharacterInWaterFreeZone(character))
    {
      result = false;
      character.m_swimTimer = 999f;
    }
  }

  public static void UpdateAllowList(List<string> allowList)
  {
    if (allowList.Count == 0)
    {
      _underwaterAllowList = _waterZoneRegexDefault;
      return;
    }

    var pattern = string.Join("|", allowList.Select(Regex.Escape));
    _underwaterAllowList = new Regex($"^(?:{pattern})$", RegexOptions.Compiled);
  }

  public static bool IsAllowedUnderwater(Character character)
  {
    if (character == null || character.gameObject == null) return false;
    if (character.IsPlayer()) return true;
    if (WaterConfig.AllowMonsterCharactersUnderwater.Value && character.IsMonsterFaction(Time.time)) return true;
    if (WaterConfig.AllowTamedCharactersUnderwater.Value && character.IsTamed()) return true;
    return _underwaterAllowList.IsMatch(character.gameObject.name);
  }

  public static void UpdateSwimDepth(Character character, bool isOnboard)
  {
    if (isOnboard)
    {
      character.m_swimDepth = character.m_liquidLevel - 2f;
      return;
    }

    character.m_swimDepth = 2f;
  }

  public static bool UpdateDepthValues(Character character, LiquidType liquidType = LiquidType.Water)
  {
    if (WaterConfig.UnderwaterAccessMode.Value == WaterConfig.UnderwaterAccessModeType.Disabled) return true;

    var isOnboard = WaterZoneUtils.IsOnboard(character, out var waterZoneData);
    var isWaterFreeZone = WaterZoneController.IsCharacterInWaterFreeZone(character);

    if (isWaterFreeZone && !isOnboard)
    {
      return UpdateDepthValues(character, 0f, liquidType, true);
    }

    var liquidDepth = GetLiquidDepthFromBounds(waterZoneData?.OnboardController, character);
    return UpdateDepthValues(character, liquidDepth, liquidType, isOnboard || isWaterFreeZone);
  }

  public static bool UpdateDepthValues(Character character, float liquidLevel, LiquidType liquidType)
  {
    if (WaterConfig.UnderwaterAccessMode.Value == WaterConfig.UnderwaterAccessModeType.Disabled) return false;
    var onboard = WaterZoneUtils.IsOnboard(character);
    return UpdateDepthValues(character, liquidLevel, liquidType, onboard);
  }

  public static bool UpdateDepthValues(Character character, float liquidLevel, LiquidType liquidType, bool isOnboard)
  {
    UpdateLiquidDepthValues(character, liquidLevel, liquidType, isOnboard);
    UpdateSwimDepth(character, isOnboard);
    UpdateCachedLiquid(character, isOnboard);

    if (WaterConfig.DEBUG_HasDepthOverrides.Value)
    {
      character.m_waterLevel = WaterConfig.DEBUG_LiquidDepthOverride.Value;
      character.m_liquidLevel = WaterConfig.DEBUG_LiquidDepthOverride.Value;
      character.m_cashedInLiquidDepth = WaterConfig.DEBUG_LiquidCacheDepthOverride.Value;
      character.m_swimDepth = WaterConfig.DEBUG_SwimDepthOverride.Value;
    }

    if (WaterZoneUtils.IsCharacterTheLocalPlayer(character))
    {
      WaterVolume_WaterPatches.UpdateCameraState();
    }

    return false;
  }

  public static void UpdateCachedLiquid(Character character, bool isOnboard)
  {
    if (character.IsTeleporting() || character.GetStandingOnShip() != null || character.IsAttachedToShip())
    {
      character.m_cashedInLiquidDepth = 0f;
      return;
    }

    if (isOnboard)
    {
      character.m_cashedInLiquidDepth = 0f;
      return;
    }

    character.m_cashedInLiquidDepth = Mathf.Max(0.0f, character.GetLiquidLevel() - character.transform.position.y);
  }

  public static void UpdateLiquidDepthValues(Character character, float liquidLevel, LiquidType liquidType, bool isOnboard)
  {
    if (liquidType != LiquidType.Water) return;

    character.m_waterLevel = isOnboard ? 0f : liquidLevel;
    if (character.m_tarLevel > character.m_waterLevel && WaterZoneController.IsCharacterInWaterFreeZone(character))
    {
      character.m_tarLevel = -10000f;
    }

    character.m_liquidLevel = Mathf.Max(character.m_waterLevel, character.m_tarLevel);
  }

  private static float GetLowestDepthFromVehicle(Character character, float currentDepth, VehicleOnboardController onboardController)
  {
    var isValid = WaterZoneUtils.HasShipUnderneath(character);
    if (isValid && onboardController.OnboardCollider != null)
    {
      return onboardController.OnboardCollider.bounds.min.y;
    }

    return currentDepth;
  }

  public static float RoundToNearestMultipleOfThree(float value) => Mathf.Round(value / 3f) * 3f;

  private static float _currentDepth;
  private static float _smoothDepthVelocity;

  public static float SmoothDepthUpdate(float targetDepth, float smoothTime)
  {
    _currentDepth = Mathf.SmoothDamp(_currentDepth, targetDepth, ref _smoothDepthVelocity, smoothTime);
    return _currentDepth;
  }

  public static bool UpdateDepthFromMode(Character character, float level, LiquidType type = LiquidType.Water)
  {
    if (WaterConfig.IsDisabled) return false;

    var mode = WaterConfig.UnderwaterAccessMode.Value;
    var isInWaterZone = WaterZoneController.IsInWaterFreeZone(character);
    var isOnVehicle = false;
    VehicleOnboardController? controller = null;

    if (mode == WaterConfig.UnderwaterAccessModeType.OnboardOnly ||
        mode == WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask)
    {
      if (!isInWaterZone)
      {
        isOnVehicle =
          VehicleOnboardController.GetCharacterVehicleMovementController(character.GetZDOID(), out controller) &&
          controller?.OnboardCollider?.bounds != null;
      }
    }

    var resolution = WaterZoneAccessCore.ResolveDepthMode(mode, isOnVehicle, isInWaterZone);
    switch (resolution)
    {
      case WaterDepthResolution.Disabled:
        return false;
      case WaterDepthResolution.WaterFreeEverywhere:
        UpdateDepthValues(character, 0f, type, true);
        return true;
      case WaterDepthResolution.UseVanillaWater:
        UpdateDepthValues(character, level, LiquidType.Water, false);
        return true;
      case WaterDepthResolution.UseVehicleBounds:
        var liquidDepth = GetLowestDepthFromVehicle(character, level, controller!);
        liquidDepth = WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(liquidDepth, level);
        UpdateDepthValues(character, liquidDepth, LiquidType.Water, true);
        return true;
      default:
        return false;
    }
  }

  private static float GetWaterHeightFromWaterVolume(Character character)
  {
    if (!CharacterWaterVolumeRefs.TryGetValue(character.GetZDOID(), out var waterVolume))
    {
      waterVolume = null;
    }

    var height = Floating.GetWaterLevel(character.transform.position, ref waterVolume);
    CharacterWaterVolumeRefs[character.GetZDOID()] = waterVolume;
    return height;
  }

  [MeasureTime]
  public static float GetLiquidDepthFromBounds(VehicleOnboardController? controller, Character character)
  {
    if (WaterConfig.DEBUG_HasDepthOverrides.Value)
    {
      return WaterConfig.DEBUG_LiquidDepthOverride.Value;
    }

    var waterHeight = GetWaterHeightFromWaterVolume(character);
    if (controller?.OnboardCollider == null)
    {
      return waterHeight;
    }

    return GetLowestDepthFromVehicle(character, waterHeight, controller);
  }
}
