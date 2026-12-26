// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using ValheimVehicles.Services;
using Zolantris.ModUtils;

namespace ValheimVehicles
{
  /// <summary>
  /// Public ABI version guard for <c>zolantris.VehicleCore</c> (Section 0.4.1).
  /// Add-ons check <see cref="ValidateCompatibility"/> on <c>Awake()</c> to surface a clear
  /// incompatibility notice in <see cref="ModMessageCatalog"/> and logs instead of crashing mid-game.
  /// </summary>
  public static class VehicleCoreApi
  {
    public const int MajorVersion = 7;
    public const string PluginGuid = "zolantris.VehicleCore";
    public const string PackageId = "zolantris-VehicleCore";

    public static bool ValidateCompatibility(
      string addonName,
      int expectedMajorVersion,
      out string? errorMessage)
    {
      errorMessage = null;
      var safeAddon = string.IsNullOrWhiteSpace(addonName) ? "UnknownAddon" : addonName.Trim();

      if (expectedMajorVersion == MajorVersion)
      {
        return true;
      }

      errorMessage =
        $"ABI mismatch for '{safeAddon}': expects VehicleCore major v{expectedMajorVersion}, but loaded VehicleCore is major v{MajorVersion}. Update all vehicle-family packages together.";

      LoggerProvider.LogError($"[VehicleCoreApi] {errorMessage}");
      ModMessageCatalog.RegisterRuntimeMessage(new ModMessage(
        $"abi-mismatch-{safeAddon.ToLowerInvariant()}-v{expectedMajorVersion}",
        $"Version mismatch: {safeAddon}",
        errorMessage));

      return false;
    }
  }
}
