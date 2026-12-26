using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;

namespace ValheimVehicles.UI.State;

public interface IAdminPermissionProvider
{
  bool IsLocalPlayerAdmin();
}

public readonly struct AdminGateBadge
{
  public bool IsInteractable { get; }
  public bool IsAdmin { get; }
  public string BadgeText { get; }

  public AdminGateBadge(bool isInteractable, bool isAdmin, string badgeText)
  {
    IsInteractable = isInteractable;
    IsAdmin = isAdmin;
    BadgeText = badgeText;
  }
}

public static class VehicleAdminGate
{
  public const string AdminBadgeText = "[Admin]";
  public const string AdminOnlyBadgeText = "[Admin Only]";

  public static AdminGateBadge Evaluate(IAdminPermissionProvider? provider)
  {
    var isAdmin = LocalAdminPermission.IsLocalPlayerAdmin(provider);
    return isAdmin
      ? new AdminGateBadge(true, true, AdminBadgeText)
      : new AdminGateBadge(false, false, AdminOnlyBadgeText);
  }

  public static bool CanRunPrivilegedCommand(
    bool allowForNonAdmins,
    bool hasLocalPlayer,
    bool hasZNet,
    bool isServerOrHost,
    bool isSyncedAdmin)
  {
    if (allowForNonAdmins)
    {
      return true;
    }

    if (!hasLocalPlayer || !hasZNet)
    {
      return false;
    }

    return isServerOrHost || isSyncedAdmin;
  }
}

public static class LocalAdminPermission
{
  private static bool? _fakeAdminOverride;

  public static bool? FakeAdminOverride => _fakeAdminOverride;

  public static void SetFakeAdmin(bool? isAdmin)
  {
    _fakeAdminOverride = isAdmin;
  }

  public static bool IsAdmin(bool synchronizedIsAdmin)
  {
    return _fakeAdminOverride ?? synchronizedIsAdmin;
  }

  public static bool IsLocalPlayerAdmin(IAdminPermissionProvider? provider)
  {
    var synchronizedIsAdmin = provider != null && provider.IsLocalPlayerAdmin();
    return IsAdmin(synchronizedIsAdmin);
  }
}

public sealed class SynchronizationManagerAdminProvider : IAdminPermissionProvider
{
  public static readonly SynchronizationManagerAdminProvider Instance = new();

  [ExcludeFromCodeCoverage(Justification = "Runtime-only Jotunn SynchronizationManager singleton adapter.")]
  public bool IsLocalPlayerAdmin()
  {
    return SynchronizationManager.Instance != null &&
           SynchronizationManager.Instance.PlayerIsAdmin;
  }
}
