using System;

namespace ValheimVehicles.SharedScripts.Logistics
{
  public static class LogisticsPrefabNames
  {
    public const string SupplyCrate = "ValheimVehicles_LogisticsCrate_Supply";
    public const string DemandCrate = "ValheimVehicles_LogisticsCrate_Demand";
    public const string BufferCrate = "ValheimVehicles_LogisticsCrate_Buffer";

    public static bool IsLogisticsPrefab(string? prefabName)
    {
      return TryGetRoleFromPrefabName(prefabName, out _);
    }

    public static bool TryGetRoleFromPrefabName(string? prefabName, out LogisticsCrateRole role)
    {
      if (!string.IsNullOrEmpty(prefabName))
      {
        if (prefabName!.StartsWith(SupplyCrate, StringComparison.Ordinal))
        {
          role = LogisticsCrateRole.Supply;
          return true;
        }
        if (prefabName.StartsWith(DemandCrate, StringComparison.Ordinal))
        {
          role = LogisticsCrateRole.Demand;
          return true;
        }
        if (prefabName.StartsWith(BufferCrate, StringComparison.Ordinal))
        {
          role = LogisticsCrateRole.Buffer;
          return true;
        }
      }

      role = LogisticsCrateRole.Supply;
      return false;
    }

    public static string GetPrefabNameForRole(LogisticsCrateRole role)
    {
      return role switch
      {
        LogisticsCrateRole.Supply => SupplyCrate,
        LogisticsCrateRole.Demand => DemandCrate,
        LogisticsCrateRole.Buffer => BufferCrate,
        _ => SupplyCrate
      };
    }
  }
}

