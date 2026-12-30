using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Prefabs;
using Zolantris.ModUtils;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Controls a pylon_tower instance (pooled route pylon, player-placed Rail Pylon Tower,
/// or a station's built-in pylon forwarder): aims turret_pivot along the bisected route
/// angle and drives dual non-crossing EitrTransferBeam LineRenderers through its coil anchors.
/// </summary>
public sealed class RailPylonTowerController : MonoBehaviour
{
  private const float FallbackCoilHeight = 3.8f;
  private const float FallbackCoilHalfWidth = 0.45f;
  private const int StaticDetailVertices = 14;
  private const int VehicleDetailVertices = 24;
  private const float StaticJitterAmplitude = 0.18f;
  private const float VehicleJitterAmplitude = 0.24f;
  private const float SecondaryBeamWidthScale = 0.65f;

  private static readonly EitrTransferBeamConfig DefaultRailBeamPreset = EitrTransferBeamConfig.CreateRailPylonPreset();
  private static Material? _sharedBeamMaterial;

  static RailPylonTowerController()
  {
    EitrTransferBeamController.OnBeamRenderQueueChanged += ApplyRuntimeBeamRenderQueue;
  }

  private static void ApplyRuntimeBeamRenderQueue(int renderQueue)
  {
    if (_sharedBeamMaterial != null)
    {
      _sharedBeamMaterial.renderQueue = renderQueue;
    }
  }

  private EitrTransferBeamConfig _beamConfig = DefaultRailBeamPreset.Clone();

  private Transform? _turretPivot;
  private Transform? _shaftTemplate;
  private float _shaftSegmentHeight = RailPylonShaftMath.DefaultShaftHeight;
  private readonly List<GameObject> _extensionShafts = new();
  private Transform? _coilEntryLeft;
  private Transform? _coilExitLeft;
  private Transform? _coilEntryRight;
  private Transform? _coilExitRight;

  private LineRenderer? _leftBeam;
  private LineRenderer? _rightBeam;
  private LineRenderer? _leftEitrBeam;
  private LineRenderer? _rightEitrBeam;
  private readonly Vector3[] _beamBuffer = new Vector3[VehicleDetailVertices];
  private MaterialPropertyBlock? _propBlock;
  private bool _initialized;

  private void Awake()
  {
    EnsureInitialized();
  }

  public void EnsureInitialized()
  {
    if (_initialized) return;
    _initialized = true;

    _turretPivot = FindDescendant(transform, "turret_pivot");
    _shaftTemplate = FindDescendant(transform, "pylon_shaft");
    _shaftSegmentHeight = ResolveShaftSegmentHeight(_shaftTemplate);
    if (_turretPivot != null)
    {
      _coilEntryLeft = _turretPivot.Find("coil_entry_left");
      _coilExitLeft = _turretPivot.Find("coil_exit_left");
      _coilEntryRight = _turretPivot.Find("coil_entry_right");
      _coilExitRight = _turretPivot.Find("coil_exit_right");
    }

    _leftBeam = CreateBeamRenderer("PylonBeam_Left", 1f);
    _rightBeam = CreateBeamRenderer("PylonBeam_Right", 1f);
    _leftEitrBeam = CreateBeamRenderer("PylonBeam_LeftEitr", SecondaryBeamWidthScale);
    _rightEitrBeam = CreateBeamRenderer("PylonBeam_RightEitr", SecondaryBeamWidthScale);
    FixUnsupportedShaders();
  }

  public EitrTransferBeamConfig BeamConfig => _beamConfig;

  public void SetBeamConfig(EitrTransferBeamConfig? config)
  {
    _beamConfig = config != null ? config.Clone() : DefaultRailBeamPreset.Clone();
    _beamConfig.Sanitize();
    ApplyWidthProfile(_leftBeam, 1f);
    ApplyWidthProfile(_rightBeam, 1f);
    ApplyWidthProfile(_leftEitrBeam, SecondaryBeamWidthScale);
    ApplyWidthProfile(_rightEitrBeam, SecondaryBeamWidthScale);
  }

  private void FixUnsupportedShaders()
  {
    var fallbackShader = LoadValheimAssets.CustomPieceShader != null
      ? LoadValheimAssets.CustomPieceShader
      : Shader.Find("Custom/Piece");
    if (fallbackShader == null) return;

    var renderers = GetComponentsInChildren<Renderer>(true);
    for (var i = 0; i < renderers.Length; i++)
    {
      var renderer = renderers[i];
      if (renderer == null || renderer is LineRenderer) continue;

      var mats = renderer.sharedMaterials;
      if (mats == null || mats.Length == 0) continue;

      var changed = false;
      for (var m = 0; m < mats.Length; m++)
      {
        var mat = mats[m];
        if (mat == null)
        {
          mats[m] = new Material(fallbackShader);
          changed = true;
          continue;
        }

        var shader = mat.shader;
        if (shader == null ||
            !shader.isSupported ||
            shader.name == "Hidden/InternalErrorShader" ||
            shader.name.StartsWith("Universal Render Pipeline"))
        {
          var fixedMat = new Material(mat) { shader = fallbackShader };
          mats[m] = fixedMat;
          changed = true;
        }
      }

      if (changed)
      {
        renderer.sharedMaterials = mats;
      }
    }
  }

  public void AimTurret(Vector3? prevPoint, Vector3? nextPoint)
  {
    EnsureInitialized();
    if (_turretPivot == null) return;

    var rot = RailPylonBeamMath.ComputeBisectedTurretRotation(transform.position, prevPoint, nextPoint);
    _turretPivot.rotation = rot;
  }

  public void GetExitAnchors(out Vector3 leftExit, out Vector3 rightExit)
  {
    EnsureInitialized();
    if (_coilExitLeft != null && _coilExitRight != null)
    {
      leftExit = _coilExitLeft.position;
      rightExit = _coilExitRight.position;
      return;
    }

    GetFallbackAnchors(out leftExit, out rightExit);
  }

  public void GetEntryAnchors(out Vector3 leftEntry, out Vector3 rightEntry)
  {
    EnsureInitialized();
    if (_coilEntryLeft != null && _coilEntryRight != null)
    {
      leftEntry = _coilEntryLeft.position;
      rightEntry = _coilEntryRight.position;
      return;
    }

    GetFallbackAnchors(out leftEntry, out rightEntry);
  }

  public void SetBeamsEnabled(bool enabled)
  {
    if (_leftBeam != null) _leftBeam.enabled = enabled;
    if (_rightBeam != null) _rightBeam.enabled = enabled;
    if (_leftEitrBeam != null) _leftEitrBeam.enabled = enabled;
    if (_rightEitrBeam != null) _rightEitrBeam.enabled = enabled;
  }

  public void UpdateOceanShaftExtensions(float groundY)
  {
    EnsureInitialized();
    if (_shaftTemplate == null)
    {
      ClearOceanShaftExtensions();
      return;
    }

    var count = RailPylonShaftMath.ComputeExtensionShaftCount(
      transform.position.y,
      groundY,
      _shaftSegmentHeight);

    while (_extensionShafts.Count < count)
    {
      var clone = Instantiate(_shaftTemplate.gameObject, transform, false);
      clone.name = $"pylon_shaft_ext_{_extensionShafts.Count}";
      var colliders = clone.GetComponentsInChildren<Collider>(true);
      for (var c = 0; c < colliders.Length; c++)
      {
        if (colliders[c] != null) Destroy(colliders[c]);
      }
      clone.SetActive(false);
      _extensionShafts.Add(clone);
    }

    var baseLocalPos = _shaftTemplate.localPosition;
    var baseLocalRot = _shaftTemplate.localRotation;
    var baseLocalScale = _shaftTemplate.localScale;

    for (var i = 0; i < count; i++)
    {
      var seg = _extensionShafts[i];
      if (seg == null) continue;
      seg.SetActive(true);
      seg.transform.localPosition = new Vector3(
        baseLocalPos.x,
        RailPylonShaftMath.ComputeExtensionShaftLocalY(i, 0f, _shaftSegmentHeight),
        baseLocalPos.z);
      seg.transform.localRotation = baseLocalRot;
      seg.transform.localScale = baseLocalScale;
    }

    for (var i = count; i < _extensionShafts.Count; i++)
    {
      if (_extensionShafts[i] != null && _extensionShafts[i].activeSelf)
      {
        _extensionShafts[i].SetActive(false);
      }
    }
  }

  public void ClearOceanShaftExtensions()
  {
    for (var i = 0; i < _extensionShafts.Count; i++)
    {
      if (_extensionShafts[i] != null && _extensionShafts[i].activeSelf)
      {
        _extensionShafts[i].SetActive(false);
      }
    }
  }

  private static float ResolveShaftSegmentHeight(Transform? shaftTemplate)
  {
    if (shaftTemplate == null) return RailPylonShaftMath.DefaultShaftHeight;

    var mf = shaftTemplate.GetComponentInChildren<MeshFilter>(true);
    if (mf != null && mf.sharedMesh != null)
    {
      var meshHeight = mf.sharedMesh.bounds.size.y * Mathf.Abs(shaftTemplate.localScale.y);
      if (meshHeight > 0.1f && !float.IsNaN(meshHeight) && !float.IsInfinity(meshHeight))
      {
        return meshHeight;
      }
    }

    return RailPylonShaftMath.DefaultShaftHeight;
  }

  public void UpdateStaticBeams(
    Vector3 targetEntry0,
    Vector3 targetEntry1,
    Color primaryColor,
    Color secondaryColor,
    int effectCount,
    float time,
    bool highDetail,
    float phaseSeed)
  {
    EnsureInitialized();
    if (_leftBeam == null || _rightBeam == null) return;

    var clampedEffects = RailPylonBeamMath.ClampBeamEffectCount(effectCount);
    if (clampedEffects <= 0)
    {
      SetBeamsEnabled(false);
      return;
    }

    GetExitAnchors(out var exit0, out var exit1);
    var pairs = RailPylonBeamMath.ResolveStaticSpanPairs(exit0, exit1, targetEntry0, targetEntry1);

    var vertCount = highDetail ? StaticDetailVertices : 2;
    var jitter = highDetail ? StaticJitterAmplitude : 0f;

    ApplyStaticStream(_leftBeam, pairs.LeftStart, pairs.LeftEnd, primaryColor, time, vertCount, jitter, phaseSeed);
    ApplyStaticStream(_rightBeam, pairs.RightStart, pairs.RightEnd, primaryColor, time, vertCount, jitter, phaseSeed + 13.7f);
    if (clampedEffects >= 2)
    {
      if (_leftEitrBeam != null)
        ApplyStaticStream(_leftEitrBeam, pairs.LeftStart, pairs.LeftEnd, secondaryColor, time, vertCount, jitter * 1.15f, phaseSeed + 5.3f);
      if (_rightEitrBeam != null)
        ApplyStaticStream(_rightEitrBeam, pairs.RightStart, pairs.RightEnd, secondaryColor, time, vertCount, jitter * 1.15f, phaseSeed + 19.1f);
    }
    else
    {
      if (_leftEitrBeam != null) _leftEitrBeam.enabled = false;
      if (_rightEitrBeam != null) _rightEitrBeam.enabled = false;
    }
  }

  public void UpdateVehicleExpandedBeams(
    Vector3 vehSide0End0,
    Vector3 vehSide0End1,
    Vector3 vehSide1End0,
    Vector3 vehSide1End1,
    Vector3 targetEntry0,
    Vector3 targetEntry1,
    Color primaryColor,
    Color secondaryColor,
    int effectCount,
    float time,
    float phaseSeed)
  {
    EnsureInitialized();
    if (_leftBeam == null || _rightBeam == null) return;

    var clampedEffects = RailPylonBeamMath.ClampBeamEffectCount(effectCount);
    if (clampedEffects <= 0)
    {
      SetBeamsEnabled(false);
      return;
    }

    GetExitAnchors(out var exit0, out var exit1);
    var pairs = RailPylonBeamMath.ResolveVehicleSpanPairs(
      exit0,
      exit1,
      vehSide0End0,
      vehSide0End1,
      vehSide1End0,
      vehSide1End1,
      targetEntry0,
      targetEntry1);

    ApplyVehicleStream(_leftBeam, pairs.LeftStart, pairs.LeftVehEntry, pairs.LeftVehExit, pairs.LeftEnd, primaryColor, time, phaseSeed);
    ApplyVehicleStream(_rightBeam, pairs.RightStart, pairs.RightVehEntry, pairs.RightVehExit, pairs.RightEnd, primaryColor, time, phaseSeed + 17.3f);
    if (clampedEffects >= 2)
    {
      if (_leftEitrBeam != null)
        ApplyVehicleStream(_leftEitrBeam, pairs.LeftStart, pairs.LeftVehEntry, pairs.LeftVehExit, pairs.LeftEnd, secondaryColor, time, phaseSeed + 6.9f);
      if (_rightEitrBeam != null)
        ApplyVehicleStream(_rightEitrBeam, pairs.RightStart, pairs.RightVehEntry, pairs.RightVehExit, pairs.RightEnd, secondaryColor, time, phaseSeed + 23.5f);
    }
    else
    {
      if (_leftEitrBeam != null) _leftEitrBeam.enabled = false;
      if (_rightEitrBeam != null) _rightEitrBeam.enabled = false;
    }
  }

  private void ApplyStaticStream(
    LineRenderer lr,
    Vector3 start,
    Vector3 end,
    Color color,
    float time,
    int vertCount,
    float jitter,
    float phaseSeed)
  {
    var written = RailPylonBeamMath.FillStaticBeam(_beamBuffer, vertCount, start, end, time, jitter, phaseSeed);
    if (written < 2)
    {
      lr.enabled = false;
      return;
    }

    lr.enabled = true;
    if (lr.positionCount != written) lr.positionCount = written;
    lr.SetPositions(_beamBuffer);
    var spanLength = Mathf.Max(0.25f, Vector3.Distance(start, end));
    ApplyBeamShaderProperties(lr, color, spanLength, phaseSeed);
  }

  private void ApplyVehicleStream(
    LineRenderer lr,
    Vector3 pylonAExit,
    Vector3 vehEntry,
    Vector3 vehExit,
    Vector3 pylonBEntry,
    Color color,
    float time,
    float phaseSeed)
  {
    var written = RailPylonBeamMath.FillVehicleExpandedBeam(
      _beamBuffer,
      VehicleDetailVertices,
      pylonAExit,
      vehEntry,
      vehExit,
      pylonBEntry,
      time,
      VehicleJitterAmplitude,
      phaseSeed);

    if (written < 4)
    {
      lr.enabled = false;
      return;
    }

    lr.enabled = true;
    if (lr.positionCount != written) lr.positionCount = written;
    lr.SetPositions(_beamBuffer);
    var spanLength = Mathf.Max(
      0.25f,
      Vector3.Distance(pylonAExit, vehEntry) +
      Vector3.Distance(vehEntry, vehExit) +
      Vector3.Distance(vehExit, pylonBEntry));
    ApplyBeamShaderProperties(lr, color, spanLength, phaseSeed);
  }

  private void GetFallbackAnchors(out Vector3 left, out Vector3 right)
  {
    var basis = _turretPivot != null ? _turretPivot : transform;
    var center = transform.position + Vector3.up * FallbackCoilHeight;
    var side = basis.right * FallbackCoilHalfWidth;
    left = center - side;
    right = center + side;
  }

  private LineRenderer CreateBeamRenderer(string childName, float widthScale)
  {
    var existing = transform.Find(childName);
    GameObject beamObj;
    if (existing != null)
    {
      beamObj = existing.gameObject;
    }
    else
    {
      beamObj = new GameObject(childName);
      beamObj.transform.SetParent(transform, false);
    }

    var lr = beamObj.GetComponent<LineRenderer>() ?? beamObj.AddComponent<LineRenderer>();
    lr.useWorldSpace = true;
    lr.textureMode = LineTextureMode.Stretch;
    lr.alignment = LineAlignment.View;
    lr.numCornerVertices = 2;
    lr.numCapVertices = 2;
    ApplyWidthProfile(lr, widthScale);
    // Keep vertex color white so _Color in MaterialPropertyBlock isn't squared by i.color
    lr.startColor = Color.white;
    lr.endColor = Color.white;
    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    lr.receiveShadows = false;
    lr.sortingOrder = EitrTransferBeamController.BeamSortingOrder;
    lr.sharedMaterial = GetSharedBeamMaterial();
    lr.enabled = false;
    return lr;
  }

  private void ApplyWidthProfile(LineRenderer? lr, float widthScale)
  {
    if (lr == null) return;
    _beamConfig.GetWidthProfile(out var startW, out var midW, out var endW);
    lr.widthMultiplier = 1f;
    lr.widthCurve = new AnimationCurve(
      new Keyframe(0f, startW * widthScale),
      new Keyframe(0.5f, midW * widthScale),
      new Keyframe(1f, endW * widthScale));
  }

  private void ApplyBeamShaderProperties(LineRenderer lr, Color color, float spanLength, float phaseSeed)
  {
    _propBlock ??= new MaterialPropertyBlock();
    var preset = _beamConfig;
    var tilesX = Mathf.Max(0.5f, spanLength * preset.TextureTilingPerMeter);

    lr.GetPropertyBlock(_propBlock);
    _propBlock.SetColor(EitrTransferBeamController.ColorShaderId, color);
    _propBlock.SetVector(
      EitrTransferBeamController.ScrollSpeedShaderId,
      new Vector4(preset.ScrollSpeed.x, preset.ScrollSpeed.y, 0f, 0f));
    _propBlock.SetFloat(EitrTransferBeamController.IntensityShaderId, preset.Intensity);
    _propBlock.SetFloat(EitrTransferBeamController.ContrastShaderId, preset.Contrast);
    _propBlock.SetFloat(EitrTransferBeamController.PulseSpeedShaderId, preset.PulseSpeed);
    _propBlock.SetFloat(EitrTransferBeamController.PulseWidthShaderId, preset.PulseWidth);
    _propBlock.SetFloat(EitrTransferBeamController.PulseIntensityShaderId, preset.PulseIntensity);
    _propBlock.SetFloat(EitrTransferBeamController.EdgeFadeShaderId, preset.EdgeFade);
    _propBlock.SetFloat(EitrTransferBeamController.RadialSoftnessShaderId, preset.RadialSoftness);
    _propBlock.SetFloat(EitrTransferBeamController.CoreOpacityShaderId, preset.CoreOpacity);
    _propBlock.SetVector(
      EitrTransferBeamController.MainTexStShaderId,
      new Vector4(tilesX, 1f, phaseSeed * 0.13f, 0f));
    lr.SetPropertyBlock(_propBlock);
  }

  private static Material GetSharedBeamMaterial()
  {
    var targetQueue = EitrTransferBeamController.RuntimeBeamRenderQueue;
    if (_sharedBeamMaterial != null)
    {
      _sharedBeamMaterial.renderQueue = targetQueue;
      return _sharedBeamMaterial;
    }

    var sourceMat = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    if (sourceMat != null)
    {
      _sharedBeamMaterial = sourceMat.renderQueue == targetQueue
        ? sourceMat
        : new Material(sourceMat)
        {
          renderQueue = targetQueue
        };
      return _sharedBeamMaterial;
    }

    var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
    _sharedBeamMaterial = new Material(shader)
    {
      renderQueue = targetQueue
    };
    return _sharedBeamMaterial;
  }

  private static Transform? FindDescendant(Transform root, string targetName)
  {
    var direct = root.Find(targetName);
    if (direct != null) return direct;

    for (var i = 0; i < root.childCount; i++)
    {
      var found = FindDescendant(root.GetChild(i), targetName);
      if (found != null) return found;
    }

    return null;
  }
}
