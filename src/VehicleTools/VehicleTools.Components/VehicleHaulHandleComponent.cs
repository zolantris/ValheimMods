using System;
using UnityEngine;
using ValheimVehicles.Controllers;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Components;

/// <summary>
/// Dedicated, lightweight hauling handle component implementing <see cref="IVehicleHaulAnchor"/>.
/// Unlike <see cref="RopeAnchorComponent"/>, this component is strictly for hand-hauling vehicles
/// and does not support decorative ropes, dock mooring, or ZDO rope connection persistence.
/// </summary>
public class VehicleHaulHandleComponent : MonoBehaviour, Interactable, Hoverable, IVehicleHaulAnchor
{
  internal LineRenderer? m_rope;
  internal ZNetView? m_nview;
  public Transform? m_attachpoint;
  public bool isHauling;

  private static string UseKeyText = string.Empty;
  private static string HaulingStartText = string.Empty;
  private static string HaulingStopText = string.Empty;

  public Transform AnchorTransform => transform;
  public Transform? AttachPoint => m_attachpoint != null ? m_attachpoint : transform;

  public void Awake()
  {
    m_rope = GetComponent<LineRenderer>();
    m_nview = GetComponent<ZNetView>();
    m_attachpoint = transform.Find("attachpoint");

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed = (Action)Delegate.Combine(wnt.m_onDestroyed, new Action(OnHandleDestroyed));
    }

    SetupLocalization();
    Localization.OnLanguageChange += SetupLocalization;
  }

  public void OnDestroy()
  {
    Localization.OnLanguageChange -= SetupLocalization;
    OnHandleDestroyed();
  }

  private void OnHandleDestroyed()
  {
    if (!isHauling)
    {
      return;
    }

    StopHauling();
    var piecesController = GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.MovementController != null)
    {
      piecesController.MovementController.SetHaulingVehicle(null, this, false);
    }
  }

  private static void SetupLocalization()
  {
    if (Localization.instance == null)
    {
      return;
    }

    UseKeyText = Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]");
    HaulingStartText = Localization.instance.Localize(
      $"{UseKeyText} $valheim_vehicles_haul_vehicle_start");
    HaulingStopText = Localization.instance.Localize(
      $"{UseKeyText} $valheim_vehicles_haul_vehicle_stop");
  }

  public string GetHoverName()
  {
    return string.Empty;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    return isHauling ? HaulingStopText : HaulingStartText;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold)
    {
      return false;
    }

    ToggleHaulingVehicle(user);
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public void StopHauling()
  {
    isHauling = false;
    if (m_rope != null)
    {
      m_rope.enabled = false;
    }
  }

  public void ToggleHaulingVehicle(Humanoid? user)
  {
    isHauling = !isHauling;
    if (!isHauling)
    {
      StopHauling();
    }
    else if (m_rope != null)
    {
      m_rope.enabled = true;
    }

    if (user == null)
    {
      return;
    }

    var player = user.GetComponent<Player>();
    if (player == null)
    {
      return;
    }

    var piecesController = GetComponentInParent<VehiclePiecesController>();
    if (piecesController == null || piecesController.MovementController == null)
    {
      return;
    }

    piecesController.MovementController.SetHaulingVehicle(player, this, isHauling);
  }

  public void LateUpdate()
  {
    if (!isHauling || m_rope == null || !m_rope.enabled)
    {
      return;
    }

    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null)
    {
      return;
    }

    var visEquipment = ((Humanoid)localPlayer).m_visEquipment;
    if (visEquipment == null || visEquipment.m_rightHand == null)
    {
      return;
    }

    var attachPosition = m_attachpoint != null ? m_attachpoint.position : transform.position;
    m_rope.SetPosition(0, attachPosition);
    m_rope.SetPosition(1, visEquipment.m_rightHand.transform.position);
  }
}
