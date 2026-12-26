// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Interfaces;

namespace VehicleLand.Services
{
  /// <summary>
  /// Production <see cref="ILandVehicleService"/> registered by <c>VehicleLandPlugin</c>.
  /// </summary>
  public sealed class LandVehicleService : ILandVehicleService
  {
    public static LandVehicleService Instance { get; } = new LandVehicleService();

    public bool IsLandModuleActive => true;

    public ILandVehicleController? AttachOrGetController(GameObject vehicleObject, MonoBehaviour? piecesController)
    {
      if (vehicleObject == null) return null;

      var controller = vehicleObject.GetComponent<VehicleLandMovementController>();
      if (controller == null)
      {
        controller = vehicleObject.AddComponent<VehicleLandMovementController>();
      }

      if (controller != null)
      {
        controller.pieceController = piecesController as BasePiecesController;
        controller.inputTurnForce = 0f;
        controller.inputMovement = 0f;
      }

      return controller;
    }

    public void EnsureFallbackPrefabs(GameObject? treadPrefab, GameObject? wheelPrefab)
    {
      if (MovingTreadComponent.fallbackTreadPrefab == null && treadPrefab != null)
      {
        MovingTreadComponent.fallbackTreadPrefab = treadPrefab;
      }

      if (MovingTreadComponent.fallbackWheelPrefab == null && wheelPrefab != null)
      {
        MovingTreadComponent.fallbackWheelPrefab = wheelPrefab;
      }
    }
  }
}
