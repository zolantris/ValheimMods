// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace PowerSystem.Enums
{
  /// <summary>
  /// Geometry type projected by a PowerSystem shield emitter.
  /// </summary>
  public enum PowerShieldType
  {
    Dome = 0,
    Rectangle4x4 = 1,
    Rectangle8x8 = 2,
    Custom = 3
  }

  /// <summary>
  /// Combat pass-through rule for attacks interacting with a deployed shield.
  /// </summary>
  public enum PowerShieldAttackMode
  {
    BlockBothSides = 0,
    AllowInteriorAttacks = 1
  }

  /// <summary>
  /// Operational lifecycle state of a PowerSystem shield emitter.
  /// </summary>
  public enum PowerShieldState
  {
    Disabled = 0,
    Unpowered = 1,
    Active = 2,
    Overloaded = 3
  }
}
