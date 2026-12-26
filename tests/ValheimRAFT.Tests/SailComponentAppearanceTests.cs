using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.Components;
using ValheimVehicles.Injections;
using ValheimVehicles.Prefabs;
using Zolantris.ModUtils.Power;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class SailComponentAppearanceTests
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
  public void AddDefaultSailsToTextures_RetriesUntilGroupExists_ThenRegistersOnce()
  {
    // Group missing -> warns and does NOT latch
    SailComponent.AddDefaultSailsToTextures();
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("not initialized yet")), Is.True);

    // Group created -> registers Drakkar, Viking, Raft and latches
    var group = CustomTextureGroup.GetOrCreate("Sails");
    SailComponent.AddDefaultSailsToTextures();
    Assert.That(group.Textures, Has.Count.EqualTo(3));

    // Second call is a no-op
    SailComponent.AddDefaultSailsToTextures();
    Assert.That(group.Textures, Has.Count.EqualTo(3));
  }

  [Test]
  public void OverrideMaterialHelpers_ReturnVanillaMaterials_AndThrowWhenMissing()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SailComponent.OverrideMaterial_VikingShipSail(), Is.Not.Null);
      Assert.That(SailComponent.OverrideMaterial_DrakkalShipSail(), Is.Not.Null);
      Assert.That(SailComponent.OverrideMaterial_RaftShipSail(), Is.Not.Null);
    });

    LoadValheimAssets.vikingShipPrefab = _host.BuildVanillaShipPrefab("NoMatShip", "a", "b", includeMaterial: false);
    Assert.Throws<InvalidOperationException>(() => SailComponent.OverrideMaterial_VikingShipSail());
  }

  [Test]
  public void GetSailMaterial_HandlesAllVariantsAndMissingRenderer()
  {
    var sail = _host.CreateSail();
    var customMat = sail.m_mesh.sharedMaterial;

    Assert.Multiple(() =>
    {
      Assert.That(sail.GetSailMaterial(), Is.SameAs(customMat));

      sail.m_materialVariant = SailComponent.MaterialVariant.Karve;
      Assert.That(sail.GetSailMaterial(), Is.SameAs(SailComponent.OverrideMaterial_VikingShipSail()));

      sail.m_materialVariant = SailComponent.MaterialVariant.Drakkal;
      Assert.That(sail.GetSailMaterial(), Is.SameAs(SailComponent.OverrideMaterial_DrakkalShipSail()));

      sail.m_materialVariant = SailComponent.MaterialVariant.Raft;
      Assert.That(sail.GetSailMaterial(), Is.SameAs(SailComponent.OverrideMaterial_RaftShipSail()));

      sail.m_materialVariant = (SailComponent.MaterialVariant)999;
      Assert.That(sail.GetSailMaterial(), Is.SameAs(customMat));
    });

    var noMesh = _host.CreateSail(withRenderer: false, withCloth: false);
    Assert.Throws<InvalidOperationException>(() => noMesh.GetSailMaterial());
    noMesh.m_materialVariant = (SailComponent.MaterialVariant)999;
    Assert.Throws<InvalidOperationException>(() => noMesh.GetSailMaterial());

    // Custom material cleared falls back to primary renderer material
    sail.m_materialVariant = SailComponent.MaterialVariant.Custom;
    SailComponentTestHost.SetPrivateField(sail, "customMaterial", null);
    Assert.That(sail.GetSailMaterial(), Is.SameAs(customMat));
  }

  [Test]
  public void GetPrimarySailRenderMaterial_FallsBackThroughSharedMaterialsSharedMaterialAndMaterial()
  {
    var sail = _host.CreateSail();
    var mat = sail.m_mesh.sharedMaterial;

    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetPrimarySailRenderMaterial"), Is.SameAs(mat));

    // Empty sharedMaterials falls back to sharedMaterial
    _host.GetOrCreateSmrState(sail.m_mesh).SharedMaterials = Array.Empty<Material>();
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetPrimarySailRenderMaterial"), Is.SameAs(mat));

    // Null sharedMaterial falls back to material getter
    _host.Rendering.GetOrCreateRendererState(sail.m_mesh).SharedMaterial = null;
    _host.Rendering.GetOrCreateRendererState(sail.m_mesh).MaterialInstance = null;
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetPrimarySailRenderMaterial"), Is.Not.Null);

    // Null renderer throws
    sail.m_mesh = null!;
    Assert.Throws<System.Reflection.TargetInvocationException>(() =>
      SailComponentTestHost.InvokePrivate(sail, "GetPrimarySailRenderMaterial"));
  }

  [Test]
  public void SetMaterialVariant_CachesAndReplacesOwnedVariantMaterial_AndSetsCullModes()
  {
    var matNoCull = _host.CreateMaterial("NoCullShader");
    var sail = _host.CreateSail(material: matNoCull);

    // Warns once when shader lacks cull properties
    sail.SetMaterialVariant(SailComponent.MaterialVariant.Custom);
    sail.SetMaterialVariant(SailComponent.MaterialVariant.Custom);
    Assert.That(_host.LoggedWarnings.Count(w => w.Contains("does not expose a supported cull property")), Is.EqualTo(1));

    // Switching to Karve creates and caches owned _variantSailMaterial
    sail.SetMaterialVariant(SailComponent.MaterialVariant.Karve);
    var karveMat = SailComponentTestHost.GetPrivateField<Material>(sail, "_variantSailMaterial");
    Assert.That(karveMat, Is.Not.Null);
    Assert.That(sail.m_mesh.sharedMaterial, Is.SameAs(karveMat));
    Assert.That(karveMat.GetInt("_Cull"), Is.EqualTo((int)CullMode.Back));

    // Switching to Drakkal destroys old Karve variant material
    sail.SetMaterialVariant(SailComponent.MaterialVariant.Drakkal);
    var drakkarMat = SailComponentTestHost.GetPrivateField<Material>(sail, "_variantSailMaterial");
    Assert.That(karveMat == null, Is.True);
    Assert.That(drakkarMat, Is.Not.Null);

    // TrySetSailCullMode updates all four supported properties
    var allCullMat = _host.CreateMaterial("AllCull", "_Cull", "_CullMode", "_CullModeForward", "_CullModeForwardOnly");
    var changed = (bool)SailComponentTestHost.InvokePrivate(sail, "TrySetSailCullMode", allCullMat, CullMode.Off)!;
    Assert.Multiple(() =>
    {
      Assert.That(changed, Is.True);
      Assert.That(allCullMat.GetInt("_Cull"), Is.EqualTo((int)CullMode.Off));
      Assert.That(allCullMat.GetInt("_CullMode"), Is.EqualTo((int)CullMode.Off));
      Assert.That(allCullMat.GetInt("_CullModeForward"), Is.EqualTo((int)CullMode.Off));
      Assert.That(allCullMat.GetInt("_CullModeForwardOnly"), Is.EqualTo((int)CullMode.Off));
    });

    // Legacy back material is destroyed when configuring render materials
    var legacyBack = _host.CreateMaterial("LegacyBack");
    SailComponentTestHost.SetPrivateField(sail, "_backSailMaterial", legacyBack);
    SailComponentTestHost.InvokePrivate(sail, "ConfigureSailRenderMaterials");
    Assert.That(legacyBack == null, Is.True);

    // Null renderer returns cleanly
    var noMesh = _host.CreateSail(withRenderer: false, withCloth: false);
    noMesh.SetMaterialVariant(SailComponent.MaterialVariant.Raft);
    Assert.That(noMesh.m_materialVariant, Is.EqualTo(SailComponent.MaterialVariant.Raft));
  }

  [Test]
  public void ApplyToSailMaterials_DeduplicatesAcrossSlotsAndIgnoresNullAction()
  {
    var sail = _host.CreateSail();
    var mat = sail.m_mesh.sharedMaterial;
    var variantMat = _host.CreateMaterial("Variant");
    var backMat = _host.CreateMaterial("Back");
    sail.m_mesh.sharedMaterials = new[] { mat, mat, null! };
    SailComponentTestHost.SetPrivateField(sail, "_variantSailMaterial", variantMat);
    SailComponentTestHost.SetPrivateField(sail, "_backSailMaterial", backMat);

    var visited = new List<Material>();
    SailComponentTestHost.InvokePrivate(sail, "ApplyToSailMaterials", new Action<Material>(m => visited.Add(m)));
    Assert.That(visited, Is.EqualTo(new[] { mat, variantMat, backMat }));

    // Null action is a no-op
    Assert.DoesNotThrow(() =>
      SailComponentTestHost.InvokePrivate(sail, "ApplyToSailMaterials", new object?[] { null }));
  }

  [Test]
  public void RefreshAllMaterialRenderQueues_UpdatesAllLiveSails()
  {
    var sail1 = _host.CreateSail();
    var sail2 = _host.CreateSail();
    SailComponent.m_sailComponents.Add(null!);

    SailComponent.RenderQueueLevel = 2501;
    SailComponent.RefreshAllMaterialRenderQueues();

    Assert.That(sail1.m_mesh.sharedMaterial.renderQueue, Is.EqualTo(2501));
    Assert.That(sail2.m_mesh.sharedMaterial.renderQueue, Is.EqualTo(2501));
  }

  [Test]
  public void LoadFromMaterial_ReadsCustomAndVanillaProperties_AndResetsStaleMistAlpha()
  {
    var sail = _host.CreateSail();
    var mat = sail.m_mesh.sharedMaterial;

    var mainTex = _host.CreateNamedTexture("custom_main");
    var patTex = _host.CreateNamedTexture("custom_pat");
    var logoTex = _host.CreateNamedTexture("custom_logo");

    CustomTextureGroup.GetOrCreate("Patterns").AddTexture("custom_pat", new CustomTexture { Texture = patTex });
    CustomTextureGroup.GetOrCreate("Logos"); // intentionally empty to exercise unregistered branch

    mat.SetColor("_MainColor", new Color(0.2f, 0.3f, 0.4f, 1f));
    mat.SetFloat("_MistAlpha", 0.5f);
    mat.SetTexture("_MainTex", mainTex);
    mat.SetTextureScale("_MainTex", new Vector2(2f, 3f));
    mat.SetTextureOffset("_MainTex", new Vector2(0.1f, 0.2f));
    mat.SetTexture("_PatternTex", patTex);
    mat.SetTextureScale("_PatternTex", new Vector2(4f, 5f));
    mat.SetTextureOffset("_PatternTex", new Vector2(0.3f, 0.4f));
    mat.SetColor("_PatternColor", Color.red);
    mat.SetFloat("_PatternRotation", 30f);
    mat.SetTexture("_LogoTex", logoTex);
    mat.SetTextureScale("_LogoTex", new Vector2(6f, 7f));
    mat.SetTextureOffset("_LogoTex", new Vector2(0.5f, 0.6f));
    mat.SetColor("_LogoColor", Color.blue);
    mat.SetFloat("_LogoRotation", 45f);

    ValheimVehicles.BepInExConfig.VehicleGuiMenuConfig.HasDebugSails.Value = true;
    sail.LoadFromMaterial();

    Assert.Multiple(() =>
    {
      Assert.That(sail.m_mistAlpha, Is.EqualTo(1f));
      Assert.That(mat.GetFloat("_MistAlpha"), Is.EqualTo(1f).Within(0.001f));
      Assert.That(sail.m_mainHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("custom_main")));
      Assert.That(sail.m_mainColor, Is.EqualTo(new Color(0.2f, 0.3f, 0.4f, 1f)));
      Assert.That(sail.m_mainScale, Is.EqualTo(new Vector2(2f, 3f)));
      Assert.That(sail.m_mainOffset, Is.EqualTo(new Vector2(0.1f, 0.2f)));
      Assert.That(sail.m_patternHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("custom_pat")));
      Assert.That(sail.m_patternScale, Is.EqualTo(new Vector2(4f, 5f)));
      Assert.That(sail.m_patternOffset, Is.EqualTo(new Vector2(0.3f, 0.4f)));
      Assert.That(sail.m_patternColor, Is.EqualTo(Color.red));
      Assert.That(sail.m_patternRotation, Is.EqualTo(30f).Within(0.001f));
      Assert.That(sail.m_logoHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("custom_logo")));
      Assert.That(sail.m_logoScale, Is.EqualTo(new Vector2(6f, 7f)));
      Assert.That(sail.m_logoOffset, Is.EqualTo(new Vector2(0.5f, 0.6f)));
      Assert.That(sail.m_logoColor, Is.EqualTo(Color.blue));
      Assert.That(sail.m_logoRotation, Is.EqualTo(45f).Within(0.001f));
      Assert.That(_host.LoggedDebug.Any(d => d.Contains("m_mainHash")), Is.True);
    });

    // Missing main texture falls back to LoadValheimRaftAssets.sailTexture; missing group keeps hash
    CustomTextureGroup.ClearGroups();
    mat.SetTexture("_MainTex", null!);
    sail.LoadFromMaterial();
    Assert.That(sail.m_mainHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("fallback_sail_tex")));

    // Null pattern/logo textures resolve to hash 0
    mat.SetTexture("_PatternTex", null!);
    mat.SetTexture("_LogoTex", null!);
    sail.LoadFromMaterial();
    Assert.That(sail.m_patternHash, Is.EqualTo(0));
    Assert.That(sail.m_logoHash, Is.EqualTo(0));

    // Non-custom variant reads _Color and leaves pattern/logo untouched
    sail.m_patternHash = 12345;
    sail.m_materialVariant = SailComponent.MaterialVariant.Karve;
    SailComponent.OverrideMaterial_VikingShipSail().SetColor("_Color", Color.green);
    sail.LoadFromMaterial();
    Assert.That(sail.m_mainColor, Is.EqualTo(Color.green));
    Assert.That(sail.m_patternHash, Is.EqualTo(12345));

    // Missing renderer logs error
    var noMesh = _host.CreateSail(withRenderer: false, withCloth: false);
    noMesh.LoadFromMaterial();
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("no SkinnedMeshRenderer")), Is.True);
  }

  [Test]
  public void SetMainPatternAndLogo_ApplyToMaterialsAndGuardNonCustomOrMissingGroups()
  {
    var sail = _host.CreateSail();
    var mat = sail.m_mesh.sharedMaterial;

    // Missing groups warn/log and do not throw
    sail.SetMain(111);
    sail.SetPattern(222);
    sail.SetLogo(333);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Patterns texture group is not initialized")), Is.True);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Logos texture group is not initialized")), Is.True);

    var sTex = _host.CreateNamedTexture("sail_1");
    var sNorm = _host.CreateNamedTexture("sail_1_n");
    var pTex = _host.CreateNamedTexture("pat_1");
    var pNorm = _host.CreateNamedTexture("pat_1_n");
    var lTex = _host.CreateNamedTexture("logo_1");
    var lNorm = _host.CreateNamedTexture("logo_1_n");

    CustomTextureGroup.GetOrCreate("Sails").AddTexture("sail_1", new CustomTexture { Texture = sTex, Normal = sNorm });
    CustomTextureGroup.GetOrCreate("Patterns").AddTexture("pat_1", new CustomTexture { Texture = pTex, Normal = pNorm });
    CustomTextureGroup.GetOrCreate("Logos").AddTexture("logo_1", new CustomTexture { Texture = lTex, Normal = lNorm });

    // Unknown main hash warns
    sail.SetMain(999999);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("999999")), Is.True);

    // Valid main/pattern/logo apply textures, normals, colors, scales, offsets, rotations
    sail.SetMain(PowerPrefabNames.GetStableHashCode("sail_1"));
    sail.SetMainColor(Color.cyan);
    sail.SetMainScale(new Vector2(2f, 2f));
    sail.SetMainOffset(new Vector2(0.5f, 0.25f));

    sail.SetPattern(PowerPrefabNames.GetStableHashCode("pat_1"));
    sail.SetPatternColor(Color.magenta);
    sail.SetPatternScale(new Vector2(3f, 3f));
    sail.SetPatternOffset(new Vector2(0.1f, 0.2f));
    sail.SetPatternRotation(15f);

    sail.SetLogo(PowerPrefabNames.GetStableHashCode("logo_1"));
    sail.SetLogoColor(Color.yellow);
    sail.SetLogoScale(new Vector2(4f, 4f));
    sail.SetLogoOffset(new Vector2(0.3f, 0.4f));
    sail.SetLogoRotation(60f);

    Assert.Multiple(() =>
    {
      Assert.That(mat.GetTexture("_MainTex"), Is.SameAs(sTex));
      Assert.That(mat.GetTexture("_BumpMap"), Is.SameAs(sNorm));
      Assert.That(mat.GetTexture("_MainNormal"), Is.SameAs(sNorm));
      Assert.That(mat.GetColor("_MainColor"), Is.EqualTo(Color.cyan));
      Assert.That(mat.GetTextureScale("_MainTex"), Is.EqualTo(new Vector2(2f, 2f)));
      Assert.That(mat.GetTextureOffset("_MainTex"), Is.EqualTo(new Vector2(0.5f, 0.25f)));

      Assert.That(mat.GetTexture("_PatternTex"), Is.SameAs(pTex));
      Assert.That(mat.GetTexture("_PatternNormal"), Is.SameAs(pNorm));
      Assert.That(mat.GetColor("_PatternColor"), Is.EqualTo(Color.magenta));
      Assert.That(mat.GetTextureScale("_PatternTex"), Is.EqualTo(new Vector2(3f, 3f)));
      Assert.That(mat.GetTextureOffset("_PatternTex"), Is.EqualTo(new Vector2(0.1f, 0.2f)));
      Assert.That(mat.GetFloat("_PatternRotation"), Is.EqualTo(15f).Within(0.001f));

      Assert.That(mat.GetTexture("_LogoTex"), Is.SameAs(lTex));
      Assert.That(mat.GetTexture("_LogoNormal"), Is.SameAs(lNorm));
      Assert.That(mat.GetColor("_LogoColor"), Is.EqualTo(Color.yellow));
      Assert.That(mat.GetTextureScale("_LogoTex"), Is.EqualTo(new Vector2(4f, 4f)));
      Assert.That(mat.GetTextureOffset("_LogoTex"), Is.EqualTo(new Vector2(0.3f, 0.4f)));
      Assert.That(mat.GetFloat("_LogoRotation"), Is.EqualTo(60f).Within(0.001f));
    });

    // Non-custom variant ignores SetMain, SetPattern*, SetLogo*
    sail.m_materialVariant = SailComponent.MaterialVariant.Raft;
    sail.SetMain(0);
    sail.SetPattern(0);
    sail.SetPatternColor(Color.black);
    sail.SetPatternScale(Vector2.zero);
    sail.SetPatternOffset(Vector2.zero);
    sail.SetPatternRotation(0f);
    sail.SetLogo(0);
    sail.SetLogoColor(Color.black);
    sail.SetLogoScale(Vector2.zero);
    sail.SetLogoOffset(Vector2.zero);
    sail.SetLogoRotation(0f);

    Assert.Multiple(() =>
    {
      Assert.That(sail.m_mainHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("sail_1")));
      Assert.That(sail.m_patternHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("pat_1")));
      Assert.That(sail.m_patternColor, Is.EqualTo(Color.magenta));
      Assert.That(sail.m_logoHash, Is.EqualTo(PowerPrefabNames.GetStableHashCode("logo_1")));
      Assert.That(sail.m_logoColor, Is.EqualTo(Color.yellow));
    });
  }

  [Test]
  public void UpdateMistAlphaForPlayerCamera_FadesInMisterAndRestoresOutside()
  {
    var sail = _host.CreateSail();
    sail.transform.position = Vector3.zero;
    var player = _host.SpawnLocalPlayer(new Vector3(0f, 0f, 5f));

    // Outside Ashlands & Mister -> alpha = 1
    _host.EnableWorldGenerator(_ => Heightmap.Biome.Meadows);
    _host.InsideMisterResolver = _ => false;
    SailComponentTestHost.InvokePrivate(sail, "UpdateMistAlphaForPlayerCamera");
    Assert.That(sail.m_mistAlpha, Is.EqualTo(1f).Within(0.001f));

    // Player inside Mister at 5m: (25 - 20)/20 = 0.25 -> alpha = 0.75
    _host.InsideMisterResolver = pos => pos == player.transform.position;
    SailComponentTestHost.InvokePrivate(sail, "UpdateMistAlphaForPlayerCamera");
    Assert.That(sail.m_mistAlpha, Is.EqualTo(0.75f).Within(0.001f));

    // Beyond 60m in Mister -> alpha = 0
    player.transform.position = new Vector3(0f, 0f, 65f);
    SailComponentTestHost.InvokePrivate(sail, "UpdateMistAlphaForPlayerCamera");
    Assert.That(sail.m_mistAlpha, Is.EqualTo(0f).Within(0.001f));

    // Sail inside Mister fades even when player is outside
    player.transform.position = new Vector3(0f, 0f, 6f);
    _host.InsideMisterResolver = pos => pos == sail.transform.position;
    SailComponentTestHost.InvokePrivate(sail, "UpdateMistAlphaForPlayerCamera");
    Assert.That(sail.m_mistAlpha, Is.EqualTo(1f - (36f - 20f) / 20f).Within(0.001f));

    // NOTE: Confirmed bug in SailComponent.UpdateMistAlphaForPlayerCamera (lines 1572-1589):
    // playerDistanceFromSail is clamped to [0, 20], and the Ashlands branch computes
    // (playerDistanceFromSail - 30f) / 10f clamped to [0, 0.2f], which is always 0f.
    // Intentionally not asserting a buggy alpha=1f result for Ashlands here.
  }
}
