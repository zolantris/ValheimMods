using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MagicaCloth2;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class SailComponentMeshTests
{
  private SailComponentTestHost _host = null!;

  [SetUp]
  public void SetUp()
  {
    _host = new SailComponentTestHost();
    _host.SeedAllVanillaShipPrefabs();
  }

  [TearDown]
  public void TearDown()
  {
    _host.Dispose();
  }

  [Test]
  public void TryValidateSailGeometry_AcceptsValidTriangleAndQuad_RegardlessOfOrder()
  {
    var reversedQuad = new List<Vector3>(SailComponentTestHost.QuadCorners);
    reversedQuad.Reverse();

    Assert.Multiple(() =>
    {
      Assert.That(SailComponent.TryValidateSailGeometry(SailComponentTestHost.TriangleCorners, out var r1), Is.True);
      Assert.That(r1, Is.Empty);
      Assert.That(SailComponent.TryValidateSailGeometry(SailComponentTestHost.QuadCorners, out var r2), Is.True);
      Assert.That(r2, Is.Empty);
      Assert.That(SailComponent.TryValidateSailGeometry(reversedQuad, out var r3), Is.True);
      Assert.That(r3, Is.Empty);
    });
  }

  [Test]
  public void TryValidateSailGeometry_RejectsDegenerateAndInvalidCornerSets()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SailComponent.TryValidateSailGeometry(null!, out var rNull), Is.False);
      Assert.That(rNull, Does.Contain("got 0"));

      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, Vector3.right }, out var r2), Is.False);
      Assert.That(r2, Does.Contain("got 2"));

      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.left, Vector3.forward }, out var r5), Is.False);
      Assert.That(r5, Does.Contain("got 5"));

      Assert.That(SailComponent.TryValidateSailGeometry(new[] { new Vector3(float.NaN, 0f, 0f), Vector3.right, Vector3.up }, out var rNan), Is.False);
      Assert.That(rNan, Does.Contain("NaN or infinity"));

      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, new Vector3(float.PositiveInfinity, 0f, 0f), Vector3.up }, out var rInf), Is.False);
      Assert.That(rInf, Does.Contain("NaN or infinity"));

      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, new Vector3(0.05f, 0f, 0f), Vector3.up }, out var rClose), Is.False);
      Assert.That(rClose, Does.Contain("apart"));

      // Pairwise distances >= 0.20m but max span < 0.50m
      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, new Vector3(0.3f, 0f, 0f), new Vector3(0.15f, 0.25f, 0f) }, out var rSpan), Is.False);
      Assert.That(rSpan, Does.Contain("span"));

      // Span >= 0.50m, all corners spaced >= 0.20m, area >= 0.05m^2? Use tiny altitude so area < 0.05
      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, new Vector3(0.6f, 0f, 0f), new Vector3(0.3f, 0.05f, 0f) }, out var rArea), Is.False);
      Assert.That(rArea, Does.Contain("area"));

      // Huge span so area >= 0.05m^2 but perpendicular altitude < 0.15m (nearly collinear)
      Assert.That(SailComponent.TryValidateSailGeometry(new[] { Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(5f, 0.1f, 0f) }, out var rAlt), Is.False);
      Assert.That(rAlt, Does.Contain("straight line"));
    });
  }

  [Test]
  public void SailClothBuildState_SupportsEqualityAndHashCode()
  {
    var stateType = typeof(SailComponent).GetNestedType("SailClothBuildState", BindingFlags.NonPublic)!;
    var ctor = stateType.GetConstructors()[0];
    var s1 = ctor.Invoke(new object[] { SailComponentTestHost.QuadCorners, 0.5f, 0.004f, SailComponent.SailLockedSide.A, SailComponent.SailLockedSide.B });
    var s2 = ctor.Invoke(new object[] { SailComponentTestHost.QuadCorners, 0.5f, 0.004f, SailComponent.SailLockedSide.A, SailComponent.SailLockedSide.B });
    var s3 = ctor.Invoke(new object[] { SailComponentTestHost.TriangleCorners, 0.5f, 0.004f, SailComponent.SailLockedSide.A, SailComponent.SailLockedSide.B });
    var sEmpty = ctor.Invoke(new object[] { Array.Empty<Vector3>(), 0.5f, 0.004f, SailComponent.SailLockedSide.None, SailComponent.SailLockedSide.None });

    Assert.Multiple(() =>
    {
      Assert.That(s1.Equals(s2), Is.True);
      Assert.That(s1.Equals((object)s2), Is.True);
      Assert.That(s1.GetHashCode(), Is.EqualTo(s2.GetHashCode()));
      Assert.That(s1.Equals(s3), Is.False);
      Assert.That(s1.Equals("not a state"), Is.False);
      Assert.That(sEmpty.Equals(s1), Is.False);
    });
  }

  [Test]
  public void AreaAndGetSailArea_ComputeTriangleAndQuadAreas_AndGuardInvalidCounts()
  {
    var sail = _host.CreateSail();

    // Triangle base 2, height 2 => area 2
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    Assert.That(sail.Area(sail.m_sailCorners), Is.EqualTo(2f).Within(0.001f));
    Assert.That(sail.GetSailArea(), Is.EqualTo(2f).Within(0.001f));

    // Quad 2x2 => area 4
    Assert.That(sail.Area(SailComponentTestHost.QuadCorners), Is.EqualTo(4f).Within(0.001f));

    // Invalid corner count logs error
    sail.m_sailCorners = new List<Vector3> { Vector3.zero, Vector3.right };
    SailComponentTestHost.InvokePrivate(sail, "UpdateSailArea");
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("max vertices should be 3 or 4")), Is.True);
  }

  [Test]
  public void CreateGeneratedSailMesh_Quad_BuildsTwoSidedShellWithSkinningAndControlUvs()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners); // 2m x 2m
    sail.m_sailSubdivision = 1f; // 2x2 grid => 3x3 = 9 base verts, 24 base indices
    sail.m_sailThickness = 0.01f;

    var mesh = (Mesh?)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh");
    Assert.That(mesh, Is.Not.Null);
    var state = _host.GetOrCreateMeshState(mesh!);

    Assert.Multiple(() =>
    {
      Assert.That(state.Vertices, Has.Length.EqualTo(18)); // 9 * 2
      Assert.That(state.Triangles, Has.Length.EqualTo(48)); // 2*2*6*2
      Assert.That(state.Uv0, Has.Length.EqualTo(18));
      Assert.That(state.Uv1, Has.Length.EqualTo(18));
      Assert.That(state.BoneWeights, Has.Length.EqualTo(18));
      Assert.That(state.BindPoses, Has.Length.EqualTo(10)); // clamped min bone count

      // Front and back vertices offset along normal by +/- halfThickness
      var delta = (state.Vertices[0] - state.Vertices[9]).magnitude;
      Assert.That(delta, Is.EqualTo(0.01f).Within(0.001f));

      // Back face winding is reversed from front face
      Assert.That(state.Triangles[24], Is.EqualTo(9 + state.Triangles[0]));
      Assert.That(state.Triangles[25], Is.EqualTo(9 + state.Triangles[2]));
      Assert.That(state.Triangles[26], Is.EqualTo(9 + state.Triangles[1]));

      // Reference vertices retain center surface positions (no thickness offset)
      var refs = SailComponentTestHost.GetPrivateField<Vector3[]>(sail, "_sailAttributeReferenceVertices");
      Assert.That(refs, Has.Length.EqualTo(18));
      Assert.That(refs[0], Is.EqualTo(refs[9]));

      // Every vertex bone weight sums to 1
      foreach (var bw in state.BoneWeights)
      {
        Assert.That(bw.weight0 + bw.weight1 + bw.weight2 + bw.weight3, Is.EqualTo(1f).Within(0.0001f));
        Assert.That(bw.boneIndex0, Is.InRange(0, state.BindPoses.Length - 1));
        Assert.That(bw.boneIndex1, Is.InRange(0, state.BindPoses.Length - 1));
      }

      // UV1 X spans top (0) to bottom (1)
      Assert.That(state.Uv1.Min(v => v.x), Is.EqualTo(0f).Within(0.001f));
      Assert.That(state.Uv1.Max(v => v.x), Is.EqualTo(1f).Within(0.001f));
    });

    // Zero thickness keeps front/back coincident
    sail.m_sailThickness = 0f;
    var flatMesh = (Mesh?)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh");
    var flatState = _host.GetOrCreateMeshState(flatMesh!);
    Assert.That((flatState.Vertices[0] - flatState.Vertices[9]).magnitude, Is.EqualTo(0f).Within(0.0001f));
  }

  [Test]
  public void CreateGeneratedSailMesh_Triangle_RespectsSubdivisionClampAndApexUv()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    sail.m_sailSubdivision = 1f; // longest edge = sqrt(5) ~= 2.236 -> 3 segments

    var mesh = (Mesh?)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh");
    Assert.That(mesh, Is.Not.Null);
    var state = _host.GetOrCreateMeshState(mesh!);

    // segments = 3 => baseVerts = 4*5/2 = 10, baseTris = 9 (27 indices) => doubled
    Assert.Multiple(() =>
    {
      Assert.That(state.Vertices, Has.Length.EqualTo(20));
      Assert.That(state.Triangles, Has.Length.EqualTo(54));
      Assert.That(state.Uv0[0], Is.EqualTo(new Vector2(0.5f, 1f))); // apex
      Assert.That(state.Uv1[0], Is.EqualTo(new Vector2(0f, 0.5f))); // top control uv
      Assert.That(state.BoneWeights, Has.Length.EqualTo(20));
    });

    // Empty corners returns null
    sail.m_sailCorners = new List<Vector3>();
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh"), Is.Null);
  }

  [Test]
  public void ExpandGeneratedMeshToTwoSidedShell_AndConfigureFurlRowSkinning_HandleNullAndEmptyMeshes()
  {
    var sail = _host.CreateSail();
    SailComponentTestHost.InvokePrivate(sail, "ExpandGeneratedMeshToTwoSidedShell", new object?[] { null });
    Assert.That(SailComponentTestHost.GetPrivateField<Vector3[]>(sail, "_sailAttributeReferenceVertices"), Is.Empty);

    var empty = new Mesh();
    SailComponentTestHost.InvokePrivate(sail, "ExpandGeneratedMeshToTwoSidedShell", empty);
    Assert.That(SailComponentTestHost.GetPrivateField<Vector3[]>(sail, "_sailAttributeReferenceVertices"), Is.Empty);

    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    SailComponentTestHost.InvokePrivate(sail, "ConfigureFurlRowSkinning", empty, 4);
    Assert.That(_host.GetOrCreateMeshState(empty).BoneWeights, Is.Empty);
  }

  [Test]
  public void CreateSailMesh_GuardsInvalidCountInvalidGeometryAndDuplicateStates()
  {
    var sail = _host.CreateSail();

    // 1. Invalid count logs error
    sail.m_sailCorners = new List<Vector3> { Vector3.zero, Vector3.right };
    sail.CreateSailMesh();
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("Expected 3 or 4 sail corners")), Is.True);

    // 2. Duplicate pending state skips duplicate queue
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    sail.CreateSailMesh();
    var firstPending = SailComponentTestHost.GetPrivateField<Mesh>(sail, "_pendingSailMesh");
    sail.CreateSailMesh();
    Assert.That(SailComponentTestHost.GetPrivateField<Mesh>(sail, "_pendingSailMesh"), Is.SameAs(firstPending));

    // 3. Advance so active state is set, then identical CreateSailMesh skips rebuild & syncs cloth enabled
    _host.Unity.StepFrame(0.02f, 1);
    var activeCloth = sail.m_sailCloth;
    sail.m_sailFlags = SailComponent.SailFlags.DisableCloth;
    sail.CreateSailMesh();
    Assert.That(sail.m_sailCloth, Is.SameAs(activeCloth));
    Assert.That(activeCloth.enabled, Is.False);

    // 4. Duplicate rebuilding state skips queue
    SailComponentTestHost.SetPrivateField(sail, "_hasActiveClothBuildState", false);
    SailComponentTestHost.SetPrivateField(sail, "_hasPendingClothBuildState", false);
    SailComponentTestHost.SetPrivateField(sail, "_rebuildClothBuildState", SailComponentTestHost.GetPrivateField<object>(sail, "_activeClothBuildState"));
    SailComponentTestHost.SetPrivateField(sail, "_hasRebuildClothBuildState", true);
    sail.CreateSailMesh();
    Assert.That(SailComponentTestHost.GetPrivateField<Mesh?>(sail, "_pendingSailMesh"), Is.Null);

    // 5. Missing renderer logs error
    var noRend = _host.CreateSail(withRenderer: false, withCloth: false);
    noRend.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    noRend.CreateSailMesh();
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("No usable MagicaCloth")), Is.True);

    // 6. Invalid geometry destroys sail (Player.m_localPlayer is unguarded under #if VALHEIM)
    _host.SpawnLocalPlayer(Vector3.zero);
    var invalid = _host.CreateSail();
    invalid.m_sailCorners = new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero };
    invalid.CreateSailMesh();
    Assert.That(invalid == null, Is.True);
  }

  [Test]
  public void BuildSailVertexAttributes_PinsCornersAndEdgesCorrectly_AndHandlesDefaults()
  {
    var sail = _host.CreateSail();

    // Quad: None/None defaults to Everything WITHOUT mutating persistent fields
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    sail.m_sailSubdivision = 1f;
    sail.m_sailThickness = 0.02f;
    sail.m_lockedSailCorners = SailComponent.SailLockedSide.None;
    sail.m_lockedSailSides = SailComponent.SailLockedSide.None;

    var quadMesh = (Mesh)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh")!;
    var defaultAttrs = (MagicaCloth2.VertexAttribute[])SailComponentTestHost.InvokePrivate(sail, "BuildSailVertexAttributes", quadMesh)!;
    Assert.Multiple(() =>
    {
      Assert.That(sail.m_lockedSailCorners, Is.EqualTo(SailComponent.SailLockedSide.None));
      Assert.That(sail.m_lockedSailSides, Is.EqualTo(SailComponent.SailLockedSide.None));
      // 3x3 grid: 8 boundary verts fixed, 1 center vert moving (doubled for shell => 16 fixed, 2 moving)
      Assert.That(defaultAttrs.Count(a => a == MagicaCloth2.VertexAttribute.Fixed), Is.EqualTo(16));
      Assert.That(defaultAttrs.Count(a => a == MagicaCloth2.VertexAttribute.Move), Is.EqualTo(2));
    });

    // Pin only corner A and side C on quad
    sail.m_lockedSailCorners = SailComponent.SailLockedSide.A;
    sail.m_lockedSailSides = SailComponent.SailLockedSide.C;
    var partialAttrs = (MagicaCloth2.VertexAttribute[])SailComponentTestHost.InvokePrivate(sail, "BuildSailVertexAttributes", quadMesh)!;
    // Corner A (1 vert) + Side C (3 verts: BL, mid-left, TL) => 4 * 2 = 8 fixed
    Assert.That(partialAttrs.Count(a => a == MagicaCloth2.VertexAttribute.Fixed), Is.EqualTo(8));

    // Pin corners B, C, D and sides A, B, D individually
    sail.m_lockedSailCorners = SailComponent.SailLockedSide.B | SailComponent.SailLockedSide.C | SailComponent.SailLockedSide.D;
    sail.m_lockedSailSides = SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.B | SailComponent.SailLockedSide.D;
    var otherAttrs = (MagicaCloth2.VertexAttribute[])SailComponentTestHost.InvokePrivate(sail, "BuildSailVertexAttributes", quadMesh)!;
    Assert.That(otherAttrs.Count(a => a == MagicaCloth2.VertexAttribute.Fixed), Is.EqualTo(14));

    // Triangle strips D bit and pins A|B|C when None/None
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    sail.m_lockedSailCorners = SailComponent.SailLockedSide.D;
    sail.m_lockedSailSides = SailComponent.SailLockedSide.D;
    var triMesh = (Mesh)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh")!;
    var triAttrs = (MagicaCloth2.VertexAttribute[])SailComponentTestHost.InvokePrivate(sail, "BuildSailVertexAttributes", triMesh)!;
    Assert.That(triAttrs.Any(a => a == MagicaCloth2.VertexAttribute.Fixed), Is.True);
    Assert.That(triAttrs.Any(a => a == MagicaCloth2.VertexAttribute.Move), Is.True);

    // Corner count < 3 returns false from ShouldPinVertex
    sail.m_sailCorners = new List<Vector3>();
    var pinned = (bool)SailComponentTestHost.InvokePrivate(sail, "ShouldPinVertex", Vector3.zero, SailComponent.SailLockedSide.Everything, SailComponent.SailLockedSide.Everything)!;
    Assert.That(pinned, Is.False);

    // Zero-length segment in IsPointOnSegment falls back to point proximity
    var segHit = (bool)SailComponentTestHost.InvokePrivate(sail, "IsPointOnSegment", Vector3.one, Vector3.one, Vector3.one)!;
    var segMiss = (bool)SailComponentTestHost.InvokePrivate(sail, "IsPointOnSegment", Vector3.zero, Vector3.one, Vector3.one)!;
    Assert.That(segHit, Is.True);
    Assert.That(segMiss, Is.False);
  }

  [Test]
  public void CreateCollisionMesh_AndUpdateMeshCollider_AndRefreshAllMeshColliders()
  {
    var sail = _host.CreateSail();
    var collider = sail.m_meshCollider;

    // Invalid size / mismatched count
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    Assert.That(sail.CreateCollisionMesh(2), Is.Null);
    Assert.That(sail.CreateCollisionMesh(3), Is.Null);

    // Valid quad prism
    var quadCol = sail.CreateCollisionMesh(4);
    Assert.That(quadCol, Is.Not.Null);
    Assert.That(_host.GetOrCreateMeshState(quadCol!).Vertices, Has.Length.EqualTo(8));
    Assert.That(_host.GetOrCreateMeshState(quadCol!).Triangles, Has.Length.EqualTo(36));

    // Config_AllowMeshCollision toggles layer
    SailComponent.Config_AllowMeshCollision = false;
    SailComponent.RefreshAllMeshColliders();
    Assert.Multiple(() =>
    {
      Assert.That(sail.gameObject.layer, Is.EqualTo(16)); // piece_nonsolid
      Assert.That(collider.convex, Is.True);
      Assert.That(collider.enabled, Is.True);
      Assert.That(collider.sharedMesh, Is.Not.Null);
    });

    SailComponent.Config_AllowMeshCollision = true;
    SailComponent.RefreshAllMeshColliders();
    Assert.That(sail.gameObject.layer, Is.EqualTo(10)); // piece

    // Degenerate corners disable collider
    sail.m_sailCorners = new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero };
    SailComponentTestHost.InvokePrivate(sail, "UpdateMeshCollider");
    Assert.That(collider.enabled, Is.False);
    Assert.That(collider.sharedMesh, Is.Null);

    // Invalid corner count disables collider and destroys previous collision mesh
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    SailComponentTestHost.InvokePrivate(sail, "UpdateMeshCollider");
    var oldColMesh = SailComponentTestHost.GetPrivateField<Mesh>(sail, "_generatedCollisionMesh");
    sail.m_sailCorners = new List<Vector3>();
    SailComponentTestHost.InvokePrivate(sail, "UpdateMeshCollider");
    Assert.That(oldColMesh == null, Is.True);
    Assert.That(collider.enabled, Is.False);
  }

  [Test]
  public void UpdateCoefficients_GuardsActiveStateMissingRefsAndUpdatesUnbuiltSail()
  {
    var sail = _host.CreateSail();

    // Missing generated mesh warns
    SailComponentTestHost.InvokePrivate(sail, "UpdateCoefficients");
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Missing MagicaCloth or generated sail mesh")), Is.True);

    // Invalid corner count warns
    var mesh = new Mesh();
    SailComponentTestHost.SetPrivateField(sail, "_generatedSailMesh", mesh);
    sail.m_sailCorners = new List<Vector3> { Vector3.zero };
    sail.UpdateCoefficients();
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Expected 3 or 4 sail corners")), Is.True);

    // Valid unbuilt sail configures cloth attributes and updates collider
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    var gen = (Mesh)SailComponentTestHost.InvokePrivate(sail, "CreateGeneratedSailMesh")!;
    SailComponentTestHost.SetPrivateField(sail, "_generatedSailMesh", gen);
    sail.UpdateCoefficients();
    Assert.That(sail.m_sailCloth.GetSerializeData2().vertexAttributeList, Has.Count.EqualTo(1));
    Assert.That(sail.m_meshCollider.enabled, Is.True);

    // Already built skips
    _host.ClearLogs();
    SailComponentTestHost.SetPrivateField(sail, "_hasActiveClothBuildState", true);
    sail.UpdateCoefficients();
    Assert.That(_host.LoggedDebug.Any(d => d.Contains("already built")), Is.True);
  }

  [Test]
  public void SetSailPosition_AndFurlRollVisual_KeepBonesInBindPoseAndBuildRollMesh()
  {
    var sail = _host.CreateSail();
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    sail.CreateSailMesh();
    _host.Unity.StepFrame(0.02f, 1);

    var mat = sail.m_mesh.sharedMaterial;
    var rigRoot = sail.transform.Find("__ValheimRAFT_SailRig");
    Assert.That(rigRoot, Is.Not.Null);
    Assert.That(sail.m_mesh.rootBone, Is.SameAs(rigRoot));
    Assert.That(sail.m_mesh.bones.Length, Is.GreaterThanOrEqualTo(10));

    // Unfurled hides roll visual
    sail.SetSailPosition(1f);
    Assert.That(mat.GetFloat("_SailDeploy"), Is.EqualTo(1f).Within(0.001f));
    var rollObj = sail.transform.Find("__ValheimRAFT_FurledSailVisual");
    Assert.That(rollObj, Is.Null);

    // Partially furled creates roll visual with 22 verts / 60 indices
    sail.SetSailPosition(0.5f);
    rollObj = sail.transform.Find("__ValheimRAFT_FurledSailVisual");
    Assert.That(rollObj, Is.Not.Null);
    Assert.That(rollObj!.gameObject.activeSelf, Is.True);
    var rollMesh = rollObj.GetComponent<MeshFilter>().sharedMesh;
    var rollState = _host.GetOrCreateMeshState(rollMesh);
    Assert.Multiple(() =>
    {
      Assert.That(rollState.Vertices, Has.Length.EqualTo(22));
      Assert.That(rollState.Normals, Has.Length.EqualTo(22));
      Assert.That(rollState.Uv0, Has.Length.EqualTo(22));
      Assert.That(rollState.Triangles, Has.Length.EqualTo(60));
      Assert.That(rollMesh.bounds.size.magnitude, Is.GreaterThan(0f));
      Assert.That(mat.GetFloat("_SailDeploy"), Is.EqualTo(0.5f).Within(0.001f));
      Assert.That(rollObj.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(mat));
      // Bones remain in exact bind pose (no rotation/scale distortion)
      Assert.That(sail.m_mesh.bones[0].localRotation, Is.EqualTo(Quaternion.identity));
      Assert.That(sail.m_mesh.bones[0].localScale, Is.EqualTo(Vector3.one));
    });

    // Unfurling again hides roll visual
    sail.SetSailPosition(1f);
    Assert.That(rollObj.gameObject.activeSelf, Is.False);

    // Clamps out-of-range inputs
    sail.SetSailPosition(-2f);
    Assert.That(mat.GetFloat("_SailDeploy"), Is.EqualTo(0f).Within(0.001f));
    Assert.That(rollObj.gameObject.activeSelf, Is.True);

    // Triangle fully furled (position 0 converges to apex) uses base edge fallback
    sail.m_sailCorners = new List<Vector3>(SailComponentTestHost.TriangleCorners);
    sail.SetSailPosition(0.001f);
    Assert.That(rollObj.gameObject.activeSelf, Is.True);
    Assert.That(rollState.Vertices, Has.Length.EqualTo(22));

    // Degenerate triangle base hides roll visual
    sail.m_sailCorners = new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.up };
    SailComponentTestHost.InvokePrivate(sail, "UpdateFurlRollVisual", 0f);
    Assert.That(rollObj.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void EnsureSailRig_ReusesExistingBones_AndDeactivatesSurplusBonesOnShrink()
  {
    var sail = _host.CreateSail();
    var stateType = typeof(SailComponent).GetNestedType("SailClothBuildState", BindingFlags.NonPublic)!;
    var ctor = stateType.GetConstructors()[0];

    var tallQuad = new List<Vector3>
    {
      new Vector3(1f, 20f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(-1f, 0f, 0f),
      new Vector3(-1f, 20f, 0f)
    };
    var tallState = ctor.Invoke(new object[] { tallQuad, 0.5f, 0.004f, SailComponent.SailLockedSide.Everything, SailComponent.SailLockedSide.Everything });
    SailComponentTestHost.InvokePrivate(sail, "ConfigureSailRigForBuildState", tallState);
    var rigRoot = sail.transform.Find("__ValheimRAFT_SailRig")!;
    var tallBoneCount = sail.m_mesh.bones.Length;
    Assert.That(tallBoneCount, Is.EqualTo(32)); // clamped max

    var shortState = ctor.Invoke(new object[] { SailComponentTestHost.QuadCorners, 0.5f, 0.004f, SailComponent.SailLockedSide.Everything, SailComponent.SailLockedSide.Everything });
    SailComponentTestHost.InvokePrivate(sail, "ConfigureSailRigForBuildState", shortState);
    Assert.That(sail.m_mesh.bones.Length, Is.EqualTo(10));
    Assert.That(rigRoot.Find("FurlRow_31")!.gameObject.activeSelf, Is.False);

    // Degenerate SegmentProjection01 returns 0 and degenerate normal falls back to forward
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "SegmentProjection01", Vector3.one, Vector3.zero, Vector3.zero), Is.EqualTo(0f));
    var degenState = ctor.Invoke(new object[] { new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero }, 0.5f, 0f, SailComponent.SailLockedSide.None, SailComponent.SailLockedSide.None });
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "CalculateSailFrontNormal", degenState), Is.EqualTo(Vector3.forward));

    // Adopting pre-existing __ValheimRAFT_SailRig and FurlRow_00 children
    var adoptingSail = _host.CreateSail();
    var existingRoot = new GameObject("__ValheimRAFT_SailRig");
    existingRoot.transform.SetParent(adoptingSail.transform, false);
    var existingBone = new GameObject("FurlRow_00");
    existingBone.transform.SetParent(existingRoot.transform, false);
    SailComponentTestHost.InvokePrivate(adoptingSail, "ConfigureSailRigForBuildState", shortState);
    Assert.That(adoptingSail.m_mesh.rootBone, Is.SameAs(existingRoot.transform));
    Assert.That(adoptingSail.m_mesh.bones[0], Is.SameAs(existingBone.transform));
  }
}
