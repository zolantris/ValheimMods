// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using PowerSystem.Config;
using Zolantris.ModUtils;
using PowerSystem.SharedScripts;

namespace PowerSystem.Services
{
  /// <summary>
  /// Pre-allocated pool of <see cref="EitrTransferBeamController"/> instances for rendering
  /// blue (charge) and green (drain/export) power transfer arcs between storage banks and vehicles.
  /// </summary>
  public class PowerTransferVisualPool : MonoBehaviour
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor.")]
    public PowerTransferVisualPool() {}

    public static bool ShouldUseChargePreset(bool isChargingVehicle)
    {
      return isChargingVehicle;
    }

    public static EitrTransferBeamConfig BuildConfiguredPreset(bool isChargingVehicle)
    {
      var preset = ShouldUseChargePreset(isChargingVehicle)
        ? EitrTransferBeamConfig.CreatePowerChargePreset()
        : EitrTransferBeamConfig.CreatePowerDrainPreset();

      var configuredColor = ShouldUseChargePreset(isChargingVehicle)
        ? PowerSystemConfig.PowerTransferBeam_ChargeColor?.Value ?? preset.Color
        : PowerSystemConfig.PowerTransferBeam_DrainColor?.Value ?? preset.Color;
      var widthScale = PowerSystemConfig.PowerTransferBeam_WidthScale?.Value ?? 1f;
      var opacityScale = PowerSystemConfig.PowerTransferBeam_Opacity?.Value ?? 1f;

      preset.Color = configuredColor;
      preset.StartWidth *= widthScale;
      preset.EndWidth *= widthScale;
      preset.CoreOpacity *= opacityScale;
      preset.Sanitize();
      return preset;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour preset cache refresh; preset building is covered by BuildConfiguredPreset.")]
    public void RefreshPresetsFromConfig()
    {
      _chargePreset = BuildConfiguredPreset(isChargingVehicle: true);
      _drainPreset = BuildConfiguredPreset(isChargingVehicle: false);
    }
    private const int DefaultMaxConcurrentBeams = 48;
    private static PowerTransferVisualPool? _instance;

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour singleton accessor.")]
    public static PowerTransferVisualPool? Instance => _instance;

    private sealed class ActiveBeamSlot
    {
      public EitrTransferBeamController Controller;
      public float Elapsed;
      public float Duration;
      public float JitterTimer;
      public bool InUse;
    }

    private readonly List<ActiveBeamSlot> _pool = new();
    private readonly RaycastHit[] _raycastHits = new RaycastHit[4];
    private Material? _sharedMaterial;
    private EitrTransferBeamConfig _chargePreset = null!;
    private EitrTransferBeamConfig _drainPreset = null!;

    /// <summary>
    /// Optional material provider injected by host mods (such as VehicleCore) so PowerSystem
    /// does not hard-reference <c>LoadValheimVehicleAssets</c> once extracted.
    /// </summary>
    public static System.Func<Material?>? BeamMaterialProvider { get; set; }

    internal static Material? ResolveSharedBeamMaterial()
    {
      if (BeamMaterialProvider != null) return BeamMaterialProvider();
      return Zolantris.ModUtils.Power.PowerRuntimeHost.BeamMaterialProvider != null
        ? Zolantris.ModUtils.Power.PowerRuntimeHost.BeamMaterialProvider()
        : null;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity GameObject/MonoBehaviour singleton bootstrap.")]
    public static PowerTransferVisualPool EnsureInstance()
    {
      if (_instance != null) return _instance;
      var go = new GameObject("ValheimVehicles_PowerTransferVisualPool");
      DontDestroyOnLoad(go);
      _instance = go.AddComponent<PowerTransferVisualPool>();
      return _instance;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle and Shader/Material initialization.")]
    private void Awake()
    {
      if (_instance != null && _instance != this)
      {
        Destroy(gameObject);
        return;
      }

      _instance = this;
      RefreshPresetsFromConfig();
      _sharedMaterial = ResolveSharedBeamMaterial();
      if (_sharedMaterial == null)
      {
        var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
        if (shader != null)
        {
          _sharedMaterial = new Material(shader);
        }
      }

      for (var i = 0; i < DefaultMaxConcurrentBeams; i++)
      {
        var beamGo = new GameObject($"ValheimVehicles_PowerTransferBeam_{i}");
        beamGo.transform.SetParent(transform, false);
        beamGo.SetActive(false);

        var controller = beamGo.AddComponent<EitrTransferBeamController>();
        controller.Initialize(_sharedMaterial, i + 101);
        _pool.Add(new ActiveBeamSlot
        {
          Controller = controller,
          InUse = false
        });
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle.")]
    private void OnDestroy()
    {
      if (_instance == this)
      {
        _instance = null;
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity LineRenderer/Physics visual beam pool enqueue.")]
    public void EnqueueTransferEvents(IReadOnlyList<PowerTransferVisualEvent> events)
    {
      if (PowerSystemConfig.PowerTransferBeam_Enabled?.Value == false) return;
      if (events == null || events.Count == 0) return;

      for (var i = 0; i < events.Count; i++)
      {
        var evt = events[i];
        var slot = AcquireSlot();
        if (slot == null) break;

        PowerPylon.ResolveVisualPair(evt.FromPosition, evt.ToPosition, out var fromPos, out var toPos, out var fromDir, out var toDir);
        if ((fromPos - evt.FromPosition).sqrMagnitude <= 0.001f)
        {
          fromPos = PowerNodeComponentBase.ResolveVisualPosition(evt.FromPosition);
        }
        if ((toPos - evt.ToPosition).sqrMagnitude <= 0.001f)
        {
          toPos = PowerNodeComponentBase.ResolveVisualPosition(evt.ToPosition);
        }

        var config = ShouldUseChargePreset(evt.IsChargingVehicle) ? _chargePreset : _drainPreset;
        slot.Controller.ApplyConfig(config);
        slot.Controller.gameObject.SetActive(true);
        slot.Controller.SetPath(fromPos, toPos, IsSegmentBlocked, applyJitter: true, startDirection: fromDir, endDirection: toDir);
        slot.Controller.ApplyFade(0f);

        slot.Elapsed = 0f;
        slot.Duration = Mathf.Max(0.15f, config.Duration);
        slot.JitterTimer = 0f;
        slot.InUse = true;
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour beam pool slot lookup.")]
    private ActiveBeamSlot? AcquireSlot()
    {
      for (var i = 0; i < _pool.Count; i++)
      {
        if (!_pool[i].InUse) return _pool[i];
      }
      return null;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity Physics.RaycastNonAlloc occlusion check.")]
    private bool IsSegmentBlocked(Vector3 from, Vector3 to)
    {
      var delta = to - from;
      var dist = delta.magnitude;
      if (dist <= 0.05f) return false;

      var hits = Physics.RaycastNonAlloc(
        from,
        delta / dist,
        _raycastHits,
        dist,
        LayerMask.GetMask("Default", "static_solid", "piece"));
      return hits > 0;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Update loop.")]
    private void Update()
    {
      var dt = Time.deltaTime;
      for (var i = 0; i < _pool.Count; i++)
      {
        var slot = _pool[i];
        if (!slot.InUse) continue;

        slot.Elapsed += dt;
        var normalized = slot.Elapsed / slot.Duration;
        if (normalized >= 1f)
        {
          slot.InUse = false;
          if (slot.Controller != null)
          {
            slot.Controller.gameObject.SetActive(false);
          }
          continue;
        }

        slot.JitterTimer += dt;
        var refreshInterval = slot.Controller.Config != null
          ? slot.Controller.Config.JitterRefreshInterval
          : 0.05f;
        if (slot.JitterTimer >= refreshInterval)
        {
          slot.JitterTimer = 0f;
          slot.Controller.RefreshPoints(applyJitter: true);
        }

        slot.Controller.ApplyFade(normalized);
      }
    }
  }
}
