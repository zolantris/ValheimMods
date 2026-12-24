using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using ValheimVehicles.Attributes;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;

namespace ValheimVehicles.Helpers;

public static class WaterZoneUtils
{
  // Allows player model to be inside bound collider
  internal static float PlayerOffset = 0f;

  private static readonly Regex _waterZoneRegexDefault =
    new(@"^Player\(Clone\)$");

  private static Regex _underwaterAllowList = _waterZoneRegexDefault;
  public static Dictionary<Character, List<ContactPoint>> CharacterExcludedContactPoints = new();

  public static void IgnoreColliderIfAttachedAndOnVehicle(Character character, Collision collision)
  {
    if (collision.contactCount < 1) return;
    if (!character.IsAttached() || !character.transform.root.name.StartsWith(PrefabNames.VehiclePiecesContainer))
    {
      return;
    }
    var firstContactPoint = collision.contacts[0];

    var exists = CharacterExcludedContactPoints.TryGetValue(character, out var contactPoints);
    if (!exists)
    {
      CharacterExcludedContactPoints[character] = [firstContactPoint];
    }
    else
    {
      CharacterExcludedContactPoints[character].Add(firstContactPoint);
    }

    Physics.IgnoreCollision(firstContactPoint.thisCollider, firstContactPoint.otherCollider, true);
  }

  public static void RestoreColliderCollisionsAfterDetach(Character character)
  {
    var exists = CharacterExcludedContactPoints.TryGetValue(character, out var contactPoints);
    if (!exists) return;

    if (contactPoints != null)
    {
      contactPoints.ForEach(x =>
      {
        if (x.thisCollider == null || x.otherCollider == null) return;
        Physics.IgnoreCollision(x.thisCollider, x.otherCollider, false);
      });
    }
    CharacterExcludedContactPoints.Remove(character);
  }


  // helpers
  public static void IsInLiquidSwimDepth(Character character, ref bool result)
  {
    if (WaterConfig.UnderwaterAccessMode.Value ==
        WaterConfig.UnderwaterAccessModeType.Disabled) return;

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

    var pattern =
      string.Join("|",
        allowList.Select(Regex.Escape)); // Escape strings for regex
    _underwaterAllowList = new Regex($"^(?:{pattern})$", RegexOptions.Compiled);
  }

  public static bool IsAllowedUnderwater(Character character)
  {
    if (character == null || character.gameObject == null) return false;
    if (character.IsPlayer())
    {
      return true;
    }

    if (WaterConfig.AllowMonsterCharactersUnderwater.Value &&
        character.IsMonsterFaction(Time.time))
    {
      return true;
    }

    if (WaterConfig.AllowTamedCharactersUnderwater.Value && character.IsTamed())
    {
      return true;
    }

    return _underwaterAllowList.IsMatch(character.gameObject.name);
  }

  /// <summary>
  /// This is for any character. Meaning animals/enemies etc. Should not be used for player floatation or displacement checks directly. Please refer to IsOnboard which is a more extensive check for character.IsPlayer types.
  /// </summary>
  /// <param name="character"></param>
  /// <returns></returns>
  private static bool IsInVehicleShipBounds(Character character)
  {
    if (character == null) return false;
    if (character.transform.root == null) return false;
    var piecesController =
      character.transform.root.GetComponent<VehiclePiecesController>();
    return piecesController != null;
  }

  /// <summary>
  /// todo integrate the CacheController to optimized caching per character check so these calls do not need to be done per frame or even fixedUpdate
  /// More powerful/accurate way to do things
  /// </summary>
  /// <requires> the __instance.m_lastGroundBody if related to jumping otherwise jumps will not work.</requires>
  /// <param name="character"></param>
  /// <param name="waterZoneData"></param>
  /// <returns></returns>
  // [GameCacheValue(name: "IsOnboard", intervalInSeconds: 1f)]
  public static bool IsOnboard(Character character,
    out WaterZoneCharacterData? waterZoneData)
  {
    waterZoneData = null;
    if (character == null) return false;
    var isAllowedUnderwater = IsAllowedUnderwater(character);
    if (!isAllowedUnderwater)
    {
      return IsInVehicleShipBounds(character);
    }

    waterZoneData =
      VehicleOnboardController.GetOnboardCharacterData(character);
    var isCharacterOnboard = waterZoneData != null;

    var isCharacterStandingOnVehicle =
      HasShipUnderneath(character, out var shipUnderneath);

#if DEBUG
    if (character.IsPlayer())
    {
      // for pausing code here for players only.
      var isOnboardWithShip = shipUnderneath != null;
    }
#endif

    // Force adds the player if they are onboard but somehow not on the ship.
    if (isCharacterStandingOnVehicle && shipUnderneath != null && shipUnderneath.OnboardController != null && !isCharacterOnboard)
    {
      var player = character.GetComponent<Player>();
      if (player != null)
      {
        shipUnderneath.OnboardController.AddPlayerToLocalShip(player);
      }
      shipUnderneath.OnboardController.AddCharacter(character);
    }

    return isCharacterStandingOnVehicle;
  }


  /// <summary>
  /// todo integrate the CacheController to optimized caching per character check so these calls do not need to be done per frame or even fixedUpdate
  /// </summary>
  /// <param name="character"></param>
  /// <returns></returns>
  [GameCacheValue("IsOnboard", 1f)]
  public static bool IsOnboard(Character character)
  {
    return IsOnboard(character, out _);
  }

  /// <summary>
  /// Used to evaluate if character is within a covered hull area. This is cached heavily.
  /// </summary>
  /// <param name="character"></param>
  /// <returns></returns>
  [GameCacheValue(intervalInSeconds: 2f)]
  public static bool IsWithinHull(Character character)
  {
    var hasPieceBelowHull =
      HasShipUnderneath(character);
    var hasPieceToLeft =
      HasShipToLeft(character);
    var hasPieceToRight =
      HasShipToRight(character);
    return hasPieceBelowHull && hasPieceToLeft && hasPieceToRight;
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipToRight(Character character)
  {
    return HasShipInDirection(character.transform.position,
      character.transform.TransformDirection(Vector3.right), out _);
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipToLeft(Character character)
  {
    return HasShipInDirection(character.transform.position,
      character.transform.TransformDirection(Vector3.left), out _);
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipUnderneath(Character character)
  {
    return HasShipInDirection(character.transform.position,
      character.transform.TransformDirection(Vector3.down), out _);
  }
  public static bool HasShipUnderneath(Character character, out VehiclePiecesController? controller)
  {
    var hasShipInDirection = HasShipInDirection(character.transform.position,
      character.transform.TransformDirection(Vector3.down), out var piecesController);
    controller = piecesController;
    return hasShipInDirection;
  }

  public static bool IsCharacterTheLocalPlayer(Character character)
  {
    if (Player.m_localPlayer == null) return false;
    return character.GetZDOID() == Player.m_localPlayer.GetZDOID();
  }

  /// <summary>
  /// cannot cache this as it need to be dynamic
  /// </summary>
  /// <param name="position"></param>
  /// <param name="direction"></param>
  /// <returns></returns>
  [MeasureTime]
  public static bool HasShipInDirection(Vector3 position, Vector3 direction, out VehiclePiecesController? piecesController)
  {
    piecesController = null;
    var results = new RaycastHit[5];
    var size = Physics.RaycastNonAlloc(position,
      direction, results, 5f, LayerMask.GetMask("piece"));

    var isValid = false;
    // Perform the raycast
    if (size > 0)
    {
      for (var i = 0; i < size; i++)
      {
        var resultItem = results[i];
        piecesController = resultItem.transform.root
          .GetComponent<VehiclePiecesController>();
        if (piecesController)
        {
          isValid = true;
          break;
        }
      }
    }

    return isValid;
  }

  public static void UpdateSwimDepth(Character character, bool isOnboard)
  {
    // todo set the swim or liquid level based on onboard collider
    if (isOnboard)
    {
      character.m_swimDepth = character.m_liquidLevel - 2f;
      return;
    }

    character.m_swimDepth = 2f;
  }

  public static bool UpdateDepthValues(Character character,
    LiquidType liquidType = LiquidType.Water)
  {
    if (WaterConfig.UnderwaterAccessMode.Value ==
        WaterConfig.UnderwaterAccessModeType.Disabled) return true;

    var isOnboard =
      IsOnboard(character, out var waterZoneData);
    var isWaterFreeZone =
      WaterZoneController.IsCharacterInWaterFreeZone(character);

    if (isWaterFreeZone && !isOnboard)
    {
      return UpdateDepthValues(character, 0f, liquidType, true);
    }

    var liquidDepth =
      GetLiquidDepthFromBounds(waterZoneData?.OnboardController,
        character);
    return UpdateDepthValues(character, liquidDepth, liquidType,
      isOnboard || isWaterFreeZone);
  }

  public static bool UpdateDepthValues(Character character,
    float liquidLevel, LiquidType liquidType)
  {
    if (WaterConfig.UnderwaterAccessMode.Value ==
        WaterConfig.UnderwaterAccessModeType.Disabled) return false;

    var onboard = IsOnboard(character);
    return UpdateDepthValues(character, liquidLevel, liquidType, onboard);
  }

  /// <summary>
  /// Main updater for all depth values.
  /// </summary>
  /// <param name="character"></param>
  /// <param name="liquidLevel"></param>
  /// <param name="isOnboard"></param>
  public static bool UpdateDepthValues(Character character,
    float liquidLevel, LiquidType liquidType,
    bool isOnboard)
  {
    UpdateLiquidDepthValues(character, liquidLevel, liquidType, isOnboard);
    // must be call after liquid level updates
    UpdateSwimDepth(character, isOnboard);
    UpdateCachedLiquid(character, isOnboard);

    if (WaterConfig.DEBUG_HasDepthOverrides.Value)
    {
      character.m_waterLevel = WaterConfig.DEBUG_LiquidDepthOverride.Value;
      character.m_liquidLevel = WaterConfig.DEBUG_LiquidDepthOverride.Value;
      character.m_cashedInLiquidDepth =
        WaterConfig.DEBUG_LiquidCacheDepthOverride.Value;
      character.m_swimDepth = WaterConfig.DEBUG_SwimDepthOverride.Value;
    }

    if (IsCharacterTheLocalPlayer(character))
    {
      WaterVolume_WaterPatches.UpdateCameraState();
    }

    return false;
  }


  /// <summary>
  /// The liquid cache must be 0f to allow underwater access. Higher values will force player to the surface without updating swim values.
  /// </summary>
  /// todo this logic might need to be merged with a single update for all levels.
  /// FYI: WaterLiquid is spelled wrong "cashed" vs "cached"
  /// <param name="character"></param>
  /// <param name="isOnboard"></param>
  public static void UpdateCachedLiquid(Character character, bool isOnboard)
  {
    if (character.IsTeleporting() ||
        character.GetStandingOnShip() !=
        null || character.IsAttachedToShip())
    {
      character.m_cashedInLiquidDepth = 0f;
      return;
    }

    if (isOnboard)
    {
      character.m_cashedInLiquidDepth = 0f;
      return;
    }

    character.m_cashedInLiquidDepth = Mathf.Max(0.0f,
      character.GetLiquidLevel() - character.transform.position.y);
  }


  // the vehicle onboard collider controls the water level for players. So they can go below sea level
  public static void UpdateLiquidDepthValues(Character character,
    float liquidLevel, LiquidType liquidType, bool isOnboard)
  {
    switch (liquidType)
    {
      case LiquidType.Water:
        if (isOnboard)
        {
          character.m_waterLevel = 0f;
        }
        else
        {
          character.m_waterLevel = liquidLevel;
        }

        if (character.m_tarLevel > character.m_waterLevel &&
            WaterZoneController.IsCharacterInWaterFreeZone(character))
        {
          character.m_tarLevel = -10000f;
        }

        character.m_liquidLevel =
          Mathf.Max(character.m_waterLevel, character.m_tarLevel);
        break;
      case LiquidType.Tar:
        break;
      case LiquidType.All:
        break;
    }

    // Minus 1 so the character is not considered in the liquid
    // character.m_liquidLevel =
    //   Mathf.Max(character.m_waterLevel - 1f, character.m_tarLevel);
  }


  private static float _currentDepth; // Current smoothed depth
  private static float _smoothDepthVelocity; // Velocity for SmoothDamp

  /// <summary>
  /// Placeholder for all depth properties controlled under this section.
  /// </summary>
  private static void UpdateAllDepthProperties()
  {
    // var lowestPieceHeight =
    //   onboardController?.PiecesController?.LowestPiecePoint.y ?? 0f;
    //
    // // determine if the character is somehow below the limit. If so reverts to floating logic with anything above 0f
    // if (character.transform.position.y - 1f < lowestPieceHeight)
    // {
    //   lowestPieceHeight = character.transform.position.y;
    // }
    // else
    // {
    //   lowestPieceHeight = 0f;
    // }
    //
    // return Mathf.Clamp(lowestPieceHeight, 0f, currentDepth);
  }

  private static float GetLowestDepthFromVehicle(Character character,
    float currentDepth, VehicleOnboardController onboardController)
  {
    var isValid = HasShipUnderneath(character);

    // Check the difference between current depth and onboard collider.
    if (isValid && onboardController.OnboardCollider != null)
    {
      return onboardController.OnboardCollider.bounds.min.y;
    }

    return currentDepth;
  }

  public static float RoundToNearestMultipleOfThree(float value)
  {
    return Mathf.Round(value / 3f) * 3f;
  }

  /// <summary>
  /// Likely not needed, but it's a way to prevent abrupt transitions.
  /// </summary>
  /// <param name="targetDepth"></param>
  /// <param name="smoothTime"></param>
  /// <returns></returns>
  public static float SmoothDepthUpdate(float targetDepth, float smoothTime)
  {
    // Smooth the transition to the target depth over time
    _currentDepth = Mathf.SmoothDamp(_currentDepth, targetDepth,
      ref _smoothDepthVelocity, smoothTime);
    return _currentDepth;
  }

  // private static float GetDepthFromOnboardCollider(Character character,
  //   float currentDepth, Collider onboardCollider)
  // {
  //   var maxDistance =
  //     Mathf.Clamp(character.transform.position.y, 10,
  //       100); // You can set this to a specific value if needed
  //   var results = new RaycastHit[5];
  //   var size = Physics.RaycastNonAlloc(character.transform.position,
  //     Vector3.down, results, maxDistance, LayerMask.GetMask("piece"));
  //
  //
  //   var isValid = false;
  //   // Perform the raycast
  //   if (size > 0)
  //   {
  //     for (var i = 0; i < size; i++)
  //     {
  //       var resultItem = results[i];
  //       var piecesController = resultItem.transform.root
  //         .GetComponent<VehiclePiecesController>();
  //       if (piecesController)
  //       {
  //         isValid = true;
  //         break;
  //       }
  //     }
  //   }
  //
  //   // may have to check the difference between current depth and onboard collider.
  //   if (isValid)
  //   {
  //     var boundsInWater = Mathf.Min(onboardCollider.transform.position.y -
  //                                   onboardCollider.bounds.extents.y,
  //       currentDepth);
  //     return Mathf.Clamp(onboardCollider.bounds.min.y, 2f, currentDepth);
  //   }
  //
  //   return currentDepth;
  // }

  public static bool UpdateDepthFromMode(Character character,
    float level,
    LiquidType type = LiquidType.Water)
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
          VehicleOnboardController.GetCharacterVehicleMovementController(
            character.GetZDOID(), out controller) &&
          controller?.OnboardCollider?.bounds != null;
      }
    }

    var resolution =
      WaterZoneAccessCore.ResolveDepthMode(mode, isOnVehicle, isInWaterZone);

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
        var liquidDepth =
          GetLowestDepthFromVehicle(character, level, controller!);
        liquidDepth = WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(liquidDepth, level);
        // Always refresh liquid state while onboard. Returning early here leaves
        // the previous frame's swim/liquid cache in place and can alternate the
        // player up/down at the waterline.
        UpdateDepthValues(character, liquidDepth, LiquidType.Water, true);
        return true;

      default:
        return false;
    }
  }

  public static Dictionary<ZDOID, WaterVolume> CharacterWaterVolumeRefs = [];

  private static float GetWaterHeightFromWaterVolume(Character character)
  {
    if (!CharacterWaterVolumeRefs.TryGetValue(character.GetZDOID(),
          out var waterVolume))
    {
      waterVolume = null;
    }

    var height = Floating.GetWaterLevel(character.transform.position,
      ref waterVolume);
    CharacterWaterVolumeRefs[character.GetZDOID()] = waterVolume;
    return height;
  }

  /// <summary>
  /// Collider is centered by world position. We need to subtract the lowest position to get the value of the lowest point for water.
  /// </summary>
  /// <param name="controller"></param>
  [MeasureTime]
  public static float GetLiquidDepthFromBounds(
    VehicleOnboardController? controller, Character character)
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

    return GetLowestDepthFromVehicle(character, waterHeight,
      controller);
  }

  // ignores other character types, in future might be worth checking for other types too.
  public static void SetIsUnderWaterInVehicle(Character characterInstance,
    ref bool result)
  {
    // if (!result || WaterConfig.IsDisabled) return;
    // if (!WaterZoneUtils.IsAllowedUnderwater(characterInstance)) return;
    //
    // var piecesController = characterInstance.transform.root
    //   .GetComponent<VehiclePiecesController>();
    // if (!(bool)piecesController) return;
    //
    // result = false;
    // VehicleOnboardController.UpdateUnderwaterState(
    //   characterInstance, true);
  }
}