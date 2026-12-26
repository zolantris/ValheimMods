using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace RemoteJsonLib.Tests;

[TestFixture]
public class RemoteJsonGuardTests
{
  [TestCase(null)]
  [TestCase("")]
  [TestCase("   ")]
  [TestCase("/relative/path.json")]
  [TestCase("not a url")]
  [TestCase("file:///C:/secrets.json")]
  [TestCase("ftp://example.com/data.json")]
  [TestCase("data:application/json,{}")]
  public void TryValidateUrl_RejectsInvalidOrUnsupportedUrls(string? url)
  {
    var ok = RemoteJsonGuard.TryValidateUrl(url, out var uri, out var error);
    Assert.That(ok, Is.False);
    Assert.That(uri, Is.Null);
    Assert.That(error, Is.Not.Empty);
  }

  [TestCase("https://example.com/data.json")]
  [TestCase("http://example.com/data.json")]
  [TestCase("  https://api.github.com/repos/a/b/contents  ")]
  public void TryValidateUrl_AcceptsHttpAndHttps(string url)
  {
    var ok = RemoteJsonGuard.TryValidateUrl(url, out var uri, out var error);
    Assert.That(ok, Is.True);
    Assert.That(uri, Is.Not.Null);
    Assert.That(error, Is.Empty);
  }

  [TestCase("application/json", false, true)]
  [TestCase("APPLICATION/JSON", false, true)]
  [TestCase("text/json", false, true)]
  [TestCase("application/vnd.github+json", false, true)]
  [TestCase("application/problem+json", false, true)]
  [TestCase("text/plain", false, false)]
  [TestCase("text/plain", true, true)]
  [TestCase("text/html", false, false)]
  [TestCase("text/html", true, false)]
  [TestCase("application/octet-stream", true, false)]
  [TestCase("image/png", true, false)]
  [TestCase("", true, false)]
  [TestCase(null, true, false)]
  public void IsAllowedContentType_EnforcesJsonMediaTypes(string? mediaType, bool allowTextPlain, bool expected)
  {
    Assert.That(RemoteJsonGuard.IsAllowedContentType(mediaType, allowTextPlain), Is.EqualTo(expected));
  }

  [TestCase(null)]
  [TestCase("")]
  [TestCase("   \r\n  ")]
  [TestCase("<html><body>Error</body></html>")]
  [TestCase("\"just a string\"")]
  [TestCase("12345")]
  [TestCase("{broken")]
  [TestCase("{\"a\":1} trailing")]
  [TestCase("[1,2,3] extra")]
  public void ValidateJsonPayload_RejectsNonJsonAndMalformedPayloads(string? payload)
  {
    var ok = RemoteJsonGuard.ValidateJsonPayload(payload, 32, out var error);
    Assert.That(ok, Is.False);
    Assert.That(error, Is.Not.Empty);
  }

  [Test]
  public void ValidateJsonPayload_AcceptsValidObjectAndArray()
  {
    Assert.That(RemoteJsonGuard.ValidateJsonPayload("{\"ok\":true}", 32, out var err1), Is.True);
    Assert.That(err1, Is.Empty);
    Assert.That(RemoteJsonGuard.ValidateJsonPayload(" [1, 2, {\"a\": \"b\"}] ", 0, out var err2), Is.True);
    Assert.That(err2, Is.Empty);
  }

  [Test]
  public void ValidateJsonPayload_RejectsExcessiveNestingDepth()
  {
    var deep = new string('[', 20) + "1" + new string(']', 20);
    Assert.That(RemoteJsonGuard.ValidateJsonPayload(deep, 5, out var error), Is.False);
    Assert.That(error, Does.Contain("not valid JSON"));
  }
}

[TestFixture]
public class RemoteJsonClientTests
{
  private sealed class StubHttpMessageHandler : HttpMessageHandler
  {
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public HttpRequestMessage? LastRequest { get; private set; }

    public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
      _handler = handler;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      LastRequest = request;
      return _handler(request, cancellationToken);
    }
  }

  private sealed class ChunkedStream : Stream
  {
    private readonly byte[] _data;
    private readonly int _chunkSize;
    private int _offset;

    public ChunkedStream(byte[] data, int chunkSize = 16)
    {
      _data = data;
      _chunkSize = chunkSize;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count)
    {
      if (_offset >= _data.Length) return 0;
      var toCopy = Math.Min(Math.Min(count, _chunkSize), _data.Length - _offset);
      Buffer.BlockCopy(_data, _offset, buffer, offset, toCopy);
      _offset += toCopy;
      return toCopy;
    }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
  }

  [Test]
  public void Constructor_ThrowsOnNullHandler()
  {
    Assert.Throws<ArgumentNullException>(() => new RemoteJsonClient(null!));
  }

  [Test]
  public void DefaultConstructor_AndDispose_AreIdempotent()
  {
    var client = new RemoteJsonClient();
    Assert.DoesNotThrow(() => client.Dispose());
    Assert.DoesNotThrow(() => client.Dispose());
  }

  [Test]
  public async Task FetchJsonAsync_ReturnsJson_AndSetsHeaders()
  {
    var handler = new StubHttpMessageHandler((_, _) =>
    {
      var response = new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new StringContent("{\"hello\":\"world\"}", Encoding.UTF8, "application/json")
      };
      return Task.FromResult(response);
    });

    using var client = new RemoteJsonClient(handler, disposeHandler: true);
    var result = await client.FetchJsonAsync("https://example.com/vehicle.json", new RemoteJsonRequestOptions
    {
      UserAgent = "TestAgent/2.0"
    });

    Assert.That(result.Success, Is.True);
    Assert.That(result.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.None));
    Assert.That(result.Json, Is.EqualTo("{\"hello\":\"world\"}"));
    Assert.That(result.ContentType, Is.EqualTo("application/json"));
    Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    Assert.That(result.ByteLength, Is.GreaterThan(0));
    Assert.That(handler.LastRequest?.Headers.UserAgent.ToString(), Does.Contain("TestAgent/2.0"));
    Assert.That(handler.LastRequest?.Headers.Accept.ToString(), Does.Contain("application/json"));
  }

  [Test]
  public async Task FetchJsonAsync_StripsUtf8Bom_AndSupportsDefaultOptions()
  {
    var jsonBytes = Encoding.UTF8.GetBytes("{\"bom\":true}");
    var withBom = new byte[jsonBytes.Length + 3];
    withBom[0] = 0xEF;
    withBom[1] = 0xBB;
    withBom[2] = 0xBF;
    Buffer.BlockCopy(jsonBytes, 0, withBom, 3, jsonBytes.Length);

    var handler = new StubHttpMessageHandler((_, _) =>
    {
      var content = new ByteArrayContent(withBom);
      content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.github+json");
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    });

    using var client = new RemoteJsonClient(handler, disposeHandler: true);
    var result = await client.FetchJsonAsync("https://api.github.com/test");

    Assert.That(result.Success, Is.True);
    Assert.That(result.Json, Is.EqualTo("{\"bom\":true}"));
  }

  [Test]
  public async Task FetchJsonAsync_RejectsInvalidUrl_BeforeSendingRequest()
  {
    var called = false;
    var handler = new StubHttpMessageHandler((_, _) =>
    {
      called = true;
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    });

    using var client = new RemoteJsonClient(handler, disposeHandler: true);
    var result = await client.FetchJsonAsync("file:///etc/passwd");

    Assert.That(called, Is.False);
    Assert.That(result.Success, Is.False);
    Assert.That(result.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.InvalidUrl));
  }

  [Test]
  public async Task FetchJsonAsync_HandlesNonSuccessHttpStatus()
  {
    var handler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { ReasonPhrase = "Not Found" }));

    using var client = new RemoteJsonClient(handler, disposeHandler: true);
    var result = await client.FetchJsonAsync("https://example.com/missing.json");

    Assert.That(result.Success, Is.False);
    Assert.That(result.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.HttpError));
    Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
  }

  [Test]
  public async Task FetchJsonAsync_RespectsAllowTextPlainContentType()
  {
    var handler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new StringContent("{\"raw\":1}", Encoding.UTF8, "text/plain")
      }));

    using var client = new RemoteJsonClient(handler, disposeHandler: true);

    var rejected = await client.FetchJsonAsync("https://raw.githubusercontent.com/a/b/main/x.json");
    Assert.That(rejected.Success, Is.False);
    Assert.That(rejected.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.InvalidContentType));

    var allowed = await client.FetchJsonAsync(
      "https://raw.githubusercontent.com/a/b/main/x.json",
      new RemoteJsonRequestOptions { AllowTextPlainContentType = true });
    Assert.That(allowed.Success, Is.True);
    Assert.That(allowed.Json, Is.EqualTo("{\"raw\":1}"));
  }

  [Test]
  public async Task FetchJsonAsync_RejectsHtmlEvenWith200()
  {
    var handler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new StringContent("<html><body>Oops</body></html>", Encoding.UTF8, "text/html")
      }));

    using var client = new RemoteJsonClient(handler, disposeHandler: true);
    var result = await client.FetchJsonAsync("https://example.com/page");

    Assert.That(result.Success, Is.False);
    Assert.That(result.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.InvalidContentType));
  }

  [Test]
  public async Task FetchJsonAsync_RejectsOversizedContentLengthHeader_AndStreamingBody()
  {
    var bigJson = Encoding.UTF8.GetBytes("{\"data\":\"" + new string('x', 200) + "\"}");

    // Header exceeds limit
    var headerHandler = new StubHttpMessageHandler((_, _) =>
    {
      var content = new ByteArrayContent(bigJson);
      content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
      content.Headers.ContentLength = 9999;
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    });

    using (var headerClient = new RemoteJsonClient(headerHandler, disposeHandler: true))
    {
      var res = await headerClient.FetchJsonAsync(
        "https://example.com/huge.json",
        new RemoteJsonRequestOptions { MaxByteLength = 50 });
      Assert.That(res.Success, Is.False);
      Assert.That(res.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.ResponseTooLarge));
    }

    // Missing Content-Length header, exceeded while streaming
    var streamHandler = new StubHttpMessageHandler((_, _) =>
    {
      var content = new StreamContent(new ChunkedStream(bigJson, 16));
      content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    });

    using (var streamClient = new RemoteJsonClient(streamHandler, disposeHandler: true))
    {
      var res = await streamClient.FetchJsonAsync(
        "https://example.com/chunked.json",
        new RemoteJsonRequestOptions { MaxByteLength = 50 });
      Assert.That(res.Success, Is.False);
      Assert.That(res.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.ResponseTooLarge));
    }
  }

  [Test]
  public async Task FetchJsonAsync_RejectsEmptyWhitespaceAndMalformedJson()
  {
    var emptyHandler = new StubHttpMessageHandler((_, _) =>
    {
      var content = new ByteArrayContent(Array.Empty<byte>());
      content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    });
    using (var client = new RemoteJsonClient(emptyHandler, disposeHandler: true))
    {
      var res = await client.FetchJsonAsync("https://example.com/empty.json");
      Assert.That(res.Success, Is.False);
      Assert.That(res.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.EmptyResponse));
    }

    var whitespaceHandler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new StringContent("   \n\t  ", Encoding.UTF8, "application/json")
      }));
    using (var client = new RemoteJsonClient(whitespaceHandler, disposeHandler: true))
    {
      var res = await client.FetchJsonAsync("https://example.com/ws.json");
      Assert.That(res.Success, Is.False);
      Assert.That(res.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.EmptyResponse));
    }

    var htmlJsonHandler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
      {
        Content = new StringContent("<html>proxy error</html>", Encoding.UTF8, "application/json")
      }));
    using (var client = new RemoteJsonClient(htmlJsonHandler, disposeHandler: true))
    {
      var res = await client.FetchJsonAsync("https://example.com/bad.json");
      Assert.That(res.Success, Is.False);
      Assert.That(res.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.InvalidJson));
    }
  }

  [Test]
  public async Task FetchJsonAsync_MapsTimeoutCancellationAndNetworkErrors()
  {
    var slowHandler = new StubHttpMessageHandler(async (_, ct) =>
    {
      await Task.Delay(TimeSpan.FromSeconds(5), ct);
      return new HttpResponseMessage(HttpStatusCode.OK);
    });

    using (var client = new RemoteJsonClient(slowHandler, disposeHandler: false))
    {
      var timedOut = await client.FetchJsonAsync(
        "https://example.com/slow.json",
        new RemoteJsonRequestOptions { Timeout = TimeSpan.FromMilliseconds(30), UserAgent = null });
      Assert.That(timedOut.Success, Is.False);
      Assert.That(timedOut.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.Timeout));

      using var cts = new CancellationTokenSource();
      cts.Cancel();
      var cancelled = await client.FetchJsonAsync(
        "https://example.com/cancel.json",
        new RemoteJsonRequestOptions { Timeout = TimeSpan.Zero },
        cts.Token);
      Assert.That(cancelled.Success, Is.False);
      Assert.That(cancelled.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.Cancelled));
    }
    slowHandler.Dispose();

    var failHandler = new StubHttpMessageHandler((_, _) =>
      throw new HttpRequestException("connection refused"));
    using (var client = new RemoteJsonClient(failHandler, disposeHandler: true))
    {
      var netErr = await client.FetchJsonAsync("https://example.com/down.json");
      Assert.That(netErr.Success, Is.False);
      Assert.That(netErr.ErrorCode, Is.EqualTo(RemoteJsonErrorCode.NetworkError));
    }
  }

  [Test]
  public async Task GetContentLengthAsync_HandlesSuccessFailureInvalidUrlAndErrors()
  {
    var okHandler = new StubHttpMessageHandler((_, _) =>
    {
      var content = new ByteArrayContent(new byte[42]);
      content.Headers.ContentLength = 42;
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    });

    using (var client = new RemoteJsonClient(okHandler, disposeHandler: true))
    {
      Assert.That(await client.GetContentLengthAsync("https://example.com/a.json"), Is.EqualTo(42));
      Assert.That(await client.GetContentLengthAsync("file:///bad"), Is.Null);
    }

    var notFoundHandler = new StubHttpMessageHandler((_, _) =>
      Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
    using (var client = new RemoteJsonClient(notFoundHandler, disposeHandler: true))
    {
      Assert.That(await client.GetContentLengthAsync("https://example.com/missing.json"), Is.Null);
    }

    var netErrHandler = new StubHttpMessageHandler((_, _) =>
      throw new HttpRequestException("dns failed"));
    using (var client = new RemoteJsonClient(netErrHandler, disposeHandler: true))
    {
      Assert.That(await client.GetContentLengthAsync("https://example.com/err.json"), Is.Null);
    }

    var slowHandler = new StubHttpMessageHandler(async (_, ct) =>
    {
      await Task.Delay(TimeSpan.FromSeconds(5), ct);
      return new HttpResponseMessage(HttpStatusCode.OK);
    });
    using (var client = new RemoteJsonClient(slowHandler, disposeHandler: true))
    {
      var len = await client.GetContentLengthAsync(
        "https://example.com/slow.json",
        new RemoteJsonRequestOptions { Timeout = TimeSpan.FromMilliseconds(20) });
      Assert.That(len, Is.Null);
    }
  }
}
