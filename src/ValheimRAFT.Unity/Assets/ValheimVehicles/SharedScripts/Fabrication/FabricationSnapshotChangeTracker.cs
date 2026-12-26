using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  public sealed class FabricationSnapshotChangeTracker
  {
    private readonly Dictionary<string, string> _lastFingerprints = new(StringComparer.Ordinal);

    public bool TryMarkChanged(StationFabricationSnapshot? snapshot)
    {
      if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.StationId)) return false;

      var fingerprint = ComputeFingerprint(snapshot);
      if (_lastFingerprints.TryGetValue(snapshot.StationId, out var previous) &&
          string.Equals(previous, fingerprint, StringComparison.Ordinal))
        return false;

      _lastFingerprints[snapshot.StationId] = fingerprint;
      return true;
    }

    public void Reset()
    {
      _lastFingerprints.Clear();
    }

    public static string ComputeFingerprint(StationFabricationSnapshot? snapshot)
    {
      if (snapshot == null) return string.Empty;

      var builder = new StringBuilder(192);
      AppendString(builder, snapshot.StationId);
      AppendValue(builder, (int)snapshot.State);
      AppendValue(builder, (int)snapshot.SpawnVehicleType);
      AppendValue(builder, snapshot.BuiltPieceCount);
      AppendValue(builder, snapshot.TotalPieceCount);
      AppendValue(builder, snapshot.ActiveScrapVehicleId);
      AppendValue(builder, snapshot.ScrappedPieceCount);
      AppendValue(builder, snapshot.TotalScrapPieceCount);
      AppendFloat(builder, snapshot.BuildZoneOffsetX);
      AppendFloat(builder, snapshot.BuildZoneOffsetY);
      AppendFloat(builder, snapshot.BuildZoneOffsetZ);
      AppendFloat(builder, snapshot.BuildZoneYaw);
      AppendString(builder, snapshot.StatusMessage);

      var plan = snapshot.PinnedPlan;
      if (plan == null)
      {
        builder.Append("-1;");
        return builder.ToString();
      }

      builder.Append("1;");
      AppendString(builder, plan.BlueprintHash);
      AppendString(builder, plan.VehicleName);
      AppendString(builder, plan.VehicleVariant);
      AppendValue(builder, plan.TotalPieceCount);
      AppendFloat(builder, plan.RequiredPowerEitr);
      AppendValue(builder, plan.RequiredCoalFallback);
      AppendDictionary(builder, plan.ResourceCosts);
      AppendDictionary(builder, plan.PrefabCounts);
      return builder.ToString();
    }

    private static void AppendDictionary(StringBuilder builder, IReadOnlyDictionary<string, int>? values)
    {
      if (values == null)
      {
        builder.Append("-1;");
        return;
      }

      var keys = new List<string>(values.Count);
      foreach (var key in values.Keys) keys.Add(key);

      keys.Sort(StringComparer.Ordinal);
      AppendValue(builder, keys.Count);
      for (var i = 0; i < keys.Count; i++)
      {
        var key = keys[i];
        AppendString(builder, key);
        AppendValue(builder, values[key]);
      }
    }

    private static void AppendString(StringBuilder builder, string? value)
    {
      var safeValue = value ?? string.Empty;
      builder.Append(safeValue.Length).Append(':').Append(safeValue).Append(';');
    }

    private static void AppendFloat(StringBuilder builder, float value)
    {
      builder.Append(value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
    }

    private static void AppendValue(StringBuilder builder, int value)
    {
      builder.Append(value.ToString(CultureInfo.InvariantCulture)).Append(';');
    }
  }
}