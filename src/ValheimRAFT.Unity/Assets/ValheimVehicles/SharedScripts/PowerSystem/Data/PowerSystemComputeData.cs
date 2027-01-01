using PowerSystem.Interfaces;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using Zolantris.ModUtils.Power;
using PowerSystem.Enums;

namespace PowerSystem.Enums
{
  /// <summary>
  /// Controls whether a power piece shares its stored or generated power outside its own vehicle.
  /// </summary>
  public enum PowerSharingMode
  {
    VehicleInternalOnly = 0,
    Shared = 1
  }
}

namespace PowerSystem.Compute
{
  public abstract partial class PowerSystemComputeData : IPowerSystemEntityData
  {
    public PowerSystemComputeData() {}
    // constants

    public const string NetworkIdUnassigned = "UNASSIGNED";
    // static
    public static float PowerRangeDefault = 4f;
    public static float PowerRangePylonDefault = 10f;

    // states
    public bool IsValid { get; set; } = true; // adds more checks when this fails.
    private bool _isActive = true;
    protected HashSet<string> _dirtyFields = new();

    public bool IsTempNetworkId => IsTempNetworkIdStatic(NetworkId);
    public static bool IsTempNetworkIdStatic(string val)
    {
      return val != "" && val != NetworkIdUnassigned;
    }

    /// <summary>
    /// Used for determining if a key is changed and must be synced.
    /// </summary>
    /// <param name="zdoKey"></param>
    public void MarkDirty(string zdoKey)
    {
      _dirtyFields.Add(zdoKey);
    }

    /// <summary>
    /// Used for unsetting dirty keys after a loop.
    /// </summary>
    public void ClearDirty()
    {
      _dirtyFields.Clear();
    }

    // local

    public float ConnectionRange
    {
      get;
      set;
    } = PowerRangeDefault;
    public string NetworkId
    {
      get;
      set;
    } = NetworkIdUnassigned;
    public int PrefabHash
    {
      get;
      set;
    }

    public PowerSharingMode SharingMode { get; set; } = PowerSharingMode.VehicleInternalOnly;

    public string Channel { get; set; } = string.Empty;

    public bool IgnoreVehicles { get; set; }

    public int VehicleId { get; set; }

    public Vector3 Position { get; set; }

    public static string NormalizeChannel(string? channel)
    {
      return string.IsNullOrWhiteSpace(channel) ? string.Empty : channel.Trim();
    }

    public static bool AreChannelsCompatible(string? channelA, string? channelB)
    {
      return string.Equals(
        NormalizeChannel(channelA),
        NormalizeChannel(channelB),
        StringComparison.OrdinalIgnoreCase);
    }

    public void SetSharingMode(PowerSharingMode mode)
    {
      if (SharingMode == mode) return;
      SharingMode = mode;
      MarkDirty(PowerZdoVars.PowerSystem_SharingMode);
    }

    public void SetChannel(string? channel)
    {
      var normalized = NormalizeChannel(channel);
      if (string.Equals(Channel, normalized, StringComparison.Ordinal)) return;
      Channel = normalized;
      MarkDirty(PowerZdoVars.PowerSystem_Channel);
    }

    public void SetIgnoreVehicles(bool ignoreVehicles)
    {
      if (IgnoreVehicles == ignoreVehicles) return;
      IgnoreVehicles = ignoreVehicles;
      MarkDirty(PowerZdoVars.PowerSystem_IgnoreVehicles);
    }

    // actions
    public Action? OnLoad
    {
      get;
      set;
    }

    public Action? OnSave
    {
      get;
      set;
    }

    public Action? OnActive
    {
      get;
      set;
    }

    public Action<string> OnNetworkIdChange { get; set; } = (_) => {};

    // methods
    public void Load()
    {
      OnLoad?.Invoke();
    }

    public void Save()
    {
      OnSave?.Invoke();
    }

    public void SetNetworkId(string val)
    {
      if (val == NetworkId) return;
      NetworkId = val;
      MarkDirty(PowerZdoVars.PowerSystem_NetworkId);
    }

    public void SetActive(bool val)
    {
      if (_isActive == val) return;
      OnActive?.Invoke();
      _isActive = val;
      MarkDirty(PowerZdoVars.PowerSystem_IsActive);
    }

    /// <summary>
    /// A value set by the power simulation system. Can be overriden.
    /// </summary>
    public virtual bool IsActive => _isActive;
  }
}