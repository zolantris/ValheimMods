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
    var isAdmin = provider != null && provider.IsLocalPlayerAdmin();
    return isAdmin
      ? new AdminGateBadge(true, true, AdminBadgeText)
      : new AdminGateBadge(false, false, AdminOnlyBadgeText);
  }
}

[ExcludeFromCodeCoverage]
public sealed class SynchronizationManagerAdminProvider : IAdminPermissionProvider
{
  public static readonly SynchronizationManagerAdminProvider Instance = new();

  public bool IsLocalPlayerAdmin()
  {
    return SynchronizationManager.Instance != null && SynchronizationManager.Instance.PlayerIsAdmin;
  }
}
