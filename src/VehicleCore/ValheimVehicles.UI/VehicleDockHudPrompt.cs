using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.UI;

/// <summary>
/// On-screen HUD popup prompt indicating when a nearby Vehicle Station or Vehicle dock is available
/// (or when the current vehicle is aligning/docked) and handling customizable keyboard/gamepad docking hotkeys.
/// </summary>
public class VehicleDockHudPrompt : MonoBehaviour
{
  public const string PromptObjectName = "ValheimVehicles_StationDockHudPrompt";
  public const float DefaultPollIntervalSeconds = 0.25f;

  private static readonly Color AvailableBgColor = new(0.08f, 0.14f, 0.10f, 0.86f);
  private static readonly Color WarningBgColor = new(0.18f, 0.12f, 0.06f, 0.86f);
  private static readonly Color DockedBgColor = new(0.08f, 0.12f, 0.18f, 0.86f);

  private static VehicleDockHudPrompt? _instance;
  public static VehicleDockHudPrompt? Instance => _instance;

  private GameObject? _promptContainer;
  private Image? _backgroundImage;
  private Text? _promptText;
  private float _nextPollTime;
  private StationDockHudQueryResult? _lastQuery;
  private VehicleManager? _lastVehicle;
  private string _lastDisplayedText = string.Empty;

  // Thin integration hooks for headless NUnity tests.
  internal Func<VehicleManager?>? LocalPlayerVehicleProvider;
  internal Func<bool>? IsPilotingProvider;
  internal Func<bool>? IsUiBlockingProvider;
  internal Func<bool>? IsGamepadActiveProvider;
  internal Func<KeyCode, bool>? KeyDownProvider;
  internal Func<KeyCode, bool>? KeyHeldProvider;
  internal Func<string, bool>? ButtonDownProvider;
  internal Func<string, bool>? ButtonHeldProvider;
  internal Func<string?>? ValheimJumpKeyLabelProvider;
  internal Func<float>? TimeProvider;

  public bool IsPromptVisible => _promptContainer != null && _promptContainer.activeSelf;
  public string DisplayedText => _lastDisplayedText;
  public StationDockHudQueryResult? LastQuery => _lastQuery;

  public static VehicleDockHudPrompt? AttachToHud(Hud? hud)
  {
    if (hud == null) return null;
    var parent = hud.m_rootObject != null ? hud.m_rootObject.transform : hud.transform;
    if (parent == null) return null;

    var existing = parent.Find(PromptObjectName);
    if (existing != null)
    {
      var existingComp = existing.GetComponent<VehicleDockHudPrompt>();
      if (existingComp != null)
      {
        _instance = existingComp;
        return existingComp;
      }
    }

    var go = new GameObject(PromptObjectName, typeof(RectTransform));
    go.transform.SetParent(parent, false);
    var prompt = go.AddComponent<VehicleDockHudPrompt>();
    prompt.BuildVisuals();
    _instance = prompt;
    return prompt;
  }

  private void Awake()
  {
    _instance = this;
    BuildVisuals();
  }

  private void OnDestroy()
  {
    if (_instance == this)
    {
      _instance = null;
    }
  }

  internal void BuildVisuals()
  {
    if (_promptContainer != null) return;

    var rt = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
    rt.anchorMin = new Vector2(0.5f, 0f);
    rt.anchorMax = new Vector2(0.5f, 0f);
    rt.pivot = new Vector2(0.5f, 0f);
    rt.anchoredPosition = new Vector2(0f, 170f);
    rt.sizeDelta = new Vector2(540f, 44f);

    _promptContainer = new GameObject("DockPromptPanel", typeof(RectTransform), typeof(Image));
    _promptContainer.transform.SetParent(transform, false);
    var panelRt = (RectTransform)_promptContainer.transform;
    panelRt.anchorMin = Vector2.zero;
    panelRt.anchorMax = Vector2.one;
    panelRt.offsetMin = Vector2.zero;
    panelRt.offsetMax = Vector2.zero;

    _backgroundImage = _promptContainer.GetComponent<Image>();
    _backgroundImage.color = AvailableBgColor;
    _backgroundImage.raycastTarget = false;

    var textGo = new GameObject("DockPromptText", typeof(RectTransform), typeof(Text));
    textGo.transform.SetParent(_promptContainer.transform, false);
    var textRt = (RectTransform)textGo.transform;
    textRt.anchorMin = Vector2.zero;
    textRt.anchorMax = Vector2.one;
    textRt.offsetMin = new Vector2(12f, 4f);
    textRt.offsetMax = new Vector2(-12f, -4f);

    _promptText = textGo.GetComponent<Text>();
    _promptText.alignment = TextAnchor.MiddleCenter;
    _promptText.fontSize = 18;
    _promptText.color = Color.white;
    _promptText.raycastTarget = false;
    if (GUIManager.Instance != null && GUIManager.Instance.AveriaSerif != null)
    {
      _promptText.font = GUIManager.Instance.AveriaSerif;
    }

    _promptContainer.SetActive(false);
  }

  private void Update()
  {
    Tick(forcePoll: false);
  }

  public void Tick(bool forcePoll = false)
  {
    var now = TimeProvider != null ? TimeProvider() : Time.unscaledTime;
    var vehicle = ResolveLocalPlayerVehicle();
    var vehicleChanged = !ReferenceEquals(vehicle, _lastVehicle);

    if (forcePoll || vehicleChanged || now >= _nextPollTime)
    {
      _nextPollTime = now + DefaultPollIntervalSeconds;
      _lastVehicle = vehicle;
      RefreshPromptState(vehicle);
    }

    TryProcessHotkey(vehicle);
  }

  internal void RefreshPromptState(VehicleManager? vehicle)
  {
    if (!DockingConfig.IsStationDockingEnabled || vehicle == null)
    {
      _lastQuery = null;
      SetPromptVisual(string.Empty, StationDockAvailability.OutOfRange);
      return;
    }

    var dockCtrl = vehicle.GetOrAddDockController();
    var candidates = dockCtrl.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var clampCount = vehicle.PiecesController != null ? vehicle.PiecesController.m_dockClamps.Count : 0;

    _lastQuery = StationDockQueryCore.EvaluateHudAvailability(
      isDockingEnabled: DockingConfig.IsStationDockingEnabled,
      isOnValidVehicle: true,
      isRailVehicle: vehicle.IsRailVehicle,
      currentPhase: dockCtrl.CurrentPhase,
      dockedTargetName: dockCtrl.ActiveTargetDisplayName,
      hasParentDockedChildren: dockCtrl.HasDockedChildren,
      dockedChildCount: dockCtrl.GetDockedChildCount(),
      requireDockClampOnVehicle: DockingConfig.IsDockClampRequiredOnVehicle,
      vehicleHasDockClamp: clampCount > 0,
      candidates: candidates);

    if (!DockingConfig.IsStationDockHudPromptVisible)
    {
      SetPromptVisual(string.Empty, StationDockAvailability.OutOfRange);
      return;
    }

    var isPiloting = ResolveIsPiloting();
    if (!isPiloting && !DockingConfig.IsDockHotkeyAllowedWhileOnboard &&
        _lastQuery.Availability != StationDockAvailability.Docked &&
        _lastQuery.Availability != StationDockAvailability.Rotating &&
        _lastQuery.Availability != StationDockAvailability.Translating)
    {
      SetPromptVisual(string.Empty, StationDockAvailability.OutOfRange);
      return;
    }

    var badge = BuildActiveKeyBadge();
    var text = StationDockQueryCore.FormatHudPromptText(
      _lastQuery,
      badge,
      ModTranslations.DockHud_DockAtFormat,
      ModTranslations.DockHud_AligningFormat,
      ModTranslations.DockHud_DockingFormat,
      ModTranslations.DockHud_DockedUndockFormat,
      ModTranslations.DockHud_MissingClampFormat,
      ModTranslations.DockHud_OccupiedFormat,
      ModTranslations.DockHud_FabricatingFormat,
      ModTranslations.DockHud_ChannelMismatchFormat);

    SetPromptVisual(text, _lastQuery.Availability);
  }

  internal bool TryProcessHotkey(VehicleManager? vehicle)
  {
    if (vehicle == null || _lastQuery == null || !_lastQuery.CanTriggerHotkey)
    {
      return false;
    }

    var shortcut = InputsConfig.StationDockKeyboardShortcut != null
      ? InputsConfig.StationDockKeyboardShortcut.Value
      : InputsConfig.DefaultStationDockKeyboardShortcut;
    var gamepadRaw = InputsConfig.StationDockGamepadShortcut != null
      ? InputsConfig.StationDockGamepadShortcut.Value
      : InputsConfig.DefaultStationDockGamepadShortcut;
    var useJump = InputsConfig.StationDockUseValheimJumpBinding != null
      ? InputsConfig.StationDockUseValheimJumpBinding.Value
      : InputsConfig.DefaultStationDockUseValheimJumpBinding;

    var parsedGamepad = StationDockHotkeyCore.ParseGamepadShortcut(gamepadRaw);
    var triggered = StationDockHotkeyCore.ShouldTriggerDockHotkey(
      isDockingEnabled: DockingConfig.IsStationDockingEnabled,
      isUiBlockingInput: ResolveIsUiBlockingInput(),
      isPilotingVehicle: ResolveIsPiloting(),
      isOnboardVehicle: true,
      allowWhileOnboardNotPiloting: DockingConfig.IsDockHotkeyAllowedWhileOnboard,
      canTriggerAction: _lastQuery.CanTriggerHotkey,
      isGamepadActive: ResolveIsGamepadActive(),
      keyboardMainKey: shortcut.MainKey,
      keyboardModifiers: shortcut.Modifiers,
      useValheimJumpBinding: useJump,
      gamepadShortcut: parsedGamepad,
      isKeyDown: ResolveKeyDown,
      isKeyHeld: ResolveKeyHeld,
      isButtonDown: ResolveButtonDown,
      isButtonHeld: ResolveButtonHeld);

    if (!triggered)
    {
      return false;
    }

    var dockCtrl = vehicle.GetOrAddDockController();
    dockCtrl.MarkDockHotkeyPressedThisFrame();

    bool ok;
    if (_lastQuery.IsUndockAction)
    {
      ok = dockCtrl.RequestUndockOrReleaseAll();
    }
    else if (_lastQuery.NearestCandidate != null)
    {
      var candidate = _lastQuery.NearestCandidate;
      if (candidate.TargetKind == StationDockTargetKind.Station)
      {
        ok = dockCtrl.RequestStationDock(candidate.TargetId);
      }
      else
      {
        var targetVehicle = VehicleManager.GetVehicle(candidate.VehiclePersistentId);
        ok = targetVehicle != null && dockCtrl.RequestVehicleTether(targetVehicle);
      }
    }
    else
    {
      ok = false;
    }

    RefreshPromptState(vehicle);
    return ok;
  }

  internal string BuildActiveKeyBadge()
  {
    var shortcut = InputsConfig.StationDockKeyboardShortcut != null
      ? InputsConfig.StationDockKeyboardShortcut.Value
      : InputsConfig.DefaultStationDockKeyboardShortcut;
    var gamepadRaw = InputsConfig.StationDockGamepadShortcut != null
      ? InputsConfig.StationDockGamepadShortcut.Value
      : InputsConfig.DefaultStationDockGamepadShortcut;
    var useJump = InputsConfig.StationDockUseValheimJumpBinding != null
      ? InputsConfig.StationDockUseValheimJumpBinding.Value
      : InputsConfig.DefaultStationDockUseValheimJumpBinding;

    var parsedGamepad = StationDockHotkeyCore.ParseGamepadShortcut(gamepadRaw);
    var jumpLabel = ResolveValheimJumpKeyLabel();

    return StationDockHotkeyCore.FormatKeyBadge(
      ResolveIsGamepadActive(),
      shortcut.MainKey,
      shortcut.Modifiers,
      parsedGamepad,
      jumpLabel,
      useJump);
  }

  private void SetPromptVisual(string text, StationDockAvailability availability)
  {
    _lastDisplayedText = text ?? string.Empty;
    if (_promptContainer == null || _promptText == null) return;

    var shouldShow = !string.IsNullOrEmpty(_lastDisplayedText);
    _promptContainer.SetActive(shouldShow);
    if (!shouldShow) return;

    _promptText.text = _lastDisplayedText;
    if (_backgroundImage != null)
    {
      _backgroundImage.color = availability switch
      {
        StationDockAvailability.Available => AvailableBgColor,
        StationDockAvailability.Docked or StationDockAvailability.Rotating or StationDockAvailability.Translating => DockedBgColor,
        _ => WarningBgColor
      };
    }
  }

  private VehicleManager? ResolveLocalPlayerVehicle()
  {
    if (LocalPlayerVehicleProvider != null)
    {
      return LocalPlayerVehicleProvider();
    }

    var player = Player.m_localPlayer;
    if (player == null) return null;

    var controlled = player.GetControlledShip();
    if (controlled != null)
    {
      var controlledManager = controlled.GetComponentInParent<VehicleManager>();
      if (controlledManager != null) return controlledManager;
    }

    return player.GetComponentInParent<VehicleManager>();
  }

  private bool ResolveIsPiloting()
  {
    if (IsPilotingProvider != null) return IsPilotingProvider();
    var player = Player.m_localPlayer;
    return player != null && player.IsAttached() && player.IsAttachedToShip();
  }

  private bool ResolveIsUiBlockingInput()
  {
    if (IsUiBlockingProvider != null) return IsUiBlockingProvider();
    if (Console.instance != null && Console.IsVisible()) return true;
    if (Chat.instance != null && Chat.instance.HasFocus()) return true;
    if (TextInput.IsVisible()) return true;
    if (Menu.IsVisible()) return true;
    if (InventoryGui.IsVisible()) return true;
    if (VehicleUIPanel.Instance != null && VehicleUIPanel.Instance.State.IsOpen) return true;
    if (VehicleStationUIPanel.Instance != null && VehicleStationUIPanel.Instance.IsOpen) return true;
    if (SwivelUIPanelComponentIntegration.Instance != null && SwivelUIPanelComponentIntegration.Instance.IsOpen) return true;
    return false;
  }

  private bool ResolveIsGamepadActive()
  {
    if (IsGamepadActiveProvider != null) return IsGamepadActiveProvider();
    return ZInput.instance != null && ZInput.IsGamepadActive();
  }

  private bool ResolveKeyDown(KeyCode key)
  {
    return KeyDownProvider != null ? KeyDownProvider(key) : Input.GetKeyDown(key);
  }

  private bool ResolveKeyHeld(KeyCode key)
  {
    return KeyHeldProvider != null ? KeyHeldProvider(key) : Input.GetKey(key);
  }

  private bool ResolveButtonDown(string button)
  {
    return ButtonDownProvider != null
      ? ButtonDownProvider(button)
      : ZInput.instance != null && ZInput.GetButtonDown(button);
  }

  private bool ResolveButtonHeld(string button)
  {
    return ButtonHeldProvider != null
      ? ButtonHeldProvider(button)
      : ZInput.instance != null && ZInput.GetButton(button);
  }

  private string? ResolveValheimJumpKeyLabel()
  {
    if (ValheimJumpKeyLabelProvider != null) return ValheimJumpKeyLabelProvider();
    return ZInput.instance != null ? ZInput.instance.GetBoundKeyString("Jump") : null;
  }
}
