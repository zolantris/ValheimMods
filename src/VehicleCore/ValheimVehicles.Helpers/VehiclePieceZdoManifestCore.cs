using System;
using System.Collections.Generic;
using System.IO;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure C# binary codec for storing a vehicle's actual piece <see cref="ZDOID"/> manifest
/// directly on the vehicle ZDO (excluding temp pieces and characters).
/// Wire format (little-endian): [int32 count] followed by count * ([int64 UserID][uint32 ID]).
/// </summary>
public static class VehiclePieceZdoManifestCore
{
  public const int HeaderBytes = sizeof(int);
  public const int EntryBytes = sizeof(long) + sizeof(uint);
  public const int MaxEntries = 100_000;

  public static byte[] Serialize(IEnumerable<ZDOID>? ids)
  {
    var unique = new List<ZDOID>();
    if (ids != null)
    {
      var seen = new HashSet<ZDOID>();
      foreach (var id in ids)
      {
        if (id == ZDOID.None) continue;
        if (seen.Add(id))
        {
          unique.Add(id);
        }
      }
    }

    var byteCount = HeaderBytes + unique.Count * EntryBytes;
    using var ms = new MemoryStream(byteCount);
    using var writer = new BinaryWriter(ms);
    writer.Write(unique.Count);
    for (var i = 0; i < unique.Count; i++)
    {
      var id = unique[i];
      writer.Write(id.UserID);
      writer.Write(id.ID);
    }

    return ms.ToArray();
  }

  public static bool TryDeserialize(byte[]? data, List<ZDOID> output)
  {
    if (output == null) throw new ArgumentNullException(nameof(output));
    output.Clear();

    if (data == null || data.Length < HeaderBytes)
      return false;

    using var ms = new MemoryStream(data, writable: false);
    using var reader = new BinaryReader(ms);
    var count = reader.ReadInt32();
    if (count < 0 || count > MaxEntries)
      return false;

    var expectedBytes = (long)HeaderBytes + (long)count * EntryBytes;
    if (data.Length < expectedBytes)
      return false;

    if (count == 0)
      return true;

    if (output.Capacity < count)
    {
      output.Capacity = count;
    }

    var seen = new HashSet<ZDOID>(count);
    for (var i = 0; i < count; i++)
    {
      var userId = reader.ReadInt64();
      var objectId = reader.ReadUInt32();
      var zdoid = new ZDOID(userId, objectId);
      if (zdoid == ZDOID.None) continue;
      if (seen.Add(zdoid))
      {
        output.Add(zdoid);
      }
    }

    return true;
  }

  public static int MergeInto(byte[]? data, ISet<ZDOID>? destination)
  {
    if (destination == null || data == null || data.Length < HeaderBytes)
      return 0;

    var buffer = new List<ZDOID>();
    if (!TryDeserialize(data, buffer))
      return 0;

    var added = 0;
    for (var i = 0; i < buffer.Count; i++)
    {
      if (destination.Add(buffer[i]))
      {
        added++;
      }
    }

    return added;
  }
}
