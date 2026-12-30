using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Components;

/// <summary>
/// Native VehicleCore dock clamp piece (<c>ValheimVehicles_DockAttachpoint</c>).
/// Supports multi-clamp vehicles, station-side docking clamps, and direct interact dock/release
/// without requiring VehicleTools.
/// </summary>
public class VehicleDockClampComponent : MonoBehaviour, Hoverable, Interactable
{
  private static readonly HashSet<VehicleDockClampComponent> _activeStationClamps = [];
  public static IReadOnlyCollection<VehicleDockClampComponent> ActiveStationClamps => _activeStationClamps;

  private Transform? _cachedAttachPoint;
  private VehiclePiecesController? _parentPiecesController;
  private VehicleStationComponent? _parentStation;
  internal Action<string>? PlayerMessageHandler;

  public VehiclePiecesController? ParentPiecesController => _parentPiecesController;
  public VehicleStationComponent? ParentStation
  {
    get => _parentStation;
    set => _parentStation = value;
  }

  public bool IsAttachedToVehicle => _parentPiecesController != null;

  public Transform AttachPoint
  {
    get
    {
      if (_cachedAttachPoint != null) return _cachedAttachPoint;
      var found = transform.Find("attachpoint");
      _cachedAttachPoint = found != null ? found : transform;
      return _cachedAttachPoint;
    }
  }

  public Vector3 WorldAttachPosition => AttachPoint.position;
  public Quaternion WorldAttachRotation => AttachPoint.rotation;
  public Vector3 WorldAttachForward => AttachPoint.forward;
  public Vector3 WorldAttachUp => AttachPoint.up;

  public Vector3 LocalOffsetFromVehicleRoot
  {
    get
    {
      if (_parentPiecesController != null && _parentPiecesController.Manager != null)
      {
        return _parentPiecesController.Manager.transform.InverseTransformPoint(WorldAttachPosition);
      }

      return Vector3.zero;
    }
  }

  public DockClampPose ToDockClampPose(int clampIndex)
  {
    return new DockClampPose(
      clampIndex,
      WorldAttachPosition,
      WorldAttachRotation,
      WorldAttachForward,
      WorldAttachUp);
  }

  private void Awake()
  {
    var found = transform.Find("attachpoint");
    _cachedAttachPoint = found != null ? found : transform;
  }

  private void OnEnable()
  {
    if (_parentPiecesController == null)
    {
      var pieces = GetComponentInParent<VehiclePiecesController>();
      if (pieces != null)
      {
        BindToVehicle(pieces);
        return;
      }

      _activeStationClamps.Add(this);
    }
  }

  private void OnDisable()
  {
    _activeStationClamps.Remove(this);
  }

  private void OnDestroy()
  {
    _activeStationClamps.Remove(this);
    if (_parentPiecesController != null)
    {
      _parentPiecesController.UnregisterDockClamp(this);
      _parentPiecesController = null;
    }
    _parentStation = null;
  }

  public void BindToVehicle(VehiclePiecesController piecesController)
  {
    if (piecesController == null) return;
    _parentPiecesController = piecesController;
    _parentStation = null;
    _activeStationClamps.Remove(this);
    piecesController.RegisterDockClamp(this);
  }

  public void UnbindFromVehicle(VehiclePiecesController piecesController)
  {
    if (_parentPiecesController == piecesController)
    {
      _parentPiecesController = null;
      if (isActiveAndEnabled)
      {
        _activeStationClamps.Add(this);
      }
    }
  }

  /// <summary>
  /// Finds the nearest active non-vehicle dock clamp within <paramref name="maxRadiusMeters"/>
  /// of <paramref name="stationPosition"/> using zero-allocation squared-distance checks.
  /// </summary>
  public static VehicleDockClampComponent? FindNearestStationClamp(Vector3 stationPosition, float maxRadiusMeters)
  {
    if (_activeStationClamps.Count == 0 || maxRadiusMeters <= 0f || !StationDockAlignmentCore.IsFinite(stationPosition))
    {
      return null;
    }

    var maxSq = maxRadiusMeters * maxRadiusMeters;
    VehicleDockClampComponent? best = null;
    var bestSq = float.PositiveInfinity;

    foreach (var clamp in _activeStationClamps)
    {
      if (clamp == null || !clamp.isActiveAndEnabled || clamp.IsAttachedToVehicle) continue;

      var delta = clamp.WorldAttachPosition - stationPosition;
      var sq = delta.sqrMagnitude;
      if (sq <= maxSq && sq < bestSq)
      {
        bestSq = sq;
        best = clamp;
      }
    }

    return best;
  }

  internal static void ClearActiveStationClampsForTests()
  {
    _activeStationClamps.Clear();
  }

  public string GetHoverName()
  {
    return ResolveText(ModTranslations.DockClamp_Name, "Vehicle Dock Clamp");
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public string GetHoverText()
  {
    var name = GetHoverName();
    if (!IsAttachedToVehicle)
    {
      var stationRole = ResolveText(ModTranslations.DockClamp_StationRole, "Station Dock Alignment Point");
      return $"{name}\n{stationRole}";
    }

    var vehicleRole = ResolveText(ModTranslations.DockClamp_VehicleRole, "Vehicle Alignment Clamp");
    var isDockedOrDocking = IsVehicleDockedOrDocking();
    var actionText = isDockedOrDocking
      ? ResolveText(ModTranslations.DockClamp_InteractRelease, "Release Dock Clamp")
      : ResolveText(ModTranslations.DockClamp_InteractDock, "Dock to Nearest");
    return $"{name}\n{vehicleRole}\n[<color=yellow><b>E</b></color>] {actionText}";
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || !IsAttachedToVehicle || _parentPiecesController == null || _parentPiecesController.Manager == null)
    {
      return false;
    }

    var manager = _parentPiecesController.Manager;
    var dockCtrl = manager.GetOrAddDockController();
    var clampIndex = _parentPiecesController.m_dockClamps.IndexOf(this);
    var ok = dockCtrl.TryDockOrUndockNearest(out var message, clampIndex);
    NotifyPlayer(user, message);
    return ok;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  private bool IsVehicleDockedOrDocking()
  {
    if (_parentPiecesController == null || _parentPiecesController.Manager == null)
    {
      return false;
    }

    var manager = _parentPiecesController.Manager;
    var dockCtrl = manager.DockController;
    return (dockCtrl != null && dockCtrl.IsDockingOrDocked) || manager.VehicleParent != null;
  }

  private void NotifyPlayer(Humanoid? user, string message)
  {
    if (string.IsNullOrWhiteSpace(message)) return;
    if (PlayerMessageHandler != null)
    {
      PlayerMessageHandler(message);
      return;
    }

    if (user is Player player)
    {
      player.Message(MessageHud.MessageType.Center, message);
    }
    else if (Player.m_localPlayer != null)
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.Center, message);
    }
  }

  private static string ResolveText(string? localized, string fallback)
  {
    return string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
  }
}
