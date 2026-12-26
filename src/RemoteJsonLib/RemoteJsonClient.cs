using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RemoteJsonLib;

/// <summary>
/// Read-only HTTP JSON client with strict URL scheme, Content-Type, byte-size (header + stream),
/// timeout, and JSON structural validation guards.
/// </summary>
public sealed class RemoteJsonClient : IRemoteJsonClient, IDisposable
{
  private const int StreamBufferSize = 8192;

  private readonly HttpClient _httpClient;
  private readonly bool _disposeClient;
  private bool _disposed;

  /// <summary>
  /// Creates a client using a standard <see cref="HttpClient"/>.
  /// </summary>
  public RemoteJsonClient()
    : this(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, disposeClient: true)
  {
  }

  /// <summary>
  /// Creates a client wrapping a custom <see cref="HttpMessageHandler"/> (useful for tests or proxy setup).
  /// </summary>
  public RemoteJsonClient(HttpMessageHandler handler, bool disposeHandler = false)
    : this(
      new HttpClient(handler ?? throw new ArgumentNullException(nameof(handler)), disposeHandler)
      {
        Timeout = Timeout.InfiniteTimeSpan
      },
      disposeClient: true)
  {
  }

  private RemoteJsonClient(HttpClient httpClient, bool disposeClient)
  {
    _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    _disposeClient = disposeClient;
  }

  /// <inheritdoc />
  public async Task<long?> GetContentLengthAsync(
    string url,
    RemoteJsonRequestOptions? options = null,
    CancellationToken cancellationToken = default)
  {
    if (!RemoteJsonGuard.TryValidateUrl(url, out var uri, out _))
    {
      return null;
    }

    var effectiveOptions = options ?? RemoteJsonRequestOptions.Default;
    using var timeoutCts = CreateTimeoutCts(effectiveOptions.Timeout, cancellationToken);
    using var request = CreateRequest(HttpMethod.Head, uri!, effectiveOptions);

    try
    {
      using var response = await _httpClient
        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
        .ConfigureAwait(false);
      if (!response.IsSuccessStatusCode)
      {
        return null;
      }

      return response.Content.Headers.ContentLength;
    }
    catch (Exception) when (timeoutCts.IsCancellationRequested || cancellationToken.IsCancellationRequested)
    {
      return null;
    }
    catch (HttpRequestException)
    {
      return null;
    }
  }

  /// <inheritdoc />
  public async Task<RemoteJsonResult> FetchJsonAsync(
    string url,
    RemoteJsonRequestOptions? options = null,
    CancellationToken cancellationToken = default)
  {
    if (!RemoteJsonGuard.TryValidateUrl(url, out var uri, out var urlError))
    {
      return RemoteJsonResult.Fail(RemoteJsonErrorCode.InvalidUrl, urlError);
    }

    var effectiveOptions = options ?? RemoteJsonRequestOptions.Default;
    var maxBytes = effectiveOptions.MaxByteLength > 0
      ? effectiveOptions.MaxByteLength
      : RemoteJsonRequestOptions.DefaultMaxByteLength;

    using var timeoutCts = CreateTimeoutCts(effectiveOptions.Timeout, cancellationToken);
    using var request = CreateRequest(HttpMethod.Get, uri!, effectiveOptions);

    try
    {
      using var response = await _httpClient
        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
        .ConfigureAwait(false);

      var mediaType = response.Content.Headers.ContentType?.MediaType;
      if (!response.IsSuccessStatusCode)
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.HttpError,
          $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) returned from endpoint.",
          response.StatusCode,
          mediaType);
      }

      if (!RemoteJsonGuard.IsAllowedContentType(mediaType, effectiveOptions.AllowTextPlainContentType))
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.InvalidContentType,
          $"Rejected non-JSON Content-Type '{mediaType ?? "(missing)"}'.",
          response.StatusCode,
          mediaType);
      }

      var contentLength = response.Content.Headers.ContentLength;
      if (contentLength.HasValue && contentLength.Value > maxBytes)
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.ResponseTooLarge,
          $"Response Content-Length ({contentLength.Value} bytes) exceeds max allowed size of {maxBytes} bytes.",
          response.StatusCode,
          mediaType,
          contentLength.Value);
      }

      using var bodyStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
      var (bytes, tooLarge) = await ReadWithLimitAsync(bodyStream, maxBytes, timeoutCts.Token).ConfigureAwait(false);
      if (tooLarge)
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.ResponseTooLarge,
          $"Response body exceeded max allowed size of {maxBytes} bytes while streaming.",
          response.StatusCode,
          mediaType,
          maxBytes + 1);
      }

      if (bytes.Length == 0)
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.EmptyResponse,
          "Response body is empty.",
          response.StatusCode,
          mediaType,
          0);
      }

      var rawText = DecodeUtf8WithoutBom(bytes);
      if (string.IsNullOrWhiteSpace(rawText))
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.EmptyResponse,
          "Response body is empty.",
          response.StatusCode,
          mediaType,
          bytes.Length);
      }

      if (!RemoteJsonGuard.ValidateJsonPayload(rawText, effectiveOptions.MaxJsonDepth, out var jsonError))
      {
        return RemoteJsonResult.Fail(
          RemoteJsonErrorCode.InvalidJson,
          jsonError,
          response.StatusCode,
          mediaType,
          bytes.Length);
      }

      return RemoteJsonResult.Ok(rawText, mediaType, response.StatusCode, bytes.Length);
    }
    catch (OperationCanceledException)
    {
      if (cancellationToken.IsCancellationRequested)
      {
        return RemoteJsonResult.Fail(RemoteJsonErrorCode.Cancelled, "Request was cancelled by caller.");
      }

      return RemoteJsonResult.Fail(
        RemoteJsonErrorCode.Timeout,
        $"Request timed out after {effectiveOptions.Timeout.TotalSeconds:0.#}s.");
    }
    catch (HttpRequestException ex)
    {
      return RemoteJsonResult.Fail(RemoteJsonErrorCode.NetworkError, $"Network error: {ex.Message}");
    }
  }

  private static HttpRequestMessage CreateRequest(
    HttpMethod method,
    Uri uri,
    RemoteJsonRequestOptions options)
  {
    var request = new HttpRequestMessage(method, uri);
    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    if (!string.IsNullOrWhiteSpace(options.UserAgent))
    {
      request.Headers.UserAgent.ParseAdd(options.UserAgent!.Trim());
    }

    return request;
  }

  private static CancellationTokenSource CreateTimeoutCts(
    TimeSpan timeout,
    CancellationToken callerToken)
  {
    var cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
    var effectiveTimeout = timeout > TimeSpan.Zero ? timeout : RemoteJsonRequestOptions.DefaultTimeout;
    cts.CancelAfter(effectiveTimeout);
    return cts;
  }

  private static async Task<(byte[] Bytes, bool TooLarge)> ReadWithLimitAsync(
    Stream stream,
    long maxBytes,
    CancellationToken cancellationToken)
  {
    var buffer = new byte[StreamBufferSize];
    using var memory = new MemoryStream();
    long totalRead = 0;

    while (true)
    {
      var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
      if (read == 0)
      {
        return (memory.ToArray(), false);
      }

      totalRead += read;
      if (totalRead > maxBytes)
      {
        return (Array.Empty<byte>(), true);
      }

      memory.Write(buffer, 0, read);
    }
  }

  private static string DecodeUtf8WithoutBom(byte[] bytes)
  {
    var offset = 0;
    if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
    {
      offset = 3;
    }

    return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
  }

  /// <inheritdoc />
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    if (_disposeClient)
    {
      _httpClient.Dispose();
    }
  }
}
