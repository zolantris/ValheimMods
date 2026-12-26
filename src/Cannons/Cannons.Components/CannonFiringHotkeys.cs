// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using Zolantris.ModUtils;
using Random = UnityEngine.Random;

namespace ValheimVehicles.SharedScripts
{
  public class CannonFiringHotkeys : MonoBehaviour
  {
    public TargetController targetController;
    public bool inputActive = false;

    public KeyCode kbForward = KeyCode.Alpha1;
    public KeyCode kbLeft = KeyCode.Alpha2;
    public KeyCode kbRight = KeyCode.Alpha3;
    public KeyCode kbBack = KeyCode.Alpha4;
    public KeyCode shiftKey = KeyCode.LeftShift;
    public KeyCode shiftKeyAlt = KeyCode.RightShift;
    public string gamepadShift = "JoyLTrigger";

    public Action<CannonDirectionGroup>? OnCannonGroupChange;

    private readonly string dpadUp = "JoyDPadUp";
    private readonly string dpadLeft = "JoyDPadLeft";
    private readonly string dpadRight = "JoyDPadRight";
    private readonly string dpadDown = "JoyDPadDown";
    private readonly string rightStickY = "JoyRightStickVertical"; // Confirm correct ZInput axis for your setup

    public float minPitch = -35f;
    public float maxPitch = 35f;

    public float tiltStep = 2f; // for scroll and DPad
    public float tiltSpeed = 30f; // deg/sec for stick
    public float holdToAdjustThreshold = 0.5f; // seconds

    public CannonDirectionGroup lastManualGroup = CannonDirectionGroup.Forward;

    private readonly CannonFiringHotkeysCore _core = new();

    public void SetTargetController(TargetController controller)
    {
      targetController = controller;
      inputActive = controller != null;
    }

    public void SetInputActive(bool active)
    {
      inputActive = active;
    }

    public void OnDestroy()
    {
      ZInput_Patches.ShouldBlockInputForAlpha1234Keys = false;
    }

    private void Update()
    {
      if (!inputActive || targetController == null) return;

      if (ZInput.IsGamepadActive())
        HandleGamepadInput();
      else
        HandleKeyboardInput();
    }

  #region Keyboard

    private void HandleKeyboardInput()
    {
      ZInput_Patches.ShouldBlockInputForAlpha1234Keys = false;
      // Only allow input if Shift held
      if (!(ZInput.GetKey(shiftKey) || ZInput.GetKey(shiftKeyAlt)))
      {
        return;
      }
      // Process per-group for Alpha1-4 keys
      ProcessKeyGroup(kbForward, CannonDirectionGroup.Forward);
      ProcessKeyGroup(kbLeft, CannonDirectionGroup.Left);
      ProcessKeyGroup(kbRight, CannonDirectionGroup.Right);
      ProcessKeyGroup(kbBack, CannonDirectionGroup.Back);

      // Tilt with scroll (for last active group)
      var scrollTiltDelta = CannonFiringHotkeysCore.ComputeScrollTiltDelta(Input.mouseScrollDelta.y, tiltStep);
      if (scrollTiltDelta != 0f)
      {
        AdjustManualGroupTilt(lastManualGroup, scrollTiltDelta);
      }

      // blocks if we are holding that key down.
      ZInput_Patches.ShouldBlockInputForAlpha1234Keys = true;
    }

    private void ProcessKeyGroup(KeyCode key, CannonDirectionGroup group)
    {
      // Down: start hold timer, set as last active group
      if (ZInput.GetKeyDown(key))
      {
        var changed = _core.OnGroupPressed(group, Time.unscaledTime);
        lastManualGroup = _core.LastManualGroup;
        if (changed)
        {
          OnCannonGroupChange?.Invoke(group);
        }
      }

      // Up: check if short tap, fire if under threshold
      if (ZInput.GetKeyUp(key))
      {
        if (_core.OnGroupReleased(group, Time.unscaledTime, holdToAdjustThreshold))
          FireManualGroup(group);
      }
    }

  #endregion

  #region Gamepad

    private void HandleGamepadInput()
    {
      ZInput_Patches.ShouldBlockInputForAlpha1234Keys = false;
      if (!ZInput.GetButton(gamepadShift))
      {
        return;
      }

      // DPad: per-group input with hold/tap logic
      ProcessButtonGroup(dpadUp, CannonDirectionGroup.Forward);
      ProcessButtonGroup(dpadLeft, CannonDirectionGroup.Left);
      ProcessButtonGroup(dpadRight, CannonDirectionGroup.Right);
      ProcessButtonGroup(dpadDown, CannonDirectionGroup.Back);

      // Tilt with right stick (while LT held, applies to last active group)
      var stickTiltDelta = CannonFiringHotkeysCore.ComputeStickTiltDelta(ZInput.GetJoyRightStickY(), tiltSpeed, Time.deltaTime);
      if (stickTiltDelta != 0f)
      {
        AdjustManualGroupTilt(lastManualGroup, stickTiltDelta);
      }

      // Also allow DPad Up/Down to adjust tilt (hold for adjust, tap for fire)
      var dpadTiltDelta = CannonFiringHotkeysCore.ComputeDpadHoldTiltDelta(
        ZInput.GetButton(dpadUp) && !ZInput.GetButtonDown(dpadUp),
        ZInput.GetButton(dpadDown) && !ZInput.GetButtonDown(dpadDown),
        tiltStep,
        Time.deltaTime);
      if (dpadTiltDelta != 0f)
      {
        AdjustManualGroupTilt(lastManualGroup, dpadTiltDelta);
      }
    }

    private void ProcessButtonGroup(string button, CannonDirectionGroup group)
    {
      // Down: start hold timer, set as last active group
      if (ZInput.GetButtonDown(button))
      {
        var changed = _core.OnGroupPressed(group, Time.unscaledTime);
        lastManualGroup = _core.LastManualGroup;
        if (changed)
        {
          OnCannonGroupChange?.Invoke(group);
        }
      }

      // Up: check if short tap, fire if under threshold
      if (ZInput.GetButtonUp(button))
      {
        if (_core.OnGroupReleased(group, Time.unscaledTime, holdToAdjustThreshold))
          FireManualGroup(group);
      }
    }

  #endregion

    // Tilt helper
    public void AdjustManualGroupTilt(CannonDirectionGroup group, float tiltDelta)
    {
      if (targetController == null) return;
      var clampedTilt = _core.AdjustManualGroupTilt(group, tiltDelta, minPitch, maxPitch);
      targetController.SetManualGroupTilt(group, clampedTilt);
      targetController.ScheduleGroupCannonSync(group);
    }

    public CannonDirectionGroup GetNextGroup(int dir)
    {
      return CannonFiringHotkeysCore.GetNextGroup(lastManualGroup, dir);
    }

    public void SetGroup(CannonDirectionGroup group)
    {
      if (!_core.SetGroup(group)) return;
      lastManualGroup = _core.LastManualGroup;
      OnCannonGroupChange?.Invoke(group);
    }

    public void FireManualGroup(CannonDirectionGroup group)
    {
      if (!targetController)
      {
        LoggerProvider.LogWarning("No target controller but somehow tried to fire a cannon. This should not be possible as TargetingController initializes CannonFiringHotkeys ");
        return;
      }
      targetController.Request_ManualFireCannonGroup(group);
    }
  }
}