using System;
using System.IO;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  public static class RailTestDiagnostics
  {
    public const string RelativeDirectory = "RailNetworkTesting";
    public const string FileName = "rail-test-diagnostics.log";

    public static string FilePath
    {
      get
      {
        if (Application.isEditor)
        {
          return Path.GetFullPath(Path.Combine(
            Application.dataPath,
            "..",
            "..",
            "..",
            "Logs",
            RelativeDirectory,
            FileName));
        }

        return Path.Combine(
          Application.persistentDataPath,
          RelativeDirectory,
          FileName);
      }
    }

    public static void BeginSession()
    {
      try
      {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
          Directory.CreateDirectory(directory);
        }

        File.WriteAllText(
          FilePath,
          $"[RailTestDiagnostics] session={DateTime.UtcNow:O}{Environment.NewLine}");
        Debug.Log($"[RailTestDiagnostics] Writing rail test diagnostics to {FilePath}", null);
      }
      catch (Exception e)
      {
        Debug.LogWarning($"[RailTestDiagnostics] Could not initialize log: {e.Message}");
      }
    }

    public static void Write(string message)
    {
      try
      {
        File.AppendAllText(
          FilePath,
          $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}");
      }
      catch (Exception e)
      {
        Debug.LogWarning($"[RailTestDiagnostics] Could not append log: {e.Message}");
      }
    }
  }
}
