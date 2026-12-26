// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod abstraction implemented by <c>VehicleLandMovementController</c> so
  /// <c>VehicleCore</c> controllers stay decoupled from the optional <c>VehicleLand</c> package.
  /// </summary>
  public interface ILandVehicleController
  {
    bool IsVehicleReady { get; }
    bool HasMovingTreads { get; }
    bool IsBraking { get; }
    float InputMovement { get; set; }
    float InputTurnForce { get; set; }
    float MaxNeutralTurnRate { get; set; }
    float MaxMovingTurnRate { get; set; }
    float WheelBottomOffset { get; set; }
    float TreadWidthXScale { get; set; }
    float MaxTreadLength { get; set; }
    float MaxTreadWidth { get; set; }
    Transform? ForwardDirection { get; set; }
    int AccelerationTier { get; }

    void Initialize(Bounds bounds);
    void SetTurnInput(float turnInput);
    void SetBrake(bool isBraking);
    void UpdateAccelerationValues(int accelerationTier, bool isForward);
    void VehicleMovementFixedUpdateOwnerClient();
    void VehicleMovementFixedUpdateAllClients();
    void CollectTreadConvexHullColliders(List<MeshCollider> results);
  }

  /// <summary>
  /// Cross-mod soft-dependency service allowing <c>VehicleCore</c> to attach and configure
  /// land vehicle movement controllers when <c>VehicleLand</c> is installed.
  /// </summary>
  public interface ILandVehicleService
  {
    bool IsLandModuleActive { get; }
    ILandVehicleController? AttachOrGetController(GameObject vehicleObject, MonoBehaviour? piecesController);
    void EnsureFallbackPrefabs(GameObject? treadPrefab, GameObject? wheelPrefab);
  }

  /// <summary>
  /// Default no-op <see cref="ILandVehicleService"/> used when <c>VehicleLand</c> is not installed.
  /// </summary>
  public sealed class NoOpLandVehicleService : ILandVehicleService
  {
    public static NoOpLandVehicleService Instance { get; } = new NoOpLandVehicleService();

    public bool IsLandModuleActive => false;

    public ILandVehicleController? AttachOrGetController(GameObject vehicleObject, MonoBehaviour? piecesController)
    {
      return null;
    }

    public void EnsureFallbackPrefabs(GameObject? treadPrefab, GameObject? wheelPrefab)
    {
    }
  }

  /// <summary>
  /// Static registry for the active <see cref="ILandVehicleService"/> implementation.
  /// </summary>
  public static class LandVehicleServiceRegistry
  {
    private static ILandVehicleService _current = NoOpLandVehicleService.Instance;

    public static ILandVehicleService Current => _current;
    public static bool IsLandModuleActive => _current.IsLandModuleActive;

    public static void Register(ILandVehicleService service)
    {
      _current = service ?? NoOpLandVehicleService.Instance;
    }

    public static void Unregister(ILandVehicleService service)
    {
      if (ReferenceEquals(_current, service))
      {
        _current = NoOpLandVehicleService.Instance;
      }
    }

    public static void Reset()
    {
      _current = NoOpLandVehicleService.Instance;
    }
  }
}
