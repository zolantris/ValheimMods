using System.Collections.Generic;
using ValheimVehicles.Services;

namespace ValheimVehicles.Serialization;

public static class StoredRopeDataExtensions
{
  /// <summary>
  /// Converts runtime rope attachment targets into serializable <see cref="StoredRopeData"/>.
  /// Returns <c>null</c> when there are no valid (non-zero ID) targets so JSON stays clean.
  /// </summary>
  public static StoredRopeData? FromTargets(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    if (targets == null || targets.Count == 0)
    {
      return null;
    }

    var connections = new List<StoredRopeConnection>(targets.Count);
    var seen = new HashSet<RopeAttachmentTarget>();

    for (var i = 0; i < targets.Count; i++)
    {
      var target = targets[i];
      if (target.Id == 0 || !seen.Add(target))
      {
        continue;
      }

      connections.Add(new StoredRopeConnection
      {
        TargetPersistentId = target.Id,
        AttachmentIndex = target.Index
      });
    }

    if (connections.Count == 0)
    {
      return null;
    }

    return new StoredRopeData
    {
      Connections = connections
    };
  }

  /// <summary>
  /// Remaps serialized rope connections from saved persistent IDs to newly spawned persistent IDs.
  /// Connections whose target persistent ID is not present in <paramref name="oldToNewPersistentIdMap"/>
  /// (for example, external world/dock targets) are skipped.
  /// </summary>
  public static List<RopeAttachmentTarget> RemapTargets(
    StoredRopeData? ropeData,
    IReadOnlyDictionary<int, int>? oldToNewPersistentIdMap)
  {
    var remapped = new List<RopeAttachmentTarget>();
    if (ropeData?.Connections == null ||
        ropeData.Connections.Count == 0 ||
        oldToNewPersistentIdMap == null ||
        oldToNewPersistentIdMap.Count == 0)
    {
      return remapped;
    }

    var seen = new HashSet<RopeAttachmentTarget>();

    for (var i = 0; i < ropeData.Connections.Count; i++)
    {
      var connection = ropeData.Connections[i];
      if (connection == null || connection.TargetPersistentId == 0)
      {
        continue;
      }

      if (!oldToNewPersistentIdMap.TryGetValue(connection.TargetPersistentId, out var newTargetId) ||
          newTargetId == 0)
      {
        continue;
      }

      var target = new RopeAttachmentTarget(newTargetId, connection.AttachmentIndex);
      if (seen.Add(target))
      {
        remapped.Add(target);
      }
    }

    return remapped;
  }
}
