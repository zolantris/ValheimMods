// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Interfaces
{
  /// <summary>
  /// Runtime controller contract implemented by <c>SwivelComponentBridge</c> inside
  /// <c>SwivelMechanisms</c>, allowing <c>VehicleCore</c> and <c>VehicleTools</c> to
  /// parent, track, and trigger swivels without a compile-time dependency on <c>SwivelMechanisms</c>.
  /// </summary>
  public interface ISwivelController
  {
    Transform transform { get; }
    GameObject gameObject { get; }
    int SwivelPersistentId { get; }
    IReadOnlyCollection<ZNetView> SwivelPieces { get; }
    IPowerConsumerHandle? PowerConsumer { get; }

    void AttachToVehiclePiecesController(VehiclePiecesController controller);
    void StartActivatePendingSwivelPieces();
    void AddNewPiece(GameObject piece);
    void RequestNextMotionState();
    StoredSwivelCustomConfig? SerializeStoredConfig();
  }

  public readonly struct SwivelCandidateTarget
  {
    public ZDO Zdo { get; }
    public int ParentVehiclePersistentId { get; }
    public Vector3 WorldPosition { get; }

    public SwivelCandidateTarget(ZDO zdo, int parentVehiclePersistentId, Vector3 worldPosition)
    {
      Zdo = zdo;
      ParentVehiclePersistentId = parentVehiclePersistentId;
      WorldPosition = worldPosition;
    }
  }

  /// <summary>
  /// Valheim-typed runtime bridge registered by <c>SwivelMechanismsPlugin</c> so
  /// <c>VehicleCore</c>, <c>VehicleRails</c>, and <c>VehicleTools</c> remain decoupled
  /// from concrete swivel types and keep working cleanly when <c>SwivelMechanisms</c> is uninstalled.
  /// </summary>
  public interface ISwivelRuntimeBridge
  {
    bool IsActive { get; }
    bool IsSwivelPanelOpen { get; }
    int ActiveSwivelCount { get; }

    bool IsSwivelParentActive(int persistentId);
    bool IsSwivelParent(ZDO? zdo);
    bool TryGetSwivelParentId(ZDO? zdo, out int parentId);
    void StartActivatePendingSwivelPieces(int parentId);
    bool TryActivateSwivelChildPiece(ZNetView netView, ZDO zdo);
    bool IsColliderOnSwivel(Collider? collider);
    void ResetZdoScopedState();

    Component? ResolveSwivelComponent(int persistentId);
    int GetSwivelPersistentId(Component? swivelComponent);
    bool FindAllSwivelsWithinRange(Vector3 origin, out List<Component> nearbySwivels, out Component? closestSwivel);
    bool TryGetSwivelPowerStatus(Component? swivelComponent, out bool isPowerDenied, out string? networkId);
    bool TryGetSwivelMotionState(Component? swivelComponent, out MotionState motionState);
    bool TryTriggerSwivelAction(Component? swivelComponent, out bool powerDenied);
    bool TryTriggerSwivelBatch(
      IReadOnlyList<(Component Swivel, MechanismSwivelCommandKind Command)> commands,
      out int triggeredCount,
      out int powerDeniedCount);
    bool TryOpenUnifiedPanel(MechanismSwitch mechanismSwitch, bool openConfigTab, bool isToggle);

    bool TryReadStoredSwivelConfig(ZDO pieceZdo, out StoredSwivelCustomConfig? storedConfig);
    bool TryApplyStoredSwivelConfig(GameObject pieceGo, StoredSwivelCustomConfig storedConfig, out ISwivelController? swivelController);

    void CollectCandidateSwivels(List<SwivelCandidateTarget> results);
    bool ServerTryTriggerStationDockState(ZDO swivelZdo, bool isDocked);
    bool TryReconcileSwivelDockState(object swivelBridge, Func<ZDO, int, Vector3, bool> reconcileCallback);

    void CollectRetainedSwivelIds(
      Player localPlayer,
      HashSet<int> retainedSwivelIds,
      HashSet<int> retainedVehicleIds,
      Func<VehicleManager, bool> isVehicleActive,
      Func<VehicleManager, int> resolveVehicleId);
    bool ShouldRetainSwivelView(ZNetView znetView, ZDO zdo, HashSet<int> retainedSwivelIds);
    bool DoesAnyRetainedSwivelMatchZdo(ZDO zdo, HashSet<int> retainedSwivelIds);
  }

  /// <summary>
  /// Default no-op bridge used when <c>zolantris.SwivelMechanisms</c> is not installed.
  /// </summary>
  public sealed class NoOpSwivelRuntimeBridge : ISwivelRuntimeBridge
  {
    public static NoOpSwivelRuntimeBridge Instance { get; } = new NoOpSwivelRuntimeBridge();

    public bool IsActive => false;
    public bool IsSwivelPanelOpen => false;
    public int ActiveSwivelCount => 0;

    public bool IsSwivelParentActive(int persistentId) => false;

    public bool IsSwivelParent(ZDO? zdo)
    {
      if (zdo == null) return false;
      return zdo.GetInt(VehicleZdoVars.SwivelParentId) != 0;
    }

    public bool TryGetSwivelParentId(ZDO? zdo, out int parentId)
    {
      parentId = 0;
      if (zdo == null) return false;
      parentId = zdo.GetInt(VehicleZdoVars.SwivelParentId);
      return parentId != 0;
    }

    public void StartActivatePendingSwivelPieces(int parentId) { }
    public bool TryActivateSwivelChildPiece(ZNetView netView, ZDO zdo) => false;
    public bool IsColliderOnSwivel(Collider? collider) => false;
    public void ResetZdoScopedState() { }

    public Component? ResolveSwivelComponent(int persistentId) => null;
    public int GetSwivelPersistentId(Component? swivelComponent) => 0;

    public bool FindAllSwivelsWithinRange(Vector3 origin, out List<Component> nearbySwivels, out Component? closestSwivel)
    {
      nearbySwivels = new List<Component>();
      closestSwivel = null;
      return false;
    }

    public bool TryGetSwivelPowerStatus(Component? swivelComponent, out bool isPowerDenied, out string? networkId)
    {
      isPowerDenied = false;
      networkId = null;
      return false;
    }

    public bool TryGetSwivelMotionState(Component? swivelComponent, out MotionState motionState)
    {
      motionState = MotionState.AtStart;
      return false;
    }

    public bool TryTriggerSwivelAction(Component? swivelComponent, out bool powerDenied)
    {
      powerDenied = false;
      return false;
    }

    public bool TryTriggerSwivelBatch(
      IReadOnlyList<(Component Swivel, MechanismSwivelCommandKind Command)> commands,
      out int triggeredCount,
      out int powerDeniedCount)
    {
      triggeredCount = 0;
      powerDeniedCount = 0;
      return false;
    }

    public bool TryOpenUnifiedPanel(MechanismSwitch mechanismSwitch, bool openConfigTab, bool isToggle) => false;

    public bool TryReadStoredSwivelConfig(ZDO pieceZdo, out StoredSwivelCustomConfig? storedConfig)
    {
      storedConfig = null;
      return false;
    }

    public bool TryApplyStoredSwivelConfig(GameObject pieceGo, StoredSwivelCustomConfig storedConfig, out ISwivelController? swivelController)
    {
      swivelController = null;
      return false;
    }

    public void CollectCandidateSwivels(List<SwivelCandidateTarget> results) { }
    public bool ServerTryTriggerStationDockState(ZDO swivelZdo, bool isDocked) => false;
    public bool TryReconcileSwivelDockState(object swivelBridge, Func<ZDO, int, Vector3, bool> reconcileCallback) => false;

    public void CollectRetainedSwivelIds(
      Player localPlayer,
      HashSet<int> retainedSwivelIds,
      HashSet<int> retainedVehicleIds,
      Func<VehicleManager, bool> isVehicleActive,
      Func<VehicleManager, int> resolveVehicleId) { }

    public bool ShouldRetainSwivelView(ZNetView znetView, ZDO zdo, HashSet<int> retainedSwivelIds) => false;
    public bool DoesAnyRetainedSwivelMatchZdo(ZDO zdo, HashSet<int> retainedSwivelIds) => false;
  }

  /// <summary>
  /// Static registry for <see cref="ISwivelRuntimeBridge"/>.
  /// </summary>
  public static class SwivelRuntimeBridgeRegistry
  {
    private static readonly object SyncRoot = new object();
    private static ISwivelRuntimeBridge _current = NoOpSwivelRuntimeBridge.Instance;

    public static ISwivelRuntimeBridge Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsActive => Current.IsActive;

    public static event Action<ISwivelRuntimeBridge>? OnBridgeChanged;

    public static void Register(ISwivelRuntimeBridge bridge)
    {
      if (bridge == null) throw new ArgumentNullException(nameof(bridge));
      lock (SyncRoot)
      {
        _current = bridge;
      }
      OnBridgeChanged?.Invoke(bridge);
    }

    public static void Unregister(ISwivelRuntimeBridge bridge)
    {
      if (bridge == null) return;
      ISwivelRuntimeBridge next;
      lock (SyncRoot)
      {
        if (!ReferenceEquals(_current, bridge)) return;
        _current = NoOpSwivelRuntimeBridge.Instance;
        next = _current;
      }
      OnBridgeChanged?.Invoke(next);
    }

    public static void Reset()
    {
      ISwivelRuntimeBridge next;
      lock (SyncRoot)
      {
        _current = NoOpSwivelRuntimeBridge.Instance;
        next = _current;
      }
      OnBridgeChanged?.Invoke(next);
    }
  }
}
