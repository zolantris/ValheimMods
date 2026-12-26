using UnityEngine;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Runtime ZDO adapter implementing <see cref="IRailZdoKeyStore"/> for legacy ZDO key migration.
/// Shared across VehicleCore, RailSystem, and satellite mods such as VehicleLogistics.
/// </summary>
public static class ValheimZdoKeyStoreAdapter
{
  private sealed class ZdoKeyStoreAdapter : IRailZdoKeyStore
  {
    private readonly ZDO _zdo;

    public ZdoKeyStoreAdapter(ZDO zdo)
    {
      _zdo = zdo;
    }

    public bool TryGetString(string key, out string value)
    {
      var hash = key.GetStableHashCode();
      if (ZDOExtraData.s_strings.TryGetValue(_zdo.m_uid, out var map) && map.TryGetValue(hash, out value))
      {
        return true;
      }

      value = string.Empty;
      return false;
    }

    public void SetString(string key, string value) => _zdo.Set(key, value);
    public void RemoveString(string key) => ZDOExtraData.RemoveString(_zdo.m_uid, key.GetStableHashCode());

    public bool TryGetFloat(string key, out float value)
    {
      var hash = key.GetStableHashCode();
      if (ZDOExtraData.s_floats.TryGetValue(_zdo.m_uid, out var map) && map.TryGetValue(hash, out value))
      {
        return true;
      }

      value = 0f;
      return false;
    }

    public void SetFloat(string key, float value) => _zdo.Set(key, value);
    public void RemoveFloat(string key) => ZDOExtraData.RemoveFloat(_zdo.m_uid, key.GetStableHashCode());

    public bool TryGetInt(string key, out int value)
    {
      var hash = key.GetStableHashCode();
      if (ZDOExtraData.s_ints.TryGetValue(_zdo.m_uid, out var map) && map.TryGetValue(hash, out value))
      {
        return true;
      }

      value = 0;
      return false;
    }

    public void SetInt(string key, int value) => _zdo.Set(key, value);
    public void RemoveInt(string key) => ZDOExtraData.RemoveInt(_zdo.m_uid, key.GetStableHashCode());

    public bool TryGetBool(string key, out bool value)
    {
      var hash = key.GetStableHashCode();
      if (ZDOExtraData.s_ints.TryGetValue(_zdo.m_uid, out var map) && map.TryGetValue(hash, out var intVal))
      {
        value = intVal != 0;
        return true;
      }

      value = false;
      return false;
    }

    public void SetBool(string key, bool value) => _zdo.Set(key, value);
    public void RemoveBool(string key) => ZDOExtraData.RemoveInt(_zdo.m_uid, key.GetStableHashCode());

    public bool TryGetVec3(string key, out Vector3 value)
    {
      var hash = key.GetStableHashCode();
      if (ZDOExtraData.s_vec3.TryGetValue(_zdo.m_uid, out var map) && map.TryGetValue(hash, out value))
      {
        return true;
      }

      value = Vector3.zero;
      return false;
    }

    public void SetVec3(string key, Vector3 value) => _zdo.Set(key, value);
    public void RemoveVec3(string key) => ZDOExtraData.RemoveVec3(_zdo.m_uid, key.GetStableHashCode());
  }

  public static IRailZdoKeyStore Create(ZDO zdo) => new ZdoKeyStoreAdapter(zdo);
}
