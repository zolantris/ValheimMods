using System.IO;
using UnityEngine;

namespace ValheimVehicles.Serialization;

/// <summary>
/// Pure, null-safe RGBA float binary codec for sail ZDO color fields.
/// </summary>
public static class StoredSailColorCodec
{
  private const int ColorByteLength = 16; // 4 * sizeof(float)

  public static Color DecodeColor(byte[]? bytes)
  {
    if (bytes == null || bytes.Length < ColorByteLength)
    {
      return Color.white;
    }

    using var stream = new MemoryStream(bytes);
    using var reader = new BinaryReader(stream);
    var r = reader.ReadSingle();
    var g = reader.ReadSingle();
    var b = reader.ReadSingle();
    var a = reader.ReadSingle();
    return new Color(r, g, b, a);
  }

  public static byte[] EncodeColor(Color inputColor)
  {
    using var stream = new MemoryStream(ColorByteLength);
    using var writer = new BinaryWriter(stream);
    writer.Write(inputColor.r);
    writer.Write(inputColor.g);
    writer.Write(inputColor.b);
    writer.Write(inputColor.a);
    return stream.ToArray();
  }
}
