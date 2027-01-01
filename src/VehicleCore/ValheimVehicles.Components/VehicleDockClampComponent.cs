using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Components;

/// <summary>
/// Unified native VehicleCore dock tie-off piece (<c>ValheimVehicles_DockAttachpoint</c>,
/// using <c>dock_tie_off.prefab</c>).
/// Supports multi-clamp vehicle docking, station-side docking alignment, cleat wrap-point
/// rope visuals (<c>wrap_point_left</c>, <c>wrap_point_right</c>, <c>wrap_point_front</c>,
/// <c>wrap_point_back</c>), and hand-hauling via <c>Shift + E</c> / controller <c>Run + USE</c>.
/// </summary>
public class VehicleDockClampComponent : MonoBehaviour, Hoverable, Interactable, IVehicleHaulAnchor
{
  private static readonly HashSet<VehicleDockClampComponent> _activeStationClamps = [];
  public static IReadOnlyCollection<VehicleDockClampComponent> ActiveStationClamps => _activeStationClamps;
  internal static VehicleDockClampComponent? ActiveLocalHaulClamp { get; private set; }
  internal const float HaulRopeHoverRadiusMeters = 0.35f;

  private Transform? _cachedAttachPoint;
  private Transform? _wrapPointLeft;
  private Transform? _wrapPointRight;
  private Transform? _wrapPointFront;
  private Transform? _wrapPointBack;
  private bool _wrapPointsResolved;

  private VehiclePiecesController? _parentPiecesController;
  private VehicleStationComponent? _parentStation;
  private readonly Vector3[] _haulRopeBuffer = new Vector3[DockTieOffRopeCore.HaulWrapVertexCount];

  internal LineRenderer? m_haulRope;
  internal bool isHauling;
  internal Vector3 LastHaulRopeStart;
  internal Vector3 LastHaulRopeEnd;
  internal Action<string>? PlayerMessageHandler;
  internal Func<bool>? RunModifierProvider;
  internal Func<bool>? GamepadActiveProvider;

  public VehiclePiecesController? ParentPiecesController => _parentPiecesController;
  public VehicleStationComponent? ParentStation
  {
    get => _parentStation;
    set => _parentStation = value;
  }

  public bool IsAttachedToVehicle => _parentPiecesController != null;
  public bool IsHauling => isHauling;

  public Transform AnchorTransform => transform;

  public Transform AttachPoint
  {
    get
    {
      if (_cachedAttachPoint != null) return _cachedAttachPoint;
      ResolveWrapPoints();
      if (_wrapPointFront != null)
      {
        _cachedAttachPoint = _wrapPointFront;
        return _cachedAttachPoint;
      }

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

  public bool TryGetWrapPoints(out CleatWrapPoints wrapPoints)
  {
    ResolveWrapPoints();
    if (_wrapPointLeft != null && _wrapPointRight != null && _wrapPointFront != null && _wrapPointBack != null)
    {
      wrapPoints = new CleatWrapPoints(
        _wrapPointLeft.position,
        _wrapPointRight.position,
        _wrapPointFront.position,
        _wrapPointBack.position);
      return wrapPoints.IsValid;
    }

    wrapPoints = default;
    return false;
  }

  /// <summary>
  /// Resolves the facing connection point (<c>wrap_point_front</c> or <c>wrap_point_back</c>)
  /// closest to <paramref name="targetWorldPosition"/>, falling back to <see cref="AttachPoint"/>.
  /// </summary>
  public Vector3 ResolveConnectionPoint(Vector3 targetWorldPosition)
  {
    if (TryGetWrapPoints(out var wrapPoints) &&
        DockTieOffRopeCore.SelectExitAndOpposite(wrapPoints, targetWorldPosition, out var exitPoint, out _))
    {
      return exitPoint;
    }

    return WorldAttachPosition;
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

  private void ResolveWrapPoints()
  {
    if (_wrapPointsResolved) return;
    _wrapPointsResolved = true;

    _wrapPointLeft = transform.Find(DockTieOffRopeCore.WrapPointLeftName);
    _wrapPointRight = transform.Find(DockTieOffRopeCore.WrapPointRightName);
    _wrapPointFront = transform.Find(DockTieOffRopeCore.WrapPointFrontName);
    _wrapPointBack = transform.Find(DockTieOffRopeCore.WrapPointBackName);
  }

  private void Awake()
  {
    ResolveWrapPoints();
    if (_wrapPointFront != null)
    {
      _cachedAttachPoint = _wrapPointFront;
    }
    else
    {
      var found = transform.Find("attachpoint");
      _cachedAttachPoint = found != null ? found : transform;
    }

    if (m_haulRope == null)
    {
      m_haulRope = GetComponent<LineRenderer>();
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed = (Action)Delegate.Combine(wnt.m_onDestroyed, new Action(OnTieOffDestroyed));
    }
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
    OnTieOffDestroyed();
  }

  private void OnDestroy()
  {
    _activeStationClamps.Remove(this);
    OnTieOffDestroyed();
    if (_parentPiecesController != null)
    {
      _parentPiecesController.UnregisterDockClamp(this);
      _parentPiecesController = null;
    }
    _parentStation = null;
  }

  private void OnTieOffDestroyed()
  {
    if (!isHauling) return;

    StopHauling();
    var piecesController = _parentPiecesController != null
      ? _parentPiecesController
      : GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.MovementController != null)
    {
      piecesController.MovementController.SetHaulingVehicle(null, this, false);
    }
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
      OnTieOffDestroyed();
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
    ActiveLocalHaulClamp = null;
  }

  /// <summary>
  /// Redirects player hover to the active hauling tie-off clamp when the player is hauling:
  /// - If the player is looking at any world object (matching <c>RopeAnchorComponent</c>), redirects hover so pressing E/USE releases hauling without aiming at the small cleat.
  /// - If <paramref name="hover"/> is null (e.g. aiming over open water or sky), checks if the camera ray aims near the active hauling rope segment and redirects hover to the tie-off clamp.
  /// </summary>
  public static bool TryRedirectActiveHaulHover(
    Vector3 eyePos,
    Vector3 rayDir,
    float maxInteractDistance,
    ref GameObject? hover)
  {
    var active = ActiveLocalHaulClamp;
    if (active == null || !active.isHauling || !active.isActiveAndEnabled)
    {
      if (active != null && (!active.isHauling || !active.isActiveAndEnabled))
      {
        ActiveLocalHaulClamp = null;
      }

      return false;
    }

    if (hover != null)
    {
      hover = active.gameObject;
      return true;
    }

    var ropeLength = Vector3.Distance(active.LastHaulRopeStart, active.LastHaulRopeEnd);
    var maxRayDist = Mathf.Max(maxInteractDistance, ropeLength + 1f);
    if (DockTieOffRopeCore.IsRayNearSegment(
          eyePos,
          rayDir,
          active.LastHaulRopeStart,
          active.LastHaulRopeEnd,
          maxRayDist,
          HaulRopeHoverRadiusMeters))
    {
      hover = active.gameObject;
      return true;
    }

    return false;
  }

  public string GetHoverName()
  {
    return ResolveText(ModTranslations.DockClamp_Name, "Vehicle Dock Tie-Off");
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

    var vehicleRole = ResolveText(ModTranslations.DockClamp_VehicleRole, "Vehicle Dock & Haul Tie-Off");
    var primaryKey = ResolvePrimaryKeyLabel();

    if (isHauling)
    {
      var stopHaulText = ResolveText(ModTranslations.DockClamp_InteractHaulStop, "Stop Hauling Vehicle");
      return $"{name}\n{vehicleRole}\n{primaryKey} {stopHaulText}";
    }

    var isDockedOrDocking = IsVehicleDockedOrDocking();
    var dockActionText = isDockedOrDocking
      ? ResolveText(ModTranslations.DockClamp_InteractRelease, "Release Dock Clamp")
      : ResolveText(ModTranslations.DockClamp_InteractDock, "Dock to Nearest");

    if (isDockedOrDocking)
    {
      return $"{name}\n{vehicleRole}\n{primaryKey} {dockActionText}";
    }

    var haulKey = ResolveHaulModifierKeyLabel();
    if (IsVehicleAnchored())
    {
      var anchoredHaulText = ResolveText(
        ModTranslations.DockClamp_HaulUnavailableAnchored,
        "Haul unavailable (Anchored)");
      return $"{name}\n{vehicleRole}\n{primaryKey} {dockActionText}\n<color=grey>{anchoredHaulText}</color>";
    }

    var startHaulText = ResolveText(ModTranslations.DockClamp_InteractHaulStart, "Haul Vehicle");
    return $"{name}\n{vehicleRole}\n{primaryKey} {dockActionText}\n{haulKey} {startHaulText}";
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || !IsAttachedToVehicle || _parentPiecesController == null || _parentPiecesController.Manager == null)
    {
      return false;
    }

    // Pressing E (USE) or Shift+E (Run+USE) while hauling stops hauling cleanly.
    if (isHauling)
    {
      ToggleHaulingVehicle(user, forceStop: true);
      return true;
    }

    var isHaulModifier = alt || IsControllerRunHeld();
    if (isHaulModifier)
    {
      if (IsVehicleDockedOrDocking())
      {
        NotifyPlayer(user, ResolveText(
          ModTranslations.DockClamp_CannotHaulDocked,
          "Cannot haul while vehicle is docked."));
        return false;
      }

      if (IsVehicleAnchored())
      {
        NotifyPlayer(user, ResolveText(
          ModTranslations.DockClamp_CannotHaulAnchored,
          "Cannot haul while vehicle is anchored."));
        return false;
      }

      return ToggleHaulingVehicle(user, forceStop: false);
    }

    var manager = _parentPiecesController.Manager;
    var dockCtrl = manager.GetOrAddDockController();
    var clampIndex = _parentPiecesController.m_dockClamps.IndexOf(this);
    var ok = dockCtrl.TryDockOrUndockNearest(out var message, clampIndex, stationsOnly: true);
    NotifyPlayer(user, message);
    return ok;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public void StopHauling()
  {
    isHauling = false;
    if (ReferenceEquals(ActiveLocalHaulClamp, this))
    {
      ActiveLocalHaulClamp = null;
    }
    if (m_haulRope != null)
    {
      m_haulRope.enabled = false;
    }
  }

  internal bool ToggleHaulingVehicle(Humanoid? user, bool forceStop)
  {
    if (forceStop || isHauling)
    {
      StopHauling();
      if (_parentPiecesController != null && _parentPiecesController.MovementController != null)
      {
        _parentPiecesController.MovementController.SetHaulingVehicle(null, this, false);
      }

      return true;
    }

    if (IsVehicleDockedOrDocking() || IsVehicleAnchored())
    {
      StopHauling();
      return false;
    }

    var movementController = _parentPiecesController != null ? _parentPiecesController.MovementController : null;
    var player = user != null ? user.GetComponent<Player>() : null;
    if (player == null || movementController == null)
    {
      return false;
    }

    isHauling = true;
    ActiveLocalHaulClamp = this;
    var initialTarget = ResolvePlayerHandOrPosition(player);
    LastHaulRopeStart = ResolveConnectionPoint(initialTarget);
    LastHaulRopeEnd = initialTarget;
    if (m_haulRope != null)
    {
      m_haulRope.enabled = true;
    }

    movementController.SetHaulingVehicle(player, this, true);
    if (!movementController.isPlayerHaulingVehicle)
    {
      StopHauling();
      return false;
    }

    return true;
  }

  private static Vector3 ResolvePlayerHandOrPosition(Player player)
  {
    var visEquipment = ((Humanoid)player).m_visEquipment;
    if (visEquipment != null && visEquipment.m_rightHand != null)
    {
      return visEquipment.m_rightHand.transform.position;
    }

    return player.transform != null ? player.transform.position : Vector3.zero;
  }

  public void LateUpdate()
  {
    if (!isHauling || m_haulRope == null || !m_haulRope.enabled)
    {
      return;
    }

    if (IsVehicleDockedOrDocking() || IsVehicleAnchored())
    {
      ToggleHaulingVehicle(null, forceStop: true);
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

    var targetPosition = visEquipment.m_rightHand.transform.position;
    var hasWrap = TryGetWrapPoints(out var wrapPoints);
    var count = DockTieOffRopeCore.BuildHaulRopePoints(
      wrapPoints,
      hasWrap,
      WorldAttachPosition,
      targetPosition,
      _haulRopeBuffer);

    if (count < 2)
    {
      return;
    }

    LastHaulRopeStart = _haulRopeBuffer[count - 2];
    LastHaulRopeEnd = _haulRopeBuffer[count - 1];

    m_haulRope.positionCount = count;
    for (var i = 0; i < count; i++)
    {
      m_haulRope.SetPosition(i, _haulRopeBuffer[i]);
    }
  }

  private bool IsControllerRunHeld()
  {
    if (RunModifierProvider != null)
    {
      return RunModifierProvider();
    }

    return ZInput.instance != null && ZInput.GetButton("JoyRun");
  }

  private bool IsGamepadActive()
  {
    if (GamepadActiveProvider != null)
    {
      return GamepadActiveProvider();
    }

    return ZInput.instance != null && ZInput.IsGamepadActive();
  }

  private string ResolvePrimaryKeyLabel()
  {
    if (IsGamepadActive())
    {
      return "[<color=yellow><b>USE</b></color>]";
    }

    return !string.IsNullOrWhiteSpace(ModTranslations.SharedKeys_InteractPrimary)
      ? ModTranslations.SharedKeys_InteractPrimary
      : "[<color=yellow><b>E</b></color>]";
  }

  private string ResolveHaulModifierKeyLabel()
  {
    if (IsGamepadActive())
    {
      return "[<color=yellow><b>Run + USE</b></color>]";
    }

    return !string.IsNullOrWhiteSpace(ModTranslations.SharedKeys_InteractAlt)
      ? ModTranslations.SharedKeys_InteractAlt
      : "[<color=yellow><b>Shift + E</b></color>]";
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

  private bool IsVehicleAnchored()
  {
    if (_parentPiecesController == null || _parentPiecesController.MovementController == null)
    {
      return false;
    }

    return _parentPiecesController.MovementController.isAnchored;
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
