using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Client-side proximity pool that spawns Rail Pylon Towers (pylon_tower) along rail
/// lines near the local player, aims each turret_pivot along the bisected route angle,
/// connects StationA/StationB built-in pylon forwarders, and drives dual non-crossing
/// EitrTransferBeam LineRenderers that expand around passing RailVehicleChassisController thrusters.
/// </summary>
public class RailVisualPolePool : MonoBehaviour
{
  private const float FallbackCoilHeight = 3.8f;
  private const float FallbackCoilHalfWidth = 0.45f;
  private const float RefreshInterval = 0.5f;
  private const float StaticBeamRefreshInterval = 0.15f;
  private const float HighDetailLodDistanceSq = 60f * 60f;
  private const float VehicleSpanLateralTolerance = 14f;
  private const float VehicleSpanEndPadding = 6f;

  private readonly List<Vector3> _focusBuffer = new();
  private readonly List<RailVisualPoleInstanceData> _visibleBuffer = new();
  private readonly List<GameObject> _pool = new();
  private readonly List<RailPylonTowerController> _activeControllers = new();
  private readonly Dictionary<(string lineId, int poleIndex), RailPylonTowerController> _activeLookup = new();

  private float _nextRefresh;
  private float _nextStaticBeamRefresh;

  private void Update()
  {
    if (Time.time < _nextRefresh) return;
    _nextRefresh = Time.time + RefreshInterval;

    var controller = RailNetworkController.Instance;
    if (controller == null)
    {
      DeactivateUnused(0);
      _activeControllers.Clear();
      _activeLookup.Clear();
      return;
    }

    _focusBuffer.Clear();
    if (Player.m_localPlayer != null)
    {
      _focusBuffer.Add(Player.m_localPlayer.transform.position);
    }

    var renderRadius = RailConfig.VisualPoleRenderRadius?.Value ?? 120f;
    RailVisualPoleSelector.CollectVisiblePoles(controller.Simulation.Graph, _focusBuffer, renderRadius, _visibleBuffer);

    _activeControllers.Clear();
    _activeLookup.Clear();

    for (var i = 0; i < _visibleBuffer.Count; i++)
    {
      var data = _visibleBuffer[i];
      var go = GetOrCreatePooledPylon(i);
      go.SetActive(true);
      var mount = RailPylonMountMath.Resolve(
        data.Position + Vector3.up * FallbackCoilHeight, FallbackCoilHeight, SampleMountSurface);
      go.transform.position = mount.Position;
      go.transform.rotation = mount.Rotation;

      var hover = go.GetComponent<RailTempPoleHover>();
      if (hover != null)
      {
        hover.LineId = data.LineId;
      }

      var pylonCtrl = go.GetComponent<RailPylonTowerController>();
      if (pylonCtrl != null)
      {
        pylonCtrl.AimTurret(data.PrevPoint, data.HasNextPoint ? data.NextPoint : (Vector3?)null);
        if (mount.IsWallMounted) pylonCtrl.ClearOceanShaftExtensions();
        else pylonCtrl.UpdateOceanShaftExtensions(SampleGroundHeight(data.Position));
        _activeControllers.Add(pylonCtrl);
        _activeLookup[(data.LineId, data.PoleIndex)] = pylonCtrl;
      }
    }

    DeactivateUnused(_visibleBuffer.Count);
    AimActiveStationForwarders(controller.Simulation.Graph);
  }

  private void LateUpdate()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null || _visibleBuffer.Count == 0) return;

    var displayMode = RailConfig.PylonBeamDisplayMode?.Value ?? RailPylonBeamDisplayMode.ActivePowerDrainOnly;
    var effectCount = RailPylonBeamMath.ClampBeamEffectCount(
      RailConfig.PylonBeamEffectCount?.Value ?? RailPylonBeamMath.MaxBeamEffectCount);
    var showWires = (RailConfig.EnableGuideBeams?.Value ?? true) &&
                    displayMode != RailPylonBeamDisplayMode.AlwaysHide &&
                    effectCount > 0;
    var showStaticWhenIdle = displayMode == RailPylonBeamDisplayMode.AlwaysShow;
    var useRouteColors = RailConfig.PylonBeamUseRouteColors?.Value ?? false;
    var configuredPrimary = RailConfig.PylonBeamPrimaryColor?.Value ?? RailPylonBeamMath.DefaultPrimaryBeamColor;
    var configuredSecondary = RailConfig.PylonBeamSecondaryColor?.Value ?? RailPylonBeamMath.DefaultSecondaryBeamColor;
    var now = Time.time;
    var updateStatic = now >= _nextStaticBeamRefresh;
    if (updateStatic)
    {
      _nextStaticBeamRefresh = now + StaticBeamRefreshInterval;
    }

    var playerPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
    var hasPlayer = Player.m_localPlayer != null;
    var graph = controller.Simulation.Graph;

    for (var i = 0; i < _visibleBuffer.Count; i++)
    {
      if (i >= _activeControllers.Count) break;
      var data = _visibleBuffer[i];
      var pylonCtrl = _activeControllers[i];
      if (pylonCtrl == null) continue;

      if (!showWires || !data.HasNextPoint)
      {
        pylonCtrl.SetBeamsEnabled(false);
        continue;
      }

      var parsedRouteColor = configuredPrimary;
      var hasParsedRouteColor = useRouteColors && ColorUtility.TryParseHtmlString(data.ColorHex, out parsedRouteColor);
      RailPylonBeamMath.ResolveBeamColors(
        useRouteColors,
        hasParsedRouteColor,
        parsedRouteColor,
        configuredPrimary,
        configuredSecondary,
        out var primaryColor,
        out var secondaryColor);

      ResolveTargetEntryAnchors(graph, data, out var targetEntry0, out var targetEntry1);

      var occupyingVehicle = FindOccupyingVehicle(controller, data.Position, data.NextPoint, requireDrainingPower: !showStaticWhenIdle);
      if (occupyingVehicle != null &&
          occupyingVehicle.TryGetThrusterBeamAnchors(out var lRear, out var lFront, out var rRear, out var rFront))
      {
        pylonCtrl.UpdateVehicleExpandedBeams(
          lRear, lFront, rRear, rFront,
          targetEntry0, targetEntry1,
          primaryColor, secondaryColor, effectCount,
          now, data.PoleIndex * 3.1f);
      }
      else if (showStaticWhenIdle)
      {
        if (updateStatic)
        {
          var highDetail = !hasPlayer || (data.Position - playerPos).sqrMagnitude <= HighDetailLodDistanceSq;
          pylonCtrl.UpdateStaticBeams(
            targetEntry0, targetEntry1,
            primaryColor, secondaryColor, effectCount,
            now, highDetail, data.PoleIndex * 3.1f);
        }
      }
      else
      {
        pylonCtrl.SetBeamsEnabled(false);
      }

      // If this is the first pole on the line, also drive StationA's built-in pylon forwarder
      if (data.HasPrevPoint &&
          graph.Lines.TryGetValue(data.LineId, out var line) &&
          line != null &&
          VehicleStationComponent.ActiveById.TryGetValue(line.StationAId, out var stationA) &&
          stationA != null &&
          (stationA.PylonForwarder as RailPylonTowerController ?? stationA.GetComponentInChildren<RailPylonTowerController>(true)) is { } stationAPylon)
      {
        pylonCtrl.GetEntryAnchors(out var firstPoleEntry0, out var firstPoleEntry1);
        var stationVehicle = FindOccupyingVehicle(controller, stationA.transform.position, data.Position, requireDrainingPower: !showStaticWhenIdle);
        if (stationVehicle != null &&
            stationVehicle.TryGetThrusterBeamAnchors(out var slRear, out var slFront, out var srRear, out var srFront))
        {
          stationAPylon.UpdateVehicleExpandedBeams(
            slRear, slFront, srRear, srFront,
            firstPoleEntry0, firstPoleEntry1,
            primaryColor, secondaryColor, effectCount,
            now, 0.7f);
        }
        else if (showStaticWhenIdle)
        {
          if (updateStatic)
          {
            var highDetail = !hasPlayer || (stationA.transform.position - playerPos).sqrMagnitude <= HighDetailLodDistanceSq;
            stationAPylon.UpdateStaticBeams(
              firstPoleEntry0, firstPoleEntry1,
              primaryColor, secondaryColor, effectCount,
              now, highDetail, 0.7f);
          }
        }
        else
        {
          stationAPylon.SetBeamsEnabled(false);
        }
      }
    }
  }

  private void AimActiveStationForwarders(RailNetworkGraph graph)
  {
    foreach (var line in graph.Lines.Values)
    {
      if (line == null || line.PylonTowers == null || line.PylonTowers.Count == 0) continue;

      if (VehicleStationComponent.ActiveById.TryGetValue(line.StationAId, out var stationA) &&
          stationA != null &&
          (stationA.PylonForwarder as RailPylonTowerController ?? stationA.GetComponentInChildren<RailPylonTowerController>(true)) is { } stationAPylonA)
      {
        stationAPylonA.AimTurret(null, line.PylonTowers[0]);
      }

      if (VehicleStationComponent.ActiveById.TryGetValue(line.StationBId, out var stationB) &&
          stationB != null &&
          (stationB.PylonForwarder as RailPylonTowerController ?? stationB.GetComponentInChildren<RailPylonTowerController>(true)) is { } stationBPylonB)
      {
        stationBPylonB.AimTurret(line.PylonTowers[line.PylonTowers.Count - 1], null);
      }
    }
  }

  private void ResolveTargetEntryAnchors(
    RailNetworkGraph graph,
    RailVisualPoleInstanceData data,
    out Vector3 entry0,
    out Vector3 entry1)
  {
    if (_activeLookup.TryGetValue((data.LineId, data.PoleIndex + 1), out var nextPylon) && nextPylon != null)
    {
      nextPylon.GetEntryAnchors(out entry0, out entry1);
      return;
    }

    if (graph.Lines.TryGetValue(data.LineId, out var line) &&
        line != null &&
        data.PoleIndex + 1 >= line.PylonTowers.Count &&
        VehicleStationComponent.ActiveById.TryGetValue(line.StationBId, out var stationB) &&
        stationB != null &&
        (stationB.PylonForwarder as RailPylonTowerController ?? stationB.GetComponentInChildren<RailPylonTowerController>(true)) is { } stationBPylon)
    {
      stationBPylon.GetEntryAnchors(out entry0, out entry1);
      return;
    }

    // Fallback when next pylon/station is outside load range
    var forward = RailPylonBeamMath.NormalizeHorizontal(data.NextPoint - data.Position);
    var side = forward.sqrMagnitude > 1e-6f ? Vector3.Cross(Vector3.up, forward) : Vector3.right;
    var center = data.NextPoint + Vector3.up * FallbackCoilHeight;
    entry0 = center - side * FallbackCoilHalfWidth;
    entry1 = center + side * FallbackCoilHalfWidth;
  }

  private static RailVehicleChassisController? FindOccupyingVehicle(
    RailNetworkController controller,
    Vector3 spanStart,
    Vector3 spanEnd,
    bool requireDrainingPower)
  {
    var instances = RailVehicleChassisController.ActiveInstances;
    for (var i = 0; i < instances.Count; i++)
    {
      var chassis = instances[i];
      if (chassis == null || !chassis.isActiveAndEnabled) continue;

      if (requireDrainingPower)
      {
        var driver = chassis.GetComponent<RailCarMovementDriver>() ?? chassis.GetComponentInParent<RailCarMovementDriver>();
        if (driver == null ||
            string.IsNullOrEmpty(driver.CarId) ||
            !controller.Simulation.TryGetCar(driver.CarId, out var carState) ||
            carState == null ||
            carState.Status != RailCarStatus.Moving)
        {
          continue;
        }
      }

      if (RailPylonBeamMath.IsVehicleOnSpan(
            spanStart,
            spanEnd,
            chassis.transform.position,
            VehicleSpanLateralTolerance,
            VehicleSpanEndPadding))
      {
        return chassis;
      }
    }

    return null;
  }

  private GameObject GetOrCreatePooledPylon(int index)
  {
    while (_pool.Count <= index)
    {
      GameObject root;
      if (LoadValheimVehicleAssets.PylonTower != null)
      {
        root = Instantiate(LoadValheimVehicleAssets.PylonTower, transform, false);
        root.name = "ValheimVehicles_PooledRailPylonTower";

        var nestedNview = root.GetComponent<ZNetView>();
        if (nestedNview != null) Destroy(nestedNview);
        var nestedPiece = root.GetComponent<Piece>();
        if (nestedPiece != null) Destroy(nestedPiece);
        var nestedWnt = root.GetComponent<WearNTear>();
        if (nestedWnt != null) Destroy(nestedWnt);
      }
      else
      {
        root = new GameObject("ValheimVehicles_PooledRailPylonTower");
        root.transform.SetParent(transform, false);

        var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
        post.name = "PolePost";
        post.transform.SetParent(root.transform, false);
        post.transform.localPosition = new Vector3(0f, 2f, 0f);
        post.transform.localScale = new Vector3(0.25f, 4f, 0.25f);
      }

      if (root.GetComponent<RailTempPoleHover>() == null)
      {
        root.AddComponent<RailTempPoleHover>();
      }

      if (root.GetComponent<RailPylonTowerController>() == null)
      {
        root.AddComponent<RailPylonTowerController>();
      }

      root.SetActive(false);
      _pool.Add(root);
    }

    return _pool[index];
  }

  private static float SampleGroundHeight(Vector3 pos)
  {
    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(pos, out var loadedHeight))
    {
      return loadedHeight;
    }

    if (WorldGenerator.instance != null)
    {
      return WorldGenerator.instance.GetHeight(pos.x, pos.z);
    }

    return pos.y;
  }

  private static RailPylonSurfaceHit? SampleMountSurface(Vector3 origin, Vector3 direction, float distance)
  {
    var mask = LayerMask.GetMask("terrain", "static_solid");
    return Physics.Raycast(origin, direction, out var hit, distance, mask, QueryTriggerInteraction.Ignore)
      ? new RailPylonSurfaceHit { Point = hit.point, Normal = hit.normal }
      : (RailPylonSurfaceHit?)null;
  }

  private void DeactivateUnused(int activeCount)
  {
    for (var i = activeCount; i < _pool.Count; i++)
    {
      if (_pool[i] != null && _pool[i].activeSelf)
      {
        var ctrl = _pool[i].GetComponent<RailPylonTowerController>();
        if (ctrl != null)
        {
          ctrl.SetBeamsEnabled(false);
          ctrl.ClearOceanShaftExtensions();
        }
        _pool[i].SetActive(false);
      }
    }
  }
}

public class RailTempPoleHover : MonoBehaviour, Hoverable
{
  public string LineId = string.Empty;

  public string GetHoverText()
  {
    return $"Rail Pylon Tower\nRoute: {LineId}";
  }

  public string GetHoverName()
  {
    return "Rail Pylon Tower";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
}
