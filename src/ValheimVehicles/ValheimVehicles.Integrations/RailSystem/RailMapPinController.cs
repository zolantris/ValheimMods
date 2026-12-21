using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Renders static Rail Stations (with station names), color-coded ordered route pylon towers
/// (with route title + pole order), and unlinked poles on Valheim's Minimap/World Map.
/// Live Rail Vehicle pins are synced through <see cref="ValheimVehicles.Components.MapPinSync"/>
/// using the unified vehicle map-pin pipeline.
/// </summary>
public class RailMapPinController : MonoBehaviour
{
  private readonly List<Minimap.PinData> _managedPins = new();
  private readonly List<(Minimap.PinData Pin, float RotationDegrees)> _rotatedPins = new();
  private readonly Dictionary<string, Sprite> _colorSprites = new();
  private Sprite? _pylonSprite;
  private Sprite? _stationSprite;
  private float _nextRefresh;
  private const float RefreshInterval = 15f;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  public RailMapPinController()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void OnEnable()
  {
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged += MarkDirty;
    if (RailConfig.ShowStationsOnMap != null) RailConfig.ShowStationsOnMap.SettingChanged += HandleMapConfigChanged;
    if (RailConfig.ShowRoutesOnMap != null) RailConfig.ShowRoutesOnMap.SettingChanged += HandleMapConfigChanged;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void OnDisable()
  {
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged -= MarkDirty;
    if (RailConfig.ShowStationsOnMap != null) RailConfig.ShowStationsOnMap.SettingChanged -= HandleMapConfigChanged;
    if (RailConfig.ShowRoutesOnMap != null) RailConfig.ShowRoutesOnMap.SettingChanged -= HandleMapConfigChanged;
    ClearPins();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void HandleMapConfigChanged(object sender, System.EventArgs e)
  {
    MarkDirty();
    if (Minimap.instance != null && RailNetworkController.Instance != null)
    {
      _nextRefresh = Time.time + RefreshInterval;
      RebuildPins();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void MarkDirty()
  {
    _nextRefresh = 0f;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void Update()
  {
    if (Minimap.instance == null || RailNetworkController.Instance == null) return;
    if (Time.time < _nextRefresh) return;
    _nextRefresh = Time.time + RefreshInterval;
    RebuildPins();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void LateUpdate()
  {
    if (_rotatedPins.Count == 0 || Minimap.instance == null) return;
    for (var i = 0; i < _rotatedPins.Count; i++)
    {
      var entry = _rotatedPins[i];
      if (entry.Pin != null && entry.Pin.m_iconElement != null)
        entry.Pin.m_iconElement.rectTransform.localRotation = Quaternion.Euler(0f, 0f, entry.RotationDegrees);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  public void RebuildPins()
  {
    ClearPins();
    if (Minimap.instance == null) return;
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    var graph = controller.Simulation.Graph;

    // 1. Station pins (with station name underneath)
    if (RailConfig.ShowStationsOnMap?.Value ?? true)
    {
      var stationSprite = GetStationMapSprite();
      var stationPins = RailMapPinCore.BuildStationPins(graph);
      for (var i = 0; i < stationPins.Count; i++)
      {
        var desc = stationPins[i];
        var pin = Minimap.instance.AddPin(desc.Position, Minimap.PinType.Icon3, desc.Label, false, false);
        if (pin != null)
        {
          if (stationSprite != null) pin.m_icon = stationSprite;
          _managedPins.Add(pin);
        }
      }
    }

    // 2. Color-coded route guideway poles (with route title + 1-based pole order) + unlinked poles
    if (RailConfig.ShowRoutesOnMap?.Value ?? false)
    {
      var pylonSprite = GetPylonMapSprite();
      var polePins = RailMapPinCore.BuildRouteAndPolePins(graph, controller.Simulation.PylonTowers, true);
      for (var i = 0; i < polePins.Count; i++)
      {
        var desc = polePins[i];
        var sprite = pylonSprite != null ? pylonSprite : GetOrCreateColorDotSprite(desc.ColorHex);
        var pin = Minimap.instance.AddPin(desc.Position, Minimap.PinType.Icon4, desc.Label, false, false);
        if (pin != null)
        {
          if (sprite != null) pin.m_icon = sprite;
          _managedPins.Add(pin);
          if (pylonSprite != null) _rotatedPins.Add((pin, desc.RotationDegrees));
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private void ClearPins()
  {
    if (Minimap.instance != null && Minimap.instance.m_pins != null)
      for (var i = 0; i < _managedPins.Count; i++)
        if (Minimap.instance.m_pins.Contains(_managedPins[i]))
          Minimap.instance.RemovePin(_managedPins[i]);

    _managedPins.Clear();
    _rotatedPins.Clear();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private Sprite? GetPylonMapSprite()
  {
    if (_pylonSprite != null) return _pylonSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
      _pylonSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.PylonTowerMapIcon);
    return _pylonSprite;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private Sprite? GetStationMapSprite()
  {
    if (_stationSprite != null) return _stationSprite;
    if (LoadValheimVehicleAssets.VehicleSprites != null)
      _stationSprite = LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStationMapIcon)
                       ?? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.VehicleStation);
    return _stationSprite;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim Minimap/Texture2D integration adapter; station and route pin generation is tested via RailMapPinCore.")]
  private Sprite? GetOrCreateColorDotSprite(string colorHex)
  {
    var key = string.IsNullOrEmpty(colorHex) ? RailMapPinCore.DefaultRouteColorHex : colorHex;
    if (_colorSprites.TryGetValue(key, out var existing) && existing != null) return existing;

    if (!ColorUtility.TryParseHtmlString(key, out var color)) color = Color.cyan;

    const int size = 16;
    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
    var center = (size - 1) * 0.5f;
    var radiusSq = size * 0.42f * (size * 0.42f);

    for (var y = 0; y < size; y++)
    for (var x = 0; x < size; x++)
    {
      var dx = x - center;
      var dy = y - center;
      var distSq = dx * dx + dy * dy;
      tex.SetPixel(x, y, distSq <= radiusSq ? color : Color.clear);
    }

    tex.Apply();

    var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    _colorSprites[key] = sprite;
    return sprite;
  }
}