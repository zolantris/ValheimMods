using System.Reflection;
using System.Runtime.Loader;

namespace ValheimMods.TestKit;

/// <summary>
/// Resolves Unity, Valheim, BepInEx, and mod dependency assemblies from the repo's
/// libs/ and dependencies/ folders at test runtime without copying them into test bin/.
/// </summary>
public static class GameLibsAssemblyResolver
{
  private static int _initialized;
  private static string[] _probeDirs = Array.Empty<string>();

  public static void Initialize()
  {
    if (Interlocked.Exchange(ref _initialized, 1) != 0)
    {
      return;
    }

    _probeDirs = DiscoverProbeDirectories();
    AssemblyLoadContext.Default.Resolving += ResolveFromLoadContext;
    AppDomain.CurrentDomain.AssemblyResolve += ResolveFromAppDomain;

    TrySilenceGameLogger();
  }

  private static string[] DiscoverProbeDirectories()
  {
    var dirs = new List<string>();

    var envManaged = Environment.GetEnvironmentVariable("VALHEIM_MANAGED_DATA_PATH");
    if (!string.IsNullOrWhiteSpace(envManaged) && Directory.Exists(envManaged))
    {
      dirs.Add(Path.GetFullPath(envManaged));
    }

    var current = new DirectoryInfo(AppContext.BaseDirectory);
    while (current != null)
    {
      var libsDir = Path.Combine(current.FullName, "libs");
      if (File.Exists(Path.Combine(libsDir, "UnityEngine.CoreModule.dll")))
      {
        dirs.Add(libsDir);
        var depsDir = Path.Combine(current.FullName, "dependencies");
        if (Directory.Exists(depsDir))
        {
          dirs.Add(depsDir);
        }
        break;
      }
      current = current.Parent;
    }

    return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
  }

  private static Assembly? ResolveFromLoadContext(AssemblyLoadContext context, AssemblyName assemblyName)
  {
    var path = FindAssemblyPath(assemblyName.Name);
    return path != null ? context.LoadFromAssemblyPath(path) : null;
  }

  private static Assembly? ResolveFromAppDomain(object? sender, ResolveEventArgs args)
  {
    var name = new AssemblyName(args.Name).Name;
    var path = FindAssemblyPath(name);
    return path != null ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
  }

  private static string? FindAssemblyPath(string? simpleName)
  {
    if (string.IsNullOrWhiteSpace(simpleName))
    {
      return null;
    }

    foreach (var dir in _probeDirs)
    {
      var candidate = Path.Combine(dir, simpleName + ".dll");
      if (File.Exists(candidate))
      {
        return candidate;
      }
    }

    return null;
  }

  /// <summary>
  /// Sets Zolantris.Shared.LoggerProvider.ActiveLogLevel = LogLevel.None (0) via reflection
  /// so headless tests never hit UnityEngine.Debug.Log or Time.realtimeSinceStartup ICalls.
  /// </summary>
  public static void TrySilenceGameLogger()
  {
    try
    {
      var loggerType = Type.GetType("Zolantris.Shared.LoggerProvider, Shared", throwOnError: false);
      if (loggerType == null)
      {
        return;
      }

      var field = loggerType.GetField("ActiveLogLevel", BindingFlags.Public | BindingFlags.Static);
      if (field != null && field.FieldType.IsEnum)
      {
        field.SetValue(null, Enum.ToObject(field.FieldType, 0));
      }
    }
    catch
    {
      // Non-fatal: Shared assembly may not be referenced by every test project.
    }
  }
}
