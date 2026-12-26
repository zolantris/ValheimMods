using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Zolantris.ModUtils;

namespace ValheimVehicles.Services;

/// <summary>
/// Raw text persistence seam for the client-local state file.
/// </summary>
public interface IClientStateFileStore
{
  string? Read();
  void Write(string json);
}

/// <summary>
/// Stores client state in a plain file. Intentionally not a BepInEx config entry because
/// BepInEx configs can be server-synced, which would override per-client "already seen" state.
/// </summary>
public sealed class FileClientStateStore : IClientStateFileStore
{
  private readonly string _path;

  public FileClientStateStore(string path)
  {
    _path = path;
  }

  public string? Read()
  {
    try
    {
      return File.Exists(_path) ? File.ReadAllText(_path) : null;
    }
    catch (Exception e)
    {
      LoggerProvider.LogDebug($"Failed reading client state {_path}: {e.Message}");
      return null;
    }
  }

  public void Write(string json)
  {
    try
    {
      var dir = Path.GetDirectoryName(_path);
      if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
      File.WriteAllText(_path, json);
    }
    catch (Exception e)
    {
      LoggerProvider.LogDebug($"Failed writing client state {_path}: {e.Message}");
    }
  }
}

/// <summary>
/// Tracks which <see cref="ModMessage"/> IDs this client has already seen.
/// A missing or corrupt file means nothing has been seen yet.
/// </summary>
public sealed class ModMessageSeenStore
{
  private sealed class StateData
  {
    [JsonProperty("seenMessages")]
    public Dictionary<string, string> SeenMessages { get; set; } = new(StringComparer.Ordinal);
  }

  private readonly IClientStateFileStore _fileStore;
  private StateData? _data;

  public ModMessageSeenStore(IClientStateFileStore fileStore)
  {
    _fileStore = fileStore;
  }

  public bool IsSeen(string messageId)
  {
    return !string.IsNullOrEmpty(messageId) && Load().SeenMessages.ContainsKey(messageId);
  }

  public int CountUnseen(IEnumerable<ModMessage> messages)
  {
    var count = 0;
    foreach (var message in messages)
    {
      if (!IsSeen(message.Id)) count++;
    }

    return count;
  }

  public List<ModMessage> GetUnseen(IEnumerable<ModMessage> messages)
  {
    var unseen = new List<ModMessage>();
    foreach (var message in messages)
    {
      if (!IsSeen(message.Id)) unseen.Add(message);
    }

    return unseen;
  }

  /// <summary>Marks the messages as seen and persists once, only if anything changed.</summary>
  public void MarkSeen(IEnumerable<ModMessage> messages, string version)
  {
    var data = Load();
    var changed = false;
    foreach (var message in messages)
    {
      if (data.SeenMessages.ContainsKey(message.Id)) continue;
      data.SeenMessages[message.Id] = version ?? string.Empty;
      changed = true;
    }

    if (changed) _fileStore.Write(JsonConvert.SerializeObject(data, Formatting.Indented));
  }

  /// <summary>Forgets every seen message (in memory and on disk) so they show again.</summary>
  public void Reset()
  {
    _data = new StateData();
    _fileStore.Write(JsonConvert.SerializeObject(_data, Formatting.Indented));
  }

  private StateData Load()
  {
    if (_data != null) return _data;

    _data = new StateData();
    var json = _fileStore.Read();
    if (string.IsNullOrWhiteSpace(json)) return _data;

    try
    {
      var parsed = JsonConvert.DeserializeObject<StateData>(json!);
      if (parsed?.SeenMessages != null) _data = parsed;
    }
    catch (JsonException e)
    {
      LoggerProvider.LogDebug($"Ignoring corrupt client state: {e.Message}");
    }

    return _data;
  }
}

/// <summary>
/// Decides when the Announcements popup should auto-open (first hammer equip with unseen announcements).
/// </summary>
public static class ModMessageTriggerCore
{
  /// <summary>
  /// Opens the panel once per session when unseen messages exist, then marks them seen so the
  /// popup does not repeat on other servers or worlds. Seen state is written only after a successful open.
  /// </summary>
  public static bool TryPromptUnseen(
    IEnumerable<ModMessage> messages,
    ModMessageSeenStore store,
    ref bool promptedThisSession,
    string version,
    Action openPanel)
  {
    if (promptedThisSession) return false;

    var unseen = store.GetUnseen(messages);
    if (unseen.Count == 0) return false;

    openPanel();
    promptedThisSession = true;
    store.MarkSeen(unseen, version);
    return true;
  }
}
