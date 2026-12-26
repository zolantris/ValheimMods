// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
namespace ValheimVehicles.SharedScripts
{
  public enum AnchorState
  {
    Idle, // No action is taking place.

    Lowering, // The anchor is in the process of being dropped.
    Anchored, // The anchor is fully dropped, at the target position.

    Reeling, // The anchor is being reeled back in.
    Recovered // The anchor is fully reeled back in to its starting position.
  }
}
