// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Land vehicle movement provider owning per-vehicle power tracking, consumption,
  /// and driving HUD refresh state (Phase 0.2).
  /// Respects <see cref="PowerServiceRegistry.IsPowerSystemActive"/> for free-energy fallback.
  /// </summary>
  public sealed class LandMovementProvider : IVehicleMovementProvider
  {
    public const string ModeId = "land";
    public const float LandPowerHudRefreshIntervalSeconds = 0.25f;

    public string MovementModeId => ModeId;

    public int FixedUpdateCount { get; private set; }
    public int ControlUpdateCount { get; private set; }
    public int HudUpdateCount { get; private set; }
    public int VariantChangeCount { get; private set; }

    public bool HasPower { get; private set; } = true;
    private float _lastLandPowerHudUpdateTime = -10f;
    private bool _hasLastLandPowerSample;
    private Vector3 _lastLandPowerPosition;
    private float _lastLandPowerYaw;

    public Action<VehicleMovementContext>? OnFixedUpdatePhysics;
    public Action<VehicleMovementContext>? OnUpdateControls;
    public Action<VehicleMovementContext>? OnUpdateHud;
    public Action<VehicleMovementContext>? OnVariantChangedCallback;
    public Func<VehicleMovementContext, bool>? CanMovePredicate;

    public bool CanMove(in VehicleMovementContext ctx)
    {
      if (!PowerServiceRegistry.IsPowerSystemActive)
      {
        return true;
      }

      if (CanMovePredicate != null)
      {
        return CanMovePredicate(ctx);
      }

      if (ctx.Manager != null && ctx.Manager.IsLandVehicle)
      {
        var config = VehiclePowerConfigBridge.GetConfig();
        if (!config.RequirePower)
        {
          return true;
        }

        var internalEitr = ctx.Manager.GetLandVehicleInternalEitr();
        ctx.Manager.GetOnboardPowerStorageTotals(out var storageEitr, out _);
        return LandVehiclePowerModel.CanMove(internalEitr, storageEitr, in config);
      }

      return true;
    }

    public void FixedUpdatePhysics(in VehicleMovementContext ctx)
    {
      FixedUpdateCount++;

      if (ctx.Controller != null && ctx.Manager != null)
      {
        var controller = ctx.Controller;
        var manager = ctx.Manager;

        controller.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Land);
        var landCtrl = controller.LandMovementController;
        if (landCtrl != null)
        {
          if (controller.UpdateAnchorVelocity() && !landCtrl.IsBraking)
          {
            landCtrl.SetBrake(true);
          }

          if (controller.m_nview != null && controller.m_nview.IsOwner())
          {
            manager.ChargeLandVehicleInternalEitrFromOnboardGenerators(ctx.DeltaTime);

            if (controller.shouldUpdateLandInputs)
            {
              controller.UpdateLandVehicleStatsIfNecessary();

              var hasPower = CanMove(in ctx);
              HasPower = hasPower;
              if (!hasPower)
              {
                landCtrl.InputMovement = 0f;
                landCtrl.InputTurnForce = 0f;
              }
              else
              {
                TrackAndConsumeLandVehiclePower(controller, manager);
              }

              UpdateLandDrivingHud(controller, manager, hasPower);
              landCtrl.VehicleMovementFixedUpdateOwnerClient();
            }
          }
        }
      }
      else
      {
        ctx.Host?.ExecuteLandFixedUpdate();
      }

      OnFixedUpdatePhysics?.Invoke(ctx);
    }

    public void UpdateControls(in VehicleMovementContext ctx)
    {
      ControlUpdateCount++;

      if (ctx.Controller != null && ctx.Controller.LandMovementController != null)
      {
        ctx.Controller.LandMovementController.SetTurnInput(ctx.Controller.RudderValue);
        ctx.Controller.UpdateLandVehicleStatsIfNecessary();
      }
      else
      {
        ctx.Host?.ExecuteLandControlsUpdate();
      }

      OnUpdateControls?.Invoke(ctx);
    }

    public void UpdateHud(in VehicleMovementContext ctx)
    {
      HudUpdateCount++;

      if (ctx.Controller != null && ctx.Manager != null)
      {
        UpdateLandDrivingHud(ctx.Controller, ctx.Manager, HasPower);
      }
      else
      {
        ctx.Host?.ExecuteLandPowerHudUpdate();
      }

      OnUpdateHud?.Invoke(ctx);
    }

    public void OnVariantChanged(in VehicleMovementContext ctx)
    {
      VariantChangeCount++;
      OnVariantChangedCallback?.Invoke(ctx);
    }

    private void UpdateLandDrivingHud(
      VehicleMovementController controller,
      VehicleManager manager,
      bool hasPower)
    {
      if (!manager.IsLandVehicle || !PowerServiceRegistry.IsPowerSystemActive || !VehiclePowerConfigBridge.RequirePower)
      {
        return;
      }

      if (controller.PiecesController == null || controller.PiecesController.SteeringWheelPiece == null)
      {
        return;
      }

      var wheel = controller.PiecesController.SteeringWheelPiece;
      if (wheel.m_lastAttachedHumanoid == null && hasPower)
      {
        return;
      }

      var now = Time.time;
      if (now - _lastLandPowerHudUpdateTime < LandPowerHudRefreshIntervalSeconds)
      {
        return;
      }

      _lastLandPowerHudUpdateTime = now;
      var stateLabel = controller.LandMovementController != null && controller.LandMovementController.IsBraking
        ? "BRAKING"
        : null;
      wheel.UpdateSteeringHoverMessage(manager.GetLandVehicleDrivingHudText(stateLabel));
    }

    private void TrackAndConsumeLandVehiclePower(
      VehicleMovementController controller,
      VehicleManager manager)
    {
      var landCtrl = controller.LandMovementController;
      if (landCtrl == null || !PowerServiceRegistry.IsPowerSystemActive)
      {
        return;
      }

      var currentPos = controller.transform.position;
      var currentYaw = controller.transform.eulerAngles.y;

      if (!_hasLastLandPowerSample)
      {
        _hasLastLandPowerSample = true;
        _lastLandPowerPosition = currentPos;
        _lastLandPowerYaw = currentYaw;
        return;
      }

      var dx = currentPos.x - _lastLandPowerPosition.x;
      var dz = currentPos.z - _lastLandPowerPosition.z;
      var deltaMeters = Mathf.Sqrt(dx * dx + dz * dz);
      var deltaYawDegrees = Mathf.DeltaAngle(_lastLandPowerYaw, currentYaw);

      _lastLandPowerPosition = currentPos;
      _lastLandPowerYaw = currentYaw;

      var config = VehiclePowerConfigBridge.GetConfig();
      var stepCost = LandVehiclePowerModel.CalculateStepEitrCost(
        deltaMeters,
        deltaYawDegrees,
        landCtrl.InputMovement,
        landCtrl.InputTurnForce,
        in config);

      if (stepCost <= 0f)
      {
        return;
      }

      var internalEitr = manager.GetLandVehicleInternalEitr();
      manager.GetOnboardPowerStorageTotals(out var storageEitr, out _);
      var result = LandVehiclePowerModel.ConsumeEitr(stepCost, internalEitr, storageEitr, in config);

      if (result.ConsumedFromStorage > 0f)
      {
        manager.ConsumeOnboardPowerStorageEnergy(result.ConsumedFromStorage);
      }

      if (result.ConsumedFromInternal > 0f)
      {
        manager.SetLandVehicleInternalEitr(result.RemainingInternalEitr);
      }
    }
  }
}
