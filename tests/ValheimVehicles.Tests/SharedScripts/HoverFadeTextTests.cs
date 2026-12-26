using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class HoverFadeTextTests
{
  private static readonly FieldInfo DefaultArialSdfField =
    typeof(HoverFadeText).GetField("s_DefaultArialSdf", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo FontAssetMaterialField =
    typeof(TMP_FontAsset).GetField("m_Material", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private bool _prevHasHudEnabled;

  private static Camera? _fakeMainCamera;
  private static TMP_FontAsset? _fakeDefaultFontAsset;
  private static Font? _fakeArialFont;
  private static TMP_FontAsset? _fakeCreatedFontAsset;
  private static readonly List<string> Warnings = new();
  private static readonly List<Transform> LookAtTargets = new();
  private static readonly Dictionary<Material, bool> MaterialInstancing = new();
  private static readonly Dictionary<TMP_Text, TMP_FontAsset?> TmpFonts = new();
  private static readonly Dictionary<TMP_Text, Material?> TmpFontMaterials = new();
  private static readonly Dictionary<TMP_Text, Color> TmpColors = new();
  private static readonly Dictionary<TMP_Text, List<OTL_FeatureTag>?> TmpFontFeatures = new();
  private static readonly Dictionary<TMP_Text, float> TmpOutlineWidths = new();
  private static readonly Dictionary<TMP_Text, string> TmpTexts = new();

  [SetUp]
  public void SetUp()
  {
    _prevHasHudEnabled = HoverFadeText.hasHudEnabled;
    HoverFadeText.hasHudEnabled = true;
    DefaultArialSdfField.SetValue(null, null);

    _fakeMainCamera = null;
    _fakeDefaultFontAsset = null;
    _fakeArialFont = null;
    _fakeCreatedFontAsset = null;
    Warnings.Clear();
    LookAtTargets.Clear();
    MaterialInstancing.Clear();
    TmpFonts.Clear();
    TmpFontMaterials.Clear();
    TmpColors.Clear();
    TmpFontFeatures.Clear();
    TmpOutlineWidths.Clear();
    TmpTexts.Clear();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.hoverfadetext.{Guid.NewGuid():N}");
    PatchTmpAndUnityForHeadless();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    HoverFadeText.hasHudEnabled = _prevHasHudEnabled;
    DefaultArialSdfField.SetValue(null, null);
    _fakeMainCamera = null;
    _fakeDefaultFontAsset = null;
    _fakeArialFont = null;
    _fakeCreatedFontAsset = null;
    Warnings.Clear();
    LookAtTargets.Clear();
    MaterialInstancing.Clear();
    TmpFonts.Clear();
    TmpFontMaterials.Clear();
    TmpColors.Clear();
    TmpFontFeatures.Clear();
    TmpOutlineWidths.Clear();
    TmpTexts.Clear();
    _unity.Dispose();
  }

  private void PatchTmpAndUnityForHeadless()
  {
    void PatchSkip(Type type, string methodName, Type[]? paramTypes = null)
    {
      var method = paramTypes != null
        ? AccessTools.Method(type, methodName, paramTypes)
        : AccessTools.DeclaredMethod(type, methodName);
      if (method != null)
      {
        _harmony.Patch(
          method,
          prefix: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(SkipPrefix)),
          transpiler: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(StripOriginalBody)));
      }
    }

    void PatchProp(Type type, string propName, string? getterName, string? setterName)
    {
      if (getterName != null)
      {
        var getter = AccessTools.PropertyGetter(type, propName);
        if (getter != null)
        {
          _harmony.Patch(
            getter,
            prefix: new HarmonyMethod(typeof(HoverFadeTextTests), getterName),
            transpiler: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(StripOriginalBody)));
        }
      }
      if (setterName != null)
      {
        var setter = AccessTools.PropertySetter(type, propName);
        if (setter != null)
        {
          _harmony.Patch(
            setter,
            prefix: new HarmonyMethod(typeof(HoverFadeTextTests), setterName),
            transpiler: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(StripOriginalBody)));
        }
      }
    }

    void PatchMethod(MethodBase? target, string prefixName)
    {
      if (target != null)
      {
        _harmony.Patch(
          target,
          prefix: new HarmonyMethod(typeof(HoverFadeTextTests), prefixName),
          transpiler: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(StripOriginalBody)));
      }
    }

    PatchSkip(typeof(TextMeshPro), "Awake");
    PatchSkip(typeof(TextMeshPro), "OnEnable");
    PatchSkip(typeof(TextMeshPro), "OnDisable");
    PatchSkip(typeof(TextMeshPro), "SetAllDirty");
    PatchSkip(typeof(TextMeshPro), "SetLayoutDirty");
    PatchSkip(typeof(TextMeshPro), "SetVerticesDirty");
    PatchSkip(typeof(TextMeshPro), "SetMaterialDirty");
    PatchSkip(typeof(TextMeshPro), "Rebuild", new[] { typeof(UnityEngine.UI.CanvasUpdate) });

    PatchProp(typeof(TMP_Settings), nameof(TMP_Settings.defaultFontAsset), nameof(GetDefaultFontAsset), null);
    PatchMethod(AccessTools.Method(typeof(Resources), nameof(Resources.GetBuiltinResource), new[] { typeof(Type), typeof(string) }), nameof(GetBuiltinResource));
    PatchMethod(AccessTools.Method(typeof(TMP_FontAsset), nameof(TMP_FontAsset.CreateFontAsset), new[] { typeof(Font) }), nameof(CreateFontAsset));
    PatchProp(typeof(Material), nameof(Material.enableInstancing), null, nameof(SetMaterialInstancing));
    PatchProp(typeof(TMP_Asset), nameof(TMP_Asset.material), nameof(GetFontAssetMaterial), null);

    PatchProp(typeof(TMP_Text), nameof(TMP_Text.font), nameof(GetTmpFont), nameof(SetTmpFont));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.fontMaterial), nameof(GetTmpFontMaterial), nameof(SetTmpFontMaterial));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.color), nameof(GetTmpColor), nameof(SetTmpColor));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.fontFeatures), nameof(GetTmpFontFeatures), nameof(SetTmpFontFeatures));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.outlineWidth), nameof(GetTmpOutlineWidth), nameof(SetTmpOutlineWidth));
    PatchProp(typeof(TMP_Text), nameof(TMP_Text.text), nameof(GetTmpText), nameof(SetTmpText));
    var setOutlineThickness = AccessTools.Method(typeof(TextMeshPro), "SetOutlineThickness", new[] { typeof(float) });
    if (setOutlineThickness != null)
    {
      _harmony.Patch(setOutlineThickness, prefix: new HarmonyMethod(typeof(HoverFadeTextTests), nameof(SkipOutlineThickness)));
    }

    PatchProp(typeof(Camera), nameof(Camera.main), nameof(GetMainCamera), null);
    PatchMethod(AccessTools.Method(typeof(Transform), nameof(Transform.LookAt), new[] { typeof(Transform) }), nameof(Transform_LookAt));
    PatchMethod(AccessTools.Method(typeof(Debug), nameof(Debug.LogWarning), new[] { typeof(object) }), nameof(CaptureWarning));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool SkipPrefix() => false;

  private static bool GetDefaultFontAsset(ref TMP_FontAsset? __result)
  {
    __result = _fakeDefaultFontAsset;
    return false;
  }

  private static bool GetBuiltinResource(Type type, string path, ref UnityEngine.Object? __result)
  {
    __result = type == typeof(Font) && path == "Arial.ttf" ? _fakeArialFont : null;
    return false;
  }

  private static bool CreateFontAsset(Font font, ref TMP_FontAsset? __result)
  {
    __result = _fakeCreatedFontAsset;
    return false;
  }

  private static bool SetMaterialInstancing(Material __instance, bool value)
  {
    MaterialInstancing[__instance] = value;
    return false;
  }

  private static bool GetFontAssetMaterial(TMP_Asset __instance, ref Material? __result)
  {
    __result = __instance is TMP_FontAsset ? (Material?)FontAssetMaterialField.GetValue(__instance) : null;
    return false;
  }

  private static bool GetTmpFont(TMP_Text __instance, ref TMP_FontAsset? __result)
  {
    TmpFonts.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFont(TMP_Text __instance, TMP_FontAsset? value)
  {
    TmpFonts[__instance] = value;
    return false;
  }

  private static bool GetTmpFontMaterial(TMP_Text __instance, ref Material? __result)
  {
    TmpFontMaterials.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFontMaterial(TMP_Text __instance, Material? value)
  {
    TmpFontMaterials[__instance] = value;
    return false;
  }

  private static bool GetTmpColor(TMP_Text __instance, ref Color __result)
  {
    __result = TmpColors.TryGetValue(__instance, out var c) ? c : Color.white;
    return false;
  }

  private static bool SetTmpColor(TMP_Text __instance, Color value)
  {
    TmpColors[__instance] = value;
    return false;
  }

  private static bool GetTmpFontFeatures(TMP_Text __instance, ref List<OTL_FeatureTag>? __result)
  {
    TmpFontFeatures.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetTmpFontFeatures(TMP_Text __instance, List<OTL_FeatureTag>? value)
  {
    TmpFontFeatures[__instance] = value;
    return false;
  }

  private static bool GetTmpOutlineWidth(TMP_Text __instance, ref float __result)
  {
    __result = TmpOutlineWidths.TryGetValue(__instance, out var w) ? w : 0f;
    return false;
  }

  private static bool SkipOutlineThickness() => false;

  private static bool SetTmpOutlineWidth(TMP_Text __instance, float value)
  {
    TmpOutlineWidths[__instance] = value;
    return false;
  }

  private static bool GetTmpText(TMP_Text __instance, ref string __result)
  {
    __result = TmpTexts.TryGetValue(__instance, out var t) ? t : string.Empty;
    return false;
  }

  private static bool SetTmpText(TMP_Text __instance, string value)
  {
    TmpTexts[__instance] = value;
    return false;
  }

  private static bool GetMainCamera(ref Camera? __result)
  {
    __result = _fakeMainCamera;
    return false;
  }

  private static bool Transform_LookAt(Transform target)
  {
    LookAtTargets.Add(target);
    return false;
  }

  private static bool CaptureWarning(object message)
  {
    Warnings.Add(message?.ToString() ?? string.Empty);
    return false;
  }

  private TMP_FontAsset CreateFakeFontAsset(string name, out Material mat)
  {
    var fontAsset = (TMP_FontAsset)RuntimeHelpers.GetUninitializedObject(typeof(TMP_FontAsset));
    _unity.Registry.SetName(fontAsset, name);
    mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    _unity.Registry.SetName(mat, $"{name}_Mat");
    FontAssetMaterialField.SetValue(fontAsset, mat);
    return fontAsset;
  }

  private Camera CreateMainCamera(Vector3 position)
  {
    var camGo = new GameObject("MainCamera");
    camGo.transform.position = position;
    var cam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    _unity.Registry.RegisterComponent(camGo, cam);
    _fakeMainCamera = cam;
    return cam;
  }

  [Test]
  public void CreateHoverFadeText_ParentsAndInitializesTextMeshProWithDefaultFont()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out var defaultMat);
    var parent = new GameObject("ParentObj");

    var hover = HoverFadeText.CreateHoverFadeText(parent.transform);

    Assert.That(hover.gameObject.name, Is.EqualTo("HoverFadeText"));
    Assert.That(hover.transform.parent, Is.SameAs(parent.transform));
    Assert.That(hover.transform.localPosition, Is.EqualTo(Vector3.zero));
    Assert.That(hover.transform.localRotation, Is.EqualTo(Quaternion.identity));
    Assert.That(hover.transform.localScale, Is.EqualTo(Vector3.one));
    Assert.That(hover.gameObject.layer, Is.EqualTo(5)); // UI layer
    Assert.That(hover.textMeshPro, Is.Not.Null);
    Assert.That(hover.textMeshPro.font, Is.SameAs(_fakeDefaultFontAsset));
    Assert.That(hover.textMeshPro.fontMaterial, Is.SameAs(defaultMat));
    Assert.That(hover.textMeshPro.fontFeatures, Does.Contain(OTL_FeatureTag.kern));
    Assert.That(hover.textMeshPro.fontFeatures, Does.Contain(OTL_FeatureTag.liga));
    Assert.That(hover.textMeshPro.alignment, Is.EqualTo(TextAlignmentOptions.Center));
    Assert.That(hover.textMeshPro.extraPadding, Is.True);
    Assert.That(hover.textMeshPro.overflowMode, Is.EqualTo(TextOverflowModes.Overflow));
    Assert.That(hover.textMeshPro.fontStyle, Is.EqualTo(FontStyles.Bold | FontStyles.SmallCaps));
    Assert.That(hover.textMeshPro.outlineWidth, Is.EqualTo(0.136f).Within(1e-5f));
    Assert.That(hover.textMeshPro.fontSize, Is.EqualTo(4f));
    Assert.That(Warnings, Is.Empty);
  }

  [Test]
  public void Awake_FallsBackToBuiltinArialFont_CachesAndEnablesInstancing()
  {
    _fakeDefaultFontAsset = null;
    _fakeArialFont = (Font)FormatterServices.GetUninitializedObject(typeof(Font));
    _fakeCreatedFontAsset = CreateFakeFontAsset("ArialSDF", out var arialMat);

    var first = HoverFadeText.CreateHoverFadeText();
    var second = HoverFadeText.CreateHoverFadeText();

    Assert.That(first.textMeshPro.font, Is.SameAs(_fakeCreatedFontAsset));
    Assert.That(first.textMeshPro.fontMaterial, Is.SameAs(arialMat));
    Assert.That(MaterialInstancing[arialMat], Is.True);
    Assert.That(second.textMeshPro.font, Is.SameAs(_fakeCreatedFontAsset));
    Assert.That(Warnings, Is.Empty);
  }

  [Test]
  public void Awake_WhenNoFontAssetAvailable_LogsWarning()
  {
    _fakeDefaultFontAsset = null;
    _fakeArialFont = null;

    var hover = HoverFadeText.CreateHoverFadeText();

    Assert.That(hover.textMeshPro.font, Is.Null);
    Assert.That(Warnings, Has.Count.EqualTo(1));
    Assert.That(Warnings[0], Does.Contain("Could not resolve a TMP_FontAsset"));
  }

  [Test]
  public void Awake_SkipsDefaultFontLookup_WhenFontAssetFieldAssigned()
  {
    var customFont = CreateFakeFontAsset("CustomFont", out _);
    var go = new GameObject("HoverCustom");
    go.SetActive(false);
    var hover = go.AddComponent<HoverFadeText>();
    hover.fontAsset = customFont;

    go.SetActive(true);

    Assert.That(hover.textMeshPro, Is.Not.Null);
    Assert.That(Warnings, Is.Empty);
  }

  [Test]
  public void SettersAndTimerHelpers_ManageTextFadeTimerAndVisibility()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out _);
    var hover = HoverFadeText.CreateHoverFadeText();

    hover.SetText("Anchor Deployed");
    hover.SetFadeTime(5f);
    hover.timePassedSinceStateUpdate = 4.9f;

    Assert.That(hover.GetCurrentText(), Is.EqualTo("Anchor Deployed"));
    Assert.That(hover.hideTextTimer, Is.EqualTo(5f));
    Assert.That(hover.ShouldHideAfterLastStateUpdate(), Is.False);

    hover.timePassedSinceStateUpdate = 5f;
    Assert.That(hover.ShouldHideAfterLastStateUpdate(), Is.True);

    hover.ResetHoverTimer();
    Assert.That(hover.timePassedSinceStateUpdate, Is.EqualTo(0f));

    // Zero fade timer disables auto-hiding.
    hover.SetFadeTime(0f);
    hover.timePassedSinceStateUpdate = 999f;
    Assert.That(hover.ShouldHideAfterLastStateUpdate(), Is.False);
  }

  [Test]
  public void ShowAndHide_ToggleActiveStateCoroutineAndResetTimer()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out _);
    CreateMainCamera(new Vector3(0f, 0f, -5f));
    var hover = HoverFadeText.CreateHoverFadeText();
    hover.SetText("Hello");
    hover.SetFadeTime(2f);
    hover.timePassedSinceStateUpdate = 1.5f;

    hover.Show();
    Assert.That(hover.gameObject.activeSelf, Is.True);
    Assert.That(hover.IsVisible(), Is.True);
    Assert.That(hover.timePassedSinceStateUpdate, Is.EqualTo(0.02f).Within(1e-4f).Or.EqualTo(0f));

    hover.Hide();
    Assert.That(hover.gameObject.activeSelf, Is.False);
    Assert.That(hover.IsVisible(), Is.False);

    // Calling Hide when already inactive is safe.
    Assert.DoesNotThrow(() => hover.Hide());
  }

  [Test]
  public void UpdateText_UpdatesTextLooksAtCameraFadesAndHidesWhenExpired()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out _);
    var cam = CreateMainCamera(new Vector3(0f, 2f, -10f));
    var hover = HoverFadeText.CreateHoverFadeText();
    hover.SetText("Sail Speed: Full");
    hover.SetFadeTime(10f);

    hover.Show();

    // First synchronous tick runs at t = 0, then WaitForFixedUpdate advances by 0.02s.
    Assert.That(hover.textMeshPro.text, Is.EqualTo("Sail Speed: Full"));
    Assert.That(LookAtTargets, Does.Contain(cam.transform));
    Assert.That(hover.IsVisible(), Is.True);

    // Advance into fading portion (past fade threshold, before expiry).
    hover.timePassedSinceStateUpdate = 5f;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(hover.textMeshPro.color.a, Is.GreaterThan(0f).And.LessThan(1f));
    Assert.That(hover.IsVisible(), Is.True);

    // Advance past hideTextTimer -> hides GameObject and stops coroutine.
    hover.timePassedSinceStateUpdate = 10f;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(hover.gameObject.activeSelf, Is.False);
    Assert.That(hover.IsVisible(), Is.False);
  }

  [Test]
  public void UpdateText_HidesImmediatelyWhenHudDisabledEmptyTextOrTextMeshNull()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out _);
    CreateMainCamera(Vector3.back * 5f);

    var hoverHudOff = HoverFadeText.CreateHoverFadeText();
    hoverHudOff.SetText("Test");
    HoverFadeText.hasHudEnabled = false;
    hoverHudOff.Show();
    Assert.That(hoverHudOff.gameObject.activeSelf, Is.False);
    Assert.That(hoverHudOff.IsVisible(), Is.False);

    HoverFadeText.hasHudEnabled = true;
    var hoverEmpty = HoverFadeText.CreateHoverFadeText();
    hoverEmpty.SetText(string.Empty);
    hoverEmpty.Show();
    Assert.That(hoverEmpty.gameObject.activeSelf, Is.False);

    var hoverNoTmp = HoverFadeText.CreateHoverFadeText();
    hoverNoTmp.SetText("Text");
    hoverNoTmp.textMeshPro = null!;
    hoverNoTmp.Show();
    Assert.That(hoverNoTmp.gameObject.activeSelf, Is.False);
  }

  [Test]
  public void UpdateText_YieldsWhenCannotUpdateOrNoMainCamera()
  {
    _fakeDefaultFontAsset = CreateFakeFontAsset("DefaultTMP", out _);
    var hover = HoverFadeText.CreateHoverFadeText();
    hover.SetText("Waiting");
    hover.canUpdate = false;
    _fakeMainCamera = null;

    var routine = hover.UpdateText();
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(routine.Current, Is.InstanceOf<WaitForFixedUpdate>());

    hover.canUpdate = true;
    routine = hover.UpdateText();
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(routine.Current, Is.InstanceOf<WaitForFixedUpdate>());
  }
}
