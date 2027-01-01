using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace ValheimVehicles.Services;

/// <summary>
/// Minimal result DTO for soft-loaded remote JSON fetches without referencing RemoteJsonLib directly.
/// </summary>
public sealed class RemoteJsonFetchResult
{
  public bool Success { get; set; }
  public string? Json { get; set; }
  public string? ErrorMessage { get; set; }

  public static RemoteJsonFetchResult Ok(string json)
  {
    return new RemoteJsonFetchResult
    {
      Success = true,
      Json = json
    };
  }

  public static RemoteJsonFetchResult Fail(string errorMessage)
  {
    return new RemoteJsonFetchResult
    {
      Success = false,
      ErrorMessage = errorMessage
    };
  }
}

/// <summary>
/// Seam allowing VehicleCore and VehicleTools to fetch remote JSON without a hard assembly dependency on RemoteJsonLib.
/// </summary>
public interface IRemoteJsonFetcher
{
  bool IsAvailable { get; }

  Task<RemoteJsonFetchResult> FetchJsonAsync(
    string url,
    bool allowTextPlain,
    long maxByteLength,
    string userAgent,
    CancellationToken cancellationToken = default);

  Task<long?> GetContentLengthAsync(
    string url,
    bool allowTextPlain,
    long maxByteLength,
    string userAgent,
    CancellationToken cancellationToken = default);
}

/// <summary>
/// Soft-loads <c>RemoteJsonLib.RemoteJsonClient</c> via reflection when present in the process.
/// Never throws when RemoteJsonLib is absent or removed from Thunderstore.
/// </summary>
public sealed class OptionalRemoteJsonFetcher : IRemoteJsonFetcher
{
  public const long DefaultMaxByteLength = 5 * 1024 * 1024;
  public const string RemoteJsonClientTypeName = "RemoteJsonLib.RemoteJsonClient, RemoteJsonLib";
  public const string MissingLibraryMessage =
    "RemoteJsonLib is not installed. Install RemoteJsonLib to enable remote vehicle downloads.";

  public static readonly OptionalRemoteJsonFetcher Shared = new();

  private readonly Func<Type?> _clientTypeResolver;
  private readonly object _initLock = new();
  private bool _initialized;
  private ReflectedClient? _client;

  public OptionalRemoteJsonFetcher(Func<Type?>? clientTypeResolver = null)
  {
    _clientTypeResolver = clientTypeResolver ?? ResolveRemoteJsonClientType;
  }

  public bool IsAvailable => GetOrInitializeClient() != null;

  public async Task<RemoteJsonFetchResult> FetchJsonAsync(
    string url,
    bool allowTextPlain,
    long maxByteLength,
    string userAgent,
    CancellationToken cancellationToken = default)
  {
    var client = GetOrInitializeClient();
    if (client == null)
    {
      return RemoteJsonFetchResult.Fail(MissingLibraryMessage);
    }

    try
    {
      var options = client.CreateOptions(allowTextPlain, maxByteLength, userAgent);
      var task = (Task)client.FetchJsonMethod.Invoke(client.Instance, new object?[] { url, options, cancellationToken })!;
      await task.ConfigureAwait(false);
      var resultObj = task.GetType().GetProperty("Result")?.GetValue(task);
      if (resultObj == null)
      {
        return RemoteJsonFetchResult.Fail("RemoteJsonLib returned a null result.");
      }

      var resultType = resultObj.GetType();
      var success = resultType.GetProperty("Success")?.GetValue(resultObj) is true;
      var json = resultType.GetProperty("Json")?.GetValue(resultObj) as string;
      var errorMessage = resultType.GetProperty("ErrorMessage")?.GetValue(resultObj) as string;
      return success && json != null
        ? RemoteJsonFetchResult.Ok(json)
        : RemoteJsonFetchResult.Fail(errorMessage ?? "Remote JSON fetch failed.");
    }
    catch (TargetInvocationException tie) when (tie.InnerException != null)
    {
      return RemoteJsonFetchResult.Fail(tie.InnerException.Message);
    }
    catch (Exception ex)
    {
      return RemoteJsonFetchResult.Fail(ex.Message);
    }
  }

  public async Task<long?> GetContentLengthAsync(
    string url,
    bool allowTextPlain,
    long maxByteLength,
    string userAgent,
    CancellationToken cancellationToken = default)
  {
    var client = GetOrInitializeClient();
    if (client == null)
    {
      return null;
    }

    try
    {
      var options = client.CreateOptions(allowTextPlain, maxByteLength, userAgent);
      var task = (Task)client.GetContentLengthMethod.Invoke(client.Instance, new object?[] { url, options, cancellationToken })!;
      await task.ConfigureAwait(false);
      return task.GetType().GetProperty("Result")?.GetValue(task) as long?;
    }
    catch
    {
      return null;
    }
  }

  private ReflectedClient? GetOrInitializeClient()
  {
    lock (_initLock)
    {
      if (_initialized)
      {
        return _client;
      }

      _initialized = true;
      try
      {
        var clientType = _clientTypeResolver();
        if (clientType == null)
        {
          return null;
        }

        var fetchMethod = clientType.GetMethod("FetchJsonAsync", BindingFlags.Public | BindingFlags.Instance);
        var headMethod = clientType.GetMethod("GetContentLengthAsync", BindingFlags.Public | BindingFlags.Instance);
        if (fetchMethod == null || headMethod == null)
        {
          return null;
        }

        var fetchParams = fetchMethod.GetParameters();
        var optionsType = fetchParams.Length >= 2 ? fetchParams[1].ParameterType : null;
        if (optionsType == null)
        {
          return null;
        }

        var instance = Activator.CreateInstance(clientType);
        if (instance == null)
        {
          return null;
        }

        _client = new ReflectedClient(instance, fetchMethod, headMethod, optionsType);
        return _client;
      }
      catch
      {
        return null;
      }
    }
  }

  private static Type? ResolveRemoteJsonClientType()
  {
    var assemblies = AppDomain.CurrentDomain.GetAssemblies();
    for (var i = 0; i < assemblies.Length; i++)
    {
      var assembly = assemblies[i];
      if (!string.Equals(assembly.GetName().Name, "RemoteJsonLib", StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      return assembly.GetType("RemoteJsonLib.RemoteJsonClient", throwOnError: false);
    }

    return Type.GetType(RemoteJsonClientTypeName, throwOnError: false);
  }

  private sealed class ReflectedClient
  {
    public object Instance { get; }
    public MethodInfo FetchJsonMethod { get; }
    public MethodInfo GetContentLengthMethod { get; }
    public Type OptionsType { get; }

    public ReflectedClient(
      object instance,
      MethodInfo fetchJsonMethod,
      MethodInfo getContentLengthMethod,
      Type optionsType)
    {
      Instance = instance;
      FetchJsonMethod = fetchJsonMethod;
      GetContentLengthMethod = getContentLengthMethod;
      OptionsType = optionsType;
    }

    public object CreateOptions(bool allowTextPlain, long maxByteLength, string userAgent)
    {
      var options = Activator.CreateInstance(OptionsType)!;
      OptionsType.GetProperty("UserAgent")?.SetValue(options, userAgent);
      OptionsType.GetProperty("MaxByteLength")?.SetValue(options, maxByteLength);
      OptionsType.GetProperty("AllowTextPlainContentType")?.SetValue(options, allowTextPlain);
      return options;
    }
  }
}
