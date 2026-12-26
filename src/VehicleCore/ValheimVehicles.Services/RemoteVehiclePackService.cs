using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RemoteJsonLib;
using ValheimVehicles.Serialization.Snapshots;

namespace ValheimVehicles.Services;

public sealed class RemoteVehiclePackSource
{
  public VehicleSnapshotOriginType OriginType { get; set; } = VehicleSnapshotOriginType.GitHub;
  public string PackName { get; set; } = string.Empty;
  public string Owner { get; set; } = string.Empty;
  public string Repo { get; set; } = string.Empty;
  public string Branch { get; set; } = "main";
  public string Path { get; set; } = "vehicle-snapshots";
  public string ManifestUrl { get; set; } = string.Empty;
}

public sealed class RemoteVehicleDescriptor
{
  public string Name { get; set; } = string.Empty;
  public string DownloadUrl { get; set; } = string.Empty;
  public string PackName { get; set; } = string.Empty;
  public VehicleSnapshotOriginType OriginType { get; set; } = VehicleSnapshotOriginType.GitHub;
  public string OriginSource { get; set; } = string.Empty;
}

public sealed class RemoteVehicleDownloadResult
{
  public bool Success { get; set; }
  public VehicleSnapshotDocument? Document { get; set; }
  public string? SerializedJson { get; set; }
  public string? ErrorMessage { get; set; }
}

public sealed class RemoteVehiclePackService
{
  public const string DefaultUserAgent = "ValheimVehicles-Mod/1.0";

  private readonly IRemoteJsonClient _http;

  public RemoteVehiclePackService(IRemoteJsonClient http)
  {
    _http = http ?? throw new ArgumentNullException(nameof(http));
  }

  private static RemoteJsonRequestOptions CreateRequestOptions(bool allowTextPlain, long maxByteLength)
  {
    return new RemoteJsonRequestOptions
    {
      UserAgent = DefaultUserAgent,
      MaxByteLength = maxByteLength,
      AllowTextPlainContentType = allowTextPlain
    };
  }

  public static RemoteVehiclePackSource CreateDefaultValheimModsSource()
  {
    return new RemoteVehiclePackSource
    {
      OriginType = VehicleSnapshotOriginType.GitHub,
      PackName = "ValheimMods Official",
      Owner = "zolantris",
      Repo = "ValheimMods",
      Branch = "main",
      Path = "vehicle-snapshots"
    };
  }

  public static string BuildGitHubContentsUrl(RemoteVehiclePackSource source)
  {
    if (source == null) throw new ArgumentNullException(nameof(source));
    var path = string.IsNullOrWhiteSpace(source.Path) ? string.Empty : $"/{source.Path.Trim('/')}";
    var branch = string.IsNullOrWhiteSpace(source.Branch) ? "main" : source.Branch.Trim();
    return $"https://api.github.com/repos/{source.Owner.Trim()}/{source.Repo.Trim()}/contents{path}?ref={branch}";
  }

  public async Task<List<RemoteVehicleDescriptor>> ListVehiclesAsync(RemoteVehiclePackSource source)
  {
    if (source == null) throw new ArgumentNullException(nameof(source));
    var results = new List<RemoteVehicleDescriptor>();

    if (source.OriginType == VehicleSnapshotOriginType.GitHub)
    {
      var url = BuildGitHubContentsUrl(source);
      var response = await _http
        .FetchJsonAsync(url, CreateRequestOptions(allowTextPlain: false, RemoteJsonRequestOptions.DefaultMaxByteLength))
        .ConfigureAwait(false);
      if (!response.Success || string.IsNullOrWhiteSpace(response.Json))
      {
        throw new InvalidOperationException(response.ErrorMessage ?? "Failed to fetch GitHub contents JSON.");
      }

      var array = JArray.Parse(response.Json!);
      foreach (var item in array)
      {
        var type = item["type"]?.ToString();
        var name = item["name"]?.ToString() ?? string.Empty;
        var downloadUrl = item["download_url"]?.ToString() ?? string.Empty;
        if (!string.Equals(type, "file", StringComparison.OrdinalIgnoreCase)) continue;
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
        if (string.Equals(name, "vehicle-snapshot.schema.json", StringComparison.OrdinalIgnoreCase)) continue;
        if (string.IsNullOrWhiteSpace(downloadUrl)) continue;

        results.Add(new RemoteVehicleDescriptor
        {
          Name = name.Substring(0, name.Length - 5),
          DownloadUrl = downloadUrl,
          PackName = string.IsNullOrWhiteSpace(source.PackName) ? $"{source.Owner}/{source.Repo}" : source.PackName,
          OriginType = VehicleSnapshotOriginType.GitHub,
          OriginSource = $"{source.Owner}/{source.Repo}@{source.Branch}"
        });
      }
    }
    else if (source.OriginType == VehicleSnapshotOriginType.Thunderstore &&
             !string.IsNullOrWhiteSpace(source.ManifestUrl))
    {
      var response = await _http
        .FetchJsonAsync(source.ManifestUrl, CreateRequestOptions(allowTextPlain: true, RemoteJsonRequestOptions.DefaultMaxByteLength))
        .ConfigureAwait(false);
      if (!response.Success || string.IsNullOrWhiteSpace(response.Json))
      {
        throw new InvalidOperationException(response.ErrorMessage ?? "Failed to fetch Thunderstore manifest JSON.");
      }

      var root = JObject.Parse(response.Json!);
      if (root["vehicles"] is JArray vehicles)
      {
        foreach (var item in vehicles)
        {
          var name = item["name"]?.ToString() ?? string.Empty;
          var downloadUrl = item["url"]?.ToString() ?? string.Empty;
          if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(downloadUrl)) continue;

          results.Add(new RemoteVehicleDescriptor
          {
            Name = name,
            DownloadUrl = downloadUrl,
            PackName = string.IsNullOrWhiteSpace(source.PackName) ? "Thunderstore" : source.PackName,
            OriginType = VehicleSnapshotOriginType.Thunderstore,
            OriginSource = source.ManifestUrl
          });
        }
      }
    }

    return results;
  }

  public async Task<RemoteVehicleDownloadResult> DownloadAndSanitizeAsync(RemoteVehicleDescriptor descriptor)
  {
    var result = new RemoteVehicleDownloadResult();
    if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.DownloadUrl))
    {
      result.ErrorMessage = "Invalid remote vehicle descriptor.";
      return result;
    }

    var requestOptions = CreateRequestOptions(
      allowTextPlain: descriptor.OriginType == VehicleSnapshotOriginType.GitHub,
      maxByteLength: VehicleSnapshotSchema.MaxJsonByteLength);

    var contentLength = await _http.GetContentLengthAsync(descriptor.DownloadUrl, requestOptions).ConfigureAwait(false);
    if (contentLength.HasValue && contentLength.Value > VehicleSnapshotSchema.MaxJsonByteLength)
    {
      result.ErrorMessage = $"Remote snapshot exceeds max size of {VehicleSnapshotSchema.MaxJsonByteLength} bytes.";
      return result;
    }

    var response = await _http.FetchJsonAsync(descriptor.DownloadUrl, requestOptions).ConfigureAwait(false);
    if (!response.Success || string.IsNullOrWhiteSpace(response.Json))
    {
      result.ErrorMessage = response.ErrorMessage ?? "Remote snapshot download failed.";
      return result;
    }

    var rawJson = response.Json!;
    var validation = VehicleSnapshotValidator.ValidateJson(rawJson, descriptor.Name);
    if (!validation.IsValid || validation.Document == null)
    {
      result.ErrorMessage = $"Remote snapshot failed validation: {string.Join("; ", validation.Errors)}";
      return result;
    }

    var doc = validation.Document;
    doc.Origin = new VehicleSnapshotOrigin
    {
      Type = descriptor.OriginType,
      Source = descriptor.OriginSource,
      PackName = descriptor.PackName
    };

    result.Document = doc;
    var rawDocument = JObject.Parse(rawJson);
    if (!rawDocument.TryGetValue("$schema", out _))
    {
      rawDocument["$schema"] = VehicleSnapshotSchema.GetSchemaUrl(
        doc.ModVersion,
        false,
        "stable");
    }
    rawDocument["SchemaVersion"] = VehicleSnapshotSchema.CurrentVersion;
    rawDocument["VehicleName"] = string.IsNullOrWhiteSpace(doc.VehicleName)
      ? descriptor.Name
      : doc.VehicleName;
    rawDocument["CreatedAtUtc"] = string.IsNullOrWhiteSpace(doc.CreatedAtUtc)
      ? DateTime.UtcNow.ToString("O")
      : doc.CreatedAtUtc;
    rawDocument["Origin"] = JObject.FromObject(doc.Origin);
    rawDocument["RequiredMods"] = JArray.FromObject(doc.RequiredMods);
    result.SerializedJson = rawDocument.ToString(Formatting.Indented);
    result.Success = true;
    return result;
  }
}

public sealed class RemotePackSourceRegistry
{
  private readonly List<RemoteVehiclePackSource> _sources = new();

  public IReadOnlyList<RemoteVehiclePackSource> Sources => _sources;

  public RemotePackSourceRegistry()
  {
    _sources.Add(RemoteVehiclePackService.CreateDefaultValheimModsSource());
  }

  public bool AddGitHubSource(string packName, string ownerRepo, string branch, string path, out string error)
  {
    error = string.Empty;
    if (string.IsNullOrWhiteSpace(ownerRepo) || !ownerRepo.Contains('/'))
    {
      error = "Owner/Repo must be in 'owner/repo' format.";
      return false;
    }

    var parts = ownerRepo.Trim().Split('/');
    if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
    {
      error = "Owner/Repo must be in 'owner/repo' format.";
      return false;
    }

    var cleanBranch = string.IsNullOrWhiteSpace(branch) ? "main" : branch.Trim();
    var cleanPath = string.IsNullOrWhiteSpace(path) ? "vehicle-snapshots" : path.Trim().Trim('/');
    var cleanName = string.IsNullOrWhiteSpace(packName) ? $"{parts[0]}/{parts[1]}@{cleanBranch}" : packName.Trim();

    _sources.Add(new RemoteVehiclePackSource
    {
      OriginType = VehicleSnapshotOriginType.GitHub,
      PackName = cleanName,
      Owner = parts[0].Trim(),
      Repo = parts[1].Trim(),
      Branch = cleanBranch,
      Path = cleanPath
    });
    return true;
  }

  public bool AddThunderstoreSource(string packName, string manifestUrl, out string error)
  {
    error = string.Empty;
    if (string.IsNullOrWhiteSpace(manifestUrl) ||
        (!manifestUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
         !manifestUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
    {
      error = "Manifest URL must start with http:// or https://.";
      return false;
    }

    _sources.Add(new RemoteVehiclePackSource
    {
      OriginType = VehicleSnapshotOriginType.Thunderstore,
      PackName = string.IsNullOrWhiteSpace(packName) ? "Thunderstore Pack" : packName.Trim(),
      ManifestUrl = manifestUrl.Trim()
    });
    return true;
  }

  public bool RemoveAt(int index)
  {
    if (index <= 0 || index >= _sources.Count) return false; // index 0 is default official source
    _sources.RemoveAt(index);
    return true;
  }

  public string SerializeJson() => JsonConvert.SerializeObject(_sources, Formatting.Indented);

  public void LoadFromJson(string? json)
  {
    if (string.IsNullOrWhiteSpace(json)) return;
    var parsed = JsonConvert.DeserializeObject<List<RemoteVehiclePackSource>>(json);
    if (parsed == null || parsed.Count == 0) return;
    _sources.Clear();
    for (var i = 0; i < parsed.Count; i++)
    {
      var source = parsed[i];
      if (i == 0 &&
          source.OriginType == VehicleSnapshotOriginType.GitHub &&
          string.Equals(source.Owner, "zolantris", StringComparison.OrdinalIgnoreCase) &&
          string.Equals(source.Repo, "ValheimMods", StringComparison.OrdinalIgnoreCase) &&
          string.Equals(source.Branch, "main", StringComparison.OrdinalIgnoreCase) &&
          (string.IsNullOrWhiteSpace(source.Path) ||
           string.Equals(source.Path, "vehicles", StringComparison.OrdinalIgnoreCase)))
      {
        source.Path = "vehicle-snapshots";
      }
    }
    _sources.AddRange(parsed);
  }
}
