// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod soft-dependency service allowing VehicleCore components to integrate with
  /// the optional Cannons package (target tracking, manual controls, steering-wheel HUD,
  /// mechanism firing, and group recalculation) without a hard dependency.
  /// </summary>
  public interface ICannonVehicleService
  {
    bool IsCannonsModuleActive { get; }

    void OnVehicleAwake(GameObject vehiclePiecesObject);
    void OnDetectionModeChanged(GameObject vehiclePiecesObject);
    void AddPlayerToVehicle(GameObject vehiclePiecesObject, Transform playerTransform);
    bool TryFireAllCannonGroups(Component sourceComponent);
    Action? SubscribeSteeringWheelCannonGroup(GameObject vehiclePiecesObject, Action<string> onHoverTextUpdate);
    bool HandleManualCannonControls(GameObject vehiclePiecesObject, Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block);
    void RecalculateCannonGroups(GameObject vehiclePiecesObject);
  }

  /// <summary>
  /// Default no-op <see cref="ICannonVehicleService"/> used when Cannons is not installed.
  /// </summary>
  public sealed class NoOpCannonVehicleService : ICannonVehicleService
  {
    public static NoOpCannonVehicleService Instance { get; } = new NoOpCannonVehicleService();

    public bool IsCannonsModuleActive => false;

    public void OnVehicleAwake(GameObject vehiclePiecesObject)
    {
    }

    public void OnDetectionModeChanged(GameObject vehiclePiecesObject)
    {
    }

    public void AddPlayerToVehicle(GameObject vehiclePiecesObject, Transform playerTransform)
    {
    }

    public bool TryFireAllCannonGroups(Component sourceComponent)
    {
      return false;
    }

    public Action? SubscribeSteeringWheelCannonGroup(GameObject vehiclePiecesObject, Action<string> onHoverTextUpdate)
    {
      return null;
    }

    public bool HandleManualCannonControls(GameObject vehiclePiecesObject, Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block)
    {
      return false;
    }

    public void RecalculateCannonGroups(GameObject vehiclePiecesObject)
    {
    }
  }

  /// <summary>
  /// Static registry for the active <see cref="ICannonVehicleService"/> implementation.
  /// </summary>
  public static class CannonServiceRegistry
  {
    private static ICannonVehicleService _current = NoOpCannonVehicleService.Instance;

    public static ICannonVehicleService Current => _current;
    public static bool IsCannonsModuleActive => _current.IsCannonsModuleActive;

    public static void Register(ICannonVehicleService service)
    {
      _current = service ?? NoOpCannonVehicleService.Instance;
    }

    public static void Unregister(ICannonVehicleService service)
    {
      if (ReferenceEquals(_current, service))
      {
        _current = NoOpCannonVehicleService.Instance;
      }
    }

    public static void Reset()
    {
      _current = NoOpCannonVehicleService.Instance;
    }
  }
}
