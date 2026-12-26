// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ValheimVehicles.Prefabs
{
  /// <summary>
  /// Extensible prefab registration module contract (Phase 0.4) allowing each satellite
  /// package to register its own prefabs and assets into VehicleCore's pipeline.
  /// </summary>
  public interface IPrefabModule
  {
    string ModuleId { get; }
    string ModGuid { get; }
    int LoadOrder { get; }
    void RegisterPrefabs();
  }

  /// <summary>
  /// Registry for named core and per-module AssetBundles plus ordered <see cref="IPrefabModule"/> callbacks.
  /// </summary>
  public static class AssetBundleRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, AssetBundle> Bundles =
      new Dictionary<string, AssetBundle>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, IPrefabModule> PrefabModules =
      new Dictionary<string, IPrefabModule>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<MemoryStream> RetainedBundleStreams = new List<MemoryStream>();

    public static void RegisterBundle(string bundleName, AssetBundle bundle)
    {
      if (string.IsNullOrWhiteSpace(bundleName))
      {
        throw new ArgumentException("Bundle name must not be null or whitespace.", nameof(bundleName));
      }

      if (bundle == null) throw new ArgumentNullException(nameof(bundle));

      lock (SyncRoot)
      {
        Bundles[bundleName.Trim()] = bundle;
      }
    }

    public static bool TryGetBundle(string bundleName, out AssetBundle? bundle)
    {
      bundle = null;
      if (string.IsNullOrWhiteSpace(bundleName)) return false;

      lock (SyncRoot)
      {
        return Bundles.TryGetValue(bundleName.Trim(), out bundle);
      }
    }

    /// <summary>
    /// Resolves a module-specific AssetBundle by name, falling back to the monolithic
    /// or core bundle during staged migration builds.
    /// </summary>
    public static AssetBundle? ResolveBundleOrFallback(
      string bundleName,
      string fallbackBundleName = "valheim-vehicles")
    {
      if (TryGetBundle(bundleName, out var moduleBundle) && moduleBundle != null)
      {
        return moduleBundle;
      }

      if (!string.IsNullOrWhiteSpace(fallbackBundleName) &&
          TryGetBundle(fallbackBundleName, out var fallbackBundle) &&
          fallbackBundle != null)
      {
        return fallbackBundle;
      }

      return null;
    }

    /// <summary>
    /// Loads an optional embedded AssetBundle from <paramref name="resourceAssembly"/>,
    /// matching resource names ending with <paramref name="bundleName"/> (ignoring <c>.manifest</c>).
    /// Copies the stream into a retained <see cref="MemoryStream"/> so Unity Mono streaming remains valid.
    /// </summary>
    public static AssetBundle? LoadOptionalBundleFromResources(
      string bundleName,
      Assembly? resourceAssembly,
      Func<Stream, AssetBundle?>? streamLoader = null)
    {
      if (string.IsNullOrWhiteSpace(bundleName) || resourceAssembly == null)
      {
        return null;
      }

      var trimmed = bundleName.Trim();
      string? resourceName = null;
      try
      {
        var names = resourceAssembly.GetManifestResourceNames();
        for (var i = 0; i < names.Length; i++)
        {
          var candidate = names[i];
          if (string.IsNullOrEmpty(candidate) ||
              candidate.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase))
          {
            continue;
          }

          if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase) ||
              candidate.EndsWith("." + trimmed, StringComparison.OrdinalIgnoreCase) ||
              candidate.EndsWith(trimmed, StringComparison.OrdinalIgnoreCase))
          {
            resourceName = candidate;
            break;
          }
        }
      }
      catch
      {
        return null;
      }

      if (resourceName == null)
      {
        return null;
      }

      using var rawStream = resourceAssembly.GetManifestResourceStream(resourceName);
      if (rawStream == null)
      {
        return null;
      }

      var retained = new MemoryStream();
      rawStream.CopyTo(retained);
      retained.Position = 0;

      AssetBundle? bundle;
      try
      {
        bundle = streamLoader != null
          ? streamLoader(retained)
          : AssetBundle.LoadFromStream(retained);
      }
      catch
      {
        retained.Dispose();
        throw;
      }

      if (bundle != null)
      {
        lock (SyncRoot)
        {
          RetainedBundleStreams.Add(retained);
        }
      }
      else
      {
        retained.Dispose();
      }

      return bundle;
    }

    /// <summary>
    /// Returns the already-registered bundle for <paramref name="bundleName"/>, or attempts
    /// to load it from <paramref name="resourceAssembly"/> embedded resources and register it.
    /// </summary>
    public static AssetBundle? TryLoadAndRegisterEmbeddedBundle(
      string bundleName,
      Assembly? resourceAssembly,
      Func<Stream, AssetBundle?>? streamLoader = null)
    {
      if (string.IsNullOrWhiteSpace(bundleName))
      {
        return null;
      }

      var trimmed = bundleName.Trim();
      if (TryGetBundle(trimmed, out var existing) && existing != null)
      {
        return existing;
      }

      var loaded = LoadOptionalBundleFromResources(trimmed, resourceAssembly, streamLoader);
      if (loaded != null)
      {
        RegisterBundle(trimmed, loaded);
      }

      return loaded;
    }

    public static bool UnregisterBundle(string bundleName)
    {
      if (string.IsNullOrWhiteSpace(bundleName)) return false;

      lock (SyncRoot)
      {
        return Bundles.Remove(bundleName.Trim());
      }
    }

    public static IReadOnlyCollection<string> GetRegisteredBundleNames()
    {
      lock (SyncRoot)
      {
        return new List<string>(Bundles.Keys);
      }
    }

    public static void RegisterPrefabModule(IPrefabModule module)
    {
      if (module == null) throw new ArgumentNullException(nameof(module));
      if (string.IsNullOrWhiteSpace(module.ModuleId))
      {
        throw new ArgumentException("ModuleId must not be null or whitespace.", nameof(module));
      }

      lock (SyncRoot)
      {
        PrefabModules[module.ModuleId.Trim()] = module;
      }
    }

    public static bool UnregisterPrefabModule(string moduleId)
    {
      if (string.IsNullOrWhiteSpace(moduleId)) return false;

      lock (SyncRoot)
      {
        return PrefabModules.Remove(moduleId.Trim());
      }
    }

    public static IReadOnlyList<IPrefabModule> GetOrderedPrefabModules()
    {
      List<IPrefabModule> list;
      lock (SyncRoot)
      {
        list = new List<IPrefabModule>(PrefabModules.Values);
      }

      list.Sort((a, b) =>
      {
        var cmp = a.LoadOrder.CompareTo(b.LoadOrder);
        return cmp != 0 ? cmp : string.Compare(a.ModuleId, b.ModuleId, StringComparison.OrdinalIgnoreCase);
      });

      return list;
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        Bundles.Clear();
        PrefabModules.Clear();
        for (var i = 0; i < RetainedBundleStreams.Count; i++)
        {
          RetainedBundleStreams[i].Dispose();
        }
        RetainedBundleStreams.Clear();
      }
    }
  }
}
