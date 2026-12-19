using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Compresses and decompresses blueprint JSON payloads for network transfer over ZPackage
  /// and computes deterministic SHA-256 blueprint hashes for caching and server-client sync.
  /// </summary>
  public static class FabricationPayloadCodec
  {
    public const int DefaultMaxUncompressedBytes = 10 * 1024 * 1024; // 10 MB

    public static byte[] CompressJson(string json, int maxUncompressedBytes = DefaultMaxUncompressedBytes)
    {
      if (string.IsNullOrEmpty(json))
      {
        throw new ArgumentException("JSON payload cannot be null or empty.", nameof(json));
      }

      var rawBytes = Encoding.UTF8.GetBytes(json);
      if (rawBytes.Length > maxUncompressedBytes)
      {
        throw new InvalidOperationException(
          $"Blueprint JSON exceeds maximum allowed size ({rawBytes.Length} > {maxUncompressedBytes} bytes).");
      }

      using var output = new MemoryStream();
      using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
      {
        gzip.Write(rawBytes, 0, rawBytes.Length);
      }

      return output.ToArray();
    }

    public static string DecompressJson(byte[] compressed, int maxUncompressedBytes = DefaultMaxUncompressedBytes)
    {
      if (compressed == null || compressed.Length == 0)
      {
        throw new ArgumentException("Compressed payload cannot be null or empty.", nameof(compressed));
      }

      using var input = new MemoryStream(compressed);
      using var gzip = new GZipStream(input, CompressionMode.Decompress);
      using var output = new MemoryStream();

      var buffer = new byte[8192];
      var totalRead = 0;
      int read;
      while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
      {
        totalRead += read;
        if (totalRead > maxUncompressedBytes)
        {
          throw new InvalidOperationException(
            $"Decompressed blueprint JSON exceeds maximum allowed size ({maxUncompressedBytes} bytes).");
        }

        output.Write(buffer, 0, read);
      }

      return Encoding.UTF8.GetString(output.ToArray());
    }

    public static string ComputeContentHash(string json)
    {
      if (string.IsNullOrEmpty(json))
      {
        return string.Empty;
      }

      using var sha = SHA256.Create();
      var bytes = Encoding.UTF8.GetBytes(json);
      var hash = sha.ComputeHash(bytes);
      var sb = new StringBuilder(hash.Length * 2);
      for (var i = 0; i < hash.Length; i++)
      {
        sb.Append(hash[i].ToString("x2"));
      }

      return sb.ToString();
    }
  }
}
