using System;
using System.Collections.Generic;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# grace-period tracker for character transitions between adjacent WaterZones.
/// Prevents 1-frame buoyancy spikes when Unity fires OnTriggerExit before OnTriggerEnter
/// across touching or narrowly separated water masks.
/// </summary>
public sealed class WaterZoneTransitionCore<TKey> where TKey : notnull
{
  public const float DefaultExitGraceSeconds = 0.15f;

  private readonly Dictionary<TKey, float> _pendingExitDeadlines = new();

  public int PendingCount => _pendingExitDeadlines.Count;

  public void SchedulePendingExit(TKey key, float now, float graceSeconds = DefaultExitGraceSeconds)
  {
    var safeGrace = float.IsNaN(graceSeconds) || float.IsInfinity(graceSeconds) || graceSeconds < 0f
      ? 0f
      : graceSeconds;
    _pendingExitDeadlines[key] = now + safeGrace;
  }

  public bool CancelPendingExit(TKey key)
  {
    return _pendingExitDeadlines.Remove(key);
  }

  public bool HasPendingExit(TKey key)
  {
    return _pendingExitDeadlines.ContainsKey(key);
  }

  public bool IsInGracePeriod(TKey key, float now)
  {
    return _pendingExitDeadlines.TryGetValue(key, out var deadline) && now < deadline;
  }

  /// <summary>
  /// Collects and removes all keys whose exit grace period has expired at <paramref name="now"/>.
  /// Reuses <paramref name="expiredBuffer"/> to avoid per-frame allocations.
  /// </summary>
  public int CollectExpired(float now, List<TKey> expiredBuffer)
  {
    if (expiredBuffer == null) throw new ArgumentNullException(nameof(expiredBuffer));
    expiredBuffer.Clear();

    if (_pendingExitDeadlines.Count == 0)
    {
      return 0;
    }

    foreach (var pair in _pendingExitDeadlines)
    {
      if (now >= pair.Value)
      {
        expiredBuffer.Add(pair.Key);
      }
    }

    for (var i = 0; i < expiredBuffer.Count; i++)
    {
      _pendingExitDeadlines.Remove(expiredBuffer[i]);
    }

    return expiredBuffer.Count;
  }

  public void Clear()
  {
    _pendingExitDeadlines.Clear();
  }
}
