// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Interfaces
{
  /// <summary>
  /// Per-vehicle piece lifecycle hook (Phase 0.3) allowing feature add-ons (Raft sails/rudders,
  /// Tools ladders/dock ropes, Underwater masks, etc.) to track their own pieces without
  /// hard-coded collections on <c>VehiclePiecesController</c>.
  /// </summary>
  public interface IVehiclePieceModule
  {
    string ModuleId { get; }
    void OnPieceAdded(Piece piece, ZNetView? netView);
    void OnPieceRemoved(Piece piece, ZNetView? netView);
    void OnVehicleBoundsRecalculated(Bounds localBounds);
    void OnVehicleDestroyed();
  }

  /// <summary>
  /// Extended piece-module contract for the Raft/water-vehicle add-on owning sail, mast,
  /// rudder, boarding ramp, anchor, hull, and ram piece collections (Phase 0.3).
  /// </summary>
  public interface IRaftPieceModule : IVehiclePieceModule
  {
    List<Component> SailPieces { get; }
    List<Component> MastPieces { get; }
    List<Component> RudderPieces { get; }
    List<Component> BoardingRamps { get; }
    List<Component> AnchorMechanismComponents { get; }
    List<ZNetView> AnchorPieces { get; }
    List<ZNetView> HullPieces { get; }
    List<ZNetView> RamPieces { get; }
    void OnPieceComponentsAdded(VehiclePiecesController controller, ZNetView netView, Component[] components);
    void OnPieceComponentsRemoved(VehiclePiecesController controller, ZNetView netView, Component[] components);
    void OnPieceNetViewAdded(ZNetView netView);
    void OnPieceNetViewRemoved(ZNetView netView);
  }

  /// <summary>
  /// Extended piece-module contract for the Tools add-on owning dock anchor and ladder
  /// piece collections (Phase 0.3).
  /// </summary>
  public interface IToolsPieceModule : IVehiclePieceModule
  {
    Component? DockAnchor { get; set; }
    List<Component> Ladders { get; }
    void OnPieceComponentsAdded(VehiclePiecesController controller, ZNetView netView, Component[] components);
    void OnPieceComponentsRemoved(VehiclePiecesController controller, ZNetView netView, Component[] components);
  }

  /// <summary>
  /// Registry of <see cref="IVehiclePieceModule"/> factories instantiated per vehicle.
  /// </summary>
  public static class VehiclePieceModuleRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, Func<IVehiclePieceModule>> Factories =
      new Dictionary<string, Func<IVehiclePieceModule>>(StringComparer.OrdinalIgnoreCase);

    public static void Register(string moduleId, Func<IVehiclePieceModule> factory)
    {
      if (string.IsNullOrWhiteSpace(moduleId))
      {
        throw new ArgumentException("Module ID must not be null or whitespace.", nameof(moduleId));
      }

      if (factory == null) throw new ArgumentNullException(nameof(factory));

      lock (SyncRoot)
      {
        Factories[moduleId.Trim()] = factory;
      }
    }

    public static bool Unregister(string moduleId)
    {
      if (string.IsNullOrWhiteSpace(moduleId)) return false;

      lock (SyncRoot)
      {
        return Factories.Remove(moduleId.Trim());
      }
    }

    public static bool IsRegistered(string moduleId)
    {
      if (string.IsNullOrWhiteSpace(moduleId)) return false;

      lock (SyncRoot)
      {
        return Factories.ContainsKey(moduleId.Trim());
      }
    }

    public static List<IVehiclePieceModule> CreateModulesForVehicle()
    {
      List<Func<IVehiclePieceModule>> snapshot;
      lock (SyncRoot)
      {
        snapshot = new List<Func<IVehiclePieceModule>>(Factories.Values);
      }

      var modules = new List<IVehiclePieceModule>(snapshot.Count);
      for (var i = 0; i < snapshot.Count; i++)
      {
        var module = snapshot[i]();
        if (module != null)
        {
          modules.Add(module);
        }
      }

      return modules;
    }

    public static IReadOnlyCollection<string> GetRegisteredModuleIds()
    {
      lock (SyncRoot)
      {
        return new List<string>(Factories.Keys);
      }
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        Factories.Clear();
      }
    }
  }
}
