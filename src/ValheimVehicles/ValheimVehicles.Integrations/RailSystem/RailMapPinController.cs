using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Renders Rail Stations (with station names), color-coded ordered route guide poles
/// (with route title + pole order), unlinked poles, and live Rail Car icons on
/// Valheim's Minimap/World Map. Also manages interactive station picking on the Large Map.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailMapPinController : MonoBehaviour
{
  public static RailMapPinController? Instance { get; private set; }

  private readonly List<Minimap.PinData> _managedPins = new();
  private readonly Dictionary<string, Sprite> _colorSprites = new();
  private float _nextRefresh;
  private const float RefreshInterval = 2f;

  // Interactive map picker / viewer state
  private bool _isPickingStation;
  private bool _isViewingMap;
  private string _sourceStationId = string.Empty;
  private Minimap.MapMode _previousMapMode = Minimap.MapMode.Small;
  private Action<string>? _onStationPicked;
  private Action? _onMapClosed;
  private GUIStyle? _bannerBoxStyle;
  private GUIStyle? _bannerTextStyle;

  public bool IsInteractiveMapActive => _isPickingStation || _isViewingMap;

  private void Awake()
  {
    Instance = this;
  }

  private void OnDestroy()
  {
    if (Instance == this)
    {
      Instance = null;
    }
  }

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
    ClearInteractiveState();
    ClearPins();
  }

  public bool BeginStationPickMode(
    string sourceStationId,
    Vector3 centerWorldPos,
    Action<string> onStationPicked,
    Action onCancelled)
  {
    if (Minimap.instance == null) return false;

    _previousMapMode = Minimap.instance.m_mode;
    _sourceStationId = sourceStationId ?? string.Empty;
    _onStationPicked = onStationPicked;
    _onMapClosed = onCancelled;
    _isPickingStation = true;
    _isViewingMap = false;

    Minimap.instance.SetMapMode(Minimap.MapMode.Large);
    Minimap.instance.CenterMap(centerWorldPos);
    RebuildPins();
    return true;
  }

  public bool BeginMapViewMode(
    string sourceStationId,
    Vector3 centerWorldPos,
    Action onClosed)
  {
    if (Minimap.instance == null) return false;

    _previousMapMode = Minimap.instance.m_mode;
    _sourceStationId = sourceStationId ?? string.Empty;
    _onStationPicked = null;
    _onMapClosed = onClosed;
    _isPickingStation = false;
    _isViewingMap = true;

    Minimap.instance.SetMapMode(Minimap.MapMode.Large);
    Minimap.instance.CenterMap(centerWorldPos);
    RebuildPins();
    return true;
  }

  public bool TryHandleMapLeftClick(Minimap minimap)
  {
    if (!_isPickingStation || minimap == null) return false;
    if (minimap.m_mode != Minimap.MapMode.Large) return false;

    var controller = RailNetworkController.Instance;
    if (controller == null) return false;

    var worldPos = minimap.ScreenToWorldPoint(Input.mousePosition);
    var clickRadius = RailMapPinCore.ComputeMapClickRadius(minimap.m_largeZoom);
    var clickedStation = RailMapPinCore.FindClickedStation(
      controller.Simulation.Graph,
      worldPos,
      clickRadius,
      _sourceStationId);

    if (clickedStation != null)
    {
      var callback = _onStationPicked;
      var prevMode = _previousMapMode;
      ClearInteractiveState();
      minimap.SetMapMode(prevMode);
      RebuildPins();
      callback?.Invoke(clickedStation.StationId);
      return true;
    }

    // Consume the click while in station pick mode so we don't toggle unrelated pins
    return true;
  }

  private void ClearInteractiveState()
  {
    _isPickingStation = false;
    _isViewingMap = false;
    _sourceStationId = string.Empty;
    _onStationPicked = null;
    _onMapClosed = null;
  }

  private void MarkDirty()
  {
    _nextRefresh = 0f;
  }

  private void Update()
  {
    if (Minimap.instance == null || RailNetworkController.Instance == null) return;

    // If the user closed the Large Map (via M, ESC, etc.), exit interactive mode and return to Rail UI
    if ((_isPickingStation || _isViewingMap) && Minimap.instance.m_mode != Minimap.MapMode.Large)
    {
      var onClosed = _onMapClosed;
      ClearInteractiveState();
      RebuildPins();
      onClosed?.Invoke();
      return;
    }

    if (Time.time < _nextRefresh) return;
    _nextRefresh = Time.time + RefreshInterval;
    RebuildPins();
  }

  private void OnGUI()
  {
    if (!IsInteractiveMapActive) return;
    if (Minimap.instance == null || Minimap.instance.m_mode != Minimap.MapMode.Large) return;

    EnsureBannerStyles();

    var text = _isPickingStation
      ? "Rail Station Map Picker — Click any Station icon to connect (Press M or ESC to cancel)"
      : "Rail Route Map View — Showing Stations & Pole Order (Press M or ESC to return)";

    const float bannerWidth = 760f;
    const float bannerHeight = 40f;
    var rect = new Rect((Screen.width - bannerWidth) * 0.5f, 18f, bannerWidth, bannerHeight);
    GUI.Box(rect, GUIContent.none, _bannerBoxStyle);
    GUI.Label(rect, text, _bannerTextStyle);
  }

  private void EnsureBannerStyles()
  {
    if (_bannerBoxStyle == null)
    {
      var bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
      bgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.9f));
      bgTex.Apply();
      _bannerBoxStyle = new GUIStyle(GUI.skin.box)
      {
        normal = { background = bgTex }
      };
    }

    if (_bannerTextStyle == null)
    {
      _bannerTextStyle = new GUIStyle(GUI.skin.label)
      {
        alignment = TextAnchor.MiddleCenter,
        fontSize = 16,
        fontStyle = FontStyle.Bold,
        normal = { textColor = new Color(1f, 0.85f, 0.35f, 1f) }
      };
    }
  }

  public void RebuildPins()
  {
    ClearPins();
    if (Minimap.instance == null) return;
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    var graph = controller.Simulation.Graph;
    var activeStationId = IsInteractiveMapActive ? _sourceStationId : null;

    // 1. Station pins (with station name underneath)
    var stationPins = RailMapPinCore.BuildStationPins(graph, activeStationId);
    for (var i = 0; i < stationPins.Count; i++)
    {
      var desc = stationPins[i];
      var pin = Minimap.instance.AddPin(desc.Position, Minimap.PinType.Icon3, desc.Label, false, false);
      if (pin != null)
      {
        _managedPins.Add(pin);
      }
    }

    // 2. Color-coded route guideway poles (with route title + 1-based pole order) + unlinked poles
    if (RailConfig.ShowRoutesOnMap?.Value ?? true)
    {
      var polePins = RailMapPinCore.BuildRouteAndPolePins(graph, controller.Simulation.GuidePoles);
      for (var i = 0; i < polePins.Count; i++)
      {
        var desc = polePins[i];
        var sprite = GetOrCreateColorDotSprite(desc.ColorHex);
        var pin = Minimap.instance.AddPin(desc.Position, Minimap.PinType.Icon4, desc.Label, false, false);
        if (pin != null)
        {
          if (sprite != null) pin.m_icon = sprite;
          _managedPins.Add(pin);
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
    var key = string.IsNullOrEmpty(colorHex) ? RailMapPinCore.DefaultRouteColorHex : colorHex;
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
