using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Safe JSON serializer for Rail Network snapshots and RPC payloads.
/// UnityEngine.Vector3 has self-referencing properties (e.g. .normalized) that cause
/// default Newtonsoft.Json serialization to throw JsonSerializationException.
/// </summary>
public static class RailJsonSerializer
{
  private sealed class UnityVector3Converter : JsonConverter<Vector3>
  {
    public override void WriteJson(JsonWriter writer, Vector3 value, JsonSerializer serializer)
    {
      writer.WriteStartObject();
      writer.WritePropertyName("x");
      writer.WriteValue(value.x);
      writer.WritePropertyName("y");
      writer.WriteValue(value.y);
      writer.WritePropertyName("z");
      writer.WriteValue(value.z);
      writer.WriteEndObject();
    }

    public override Vector3 ReadJson(JsonReader reader, Type objectType, Vector3 existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
      if (reader.TokenType == JsonToken.Null) return Vector3.zero;
      var obj = JObject.Load(reader);
      var x = obj["x"]?.Value<float>() ?? 0f;
      var y = obj["y"]?.Value<float>() ?? 0f;
      var z = obj["z"]?.Value<float>() ?? 0f;
      return new Vector3(x, y, z);
    }
  }

  private static readonly JsonSerializerSettings CompactSettings = new()
  {
    ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
    Converters = { new UnityVector3Converter() }
  };

  private static readonly JsonSerializerSettings PrettySettings = new()
  {
    Formatting = Formatting.Indented,
    ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
    Converters = { new UnityVector3Converter() }
  };

  public static string Serialize<T>(T value, bool pretty = false)
  {
    return JsonConvert.SerializeObject(value, pretty ? PrettySettings : CompactSettings);
  }

  public static T? Deserialize<T>(string json)
  {
    if (string.IsNullOrWhiteSpace(json)) return default;
    return JsonConvert.DeserializeObject<T>(json, CompactSettings);
  }
}
