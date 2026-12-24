using System;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Pure C# value key representing a Valheim <c>ZDOID</c> (UserID + ID) without Unity/Valheim runtime coupling.
  /// </summary>
  public readonly struct VehicleZdoKey : IEquatable<VehicleZdoKey>
  {
    public static readonly VehicleZdoKey None = new(0L, 0U);

    public readonly long UserId;
    public readonly uint Id;

    public bool IsNone => UserId == 0L && Id == 0U;

    public VehicleZdoKey(long userId, uint id)
    {
      UserId = userId;
      Id = id;
    }

    public bool Equals(VehicleZdoKey other) => UserId == other.UserId && Id == other.Id;

    public override bool Equals(object? obj) => obj is VehicleZdoKey other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(UserId, Id);

    public static bool operator ==(VehicleZdoKey left, VehicleZdoKey right) => left.Equals(right);

    public static bool operator !=(VehicleZdoKey left, VehicleZdoKey right) => !left.Equals(right);

    public override string ToString() => $"{UserId}:{Id}";
  }
}
