using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Controls a pylon_tower instance (pooled route pylon, player-placed Rail Pylon Tower,
/// or a station's built-in pylon forwarder): aims turret_pivot along the bisected route
/// angle and drives dual non-crossing lightning LineRenderers through its coil anchors.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class RailPylonTowerController : MonoBehaviour
{
  private const float FallbackCoilHeight = 3.8f;
  private const float FallbackCoilHalfWidth = 0.45f;
  private const int StaticDetailVertices = 14;
  private const int VehicleDetailVertices = 24;
  private const float StaticJitterAmplitude = 0.18f;
  private const float VehicleJitterAmplitude = 0.24f;
  private const int LightningSheetRows = 8;
  private static readonly int MainTexStId = Shader.PropertyToID("_MainTex_ST");

  private static Material? _sharedLightningMaterial;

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

    _leftBeam = CreateBeamRenderer("PylonBeam_Left", 0.22f);
    _rightBeam = CreateBeamRenderer("PylonBeam_Right", 0.22f);
    _leftEitrBeam = CreateBeamRenderer("PylonBeam_LeftEitr", 0.14f);
    _rightEitrBeam = CreateBeamRenderer("PylonBeam_RightEitr", 0.14f);
    FixUnsupportedShaders();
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
    lr.startColor = color;
    lr.endColor = color;
    ApplyLightningSheetFrame(lr, time, phaseSeed);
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
    lr.startColor = color;
    lr.endColor = color;
    ApplyLightningSheetFrame(lr, time, phaseSeed);
  }

  private void GetFallbackAnchors(out Vector3 left, out Vector3 right)
  {
    var basis = _turretPivot != null ? _turretPivot : transform;
    var center = transform.position + Vector3.up * FallbackCoilHeight;
    var side = basis.right * FallbackCoilHalfWidth;
    left = center - side;
    right = center + side;
  }

  private LineRenderer CreateBeamRenderer(string childName, float width)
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
    lr.startWidth = width;
    lr.endWidth = width;
    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    lr.receiveShadows = false;
    lr.sharedMaterial = GetSharedLightningMaterial();
    lr.enabled = false;
    return lr;
  }

  private void ApplyLightningSheetFrame(LineRenderer lr, float time, float phaseSeed)
  {
    _propBlock ??= new MaterialPropertyBlock();
    var row = Mathf.Abs(Mathf.FloorToInt(time * 10f + phaseSeed)) % LightningSheetRows;
    var invRows = 1f / LightningSheetRows;
    lr.GetPropertyBlock(_propBlock);
    _propBlock.SetVector(MainTexStId, new Vector4(1f, invRows, 0f, row * invRows));
    lr.SetPropertyBlock(_propBlock);
  }

  private static Material GetSharedLightningMaterial()
  {
    if (_sharedLightningMaterial != null) return _sharedLightningMaterial;

    if (LoadValheimVehicleAssets.LightningMaterial != null)
    {
      _sharedLightningMaterial = new Material(LoadValheimVehicleAssets.LightningMaterial)
      {
        mainTextureScale = new Vector2(1f, 1f / LightningSheetRows)
      };
    }
    else
    {
      _sharedLightningMaterial = new Material(Shader.Find("Sprites/Default"));
    }

    return _sharedLightningMaterial;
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
