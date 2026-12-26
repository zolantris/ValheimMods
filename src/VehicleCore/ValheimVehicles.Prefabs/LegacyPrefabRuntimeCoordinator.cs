// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using Zolantris.ModUtils;

namespace ValheimVehicles.Prefabs
{
  public readonly struct LegacyPrefabApplySummary
  {
    public int AliasesRegistered { get; }
    public int StubsRegistered { get; }
    public int AlreadyRegistered { get; }

    public LegacyPrefabApplySummary(int aliasesRegistered, int stubsRegistered, int alreadyRegistered)
    {
      AliasesRegistered = aliasesRegistered;
      StubsRegistered = stubsRegistered;
      AlreadyRegistered = alreadyRegistered;
    }
  }

  /// <summary>
  /// Runtime coordinator that applies <see cref="LegacyPrefabCatalog"/> resolutions during
  /// <c>ZNetScene.Awake</c> (after all installed mods have registered their prefabs with Jötunn):
  /// - Case A (target installed and renamed): registers alias in <see cref="PrefabRegistryController"/>.
  /// - Case B (target missing): registers a non-destructive preservation stub prefab in <c>ZNetScene</c>.
  /// </summary>
  public static class LegacyPrefabRuntimeCoordinator
  {
    private static readonly List<GameObject> CreatedStubPrefabs = new List<GameObject>();
    private static GameObject? _stubContainer;

    /// <summary>
    /// Optional factory override for stub creation (defaults to <see cref="CreatePreservationStubPrefab"/>).
    /// </summary>
    internal static Func<LegacyPrefabEntry, GameObject> StubPrefabFactory = CreatePreservationStubPrefab;

    private static GameObject GetOrCreateStubContainer()
    {
      if (_stubContainer == null)
      {
        _stubContainer = new GameObject("ValheimVehicles_LegacyStubContainer");
        _stubContainer.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(_stubContainer);
      }

      return _stubContainer;
    }

    public static LegacyPrefabApplySummary ApplyToScene(ZNetScene? scene)
    {
      if (scene == null || scene.m_namedPrefabs == null)
      {
        return default;
      }

      var entries = LegacyPrefabCatalog.GetAllEntries();
      if (entries.Count == 0)
      {
        return default;
      }

      var resolutions = LegacyPrefabCatalog.ResolveAgainstScene(
        prefabName => scene.m_namedPrefabs.ContainsKey(prefabName.GetStableHashCode()));
      global::ValheimVehicles.ValheimVehicles.Patches.ZDO_Patch.ActiveHashMigrationMap =
        LegacyPrefabCatalog.BuildHashMigrationMap(resolutions);

      var aliases = 0;
      var stubs = 0;
      var already = 0;

      for (var i = 0; i < resolutions.Count; i++)
      {
        var resolution = resolutions[i];
        var entry = resolution.Entry;

        switch (resolution.Action)
        {
          case LegacyPrefabResolutionKind.AlreadyRegistered:
            already++;
            break;

          case LegacyPrefabResolutionKind.RegisterAlias:
            PrefabRegistryController.AddPrefabAlias(entry.LegacyPrefabName, entry.TargetPrefabName);
            aliases++;
            break;

          case LegacyPrefabResolutionKind.RegisterPreservationStub:
            if (!scene.m_namedPrefabs.ContainsKey(entry.LegacyPrefabHash))
            {
              var stubPrefab = StubPrefabFactory(entry);
              if (stubPrefab != null)
              {
                scene.m_namedPrefabs[entry.LegacyPrefabHash] = stubPrefab;
                if (scene.m_prefabs != null && !scene.m_prefabs.Contains(stubPrefab))
                {
                  scene.m_prefabs.Add(stubPrefab);
                }

                CreatedStubPrefabs.Add(stubPrefab);
                stubs++;
              }
            }
            break;
        }
      }

      if (aliases > 0 || stubs > 0)
      {
        LoggerProvider.LogInfo(
          $"[LegacyPrefabRuntimeCoordinator] Applied legacy catalog: {aliases} alias(es), {stubs} preservation stub(s), {already} already registered.");
      }

      return new LegacyPrefabApplySummary(aliases, stubs, already);
    }

    public static GameObject CreatePreservationStubPrefab(LegacyPrefabEntry entry)
    {
      // Keep the template inactive via an inactive parent container so activeSelf stays true.
      // Otherwise ZNetScene.CreateObject spawns an inactive clone whose ZNetView.Awake never runs,
      // leaving m_initZDO unconsumed and looping "ZDO not used when creating object" forever.
      var container = GetOrCreateStubContainer();
      var go = new GameObject(entry.LegacyPrefabName);
      go.transform.SetParent(container.transform, false);

      var nonSolidLayer = LayerMask.NameToLayer("piece_nonsolid");
      if (nonSolidLayer >= 0)
      {
        go.layer = nonSolidLayer;
      }

      var hoverCollider = go.AddComponent<BoxCollider>();
      hoverCollider.isTrigger = true;
      hoverCollider.size = Vector3.one;

      var nview = go.AddComponent<ZNetView>();
      nview.m_persistent = true;

      var stub = go.AddComponent<LegacyMovedPrefabStubComponent>();
      stub.Configure(
        entry.LegacyPrefabName,
        entry.TargetPrefabName,
        entry.TargetModGuid,
        entry.TargetPackageName);

      return go;
    }

    public static IReadOnlyList<GameObject> GetCreatedStubPrefabs() => CreatedStubPrefabs;

    public static void Reset()
    {
      CreatedStubPrefabs.Clear();
      _stubContainer = null;
      StubPrefabFactory = CreatePreservationStubPrefab;
    }
  }
}
