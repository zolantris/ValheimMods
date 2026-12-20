using System.Collections.Generic;
using System.Linq;

namespace MultiPeer;

public static class LocationIdCompatibility
{
  public static List<string> Normalize(IEnumerable<string?>? names)
  {
    return names?
      .Where(name => !string.IsNullOrWhiteSpace(name))
      .Select(name => name!)
      .Distinct()
      .OrderBy(name => name)
      .ToList() ?? new List<string>();
  }
}
