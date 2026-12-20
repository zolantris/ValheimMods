using System;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  public static class FabricationHologramSyncCore
  {
    public static bool ShouldRebuildBlueprint(string? loadedHash, string? selectedHash, bool hasRenderedMeshes)
    {
      var selected = selectedHash ?? string.Empty;
      var loaded = loadedHash ?? string.Empty;
      if (string.Equals(loaded, selected, StringComparison.Ordinal))
        return !string.IsNullOrEmpty(selected) && !hasRenderedMeshes;

      return true;
    }
  }
}
