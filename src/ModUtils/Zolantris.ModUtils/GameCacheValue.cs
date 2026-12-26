using System;

namespace ValheimVehicles.Structs
{
  /// <summary>
  /// Main method to get the cache or non-cache value based on timer interval
  /// </summary>
  public struct GameCacheValue<TCachedResult, TParams>
  {
    public string Name { get; set; }
    public float IntervalInSeconds { get; set; }
    public bool IsCached { get; set; }
    private float _timer { get; set; }
    public TCachedResult? CachedValue;

    private Func<TParams, TCachedResult?> GetValueUncached { get; set; }

    public GameCacheValue(
      string name,
      float intervalInSeconds,
      Func<TParams, TCachedResult?> callback)
    {
      Name = name;
      IntervalInSeconds = intervalInSeconds;
      IsCached = false;
      _timer = 0f;
      CachedValue = default;
      GetValueUncached = callback;
    }

    public TCachedResult? GetValue(TParams @params)
    {
      return IsCached ? CachedValue : GetValueUncachedAndCache(@params);
    }

    public TCachedResult? GetValue(TParams @params, bool flushCache)
    {
      if (flushCache)
      {
        return GetValueUncachedAndCache(@params);
      }

      return GetValue(@params);
    }

    private TCachedResult? GetValueUncachedAndCache(TParams @params)
    {
      var value = GetValueUncached(@params);
      SetCached(value);
      return value;
    }

    private void ResetCache()
    {
      IsCached = false;
    }

    public void SyncCache(float deltaSeconds)
    {
      _timer += deltaSeconds;
      if (_timer >= IntervalInSeconds)
      {
        ResetCache();
      }
    }

    private void SetCached(TCachedResult? value)
    {
      CachedValue = value;
      IsCached = true;
    }
  }
}