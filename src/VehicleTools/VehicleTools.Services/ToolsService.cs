using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools.Services;

/// <summary>
/// Production <see cref="IToolsService"/> implementation backing VehicleCore's soft-dependency
/// hooks for player harnesses, dock anchors, rope ladders, and rope serialization.
/// </summary>
public sealed class ToolsService : IToolsService
{
  public static ToolsService Instance { get; } = new();

  public bool IsToolsModuleActive => true;

  public bool ShouldSuppressFallDamage(object? player)
  {
    return player is Player p && HarnessMechanismComponent.ShouldSuppressFallDamage(p);
  }

  public void AddDockPoint(Component? childDockAnchor, Component? parentDockAnchor)
  {
    if (childDockAnchor is RopeAnchorComponent child && parentDockAnchor is RopeAnchorComponent parent)
    {
      child.AddDockPoint(parent);
    }
  }

  public void RemoveAllRopes(Component? dockAnchor)
  {
    if (dockAnchor is RopeAnchorComponent anchor)
    {
      anchor.RemoveAllRopes();
    }
  }

  public bool IsDockAnchor(Component? component, out Component? dockAnchor)
  {
    if (component is RopeAnchorComponent ropeAnchor && ropeAnchor.IsDockAnchor())
    {
      dockAnchor = ropeAnchor;
      return true;
    }

    dockAnchor = null;
    return false;
  }

  public bool TryRegisterLadder(Component? component, object piecesController)
  {
    if (component is RopeLadderComponent ladder && piecesController is VehiclePiecesController vpc)
    {
      ladder.vehiclePiecesController = vpc;
      return true;
    }

    return false;
  }

  public bool TryUnregisterLadder(Component? component, object piecesController)
  {
    if (component is RopeLadderComponent ladder)
    {
      ladder.vehiclePiecesController = null;
      return true;
    }

    return false;
  }

  public bool IsLadderGameObject(GameObject? go)
  {
    return go != null && go.GetComponent<RopeLadderComponent>() != null;
  }

  public bool TryRedirectDraggedRopeHover(ref GameObject? hover)
  {
    RopeAnchorComponent.m_draggingRopeTo = null;
    if (hover != null && RopeAnchorComponent.m_draggingRopeFrom != null)
    {
      RopeAnchorComponent.m_draggingRopeTo = hover;
      hover = RopeAnchorComponent.m_draggingRopeFrom.gameObject;
      return true;
    }

    return false;
  }

  public bool TryStepOffLadder(Transform? attachPointParent, object? player)
  {
    if (attachPointParent == null || player is not Player p) return false;
    var ladder = attachPointParent.GetComponent<RopeLadderComponent>();
    if (ladder == null) return false;
    ladder.OnStepOffLadder(p);
    return true;
  }

  public bool TryMoveOnLadder(Transform? attachPointParent, object? player, float moveZ)
  {
    if (attachPointParent == null || player is not Player p) return false;
    var ladder = attachPointParent.GetComponent<RopeLadderComponent>();
    if (ladder == null) return false;
    ladder.MoveOnLadder(p, moveZ);
    return true;
  }

  public bool TryCapturePieceRopeTargets(GameObject? pieceGo, out List<(int TargetId, byte AttachmentIndex)>? targets)
  {
    targets = null;
    if (pieceGo == null) return false;
    var ropeAnchor = pieceGo.GetComponent<RopeAnchorComponent>();
    if (ropeAnchor == null) return false;

    var raw = ropeAnchor.GetSerializedRopeTargets();
    if (raw == null || raw.Count == 0) return false;

    targets = new List<(int TargetId, byte AttachmentIndex)>(raw.Count);
    for (var i = 0; i < raw.Count; i++)
    {
      targets.Add((raw[i].Id, raw[i].Index));
    }

    return true;
  }

  public bool TryCaptureRopeAnchor(GameObject? pieceGo, out Component? ropeAnchor)
  {
    ropeAnchor = null;
    if (pieceGo == null) return false;
    var anchor = pieceGo.GetComponent<RopeAnchorComponent>();
    if (anchor == null) return false;
    ropeAnchor = anchor;
    return true;
  }

  public void ApplySerializedRopes(Component? ropeAnchor, IReadOnlyList<(int TargetId, byte AttachmentIndex)> targets)
  {
    if (ropeAnchor is not RopeAnchorComponent anchor || targets == null || targets.Count == 0) return;

    var converted = new List<RopeAttachmentTarget>(targets.Count);
    for (var i = 0; i < targets.Count; i++)
    {
      converted.Add(new RopeAttachmentTarget(targets[i].TargetId, targets[i].AttachmentIndex));
    }

    anchor.ApplySerializedRopes(converted);
  }

  public bool TryGetDockAttachPoint(Component? dockAnchor, out Transform? attachPoint)
  {
    if (dockAnchor is RopeAnchorComponent anchor && anchor.m_attachpoint != null)
    {
      attachPoint = anchor.m_attachpoint;
      return true;
    }

    attachPoint = dockAnchor != null ? dockAnchor.transform : null;
    return attachPoint != null;
  }
}
