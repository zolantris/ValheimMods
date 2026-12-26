// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod soft-dependency service allowing <c>VehicleCore</c> to interact with
  /// water-vehicle pieces (sails, masts, rudders, anchors, boarding ramps, raft recovery)
  /// without a hard dependency on <c>ValheimRAFT</c>.
  /// </summary>
  public interface IRaftVehicleService
  {
    bool IsRaftModuleActive { get; }

    bool IsMastComponent(Component component);
    bool IsSailComponent(Component component);
    bool IsRudderComponent(Component component);
    bool IsBoardingRampComponent(Component component);
    bool IsAnchorMechanismComponent(Component component);
    bool IsSailPrefabName(string? name);

    void OnBoardingRampAdded(Component ramp);
    void InitializeAnchorComponent(Component anchorComponent, MonoBehaviour? movementController);
    int GetAnchorComponentState(Component anchorComponent);
    void ApplyVehicleAnchorState(Component anchorComponent, int anchorState, string stateText);
    string GetAnchorStateText(int anchorState, bool isLandVehicle);
    int GetSafeAnchorState(int rawState);

    float GetCustomSailsArea(GameObject vehiclePiecesObject);
    bool TryUpdateSailParent(Component netView);
    Transform? GetMastRotationTransform(GameObject obj);
    int CountSails(GameObject vehiclePiecesObject);
    int DeleteAllSails(GameObject vehiclePiecesObject, System.Action<Component>? claimAndDestroy);
    string GetTieredSailAreaText(int tier);

    void SyncHudAnchorValues();
    void SyncSailSettings(bool allowCollisions, int renderQueue, bool refreshExisting);
    bool TryCaptureSailZdoData(GameObject piecePrefabInstance, out object? sailData);
    bool TryApplySailZdoData(GameObject piecePrefabInstance, object? sailData);
    void RecoverRaftWithoutDryRun(string commandName);
    void UpdateMastVisual(Component mastComponent, bool allowBaseGameSailRotation, bool isWindSync, Quaternion windRotation, float fixedDeltaTime, float vanillaSailPosition, Vector3 sailScale);
    void UpdateRudderPivot(Component rudderComponent, float targetYawDegrees);
  }

  /// <summary>
  /// Default no-op <see cref="IRaftVehicleService"/> used when <c>ValheimRAFT</c> is not installed.
  /// </summary>
  public sealed class NoOpRaftVehicleService : IRaftVehicleService
  {
    public static NoOpRaftVehicleService Instance { get; } = new NoOpRaftVehicleService();

    public bool IsRaftModuleActive => false;
    public bool IsMastComponent(Component component) => false;
    public bool IsSailComponent(Component component) => false;
    public bool IsRudderComponent(Component component) => false;
    public bool IsBoardingRampComponent(Component component) => false;
    public bool IsAnchorMechanismComponent(Component component) => false;
    public bool IsSailPrefabName(string? name) => false;
    public void OnBoardingRampAdded(Component ramp) { }
    public void InitializeAnchorComponent(Component anchorComponent, MonoBehaviour? movementController) { }
    public int GetAnchorComponentState(Component anchorComponent) => 0;
    public void ApplyVehicleAnchorState(Component anchorComponent, int anchorState, string stateText) { }
    public string GetAnchorStateText(int anchorState, bool isLandVehicle) => string.Empty;
    public int GetSafeAnchorState(int rawState) => rawState;
    public float GetCustomSailsArea(GameObject vehiclePiecesObject) => 0f;
    public bool TryUpdateSailParent(Component netView) => false;
    public Transform? GetMastRotationTransform(GameObject obj) => null;
    public int CountSails(GameObject vehiclePiecesObject) => 0;
    public int DeleteAllSails(GameObject vehiclePiecesObject, System.Action<Component>? claimAndDestroy) => 0;
    public string GetTieredSailAreaText(int tier) => string.Empty;
    public void SyncHudAnchorValues() { }
    public void SyncSailSettings(bool allowCollisions, int renderQueue, bool refreshExisting) { }

    public bool TryCaptureSailZdoData(GameObject piecePrefabInstance, out object? sailData)
    {
      sailData = null;
      return false;
    }

    public bool TryApplySailZdoData(GameObject piecePrefabInstance, object? sailData) => false;
    public void RecoverRaftWithoutDryRun(string commandName) { }
    public void UpdateMastVisual(Component mastComponent, bool allowBaseGameSailRotation, bool isWindSync, Quaternion windRotation, float fixedDeltaTime, float vanillaSailPosition, Vector3 sailScale) { }
    public void UpdateRudderPivot(Component rudderComponent, float targetYawDegrees) { }
  }

  /// <summary>
  /// Static registry for the active <see cref="IRaftVehicleService"/> implementation.
  /// </summary>
  public static class RaftServiceRegistry
  {
    private static IRaftVehicleService _current = NoOpRaftVehicleService.Instance;

    public static IRaftVehicleService Current => _current;
    public static bool IsRaftModuleActive => _current.IsRaftModuleActive;

    public static void Register(IRaftVehicleService service)
    {
      _current = service ?? NoOpRaftVehicleService.Instance;
    }

    public static void Unregister(IRaftVehicleService service)
    {
      if (ReferenceEquals(_current, service))
      {
        _current = NoOpRaftVehicleService.Instance;
      }
    }

    public static void Reset()
    {
      _current = NoOpRaftVehicleService.Instance;
    }
  }
}
