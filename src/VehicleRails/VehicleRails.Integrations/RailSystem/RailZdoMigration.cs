using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Runtime ZDO adapter for migrating legacy "VV_Rail*" keys to "ValheimVehicles_Rail*" keys.
/// </summary>
public static class RailZdoMigration
{
  public static IRailZdoKeyStore CreateAdapter(ZDO zdo) => ValheimZdoKeyStoreAdapter.Create(zdo);

  public static int MigrateIfNeeded(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return 0;
    return LegacyZdoKeyMapper.MigrateRailKeys(ValheimZdoKeyStoreAdapter.Create(zdo));
  }
}
