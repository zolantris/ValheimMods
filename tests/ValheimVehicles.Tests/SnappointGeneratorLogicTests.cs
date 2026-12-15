#region

using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Helpers;

#endregion

namespace ValheimVehicles.Tests
{
  [TestFixture]
  public class SnappointGeneratorLogicTests
  {
    [Test]
    public void IsNameExcluded_SubstringAndExactMatch_WorksAsExpected()
    {
      var patterns = new[] { "collider", "  ", null, "WaterMask" };

      Assert.That(SnappointGeneratorLogic.IsNameExcluded("Hull_Collider_01", patterns), Is.True);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("watermask", patterns), Is.True);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("Hull_Mesh", patterns), Is.False);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("Hull_Collider_01", patterns, exactMatch: true), Is.False);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("collider", patterns, exactMatch: true), Is.True);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded(null, patterns), Is.False);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("Hull_Mesh", null), Is.False);
      Assert.That(SnappointGeneratorLogic.IsNameExcluded("Hull_Mesh", Array.Empty<string>()), Is.False);
    }

    [Test]
    public void IsSnappointContainerName_MatchesSingularAndPluralCaseInsensitive()
    {
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName("snappoint"), Is.True);
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName("Snappoints"), Is.True);
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName("  SNAPPOINT  "), Is.True);
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName("snappoint_extra"), Is.False);
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName(""), Is.False);
      Assert.That(SnappointGeneratorLogic.IsSnappointContainerName(null), Is.False);
    }

    [Test]
    public void SnapToGrid_RoundsToIncrementAndHandlesInvalidGrid()
    {
      var raw = new Vector3(1.24f, -0.76f, 0.26f);
      Assert.That(SnappointGeneratorLogic.SnapToGrid(raw, 0.5f), Is.EqualTo(new Vector3(1.0f, -1.0f, 0.5f)));
      Assert.That(SnappointGeneratorLogic.SnapToGrid(raw, 0f), Is.EqualTo(raw));
      Assert.That(SnappointGeneratorLogic.SnapToGrid(raw, -1f), Is.EqualTo(raw));
      Assert.That(SnappointGeneratorLogic.SnapToGrid(raw, float.NaN), Is.EqualTo(raw));
      Assert.That(SnappointGeneratorLogic.SnapToGrid(raw, float.PositiveInfinity), Is.EqualTo(raw));
    }

    [Test]
    public void TryComputeBounds_HandlesEmptyAndPopulatedPoints()
    {
      Assert.That(SnappointGeneratorLogic.TryComputeBounds(null, out _), Is.False);
      Assert.That(SnappointGeneratorLogic.TryComputeBounds(Array.Empty<Vector3>(), out _), Is.False);

      var points = new[]
      {
        new Vector3(-1f, 0f, -2f),
        new Vector3(3f, 4f, 2f)
      };
      Assert.That(SnappointGeneratorLogic.TryComputeBounds(points, out var bounds), Is.True);
      Assert.That(bounds.min, Is.EqualTo(new Vector3(-1f, 0f, -2f)));
      Assert.That(bounds.max, Is.EqualTo(new Vector3(3f, 4f, 2f)));
    }

    [Test]
    public void DetectBottomFootprintShape_DistinguishesCircleFromRectangle()
    {
      // Circular cylinder base (radius 2)
      var circlePoints = new List<Vector3>();
      for (var i = 0; i < 24; i++)
      {
        var angle = i * Mathf.PI * 2f / 24f;
        circlePoints.Add(new Vector3(Mathf.Cos(angle) * 2f, 0f, Mathf.Sin(angle) * 2f));
        circlePoints.Add(new Vector3(Mathf.Cos(angle) * 2f, 3f, Mathf.Sin(angle) * 2f));
      }

      Assert.That(SnappointGeneratorLogic.TryComputeBounds(circlePoints, out var circleBounds), Is.True);
      Assert.That(
        SnappointGeneratorLogic.DetectBottomFootprintShape(circlePoints, circleBounds),
        Is.EqualTo(DetectedFootprintShape.Circle)
      );

      // Rectangular box base (4x4)
      var rectPoints = new List<Vector3>
      {
        new(-2f, 0f, -2f), new(2f, 0f, -2f), new(-2f, 0f, 2f), new(2f, 0f, 2f),
        new(0f, 0f, -2f), new(0f, 0f, 2f), new(-2f, 0f, 0f), new(2f, 0f, 0f),
        new(-2f, 3f, -2f), new(2f, 3f, 2f)
      };

      Assert.That(SnappointGeneratorLogic.TryComputeBounds(rectPoints, out var rectBounds), Is.True);
      Assert.That(
        SnappointGeneratorLogic.DetectBottomFootprintShape(rectPoints, rectBounds),
        Is.EqualTo(DetectedFootprintShape.Rectangle)
      );
    }

    [Test]
    public void DetectBottomFootprintShape_EdgeCasesFallbackToRectangle()
    {
      var bounds = new Bounds(Vector3.zero, new Vector3(4f, 2f, 4f));
      Assert.That(SnappointGeneratorLogic.DetectBottomFootprintShape(null, bounds), Is.EqualTo(DetectedFootprintShape.Rectangle));
      Assert.That(SnappointGeneratorLogic.DetectBottomFootprintShape(new[] { Vector3.zero }, bounds), Is.EqualTo(DetectedFootprintShape.Rectangle));

      // Degenerate zero-width bounds
      var flatBounds = new Bounds(Vector3.zero, new Vector3(0f, 2f, 4f));
      var eightPoints = new Vector3[8];
      Assert.That(SnappointGeneratorLogic.DetectBottomFootprintShape(eightPoints, flatBounds), Is.EqualTo(DetectedFootprintShape.Rectangle));

      // Elongated aspect ratio (> 1.35)
      var elongatedBounds = new Bounds(Vector3.zero, new Vector3(10f, 2f, 2f));
      Assert.That(SnappointGeneratorLogic.DetectBottomFootprintShape(eightPoints, elongatedBounds), Is.EqualTo(DetectedFootprintShape.Rectangle));

      // All points near center (no perimeter points)
      Assert.That(SnappointGeneratorLogic.DetectBottomFootprintShape(eightPoints, bounds), Is.EqualTo(DetectedFootprintShape.Rectangle));
    }

    [Test]
    public void GenerateSnappoints_BottomOnly_CreatesSingleBottomCenter()
    {
      var bounds = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(2f, 2f, 2f));
      var specs = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.BottomOnly,
        GridSize = 0.5f
      });

      Assert.That(specs.Count, Is.EqualTo(1));
      Assert.That(specs[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudBottom));
      Assert.That(specs[0].LocalPosition, Is.EqualTo(new Vector3(0f, 0f, 0f)));
    }

    [Test]
    public void GenerateSnappoints_BottomCircle_HasCenterFirstThenCardinals()
    {
      var bounds = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(4f, 2f, 4f));
      var specs = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.BottomCircle,
        GridSize = 0.5f,
        IncludeCenterFirst = true,
        IncludeInnerOuter = true,
        InnerInsetRatio = 0.5f
      });

      Assert.That(specs.Count, Is.EqualTo(7));
      Assert.That(specs[0], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudCenter, new Vector3(0f, 0f, 0f))));
      Assert.That(specs[1], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudFront, new Vector3(0f, 0f, 2f))));
      Assert.That(specs[2], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudBack, new Vector3(0f, 0f, -2f))));
      Assert.That(specs[3], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudLeft, new Vector3(-2f, 0f, 0f))));
      Assert.That(specs[4], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudRight, new Vector3(2f, 0f, 0f))));
      Assert.That(specs[5], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudInner, new Vector3(0f, 0f, 1f))));
      Assert.That(specs[6], Is.EqualTo(new SnappointSpec(SnappointGeneratorLogic.HudOuter, new Vector3(0f, 0f, 2f))));
    }

    [Test]
    public void GenerateSnappoints_BottomRectangle_HasCenterAndFourCorners()
    {
      var bounds = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(4f, 2f, 2f));
      var specs = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.BottomRectangle,
        GridSize = 0.5f,
        IncludeCenterFirst = true,
        IncludeInnerOuter = true
      });

      Assert.That(specs.Count, Is.EqualTo(7));
      Assert.That(specs[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudCenter));
      Assert.That(specs[1].Name, Is.EqualTo(SnappointGeneratorLogic.HudCorner));
      Assert.That(specs[2].Name, Is.EqualTo(SnappointGeneratorLogic.HudCorner));
      Assert.That(specs[3].Name, Is.EqualTo(SnappointGeneratorLogic.HudCorner));
      Assert.That(specs[4].Name, Is.EqualTo(SnappointGeneratorLogic.HudCorner));
      Assert.That(specs[5].Name, Is.EqualTo(SnappointGeneratorLogic.HudInner));
      Assert.That(specs[6].Name, Is.EqualTo(SnappointGeneratorLogic.HudOuter));
    }

    [Test]
    public void GenerateSnappoints_AutoAndTopAndBottomAndFullBox_ProduceExpectedLayouts()
    {
      // Circular points for Auto and TopAndBottomAuto
      var circlePoints = new List<Vector3>();
      for (var i = 0; i < 16; i++)
      {
        var angle = i * Mathf.PI * 2f / 16f;
        circlePoints.Add(new Vector3(Mathf.Cos(angle) * 2f, 0f, Mathf.Sin(angle) * 2f));
        circlePoints.Add(new Vector3(Mathf.Cos(angle) * 2f, 2f, Mathf.Sin(angle) * 2f));
      }

      SnappointGeneratorLogic.TryComputeBounds(circlePoints, out var bounds);

      var autoCircle = SnappointGeneratorLogic.GenerateSnappoints(bounds, null, circlePoints);
      Assert.That(autoCircle.Count, Is.EqualTo(5));
      Assert.That(autoCircle[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudCenter));
      Assert.That(autoCircle[1].Name, Is.EqualTo(SnappointGeneratorLogic.HudFront));

      var topBottomAutoCircle = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.TopAndBottomAuto,
        GridSize = 0.5f
      }, circlePoints);
      Assert.That(topBottomAutoCircle.Count, Is.EqualTo(10));
      Assert.That(topBottomAutoCircle[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudBottom));
      Assert.That(topBottomAutoCircle[5].Name, Is.EqualTo(SnappointGeneratorLogic.HudTop));

      var topBottomAutoRect = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.TopAndBottomAuto,
        GridSize = 0.5f
      }, localMeshPoints: null);
      Assert.That(topBottomAutoRect.Count, Is.EqualTo(10));
      Assert.That(topBottomAutoRect[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudBottom));
      Assert.That(topBottomAutoRect[1].Name, Is.EqualTo(SnappointGeneratorLogic.HudCorner));
      Assert.That(topBottomAutoRect[5].Name, Is.EqualTo(SnappointGeneratorLogic.HudTop));

      var fullBox = SnappointGeneratorLogic.GenerateSnappoints(bounds, new SnappointGenerationOptions
      {
        Mode = SnappointGenerationMode.FullBox,
        GridSize = 0.5f,
        IncludeInnerOuter = true
      });
      Assert.That(fullBox.Count, Is.EqualTo(17));
      Assert.That(fullBox[0].Name, Is.EqualTo(SnappointGeneratorLogic.HudCenter));
    }

    [Test]
    public void ComputeForwardCenterOffset_AlignsMinCornerToOriginInPositiveOctant()
    {
      // Combined bounds extending into -X, -Y, -Z
      var bounds = new Bounds(new Vector3(-1f, 0.5f, -2f), new Vector3(4f, 3f, 6f));
      // min = (-3, -1, -5), max = (1, 2, 1)
      var offset = SnappointGeneratorLogic.ComputeForwardCenterOffset(bounds);
      Assert.That(offset, Is.EqualTo(new Vector3(3f, 1f, 5f)));

      var shiftedMin = bounds.min + offset;
      var shiftedMax = bounds.max + offset;
      Assert.That(shiftedMin, Is.EqualTo(Vector3.zero));
      Assert.That(shiftedMax, Is.EqualTo(new Vector3(4f, 3f, 6f)));

      // Selective axis alignment
      var yOnly = SnappointGeneratorLogic.ComputeForwardCenterOffset(bounds, alignX: false, alignY: true, alignZ: false);
      Assert.That(yOnly, Is.EqualTo(new Vector3(0f, 1f, 0f)));
    }

    [Test]
    public void SnappointSpec_EqualityAndHashCode_WorkCorrectly()
    {
      var a = new SnappointSpec(SnappointGeneratorLogic.HudCenter, Vector3.zero);
      var b = new SnappointSpec(SnappointGeneratorLogic.HudCenter, Vector3.zero);
      var c = new SnappointSpec(null, Vector3.one);

      Assert.That(a.Equals(b), Is.True);
      Assert.That(a.Equals((object)b), Is.True);
      Assert.That(a.Equals((object)"other"), Is.False);
      Assert.That(a.Equals(c), Is.False);
      Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
      Assert.That(c.Name, Is.EqualTo(string.Empty));
    }
  }
}
