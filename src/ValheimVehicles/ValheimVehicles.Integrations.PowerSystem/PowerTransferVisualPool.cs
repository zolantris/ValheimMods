// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.PowerSystem;

namespace ValheimVehicles.Integrations.PowerSystem
{
  /// <summary>
  /// Pre-allocated pool of <see cref="EitrTransferBeamController"/> instances for rendering
  /// blue (charge) and green (drain/export) power transfer arcs between storage banks and vehicles.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public class PowerTransferVisualPool : MonoBehaviour
  {
    private const int DefaultMaxConcurrentBeams = 48;
    private static PowerTransferVisualPool? _instance;

    public static PowerTransferVisualPool? Instance => _instance;

    private sealed class ActiveBeamSlot
    {
      public EitrTransferBeamController Controller = null!;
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

    public static PowerTransferVisualPool EnsureInstance()
    {
      if (_instance != null) return _instance;
      var go = new GameObject("ValheimVehicles_PowerTransferVisualPool");
      DontDestroyOnLoad(go);
      _instance = go.AddComponent<PowerTransferVisualPool>();
      return _instance;
    }

    private void Awake()
    {
      if (_instance != null && _instance != this)
      {
        Destroy(gameObject);
        return;
      }

      _instance = this;
      _chargePreset = EitrTransferBeamConfig.CreatePowerChargePreset();
      _drainPreset = EitrTransferBeamConfig.CreatePowerDrainPreset();
      _sharedMaterial = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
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

    private void OnDestroy()
    {
      if (_instance == this)
      {
        _instance = null;
      }
    }

    public void EnqueueTransferEvents(IReadOnlyList<PowerTransferVisualEvent> events)
    {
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

        var config = _chargePreset;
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

    private ActiveBeamSlot? AcquireSlot()
    {
      for (var i = 0; i < _pool.Count; i++)
      {
        if (!_pool[i].InUse) return _pool[i];
      }
      return null;
    }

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
