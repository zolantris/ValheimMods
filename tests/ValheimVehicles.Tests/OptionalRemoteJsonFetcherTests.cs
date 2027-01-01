using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class OptionalRemoteJsonFetcherTests
{
  private sealed class FakeOptions
  {
    public string? UserAgent { get; set; }
    public long MaxByteLength { get; set; }
    public bool AllowTextPlainContentType { get; set; }
  }

  private sealed class FakeResult
  {
    public bool Success { get; set; }
    public string? Json { get; set; }
    public string? ErrorMessage { get; set; }
  }

  private sealed class FakeClient
  {
    public Task<FakeResult?> FetchJsonAsync(string url, FakeOptions options, CancellationToken cancellationToken)
    {
      if (url == "https://example.test/ok.json")
      {
        return Task.FromResult<FakeResult?>(new FakeResult
        {
          Success = true,
          Json = $"{{\"ua\":\"{options.UserAgent}\",\"max\":{options.MaxByteLength},\"plain\":{options.AllowTextPlainContentType.ToString().ToLowerInvariant()}}}"
        });
      }

      if (url == "https://example.test/null.json")
      {
        return Task.FromResult<FakeResult?>(null);
      }

      if (url == "https://example.test/throw.json")
      {
        throw new InvalidOperationException("boom");
      }

      return Task.FromResult<FakeResult?>(new FakeResult
      {
        Success = false,
        ErrorMessage = "HTTP 404"
      });
    }

    public Task<long?> GetContentLengthAsync(string url, FakeOptions options, CancellationToken cancellationToken)
    {
      if (url == "https://example.test/throw.json")
      {
        throw new InvalidOperationException("head boom");
      }

      return Task.FromResult<long?>(url == "https://example.test/ok.json" ? 123L : null);
    }
  }

  private sealed class MissingMethodsClient
  {
  }

  private sealed class BadSignatureClient
  {
    public Task<FakeResult> FetchJsonAsync(string url) => Task.FromResult(new FakeResult());
    public Task<long?> GetContentLengthAsync(string url) => Task.FromResult<long?>(null);
  }

  private sealed class ThrowingCtorClient
  {
    public ThrowingCtorClient()
    {
      throw new InvalidOperationException("ctor failed");
    }

    public Task<FakeResult> FetchJsonAsync(string url, FakeOptions options, CancellationToken ct) =>
      Task.FromResult(new FakeResult());

    public Task<long?> GetContentLengthAsync(string url, FakeOptions options, CancellationToken ct) =>
      Task.FromResult<long?>(null);
  }

  [Test]
  public async Task MissingLibrary_ReturnsUnavailableAndGracefulFailure()
  {
    var fetcher = new OptionalRemoteJsonFetcher(() => null);

    Assert.That(fetcher.IsAvailable, Is.False);
    // Repeated check hits cached initialization branch.
    Assert.That(fetcher.IsAvailable, Is.False);

    var fetchResult = await fetcher.FetchJsonAsync("https://example.test/ok.json", false, 1024, "TestAgent/1.0");
    Assert.That(fetchResult.Success, Is.False);
    Assert.That(fetchResult.ErrorMessage, Is.EqualTo(OptionalRemoteJsonFetcher.MissingLibraryMessage));

    var length = await fetcher.GetContentLengthAsync("https://example.test/ok.json", false, 1024, "TestAgent/1.0");
    Assert.That(length, Is.Null);
  }

  [Test]
  public void ResolverAndClientShapeErrors_FailGracefully()
  {
    Assert.That(new OptionalRemoteJsonFetcher(() => throw new InvalidOperationException("resolver failed")).IsAvailable, Is.False);
    Assert.That(new OptionalRemoteJsonFetcher(() => typeof(MissingMethodsClient)).IsAvailable, Is.False);
    Assert.That(new OptionalRemoteJsonFetcher(() => typeof(BadSignatureClient)).IsAvailable, Is.False);
    Assert.That(new OptionalRemoteJsonFetcher(() => typeof(ThrowingCtorClient)).IsAvailable, Is.False);
  }

  [Test]
  public async Task PresentCompatibleClient_ForwardsOptionsAndHandlesResults()
  {
    var fetcher = new OptionalRemoteJsonFetcher(() => typeof(FakeClient));

    Assert.That(fetcher.IsAvailable, Is.True);

    var ok = await fetcher.FetchJsonAsync("https://example.test/ok.json", true, 4096, "Mod/1.0");
    Assert.That(ok.Success, Is.True);
    Assert.That(ok.Json, Is.EqualTo("{\"ua\":\"Mod/1.0\",\"max\":4096,\"plain\":true}"));

    var fail = await fetcher.FetchJsonAsync("https://example.test/missing.json", false, 4096, "Mod/1.0");
    Assert.That(fail.Success, Is.False);
    Assert.That(fail.ErrorMessage, Is.EqualTo("HTTP 404"));

    var nullResult = await fetcher.FetchJsonAsync("https://example.test/null.json", false, 4096, "Mod/1.0");
    Assert.That(nullResult.Success, Is.False);
    Assert.That(nullResult.ErrorMessage, Does.Contain("null result"));

    var thrown = await fetcher.FetchJsonAsync("https://example.test/throw.json", false, 4096, "Mod/1.0");
    Assert.That(thrown.Success, Is.False);
    Assert.That(thrown.ErrorMessage, Is.EqualTo("boom"));

    var len = await fetcher.GetContentLengthAsync("https://example.test/ok.json", false, 4096, "Mod/1.0");
    Assert.That(len, Is.EqualTo(123L));

    var nullLen = await fetcher.GetContentLengthAsync("https://example.test/missing.json", false, 4096, "Mod/1.0");
    Assert.That(nullLen, Is.Null);

    var thrownLen = await fetcher.GetContentLengthAsync("https://example.test/throw.json", false, 4096, "Mod/1.0");
    Assert.That(thrownLen, Is.Null);
  }

  [Test]
  public void DefaultSharedResolver_DoesNotThrowWhenLibraryNotLoaded()
  {
    var fetcher = new OptionalRemoteJsonFetcher();
    Assert.DoesNotThrow(() =>
    {
      _ = fetcher.IsAvailable;
    });
  }
}
