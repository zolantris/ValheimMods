// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Zolantris.ModUtils
{
  /// <summary>
  /// Engine-agnostic localization plumbing shared by all modular ValheimMods packages
  /// (Section 0.10 of modular-lib-migration). Keeps per-mod translation classes free of
  /// duplicated guard/callback/directory-registry boilerplate.
  /// </summary>
  public static class LocalizationHelper
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, Action> LanguageChangedCallbacks =
      new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ModuleTranslationSources =
      new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static Func<string, string>? _localizeDelegate;
    private static Func<string>? _selectedLanguageProvider;
    private static Func<bool>? _canRunLocalizationOverride;
    private static string _currentLanguage = string.Empty;

    public static Func<string, string>? LocalizeDelegate
    {
      get { lock (SyncRoot) { return _localizeDelegate; } }
      set { lock (SyncRoot) { _localizeDelegate = value; } }
    }

    public static Func<string>? SelectedLanguageProvider
    {
      get { lock (SyncRoot) { return _selectedLanguageProvider; } }
      set { lock (SyncRoot) { _selectedLanguageProvider = value; } }
    }

    public static Func<bool>? CanRunLocalizationOverride
    {
      get { lock (SyncRoot) { return _canRunLocalizationOverride; } }
      set { lock (SyncRoot) { _canRunLocalizationOverride = value; } }
    }

    public static string CurrentLanguage
    {
      get { lock (SyncRoot) { return _currentLanguage; } }
      set { lock (SyncRoot) { _currentLanguage = value ?? string.Empty; } }
    }

    public static bool CanRunLocalization()
    {
      Func<bool>? overrideCheck;
      Func<string, string>? localize;
      Func<string>? langProvider;
      lock (SyncRoot)
      {
        overrideCheck = _canRunLocalizationOverride;
        localize = _localizeDelegate;
        langProvider = _selectedLanguageProvider;
      }

      if (overrideCheck != null)
      {
        return overrideCheck();
      }

      if (localize == null)
      {
        return false;
      }

      if (langProvider == null)
      {
        return true;
      }

      return !string.IsNullOrEmpty(langProvider());
    }

    /// <summary>
    /// Safely resolves a localization key through the registered delegate.
    /// Returns <paramref name="fallback"/> when localization is unavailable, throws,
    /// returns empty, or echoes back an untranslated <c>[key]</c> / raw <c>$key</c>.
    /// </summary>
    public static string SafeLocalize(string? key, string fallback = "")
    {
      if (string.IsNullOrEmpty(key))
      {
        return fallback;
      }

      Func<string, string>? localize;
      lock (SyncRoot)
      {
        localize = _localizeDelegate;
      }

      if (localize == null)
      {
        return fallback;
      }

      try
      {
        var resolved = localize(key!);
        if (string.IsNullOrEmpty(resolved))
        {
          return fallback;
        }

        var trimmedKey = key!.StartsWith("$", StringComparison.Ordinal) ? key.Substring(1) : key;
        if (!string.IsNullOrEmpty(fallback) &&
            (string.Equals(resolved, key, StringComparison.Ordinal) ||
             string.Equals(resolved, $"[{trimmedKey}]", StringComparison.Ordinal)))
        {
          return fallback;
        }

        return resolved;
      }
      catch
      {
        return fallback;
      }
    }

    public static void RegisterLanguageChangedCallback(string ownerId, Action callback)
    {
      if (string.IsNullOrWhiteSpace(ownerId) || callback == null)
      {
        return;
      }

      lock (SyncRoot)
      {
        LanguageChangedCallbacks[ownerId.Trim()] = callback;
      }
    }

    public static void UnregisterLanguageChangedCallback(string ownerId)
    {
      if (string.IsNullOrWhiteSpace(ownerId))
      {
        return;
      }

      lock (SyncRoot)
      {
        LanguageChangedCallbacks.Remove(ownerId.Trim());
      }
    }

    public static void NotifyLanguageChanged(string newLanguage)
    {
      Action[] snapshot;
      lock (SyncRoot)
      {
        _currentLanguage = newLanguage ?? string.Empty;
        snapshot = new Action[LanguageChangedCallbacks.Count];
        LanguageChangedCallbacks.Values.CopyTo(snapshot, 0);
      }

      for (var i = 0; i < snapshot.Length; i++)
      {
        try
        {
          snapshot[i]();
        }
        catch (Exception e)
        {
          LoggerProvider.LogWarning($"Localization callback failed for language '{newLanguage}': {e.Message}");
        }
      }
    }

    public static void RegisterModuleTranslationSource(string modId, string translationsDirectory)
    {
      if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(translationsDirectory))
      {
        return;
      }

      lock (SyncRoot)
      {
        ModuleTranslationSources[modId.Trim()] = translationsDirectory.Trim();
      }
    }

    /// <summary>
    /// Resolves <c>&lt;pluginDir&gt;/Assets/Translations</c> from a BepInEx plugin assembly location.
    /// Returns <c>null</c> when <paramref name="assemblyLocation"/> is empty.
    /// </summary>
    public static string? ResolveTranslationsDirectory(string? assemblyLocation)
    {
      if (string.IsNullOrWhiteSpace(assemblyLocation))
      {
        return null;
      }

      var dir = System.IO.Path.GetDirectoryName(assemblyLocation);
      return string.IsNullOrWhiteSpace(dir) ? null : System.IO.Path.Combine(dir, "Assets", "Translations");
    }

    public static IReadOnlyDictionary<string, string> GetModuleTranslationSources()
    {
      lock (SyncRoot)
      {
        return new Dictionary<string, string>(ModuleTranslationSources, StringComparer.OrdinalIgnoreCase);
      }
    }

    public static void ClearModuleTranslationSources()
    {
      lock (SyncRoot)
      {
        ModuleTranslationSources.Clear();
      }
    }

    /// <summary>
    /// Validates all public static string fields on a translation class and returns the names
    /// of any fields that are null or empty.
    /// </summary>
    public static List<string> ValidateTranslationClass(Type translationType)
    {
      var invalidFields = new List<string>();
      if (translationType == null)
      {
        return invalidFields;
      }

      var fields = translationType.GetFields(BindingFlags.Public | BindingFlags.Static);
      for (var i = 0; i < fields.Length; i++)
      {
        var field = fields[i];
        if (field.FieldType != typeof(string) || field.IsLiteral)
        {
          continue;
        }

        var value = field.GetValue(null) as string;
        if (string.IsNullOrEmpty(value))
        {
          invalidFields.Add(field.Name);
        }
      }

      return invalidFields;
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        _localizeDelegate = null;
        _selectedLanguageProvider = null;
        _canRunLocalizationOverride = null;
        _currentLanguage = string.Empty;
        LanguageChangedCallbacks.Clear();
        ModuleTranslationSources.Clear();
      }
    }
  }
}
