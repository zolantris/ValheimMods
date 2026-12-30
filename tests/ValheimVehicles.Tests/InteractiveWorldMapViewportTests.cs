using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.EventSystems;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests;

[TestFixture]
[NonParallelizable]
public class InteractiveWorldMapViewportTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo MinimapInstanceField = typeof(Minimap).GetField("s_instance", AnyMember)!;
  private static readonly FieldInfo MinimapHasGeneratedField = typeof(Minimap).GetField("m_hasGenerated", AnyMember)!;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private Minimap? _prevMinimap;
  private static readonly List<Minimap.MapMode> ModeHistory = new();
  private static readonly List<Vector3> CenterHistory = new();
  private static readonly Dictionary<string, float> MaterialFloats = new();
  private static readonly Dictionary<string, Vector4> MaterialVectors = new();
  private static readonly Dictionary<string, Texture> MaterialTextures = new();
  private static Shader? _stubShader;
  private static Sprite? _stubSprite;

  private static bool SkipPrefix() => false;
  private static bool ReturnTruePrefix(ref bool __result) { __result = true; return false; }
  private static bool GetShaderPrefix(ref Shader? __result) { __result = _stubShader; return false; }
  private static bool SpriteCreatePrefix(ref Sprite? __result) { __result = _stubSprite; return false; }
  private static bool MatSetFloatPrefix(string name, float value) { MaterialFloats[name] = value; return false; }
  private static bool MatSetVectorPrefix(string name, Vector4 value) { MaterialVectors[name] = value; return false; }
  private static bool MatSetTexturePrefix(string name, Texture value) { MaterialTextures[name] = value; return false; }
  private static bool MaterialCtorPrefix() => false;

  private static bool SetMapModePrefix(Minimap __instance, Minimap.MapMode mode)
  {
    ModeHistory.Add(mode);
    __instance.m_mode = mode;
    return false;
  }

  private static bool CenterMapPrefix(Vector3 centerPoint)
  {
    CenterHistory.Add(centerPoint);
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"test.valheimvehicles.interactivemapviewport.{Guid.NewGuid():N}");
    _prevMinimap = MinimapInstanceField.GetValue(null) as Minimap;
    MinimapInstanceField.SetValue(null, null);
    ModeHistory.Clear();
    CenterHistory.Clear();

    var skip = new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(SkipPrefix));
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null) _harmony.Patch(sendChildProp, prefix: skip);
    var crClear = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.Clear));
    if (crClear != null) _harmony.Patch(crClear, prefix: skip);
    var crDisableClip = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.DisableRectClipping));
    if (crDisableClip != null) _harmony.Patch(crDisableClip, prefix: skip);
    var crEnableClip = AccessTools.Method(typeof(CanvasRenderer), nameof(CanvasRenderer.EnableRectClipping));
    if (crEnableClip != null) _harmony.Patch(crEnableClip, prefix: skip);
    var mgDisable = AccessTools.Method(typeof(UnityEngine.UI.MaskableGraphic), "OnDisable");
    if (mgDisable != null) _harmony.Patch(mgDisable, prefix: skip);
    var forceCanvas = AccessTools.Method(typeof(Canvas), nameof(Canvas.ForceUpdateCanvases));
    if (forceCanvas != null) _harmony.Patch(forceCanvas, prefix: skip);
    var setMode = AccessTools.Method(typeof(Minimap), nameof(Minimap.SetMapMode), new[] { typeof(Minimap.MapMode) });
    if (setMode != null)
    {
      _harmony.Patch(setMode, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(SetMapModePrefix)));
    }

    var centerMap = AccessTools.Method(typeof(Minimap), "CenterMap", new[] { typeof(Vector3) });
    if (centerMap != null)
    {
      _harmony.Patch(centerMap, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(CenterMapPrefix)));
    }

    MaterialFloats.Clear();
    MaterialVectors.Clear();
    MaterialTextures.Clear();
    _stubShader = (Shader)FormatterServices.GetUninitializedObject(typeof(Shader));
    _stubSprite = (Sprite)FormatterServices.GetUninitializedObject(typeof(Sprite));

    var texFilterMode = AccessTools.PropertySetter(typeof(Texture), nameof(Texture.filterMode));
    if (texFilterMode != null) _harmony.Patch(texFilterMode, prefix: skip);
    var texWrapMode = AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapMode));
    if (texWrapMode != null) _harmony.Patch(texWrapMode, prefix: skip);
    var texCtor = AccessTools.Constructor(typeof(Texture2D), new[] { typeof(int), typeof(int), typeof(TextureFormat), typeof(bool) });
    if (texCtor != null) _harmony.Patch(texCtor, prefix: skip);
    var texSetPixel = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.SetPixel), new[] { typeof(int), typeof(int), typeof(Color) });
    if (texSetPixel != null) _harmony.Patch(texSetPixel, prefix: skip);
    var texApply = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.Apply), Type.EmptyTypes);
    if (texApply != null) _harmony.Patch(texApply, prefix: skip);
    var spriteCreate = AccessTools.Method(typeof(Sprite), nameof(Sprite.Create), new[] { typeof(Texture2D), typeof(Rect), typeof(Vector2) });
    if (spriteCreate != null) _harmony.Patch(spriteCreate, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(SpriteCreatePrefix)));
    var matCtor = AccessTools.Constructor(typeof(Material), new[] { typeof(Material) });
    if (matCtor != null) _harmony.Patch(matCtor, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(MaterialCtorPrefix)));
    var matShader = AccessTools.PropertyGetter(typeof(Material), nameof(Material.shader));
    if (matShader != null) _harmony.Patch(matShader, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(GetShaderPrefix)));
    var matCopy = AccessTools.Method(typeof(Material), nameof(Material.CopyPropertiesFromMaterial), new[] { typeof(Material) });
    if (matCopy != null) _harmony.Patch(matCopy, prefix: skip);
    var matHasProp = AccessTools.Method(typeof(Material), nameof(Material.HasProperty), new[] { typeof(string) });
    if (matHasProp != null) _harmony.Patch(matHasProp, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(ReturnTruePrefix)));
    var matSetFloat = AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(string), typeof(float) });
    if (matSetFloat != null) _harmony.Patch(matSetFloat, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(MatSetFloatPrefix)));
    var matSetVec = AccessTools.Method(typeof(Material), nameof(Material.SetVector), new[] { typeof(string), typeof(Vector4) });
    if (matSetVec != null) _harmony.Patch(matSetVec, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(MatSetVectorPrefix)));
    var matSetTex = AccessTools.Method(typeof(Material), nameof(Material.SetTexture), new[] { typeof(string), typeof(Texture) });
    if (matSetTex != null) _harmony.Patch(matSetTex, prefix: new HarmonyMethod(typeof(InteractiveWorldMapViewportTests), nameof(MatSetTexturePrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    MinimapInstanceField.SetValue(null, _prevMinimap);
    ModeHistory.Clear();
    CenterHistory.Clear();
    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  [Test]
  public void Attach_PanZoomFitProject_AndClearMarkers_WorkWithoutMinimapInstance()
  {
    var parent = new GameObject("Parent", typeof(RectTransform));
    var viewport = InteractiveWorldMapViewport.Attach(parent.transform, showSharedMapData: false);

    Assert.That(viewport, Is.Not.Null);
    Assert.That(viewport.ShowSharedMapData, Is.False);
    Assert.That(viewport.ViewportRect, Is.Not.Null);
    Assert.That(viewport.MapImage, Is.Not.Null);
    Assert.That(viewport.BackgroundMarkerLayer, Is.Not.Null);
    Assert.That(viewport.InteractiveMarkerLayer, Is.Not.Null);

    var changedCount = 0;
    var userNavCount = 0;
    viewport.OnViewportChanged += () => changedCount++;
    viewport.OnUserNavigated += () => userNavCount++;

    viewport.PrepareForOpen(Vector3.zero, fallbackTextureSize: 0, fallbackPixelSize: 0f);
    Assert.That(viewport.CenterUv, Is.EqualTo(new Vector2(0.5f, 0.5f)));

    viewport.SetView(new Vector2(0.5f, 0.5f), 0.3f);
    Assert.That(viewport.Zoom, Is.EqualTo(0.3f).Within(1e-4f));

    viewport.ZoomIn();
    Assert.That(viewport.Zoom, Is.LessThan(0.3f));
    viewport.ZoomOut();
    viewport.HandleZoomScroll(0f); // ignored no-op
    viewport.HandleZoomScroll(1f);
    viewport.HandleZoomScroll(-1f);
    viewport.HandlePanDrag(new Vector2(50f, -25f));
    Assert.That(userNavCount, Is.EqualTo(5));
    Assert.That(changedCount, Is.GreaterThanOrEqualTo(6));

    viewport.CenterOnWorldPosition(new Vector3(1200f, 0f, 1200f), zoomOverride: 0.25f);
    Assert.That(viewport.ProjectWorldToLocal(new Vector3(1200f, 0f, 1200f), out var localCenter), Is.True);
    Assert.That(localCenter.x, Is.EqualTo(0f).Within(1f));
    Assert.That(localCenter.y, Is.EqualTo(0f).Within(1f));

    viewport.FitWorldPositions(
      new List<Vector3> { new(-3000f, 0f, 0f), new(3000f, 0f, 0f) },
      Vector3.zero);
    Assert.That(viewport.CenterUv.x, Is.EqualTo(0.5f).Within(1e-3f));

    // Add a marker and clear it
    var marker = new GameObject("TempMarker", typeof(RectTransform));
    marker.transform.SetParent(viewport.InteractiveMarkerLayer!, false);
    Assert.That(viewport.InteractiveMarkerLayer!.childCount, Is.EqualTo(1));
    viewport.ClearMarkers();

    // Forward EventSystem input handler safely (including null eventData guard)
    var handler = viewport.GetComponent<InteractiveWorldMapViewport.MapViewportInputHandler>();
    Assert.That(handler, Is.Not.Null);
    handler.OnDrag(null!);
    handler.OnScroll(null!);
    var evt = new PointerEventData(null) { delta = new Vector2(10f, 0f), scrollDelta = new Vector2(0f, 1f) };
    handler.OnDrag(evt);
    handler.OnScroll(evt);

    // Procedural sprite helper handles headless Unity cleanly without throwing
    Assert.DoesNotThrow(() => viewport.GetOrCreateCircleSprite());
  }

  [Test]
  public void PrepareForOpen_WarmsUpMinimapOnce_AndAlwaysRestoresSmallMode()
  {
    var minimapGo = new GameObject("Minimap");
    var minimap = (Minimap)FormatterServices.GetUninitializedObject(typeof(Minimap));
    _harness.Registry.RegisterComponent(minimapGo, minimap);
    minimap.m_mode = Minimap.MapMode.Small;
    MinimapHasGeneratedField.SetValue(minimap, true);
    minimap.m_textureSize = 2048;
    minimap.m_pixelSize = 12f;
    MinimapInstanceField.SetValue(null, minimap);

    var parent = new GameObject("Parent", typeof(RectTransform));
    var viewport = InteractiveWorldMapViewport.Attach(parent.transform, showSharedMapData: false);

    viewport.PrepareForOpen(new Vector3(100f, 0f, 200f));
    Assert.That(minimap.m_mode, Is.EqualTo(Minimap.MapMode.Small));
    Assert.That(ModeHistory, Is.EqualTo(new[] { Minimap.MapMode.Large, Minimap.MapMode.Small }));

    // Second open on same Minimap instance does NOT toggle Large map again
    ModeHistory.Clear();
    viewport.PrepareForOpen(new Vector3(300f, 0f, 400f));
    Assert.That(ModeHistory, Is.Empty);
    Assert.That(minimap.m_mode, Is.EqualTo(Minimap.MapMode.Small));
  }

  [Test]
  public void StaticHelpers_ResolveSourceMaterial_AndWarmupPredicate()
  {
    var m1 = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    var m2 = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    var m3 = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    var m4 = (Material)FormatterServices.GetUninitializedObject(typeof(Material));

    Assert.That(InteractiveWorldMapViewport.ResolveSourceMapMaterial(m1, m2, m3, m4), Is.SameAs(m1));
    Assert.That(InteractiveWorldMapViewport.ResolveSourceMapMaterial(null, m2, m3, m4), Is.SameAs(m2));
    Assert.That(InteractiveWorldMapViewport.ResolveSourceMapMaterial(null, null, m3, m4), Is.SameAs(m3));
    Assert.That(InteractiveWorldMapViewport.ResolveSourceMapMaterial(null, null, null, m4), Is.SameAs(m4));
    Assert.That(InteractiveWorldMapViewport.ResolveSourceMapMaterial(null, null, null, null), Is.Null);

    Assert.That(InteractiveWorldMapViewport.NeedsLargeMapWarmup(false, false), Is.True);
    Assert.That(InteractiveWorldMapViewport.NeedsLargeMapWarmup(true, false), Is.False);
    Assert.That(InteractiveWorldMapViewport.NeedsLargeMapWarmup(false, true), Is.False);
  }

  [Test]
  public void PrepareForOpen_AppliesPrivateShaderUniforms_GeneratesCircleSprite_UpdatesOnResize_AndDestroysCleanly()
  {
    var minimapGo = new GameObject("MinimapWithMat");
    var minimap = (Minimap)FormatterServices.GetUninitializedObject(typeof(Minimap));
    _harness.Registry.RegisterComponent(minimapGo, minimap);
    minimap.m_mode = Minimap.MapMode.Small;
    MinimapHasGeneratedField.SetValue(minimap, true);
    minimap.m_textureSize = 2048;
    minimap.m_pixelSize = 12f;
    typeof(Minimap).GetField("m_sharedMapDataFade", AnyMember)!.SetValue(minimap, 0.85f);
    minimap.m_mapTexture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
    typeof(Minimap).GetField("m_forestMaskTexture", AnyMember)!.SetValue(minimap, (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D)));
    typeof(Minimap).GetField("m_heightTexture", AnyMember)!.SetValue(minimap, (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D)));
    typeof(Minimap).GetField("m_fogTexture", AnyMember)!.SetValue(minimap, (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D)));
    typeof(Minimap).GetField("m_mapLargeShader", AnyMember)!.SetValue(minimap, (Material)FormatterServices.GetUninitializedObject(typeof(Material)));
    MinimapInstanceField.SetValue(null, minimap);

    var parent = new GameObject("Parent", typeof(RectTransform));
    var viewport = InteractiveWorldMapViewport.Attach(parent.transform, showSharedMapData: false);

    viewport.PrepareForOpen(new Vector3(0f, 0f, 0f));
    Assert.That(MaterialFloats.ContainsKey("_SharedFade"), Is.True);
    Assert.That(MaterialFloats["_SharedFade"], Is.EqualTo(0f));
    Assert.That(MaterialFloats.ContainsKey("_zoom"), Is.True);
    Assert.That(MaterialFloats.ContainsKey("_pixelSize"), Is.True);
    Assert.That(MaterialVectors.ContainsKey("_mapCenter"), Is.True);
    Assert.That(MaterialTextures.ContainsKey("_MainTex"), Is.True);
    Assert.That(MaterialTextures.ContainsKey("_MaskTex"), Is.True);
    Assert.That(MaterialTextures.ContainsKey("_HeightTex"), Is.True);
    Assert.That(MaterialTextures.ContainsKey("_FogTex"), Is.True);

    // Second open copies properties onto existing cloned material
    viewport.PrepareForOpen(new Vector3(120f, 0f, -240f));

    // Circle sprite created & cached
    var s1 = viewport.GetOrCreateCircleSprite();
    var s2 = viewport.GetOrCreateCircleSprite();
    Assert.That(s1, Is.Not.Null);
    Assert.That(s2, Is.SameAs(s1));

    // Viewport resize triggers Update -> RefreshTextureAndUniforms + OnViewportChanged
    var resizedEvents = 0;
    viewport.OnViewportChanged += () => resizedEvents++;
    viewport.ViewportRect!.sizeDelta = new Vector2(900f, 700f);
    _harness.StepUpdate(0.02f);
    Assert.That(resizedEvents, Is.GreaterThanOrEqualTo(1));

    // Clean destroy releases material, sprite, and texture
    UnityEngine.Object.Destroy(viewport.gameObject);
  }
}
