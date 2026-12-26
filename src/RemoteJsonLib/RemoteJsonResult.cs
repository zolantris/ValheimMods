using System.Net;

namespace RemoteJsonLib;

/// <summary>
/// Categorized failure reasons returned by <see cref="IRemoteJsonClient"/>.
/// </summary>
public enum RemoteJsonErrorCode
{
  None = 0,
  InvalidUrl,
  HttpError,
  InvalidContentType,
  ResponseTooLarge,
  EmptyResponse,
  InvalidJson,
  Timeout,
  Cancelled,
  NetworkError
}

/// <summary>
/// Structured outcome of a remote JSON fetch attempt.
/// </summary>
public sealed class RemoteJsonResult
{
  public bool Success { get; set; }
  public string? Json { get; set; }
  public string? ContentType { get; set; }
  public HttpStatusCode? StatusCode { get; set; }
  public long ByteLength { get; set; }
  public RemoteJsonErrorCode ErrorCode { get; set; }
  public string? ErrorMessage { get; set; }

  public static RemoteJsonResult Ok(string json, string? contentType, HttpStatusCode statusCode, long byteLength)
  {
    return new RemoteJsonResult
    {
      Success = true,
      Json = json,
      ContentType = contentType,
      StatusCode = statusCode,
      ByteLength = byteLength,
      ErrorCode = RemoteJsonErrorCode.None
    };
  }

  public static RemoteJsonResult Fail(
    RemoteJsonErrorCode errorCode,
    string errorMessage,
    HttpStatusCode? statusCode = null,
    string? contentType = null,
    long byteLength = 0)
  {
    return new RemoteJsonResult
    {
      Success = false,
      ErrorCode = errorCode,
      ErrorMessage = errorMessage,
      StatusCode = statusCode,
      ContentType = contentType,
      ByteLength = byteLength
    };
  }
}
