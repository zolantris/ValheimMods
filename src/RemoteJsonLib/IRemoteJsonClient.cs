using System.Threading;
using System.Threading.Tasks;

namespace RemoteJsonLib;

/// <summary>
/// Minimal read-only HTTP client interface for fetching validated JSON documents
/// from caller-provided endpoints.
/// </summary>
public interface IRemoteJsonClient
{
  /// <summary>
  /// Fetches a remote JSON document from <paramref name="url"/> using the configured guards.
  /// </summary>
  Task<RemoteJsonResult> FetchJsonAsync(
    string url,
    RemoteJsonRequestOptions? options = null,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Issues a HEAD request for <paramref name="url"/> and returns the reported Content-Length if available.
  /// </summary>
  Task<long?> GetContentLengthAsync(
    string url,
    RemoteJsonRequestOptions? options = null,
    CancellationToken cancellationToken = default);
}
