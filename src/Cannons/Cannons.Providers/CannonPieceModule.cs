// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Components;

namespace Cannons.Providers
{
  /// <summary>
  /// Vehicle piece lifecycle module registering cannons and target controls with a vehicle's
  /// <see cref="TargetController"/> when placed on or removed from a vehicle.
  /// </summary>
  public sealed class CannonPieceModule : IVehiclePieceModule
  {
    public const string Id = "cannons";
    public string ModuleId => Id;

    public void OnPieceAdded(Piece piece, ZNetView? netView)
    {
      if (netView == null) return;
      var piecesController = netView.GetComponentInParent<VehiclePiecesController>();
      if (piecesController == null) return;

      var targetController = piecesController.GetComponent<TargetController>();
      if (targetController == null)
      {
        targetController = piecesController.gameObject.AddComponent<TargetController>();
        targetController.targetingMode = TargetController.TargetingMode.DefendPlayer;
        targetController.autoFire = true;
      }

      var components = netView.GetComponents<Component>();
      if (components == null || components.Length == 0) return;

      for (var i = 0; i < components.Length; i++)
      {
        var component = components[i];
        if (component == null) continue;

        switch (component)
        {
          case TargetControlsInteractive prefabTargetControls:
            prefabTargetControls.targetController = targetController;
            break;
          case TargetController prefabTargetController:
            if (prefabTargetController != targetController)
            {
              Object.Destroy(prefabTargetController);
            }
            break;
          case CannonController cannonController:
            targetController.AddCannon(cannonController);
            if (piecesController.Manager != null)
            {
              cannonController.AddIgnoredTransforms(new[] { piecesController.transform, piecesController.Manager.transform });
            }
            else
            {
              cannonController.AddIgnoredTransforms(new[] { piecesController.transform });
            }
            break;
        }
      }
    }

    public void OnPieceRemoved(Piece piece, ZNetView? netView)
    {
      if (netView == null) return;
      var piecesController = netView.GetComponentInParent<VehiclePiecesController>();
      if (piecesController == null) return;

      var targetController = piecesController.GetComponent<TargetController>();
      if (targetController == null) return;

      var components = netView.GetComponents<Component>();
      if (components == null || components.Length == 0) return;

      for (var i = 0; i < components.Length; i++)
      {
        if (components[i] is CannonController cannonController)
        {
          targetController.RemoveCannon(cannonController);
        }
      }
    }

    public void OnVehicleBoundsRecalculated(Bounds bounds)
    {
    }

    public void OnVehicleDestroyed()
    {
    }
  }
}
