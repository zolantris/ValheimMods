// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Interfaces
{
  /// <summary>
  /// Narrow host surface allowing movement providers in satellite assemblies
  /// (Raft, Land, Submarine, Rail) to orchestrate vehicle physics, controls, and HUD
  /// steps on <see cref="VehicleMovementController"/> without tight coupling.
  /// </summary>
  public interface IVehicleMovementHost
  {
    bool IsRailVehicle { get; }
    bool IsLandVehicle { get; }
    bool IsSubmerged { get; }
    bool IsFlying { get; }
    bool IsAnchored { get; }
    void LockKinematicForRail();
    void ExecuteLandFixedUpdate();
    void ExecuteLandControlsUpdate();
    void ExecuteLandPowerHudUpdate();
    void ExecuteWaterAndFloatationFixedUpdate();
    void ExecuteSubmarineBallastFixedUpdate();
    void ExecuteBallastControlsUpdate();
    void ExecuteWaterControlsUpdate();
  }

  /// <summary>
  /// Lightweight value-type context passed to <see cref="IVehicleMovementProvider"/> methods
  /// during fixed-update physics, input controls, and HUD refreshes (zero heap allocations).
  /// </summary>
  public readonly struct VehicleMovementContext
  {
    public VehicleMovementController? Controller { get; }
    public VehicleManager? Manager { get; }
    public string MovementModeId { get; }
    public float DeltaTime { get; }
    public bool IsOwner { get; }
    public IVehicleMovementHost? Host { get; }

    public VehicleMovementContext(
      VehicleMovementController? controller,
      VehicleManager? manager,
      string movementModeId,
      float deltaTime,
      bool isOwner)
      : this(controller, manager, movementModeId, deltaTime, isOwner, controller as IVehicleMovementHost)
    {
    }

    public VehicleMovementContext(
      VehicleMovementController? controller,
      VehicleManager? manager,
      string movementModeId,
      float deltaTime,
      bool isOwner,
      IVehicleMovementHost? host)
    {
      Controller = controller;
      Manager = manager;
      MovementModeId = movementModeId ?? string.Empty;
      DeltaTime = deltaTime;
      IsOwner = isOwner;
      Host = host;
    }
  }

  /// <summary>
  /// Domain-specific movement provider seam (Phase 0.2) enabling Raft, Land, Submarine,
  /// and Rail add-on packages to plug into <see cref="VehicleMovementController"/>.
  /// </summary>
  public interface IVehicleMovementProvider
  {
    string MovementModeId { get; }
    bool CanMove(in VehicleMovementContext ctx);
    void FixedUpdatePhysics(in VehicleMovementContext ctx);
    void UpdateControls(in VehicleMovementContext ctx);
    void UpdateHud(in VehicleMovementContext ctx);
    void OnVariantChanged(in VehicleMovementContext ctx);
  }

  /// <summary>
  /// Registry mapping movement mode IDs (e.g. "raft", "land", "submarine", "rail")
  /// to <see cref="IVehicleMovementProvider"/> factories.
  /// </summary>
  public static class VehicleMovementRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, Func<IVehicleMovementProvider>> Factories =
      new Dictionary<string, Func<IVehicleMovementProvider>>(StringComparer.OrdinalIgnoreCase);

    public static void Register(string modeId, Func<IVehicleMovementProvider> factory)
    {
      if (string.IsNullOrWhiteSpace(modeId))
      {
        throw new ArgumentException("Movement mode ID must not be null or whitespace.", nameof(modeId));
      }

      if (factory == null) throw new ArgumentNullException(nameof(factory));

      lock (SyncRoot)
      {
        Factories[modeId.Trim()] = factory;
      }
    }

    public static bool Unregister(string modeId)
    {
      if (string.IsNullOrWhiteSpace(modeId)) return false;

      lock (SyncRoot)
      {
        return Factories.Remove(modeId.Trim());
      }
    }

    public static bool IsRegistered(string modeId)
    {
      if (string.IsNullOrWhiteSpace(modeId)) return false;

      lock (SyncRoot)
      {
        return Factories.ContainsKey(modeId.Trim());
      }
    }

    public static bool TryCreate(string modeId, out IVehicleMovementProvider? provider)
    {
      provider = null;
      if (string.IsNullOrWhiteSpace(modeId)) return false;

      Func<IVehicleMovementProvider>? factory;
      lock (SyncRoot)
      {
        if (!Factories.TryGetValue(modeId.Trim(), out factory))
        {
          return false;
        }
      }

      provider = factory();
      return provider != null;
    }

    public static IReadOnlyCollection<string> GetRegisteredModeIds()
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
