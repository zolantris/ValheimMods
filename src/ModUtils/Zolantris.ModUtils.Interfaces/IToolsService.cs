// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Minimal hauling rope anchor contract implemented by VehicleTools' rope anchor component
  /// so VehicleCore's movement controller can haul vehicles without referencing concrete tool types.
  /// </summary>
  public interface IVehicleHaulAnchor
  {
    Transform AnchorTransform { get; }
    Transform? AttachPoint { get; }
    void StopHauling();
  }

  /// <summary>
  /// Cross-mod soft-dependency bridge allowing VehicleCore to coordinate with VehicleTools
  /// (harness, dock anchors, rope ladders, and rope persistence) without a hard DLL reference.
  /// </summary>
  public interface IToolsService
  {
    bool IsToolsModuleActive { get; }

    bool ShouldSuppressFallDamage(object? player);
    void AddDockPoint(Component? childDockAnchor, Component? parentDockAnchor);
    void RemoveAllRopes(Component? dockAnchor);
    bool IsDockAnchor(Component? component, out Component? dockAnchor);
    bool TryRegisterLadder(Component? component, object piecesController);
    bool TryUnregisterLadder(Component? component, object piecesController);
    bool IsLadderGameObject(GameObject? go);
    bool TryRedirectDraggedRopeHover(ref GameObject? hover);
    bool TryStepOffLadder(Transform? attachPointParent, object? player);
    bool TryMoveOnLadder(Transform? attachPointParent, object? player, float moveZ);
    bool TryCapturePieceRopeTargets(GameObject? pieceGo, out List<(int TargetId, byte AttachmentIndex)>? targets);
    bool TryCaptureRopeAnchor(GameObject? pieceGo, out Component? ropeAnchor);
    void ApplySerializedRopes(Component? ropeAnchor, IReadOnlyList<(int TargetId, byte AttachmentIndex)> targets);
    bool TryGetDockAttachPoint(Component? dockAnchor, out Transform? attachPoint);
  }

  /// <summary>
  /// Default no-op <see cref="IToolsService"/> when <c>zolantris.VehicleTools</c> is not installed.
  /// </summary>
  public sealed class NoOpToolsService : IToolsService
  {
    public static NoOpToolsService Instance { get; } = new NoOpToolsService();

    public bool IsToolsModuleActive => false;
    public bool ShouldSuppressFallDamage(object? player) => false;
    public void AddDockPoint(Component? childDockAnchor, Component? parentDockAnchor) { }
    public void RemoveAllRopes(Component? dockAnchor) { }

    public bool IsDockAnchor(Component? component, out Component? dockAnchor)
    {
      dockAnchor = null;
      return false;
    }

    public bool TryRegisterLadder(Component? component, object piecesController) => false;
    public bool TryUnregisterLadder(Component? component, object piecesController) => false;
    public bool IsLadderGameObject(GameObject? go) => false;
    public bool TryRedirectDraggedRopeHover(ref GameObject? hover) => false;
    public bool TryStepOffLadder(Transform? attachPointParent, object? player) => false;
    public bool TryMoveOnLadder(Transform? attachPointParent, object? player, float moveZ) => false;

    public bool TryCapturePieceRopeTargets(GameObject? pieceGo, out List<(int TargetId, byte AttachmentIndex)>? targets)
    {
      targets = null;
      return false;
    }

    public bool TryCaptureRopeAnchor(GameObject? pieceGo, out Component? ropeAnchor)
    {
      ropeAnchor = null;
      return false;
    }

    public void ApplySerializedRopes(Component? ropeAnchor, IReadOnlyList<(int TargetId, byte AttachmentIndex)> targets) { }

    public bool TryGetDockAttachPoint(Component? dockAnchor, out Transform? attachPoint)
    {
      attachPoint = dockAnchor != null ? dockAnchor.transform : null;
      return attachPoint != null;
    }
  }

  /// <summary>
  /// Static service locator for <see cref="IToolsService"/>.
  /// </summary>
  public static class ToolsServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static IToolsService _current = NoOpToolsService.Instance;

    public static IToolsService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsToolsModuleActive => Current.IsToolsModuleActive;

    public static event Action<IToolsService>? OnServiceChanged;

    public static void Register(IToolsService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));
      lock (SyncRoot)
      {
        _current = service;
      }
      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(IToolsService service)
    {
      if (service == null) return;
      IToolsService next;
      lock (SyncRoot)
      {
        if (!ReferenceEquals(_current, service)) return;
        _current = NoOpToolsService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }

    public static void Reset()
    {
      IToolsService next;
      lock (SyncRoot)
      {
        _current = NoOpToolsService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }
  }
}
