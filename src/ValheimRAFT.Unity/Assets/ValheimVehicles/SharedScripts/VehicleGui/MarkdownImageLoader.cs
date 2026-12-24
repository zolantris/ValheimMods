using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using ValheimVehicles.Services;
using Object = UnityEngine.Object;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Fetches remote markdown images off-thread (size guarded) and decodes them into textures on the main thread.
  /// Call <see cref="TakeChanged"/> from Update; when it returns true the markdown should be re-rendered.
  /// </summary>
  public sealed class MarkdownImageLoader
  {
    private const string UserAgent = "ValheimVehicles-Mod/1.0";

    private readonly Dictionary<string, Texture2D?> _cache = new Dictionary<string, Texture2D?>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _pendingBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new object();
    private volatile bool _changed;

    /// <summary>True when a result (texture or failure) is known for the url. Texture is null when the image is unavailable.</summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity Texture2D/HTTP glue; size guard is covered by MarkdownDocumentParser tests." */)]
    public bool TryGet(string url, out Texture2D? texture)
    {
      lock (_lock)
      {
        return _cache.TryGetValue(url, out texture);
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity Texture2D/HTTP glue; size guard is covered by MarkdownDocumentParser tests." */)]
    public void Request(string url)
    {
      if (string.IsNullOrWhiteSpace(url)) return;
      lock (_lock)
      {
        if (_cache.ContainsKey(url) || !_inFlight.Add(url)) return;
      }

      _ = FetchAsync(url);
    }

    /// <summary>Decodes finished downloads on the calling (main) thread. Returns true if anything changed since the last call.</summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity Texture2D/HTTP glue; size guard is covered by MarkdownDocumentParser tests." */)]
    public bool TakeChanged()
    {
      if (!_changed) return false;
      _changed = false;

      List<KeyValuePair<string, byte[]>> batch;
      lock (_lock)
      {
        batch = new List<KeyValuePair<string, byte[]>>(_pendingBytes);
        _pendingBytes.Clear();
      }

      foreach (var kvp in batch)
      {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Texture2D? result = null;
        if (ImageConversion.LoadImage(tex, kvp.Value, true))
        {
          result = tex;
        }
        else
        {
          Object.Destroy(tex);
        }

        lock (_lock)
        {
          _cache[kvp.Key] = result;
        }
      }

      return true;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity Texture2D/HTTP glue; size guard is covered by MarkdownDocumentParser tests." */)]
    private async Task FetchAsync(string url)
    {
      try
      {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        // Reject oversize images from the headers before downloading the body.
        if (!MarkdownDocumentParser.CanEmbedImage(response.Content.Headers.ContentLength))
        {
          Complete(url, null);
          return;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        Complete(url, MarkdownDocumentParser.CanEmbedImage(bytes.Length) ? bytes : null);
      }
      catch
      {
        Complete(url, null);
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity Texture2D/HTTP glue; size guard is covered by MarkdownDocumentParser tests." */)]
    private void Complete(string url, byte[]? bytes)
    {
      lock (_lock)
      {
        _inFlight.Remove(url);
        if (bytes == null)
        {
          _cache[url] = null;
        }
        else
        {
          _pendingBytes[url] = bytes;
        }
      }

      _changed = true;
    }
  }
}
