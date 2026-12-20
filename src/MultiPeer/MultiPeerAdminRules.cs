using System;
using System.Collections.Generic;

namespace MultiPeer;

public static class MultiPeerAdminRules
{
  public static string Key(string platformId, string character)
  {
    return $"{platformId}|{character}".ToLowerInvariant();
  }

  public static bool TryGetPermission(
    IReadOnlyDictionary<string, bool> policies,
    string platformId,
    string character,
    out bool isAdmin)
  {
    return policies.TryGetValue(Key(platformId, character), out isAdmin);
  }
}
