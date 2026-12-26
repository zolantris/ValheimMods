// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Services;
using Zolantris.ModUtils;

namespace ValheimVehicles.Components
{
  /// <summary>
  /// Non-destructive preservation stub attached to saved v6 pieces whose owning modular
  /// package is not currently installed (Section 5 of modular-lib-migration).
  /// Keeps the ZDO alive and intact until the player installs the missing package.
  /// </summary>
  public class LegacyMovedPrefabStubComponent : MonoBehaviour, Hoverable
  {
    private static readonly object SyncRoot = new object();
    private static readonly Dictionary<string, int> PreservedCountsByPackage =
      new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> WarnedPackages =
      new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public string LegacyPrefabName = string.Empty;
    public string TargetPrefabName = string.Empty;
    public string TargetModGuid = string.Empty;
    public string TargetPackageName = string.Empty;

    public void Configure(
      string legacyPrefabName,
      string targetPrefabName,
      string targetModGuid,
      string targetPackageName)
    {
      LegacyPrefabName = legacyPrefabName ?? string.Empty;
      TargetPrefabName = targetPrefabName ?? string.Empty;
      TargetModGuid = targetModGuid ?? string.Empty;
      TargetPackageName = targetPackageName ?? string.Empty;
    }

    /// <summary>
    /// Optional resolver mapping a vehicle <c>MBParentId</c> to the parent container transform.
    /// Defaults to querying <see cref="VehicleManager.VehicleInstances"/>.
    /// </summary>
    public static Func<int, Transform?> ParentVehicleTransformResolver { get; set; } = DefaultResolveParentVehicleTransform;

    private void Awake()
    {
      TryAttachToParentVehicle();

      if (!string.IsNullOrWhiteSpace(TargetPackageName))
      {
        RecordPreservedPiece(TargetPackageName);
        if (TryConsumeSessionWarning(TargetPackageName, out var warning))
        {
          LoggerProvider.LogWarning($"[LegacyMovedPrefabStubComponent] {warning}");
          ModMessageCatalog.RegisterRuntimeMessage(new ModMessage(
            $"missing-module-{TargetPackageName.Trim().ToLowerInvariant()}",
            $"Missing mod: {TargetPackageName}",
            $"{warning}\n\nInstall **{TargetPackageName}** or **zolantris-ValheimVehicles** to restore these pieces."));
        }
      }
    }

    /// <summary>
    /// Safely re-attaches a preserved stub piece to its parent vehicle transform when <c>MBParentId</c>
    /// is present on the ZDO, without adding the stub to vehicle physics or convex hull bounds.
    /// </summary>
    public bool TryAttachToParentVehicle()
    {
      var nview = GetComponent<ZNetView>();
      if (nview == null || !nview.IsValid())
      {
        return false;
      }

      var zdo = nview.GetZDO();
      if (zdo == null)
      {
        return false;
      }

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      if (parentId == 0)
      {
        return false;
      }

      var parentTransform = ParentVehicleTransformResolver?.Invoke(parentId);
      if (parentTransform == null)
      {
        return false;
      }

      transform.SetParent(parentTransform, true);
      return true;
    }

    private static Transform? DefaultResolveParentVehicleTransform(int parentId)
    {
      if (parentId == 0 || !VehicleManager.VehicleInstances.TryGetValue(parentId, out var vehicle) || vehicle == null)
      {
        return null;
      }

      if (vehicle.PiecesController != null)
      {
        var container = vehicle.PiecesController.GetPiecesContainer();
        if (container != null)
        {
          return container;
        }
      }

      return vehicle.transform;
    }

    public string GetHoverText()
    {
      var packageLabel = !string.IsNullOrWhiteSpace(TargetPackageName)
        ? TargetPackageName
        : (!string.IsNullOrWhiteSpace(TargetModGuid) ? TargetModGuid : "Unknown Module");
      return $"[Missing Mod: {packageLabel}] Piece preserved — install to restore";
    }

    public string GetHoverName()
    {
      return !string.IsNullOrWhiteSpace(LegacyPrefabName)
        ? LegacyPrefabName
        : "Preserved Piece";
    }

    public float GetHoverOffset() => 0f;

    public static void RecordPreservedPiece(string targetPackageName)
    {
      if (string.IsNullOrWhiteSpace(targetPackageName)) return;

      var key = targetPackageName.Trim();
      lock (SyncRoot)
      {
        PreservedCountsByPackage[key] = PreservedCountsByPackage.TryGetValue(key, out var count)
          ? count + 1
          : 1;
      }
    }

    public static IReadOnlyDictionary<string, int> GetPreservedCountsByPackage()
    {
      lock (SyncRoot)
      {
        return new Dictionary<string, int>(PreservedCountsByPackage, StringComparer.OrdinalIgnoreCase);
      }
    }

    /// <summary>
    /// Returns true once per missing package per session with a formatted warning message
    /// listing how many saved pieces were preserved.
    /// </summary>
    public static bool TryConsumeSessionWarning(string targetPackageName, out string warningMessage)
    {
      warningMessage = string.Empty;
      if (string.IsNullOrWhiteSpace(targetPackageName)) return false;

      var key = targetPackageName.Trim();
      int count;
      lock (SyncRoot)
      {
        if (!PreservedCountsByPackage.TryGetValue(key, out count) || count <= 0)
        {
          return false;
        }

        if (!WarnedPackages.Add(key))
        {
          return false;
        }
      }

      warningMessage =
        $"Preserved {count} saved piece(s) from missing package '{key}'. Install '{key}' (or 'zolantris-ValheimVehicles') to restore them.";
      return true;
    }

    public static void ResetSessionTracking()
    {
      lock (SyncRoot)
      {
        PreservedCountsByPackage.Clear();
        WarnedPackages.Clear();
      }
      ParentVehicleTransformResolver = DefaultResolveParentVehicleTransform;
    }
  }
}
