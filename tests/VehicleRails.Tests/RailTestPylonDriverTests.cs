using System;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem.Demo;
using Zolantris.ModUtils;

namespace VehicleRails.Tests;

[TestFixture]
[NonParallelizable]
public class RailTestPylonDriverTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private BeamTestHarnessModule _beamExt = null!;

  [SetUp]
  public void SetUp()
  {
    // Initialize NUnity rendering harness BEFORE referencing EitrTransferBeamController shader IDs.
    _unity = new UnityTestHarness();
    _rendering = new UnityRenderingHarnessModule();
    _beamExt = new BeamTestHarnessModule(_rendering);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(_rendering);
    _unity.UseModule(_beamExt);
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
  }

  private static GameObject BuildPylonHierarchy(
    string name = "Pylon",
    bool nestedTurret = false,
    bool includeCoils = true,
    bool includeShaft = true,
    float shaftMeshHeight = 5f,
    float shaftScaleY = 1f,
    bool addShaftCollider = true)
  {
    var root = new GameObject(name);

    Transform turretParent = root.transform;
    if (nestedTurret)
    {
      var housing = new GameObject("housing");
      housing.transform.SetParent(root.transform, false);
      turretParent = housing.transform;
    }

    var turret = new GameObject("turret_pivot");
    turret.transform.SetParent(turretParent, false);

    if (includeCoils)
    {
      AddChild(turret.transform, "coil_entry_left", new Vector3(-0.6f, 4f, -0.5f));
      AddChild(turret.transform, "coil_exit_left", new Vector3(-0.6f, 4f, 0.5f));
      AddChild(turret.transform, "coil_entry_right", new Vector3(0.6f, 4f, -0.5f));
      AddChild(turret.transform, "coil_exit_right", new Vector3(0.6f, 4f, 0.5f));
    }

    if (includeShaft)
    {
      var shaft = new GameObject("pylon_shaft");
      shaft.transform.SetParent(root.transform, false);
      shaft.transform.localScale = new Vector3(1f, shaftScaleY, 1f);
      if (shaftMeshHeight >= 0f)
      {
        var mf = shaft.AddComponent<MeshFilter>();
        var mesh = new Mesh { bounds = new Bounds(Vector3.zero, new Vector3(1f, shaftMeshHeight, 1f)) };
        mf.sharedMesh = mesh;
      }
      if (addShaftCollider)
      {
        shaft.AddComponent<BoxCollider>();
      }
    }

    return root;
  }

  private static Transform AddChild(Transform parent, string name, Vector3 localPos)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    go.transform.localPosition = localPos;
    return go.transform;
  }

  [Test]
  public void EnsureInitialized_CreatesFourBeamRenderers_AndIsIdempotent()
  {
    var root = BuildPylonHierarchy();
    var driver = root.AddComponent<RailTestPylonDriver>();
    var mat = new Material(Shader.Find("Custom/EitrTransferBeam"));

    driver.EnsureInitialized(mat);
    var leftBeam = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var rightBeam = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    var replacementMat = new Material(Shader.Find("Sprites/Default"));
    driver.EnsureInitialized(replacementMat);

    Assert.Multiple(() =>
    {
      Assert.That(driver.BeamMaterial, Is.SameAs(replacementMat));
      Assert.That(leftBeam.enabled, Is.False);
      Assert.That(rightBeam.enabled, Is.False);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
      Assert.That(leftBeam.useWorldSpace, Is.True);
      Assert.That(leftBeam.textureMode, Is.EqualTo(LineTextureMode.Stretch));
      Assert.That(leftBeam.alignment, Is.EqualTo(LineAlignment.View));
      Assert.That(leftBeam.numCornerVertices, Is.EqualTo(2));
      Assert.That(leftBeam.numCapVertices, Is.EqualTo(2));
      Assert.That(leftBeam.startColor, Is.EqualTo(Color.white));
      Assert.That(leftBeam.endColor, Is.EqualTo(Color.white));
      Assert.That(leftBeam.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
      Assert.That(leftBeam.receiveShadows, Is.False);
      Assert.That(leftBeam.sharedMaterial, Is.SameAs(mat));
      // Second call must not duplicate beam child GameObjects
      Assert.That(root.transform.childCount, Is.EqualTo(6)); // turret_pivot, pylon_shaft + 4 beams
    });
  }

  [Test]
  public void EnsureInitialized_ReusesExistingBeamChildAndLineRenderer()
  {
    var root = BuildPylonHierarchy();
    var existingChild = new GameObject("PylonBeam_Left");
    existingChild.transform.SetParent(root.transform, false);
    var existingLr = existingChild.AddComponent<LineRenderer>();

    var driver = root.AddComponent<RailTestPylonDriver>();
    driver.EnsureInitialized();

    Assert.That(root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>(), Is.SameAs(existingLr));
  }

  [Test]
  public void ResolveBeamMaterial_FallsBackToSpritesDefault_AndThrowsWhenBothMissing()
  {
    var root1 = BuildPylonHierarchy("FallbackPylon");
    var fallbackShader = Shader.Find("Sprites/Default");
    _beamExt.ShaderFindOverride = name => name == "Sprites/Default" ? fallbackShader : null;

    var driver1 = root1.AddComponent<RailTestPylonDriver>();
    driver1.EnsureInitialized();
    Assert.That(driver1.BeamMaterial, Is.Not.Null);
    Assert.That(driver1.BeamMaterial!.shader, Is.SameAs(fallbackShader));

    var root2 = BuildPylonHierarchy("MissingShaderPylon");
    _beamExt.ShaderFindOverride = _ => null;
    var driver2 = root2.AddComponent<RailTestPylonDriver>();
    Assert.Throws<InvalidOperationException>(() => driver2.EnsureInitialized());
  }

  [Test]
  public void SetBeamConfig_ClonesSanitizesAndAppliesScaledWidthProfiles()
  {
    var root = BuildPylonHierarchy();
    var driver = root.AddComponent<RailTestPylonDriver>();
    var config = new EitrTransferBeamConfig
    {
      StartWidth = 10f, // clamped to 3.0f
      EndWidth = 1.0f,
      MidWidthMultiplier = 1.0f,
      JitterAmplitude = 0.3f
    };

    driver.SetBeamConfig(config);
    config.StartWidth = 0.1f; // mutate caller's instance

    var leftBeam = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var primaryKeys = _beamExt.GetCurveKeys(leftBeam.widthCurve);
    var secondaryKeys = _beamExt.GetCurveKeys(leftEitr.widthCurve);

    Assert.Multiple(() =>
    {
      Assert.That(driver.BeamConfig.StartWidth, Is.EqualTo(3.0f).Within(0.0001f));
      Assert.That(primaryKeys, Has.Length.EqualTo(3));
      Assert.That(primaryKeys[0].value, Is.EqualTo(3.0f).Within(0.0001f));
      Assert.That(primaryKeys[1].value, Is.EqualTo(2.0f).Within(0.0001f));
      Assert.That(primaryKeys[2].value, Is.EqualTo(1.0f).Within(0.0001f));
      Assert.That(secondaryKeys[0].value, Is.EqualTo(3.0f * 0.65f).Within(0.0001f));
      Assert.That(secondaryKeys[1].value, Is.EqualTo(2.0f * 0.65f).Within(0.0001f));
      Assert.That(secondaryKeys[2].value, Is.EqualTo(1.0f * 0.65f).Within(0.0001f));
    });

    // Null config resets to CreateRailPylonPreset()
    driver.SetBeamConfig(null);
    var preset = EitrTransferBeamConfig.CreateRailPylonPreset();
    Assert.That(driver.BeamConfig.StartWidth, Is.EqualTo(preset.StartWidth).Within(0.0001f));
    Assert.That(driver.BeamConfig.EndWidth, Is.EqualTo(preset.EndWidth).Within(0.0001f));
  }

  [Test]
  public void AimTurret_FindsNestedTurretAndBisectsAngle_AndNoOpsWithoutTurret()
  {
    var root = BuildPylonHierarchy(nestedTurret: true);
    root.transform.position = Vector3.zero;
    var driver = root.AddComponent<RailTestPylonDriver>();

    var prev = new Vector3(0f, 0f, -10f);
    var next = new Vector3(10f, 0f, 0f);
    driver.AimTurret(prev, next);

    var turret = root.transform.Find("housing/turret_pivot")!;
    var expected = RailPylonBeamMath.ComputeBisectedTurretRotation(Vector3.zero, prev, next);
    Assert.That(Quaternion.Angle(turret.rotation, expected), Is.LessThan(0.01f));

    // Pylon without turret_pivot returns cleanly
    var bare = new GameObject("BarePylon");
    var bareDriver = bare.AddComponent<RailTestPylonDriver>();
    Assert.DoesNotThrow(() => bareDriver.AimTurret(prev, next));
  }

  [Test]
  public void GetExitAndEntryAnchors_UsesCoilsWhenPresent_AndFallsBackWhenMissing()
  {
    var rootWithCoils = BuildPylonHierarchy(includeCoils: true);
    rootWithCoils.transform.position = new Vector3(10f, 2f, 5f);
    var d1 = rootWithCoils.AddComponent<RailTestPylonDriver>();
    d1.GetExitAnchors(out var exitL, out var exitR);
    d1.GetEntryAnchors(out var entryL, out var entryR);

    Assert.Multiple(() =>
    {
      Assert.That(exitL, Is.EqualTo(new Vector3(9.4f, 6f, 5.5f)));
      Assert.That(exitR, Is.EqualTo(new Vector3(10.6f, 6f, 5.5f)));
      Assert.That(entryL, Is.EqualTo(new Vector3(9.4f, 6f, 4.5f)));
      Assert.That(entryR, Is.EqualTo(new Vector3(10.6f, 6f, 4.5f)));
    });

    // Without coil transforms, fallback uses turret/transform basis at height 3.8 and half-width 0.45
    var rootNoCoils = BuildPylonHierarchy(includeCoils: false);
    rootNoCoils.transform.position = new Vector3(2f, 1f, 3f);
    var d2 = rootNoCoils.AddComponent<RailTestPylonDriver>();
    d2.GetExitAnchors(out var fbExitL, out var fbExitR);
    d2.GetEntryAnchors(out var fbEntryL, out var fbEntryR);

    Assert.Multiple(() =>
    {
      Assert.That(Vector3.Distance(fbExitL, new Vector3(1.55f, 4.8f, 3f)), Is.LessThan(0.001f));
      Assert.That(Vector3.Distance(fbExitR, new Vector3(2.45f, 4.8f, 3f)), Is.LessThan(0.001f));
      Assert.That(fbEntryL, Is.EqualTo(fbExitL));
      Assert.That(fbEntryR, Is.EqualTo(fbExitR));
    });
  }

  [Test]
  public void SetBeamsEnabled_SafeBeforeInitialization_AndTogglesAllFourBeams()
  {
    var root = BuildPylonHierarchy();
    var driver = root.AddComponent<RailTestPylonDriver>();
    Assert.DoesNotThrow(() => driver.SetBeamsEnabled(true));

    driver.EnsureInitialized();
    driver.SetBeamsEnabled(true);
    Assert.Multiple(() =>
    {
      Assert.That(root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!.enabled, Is.True);
      Assert.That(root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!.enabled, Is.True);
      Assert.That(root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!.enabled, Is.True);
      Assert.That(root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!.enabled, Is.True);
    });

    driver.SetBeamsEnabled(false);
    Assert.Multiple(() =>
    {
      Assert.That(root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!.enabled, Is.False);
      Assert.That(root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!.enabled, Is.False);
      Assert.That(root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!.enabled, Is.False);
      Assert.That(root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!.enabled, Is.False);
    });
  }

  [Test]
  public void UpdateOceanShaftExtensions_SpawnsStripsCollidersReusesAndClears()
  {
    // mesh height 5 * scale 2 = 10 per segment -> towerY=25, groundY=0 => ceil(25/10) = 3 shafts
    var root = BuildPylonHierarchy(shaftMeshHeight: 5f, shaftScaleY: 2f, addShaftCollider: true);
    root.transform.position = new Vector3(0f, 25f, 0f);
    var driver = root.AddComponent<RailTestPylonDriver>();

    driver.UpdateOceanShaftExtensions(groundY: 0f);

    var ext0 = root.transform.Find("pylon_shaft_ext_0")!;
    var ext1 = root.transform.Find("pylon_shaft_ext_1")!;
    var ext2 = root.transform.Find("pylon_shaft_ext_2")!;

    Assert.Multiple(() =>
    {
      Assert.That(ext0.gameObject.activeSelf, Is.True);
      Assert.That(ext1.gameObject.activeSelf, Is.True);
      Assert.That(ext2.gameObject.activeSelf, Is.True);
      Assert.That(ext0.GetComponentsInChildren<Collider>(true), Is.Empty);
      Assert.That(ext0.localPosition.y, Is.EqualTo(-5f).Within(0.001f));
      Assert.That(ext1.localPosition.y, Is.EqualTo(-15f).Within(0.001f));
      Assert.That(ext2.localPosition.y, Is.EqualTo(-25f).Within(0.001f));
      Assert.That(ext0.localScale, Is.EqualTo(new Vector3(1f, 2f, 1f)));
    });

    // Raising seabed to groundY=16 => depth=9 => 1 shaft needed; ext1 & ext2 deactivated and pooled
    driver.UpdateOceanShaftExtensions(groundY: 16f);
    Assert.Multiple(() =>
    {
      Assert.That(ext0.gameObject.activeSelf, Is.True);
      Assert.That(ext1.gameObject.activeSelf, Is.False);
      Assert.That(ext2.gameObject.activeSelf, Is.False);
      Assert.That(_beamExt.InstantiateCount, Is.EqualTo(3));
    });

    driver.ClearOceanShaftExtensions();
    Assert.That(ext0.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void UpdateOceanShaftExtensions_WithoutTemplate_NoOps_AndDegenerateMeshUsesDefaultHeight()
  {
    var noShaftRoot = BuildPylonHierarchy(includeShaft: false);
    noShaftRoot.transform.position = new Vector3(0f, 12f, 0f);
    var noShaftDriver = noShaftRoot.AddComponent<RailTestPylonDriver>();
    noShaftDriver.UpdateOceanShaftExtensions(0f);
    Assert.That(_beamExt.InstantiateCount, Is.Zero);

    // Tiny mesh height (0.05 <= 0.1) falls back to DefaultShaftHeight (4f) -> depth 10 => ceil(10/4)=3
    var badMeshRoot = BuildPylonHierarchy(shaftMeshHeight: 0.05f, shaftScaleY: 1f);
    badMeshRoot.transform.position = new Vector3(0f, 10f, 0f);
    var badMeshDriver = badMeshRoot.AddComponent<RailTestPylonDriver>();
    badMeshDriver.UpdateOceanShaftExtensions(0f);

    Assert.Multiple(() =>
    {
      Assert.That(badMeshRoot.transform.Find("pylon_shaft_ext_0")!.localPosition.y, Is.EqualTo(-2f).Within(0.001f));
      Assert.That(badMeshRoot.transform.Find("pylon_shaft_ext_1")!.localPosition.y, Is.EqualTo(-6f).Within(0.001f));
      Assert.That(badMeshRoot.transform.Find("pylon_shaft_ext_2")!.localPosition.y, Is.EqualTo(-10f).Within(0.001f));
    });
  }

  [Test]
  public void UpdateStaticBeams_HandlesZeroOneAndTwoEffects_WithCorrectShaderProperties()
  {
    var root = BuildPylonHierarchy();
    var driver = root.AddComponent<RailTestPylonDriver>();
    var primary = new Color(0.2f, 0.8f, 1.0f, 0.9f);
    var secondary = new Color(0.3f, 1.0f, 0.4f, 0.7f);
    var target0 = new Vector3(-0.6f, 4f, 20f);
    var target1 = new Vector3(0.6f, 4f, 20f);

    driver.EnsureInitialized();
    var left = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var right = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    // effectCount = 2 -> all 4 enabled, non-crossing endpoints, 14 verts
    driver.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 5, time: 1.5f, phaseSeed: 2f);
    var leftPb = _beamExt.GetAppliedPropertyBlock(left)!;
    var leftEitrPb = _beamExt.GetAppliedPropertyBlock(leftEitr)!;

    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(right.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.True);
      Assert.That(rightEitr.enabled, Is.True);
      Assert.That(left.positionCount, Is.EqualTo(14));
      Assert.That(left.GetPosition(0), Is.EqualTo(new Vector3(-0.6f, 4f, 0.5f)));
      Assert.That(left.GetPosition(13), Is.EqualTo(target0));
      Assert.That(right.GetPosition(0), Is.EqualTo(new Vector3(0.6f, 4f, 0.5f)));
      Assert.That(right.GetPosition(13), Is.EqualTo(target1));
      Assert.That(leftPb.Colors[EitrTransferBeamController.ColorShaderId], Is.EqualTo(primary));
      Assert.That(leftEitrPb.Colors[EitrTransferBeamController.ColorShaderId], Is.EqualTo(secondary));
      Assert.That(leftPb.Vectors[EitrTransferBeamController.MainTexStShaderId].z,
        Is.EqualTo(2f * 0.13f).Within(0.0001f));
    });

    // effectCount = 1 -> only primary beams enabled
    driver.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 1, time: 1.5f, phaseSeed: 2f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(right.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });

    // effectCount = 0 -> all disabled
    driver.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 0, time: 1.5f, phaseSeed: 2f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.False);
      Assert.That(right.enabled, Is.False);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });
  }

  [Test]
  public void UpdateVehicleExpandedBeams_HandlesZeroOneAndTwoEffects_WithPinnedEnds()
  {
    var root = BuildPylonHierarchy();
    var driver = root.AddComponent<RailTestPylonDriver>();
    var primary = new Color(0.1f, 0.7f, 1.0f, 0.85f);
    var secondary = new Color(0.4f, 0.9f, 0.3f, 0.65f);

    // Deliberately pass vehicle sides swapped to verify non-crossing pairing
    var vehRightFront = new Vector3(2f, 3f, 12f);
    var vehRightRear = new Vector3(2f, 3f, 8f);
    var vehLeftFront = new Vector3(-2f, 3f, 12f);
    var vehLeftRear = new Vector3(-2f, 3f, 8f);
    var target0 = new Vector3(-0.6f, 4f, 22f);
    var target1 = new Vector3(0.6f, 4f, 22f);

    driver.EnsureInitialized();
    var left = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var right = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    driver.UpdateVehicleExpandedBeams(
      vehRightFront, vehRightRear,
      vehLeftFront, vehLeftRear,
      target0, target1,
      primary, secondary,
      effectCount: 2,
      time: 2.0f,
      phaseSeed: 3f);

    var leftPb = _beamExt.GetAppliedPropertyBlock(left)!;
    var expectedLeftLen =
      Vector3.Distance(new Vector3(-0.6f, 4f, 0.5f), vehLeftRear) +
      Vector3.Distance(vehLeftRear, vehLeftFront) +
      Vector3.Distance(vehLeftFront, target0);

    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(right.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.True);
      Assert.That(rightEitr.enabled, Is.True);
      Assert.That(left.positionCount, Is.EqualTo(24));
      Assert.That(left.GetPosition(0), Is.EqualTo(new Vector3(-0.6f, 4f, 0.5f)));
      Assert.That(left.GetPosition(23), Is.EqualTo(target0));
      Assert.That(right.GetPosition(0), Is.EqualTo(new Vector3(0.6f, 4f, 0.5f)));
      Assert.That(right.GetPosition(23), Is.EqualTo(target1));
      Assert.That(leftPb.Vectors[EitrTransferBeamController.MainTexStShaderId].x,
        Is.EqualTo(Mathf.Max(0.5f, expectedLeftLen * driver.BeamConfig.TextureTilingPerMeter)).Within(0.001f));
    });

    // effectCount = 1 disables secondary beams
    driver.UpdateVehicleExpandedBeams(
      vehRightFront, vehRightRear,
      vehLeftFront, vehLeftRear,
      target0, target1,
      primary, secondary,
      effectCount: 1,
      time: 2.0f,
      phaseSeed: 3f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });

    // effectCount = 0 disables all beams
    driver.UpdateVehicleExpandedBeams(
      vehRightFront, vehRightRear,
      vehLeftFront, vehLeftRear,
      target0, target1,
      primary, secondary,
      effectCount: 0,
      time: 2.0f,
      phaseSeed: 3f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.False);
      Assert.That(right.enabled, Is.False);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });
  }
}
