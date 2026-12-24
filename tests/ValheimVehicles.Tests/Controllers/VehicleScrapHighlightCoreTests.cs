using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI.State;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
public class VehicleScrapHighlightCoreTests
{
  [TearDown]
  public void TearDown()
  {
    VehicleScrapHighlightController.ClearHighlight();
  }
  [Test]
  public void ComputeBoundingCircle_ReturnsDefaultMinRadius_WhenBoundsNullOrEmpty()
  {
    var fromNull = VehicleScrapHighlightCore.ComputeBoundingCircle(new Vector3(10f, 2f, -5f), null);
    Assert.That(fromNull.LocalCenter, Is.EqualTo(new Vector3(0f, VehicleScrapHighlightCore.DefaultVerticalOffset, 0f)));
    Assert.That(fromNull.Radius, Is.EqualTo(VehicleScrapHighlightCore.DefaultMinRadius));

    var fromEmpty = VehicleScrapHighlightCore.ComputeBoundingCircle(Vector3.zero, new List<Bounds>());
    Assert.That(fromEmpty.LocalCenter, Is.EqualTo(new Vector3(0f, VehicleScrapHighlightCore.DefaultVerticalOffset, 0f)));
    Assert.That(fromEmpty.Radius, Is.EqualTo(VehicleScrapHighlightCore.DefaultMinRadius));
  }

  [Test]
  public void ComputeBoundingCircle_IgnoresNonFiniteAndNegativeExtentBounds()
  {
    var invalidBounds = new List<Bounds>
    {
      new(new Vector3(float.NaN, 0f, 0f), Vector3.one),
      new(new Vector3(0f, float.PositiveInfinity, 0f), Vector3.one),
      new(Vector3.zero, new Vector3(-1f, 1f, 1f)),
      new(Vector3.zero, new Vector3(1f, float.NaN, 1f))
    };

    var circle = VehicleScrapHighlightCore.ComputeBoundingCircle(
      Vector3.zero,
      invalidBounds,
      minRadius: float.NaN,
      padding: float.PositiveInfinity,
      verticalOffset: float.NegativeInfinity);

    Assert.That(circle.Radius, Is.EqualTo(VehicleScrapHighlightCore.DefaultMinRadius));
    Assert.That(circle.LocalCenter, Is.EqualTo(new Vector3(0f, VehicleScrapHighlightCore.DefaultVerticalOffset, 0f)));
  }

  [Test]
  public void ComputeBoundingCircle_CentersOnCombinedFootprintAndWrapsFarthestCorner()
  {
    var anchor = new Vector3(10f, 5f, 20f);
    var bounds = new List<Bounds>
    {
      // X: [10, 14], Y: [4, 8], Z: [20, 22]
      new(new Vector3(12f, 6f, 21f), new Vector3(4f, 4f, 2f)),
      // X: [18, 22], Y: [3, 7], Z: [26, 30]
      new(new Vector3(20f, 5f, 28f), new Vector3(4f, 4f, 4f)),
      // Invalid bounds mixed in should be skipped in both passes
      new(new Vector3(float.NaN, 0f, 0f), Vector3.one),
      new(Vector3.zero, new Vector3(-2f, 1f, 1f))
    };

    var circle = VehicleScrapHighlightCore.ComputeBoundingCircle(anchor, bounds, minRadius: 2f, padding: 1.5f, verticalOffset: 0.25f);

    // Combined X: [10, 22] -> center 16 (local +6)
    // Combined Z: [20, 30] -> center 25 (local +5)
    // Combined Y: [3, 8] -> midpoint 5.5 >= anchor 5 -> local 0.5 + 0.25 = 0.75
    Assert.That(circle.LocalCenter.x, Is.EqualTo(6f).Within(0.001f));
    Assert.That(circle.LocalCenter.y, Is.EqualTo(0.75f).Within(0.001f));
    Assert.That(circle.LocalCenter.z, Is.EqualTo(5f).Within(0.001f));

    // Farthest corner distance from (16, 25): dx = 6, dz = 5 -> sqrt(61) + 1.5
    var expectedRadius = Mathf.Sqrt(61f) + 1.5f;
    Assert.That(circle.Radius, Is.EqualTo(expectedRadius).Within(0.001f));
  }

  [Test]
  public void ComputeBoundingCircle_EnforcesMinRadiusForSmallVehicles()
  {
    var bounds = new List<Bounds>
    {
      new(new Vector3(2f, 1f, 3f), new Vector3(1f, 1f, 1f))
    };

    var circle = VehicleScrapHighlightCore.ComputeBoundingCircle(Vector3.zero, bounds, minRadius: 6f, padding: 1f);

    Assert.That(circle.Radius, Is.EqualTo(6f));
    Assert.That(circle.LocalCenter.x, Is.EqualTo(2f).Within(0.001f));
    Assert.That(circle.LocalCenter.z, Is.EqualTo(3f).Within(0.001f));
  }

  [Test]
  public void BuildCirclePoints_GeneratesHorizontalRingWithValidClamps()
  {
    var center = new Vector3(1f, 2.5f, -3f);
    var points = VehicleScrapHighlightCore.BuildCirclePoints(center, 8f, 32);

    Assert.That(points.Length, Is.EqualTo(32));
    for (var i = 0; i < points.Length; i++)
    {
      Assert.That(points[i].y, Is.EqualTo(center.y).Within(0.0001f));
      var horizontalDistance = Vector2.Distance(
        new Vector2(points[i].x, points[i].z),
        new Vector2(center.x, center.z));
      Assert.That(horizontalDistance, Is.EqualTo(8f).Within(0.001f));
    }

    var clamped = VehicleScrapHighlightCore.BuildCirclePoints(Vector3.zero, float.NaN, 1);
    Assert.That(clamped.Length, Is.EqualTo(3));
    Assert.That(clamped[0].x, Is.EqualTo(VehicleScrapHighlightCore.DefaultMinRadius).Within(0.001f));
  }

  [Test]
  public void ComputeScanOffsetY_OscillatesSmoothlyBetweenMinAndMax()
  {
    // t = 0 -> min
    Assert.That(VehicleScrapHighlightCore.ComputeScanOffsetY(0f, 1f, 5f, 1f), Is.EqualTo(1f).Within(0.001f));
    // t = pi -> max
    Assert.That(VehicleScrapHighlightCore.ComputeScanOffsetY(Mathf.PI, 1f, 5f, 1f), Is.EqualTo(5f).Within(0.001f));
    // t = 2*pi -> back to min
    Assert.That(VehicleScrapHighlightCore.ComputeScanOffsetY(Mathf.PI * 2f, 1f, 5f, 1f), Is.EqualTo(1f).Within(0.001f));
    // Handles NaN/invalid speed
    Assert.That(VehicleScrapHighlightCore.ComputeScanOffsetY(float.NaN, 5f, 1f, -1f), Is.EqualTo(1f).Within(0.001f));
  }

  [Test]
  public void HighlightController_SetAndClearHighlight_CreatesAndDestroysRingAroundVehicle()
  {
    using var harness = new UnityTestHarness();
    harness
      .UseModule(new LineRendererTestModule())
      .RegisterProperty<LineRenderer, bool>("useWorldSpace", false)
      .RegisterProperty<LineRenderer, bool>("loop", false)
      .RegisterProperty<LineRenderer, float>("startWidth", 1f)
      .RegisterProperty<LineRenderer, float>("endWidth", 1f)
      .RegisterProperty<LineRenderer, Color>("startColor", Color.white)
      .RegisterProperty<LineRenderer, Color>("endColor", Color.white)
      .RegisterProperty<LineRenderer, int>("positionCount", 0)
      .RegisterProperty<Renderer, ShadowCastingMode>("shadowCastingMode", ShadowCastingMode.On)
      .RegisterProperty<Renderer, bool>("receiveShadows", true)
      .RegisterProperty<Renderer, Bounds>("bounds", new Bounds(new Vector3(15f, 3f, 25f), new Vector3(6f, 2f, 8f)));

    var vehicleGo = new GameObject("TestVehicle");
    vehicleGo.transform.position = new Vector3(10f, 2f, 20f);
    VehicleManager vehicle;
    var prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = true;
    try
    {
      vehicle = vehicleGo.AddComponent<VehicleManager>();
    }
    finally
    {
      ZNetView.m_forceDisableInit = prevForceDisableInit;
    }

    // Null vehicle clears without throwing
    VehicleScrapHighlightController.SetHighlight(null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot, Is.Null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine, Is.Null);

    // Highlighting a vehicle without PiecesController parents to vehicle.transform
    VehicleScrapHighlightController.SetHighlight(vehicle);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot, Is.Not.Null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot!.name, Is.EqualTo("ValheimVehicles_ScrapHighlight"));
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot.transform.parent, Is.EqualTo(vehicle.transform));
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine, Is.Not.Null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine!.loop, Is.True);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine.useWorldSpace, Is.False);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine.positionCount, Is.EqualTo(VehicleScrapHighlightCore.DefaultSegmentCount));
    Assert.That(LineRendererTestModule.LastPositions, Is.Not.Null);
    Assert.That(LineRendererTestModule.LastPositions!.Length, Is.EqualTo(VehicleScrapHighlightCore.DefaultSegmentCount));

    // Animator Update advances vertical scan height smoothly
    var animator = VehicleScrapHighlightController.ActiveHighlightRoot.GetComponent<VehicleScrapHighlightAnimator>();
    Assert.That(animator, Is.Not.Null);
    var initialLocalY = animator!.transform.localPosition.y;
    harness.StepUpdate(0.75f);
    Assert.That(animator.transform.localPosition.y, Is.GreaterThan(initialLocalY));

    // Highlighting a vehicle with PiecesController parents to PiecesController.transform
    var piecesGo = new GameObject("TestPieces");
    piecesGo.SetActive(false);
    piecesGo.transform.position = new Vector3(15f, 3f, 25f);
    var prevDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;
    string? tempCfgPath = null;
    VehiclePiecesController piecesController;
    try
    {
      if (PropulsionConfig.DefaultPhysicsMode == null)
      {
        tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_scrap_highlight_{Guid.NewGuid():N}.cfg");
        var cfg = new ConfigFile(tempCfgPath, false) { SaveOnConfigSet = false };
        PropulsionConfig.DefaultPhysicsMode = cfg.Bind(
          "Propulsion",
          "DefaultPhysicsMode",
          VehiclePhysicsMode.ForceSyncedRigidbody,
          "Test physics mode");
      }

      piecesController = piecesGo.AddComponent<VehiclePiecesController>();
    }
    finally
    {
      PropulsionConfig.DefaultPhysicsMode = prevDefaultPhysicsMode;
      if (tempCfgPath != null && File.Exists(tempCfgPath))
      {
        try { File.Delete(tempCfgPath); } catch { /* best-effort */ }
      }
    }
    var pieceChild = new GameObject("HullPiece");
    pieceChild.transform.SetParent(piecesGo.transform, false);
    pieceChild.AddComponent<MeshRenderer>();
    pieceChild.AddComponent<LineRenderer>();
    var pieceNv = pieceChild.AddComponent<ZNetView>();
    piecesController.m_pieces = new List<ZNetView> { pieceNv };
    vehicle.PiecesController = piecesController;

    VehicleScrapHighlightController.SetHighlight(vehicle);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot, Is.Not.Null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot!.transform.parent, Is.EqualTo(piecesController.transform));

    // ClearHighlight destroys the indicator and resets references
    VehicleScrapHighlightController.ClearHighlight();
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot, Is.Null);
    Assert.That(VehicleScrapHighlightController.ActiveHighlightLine, Is.Null);
  }

  [Test]
  public void HighlightController_CollectRendererBounds_HandlesNullRoot()
  {
    var bounds = new List<Bounds>();
    var seen = new HashSet<Renderer>();
    VehicleScrapHighlightController.CollectRendererBounds(null, bounds, seen);
    Assert.That(bounds, Is.Empty);
  }

  [Test]
  public void BuilderTabView_ToggleBuildSortField_AlternatesBetweenDateAndName()
  {
    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
      typeof(VehicleStationBuilderTabView).TypeHandle);
    Assert.That(
      VehicleStationBuilderTabView.ToggleBuildSortField(SnapshotSortField.Date),
      Is.EqualTo(SnapshotSortField.Name));
    Assert.That(
      VehicleStationBuilderTabView.ToggleBuildSortField(SnapshotSortField.Name),
      Is.EqualTo(SnapshotSortField.Date));
  }

  private sealed class LineRendererTestModule : IUnityHarnessModule
  {
    public static Vector3[]? LastPositions { get; private set; }

    public void Apply(Harmony harmony, UnityObjectRegistry registry)
    {
      LastPositions = null;
      var setPositions = typeof(LineRenderer).GetMethod(
        nameof(LineRenderer.SetPositions),
        BindingFlags.Public | BindingFlags.Instance,
        null,
        new[] { typeof(Vector3[]) },
        null);
      if (setPositions != null)
      {
        harmony.Patch(
          setPositions,
          prefix: new HarmonyMethod(typeof(LineRendererTestModule), nameof(SetPositionsPrefix)));
      }
    }

    public void Reset()
    {
      LastPositions = null;
    }

    private static bool SetPositionsPrefix(Vector3[] positions)
    {
      LastPositions = positions;
      return false;
    }
  }
}
