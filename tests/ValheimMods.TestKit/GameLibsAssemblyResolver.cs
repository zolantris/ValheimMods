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
    TrySilenceJotunnLogger();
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

  public static Func<string, Assembly?>? CustomAssemblyLoader { get; set; }

  private static Assembly? ResolveFromLoadContext(AssemblyLoadContext context, AssemblyName assemblyName)
  {
    var path = FindAssemblyPath(assemblyName.Name);
    if (path == null)
    {
      return null;
    }

    if (CustomAssemblyLoader != null)
    {
      var custom = CustomAssemblyLoader(path);
      if (custom != null)
      {
        return custom;
      }
    }

    return context.LoadFromAssemblyPath(path);
  }

  private static Assembly? ResolveFromAppDomain(object? sender, ResolveEventArgs args)
  {
    var name = new AssemblyName(args.Name).Name;
    var path = FindAssemblyPath(name);
    if (path == null)
    {
      return null;
    }

    if (CustomAssemblyLoader != null)
    {
      var custom = CustomAssemblyLoader(path);
      if (custom != null)
      {
        return custom;
      }
    }

    return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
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
  /// Sets Zolantris.ModUtils.LoggerProvider.ActiveLogLevel = LogLevel.None (0) via reflection
  /// so headless tests never hit UnityEngine.Debug.Log or Time.realtimeSinceStartup ICalls.
  /// </summary>
  public static void TrySilenceGameLogger()
  {
    try
    {
      var loggerType = Type.GetType("Zolantris.ModUtils.LoggerProvider, Zolantris.ModUtils", throwOnError: false);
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

  /// <summary>
  /// Silences Jotunn.Logger.Log via a dedicated Harmony prefix so headless tests never
  /// throw NullReferenceException inside Jotunn.Logger.GetLogger() when BepInEx is not
  /// initialized, regardless of test execution order or other fixtures unpatching Harmony.
  /// </summary>
  public static void TrySilenceJotunnLogger()
  {
    try
    {
      var jotunnLoggerType = Type.GetType("Jotunn.Logger, Jotunn", throwOnError: false);
      var logLevelType = Type.GetType("BepInEx.Logging.LogLevel, BepInEx", throwOnError: false);
      var bepInPluginType = Type.GetType("BepInEx.BepInPlugin, BepInEx", throwOnError: false);
      if (jotunnLoggerType == null || logLevelType == null || bepInPluginType == null)
      {
        return;
      }

      var logMethod = jotunnLoggerType.GetMethod(
        "Log",
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
        binder: null,
        types: new[] { logLevelType, bepInPluginType, typeof(object) },
        modifiers: null);
      if (logMethod == null)
      {
        return;
      }

      var harmonyType = Type.GetType("HarmonyLib.Harmony, 0Harmony", throwOnError: false);
      var harmonyMethodType = Type.GetType("HarmonyLib.HarmonyMethod, 0Harmony", throwOnError: false);
      if (harmonyType == null || harmonyMethodType == null)
      {
        return;
      }

      var harmony = Activator.CreateInstance(harmonyType, "com.valheimmods.testkit.jotunnlogger");
      var skipMethod = typeof(GameLibsAssemblyResolver).GetMethod(
        nameof(SkipJotunnLogPrefix),
        BindingFlags.NonPublic | BindingFlags.Static);
      var prefix = Activator.CreateInstance(harmonyMethodType, skipMethod);
      var patchMethod = harmonyType.GetMethod(
        "Patch",
        new[]
        {
          typeof(MethodBase),
          harmonyMethodType,
          harmonyMethodType,
          harmonyMethodType,
          harmonyMethodType
        });

      patchMethod?.Invoke(harmony, new[] { (object)logMethod, prefix, null, null, null });
    }
    catch
    {
      // Non-fatal: Jotunn or Harmony may not be referenced by every test project.
    }
  }

  private static bool SkipJotunnLogPrefix() => false;
}
