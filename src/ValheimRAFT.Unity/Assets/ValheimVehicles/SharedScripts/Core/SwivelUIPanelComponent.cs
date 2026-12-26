// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using System.Diagnostics.CodeAnalysis;
using JetBrains.Annotations;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.SharedScripts.Helpers;
using Zolantris.ModUtils;

#endregion

namespace ValheimVehicles.SharedScripts.UI
{
  public class SwivelUIPanelComponent : SingletonBehaviour<SwivelUIPanelComponent>
  {
    public static int MinTargetOffset = -50;
    public static int MaxTargetOffset = 50;

    public static bool ShouldDestroyOnNewTarget = true;

    [Header("UI Settings")]
    [SerializeField] public float MaxUIWidth = 700f;
    public GameObject hingeAxisRow;
    public Transform layoutParent;
    public GameObject maxXRow;
    public GameObject maxYRow;
    public GameObject maxZRow;
    public GameObject startRotXRow;
    public GameObject startRotYRow;
    public GameObject startRotZRow;
    public GameObject startPosXRow;
    public GameObject startPosYRow;
    public GameObject startPosZRow;
    public bool IsEditing;

    internal SwivelCustomConfig _currentPanelConfig = new();

    internal SwivelComponent? _currentSwivel;
    private float _debounceThreshold = 0.2f; // 200ms debounce

    private bool _hasCreatedUI;

    private float _lastPanelUpdateTime = -999f;
    private TextMeshProUGUI _saveStatus;

    internal TMP_Dropdown modeDropdown;
    internal TMP_Dropdown motionStateDropdown;
    internal TMP_Dropdown triggerDropdown;
    internal TMP_Dropdown stationDockedStateDropdown;
    internal TMP_Dropdown loopModeDropdown;
    internal TMP_Dropdown loopDelayModeDropdown;
    internal GameObject maxLoopsRow;
    internal GameObject loopDelaySecondsRow;

    internal GameObject movementLerpRow;
    internal GameObject movementSectionLabel;
    internal GameObject panelRoot;
    internal GameObject rotationSectionLabel;
    internal GameObject targetDistanceXRow;
    internal GameObject targetDistanceYRow;
    internal GameObject targetDistanceZRow;
    public SwivelUISharedStyles viewStyles = new();

    public SwivelComponent? CurrentSwivel
    {
      get => _currentSwivel;
      set => _currentSwivel = value;
    }

    // for integrations
    [UsedImplicitly]
    public virtual void BindTo(SwivelComponent target, bool isToggle = false)
    {
      if (ShouldDestroyOnNewTarget)
      {
        if (CurrentSwivel != null && CurrentSwivel != target)
        {
          Destroy(panelRoot);
          _hasCreatedUI = false;
        }
      }

      CurrentSwivel = target;
      if (CurrentSwivel == null)
      {
        return;
      }

      _currentPanelConfig = new SwivelCustomConfig();
      _currentPanelConfig.ApplyFrom(target);

      if (!_hasCreatedUI || maxXRow == null || maxYRow == null || maxZRow == null || targetDistanceXRow == null || targetDistanceYRow == null || targetDistanceZRow == null)
      {
        isToggle = false;
        CreateUI();
      }

      modeDropdown.SetValueWithoutNotify((int)_currentPanelConfig.Mode);
      motionStateDropdown.SetValueWithoutNotify((int)_currentPanelConfig.MotionState);
      if (triggerDropdown != null) triggerDropdown.SetValueWithoutNotify((int)_currentPanelConfig.ActivationTrigger);
      if (stationDockedStateDropdown != null) stationDockedStateDropdown.SetValueWithoutNotify((int)_currentPanelConfig.StationDockedState);
      if (loopModeDropdown != null) loopModeDropdown.SetValueWithoutNotify((int)_currentPanelConfig.LoopMode);
      if (loopDelayModeDropdown != null) loopDelayModeDropdown.SetValueWithoutNotify((int)_currentPanelConfig.LoopDelayMode);
      if (maxLoopsRow != null) maxLoopsRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(_currentPanelConfig.MaxLoops);
      if (loopDelaySecondsRow != null) loopDelaySecondsRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(_currentPanelConfig.LoopDelaySeconds);

      var startRot = _currentPanelConfig.StartEuler;
      if (startRotXRow != null) startRotXRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startRot.x);
      if (startRotYRow != null) startRotYRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startRot.y);
      if (startRotZRow != null) startRotZRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startRot.z);

      var startPos = _currentPanelConfig.StartPosition;
      if (startPosXRow != null) startPosXRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startPos.x);
      if (startPosYRow != null) startPosYRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startPos.y);
      if (startPosZRow != null) startPosZRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(startPos.z);

      var max = _currentPanelConfig.MaxEuler;

      maxXRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(max.x);
      maxYRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(max.y);
      maxZRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(max.z);

      var offset = _currentPanelConfig.MovementOffset;
      targetDistanceXRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(offset.x);
      targetDistanceYRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(offset.y);
      targetDistanceZRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(offset.z);

      movementLerpRow.GetComponentInChildren<Slider>(true).SetValueWithoutNotify(_currentPanelConfig.InterpolationSpeed);

      RefreshUI();
      if (!isToggle)
      {
        Show();
      }
      else
      {
        Toggle();
      }
    }

    public void Toggle()
    {
      if (panelRoot == null) return;
      if (!panelRoot.activeSelf)
      {
        Show();
        return;
      }
      Hide();
    }

    public void Show()
    {
      if (panelRoot == null) CreateUI();
      panelRoot.gameObject.SetActive(true);
    }

    public void Hide()
    {
      if (panelRoot != null) panelRoot.gameObject.SetActive(false);
    }

    public virtual GameObject CreateUIRoot()
    {
      var rootUI = SwivelUIHelpers.CreateUICanvas("SwivelUICanvas", transform);
      return rootUI.gameObject;
    }

    /// <summary>
    /// Override this to persist configuration or perform updates.
    /// </summary>
    protected virtual void OnPanelSave()
    {
      // Example: SaveConfig(swivel);
      Debug.Log("SwivelUIPanelComponent.OnPanelUpdate triggered.");
    }

    /// <summary>
    /// Call this method whenever UI changes that might require persistence.
    /// </summary>
    public virtual void UnsetSavedState()
    {
      IsEditing = true;
      if (_saveStatus) _saveStatus.text = SwivelUIPanelStrings.Save;
    }
    public virtual void SetSavedState()
    {
      IsEditing = false;
      if (_saveStatus) _saveStatus.text = SwivelUIPanelStrings.Saved;
    }
    // public virtual void RequestSaveDebounced()
    // {
    //   if (_saveStatus != null) _saveStatus.text = SwivelUIPanelStrings.Saved;
    //   if (Time.time - _lastPanelUpdateTime >= _debounceThreshold)
    //   {
    //     _lastPanelUpdateTime = Time.time;
    //     OnPanelUpdate();
    //     if (_saveStatus != null) _saveStatus.text = SwivelUIPanelStrings.Save;
    //   }
    // }

    private void CreateUI()
    {
      panelRoot = CreateUIRoot();

      // var rootViewPort = SwivelUIHelpers.CreateViewport(panelRoot.transform, viewStyles, false, true);
      // var viewPortRT = rootViewPort.GetComponent<RectTransform>();
      // viewPortRT.pivot = new Vector2(0f, 1f);
      // viewPortRT.anchorMin= new Vector2(0f, 0f);
      // viewPortRT.anchorMax = new Vector2(1f, 1f);
      //
      // var rootViewPortLayout = viewPortRT.gameObject.AddComponent<LayoutElement>();
      // rootViewPortLayout.flexibleHeight = 800f;
      // rootViewPortLayout.flexibleWidth = 800f;
      // rootViewPortLayout.minWidth = 500f;
      // rootViewPortLayout.minHeight = 300f;
      // rootViewPortLayout.preferredHeight = 500f;

      // var maxWidth = Mathf.Clamp(Screen.width * 0.3f, viewStyles.minWidth, viewStyles.maxWidth);
      // var maxWidth = Mathf.Min(800f, Screen.width);
      // var maxHeight = Mathf.Min(viewStyles.maxHeight, Screen.height);
      //
      // viewPortRT.sizeDelta = new Vector2(maxWidth, maxHeight);
      // viewPortRT.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, maxHeight);
      // viewPortRT.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, maxWidth);

      // var rootContent = SwivelUIHelpers.CreateContent("Content", panelRoot.transform, viewStyles, new Vector2(0f, 1f), new Vector2(0f, 1f));
      var scrollGo = SwivelUIHelpers.CreateScrollView(panelRoot.transform, viewStyles, out var scrollRect);
      var scrollViewport = SwivelUIHelpers.CreateViewport(scrollGo.transform, viewStyles, true);
      var scrollViewContent = SwivelUIHelpers.CreateContent("Content", scrollViewport.transform, viewStyles, null, null);
      layoutParent = scrollViewContent.transform;
      scrollRect.content = scrollViewContent.GetComponent<RectTransform>();

      var layout = scrollRect.gameObject.AddComponent<LayoutElement>();
      layout.flexibleHeight = 800f;
      layout.flexibleWidth = 800f;
      layout.minWidth = 500f;
      layout.minHeight = 300f;
      layout.preferredHeight = 500f;

      SwivelUIHelpers.AddRowWithButton(layoutParent, viewStyles, SwivelUIPanelStrings.SwivelConfig, "X", 48f, 48f, out _, Hide);
      modeDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.SwivelMode,
        EnumDisplay.GetSwivelModeNames(),
        EnumDisplay.GetSwivelModeNames()[(int)_currentPanelConfig.Mode],
        i =>
        {
          _currentPanelConfig.Mode = (SwivelMode)i;
          RefreshUI();
          UnsetSavedState();
        });

      motionStateDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.MotionState,
        EnumDisplay.GetMotionStateNames(),
        EnumDisplay.GetMotionStateNames()[(int)_currentPanelConfig.MotionState],
        i =>
        {
          _currentPanelConfig.MotionState = (MotionState)i;
          UnsetSavedState();
        });

      movementLerpRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.InterpolationSpeed, 1f, 100f, _currentPanelConfig.InterpolationSpeed, v =>
      {
        _currentPanelConfig.InterpolationSpeed = Mathf.Clamp(v, 1, 100f);
        UnsetSavedState();
      });

      triggerDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.ActivationTrigger,
        new[] { SwivelUIPanelStrings.TriggerManual, SwivelUIPanelStrings.TriggerVehicleStation },
        _currentPanelConfig.ActivationTrigger == SwivelActivationTrigger.VehicleStationDock
          ? SwivelUIPanelStrings.TriggerVehicleStation
          : SwivelUIPanelStrings.TriggerManual,
        i =>
        {
          _currentPanelConfig.ActivationTrigger = (SwivelActivationTrigger)i;
          RefreshUI();
          UnsetSavedState();
        });

      stationDockedStateDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.StationDockCondition,
        new[] { SwivelUIPanelStrings.StationDockedAtTarget, SwivelUIPanelStrings.StationDockedAtStart },
        _currentPanelConfig.StationDockedState == SwivelStationDockedState.AtStart
          ? SwivelUIPanelStrings.StationDockedAtStart
          : SwivelUIPanelStrings.StationDockedAtTarget,
        i =>
        {
          _currentPanelConfig.StationDockedState = (SwivelStationDockedState)i;
          UnsetSavedState();
        });

      loopModeDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.LoopSettings,
        new[] { SwivelUIPanelStrings.LoopModeOff, SwivelUIPanelStrings.LoopModeInfinite, SwivelUIPanelStrings.LoopModeMaxLoops },
        _currentPanelConfig.LoopMode switch
        {
          SwivelLoopMode.Infinite => SwivelUIPanelStrings.LoopModeInfinite,
          SwivelLoopMode.MaxLoops => SwivelUIPanelStrings.LoopModeMaxLoops,
          _ => SwivelUIPanelStrings.LoopModeOff
        },
        i =>
        {
          _currentPanelConfig.LoopMode = (SwivelLoopMode)i;
          RefreshUI();
          UnsetSavedState();
        });

      maxLoopsRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.MaxLoops, SwivelLoopCore.MinMaxLoops, SwivelLoopCore.MaxMaxLoops, _currentPanelConfig.MaxLoops, v =>
      {
        _currentPanelConfig.MaxLoops = SwivelLoopCore.NormalizeMaxLoops(Mathf.RoundToInt(v));
        UnsetSavedState();
      });

      loopDelayModeDropdown = SwivelUIHelpers.AddDropdownRow(
        layoutParent,
        viewStyles,
        SwivelUIPanelStrings.LoopDelayMode,
        new[] { SwivelUIPanelStrings.LoopDelayInstant, SwivelUIPanelStrings.LoopDelayDelayed },
        _currentPanelConfig.LoopDelayMode == SwivelLoopDelayMode.Delayed
          ? SwivelUIPanelStrings.LoopDelayDelayed
          : SwivelUIPanelStrings.LoopDelayInstant,
        i =>
        {
          _currentPanelConfig.LoopDelayMode = (SwivelLoopDelayMode)i;
          RefreshUI();
          UnsetSavedState();
        });

      loopDelaySecondsRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.LoopDelaySeconds, 0.5f, SwivelLoopCore.MaxDelaySeconds, _currentPanelConfig.LoopDelaySeconds, v =>
      {
        _currentPanelConfig.LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(v);
        UnsetSavedState();
      });

      rotationSectionLabel = SwivelUIHelpers.AddSectionLabel(layoutParent, viewStyles, SwivelUIPanelStrings.RotationSettings);

      startRotXRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartXRotation, -180f, 180f, _currentPanelConfig.StartEuler.x, v =>
      {
        var e = _currentPanelConfig.StartEuler;
        e.x = v;
        _currentPanelConfig.StartEuler = e;
        UnsetSavedState();
      });

      startRotYRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartYRotation, -180f, 180f, _currentPanelConfig.StartEuler.y, v =>
      {
        var e = _currentPanelConfig.StartEuler;
        e.y = v;
        _currentPanelConfig.StartEuler = e;
        UnsetSavedState();
      });

      startRotZRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartZRotation, -180f, 180f, _currentPanelConfig.StartEuler.z, v =>
      {
        var e = _currentPanelConfig.StartEuler;
        e.z = v;
        _currentPanelConfig.StartEuler = e;
        UnsetSavedState();
      });

      hingeAxisRow = SwivelUIHelpers.AddMultiToggleRow(layoutParent, viewStyles, SwivelUIPanelStrings.HingeAxes,
        new[] { "X", "Y", "Z" },
        new[]
        {
          _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.X),
          _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.Y),
          _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.Z)
        },
        selected =>
        {
          var axis = HingeAxis.None;
          if (selected[0]) axis |= HingeAxis.X;
          if (selected[1]) axis |= HingeAxis.Y;
          if (selected[2]) axis |= HingeAxis.Z;
          _currentPanelConfig.HingeAxes = axis;
          UnsetSavedState();
        });

      maxXRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.MaxXAngle, 0f, 360f, _currentPanelConfig.MaxEuler.x, v =>
      {
        var e = _currentPanelConfig.MaxEuler;
        e.x = v;
        _currentPanelConfig.MaxEuler = e;
        UnsetSavedState();
      });

      maxYRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.MaxYAngle, 0f, 360f, _currentPanelConfig.MaxEuler.y, v =>
      {
        var e = _currentPanelConfig.MaxEuler;
        e.y = v;
        _currentPanelConfig.MaxEuler = e;
        UnsetSavedState();
      });

      maxZRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.MaxZAngle, 0f, 360f, _currentPanelConfig.MaxEuler.z, v =>
      {
        var e = _currentPanelConfig.MaxEuler;
        e.z = v;
        _currentPanelConfig.MaxEuler = e;
        UnsetSavedState();
      });

      movementSectionLabel = SwivelUIHelpers.AddSectionLabel(layoutParent, viewStyles, SwivelUIPanelStrings.MovementSettings);

      startPosXRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartXPosition, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.StartPosition.x, v =>
      {
        var p = _currentPanelConfig.StartPosition;
        p.x = v;
        _currentPanelConfig.StartPosition = p;
        UnsetSavedState();
      });

      startPosYRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartYPosition, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.StartPosition.y, v =>
      {
        var p = _currentPanelConfig.StartPosition;
        p.y = v;
        _currentPanelConfig.StartPosition = p;
        UnsetSavedState();
      });

      startPosZRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.StartZPosition, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.StartPosition.z, v =>
      {
        var p = _currentPanelConfig.StartPosition;
        p.z = v;
        _currentPanelConfig.StartPosition = p;
        UnsetSavedState();
      });

      targetDistanceXRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.TargetXOffset, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.MovementOffset.x, v =>
      {
        var o = _currentPanelConfig.MovementOffset;
        o.x = v;
        _currentPanelConfig.MovementOffset = o;
        UnsetSavedState();
      });

      targetDistanceYRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.TargetYOffset, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.MovementOffset.y, v =>
      {
        var o = _currentPanelConfig.MovementOffset;
        o.y = v;
        _currentPanelConfig.MovementOffset = o;
        UnsetSavedState();
      });

      targetDistanceZRow = SwivelUIHelpers.AddSliderRow(layoutParent, viewStyles, SwivelUIPanelStrings.TargetZOffset, MinTargetOffset, MaxTargetOffset, _currentPanelConfig.MovementOffset.z, v =>
      {
        var o = _currentPanelConfig.MovementOffset;
        o.z = v;
        _currentPanelConfig.MovementOffset = o;
        UnsetSavedState();
      });

      SwivelUIHelpers.AddRowWithButton(layoutParent, viewStyles, null, SwivelUIPanelStrings.Save, 96f, 48f, out _saveStatus, () =>
      {
        OnPanelSave();
        SetSavedState();
      });

      _hasCreatedUI = true;
    }

    /// <summary>
    /// Only show swivel ui values if there is one found.
    /// </summary>
    internal void RefreshUI()
    {
      var isRotating = CurrentSwivel && SwivelPoseCore.UsesRotate(_currentPanelConfig.Mode);
      var isMoving = CurrentSwivel && SwivelPoseCore.UsesMove(_currentPanelConfig.Mode);
      var isWindTarget = _currentPanelConfig.Mode == SwivelMode.TargetWind;
      var showTriggerAndLoop = CurrentSwivel && SwivelPoseCore.SupportsMotion(_currentPanelConfig.Mode);
      var showStartPose = CurrentSwivel && _currentPanelConfig.Mode != SwivelMode.None;

      motionStateDropdown.gameObject.SetActive(!isWindTarget);
      if (triggerDropdown != null) triggerDropdown.transform.parent.gameObject.SetActive(showTriggerAndLoop);
      if (stationDockedStateDropdown != null)
        stationDockedStateDropdown.transform.parent.gameObject.SetActive(
          showTriggerAndLoop && _currentPanelConfig.ActivationTrigger == SwivelActivationTrigger.VehicleStationDock);
      if (loopModeDropdown != null) loopModeDropdown.transform.parent.gameObject.SetActive(showTriggerAndLoop);
      if (maxLoopsRow != null)
        maxLoopsRow.SetActive(showTriggerAndLoop && _currentPanelConfig.LoopMode == SwivelLoopMode.MaxLoops);
      if (loopDelayModeDropdown != null)
        loopDelayModeDropdown.transform.parent.gameObject.SetActive(
          showTriggerAndLoop && _currentPanelConfig.LoopMode != SwivelLoopMode.None);
      if (loopDelaySecondsRow != null)
        loopDelaySecondsRow.SetActive(
          showTriggerAndLoop &&
          _currentPanelConfig.LoopMode != SwivelLoopMode.None &&
          _currentPanelConfig.LoopDelayMode == SwivelLoopDelayMode.Delayed);

      rotationSectionLabel.SetActive(showStartPose);
      if (startRotXRow != null) startRotXRow.SetActive(showStartPose);
      if (startRotYRow != null) startRotYRow.SetActive(showStartPose);
      if (startRotZRow != null) startRotZRow.SetActive(showStartPose);
      hingeAxisRow.SetActive(isRotating);

      maxYRow.SetActive(isRotating || isWindTarget);

      maxXRow.SetActive(isRotating);
      maxZRow.SetActive(isRotating);

      movementSectionLabel.SetActive(showStartPose);
      if (startPosXRow != null) startPosXRow.SetActive(showStartPose);
      if (startPosYRow != null) startPosYRow.SetActive(showStartPose);
      if (startPosZRow != null) startPosZRow.SetActive(showStartPose);
      targetDistanceXRow.SetActive(isMoving);
      targetDistanceYRow.SetActive(isMoving);
      targetDistanceZRow.SetActive(isMoving);
    }

    private string[] EnumNames<T>() where T : Enum
    {
      return Enum.GetNames(typeof(T));
    }
  }

  [Serializable]
  [SuppressMessage("ReSharper", "ConvertToConstant.Global")]
  public static class SwivelUIPanelStrings
  {
    public static string Saved => ModTranslations.Swivel_Saved ?? "Saved";
    public static string Save => ModTranslations.Swivel_Save ?? "Save";
    public static string SwivelConfig => ModTranslations.Swivel_Config ?? "Swivel Config";
    public static string SwivelMode => ModTranslations.Swivel_Mode ?? "Swivel Mode";
    public static string MotionState => ModTranslations.Swivel_MotionState ?? "Motion State";
    public static string InterpolationSpeed => ModTranslations.Swivel_InterpolationSpeed ?? "Interpolation Speed";

    public static string RotationSettings => ModTranslations.Swivel_RotationSettings ?? "Rotation Settings";
    public static string HingeAxes => ModTranslations.Swivel_HingeAxes ?? "Hinge Axes";
    public static string MaxXAngle => ModTranslations.Swivel_MaxXAngle ?? "Max X Angle";
    public static string MaxYAngle => ModTranslations.Swivel_MaxYAngle ?? "Max Y Angle";
    public static string MaxZAngle => ModTranslations.Swivel_MaxZAngle ?? "Max Z Angle";

    public static string MovementSettings => ModTranslations.Swivel_MovementSettings ?? "Movement Settings";
    public static string TargetXOffset => ModTranslations.Swivel_TargetXOffset ?? "Target X Offset";
    public static string TargetYOffset => ModTranslations.Swivel_TargetYOffset ?? "Target Y Offset";
    public static string TargetZOffset => ModTranslations.Swivel_TargetZOffset ?? "Target Z Offset";
    public static string StartXPosition => ModTranslations.Swivel_StartXPosition ?? "Start X Position";
    public static string StartYPosition => ModTranslations.Swivel_StartYPosition ?? "Start Y Position";
    public static string StartZPosition => ModTranslations.Swivel_StartZPosition ?? "Start Z Position";
    public static string StartXRotation => ModTranslations.Swivel_StartXRotation ?? "Start X Rotation";
    public static string StartYRotation => ModTranslations.Swivel_StartYRotation ?? "Start Y Rotation";
    public static string StartZRotation => ModTranslations.Swivel_StartZRotation ?? "Start Z Rotation";
    public static string ActivationTrigger => ModTranslations.Swivel_ActivationTrigger ?? "Activation Trigger";
    public static string TriggerManual => ModTranslations.Swivel_TriggerManual ?? "Manual";
    public static string TriggerVehicleStation => ModTranslations.Swivel_TriggerVehicleStation ?? "Vehicle Station";
    public static string StationDockCondition => ModTranslations.Swivel_StationDockCondition ?? "Dock Condition";
    public static string StationDockedAtTarget => ModTranslations.Swivel_StationDockedAtTarget ?? "Docked = Target (Exit = Start)";
    public static string StationDockedAtStart => ModTranslations.Swivel_StationDockedAtStart ?? "Docked = Start (Exit = Target)";
    public static string LoopSettings => ModTranslations.Swivel_LoopSettings ?? "Loop Settings";
    public static string LoopModeOff => ModTranslations.Swivel_LoopModeOff ?? "Off";
    public static string LoopModeInfinite => ModTranslations.Swivel_LoopModeInfinite ?? "Infinite";
    public static string LoopModeMaxLoops => ModTranslations.Swivel_LoopModeMaxLoops ?? "Max Loops";
    public static string MaxLoops => ModTranslations.Swivel_MaxLoops ?? "Max Loops";
    public static string LoopDelayMode => ModTranslations.Swivel_LoopDelayMode ?? "Loop Turnaround";
    public static string LoopDelayInstant => ModTranslations.Swivel_LoopDelayInstant ?? "Instant";
    public static string LoopDelayDelayed => ModTranslations.Swivel_LoopDelayDelayed ?? "Delayed";
    public static string LoopDelaySeconds => ModTranslations.Swivel_LoopDelaySeconds ?? "Loop Delay";

    public static string SwivelMode_None => ModTranslations.SwivelMode_None ?? "None";
    public static string SwivelMode_Rotate => ModTranslations.SwivelMode_Rotate ?? "Rotate";
    public static string SwivelMode_Move => ModTranslations.SwivelMode_Move ?? "Move";
    public static string SwivelMode_RotateAndMove => ModTranslations.SwivelMode_RotateAndMove ?? "Rotate & Move";
    public static string SwivelMode_TargetEnemy => ModTranslations.SwivelMode_TargetEnemy ?? "Target Enemy";
    public static string SwivelMode_TargetWind => ModTranslations.SwivelMode_TargetWind ?? "Target Wind";
  }

}