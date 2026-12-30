using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.EdgeClimb;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components;

/// <summary>
/// Lightweight fallback <see cref="Hoverable"/> and <see cref="Interactable"/> bound by
/// <c>Player.FindHoverObject</c> only when the local player is swimming, aiming at a vehicle
/// within grab distance, and no higher-priority interaction handler was hit.
/// </summary>
public class VehicleEdgeGrabHoverTarget : MonoBehaviour, Hoverable, Interactable
{
  public const string HoverNameLocalizationKey = "$valheim_vehicles_edge_climb_hover_name";
  public const string GrabPromptTemplate = "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_edge_climb_prompt_grab";

  public VehicleEdgeClimbComponent? OwnerClimbComponent { get; private set; }
  public VehicleManager? TargetVehicle { get; private set; }
  public EdgeClimbSurfaceSample TargetSample { get; private set; }

  public void Configure(
    VehicleEdgeClimbComponent owner,
    VehicleManager vehicle,
    EdgeClimbSurfaceSample sample)
  {
    OwnerClimbComponent = owner;
    TargetVehicle = vehicle;
    TargetSample = sample;
  }

  public void ClearTarget()
  {
    TargetVehicle = null;
    TargetSample = default;
  }

  public string GetHoverName()
  {
    return LocalizationHelper.SafeLocalize(HoverNameLocalizationKey, ModTranslations.EdgeClimb_HoverName);
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    return LocalizationHelper.SafeLocalize(
      GrabPromptTemplate,
      $"[<color=yellow><b>E</b></color>] {ModTranslations.EdgeClimb_PromptGrab}");
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || alt)
    {
      return false;
    }

    var player = user as Player;
    if (player == null || OwnerClimbComponent == null || TargetVehicle == null)
    {
      return false;
    }

    return OwnerClimbComponent.TryStartClimbFromInteract(player, TargetVehicle, TargetSample);
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
}
