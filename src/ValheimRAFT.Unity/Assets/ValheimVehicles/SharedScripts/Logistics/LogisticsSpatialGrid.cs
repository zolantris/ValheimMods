using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  /// <summary>
  /// Lightweight 2D (XZ) spatial hash grid with exact 3D sqrMagnitude filtering for
  /// fast neighbor lookups without Unity Physics.OverlapSphere or per-frame allocations.
  /// </summary>
  public class LogisticsSpatialGrid
  {
    private readonly struct CellKey : IEquatable<CellKey>
    {
      public readonly int X;
      public readonly int Z;

      public CellKey(int x, int z)
      {
        X = x;
        Z = z;
      }

      public bool Equals(CellKey other) => X == other.X && Z == other.Z;
      public override bool Equals(object? obj) => obj is CellKey other && Equals(other);
      public override int GetHashCode() => unchecked(X * 73856093 ^ Z * 19349663);
    }

    private struct Entry
    {
      public Vector3 Position;
      public CellKey Cell;
    }

    private readonly float _cellSize;
    private readonly float _invCellSize;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<CellKey, List<string>> _cells = new();

    public LogisticsSpatialGrid(float cellSize = 16f)
    {
      _cellSize = !float.IsNaN(cellSize) && !float.IsInfinity(cellSize) && cellSize >= 1f
        ? cellSize
        : 16f;
      _invCellSize = 1f / _cellSize;
    }

    public float CellSize => _cellSize;
    public int Count => _entries.Count;

    public void Upsert(string crateId, Vector3 position)
    {
      if (string.IsNullOrEmpty(crateId)) return;
      if (!IsFinite(position)) return;

      var newCell = ToCell(position);
      if (_entries.TryGetValue(crateId, out var existing))
      {
        if (existing.Cell.Equals(newCell))
        {
          existing.Position = position;
          _entries[crateId] = existing;
          return;
        }

        RemoveFromCell(existing.Cell, crateId);
      }

      AddToCell(newCell, crateId);
      _entries[crateId] = new Entry { Position = position, Cell = newCell };
    }

    public bool Remove(string crateId)
    {
      if (string.IsNullOrEmpty(crateId)) return false;
      if (!_entries.TryGetValue(crateId, out var existing)) return false;

      RemoveFromCell(existing.Cell, crateId);
      _entries.Remove(crateId);
      return true;
    }

    public void Clear()
    {
      _entries.Clear();
      _cells.Clear();
    }

    public void QueryNeighbors(Vector3 center, float radius, List<string> results, string? excludeCrateId = null)
    {
      if (results == null) throw new ArgumentNullException(nameof(results));
      results.Clear();
      if (!IsFinite(center) || float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0f) return;

      var radiusSqr = radius * radius;
      var minCellX = Mathf.FloorToInt((center.x - radius) * _invCellSize);
      var maxCellX = Mathf.FloorToInt((center.x + radius) * _invCellSize);
      var minCellZ = Mathf.FloorToInt((center.z - radius) * _invCellSize);
      var maxCellZ = Mathf.FloorToInt((center.z + radius) * _invCellSize);

      for (var cx = minCellX; cx <= maxCellX; cx++)
      {
        for (var cz = minCellZ; cz <= maxCellZ; cz++)
        {
          if (!_cells.TryGetValue(new CellKey(cx, cz), out var bucket)) continue;
          for (var i = 0; i < bucket.Count; i++)
          {
            var id = bucket[i];
            if (!string.IsNullOrEmpty(excludeCrateId) && string.Equals(id, excludeCrateId, StringComparison.Ordinal))
            {
              continue;
            }

            if (_entries.TryGetValue(id, out var entry))
            {
              if ((entry.Position - center).sqrMagnitude <= radiusSqr)
              {
                results.Add(id);
              }
            }
          }
        }
      }
    }

    private CellKey ToCell(Vector3 pos)
    {
      return new CellKey(
        Mathf.FloorToInt(pos.x * _invCellSize),
        Mathf.FloorToInt(pos.z * _invCellSize));
    }

    private void AddToCell(CellKey key, string crateId)
    {
      if (!_cells.TryGetValue(key, out var bucket))
      {
        bucket = new List<string>(4);
        _cells[key] = bucket;
      }
      bucket.Add(crateId);
    }

    private void RemoveFromCell(CellKey key, string crateId)
    {
      if (!_cells.TryGetValue(key, out var bucket)) return;
      bucket.Remove(crateId);
      if (bucket.Count == 0)
      {
        _cells.Remove(key);
      }
    }

    private static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
  }
}

