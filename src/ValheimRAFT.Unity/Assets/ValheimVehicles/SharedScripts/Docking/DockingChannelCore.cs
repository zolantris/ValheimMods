// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Text;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Pure C# 9.0 multi-channel parsing, normalization, and compatibility matching
  /// for Vehicle-to-Station and Vehicle-to-Vehicle docking access control.
  /// Empty/unset channels always default to <see cref="StationDockConstants.DefaultDockChannel"/>.
  /// </summary>
  public static class DockingChannelCore
  {
    private static readonly char[] ChannelSeparators = new[] { ',', ';', '\r', '\n', '|' };

    /// <summary>
    /// Normalizes a single channel name by trimming whitespace, stripping separator characters,
    /// and enforcing <see cref="StationDockConstants.MaxDockChannelLength"/>.
    /// Returns an empty string when no valid characters remain.
    /// </summary>
    public static string NormalizeChannelName(string? raw)
    {
      if (string.IsNullOrWhiteSpace(raw))
      {
        return string.Empty;
      }

      var trimmed = raw!.Trim();
      var sb = new StringBuilder(trimmed.Length);
      for (var i = 0; i < trimmed.Length; i++)
      {
        var ch = trimmed[i];
        if (ch == ',' || ch == ';' || ch == '\r' || ch == '\n' || ch == '|')
        {
          continue;
        }

        sb.Append(ch);
        if (sb.Length >= StationDockConstants.MaxDockChannelLength)
        {
          break;
        }
      }

      var result = sb.ToString().Trim();
      if (result.Length == 0)
      {
        return string.Empty;
      }

      if (string.Equals(result, StationDockConstants.DefaultDockChannel, StringComparison.OrdinalIgnoreCase))
      {
        return StationDockConstants.DefaultDockChannel;
      }

      return result;
    }

    /// <summary>
    /// Parses a separator-delimited channel list into a deduplicated (case-insensitive) list of channels.
    /// Falls back to a single <c>"default"</c> channel when null, empty, or containing no valid entries.
    /// </summary>
    public static List<string> ParseChannels(string? rawChannels)
    {
      var result = new List<string>();
      if (!string.IsNullOrWhiteSpace(rawChannels))
      {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = rawChannels!.Split(ChannelSeparators, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
          var normalized = NormalizeChannelName(parts[i]);
          if (normalized.Length == 0) continue;
          if (!seen.Add(normalized)) continue;

          result.Add(normalized);
          if (result.Count >= StationDockConstants.MaxDockChannels)
          {
            break;
          }
        }
      }

      if (result.Count == 0)
      {
        result.Add(StationDockConstants.DefaultDockChannel);
      }

      return result;
    }

    /// <summary>
    /// Normalizes a raw channel string into a canonical comma-separated representation
    /// (falling back to <c>"default"</c> when empty).
    /// </summary>
    public static string NormalizeChannelsString(string? rawChannels)
    {
      return FormatChannels(ParseChannels(rawChannels));
    }

    /// <summary>
    /// Formats a sequence of channel names into a canonical deduplicated comma-separated string.
    /// </summary>
    public static string FormatChannels(IEnumerable<string>? channels)
    {
      var list = new List<string>();
      if (channels != null)
      {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in channels)
        {
          var normalized = NormalizeChannelName(raw);
          if (normalized.Length == 0) continue;
          if (!seen.Add(normalized)) continue;

          list.Add(normalized);
          if (list.Count >= StationDockConstants.MaxDockChannels)
          {
            break;
          }
        }
      }

      if (list.Count == 0)
      {
        return StationDockConstants.DefaultDockChannel;
      }

      return string.Join(", ", list);
    }

    /// <summary>
    /// Returns true when the two channel lists share at least one channel (case-insensitive).
    /// Empty or null inputs resolve to <c>"default"</c>.
    /// </summary>
    public static bool HasSharedChannel(string? leftRawChannels, string? rightRawChannels)
    {
      return HasSharedChannel(ParseChannels(leftRawChannels), ParseChannels(rightRawChannels));
    }

    /// <summary>
    /// Returns true when the two parsed channel lists share at least one channel (case-insensitive).
    /// </summary>
    public static bool HasSharedChannel(
      IReadOnlyList<string>? leftChannels,
      IReadOnlyList<string>? rightChannels)
    {
      var left = EnsureNonEmptyChannels(leftChannels);
      var right = EnsureNonEmptyChannels(rightChannels);

      for (var i = 0; i < left.Count; i++)
      {
        var leftName = left[i];
        if (string.IsNullOrEmpty(leftName)) continue;

        for (var j = 0; j < right.Count; j++)
        {
          var rightName = right[j];
          if (string.IsNullOrEmpty(rightName)) continue;

          if (string.Equals(leftName, rightName, StringComparison.OrdinalIgnoreCase))
          {
            return true;
          }
        }
      }

      return false;
    }

    /// <summary>
    /// Adds a channel to an existing channel list string, preserving order and deduplicating case-insensitively.
    /// </summary>
    public static string AddChannel(string? existingRawChannels, string? channelToAdd)
    {
      var list = ParseChannels(existingRawChannels);
      var normalized = NormalizeChannelName(channelToAdd);
      if (normalized.Length == 0)
      {
        return FormatChannels(list);
      }

      for (var i = 0; i < list.Count; i++)
      {
        if (string.Equals(list[i], normalized, StringComparison.OrdinalIgnoreCase))
        {
          return FormatChannels(list);
        }
      }

      if (list.Count < StationDockConstants.MaxDockChannels)
      {
        list.Add(normalized);
      }

      return FormatChannels(list);
    }

    /// <summary>
    /// Removes a channel from an existing channel list string (case-insensitive).
    /// Falls back to <c>"default"</c> if removing the channel leaves the list empty.
    /// </summary>
    public static string RemoveChannel(string? existingRawChannels, string? channelToRemove)
    {
      var list = ParseChannels(existingRawChannels);
      var normalized = NormalizeChannelName(channelToRemove);
      if (normalized.Length == 0)
      {
        return FormatChannels(list);
      }

      for (var i = list.Count - 1; i >= 0; i--)
      {
        if (string.Equals(list[i], normalized, StringComparison.OrdinalIgnoreCase))
        {
          list.RemoveAt(i);
        }
      }

      return FormatChannels(list);
    }

    private static List<string> EnsureNonEmptyChannels(IReadOnlyList<string>? channels)
    {
      var result = new List<string>();
      if (channels != null)
      {
        for (var i = 0; i < channels.Count; i++)
        {
          var normalized = NormalizeChannelName(channels[i]);
          if (normalized.Length > 0)
          {
            result.Add(normalized);
          }
        }
      }

      if (result.Count == 0)
      {
        result.Add(StationDockConstants.DefaultDockChannel);
      }

      return result;
    }
  }
}
