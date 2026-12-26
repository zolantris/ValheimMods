using System;

namespace RemoteJsonLib;

/// <summary>
/// Options controlling a single remote JSON HTTP request.
/// </summary>
public sealed class RemoteJsonRequestOptions
{
  /// <summary>Default maximum allowed response size (5 MiB).</summary>
  public const long DefaultMaxByteLength = 5 * 1024 * 1024;

  /// <summary>Default maximum allowed JSON nesting depth.</summary>
  public const int DefaultMaxJsonDepth = 64;

  /// <summary>Default per-request timeout (15 seconds).</summary>
  public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

  /// <summary>Default User-Agent header sent with requests.</summary>
  public const string DefaultUserAgent = "RemoteJsonLib/1.0";

  /// <summary>Maximum allowed response body length in bytes (checked on header and while streaming).</summary>
  public long MaxByteLength { get; set; } = DefaultMaxByteLength;

  /// <summary>Maximum allowed JSON nesting depth when validating the response payload.</summary>
  public int MaxJsonDepth { get; set; } = DefaultMaxJsonDepth;

  /// <summary>Per-request timeout duration.</summary>
  public TimeSpan Timeout { get; set; } = DefaultTimeout;

  /// <summary>Optional User-Agent header value. Set null or empty to omit.</summary>
  public string? UserAgent { get; set; } = DefaultUserAgent;

  /// <summary>
  /// When true, <c>text/plain</c> responses are accepted if their body is valid JSON.
  /// Defaults to false; callers fetching from hosts like GitHub raw URLs may opt in.
  /// </summary>
  public bool AllowTextPlainContentType { get; set; }

  /// <summary>Creates a new options instance with default values.</summary>
  public static RemoteJsonRequestOptions Default => new();
}
