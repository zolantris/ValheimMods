// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using ValheimVehicles.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Per-vehicle dispatcher resolving and caching the active <see cref="IVehicleMovementProvider"/>
  /// from <see cref="VehicleMovementRegistry"/> with zero per-frame allocations.
  /// </summary>
  public sealed class VehicleMovementDispatcher
  {
    private IVehicleMovementProvider? _activeProvider;
    private string _activeModeId = string.Empty;

    public IVehicleMovementProvider? ActiveProvider => _activeProvider;
    public string ActiveModeId => _activeModeId;

    public IVehicleMovementProvider? EnsureProvider(string modeId, in VehicleMovementContext ctx)
    {
      var normalized = modeId ?? string.Empty;
      if (_activeProvider != null && string.Equals(_activeModeId, normalized, StringComparison.OrdinalIgnoreCase))
      {
        return _activeProvider;
      }

      if (VehicleMovementRegistry.TryCreate(normalized, out var created) && created != null)
      {
        _activeProvider = created;
        _activeModeId = created.MovementModeId;
        _activeProvider.OnVariantChanged(in ctx);
        return _activeProvider;
      }

      _activeProvider = null;
      _activeModeId = string.Empty;
      return null;
    }

    public bool CanMove(string modeId, in VehicleMovementContext ctx)
    {
      var provider = EnsureProvider(modeId, in ctx);
      return provider == null || provider.CanMove(in ctx);
    }

    public void FixedUpdatePhysics(string modeId, in VehicleMovementContext ctx)
    {
      var provider = EnsureProvider(modeId, in ctx);
      provider?.FixedUpdatePhysics(in ctx);
    }

    public void UpdateControls(string modeId, in VehicleMovementContext ctx)
    {
      var provider = EnsureProvider(modeId, in ctx);
      provider?.UpdateControls(in ctx);
    }

    public void UpdateHud(string modeId, in VehicleMovementContext ctx)
    {
      var provider = EnsureProvider(modeId, in ctx);
      provider?.UpdateHud(in ctx);
    }

    public void Clear()
    {
      _activeProvider = null;
      _activeModeId = string.Empty;
    }
  }
}
