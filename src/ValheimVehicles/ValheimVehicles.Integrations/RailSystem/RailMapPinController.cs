using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Renders Rail Stations, color-coded per-line route markers, and live Rail Car
/// icons on Valheim's Minimap/World Map.
/// </summary>
public class RailMapPinController : MonoBehaviour
{
  private readonly List<Minimap.PinData> _managedPins = new();
  private readonly Dictionary<string, Sprite> _colorSprites = new();
  private float _nextRefresh;
  private const float RefreshInterval = 2f;

  private void OnEnable()
  {
    var controller = RailNetworkController.Instance;
    if (controller != null)
    {
      controller.OnNetworkChanged += MarkDirty;
    }
  }

  private void OnDisable()
  {
    var controller = RailNetworkController.Instance;
    if (controller != null)
    {
      controller.OnNetworkChanged -= MarkDirty;
    }
    ClearPins();
  }

  private void MarkDirty()
  {
    _nextRefresh = 0f;
  }

  private void Update()
  {
    if (Minimap.instance == null || RailNetworkController.Instance == null) return;
    if (Time.time < _nextRefresh) return;
    _nextRefresh = Time.time + RefreshInterval;
    RebuildPins();
  }

  public void RebuildPins()
  {
    ClearPins();
    if (Minimap.instance == null) return;
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    var graph = controller.Simulation.Graph;

    // 1. Station pins
    foreach (var station in graph.Stations.Values)
    {
      var pin = Minimap.instance.AddPin(station.Position, Minimap.PinType.Icon3, $"[Rail] {station.Name}", false, false);
      if (pin != null)
      {
        _managedPins.Add(pin);
      }
    }

    // 2. Color-coded route guideway pins
    if (RailConfig.ShowRoutesOnMap?.Value ?? true)
    {
      foreach (var line in graph.Lines.Values)
      {
        if (line.GuidePoles == null) continue;
        var sprite = GetOrCreateColorDotSprite(line.ColorHex);
        for (var i = 0; i < line.GuidePoles.Count; i++)
        {
          var pin = Minimap.instance.AddPin(line.GuidePoles[i], Minimap.PinType.Icon4, string.Empty, false, false);
          if (pin != null)
          {
            if (sprite != null) pin.m_icon = sprite;
            _managedPins.Add(pin);
          }
        }
      }
    }

    // 3. Live Rail Car pins
    if ((RailConfig.ShowRailCarsOnMap?.Value ?? true) && ZNet.instance != null)
    {
      var ticks = ZNet.instance.GetTime().Ticks;
      var evaluator = new RailCarMovementDriverCore();
      foreach (var car in controller.Simulation.Cars.Values)
      {
        if (evaluator.TryStep(car, graph, ticks, 0f, null, 0f, 0f, 0f, out var pose) && pose.HasValidPose)
        {
          var pin = Minimap.instance.AddPin(pose.Position, Minimap.PinType.Icon4, $"Rail: {car.Name}", false, false);
          if (pin != null)
          {
            _managedPins.Add(pin);
          }
        }
      }
    }
  }

  private void ClearPins()
  {
    if (Minimap.instance != null && Minimap.instance.m_pins != null)
    {
      for (var i = 0; i < _managedPins.Count; i++)
      {
        if (Minimap.instance.m_pins.Contains(_managedPins[i]))
        {
          Minimap.instance.RemovePin(_managedPins[i]);
        }
      }
    }
    _managedPins.Clear();
  }

  private Sprite? GetOrCreateColorDotSprite(string colorHex)
  {
    var key = string.IsNullOrEmpty(colorHex) ? "#3498DB" : colorHex;
    if (_colorSprites.TryGetValue(key, out var existing) && existing != null)
    {
      return existing;
    }

    if (!ColorUtility.TryParseHtmlString(key, out var color))
    {
      color = Color.cyan;
    }

    const int size = 16;
    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
    var center = (size - 1) * 0.5f;
    var radiusSq = (size * 0.42f) * (size * 0.42f);

    for (var y = 0; y < size; y++)
    {
      for (var x = 0; x < size; x++)
      {
        var dx = x - center;
        var dy = y - center;
        var distSq = dx * dx + dy * dy;
        tex.SetPixel(x, y, distSq <= radiusSq ? color : Color.clear);
      }
    }
    tex.Apply();

    var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    _colorSprites[key] = sprite;
    return sprite;
  }
}
