// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.Interfaces;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Submarine ballast / underwater movement provider owning owner-side submerged
  /// fixed-update orchestration (Phase 0.2).
  /// </summary>
  public sealed class SubmarineBallastProvider : IVehicleMovementProvider
  {
    public const string ModeId = "submarine";

    public string MovementModeId => ModeId;

    public int FixedUpdateCount { get; private set; }
    public int ControlUpdateCount { get; private set; }
    public int HudUpdateCount { get; private set; }
    public int VariantChangeCount { get; private set; }

    public Action<VehicleMovementContext>? OnFixedUpdatePhysics;
    public Action<VehicleMovementContext>? OnUpdateControls;
    public Action<VehicleMovementContext>? OnUpdateHud;
    public Action<VehicleMovementContext>? OnVariantChangedCallback;
    public Func<VehicleMovementContext, bool>? CanMovePredicate;

    public bool IsWaterZoneServiceActive => WaterZoneServiceRegistry.IsUnderwaterModuleActive;

    public bool CanMove(in VehicleMovementContext ctx)
    {
      return CanMovePredicate != null ? CanMovePredicate(ctx) : true;
    }

    public void FixedUpdatePhysics(in VehicleMovementContext ctx)
    {
      FixedUpdateCount++;

      if (ctx.Controller != null)
      {
        var controller = ctx.Controller;
        controller.UpdateColliderPositions();

        var isFlying = controller.IsFlying();
        var floatation = controller.ShipFloatationObj;

        if ((!floatation.IsAboveBuoyantLevel || !isFlying) &&
            controller.m_body != null &&
            controller.m_body.constraints != RigidbodyConstraints.None)
        {
          controller.m_body.constraints = RigidbodyConstraints.None;
        }

        if (!floatation.IsAboveBuoyantLevel && !isFlying)
        {
          controller.UpdateShipFloatation(floatation);
        }
        else if (isFlying)
        {
          controller.UpdateFlyingVehicle();
        }

        if (controller.isAnchored)
        {
          controller.ApplyAnchorAngularBrake();
        }

        controller.ApplyRudderRotationForce();
        controller.ApplyTurnStability();
        controller.ApplyRudderLinearForce();
        controller.ClampVehicleAcceleration();
      }
      else
      {
        ctx.Host?.ExecuteSubmarineBallastFixedUpdate();
      }

      OnFixedUpdatePhysics?.Invoke(ctx);
    }

    public void UpdateControls(in VehicleMovementContext ctx)
    {
      ControlUpdateCount++;
      ctx.Host?.ExecuteBallastControlsUpdate();
      OnUpdateControls?.Invoke(ctx);
    }

    public void UpdateHud(in VehicleMovementContext ctx)
    {
      HudUpdateCount++;
      OnUpdateHud?.Invoke(ctx);
    }

    public void OnVariantChanged(in VehicleMovementContext ctx)
    {
      VariantChangeCount++;
      OnVariantChangedCallback?.Invoke(ctx);
    }
  }
}
