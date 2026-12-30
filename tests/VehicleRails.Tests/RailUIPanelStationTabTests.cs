using System;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailUIPanelStationTabTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony($"com.valheimvehicles.tests.railuipanel.tabs.{Guid.NewGuid():N}");
    var guiManagerGetInstance = AccessTools.PropertyGetter(typeof(GUIManager), nameof(GUIManager.Instance));
    if (guiManagerGetInstance != null)
    {
      _harmony.Patch(guiManagerGetInstance,
        prefix: new HarmonyMethod(typeof(RailUIPanelStationTabTests), nameof(ReturnNullGuiManager)));
    }

    RailUIPanel.LastSelectedStationTab = RailUIPanel.StationTab.Overview;
  }

  [TearDown]
  public void TearDown()
  {
    RailUIPanel.LastSelectedStationTab = RailUIPanel.StationTab.Overview;
    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private static bool ReturnNullGuiManager(ref GUIManager? __result)
  {
    __result = null;
    return false;
  }

  [Test]
  public void OpenForStation_DefaultsToOverview_WhenNoTabPreviouslySelected()
  {
    var panel = new GameObject("RailUIPanel").AddComponent<RailUIPanel>();

    panel.OpenForStation("station-1");

    Assert.That(panel.ActiveStationTab, Is.EqualTo(RailUIPanel.StationTab.Overview));
  }

  [Test]
  public void OpenForStation_RestoresLastSelectedTab_AfterReopening()
  {
    var panel = new GameObject("RailUIPanel").AddComponent<RailUIPanel>();

    panel.OpenForStation("station-1");
    panel.SwitchStationTab(RailUIPanel.StationTab.Builder);
    Assert.That(panel.ActiveStationTab, Is.EqualTo(RailUIPanel.StationTab.Builder));
    Assert.That(RailUIPanel.LastSelectedStationTab, Is.EqualTo(RailUIPanel.StationTab.Builder));

    panel.Close();
    panel.OpenForStation("station-2");

    Assert.That(panel.ActiveStationTab, Is.EqualTo(RailUIPanel.StationTab.Builder));
  }

  [Test]
  public void OpenForStation_RestoresLastSelectedTab_AcrossPanelInstances_AndNullStationId()
  {
    var firstPanel = new GameObject("RailUIPanel_First").AddComponent<RailUIPanel>();
    firstPanel.OpenForStation("station-a");
    firstPanel.SwitchStationTab(RailUIPanel.StationTab.Schedules);

    var secondPanel = new GameObject("RailUIPanel_Second").AddComponent<RailUIPanel>();
    secondPanel.OpenForStation(null!);

    Assert.That(secondPanel.ActiveStationTab, Is.EqualTo(RailUIPanel.StationTab.Schedules));
  }

  [Test]
  public void OpenForStation_LoadsExistingStationData_AndPreservesLastSelectedTab()
  {
    var controller = RailNetworkController.EnsureInstance()!;
    Assert.That(controller, Is.Not.Null);
    Assert.That(controller.Simulation.Graph.AddOrUpdateStation(new VehicleStationData
    {
      StationId = "st-hub",
      Name = "Central Hub",
      Position = new Vector3(10f, 0f, 20f),
      DockOffset = new Vector3(1f, 2f, 3f)
    }, out _), Is.True);

    try
    {
      var panel = new GameObject("RailUIPanel").AddComponent<RailUIPanel>();
      panel.SetActiveStationTab(RailUIPanel.StationTab.Map);

      panel.OpenForStation("st-hub");

      Assert.That(panel.ActiveStationTab, Is.EqualTo(RailUIPanel.StationTab.Map));
    }
    finally
    {
      controller.Simulation.Graph.RemoveStation("st-hub");
    }
  }

  [Test]
  public void BuildNonRailStationVehicleCandidates_HandlesNull_ActiveStation_AndFallbackPosition()
  {
    Assert.That(RailUIPanel.BuildNonRailStationVehicleCandidates(null), Is.Empty);

    var stationData = new VehicleStationData
    {
      StationId = "st-nonrail-test",
      Name = "Harbor",
      Position = new Vector3(10f, 0f, 10f),
      DockOffset = new Vector3(0f, 0f, 5f)
    };

    // Fallback when station is not in ActiveById
    var fallback = RailUIPanel.BuildNonRailStationVehicleCandidates(stationData);
    Assert.That(fallback, Is.Not.Null);

    // Active station path when registered in VehicleStationComponent.ActiveById
    var stationGo = new GameObject("HarborStation");
    var stationComp = stationGo.AddComponent<VehicleStationComponent>();
    VehicleStationComponent.ActiveById["st-nonrail-test"] = stationComp;
    try
    {
      var active = RailUIPanel.BuildNonRailStationVehicleCandidates(stationData);
      Assert.That(active, Is.Not.Null);
    }
    finally
    {
      VehicleStationComponent.ActiveById.Remove("st-nonrail-test");
    }
  }
}
