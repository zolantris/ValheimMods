using System;
using System.Collections.Generic;

namespace ValheimVehicles.Services
{
  /// <summary>
  /// Pure identifier for a rope attachment endpoint (persistent target ID + attachment point index).
  /// </summary>
  public readonly struct RopeAttachmentTarget : IEquatable<RopeAttachmentTarget>
  {
    public int Id { get; }
    public byte Index { get; }

    public RopeAttachmentTarget(int id, byte index)
    {
      Id = id;
      Index = index;
    }

    public override int GetHashCode()
    {
      unchecked
      {
        return (Id * 397) ^ Index;
      }
    }

    public bool Equals(RopeAttachmentTarget other) => Id == other.Id && Index == other.Index;
    public override bool Equals(object? obj) => obj is RopeAttachmentTarget target && Equals(target);
    public static bool operator ==(RopeAttachmentTarget a, RopeAttachmentTarget b) => a.Equals(b);
    public static bool operator !=(RopeAttachmentTarget a, RopeAttachmentTarget b) => !a.Equals(b);
  }
}

namespace ValheimVehicles.Serialization
{
/// <summary>
/// Serializable rope connection endpoint targeting another piece's persistent ID.
/// </summary>
[Serializable]
public class StoredRopeConnection
{
  public int TargetPersistentId;
  public byte AttachmentIndex;
}

/// <summary>
/// Serializable rope anchor data for vehicle save/load.
/// Must remain pure data with no Unity engine or game object references.
/// </summary>
[Serializable]
public class StoredRopeData
{
  public List<StoredRopeConnection> Connections = new();
}
}
