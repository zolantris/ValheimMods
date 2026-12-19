using System;
using System.Collections.Generic;

namespace ValheimVehicles.Serialization;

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
