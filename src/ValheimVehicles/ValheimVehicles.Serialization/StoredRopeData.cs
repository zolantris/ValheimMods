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
/// Must be serializable data only. No Game references or Unity APIs.
/// </summary>
[Serializable]
public class StoredRopeData
{
  public List<StoredRopeConnection> Connections = new();
}
