using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Components;

/// <summary>
/// Universal 3D dock point visualizer attachable to any <see cref="VehicleStationComponent"/>
/// or <see cref="VehicleManager"/> (via <see cref="VehicleDockController"/>).
/// Renders pooled, zero-GC <see cref="LineRenderer"/> markers and billboarded 3D text labels for:
/// - Dock Point + forward direction (cyan)
/// - Entry / Exit Point + exit direction (amber)
/// - Dock-to-Entry/Exit connector line
/// - Minimum hull clearance ring around the dock point (green)
/// </summary>
public sealed class VehicleDockPointVisualizer : MonoBehaviour
{
  private const int CircleSegments = 32;
  private const float LineWidth = 0.08f;
  private const float MarkerRadius = 0.6f;
  private const float ArrowLength = 2.0f;
  private const float LabelHeightOffset = 1.15f;

  private static readonly Color DockPointColor = new(0.25f, 0.92f, 1f, 0.95f);
  private static readonly Color EntryExitColor = new(1f, 0.72f, 0.22f, 0.95f);
  private static readonly Color ConnectorColor = new(0.65f, 0.88f, 0.95f, 0.7f);
  private static readonly Color ClearanceColor = new(0.35f, 1f, 0.55f, 0.8f);
  private static readonly Color KeepOutBoxColor = new(1f, 0.35f, 0.25f, 0.9f);
  private static readonly Color AutoDockRingColor = new(0.30f, 0.65f, 1f, 0.85f);
  private static readonly Color AutoDockRearmRingColor = new(1f, 0.68f, 0.18f, 0.72f);

  private static Material? _sharedLineMaterial;

  private VehicleStationComponent? _station;
  private VehicleDockController? _vehicleDock;
  private bool _isVisible;

  private GameObject? _visualRoot;
  private LineRenderer? _dockCrossLine;
  private LineRenderer? _entryCrossLine;
  private LineRenderer? _connectorLine;
  private LineRenderer? _clearanceRingLine;
  private LineRenderer? _keepOutBoxLine;
  private LineRenderer? _autoDockRingLine;
  private LineRenderer? _autoDockRearmRingLine;
  private TextMesh? _dockLabel;
  private TextMesh? _entryExitLabel;
  private TextMesh? _keepOutBoxLabel;
  private TextMesh? _autoDockZoneLabel;
  private TextMesh? _safeDockZoneLabel;

  private int _lastDockYawRounded = int.MinValue;
  private int _lastEntryYawRounded = int.MinValue;
  private string? _lastDockBaseLabel;
  private string? _lastEntryBaseLabel;
  private int _lastAutoDockRadiusTenths = int.MinValue;
  private int _lastAutoDockSafeRadiusTenths = int.MinValue;
  private int _lastSafeDockRadiusTenths = int.MinValue;
  private string? _lastAutoDockBaseLabel;
  private string? _lastSafeDockBaseLabel;
  private Vector3 _lastKeepOutBoxSize = new(-1f, -1f, -1f);
  private string? _lastKeepOutBoxBaseLabel;

  internal System.Func<Camera?>? CameraProvider;

  private readonly Vector3[] _crossBuffer = new Vector3[6];
  private readonly Vector3[] _connectorBuffer = new Vector3[2];
  private readonly Vector3[] _circleBuffer = new Vector3[CircleSegments + 1];
  private readonly Vector3[] _boxBuffer = new Vector3[16];

  public bool IsVisible => _isVisible;
  internal TextMesh? DockPointLabel => _dockLabel;
  internal TextMesh? EntryExitPointLabel => _entryExitLabel;
  internal TextMesh? KeepOutBoxLabel => _keepOutBoxLabel;
  internal TextMesh? AutoDockZoneLabel => _autoDockZoneLabel;
  internal TextMesh? SafeDockZoneLabel => _safeDockZoneLabel;
  internal bool IsClearanceRingVisible => _clearanceRingLine != null && _clearanceRingLine.gameObject.activeSelf;
  internal bool IsKeepOutBoxVisible => _keepOutBoxLine != null && _keepOutBoxLine.gameObject.activeSelf;
  internal bool IsAutoDockRingVisible => _autoDockRingLine != null && _autoDockRingLine.gameObject.activeSelf;
  internal bool IsSafeDockRingVisible => _autoDockRearmRingLine != null && _autoDockRearmRingLine.gameObject.activeSelf;

  public static VehicleDockPointVisualizer EnsureForStation(VehicleStationComponent station)
  {
    var existing = station.GetComponent<VehicleDockPointVisualizer>();
    if (existing != null)
    {
      existing._station = station;
      existing._vehicleDock = null;
      return existing;
    }

    var comp = station.gameObject.AddComponent<VehicleDockPointVisualizer>();
    comp._station = station;
    return comp;
  }

  public static VehicleDockPointVisualizer EnsureForVehicle(VehicleDockController dockController)
  {
    var existing = dockController.GetComponent<VehicleDockPointVisualizer>();
    if (existing != null)
    {
      existing._vehicleDock = dockController;
      existing._station = null;
      return existing;
    }

    var comp = dockController.gameObject.AddComponent<VehicleDockPointVisualizer>();
    comp._vehicleDock = dockController;
    return comp;
  }

  public void SetVisible(bool visible)
  {
    _isVisible = visible;
    if (!visible)
    {
      if (_visualRoot != null)
      {
        _visualRoot.SetActive(false);
      }

      return;
    }

    EnsureLinesCreated();
    if (_visualRoot != null)
    {
      _visualRoot.SetActive(true);
    }

    RefreshVisuals();
  }

  private void LateUpdate()
  {
    if (!_isVisible) return;
    RefreshVisuals();
  }

  private void OnDestroy()
  {
    if (_visualRoot != null)
    {
      Destroy(_visualRoot);
      _visualRoot = null;
    }
  }

  internal void RefreshVisuals()
  {
    if (!_isVisible) return;
    EnsureLinesCreated();
    if (_dockCrossLine == null || _entryCrossLine == null || _connectorLine == null || _clearanceRingLine == null)
    {
      return;
    }

    if (!TryResolveVisualizationGeometry(
          out var dockPos,
          out var dockForward,
          out var entryPos,
          out var entryForward,
          out var minClearance))
    {
      if (_visualRoot != null) _visualRoot.SetActive(false);
      return;
    }

    if (_visualRoot != null && !_visualRoot.activeSelf)
    {
      _visualRoot.SetActive(true);
    }

    WriteCrossAndArrow(_dockCrossLine, dockPos, dockForward);
    WriteCrossAndArrow(_entryCrossLine, entryPos, entryForward);

    _connectorBuffer[0] = dockPos;
    _connectorBuffer[1] = entryPos;
    _connectorLine.positionCount = 2;
    _connectorLine.SetPositions(_connectorBuffer);

    var showVehicleClearanceRing = _station == null;
    if (_clearanceRingLine.gameObject.activeSelf != showVehicleClearanceRing)
    {
      _clearanceRingLine.gameObject.SetActive(showVehicleClearanceRing);
    }

    if (showVehicleClearanceRing)
    {
      WriteHorizontalCircle(_clearanceRingLine, dockPos, Mathf.Max(0.25f, minClearance), 0.1f);
    }

    var cam = CameraProvider != null ? CameraProvider() : Camera.main;
    UpdateKeepOutBoxAndLabel(cam);
    UpdateWorldLabel(
      _dockLabel,
      dockPos,
      dockForward,
      ResolveLabelText(ModTranslations.DockVis_DockPointLabel, "Dock Point"),
      ref _lastDockYawRounded,
      ref _lastDockBaseLabel,
      cam);
    UpdateWorldLabel(
      _entryExitLabel,
      entryPos,
      entryForward,
      ResolveLabelText(ModTranslations.DockVis_EntryExitPointLabel, "Exit Point"),
      ref _lastEntryYawRounded,
      ref _lastEntryBaseLabel,
      cam);

    UpdateAutoDockRingsAndLabel(dockPos, entryPos, cam);
  }

  private void UpdateKeepOutBoxAndLabel(Camera? cam)
  {
    if (_keepOutBoxLine == null || _keepOutBoxLabel == null) return;

    var showBox = _station != null && _station.KeepOutBoxEnabled;
    if (_keepOutBoxLine.gameObject.activeSelf != showBox)
    {
      _keepOutBoxLine.gameObject.SetActive(showBox);
    }

    if (_keepOutBoxLabel.gameObject.activeSelf != showBox)
    {
      _keepOutBoxLabel.gameObject.SetActive(showBox);
    }

    if (!showBox || _station == null) return;

    var boxPose = _station.GetWorldKeepOutBoxPose();
    WriteWireframeBox(_keepOutBoxLine, boxPose.WorldCenter, boxPose.WorldRotation, boxPose.Size);

    var baseLabel = ResolveLabelText(ModTranslations.DockVis_KeepOutBoxLabel, "Keep-Out Box");
    if ((boxPose.Size - _lastKeepOutBoxSize).sqrMagnitude > 1e-4f ||
        !string.Equals(baseLabel, _lastKeepOutBoxBaseLabel, System.StringComparison.Ordinal))
    {
      _lastKeepOutBoxSize = boxPose.Size;
      _lastKeepOutBoxBaseLabel = baseLabel;
      _keepOutBoxLabel.text =
        $"{baseLabel}\n{DockingConfiguratorCore.FormatNumber(boxPose.Size.x)}x{DockingConfiguratorCore.FormatNumber(boxPose.Size.y)}x{DockingConfiguratorCore.FormatNumber(boxPose.Size.z)}m";
    }

    var labelPos = boxPose.WorldCenter + Vector3.up * (boxPose.Size.y * 0.5f + 0.6f);
    var labelTransform = _keepOutBoxLabel.transform;
    labelTransform.position = labelPos;
    if (cam != null)
    {
      var awayFromCam = labelPos - cam.transform.position;
      if (awayFromCam.sqrMagnitude > 1e-6f)
      {
        labelTransform.rotation = Quaternion.LookRotation(awayFromCam.normalized, Vector3.up);
      }
    }
  }

  private void WriteWireframeBox(LineRenderer lr, Vector3 center, Quaternion rotation, Vector3 size)
  {
    var half = size * 0.5f;
    var b0 = center + rotation * new Vector3(-half.x, -half.y, -half.z);
    var b1 = center + rotation * new Vector3(half.x, -half.y, -half.z);
    var b2 = center + rotation * new Vector3(half.x, -half.y, half.z);
    var b3 = center + rotation * new Vector3(-half.x, -half.y, half.z);
    var t0 = center + rotation * new Vector3(-half.x, half.y, -half.z);
    var t1 = center + rotation * new Vector3(half.x, half.y, -half.z);
    var t2 = center + rotation * new Vector3(half.x, half.y, half.z);
    var t3 = center + rotation * new Vector3(-half.x, half.y, half.z);

    // Continuous 16-vertex path tracing all 12 edges of the rectangular box
    _boxBuffer[0] = b0;
    _boxBuffer[1] = b1;
    _boxBuffer[2] = b2;
    _boxBuffer[3] = b3;
    _boxBuffer[4] = b0;
    _boxBuffer[5] = t0;
    _boxBuffer[6] = t1;
    _boxBuffer[7] = t2;
    _boxBuffer[8] = t3;
    _boxBuffer[9] = t0;
    _boxBuffer[10] = t1;
    _boxBuffer[11] = b1;
    _boxBuffer[12] = b2;
    _boxBuffer[13] = t2;
    _boxBuffer[14] = t3;
    _boxBuffer[15] = b3;

    lr.positionCount = _boxBuffer.Length;
    lr.SetPositions(_boxBuffer);
  }

  private void WriteHorizontalCircle(LineRenderer lr, Vector3 center, float radius, float yOffset)
  {
    for (var i = 0; i <= CircleSegments; i++)
    {
      var angle = (i / (float)CircleSegments) * Mathf.PI * 2f;
      _circleBuffer[i] = center + new Vector3(Mathf.Cos(angle) * radius, yOffset, Mathf.Sin(angle) * radius);
    }

    lr.positionCount = _circleBuffer.Length;
    lr.SetPositions(_circleBuffer);
  }

  private void WriteHorizontalArc(
    LineRenderer lr,
    Vector3 center,
    float radius,
    float yOffset,
    float startAngleRadians,
    float endAngleRadians)
  {
    var sweep = endAngleRadians - startAngleRadians;
    for (var i = 0; i <= CircleSegments; i++)
    {
      var angle = startAngleRadians + (i / (float)CircleSegments) * sweep;
      _circleBuffer[i] = center + new Vector3(Mathf.Cos(angle) * radius, yOffset, Mathf.Sin(angle) * radius);
    }

    lr.positionCount = _circleBuffer.Length;
    lr.SetPositions(_circleBuffer);
  }

  private void UpdateAutoDockRingsAndLabel(Vector3 dockPos, Vector3 exitPos, Camera? cam)
  {
    if (_autoDockRingLine == null || _autoDockRearmRingLine == null || _autoDockZoneLabel == null) return;

    var showStationRings = _station != null;
    var showAutoDock = _station != null && _station.AutoDockEnabled;
    if (_autoDockRingLine.gameObject.activeSelf != showAutoDock)
    {
      _autoDockRingLine.gameObject.SetActive(showAutoDock);
    }

    if (_autoDockZoneLabel.gameObject.activeSelf != showAutoDock)
    {
      _autoDockZoneLabel.gameObject.SetActive(showAutoDock);
    }

    if (!showStationRings || _station == null)
    {
      if (_autoDockRearmRingLine.gameObject.activeSelf)
      {
        _autoDockRearmRingLine.gameObject.SetActive(false);
      }

      if (_safeDockZoneLabel != null && _safeDockZoneLabel.gameObject.activeSelf)
      {
        _safeDockZoneLabel.gameObject.SetActive(false);
      }

      return;
    }

    var captureRadius = DockingConfiguratorCore.ClampAutoDockRadiusMeters(_station.AutoDockRadius);
    var safeRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(_station.SafeDockRadius);
    var hasVisibleSafeArc = StationDockAlignmentCore.ComputeClippedExitSafeArc(
      exitPos,
      safeRadius,
      dockPos,
      captureRadius,
      clipAgainstDockCircle: showAutoDock,
      out var arcStart,
      out var arcEnd,
      out var isFullSafeCircle);

    if (_autoDockRearmRingLine.gameObject.activeSelf != hasVisibleSafeArc)
    {
      _autoDockRearmRingLine.gameObject.SetActive(hasVisibleSafeArc);
    }

    if (_safeDockZoneLabel != null && _safeDockZoneLabel.gameObject.activeSelf != hasVisibleSafeArc)
    {
      _safeDockZoneLabel.gameObject.SetActive(hasVisibleSafeArc);
    }

    if (hasVisibleSafeArc)
    {
      if (isFullSafeCircle)
      {
        WriteHorizontalCircle(_autoDockRearmRingLine, exitPos, safeRadius, 0.12f);
      }
      else
      {
        WriteHorizontalArc(_autoDockRearmRingLine, exitPos, safeRadius, 0.12f, arcStart, arcEnd);
      }

      if (_safeDockZoneLabel != null)
      {
        var safeBaseLabel = ResolveLabelText(ModTranslations.DockVis_SafeDockRadiusLabel, "Exit / Safe Radius");
        var safeTenths = Mathf.RoundToInt(safeRadius * 10f);
        if (safeTenths != _lastSafeDockRadiusTenths || !string.Equals(safeBaseLabel, _lastSafeDockBaseLabel, System.StringComparison.Ordinal))
        {
          _lastSafeDockRadiusTenths = safeTenths;
          _lastSafeDockBaseLabel = safeBaseLabel;
          _safeDockZoneLabel.text = $"{safeBaseLabel}\n{DockingConfiguratorCore.FormatNumber(safeRadius)}m";
        }

        float labelAngle;
        if (isFullSafeCircle)
        {
          var exitCamDir = ResolveCameraRingDirection(exitPos, cam);
          labelAngle = Mathf.Atan2(exitCamDir.z, exitCamDir.x);
        }
        else
        {
          labelAngle = (arcStart + arcEnd) * 0.5f;
        }

        var safeLabelPos = exitPos + new Vector3(Mathf.Cos(labelAngle) * safeRadius, LabelHeightOffset, Mathf.Sin(labelAngle) * safeRadius);
        var safeLabelTransform = _safeDockZoneLabel.transform;
        safeLabelTransform.position = safeLabelPos;
        if (cam != null)
        {
          var awayFromCam = safeLabelPos - cam.transform.position;
          if (awayFromCam.sqrMagnitude > 1e-6f)
          {
            safeLabelTransform.rotation = Quaternion.LookRotation(awayFromCam.normalized, Vector3.up);
          }
        }
      }
    }

    if (!showAutoDock) return;

    WriteHorizontalCircle(_autoDockRingLine, dockPos, captureRadius, 0.16f);

    var ringBaseDir = ResolveCameraRingDirection(dockPos, cam);
    var baseLabel = ResolveLabelText(ModTranslations.DockVis_AutoDockZoneLabel, "Auto-Dock Zone");
    var radiusTenths = Mathf.RoundToInt(captureRadius * 10f);
    var safeRadiusTenths = Mathf.RoundToInt(safeRadius * 10f);
    if (radiusTenths != _lastAutoDockRadiusTenths || safeRadiusTenths != _lastAutoDockSafeRadiusTenths || !string.Equals(baseLabel, _lastAutoDockBaseLabel, System.StringComparison.Ordinal))
    {
      _lastAutoDockRadiusTenths = radiusTenths;
      _lastAutoDockSafeRadiusTenths = safeRadiusTenths;
      _lastAutoDockBaseLabel = baseLabel;
      _autoDockZoneLabel.text = $"{baseLabel}\n{DockingConfiguratorCore.FormatNumber(captureRadius)}m (Exit Safe: {DockingConfiguratorCore.FormatNumber(safeRadius)}m)";
    }

    var captureDir = Quaternion.Euler(0f, -15f, 0f) * ringBaseDir;
    var labelPos = dockPos + new Vector3(captureDir.x * captureRadius, LabelHeightOffset, captureDir.z * captureRadius);
    var labelTransform = _autoDockZoneLabel.transform;
    labelTransform.position = labelPos;
    if (cam != null)
    {
      var awayFromCam = labelPos - cam.transform.position;
      if (awayFromCam.sqrMagnitude > 1e-6f)
      {
        labelTransform.rotation = Quaternion.LookRotation(awayFromCam.normalized, Vector3.up);
      }
    }
  }

  private static Vector3 ResolveCameraRingDirection(Vector3 dockPos, Camera? cam)
  {
    if (cam != null)
    {
      var toCam = cam.transform.position - dockPos;
      toCam.y = 0f;
      if (toCam.sqrMagnitude > 1e-4f)
      {
        return toCam.normalized;
      }
    }

    return Vector3.forward;
  }

  internal bool TryResolveVisualizationGeometry(
    out Vector3 dockPosition,
    out Vector3 dockForward,
    out Vector3 entryExitPosition,
    out Vector3 entryExitForward,
    out float minClearanceMeters)
  {
    dockPosition = Vector3.zero;
    dockForward = Vector3.forward;
    entryExitPosition = Vector3.zero;
    entryExitForward = Vector3.forward;
    minClearanceMeters = StationDockConstants.DefaultMinDockClearanceMeters;

    if (_station != null)
    {
      var linkedClamp = VehicleDockClampComponent.FindNearestStationClamp(
        _station.transform.position,
        BepInExConfig.DockingConfig.ClampLinkRadiusMeters);
      DockClampPose? clampPose = linkedClamp != null ? linkedClamp.ToDockClampPose(0) : (DockClampPose?)null;
      var targetPose = StationDockAlignmentCore.ComputeStationTargetPose(
        _station.transform.position,
        _station.transform.rotation,
        _station.DockOffset,
        _station.DockYawOffset,
        clampPose);

      StationDockAlignmentCore.ComputeEntryExitWorldPose(
        targetPose,
        _station.EntryExitOffset,
        _station.ExitYawOffset,
        minClearanceMeters: 0f,
        hullSpinRadiusMeters: 0f,
        out entryExitPosition,
        out var entryExitRot);

      dockPosition = targetPose.WorldPosition;
      dockForward = targetPose.WorldForward;
      entryExitForward = entryExitRot * Vector3.forward;
      minClearanceMeters = 0f;
      return true;
    }

    if (_vehicleDock != null && _vehicleDock.Manager != null)
    {
      var manager = _vehicleDock.Manager;
      var primaryClamp = manager.PiecesController != null ? manager.PiecesController.PrimaryDockClamp : null;
      var anchorPos = primaryClamp != null ? primaryClamp.WorldAttachPosition : manager.transform.position;
      var anchorRot = primaryClamp != null ? primaryClamp.AttachPoint.rotation : manager.transform.rotation;
      var anchorFwd = primaryClamp != null ? primaryClamp.WorldAttachForward : manager.transform.forward;

      var dockPose = new StationDockPose(
        anchorPos,
        anchorRot,
        anchorFwd,
        Vector3.up,
        isStationClamp: primaryClamp != null,
        targetYawDegrees: anchorRot.eulerAngles.y);

      StationDockAlignmentCore.ComputeEntryExitWorldPose(
        dockPose,
        _vehicleDock.EntryExitOffset,
        _vehicleDock.ExitYawOffset,
        _vehicleDock.MinDockClearance,
        hullSpinRadiusMeters: 0f,
        out entryExitPosition,
        out var entryExitRot);

      dockPosition = anchorPos;
      dockForward = anchorFwd;
      entryExitForward = entryExitRot * Vector3.forward;
      minClearanceMeters = _vehicleDock.MinDockClearance;
      return true;
    }

    return false;
  }

  private void WriteCrossAndArrow(LineRenderer lr, Vector3 origin, Vector3 forward)
  {
    var fwd = StationDockAlignmentCore.IsFinite(forward) && forward.sqrMagnitude > 1e-6f
      ? forward.normalized
      : Vector3.forward;
    var right = Vector3.Cross(Vector3.up, fwd);
    if (right.sqrMagnitude <= 1e-6f) right = Vector3.right;
    else right.Normalize();

    _crossBuffer[0] = origin - right * MarkerRadius;
    _crossBuffer[1] = origin + right * MarkerRadius;
    _crossBuffer[2] = origin;
    _crossBuffer[3] = origin + Vector3.up * MarkerRadius;
    _crossBuffer[4] = origin;
    _crossBuffer[5] = origin + fwd * ArrowLength;
    lr.positionCount = 6;
    lr.SetPositions(_crossBuffer);
  }

  private void EnsureLinesCreated()
  {
    if (_visualRoot != null) return;

    _visualRoot = new GameObject("ValheimVehicles_DockPointVisualizer");
    _visualRoot.transform.SetParent(transform, false);

    _dockCrossLine = CreateLine("DockPointMarker", DockPointColor);
    _entryCrossLine = CreateLine("EntryExitMarker", EntryExitColor);
    _connectorLine = CreateLine("DockConnectorLine", ConnectorColor);
    _clearanceRingLine = CreateLine("MinClearanceRing", ClearanceColor);
    _keepOutBoxLine = CreateLine("KeepOutBoxWireframe", KeepOutBoxColor);
    _autoDockRingLine = CreateLine("AutoDockCaptureRing", AutoDockRingColor);
    _autoDockRearmRingLine = CreateLine("AutoDockRearmRing", AutoDockRearmRingColor);
    _dockLabel = CreateWorldLabel("DockPointLabel", DockPointColor);
    _entryExitLabel = CreateWorldLabel("EntryExitPointLabel", EntryExitColor);
    _keepOutBoxLabel = CreateWorldLabel("KeepOutBoxLabel", KeepOutBoxColor);
    _autoDockZoneLabel = CreateWorldLabel("AutoDockZoneLabel", AutoDockRingColor);
    _safeDockZoneLabel = CreateWorldLabel("SafeDockZoneLabel", AutoDockRearmRingColor);
    _keepOutBoxLine.gameObject.SetActive(false);
    _keepOutBoxLabel.gameObject.SetActive(false);
    _autoDockRingLine.gameObject.SetActive(false);
    _autoDockRearmRingLine.gameObject.SetActive(false);
    _autoDockZoneLabel.gameObject.SetActive(false);
    _safeDockZoneLabel.gameObject.SetActive(false);
  }

  private TextMesh CreateWorldLabel(string labelName, Color color)
  {
    var go = new GameObject(labelName);
    go.transform.SetParent(_visualRoot!.transform, false);
    var tm = go.AddComponent<TextMesh>();
    tm.fontSize = 36;
    tm.characterSize = 0.08f;
    tm.anchor = TextAnchor.LowerCenter;
    tm.alignment = TextAlignment.Center;
    tm.fontStyle = FontStyle.Bold;
    tm.color = color;

    var mr = go.GetComponent<MeshRenderer>();
    if (mr != null)
    {
      mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      mr.receiveShadows = false;
    }

    return tm;
  }

  private static void UpdateWorldLabel(
    TextMesh? label,
    Vector3 anchorPos,
    Vector3 forward,
    string baseLabel,
    ref int lastYawRounded,
    ref string? lastBaseLabel,
    Camera? cam)
  {
    if (label == null) return;

    var flatFwd = new Vector3(forward.x, 0f, forward.z);
    var worldYaw = flatFwd.sqrMagnitude > 1e-6f
      ? StationDockAlignmentCore.SafeLookRotation(flatFwd, Vector3.up).eulerAngles.y
      : 0f;
    var normalizedYaw = StationDockAlignmentCore.NormalizeWorldYawDegrees(worldYaw);
    var roundedYaw = Mathf.RoundToInt(normalizedYaw) % 360;

    if (roundedYaw != lastYawRounded || !string.Equals(baseLabel, lastBaseLabel, System.StringComparison.Ordinal))
    {
      lastYawRounded = roundedYaw;
      lastBaseLabel = baseLabel;
      label.text = $"{baseLabel}\n{StationDockAlignmentCore.FormatWorldYawCardinal(normalizedYaw)}";
    }

    var labelTransform = label.transform;
    labelTransform.position = anchorPos + Vector3.up * LabelHeightOffset;
    if (cam != null)
    {
      var awayFromCam = labelTransform.position - cam.transform.position;
      if (awayFromCam.sqrMagnitude > 1e-6f)
      {
        labelTransform.rotation = Quaternion.LookRotation(awayFromCam.normalized, Vector3.up);
      }
    }
  }

  private static string ResolveLabelText(string? localized, string fallback)
  {
    return string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
  }

  private LineRenderer CreateLine(string lineName, Color color)
  {
    var go = new GameObject(lineName);
    go.transform.SetParent(_visualRoot!.transform, false);
    var lr = go.AddComponent<LineRenderer>();
    lr.useWorldSpace = true;
    lr.loop = false;
    lr.startWidth = LineWidth;
    lr.endWidth = LineWidth;
    lr.startColor = color;
    lr.endColor = color;
    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    lr.receiveShadows = false;

    if (_sharedLineMaterial == null)
    {
      var shader = Shader.Find("Sprites/Default");
      if (shader != null)
      {
        _sharedLineMaterial = new Material(shader);
      }
    }

    if (_sharedLineMaterial != null)
    {
      lr.sharedMaterial = _sharedLineMaterial;
    }

    return lr;
  }
}
