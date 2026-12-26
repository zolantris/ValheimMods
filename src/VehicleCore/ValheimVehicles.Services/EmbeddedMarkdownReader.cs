using System;
using System.IO;
using System.Reflection;

namespace ValheimVehicles.Services;

/// <summary>
/// Reads markdown baked into an assembly as an embedded resource (LogicalName == file name).
/// </summary>
public static class EmbeddedMarkdownReader
{
  public static string? TryRead(Assembly assembly, string resourceName)
  {
    try
    {
      foreach (var name in assembly.GetManifestResourceNames())
      {
        if (!string.Equals(name, resourceName, StringComparison.OrdinalIgnoreCase)) continue;

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
      }
    }
    catch (Exception)
    {
      // Fall back to disk lookup if the resource cannot be read.
    }

    return null;
  }
}
