#region

  using System;
  using System.Collections.Generic;
  using JetBrains.Annotations;
  using UnityEngine;

#endregion

// todo figure out where utils is coming from that causes a conflict.
// Looks like a static class from valheim
// ReSharper disable ArrangeNamespaceBody

// ReSharper disable NamespaceStyle
  namespace Zolantris.ModUtils
  {
    public static class LayerHelpers
    {
      public const int CustomRaftLayer = 29;

      public static Func<string, int> NameToLayerProvider = name => LayerMask.NameToLayer(name);
      public static Func<int, string> LayerToNameProvider = layer => LayerMask.LayerToName(layer);
      public static Func<string[], int> GetMaskProvider = names => LayerMask.GetMask(names);

      private static int SafeNameToLayer(string name)
      {
        try { return NameToLayerProvider(name); }
        catch (System.Security.SecurityException) { return -1; }
      }

      private static string SafeLayerToName(int layer)
      {
        try { return LayerToNameProvider(layer); }
        catch (System.Security.SecurityException) { return string.Empty; }
      }

      private static LayerMask SafeGetMask(params string[] names)
      {
        try { return GetMaskProvider(names); }
        catch (System.Security.SecurityException) { return 0; }
      }

      public static int TerrainLayer;
      public static int UILayer;
      public static int PieceLayer;
      public static int DefaultLayer;
      public static int DefaultSmallLayer;
      public static int ItemLayer; // should be 12
      public static int HitboxLayer;

      public static LayerMask CustomRaftLayerMask;
      public static LayerMask PieceLayerMask;
      public static LayerMask PieceAndCustomVehicleMask;
      public static LayerMask PhysicalLayerMask;
      public static LayerMask GroundLayers;
      public static LayerMask OnboardLayers;
      public static string SmokeLayerString = string.Empty;
      public static LayerMask BlockingColliderExcludeLayers;
      public static LayerMask CannonHitLayers;
      public static LayerMask CannonBlockingSiteHitLayers;
      public static List<string> ActiveLayersForBlockingMask = new();
      public static int PieceNonSolidLayer;
      public static int IgnoreRaycastLayer;
      public static LayerMask RamColliderExcludeLayers;
      public static int CharacterLayer;
      public static int CharacterTriggerLayer;
      public static int CharacterLayerMask;

      static LayerHelpers()
      {
        InitializeLayerMasks();
      }

      public static void InitializeLayerMasks()
      {
        TerrainLayer = SafeNameToLayer("terrain");
        UILayer = SafeNameToLayer("UI");
        PieceLayer = SafeNameToLayer("piece");
        DefaultLayer = SafeNameToLayer("Default");
        DefaultSmallLayer = SafeNameToLayer("Default_small");
        ItemLayer = SafeNameToLayer("item"); // should be 12
        HitboxLayer = SafeNameToLayer("hitbox");

        CustomRaftLayerMask = SafeGetMask(SafeLayerToName(CustomRaftLayer));
        PieceLayerMask = SafeGetMask("piece");
        PieceAndCustomVehicleMask = SafeGetMask("piece", SafeLayerToName(CustomRaftLayer));
        PhysicalLayerMask = SafeGetMask("Default",
          "character", "piece",
          "terrain",
          "static_solid", "Default_small",
          "character_net", "vehicle",
          SafeLayerToName(CustomRaftLayer));
        GroundLayers = SafeGetMask("Default", "piece", "terrain",
          "static_solid", "Default_small");

        OnboardLayers = SafeGetMask("item", "character");
        SmokeLayerString = SafeLayerToName(31);

        BlockingColliderExcludeLayers = SafeGetMask(
          "character", "character_net", "character_trigger", "viewbox",
          "character_nonenv", "vehicle", "item",
          SafeLayerToName(CustomRaftLayer), SmokeLayerString);

        CannonHitLayers = SafeGetMask("character", "character_net", "character_ghost", "character_noenv", "Default", "Default_small", "hitbox", "piece", "static_solid", "terrain", "vehicle");
        CannonBlockingSiteHitLayers = SafeGetMask("Default", "Default_small", "piece", "terrain", "character", "character_net", "character_noenv");

        PieceNonSolidLayer = SafeNameToLayer("piece_nonsolid");
        IgnoreRaycastLayer = SafeNameToLayer("Ignore Raycast");

        RamColliderExcludeLayers = SafeGetMask(
          "character_trigger", "viewbox", "character_nonenv", "UI",
          "effect", "ghost", "piece_nonsolid", "Water", "WaterVolume", "skybox",
          "hitbox",
          "character_ghost");

        CharacterLayer = SafeNameToLayer("character");
        CharacterTriggerLayer = SafeNameToLayer("character_trigger");
        CharacterLayerMask = SafeGetMask("character", "character_net", "character_nonenv");
      }

      public static bool IsItemLayer(int layer)
      {
        return layer == ItemLayer;
      }

      public static bool IsContainedWithinLayerMask(int layer, LayerMask mask)
      {
        return (mask.value & 1 << layer) != 0;
      }

      // Returns a predicate that checks if a collider's GameObject is in the LayerMask
      public static Func<Collider, bool> IsContainedWithinLayerMaskPredicate(LayerMask mask)
      {
        return c =>
        {
          return c != null && (1 << c.gameObject.layer & mask.value) != 0;
        };
      }


      [UsedImplicitly]
      public static List<int> GetActiveLayers(LayerMask mask, string layerVariant = "activeLayers")
      {
        var activeLayers = new List<int>();
        var activeLayersNames = new List<string>();

        // Iterate through all 32 possible layers
        for (var i = 0; i < 32; i++)
        {
          // Check if the i-th bit in the mask is set
          if ((mask.value & 1 << i) == 0) continue;
          var name = SafeLayerToName(i);
          activeLayersNames.Add(name);
          activeLayers.Add(i); // Add the layer index to the list
        }

#if DEBUG
        var layersString = string.Join(", ", activeLayersNames);
        LoggerProvider.LogDebugDebounced($"{layerVariant}: {layersString}");
#endif

        return activeLayers;
      }

      [UsedImplicitly]
      public static void PrintAllLayers()
      {
        LoggerProvider.LogDebug("Listing All Runtime game layers");
        for (var i = 0; i < 32; i++)
        {
          var layerName = SafeLayerToName(i);
          if (!string.IsNullOrEmpty(layerName))
          {
            LoggerProvider.LogDebugDebounced($"Layer {i}: {layerName}");
          }
        }
      }

      /// <summary>
      ///   Shortcut to combining masks
      /// </summary>
      /// <param name="originalMask"></param>
      /// <param name="layerToAdd"></param>
      /// <returns></returns>
      public static LayerMask CombineLayerMask(LayerMask originalMask,
        int layerToAdd)
      {
        return originalMask | 1 << layerToAdd;
      }
    }
  }