using System;
using System.Reflection;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace VehicleRails.Tests;

[TestFixture]
[NonParallelizable]
public class RailPylonTowerControllerTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private BeamTestHarnessModule _beamExt = null!;

  private Shader? _prevCustomPieceShader;
  private Material? _prevEitrBeamMaterial;
  private Material? _prevSharedBeamMaterial;
  private FieldInfo? _sharedBeamMaterialField;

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

    _sharedBeamMaterialField = typeof(RailPylonTowerController).GetField(
      "_sharedBeamMaterial",
      BindingFlags.Static | BindingFlags.NonPublic);

    _prevCustomPieceShader = LoadValheimAssets.CustomPieceShader;
    _prevEitrBeamMaterial = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    _prevSharedBeamMaterial = (Material?)_sharedBeamMaterialField?.GetValue(null);

    LoadValheimAssets.CustomPieceShader = null!;
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = null;
    _sharedBeamMaterialField?.SetValue(null, null);
  }

  [TearDown]
  public void TearDown()
  {
    LoadValheimAssets.CustomPieceShader = _prevCustomPieceShader!;
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = _prevEitrBeamMaterial;
    _sharedBeamMaterialField?.SetValue(null, _prevSharedBeamMaterial);
    _unity.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  private static GameObject BuildPylonHierarchy(
    string name = "PylonTower",
    bool nestedTurret = false,
    bool includeCoils = true,
    bool includeShaft = true,
    float shaftMeshHeight = 4f,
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
  public void Awake_InitializesBeamRenderersAndUsesAssetMaterialWhenAvailable()
  {
    var assetMat = new Material(Shader.Find("Custom/EitrTransferBeam"))
    {
      renderQueue = EitrTransferBeamController.BeamRenderQueue
    };
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = assetMat;

    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    typeof(RailPylonTowerController)
      .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(controller, null);

    var leftBeam = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var rightBeam = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    // Calling EnsureInitialized again is a no-op
    controller.EnsureInitialized();

    Assert.Multiple(() =>
    {
      Assert.That(leftBeam.sharedMaterial, Is.SameAs(assetMat));
      Assert.That(leftBeam.sharedMaterial.renderQueue, Is.EqualTo(3001));
      Assert.That(leftBeam.sortingOrder, Is.EqualTo(EitrTransferBeamController.BeamSortingOrder));
      Assert.That(rightBeam.sharedMaterial, Is.SameAs(assetMat));
      Assert.That(leftEitr.sharedMaterial, Is.SameAs(assetMat));
      Assert.That(rightEitr.sharedMaterial, Is.SameAs(assetMat));
      Assert.That(leftBeam.enabled, Is.False);
      Assert.That(leftBeam.useWorldSpace, Is.True);
      Assert.That(leftBeam.textureMode, Is.EqualTo(LineTextureMode.Stretch));
      Assert.That(leftBeam.alignment, Is.EqualTo(LineAlignment.View));
      Assert.That(leftBeam.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
      Assert.That(leftBeam.receiveShadows, Is.False);
      Assert.That(leftBeam.startColor, Is.EqualTo(Color.white));
      Assert.That(leftBeam.endColor, Is.EqualTo(Color.white));
      Assert.That(root.transform.childCount, Is.EqualTo(6));
    });
  }

  [Test]
  public void EnsureInitialized_ReusesExistingBeamChild_AndFallsBackToSpritesDefaultShader()
  {
    var fallbackShader = Shader.Find("Sprites/Default");
    _beamExt.ShaderFindOverride = name => name == "Sprites/Default" ? fallbackShader : null;

    var root = BuildPylonHierarchy();
    var existingChild = new GameObject("PylonBeam_Right");
    existingChild.transform.SetParent(root.transform, false);
    var existingLr = existingChild.AddComponent<LineRenderer>();

    var controller = root.AddComponent<RailPylonTowerController>();
    controller.EnsureInitialized();

    Assert.Multiple(() =>
    {
      Assert.That(root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>(), Is.SameAs(existingLr));
      Assert.That(existingLr.sharedMaterial, Is.Not.Null);
      Assert.That(existingLr.sharedMaterial!.shader, Is.SameAs(fallbackShader));
      Assert.That(existingLr.sharedMaterial.renderQueue, Is.EqualTo(3001));
      Assert.That(existingLr.sortingOrder, Is.EqualTo(EitrTransferBeamController.BeamSortingOrder));
    });
  }

  [Test]
  public void EnsureInitialized_ClonesStaleRenderQueueAssetMaterialToDefaultAndUpdatesLive()
  {
    var staleMat = new Material(Shader.Find("Custom/EitrTransferBeam"))
    {
      renderQueue = 3500
    };
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = staleMat;

    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    controller.EnsureInitialized();

    var leftBeam = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    Assert.Multiple(() =>
    {
      Assert.That(leftBeam.sharedMaterial, Is.Not.Null);
      Assert.That(leftBeam.sharedMaterial, Is.Not.SameAs(staleMat));
      Assert.That(leftBeam.sharedMaterial!.renderQueue, Is.EqualTo(3001));
      Assert.That(leftBeam.sortingOrder, Is.EqualTo(EitrTransferBeamController.BeamSortingOrder));
    });

    // Live runtime queue update propagates immediately to cached pylon beam material
    EitrTransferBeamController.SetRuntimeBeamRenderQueue(3001);
    Assert.That(leftBeam.sharedMaterial!.renderQueue, Is.EqualTo(3001));
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
    Assert.That(leftBeam.sharedMaterial!.renderQueue, Is.EqualTo(3001));
  }

  [Test]
  public void FixUnsupportedShaders_ReplacesNullAndUnsupportedShaders_AndSkipsValidAndLineRenderers()
  {
    var fallbackShader = Shader.Find("Custom/Piece");
    LoadValheimAssets.CustomPieceShader = fallbackShader;

    var validShader = Shader.Find("Standard");
    var unsupportedShader = Shader.Find("Some/Unsupported");
    _beamExt.SetShaderSupported(unsupportedShader, false);
    var errorShader = Shader.Find("Hidden/InternalErrorShader");
    var urpShader = Shader.Find("Universal Render Pipeline/Lit");

    var validMat = new Material(validShader);
    var unsupportedMat = new Material(unsupportedShader);
    var errorMat = new Material(errorShader);
    var urpMat = new Material(urpShader);
    var nullShaderMat = new Material((Shader)null!);

    var root = BuildPylonHierarchy();
    var meshGo = new GameObject("mesh_with_mixed_mats");
    meshGo.transform.SetParent(root.transform, false);
    var mr = meshGo.AddComponent<MeshRenderer>();
    mr.sharedMaterials = new Material[] { null!, validMat, unsupportedMat, errorMat, urpMat, nullShaderMat };

    var emptyMeshGo = new GameObject("mesh_empty_mats");
    emptyMeshGo.transform.SetParent(root.transform, false);
    var emptyMr = emptyMeshGo.AddComponent<MeshRenderer>();
    emptyMr.sharedMaterials = Array.Empty<Material>();

    var cleanMeshGo = new GameObject("mesh_valid_only");
    cleanMeshGo.transform.SetParent(root.transform, false);
    var cleanMr = cleanMeshGo.AddComponent<MeshRenderer>();
    cleanMr.sharedMaterials = new[] { validMat };

    var controller = root.AddComponent<RailPylonTowerController>();
    controller.EnsureInitialized();

    var fixedMats = mr.sharedMaterials;
    Assert.Multiple(() =>
    {
      Assert.That(fixedMats[0].shader, Is.SameAs(fallbackShader));
      Assert.That(fixedMats[1], Is.SameAs(validMat));
      Assert.That(fixedMats[2].shader, Is.SameAs(fallbackShader));
      Assert.That(fixedMats[3].shader, Is.SameAs(fallbackShader));
      Assert.That(fixedMats[4].shader, Is.SameAs(fallbackShader));
      Assert.That(fixedMats[5].shader, Is.SameAs(fallbackShader));
      Assert.That(cleanMr.sharedMaterials[0], Is.SameAs(validMat));
      Assert.That(emptyMr.sharedMaterials, Is.Empty);
    });
  }

  [Test]
  public void FixUnsupportedShaders_UsesShaderFindFallback_AndNoOpsWhenNoFallbackExists()
  {
    var fallbackShader = Shader.Find("Custom/Piece");
    var urpShader = Shader.Find("Universal Render Pipeline/Simple Lit");
    var urpMat = new Material(urpShader);

    var root1 = BuildPylonHierarchy("FallbackFromShaderFind");
    var mr1 = root1.AddComponent<MeshRenderer>();
    mr1.sharedMaterials = new[] { urpMat };
    var c1 = root1.AddComponent<RailPylonTowerController>();
    c1.EnsureInitialized();
    Assert.That(mr1.sharedMaterials[0].shader, Is.SameAs(fallbackShader));

    // When both LoadValheimAssets.CustomPieceShader and Shader.Find("Custom/Piece") are null, leave untouched
    var beamShader = Shader.Find("Sprites/Default");
    _beamExt.ShaderFindOverride = name => name == "Custom/Piece" ? null : beamShader;

    var root2 = BuildPylonHierarchy("NoFallbackShader");
    var mr2 = root2.AddComponent<MeshRenderer>();
    mr2.sharedMaterials = new[] { urpMat };
    var c2 = root2.AddComponent<RailPylonTowerController>();
    c2.EnsureInitialized();
    Assert.That(mr2.sharedMaterials[0], Is.SameAs(urpMat));
  }

  [Test]
  public void SetBeamConfig_WorksBeforeAndAfterInitialize_ClonesAndAppliesScaledWidths()
  {
    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    var config = new EitrTransferBeamConfig
    {
      StartWidth = 10f, // clamped to 3.0f
      EndWidth = 1.0f,
      MidWidthMultiplier = 1.0f,
      TextureTilingPerMeter = 0.8f
    };

    // Calling before EnsureInitialized stores cloned config safely
    controller.SetBeamConfig(config);
    config.StartWidth = 0.2f;

    Assert.That(controller.BeamConfig.StartWidth, Is.EqualTo(3.0f).Within(0.0001f));

    controller.EnsureInitialized();
    var left = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var primaryKeys = _beamExt.GetCurveKeys(left.widthCurve);
    var secondaryKeys = _beamExt.GetCurveKeys(leftEitr.widthCurve);

    Assert.Multiple(() =>
    {
      Assert.That(primaryKeys, Has.Length.EqualTo(3));
      Assert.That(primaryKeys[0].value, Is.EqualTo(3.0f).Within(0.0001f));
      Assert.That(primaryKeys[1].value, Is.EqualTo(2.0f).Within(0.0001f));
      Assert.That(primaryKeys[2].value, Is.EqualTo(1.0f).Within(0.0001f));
      Assert.That(secondaryKeys[0].value, Is.EqualTo(3.0f * 0.65f).Within(0.0001f));
    });

    // Null config resets to rail pylon preset
    controller.SetBeamConfig(null);
    var preset = EitrTransferBeamConfig.CreateRailPylonPreset();
    Assert.That(controller.BeamConfig.StartWidth, Is.EqualTo(preset.StartWidth).Within(0.0001f));
  }

  [Test]
  public void AimTurret_AndAnchors_HandlePresentAndMissingHierarchy()
  {
    var root = BuildPylonHierarchy(nestedTurret: true, includeCoils: true);
    root.transform.position = new Vector3(1f, 2f, 3f);
    var controller = root.AddComponent<RailPylonTowerController>();

    var prev = new Vector3(-9f, 2f, 3f);
    var next = new Vector3(1f, 2f, 13f);
    controller.AimTurret(prev, next);

    var turret = root.transform.Find("housing/turret_pivot")!;
    var expected = RailPylonBeamMath.ComputeBisectedTurretRotation(root.transform.position, prev, next);
    controller.GetExitAnchors(out var exitL, out var exitR);
    controller.GetEntryAnchors(out var entryL, out var entryR);

    Assert.Multiple(() =>
    {
      Assert.That(Quaternion.Angle(turret.rotation, expected), Is.LessThan(0.01f));
      Assert.That(exitL != exitR, Is.True);
      Assert.That(entryL != entryR, Is.True);
      Assert.That(exitL != entryL, Is.True);
    });

    // Bare tower without turret or coils uses fallback anchors
    var bare = new GameObject("BareTower");
    bare.transform.position = new Vector3(4f, 0f, 6f);
    var bareController = bare.AddComponent<RailPylonTowerController>();
    Assert.DoesNotThrow(() => bareController.AimTurret(prev, next));
    bareController.GetExitAnchors(out var fbExitL, out var fbExitR);
    bareController.GetEntryAnchors(out var fbEntryL, out var fbEntryR);

    Assert.Multiple(() =>
    {
      Assert.That(Vector3.Distance(fbExitL, new Vector3(3.55f, 3.8f, 6f)), Is.LessThan(0.001f));
      Assert.That(Vector3.Distance(fbExitR, new Vector3(4.45f, 3.8f, 6f)), Is.LessThan(0.001f));
      Assert.That(fbEntryL, Is.EqualTo(fbExitL));
      Assert.That(fbEntryR, Is.EqualTo(fbExitR));
    });
  }

  [Test]
  public void SetBeamsEnabled_SafeBeforeInit_AndTogglesAllFourBeams()
  {
    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    Assert.DoesNotThrow(() => controller.SetBeamsEnabled(true));

    controller.EnsureInitialized();
    controller.SetBeamsEnabled(true);
    Assert.That(root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!.enabled, Is.True);
    Assert.That(root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!.enabled, Is.True);

    controller.SetBeamsEnabled(false);
    Assert.That(root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!.enabled, Is.False);
    Assert.That(root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!.enabled, Is.False);
  }

  [Test]
  public void UpdateOceanShaftExtensions_SpawnsStripsCollidersReusesAndClears()
  {
    var root = BuildPylonHierarchy(shaftMeshHeight: 6f, shaftScaleY: 1f, addShaftCollider: true);
    root.transform.position = new Vector3(0f, 15f, 0f);
    var controller = root.AddComponent<RailPylonTowerController>();

    // depth = 15 / 6 -> 3 shafts
    controller.UpdateOceanShaftExtensions(groundY: 0f);
    var ext0 = root.transform.Find("pylon_shaft_ext_0")!;
    var ext1 = root.transform.Find("pylon_shaft_ext_1")!;
    var ext2 = root.transform.Find("pylon_shaft_ext_2")!;

    Assert.Multiple(() =>
    {
      Assert.That(ext0.gameObject.activeSelf, Is.True);
      Assert.That(ext1.gameObject.activeSelf, Is.True);
      Assert.That(ext2.gameObject.activeSelf, Is.True);
      Assert.That(ext0.GetComponentsInChildren<Collider>(true), Is.Empty);
      Assert.That(ext0.localPosition.y, Is.EqualTo(-3f).Within(0.001f));
      Assert.That(ext1.localPosition.y, Is.EqualTo(-9f).Within(0.001f));
      Assert.That(ext2.localPosition.y, Is.EqualTo(-15f).Within(0.001f));
    });

    // Reduce depth to 5 -> only 1 shaft active, rest pooled
    controller.UpdateOceanShaftExtensions(groundY: 10f);
    Assert.Multiple(() =>
    {
      Assert.That(ext0.gameObject.activeSelf, Is.True);
      Assert.That(ext1.gameObject.activeSelf, Is.False);
      Assert.That(ext2.gameObject.activeSelf, Is.False);
      Assert.That(_beamExt.InstantiateCount, Is.EqualTo(3));
    });

    controller.ClearOceanShaftExtensions();
    Assert.That(ext0.gameObject.activeSelf, Is.False);

    // Without shaft template, clears cleanly without spawning
    var noShaftRoot = BuildPylonHierarchy(includeShaft: false);
    noShaftRoot.transform.position = new Vector3(0f, 20f, 0f);
    var noShaftController = noShaftRoot.AddComponent<RailPylonTowerController>();
    noShaftController.UpdateOceanShaftExtensions(0f);
    Assert.That(_beamExt.InstantiateCount, Is.EqualTo(3));

    // Degenerate shaft mesh (height <= 0.1f) falls back to DefaultShaftHeight (4f): depth 10 -> 3 shafts
    var tinyShaftRoot = BuildPylonHierarchy(name: "TinyShaftTower", shaftMeshHeight: 0.05f, shaftScaleY: 1f);
    tinyShaftRoot.transform.position = new Vector3(0f, 10f, 0f);
    var tinyShaftController = tinyShaftRoot.AddComponent<RailPylonTowerController>();
    tinyShaftController.UpdateOceanShaftExtensions(0f);
    Assert.Multiple(() =>
    {
      Assert.That(tinyShaftRoot.transform.Find("pylon_shaft_ext_0")!.localPosition.y, Is.EqualTo(-2f).Within(0.001f));
      Assert.That(tinyShaftRoot.transform.Find("pylon_shaft_ext_1")!.localPosition.y, Is.EqualTo(-6f).Within(0.001f));
      Assert.That(tinyShaftRoot.transform.Find("pylon_shaft_ext_2")!.localPosition.y, Is.EqualTo(-10f).Within(0.001f));
    });
  }

  [Test]
  public void UpdateStaticBeams_CoversHighDetailLowDetailAndEffectCounts()
  {
    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    var primary = new Color(0.2f, 0.9f, 1.0f, 0.8f);
    var secondary = new Color(0.3f, 0.9f, 0.4f, 0.7f);
    var target0 = new Vector3(-0.6f, 4f, 25f);
    var target1 = new Vector3(0.6f, 4f, 25f);

    controller.EnsureInitialized();
    var left = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var right = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    // highDetail = true, effectCount = 2 -> 14 vertices on all 4 beams
    controller.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 2, time: 1.0f, highDetail: true, phaseSeed: 4f);
    var pb = _beamExt.GetAppliedPropertyBlock(left)!;
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(right.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.True);
      Assert.That(rightEitr.enabled, Is.True);
      Assert.That(left.positionCount, Is.EqualTo(14));
      Assert.That(left.GetPosition(0), Is.EqualTo(new Vector3(-0.6f, 4f, 0.5f)));
      Assert.That(left.GetPosition(13), Is.EqualTo(target0));
      Assert.That(pb.Colors[EitrTransferBeamController.ColorShaderId], Is.EqualTo(primary));
      Assert.That(pb.Vectors[EitrTransferBeamController.MainTexStShaderId].z,
        Is.EqualTo(4f * 0.13f).Within(0.0001f));
    });

    // highDetail = false, effectCount = 1 -> 2 vertices on primary beams, secondary disabled
    controller.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 1, time: 1.0f, highDetail: false, phaseSeed: 4f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(left.positionCount, Is.EqualTo(2));
      Assert.That(right.enabled, Is.True);
      Assert.That(right.positionCount, Is.EqualTo(2));
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });

    // effectCount = 0 -> all disabled
    controller.UpdateStaticBeams(target0, target1, primary, secondary, effectCount: 0, time: 1.0f, highDetail: false, phaseSeed: 4f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.False);
      Assert.That(right.enabled, Is.False);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });
  }

  [Test]
  public void UpdateVehicleExpandedBeams_CoversZeroOneAndTwoEffects_WithPinnedEnds()
  {
    var root = BuildPylonHierarchy();
    var controller = root.AddComponent<RailPylonTowerController>();
    var primary = new Color(0.25f, 0.85f, 0.95f, 0.9f);
    var secondary = new Color(0.35f, 1.0f, 0.45f, 0.7f);

    var vehSide0A = new Vector3(-2f, 3f, 8f);
    var vehSide0B = new Vector3(-2f, 3f, 14f);
    var vehSide1A = new Vector3(2f, 3f, 8f);
    var vehSide1B = new Vector3(2f, 3f, 14f);
    var target0 = new Vector3(-0.6f, 4f, 24f);
    var target1 = new Vector3(0.6f, 4f, 24f);

    controller.EnsureInitialized();
    var left = root.transform.Find("PylonBeam_Left")!.GetComponent<LineRenderer>()!;
    var right = root.transform.Find("PylonBeam_Right")!.GetComponent<LineRenderer>()!;
    var leftEitr = root.transform.Find("PylonBeam_LeftEitr")!.GetComponent<LineRenderer>()!;
    var rightEitr = root.transform.Find("PylonBeam_RightEitr")!.GetComponent<LineRenderer>()!;

    controller.UpdateVehicleExpandedBeams(
      vehSide0A, vehSide0B,
      vehSide1A, vehSide1B,
      target0, target1,
      primary, secondary,
      effectCount: 2,
      time: 3.0f,
      phaseSeed: 1.5f);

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
    });

    // effectCount = 1 disables secondary beams
    controller.UpdateVehicleExpandedBeams(
      vehSide0A, vehSide0B,
      vehSide1A, vehSide1B,
      target0, target1,
      primary, secondary,
      effectCount: 1,
      time: 3.0f,
      phaseSeed: 1.5f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.True);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });

    // effectCount = 0 disables all beams
    controller.UpdateVehicleExpandedBeams(
      vehSide0A, vehSide0B,
      vehSide1A, vehSide1B,
      target0, target1,
      primary, secondary,
      effectCount: 0,
      time: 3.0f,
      phaseSeed: 1.5f);
    Assert.Multiple(() =>
    {
      Assert.That(left.enabled, Is.False);
      Assert.That(right.enabled, Is.False);
      Assert.That(leftEitr.enabled, Is.False);
      Assert.That(rightEitr.enabled, Is.False);
    });
  }
}
