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
