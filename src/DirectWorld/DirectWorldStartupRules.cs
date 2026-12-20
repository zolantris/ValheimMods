namespace DirectWorld;

public enum DirectWorldRole
{
  Disabled,
  ClientJoin,
  LanHost
}

public static class DirectWorldStartupRules
{
  public static bool CanStart(
    bool enabled,
    DirectWorldRole role,
    string playerName,
    string worldName)
  {
    if (!enabled || string.IsNullOrWhiteSpace(playerName)) return false;
    if (role == DirectWorldRole.ClientJoin) return true;
    return role == DirectWorldRole.LanHost && !string.IsNullOrWhiteSpace(worldName);
  }
}
