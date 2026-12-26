// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Static service locator for the active <see cref="IPowerService"/>.
  /// Defaults to <see cref="FreeEnergyPowerService.Instance"/> when PowerSystem is not installed,
  /// and replays any pre-registered <see cref="IPowerClusterParticipant"/> descriptors when a real
  /// power service registers so load order between soft-dependent mods never matters.
  /// </summary>
  public static class PowerServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<int, IPowerClusterParticipant> RegisteredParticipants =
      new Dictionary<int, IPowerClusterParticipant>();

    private static IPowerService _current = FreeEnergyPowerService.Instance;

    public static IPowerService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsPowerSystemActive => Current.IsPowerSystemActive;

    public static event Action<IPowerService>? OnServiceChanged;

    public static void Register(IPowerService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));

      List<IPowerClusterParticipant> snapshot;
      lock (SyncRoot)
      {
        _current = service;
        snapshot = new List<IPowerClusterParticipant>(RegisteredParticipants.Values);
      }

      for (var i = 0; i < snapshot.Count; i++)
      {
        service.RegisterClusterParticipant(snapshot[i]);
      }

      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(IPowerService service)
    {
      if (service == null) return;

      bool changed;
      lock (SyncRoot)
      {
        changed = ReferenceEquals(_current, service);
        if (changed)
        {
          _current = FreeEnergyPowerService.Instance;
        }
      }

      if (changed)
      {
        OnServiceChanged?.Invoke(FreeEnergyPowerService.Instance);
      }
    }

    public static void RegisterClusterParticipant(IPowerClusterParticipant participant)
    {
      if (participant == null) throw new ArgumentNullException(nameof(participant));

      IPowerService active;
      lock (SyncRoot)
      {
        RegisteredParticipants[participant.PrefabHash] = participant;
        active = _current;
      }

      active.RegisterClusterParticipant(participant);
    }

    public static bool UnregisterClusterParticipant(int prefabHash)
    {
      IPowerService active;
      bool removed;
      lock (SyncRoot)
      {
        removed = RegisteredParticipants.Remove(prefabHash);
        active = _current;
      }

      active.UnregisterClusterParticipant(prefabHash);
      return removed;
    }

    public static bool TryGetClusterParticipant(int prefabHash, out IPowerClusterParticipant? participant)
    {
      lock (SyncRoot)
      {
        return RegisteredParticipants.TryGetValue(prefabHash, out participant);
      }
    }

    public static IReadOnlyCollection<IPowerClusterParticipant> GetRegisteredClusterParticipants()
    {
      lock (SyncRoot)
      {
        return new List<IPowerClusterParticipant>(RegisteredParticipants.Values);
      }
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        RegisteredParticipants.Clear();
        FreeEnergyPowerService.Instance.ClearParticipants();
        _current = FreeEnergyPowerService.Instance;
        OnServiceChanged = null;
      }
    }
  }
}
