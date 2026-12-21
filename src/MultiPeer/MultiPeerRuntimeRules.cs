using System;
using System.Globalization;

namespace MultiPeer;

public static class MultiPeerRuntimeRules
{
  public static bool UsesFakePeer(bool enabled, bool fakePeer)
  {
    return enabled && fakePeer;
  }

  public static long ValidateFakePeerId(bool enabled, bool fakePeer, long fakePeerId)
  {
    if (!UsesFakePeer(enabled, fakePeer)) return fakePeerId;
    if (fakePeerId == 0)
      throw new ArgumentException("FakePeerId must be non-zero when MultiPeer fake mode is enabled.");
    return fakePeerId;
  }

  /// <summary>
  /// Returns a deterministic, non-zero ZDO session ID for the given peer and connection generation.
  /// Generation 1 returns <paramref name="baseFakePeerId"/> unchanged; subsequent reconnects
  /// derive a fresh distinct ID so new ZDOIDs (starting at m_nextUid = 1) never collide with
  /// stale ZDOs from the previous session after logout/relogin.
  /// </summary>
  public static long ComputeSessionId(long baseFakePeerId, int connectionGeneration)
  {
    if (baseFakePeerId == 0)
      throw new ArgumentException("baseFakePeerId must be non-zero.", nameof(baseFakePeerId));

    if (connectionGeneration <= 1)
      return baseFakePeerId;

    unchecked
    {
      ulong x = (ulong)baseFakePeerId + ((ulong)(uint)connectionGeneration * 0x9E3779B97F4A7C15UL);
      x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
      x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
      x ^= x >> 31;
      var result = (long)x;
      if (result == 0 || result == baseFakePeerId)
        result = baseFakePeerId ^ 0x5A5A5A5A5A5A5A5AL;
      return result == 0 ? 1L : result;
    }
  }

  public static int ValidateTimeout(int timeoutSeconds)
  {
    if (timeoutSeconds < 5 || timeoutSeconds > 600)
      throw new ArgumentOutOfRangeException(
        nameof(timeoutSeconds),
        "MultiPeer timeout must be between 5 and 600 seconds.");
    return timeoutSeconds;
  }

  public static bool ParseBoolean(string? raw, bool fallback)
  {
    if (string.IsNullOrWhiteSpace(raw)) return fallback;
    return raw == "1" ||
           raw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
           raw.Equals("yes", StringComparison.OrdinalIgnoreCase);
  }

  public static long ParseLong(string? raw, long fallback)
  {
    return long.TryParse(
      raw,
      NumberStyles.Integer,
      CultureInfo.InvariantCulture,
      out var value)
      ? value
      : fallback;
  }

  public static int ParseInt(string? raw, int fallback)
  {
    return int.TryParse(
      raw,
      NumberStyles.Integer,
      CultureInfo.InvariantCulture,
      out var value)
      ? value
      : fallback;
  }
}
