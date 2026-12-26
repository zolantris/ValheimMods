// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Per-vehicle host owning instantiated <see cref="IVehiclePieceModule"/> listeners
  /// and dispatching piece/bounds/destroy events with zero per-call allocations.
  /// </summary>
  public sealed class VehiclePieceModuleHost
  {
    private readonly List<IVehiclePieceModule> _modules = new List<IVehiclePieceModule>();
    private IRaftPieceModule? _raftModule;
    private IToolsPieceModule? _toolsModule;

    public IReadOnlyList<IVehiclePieceModule> Modules => _modules;
    public IRaftPieceModule? RaftModule => _raftModule;
    public IToolsPieceModule? ToolsModule => _toolsModule;

    public bool TryGetModule(string moduleId, out IVehiclePieceModule? module)
    {
      module = null;
      if (string.IsNullOrWhiteSpace(moduleId)) return false;

      for (var i = 0; i < _modules.Count; i++)
      {
        if (string.Equals(_modules[i].ModuleId, moduleId.Trim(), System.StringComparison.OrdinalIgnoreCase))
        {
          module = _modules[i];
          return true;
        }
      }

      return false;
    }

    public T? GetModule<T>() where T : class, IVehiclePieceModule
    {
      for (var i = 0; i < _modules.Count; i++)
      {
        if (_modules[i] is T typed)
        {
          return typed;
        }
      }

      return null;
    }

    public void InitializeFromRegistry()
    {
      _modules.Clear();
      _raftModule = null;
      _toolsModule = null;
      var created = VehiclePieceModuleRegistry.CreateModulesForVehicle();
      for (var i = 0; i < created.Count; i++)
      {
        AddModule(created[i]);
      }
    }

    public void AddModule(IVehiclePieceModule module)
    {
      if (module == null) return;
      _modules.Add(module);
      if (module is IRaftPieceModule raftModule) _raftModule = raftModule;
      if (module is IToolsPieceModule toolsModule) _toolsModule = toolsModule;
    }

    public void NotifyPieceComponentsAdded(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;
      _raftModule?.OnPieceComponentsAdded(controller, netView, components);
      _toolsModule?.OnPieceComponentsAdded(controller, netView, components);
    }

    public void NotifyPieceComponentsRemoved(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;
      _raftModule?.OnPieceComponentsRemoved(controller, netView, components);
      _toolsModule?.OnPieceComponentsRemoved(controller, netView, components);
    }

    public void NotifyPieceNetViewAdded(ZNetView netView)
    {
      if (netView == null) return;
      _raftModule?.OnPieceNetViewAdded(netView);
    }

    public void NotifyPieceNetViewRemoved(ZNetView netView)
    {
      if (netView == null) return;
      _raftModule?.OnPieceNetViewRemoved(netView);
    }

    public void NotifyPieceAdded(ZNetView? netView)
    {
      if (netView == null || _modules.Count == 0) return;
      var piece = netView.GetComponent<Piece>();
      if (piece == null) return;

      for (var i = 0; i < _modules.Count; i++)
      {
        _modules[i].OnPieceAdded(piece, netView);
      }
    }

    public void NotifyPieceRemoved(ZNetView? netView)
    {
      if (netView == null || _modules.Count == 0) return;
      var piece = netView.GetComponent<Piece>();
      if (piece == null) return;

      for (var i = 0; i < _modules.Count; i++)
      {
        _modules[i].OnPieceRemoved(piece, netView);
      }
    }

    public void NotifyBoundsRecalculated(Bounds localBounds)
    {
      for (var i = 0; i < _modules.Count; i++)
      {
        _modules[i].OnVehicleBoundsRecalculated(localBounds);
      }
    }

    public void NotifyVehicleDestroyed()
    {
      for (var i = 0; i < _modules.Count; i++)
      {
        _modules[i].OnVehicleDestroyed();
      }
      _modules.Clear();
      _raftModule = null;
      _toolsModule = null;
    }
  }
}
