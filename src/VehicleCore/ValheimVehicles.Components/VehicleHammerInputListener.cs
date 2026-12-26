using System;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components;

public class VehicleHammerInputListener : MonoBehaviour
{
  private const float WaterMeshRaycastDistance = 30f;

  private Player? _ownerPlayer;
  private string? _cachedGamepadBindingRaw;
  private VehicleHammerHotkeyCore.ParsedGamepadShortcut? _cachedGamepadShortcut;
  private bool _lastHoldingHammer;
  private string? _lastSelectedPieceName;
  private bool _lastWaterMeshEditVisible;
  private bool _waterMaskPeekHidden;

  private void Awake()
  {
    _ownerPlayer = GetComponent<Player>();
    var existing = GetComponent<VehicleHammerInputListener>();
    if (existing != null && existing != this)
    {
      enabled = false;
      Destroy(this);
    }
  }

  internal bool IsOwnedByLocalPlayer(Player? localPlayer)
  {
    if (localPlayer == null) return false;
    if (_ownerPlayer == null)
    {
      _ownerPlayer = GetComponent<Player>();
    }

    return _ownerPlayer != null && _ownerPlayer == localPlayer;
  }

  private void Update()
  {
    if (ZNet.instance == null || ZNetScene.instance == null) return;
    var player = Player.m_localPlayer;
    if (player == null || !IsOwnedByLocalPlayer(player))
      return;

    var isHoldingHammer = IsHoldingCustomHammer(player);
    var inPlaceMode = isHoldingHammer && player.InPlaceMode();
    var selectedPiece = inPlaceMode && player.m_buildPieces != null
      ? player.m_buildPieces.GetSelectedPiece()
      : null;
    var selectedPieceName = selectedPiece != null ? selectedPiece.gameObject.name : null;
    var isRemovePiece = selectedPiece != null && selectedPiece.m_removePiece;

    UpdateWaterMeshEditModeVisibility(isHoldingHammer, inPlaceMode, selectedPieceName, isRemovePiece);

    // Equip also fires while the saved inventory is restored on the loading screen, so prompt from here
    // only after gameplay has been ready for a moment (see ModMessageReadinessGate).
    ModMessagePrompt.TryPromptWhenReady(isHoldingHammer && IsGameplayReadyForPopup(player));
    if (!isHoldingHammer)
      return;

    if (ShouldTriggerGuiHotkey())
    {
      LoggerProvider.LogDev("[HammerInputListener] Vehicle GUI hotkey pressed while holding hammer");
      OnVehicleHammerSecondaryInput();
    }

    var isRemoveRequested = ZInput.GetButtonDown("Remove") || Input.GetMouseButtonDown(2);
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.HandleWaterMaskHammerInput(
      player,
      inPlaceMode,
      selectedPieceName,
      isRemoveRequested,
      IsUiBlockingInput());
  }

  /// <summary>
  /// Returns persistent Hoverable-style reticle text when holding the Vehicle Hammer with
  /// the water mask creator selected or active water mask points placed.
  /// </summary>
  public static string? GetWaterMeshReticleHoverText(Player? player)
  {
    if (player == null || !IsHoldingCustomHammer(player)) return null;

    var inPlaceMode = player.InPlaceMode();
    var selectedPiece = inPlaceMode && player.m_buildPieces != null
      ? player.m_buildPieces.GetSelectedPiece()
      : null;
    var selectedPieceName = selectedPiece != null ? selectedPiece.gameObject.name : null;

    return Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.GetWaterMaskReticleText(
      player,
      isHoldingHammer: true,
      inPlaceMode,
      selectedPieceName);
  }

  private void UpdateWaterMeshEditModeVisibility(
    bool isHoldingHammer,
    bool inPlaceMode,
    string? selectedPieceName,
    bool isRemovePiece)
  {
    var shouldShow = CustomMeshCreatorCore.ShouldShowWaterMeshes(
      isHoldingHammer,
      inPlaceMode,
      selectedPieceName,
      isRemovePiece);

    var hammerUnequipped = _lastHoldingHammer && !isHoldingHammer;
    var recipeChanged = !string.Equals(_lastSelectedPieceName, selectedPieceName, StringComparison.Ordinal);

    if (shouldShow && Input.GetKeyDown(KeyCode.LeftAlt))
    {
      _waterMaskPeekHidden = !_waterMaskPeekHidden;
    }

    if (!shouldShow || hammerUnequipped || recipeChanged)
    {
      _waterMaskPeekHidden = false;
    }

    var shouldShowOverlays = shouldShow && !_waterMaskPeekHidden;

    if (shouldShowOverlays)
    {
      if (!_lastWaterMeshEditVisible || !CreativeModeColliderComponent.IsEditMode)
      {
        VehicleCommands.SetColliderEditMode(true, isManual: false);
      }
      _lastWaterMeshEditVisible = true;
    }
    else if (_lastWaterMeshEditVisible || hammerUnequipped || (isHoldingHammer && recipeChanged))
    {
      var effectiveEditMode = WaterZoneEditModeCore.ResolveEffectiveEditMode(
        CreativeModeColliderComponent.IsManualEditMode,
        false);
      if (CreativeModeColliderComponent.IsEditMode != effectiveEditMode)
      {
        VehicleCommands.SetColliderEditMode(effectiveEditMode, isManual: false);
      }
      _lastWaterMeshEditVisible = false;
    }

    _lastHoldingHammer = isHoldingHammer;
    _lastSelectedPieceName = selectedPieceName;
  }

  private static bool IsGameplayReadyForPopup(Player player)
  {
    return ZNetScene.instance != null &&
           !ZNetScene.instance.InLoadingScreen() &&
           Hud.instance != null &&
           !player.IsTeleporting() &&
           !player.InIntro() &&
           !player.IsDead() &&
           !IsUiBlockingInput();
  }

  private static bool IsUiBlockingInput()
  {
    if (Console.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible())
      return true;
    if (Chat.instance != null && Chat.instance.HasFocus())
      return true;
    return false;
  }

  public static void OnHammerEquipped(Player player)
  {
    if (player == null || player != Player.m_localPlayer) return;
    var listener = player.GetComponent<VehicleHammerInputListener>();
    if (listener == null)
    {
      listener = player.gameObject.AddComponent<VehicleHammerInputListener>();
    }

    listener.enabled = true;
  }

  public static void OnHammerUnequipped(Player player)
  {
    if (player == null || player != Player.m_localPlayer) return;
    var listener = player.GetComponent<VehicleHammerInputListener>();
    if (listener == null) return;

    listener.UpdateWaterMeshEditModeVisibility(false, false, null, false);
  }

  private bool ShouldTriggerGuiHotkey()
  {
    var keyboardShortcut = InputsConfig.VehicleHammerGuiShortcut != null
      ? InputsConfig.VehicleHammerGuiShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiShortcut;

    var gamepadBindingRaw = InputsConfig.VehicleHammerGuiGamepadShortcut != null
      ? InputsConfig.VehicleHammerGuiGamepadShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiGamepadShortcut;

    if (!string.Equals(_cachedGamepadBindingRaw, gamepadBindingRaw, StringComparison.Ordinal))
    {
      _cachedGamepadBindingRaw = gamepadBindingRaw;
      _cachedGamepadShortcut = VehicleHammerHotkeyCore.ParseGamepadShortcut(gamepadBindingRaw);
    }

    return VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
      IsUiBlockingInput(),
      ZInput.IsGamepadActive(),
      keyboardShortcut.MainKey,
      keyboardShortcut.Modifiers,
      _cachedGamepadShortcut,
      static k => ZInput.GetKeyDown(k) || Input.GetKeyDown(k),
      static k => ZInput.GetKey(k) || Input.GetKey(k),
      static b => ZInput.GetButtonDown(b),
      static b => ZInput.GetButton(b));
  }

  public static bool ShouldSuppressHammerRemovePiece(Player? player)
  {
    if (player == null || player != Player.m_localPlayer || IsUiBlockingInput())
      return false;

    var keyboardShortcut = InputsConfig.VehicleHammerGuiShortcut != null
      ? InputsConfig.VehicleHammerGuiShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiShortcut;

    var gamepadBindingRaw = InputsConfig.VehicleHammerGuiGamepadShortcut != null
      ? InputsConfig.VehicleHammerGuiGamepadShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiGamepadShortcut;

    var gamepadShortcut = VehicleHammerHotkeyCore.ParseGamepadShortcut(gamepadBindingRaw);

    return VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
      IsHoldingCustomHammer(player),
      ZInput.IsGamepadActive(),
      keyboardShortcut.MainKey,
      keyboardShortcut.Modifiers,
      gamepadShortcut,
      static k => ZInput.GetKey(k) || Input.GetKey(k),
      static b => ZInput.GetButton(b));
  }

  public static bool IsHoldingCustomHammer(Player player)
  {
    if (player == null) return false;
    var rightItem = player.GetRightItem();
    if (IsCustomHammerItem(rightItem)) return true;

    var currentWeapon = player.GetCurrentWeapon();
    return IsCustomHammerItem(currentWeapon);
  }

  public static bool IsCustomHammerItem(ItemDrop.ItemData? item)
  {
    if (item == null || item.m_shared == null) return false;
    var dropPrefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
    return WaterZoneEditModeCore.IsVehicleHammerItem(item.m_shared.m_name, dropPrefabName);
  }

  private static void OnVehicleHammerSecondaryInput()
  {
    // Add your custom logic here
    LoggerProvider.LogDev("🔥 Custom hammer action fired!");
    VehicleCommands.ToggleVehicleCommandsHud();
  }
}