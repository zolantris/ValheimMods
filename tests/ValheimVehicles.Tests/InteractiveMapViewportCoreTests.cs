using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.Tests;

[TestFixture]
public class InteractiveMapViewportCoreTests
{
  [Test]
  public void WorldToMapUv_AndMapUvToWorld_RoundTripAndGuardInvalidSpan()
  {
    var worldPos = new Vector3(1200f, 50f, -2400f);
    var uv = InteractiveMapViewportCore.WorldToMapUv(worldPos, 2048, 12f);
    var back = InteractiveMapViewportCore.MapUvToWorld(uv, 2048, 12f);

    Assert.That(back.x, Is.EqualTo(worldPos.x).Within(0.01f));
    Assert.That(back.z, Is.EqualTo(worldPos.z).Within(0.01f));

    Assert.That(InteractiveMapViewportCore.WorldToMapUv(worldPos, 0, 12f), Is.EqualTo(new Vector2(0.5f, 0.5f)));
    Assert.That(InteractiveMapViewportCore.WorldToMapUv(worldPos, 2048, float.NaN), Is.EqualTo(new Vector2(0.5f, 0.5f)));
    Assert.That(InteractiveMapViewportCore.WorldToMapUv(worldPos, 2048, float.PositiveInfinity), Is.EqualTo(new Vector2(0.5f, 0.5f)));

    Assert.That(InteractiveMapViewportCore.MapUvToWorld(uv, 0, 12f), Is.EqualTo(Vector3.zero));
    Assert.That(InteractiveMapViewportCore.MapUvToWorld(uv, 2048, float.NaN), Is.EqualTo(Vector3.zero));
    Assert.That(InteractiveMapViewportCore.MapUvToWorld(uv, 2048, float.PositiveInfinity), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ComputeShaderPixelSize_AndClampZoom_HandleBoundsAndInvalidValues()
  {
    Assert.That(InteractiveMapViewportCore.ClampZoom(float.NaN), Is.EqualTo(InteractiveMapViewportCore.DefaultFallbackZoom));
    Assert.That(InteractiveMapViewportCore.ClampZoom(float.PositiveInfinity), Is.EqualTo(InteractiveMapViewportCore.DefaultFallbackZoom));
    Assert.That(InteractiveMapViewportCore.ClampZoom(-5f), Is.EqualTo(InteractiveMapViewportCore.MinMapZoom));
    Assert.That(InteractiveMapViewportCore.ClampZoom(99f), Is.EqualTo(InteractiveMapViewportCore.MaxMapZoom));

    Assert.That(InteractiveMapViewportCore.ComputeShaderPixelSize(0.25f), Is.EqualTo(800f).Within(0.01f));
  }

  [Test]
  public void ComputeUvRect_PreservesAspectAcrossWideSquareAndTallViewports()
  {
    var wide = InteractiveMapViewportCore.ComputeUvRect(new Vector2(0.2f, 0.8f), InteractiveMapViewportCore.MaxMapZoom, 1600f, 1000f);
    Assert.That(wide.width / wide.height, Is.EqualTo(1.6f).Within(1e-4f));
    Assert.That(wide.center, Is.EqualTo(new Vector2(0.5f, 0.5f)));

    var square = InteractiveMapViewportCore.ComputeUvRect(new Vector2(0.1f, 0.9f), 0.2f, 700f, 700f);
    Assert.That(square.width, Is.EqualTo(0.2f).Within(1e-5f));
    Assert.That(square.height, Is.EqualTo(0.2f).Within(1e-5f));
    Assert.That(square.center.x, Is.EqualTo(0.1f).Within(1e-5f));
    Assert.That(square.center.y, Is.EqualTo(0.9f).Within(1e-5f));

    var tall = InteractiveMapViewportCore.ComputeUvRect(new Vector2(0.9f, 0.1f), InteractiveMapViewportCore.MaxMapZoom, 500f, 1000f);
    Assert.That(tall.width / tall.height, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(tall.center, Is.EqualTo(new Vector2(0.5f, 0.5f)));

    var invalid = InteractiveMapViewportCore.ComputeUvRect(new Vector2(0.5f, 0.5f), 0.2f, 0f, 0f);
    Assert.That(invalid.width, Is.EqualTo(invalid.height).Within(1e-5f));
  }

  [Test]
  public void MapUvToLocalPos_PanCenterUv_AndIsInsideViewport_BehaveDeterministically()
  {
    var uvRect = InteractiveMapViewportCore.ComputeUvRect(new Vector2(0.5f, 0.5f), 0.3f, 1000f, 500f);
    Assert.That(InteractiveMapViewportCore.MapUvToLocalPos(new Vector2(0.5f, 0.5f), uvRect, 1000f, 500f), Is.EqualTo(Vector2.zero));
    Assert.That(InteractiveMapViewportCore.MapUvToLocalPos(new Vector2(0.5f, 0.5f), new Rect(0f, 0f, 0f, 0f), 1000f, 500f), Is.EqualTo(Vector2.zero));

    var panned = InteractiveMapViewportCore.PanCenterUv(new Vector2(0.5f, 0.5f), new Vector2(100f, 50f), uvRect, 1000f, 500f);
    Assert.That(panned.x, Is.LessThan(0.5f));
    Assert.That(panned.y, Is.LessThan(0.5f));
    Assert.That(InteractiveMapViewportCore.PanCenterUv(new Vector2(0.5f, 0.5f), new Vector2(100f, 50f), uvRect, 0f, 500f), Is.EqualTo(new Vector2(0.5f, 0.5f)));

    Assert.That(InteractiveMapViewportCore.IsInsideViewport(new Vector2(510f, 260f), 1000f, 500f, margin: 24f), Is.True);
    Assert.That(InteractiveMapViewportCore.IsInsideViewport(new Vector2(600f, 0f), 1000f, 500f, margin: 24f), Is.False);
  }

  [Test]
  public void ComputeFitView_HandlesEmptySingleMultipleAndInvalidPositions()
  {
    // Empty list falls back to fallbackCenter and defaultZoom
    InteractiveMapViewportCore.ComputeFitView(
      null, 2048, 12f, 800f, 600f,
      new Vector3(1000f, 0f, -1000f),
      defaultZoom: 0.25f, minFitZoom: 0.08f, paddingFactor: 1.35f,
      out var emptyCenter, out var emptyZoom);
    Assert.That(emptyCenter, Is.EqualTo(InteractiveMapViewportCore.WorldToMapUv(new Vector3(1000f, 0f, -1000f), 2048, 12f)));
    Assert.That(emptyZoom, Is.EqualTo(0.25f).Within(1e-4f));

    // Single valid point (ignoring NaN/Infinity entries)
    var singlePoints = new List<Vector3>
    {
      new(float.NaN, 0f, 0f),
      new(0f, 0f, float.PositiveInfinity),
      new(2400f, 0f, 1200f)
    };
    InteractiveMapViewportCore.ComputeFitView(
      singlePoints, 2048, 12f, 800f, 600f,
      Vector3.zero,
      defaultZoom: 0.2f, minFitZoom: 0.08f, paddingFactor: 0.5f,
      out var singleCenter, out var singleZoom);
    Assert.That(singleCenter, Is.EqualTo(InteractiveMapViewportCore.WorldToMapUv(new Vector3(2400f, 0f, 1200f), 2048, 12f)));
    Assert.That(singleZoom, Is.EqualTo(0.2f).Within(1e-4f));

    // Multiple spread-out points (landscape viewport)
    var multiPoints = new List<Vector3>
    {
      new(-4000f, 0f, -2000f),
      new(4000f, 0f, 2000f)
    };
    InteractiveMapViewportCore.ComputeFitView(
      multiPoints, 2048, 12f, 1000f, 500f,
      Vector3.zero,
      defaultZoom: 0.2f, minFitZoom: 0.08f, paddingFactor: 1.35f,
      out var multiCenter, out var multiZoom);
    Assert.That(multiCenter.x, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(multiCenter.y, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(multiZoom, Is.GreaterThanOrEqualTo(0.08f));

    var fitRect = InteractiveMapViewportCore.ComputeUvRect(multiCenter, multiZoom, 1000f, 500f);
    for (var i = 0; i < multiPoints.Count; i++)
    {
      var uv = InteractiveMapViewportCore.WorldToMapUv(multiPoints[i], 2048, 12f);
      var local = InteractiveMapViewportCore.MapUvToLocalPos(uv, fitRect, 1000f, 500f);
      Assert.That(InteractiveMapViewportCore.IsInsideViewport(local, 1000f, 500f, margin: 0f), Is.True);
    }

    // Portrait viewport branch
    InteractiveMapViewportCore.ComputeFitView(
      multiPoints, 2048, 12f, 500f, 1000f,
      Vector3.zero,
      defaultZoom: 0.2f, minFitZoom: 0.08f, paddingFactor: 1.35f,
      out _, out var tallZoom);
    Assert.That(tallZoom, Is.GreaterThan(multiZoom));
  }
}
