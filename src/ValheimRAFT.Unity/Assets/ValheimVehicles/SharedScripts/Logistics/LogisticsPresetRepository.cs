using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Logistics
{
  /// <summary>
  /// Pure C# preset repository managing Local and ServerSynced logistics presets
  /// (CRUD, forking/saving back from a crate, versioning, and safe deletion).
  /// File/RPC JSON serialization is delegated to the runtime adapter layer.
  /// </summary>
  public class LogisticsPresetRepository
  {
    private readonly Dictionary<string, LogisticsPreset> _presets = new(StringComparer.Ordinal);

    public int Count => _presets.Count;

    public bool TryGet(string presetId, out LogisticsPreset? preset)
    {
      if (string.IsNullOrWhiteSpace(presetId))
      {
        preset = null;
        return false;
      }
      if (_presets.TryGetValue(presetId.Trim(), out var found))
      {
        preset = found.Clone();
        return true;
      }
      preset = null;
      return false;
    }

    public List<LogisticsPreset> GetAll(LogisticsPresetScope? scopeFilter = null)
    {
      var list = new List<LogisticsPreset>(_presets.Count);
      foreach (var preset in _presets.Values)
      {
        if (scopeFilter.HasValue && preset.Scope != scopeFilter.Value) continue;
        list.Add(preset.Clone());
      }
      list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
      return list;
    }

    public LogisticsPreset CreateOrUpdate(LogisticsPreset preset, string? utcNowIso = null)
    {
      if (preset == null) throw new ArgumentNullException(nameof(preset));

      var copy = preset.Clone();
      copy.Id = string.IsNullOrWhiteSpace(copy.Id)
        ? $"preset_{Guid.NewGuid():N}".Substring(0, 19)
        : copy.Id.Trim();
      copy.Name = string.IsNullOrWhiteSpace(copy.Name) ? copy.Id : copy.Name.Trim();
      copy.Description = (copy.Description ?? string.Empty).Trim();
      copy.Author = (copy.Author ?? string.Empty).Trim();
      copy.UpdatedUtcIso = string.IsNullOrWhiteSpace(utcNowIso)
        ? DateTime.UtcNow.ToString("O")
        : utcNowIso!;

      SanitizeRules(copy.Rules);

      if (_presets.TryGetValue(copy.Id, out var existing))
      {
        copy.Version = Math.Max(existing.Version + 1, copy.Version);
      }
      else
      {
        copy.Version = Math.Max(1, copy.Version);
      }

      _presets[copy.Id] = copy;
      return copy.Clone();
    }

    public LogisticsPreset SaveFromCrate(
      LogisticsCrateSettings crateSettings,
      string name,
      LogisticsPresetScope scope,
      string? existingPresetId = null,
      string description = "",
      string author = "",
      string? utcNowIso = null)
    {
      if (crateSettings == null) throw new ArgumentNullException(nameof(crateSettings));

      var preset = new LogisticsPreset
      {
        Id = existingPresetId ?? string.Empty,
        Name = name ?? string.Empty,
        Description = description ?? string.Empty,
        Scope = scope,
        Author = author ?? string.Empty,
        RecommendedRole = crateSettings.Role,
        Rules = new List<LogisticsItemRule>(crateSettings.ItemRules.Count)
      };

      for (var i = 0; i < crateSettings.ItemRules.Count; i++)
      {
        if (crateSettings.ItemRules[i] != null)
        {
          preset.Rules.Add(crateSettings.ItemRules[i].Clone());
        }
      }

      var saved = CreateOrUpdate(preset, utcNowIso);
      crateSettings.PresetId = saved.Id;
      crateSettings.IsPresetForked = false;
      return saved;
    }

    public bool Delete(string presetId)
    {
      if (string.IsNullOrWhiteSpace(presetId)) return false;
      return _presets.Remove(presetId.Trim());
    }

    /// <summary>
    /// Replaces all presets of a given scope (e.g., when a client receives a full
    /// ServerSynced preset snapshot from the server) without disturbing the other scope.
    /// </summary>
    public void ReplaceScope(LogisticsPresetScope scope, IEnumerable<LogisticsPreset>? incoming)
    {
      var toRemove = new List<string>();
      foreach (var kvp in _presets)
      {
        if (kvp.Value.Scope == scope)
        {
          toRemove.Add(kvp.Key);
        }
      }
      for (var i = 0; i < toRemove.Count; i++)
      {
        _presets.Remove(toRemove[i]);
      }

      if (incoming == null) return;
      foreach (var p in incoming)
      {
        if (p == null) continue;
        var copy = p.Clone();
        copy.Scope = scope;
        if (string.IsNullOrWhiteSpace(copy.Id)) continue;
        copy.Id = copy.Id.Trim();
        copy.Name = string.IsNullOrWhiteSpace(copy.Name) ? copy.Id : copy.Name.Trim();
        SanitizeRules(copy.Rules);
        _presets[copy.Id] = copy;
      }
    }

    public void Clear() => _presets.Clear();

    private static void SanitizeRules(List<LogisticsItemRule> rules)
    {
      for (var i = rules.Count - 1; i >= 0; i--)
      {
        var r = rules[i];
        if (r == null || string.IsNullOrWhiteSpace(r.ItemPrefabName))
        {
          rules.RemoveAt(i);
          continue;
        }
        r.Normalize();
      }
    }
  }
}

