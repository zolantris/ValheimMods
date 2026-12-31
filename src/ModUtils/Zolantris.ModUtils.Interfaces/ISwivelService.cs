// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod soft-dependency bridge exposing basic status queries for the standalone
  /// <c>zolantris.SwivelMechanisms</c> package without requiring a hard DLL reference.
  /// </summary>
  public interface ISwivelService
  {
    bool IsSwivelModuleActive { get; }
    bool IsSwivelPanelOpen { get; }
  }

  /// <summary>
  /// Default no-op <see cref="ISwivelService"/> when <c>zolantris.SwivelMechanisms</c> is not installed.
  /// </summary>
  public sealed class NoOpSwivelService : ISwivelService
  {
    public static NoOpSwivelService Instance { get; } = new NoOpSwivelService();

    public bool IsSwivelModuleActive => false;
    public bool IsSwivelPanelOpen => false;
  }

  /// <summary>
  /// Static service locator for <see cref="ISwivelService"/>.
  /// </summary>
  public static class SwivelServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static ISwivelService _current = NoOpSwivelService.Instance;

    public static ISwivelService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsSwivelModuleActive => Current.IsSwivelModuleActive;

    public static event Action<ISwivelService>? OnServiceChanged;

    public static void Register(ISwivelService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));
      lock (SyncRoot)
      {
        _current = service;
      }
      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(ISwivelService service)
    {
      if (service == null) return;
      ISwivelService next;
      lock (SyncRoot)
      {
        if (!ReferenceEquals(_current, service)) return;
        _current = NoOpSwivelService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }

    public static void Reset()
    {
      ISwivelService next;
      lock (SyncRoot)
      {
        _current = NoOpSwivelService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }
  }
}
