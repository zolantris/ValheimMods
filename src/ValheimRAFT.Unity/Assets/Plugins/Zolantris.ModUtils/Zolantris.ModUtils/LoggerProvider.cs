#region

  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.IO;
  using System.Linq;
  using System.Reflection;
  using System.Runtime.CompilerServices;
  using BepInEx;
  using BepInEx.Configuration;
  using BepInEx.Logging;
  using UnityEngine;
  using Debug = UnityEngine.Debug;

#endregion

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

  namespace Zolantris.ModUtils
  {

    public static class LoggerProvider
    {
      public static LogLevel ActiveLogLevel = LogLevel.All;

      private static ManualLogSource? Logger;
      private static readonly Dictionary<Assembly, ManualLogSource> _assemblyLoggers = new();
      private static LogLevel GlobalLogLevel = LogLevel.All;

      private static bool _hasInitialized;
      private static readonly Dictionary<string, (string CallerInfo, Assembly? CallerAssembly)> _callerCache = new();
      private static readonly Dictionary<string, float> _lastLogTimestamps = new();

      public static Func<float> TimeProvider = () => Time.realtimeSinceStartup;
      public static Action<LogLevel, string>? FallbackLogSink;
      public static Func<string?> ConfigPathProvider = () => Paths.ConfigPath;

      public static void ResetForTesting()
      {
        _hasInitialized = false;
        Logger = null;
        _assemblyLoggers.Clear();
        GlobalLogLevel = LogLevel.All;
        ActiveLogLevel = LogLevel.All;
        _callerCache.Clear();
        _lastLogTimestamps.Clear();
        TimeProvider = () => Time.realtimeSinceStartup;
        FallbackLogSink = null;
        ConfigPathProvider = () => Paths.ConfigPath;
      }

      private static float GetTime()
      {
        return TimeProvider();
        // Works in both client/server Unity
      }

      private static void EmitFallback(LogLevel level, string message)
      {
        if (FallbackLogSink != null)
        {
          FallbackLogSink(level, message);
          return;
        }

        switch (level)
        {
          case LogLevel.Fatal:
          case LogLevel.Error:
            UnityEngine.Debug.LogError(message);
            break;
          case LogLevel.Warning:
            UnityEngine.Debug.LogWarning(message);
            break;
          case LogLevel.Message:
          case LogLevel.Info:
            UnityEngine.Debug.Log(message);
            break;
          case LogLevel.Debug:
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            UnityEngine.Debug.Log("[DEBUG] " + message);
#endif
            break;
          default:
            UnityEngine.Debug.Log(message);
            break;
        }
      }


      [MethodImpl(MethodImplOptions.NoInlining)]
      public static void Setup(ManualLogSource? logger)
      {
        SetupForAssembly(logger, Assembly.GetCallingAssembly());
      }

      public static void Setup(ManualLogSource? logger, Assembly ownerAssembly)
      {
        SetupForAssembly(logger, ownerAssembly ?? Assembly.GetCallingAssembly());
      }

      private static void SetupForAssembly(ManualLogSource? logger, Assembly ownerAssembly)
      {
        if (_assemblyLoggers.ContainsKey(ownerAssembly))
        {
          EmitFallback(LogLevel.Warning,
            $"LoggerProvider: Setup called more than once for assembly '{ownerAssembly.GetName().Name}'. Ignoring duplicate initialization.");
          return;
        }

        var resolvedLogger = logger ?? new ManualLogSource($"{ownerAssembly.GetName().Name}LoggerProviderFallback");
        _assemblyLoggers[ownerAssembly] = resolvedLogger;

        if (!_hasInitialized)
        {
          _hasInitialized = true;
          Logger = resolvedLogger;
          GlobalLogLevel = ReadBepInExConsoleLogLevel();
        }

        SafeLog(LogLevel.Info,
          $"[Info] LoggerProvider.Setup: Logger initialized for '{ownerAssembly.GetName().Name}'. Plugin Level: {ActiveLogLevel}, Global Level: {GlobalLogLevel}",
          resolvedLogger);
      }

      public static ManualLogSource? GetLoggerForAssembly(Assembly? assembly)
      {
        if (assembly != null && _assemblyLoggers.TryGetValue(assembly, out var assemblyLogger))
        {
          return assemblyLogger;
        }
        return Logger;
      }

      public static void LogError(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Error)) return;
        var formatted = Format("Error", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Error, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogWarning(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Warning)) return;
        var formatted = Format("Warning", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Warning, formatted, GetLoggerForAssembly(callerAssembly));
      }

      [Conditional("DEBUG")]
      public static void LogDev(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Debug)) return;
        var formatted = Format("Dev", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Debug, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogDebug(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Debug)) return;
        var formatted = Format("Debug", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Debug, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogMessage(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Message)) return;
        var formatted = Format("Message", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Message, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogInfo(string val,
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Info)) return;
        var formatted = Format("Info", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Info, formatted, GetLoggerForAssembly(callerAssembly));
      }

      private static bool IsLevelEnabled(LogLevel level)
      {
        if (ActiveLogLevel == LogLevel.None || GlobalLogLevel == LogLevel.None) return false;
        if (ActiveLogLevel == LogLevel.All && GlobalLogLevel == LogLevel.All) return true;

        return level <= ActiveLogLevel && level <= GlobalLogLevel;
      }

      private static void SafeLog(LogLevel level, string message, ManualLogSource? targetLogger)
      {
        try
        {
          if (targetLogger != null)
          {
            switch (level)
            {
              case LogLevel.Fatal:
                targetLogger.LogFatal(message);
                break;
              case LogLevel.Error:
                targetLogger.LogError(message);
                break;
              case LogLevel.Warning:
                targetLogger.LogWarning(message);
                break;
              case LogLevel.Message:
                targetLogger.LogMessage(message);
                break;
              case LogLevel.Info:
                targetLogger.LogInfo(message);
                break;
              case LogLevel.Debug:
                targetLogger.LogDebug(message);
                break;
              default:
                targetLogger.LogMessage(message);
                break;
            }
          }
          else
          {
            EmitFallback(level, message);
          }
        }
        catch (Exception e)
        {
          EmitFallback(LogLevel.Warning, $"LoggerProvider: Failed to log message. Exception: {e.Message}\nOriginalMessage: {message}");
        }
      }


      private static string Format(string logType, string message, string file, int line, out Assembly? callerAssembly)
      {
        var callerKey = $"{file}:{line}";

        if (!_callerCache.TryGetValue(callerKey, out var cached))
        {
          var stackTrace = new StackTrace(2, true);
          var frame = stackTrace.GetFrame(0);
          var method = frame?.GetMethod();
          var declaringType = method?.DeclaringType;

          string cleanTypeName;
          if (declaringType == null)
          {
            cleanTypeName = "UnknownType";
          }
          else if (declaringType.IsGenericType)
          {
            var name = declaringType.Name;
            var backtickIndex = name.IndexOf('`');
            var baseName = backtickIndex >= 0 ? name.Substring(0, backtickIndex) : name;
            var genericArgs = declaringType.GetGenericArguments()
              .Select(t => t.Name)
              .ToArray();
            cleanTypeName = $"{baseName}<{string.Join(", ", genericArgs)}>";
          }
          else
          {
            cleanTypeName = declaringType.Name;
          }

          var methodName = method?.Name ?? "UnknownMethod";
          var fileName = Path.GetFileName(file);

          cached = ($"[{cleanTypeName}.{fileName}:{line} ({methodName})]", declaringType?.Assembly);
          _callerCache[callerKey] = cached;
        }

        callerAssembly = cached.CallerAssembly;
        return $"{logType}:{cached.CallerInfo} {message}";
      }
      
      public static void LogDevDebounced(string val, float debounceSeconds = 5f,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Debug)) return;
        var key = $"Dev:{file}:{line}:{val.GetHashCode()}";
        if (ShouldDebounce(key, debounceSeconds)) return;
        var formatted = Format("Dev", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Info, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogDebugDebounced(string val, float debounceSeconds = 5f,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Debug)) return;
        var key = $"Debug:{file}:{line}:{val.GetHashCode()}";
        if (ShouldDebounce(key, debounceSeconds)) return;
        var formatted = Format("Debug", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Info, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogInfoDebounced(string val, float debounceSeconds = 5f,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Info)) return;
        var key = $"INFO:{file}:{line}:{val.GetHashCode()}";
        if (ShouldDebounce(key, debounceSeconds)) return;
        var formatted = Format("Info", val, file, line, out var callerAssembly);
        SafeLog(LogLevel.Info, formatted, GetLoggerForAssembly(callerAssembly));
      }

      public static void LogInfoDebounced(string key, string message, float debounceSeconds = 5f,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
      {
        if (!IsLevelEnabled(LogLevel.Info)) return;
        var compositeKey = $"INFO:{file}:{line}:{key}";
        if (ShouldDebounce(compositeKey, debounceSeconds)) return;
        var formatted = Format("Info", message, file, line, out var callerAssembly);
        SafeLog(LogLevel.Info, formatted, GetLoggerForAssembly(callerAssembly));
      }

      private static bool ShouldDebounce(string key, float debounceSeconds)
      {
        var now = GetTime();
        if (_lastLogTimestamps.TryGetValue(key, out var lastTime))
        {
          if (now - lastTime < debounceSeconds)
            return true;
        }

        _lastLogTimestamps[key] = now;
        return false;
      }

      private static LogLevel ReadBepInExConsoleLogLevel()
      {
        try
        {
          var configDir = ConfigPathProvider();
          if (string.IsNullOrEmpty(configDir)) return LogLevel.All;
          var configPath = Path.Combine(configDir, "BepInEx.cfg");
          if (!File.Exists(configPath))
          {
            return LogLevel.All;
          }

          var configFile = new ConfigFile(configPath, false);
          var consoleLevelEntry = configFile.Bind("Logging", "ConsoleDisplayedLevel", "All");
          if (Enum.TryParse(consoleLevelEntry.Value, true, out LogLevel parsedLevel))
          {
            return parsedLevel;
          }
        }
        catch (Exception e)
        {
          EmitFallback(LogLevel.Warning, $"LoggerProvider: Failed to read BepInEx.cfg console level. Defaulting to All. Exception: {e.Message}");
        }

        return LogLevel.All;
      }
    }
  }