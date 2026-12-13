using System;
using System.Collections.Generic;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Serializable representation of a single rope connection endpoint.
/// </summary>
[Serializable]
public class StoredRopeConnection
{
  public int TargetPersistentId;
  public byte AttachmentIndex;
}

/// <summary>
/// Serializable rope connection data for a <see cref="ValheimVehicles.Components.RopeAnchorComponent"/>.
/// Must remain pure data with no Unity engine or game object references.
/// </summary>
[Serializable]
public class StoredRopeData
{
  public List<StoredRopeConnection> Connections = new();
}
