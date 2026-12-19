using Newtonsoft.Json;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Safe JSON serializer for LogisticsCrateSettings, LogisticsPreset, and RPC payloads.
/// </summary>
public static class LogisticsJsonSerializer
{
  private static readonly JsonSerializerSettings CompactSettings = new()
  {
    ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
    NullValueHandling = NullValueHandling.Ignore
  };

  private static readonly JsonSerializerSettings PrettySettings = new()
  {
    Formatting = Formatting.Indented,
    ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
    NullValueHandling = NullValueHandling.Ignore
  };

  public static string Serialize<T>(T value, bool pretty = false)
  {
    return JsonConvert.SerializeObject(value, pretty ? PrettySettings : CompactSettings);
  }

  public static T? Deserialize<T>(string? json)
  {
    if (string.IsNullOrWhiteSpace(json)) return default;
    try
    {
      return JsonConvert.DeserializeObject<T>(json!, CompactSettings);
    }
    catch
    {
      return default;
    }
  }
}
