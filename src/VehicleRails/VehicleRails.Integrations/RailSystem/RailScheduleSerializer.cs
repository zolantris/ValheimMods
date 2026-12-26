#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Versioned JSON transfer payload for copy/pasting and saving/restoring rail schedules.
/// Intentionally omits transient runtime state (ActiveStopIndex, LastDispatchTicks,
/// DockedSinceTicks, LastStatusReason, ManualOverridePaused).
/// </summary>
[Serializable]
public sealed class RailScheduleTransferPayload
{
  public const int CurrentVersion = 1;

  public int Version = CurrentVersion;
  public string Name = string.Empty;
  public RailScheduleMode Mode = RailScheduleMode.TimetableLoop;
  public string ChannelId = "default";
  public List<RailScheduleStop> Stops = new();
}

/// <summary>
/// Metadata and payload for a locally saved rail schedule preset file.
/// </summary>
public sealed class RailSchedulePresetEntry
{
  public string Name = string.Empty;
  public string FilePath = string.Empty;
  public RailPlatformSchedule Schedule = new();
}

/// <summary>
/// Pure C# JSON serializer and local preset file store for RailPlatformSchedule.
/// Enables vehicle-to-vehicle copy/paste via clipboard and persistent save/restore.
/// </summary>
public static class RailScheduleSerializer
{
  public static string SerializeSchedule(RailPlatformSchedule? schedule, string? name = null, bool pretty = false)
  {
    var safeSchedule = schedule != null ? schedule.Clone() : new RailPlatformSchedule();
    safeSchedule.Normalize();

    var payload = new RailScheduleTransferPayload
    {
      Version = RailScheduleTransferPayload.CurrentVersion,
      Name = (name ?? string.Empty).Trim(),
      Mode = safeSchedule.Mode,
      ChannelId = safeSchedule.ChannelId,
      Stops = safeSchedule.Stops
    };

    return RailJsonSerializer.Serialize(payload, pretty);
  }

  public static bool TryDeserializeSchedule(
    string? json,
    out RailPlatformSchedule schedule,
    out string name,
    out string error)
  {
    schedule = new RailPlatformSchedule();
    name = string.Empty;

    if (string.IsNullOrWhiteSpace(json))
    {
      error = "Clipboard or JSON input is empty.";
      return false;
    }

    RailScheduleTransferPayload? payload;
    try
    {
      payload = RailJsonSerializer.Deserialize<RailScheduleTransferPayload>(json!);
    }
    catch (Exception ex)
    {
      error = $"Invalid schedule JSON: {ex.Message}";
      return false;
    }

    if (payload == null)
    {
      error = "Schedule JSON could not be parsed.";
      return false;
    }

    if (payload.Version <= 0 || payload.Version > RailScheduleTransferPayload.CurrentVersion)
    {
      error = $"Unsupported schedule JSON version ({payload.Version}).";
      return false;
    }

    if (payload.Stops == null)
    {
      error = "Schedule JSON is missing a Stops list.";
      return false;
    }

    var result = new RailPlatformSchedule
    {
      Enabled = false,
      Mode = payload.Mode,
      ChannelId = payload.ChannelId ?? "default",
      ActiveStopIndex = 0,
      ManualOverridePaused = false,
      LastDispatchTicks = 0,
      DockedSinceTicks = 0,
      LastStatusReason = string.Empty,
      Stops = new List<RailScheduleStop>(payload.Stops.Count)
    };

    for (var i = 0; i < payload.Stops.Count; i++)
    {
      var stop = payload.Stops[i];
      if (stop != null)
      {
        result.Stops.Add(stop.Clone());
      }
    }

    result.Normalize();
    schedule = result;
    name = (payload.Name ?? string.Empty).Trim();
    error = string.Empty;
    return true;
  }

  public static string SanitizePresetFileName(string? name)
  {
    var trimmed = (name ?? string.Empty).Trim();
    if (string.IsNullOrEmpty(trimmed)) return string.Empty;

    var invalid = Path.GetInvalidFileNameChars();
    var sb = new StringBuilder(trimmed.Length);
    for (var i = 0; i < trimmed.Length; i++)
    {
      var ch = trimmed[i];
      var isInvalid = false;
      for (var j = 0; j < invalid.Length; j++)
      {
        if (ch == invalid[j])
        {
          isInvalid = true;
          break;
        }
      }

      sb.Append(isInvalid ? '_' : ch);
    }

    return sb.ToString().Trim();
  }

  public static bool SaveLocalPreset(
    string directory,
    string name,
    RailPlatformSchedule schedule,
    out string filePath,
    out string error)
  {
    filePath = string.Empty;
    if (string.IsNullOrWhiteSpace(directory))
    {
      error = "Preset directory is not configured.";
      return false;
    }

    var safeFileName = SanitizePresetFileName(name);
    if (string.IsNullOrEmpty(safeFileName))
    {
      error = "Enter a schedule name before saving.";
      return false;
    }

    try
    {
      Directory.CreateDirectory(directory);
      filePath = Path.Combine(directory, $"{safeFileName}.json");
      var json = SerializeSchedule(schedule, name.Trim(), pretty: true);
      File.WriteAllText(filePath, json, Encoding.UTF8);
      error = string.Empty;
      return true;
    }
    catch (Exception ex)
    {
      error = $"Failed to save schedule preset: {ex.Message}";
      return false;
    }
  }

  public static List<RailSchedulePresetEntry> LoadLocalPresets(string directory)
  {
    var results = new List<RailSchedulePresetEntry>();
    if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
    {
      return results;
    }

    string[] files;
    try
    {
      files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
    }
    catch
    {
      return results;
    }

    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < files.Length; i++)
    {
      var path = files[i];
      try
      {
        var json = File.ReadAllText(path, Encoding.UTF8);
        if (!TryDeserializeSchedule(json, out var schedule, out var presetName, out _))
        {
          continue;
        }

        if (string.IsNullOrWhiteSpace(presetName))
        {
          presetName = Path.GetFileNameWithoutExtension(path);
        }

        results.Add(new RailSchedulePresetEntry
        {
          Name = presetName,
          FilePath = path,
          Schedule = schedule
        });
      }
      catch
      {
        // Skip unreadable/corrupt files without breaking the list.
      }
    }

    return results;
  }

  public static bool DeleteLocalPreset(string? filePath, out string error)
  {
    if (string.IsNullOrWhiteSpace(filePath))
    {
      error = "Invalid preset path.";
      return false;
    }

    try
    {
      if (File.Exists(filePath))
      {
        File.Delete(filePath);
      }

      error = string.Empty;
      return true;
    }
    catch (Exception ex)
    {
      error = $"Failed to delete schedule preset: {ex.Message}";
      return false;
    }
  }
}
