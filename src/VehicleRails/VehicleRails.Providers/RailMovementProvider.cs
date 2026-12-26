// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using ValheimVehicles.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Rail/train track-locked movement provider seam (Phase 0.2).
  /// </summary>
  public sealed class RailMovementProvider : IVehicleMovementProvider
  {
    public const string ModeId = "rail";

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

    public bool CanMove(in VehicleMovementContext ctx)
    {
      return CanMovePredicate != null ? CanMovePredicate(ctx) : true;
    }

    public void FixedUpdatePhysics(in VehicleMovementContext ctx)
    {
      FixedUpdateCount++;

      if (ctx.Controller != null)
      {
        if (ctx.Controller.m_body != null && !ctx.Controller.m_body.isKinematic)
        {
          ctx.Controller.m_body.isKinematic = true;
        }
      }
      else
      {
        ctx.Host?.LockKinematicForRail();
      }

      OnFixedUpdatePhysics?.Invoke(ctx);
    }

    public void UpdateControls(in VehicleMovementContext ctx)
    {
      ControlUpdateCount++;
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
      if (ctx.Controller != null && ctx.Controller.m_body != null && !ctx.Controller.m_body.isKinematic)
      {
        ctx.Controller.m_body.isKinematic = true;
      }

      OnVariantChangedCallback?.Invoke(ctx);
    }
  }
}
