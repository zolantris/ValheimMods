using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Components;

/// <summary>
/// Placeable 2x2 eraser that deletes any standalone or vehicle-attached WaterZoneController
/// intersecting its bounds on placement, then immediately destroys itself.
/// </summary>
public class WaterMaskEraserComponent : DelayedSelfDeletingComponent
{
  private static readonly List<WaterZoneController> EraseCandidates = new();

  protected override void OnPlaced()
  {
    delayTimeInSeconds = 0f;

    if (m_nview == null || !m_nview.IsValid() || !m_nview.IsOwner())
    {
      return;
    }

    var eraserBounds = new Bounds(transform.position, transform.lossyScale);
    EraseCandidates.Clear();

    foreach (var zone in WaterZoneController.Instances.Values)
    {
      if (zone == null) continue;
      var zoneBounds = zone.collider != null
        ? zone.collider.bounds
        : new Bounds(zone.GetWorldCenter(), zone.transform.lossyScale);
      if (eraserBounds.Intersects(zoneBounds))
      {
        EraseCandidates.Add(zone);
      }
    }

    for (var i = 0; i < EraseCandidates.Count; i++)
    {
      var zone = EraseCandidates[i];
      if (zone == null) continue;
      zone.DeleteWaterMask(out _);
    }

    EraseCandidates.Clear();
  }
}
