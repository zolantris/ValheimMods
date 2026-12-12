using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.UI;

/// <summary>
/// Interactive Rail Network GUI usable both at a Rail Station and aboard a moving
/// Rail Car via its Rail Controller.
/// </summary>
public class RailUIPanel : MonoBehaviour
{
  private bool _isOpen;
  private bool _isStationMode;
  private string _activeStationId = string.Empty;
  private string _activeCarId = string.Empty;
  private string _stationNameInput = string.Empty;
  private string _statusMessage = string.Empty;
  private Vector2 _scrollPos;
  private Rect _windowRect = new(80f, 80f, 480f, 520f);

  private void OnEnable()
  {
    RailUIEvents.OpenStationRequested += OpenForStation;
    RailUIEvents.OpenCarRequested += OpenForCar;
  }

  private void OnDisable()
  {
    RailUIEvents.OpenStationRequested -= OpenForStation;
    RailUIEvents.OpenCarRequested -= OpenForCar;
    Close();
  }

  public void OpenForStation(string stationId)
  {
    _activeStationId = stationId ?? string.Empty;
    _activeCarId = string.Empty;
    _isStationMode = true;
    _isOpen = true;
    _statusMessage = string.Empty;
    GUIManager.BlockInput(true);

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.Graph.TryGetStation(_activeStationId, out var st) && st != null)
    {
      _stationNameInput = st.Name;
    }
    else
    {
      _stationNameInput = _activeStationId;
    }
  }

  public void OpenForCar(string carId)
  {
    _activeCarId = carId ?? string.Empty;
    _activeStationId = string.Empty;
    _isStationMode = false;
    _isOpen = true;
    _statusMessage = string.Empty;
    GUIManager.BlockInput(true);
  }

  public void Close()
  {
    if (!_isOpen) return;
    _isOpen = false;
    GUIManager.BlockInput(false);
  }

  private void Update()
  {
    if (_isOpen && Input.GetKeyDown(KeyCode.Escape))
    {
      Close();
    }
  }

  private void OnGUI()
  {
    if (!_isOpen) return;
    var title = _isStationMode ? "Eitr Rail Station" : "Eitr Rail Controller";
    _windowRect = GUILayout.Window(948271, _windowRect, DrawWindow, title);
  }

  private void DrawWindow(int windowId)
  {
    var controller = RailNetworkController.Instance;
    if (controller == null)
    {
      GUILayout.Label("Rail Network Controller unavailable.");
      if (GUILayout.Button("Close")) Close();
      GUI.DragWindow();
      return;
    }

    _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));

    if (_isStationMode)
    {
      DrawStationView(controller);
    }
    else
    {
      DrawCarControllerView(controller);
    }

    GUILayout.EndScrollView();

    if (!string.IsNullOrEmpty(_statusMessage))
    {
      GUILayout.Label(_statusMessage);
    }

    if (GUILayout.Button("Close (ESC)"))
    {
      Close();
    }

    GUI.DragWindow();
  }

  private void DrawStationView(RailNetworkController controller)
  {
    var graph = controller.Simulation.Graph;
    if (!graph.TryGetStation(_activeStationId, out var station) || station == null)
    {
      GUILayout.Label("Station not registered in network yet.");
      return;
    }

    GUILayout.Label($"Station ID: {station.StationId}");
    GUILayout.BeginHorizontal();
    _stationNameInput = GUILayout.TextField(_stationNameInput, 40);
    if (GUILayout.Button("Rename", GUILayout.Width(90f)))
    {
      RailSystemRPC.RequestRenameStation(station.StationId, _stationNameInput);
      _statusMessage = "Station rename requested.";
    }
    GUILayout.EndHorizontal();

    GUILayout.Label(string.IsNullOrEmpty(station.PowerNetworkId)
      ? "Eitr Power Network: Not Connected"
      : $"Eitr Power Network: {station.PowerNetworkId}");

    if (GUILayout.Button("Spawn Buildable Rail Platform at Dock"))
    {
      var stations = FindObjectsByType<RailStationComponent>(FindObjectsSortMode.None);
      for (var i = 0; i < stations.Length; i++)
      {
        if (string.Equals(stations[i].StationId, station.StationId, StringComparison.Ordinal))
        {
          stations[i].SpawnRailPlatformAtDock();
          _statusMessage = "Spawned Rail Platform at dock.";
          break;
        }
      }
    }

    GUILayout.Space(8f);
    GUILayout.Label("Connected Lines:");
    var lines = graph.GetLinesForStation(station.StationId);
    if (lines.Count == 0)
    {
      GUILayout.Label("  (No connected rail lines yet)");
    }
    else
    {
      for (var i = 0; i < lines.Count; i++)
      {
        var line = lines[i];
        var otherId = line.GetOtherStationId(station.StationId);
        var otherName = graph.TryGetStation(otherId, out var other) && other != null ? other.Name : otherId;
        GUILayout.BeginHorizontal();
        GUILayout.Label($"• {otherName} ({line.CachedArcLength:F0}m, {line.GuidePoles.Count} poles)");
        if (GUILayout.Button("Remove", GUILayout.Width(70f)))
        {
          RailSystemRPC.RequestRemoveLine(line.LineId);
          _statusMessage = $"Removed line to {otherName}.";
        }
        GUILayout.EndHorizontal();
      }
    }

    GUILayout.Space(8f);
    GUILayout.Label($"Connect to Station (uses nearby placed Guide Poles, min {graph.MinGuidePolesPerLine}):");
    foreach (var candidate in graph.Stations.Values)
    {
      if (string.Equals(candidate.StationId, station.StationId, StringComparison.Ordinal)) continue;
      if (graph.TryGetLineBetween(station.StationId, candidate.StationId, out _)) continue;

      if (GUILayout.Button($"Connect to {candidate.Name}"))
      {
        var poles = CollectOrderedWorldGuidePoles(station.Position, candidate.Position);
        var lineId = $"line_{station.StationId}_{candidate.StationId}";
        if (!RailSplineEvaluator.ValidateGuidePoles(station.Position, candidate.Position, poles, graph.MinGuidePolesPerLine, graph.MaxPoleSpacing, out var reason))
        {
          _statusMessage = reason;
        }
        else
        {
          RailSystemRPC.RequestAddOrUpdateLine(lineId, station.StationId, candidate.StationId, poles);
          _statusMessage = $"Requested line connection to {candidate.Name} ({poles.Count} poles).";
        }
      }
    }
  }

  private void DrawCarControllerView(RailNetworkController controller)
  {
    if (!controller.Simulation.TryGetCar(_activeCarId, out var car) || car == null)
    {
      GUILayout.Label("Rail Car state unavailable.");
      return;
    }

    var graph = controller.Simulation.Graph;
    RailStationData? cur = null;
    var hasStation = !string.IsNullOrEmpty(car.CurrentStationId) && graph.TryGetStation(car.CurrentStationId, out cur) && cur != null;
    var currentStationName = hasStation ? cur!.Name : "(Not docked to a station)";

    GUILayout.Label($"Rail Car: {car.Name}");
    GUILayout.Label($"Status: {car.Status} | Station: {currentStationName}");
    GUILayout.Label($"Wood Fuel: {car.LocalWoodFuel:F1} / {car.LocalWoodCapacity:F0}");
    GUILayout.Label($"Onboard Eitr: {car.OnboardEitr:F1} / {car.OnboardEitrCapacity:F0}");

    if (!hasStation)
    {
      GUILayout.Space(6f);
      GUILayout.Label("Link / Dock this Rail Platform to a Station:");
      if (graph.Stations.Count == 0)
      {
        GUILayout.Label("  (Place a Rail Station first)");
      }
      else
      {
        foreach (var st in graph.Stations.Values)
        {
          if (GUILayout.Button($"Dock at {st.Name}"))
          {
            RailSystemRPC.RequestDockCarToStation(car.CarId, st.StationId);
            _statusMessage = $"Docking Rail Car at {st.Name}.";
          }
        }
      }
      return;
    }

    GUILayout.BeginHorizontal();
    if (GUILayout.Button("Stop"))
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.Stop);
      _statusMessage = "Stop requested.";
    }
    if (GUILayout.Button("Continue / Next Station"))
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.ContinueNext);
      _statusMessage = "Continue requested.";
    }
    GUILayout.EndHorizontal();

    GUILayout.Space(8f);
    GUILayout.Label("Select Destination (Shortest-Time Route):");
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var reachable = graph.GetReachableStations(car.CurrentStationId);

    if (reachable.Count == 0)
    {
      GUILayout.Label("  (No reachable stations from current location)");
      return;
    }

    foreach (var targetId in reachable)
    {
      if (!graph.TryGetStation(targetId, out var target) || target == null) continue;
      var itinerary = graph.FindShortestTimeItinerary(car.CurrentStationId, targetId, speed, dwell);
      if (!itinerary.IsValid) continue;

      GUILayout.BeginHorizontal();
      GUILayout.Label($"{target.Name} ({itinerary.Legs.Count} hop, {itinerary.TotalDistance:F0}m, ~{itinerary.TotalEstimatedSeconds:F0}s)");
      if (GUILayout.Button("Go (Local)", GUILayout.Width(80f)))
      {
        RailSystemRPC.RequestDispatch(car.CarId, targetId, isAutoDispatch: false);
        _statusMessage = $"Local dispatch to {target.Name}.";
      }
      if (GUILayout.Button("Auto (Eitr)", GUILayout.Width(85f)))
      {
        RailSystemRPC.RequestDispatch(car.CarId, targetId, isAutoDispatch: true);
        _statusMessage = $"Auto Eitr dispatch to {target.Name}.";
      }
      GUILayout.EndHorizontal();
    }
  }

  private static List<Vector3> CollectOrderedWorldGuidePoles(Vector3 fromPos, Vector3 toPos)
  {
    var dir = toPos - fromPos;
    var lengthSq = Mathf.Max(0.01f, dir.sqrMagnitude);
    var scored = new List<(float proj, Vector3 pos)>();

    for (var i = 0; i < RailGuidePoleComponent.ActivePoles.Count; i++)
    {
      var pole = RailGuidePoleComponent.ActivePoles[i];
      if (pole == null) continue;
      var pos = pole.transform.position;
      var t = Vector3.Dot(pos - fromPos, dir) / lengthSq;
      if (t > 0.02f && t < 0.98f)
      {
        scored.Add((t, pos));
      }
    }

    scored.Sort((a, b) => a.proj.CompareTo(b.proj));
    var result = new List<Vector3>(scored.Count);
    for (var i = 0; i < scored.Count; i++)
    {
      result.Add(scored[i].pos);
    }
    return result;
  }
}
