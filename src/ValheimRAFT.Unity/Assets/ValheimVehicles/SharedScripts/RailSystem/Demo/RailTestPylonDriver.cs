using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Unity-Editor-compatible pylon tower driver mirroring RailPylonTowerController:
  /// aims turret_pivot, extends ocean shafts down to seabed groundY, and drives
  /// dual non-crossing EitrTransferBeam LineRenderers with live EitrTransferBeamConfig updates.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public class RailTestPylonDriver : MonoBehaviour
  {
    private const float FallbackCoilHeight = 3.8f;
    private const float FallbackCoilHalfWidth = 0.45f;
    private const int StaticDetailVertices = 14;
    private const int VehicleDetailVertices = 24;
    private const float SecondaryBeamWidthScale = 0.65f;

    public Material? BeamMaterial;
    public EitrTransferBeamConfig BeamConfig = EitrTransferBeamConfig.CreateRailPylonPreset();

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

    public void EnsureInitialized(Material? sharedMaterial = null)
    {
      if (sharedMaterial != null)
      {
        BeamMaterial = sharedMaterial;
      }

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
    }

    public void SetBeamConfig(EitrTransferBeamConfig? config)
    {
      EnsureInitialized();
      BeamConfig = config != null ? config.Clone() : EitrTransferBeamConfig.CreateRailPylonPreset();
      BeamConfig.Sanitize();
      ApplyWidthProfile(_leftBeam, 1f);
      ApplyWidthProfile(_rightBeam, 1f);
      ApplyWidthProfile(_leftEitrBeam, SecondaryBeamWidthScale);
      ApplyWidthProfile(_rightEitrBeam, SecondaryBeamWidthScale);
    }

    public void AimTurret(Vector3? prevPoint, Vector3? nextPoint)
    {
      EnsureInitialized();
      if (_turretPivot == null) return;
      _turretPivot.rotation = RailPylonBeamMath.ComputeBisectedTurretRotation(
        transform.position,
        prevPoint,
        nextPoint);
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

    public void UpdateStaticBeams(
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

      var clamped = RailPylonBeamMath.ClampBeamEffectCount(effectCount);
      if (clamped <= 0)
      {
        SetBeamsEnabled(false);
        return;
      }

      GetExitAnchors(out var exit0, out var exit1);
      var pairs = RailPylonBeamMath.ResolveStaticSpanPairs(exit0, exit1, targetEntry0, targetEntry1);
      var jitter = BeamConfig.JitterAmplitude;

      ApplyStaticStream(_leftBeam, pairs.LeftStart, pairs.LeftEnd, primaryColor, time, StaticDetailVertices, jitter, phaseSeed);
      ApplyStaticStream(_rightBeam, pairs.RightStart, pairs.RightEnd, primaryColor, time, StaticDetailVertices, jitter, phaseSeed + 13.7f);
      if (clamped >= 2)
      {
        if (_leftEitrBeam != null)
          ApplyStaticStream(_leftEitrBeam, pairs.LeftStart, pairs.LeftEnd, secondaryColor, time, StaticDetailVertices, jitter * 1.15f, phaseSeed + 5.3f);
        if (_rightEitrBeam != null)
          ApplyStaticStream(_rightEitrBeam, pairs.RightStart, pairs.RightEnd, secondaryColor, time, StaticDetailVertices, jitter * 1.15f, phaseSeed + 19.1f);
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

      var clamped = RailPylonBeamMath.ClampBeamEffectCount(effectCount);
      if (clamped <= 0)
      {
        SetBeamsEnabled(false);
        return;
      }

      GetExitAnchors(out var exit0, out var exit1);
      var pairs = RailPylonBeamMath.ResolveVehicleSpanPairs(
        exit0, exit1,
        vehSide0End0, vehSide0End1,
        vehSide1End0, vehSide1End1,
        targetEntry0, targetEntry1);

      var jitter = Mathf.Max(BeamConfig.JitterAmplitude, 0.24f);
      ApplyVehicleStream(_leftBeam, pairs.LeftStart, pairs.LeftVehEntry, pairs.LeftVehExit, pairs.LeftEnd, primaryColor, time, jitter, phaseSeed);
      ApplyVehicleStream(_rightBeam, pairs.RightStart, pairs.RightVehEntry, pairs.RightVehExit, pairs.RightEnd, primaryColor, time, jitter, phaseSeed + 17.3f);
      if (clamped >= 2)
      {
        if (_leftEitrBeam != null)
          ApplyVehicleStream(_leftEitrBeam, pairs.LeftStart, pairs.LeftVehEntry, pairs.LeftVehExit, pairs.LeftEnd, secondaryColor, time, jitter * 1.15f, phaseSeed + 6.9f);
        if (_rightEitrBeam != null)
          ApplyVehicleStream(_rightEitrBeam, pairs.RightStart, pairs.RightVehEntry, pairs.RightVehExit, pairs.RightEnd, secondaryColor, time, jitter * 1.15f, phaseSeed + 23.5f);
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
      ApplyShaderProperties(lr, color, Mathf.Max(0.25f, Vector3.Distance(start, end)), phaseSeed);
    }

    private void ApplyVehicleStream(
      LineRenderer lr,
      Vector3 pylonAExit,
      Vector3 vehEntry,
      Vector3 vehExit,
      Vector3 pylonBEntry,
      Color color,
      float time,
      float jitter,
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
        jitter,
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
      ApplyShaderProperties(lr, color, spanLength, phaseSeed);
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

      var lr = beamObj.GetComponent<LineRenderer>();
      if (lr == null)
      {
        lr = beamObj.AddComponent<LineRenderer>();
      }

      if (lr == null)
      {
        throw new System.InvalidOperationException(
          $"Failed to add or find a LineRenderer on '{beamObj.name}'.");
      }

      lr.useWorldSpace = true;
      lr.textureMode = LineTextureMode.Stretch;
      lr.alignment = LineAlignment.View;
      lr.numCornerVertices = 2;
      lr.numCapVertices = 2;
      ApplyWidthProfile(lr, widthScale);
      lr.startColor = Color.white;
      lr.endColor = Color.white;
      lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      lr.receiveShadows = false;
      lr.sharedMaterial = ResolveBeamMaterial();
      lr.enabled = false;
      return lr;
    }

    private void ApplyWidthProfile(LineRenderer? lr, float widthScale)
    {
      if (lr == null) return;
      BeamConfig.GetWidthProfile(out var startW, out var midW, out var endW);
      lr.widthMultiplier = 1f;
      lr.widthCurve = new AnimationCurve(
        new Keyframe(0f, startW * widthScale),
        new Keyframe(0.5f, midW * widthScale),
        new Keyframe(1f, endW * widthScale));
    }

    private void ApplyShaderProperties(LineRenderer lr, Color color, float spanLength, float phaseSeed)
    {
      _propBlock ??= new MaterialPropertyBlock();
      var tilesX = Mathf.Max(0.5f, spanLength * BeamConfig.TextureTilingPerMeter);

      lr.GetPropertyBlock(_propBlock);
      _propBlock.SetColor(EitrTransferBeamController.ColorShaderId, color);
      _propBlock.SetVector(
        EitrTransferBeamController.ScrollSpeedShaderId,
        new Vector4(BeamConfig.ScrollSpeed.x, BeamConfig.ScrollSpeed.y, 0f, 0f));
      _propBlock.SetFloat(EitrTransferBeamController.IntensityShaderId, BeamConfig.Intensity);
      _propBlock.SetFloat(EitrTransferBeamController.ContrastShaderId, BeamConfig.Contrast);
      _propBlock.SetFloat(EitrTransferBeamController.PulseSpeedShaderId, BeamConfig.PulseSpeed);
      _propBlock.SetFloat(EitrTransferBeamController.PulseWidthShaderId, BeamConfig.PulseWidth);
      _propBlock.SetFloat(EitrTransferBeamController.PulseIntensityShaderId, BeamConfig.PulseIntensity);
      _propBlock.SetFloat(EitrTransferBeamController.EdgeFadeShaderId, BeamConfig.EdgeFade);
      _propBlock.SetFloat(EitrTransferBeamController.RadialSoftnessShaderId, BeamConfig.RadialSoftness);
      _propBlock.SetFloat(EitrTransferBeamController.CoreOpacityShaderId, BeamConfig.CoreOpacity);
      _propBlock.SetVector(
        EitrTransferBeamController.MainTexStShaderId,
        new Vector4(tilesX, 1f, phaseSeed * 0.13f, 0f));
      lr.SetPropertyBlock(_propBlock);
    }

    private Material ResolveBeamMaterial()
    {
      if (BeamMaterial != null) return BeamMaterial;
      var shader = Shader.Find("Custom/EitrTransferBeam");
      if (shader == null)
      {
        shader = Shader.Find("Sprites/Default");
      }

      if (shader == null)
      {
        throw new System.InvalidOperationException(
          "Could not find 'Custom/EitrTransferBeam' or 'Sprites/Default' shader.");
      }

      BeamMaterial = new Material(shader);
      return BeamMaterial;
    }

    private void GetFallbackAnchors(out Vector3 left, out Vector3 right)
    {
      var basis = _turretPivot != null ? _turretPivot : transform;
      var center = transform.position + Vector3.up * FallbackCoilHeight;
      var side = basis.right * FallbackCoilHalfWidth;
      left = center - side;
      right = center + side;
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
}
