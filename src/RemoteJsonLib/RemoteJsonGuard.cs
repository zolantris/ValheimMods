using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RemoteJsonLib;

/// <summary>
/// Pure validation helpers guarding remote JSON downloads against invalid URLs,
/// non-JSON content types, oversized payloads, and malformed/non-JSON bodies.
/// </summary>
public static class RemoteJsonGuard
{
  /// <summary>
  /// Validates that <paramref name="url"/> is an absolute <c>http</c> or <c>https</c> URI.
  /// </summary>
  public static bool TryValidateUrl(string? url, out Uri? uri, out string error)
  {
    uri = null;
    if (string.IsNullOrWhiteSpace(url))
    {
      error = "URL must not be null or empty.";
      return false;
    }

    if (!Uri.TryCreate(url!.Trim(), UriKind.Absolute, out var parsed))
    {
      error = $"Invalid absolute URL: '{url}'.";
      return false;
    }

    if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
      error = $"Unsupported URL scheme '{parsed.Scheme}'. Only http and https are allowed.";
      return false;
    }

    uri = parsed;
    error = string.Empty;
    return true;
  }

  /// <summary>
  /// Returns true when <paramref name="mediaType"/> is a JSON media type
  /// (<c>application/json</c>, <c>text/json</c>, or <c>*+json</c>), or <c>text/plain</c>
  /// when <paramref name="allowTextPlain"/> is true.
  /// </summary>
  public static bool IsAllowedContentType(string? mediaType, bool allowTextPlain)
  {
    if (string.IsNullOrWhiteSpace(mediaType))
    {
      return false;
    }

    var normalized = mediaType!.Trim();
    if (string.Equals(normalized, "application/json", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(normalized, "text/json", StringComparison.OrdinalIgnoreCase) ||
        normalized.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    return allowTextPlain && string.Equals(normalized, "text/plain", StringComparison.OrdinalIgnoreCase);
  }

  /// <summary>
  /// Validates that <paramref name="rawJson"/> is a non-empty JSON object or array
  /// within <paramref name="maxDepth"/> nesting levels and with no trailing garbage.
  /// </summary>
  public static bool ValidateJsonPayload(string? rawJson, int maxDepth, out string error)
  {
    if (string.IsNullOrWhiteSpace(rawJson))
    {
      error = "Response body is empty.";
      return false;
    }

    var trimmed = rawJson!.Trim();
    if (trimmed[0] != '{' && trimmed[0] != '[')
    {
      error = "Response body is not a JSON object or array.";
      return false;
    }

    var effectiveMaxDepth = maxDepth > 0 ? maxDepth : RemoteJsonRequestOptions.DefaultMaxJsonDepth;
    try
    {
      using var stringReader = new StringReader(trimmed);
      using var jsonReader = new JsonTextReader(stringReader)
      {
        MaxDepth = effectiveMaxDepth,
        DateParseHandling = DateParseHandling.None
      };

      if (!jsonReader.Read())
      {
        error = "Response body contains no JSON token.";
        return false;
      }

      JToken.Load(jsonReader);

      if (jsonReader.Read())
      {
        error = "Response body contains unexpected trailing content after JSON root.";
        return false;
      }

      error = string.Empty;
      return true;
    }
    catch (JsonException ex)
    {
      error = $"Response body is not valid JSON: {ex.Message}";
      return false;
    }
  }
}
