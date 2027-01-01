// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ValheimVehicles.SharedScripts
{
  public enum MechanismSwivelTriggerMode
  {
    SyncAll = 0,
    ToggleCurrent = 1,
    CustomPerSwivel = 2
  }

  public enum MechanismSwivelTargetMode
  {
    StartToEnd = 0,
    EndToStart = 1,
    ToggleCurrent = 2,
    ForceToEnd = 3,
    ForceToStart = 4
  }

  public readonly struct MechanismSwivelTargetEntry : IEquatable<MechanismSwivelTargetEntry>
  {
    public int SwivelId { get; }
    public MechanismSwivelTargetMode TargetMode { get; }

    public MechanismSwivelTargetEntry(int swivelId, MechanismSwivelTargetMode targetMode)
    {
      SwivelId = swivelId;
      TargetMode = MechanismSwivelTriggerCore.NormalizeTargetMode(targetMode);
    }

    public bool Equals(MechanismSwivelTargetEntry other)
    {
      return SwivelId == other.SwivelId && TargetMode == other.TargetMode;
    }

    public override bool Equals(object? obj)
    {
      return obj is MechanismSwivelTargetEntry other && Equals(other);
    }

    public override int GetHashCode()
    {
      unchecked
      {
        return (SwivelId * 397) ^ (int)TargetMode;
      }
    }

    public static bool operator ==(MechanismSwivelTargetEntry left, MechanismSwivelTargetEntry right)
    {
      return left.Equals(right);
    }

    public static bool operator !=(MechanismSwivelTargetEntry left, MechanismSwivelTargetEntry right)
    {
      return !left.Equals(right);
    }

    public override string ToString()
    {
      return string.Concat(
        SwivelId.ToString(CultureInfo.InvariantCulture),
        ":",
        ((int)TargetMode).ToString(CultureInfo.InvariantCulture));
    }
  }

  public enum MechanismSwivelCommandKind
  {
    None = 0,
    ToggleNext = 1,
    DriveToEnd = 2,
    DriveToStart = 3
  }

  public readonly struct MechanismSwivelCommand : IEquatable<MechanismSwivelCommand>
  {
    public int SwivelId { get; }
    public MechanismSwivelCommandKind Kind { get; }

    public MechanismSwivelCommand(int swivelId, MechanismSwivelCommandKind kind)
    {
      SwivelId = swivelId;
      Kind = kind;
    }

    public bool Equals(MechanismSwivelCommand other)
    {
      return SwivelId == other.SwivelId && Kind == other.Kind;
    }

    public override bool Equals(object? obj)
    {
      return obj is MechanismSwivelCommand other && Equals(other);
    }

    public override int GetHashCode()
    {
      unchecked
      {
        return (SwivelId * 397) ^ (int)Kind;
      }
    }

    public static bool operator ==(MechanismSwivelCommand left, MechanismSwivelCommand right)
    {
      return left.Equals(right);
    }

    public static bool operator !=(MechanismSwivelCommand left, MechanismSwivelCommand right)
    {
      return !left.Equals(right);
    }

    public override string ToString()
    {
      return string.Concat(
        SwivelId.ToString(CultureInfo.InvariantCulture),
        "->",
        Kind.ToString());
    }
  }

  /// <summary>
  /// Deterministic string codec and ID-remapping helpers for multi-swivel
  /// mechanism switch targets. Format: "&lt;id&gt;:&lt;modeInt&gt;,&lt;id&gt;:&lt;modeInt&gt;".
  /// Any non-zero persistent ID (including negative IDs) is preserved; 0 is skipped.
  /// </summary>
  public static class MechanismSwivelTargetsCodec
  {
    public static List<MechanismSwivelTargetEntry> NormalizeList(IReadOnlyList<MechanismSwivelTargetEntry>? entries)
    {
      var result = new List<MechanismSwivelTargetEntry>();
      if (entries == null || entries.Count == 0)
      {
        return result;
      }

      var seen = new HashSet<int>();
      for (var i = 0; i < entries.Count; i++)
      {
        var entry = entries[i];
        if (entry.SwivelId == 0 || !seen.Add(entry.SwivelId))
        {
          continue;
        }

        result.Add(new MechanismSwivelTargetEntry(entry.SwivelId, entry.TargetMode));
      }

      return result;
    }

    public static string Serialize(IReadOnlyList<MechanismSwivelTargetEntry>? entries)
    {
      var normalized = NormalizeList(entries);
      if (normalized.Count == 0)
      {
        return string.Empty;
      }

      var parts = new string[normalized.Count];
      for (var i = 0; i < normalized.Count; i++)
      {
        var entry = normalized[i];
        parts[i] = string.Concat(
          entry.SwivelId.ToString(CultureInfo.InvariantCulture),
          ":",
          ((int)entry.TargetMode).ToString(CultureInfo.InvariantCulture));
      }

      return string.Join(",", parts);
    }

    public static List<MechanismSwivelTargetEntry> Deserialize(string? raw, int legacySingleTargetId = 0)
    {
      var result = new List<MechanismSwivelTargetEntry>();
      if (string.IsNullOrWhiteSpace(raw))
      {
        if (legacySingleTargetId != 0)
        {
          result.Add(new MechanismSwivelTargetEntry(legacySingleTargetId, MechanismSwivelTargetMode.StartToEnd));
        }

        return result;
      }

      var seen = new HashSet<int>();
      var tokens = raw!.Split(',');
      for (var i = 0; i < tokens.Length; i++)
      {
        var token = tokens[i].Trim();
        if (token.Length == 0)
        {
          continue;
        }

        var colonIndex = token.IndexOf(':');
        string idText;
        var mode = MechanismSwivelTargetMode.StartToEnd;

        if (colonIndex >= 0)
        {
          idText = token.Substring(0, colonIndex).Trim();
          var modeText = token.Substring(colonIndex + 1).Trim();
          if (int.TryParse(modeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMode))
          {
            mode = MechanismSwivelTriggerCore.NormalizeTargetMode((MechanismSwivelTargetMode)parsedMode);
          }
        }
        else
        {
          idText = token;
        }

        if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var swivelId) ||
            swivelId == 0 ||
            !seen.Add(swivelId))
        {
          continue;
        }

        result.Add(new MechanismSwivelTargetEntry(swivelId, mode));
      }

      return result;
    }

    public static List<MechanismSwivelTargetEntry> RemapIds(
      IReadOnlyList<MechanismSwivelTargetEntry>? entries,
      IReadOnlyDictionary<int, int>? oldToNewIdMap)
    {
      var result = new List<MechanismSwivelTargetEntry>();
      if (entries == null || entries.Count == 0 || oldToNewIdMap == null || oldToNewIdMap.Count == 0)
      {
        return result;
      }

      var seen = new HashSet<int>();
      for (var i = 0; i < entries.Count; i++)
      {
        var entry = entries[i];
        if (entry.SwivelId == 0)
        {
          continue;
        }

        if (!oldToNewIdMap.TryGetValue(entry.SwivelId, out var remappedId) ||
            remappedId == 0 ||
            !seen.Add(remappedId))
        {
          continue;
        }

        result.Add(new MechanismSwivelTargetEntry(remappedId, entry.TargetMode));
      }

      return result;
    }
  }

  /// <summary>
  /// Pure C# 9.0 multi-swivel trigger evaluation core shared by <c>VehicleCore</c>
  /// and <c>SwivelMechanisms</c> with zero dependency on concrete swivel internals.
  /// </summary>
  public static class MechanismSwivelTriggerCore
  {
    public static MechanismSwivelTriggerMode NormalizeTriggerMode(MechanismSwivelTriggerMode mode)
    {
      return mode == MechanismSwivelTriggerMode.ToggleCurrent ||
             mode == MechanismSwivelTriggerMode.CustomPerSwivel
        ? mode
        : MechanismSwivelTriggerMode.SyncAll;
    }

    public static MechanismSwivelTargetMode NormalizeTargetMode(MechanismSwivelTargetMode mode)
    {
      return mode == MechanismSwivelTargetMode.EndToStart ||
             mode == MechanismSwivelTargetMode.ToggleCurrent ||
             mode == MechanismSwivelTargetMode.ForceToEnd ||
             mode == MechanismSwivelTargetMode.ForceToStart
        ? mode
        : MechanismSwivelTargetMode.StartToEnd;
    }

    public static bool ResolveNextSwitchPhase(
      MechanismSwivelTriggerMode triggerMode,
      bool currentPhaseAtTarget,
      IReadOnlyList<MotionState>? currentSwivelStates)
    {
      var normalizedMode = NormalizeTriggerMode(triggerMode);
      if (normalizedMode != MechanismSwivelTriggerMode.SyncAll)
      {
        return !currentPhaseAtTarget;
      }

      if (currentSwivelStates == null || currentSwivelStates.Count == 0)
      {
        return !currentPhaseAtTarget;
      }

      var allAtOrMovingToTarget = true;
      var allAtOrMovingToStart = true;
      for (var i = 0; i < currentSwivelStates.Count; i++)
      {
        var state = currentSwivelStates[i];
        if (state == MotionState.AtTarget || state == MotionState.ToTarget)
        {
          allAtOrMovingToStart = false;
        }
        else
        {
          allAtOrMovingToTarget = false;
        }
      }

      if (allAtOrMovingToTarget)
      {
        return false;
      }

      if (allAtOrMovingToStart)
      {
        return true;
      }

      return !currentPhaseAtTarget;
    }

    public static List<MechanismSwivelCommand> ResolveCommands(
      MechanismSwivelTriggerMode triggerMode,
      IReadOnlyList<MechanismSwivelTargetEntry>? targets,
      bool nextPhaseAtTarget)
    {
      var normalizedMode = NormalizeTriggerMode(triggerMode);
      var normalizedTargets = MechanismSwivelTargetsCodec.NormalizeList(targets);
      var commands = new List<MechanismSwivelCommand>(normalizedTargets.Count);

      for (var i = 0; i < normalizedTargets.Count; i++)
      {
        var entry = normalizedTargets[i];
        MechanismSwivelCommandKind kind;

        switch (normalizedMode)
        {
          case MechanismSwivelTriggerMode.ToggleCurrent:
            kind = MechanismSwivelCommandKind.ToggleNext;
            break;

          case MechanismSwivelTriggerMode.CustomPerSwivel:
            kind = ResolveCustomCommandKind(entry.TargetMode, nextPhaseAtTarget);
            break;

          default:
            kind = nextPhaseAtTarget
              ? MechanismSwivelCommandKind.DriveToEnd
              : MechanismSwivelCommandKind.DriveToStart;
            break;
        }

        commands.Add(new MechanismSwivelCommand(entry.SwivelId, kind));
      }

      return commands;
    }

    private static MechanismSwivelCommandKind ResolveCustomCommandKind(
      MechanismSwivelTargetMode targetMode,
      bool nextPhaseAtTarget)
    {
      switch (NormalizeTargetMode(targetMode))
      {
        case MechanismSwivelTargetMode.EndToStart:
          return nextPhaseAtTarget
            ? MechanismSwivelCommandKind.DriveToStart
            : MechanismSwivelCommandKind.DriveToEnd;
        case MechanismSwivelTargetMode.ToggleCurrent:
          return MechanismSwivelCommandKind.ToggleNext;
        case MechanismSwivelTargetMode.ForceToEnd:
          return MechanismSwivelCommandKind.DriveToEnd;
        case MechanismSwivelTargetMode.ForceToStart:
          return MechanismSwivelCommandKind.DriveToStart;
        default:
          return nextPhaseAtTarget
            ? MechanismSwivelCommandKind.DriveToEnd
            : MechanismSwivelCommandKind.DriveToStart;
      }
    }
  }
}
