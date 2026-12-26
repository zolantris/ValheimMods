using System;
using System.Collections.Generic;
using System.IO;
using ValheimVehicles.Services;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Pure serialization, binary payload encoding/decoding, and persistent-ID remapping
/// helpers for vehicle rope connections.
/// </summary>
public static class StoredRopeDataSerializer
{
  public const byte CurrentBinaryVersion = 2;

  /// <summary>
  /// Converts runtime rope attachment targets into a serializable <see cref="StoredRopeData"/>.
  /// Returns null when there are no valid (non-zero) targets to serialize.
  /// </summary>
  public static StoredRopeData? FromTargets(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    if (targets == null || targets.Count == 0)
    {
      return null;
    }

    var connections = new List<StoredRopeConnection>();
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

    return connections.Count == 0
      ? null
      : new StoredRopeData { Connections = connections };
  }

  /// <summary>
  /// Remaps saved rope target persistent IDs to newly instantiated piece persistent IDs.
  /// Unresolved targets (such as land/dock anchors outside the vehicle), self-targets,
  /// and duplicate entries are skipped.
  /// </summary>
  public static List<RopeAttachmentTarget> RemapConnections(
    StoredRopeData? ropeData,
    IReadOnlyDictionary<int, int>? persistentIdMap,
    int selfNewPersistentId = 0)
  {
    var result = new List<RopeAttachmentTarget>();
    if (ropeData?.Connections == null ||
        ropeData.Connections.Count == 0 ||
        persistentIdMap == null ||
        persistentIdMap.Count == 0)
    {
      return result;
    }

    var seen = new HashSet<RopeAttachmentTarget>();

    for (var i = 0; i < ropeData.Connections.Count; i++)
    {
      var connection = ropeData.Connections[i];
      if (connection == null || connection.TargetPersistentId == 0)
      {
        continue;
      }

      if (!persistentIdMap.TryGetValue(connection.TargetPersistentId, out var newTargetId) ||
          newTargetId == 0)
      {
        continue;
      }

      if (selfNewPersistentId != 0 && newTargetId == selfNewPersistentId)
      {
        continue;
      }

      var target = new RopeAttachmentTarget(newTargetId, connection.AttachmentIndex);
      if (seen.Add(target))
      {
        result.Add(target);
      }
    }

    return result;
  }

  /// <summary>
  /// Encodes rope attachment targets into the version-2 binary ZDO payload format:
  /// [byte version=2] followed by [int targetId][byte attachmentIndex] pairs.
  /// </summary>
  public static byte[] EncodeTargets(IReadOnlyList<RopeAttachmentTarget>? targets)
  {
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    writer.Write(CurrentBinaryVersion);

    if (targets != null)
    {
      for (var i = 0; i < targets.Count; i++)
      {
        writer.Write(targets[i].Id);
        writer.Write(targets[i].Index);
      }
    }

    return stream.ToArray();
  }

  /// <summary>
  /// Decodes version-2 binary ZDO rope payloads into <see cref="RopeAttachmentTarget"/> entries.
  /// Returns an empty list for null, empty, unsupported-version, or truncated payloads.
  /// </summary>
  public static List<RopeAttachmentTarget> DecodeTargetsV2(byte[]? payload)
  {
    var result = new List<RopeAttachmentTarget>();
    if (payload == null || payload.Length < 1)
    {
      return result;
    }

    using var stream = new MemoryStream(payload);
    using var reader = new BinaryReader(stream);

    var version = reader.ReadByte();
    if (version < CurrentBinaryVersion)
    {
      return result;
    }

    // Each v2 entry is 4 bytes (int) + 1 byte (byte) = 5 bytes.
    while (stream.Length - stream.Position >= 5)
    {
      var id = reader.ReadInt32();
      var index = reader.ReadByte();
      result.Add(new RopeAttachmentTarget(id, index));
    }

    return result;
  }
}
