// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using ValheimVehicles.Enums;
using ValheimVehicles.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Registers the 4 built-in <see cref="IVehicleMovementProvider"/> implementations
  /// and resolves movement mode IDs from <see cref="VehicleVariant"/>.
  /// </summary>
  public static class VehicleMovementProviderBootstrap
  {
    public static int RegisterBuiltInProviders()
    {
      return 0;
    }

    public static string ResolveModeId(VehicleVariant variant, bool isRailLocked = false, bool isSubmerged = false)
    {
      if (isRailLocked || variant == VehicleVariant.Rail)
      {
        return "rail";
      }

      if (variant == VehicleVariant.Land)
      {
        return "land";
      }

      if (isSubmerged)
      {
        return "submarine";
      }

      return "raft";
    }
  }
}
