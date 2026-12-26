using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Attributes;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Core vehicle onboarding, collision restoration, and raycast helpers.
/// Underwater liquid/depth/swim logic lives in <c>VehicleUnderwater.Helpers.UnderwaterZoneUtils</c>.
/// </summary>
public static class WaterZoneUtils
{
  internal static float PlayerOffset = 0f;

  public static Dictionary<Character, List<ContactPoint>> CharacterExcludedContactPoints = new();

  public static void IgnoreColliderIfAttachedAndOnVehicle(Character character, Collision collision)
  {
    if (collision.contactCount < 1) return;
    if (!character.IsAttached() || !character.transform.root.name.StartsWith(PrefabNames.VehiclePiecesContainer))
    {
      return;
    }

    var firstContactPoint = collision.contacts[0];
    if (!CharacterExcludedContactPoints.ContainsKey(character))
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
    if (!CharacterExcludedContactPoints.TryGetValue(character, out var contactPoints)) return;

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

  public static bool IsAllowedUnderwater(Character character)
  {
    return character != null && WaterZoneServiceRegistry.Current.IsAllowedUnderwater(character);
  }

  private static bool IsInVehicleShipBounds(Character character)
  {
    if (character == null) return false;
    if (character.transform.root == null) return false;
    return character.transform.root.GetComponent<VehiclePiecesController>() != null;
  }

  public static bool IsOnboard(Character character, out WaterZoneCharacterData? waterZoneData)
  {
    waterZoneData = null;
    if (character == null) return false;
    var isAllowedUnderwater = IsAllowedUnderwater(character);
    if (!isAllowedUnderwater)
    {
      return IsInVehicleShipBounds(character);
    }

    waterZoneData = VehicleOnboardController.GetOnboardCharacterData(character);
    var isCharacterOnboard = waterZoneData != null;
    var isCharacterStandingOnVehicle = HasShipUnderneath(character, out var shipUnderneath);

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

  [GameCacheValue("IsOnboard", 1f)]
  public static bool IsOnboard(Character character) => IsOnboard(character, out _);

  [GameCacheValue(intervalInSeconds: 2f)]
  public static bool IsWithinHull(Character character)
  {
    return HasShipUnderneath(character) && HasShipToLeft(character) && HasShipToRight(character);
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipToRight(Character character)
  {
    return HasShipInDirection(character.transform.position, character.transform.TransformDirection(Vector3.right), out _);
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipToLeft(Character character)
  {
    return HasShipInDirection(character.transform.position, character.transform.TransformDirection(Vector3.left), out _);
  }

  [GameCacheValue(intervalInSeconds: 0.5f)]
  public static bool HasShipUnderneath(Character character)
  {
    return HasShipInDirection(character.transform.position, character.transform.TransformDirection(Vector3.down), out _);
  }

  public static bool HasShipUnderneath(Character character, out VehiclePiecesController? controller)
  {
    return HasShipInDirection(character.transform.position, character.transform.TransformDirection(Vector3.down), out controller);
  }

  public static bool IsCharacterTheLocalPlayer(Character character)
  {
    if (Player.m_localPlayer == null) return false;
    return character.GetZDOID() == Player.m_localPlayer.GetZDOID();
  }

  [MeasureTime]
  public static bool HasShipInDirection(Vector3 position, Vector3 direction, out VehiclePiecesController? piecesController)
  {
    piecesController = null;
    var results = new RaycastHit[5];
    var size = Physics.RaycastNonAlloc(position, direction, results, 5f, LayerMask.GetMask("piece"));

    for (var i = 0; i < size; i++)
    {
      var controller = results[i].transform.root.GetComponent<VehiclePiecesController>();
      if (controller != null)
      {
        piecesController = controller;
        return true;
      }
    }

    return false;
  }
}
